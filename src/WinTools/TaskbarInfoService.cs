using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using WinTools.Services;

namespace WinTools;

/// <summary>A non-activating taskbar overlay; does not inject into Explorer.</summary>
/// <remarks>
/// Position and size come from <c>TaskbarInfoService.Layout.cs</c>: the overlay follows the selected left / center
/// alignment in the taskbar, or uses an independently enabled draggable floating button bar. Quota stays in the taskbar.
/// </remarks>
internal sealed partial class TaskbarInfoService : IDisposable
{
    private readonly DispatcherQueueTimer _timer;
    private readonly DispatcherQueue _dispatcher;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IntPtr _hwnd;
    private bool _enabled, _reading, _disposed;
    private bool _centered;
    private float _codexStart, _claudeStart, _antigravityStart;
    private readonly SubclassProc _subclass;
    private int _buttonStart, _buttonWidth;
    private string _claudeText = "Claude 额度暂不可用";
    private DateTime _nextClaudeRefresh;
    private bool _readingClaude;
    private int _claudeRevision;
    private string _antigravityText = "AGY 额度暂不可用";
    private DateTime _nextAntigravityRefresh;
    private bool _readingAntigravity;
    private int _antigravityRevision;
    private int _codexRevision;
    private int _codexDrawWidth, _claudeDrawWidth, _antigravityDrawWidth;

    // 入口：每项 = 该入口自己的开关 && 对应功能已开启（Apply 里合成）。
    private int[] _iconIds = Array.Empty<int>();
    private int[] _shownIcons = Array.Empty<int>(); // 当前布局实际画出的图标；折叠成单按钮时为 { MenuId }
    private Layout _layout;
    private const int MenuId = 6;
    internal const int AudioId = 3;
    internal const int ClipboardId = 7;
    private const int AntigravityId = 9;

    // 入口上的附加状态
    internal Func<int>? StashCountProvider { get; set; }
    internal Func<bool>? VoiceActiveProvider { get; set; }
    private int _stashCount;
    private bool _voiceActive;

    private int _hoveredButton = -1;
    private bool _trackingMouse;
    internal event Action<string>? ActionRequested;
    private const string PendingCodexText = "Codex 正在读取额度…";
    private string _quotaText = PendingCodexText;
    private string? _lastDrawing;
    private string? _lastPlacement;
    private IntPtr _taskbarOwner;
    private bool _visible;
    private bool _floating; // 悬浮在任务栏上方：画一张胶囊形半透明底卡，弹窗从信息条上沿弹出
    private bool _floatingEnabled;
    private int _floatGap = 10; // 悬浮时与任务栏上沿的距离（DIP），设置页可调
    private const float FloatingIdleScale = .75f;
    private bool _pointerInside;
    private (int X, int Y, int Width, int Height)? _bounds;
    private DateTime _nextRefresh = DateTime.MinValue;
    internal string Status { get; private set; } = "正在读取 Codex 额度";
    internal string? CodexDisplayText => _quotaText == PendingCodexText ? null : _quotaText.Replace("Codex", "").Trim();
    internal event Action? StatusChanged;

    internal TaskbarInfoService() : this(null) { }

    private TaskbarInfoService(TaskbarInfoService? quotaSource)
    {
        _quotaSource = quotaSource;
        _subclass = WindowProc;
        _hwnd = CreateWindowEx(0x08080080, "STATIC", quotaSource == null ? "WinTools 任务栏信息" : "WinTools 任务栏额度", 0x80000000,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        if (!SetWindowSubclass(_hwnd, _subclass, 1, 0))
        {
            DestroyWindow(_hwnd);
            throw new InvalidOperationException("无法创建任务栏快捷按钮");
        }
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => SafeTick();
        _hoverTimer = _dispatcher.CreateTimer();
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(16);
        _hoverTimer.Tick += (_, _) => HoverFrame();
    }

    internal void Apply(Config config)
    {
        StopFloatingDrag();
        ResetHover();
        _showQuota = config.EnableTaskbarStatus && config.EnableTaskbarInfo;
        _showPlayback = config.EnableTaskbarStatus && config.ShowTaskbarPlayback;
        _enabled = _showQuota || _showPlayback || (_quotaSource == null && config.ShowTaskbarShortcuts);
        _centered = config.TaskbarInfoAlignment == "center";
        _floatCenterX = config.TaskbarFloatCenterX;
        _floatBottomY = config.TaskbarFloatBottomY;
        _floatGap = config.TaskbarFloatGap;
        _iconIds = _quotaSource == null && config.ShowTaskbarShortcuts ? GetShortcutIds(config) : Array.Empty<int>();
        _floatingEnabled = _iconIds.Length > 0 && config.TaskbarInfoFloating;
        _lastDrawing = null;
        _bounds = null;
        if (_quotaSource != null)
        {
            if (!_showPlayback) _audioPicker?.HidePicker();
            if (!_enabled) Hide();
            return;
        }
        if (!_showPlayback) ResetPlayback();
        if (_showQuota || _showPlayback) _quotaOverlay ??= new TaskbarInfoService(this);
        _quotaOverlay?.Apply(config);
        if (_enabled) { _timer.Start(); SafeTick(); }
        else { _timer.Stop(); Hide(); }
        StatusChanged?.Invoke();
    }

    internal static int[] GetShortcutIds(Config config) => config.TaskbarShortcutOrder.Select(key => key switch
    {
        "library" when config.TaskbarShowLibrary && config.EnableDesktopCard => 0,
        "stash" when config.TaskbarShowStash && config.EnableDragStash => 1,
        "voice" when config.EnableVoiceInput && config.TaskbarShowVoice => 2,
        "audio" when config.TaskbarShowAudio => AudioId,
        "clipboard" when config.TaskbarShowClipboard => ClipboardId,
        _ => -1,
    }).Where(id => id >= 0).ToArray();

    internal void Refresh()
    {
        if (!_showQuota) return;
        _nextRefresh = DateTime.MinValue;
        _ = RefreshAsync();
    }

    private (RECT Bar, MONITORINFO Monitor, float Scale, bool Dark)? _overlayEnvironment;

    private void SafeTick()
    {
        try { Tick(); _quotaOverlay?.SafeTick(); }
        catch (Exception ex) { OnDisplayFailure(ex); }
    }

    private void RedrawOverlay()
    {
        if (_disposed || !_enabled || !_visible || _overlayEnvironment is not { } environment) return;
        try
        {
            if (_draggingFloat && _floatCenterX is int x && _floatBottomY is int y)
            {
                var monitor = environment.Monitor.Monitor;
                if (x < monitor.Left || x >= monitor.Right || y <= monitor.Top || y > monitor.Bottom)
                {
                    SafeTick();
                    return;
                }
            }
            DrawOverlay(environment.Bar, environment.Monitor.Work, environment.Scale, environment.Dark);
        }
        catch (Exception ex) { OnDisplayFailure(ex); }
    }

    private void OnDisplayFailure(Exception ex)
    {
        _timer.Stop();
        Hide();
        Status = "任务栏信息显示失败，请关闭后重新开启";
        ErrorReporter.Log("TaskbarInfo.Display", ex);
        StatusChanged?.Invoke();
    }

    private void Tick()
    {
        if (_disposed || !_enabled) return;
        if (_quotaSource != null) CopyQuotaState();
        else if (_showQuota)
        {
            if (DateTime.UtcNow >= _nextClaudeRefresh && !_readingClaude) _ = RefreshClaudeAsync();
            if (DateTime.UtcNow >= _nextAntigravityRefresh && !_readingAntigravity) _ = RefreshAntigravityAsync();
            if (DateTime.UtcNow >= _nextRefresh) _ = RefreshAsync();
        }
        if (_quotaSource == null && _showPlayback) _ = PollPlaybackAsync();
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar) || !GetWindowRect(taskbar, out var bar)) { Hide(); return; }
        if (_taskbarOwner != taskbar)
        {
            // An owned popup stays above its owner when Explorer raises the taskbar.
            // This is ownership, not parenting or injection into Explorer.
            Marshal.SetLastPInvokeError(0);
            var previous = SetWindowLongPtr(_hwnd, -8, taskbar); // GWLP_HWNDPARENT: popup owner
            if (previous == IntPtr.Zero && Marshal.GetLastPInvokeError() != 0)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
            _taskbarOwner = taskbar;
            _bounds = null;
        }
        var monitor = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(taskbar, 2), ref monitor)) { Hide(); return; }
        // Only horizontal bottom taskbars. Off-screen bounds indicate auto-hide.
        if (bar.Right - bar.Left < bar.Bottom - bar.Top || bar.Top < monitor.Monitor.Bottom - 200
            || Math.Min(bar.Bottom, monitor.Monitor.Bottom) - Math.Max(bar.Top, monitor.Monitor.Top) < (bar.Bottom - bar.Top) * .75)
        { Hide(); return; }
        // 自由拖动只改变按钮窗的位置；额度和任务栏扫描仍使用原任务栏。跨屏保留任务栏的 DPI。
        if (FloatingButtons && _floatCenterX is int centerX && _floatBottomY is int bottomY)
        {
            var target = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(MonitorFromPoint(new POINT { X = centerX, Y = (int)Math.Max(int.MinValue, (long)bottomY - 1) }, 2), ref target)) monitor = target;
        }
        var foreground = GetForegroundWindow();
        if (foreground != IntPtr.Zero && foreground != taskbar && GetWindowRect(foreground, out var front)
            && front.Left <= monitor.Monitor.Left && front.Top <= monitor.Monitor.Top
            && front.Right >= monitor.Monitor.Right && front.Bottom >= monitor.Monitor.Bottom)
        {
            var name = new System.Text.StringBuilder(128);
            GetClassName(foreground, name, name.Capacity);
            if (name.ToString() is not "Progman" and not "WorkerW") { Hide(); return; }
        }
        var scale = Math.Max(1, GetDpiForWindow(taskbar) / 96f);
        if (_quotaSource == null)
        {
            ScheduleScan(taskbar, bar, scale);
            PollStatus();
            _quotaOverlay?.CopyQuotaState();
        }
        var dark = (int?)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) != 1;
        _overlayEnvironment = (bar, monitor, scale, dark);
        DrawOverlay(bar, monitor.Work, scale, dark);
    }

    private void DrawOverlay(RECT bar, RECT work, float scale, bool dark)
    {
        var height = Math.Max(1, bar.Bottom - bar.Top - (int)(8 * scale));
        if (!TryPlace(bar, work, scale, out var layout, out var x, out var floating)) { Hide(false); return; }
        // 只收小悬浮模式。间距仍使用屏幕 DPI，不能随内容缩放；底边固定，展开向上生长。
        var screenScale = scale;
        if (floating)
        {
            var expandedWidth = FloatingWidth(layout, scale);
            var expandedHeight = height + 2 * FloatingPadY(scale);
            var anchor = TaskbarFloatPlacement.ClampAnchor(
                _floatCenterX ?? bar.Left + (bar.Right - bar.Left) / 2,
                _floatBottomY ?? bar.Top - (int)(_floatGap * screenScale), expandedWidth, expandedHeight,
                work.Left, work.Top, work.Right, work.Bottom);
            _resolvedFloatCenterX = anchor.CenterX;
            _resolvedFloatBottomY = anchor.BottomY;
            scale *= _floatingScale;
            height = Math.Max(1, (int)(height * _floatingScale));
            // 保持同一档内容，避免动画中途因可用宽度变化增减入口。
            layout = BuildLayout(layout.Level, scale);
            var floatingWidth = FloatingWidth(layout, scale);
            x = TaskbarFloatPlacement.Position(anchor.CenterX, anchor.BottomY, floatingWidth, 0).X;
        }
        Place(layout, scale);
        _floating = floating;
        var width = floating ? FloatingWidth(layout, scale) : layout.Width;
        if (!floating && x + width > bar.Right) { Hide(); return; }
        // 悬浮时上下各加一段内边距，内容区（气泡、图标）和在任务栏里时完全一样。
        var padY = floating ? FloatingPadY(scale) : 0;
        var windowHeight = height + 2 * padY;
        var y = floating
            ? TaskbarFloatPlacement.Position(_resolvedFloatCenterX, _resolvedFloatBottomY, width, windowHeight).Y
            : bar.Top + (bar.Bottom - bar.Top - height) / 2;
        // 尺寸变化后用新的屏幕坐标重算命中，避免仍高亮 / 点击缩小状态下的旧按钮。
        _hoveredButton = !_draggingFloat && _pointerInside && GetCursorPos(out var cursor)
            && cursor.X >= x && cursor.X < x + width && cursor.Y >= y && cursor.Y < y + windowHeight
            ? HitAt(cursor.X - x) : -1;
        var drawing = $"{_quotaText}|{_claudeText}|{_antigravityText}|{PlaybackLabel(layout.Level)}|{width}|{height}|{dark}|{scale}|{layout}|{string.Join(',', _shownIcons)}|{_hoveredButton}|{_reading}|{_readingClaude}|{_readingAntigravity}|{_stashCount}|{_voiceActive}|{floating}";
        if (drawing != _lastDrawing)
        {
            Draw(width, height, padY, scale, dark);
            _lastDrawing = drawing;
        }
        var bounds = (x, y, width, windowHeight);
        if (!_visible || _bounds != bounds)
        {
            // Do not reinsert the window at the top of the Z order on every timer tick.
            if (!SetWindowPos(_hwnd, new IntPtr(-1), x, y, width, windowHeight,
                0x0010 | 0x0200 | (_visible ? 0x0004u : 0x0040u))) // NOACTIVATE | NOOWNERZORDER | NOZORDER/SHOWWINDOW
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            _bounds = bounds;
            _visible = true;
            WarmAudioPicker();
        }
        var placement = $"任务栏{(floating ? "上方悬浮区域" : "显示区域")}：{x},{y}，{width}×{height}，收缩级别 {layout.Level}";
        if (!_draggingFloat && !_hoverTimer.IsRunning && _lastPlacement != placement)
        {
            _lastPlacement = placement;
            ErrorReporter.Log("TaskbarInfo.Placement", placement);
        }
    }

    private void PollStatus()
    {
        try { _stashCount = StashCountProvider?.Invoke() ?? 0; } catch (Exception) { _stashCount = 0; }
        try { _voiceActive = VoiceActiveProvider?.Invoke() ?? false; } catch (Exception) { _voiceActive = false; }
    }

    private void Hide(bool includeQuota = true)
    {
        _overlayEnvironment = null;
        StopFloatingDrag();
        if (includeQuota) _quotaOverlay?.Hide();
        ResetHover();
        if (!_visible) return;
        ShowWindow(_hwnd, 0);
        _visible = false;
        _hoveredButton = -1;
        _trackingMouse = false;
        _pointerInside = false;
    }

    private int ButtonAt(int x)
    {
        if (_buttonWidth <= 0) return -1;
        if (_shownIcons.Length > 0 && x >= _buttonStart && x < _buttonStart + _shownIcons.Length * _buttonWidth)
            return _shownIcons[(x - _buttonStart) / _buttonWidth];
        return -1;
    }

    private int HitAt(int x) => _codexDrawWidth > 0 && x >= _codexStart && x < _codexStart + _codexDrawWidth ? 4
        : _claudeDrawWidth > 0 && x >= _claudeStart && x < _claudeStart + _claudeDrawWidth ? 5
        : _antigravityDrawWidth > 0 && x >= _antigravityStart && x < _antigravityStart + _antigravityDrawWidth ? AntigravityId
        : _layout.Playback > 0 && x >= _playbackStart && x < _playbackStart + _layout.Playback ? PlayingId : ButtonAt(x);

    internal bool IsLibraryButtonAt(int screenX, int screenY) => _visible
        && GetWindowRect(_hwnd, out var rect) && screenY >= rect.Top && screenY < rect.Bottom
        && ButtonAt(screenX - rect.Left) == 0;

    /// <summary>
    /// Screen position of the stash shortcut: horizontal centre of its icon and the top edge of the taskbar.
    /// Null while the shortcut is not on screen (overlay hidden, entry turned off, or collapsed).
    /// </summary>
    internal (int CenterX, int Top)? GetStashAnchor() => GetShortcutAnchor(1);

    internal (int CenterX, int Top)? GetShortcutAnchor(int button)
    {
        if (_disposed || !_visible || _buttonWidth <= 0 || _taskbarOwner == IntPtr.Zero) return null;
        var slot = Array.IndexOf(_shownIcons, button);
        if (slot < 0) return null;
        if (!GetWindowRect(_hwnd, out var rect) || !GetWindowRect(_taskbarOwner, out var bar)) return null;
        return (rect.Left + _buttonStart + _buttonWidth * slot + _buttonWidth / 2, Math.Min(rect.Top, bar.Top));
    }

    private void SetHoveredButton(int button)
    {
        if (_hoveredButton == button) return;
        _hoveredButton = button;
        RedrawOverlay();
    }

    private IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, nuint data)
    {
        if (HandleFloatingDrag(hwnd, message, wParam, out var dragResult)) return dragResult;
        // Keep typing focus in the previous app. The native tray menu supplies keyboard access.
        if (message == 0x0021) return new IntPtr(3); // MA_NOACTIVATE
        if (message == 0x0084) return new IntPtr(1); // HTCLIENT (STATIC otherwise passes input to its parent)
        if (message == 0x0200) // WM_MOUSEMOVE
        {
            if (!_trackingMouse)
            {
                var tracking = new TRACKMOUSEEVENT { Size = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), Flags = 2, Hwnd = hwnd };
                _trackingMouse = TrackMouseEvent(ref tracking);
            }
            if (!_pointerInside)
            {
                EnterOverlay();
            }
            else SetHoveredButton(HitAt((short)(lParam.ToInt64() & 0xffff)));
            return IntPtr.Zero;
        }
        if (message == 0x02A3) // WM_MOUSELEAVE
        {
            _trackingMouse = false;
            _pointerInside = false;
            _hoveredButton = -1;
            // 跨越边缘时留出缓冲；重新移入会取消收回，并从当前尺寸继续。
            if (_floating)
            {
                _leaveAfter = Environment.TickCount64 + 160;
                _hoverTimer.Start();
            }
            SafeTick();
            return IntPtr.Zero;
        }
        if (message is 0x0202 or 0x0205)
        {
            var x = (short)(lParam.ToInt64() & 0xffff);
            var button = message == 0x0205 ? -1 : HitAt(x);
            if (message == 0x0202 && button < 0) return IntPtr.Zero;
            if (button == PlayingId)
            {
                _dispatcher.TryEnqueue(ShowPlayback);
                return IntPtr.Zero;
            }
            if (button is 4 or 5 or AntigravityId)
            {
                var source = _quotaSource ?? this;
                if (button == 4) _ = source.RefreshAsync();
                else if (button == 5) _ = source.RefreshClaudeAsync();
                else _ = source.RefreshAntigravityAsync();
                SafeTick();
                return IntPtr.Zero;
            }
            var action = button switch { 0 => "library", 1 => "stash", 2 => "voice", AudioId => "audio", ClipboardId => "clipboard", _ => "menu" };
            DispatcherQueue.GetForCurrentThread().TryEnqueue(() =>
            {
                if (_disposed) return;
                try
                {
                    if (action == "audio") ShowAudioDevices();
                    else (_quotaSource ?? this).ActionRequested?.Invoke(action);
                }
                catch (Exception ex) { ErrorReporter.Log("TaskbarInfo.Action", ex); }
            });
            return IntPtr.Zero;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private async Task RefreshClaudeAsync()
    {
        if (_readingClaude || _disposed) return;
        _readingClaude = true;
        var revision = _claudeRevision;
        _nextClaudeRefresh = DateTime.UtcNow.AddMinutes(5);
        try
        {
            var snapshot = await Task.Run(() => ClaudeAccountService.ReadAsync(_lifetime.Token));
            if (!_disposed && revision == _claudeRevision) _claudeText = snapshot.Text;
        }
        catch (Exception) { if (!_disposed && revision == _claudeRevision) _claudeText = "Claude 额度暂不可用"; }
        finally { _readingClaude = false; }
        if (!_disposed) SafeTick();
    }

    internal void SetClaudeSnapshot(QuotaSnapshot snapshot)
    {
        if (_disposed) return;
        _claudeRevision++;
        _claudeText = snapshot.Text;
        _nextClaudeRefresh = DateTime.UtcNow.AddMinutes(5);
        SafeTick();
    }

    private async Task RefreshAntigravityAsync()
    {
        if (_readingAntigravity || _disposed) return;
        _readingAntigravity = true;
        var revision = _antigravityRevision;
        _nextAntigravityRefresh = DateTime.UtcNow.AddMinutes(5);
        try
        {
            var snapshot = await Task.Run(() => AntigravityQuotaReader.ReadAsync(_lifetime.Token));
            if (!_disposed && revision == _antigravityRevision) _antigravityText = snapshot.Text;
        }
        catch (Exception) { if (!_disposed && revision == _antigravityRevision) _antigravityText = "AGY 额度暂不可用"; }
        finally { _readingAntigravity = false; }
        if (!_disposed) SafeTick();
    }

    internal void SetAntigravitySnapshot(QuotaSnapshot snapshot)
    {
        if (_disposed) return;
        _antigravityRevision++;
        _antigravityText = snapshot.Text;
        _nextAntigravityRefresh = DateTime.UtcNow.AddMinutes(5);
        SafeTick();
    }

    internal void SetCodexSnapshot(QuotaSnapshot snapshot)
    {
        if (_disposed) return;
        _codexRevision++;
        _nextRefresh = DateTime.UtcNow.AddMinutes(5);
        UpdateCodexSnapshot(snapshot);
        StatusChanged?.Invoke();
        SafeTick();
    }

    private void UpdateCodexSnapshot(QuotaSnapshot snapshot)
    {
        _quotaText = snapshot.Text;
        Status = $"{snapshot.Detail}\n更新于 {DateTime.Now:HH:mm:ss} · 每 5 分钟自动刷新";
    }

    private async Task RefreshAsync()
    {
        if (_reading || _disposed) return;
        _reading = true;
        var revision = _codexRevision;
        // 每次读取都要启动一个 codex app-server 子进程；额度变化不快，与 Claude 统一为 5 分钟，
        // 需要最新值时点气泡手动刷新。
        _nextRefresh = DateTime.UtcNow.AddMinutes(5);
        try
        {
            var snapshot = await Task.Run(() => CodexQuotaReader.ReadAsync(_lifetime.Token));
            if (!_disposed && revision == _codexRevision) UpdateCodexSnapshot(snapshot);
        }
        catch (OperationCanceledException)
        {
            if (_disposed || revision != _codexRevision) return;
            _quotaText = "Codex 额度暂不可用";
            Status = "读取超时，请检查网络后刷新";
        }
        catch (Exception ex)
        {
            if (_disposed || revision != _codexRevision) return;
            _quotaText = "Codex 额度暂不可用";
            Status = ex is InvalidOperationException ? ex.Message : "额度读取失败，请检查 Codex 安装、登录状态和网络";
        }
        finally { _reading = false; }
        if (!_disposed) { StatusChanged?.Invoke(); SafeTick(); }
    }

    /// <summary>「Codex  5小时 78% · 本周 62%」→「Codex 78% · 62%」；没有百分比时原样返回。</summary>
    private static string CompactQuota(string text)
    {
        var matches = Regex.Matches(text, @"\d+(?:\.\d+)?%");
        if (matches.Count == 0) return text;
        var name = text.StartsWith("Claude") ? "Claude" : text.StartsWith("Codex") ? "Codex" : text.StartsWith("AGY") ? "AGY" : "";
        return (name + " " + string.Join(" · ", matches.Select(m => m.Value))).Trim();
    }

    /// <param name="height">内容区高度；悬浮时窗口上下再各多出 <paramref name="padY"/>。</param>
    private void Draw(int width, int height, int padY, float scale, bool dark)
    {
        var layout = _layout;
        var windowHeight = height + 2 * padY;
        using var bitmap = new Bitmap(width, windowHeight, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            // Alpha=1 makes the transparent hit area clickable without a visible card background.
            graphics.Clear(Color.FromArgb(1, 0, 0, 0));
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            // 悬浮时下面是任意窗口内容，只有线框看不清：补一张胶囊形的半透明底卡。
            if (_floating) DrawFloatingCard(graphics, width, windowHeight, scale, dark);
            graphics.TranslateTransform(0, padY);
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var font = new Font("Microsoft YaHei UI", 12 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            using var foreground = new SolidBrush(dark ? Color.WhiteSmoke : Color.FromArgb(30, 30, 35));
            if (_floating) DrawDragHandle(graphics, scale, height, dark);
            using var format = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            using var refreshFormat = new StringFormat(format) { Alignment = StringAlignment.Center };
            if (_codexDrawWidth > 0)
            {
                DrawChip(graphics, new RectangleF(_codexStart, 2 * scale, _codexDrawWidth, height - 4 * scale), scale, dark, _hoveredButton == 4);
                var text = _hoveredButton == 4 ? (_reading ? "刷新中…" : "刷新") : layout.Compact ? CompactQuota(_quotaText) : _quotaText;
                graphics.DrawString(text, font, foreground, new RectangleF(_codexStart + 12 * scale, 0, Math.Max(1, _codexDrawWidth - 24 * scale), height), _hoveredButton == 4 ? refreshFormat : format);
            }
            if (_claudeDrawWidth > 0)
            {
                DrawChip(graphics, new RectangleF(_claudeStart, 2 * scale, _claudeDrawWidth, height - 4 * scale), scale, dark, _hoveredButton == 5);
                var text = _hoveredButton == 5 ? (_readingClaude ? "刷新中…" : "刷新") : layout.Compact ? CompactQuota(_claudeText) : _claudeText;
                graphics.DrawString(text, font, foreground, new RectangleF(_claudeStart + 12 * scale, 0, Math.Max(1, _claudeDrawWidth - 24 * scale), height), _hoveredButton == 5 ? refreshFormat : format);
            }
            if (_antigravityDrawWidth > 0)
            {
                DrawChip(graphics, new RectangleF(_antigravityStart, 2 * scale, _antigravityDrawWidth, height - 4 * scale), scale, dark, _hoveredButton == AntigravityId);
                var text = _hoveredButton == AntigravityId ? (_readingAntigravity ? "刷新中…" : "刷新") : layout.Compact ? CompactQuota(_antigravityText) : _antigravityText;
                graphics.DrawString(text, font, foreground, new RectangleF(_antigravityStart + 12 * scale, 0, Math.Max(1, _antigravityDrawWidth - 24 * scale), height), _hoveredButton == AntigravityId ? refreshFormat : format);
            }
            if (layout.Playback > 0)
            {
                DrawChip(graphics, new RectangleF(_playbackStart, 2 * scale, layout.Playback, height - 4 * scale), scale, dark, _hoveredButton == PlayingId);
                graphics.DrawString(PlaybackLabel(layout.Level), font, foreground,
                    new RectangleF(_playbackStart + 8 * scale, 0, Math.Max(1, layout.Playback - 16 * scale), height), refreshFormat);
            }
            for (var slot = 0; slot < _shownIcons.Length; slot++)
            {
                if (_hoveredButton != _shownIcons[slot]) continue;
                var hoverX = _buttonStart + slot * _buttonWidth + 2 * scale;
                var hoverY = 2 * scale;
                var hoverWidth = _buttonWidth - 4 * scale;
                var hoverHeight = height - 4 * scale;
                var corner = Math.Min(8 * scale, hoverHeight);
                using var hoverPath = new GraphicsPath();
                hoverPath.AddArc(hoverX, hoverY, corner, corner, 180, 90);
                hoverPath.AddArc(hoverX + hoverWidth - corner, hoverY, corner, corner, 270, 90);
                hoverPath.AddArc(hoverX + hoverWidth - corner, hoverY + hoverHeight - corner, corner, corner, 0, 90);
                hoverPath.AddArc(hoverX, hoverY + hoverHeight - corner, corner, corner, 90, 90);
                hoverPath.CloseFigure();
                using var hoverBrush = new SolidBrush(dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(25, 0, 0, 0));
                graphics.FillPath(hoverBrush, hoverPath);
            }
            DrawFeatureIcons(graphics, foreground, scale, height);
            DrawBadges(graphics, scale);
        }
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var handle = bitmap.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(dc, handle);
        try
        {
            var size = new SIZE { Width = width, Height = windowHeight };
            var source = new POINT();
            var blend = new BLENDFUNCTION { Alpha = 255, Format = 1 };
            if (!UpdateLayeredWindow(_hwnd, screen, IntPtr.Zero, ref size, dc, ref source, 0, ref blend, 2))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { SelectObject(dc, old); DeleteObject(handle); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        StopFloatingDrag();
        _disposed = true;
        _quotaOverlay?.Dispose();
        _hoverTimer.Stop();
        _timer.Stop();
        _lifetime.Cancel();
        DisposeFeatureIcons();
        _audioPicker?.Close();

        RemoveWindowSubclass(_hwnd, _subclass, 1);
        DestroyWindow(_hwnd);
        _lifetime.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct TRACKMOUSEEVENT { public uint Size, Flags; public IntPtr Hwnd; public uint HoverTime; }
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT tracking);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    private delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int show);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr screen, IntPtr destination, ref SIZE size, IntPtr dc, ref POINT source, uint key, ref BLENDFUNCTION blend, uint flags);
}

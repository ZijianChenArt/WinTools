using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using WinTools.Services;

namespace WinTools;

// 布局：先弄清任务栏上应用图标占了哪些位置，再在空隙里选一档放得下的样式。
internal sealed partial class TaskbarInfoService
{
    /// <summary>
    /// 一档布局。Level 越大越省地方：
    /// 0 完整 → 1 额度文字缩成百分比 → 2 同上（音频入口始终只有耳机圆形图标，不再随级别变化）→ 3 去掉 Claude/AGY → 4 去掉全部额度 → 5 折叠成一个菜单按钮。
    /// </summary>
    private readonly record struct Layout(int Level, int IconCount, bool Menu, bool Compact, int Codex, int Claude, int Antigravity, int Playback, int Width);

    private const int LastLevel = 5;
    private const int DragHandleDip = 20;
    private bool FloatingButtons => _quotaSource == null && _floatingEnabled;

    private Layout BuildLayout(int level, float scale)
    {
        var button = (int)(36 * scale);
        var pad = (int)((8 + (FloatingButtons ? DragHandleDip : 0)) * scale);
        var gap = (int)(8 * scale);
        var icons = _iconIds.Length;
        if (level >= LastLevel)
            return icons > 0 ? new Layout(level, 0, true, true, 0, 0, 0, 0, pad + button) : default;

        var compact = level >= 1;
        var showCodex = _quotaSource != null && _showQuota && level <= 3;
        // 没连接 Claude / Antigravity（读不到额度）时不占位。
        var showClaude = _quotaSource != null && _showQuota && level <= 2 && !_claudeText.Contains("暂不可用");
        var showAntigravity = _quotaSource != null && _showQuota && level <= 2 && !_antigravityText.Contains("暂不可用");

        var width = icons > 0 ? pad + icons * button : 0;
        var codex = showCodex ? MeasureInfoWidth(compact ? CompactQuota(_quotaText) : _quotaText, scale, compact) : 0;
        var claude = showClaude ? MeasureInfoWidth(compact ? CompactQuota(_claudeText) : _claudeText, scale, compact) : 0;
        var antigravity = showAntigravity ? MeasureInfoWidth(compact ? CompactQuota(_antigravityText) : _antigravityText, scale, compact) : 0;
        if (codex > 0) width += (width > 0 ? gap : 0) + codex;
        if (claude > 0) width += (width > 0 ? gap : 0) + claude;
        if (antigravity > 0) width += (width > 0 ? gap : 0) + antigravity;
        var label = PlaybackLabel(level);
        var playback = label.Length == 0 ? 0 : compact && level >= 2 ? button
            : Math.Min((int)(164 * scale), MeasureInfoWidth(label, scale));
        if (playback > 0) width += (width > 0 ? gap : 0) + playback;
        return width > 0 ? new Layout(level, icons, false, compact, codex, claude, antigravity, playback, width) : default;
    }

    /// <summary>在给定宽度内选最完整的一档；连折叠按钮也放不下时返回 default（Width == 0）。</summary>
    private Layout ChooseLayout(int available, float scale)
    {
        for (var level = 0; level <= LastLevel; level++)
        {
            var layout = BuildLayout(level, scale);
            if (layout.Width > 0 && layout.Width <= available) return layout;
        }
        return default;
    }

    private bool TryPlace(RECT bar, RECT floatingArea, float scale, out Layout layout, out int x, out bool floating)
    {
        floating = false;
        if (_quotaSource != null) return TryPlaceQuota(bar, scale, out layout, out x);
        var margin = (int)(8 * scale);
        var barWidth = bar.Right - bar.Left;
        // 是否悬浮仅由独立开关决定；悬浮按钮默认居中，任务栏额度的对齐不影响它。
        if (_floatingEnabled)
        {
            var available = floatingArea.Right - floatingArea.Left;
            layout = ChooseLayout(Math.Max(1, available - 2 * margin - (int)(FloatingInsetDip * scale)), scale);
            x = floatingArea.Left + (available - FloatingWidth(layout, scale)) / 2;
            floating = layout.Width > 0;
            return floating;
        }

        var clusters = CurrentClusters(bar);
        if (clusters == null)
        {
            // 没有可信图标位置时不盲放；关闭悬浮后也不能因扫描失败而自行变成悬浮。
            layout = default;
            x = 0;
            return false;
        }

        // 先尝试把按钮和额度作为完整一组放在任务栏里，但仍独立绘制。
        for (var level = 0; level <= 1; level++)
        {
            var candidate = BuildLayout(level, scale);
            if (candidate.Width <= 0) break;
            var quotaWidth = _quotaOverlay is { _enabled: true } quota ? quota.BuildLayout(level, scale).Width : 0;
            var groupWidth = candidate.Width + (quotaWidth > 0 ? margin + quotaWidth : 0);
            var preferred = _centered ? bar.Left + (barWidth - groupWidth) / 2 : bar.Left + margin;
            if (!TaskbarStripPlacement.TryFind(bar.Left, bar.Right, clusters, groupWidth, preferred, margin, out x)) continue;
            layout = candidate;
            return true;
        }
        // 没有完整组的空位时，按钮逐级收缩，额度另找安全空位；不自动改为悬浮。
        for (var level = 0; level <= LastLevel; level++)
        {
            var candidate = BuildLayout(level, scale);
            if (candidate.Width <= 0) break;
            var preferred = _centered ? bar.Left + (barWidth - candidate.Width) / 2 : bar.Left + margin;
            if (!TaskbarStripPlacement.TryFind(bar.Left, bar.Right, clusters, candidate.Width, preferred, margin, out x)) continue;
            layout = candidate;
            return true;
        }
        layout = default;
        x = 0;
        return false;
    }

    // 悬浮胶囊四边留白一致：额度气泡（高 34dip）到胶囊上、下、右边缘都是 FloatingInsetDip；
    // 左端第一个图标正好落在胶囊左半圆的圆心附近。
    private const int FloatingInsetDip = 8;

    /// <summary>右端补的内边距：气泡自身向内缩了 1dip，所以补 Inset - 1。</summary>
    private static int FloatingWidth(Layout layout, float scale) => layout.Width + (int)((FloatingInsetDip - 1) * scale);

    /// <summary>上下补的内边距：任务栏里气泡离内容区上下边缘已有 3dip，所以补 Inset - 3。</summary>
    private static int FloatingPadY(float scale) => (int)((FloatingInsetDip - 3) * scale);

    /// <summary>把选定的布局换算成各元素的位置，供绘制与点击命中共用。</summary>
    private void Place(Layout layout, float scale)
    {
        _layout = layout;
        _buttonWidth = (int)(36 * scale);
        _buttonStart = (int)((8 + (FloatingButtons ? DragHandleDip : 0)) * scale);
        var gap = 8 * scale;
        _shownIcons = layout.Menu ? new[] { MenuId } : _iconIds;

        float end = 0;
        if (layout.Menu) end = _buttonStart + _buttonWidth;
        else if (layout.IconCount > 0) end = _buttonStart + layout.IconCount * _buttonWidth;
        _codexDrawWidth = layout.Codex;
        _claudeDrawWidth = layout.Claude;
        _antigravityDrawWidth = layout.Antigravity;
        if (layout.Codex > 0)
        {
            _codexStart = end + (end > 0 ? gap : 0);
            end = _codexStart + layout.Codex;
        }
        if (layout.Claude > 0)
        {
            _claudeStart = end + (end > 0 ? gap : 0);
            end = _claudeStart + layout.Claude;
        }
        if (layout.Antigravity > 0)
        {
            _antigravityStart = end + (end > 0 ? gap : 0);
            end = _antigravityStart + layout.Antigravity;
        }
        _playbackStart = end + (end > 0 ? gap : 0);
    }

    // ---- 读取任务栏上图标的位置（UI Automation，后台线程，只读） ----

    private readonly object _scanLock = new();
    private (int Left, int Right)[]? _clusters;
    private RECT _clusterBar;
    private IntPtr _lastScanTaskbar;
    private RECT _lastScanBar;
    private DateTime _nextScan = DateTime.MinValue;
    private volatile bool _scanning;
    private volatile bool _scanSettled; // 当前任务栏尺寸下，至少完成过一次可信的扫描（或确认读不到）
    private int _emptyScans;
    private int _stableScans;
    private bool _scanFailureLogged;

    private static bool SameBar(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    private (int Left, int Right)[]? CurrentClusters(RECT bar)
    {
        lock (_scanLock) return _clusters != null && SameBar(_clusterBar, bar) ? _clusters : null;
    }

    /// <summary>任务栏窗口或尺寸变化立即快扫；图标簇稳定后按 3s → 6s → 12s → 20s 退避，减少空闲 UIA 开销。</summary>
    private void ScheduleScan(IntPtr taskbar, RECT bar, float scale)
    {
        if (_scanning) return;
        var changed = taskbar != _lastScanTaskbar || !SameBar(_lastScanBar, bar);
        if (!changed && DateTime.UtcNow < _nextScan) return;
        _scanning = true;
        if (changed) { _scanSettled = false; _emptyScans = 0; _stableScans = 0; }
        _lastScanTaskbar = taskbar;
        _lastScanBar = bar;
        _nextScan = DateTime.UtcNow.AddSeconds(TaskbarStripPlacement.NextScanIntervalSeconds(0));
        _ = Task.Run(() =>
        {
            var settledNow = false;
            var nextSeconds = TaskbarStripPlacement.NextScanIntervalSeconds(0);
            try
            {
                var result = ScanTaskbar(taskbar, bar, scale);
                bool unchanged;
                lock (_scanLock)
                {
                    unchanged = result != null && _scanSettled && SameBar(_clusterBar, bar)
                        && TaskbarStripPlacement.SameClusters(_clusters, result);
                    _clusters = result;
                    _clusterBar = bar;
                }
                // 登录 / 资源管理器刚重启时任务栏还没填充，UIA 可能暂时返回空；连续几次仍为空才认定读不到。
                if (result != null || ++_emptyScans >= 3) _scanSettled = true;
                settledNow = _scanSettled;
                _stableScans = unchanged ? Math.Min(_stableScans + 1, 3) : 0;
                nextSeconds = TaskbarStripPlacement.NextScanIntervalSeconds(_stableScans);
            }
            catch (Exception ex)
            {
                lock (_scanLock) _clusters = null;
                _scanSettled = true; // UIA 不可用：退回保守估计
                settledNow = true;
                _stableScans = Math.Min(_stableScans + 1, 3);
                nextSeconds = TaskbarStripPlacement.NextScanIntervalSeconds(_stableScans);
                if (!_scanFailureLogged) { _scanFailureLogged = true; ErrorReporter.Log("TaskbarInfo.Scan", ex); }
            }
            finally
            {
                _nextScan = DateTime.UtcNow.AddSeconds(nextSeconds);
                _scanning = false;
            }
            // 扫描一结束就重排，不用等下一秒的定时器。
            if (settledNow) _dispatcher.TryEnqueue(SafeTick);
        });
    }

    private static (int Left, int Right)[]? ScanTaskbar(IntPtr taskbar, RECT bar, float scale)
    {
        IUIAutomation? automation = null;
        IUIAutomationElement? root = null;
        IUIAutomationCondition? condition = null;
        IUIAutomationCacheRequest? cache = null;
        IUIAutomationElementArray? all = null;
        try
        {
            automation = (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"))!)!;
            automation.ElementFromHandle(taskbar, out root);
            automation.CreateTrueCondition(out condition);
            // Fetch the two properties together in one provider traversal, rather than
            // two cross-process property reads for every taskbar descendant.
            automation.CreateCacheRequest(out cache);
            cache.AddProperty(30002); // UIA_ProcessIdPropertyId
            cache.AddProperty(30001); // UIA_BoundingRectanglePropertyId
            cache.put_TreeScope(1); // TreeScope_Element for each FindAll result
            cache.put_AutomationElementMode(1); // cached-only elements; no live provider references
            root.FindAllBuildCache(4, condition, cache, out all); // TreeScope_Descendants
            all.get_Length(out var count);
            var barWidth = bar.Right - bar.Left;
            var barHeight = bar.Bottom - bar.Top;
            var minSize = (int)(10 * scale);
            var items = new List<(int Left, int Right)>();
            for (var index = 0; index < count; index++)
            {
                all.GetElement(index, out var element);
                try
                {
                    // 本程序自己的信息条（任务栏的被拥有窗口）也会出现在这棵树里，必须排除，
                    // 否则它会把自己当成「图标」，放到左边就让左边变占用、跳到右边，如此来回横跳。
                    element.GetCachedPropertyValue(30002, out var pid); // UIA_ProcessIdPropertyId
                    if (pid is int ownerPid && ownerPid == Environment.ProcessId) continue;
                    element.GetCachedPropertyValue(30001, out var value); // UIA_BoundingRectanglePropertyId
                    if (value is not double[] rect || rect.Length != 4) continue;
                    int left = (int)rect[0], top = (int)rect[1], width = (int)rect[2], height = (int)rect[3];
                    var centerY = top + height / 2;
                    // 只要任务栏这一行里的小元素：忽略整栏容器、屏幕外与不可见的项。
                    if (width < minSize || height < minSize || height > barHeight + 2 || width > barWidth * 0.4) continue;
                    if (centerY < bar.Top || centerY > bar.Bottom || left < bar.Left - 2 || left + width > bar.Right + 2) continue;
                    items.Add((left, left + width));
                }
                finally { Marshal.ReleaseComObject(element); }
            }
            if (items.Count == 0) return null;
            items.Sort((a, b) => a.Left.CompareTo(b.Left));
            var tolerance = (int)(12 * scale); // 相邻图标之间的缝隙不算空隙
            var merged = new List<(int Left, int Right)> { items[0] };
            for (var index = 1; index < items.Count; index++)
            {
                var last = merged[^1];
                if (items[index].Left <= last.Right + tolerance) merged[^1] = (last.Left, Math.Max(last.Right, items[index].Right));
                else merged.Add(items[index]);
            }
            return merged.ToArray();
        }
        finally
        {
            if (all != null) Marshal.ReleaseComObject(all);
            if (cache != null) Marshal.ReleaseComObject(cache);
            if (condition != null) Marshal.ReleaseComObject(condition);
            if (root != null) Marshal.ReleaseComObject(root);
            if (automation != null) Marshal.ReleaseComObject(automation);
        }
    }

    // 只声明用到的 IUIAutomation 成员；未使用的槽位用占位方法保持 vtable 顺序。
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();      // 3
        void CompareRuntimeIds();    // 4
        void GetRootElement();       // 5
        void ElementFromHandle(IntPtr hwnd, out IUIAutomationElement element); // 6
        void ElementFromPoint();     // 7
        void GetFocusedElement();    // 8
        void GetRootElementBuildCache();       // 9
        void ElementFromHandleBuildCache();    // 10
        void ElementFromPointBuildCache();     // 11
        void GetFocusedElementBuildCache();    // 12
        void CreateTreeWalker();     // 13
        void get_ControlViewWalker();          // 14
        void get_ContentViewWalker();          // 15
        void get_RawViewWalker();    // 16
        void get_RawViewCondition(); // 17
        void get_ControlViewCondition();       // 18
        void get_ContentViewCondition();       // 19
        void CreateCacheRequest(out IUIAutomationCacheRequest request); // 20
        void CreateTrueCondition(out IUIAutomationCondition condition); // 21
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();             // 3
        void GetRuntimeId();         // 4
        void FindFirst();            // 5
        void FindAll(int scope, IUIAutomationCondition condition, out IUIAutomationElementArray elements); // 6
        void FindFirstBuildCache();  // 7
        void FindAllBuildCache(int scope, IUIAutomationCondition condition, IUIAutomationCacheRequest request, out IUIAutomationElementArray elements); // 8
        void BuildUpdatedCache();    // 9
        void GetCurrentPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object value); // 10
        void GetCurrentPropertyValueEx(); // 11
        void GetCachedPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object value); // 12
    }

    [ComImport, Guid("b32a92b5-bc25-4078-9c08-d7ee95c48e03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationCacheRequest
    {
        void AddProperty(int propertyId);
        void AddPattern();
        void Clone();
        void get_TreeScope();
        void put_TreeScope(int scope);
        void get_TreeFilter();
        void put_TreeFilter();
        void get_AutomationElementMode();
        void put_AutomationElementMode(int mode);
    }

    [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationCondition { }

    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElementArray
    {
        void get_Length(out int length);                                   // 3
        void GetElement(int index, out IUIAutomationElement element);      // 4
    }
}

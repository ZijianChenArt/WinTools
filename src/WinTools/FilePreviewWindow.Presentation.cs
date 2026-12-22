using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Microsoft.UI.Text;
using WinTools.Services;

namespace WinTools;

public sealed partial class FilePreviewWindow
{
    private readonly PopupAnimator _previewAnimator;
    private readonly Windows.UI.ViewManagement.UISettings _animationSettings = new();
    private CancellationTokenSource _contentCancellation = new();
    private int _animationVersion;
    private bool _revealed;
    private bool _revealScheduled;
    private bool _userSized;
    private int _automaticWidth, _automaticHeight;
    private double _frameWidthDip = 16, _frameHeightDip = 16;
    private (double Width, double Height, double MinWidth, double MinHeight)? _pendingBounds;
    private string _rawText = "";
    private IReadOnlyList<MarkdownPreviewBlock>? _markdownBlocks;
    private IReadOnlyList<PreviewTable> _workbook = Array.Empty<PreviewTable>();
    private OfficeTextExtractor.WorkbookPreview? _spreadsheet;
    private CancellationTokenSource? _sheetLoad;
    private IReadOnlyList<PreviewEntry> _archiveEntries = Array.Empty<PreviewEntry>();
    private string _archivePrefix = "";
    private bool _sourceMode;
    private double ToolbarHeight => 0;
    private string _baseMetaText = "", _modifiedText = "";
    private PreviewFolderStats? _folderStats;
    private bool AnimationsEnabled => _animationSettings.AnimationsEnabled;
    private static Style PreviewStyle(string name) => (Style)Application.Current.Resources[name];
    private static bool IsMarkdown(string path) => Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown";
    private static bool IsReadableText(string path) => Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".md" or ".markdown" or ".srt" or ".vtt" or ".rst" or ".text";
    private static bool IsAudio(string path) => Path.GetExtension(path).ToLowerInvariant() is ".mp3" or ".m4a" or ".wav" or ".flac" or ".aac" or ".wma";

    private void ResetDocumentState()
    {
        StopPreviewPan();
        _preparingPdf = false;
        PdfView.Opacity = 1;
        PdfView.IsHitTestVisible = true;
        _pendingBounds = null;
        _rawText = "";
        _markdownBlocks = null;
        _workbook = Array.Empty<PreviewTable>();
        _spreadsheet = null;
        _sheetLoad?.Cancel();
        _archiveEntries = Array.Empty<PreviewEntry>();
        _archivePrefix = "";
        _sourceMode = false;
        _folderStats = null;
        _baseMetaText = _modifiedText = "";
        ReadingBody.Children.Clear();
        EntryList.ItemsSource = null;
        TableRows.ItemsSource = null;
        TableRows.ItemTemplate = null;
        TableHeader.Children.Clear();
        TableHeader.ColumnDefinitions.Clear();
        SheetSelector.ItemsSource = null;
        ViewStatus.Text = "";
        EntryEmpty.Visibility = Visibility.Collapsed;
        TableEmpty.Visibility = Visibility.Collapsed;
        PreviewToolbar.Visibility = Visibility.Collapsed;
        foreach (var view in _views) view.Visibility = Visibility.Collapsed;
        ImageSurface.ChangeView(0, 0, 1, true);
        PdfView.ChangeView(0, 0, 1, true);
        TextView.ChangeView(0, 0, null, true);
        ReadingView.ChangeView(0, 0, null, true);
        LoadingRing.IsActive = false;
        LoadingRing.Visibility = Visibility.Collapsed;
    }

    private void ConfigurePresentation(string path)
    {
        foreach (var control in new FrameworkElement[] { SourceButton, WrapButton, ListUpButton, SheetSelector })
            control.Visibility = Visibility.Collapsed;
        SourceButton.Content = "源码";
        WrapButton.Content = "自动换行";
        var kind = _currentKind;
        var width = 600d;
        var height = 340d;
        switch (kind)
        {
            case Kind.Image: case Kind.Pdf: case Kind.OfficeDocument:
                width = 960; height = 720; break;
            case Kind.Html: case Kind.Model: width = WebWidthDip; height = WebHeightDip; break;
            case Kind.Text:
                SourceButton.Visibility = IsMarkdown(path) ? Visibility.Visible : Visibility.Collapsed;
                WrapButton.Visibility = IsMarkdown(path) ? Visibility.Collapsed : Visibility.Visible;
                width = IsReadableText(path) ? 980 : 1160; height = 640; break;
            case Kind.StructuredText:
                WrapButton.Visibility = Path.GetExtension(path).ToLowerInvariant() is ".json" or ".xml" ? Visibility.Visible : Visibility.Collapsed;
                width = 1160; height = 640; break;
            case Kind.OfficeText:
                width = path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? 1200 : 980; height = 640; break;
            case Kind.Archive:
                ListUpButton.Visibility = Visibility.Visible;
                ListUpButton.IsEnabled = false;
                width = 780; height = 520; break;
            case Kind.Folder: width = 720; height = 480; break;
            case Kind.Media:
                width = IsAudio(path) ? 640 : 960; height = IsAudio(path) ? 320 : 640; break;
        }
        PreviewToolbar.Visibility = kind is Kind.Text or Kind.StructuredText or Kind.OfficeText or Kind.Archive
            ? Visibility.Visible : Visibility.Collapsed;
        SetPreviewBounds(width, height);
    }

    private void UpdateCompactHeader()
    {
        if (MetaText == null || TitleText == null || HeaderOpen == null || HeaderClose == null) return;
        var pieces = new[] { _baseMetaText, ViewStatus.Text, FooterText.Text }.Where(s => !string.IsNullOrWhiteSpace(s));
        var details = string.Join(" · ", pieces);
        MetaText.Text = details;
        var width = HeaderBar.ActualWidth;
        var available = width - PreviewToolbar.ActualWidth - HeaderOpen.ActualWidth - HeaderClose.ActualWidth - 208;
        MetaText.Visibility = available >= 96 ? Visibility.Visible : Visibility.Collapsed;
        MetaText.MaxWidth = Math.Max(0, Math.Min(320, available));
        ToolTipService.SetToolTip(MetaText, details + "\n" + _modifiedText);
        ToolTipService.SetToolTip(TitleText, CurrentPath + "\n" + details + "\n" + _modifiedText + "\n" + GetPreviewShortcutHelp());
    }

    private void ShowFolder(string path, int token)
    {
        FallbackTitle.Text = Path.GetFileName(path.TrimEnd('\\', '/'));
        FallbackHint.Text = "正在计算文件夹大小…";
        PreviewToolbar.Visibility = Visibility.Collapsed;
        ShowOnly(FallbackPanel);
        SetPreviewBounds(720, 480);
        _ = LoadFallbackIconAsync(path, token);
        _ = LoadFolderStatsAsync(path, token, _contentCancellation.Token);
    }

    private async Task LoadFolderStatsAsync(string path, int token, CancellationToken cancellation)
    {
        try
        {
            var stats = await Task.Run(() => PreviewDataReader.ReadFolderStats(path, cancellation));
            if (!_isOpen || token != _loadToken) return;
            _folderStats = stats;
            UpdateHeader(path);
            FallbackHint.Text = $"含 {stats.Directories} 个目录和 {stats.Files} 个文件\n按 Enter 或点击“打开”进入文件夹。";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ErrorReporter.Log("FilePreviewWindow.FolderStats", ex);
            if (token == _loadToken) FallbackHint.Text = "无法统计此文件夹（可能没有访问权限）。按 Enter 用资源管理器打开。";
        }
    }

    private void SetPreviewBounds(double width, double height,
        double minWidth = PreviewLayoutPolicy.DefaultMinWidth, double minHeight = PreviewLayoutPolicy.DefaultMinHeight)
    {
        if (_userSized || !_isOpen) return;
        // 窗口已揭示且正在淡入/淡出时合并待应用尺寸；仍在 Cloak 预备期则立即调整到最终尺寸。
        if (_revealed && _previewAnimator.IsBusy) { _pendingBounds = (width, height, minWidth, minHeight); return; }
        var scale = CurrentScale();
        var work = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest).WorkArea;
        var fit = PreviewLayoutPolicy.Fit(width, height, work.Width / scale, work.Height / scale, minWidth, minHeight);
        var pixelWidth = (int)Math.Round(fit.Width * scale);
        var pixelHeight = (int)Math.Round(fit.Height * scale);
        var old = AppWindow.Size;
        var origin = AppWindow.Position;
        var x = Math.Clamp(origin.X + (old.Width - pixelWidth) / 2, work.X, Math.Max(work.X, work.X + work.Width - pixelWidth));
        var y = Math.Clamp(origin.Y + (old.Height - pixelHeight) / 2, work.Y, Math.Max(work.Y, work.Y + work.Height - pixelHeight));
        _automaticWidth = pixelWidth; _automaticHeight = pixelHeight;
        if (pixelWidth != old.Width || pixelHeight != old.Height || x != origin.X || y != origin.Y)
            AppWindow.MoveAndResize(new RectInt32(x, y, pixelWidth, pixelHeight));
    }

    private double MeasureWidth(double preferred)
    {
        var scale = CurrentScale();
        var work = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest).WorkArea;
        return PreviewLayoutPolicy.Fit(preferred, 400, work.Width / scale, work.Height / scale).Width;
    }

    private void UpdateFrameInsets()
    {
        if (ShellRoot.ActualWidth <= 0 || ShellRoot.ActualHeight <= 0) return;
        var scale = CurrentScale();
        var width = AppWindow.Size.Width / scale - ShellRoot.ActualWidth;
        var height = AppWindow.Size.Height / scale - ShellRoot.ActualHeight;
        if (width is >= 0 and <= 48) _frameWidthDip = width;
        if (height is >= 0 and <= 48) _frameHeightDip = height;
    }

    private void FitTextWindow(double preferred)
    {
        UpdateFrameInsets();
        var width = MeasureWidth(preferred);
        TextBody.Measure(new Size(Math.Max(1, width - ChromeWidthDip - _frameWidthDip - 2), double.PositiveInfinity));
        var scrollAllowance = TextBody.TextWrapping == TextWrapping.NoWrap ? 16 : 0;
        SetPreviewBounds(width, TextBody.DesiredSize.Height + ChromeHeightDip + ToolbarHeight + _frameHeightDip + scrollAllowance + 4);
        WrapButton.Content = TextBody.TextWrapping == TextWrapping.Wrap ? "取消换行" : "自动换行";
        if (TextBody.Text.Length == 0) { TextBody.Text = "此文件为空。"; ViewStatus.Text = "空文件"; }
    }

    /// <summary>
    /// 慢速文件（如首次 Office 转换、大模型）兜底：超过 220ms 仍未就绪且已拿到文件路径时，
    /// 平滑淡入加载壳，避免用户误以为空格没有响应；仍处于 pending 选区读取时继续等待，避免闪退小窗。
    /// </summary>
    private async void ScheduleRevealFallback(int version)
    {
        try
        {
            await Task.Delay(220);
            if (!_isOpen || _revealed || _revealScheduled || version != _animationVersion) return;
            if (IsPending) return;
            RevealWhenReady();
        }
        catch { /* ignore */ }
    }

    private void RevealWhenReady()
    {
        if (!_isOpen || _revealed || _revealScheduled) return;
        _revealScheduled = true;
        var version = _animationVersion;
        if (!AnimationsEnabled)
        {
            _revealed = true;
            _revealScheduled = false;
            _previewAnimator.Reset();
            WindowHelper.SetWindowCloak(this, false);
            TryStartMediaPlayback();
            return;
        }
        // 在 Cloak 状态下以 1/255 预备分层表面并等 2 帧完成首帧绘制，再解除 Cloak 并平滑淡入。
        // 1/255 对肉眼几乎不可见但保持窗口可命中，避免首帧白闪与点击穿透。
        _previewAnimator.PrepareReveal(AppWindow.Position.Y, CurrentScale(), initialAlpha: 1);
        WindowHelper.WhenRendered(this, () =>
        {
            if (!_isOpen || _revealed || version != _animationVersion) return;
            _revealed = true;
            _revealScheduled = false;
            WindowHelper.SetWindowCloak(this, false);
            _previewAnimator.PlayReveal();
        }, framesToWait: 2);
    }

    private void UpdateShortcutHints()
    {
        var isPdf = IsPagedPreview;
        HintText.Text = isPdf ? "Esc 关闭 · ← → 翻页"
            : _paths.Count > 1 && ShellRoot.ActualWidth >= 580 ? "Esc 关闭 · ← → 切换" : "空格 / Esc 关闭";
        ToolTipService.SetToolTip(HintText, GetPreviewShortcutHelp());
    }

    private string GetPreviewShortcutHelp()
    {
        var kind = _currentKind;
        var isPaged = IsPagedPreview;
        return "Esc 关闭预览\n空格 关闭预览（正文焦点）\nEnter 用默认程序打开"
            + (isPaged ? "\n← 上一页 / → 下一页" : _paths.Count > 1 ? "\n← → 切换文件" : "")
            + (kind == Kind.Image || isPaged ? "\nCtrl + 滚轮 缩放\n放大后按住鼠标左键拖动画面" : "")
            + (kind == Kind.Model ? "\n左键旋转 · 滚轮缩放 · 右键平移" : "")
            + (kind is Kind.Text or Kind.StructuredText or Kind.OfficeText or Kind.OfficeDocument or Kind.Archive or Kind.Folder or Kind.Pdf or Kind.Html
                ? "\n↑ ↓ / PageUp / PageDown 滚动" : "")
            + "\n按钮、滑条和输入框保留各自的键盘操作。";
    }

    private bool ScrollActiveContent(VirtualKey key)
    {
        ScrollViewer? scroll = ReadingView.Visibility == Visibility.Visible ? ReadingView
            : ImageSurface.Visibility == Visibility.Visible ? ImageSurface
            : ListSurface.Visibility == Visibility.Visible ? FindScrollViewer(EntryList)
            : TableSurface.Visibility == Visibility.Visible ? FindScrollViewer(TableRows) : null;
        if (scroll == null) return false;
        var down = key is VirtualKey.Down or VirtualKey.PageDown;
        var amount = key is VirtualKey.PageUp or VirtualKey.PageDown ? scroll.ViewportHeight * .9 : 60;
        scroll.ChangeView(null, Math.Clamp(scroll.VerticalOffset + (down ? amount : -amount), 0, scroll.ScrollableHeight), null);
        return true;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject node)
    {
        if (node is ScrollViewer scroll) return scroll;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(node, i)) is { } result) return result;
        return null;
    }

    private void ContentHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        FitImageSurface();
        QueueRasterUpgrade();
        if (TitleText != null && HintText != null) UpdateShortcutHints();
    }

    private void FitImageSurface()
    {
        if (ImageSurface.Visibility != Visibility.Visible || _contentSize is not { } size ||
            ContentHost.ActualWidth <= 0 || ContentHost.ActualHeight <= 0) return;
        var fit = Math.Min(ContentHost.ActualWidth / size.Width, ContentHost.ActualHeight / size.Height);
        ImageView.Width = Math.Max(1, size.Width * fit);
        ImageView.Height = Math.Max(1, size.Height * fit);
    }

    private async Task LoadSvgAsync(string path, int token)
    {
        var cancellation = _contentCancellation.Token;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var attributes = await Task.Run(() =>
        {
            using var reader = System.Xml.XmlReader.Create(stream, new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Ignore,
            });
            reader.MoveToContent();
            return (ViewBox: reader.GetAttribute("viewBox"), Width: reader.GetAttribute("width"), Height: reader.GetAttribute("height"));
        }, cancellation);
        if (token != _loadToken) return;
        var width = 300d; var height = 150d;
        var viewBox = attributes.ViewBox?.Split(new[] { ' ', ',', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        if (viewBox is { Length: 4 }
            && double.TryParse(viewBox[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)
            && double.TryParse(viewBox[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h)
            && double.IsFinite(w) && double.IsFinite(h) && w > 0 && h > 0) { width = Math.Clamp(w, 1, 100000); height = Math.Clamp(h, 1, 100000); }
        static double? Length(string? value)
        {
            value = value?.Trim();
            if (value?.EndsWith("px", StringComparison.OrdinalIgnoreCase) == true) value = value[..^2];
            return double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)
                && double.IsFinite(number) && number > 0 ? Math.Clamp(number, 1, 100000) : null;
        }
        if (Length(attributes.Width) is { } nativeWidth && Length(attributes.Height) is { } nativeHeight) { width = nativeWidth; height = nativeHeight; }
        var image = new Microsoft.UI.Xaml.Media.Imaging.SvgImageSource();
        var rasterFit = Math.Min(1, 2048 / Math.Max(width * CurrentScale(), height * CurrentScale()));
        image.RasterizePixelWidth = width * CurrentScale() * rasterFit;
        image.RasterizePixelHeight = height * CurrentScale() * rasterFit;
        image.Opened += (_, _) => OnContentSized(token, path, (int)width, (int)height);
        image.OpenFailed += (_, _) => { if (token == _loadToken) ShowFallback(path, "无法显示此 SVG", "系统无法渲染此矢量图。用默认程序打开以查看。"); };
        ImageView.Source = image;
        ShowOnly(ImageSurface);
        // 使用本次打开的文件流，避免同名 SVG 更新后仍命中 URI 缓存。
        stream.Position = 0;
        using var randomAccess = stream.AsRandomAccessStream();
        await image.SetSourceAsync(randomAccess).AsTask(cancellation);
    }

    private void WrapButton_Click(object sender, RoutedEventArgs e)
    {
        SetTextPresentation(TextBody.TextWrapping != TextWrapping.Wrap, IsReadableText(CurrentPath) && !_sourceMode ? "Segoe UI" : "Cascadia Mono");
        WrapButton.Content = TextBody.TextWrapping == TextWrapping.Wrap ? "取消换行" : "自动换行";
    }

    private async void SourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_markdownBlocks == null) return;
        _sourceMode = !_sourceMode;
        if (_sourceMode)
        {
            SetTextPresentation(true, "Cascadia Mono"); TextBody.Text = _rawText;
            ShowOnly(TextView); WrapButton.Visibility = Visibility.Visible;
            SourceButton.Content = "阅读"; ViewStatus.Text = "Markdown 源码";
        }
        else
        {
            // Yield before constructing the bounded native document, so button input is acknowledged.
            var token = _loadToken;
            await Task.Yield();
            if (token != _loadToken || _markdownBlocks == null) return;
            RenderMarkdown(_markdownBlocks);
        }
    }

    private async Task ShowRawTextAsync(string path, int token, string status)
    {
        var text = await ReadTextAsync(path, _contentCancellation.Token);
        if (token != _loadToken) return;
        if (text == null) { ShowUnsupported(path); return; }
        _rawText = text;
        TextBody.Text = text;
        SetTextPresentation(true, "Cascadia Mono");
        WrapButton.Visibility = Visibility.Visible; PreviewToolbar.Visibility = Visibility.Visible;
        ViewStatus.Text = status; ToolTipService.SetToolTip(ViewStatus, status);
        ShowOnly(TextView); FitTextWindow(1160);
    }

    private void RenderMarkdown(IReadOnlyList<MarkdownPreviewBlock> blocks)
    {
        _markdownBlocks = blocks;
        ReadingBody.Children.Clear();
        foreach (var block in blocks)
        {
            if (block.Kind == "table")
            {
                var lines = block.Text.Split('\n');
                var rows = lines.Take(100).Select(line => line.Trim().Trim('|').Split('|').Take(12).Select(c => c.Trim()).ToArray()).ToArray();
                var panel = new StackPanel();
                var columns = rows.Max(r => r.Length);
                foreach (var (row, index) in rows.Select((r, i) => (r, i)))
                {
                    var grid = new Grid();
                    for (var c = 0; c < columns; c++)
                    {
                        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
                        var cell = new TextBlock { Style = PreviewStyle("PreviewReadingTextStyle"), Text = c < row.Length ? row[c] : "" };
                        if (index == 0) cell.FontWeight = FontWeights.SemiBold;
                        Grid.SetColumn(cell, c); grid.Children.Add(cell);
                    }
                    panel.Children.Add(grid);
                }
                ReadingBody.Children.Add(new ScrollViewer { Style = PreviewStyle("PreviewCodeSurfaceStyle"), Content = panel });
                if (lines.Length > 100) ReadingBody.Children.Add(new TextBlock { Text = "… 表格较长，仅展示前100行；源码中可查看剩余内容。", Style = PreviewStyle("PreviewCaptionStyle") });
                continue;
            }
            var text = new TextBlock { Style = PreviewStyle(block.Kind == "heading" ? $"PreviewHeading{Math.Min(3, block.Level)}Style"
                : block.Kind == "code" ? "PreviewCodeTextStyle" : "PreviewReadingTextStyle") };
            if (block.Kind == "code")
            {
                text.Text = block.Text;
                ReadingBody.Children.Add(new ScrollViewer { Style = PreviewStyle("PreviewCodeSurfaceStyle"), Content = text });
            }
            else if (block.Kind == "rule")
            {
                ReadingBody.Children.Add(new Border { Style = PreviewStyle("PreviewRuleStyle") });
            }
            else
            {
                AddMarkdownInlines(text.Inlines, block.Text);
                if (block.Kind == "quote") ReadingBody.Children.Add(new Border { Style = PreviewStyle("PreviewQuoteStyle"), Child = text });
                else
                {
                    if (block.Kind == "list") text.Style = PreviewStyle($"PreviewListLevel{block.Level}Style");
                    ReadingBody.Children.Add(text);
                }
            }
        }
        if (blocks.Count == 0) ReadingBody.Children.Add(new TextBlock { Text = "此文件为空。", Style = PreviewStyle("PreviewReadingTextStyle") });
        SourceButton.Visibility = Visibility.Visible; SourceButton.Content = "源码"; WrapButton.Visibility = Visibility.Collapsed;
        ViewStatus.Text = "Markdown 阅读";
        ShowOnly(ReadingView);
        var width = MeasureWidth(1040);
        ReadingBody.Measure(new Size(Math.Max(1, width - ChromeWidthDip - _frameWidthDip - 2), double.PositiveInfinity));
        SetPreviewBounds(width, ReadingBody.DesiredSize.Height + ChromeHeightDip + ToolbarHeight + _frameHeightDip + 4);
    }

    private static readonly Regex InlineMarkdown = new(@"(`+)(.+?)\1|\*\*(.+?)\*\*|__(.+?)__|\*([^*\n]+)\*|(?<image>!)?\[([^\]\n]+)\]\(([^)\s]+)\)", RegexOptions.None, TimeSpan.FromMilliseconds(100));
    private static void AddMarkdownInlines(InlineCollection inlines, string source)
    {
        var position = 0;
        foreach (Match match in InlineMarkdown.Matches(source))
        {
            if (match.Index > position) inlines.Add(new Run { Text = source[position..match.Index] });
            if (match.Groups[2].Success) inlines.Add(new Run { Text = match.Groups[2].Value, FontFamily = new FontFamily("Cascadia Mono") });
            else if (match.Groups[3].Success || match.Groups[4].Success)
                inlines.Add(new Bold { Inlines = { new Run { Text = match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value } } });
            else if (match.Groups[5].Success) inlines.Add(new Italic { Inlines = { new Run { Text = match.Groups[5].Value } } });
            else
            {
                var label = match.Groups[6].Value;
                var target = match.Groups[7].Value;
                if (match.Groups["image"].Success) inlines.Add(new Run { Text = $"[图片：{label}]" });
                else if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto")
                    inlines.Add(new Hyperlink { NavigateUri = uri, Inlines = { new Run { Text = label } } });
                else inlines.Add(new Run { Text = label + " (" + target + ")" });
            }
            position = match.Index + match.Length;
        }
        if (position < source.Length) inlines.Add(new Run { Text = source[position..] });
    }

    private void ShowWorkbook(IReadOnlyList<PreviewTable> tables)
    {
        _workbook = tables;
        PreviewToolbar.Visibility = Visibility.Visible;
        SheetSelector.Visibility = tables.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        SheetSelector.ItemsSource = tables.Select(t => t.Name).ToArray();
        if (tables.Count == 0) { ShowFallback(CurrentPath, "没有可显示的工作表", "用默认程序打开以查看完整文档。"); return; }
        SheetSelector.SelectedIndex = 0;
        if (TableRows.ItemsSource == null) ShowTable(tables[0]);
    }

    private void ShowSpreadsheet(OfficeTextExtractor.WorkbookPreview workbook, PreviewTable? first)
    {
        if (first == null)
        {
            ShowFallback(CurrentPath, "没有可显示的工作表", "用默认程序打开以查看完整文档。");
            return;
        }
        PreviewToolbar.Visibility = Visibility.Visible;
        SheetSelector.Visibility = workbook.Sheets.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        SheetSelector.ItemsSource = workbook.Sheets.Select(sheet => sheet.Name).ToArray();
        SheetSelector.SelectedIndex = 0;
        _spreadsheet = workbook;
        ShowTable(first);
    }

    private async void SheetSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var sheetIndex = SheetSelector.SelectedIndex;
        if (sheetIndex < 0) return;
        if (_spreadsheet is not { } workbook)
        {
            if (sheetIndex < _workbook.Count) ShowTable(_workbook[sheetIndex]);
            return;
        }
        if (sheetIndex >= workbook.Sheets.Count) return;

        _sheetLoad?.Cancel();
        using var load = CancellationTokenSource.CreateLinkedTokenSource(_contentCancellation.Token);
        _sheetLoad = load;
        try
        {
            var table = await Task.Run(() => workbook.ReadSheet(sheetIndex, load.Token), load.Token);
            if (!load.IsCancellationRequested) ShowTable(table);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (load.IsCancellationRequested) return;
            ErrorReporter.Log("FilePreviewWindow.ReadSheet", ex);
            ShowTable(new PreviewTable(workbook.Sheets[sheetIndex].Name, Array.Empty<string[]>()));
            ViewStatus.Text = "无法读取此工作表";
        }
        finally
        {
            if (_sheetLoad == load) _sheetLoad = null;
        }
    }

    public sealed record TableRow(string[] Cells, string[] Details);
    private void ShowTable(PreviewTable table)
    {
        var count = Math.Clamp(table.Rows.Count == 0 ? 1 : table.Rows.Max(r => r.Length), 1, PreviewDataReader.MaxColumns);
        var widths = Enumerable.Range(0, count).Select(c => Math.Clamp(table.Rows.Take(40).Select(r => c < r.Length ? r[c].Length : 0).DefaultIfEmpty(0).Max() * 8 + 24, 100, 260)).ToArray();
        TableHeader.Children.Clear(); TableHeader.ColumnDefinitions.Clear();
        var template = new StringBuilder("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Grid Height='32'><Grid.ColumnDefinitions>");
        foreach (var width in widths) template.Append($"<ColumnDefinition Width='{width}'/>");
        template.Append("</Grid.ColumnDefinitions>");
        for (var c = 0; c < count; c++)
        {
            TableHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[c]) });
            var header = new TextBlock { Text = ColumnName(c), Style = PreviewStyle("PreviewTableCellStyle") };
            Grid.SetColumn(header, c); TableHeader.Children.Add(header);
            template.Append($"<TextBlock Grid.Column='{c}' Style='{{StaticResource PreviewTableCellStyle}}' Text='{{Binding Cells[{c}]}}' ToolTipService.ToolTip='{{Binding Details[{c}]}}'/>");
        }
        template.Append("</Grid></DataTemplate>");
        TableGrid.Width = widths.Sum() + 24;
        TableRows.ItemTemplate = (DataTemplate)XamlReader.Load(template.ToString());
        static string Limit(string value, int length) => value.Length > length ? value[..length] + "…" : value;
        TableRows.ItemsSource = table.Rows.Select(row =>
        {
            var values = Enumerable.Range(0, count).Select(c => c < row.Length ? row[c] : "").ToArray();
            return new TableRow(values.Select(v => Limit(v, 512).Replace("\r", "").Replace("\n", " ↵ ")).ToArray(), values.Select(v => Limit(v, 2048)).ToArray());
        }).ToArray();
        TableEmpty.Visibility = table.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TableHeader.Visibility = table.Rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ViewStatus.Text = $"{table.Name} · {table.Rows.Count} 行 × {(table.Rows.Count == 0 ? 0 : count)} 列" + (table.Truncated ? " · 仅显示前一部分" : "");
        ToolTipService.SetToolTip(ViewStatus, ViewStatus.Text + "\n显示单元格已有值，不计算公式或还原格式。");
        ShowOnly(TableSurface);
        SetPreviewBounds(Math.Clamp(TableGrid.Width + ChromeWidthDip + _frameWidthDip, 760, 1480), PreviewLayoutPolicy.ListHeight(table.Rows.Count, ChromeHeightDip + ToolbarHeight + _frameHeightDip));
        EntryEmpty.Visibility = Visibility.Collapsed;
    }

    private static string ColumnName(int index)
    {
        var name = "";
        for (var value = index + 1; value > 0; value = (value - 1) / 26) name = (char)('A' + (value - 1) % 26) + name;
        return name;
    }

    private async Task LoadArchiveAsync(string path, int token)
    {
        var cancellation = _contentCancellation.Token;
        var entries = await Task.Run(() => PreviewDataReader.ReadZip(path, cancellation), cancellation);
        if (token != _loadToken) return;
        _archiveEntries = entries;
        _archivePrefix = "";
        ShowArchiveLevel();
    }

    private void ShowArchiveLevel()
    {
        var rows = _archiveEntries.Where(e => e.Path.StartsWith(_archivePrefix, StringComparison.Ordinal)
            && !e.Path[_archivePrefix.Length..].TrimEnd('/').Contains('/')).ToArray();
        ShowEntryRows(rows, _archivePrefix.Length == 0 ? "压缩包" : _archivePrefix, _archiveEntries.Count >= PreviewDataReader.MaxEntries);
        ListUpButton.Visibility = _archivePrefix.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ListUpButton.IsEnabled = _archivePrefix.Length > 0;
    }

    private void ShowEntryRows(IReadOnlyList<PreviewEntry> entries, string name, bool limited)
    {
        EntryList.ItemsSource = entries;
        EntryEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ViewStatus.Text = $"{name} · {entries.Count} 项" + (limited ? " · 仅显示前一部分" : "");
        ToolTipService.SetToolTip(ViewStatus, ViewStatus.Text + "\n点击文件夹查看内容；预览不会解压或执行文件。");
        ShowOnly(ListSurface);
        SetPreviewBounds(780, PreviewLayoutPolicy.ListHeight(entries.Count, ChromeHeightDip + ToolbarHeight + _frameHeightDip));
    }

    private void EntryList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not PreviewEntry { IsDirectory: true } entry) return;
        _archivePrefix = entry.Path;
        ShowArchiveLevel();
    }

    private void ListUpButton_Click(object sender, RoutedEventArgs e)
    {
        var parent = _archivePrefix.TrimEnd('/');
        var slash = parent.LastIndexOf('/');
        _archivePrefix = slash < 0 ? "" : parent[..(slash + 1)];
        ShowArchiveLevel();
    }
}

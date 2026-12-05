using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using WinTools.Services;

namespace WinTools;

public sealed partial class FilePreviewWindow
{
    private async Task LoadPsdPreviewAsync(string path, int token, CancellationToken cancellation)
    {
        using var file = await Task.Run(
            () => File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), cancellation);
        var info = await Task.Run(() => DesignPreviewReader.ReadPsdInfo(file, cancellation), cancellation);
        if (token != _loadToken) return;
        var hasThumbnail = false;
        if (info?.Thumbnail is { } jpeg)
        {
            try
            {
                using var data = new MemoryStream(jpeg, writable: false);
                using var stream = data.AsRandomAccessStream();
                var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.JpegDecoderId, stream).AsTask(cancellation);
                if (decoder.PixelWidth is > 0 and <= 2048 && decoder.PixelHeight is > 0 and <= 2048)
                {
                    stream.Seek(0);
                    var bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(stream).AsTask(cancellation);
                    if (token != _loadToken) return;
                    ImageView.Source = bitmap;
                    ViewStatus.Text = "PSD 内嵌缩略图";
                    ShowOnly(ImageSurface);
                    OnContentSized(token, path, info.Width, info.Height);
                    hasThumbnail = true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ErrorReporter.Log("FilePreviewWindow.PsdThumbnail", ex);
            }
        }
        if (info != null)
        {
            try
            {
                if (hasThumbnail && info.CompositeOffset >= 0)
                {
                    var presented = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    WindowHelper.WhenRendered(this, () => presented.TrySetResult());
                    await presented.Task.WaitAsync(cancellation);
                }
                var composite = await Task.Run(() => DesignPreviewReader.ReadPsdComposite(file, info, cancellation), cancellation);
                if (token != _loadToken) return;
                if (composite != null && (ImageView.Source is not BitmapImage thumbnail ||
                    Math.Max(composite.Width, composite.Height) > Math.Max(thumbnail.PixelWidth, thumbnail.PixelHeight)))
                {
                    using var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, composite.Width, composite.Height,
                        BitmapAlphaMode.Premultiplied);
                    bitmap.CopyFromBuffer(composite.Pixels.AsBuffer());
                    var source = new SoftwareBitmapSource();
                    await source.SetBitmapAsync(bitmap).AsTask(cancellation);
                    if (token != _loadToken) return;
                    ImageView.Source = source;
                    ViewStatus.Text = "PSD 合成预览";
                    if (hasThumbnail) UpdateCompactHeader();
                    else
                    {
                        ShowOnly(ImageSurface);
                        OnContentSized(token, path, info.Width, info.Height);
                    }
                    return;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ErrorReporter.Log("FilePreviewWindow.PsdComposite", ex);
            }
        }
        if (!hasThumbnail && token == _loadToken)
            ShowFallback(path, "没有可用的 PSD 预览", "保存时可启用“最大化兼容性”以写入合成图，也可按 Enter 用默认程序打开。");
    }

    private async Task LoadIllustratorPreviewAsync(string path, int token, CancellationToken cancellation)
    {
        var hasPdfHeader = await Task.Run(() =>
        {
            cancellation.ThrowIfCancellationRequested();
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return DesignPreviewReader.HasPdfHeader(file);
        }, cancellation);
        if (token != _loadToken) return;
        if (hasPdfHeader)
            await LoadPdfAsync(path, token);
        else
            ShowFallback(path, "没有可用的 Illustrator 预览", "在 Illustrator 中启用“创建 PDF 兼容文件”后保存，或按 Enter 用默认程序打开。");
    }
}

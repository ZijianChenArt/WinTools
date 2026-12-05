using System;
using System.IO;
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
        var jpeg = await Task.Run(() =>
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return DesignPreviewReader.ReadPsdThumbnail(file, cancellation);
        }, cancellation);
        if (token != _loadToken) return;
        if (jpeg != null)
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
                    OnContentSized(token, path, bitmap.PixelWidth, bitmap.PixelHeight);
                    return;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ErrorReporter.Log("FilePreviewWindow.PsdThumbnail", ex);
            }
        }
        if (token == _loadToken)
            ShowFallback(path, "没有可用的 PSD 缩略图", "此文件未包含可读取的内嵌预览。按 Enter 用默认程序打开。");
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

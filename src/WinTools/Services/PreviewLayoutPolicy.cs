using System;

namespace WinTools.Services;

/// <summary>All sizes are DIP, including chrome. Small screens always override preferred minimums.</summary>
internal static class PreviewLayoutPolicy
{
    internal static (double Width, double Height) Fit(double width, double height, double workWidth, double workHeight)
    {
        var maxWidth = Math.Max(1, Math.Min(1100, Math.Min(workWidth - 32, workWidth * .85)));
        var maxHeight = Math.Max(1, Math.Min(760, Math.Min(workHeight - 32, workHeight * .82)));
        return (Math.Clamp(width, Math.Min(600, maxWidth), maxWidth),
            Math.Clamp(height, Math.Min(400, maxHeight), maxHeight));
    }

    internal static (double Width, double Height) FitContent(double width, double height, double chromeWidth,
        double chromeHeight, double workWidth, double workHeight, bool upscale)
    {
        var limit = Fit(double.PositiveInfinity, double.PositiveInfinity, workWidth, workHeight);
        var fit = Math.Min(Math.Max(1, limit.Width - chromeWidth) / width,
            Math.Max(1, limit.Height - chromeHeight) / height);
        if (!upscale) fit = Math.Min(1, fit);
        return Fit(width * fit + chromeWidth, height * fit + chromeHeight, workWidth, workHeight);
    }

    internal static double ListHeight(int rows, double chrome = 44) => chrome + 40 + Math.Clamp(rows, 1, 12) * 32;
}

using System;

namespace WinTools.Services;

/// <summary>All sizes are DIP, including chrome. Small screens always override preferred minimums.</summary>
internal static class PreviewLayoutPolicy
{
    internal const double ScreenRatio = 0.94;
    internal const double ScreenMargin = 32;
    internal const double DefaultMinWidth = 600;
    internal const double DefaultMinHeight = 400;
    internal const double MediaMinWidth = 360;
    internal const double MediaMinHeight = 300;
    internal const double DocumentMinWidth = 780;

    internal static (double Width, double Height) MaxBounds(double workWidth, double workHeight) => (
        Math.Max(1, Math.Min(workWidth - ScreenMargin, workWidth * ScreenRatio)),
        Math.Max(1, Math.Min(workHeight - ScreenMargin, workHeight * ScreenRatio)));

    internal static (double Width, double Height) Fit(double width, double height, double workWidth, double workHeight,
        double minWidth = DefaultMinWidth, double minHeight = DefaultMinHeight)
    {
        var (maxWidth, maxHeight) = MaxBounds(workWidth, workHeight);
        return (Math.Clamp(width, Math.Min(minWidth, maxWidth), maxWidth),
            Math.Clamp(height, Math.Min(minHeight, maxHeight), maxHeight));
    }

    internal static (double Width, double Height) FitContent(double width, double height, double chromeWidth,
        double chromeHeight, double workWidth, double workHeight, bool upscale, bool tightAspect = false,
        double? minWidth = null, double? minHeight = null)
    {
        var (maxWidth, maxHeight) = MaxBounds(workWidth, workHeight);
        var fit = Math.Min(Math.Max(1, maxWidth - chromeWidth) / width,
            Math.Max(1, maxHeight - chromeHeight) / height);
        if (!upscale) fit = Math.Min(1, fit);
        var effectiveMinWidth = minWidth ?? (tightAspect ? MediaMinWidth : DefaultMinWidth);
        var effectiveMinHeight = minHeight ?? (tightAspect ? MediaMinHeight : DefaultMinHeight);
        return Fit(width * fit + chromeWidth, height * fit + chromeHeight, workWidth, workHeight,
            effectiveMinWidth, effectiveMinHeight);
    }

    internal static double ListHeight(int rows, double chrome = 44) => chrome + 40 + Math.Clamp(rows, 1, 22) * 32;
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace WinTools.Services;

internal static class TaskbarStripPlacement
{
    internal static int QuotaPreferredLeft(int left, int right, int width, int margin,
        bool centered, bool buttonsFloating, int? buttonRight)
    {
        if (!buttonsFloating && buttonRight is int edge) return edge + margin;
        return centered ? left + (right - left - width) / 2 : left + margin;
    }

    // 将系统图标和任务栏内的按钮作为障碍，选择最接近首选位置的完整空隙。
    internal static bool TryFind(int left, int right, IEnumerable<(int Left, int Right)> occupied,
        int width, int preferredLeft, int margin, out int x)
    {
        x = 0;
        if (width <= 0) return false;
        var cursor = left;
        var best = int.MaxValue;
        var found = false;
        foreach (var block in occupied.OrderBy(b => b.Left).Append((Left: right, Right: right)))
        {
            var gapEnd = Math.Clamp(block.Left, left, right) - margin - width;
            var gapStart = cursor + margin;
            if (gapEnd >= gapStart)
            {
                var candidate = Math.Clamp(preferredLeft, gapStart, gapEnd);
                var distance = Math.Abs(candidate - preferredLeft);
                if (distance < best) { x = candidate; best = distance; found = true; }
            }
            cursor = Math.Max(cursor, Math.Clamp(block.Right, left, right));
        }
        return found;
    }

    internal static bool SameClusters((int Left, int Right)[]? a, (int Left, int Right)[]? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
            if (a[i].Left != b[i].Left || a[i].Right != b[i].Right) return false;
        return true;
    }

    /// <summary>任务栏图标簇稳定后逐步拉长 UIA 扫描间隔，减少空闲跨进程遍历。</summary>
    internal static int NextScanIntervalSeconds(int stableScans) => stableScans switch
    {
        <= 0 => 3,
        1 => 6,
        2 => 12,
        _ => 20,
    };
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace WinTools.Services;

/// <summary>
/// 桌面上的**系统虚拟图标**（此电脑 / 回收站 / 网络 / 控制面板）。
/// </summary>
/// <remarks>
/// 这些项目在桌面文件夹里**没有对应文件**，是 Shell 命名空间里的虚拟对象，所以枚举目录
/// 一个也看不到。以前它们靠系统桌面图标显示，和卡片井水不犯河水；桌面分区把「显示桌面图标」
/// 整体关掉之后，不把它们补进卡片，用户就再也点不到「此电脑」和「回收站」了
/// （2026-09-07 用户反馈）。
/// <para>
/// 表示方式沿用 Shell 的解析名 <c>::{CLSID}</c>，直接当成卡片项的 Path 用：
/// 显示名和图标都通过 PIDL 找 Shell 要，打开则交给 <c>explorer.exe shell:::{CLSID}</c>。
/// </para>
/// </remarks>
internal static class DesktopShellItems
{
    /// <summary>桌面系统图标的显示与否记在这里：值为 1 表示用户在「个性化 → 主题 → 桌面图标设置」里关掉了它。</summary>
    private const string HideDesktopIconsKey =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";

    /// <summary>CLSID → 取不到 Shell 显示名时的兜底中文名。</summary>
    private static readonly (string Clsid, string Fallback)[] Known =
    {
        ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "此电脑"),
        ("{645FF040-5081-101B-9F08-00AA002F954E}", "回收站"),
        ("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", "网络"),
        ("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", "控制面板"),
    };

    /// <summary>判断一个卡片项的 Path 是不是系统虚拟图标。</summary>
    public static bool IsShellItem(string? path) =>
        !string.IsNullOrEmpty(path) && path.StartsWith("::{", StringComparison.Ordinal);

    /// <summary>当前桌面上**启用了**的系统图标，返回 (解析名, 显示名)。</summary>
    public static List<(string ParsingName, string DisplayName)> EnumerateVisible()
    {
        var result = new List<(string, string)>();
        RegistryKey? key = null;
        try { key = Registry.CurrentUser.OpenSubKey(HideDesktopIconsKey); }
        catch (Exception ex) { ErrorReporter.Log("DesktopShellItems.OpenKey", ex); }

        try
        {
            foreach (var (clsid, fallback) in Known)
            {
                // 键不存在 = 用户没动过 = 按系统默认显示；值为 1 才是明确隐藏。
                if (key?.GetValue(clsid) is int hidden && hidden != 0) continue;

                var parsingName = "::" + clsid;
                result.Add((parsingName, GetDisplayName(parsingName) ?? fallback));
            }
        }
        finally { key?.Dispose(); }

        return result;
    }

    /// <summary>向 Shell 要显示名（跟随系统语言，用户改过名也能拿到）。</summary>
    public static string? GetDisplayName(string parsingName)
    {
        var pidl = IntPtr.Zero;
        try
        {
            if (SHParseDisplayName(parsingName, IntPtr.Zero, out pidl, 0, out _) != 0 || pidl == IntPtr.Zero)
                return null;

            var info = new SHFILEINFO();
            var result = SHGetFileInfo(pidl, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
                SHGFI_PIDL | SHGFI_DISPLAYNAME);
            return result == IntPtr.Zero ? null : info.szDisplayName;
        }
        catch (Exception ex)
        {
            ErrorReporter.Log($"DesktopShellItems.GetDisplayName({parsingName})", ex);
            return null;
        }
        finally
        {
            if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
        }
    }

    private static readonly object IconLock = new();
    private const string RecycleBinClsid = "{645FF040-5081-101B-9F08-00AA002F954E}";

    /// <summary>取系统图标句柄。调用方负责 <c>DestroyIcon</c>（走 CardItem 里那套 PNG 转换）。</summary>
    /// <remarks>
    /// 三条路按顺序试，并用锁串行化防止多条 STA 线程并发访问共享系统图像列表时偶发失败：
    /// 1. <c>SHGFI_PIDL | SHGFI_ICON</c> 直接要句柄；
    /// 2. <c>SHGFI_PIDL | SHGFI_SYSICONINDEX</c> + <c>ImageList_GetIcon</c>；
    /// 3. 读取注册表 <c>Explorer\CLSID\{CLSID}\DefaultIcon</c> / <c>HKCR\CLSID\{CLSID}\DefaultIcon</c>
    ///    并用 <c>ExtractIconEx</c> 提取系统真实注册图标（回收站按空/满区分，绝不使用错误的库存图标）。
    /// </remarks>
    public static IntPtr GetIconHandle(string parsingName)
    {
        lock (IconLock)
        {
            var pidl = IntPtr.Zero;
            try
            {
                if (SHParseDisplayName(parsingName, IntPtr.Zero, out pidl, 0, out _) == 0 && pidl != IntPtr.Zero)
                {
                    var info = new SHFILEINFO();
                    var result = SHGetFileInfo(pidl, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
                        SHGFI_PIDL | SHGFI_ICON | SHGFI_LARGEICON);
                    if (result != IntPtr.Zero && info.hIcon != IntPtr.Zero)
                        return info.hIcon;

                    // 直接取失败，改从系统图像列表取。
                    var indexInfo = new SHFILEINFO();
                    var imageList = SHGetFileInfo(pidl, 0, ref indexInfo, (uint)Marshal.SizeOf<SHFILEINFO>(),
                        SHGFI_PIDL | SHGFI_SYSICONINDEX | SHGFI_LARGEICON);
                    if (imageList != IntPtr.Zero)
                    {
                        var handle = ImageList_GetIcon(imageList, indexInfo.iIcon, ILD_TRANSPARENT);
                        if (handle != IntPtr.Zero)
                            return handle;
                    }
                }

                // Shell PIDL / 系统图像列表在启动并发期偶发返回空，回退到注册表 DefaultIcon 直接提取。
                var registered = TryGetRegisteredIconHandle(parsingName);
                if (registered != IntPtr.Zero)
                    return registered;

                ErrorReporter.Log($"DesktopShellItems.GetIconHandle({parsingName})",
                    new InvalidOperationException("三条路径都没取到图标，卡片将只显示文字"));
                return IntPtr.Zero;
            }
            catch (Exception ex)
            {
                ErrorReporter.Log($"DesktopShellItems.GetIconHandle({parsingName})", ex);
                return IntPtr.Zero;
            }
            finally
            {
                if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
            }
        }
    }

    private static IntPtr TryGetRegisteredIconHandle(string parsingName)
    {
        if (!IsShellItem(parsingName)) return IntPtr.Zero;
        var clsid = parsingName[2..];
        var valueName = string.Equals(clsid, RecycleBinClsid, StringComparison.OrdinalIgnoreCase)
            ? (IsRecycleBinFull() ? "full" : "empty")
            : "";

        foreach (var location in new[]
        {
            ReadDefaultIconLocation(Registry.CurrentUser, $@"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{clsid}\DefaultIcon", valueName),
            ReadDefaultIconLocation(Registry.ClassesRoot, $@"CLSID\{clsid}\DefaultIcon", valueName),
        })
        {
            if (string.IsNullOrWhiteSpace(location)) continue;
            var handle = ExtractFromLocation(location);
            if (handle != IntPtr.Zero) return handle;
        }
        return IntPtr.Zero;
    }

    private static string? ReadDefaultIconLocation(RegistryKey root, string subKey, string preferredValueName)
    {
        try
        {
            using var key = root.OpenSubKey(subKey);
            if (key == null) return null;
            if (!string.IsNullOrEmpty(preferredValueName) && key.GetValue(preferredValueName) is string specific && !string.IsNullOrWhiteSpace(specific))
                return specific;
            return key.GetValue(null) as string;
        }
        catch { return null; }
    }

    private static IntPtr ExtractFromLocation(string location)
    {
        var raw = location.Trim();
        var iconIndex = 0;
        var comma = raw.LastIndexOf(',');
        if (comma >= 0)
        {
            _ = int.TryParse(raw[(comma + 1)..].Trim(), out iconIndex);
            raw = raw[..comma];
        }
        var path = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
        if (string.IsNullOrWhiteSpace(path)) return IntPtr.Zero;
        var large = new IntPtr[1];
        var count = ExtractIconEx(path, iconIndex, large, null, 1);
        return count > 0 ? large[0] : IntPtr.Zero;
    }

    private static bool IsRecycleBinFull()
    {
        try
        {
            var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBin(null, ref info) == 0 && info.i64NumItems > 0;
        }
        catch { return false; }
    }

    /// <summary>打开系统图标对应的位置。</summary>
    /// <remarks>
    /// 走 <c>explorer.exe shell:::{CLSID}</c>。直接把 <c>::{CLSID}</c> 丢给 ShellExecute
    /// 在部分系统上会失败，交给 explorer 解析最稳。
    /// </remarks>
    public static bool Open(string parsingName)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "shell:" + parsingName,
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex)
        {
            ErrorReporter.Log($"DesktopShellItems.Open({parsingName})", ex);
            return false;
        }
    }

    #region interop

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_DISPLAYNAME = 0x000000200;
    private const uint SHGFI_PIDL = 0x000000008;
    private const uint SHGFI_SYSICONINDEX = 0x000004000;
    private const uint ILD_TRANSPARENT = 0x00000001;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        string name, IntPtr bindingContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        IntPtr pidl, uint fileAttributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("comctl32.dll")]
    private static extern IntPtr ImageList_GetIcon(IntPtr imageList, int index, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(
        string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    #endregion
}

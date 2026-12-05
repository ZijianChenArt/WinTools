using System.Collections.Generic;

namespace WinTools;

public sealed class DesktopZone
{
    public string Name { get; set; } = "";
    public List<string> Keywords { get; set; } = new();
    public List<string> Items { get; set; } = new();

    public static List<DesktopZone> CreateDefaults() =>
    [
        new() { Name = "文件夹与文件", Keywords = ["文件夹", ".zip", ".pdf"] },
        new() { Name = "设计与创作", Keywords = ["Fusion"] },
        new() { Name = "三维与引擎" },
        new() { Name = "办公与沟通", Keywords = ["微信"] },
        new() { Name = "开发与 AI" },
        new() { Name = "影音与娱乐" },
        new() { Name = "网络与远程" },
        new() { Name = "其他" },
        new() { Name = "游戏", Keywords = ["steam://"] }
    ];
}

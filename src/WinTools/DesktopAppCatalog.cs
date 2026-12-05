using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WinTools;

/// <summary>常见 Windows 软件的中英文名称及快捷方式别名。</summary>
internal static class DesktopAppCatalog
{
    private static readonly Regex ShortcutSuffix = new(
        @"\s*[-–—]\s*(?:快捷方式|Shortcut)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ReleaseSuffix = new(
        @"[\s_-]+(?:v?\d+(?:\.\d+)*(?:[\s_-]*(?:LTS|Beta|Preview))?|\(?(?:x86|x64|ARM64|32[ -]bit|64[ -]bit)\)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Dictionary<string, string> ZonesByName = CreateIndex();

    internal static string? FindZone(string name)
    {
        name = ShortcutSuffix.Replace(name.Trim(), "");
        while (true)
        {
            if (ZonesByName.TryGetValue(name, out var zone)) return zone;
            var suffix = ReleaseSuffix.Match(name);
            if (!suffix.Success) return null;
            name = name[..suffix.Index];
        }
    }

    private static Dictionary<string, string> CreateIndex()
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        Add("设计与创作",
            "Affinity Photo", "Affinity Designer", "Affinity Publisher", "Clip Studio Paint", "Krita",
            "GIMP", "Inkscape", "Paint.NET", "Photopea", "Pixlr",
            "Canva", "稿定设计", "创客贴", "美图秀秀", "醒图",
            "Pixso", "即时设计", "MasterGo", "Axure RP", "Adobe Creative Cloud",
            "PhotoScape X", "ACDSee", "FastStone Image Viewer", "IrfanView", "XnView MP",
            "PureRef", "Capture One", "darktable", "RawTherapee", "ON1 Photo RAW",
            "DxO PhotoLab", "Topaz Photo AI", "Topaz Gigapixel", "Upscayl", "Cavalry",
            "Moho", "Toon Boom Harmony", "Storyboard Pro", "OpenToonz", "Synfig Studio",
            "Scribus", "QuarkXPress", "Kdenlive", "Shotcut", "OpenShot Video Editor",
            "Filmora", "万兴喵影", "快影", "必剪", "剪映专业版",
            "HitFilm", "CyberLink PowerDirector", "威力导演", "Camtasia", "ScreenToGif",
            "ShareX", "Audacity", "REAPER", "FL Studio", "Ableton Live",
            "Cubase", "Nuendo", "Studio One", "Pro Tools", "Cakewalk",
            "Bitwig Studio", "BandLab", "Suno", "Udio", "即梦AI",
            "即梦 AI", "可灵AI", "可灵 AI", "Kling AI", "Runway",
            "Midjourney", "Pika", "Leonardo.Ai", "Stable Diffusion", "Fooocus",
            "InvokeAI", "Luma Dream Machine", "Adobe Firefly", "Google Flow", "Hugin",
            "PTGui");

        Add("三维与引擎",
            "Autodesk 3ds Max", "Autodesk Maya", "Autodesk Fusion", "Fusion 360", "Autodesk Inventor",
            "Autodesk Revit", "AutoCAD", "SOLIDWORKS", "FreeCAD", "Creo Parametric",
            "Siemens NX", "CATIA", "Rhino 3D", "Rhinoceros", "Shapr3D",
            "Plasticity", "ZWCAD", "中望CAD", "浩辰CAD", "CAXA CAD",
            "SOLID EDGE", "Vectorworks", "Archicad", "Navisworks", "Godot Engine",
            "Godot", "GameMaker", "RPG Maker", "Construct 3", "Defold",
            "Cocos Creator", "Roblox Studio", "Twinmotion", "Lumion", "Enscape",
            "D5 Render", "D5 渲染器", "V-Ray", "Corona Renderer", "Marmoset Toolbag",
            "Quixel Bridge", "Megascans Bridge", "Metashape", "RealityCapture", "Meshroom",
            "CloudCompare", "MeshLab", "3DCoat", "Sculptris", "MagicaVoxel",
            "Blockbench", "Tinkercad", "UltiMaker Cura", "PrusaSlicer", "OrcaSlicer",
            "Bambu Studio", "Creality Print", "CHITUBOX", "Lychee Slicer", "Simplify3D",
            "Resolume Arena", "Resolume Avenue", "MadMapper", "vvvv", "Notch Builder",
            "Maxon App");

        Add("办公与沟通",
            "WPS", "WPS文字", "WPS表格", "WPS演示", "WPS PDF",
            "金山文档", "石墨文档", "腾讯文档", "腾讯乐享", "QQ",
            "QQ NT", "TIM", "QQ邮箱", "WeCom", "Lark",
            "DingTalk", "VooV Meeting", "Webex", "Cisco Webex", "Skype",
            "Slack", "Discord", "Telegram", "Signal", "WhatsApp",
            "LINE", "Element", "Mattermost", "Zulip", "Microsoft Loop",
            "Microsoft Visio", "Microsoft Project", "Visio", "Project", "LibreOffice",
            "ONLYOFFICE", "OpenOffice", "永中Office", "福昕PDF阅读器", "Foxit PDF Reader",
            "Foxit PDF Editor", "PDF-XChange Editor", "SumatraPDF", "UPDF", "万兴PDF",
            "知云文献翻译", "CAJViewer", "CAJ云阅读", "Zotero", "EndNote",
            "Mendeley", "Citavi", "JabRef", "Notion", "Notion Calendar",
            "Obsidian", "Logseq", "Joplin", "Evernote", "印象笔记",
            "有道云笔记", "语雀", "幕布", "思源笔记", "Typora",
            "MarkText", "XMind", "亿图图示", "EdrawMax", "MindManager",
            "draw.io", "diagrams.net", "Microsoft Whiteboard", "Todoist", "TickTick",
            "滴答清单", "Microsoft To Do", "Trello", "Asana", "ClickUp",
            "Thunderbird", "网易邮箱大师", "Foxmail", "eM Client", "Mailbird",
            "欧路词典", "网易有道词典", "金山词霸", "DeepL", "Wolfram Mathematica",
            "MATLAB", "SPSS", "Stata", "OriginPro", "GraphPad Prism",
            "GeoGebra");

        Add("开发与 AI",
            "Visual Studio Code", "Microsoft Visual Studio Code", "VS Code", "VSCodium", "Code - Insiders",
            "Zed", "Sublime Text", "Notepad++", "Notepad3", "EmEditor",
            "UltraEdit", "JetBrains Toolbox", "IntelliJ IDEA", "PyCharm", "WebStorm",
            "Rider", "CLion", "DataGrip", "PhpStorm", "GoLand",
            "RustRover", "Android Studio", "Eclipse IDE", "Apache NetBeans", "Dev-C++",
            "Code::Blocks", "Arduino IDE", "PlatformIO", "Lazarus", "GitHub Desktop",
            "GitKraken", "Sourcetree", "Fork", "TortoiseGit", "TortoiseSVN",
            "Beyond Compare", "WinMerge", "Meld", "Docker Desktop", "Podman Desktop",
            "Rancher Desktop", "Windows Terminal", "PowerShell", "Ubuntu", "Debian",
            "Kali Linux", "Miniconda", "Anaconda Navigator", "JupyterLab", "RStudio",
            "Positron", "Node.js", "Postman", "Insomnia", "Bruno",
            "Apifox", "Hoppscotch", "DBeaver", "Navicat", "MySQL Workbench",
            "SQL Server Management Studio", "Azure Data Studio", "MongoDB Compass", "pgAdmin", "HeidiSQL",
            "SQLiteStudio", "DB Browser for SQLite", "Redis Insight", "Windows Subsystem for Linux", "Claude Code",
            "Claude Desktop", "Google Antigravity", "Amazon Q Developer", "GitHub Copilot CLI", "Continue Dev",
            "Cline", "Roo Code", "Aider", "Warp", "Zhipu Qingyan",
            "智谱清言", "Kimi 智能助手", "腾讯元宝电脑版", "百度文心", "阿里千问",
            "千问", "通义千问", "百小应", "讯飞星火", "秘塔AI搜索",
            "纳米AI搜索", "海螺问问", "MiniMax", "Msty", "GPT4All",
            "Jan AI", "Open WebUI", "OpenRouter", "LobeChat", "LobeHub",
            "Anything LLM", "Dify", "Coze", "扣子", "扣子空间",
            "n8n", "Flowise", "Langflow");

        Add("影音与娱乐",
            "Mozilla Firefox", "Firefox", "Waterfox", "LibreWolf", "Brave",
            "Brave Browser", "Opera", "Opera GX", "Vivaldi", "Arc Browser",
            "Zen Browser", "Tor Browser", "Chromium", "QQ浏览器", "QQ 浏览器",
            "搜狗高速浏览器", "360安全浏览器", "360极速浏览器", "360极速浏览器X", "百分浏览器",
            "Cent Browser", "Yandex Browser", "UC浏览器", "星愿浏览器", "VLC",
            "VLC media player", "MPC-HC", "MPC-BE", "mpv", "KMPlayer",
            "GOM Player", "Kodi", "Plex", "Jellyfin Media Player", "Emby Theater",
            "QQ影音", "暴风影音", "爱奇艺", "腾讯视频", "优酷",
            "哔哩哔哩", "Bilibili", "芒果TV", "抖音", "快手",
            "斗鱼直播", "虎牙直播", "Spotify", "Apple Music", "iTunes",
            "foobar2000", "AIMP", "MusicBee", "MediaMonkey", "QQ音乐",
            "QQ 音乐", "酷狗音乐", "酷我音乐", "咪咕音乐", "千千音乐",
            "YouTube Music", "Amazon Music", "Deezer", "TIDAL", "Audirvana",
            "Roon", "Pocket Casts", "小宇宙", "Calibre", "Kindle",
            "微信读书", "掌阅", "Koodo Reader", "阿里云盘", "夸克网盘",
            "腾讯微云", "115网盘", "天翼云盘", "中国移动云盘", "坚果云",
            "Dropbox", "Google Drive", "Google Drive for desktop", "iCloud", "MEGA",
            "pCloud Drive", "Box Drive", "迅雷", "Thunder", "qBittorrent",
            "BitTorrent", "µTorrent", "Free Download Manager", "Internet Download Manager", "Motrix",
            "JDownloader", "uGet");

        Add("网络与远程",
            "Windows App", "Remote Desktop", "Microsoft Remote Desktop", "远程桌面连接", "RustDesk",
            "Parsec", "Moonlight", "Moonlight Game Streaming", "Chrome Remote Desktop", "Splashtop",
            "RealVNC Viewer", "VNC Viewer", "TightVNC Viewer", "TigerVNC Viewer", "UltraVNC Viewer",
            "Remote Utilities", "AirDroid", "AirDroid Cast", "scrcpy", "手机连接",
            "Phone Link", "KDE Connect", "LocalSend", "LANDrop", "SFTP Drive",
            "FileZilla", "Cyberduck", "Mountain Duck", "PuTTY", "MobaXterm",
            "Xshell", "Xftp", "FinalShell", "Tabby", "Termius",
            "SecureCRT", "SecureFX", "Tailscale", "ZeroTier", "WireGuard",
            "OpenVPN Connect", "GlobalProtect", "Cisco Secure Client", "Cisco AnyConnect", "FortiClient",
            "Cloudflare WARP", "Clash Verge", "Clash Verge Rev", "Clash for Windows",
            "Clash Nyanpasu", "v2rayN", "Hiddify", "Mihomo Party", "NekoRay",
            "Proxifier", "Wireshark", "Fiddler Classic", "Fiddler Everywhere", "Charles Proxy",
            "HTTP Toolkit", "Advanced IP Scanner", "Angry IP Scanner", "OpenSpeedTest");

        Add("其他",
            "PowerToys", "Microsoft PowerToys", "Everything", "Listary", "Flow Launcher",
            "Wox", "Quicker", "AutoHotkey", "Ditto", "CopyQ",
            "QuickLook", "WinQuickLook", "Files", "Total Commander", "Directory Opus",
            "FreeCommander", "XYplorer", "Double Commander", "Q-Dir", "Explorer++",
            "7-Zip", "7-Zip File Manager", "Bandizip", "PeaZip", "NanaZip",
            "360压缩", "2345好压", "Windows 安全中心", "Windows Security", "Microsoft Defender",
            "Windows Defender", "电脑管家", "腾讯电脑管家", "微软电脑管家", "Microsoft PC Manager",
            "360安全卫士", "360杀毒", "联想电脑管家", "Malwarebytes", "ESET NOD32 Antivirus",
            "Bitdefender", "Avast Free Antivirus", "Kaspersky", "Norton 360", "McAfee",
            "1Password", "Bitwarden", "KeePass", "KeePassXC", "Dashlane",
            "Enpass", "VeraCrypt", "Rufus", "balenaEtcher", "Ventoy",
            "DiskGenius", "傲梅分区助手", "分区助手", "AOMEI Partition Assistant", "AOMEI Backupper",
            "Macrium Reflect", "Acronis True Image", "CrystalDiskInfo", "CrystalDiskMark", "HWiNFO",
            "CPU-Z", "GPU-Z", "AIDA64", "OCCT", "MSI Afterburner",
            "Fan Control", "RivaTuner Statistics Server", "Open Hardware Monitor", "Libre Hardware Monitor", "Geek Uninstaller",
            "Revo Uninstaller", "BCUninstaller", "Bulk Crap Uninstaller", "Dism++", "CCleaner",
            "BleachBit", "WizTree", "TreeSize Free", "WinDirStat", "Process Explorer",
            "Process Monitor", "Autoruns", "Sysinternals Suite", "VMware Workstation", "Oracle VirtualBox",
            "VirtualBox", "Hyper-V Manager", "Hyper-V 管理器", "蓝叠模拟器", "BlueStacks",
            "雷电模拟器", "LDPlayer", "MuMu模拟器", "夜神模拟器", "NoxPlayer",
            "搜狗输入法", "微信输入法", "微信键盘", "百度输入法", "讯飞输入法",
            "QQ输入法", "小狼毫", "Rime", "Microsoft Store", "微软商店",
            "应用商店", "联想应用商店", "华为应用市场", "Intel Driver & Support Assistant", "AMD Software",
            "AMD Software Adrenalin Edition", "Intel Graphics Command Center", "NVIDIA Control Panel", "NVIDIA 控制面板", "GeForce Experience",
            "Logitech G HUB", "Razer Synapse", "Corsair iCUE", "SteelSeries GG", "Armoury Crate",
            "MSI Center", "Dell SupportAssist", "HP Support Assistant", "Lenovo Vantage", "华为电脑管家",
            "三星 Magician", "Samsung Magician", "Brother iPrint&Scan", "Epson Scan 2", "Canon IJ Scan Utility",
            "HP Smart", "Calculator", "计算器", "Snipping Tool", "截图工具",
            "Paint", "画图", "Microsoft Photos", "Windows 照片", "Microsoft Camera",
            "Windows 相机", "WinTools");

        Add("游戏",
            "GOG Galaxy", "EA app", "EA Desktop", "Origin", "Battle.net",
            "暴雪战网", "战网", "Xbox", "Xbox Game Bar", "Microsoft Gaming Services",
            "WeGame", "网易大神", "网易UU加速器", "UU加速器", "迅游加速器",
            "腾讯网游加速器", "暴喵加速器", "Rockstar Games Launcher", "HoYoPlay", "米哈游启动器",
            "米游社", "原神", "崩坏：星穹铁道", "绝区零", "鸣潮",
            "Wuthering Waves", "Roblox Player", "Roblox", "Minecraft Launcher", "Minecraft",
            "多玩我的世界盒子", "HMCL", "PCL2", "Prism Launcher", "Riot Client",
            "League of Legends", "英雄联盟", "无畏契约", "VALORANT", "英雄联盟台服",
            "Dota 2", "Counter-Strike 2", "CS2", "Apex Legends", "Fortnite",
            "绝地求生", "PUBG", "Cities Skylines", "文明VI", "Overwolf",
            "CurseForge", "Thunderstore Mod Manager", "Nexus Mods App", "Vortex Mod Manager", "Mod Organizer 2",
            "Playnite", "LaunchBox", "RetroArch", "Dolphin Emulator", "PCSX2",
            "RPCS3", "PPSSPP", "DuckStation", "Cemu");

        return index;

        void Add(string zone, params string[] names)
        {
            foreach (var name in names)
                index.Add(name, zone);
        }
    }
}

# WinTools 维护手册

基于 .NET 10 + WinUI 3 的 Windows 桌面工具集：桌面分区卡片、悬浮搜索、悬浮暂存、
三指拖拽、按程序切换输入法、程序关联、点击桌面、资源管理器空格预览、任务栏额度信息与音频设备入口。

> **这是仓库里唯一的说明文件**（含 AI 协作者）。
> - 动手前先读第 2 节（构建）和第 3 节（发布）：每次改动都要走完「构建 → 测试 → 发布 → 重启 → 提交」。
> - 改 UI 之前必须读第 5 节，改桌面分区之前必须读第 7 节，这两节的规则是硬约束，不是建议。
> - 凡是写着"踩过的坑""别改回去"的条目，都是已经用实测推翻过一次的方案。

本文的「规范」是维护要求；「已知问题」是尚未完成的工作，不能当成已经支持的功能。
历史实测数据只用于解释设计决策，不代表当前版本已重新测量。
改文件结构、发布位置、脚本或关键窗口行为时，**同步更新本文件**。

快速导航：[每次改动的流程](#0-每次改动的流程速查) · [项目结构](#1-项目结构) · [构建与测试](#2-构建与测试) ·
[发布规范](#3-发布规范) · [开机自启](#4-开机自启与全局快捷键) · [界面规范](#5-界面规范改-ui-必读) ·
[桌面分区](#7-桌面分区卡片) · [跨模块规则](#9-跨模块硬性规则) · [技术债](#已知的技术债与升级方向) ·
[性能基线](#10-历史决策与基线) · [主要文件](#11-主要文件)

---

## 0. 每次改动的流程（速查）

| 步骤 | 做什么 | 详见 |
| --- | --- | --- |
| 1. 改前 | 读本文件相关章节；确认工作区干净（`git status`）；其它 AI / 终端可能同时在改仓库 | 第 9 节「多人 / 多 AI 并发修改」 |
| 2. 构建 | Debug 构建，两步（先原生扩展，再主程序） | 2.1 |
| 3. 测试 | 跑与改动相关的 `tests/*` 控制台测试；涉及界面的改动先运行 Debug 版确认 | 2.3 / 2.4 |
| 4. 发布 | 关掉运行中的 WinTools → `./scripts/Release.ps1`（自动递增版本号、发布、打安装包） | 3.2 |
| 5. 重启 | 启动 `artifacts/release/win-x64/WinTools.exe`，确认设置里的版本号 | 3.3 |
| 6. 真机验证 | 在发布版上复现改动涉及的功能，确认效果；失败就回到第 1 步，**不要带着已知问题提交** | 3.4 |
| 7. 提交 | `git commit` → `git tag v<版本>` → `git push origin main --tags` | 3.5 |
| 8. GitHub Release | `gh release create`，上传 `.exe` 和 `.sha256`，设为 Latest | 3.6 |

不要只留下 Debug 产物，也不要让用户自己去找或重启新版；**发布后由维护者（含 AI）直接启动正式版**。

---

## 1. 项目结构

```text
WinTools/
├─ WinTools.sln
├─ global.json                     # 锁定 .NET SDK 10.0.400（rollForward: latestPatch，不允许预览版）
├─ README.md                       # 本文件：唯一的文档入口
├─ Build-WinTools.cmd              # 双击：关闭旧进程 → 发布 → 启动新版（不改版本号、不打安装包）
├─ cleanup.ps1                     # 清理可再生的构建 / 诊断产物，默认 dry-run，加 -Execute 才删
├─ src/
│  ├─ WinTools/                    # 主程序
│  │  ├─ Styles/PageStyles.xaml    # ★ 全部 UI 令牌与页面样式的唯一真源
│  │  ├─ MainWindow.xaml           # 外壳：标题栏 + 导航 + 内容框
│  │  ├─ MainWindow.xaml.cs        # 外壳逻辑；功能页逻辑在下面几个分部文件里
│  │  ├─ MainWindow.*.cs           # Hotkeys / DesktopCards / Spotlight / Stash / Associations / Ime / SpacePreview / Update ...
│  │  ├─ FeaturePagesHost.xaml     # 全部功能子页面
│  │  ├─ SpotlightWindow.xaml/.cs  # Alt+Space 悬浮搜索窗口
│  │  ├─ Desktop*.cs               # 桌面分区：收纳 / 匹配 / 卡片 / 点击桌面
│  │  ├─ ExplorerPreviewService.cs # 资源管理器里按空格预览（全局键盘钩子 + Shell COM 读选中项）
│  │  └─ Services/                 # 布局缓存、错误日志、设置中心、窗口注册表、在线更新（UpdateService）
│  └─ WinToolsExplorerCommand/     # C++ 资源管理器右键菜单扩展（IExplorerCommand）
├─ tests/                          # 控制台式回归测试（OutputType=Exe，返回非 0 即失败），见 2.3
│  ├─ AudioDevice.Tests/           # 音频设备枚举（只读，不改系统设置）
│  ├─ DesktopCardLayout.Tests/     # 卡片布局纯函数
│  ├─ Reliability.Tests/           # 快捷键拒绝、设置读写失败与恢复
│  └─ TaskbarInfo.Tests/           # 额度解析 / PKCE / 系统代理解析
├─ scripts/
│  ├─ Release.ps1                  # ★ 一键发布：改版本号 → Publish-Release → 打安装包 → 写 .sha256
│  ├─ Publish-Release.ps1          # 编原生扩展 + 自包含 dotnet publish → artifacts/release/win-x64
│  ├─ Split-FeaturePages.ps1       # 一次性迁移脚本：把功能页从 MainWindow 拆到 FeaturePagesHost
│  ├─ package/                     # 便携 zip 用的 Install.ps1 / Install.bat / Uninstall.ps1
│  └─ Start-CodexWhenOnline.ps1    # 与本程序无关的网络辅助脚本
├─ installer/
│  ├─ WinTools.iss                 # Inno Setup 6 脚本（只能经 Release.ps1 调用）
│  └─ ChineseSimplified.isl        # 安装向导的简体中文语言文件
├─ DeskBox-main/                   # 参考用的第三方 DeskBox 源码副本，已在 .gitignore，不随仓库管理
└─ artifacts/                      # 全部被 .gitignore 忽略
   ├─ release/win-x64/             # 当前自包含发布产物（约 225 MB，362 个文件）
   └─ dist/                        # WinTools-Setup-<版本>.exe 与 .sha256（历史版本都留着）
```

`bin/`、`obj/`、`artifacts/` 是可再生的缓存与产物，不提交。用户配置在 `%LOCALAPPDATA%\WinTools`，
**永远不要打进发布目录或安装包**；卸载也不会删它。

### 1.1 运行架构与生命周期

主程序采用 **.NET 10 + WinUI 3，单实例主进程、多功能服务、多窗口**。原生 Explorer 扩展是独立
C++ DLL，额度查询还可能短暂启动 Codex 子进程；评估总占用时需要把这些进程与主程序分开记录。

```mermaid
flowchart TD
    App["App：单实例、服务组装、托盘、启动与退出"] --> Main["MainWindow：导航、配置编辑、快捷键、功能协调"]
    Main --> Pages["FeaturePagesHost：功能页面与事件转发"]
    Main --> Cards["DesktopCardManager → 多个 DesktopCardWindow"]
    Cards --> Icons["共享桌面监视器 / 最多 4 条 STA 图标线程 / 512 项图标缓存"]
    App --> Preview["ExplorerPreviewService：键盘钩子 + Shell COM STA worker"]
    Preview --> PreviewWindow["复用的预览窗口 / 按需 WebView2"]
    App --> Features["暂存、搜索、桌面点击、输入法、语音等服务"]
    App --> Taskbar["任务栏按钮与独立额度原生窗口"]
    Taskbar --> Quota["Codex app-server 临时子进程 / Claude HTTP"]
    Main --> Settings["SettingsService：内存配置、400ms 防抖保存"]
    Settings --> Config["ConfigService：JSON 原子写入"]
```

- **启动顺序**：先创建主窗口，首帧呈现后再初始化桌面卡片；后台初始化输入服务与 Shell 工作。
  搜索启用时会预热应用索引，但搜索窗口本身按需创建。
- **线程边界**：XAML 与窗口操作在 UI 线程；图标、快捷方式和 Explorer 选中项等 Shell COM 工作
  使用后台 STA 线程。低级输入钩子保持轻量，不能把跨进程操作移回钩子回调（见第 9 节）。
- **窗口保留**：主窗口关闭通常是隐藏到托盘；预览窗、音频弹窗等会预热或隐藏复用。
  关闭功能不一定立即销毁 HWND，所以内存没有马上下降不等于泄漏。卡片靠左时复用卡片作为分区库，
  靠右时还会预热另一套左侧分区库窗口；比较资源占用必须记录布局。
- **配置入口**：`SettingsService.Instance.Current` 是内存中的统一配置；`ConfigService.Load()`
  仍会读盘并返回副本。新代码优先使用前者，逐步收敛遗留读写入口。
- **当前边界**：MainWindow 虽已拆成分部文件，仍承担较多功能协调；部分服务的启停与窗口释放
  生命周期尚待完善。优化优先减少无效轮询和常驻资源，后续逐步提取功能协调器，不把大规模重写
  当作未经验证的性能优化。

---

## 2. 构建与测试

### 2.1 环境要求

| 项 | 要求 |
| --- | --- |
| .NET SDK | `global.json` 锁定 10.0.400（允许补丁级前滚，不允许预览版） |
| Visual Studio 2022 | 需要 MSBuild 和 C++ 桌面工作负载（原生扩展用），脚本通过 `vswhere` 查找 |
| Windows SDK | 本机为 `10.0.26100.0`；原生项目默认指定 `10.0.22621.0`，所以必须显式覆盖 |
| Inno Setup 6 | 打安装包用：`winget install JRSoftware.InnoSetup` |
| GitHub CLI | 创建 Release 用：`gh auth status` 应显示已登录 `ZijianChenArt` |
| 目标系统 | 主程序最低 Windows 10 1809（`TargetPlatformMinVersion` 10.0.17763.0），TFM `net10.0-windows10.0.26100.0` |

### 2.2 Debug 构建（两步，缺一不可，顺序不能反）

VS 2022 自带的 MSBuild 是 17.14，低于 .NET 10 SDK 要求的 18.0；而 `dotnet` CLI 又构建不了
C++ 项目。所以必须分两步：

```powershell
& 'C:/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/amd64/MSBuild.exe' src/WinToolsExplorerCommand/WinToolsExplorerCommand.vcxproj /p:Configuration=Debug /p:Platform=x64 /p:WindowsTargetPlatformVersion=10.0.26100.0
```

```powershell
dotnet build src/WinTools/WinTools.csproj -c Debug -p:Platform=x64
```

第一步不做，第二步会以 `MSB3030 找不到 WinToolsExplorerCommand.dll` 失败。

- 命令在仓库根目录的 PowerShell 中执行。其它机器按已安装的 SDK 调整 `WindowsTargetPlatformVersion`；
  此覆盖只选择原生扩展的构建工具，不修改主程序的最低系统版本。
- 调试产物：`src/WinTools/bin/x64/Debug/net10.0-windows10.0.26100.0/WinTools.exe`
- 机器没有联网时 `dotnet` 会输出 `NU1900`（拉不到漏洞数据）警告，可忽略。
- **不要开启** `PublishTrimmed` / `PublishReadyToRun`：WinUI 3 会崩。

### 2.3 自动化测试

`tests/` 下每个项目都是**控制台程序**：自己断言，失败时抛异常 / 返回非 0，成功时打印一行
`... passed`。没有测试框架，直接 `dotnet run`：

```powershell
dotnet run --project tests/DesktopCardLayout.Tests
dotnet run --project tests/Reliability.Tests
dotnet run --project tests/Preview.Tests                 # 预览解析、尺寸策略、取消与 Office 页序
dotnet run --project tests/TaskbarInfo.Tests            # 加 -- --live 才会读取本机真实额度
dotnet run --project tests/AudioDevice.Tests            # 只读枚举设备，不修改系统设置
dotnet run --project tests/ThreeFinger.Tests            # 三指帧拼接、物理单位、释放与失败处理
dotnet run --project tests/PreviewLifecycle.Tests       # 空格预览钩子启停、单一 worker 复用与销毁
```

| 改了什么 | 至少跑哪个 |
| --- | --- |
| 桌面卡片布局（`DesktopCardLayout.Fit` 等） | `DesktopCardLayout.Tests` |
| 设置读写 / 快捷键注册 / 退出保存 | `Reliability.Tests` |
| 文件预览解析 / 内容尺寸 / Office 提取 | `Preview.Tests` 和 `Reliability.Tests`；界面仍需 Debug 渲染与真机确认 |
| Codex / Claude 额度、代理、授权解析 | `TaskbarInfo.Tests` |
| 音频设备枚举与切换接口 | `AudioDevice.Tests` |
| 三指拖拽与原生触控板输入 | `ThreeFinger.Tests`；实际触控板手感仍需用户确认 |
| 其它 | 没有对应测试：用 2.4 的实机验证，并**不要**声称「测试通过」 |

2026-10-13 四个测试全部通过（发布 v1.3.9 前后）。**这些测试不覆盖任何窗口交互**：
绿灯只说明纯逻辑没坏，不等于界面可用。

### 2.4 实机验证规则

- **改 UI 先验证再发布**：先运行 Debug 版截图确认，再走 `Release.ps1`；别只靠编译通过。
- **WinTools 自己窗口的点击 / 拖动 / 悬停不做自动化验收**（用户的明确要求）。
  拖放、悬停动画、选中态这类只能请用户真机确认，不要把没验过的写成「已实测支持」；
  验证记录里要分清「编译通过 / 单元检查通过 / 真机确认」三档。
- 对**系统程序**（例如给资源管理器发按键、读它的窗口状态）做集成验证是允许的，但要在用户同意测试的前提下进行，
  用完关掉测试窗口、不留测试文件在仓库里。例：空格预览要用**两个 Explorer 标签页各选一个不同文件**，
  分别在两个标签里按空格，确认预览的是当前标签的选中项（v1.3.8 就是因为没做这步，修复无效，v1.3.9 才修好）。
- 单实例：应用用 `AppInstance.FindOrRegisterForKey("WinTools")`，第二次启动会重定向并退出，所以测试前先结束运行中的进程。
- 做屏幕截图的脚本要先 `SetProcessDpiAwarenessContext(-4)`，否则 Windows PowerShell 5.1 取到的是被虚拟化的坐标；
  这台机器主屏是 120 DPI（1.25x）。写给 PowerShell 5.1 的 `.ps1` 要存成带 BOM 的 UTF-8，否则中文乱码。
- 往 Explorer 地址栏用键盘输入路径会被中文输入法吞字符（且强制切英文在这台机器上无效），
  导航请用 Shell COM（`Navigate2`）或命令行参数。
- 排查无响应 / 崩溃见 9 节「错误日志与埋点」和第 12 节末尾的 `UiHangWatchdog`。

### 2.5 构建产物清理

```powershell
./cleanup.ps1            # 只列出将要删除的目录（dry-run）
./cleanup.ps1 -Execute   # 真正删除 bin / obj / 临时日志等可再生内容
```

`artifacts/release` 里的正式发布永远保留。

---

## 3. 发布规范

### 3.1 总览

```text
Release.ps1 ─┬─ 改 WinTools.csproj 的版本号（四个字段）
             ├─ Publish-Release.ps1 ─┬─ MSBuild 编 WinToolsExplorerCommand（Release|x64）
             │                       └─ dotnet publish（自包含）→ 暂存目录 → 替换 artifacts/release/win-x64
             ├─ ISCC.exe installer/WinTools.iss /DAppVersion=<版本>  → artifacts/dist/WinTools-Setup-<版本>.exe
             └─ 对安装包算 SHA-256 → WinTools-Setup-<版本>.exe.sha256
手动： git commit + tag + push → gh release create（上传 .exe 与 .sha256）
应用内「检查更新」：读 GitHub releases/latest → 下载 → 校验 SHA-256 → 静默安装
```

**脚本只负责打包，提交、打 tag、推送、创建 GitHub Release 是手动步骤**：脚本结尾只会打印建议命令。

### 3.2 打包：`scripts/Release.ps1`

先退出正在运行的 WinTools（脚本不会替你关；文件被占用会失败），在仓库根目录执行：

```powershell
./scripts/Release.ps1                # 默认 patch：1.3.8 -> 1.3.9
./scripts/Release.ps1 -Bump minor    # 功能性更新：1.3.8 -> 1.4.0
./scripts/Release.ps1 -Bump major    # 不兼容的大改：1.3.8 -> 2.0.0
./scripts/Release.ps1 -Bump none     # 不改版本号，只重新打包
```

它依次做：

1. 读 `src/WinTools/WinTools.csproj` 的 `<Version>x.y.z</Version>`，按 `-Bump` 递增，并同步改写
   `AssemblyVersion` / `FileVersion`（`x.y.z.0`）和 `InformationalVersion`（`x.y.z`）。
   在线更新靠 `InformationalVersion` 与 GitHub 的最新 tag 比较，**四个字段必须一致**。
2. 找 `ISCC.exe`（`%LOCALAPPDATA%\Programs\Inno Setup 6`、`Program Files (x86)`、`Program Files`），找不到直接报错。
3. 调 `Publish-Release.ps1`（3.2.1），失败就整体中止。
4. 调 Inno Setup，输出 `artifacts/dist/WinTools-Setup-<版本>.exe`。
5. 写 `WinTools-Setup-<版本>.exe.sha256`，内容 `<小写 SHA-256>␣␣WinTools-Setup-<版本>.exe`。
   应用只取第一列做校验。

**版本号规则：每次改动都要递增，且一个版本号只对应一个发布。** 发布后发现修复无效，就发下一个补丁号，
不要覆盖已发布的版本（v1.3.8 修复无效，改发 v1.3.9；v1.3.8 只留 tag，没有 GitHub Release）。

#### 3.2.1 `Publish-Release.ps1`（也可单独运行，生成便携版）

```powershell
./scripts/Publish-Release.ps1 -Runtime win-x64 -WindowsSdkVersion 10.0.26100.0
```

- 先在 `artifacts/release/.win-x64-staging` 暂存：MSBuild 编原生扩展（Release|x64）→
  `dotnet publish -c Release -r win-x64 -p:SelfContained=true -p:WindowsAppSDKSelfContained=true -p:WindowsPackageType=None -p:DebugType=None -p:DebugSymbols=false`。
- 删掉 `WinTools.pdb`，删除旧的 `artifacts/release/win-x64`，把暂存目录移过去。
- 删除 / 替换前会检查路径确实位于本仓库的发布目录内，防止误删。
- 自包含：随包携带 .NET 10 运行时与 Windows App Runtime，目标机无需另装。
- `WindowsSdkVersion` 可省略（省略则用原生项目默认值）；`-Runtime` 支持 win-x64 / win-x86 / win-arm64，实际只发布并测试 win-x64。
- **替换过程不是原子操作，也没有自动回滚**：旧目录删掉之后移动失败，正式版会暂时不可用（见技术债）。

`Build-WinTools.cmd` 是它的双击版：杀掉旧进程 → 发布 → 启动新版，日志在 `artifacts/build-log.txt`。
它**不改版本号也不打安装包**，只用于本地快速看效果，不能代替 3.2。

#### 3.2.2 安装包（`installer/WinTools.iss`）

不要直接编译，必须经 `Release.ps1`（版本号由 `/DAppVersion=x.y.z` 传入）。关键设置：

- `AppId={{6B1F4D0A-7C25-4E3B-9A58-3D9E27C0B1F4}`：**发布后永远不能改**，它决定覆盖安装与卸载认的是不是同一个程序。
- `PrivilegesRequired=lowest`，默认装到 `%LOCALAPPDATA%\Programs\WinTools`，不需要管理员权限；这样在线更新才能静默覆盖。
- `CloseApplications=force`：覆盖安装时自动关掉运行中的 WinTools；静默安装结束后自动重新启动。
- `[Files]` 打包整个 `artifacts/release/win-x64/*`；`lzma2/max` 固实压缩，约 64 MB。
- 语言：简体中文 + 英文；编译时的「AutoStartProgram 等自定义消息没有中文翻译」警告无害。
- 卸载只清理「开机启动」注册表项；用户配置（`%LOCALAPPDATA%\WinTools`）与桌面收纳文件保留。
- **安装包没有代码签名**，SmartScreen 可能提示未知发布者；`.sha256` 只防传输损坏和跨来源替换，防不了仓库本身被入侵。

### 3.3 发布后：重启正式版

```powershell
Get-Process WinTools -ErrorAction SilentlyContinue | Stop-Process -Force   # 发布前先做
# ... 发布 ...
Start-Process explorer.exe -ArgumentList "C:\Users\orang\Desktop\WInTools\artifacts\release\win-x64\WinTools.exe"
```

用 `explorer.exe` 启动（不是在终端里直接运行 exe）。启动后确认：进程 `Responding=True`，
`(Get-Item <exe>).VersionInfo.ProductVersion` 等于新版本，「设置」页显示同一版本号。

### 3.4 验收清单（不过不提交）

- [ ] 相关的 `tests/*` 通过（2.3），且没有因为改动而删掉 / 绕过断言。
- [ ] 发布版 `WinTools.exe` 的版本号 = 新版本，进程 `Responding=True`。
- [ ] 在**发布版**上复现过本次改动涉及的功能，并且按问题原本的触发条件测过（不是只测顺利路径）。
- [ ] 检查 `%TEMP%\WinTools-error-yyyyMMdd.log` 和事件查看器（Application）里没有本次新增的错误。
- [ ] 改了 UI：按 5.7 的清单检查，截图确认。
- [ ] 理想情况下运行生成的 `Setup.exe` 重新安装，启动安装后的版本，确认版本号和功能。
      **这一步在 v1.3.9 没做**，属于已知缺口；涉及安装 / 更新链路的改动必须做。

### 3.5 Git 约定

- 当前分支 `main`，远端 `origin` = `https://github.com/ZijianChenArt/WinTools`。
- 小功能 / 修复可以在 `fix-xxx` / `feature-xxx` 分支（或 worktree）里做，验证后合并回 `main`，
  合并提交信息用中文描述改动，例如「合并 fix-card-item-visual-in-code：图标底色由代码决定」。
- 发布提交信息：`Release v<版本>: <一句话>`；**一个发布一个提交，打 tag `v<版本>`**，
  tag 必须带 `v` 前缀（应用读 `tag_name` 时会去掉它）。
- 提交范围：源码、脚本、文档、`WinTools.csproj` 的版本号变化；**不提交** `artifacts/`、`bin/`、`obj/`、`.vs/`、
  日志、测试用的临时文件、`DeskBox-main/`。
- 推送：`git push origin main --tags`。不要强推；不要在提交里写密钥、令牌、授权码。
- AI 协作者提交时按其配置追加 `Co-Authored-By` 署名行。

### 3.6 GitHub Release（让应用能在线更新）

```bash
gh release create v<版本> \
  --title "WinTools v<版本>" --latest \
  --notes "<一两句话说明修了什么 / 加了什么>" \
  artifacts/dist/WinTools-Setup-<版本>.exe \
  artifacts/dist/WinTools-Setup-<版本>.exe.sha256
```

硬性要求（缺一项在线更新就失效）：

1. tag 为 `v<版本>`，且该 Release 是 **Latest**：应用请求的是 `/releases/latest`，不会看 pre-release 或草稿。
2. 必须同时上传 **`.exe` 和 `.exe.sha256`**，资源名以 `WinTools-Setup-` 开头。缺 `.sha256` 应用拒绝自动安装。
3. 上传后核对：`gh release view v<版本> --json assets`，`.exe` 大小与本地一致，`.sha256` 约 91 字节，
   内容里的哈希等于 `Release.ps1` 输出的 SHA-256。
4. 说明文字（`--notes`）会显示在应用的更新提示里，写给用户看，不要写内部调试信息。

### 3.7 应用内更新（`Services/UpdateService.cs`、`MainWindow.Update.cs`）

1. `GET https://api.github.com/repos/ZijianChenArt/WinTools/releases/latest`；404 视为「仓库没有发布」。
2. `tag_name` 去掉前缀 `v` 与 `+` / `-` 之后解析成 `Version`；`<=` 当前版本视为已是最新。
3. 在 `assets` 里找 `WinTools-Setup-*.exe` 与 `WinTools-Setup-*.exe.sha256`；没有安装包报错，没有 `.sha256` 拒绝安装。
4. **只信任本仓库**：两个下载地址都必须以 `https://github.com/ZijianChenArt/WinTools/releases/download/` 开头，否则拒绝。
5. 先读 `.sha256` 取第一列，再下载到 `%TEMP%\WinTools-update\WinTools-Setup-<版本>.exe`；
   对下载文件算 SHA-256，**不一致就删文件并报错**。
6. 校验通过后运行 `Setup.exe /SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS`；安装程序关掉旧进程、覆盖安装、再启动新版。

改仓库名、更换发布位置、改资源命名规则时，必须同步改 `UpdateService.Repository` 与 `DownloadPrefix`，
并保证**旧版本仍能找到并校验新版本**（旧版本里的规则是写死的，改了就更新不上去）。

### 3.8 回滚与补救

- 发错版本：先 `gh release delete v<版本>`（可加 `--cleanup-tag`），再发一个更高的补丁号；
  不要重用同一个版本号，客户端已经缓存或下载过的安装包会对不上哈希。
- 发布目录被替换坏了：用 `artifacts/dist/` 里上一个版本的 Setup.exe 重新安装，或回到上一个 tag 重新 `Publish-Release.ps1`。
- 开机自启指向了不存在的旧路径：见第 4 节。

---

## 4. 开机自启与全局快捷键

写在当前用户的 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的 `WinTools` 值，
由 `AutostartService` 管理，内容是**当时那个 exe 的完整路径**（带引号）。

- 换了发布目录就必须重设，否则注册表指向不存在的旧路径，开机静默失败。
- 设置页的开关是拿注册表值和「当前正在运行的 exe」比对，所以从 `bin\Debug` 启动时会显示关闭；
  正式使用请从 `artifacts/release/win-x64/WinTools.exe` 启动后再开。
- 用安装包安装的版本在 `%LOCALAPPDATA%\Programs\WinTools\WinTools.exe`；此时开机自启应指向那个路径。
  **开发机上同时存在两处 exe 时，要确认自启指向的是你想长期使用的那一个。**

全局快捷键由 WinTools 进程通过 `RegisterHotKey` 监听（注册与窗口过程子类化在
`MainWindow.Hotkeys.cs`）：主窗口关闭到托盘后仍然有效，但从托盘选择「退出 WinTools」或
结束进程后不可能继续响应。需要登录后始终可用全局快捷键时，必须开启本节的开机自启让程序
常驻托盘；不要为此额外安装服务或常驻辅助进程。

手动修注册表：

```bash
powershell -NoProfile -Command "Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name WinTools -Value '\"C:\Users\orang\Desktop\WInTools\artifacts\release\win-x64\WinTools.exe\"'"
```

---

## 5. 界面规范（改 UI 必读）

间距、圆角、字号、卡片外观的**唯一真源**是 `src/WinTools/Styles/PageStyles.xaml`
（在 `App.xaml` 里全局合并）。页面 XAML 里不允许写死 `Margin` / `Padding` /
`CornerRadius` / `FontSize`，也不允许出现 `MaxWidth`；C# 动态建 UI 时从
`Application.Current.Resources["PageXxx"]` 取样式，不要在代码里 new `Style`。

### 5.1 子页面骨架（固定表头 + 撑满主体）

```xml
<Grid x:Name="ContentXxx" Style="{StaticResource PageRootStyle}" Visibility="Collapsed">
    <Grid.RowDefinitions>
        <RowDefinition Height="Auto"/>   <!-- 表头，不随内容滚动 -->
        <RowDefinition Height="*"/>      <!-- 主体，占满剩余高度 -->
    </Grid.RowDefinitions>

    <Grid Grid.Row="0" Style="{StaticResource PageHeaderStyle}">
        <Grid.ColumnDefinitions>
            <ColumnDefinition Width="*"/>
            <ColumnDefinition Width="Auto"/>
        </Grid.ColumnDefinitions>
        <StackPanel Grid.Column="0" Style="{StaticResource PageHeaderTextStackStyle}">
            <TextBlock Text="页面名" Style="{StaticResource PageTitleTextStyle}"/>
            <TextBlock Text="一句话说明这个页面在做什么。" Style="{StaticResource PageDescriptionTextStyle}"/>
        </StackPanel>
        <ToggleSwitch Grid.Column="1" OnContent="已启用" OffContent="已禁用" VerticalAlignment="Center"/>
    </Grid>

    <!-- 主体二选一 -->
    <ScrollViewer Grid.Row="1" Style="{StaticResource PageBodyScrollStyle}">
        <StackPanel>
            <TextBlock Text="常规" Style="{StaticResource PageSectionHeaderFirstTextStyle}"/>
            <StackPanel Style="{StaticResource PageCardStackStyle}">…卡片…</StackPanel>
            <TextBlock Text="使用方法" Style="{StaticResource PageSectionHeaderTextStyle}"/>
            <StackPanel Style="{StaticResource PageCardStackStyle}">…卡片…</StackPanel>
        </StackPanel>
    </ScrollViewer>
    <Grid         Grid.Row="1" Style="{StaticResource PageBodyGridStyle}">…</Grid>
</Grid>
```

**所有页面结构一致**（2026-09-25 统一）：表头只用 `PageHeaderStyle`；主体第一块永远是一个
40 高的小节标题行，卡片组上方用 `PageSectionHeaderFirstTextStyle` / `PageSectionHeaderTextStyle`，
列表上方用 `PageToolbarFirstStyle` / `PageToolbarStyle`。两者高度都是 40、文字落在同一条线上，
所以切页时第一块内容的位置不会跳。

功能页的总开关放在标题右侧。多个入口的开关属于正文，关闭总开关时保留各入口的选择。
通用「设置」页管理多项应用偏好，各偏好使用自己的开关。

小节命名固定：**常规**（功能自身的设置）→ 具体分组（如「额度账户」「分区」「规则」）→
**使用方法**（固定放最后，平铺成卡片，不用 `SettingsExpander` 折叠）。按键提示用
`PageKeyCapStyle` + `PageKeyCapTextStyle` 画成键帽；鼠标操作（"单击小球"）用 `PageCaptionTextStyle`。

列表工具条三页同一写法：`[新建] [编辑] [删除] … [⋯ 更多]`。主要命令是 `PageToolbarButtonStyle`
按钮（内容固定为 `FontIcon PageToolbarIconStyle` + `TextBlock PageToolbarLabelTextStyle`，
必须写 ToolTip），次要命令（导入 / 导出 / 恢复默认 / 刷新）一律放进 `PageToolbarIconButtonStyle`
的「更多」菜单。**不再使用 `CommandBar`**（其 MoreButton 是直角顶对齐模板，还会接管命令项样式）。

卡片右侧的输入控件用统一宽度样式：快捷键框 `PageHotkeyBoxStyle`（200，右侧跟「应用」按钮）、
`PageSettingNumberBoxStyle` / `PageSettingComboBoxStyle`（160）。

- **设置型页面**（三指拖拽 / 悬浮暂存 / 点击桌面 / 设置）：主体是
  `PageBodyScrollStyle` + `PageCardStackStyle` 卡片堆。
- **列表型页面**（输入法切换 / 程序关联 / 桌面分区）：主体是 `PageBodyGridStyle`，
  行 0 是 `PageToolbarFirstStyle` 工具条，行 1 是 `PageWorkAreaStyle` 双栏工作区
  （列表 + 右侧编辑面板），**列表高度由行撑满，不写 MinHeight / MaxHeight**。
- 每个列表都要有空状态提示：列表容器里叠一个 `PageEmptyHintTextStyle` 的 TextBlock，
  在 `UpdateXxxCount()` 里跟着条数切换可见性。
- **输入法切换页是例外**：不用列表，改成图标看板。上方是“未设置”的运行中应用（只显示图标，
  名称在悬停提示里），下方左右两栏 = 中文 / 英文。图标可拖到目标栏（拖回上方 = 取消设置），
  也可点一下在菜单里选。图标由 `ImeAppTile` / `AppIconLoader` 按进程名取 exe 的 Shell 图标；
  规则里多存了一个 `exePath`，应用没运行时也能显示图标，取不到就退回首字母占位。

### 5.2 间距（4px 栅格）

| 场景 | 值 | 来源 |
| --- | --- | --- |
| 页面四周留白 | `40,24,40,32`（窄窗口 `20,16,20,20`） | `PageRootStyle` / `FeaturePagesHost.ApplyDensity` |
| 内容列最大宽度 | `1000`，窗口更宽时**居中** | `FeaturePagesHost` 的列定义 + `PageColumns_SizeChanged` |
| 标题 → 副标题 | 6 | `PageHeaderTextStackStyle` |
| 表头 → 主体（所有页面） | 40 | `PageHeaderStyle` |
| 小节标题行高度（卡片组标题 / 列表工具条） | 40 | `PageSectionHeaderTextStyle` 的 `Padding 0,8` / `PageToolbarStyle` 的 `MinHeight` |
| 二级小节之间 | 32 | `PageToolbarStyle` / `PageSectionHeaderTextStyle` |
| 小节标题 → 内容 | 12 | 同上 |
| 卡片之间 | 4 | `PageCardStackStyle` |
| 表单字段组之间 | 16 | `PageFormStackStyle` |
| 字段标签 → 输入框 | 6 | `PageFieldStackStyle` |
| 一行里的控件之间 | 8 | `PageInlineControlsStyle` |
| 列表行内边距 | `8,10`（行高 48） | `PageListRowStyle` |

层级靠间距体现：**40（表头 → 主体） > 32（二级小节） > 16（组内） > 4（同类卡片）**。
主体里的第一个小节标题 / 工具条用 `…First…` 样式，避免和表头的间距叠加。

`DataTemplate` 内部同样不许写死 `Padding` / `FontSize`：列表行用 `PageListRowStyle` +
`PageListTitleTextStyle`，行首徽标用 `PageRowBadgeStyle` + `PageRowBadgeTextStyle`，
行尾强调按钮用 `PageRowChipButtonStyle`，分区磁贴用 `PageTileIconStyle` /
`PageTileTitleTextStyle` / `PageTileCaptionTextStyle`。

原来卡片页用 64、列表页用 40（`PageHeaderLooseStyle`），切页时第一块内容上下跳 24px；
现在每页主体都以小节标题行开头，由它接住表头，统一 40，`PageHeaderLooseStyle` 已删除。

表头与小节标题的对齐方式不同，别改混：
- 页面表头（标题 + 副标题）**顶对齐**（`PageHeaderTextStackStyle` 的 `VerticalAlignment=Top`），
  和下面第一个模块的上边缘成一条线；
- 小节标题（"分区""关联""规则"）在工具条里**上下居中**，因为它要和右侧命令按钮对齐；
  卡片组上方的独立小节标题用 `Padding 0,8` 撑到同样 40 高，效果相同。

### 5.3 页面宽度与左边距（踩过的坑，别改回去）

限宽写在 **`FeaturePagesHost` 根 Grid 的列定义**里：列 0 是左侧留白（代码在 `SizeChanged`
里算 `(可用宽度 - 1000) / 2`，让内容在宽窗口下居中），列 1 是内容列 `Width="*" MaxWidth="1000"`。
页面样式只负责铺满内容列。实测数据（最大化 2576px 窗口）：

- 页面上写 `HorizontalAlignment="Stretch" + MaxWidth`：WinUI 按**元素自身内容的宽度**算
  居中偏移，各页标题左边距变成 807 / 883 / 889 / 910 / 942 / 946 / 1013，**最多差 206px**。
- 改成 `HorizontalAlignment="Left" + MaxWidth`：左边距统一了，但页面宽度缩到内容宽度
  （308 ~ 720 不等），卡片右边缘参差不齐。
- 用 Grid 列限宽：列宽由栅格算出、从左边排，与内容无关。八个页面实测左边距全部相同。

窄窗口会掩盖这个问题，**验证时必须最大化窗口再逐页切换**。

### 5.3.1 窄窗口（紧凑模式）

主侧栏按使用场景分三组：**桌面与窗口**（桌面分区、任务栏信息、双击桌面、三指拖拽）、
**文件与应用**（空格预览、悬浮暂存、悬浮搜索、程序关联）、**输入辅助**（输入法切换、语音小球）。
使用不可点击的 `NavigationViewItemHeader`，样式统一为 `NavigationGroupHeaderStyle`（28 DIP 高、12 DIP 字号），
所有功能直接列出，设置固定底部。最终顺序由 `MainWindow.ApplyNavigationOrder` 设置；
收起侧栏时使用 NavigationView 自带的分组标题隐藏行为，不增加分类页或额外展开操作。
Debug 可用 `WINTOOLS_NAV_QA_DIR` 指定静态渲染输出目录；检查代码不编入正式版。
2026-10-16：Debug 编译通过（0 警告、0 错误），展开、收起、短窗口与宽窗口的渲染记录在
`artifacts/navigation-ui-qa`，实际主题截图已核对分组标题、功能图标与状态点。
该记录不代表鼠标点击、悬停或滚动已通过真机验收。
同日通过 `Release.ps1` 生成 1.3.18 安装包并覆盖安装（退出码 0），正式版已启动、进程响应正常；
安装目录的 `WinTools.dll` / `WinTools.pri` 与发布目录哈希一致。导航交互与分类是否顺手仍待用户确认。
v1.3.20 按用户要求将首组顺序调整为桌面分区、任务栏信息、双击桌面、三指拖拽；
Debug 编译及四种窗口尺寸的静态顺序检查通过（`artifacts/navigation-order-qa`），已覆盖安装并启动。
用户随后要求上传 GitHub；发布记录保留上述静态检查与真机交互确认的区别。

`FeaturePagesHost.PageColumns_SizeChanged` 在宽度 < 760 时切换紧凑排版：页面留白收到 20，
列表工具条按钮的文字收起（只留图标，靠 ToolTip 说明）。标题栏只保留侧栏开关、应用图标
与“WinTools”文字，不再放置搜索框，因此窄窗口无需额外的标题栏搜索降级逻辑。

侧栏由 NavigationView 自己在 640 / 840 两个阈值收放，收起态有两个坑：
- 导航项内容不要写 `MinWidth`，否则面板收起时标签被裁掉；
- 图标居中靠的是 `App.xaml` 里那行 **`<Thickness x:Key="NavigationViewItemButtonMargin">0,2</Thickness>`**。
  WinUI 模板的 `LayoutRoot` 自带 `Margin="4,2"`，那 4px 会把收起态的图标整体推右；
  清掉水平部分后图标正好落在面板正中，药丸的内缩改由 `NavigationViewItem` 样式的 `Margin="4,2"` 提供
  （那个 Margin 只挪药丸，不挪图标）。
  实测（收起态，面板 x=8~56、中心 32）：改之前图标中心 35.5，改之后 31.5。
- 别在这三个地方浪费时间：改导航项 `Margin`、改 `CompactPaneLength`（48→56 时图标跟着平移，
  偏移量不变）、覆盖 `NavigationViewCompactPaneLength` 资源——三者都试过，图标位置纹丝不动。
- `CompactPaneLength` 保持 48、导航项 `Margin` 保持 `4,2`。曾经改成 58 / `8,2`，
  项目盒子比图标列还窄，选中药丸会被裁。

### 5.3.2 标题栏：高度与元素对齐

高度 **40dip，对齐文件资源管理器的标签栏**（2026-09-06 实测：资源管理器标签栏 50 物理像素
@125% = 40dip；`Tall` 的 48dip 太厚，`Standard` 的 32dip 又偏薄）。

- 高度写在 `MainWindow.xaml` 的 `AppTitleBar.Height`，`HookTitleBarPadding` 传
  **`syncHeight: false`**，只同步左右两侧的系统按钮占位；传 true 会把高度拉回系统的 32dip。
- 系统按钮仍是 `TitleBarHeightOption.Standard`（32dip，贴顶部绘制），**资源管理器也是这样**
  ——实测它的按钮高亮框只有 28.8dip，并没有占满 40dip 的标签栏。
- 顺带解决了另一个问题：开关按钮高 32dip，在 40dip 的标题栏里上下各留 4dip，
  悬停圆角底框不会再顶满整条标题栏。

三个元素（侧栏开关 / logo / “WinTools”）必须**墨迹中心落在同一条水平线**上。下面四条都是
2026-09-06 用截屏量出来的（物理像素，125% 缩放下 40dip 标题栏中心 = 25.0）：

| 元素 | 做法 | 为什么 |
| --- | --- | --- |
| StackPanel `Margin="6,0,0,0"` | 开关按钮宽 36 → 中心 6+18 = 24 | 侧栏 `CompactPaneLength` 是 48、图标列中心 24，原来写 4 时汉堡比下面的导航图标偏左 2dip |
| `FontIcon` `FontSize="16" Margin="0,2,0,0"` | 图标字体墨迹贴基线往上长，行盒居中会高出约 1.5px；居中元素的上边距只生效一半，2dip 正好压回 | 15dip 在 125% 下是 18.75px 卡半像素 |
| `TextBlock` `TextLineBounds="Tight"` | 默认 `Full` 把 ascent/descent 空白算进行盒，“WinTools”没有下伸部，居中行盒会把墨迹压低约 1.5px | 让行盒贴住墨迹，居中才是真居中 |
| `Image` `Width/Height="16"` | 18dip = 22.5 物理像素卡半像素，上下抗锯齿不对称 | 16dip = 20px 落在像素网格上 |

改完实测（40dip 标题栏）：汉堡 25.0、logo 25.5、文字 25.5，最大差 **0.5 物理像素**。
改之前三者是 19.5 / 21.0 / 21.5（相对当时 32dip 的栏），差 2 个物理像素，肉眼能看出汉堡偏高。

系统标题栏按钮（最小化 / 最大化 / 关闭）的悬停底色必须用**半透明**
（`ApplyTitleBarButtonColors` 里深色 `#0FFFFFFF`、浅色 `#09000000`，取自标准
`SubtleFillColorSecondary`）。原来写的是不透明灰 `#2D2D2D`，在 Mica 标题栏上就是一块
突兀的灰方块——外壳层还铺着不透明色时看不出来，改成纯 Mica（见 5.4）后一眼就能看见。

### 5.4 颜色分层：对齐 Windows 设置的标准比例

Mica 风格下**外壳层完全不铺色**（对齐 Windows 设置），只有右侧内容区留一层遮罩，让它比
标题栏 / 侧栏深一档。这是 2026-09-06 按 Windows 设置窗口的实测值改的：

| 层 | 来源 | Mica 风格下的值 |
| --- | --- | --- |
| 窗口材质 | `MicaBackdrop`（`ApplyWindowBackdrop`） | 随壁纸 |
| 外壳层：标题栏 + 侧栏 | `GetCodexShellBrush` | **`Transparent`**（纯 Mica） |
| 内容区背景 | `GetCodexContentBrush`，深度 `ContentDepthPercent` | **50 → alpha 91 的黑**（Mica 仍透 64%） |
| 卡片 | `PageStyles` 的 `CardBackgroundFillColorDefaultBrush` | 深色 `#0DFFFFFF`（白 5%） |

调内容区深浅**只改 `WindowHelper.ContentDepthPercent`**（0 = 全透 Mica，100 = 近不透明；
深色下映射到 alpha 32~150）。不要回头在外壳层重新铺不透明色——那正是下面那张表里
「1 个色阶」的由来。

实测依据（深色主题，同一张壁纸，窗口从屏幕最左移到最右取样导航栏）：

| | 左位 | 右位 | 变化 |
| --- | --- | --- | --- |
| Windows 设置 | (33,31,38) | (41,26,42) | 5~8 个色阶 |
| WinTools（改前，壳层 alpha 235） | (37,52,71) | (37,52,72) | **1 个色阶** |
| WinTools（改后，导航栏 = 纯 Mica） | (35,33,40) | (41,29,44) | 5~6 个色阶 |

内容区保留遮罩后实测：导航栏 (32,34,38) / 内容区 (18,21,24)，两档层次仍在，且内容区
仍有 64% 的 Mica 透过来。

改前壳层铺了 alpha 235，Mica 只剩 8%，所以换壁纸几乎看不出变化——用户报的「设置界面 Mica
不实时」就是这么来的，不是刷新逻辑有问题。反推 Windows 设置的卡片层：用它的导航栏（纯 Mica）
和内容卡片两处取样解方程得 alpha≈13/255，正好等于标准 `CardBackgroundFillColorDefault` 的 `#0D`。

- 标题栏和导航面板背景仍必须是 `Transparent`。
- **失焦变灰是标准行为，不是 bug**：内置 `MicaBackdrop` 在窗口失焦时切到 fallback 纯色。
  实测 Windows 设置失焦 (32,32,32)、WinTools 失焦 (34,34,34)，一致。想让主窗口失焦也保持
  材质，只能像桌面卡片那样换显式 `MicaController` + `IsInputActive = true`（见 7.4），
  那就偏离系统标准了，目前**没有**这么做。
- 非 Mica（「普通」）风格仍回落到不透明底色，那条分支不受本节影响。

### 5.5 圆角

| 用途 | 值 | 来源 |
| --- | --- | --- |
| 主窗口内容区、悬停提示和浮层 | 12 | `App.xaml` 的 `OverlayCornerRadius` |
| 卡片、列表容器、编辑面板 | 10 | `PageCardStyle` / `PageCardCornerRadius` |
| 卡片内部的小块（磁贴、标签、拖放区、行内小按钮） | 8 | `PageTileStyle` / `PageInnerCornerRadius` |
| 普通控件（按钮、输入框） | 10 | `App.xaml` 的 `ControlCornerRadius` |

所有可点击元素的悬浮、按下和焦点底框也必须服从同一层级：普通按钮、AppBar、菜单项、
下拉按钮和超链接用 10px；`ListViewItem`、`GridViewItem`、`ComboBoxItem` 等卡片内部选择项
用 8px；Tooltip、Flyout 等浮层用 12px。对应资源在 `App.xaml` 全局覆盖，禁止各页面复制模板
或留下 WinUI 默认的近方形 3～4px 圆角。仅设置 `ControlCornerRadius` 不足以覆盖
`AppBarButton`，还要给 `Button`、`AppBarButton`、`ToggleButton`、`DropDownButton` 与
`RepeatButton` 设置隐式 `CornerRadius` 样式。页面里不再使用 `CommandBar`（它会接管命令项的默认样式，
让“新建”等按钮在悬浮时退回直角底框），列表工具条统一用 `PageToolbarButtonStyle`。

`NavigationViewContentGridCornerRadius` 必须保持 `0`：圆角只由 `ContentFrame` 裁一次，
裁两次会在拐角留下缝。侧栏左下角那个圆角是窗口自身的 DWM 圆角，不是控件画的。

桌面分区卡片同样只能有一层外圆角：由 DWM 绘制 12px 窗口轮廓；根 `CardSurface` 必须保持
`CornerRadius="0"`、`BorderThickness="0"`，不得再叠一层 XAML 圆角或描边。DWM 边缘颜色要与
卡片表面 RGB 一致，不能用透明边框，否则部分多屏 / DPI 组合会在顶部圆角端点留下亮点。
卡片内部磁贴仍用 8px。

WinUI 纵向滚动条共用约 6 DIP 的圆角滑块，HTML 预览使用同宽的网页滑块。全宽设置页的滚动条靠主窗口内容区右边缘。桌面分区的卡片栏和剪贴板历史各用独立右侧列，滑块随对应列表移动。内容可滚动时滑块保持可见。

### 5.5.1 快捷键与元素取舍

- **所有快捷键输入框都放在页面最外层的卡片里**，不要折叠进 `SettingsExpander`——
  快捷键是用户最常改的东西，藏一层就要多点一次。
- 每加一个控件都要能回答"没有它用户会怎样"。纯说明性的卡片、只显示不操作的状态文字，
  合并进页面副标题或工具条的计数里，不要单独占一张卡片。
- 数值设置只保留会改变布局结果的，并且**同一维度只给一个输入框**：卡片离屏幕边缘、卡片之间、
  每行图标数。

### 5.6 其它硬性约定

- 全部文案使用简体中文。
- 不要设 `Application.RequestedTheme`，主题走 `ThemeService` 应用到各窗口根元素。
- `ContentDialog` 必须指定 `XamlRoot`；每个窗口设置 `Assets\AppIcon.ico`。
- 新窗口实现 `IUiStyleShell` 并注册到 `UiStyleService`，用 `ApplyUiStyleSurfaces()` 刷新表面。
  **自己管理窗口背景的窗口（桌面卡片）只能用 `RegisterShell()`**，理由见 7.4。
- 必须以普通用户权限运行：管理员进程收不到资源管理器的文件拖放。

### 5.7 改完 UI 的检查清单

- [ ] 页面用的是 `PageRootStyle` + `PageHeaderStyle`（表头 Auto，主体 `*`）
- [ ] 主体第一块是小节标题行（`PageSectionHeaderFirstTextStyle` 或 `PageToolbarFirstStyle`），帮助内容在最后的「使用方法」小节
- [ ] 列表工具条是 `PageToolbarButtonStyle` 按钮 + 「更多」菜单，没有 `CommandBar`
- [ ] 页面里没有写死的 `Margin` / `Padding` / `CornerRadius` / `FontSize`，也没有 `MaxWidth`
- [ ] 列表撑满主体高度，且有空状态提示
- [ ] 圆角：内容区及悬停提示 12、卡片 10、内部小块 8
- [ ] **窗口最大化后逐页切换**，标题左边距、顶部位置不跳动
- [ ] 内容区颜色只比外壳深一档，圆角缺口没有第三种颜色

---

## 6. WinUI 3 注意事项

- 显示前用 DWM Cloak，渲染完两帧再解除，避免首帧白闪；同时关掉系统过渡动画。
- 无标题栏弹窗用扩展内容标题栏，保留 DWM 边框与圆角。
- 贴合内容的小窗口用 Win32 调尺寸，并处理最小跟踪尺寸。
- 自适应尺寸先 `Measure` 再用 `DesiredSize`，不要拿当前 `ActualWidth/Height` 当期望尺寸。
- 标题栏左右系统占位统一由 `WindowHelper.HookTitleBarPadding` 处理。
- 主窗口用原生标题栏 + DWM 非客户区拖动，自绘标题栏会掉帧。
- 拖动过程中不要在光标正下方新建 / 显示窗口，系统会切换拖放目标并重绘预览。

---

## 7. 桌面分区卡片

### 7.1 数据流：原地不动，只是不显示

**卡片不搬文件。** 桌面上的东西永远待在 `桌面\xxx`，路径一个字节都不变；桌面之所以干净，
是因为程序关掉了系统的「显示桌面图标」。2026-09-07 换成这套机制，理由见本节末尾。

- **`Services/DesktopIconVisibilityService`**：桌面图标显隐。切换靠给 `SHELLDLL_DefView` 发
  `WM_COMMAND 0x7402`（就是右键菜单那条命令，**翻转**语义，所以要先读状态），当前状态读注册表
  `HKCU\...\Explorer\Advanced\HideIcons`。`SHELLDLL_DefView` 一般挂在 `Progman` 下，
  开壁纸动画 / 多屏时会跑到某个 `WorkerW` 下，找不到要遍历。
  **卡片是独立 HWND，不受这个开关影响**（实测）。
- **`DesktopCollectService`**：枚举用户桌面 + 公共桌面，跳过 `desktop.ini` 和用户自己设了
  隐藏/系统属性的项，按规则**实时分组**（`GroupByZone`）。桌面只枚举一次，9 张卡片共用同一份快照。
- **`Services/DesktopShellItems`**：补上**系统虚拟图标**（此电脑 / 回收站 / 网络 / 控制面板）。
  “用户的文件”会显示为当前账户名（例如“陈”），不加入分区。上述虚拟项在桌面文件夹里没有文件，
  枚举目录一个也看不到；桌面图标一关，不补进卡片
  用户就再也点不到了。用 Shell 解析名 `::{CLSID}` 当 Path，显示名和图标通过 PIDL 找 Shell 要
  （`SHParseDisplayName` + `SHGetFileInfo` 带 `SHGFI_PIDL`），打开走 `explorer.exe shell:::{CLSID}`。
  是否启用读注册表 `HideDesktopIcons\NewStartPanel`（值 1 = 用户在「桌面图标设置」里关掉了）。
  **取图标必须两条路都试**：`SHGFI_PIDL | SHGFI_ICON` 在本程序进程里对控制面板 / 回收站 /
  网络**都不返回句柄**（错误日志里有记录，但同样的调用在普通测试进程里是成功的），所以要退到
  `SHGFI_SYSICONINDEX` + `ImageList_GetIcon` 从系统图像列表取。
  **绝对不要再拿 `SHGetStockIconInfo` 兜底**：2026-09-12 之前那版就是这么写的，而且 SIID 给错了
  ——控制面板写成 22（`SIID_FIND`，放大镜）、此电脑写成 15（`SIID_SERVER`，服务器机箱），
  Shell 里**根本没有**「控制面板」对应的库存图标。结果卡片上的控制面板变成一个放大镜，
  用户一眼就看出不对。取不到就宁可空着，也别画一个错的。
- **`DesktopZoneMatcher`**：优先匹配显式指定的图标。软件快捷方式和可执行文件会查找本地
  `DesktopAppCatalog`，支持常用软件中英文名称及版本、架构和快捷方式后缀。用户配置的关键词优先，
  词表中的精确名称优先于默认的宽泛关键词。未识别的项目仍可按关键词、游戏协议、扩展名或兜底规则分组。
  关键词以 `.` 开头视为扩展名，`steam://` 规则匹配对应的 `.url` 目标。
  **目录例外**：对文件夹，「文件夹」规则排在名称关键词之前。2026-09-12 用户反馈：桌面上
  一个叫「AI Project Unity」的工程目录因为名字含 `Unity` 被分进了「三维与引擎」；对文件夹
  来说，名字里出现软件名多半说明它是那个软件的工程 / 数据目录，不是软件本身。想让某个
  文件夹归到软件分区，拖过去即可——显式清单优先级最高，不受这条影响。
  **压缩包例外**：`.zip .rar .7z .tar .gz .iso .cab` 的扩展名规则同样排在名称关键词之前
  （前提是某个分区配了该扩展名）。2026-10-03 用户反馈：桌面上的「AI Project Unity.rar」
  因名字含 `Unity` 被分进「三维与引擎」，没进「文件夹与文件」。
- **同名去重按名称，不按路径**：安装程序常常同时往「当前用户桌面」和「公共桌面」写同名
  快捷方式（例如极空间，两个 `.lnk` 指向同一个 exe），按路径去重会让卡片里出现两个一模一样
  的图标。`DesktopFolders()` 把用户桌面排在前面，先到先得 = 保留用户桌面那一个。
- **兜底不能丢**：桌面图标整体隐藏后，任何一项都必须落进某张卡片，否则它就彻底没有入口了。
  所以 `GroupByZone` 在规则没命中时兜底到**最后一个分区**，而不是像旧版那样跳过。
- **分区归属**只存一处：配置里每个分区的显式清单 `DesktopZone.Items`。拖动换区 =
  `PinItemToZone` 改这个清单，**不动文件**，也因此不会再有「移动失败 / 重名冲突 / 文件被占用」。

**为什么放弃旧的物理移动**：旧版把桌面项目搬进 `%USERPROFILE%\WinTools\<分区名>\`，用
`collected.json` 记账。它改变文件真实路径，还会和正在写盘的下载、正打开着文件的程序抢占用——
用户把图片下载到桌面、它立刻被搬走，这正是 2026-09-07 推翻这套机制的直接原因。
`MigrateLegacyManagedItems` 负责一次性把旧数据搬回桌面并把归属写进显式清单，
旧日志改名存档为 `collected.json.migrated-<时间戳>`，不删除。

**迁移踩过的坑（已修，别再犯）**：第一版按 `collected.json` 里的 `Source` 原路径还原，
结果 62 项里有 13 项的来源是早年从 DeskBox 导入的 `%USERPROFILE%\DeskBox\...`，
被送回了桌面**之外**——既不在桌面也不在卡片里，等于凭空消失。现在一律落到当前用户桌面。

**「双击桌面返回」会受牵连**：`DesktopClickService.IsDesktopBlankArea` 原本要求
`WindowFromPoint` 返回 `SysListView32`。图标隐藏后 Explorer 把 ListView 一起藏了，
拿到的是 `SHELLDLL_DefView` / `WorkerW` / `Progman`，判定直接失败、功能全废（用户当场就发现了）。
现在这三个类名一律视为空白处——图标都没了，本来也不存在「点到图标」这回事。

### 7.2 文件监视：只剩一个监视器

**整个程序只有一个 `FileSystemWatcher`**，在 `DesktopCardManager` 里盯着桌面目录，
650ms 防抖后 `SyncAsync()` → 重新枚举桌面 → 刷新所有卡片。

它只听 `FileName | DirectoryName`（增删、改名），**不要加回 `Size` / `Changed`**：分组只看名字和
属性，已加载的图标按路径复用，文件内容变了卡片不会有任何变化。以前带着 `Size`，桌面上的文件
一写盘（下载、导出、Office 自动保存）就每块写入都往 UI 线程投一次事件，写完还要白同步一遍。

2026-09-07 之前是两个：桌面目录一个，外加**每张卡片各自监视自己的托管目录**。
后者随物理收纳机制一起删了——现在卡片的内容全部来自桌面这一个目录，再给 9 张卡片各挂一个
监视同一个目录的 watcher 纯属浪费，而且旧结构里卡片会在目录事件后**立即**
`RefreshContent()`、然后才通知管理器防抖同步，等于「管理器有防抖」但实际刷新没有防抖，
一次拖放要重复刷好几轮（当时列为技术债，现在随结构变化自然消失）。

拖放换区**不产生文件事件**（只改配置里的显式清单），所以卡片在 Drop 成功后要自己
`ContentChanged?.Invoke(...)`，不能等监视器。

图标拖动期间暂缓清空源卡片集合，拖动结束后再读取目录变化，以免破坏拖动状态。

桌面图标处于显示状态时，系统正在编辑图标名称会暂缓同步。图标隐藏时，在桌面新建使用系统默认名称的文件夹，分区会在桌面仍处于前台时打开重命名输入框，确认后按新名称同步。

`DesktopCardWindow.RefreshContent` 按路径复用旧的 `CardItem`，保留已加载的图标；图标解析
结果另有一层进程内缓存（键为路径 + 最后写入时间，上限 512 条）。桌面动一个文件不该让
整张卡片重新走一遍 Shell / `WScript.Shell` 图标解析（单个 `.lnk` 几十毫秒）。

### 7.3 分区归属：拖放换区与预设文件

- **分区内排序**：按住图标拖到同一卡片的目标位置，支持跨行插入，图标仍按网格排列。
  同卡片内完全交给 GridView 的 `CanReorderItems`，使用和设置页分区排序相同的 Fluent 插入间隙、
  实时让位与缓动；自定义 `DragOver` / `Drop` 只处理跨卡片移动，不能拦截同卡片事件。
  系统虚拟图标始终排在最前，文件夹集中为一组，普通文件优先按扩展名分组；同一组内部才使用
  用户拖动顺序，再按名称兜底。松手后将文件名顺序保存到
  `%LOCALAPPDATA%\WinTools\card-item-order.json`，
  刷新和重启按上述分组及组内顺序显示，不改文件名或归属规则。
  当前顺序按分区名保存，分区改名后尚不迁移这份顺序；预设也暂不包含它。
- **图标交互**：文件、文件夹与系统虚拟图标都必须双击打开，单击只用于选择或准备拖动。
- **右键菜单**（2026-09-24 重做，`DesktopCardWindow.ItemMenu.cs`）：结构和文案对齐 Windows 11 新式菜单，
  外加一组卡片功能。
  - `CommandBarFlyout`（`AlwaysExpanded`）：顶部图标行是剪切 / 复制 / 重命名 / 共享（仅文件）/ 删除；
    列表按 Windows 的顺序排：打开、打开方式（普通文件）、以管理员身份运行（exe / bat / cmd / com / msc
    及指向它们的快捷方式）、打开文件所在的位置（快捷方式）、固定到“开始”、清空回收站（仅回收站）、
    压缩为 ZIP 文件、复制文件地址、属性、在终端中打开（文件夹，装了 Windows 终端时）。分隔线后是卡片功能：
    移动到分区（与拖到另一张卡片等效，系统图标按显示名归属）、在桌面文件夹中显示、恢复默认排序、刷新
    （重取本卡图标并同步）、分区设置。最后一项永远是「显示更多选项」，弹出 Shell `IContextMenu` 原生菜单，
    不能用跳转到资源管理器代替，否则发送到、各种第三方扩展会丢失。
  - **文案取自系统资源**（`Windows.UI.FileExplorer.dll.mui`、`shell32.dll.mui`、`windows.storage.dll.mui`、
    `explorerframe.dll.mui`），例如「复制文件地址」「固定到“开始”」「显示更多选项」「剪切(Ctrl+X)」，不要自己改说法。
  - 快捷键与资源管理器一致：Enter 打开、F2、Delete、Ctrl+C / Ctrl+X、Ctrl+Shift+C、Alt+Enter；
    菜单键出新式菜单，Shift+F10 直接出完整系统菜单（新式菜单里就标着它）。挂在 `ItemsGrid` 上，
    键盘发起的请求从获得焦点的 `GridViewItem` 冒泡，挂在模板元素上收不到。
  - **不要先枚举整套系统菜单再挑项**：第三方扩展太多，桌面 .lnk 实测冷启动 1.6 秒、之后每次约 0.95 秒。
    只有「固定到“开始”」「共享」借用系统扩展，且只创建那一个处理器（`ShellContextMenu.QueryHandler`，
    首次约 90ms、之后 1–15ms）；固定状态由处理器当场给出文字（已固定时是「从“开始”菜单取消固定」）。
    其余动作直接调 Shell API（`Services/ShellItemActions.cs`）。剪切 / 复制用 WinRT 剪贴板放入文件
    并标明移动 / 复制，资源管理器粘贴时照此处理。
  - 做不到、留给「显示更多选项」的：固定到任务栏（系统只允许资源管理器自己调用）、
    固定到快速访问 / 添加到收藏夹（取消固定的命令是动态提供的，拿不到可靠状态）。
  - 菜单**每次右键现建**，关闭即释放。**不要放回 DataTemplate**：每个图标各带一份菜单，
    71 个图标实测多占约 4MB。
- **重命名**（2026-09-18）：弹出一个 240dip 宽的输入框（回车确认、Esc 取消），不做资源管理器式
  的就地编辑——格子只有 76dip 宽看不全名字，按下去还会先被 GridView 当成拖动起手。弹层以图标为锚点，由系统按屏幕边缘安排位置，不受窄卡片边界约束；弹层无描边，四边留 4 DIP。编辑的是
  **不含扩展名**的名字（与卡片显示一致），提交时拼回原扩展名，`.lnk` 不会被改丢。实际改名走
  `SHFileOperation(FO_RENAME)`，但非法字符、重名、以空格/点结尾都先在托管侧校验，这样能给出
  不同的提示。改完要调 `CardItemOrderStore.Rename` 换掉顺序表里的旧文件名（顺序表按文件名记，
  不换的话图标会掉到同类末尾），再通知管理器同步——改名后可能按关键字匹配到别的分区了。
- **悬停圆角**：图标容器显式引用 `PageInnerCornerRadius`（8px），文件名提示使用
  `PageDesktopToolTipStyle`（12px）。自定义样式分别继承 `DefaultGridViewItemStyle` 和
  `DefaultToolTipStyle`，避免退回旧模板；不要只改资源键或控件属性而忽略实际绘制模板。

- **分区工具栏**：常用区只保留「新建」；预设导入导出、手动同步、恢复默认和全部还原
  属于低频操作，统一放在右侧的「更多」菜单，不要再铺成一整排按钮。这里使用
  `PageToolbarButtonStyle` / `PageToolbarIconButtonStyle` 的普通按钮，不使用 `CommandBar`
  自动生成的 `MoreButton`；后者会采用直角、顶部对齐的系统内部模板。工具栏按钮常态下
  背景与边框必须透明，只显示文字 / 图标；鼠标悬浮或按下时才显示 10px 圆角底框。
- **托盘右键菜单**也有一个「同步桌面」，与「更多」菜单里的同名项走同一条路径
  （`MainWindow.SyncDesktopCardsFromTray`）。分区总开关没开时该项**置灰**，不弹对话框——
  托盘菜单没有可用的 `XamlRoot`，`ContentDialog` 弹不出来。两处文案必须保持一致。
- **分区编辑**：右键分区卡片只显示「重命名 / 删除」，不使用右侧编辑面板，也不在工具栏
  重复提供编辑和删除。私人使用模式不显示文件清单或自定义关键词规则；分区中的项目一律
  在桌面卡片之间直接拖动。重命名必须同时迁移
  `%USERPROFILE%\WinTools\<分区名>` 托管目录及 `collected.json` 中的记录，不能让文件失联。
- **分区列表布局**：设置页中的分区卡片不得固定宽度。`Zones_SizeChanged` 按列表可用宽度
  动态计算 2～4 列，并把宽度均分给 `ItemsWrapGrid`；窄窗口两列，空间增加后自动变为三、四列。
  计算时必须为滚动条、边框和像素取整预留安全宽度，并直接更新当前面板；不要把每次
  `SizeChanged` 都异步排队，否则拖动窗口边框时会因溢出或旧尺寸回放短暂闪成一列。
- **拖放换区**：卡片之间可以直接拖图标。`DesktopCardWindow.ItemsGrid_Drop` 只上报目标分区，
  由 `DesktopCardManager` 调 `DesktopCollectService.PinItemToZone` 把项目写进目标分区的
  `Items` 显式清单，并从其它分区清单摘掉；文件始终留在桌面原路径，不再调用物理移动逻辑。
  **显式清单这一步不能省**：它是 `DesktopZoneMatcher` 的第一优先级，否则下次同步会按关键词
  把用户刚拖过去的项目重新分回原分区。管理器随后刷新卡片并通知设置页重新载入分区列表，
  避免页面里的旧配置副本在下次保存时覆盖拖放结果。
- **预设文件**：分区工具条上的「保存到预设」把当前分区列表（name / keywords / items）
  导出成独立 JSON；「从预设恢复」读回来替换当前分区，并用 `DesktopZoneMatcher`
  把已收纳项目按新分区重新分配。与「恢复默认分区」的区别：后者用的是内置推荐分类。

### 7.4 卡片窗口的材质（Mica）

卡片用的是**显式 `MicaController`**，不是 `Window.SystemBackdrop`：系统默认的 `MicaBackdrop`
在窗口失焦后会变成不透明灰，而分区卡片永远不激活（所有 `SetWindowPos` 都带 `SWP_NOACTIVATE`），
用默认背景等于永远是灰的。由此派生两条硬性规则：

- 任何人只要给卡片窗口设一次 `SystemBackdrop = new MicaBackdrop()`，WinUI 就会抢走合成目标，
  卡片的 Mica **直接消失**。所以卡片只用 `UiStyleService.RegisterShell()` 订阅样式刷新，
  **不能**用 `Register(Window)`——后者会调 `ApplyWindowBackdrop` 替它设背景。
- `SystemBackdrop = null` 只能在首次创建并连接显式 `MicaController` 之前执行一次。控制器已经连接后
  再清空会让合成目标失效，但 `_micaAttached` 仍保持为真；此后切换主题时卡片会直接露出黑色底层。
- **任务栏弹窗（悬浮暂存、音频设备）同样要保持 Mica**（2026-10-02）：点开后焦点常被任务栏抢回，窗口一失焦
  默认 `MicaBackdrop` 就退成灰色。这两个窗口在构造时调 `WindowHelper.EnablePersistentMica(this)`，此后
  `ApplyWindowBackdrop` 自动走显式 `MicaController` + 恒 `IsInputActive`；不要再手动给它们设 `SystemBackdrop`。
  遮罩要薄，否则 Mica 看不出来：窗口外层 `GetMicaPopupBrush` 只铺约 22% 黑，窗口里的内容面板用
  `GetMicaPanelBrush` / `CardBackgroundFillColorDefaultBrush`（白 5%），不要再铺不透明的 `CodexSurfaceBrush`。
- **任务栏弹窗动画不掉帧的约定**（2026-10-02，`PopupAnimator`）：动画由 `CompositionTarget.Rendering` 逐帧驱动
  （16ms 的 `DispatcherQueueTimer` 实际约 15.6ms 精度，帧间隔 16 / 31ms 交替会掉帧；33ms 定时器只做兜底）；
  窗口要在首次点击前预热（音频弹窗由信息条首次显示后 `WarmAudioPicker` 在空闲时创建并屏幕外初始化）；
  动画进行中不要改控件内容（音频弹窗等动画走完才填设备列表）；尺寸没变就别调 `AppWindow.Resize`。
- 音频弹窗的下拉框**不要先置灰再恢复**：预热时就读好设备列表，弹出时直接可选；后台刷新只在设备列表真的变了才原地更新（`_shownSignature`），否则会看到「灰色 → 突然可选」的跳变。
- **弹窗高度要以 DWM 可见边界为准**（2026-10-02 实测）：窗口矩形（`AppWindow.Size` / `GetWindowRect`）底部有一圈约 8 像素的不可见边框，
  按矩形高度对齐内容会让最下面的留白被裁掉。`FitHeightToContent` 用 `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)` 核对并向上加高。
  验证别靠肉眼：截图后沿窗口中线取像素，灰框底边下面应有约 8~10px 的窗口底色（深色下 28,30,33），而不是直接变成窗外的颜色。
- 音频弹窗布局：窗口标题 14 粗体 > 内层淡卡片面板（`CardBackgroundFillColorDefaultBrush`，层级靠它体现，别去掉）> 分组小标题（`PageCaptionTextStyle`，12 次要色，不能与标题同字号）> 下拉框。窗口高度由 `MeasureHeight` 按内容测量，状态文字与「更多声音设置」同一行（不改变高度）。
- 任务栏的「音频切换」入口默认开启，在「任务栏信息」的快捷入口中调整；音频设备选择会自动记住。
- `WS_EX_LAYERED` 与 Mica **不能共存**：常驻分层样式会让卡片彻底失去材质（整窗变成纯色）。
  淡入淡出要用分层透明度，就只能在动画期间临时加、动画一结束立刻摘（见 7.5）。

### 7.5 出现与收起动画

启动时**不要**边加载边显示，否则用户会看到一批黑方块逐个变成卡片。正确顺序在
`DesktopCardManager.SyncCards`：

1. 每张卡片 `PresentCloaked()`——窗口 Show 但保持 DWM Cloak，布局 / Mica / 图标都在后台合成；
2. 等待每张卡片的 XAML `Loaded`，让多屏 DPI 信息就绪，重新应用尺寸后再 `Layout(...)`；
3. 等待全部卡片的图标任务（单卡最多 1.5s 超时）后**一起**揭示，再等两帧解除 Cloak 并淡入。

不要再逐张错开揭示，那是旧版"逐个加载"的观感。快捷键呼出与启动揭示共用同一个
`PlayRevealAnimation`，两处观感必须完全一致。

设置页关闭后再次开启分区时，复用的旧窗口也必须调用 `PresentCloaked()`：先临时进入
`WS_EX_LAYERED` 并把整窗 alpha 压到 0，再 `Show()`，随后与新窗口一起走
`FinalizeInitialLayoutAndRevealAsync`。关闭功能时先播放同一套 200ms 整窗渐隐，完成后才
`AppWindow.Hide()`；不得直接 Show/Hide。用 transition version 防止用户快速反向切换时，
上一轮淡出在最后误把新一轮窗口隐藏。

动画本身：**淡入 300ms 减速（`1-(1-t)³`），收起 200ms 加速（`t³`）**，做的是**窗口级透明度**
（`WS_EX_LAYERED` + `SetLayeredWindowAttributes`，16ms 的 `DispatcherQueueTimer` 推 alpha），
收起动画播完才取消置顶并降到后台，不能先改 Z 序再播。踩过的坑：

- 动 `ShellRoot.Opacity` / Storyboard **完全没用**。卡片屏幕上的颜色主要由窗口的 Mica 背景
  画出来，它在 XAML 内容之下，XAML 透明度碰不到它；把 ShellRoot 淡到 0，屏幕上仍是一个完整的
  Mica 矩形，肉眼就是"动画失效"。同理缩放也只缩内容，Mica 外框尺寸不变，看起来像卡片在固定
  边框里"往里缩"。
- 抬升 / 解除 Cloak **之前**先把 alpha 压到 0（`PrepareFadeIn`）。反过来窗口会先以不透明状态
  露一帧，观感是"按下快捷键先闪一下，然后才慢慢淡入"。
- 分层样式加在动画开始、摘在动画结束：淡入在动画完成时摘，收起在**降完 Z 序之后**再摘，
  否则摘掉的瞬间会闪一下完整卡片。
- 如果以后要改回 XAML 动画：用 `SplineDoubleKeyFrame` 复刻 `cubic-bezier` 时不要插
  `DiscreteDoubleKeyFrame` 当起点，离散帧会把整条动画降级成 dependent animation 被直接跳过。

实测曲线（截屏采样卡片区域平均亮度）：呼出 `48 → 16.5 → 29.1 → 39.9 → 46.5 → 48`（约 280ms），
收起 `50.3 → 48.9 → 45.1 → 40.3 → 33.3`（约 250ms）。

### 7.6 呼出、置顶与自动收起

桌面卡片启动、重新开启和刷新时使用 `AppWindow.Show(activateWindow: false)`，普通状态下立即
降到 `HWND_BOTTOM`，在解除 Cloak 和淡入之前完成置底，避免启动后遮住其它应用或抢走焦点。
快捷键 / 分区库主动呼出时保留 `TOPMOST`，刷新内容不会把正在操作的卡片降回后台。

2026-11-09（本地 v1.3.37）：Debug 构建 0 警告 / 0 错误，Release 构建成功，已重启
`artifacts/release/win-x64/WinTools.exe`。两种构建的只读 HWND 检查均确认 9 张可见卡片
非置顶，且位于全部 3 个可见应用窗口之后；截图确认应用可遮挡卡片。记录在
`artifacts/desktop-card-startup-qa/`；快捷键呼出与鼠标交互仍需用户真机确认。
同日正式发布检查：`Preview.Tests`、`Reliability.Tests` 及模型预览脚本语法检查通过。
v1.3.37 安装包覆盖安装退出码 0，已从 `%LOCALAPPDATA%/Programs/WinTools` 启动，
EXE / DLL / PRI / 原生扩展与发布目录哈希一致；安装版只读检查确认 9 张卡片位于全部
2 个可见应用窗口之后，截图为 `artifacts/desktop-card-startup-qa/installed.png`。

桌面分区快捷键（默认 `Ctrl+Alt+Shift+F12`，避免占用常见的单键 F1～F12；加载配置时只把历史
默认值 `Ctrl+Alt+D` 迁移到新值，不覆盖用户自定义）无论当前在桌面还是其它应用都响应：

- 第一次按用 `HWND_TOPMOST` 呼出并**保持置顶**；第二次先 `HWND_NOTOPMOST` 取消置顶，
  再 `HWND_BOTTOM` 降回后台。调用均带 `SWP_NOACTIVATE`，不抢输入焦点。
  不能在第一次调用里立即取消置顶，否则当前前台窗口会马上重新盖住卡片，视觉上等于没响应。
- `RaiseToFront` 置顶后必须**回读 `WS_EX_TOPMOST` 自检**：长时间运行后个别卡片窗口会进入
  「SetWindowPos 返回成功但扩展样式设不上」的状态（外部进程调用同样失败，重启程序才恢复），
  表现为**某一个分区一直不出现**。自检失败时先 NOTOPMOST 再 TOPMOST，仍失败就 Hide/Show
  一次复位，最后还失败才写错误日志。
- **自动收起**：呼出时记录当时的前台 HWND，并以 60ms 周期观察，满足其一即收起——前台窗口
  换成了别的窗口，或者用户在**卡片以外**的任何位置按下了鼠标（`GetAsyncKeyState` 的
  "自上次查询以来按下过"标志 + 光标命中测试）。只比前台 HWND 是不够的：呼出后最常见的动作
  就是点回呼出时那个窗口，前台 HWND 根本没变，卡片会一直盖着收不起来。反过来，前台切到
  卡片自身（点卡片空白、拖图标）不算"点到别处"。进入监测前要先把遗留的点击标志读掉，
  否则第一个 tick 就把刚呼出的卡片收回去。再次按快捷键仍可手动收起，计时器必须同步停止。
- **"点到别处"不能只用卡片矩形判定**（2026-09-18 修）。九张卡片是九个独立 HWND，按矩形判
  会把这些明明还在操作卡片的动作误判成"点走了"，用户感受就是"刚呼出来，一点就整批消失"：
  - 卡片**之间的缝隙**（默认 gap 16dip）落在所有矩形之外——A/B 实测，旧逻辑点一下缝隙，
    置顶卡片数直接 9 → 0；
  - 右键菜单、工具提示是**独立顶层窗口**，位置大多超出卡片矩形，点菜单项 = 点到别处。

  判定改成三层：卡片矩形 → `WindowFromPoint` + 属主链（认出卡片自己的弹出窗口）→
  整批卡片的包围盒。前台窗口的判定同样要认弹出窗口（`IsOwnCardOrPopup`）。

### 7.6.1 图标的选中态

`GridView` 用 `SelectionMode="Single"`，单击选中并保留高亮，双击打开（`DoubleTapped`），
和 Windows 桌面一致。此前是 `SelectionMode="None"`，只有 hover 有反馈，鼠标一移开就什么都
看不出来，用户无法判断自己选中了哪个。三个配套细节：

- 选中底色必须自己覆盖 `GridViewItemBackgroundSelected` 系列主题资源（系统主题色 35% 透明）。
  默认值在 Mica 表面上几乎看不见。
- 九张卡片是九个独立 `GridView`，互不知情。卡片选中后要通过 `ItemSelected` 事件通知管理器
  把**其余卡片的选中清掉**，否则会同时亮好几个。收起整批卡片时一并清空。
- "点空白处取消选中"要用 **`PointerPressed` + `AddHandler(handledEventsToo: true)`**，
  不能用 `Tapped`：落在 `GridView` 空白区域的点击会被它内部的 ScrollViewer 当成平移手势吃掉，
  `Tapped` 一次都不会触发（实测埋点里只有点在图标上时才有记录）。

### 7.6.2 卡片尺寸：四边等距与按行自适应行高

2026-09-18 一次性修了三个互相牵连的尺寸问题，数字都是实测的：

- **窗口矩形 ≠ 可见客户区。** Win11 的窗口矩形外面还有一圈透明拖拽边框（125% 下左右各 9px、
  底部 9px），`AppWindow.Move/Resize` 操作的是窗口矩形。以前把 DIP 尺寸直接当窗口尺寸下发，
  等于内容区被吃掉一圈：最后一行的选中框底边被裁掉，卡片之间的可见间距也比设置值大了 18px。
  现在 `TargetWindowRect` 用 `GetWindowRect` / `GetClientRect` / `ClientToScreen` 量出这圈边框，
  把矩形**外扩**后下发，让客户区正好等于布局算出来的 DIP 矩形。
- **四边等距。** 宽度公式原来每列多给 `ItemMarginDip * 2`（8dip），可 `ItemContainerStyle` 早把
  GridViewItem 的 Margin/Padding 清零了，容器实测就是 76dip。多出的 24dip 因为面板左对齐全堆在
  右边——左留白 8、右留白 32。现在宽度 = 列数 × 76 + 2 × 8，XAML 的内边距四边统一为 8。
- **按行自适应行高**（`CardTilesPanel`）。`ItemsWrapGrid` 是均匀网格，所有格子必须按"两行
  文件名"留高度，单行的行下面就空一截。改用自定义面板：列宽固定，**每行高度取这一行最高的格子**，
  和 Windows 桌面一致。卡片高度因此算不出来，只能等面板量完再读（`ApplyMeasuredContentHeight`），
  读到后发 `SizeChangedByContent` 让管理器**只重排位置**——不能走 `ContentChanged`，那条路会重新
  刷内容 → 重新测量 → 又报高度变化，两边互相喂事件停不下来。WinUI 会把每个格子的高度向上取整到
  整像素（86dip@125% = 107.5px → 实占 108px），测量值天然包含这点，不会再裁最后一行。

换面板的代价是**卡片内拖动排序必须自己做**：内置重排只认 `ItemsWrapGrid` / `ItemsStackPanel`，
换成自定义面板后拖得起来、松手不插入（实现 `IInsertionPanel` 也不够）。现在在 Drop 里用
`CardTilesPanel.GetInsertionIndex` 算插入点、直接 `_items.Move`。**`CanReorderItems` 仍须保持
True**——设成 False 后拖动会话不再把 DragOver/Drop 发回源列表（埋点只剩 Starting →
Completed(None)），自己处理也收不到。合成鼠标输入能驱动这条链路，可以用来做回归测试
（旧版作对照组时同一套拖动能重排）。

### 7.6.3 放不下时逐级收紧（`DesktopCardLayout.Fit`）

分辨率 / 缩放变小后，所有卡片可能排不进工作区。以前只会"一列排不下就新开一列"，列数用完后卡片
重叠或挤出屏幕。现在每一级只在上一级放不下时才启用，空间够了自动回到设置值（设置本身不改写）：

1. 严格按顺序排（原行为，放得下就一点不变）；
2. 见缝插针：后面的卡片优先塞进前面某一列底部的空位；
3. 间距与边距收到 12、再收到 8（取 `min(设置值, 档位)`，不会比设置值更大）；
4. 卡片限高：从一整列高度起每档 40 DIP 往下压（最矮 `MinCardHeight`=160），直到放得下；被压矮的卡片
   在内部滚动（`GridView` 的 `VerticalScrollBarVisibility=Auto`）。任何一级下，高于一整列的卡片都会被压到一列高。

- 排版按 `DesktopCardWindow.NaturalDipHeight`（内容完全展开的高度）算，限高通过 `SetHeightCap`
  记在卡片上，`DipHeight = min(自然高度, 限高)`，随后由 `PlaceAt` 和位置一起落到窗口上，
  所以仍然是一次 `MoveAndResize`，显示变化重排的「一张一让步」流程不受影响。
- 测量值（`ApplyMeasuredContentHeight`）只更新自然高度。`GridView` 的滚动条设为 Auto 而不是
  Disabled：Disabled 会让面板按视口高度测量，限高后读到的"内容高度"就被压缩了。
- 回归：`dotnet run --project tests/DesktopCardLayout.Tests`（含 `Fit` 各级与不重叠 / 不出屏断言）。
  2026-10-03 用 900×600 DIP 的模拟工作区实测：限高卡片可滚轮滚动，正常分辨率排版与旧版一致。

### 7.7 桌面扫描与布局

卡片位置按当前屏幕工作区和设置实时计算。自动同步由防抖计时器调度，使用后台 STA 读取桌面与 Shell 项目，
在 UI 线程按当前图标顺序排好后应用。一次刷新只排序一次，旧扫描结果由版本号丢弃。

### 7.8 分辨率 / 缩放变化后的重排

卡片的位置和尺寸都是**算成物理像素写死**上去的：`ApplyAutoSize` 用当时的
`RasterizationScale` 把 DIP 乘成像素再 `Resize`，`LayoutMonitorGroup` 按当时的
`GetWorkAreaDip()` 和 gap / margin 算位置。系统改了分辨率或缩放**不会**替我们更新这些值，
必须自己监听后重排。曾经完全没有这一步，表现就是「改完分辨率要手动同步一次才正常」。

链路：`MainWindow.HotkeyWndProc`（复用已有的窗口过程子类化，不必引入
`Microsoft.Win32.SystemEvents` 依赖）接住 `WM_DISPLAYCHANGE` / `WM_DPICHANGED` /
`WM_SETTINGCHANGE`+`SPI_SETWORKAREA` → `QueueDesktopCardRelayout()` 防抖 →
`DesktopCardManager.RelayoutForDisplayChangeAsync()`。四条硬性要求：

- **必须防抖，且不能太短（现为 900ms）**。改一次分辨率 Windows 会连发好几条消息，
  远程控制软件（ToDesk / 向日葵之类）改分辨率时更是分好几步落定；防抖太短就会把一次
  改动拆成好几轮重排。
- **必须一张卡片一让步（`await Task.Yield()`），不能一口气排完。** 分辨率刚变完的那
  几秒里，一次 `MoveAndResize` 要同步走完 DWM 合成 + XAML 重排，实测 9 张 Mica 卡片
  连着做会占住 UI 线程 **11.6 秒**（2026-09-17 实测，`WinTools-startup-trace.txt`）。
  消息泵一停，Windows 就判定进程「未响应」并结束它——事件查看器里是 `AppHangB1`，
  用户看到的是「改完分辨率程序就闪退」。这是本节最重要的一条。
- **缩放只认 `GetDpiForMonitor`（主显示器有效 DPI）。** 另外两个来源在过渡期都会骗人：
  `XamlRoot.RasterizationScale` 要等 WinUI 下一帧；`GetDpiForWindow` 是**每个窗口各自**
  处理完 `WM_DPICHANGED` 才更新，于是同一轮排版里前几张卡片读到旧缩放、后几张读到新的，
  卡片被分成两组按两种尺寸摆。用错缩放算出来的像素尺寸会被永久写死在窗口上，表现就是
  卡片变窄、每行少一个图标。
- 位置和尺寸合并成一次 `AppWindow.MoveAndResize`，且目标值与当前值相同时直接跳过；
  排完一遍后再比一次显示签名（工作区 + 缩放），稳定了还要补跑一遍收尾——过渡态的尺寸
  不能留在窗口上。
- 这三条消息**只作通知**，处理完必须继续传给原窗口过程（WinUI 自己也要处理 DPI），
  不能像 `WM_HOTKEY` 那样直接 return。

### 7.9 卡片窗口的身份：工具窗口 + 空标题

一个分区一个顶层 HWND，九个分区就是九个 `WS_VISIBLE` 的顶层窗口。**`AppWindow.IsShownInSwitchers
= false` 不够**：它只在 Shell 层面挡住 Alt-Tab 和任务栏，不改扩展样式（实测卡片窗口的 ex style
是 `0x00000100`，只有 `WS_EX_WINDOWEDGE`）。凡是按 `EnumWindows` 找「应用窗口」的系统组件——
尤其是关机界面——照样把每张卡片当成一个独立应用，于是关机时列出九行同名的「桌面卡片」，
看起来像一堆进程。

因此 `ConfigureWindow` 里额外做两件事，**首次 `Show()` 之前**完成：

- `MarkAsToolWindow()` 加 `WS_EX_TOOLWINDOW`。它与 Mica **不**冲突（冲突的是 `WS_EX_LAYERED`，
  见 7.4），`SetLayered` 只翻 LAYERED 那一位，淡入淡出不受影响。
- `Title = string.Empty`。关机界面按窗口标题列条目，卡片不需要标题。

**没有**加 `WS_EX_NOACTIVATE`：卡片要接收 GridView 的拖放和点击，加这个标志的输入行为风险
远大于收益，而且它对上面的列举问题没有帮助。

`AppWindow.Closing` 里的 `e.Cancel = true`（卡片只隐藏不关闭）**必须先查 `App.IsShuttingDown`**，
见第 9 节；否则关机界面上的「结束任务」和不带 `/F` 的 taskkill 都关不掉这些窗口。

卡片窗口的外观配置走 `WindowHelper.ConfigureChromelessWindow`，**不要**改回
`ConfigurePopupTitleBar`：后者的 `ApplyWindowBackdrop`（违反 7.4，还要建一个系统背景控制器
再被卡片自己的 `MicaController` 拆掉）、`ExtendsContentIntoTitleBar` 和标题栏配色，对没有
标题栏元素的卡片全是纯开销，实测每张 87ms、九张 0.78 秒。

### 7.10 图标解析链路

`CardItem` 的图标解析跑在 **4 条后台 STA 线程**上（`IconWorkerCount`），每条线程复用自己的
`WScript.Shell` 实例（`[ThreadStatic]`，COM 单元规则决定了不能跨线程共享）。2026-09-06 实测
69 个托管项目：

| 项目 | 耗时 |
| --- | --- |
| `SHGetFileInfo` 取图标，单线程串行 | 490 ms（7.1 ms/项） |
| 同样的活，4 条 STA 线程 | **85 ms** |
| 图标转 PNG | 15 ms（可忽略，别在这里优化） |
| 51 个 `.lnk`：每项新建 `WScript.Shell` | 233 ms |
| 同上，复用一个实例 | **78 ms** |
| 69 个图标的 PNG 总大小 | 116 KB |

图标缓存目前**只在进程内**（键为路径 + 最后写入时间，上限 512 条），每次冷启动都要重跑一遍。
考虑到全部图标只有 116KB，落一份磁盘缓存是下一步的方向，但要先想清楚失效策略
（目标程序升级、系统主题与 DPI 变化）。

---

## 8. 其它功能要点

### 三指拖拽（v1.3.41，原生输入）

三指只控制左键按住与释放；位移通过 `CreateSyntheticPointerDevice2(PT_TOUCHPAD)` 和
`InjectSyntheticPointerInput` 注入一个虚拟单指触点，交给 Windows 原生 PTP 鼠标处理。
创建时仅指定 `SDCO_PHYSICAL_SIZE`，不可指定 `SDCO_TOUCHPAD_GESTURE_ONLY`（后者不会产生鼠标移动）。
参考：[微软注入选项](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ne-winuser-synthetic_device_creation_options)。

- 从 HID X/Y 的 Logical / Physical 范围、长度单位与十进制指数换算真实物理尺寸（himetric）；
  三个稳定 Contact ID 的位移均值转换为单触点移动，不读屏幕宽度猜倍率，不再使用自定义加速曲线。
  短暂漏报的手指恢复时只重新建立位置基线，不补发积攒位移。拖动锁定真实源设备，
  其它设备报告不能抢走源；仅在空闲且出现新的三指候选时选择新设备。
- 移除快 / 中 / 慢校准及校准窗口；旧配置字段仅保留以便配置兼容，不再影响速度。
  原生接口或设备物理尺寸不可用时显示原因，不静默回退旧曲线，也不修改系统触控板设置。
  接口需运行时检测，不能仅凭“Windows 11”判断可用；系统三指手势仍需设为不执行操作以避免冲突。
- 松开时先清除虚拟触点的 Confidence，再结束触点并销毁设备，最后释放左键。
  **不可只发 `POINTER_FLAG_CANCELED | CONFIDENCE`**：本机隔离实测仍会触发额外轻触点击。
  2 指瞬时漏报最多容忍 40ms；无报告 250ms、关闭功能、真实源设备移除、注入失败及退出均结束输入。
  开关与销毁操作在 Raw Input 所在线程执行，避免跨线程使用注入设备。
- `dotnet run --project tests/ThreeFinger.Tests` 检查物理单位、拼帧、ID 变化、超时与失败释放；
  `-- --device` 额外只读检查本机支持并启停 Raw Input 线程；
  `-- --native-motion` 在隔离空白测试窗产生少量真实移动及一组左键事件，验证无额外点击、按键配对与释放，
  结束关闭测试窗并恢复光标。**只有用户同意输入集成验证时才加此参数**；不自动操作 WinTools 界面。

2026-11-09：Windows 10.0.26340 上原生接口与 HID 物理尺寸检测通过；状态机检查、Raw Input 线程
启停、原生移动、静止取消无点击、左键一组按下 / 抬起及释放状态检查通过。Debug 设置页五种尺寸
静态渲染完成，截图在 `artifacts/three-finger-native-qa/ui/`。真实手指手感、文件拖放、跨屏与系统
手势冲突仍待用户真机确认，不能把输入事件检查称为这些交互已通过。
最终 Debug 构建 0 警告 / 0 错误，Release 安装包构建成功；覆盖安装退出码 0，已从
`%LOCALAPPDATA%/Programs/WinTools/WinTools.exe` 启动本地 1.3.38.0，三指功能开启，
EXE / DLL / PRI / 原生扩展与发布目录哈希一致，记录为
`artifacts/three-finger-native-qa/installed-verification.json`。本地试用阶段，真实手感确认后再决定公开发布。

v1.3.38 真机反馈：三指变成双击，未形成拖动，不能视为可用。定位发现虚拟触控板创建 / 销毁本身
会发送 `WM_INPUT_DEVICE_CHANGE`；无条件结束拖动导致循环按下 / 释放。v1.3.39 只在
`GIDC_REMOVAL` 且 `lParam` 与当前真实源设备相同时结束拖动，仅失效通知对应设备的 HID 缓存。
到达或其它设备移除均不打断手势。新增真实消息集成验证，将虚拟设备通知送回完整三指状态机：
收到 3 条通知期间，连续移动 67 像素，左键持续按住，结束时只有一组按下 / 抬起；
另有回归检查确保真实源设备拔除仍及时释放。此检查不代替真实手指操作确认。
v1.3.39 Debug 构建 0 警告 / 0 错误，Release 安装包构建成功，覆盖安装退出码 0，
已启动安装目录中的 1.3.39.0；EXE / DLL / PRI / 原生扩展哈希与发布目录一致，等待用户复验拖动。

v1.3.39 再次真机反馈仍为点击 / 窗口放大，不能视为可用。只读现场采样
`artifacts/three-finger-native-qa/hardware-live.json` 捕获 996 份报告（407 份真实三指报告）、
36 个 WinTools 标记的按键事件，即 18 组点击。**虚拟 PTP 不只发送设备通知，还会回送可被
Raw Input 解析的单指 HID 报告**；旧逻辑被这些报告切换源、释放按键，并重新准备下一次三指按下。
因此只过滤 `WM_INPUT_DEVICE_CHANGE` 不足以修复，集成检查也必须处理真正的 `WM_INPUT` 回送。
另修正 `stackalloc TouchpadContactBuilder` 未清零导致的陈旧 nullable 字段与重复 ID；异常帧只丢弃，
不将其解释为抬手，长时间没有有效帧仍走 watchdog。现场队列有 142ms 间断，因此无报告兜底
由 120ms 调为 250ms，明确的真实抬手仍即时或按 40ms 漏报容错释放。

v1.3.40 验证：
`dotnet run --project tests/ThreeFinger.Tests -- --replay artifacts/three-finger-native-qa/hardware-live.json --expected-gestures 2 --native-motion`
通过。采样在 216701ms 和 217467ms 明确降到单指，故独立预期为两段真实手势；回放产生
2 组按下 / 抬起、388 次移动，最长持续按住 1416ms。隔离实机检查在回送 23 份虚拟 HID 报告和
3 条设备通知期间仍保持一段连续拖动，只有一组按下 / 抬起。实际用户手感仍需在新安装版确认。
v1.3.40 Debug 构建 0 警告 / 0 错误，Release 安装包构建成功，覆盖安装退出码 0，
已从安装目录启动 1.3.40.0，EXE / DLL / PRI / 原生扩展与发布目录哈希一致；
新版本只读复验采样目标为 `artifacts/three-finger-native-qa/hardware-1.3.40.json`。
随后用户确认：**能持续拖动，抬手正常**。该采样记录 1815 份报告和 4 组 WinTools 按下 / 抬起，
对应按住约 963、419、433、423ms，没有其它左键按下 / 抬起事件；本机这项真机验收通过。

### 悬浮搜索

- 默认用 `Alt+Space` 呼出；关闭功能后立即注销快捷键，把组合键让回系统窗口菜单。
- `Services/AppSearchIndex.cs` 在后台 STA 线程扫描用户/公共开始菜单、桌面快捷方式和
  `shell:AppsFolder`，覆盖传统 Win32 与应用商店应用；索引缓存 10 分钟，也可在设置页手动重建。
- 支持程序名、中文全拼和拼音首字母匹配。`↑` / `↓` 选择，`Enter` 启动，`Ctrl+Enter`
  打开所在位置，`Esc` 或失去焦点关闭；没有匹配结果时，`Enter` 直接执行输入内容。
- 搜索窗口的图标解析复用桌面卡片的 `CardItem` 缓存和 STA 队列，不能另建一套同步 Shell 图标链路。

### 剪贴板历史浮窗

剪贴板浮窗把标题、操作状态、清空历史和关闭按钮放在顶部同一行。下方历史列表使用圆角内容区。从任务栏快捷栏或托盘菜单打开时，整扇窗口滑入。再次点击快捷图标、点关闭按钮、按 Esc、复制记录或失焦时下沉收起。Mica 在过渡期间随窗口移动，失焦后继续应用到窗口隐藏。动效遵循 Windows 的动画设置。

### 语音输入

「语音输入」页可分别开启快捷栏麦克风和光标旁的小球，两者共用听写快捷键。关闭语音输入总开关会暂停两个入口，重新开启后恢复各自的选择。麦克风的显示开关在「语音输入」和「快捷栏」两页同步。

文本框处于输入状态时，在**输入光标正下方**（放不下就正上方）显示麦克风小球，点一下模拟按下设置里的
语音快捷键（默认 `Win+H`，可填输入法的组合，允许只有修饰键，如 `Ctrl+Win+Shift`），再点一下再按一次。默认关闭。

- 全部在 `VoiceBallService` 的一条 MTA 后台线程：WinEvent（焦点 / 前台 / 拖动窗口）防抖 80ms 判定；
  隐藏时每 500ms 轮询前台有没有输入光标（浏览器页面内换输入框不一定发焦点事件）；显示时每 150ms 跟随光标。
  同一行内光标移动不超过三个小球宽度不跟，避免打字时小球每个字跳一下。
- **正在听（小球点亮）时不跟随光标**：语音转写持续往框里写字，跟着跑既晃眼又点不准。
- **拖动记位置**：未点亮时按住拖动（超过系统拖动阈值才算拖），松手把「小球中心相对光标底端」的偏移
  （DIP，按 100% 缩放计）写进配置 `voiceBallCustomOffset / voiceBallOffsetX / voiceBallOffsetY`；之后按该偏移摆放，
  下方超出屏幕时整体翻到光标上方。设置页「小球位置」卡片用 1/2 比例示意图标出位置，「重置」恢复默认。
  拖动回调来自小球后台线程，`App` 用启动时记下的 UI 线程 `DispatcherQueue` 切回，不能在后台线程访问 `Window.DispatcherQueue`。
- **判定依据是「有输入光标」，UIA 只负责排除**（密码框、只读、禁用）。踩过的坑：第一版只认 UIA 的 Edit /
  可写 Value+Text，结果几乎只有 Claude 能出小球——2026-09-14 实测 ChatGPT 桌面版输入框在 UIA 里是 Group，
  没有文本模式。光标来源按精度：UIA TextPattern2.GetCaretRange → MSAA `OBJID_CARET` → `GetGUIThreadInfo`
  系统光标（`Services/FocusedTextProbe`）。记事本走 UIA，Edge 地址栏 / ChatGPT 走 MSAA，均实测可用。
- **小球必须是纯 Win32 分层窗口**（`WS_EX_NOACTIVATE` + `MA_NOACTIVATE`），不要换成 WinUI 窗口：
  点击时焦点必须留在原文本框，快捷键才会发到正确的程序。实测记事本点击后前台不变，`Win+H` 面板正常弹出。
- **Mica 底色是算出来的**（`Services/MicaColorSampler`）：系统 Mica 只在窗口激活时显示材质，而小球永远不激活。
  取壁纸在小球所在屏幕位置的平均色，保留色相 / 饱和度、亮度换成 Mica 色调，再按深色 `#202020`×0.8、
  浅色 `#F3F3F3`×0.5 混合；外加 Win11 的 1px 渐变描边、柔和投影、悬停 / 按下叠色，正在听时换强调色 + 脉冲圈。
- 诊断：`%TEMP%\WinTools-voiceball-trace.on` 存在时（需重启程序），每次判定结果与原因写入
  `%TEMP%\WinTools-voiceball-trace.txt`。
- 小球状态靠点击次数自行记录，用别的方式结束语音后可能与输入法实际状态不一致；焦点离开原窗口时重置。

### 侧栏状态圆点

`UpdateNavStatusIndicators()` 里每个圆点**只反映该页的总开关**。不要再写"或者某个子功能还开着"
这类复合条件，避免页面关闭后圆点却还亮着。
实测：同一像素点从 `#4CC2FF`（开）变成 `#777A83`（关）。

### 托盘菜单

**左键单击和双击打开主窗口，右键弹这个菜单**（2026-10-02 按用户要求改回，此前是单击也弹菜单）。
单击不等双击判定（`NoLeftClickDelay = true`），双击会再触发一次「显示主窗口」，该操作是幂等的。菜单里仍保留「显示主界面」。

**打开动画方向（2026-10-02）**：H.NotifyIcon 2.2.0 的第二窗口菜单固定用 `Full` 放置，动画自上而下；任务栏在底部时应当从下往上滑出。
`FixMenuWindowSize` 里反射取库内部的 `ContextMenuFlyout`，菜单在光标上方时改成 `Top` 放置，并把宿主窗口移到菜单正下方
（弹出层位置只取决于宿主窗口上沿）。宿主窗口不能整体越出屏幕下沿，否则 WinUI 弹不出菜单——所以把它压扁到屏幕内剩余高度，
剩余不足 8px 就退回 `Full`。实测（逐帧截图）上沿从 144→60 上升、下沿不动；顺带菜单不再压住任务栏右侧的时钟。
库 2.5.0-beta 起自带同样的处理，升级后这段要重新核对（见 `ContextMenuFlyout` 属性与窗口位置是否冲突）。

菜单分三组，顺序按使用频率，退出永远在最后：

| 组 | 项 |
| --- | --- |
| 打开 | 悬浮搜索（右侧标出全局快捷键）、悬浮暂存、显示主窗口 |
| 桌面分区 | 桌面分区（`ToggleMenuFlyoutItem`，勾选 = 已开启）、同步桌面 |
| 程序 | 设置…、退出 WinTools |

菜单**只在启动时构建一次**，而配置随时会变，所以动态部分必须在每次弹出前由
`RefreshMenuState()` 重算，不能在 `BuildContextMenu` 里写死：

- 「桌面分区」的勾选状态、「同步桌面」的置灰（分区没开时同步无意义，而托盘菜单没有
  可用的 `XamlRoot`，弹不了对话框，只能置灰）；
- 「悬浮搜索」右侧的快捷键文字（`KeyboardAcceleratorTextOverride`），功能关闭时显示「已关闭」。

关掉「桌面分区」会连带把系统的「显示桌面图标」还回去（见 `DesktopCardManager.SetEnabled`），
所以这一项同时也是「我想看回桌面图标」的快捷开关。托盘改动作后要同步设置页那个
`ToggleSwitch`（`MainWindow.SetDesktopCardsEnabledFromTray`），否则用户下次打开设置页会看到相反状态。

位置与动画的坑见下面两段——那是历史遗留，别重复踩。

### 清理失效快捷方式

桌面分区页「更多」→「清理失效快捷方式」：扫出目标已不存在的桌面 `.lnk`，
**列出来（含原目标路径）让用户确认后**再一起删到回收站。

- **绝不自动删**。卸载软件留下的死快捷方式和"目标暂时读不到"从文件系统层面看是一样的。
- 误判防护（`Services/BrokenShortcutScanner`）：目标在可移动磁盘 / 网络位置 / UNC 路径 /
  未就绪的卷上，一律跳过；`TargetPath` 为空的（指向 Shell 命名空间对象，如控制面板项）也跳过。
  宁可漏报，不能误报。
- 只看 `.lnk`。`.url` 指向网址，没有「目标文件存在与否」可言。
- 解析快捷方式要 STA（`WScript.Shell` 的约束，和图标解析同源），所以扫描内部自己起一条
  STA 线程；调用方用 `Task.Run` 包一层即可，别在 UI 线程直接调。
- 删除走 `DesktopCollectService.DeleteToRecycleBin`（`FOF_ALLOWUNDO`），用户能在回收站还原。
  2026-09-12 实测：造一个指向不存在路径的 `.lnk` → 对话框正确列出 → 删除后桌面上消失、
  回收站里能找到。

### 启动路径

`App.OnLaunchedCoreAsync` 不串行 await 后台服务：`InitPerAppIme` / `InitDesktopClick` /
`DesktopContextMenuService.SetEnabled` 丢 `Task.Run`；必须在 UI 线程的 `EnsureTrayIcon` /
`InitFloatingStash` 用 `TryEnqueue` 排队。桌面卡片由 `App` 在主窗口首帧完成后才初始化，
避免多窗口创建抢占首屏。

### 资源管理器空格预览（`ExplorerPreviewService`）

- 大幅 JPEG、PNG 先按预览窗口的物理像素解码，窗口尺寸与标题栏仍按原图计算。JPEG 内嵌缩略图可用且比例匹配时先显示缩略图。
- 放大或扩大窗口后按需解码更清晰的一档，整图位图上限约 800 万像素且长边至多 4096 像素。切图、关闭时取消过期解码。

v1.3.28（2026-10-25）：位图每次打开绕过 WinUI URI 图片缓存，SVG 从当前文件流重新加载。
资源管理器文件列表焦点在预览窗口激活前记录；已取得可比较的 ShellView 却未匹配时，不再回退读取旧标签页，
无法比较句柄的兼容回退仅允许同一顶层窗口下的单个候选。Debug / Release 构建、Preview / Reliability 回归检查通过；
已覆盖安装并从安装目录启动 1.3.28，进程响应正常，EXE / DLL / PRI / 原生扩展哈希与发布目录一致。
覆盖、重命名和新增文件后的完整资源管理器交互仍待用户真机确认。

预览窗口排版（v1.3.17）：仅保留44 DIP高的单行标题栏，左侧文件名，右侧合并格式、大小、尺寸/时长、
必要的页码、文件序号和类型操作。所有格式右上角共用「打开」和「关闭」；没有独立工具栏或底部信息栏。
窄窗口将次要信息收进文件名悬停提示，修改时间也在提示内；按钮位于拖动区域之外，不能把操作区设为标题拖动区。
只有多文件上下文才显示切换提示/序号；正文尽量占满窗口剩余空间。
正文中的 ↑ ↓ / PageUp / PageDown 统一用于滚动，PDF 及 Word/PPT 页面预览中 ← / → 跳到上一页 / 下一页（首页、末页不循环），其它类型用 ← → 切文件；空格/Esc关闭，Enter默认程序打开原文件。
图片/PDF/Word/PPT 页面使用 Ctrl + 滚轮缩放，放大后按住鼠标左键拖动画面；普通滚轮继续滚动，快捷键提示收进文件名悬停提示。
按钮、滑条、文本输入框与工作表选择保留各自的键盘操作；网页里的链接、表单也不抢按键。Esc用于关闭。

音视频以允许删除的共享方式读取。关闭时先释放播放器、解码源与文件流，再播放窗口消失动画。

#### 文件类型与尺寸规范

所有格式的自动窗口尺寸均为 600–1100 DIP 宽、400–760 DIP 高，包含标题和控件。
小屏幕按当前显示器工作区的 85% 宽、82% 高取更小的上限。测量内容时使用目标宽度下的 `DesiredSize`。
文字/Markdown初始高度最多760 DIP，长内容在视图内部滚动。用户手动改尺寸后，本次打开不再自动抢改。
内容测量扣除实际客户区与外窗之间的边框差，并把边框占高计回目标尺寸，避免正文最后一行被裁切。

| 类型 | 默认内容及操作 | 尺寸与滚动 |
| --- | --- | --- |
| Markdown | 原生阅读视图；标题、段落、列表/任务项、引用、代码块、基本表格、粗斜体、链接；「源码/阅读」切换 | 780宽，正文自动换行；代码块/表格局部横滚；按内容测高 |
| 普通文字/字幕 | 可选择复制的正文；换行按钮 | 720宽、按内容测高，默认换行；保留字幕时间码 |
| 代码/脚本/配置 | 等宽原文、换行按钮 | 860宽、按内容测高，默认保留长行横滚；暂无线号/高亮 |
| JSON/XML | 格式化；失败或超过解析限制则回退限定长度的原文并说明 | 860宽；支持换行切换，不把大文件误报为不支持 |
| CSV/TSV | 原生虚拟化表格，列字母与行列数；引号内换行/双引号正确解析 | 620–1000宽；行高32，超过12行滚动；单元格显示前512字符，换行显示↵，悬停详情最多2048字符 |
| XLSX | 工作表选择、原生表格；展示已有单元格值 | 与CSV相同；不计算公式、不还原Excel格式 |
| ZIP | 名称/类型/大小列表，点击目录进入、上一级返回 | 620宽，按当前层行数测高，长名称省略；不解压/执行 |
| 文件夹 | 保持原来的系统图标、文件夹名称、总大小、递归文件/目录数量摘要 | 保留640×440默认尺寸；后台统计，关闭或切文件时取消，跳过重解析点和无权限目录 |
| DOC/DOCX/PPT/PPTX | 优先由本地 WPS 文字/演示后台生成页面，Microsoft Word/PowerPoint 作为后备；保留字体、图片、表格、幻灯片排版，支持分页、缩放和拖动 | DOCX/PPTX 先显示文字，再自动切换到首张已渲染页面；旧 DOC/PPT 先显示文件信息。没有可用组件或转换失败时保留文字/文件信息，可用默认程序打开 |
| 图片/SVG | 等比显示，Ctrl + 滚轮缩放，放大后左键拖动 | 按预览区等比适配；SVG 由系统原生解码器渲染 |
| PSD | 先显示内嵌缩略图，后台读取保存的 RGB 或灰度合成图（8 或 16 位），预览最长边至多 2048 像素 | 按原始画布尺寸布局，合成图就绪后原位替换。合成图不可用时保留缩略图，两者都不可用时显示打开提示 |
| Illustrator（.ai） | 复用 PDF 的分页、缩放和按需渲染 | 适用于带 PDF 画稿的文件。可在 Illustrator 保存时启用「创建 PDF 兼容文件」 |
| PDF | 连续分页、页码、← / → 上一页/下一页、Ctrl + 滚轮缩放、放大后左键拖动；邻近视口懒渲染 | 按首页比例适配统一窗口范围，滚动和缩放时保留外窗尺寸 |
| 视频 | 比例画面、单行控制条 | 按视频比例与控制条占高计算，控制条最多640宽 |
| 音频 | 小音乐图标、文件名、时长与播放条 | 按统一窗口下限显示 |
| HTML | WebView2，与3D共用一次惰性初始化；DOM准备好即可阅读，图片可继续加载，超时有提示 | 按统一窗口上限显示，网页自身滚动 |
| FBX / OBJ | 内置 three.js r187 离线渲染；左键旋转、滚轮缩放、右键平移，自动居中；OBJ可读取本地MTL/贴图，FBX支持嵌入贴图 | 按统一窗口上限显示，支持 128 MB 以内的网格模型；缺材质时尽量保留几何，失败显示信息卡 |
| 暂不支持/损坏/无权限 | 类型/原因/默认程序打开；空文档显示空状态 | 信息卡按统一窗口下限显示，空文本和表格保留对应视图 |

RAR/7z、旧版 Excel/WPS 专有格式和其它设计文件仍只显示信息卡，不能当作已支持渲染。Markdown是有界的阅读预览，
不执行内嵌HTML、不加载外部图片（显示图片说明）；复杂嵌套语法可切换源码。每次最多600个Markdown块，
单个Markdown表格最多100行12列；文本读取256 KB，结构化格式化读取512 KB；数据表最多1000行64列，
目录列表最多2000项，XLSX最多32张工作表/20万字符，Office XML单部件解析上限8 Mi字符。截断需明确提示。

3D采用 [three.js r187](https://github.com/mrdoob/three.js/tree/r187) 的官方 FBXLoader / OBJLoader / MTLLoader / OrbitControls，复用 WebView2，不启动额外服务、不上传模型。静态资源在 `Assets/ModelPreview`，约650 KB；许可证随包。构建源在 `scripts/model-preview`，固定依赖后执行 `npm ci --ignore-scripts`、`npm run build` 可重建；正式安装不需要 Node.js。与 [Online3DViewer](https://github.com/kovacsv/Online3DViewer) 相比省去其额外模型转换层；[ufbx](https://github.com/ufbx/ufbx) 适合后续兼容更古老FBX，但还需要独立渲染/转换。当前FBX加载器声明支持 ASCII 7.0+、Binary 6400+，不保证所有古老或损坏文件；纯点云/线条OBJ暂不作为网格预览。
模型页面仅能请求内置资源和当前文件夹的本地资源，拦截外网与任意页面跳转；模型、MTL及贴图按每次预览编号读取，避免同名文件夹切换或覆盖保存时串用旧资源。关闭时清除文件夹映射，导航空白页并释放几何、材质、纹理、Blob URL及WebGL上下文。只在首帧、视口变化或操作时绘制，静止时不跑常驻动画循环。

预览优化（2026-11-03）：每次打开仅保存本次文件的类型及元数据快照，窗口尺寸、标题、快捷键不再反复同步查询文件系统；重新打开仍重新读取，不引入路径内容缓存。PDF视口范围用二分查询，仅访问邻近页与已渲染页；按加载代次管理渲染循环，关闭/切换时实际取消WinRT PDF和文本读取，防止旧文件占住新文件的首屏。保留Office按内容哈希缓存及所有有界读取限制。HTML和3D共用初始化、导航、消息与清理逻辑，初始化期间切文件不会由旧导航覆盖新内容。
独立微基准中，本地热元数据查询由161.39降至27.50 µs/次；万页PDF的视口索引查询由8.796降至0.425 µs/次。它们不包含解码、布局或绘制，不能解读成整个预览有相同倍数的提升；完整窗口静态渲染另存本次QA记录。

Word/PPT 页面转换由 `OfficePreviewRenderer` 启动独立 `--render-office` 工作进程，分流发生在设置初始化和单实例判断之前；主界面不会执行阻塞的 COM 调用。`OfficePreviewBackend` 分别检查32/64位注册，优先使用 WPS 的 `KWPS.Application` / `KWPP.Application`；通过显式的进程外32/64位激活支持64位 WinTools 调用32位 WPS，不要求 Microsoft Office。WPS 不可用时可尝试本机 Microsoft Word/PowerPoint；两者都没有时保留文字或文件信息，不一直显示加载环。完整脱离办公软件的部署可额外使用 LibreOffice 离线引擎，但当前安装包未捆绑此组件。
文字提取与页面生成并行，先显示可读正文，首张页面位图准备好才切换；页面生成期间不清空文字。文档只复制到本机 `%LOCALAPPDATA%\WinTools\OfficePreview` 后以只读方式打开，保留下载文件的区域标记，不改原件、不上传文件，打开文档时强制禁用宏。转换总超时为60秒，关闭预览或切换文件会取消；先给工作进程短暂清理时间，关闭本任务文档并恢复设置。WPS 可能共用前台，不强杀 WPS；仅当文档窗口确认属于本次新建的 WPS 文字进程、进程身份一致、文档数为零且没有可见窗口时才正常退出该空闲实例；共用实例只关闭本任务文档。Microsoft Office 仅回收身份可核对且没有可见用户窗口的本次新建进程。
缓存按实际副本内容的 SHA-256、候选渲染器及其版本区分，文件更新或渲染组件升级后不会沿用旧页面；最多保留24个近期缓存，7天过期，繁忙文件稍后清理。默认程序打开、文件名、页码和快捷键仍以原文档为准，Excel 的工作表预览保持原路径。

视频/音频使用紧凑单行播放栏（播放/暂停、进度、时间、静音、音量）：栏体 40 DIP，含顶部间距
总计 48 DIP，最大宽度 640 DIP；内容区窄于 480 DIP 时收起音量滑条，保留静音按钮。
播放栏位于画面外，窗口按比例计算尺寸时计入这 48 DIP。关闭或切换时停止刷新并释放播放器，
异步媒体事件校验播放器实例和文件加载代次，避免旧视频覆盖新预览。

MP4 通过 FFmpegInteropX 从原文件读取。根据编码选择可用的系统解码器或 FFmpeg 解码，包含 H.264 High 10 支持。播放沿用现有进度和音量控件，关闭或切换文件会释放解码实例和读取流。

FFmpegInteropX 2.1.0 采用 Apache-2.0，FFmpeg 构建 8.1.2 的许可证随程序保存在 `Licenses/FFmpeg`。 [FFmpegInteropX 源码与许可证](https://github.com/ffmpeginteropx/FFmpegInteropX/tree/841fc8e79346a235906f1dbd45be53034b2e2f52) · [FFmpeg 源码](https://git.ffmpeg.org/ffmpeg.git/commit/38b88335f99e76ed89ff3c93f877fdefce736c13)

#### 揭示动画与资源释放

复用预热窗口；先Cloak、准备主题背景与初始尺寸，等首帧布局稳定再进行120ms整窗淡入；
空格、Esc、关闭按钮以及点击窗口外导致的失焦，统一使用80ms淡出；动画结束后再隐藏窗口并释放内容。
尚未揭示的窗口和关闭系统动画时仍立即收起，遵守Windows关闭动画的设置。使用可配置的`PopupAnimator`，
只在过渡期间临时添加窗口级透明样式，结束后移除以恢复Mica。不要只改正文Opacity，Mica外壳不会跟着淡入。
窗口预热时也预备一次透明表面，内容等待4帧布局后揭示；以1/255透明度预备原生合成表面3帧，再开始淡入计时，
避免首次原生表面初始化落在淡入途中。动画期间合并待应用尺寸，完成后最多应用一次。
媒体先准备解码器与尺寸，淡入结束再开始播放；切文件复用外窗，不重复播放整窗入场。
加载环延迟120ms，快文件直接显示正文；HTML先隐藏再导航到空白页，避免退出/切换时露出白页。
加载和动画均校验代次；关闭立即取消读取、暂停媒体，隐藏后释放内容，动画帧回调/计时器停止。
不缓存整窗截图，也不常驻动画线程；不能声称动画零内存或未经测量保证不卡顿。
预览的纯透明度使用线程池上的短暂异步任务推进（8ms请求间隔，实际受系统调度影响），仅调用原生HWND透明度API，
不从后台访问XAML或AppWindow。结束/关闭时取消任务；任务栏弹窗的滑移动画仍保留原来的Rendering驱动。
v1.3.19：失焦关闭不再传入 `immediate: true`，改为与空格/Esc共用淡出路径。
Debug 编译、`Preview.Tests`、`Reliability.Tests` 通过；Markdown/ZIP静态渲染与资源释放检查完成，
记录在 `artifacts/preview-dismiss-qa`。点击窗口外的实际淡出观感仍需用户真机确认，静态检查不代替交互验收。

Debug 下可设置 `WINTOOLS_PREVIEW_QA_DIR` 显式运行 `FilePreviewWindow.Diagnostics.cs` 的布局渲染检查；
该入口不编进 Release。检查类型对应样例的默认尺寸和420/960宽排版，输出`layout-report.json`、截图及
重复打开关闭后的`lifecycle-report.json`（内存采样/动画回调/播放器计时器/行数据释放状态）。
2026-10-16的Debug检查覆盖22个样例的默认及420/960宽排版；最终纯透明度方案针对Markdown、ZIP、CSV和横竖视频复测，
过渡计时约124–134ms，透明度更新最大间隔约16–20ms。12次开关后动画任务、媒体刷新、加载环与列表行数据均已释放；
这是调度/资源状态检查，不是GPU逐帧录像或用户真机交互验收，也不证明零内存开销。
按用户后续要求合并为单行并恢复文件夹摘要后，另对16个代表样例的默认及420/960宽布局复查；
标题栏均为44 DIP，独立底栏均隐藏，3项ZIP默认高度约189 DIP，文件夹保持640×440。
截图与尺寸报告不能代替按钮点击、目录进入、进度拖动或动画观感的真机确认；
`RenderTargetBitmap`不包含视频和WebView2的原生合成画面，媒体状态及网页DOM就绪状态单独记录。

- 一个 `WH_KEYBOARD_LL` 钩子监听空格；钩子回调里**只做最少的事**：判断前台是不是资源管理器文件列表、
  吞掉空格，并把「顶层窗口 + 当前焦点窗口」放进队列，选中项的读取全在工作线程。
- 读选中项走 `Shell.Windows` COM：`IWebBrowser2` → `IServiceProvider` → `IShellBrowser` → `IShellView` → `IFolderView`。
- **Windows 11 的标签页共用同一个顶层 HWND**，所以不能只按 HWND 找窗口：要用按键时记录的焦点窗口
  （`DirectUIHWND`）去匹配每个标签的 ShellView。注意 `IShellView.GetWindow()` 返回的是 **`SHELLDLL_DefView`，
  它是 `DirectUIHWND` 的父窗口**，二者永远不相等，必须用「相同或包含」（`IsChild`）判断。
  v1.3.8 用相等判断，结果总是退回第一个标签；v1.3.9 修复。旧式单窗口走回退路径，行为不变。
- 验证方法见 2.4：两个标签各选不同文件，分别按空格。

---

## 9. 跨模块硬性规则

### 低级鼠标钩子的红线

`WH_MOUSE_LL` 回调是全系统同步的：这里每多花 1ms，所有应用的每次点击就慢 1ms，超过
`LowLevelHooksTimeout`（默认 300ms）Windows 会直接丢弃这个钩子的事件。所以
`DesktopClickService.HookCallback` 里**只记坐标**，"是否点在桌面空白处"（要 `OpenProcess` /
`WriteProcessMemory` / 跨进程发消息给 Explorer）一律扔线程池。跨进程发消息必须用
`SendMessageTimeout` + `SMTO_ABORTIFHUNG`——`SendMessage` 在 Explorer 卡住时会无限阻塞，
而这条链路以前跑在钩子线程上，等于整个系统的鼠标输入一起卡死。

### 配置读写

- `ConfigService.Save` 先写 `config.json.tmp` 再 `File.Replace`，避免写一半被杀进程留下半截
  JSON；解析失败时先把坏文件另存为 `config.json.corrupt-<时间戳>` 再退回默认值，否则下一次
  保存就把默认配置盖上去、用户的分区规则再也找不回来。
- `SettingsService` 的 400ms 防抖保存直接调 `FlushNow()`，**不要**在 Tick 里先清
  `_pendingSave`——那样 `FlushNow` 一进门就返回，防抖保存一次都不会真正写盘，配置只能靠退出
  路径兜底，进程被强杀就全丢。
- `SettingsService.Instance.Current` 是内存里的唯一实例；`ConfigService.Load()` 每次都重新
  读盘反序列化，拿到的是**另一个实例**，看不到未保存的改动。新代码优先用前者。

### 退出与会话结束（注销 / 关机）

**WinUI 3 收到 `WM_ENDSESSION` 不会自己退出。** 不主动退的后果是 Windows 等满
`WaitToKillAppTimeout`（默认 5s），然后把本进程**所有可见顶层窗口**列到「这些应用阻止关机」
那一屏上——分区卡片有几张就列几行同名条目。同时关机时进程由 csrss 结束，
`AppDomain.ProcessExit` 不保证执行，只靠它保存配置会丢改动。

链路：`MainWindow.HotkeyWndProc`（复用已有的子类化窗口过程）→

| 消息 | 处理 |
| --- | --- |
| `WM_QUERYENDSESSION` (0x0011) | `App.SaveBeforeSessionEnd()` 只落盘。会话仍可能被别的应用取消，**不能**在这里退出 |
| `WM_ENDSESSION` (0x0016) 且 wParam≠0 | `App.ShutdownForSessionEnd()`：落盘 → `Environment.Exit(0)` |

两条消息处理完都继续传给原窗口过程，`WM_QUERYENDSESSION` 的返回值交给 `DefWindowProc`（TRUE），
不要自己决定放不放行关机。

**这两条消息是 csrss 用 `SendMessage` 跨进程同步发过来的，处理期间禁止 COM 调出**
（`RPC_E_CANTCALLOUT_ININPUTSYNCCALL`）。实测把 `SaveConfigOnExit` 直接放进窗口过程，会在
`MainWindow.FlushAndSaveConfig` → `FindName` 读快捷键文本框那一步抛 `COMException`，
配置一点都存不上。所以：

- 窗口过程里只调 `App.FlushSettingsWithoutUi()`（`SettingsService.FlushNow` → 纯文件 I/O）；
- 需要读 XAML 的完整保存用 `DispatcherQueue.TryEnqueue` 排队，回到消息循环（两条消息之间）再跑；
- `WM_ENDSESSION` 路径**不摘托盘图标**——`TaskbarIcon` 是 XAML 元素，受同一限制，而注销 / 关机
  时整个 Shell 都会消失，不会留下幽灵图标。托盘「退出」走的 `App.ShutdownNow()` 是普通上下文，
  照常读 XAML、摘图标；
- `AppDomain.ProcessExit` 回调在 `IsShuttingDown` 时直接返回，避免再撞一次同样的 COM 限制。

`App.IsShuttingDown` 是这套流程的唯一开关，托盘「退出」也会置位。**所有「关闭时只隐藏」的
窗口**（主窗口、分区卡片、悬浮暂存、程序选择）在 `AppWindow.Closing` 里都必须先查它再决定
要不要 `e.Cancel = true`，否则这些窗口永远拒绝 `WM_CLOSE`。

### 错误日志与埋点

`Services/ErrorReporter.cs` 是统一入口，写 `%TEMP%\WinTools-error-yyyyMMdd.log`，进程内互斥。

**退出留痕（`Services/RunSession.cs`，v1.3.15 起）**：进程被 `taskkill /f` / `TerminateProcess` 结束时，
托管代码什么都来不及写——事件查看器没有崩溃记录，日志里一行都没有，只剩桌面图标还藏着
（`HideIcons=1`，因为没走 `RestoreDesktopIcons`）。所以：

- 单实例判定通过后在 `%LOCALAPPDATA%\WinToolsun-session.json` 放标记，每分钟刷新「最后存活时间」。
- 正常退出（托盘退出 / `WM_ENDSESSION` / 进程退出事件）写一条 `[RunSession.Exit] 正常退出：<原因>` 并删标记。
- 下次启动时标记还在，就写 `[RunSession.PreviousRun] 上次运行没有正常退出…`，带上次的版本、pid、启动时间和最后存活时间；
  真正的退出时间在最后存活之后一分钟内。用这个时间去对事件查看器里同一时刻的显示切换 / 安装 / 别的程序动作。
- 在线更新或覆盖安装由安装程序强关旧进程，下次启动也会记一条「没有正常退出」，那是预期现象，对时间即可区分。
- 排查「软件自己没了」的顺序：先看这条日志 → 再看事件查看器 Application 里的崩溃 / AppHang → 再看 `hangs\` 转储。

`App.TraceStartup` 的启动埋点**默认关闭**：它是同步 `File.AppendAllText`，打开时连图标加载
这种每项目多次的热路径都会写盘，日志还会无限增长（实测 1.6MB / 13000 行）。需要排查启动
问题时设环境变量 `WINTOOLS_TRACE=1`，或在 `%TEMP%` 放一个 `WinTools-trace.on` 空文件。

### 多人 / 多 AI 并发修改

同一台机器上可能同时有多个 AI 编码代理（Codex、MiniMax、Claude 等）和用户自己在改这个仓库。
2026-08~09 实际发生过：文件在会话中途被还原成备份、被删除的目录又被重建、
有代理对整个文件做「格式化」，在几乎每行后插空行、把 `==` 拆成 `= =`、把代码并进 `//` 注释行，
导致 `MainWindow.xaml.cs` 无法编译，还悄悄删了几个事件处理函数。所以：

- 多文件改动前先 `git status`，确认工作区干净；有别的代理在跑时，先让用户暂停它们，让一个改动集完整落地。
- 开始构建 / 发布前再看一次 `git status` 和 `git diff --stat`，确认没有不属于本次改动的变更。
- **不要对整份文件做格式化或批量替换**；改动保持最小、可审阅。
- 发现文件被弄坏时，**不要回滚到旧备份**（坏文件里仍有别人最新的工作）；就地修复，并对照 `git diff` 找被删掉的成员。
- `_diff_backup/`、`*_zbak/` 等目录是别的代理的备份，已在 `.gitignore`，不是用户的数据，也不要提交。

---

## 10. 历史决策与基线

### 当前性能与冗余核对（2026-11-09，本地 v1.3.40）

优化前只读审计安装版。三指拖拽开启，卡片靠左，预览、暂存与任务栏开启，
搜索 / 语音 / 按程序输入法关闭。91 样本、91.958 秒：平均 CPU 为整机 **0.1232%**
（20 逻辑处理器，单核 2.4638%），私有提交 **183.06–184.29 MiB**；短段未见明显持续增长。
独立快照有 15 个 WinUI 顶层窗口（10 可见、5 隐藏），无 WebView2 或其它后代进程。
与下方旧基线配置不同，不能直接计算版本涨跌；没有重测冷启动、首开或长期泄漏。

当前源码组件测量：完整音频枚举 30 次中位 **16.82ms**；核对源码一致的任务栏 UIA 探针
10 次中位 **73.12ms**，客户端 CPU 合计 187.5ms；搜索查询均值 0.034–0.293ms，
多数英文 / 拼音查询临时分配约 113–145KiB。均为独立进程测量，不等于界面端到端延迟。

确认的优先项：去掉任务栏每 5 秒无显示收益的音频名称枚举（布局只产生 Audio=0/1，名称分支
Audio==2 不可达）；再优化每 3 秒全树 UIA 扫描；补齐预览 worker 的取消 / 回收；
三指拖动一旦确认后停止备用的 8ms 空轮询。三个无调用私有方法为
`ResolveBaseBackgroundColorRef`、`SyncMainToggle`、`LoadJournal`；旧校准字段仍为兼容保留，
可按迁移方案清理。详细证据、边界及后续 A/B 口径见
`artifacts/performance-audit-20261109/report.md` 与同目录原始数据（本机产物，不随 Git 提交）。

### v1.3.41 性能与冗余清理（2026-11-09）

- 删除任务栏每 5 秒无显示收益的音频名称枚举及不可达的名称布局 / 绘制分支；音频选择器自己的刷新与默认设备维护保留。
- 任务栏 UIA 扫描改为一次缓存读取进程 ID 与矩形，减少逐节点跨进程属性调用；保留 3 秒扫描周期及原有避让规则。
- 三指拖动跨过检测阈值后立即停止 8ms 备用检测定时器；按下到识别拖动前仍保留兜底。
- 空格预览 Stop/Start 复用唯一 STA worker，Stop 清理待处理请求并使旧结果失效，退出时销毁服务；不再反复遗留等待线程。
- 删除三个无调用私有方法，以及旧校准窗口、曲线和配置归一化 / 重置逻辑。旧 JSON 数值被动保留以兼容回退，不参与原生输入。

独立 UIA 组件三轮交替测量（每轮 10 次），旧版 / 缓存版中位耗时分别为
58.00 / 49.27ms、59.22 / 55.56ms、60.72 / 55.21ms；同为 37 个节点、2 组占用区。
中位下降约 6%–15%，但两轮缓存版 P95 更高，因此不据此承诺尾部延迟或整机 CPU 同比例下降。
原始数据：`artifacts/performance-optimization-20261109/scan-comparison.json`。

Debug 构建 0 警告 / 0 错误，桌面布局、可靠性、预览、任务栏、只读音频检查通过。
新增预览生命周期检查连续启停 12 次复用同一 worker，Dispose 后线程退出且不可重启；
三指隔离集成检查确认一组按下 / 抬起、无额外轻触、拖动识别后定时器停止，
真实 HID 失败样本回放仍为 2 段手势、388 次移动。用户已在 v1.3.40 确认持续拖动与抬手正常。

同配置、同窗口数交替各测 3 轮，每次启动后稳定 40 秒再采样约 92 秒（91 样本），全程响应正常。
整机平均 CPU 旧版分别为 0.0977%、0.0713%、0.0917%，新版为 0.0654%、0.0501%、0.0586%；
三轮均值 **0.0869% → 0.0580%**，本机短时测量约下降 33%，绝对差约 0.029 个百分点。
私有提交范围旧版 178.24–181.37 MiB、新版 176.63–181.69 MiB，未见明确内存改善；
不能据此推断长期泄漏、启动速度或每个单项的独立贡献。数据与配置 / 程序集哈希见
`artifacts/performance-optimization-20261109/app-comparison.json` 及同目录报告。
已覆盖安装并从 `%LOCALAPPDATA%/Programs/WinTools/WinTools.exe` 启动 1.3.41.0，进程响应正常，
EXE / DLL / PRI / 原生扩展与发布目录哈希一致；安装校验记录为同目录 `installed-verification.json`。
静态截图确认按钮居中、额度位于任务栏内；运行期间未见新增应用错误，既有系统图标备用加载日志保留。

### v1.3.43 交互和预览优化（2026-11-20）

- 低级拖拽钩子只捕捉拖动。暂存管理器在后台按捕捉到的 HWND 判定来源，给窗口命中测试加超时，并复用一次可取消的隐藏计时器。暂存图片复用系统缩略图，缺失时做限尺寸、限并发的回退。
- 悬停与同屏拖动直接绘制任务栏缓存状态，图标轮廓只生成一次，按当前 DPI 和动画比例绘制。设备守护定向查询已保存的端点。
- 桌面卡片的自动扫描移到后台 STA，分组排序只做一次，删除已无读取入口的旧布局缓存。
- PDF 优先启动首页渲染，只创建视口附近的页面控件，随后分批读取页尺寸。单页位图设面积上限。XLSX 按所选工作表读取，SVG 从同一文件流读取尺寸并渲染，Office 热缓存命中省掉源文件快照写入。
- 空格预览关闭时不安装 Explorer 钩子，关闭窗口后丢弃迟到的选区结果；删除旧预览分支并让测试直接覆盖当前 CSV 和 ZIP 读取器。

验证：Debug 构建无警告或错误，7 组回归通过。240 页混合尺寸 PDF 诊断在首页和跳到末页时分别保留 1 个和 2 个页面控件，关闭后释放。安装版通过 Explorer 空格打开该 PDF、大 SVG 和 XLSX，并在桌面测试文件创建及删除时自动更新卡片。桌面拖拽和任务栏悬停手感仍需实际操作确认。

### 安装版性能基线（2026-10-26，v1.3.28）

对象为安装版 **v1.3.28**，源码提交 `9a617b0`；安装目录与本地发布目录的主程序集版本和
SHA-256 一致。本轮仅审计、编译与测试，**优化建议尚未实施**，没有重启、重新安装或发布软件。

测试配置：Windows x64，20 个逻辑处理器，9 个桌面分区、卡片靠左；桌面卡片、暂存、桌面点击、
文件预览与任务栏开启；搜索、语音小球、按程序输入法与三指拖拽关闭。卡片靠左时分区库已复用，
不能用靠右布局的额外窗口解释本次占用。

进程从 2026-10-25 05:37:44 运行至采样时；2026-10-26 09:52:51 起每秒采样一次，
共 91 个样本、实际跨度 **91.48 秒**。期间未主动操作 WinTools，未隔离用户正常桌面活动。

| 指标 | 结果 | 统计口径 |
| --- | --- | --- |
| 平均 CPU | **整机 0.0675% / 单核 1.349%** | CPU 时间增量除以实际采样时间；整机值再除以 20 |
| 最高 1 秒 CPU | 单核 7.642% | 不是整机 7.642% |
| 私有提交（Private Bytes） | **206.648–206.695 MiB** | 本段无持续增长；不代表已排除长期泄漏 |
| 工作集 | 346.387–346.414 MiB | 包含共享页面，不能当独占内存 |
| 句柄 / 线程 | 3664 → 3660 / 84 → 83 | 采样起点与终点 |
| GDI / USER 对象 | 356 → 356 / 177 → 176 | 采样起点与终点 |
| 补充窗口快照 | 23 个顶层 HWND、59 个子 HWND | 其中 15 个 WinUI 顶层窗口：9 可见、6 隐藏 |

窗口数来自真实桌面上的独立快照；隔离沙箱曾枚举到 0 个窗口，该结果不能当作软件窗口数。
另外曾捕获 Codex 额度查询的 `codex.exe` / `conhost.exe` 后代，私有提交合计约 30.61 MiB，
10:03:10 复核时已退出；它是瞬时样本，不能计为常驻额外内存。本轮未发现 WebView2 后代进程。

**独立组件基准**（Release 控制台进程，直接链接或抽取当前生产代码）：

| 项目 | 实测 | 限制 |
| --- | --- | --- |
| 完整音频枚举 | 12 台设备；预热后 30 次中位 **16.56ms**，p95 22.98ms | 调用线程托管分配 4,632 B/次，不含原生 COM 分配 |
| 任务栏 UIA 扫描 | 37 个后代、2 个占用簇；预热后 10 次中位 **53.45ms**，p95 58.12ms | 后台扫描墙钟耗时，不是 UI 阻塞时间；10 样本的 p95 等于最大值 |
| UIA 客户端 CPU | 10 次合计 171.88ms，均值 17.19ms/次 | 不含 Explorer 提供方；Windows CPU 计账粒度约 15.625ms |
| 应用索引首次构建 | 251 条，670.45ms | 独立进程首次调用，未清系统缓存，不是软件冷启动 |
| 纯搜索 | 8 类查询各 100 次；均值 0.031–0.251ms，p95 0.039–0.355ms | 不含输入、窗口呈现与图标加载；当前搜索关闭，不解释本轮常驻占用 |
| 搜索临时分配 | 多数英文 / 拼音 / 模糊查询约 114–146 KiB/次 | 累计分配不等于常驻内存；只统计调用线程托管分配 |

编译与回归：amd64 MSBuild 原生扩展 Debug、主程序 Debug x64 均 **0 警告 / 0 错误**；
`DesktopCardLayout`、`Reliability`、`Preview`、`TaskbarInfo`、`AudioDevice` 五组测试全部通过。
构建 / 测试命令耗时包含工具启动，不能当产品响应延迟；自动化测试也不等于窗口交互验收。

本次没有重测端到端冷启动、主窗首帧及卡片全部揭示时间，也没有做长时间泄漏测试、窗口开关循环
或托管 / 原生堆分解。下方历史结果继续保留，但不能直接当作 v1.3.28 当前测量或用于跨版本算涨幅。

原始数据与复跑工具位于本地 `artifacts/performance-audit-20261026/`：进程采样在
`existing-session.csv` / `existing-session-summary.json`，组件结果在 `benchmarks/results.json`，
UIA 结果在 `taskbar-probe/desktop/`，真实桌面快照在 `native-snapshot/`，构建及回归日志在 `tests/`。
该目录被 Git 忽略，新检出的仓库不会自带这些本机结果；本节保存可随仓库查阅的结论与测试边界。

### 历史启动耗时基线（2026-09）

以下为当时版本的实现与测量；表中的物理收纳旧链路已于 2026-09-07 删除，保留仅用于解释历史决策。

实测（发布版，冷启动，轮询窗口状态计时）：主窗口可见 **670~790ms**，九张卡片全部揭示
**2.6~2.8s**。原文写的「九张卡片 1.7~1.8s」和当时实现对不上，2026-09-06 已按重测结果更正。

用 `WINTOOLS_TRACE=1` 打出来的分段（九张卡片、59 个图标）：

| 阶段 | 耗时 |
| --- | --- |
| App + 主窗口首帧 | ~700 ms |
| 首帧后 `Task.Delay(80)` + `InitializeAsync` 进入 | ~270 ms |
| 后台收纳（Import + Reclassify + CollectAll） | **~10 ms**（不是瓶颈，别再优化这里） |
| **创建 9 个卡片窗口** | **~1130 ms（每张 ~100ms，串行在 UI 线程上）** |
| 等 XAML `Loaded` | ~130 ms |
| 等图标 | ~60 ms |
| 二次布局（9 张 Resize + Move） | ~110 ms |
| 揭示动画启动 | ~30 ms |

**当时的瓶颈是「一分区一窗口」本身**：每张卡片约 100ms，其中 `OverlappedPresenter.SetBorderAndTitleBar`
一项就占 ~50ms，剩下是 WinUI 窗口基座（~12ms）和 XAML 构建（~6ms）。该轮测量支持优先比较
减少 HWND 数量的方案（见第 7.9 节末尾），不能据此排除后来版本的其它启动开销。

已经做过、有实测结论的尝试：

- 功能页加 `x:Load="False"` 延迟实例化：两项指标**没有任何变化**，瓶颈在 WinUI 框架自身
  初始化，不在页面 XAML 构建，那次改动按实测结果回退了。
- 图标解析从 1 条 STA 线程改成 4 条 + 复用 `WScript.Shell`（见 7.10）：图标链路本身快 6 倍，
  但**端到端启动几乎没变**——图标解析和建窗口是重叠的，等图标只占 60ms。这条改动的价值
  在于项目数量涨上去以后不会退化，不是当时的 2.6s。
- 卡片改走 `ConfigureChromelessWindow` + 跳过必然算错的首次排版：每张卡片省 ~35ms，
  端到端约 **-200~300ms**（冷启动run 间抖动 ±150ms，这个量级要多跑几次才看得出来）。

### 历史内存与 CPU 基线（2026-09-24）

Debug 版，同一台机器交替各跑 2 轮，启动后第 40 秒读数（9 个分区、71 个桌面项目，卡片靠左）：

| 版本 | 私有内存 | 句柄 | WinUI 窗口 | 启动 CPU |
| --- | --- | --- | --- | --- |
| 不创建卡片（对照） | 135 MB | ~1,700 | 3 | 2.8 s |
| 当时方案：9 张卡片，分区库复用卡片，右键菜单共用 | 176 MB | ~2,420 | 12 | 5.0 s |
| 当时对照：每个图标各带一份右键菜单 | 180 MB | ~2,400 | 12 | 6.0 s |
| 当时对照：额外创建 9 个分区库隐藏窗口 | 201 MB | ~2,880 | 21 | 7.2 s |

- **当次托管堆约 9MB**（`dotnet-dump` 的 `eeheap -gc`）；结合窗口数量对照，窗口资源是当时的
  优化重点。**当时每多一个卡片窗口约 2.5MB、50 个句柄**，不能把这个比例直接套到新版本，
  也不能把所有非 GC 占用一概算成 WinUI 内存。
- 当时卡片没有常驻定时器，整个进程空闲约 0.6% 单核，动鼠标时会升到 2~3%；该轮排查关注
  「点击桌面」的 `WH_MOUSE_LL` 钩子和语音小球 WinEvent 钩子的事件开销。这不是本轮 CPU 归因结论。
- 测内存看**私有提交（Private Bytes）**，不要看工作集：整机内存紧张时系统会把工作集换出，
  任务管理器里只剩几 MB，看起来很省，其实提交量没变。
- 图标提示框（每个图标一个 `ToolTip`）约 2MB，延迟创建会导致第一次悬停不弹提示，没做。

### 已经删掉的东西（别再加回来）

- **物理收纳那一整套**：`CollectAll` / `RestoreAll` / `ReclassifyManagedItems` /
  `ImportLegacyDeskBoxItems` / `collected.json` 记账 / `%USERPROFILE%\WinTools\<分区名>\`
  托管目录（2026-09-07）。理由见 7.1：它改变文件真实路径，还会和正在写盘的程序抢占用。
  `MigrateLegacyManagedItems` 是唯一保留的遗留代码，只为把旧数据搬回桌面，跑完就没用了。
- **每张卡片自己的 `FileSystemWatcher`**：改成所有卡片共用管理器那一个桌面监视器。
  以前一次拖放会触发多轮重复刷新（README 曾把它列为技术债）。

- `DesktopOrganizeService` / `DesktopIconPositionService` / `DesktopFolderView` 共约 1270 行，
  是旧版"桌面整理"（直接操作资源管理器桌面 ListView 排图标）的实现，功能早已被桌面分区卡片
  取代，代码里只剩一句文档注释引用它们。配套的死配置项 `enableDesktopOrganize`、
  `desktopOrganizeFromRight`、`desktopZoneGap`、`desktopIconSpacingX/YAdjustment` 一并移除
  （config.json 里的旧字段会在下次保存时自然消失）。
  **注意**：页面 `ContentDesktopOrganize` 和导航项 `NavItemDesktopOrganize` 是**桌面分区页**
  的历史命名，不是这个服务，别一起删。「整理桌面」右键菜单随之取消，
  `DesktopContextMenuService` 现在只负责清理历史注册表项。
- `WindowHelper` 里 `SizeToContent` / `CenterOnScreen` / `PlayShowAnimation` /
  `ApplyBorderlessPopupChrome` / `GetContentFillBrush` / `GetFrameBorderBrush` /
  `GetContentCornerRadius`，是已删除的独立设置窗和快捷设置弹窗留下的，无任何调用方。
- 独立 `SettingsWindow`：设置已并入主窗口 `MainNav.NavItemAppSettings`，
  入口是托盘 / 全局快捷键 → `App.OpenSettingsWindow()` → `MainWindow.NavigateToSettings()`。

### 已知的技术债与升级方向

**2026-10-26 性能审计后的建议顺序（均待实施）**：

| 顺序 | 方向 | 依据与验收重点 |
| --- | --- | --- |
| 1 | 删除无效音频名称轮询 | `TaskbarInfoService.Audio.cs` 每 5 秒完整枚举设备，但布局的 `Audio` 只为 0/1，名称仅在不可达的 `Audio == 2` 分支绘制；保留弹窗刷新与设备守护，真机确认切换、插拔及恢复 |
| 2 | 优化任务栏 UIA 调度 | 目前每 3 秒全树扫描；比较稳定态低频轮询、变化事件及缓存请求，保留 Explorer 重启、图标增减、DPI、全屏和失败回退；用相同配置做 CPU A/B 测试 |
| 3 | 明确隐藏窗口保留 / 释放策略 | 现场有 6 个隐藏 WinUI 顶层窗口；逐模块比较预热、按需、闲置释放的私有提交、句柄与首次 / 再次打开延迟，不先承诺节省量 |
| 4 | 补全服务生命周期 | 预览开关全关仍会预热窗口并启动线程；`ExplorerPreviewService.Stop` 目前只停钩子，Worker 仍等队列，必须先补回收再改成随开关启停，避免重复 Start 新增等待线程；本轮预览开启，不能把关闭状态的问题当作本次占用原因 |
| 5 | 合并音频状态读取，减少搜索临时分配 | 音频守护可共享设备快照，必要时再引入设备通知；纯搜索当前足够快，先减少编辑距离数组和无变化结果重建，再考虑更大改造 |
| 6 | 研究部署依赖减包 | 发布目录 362 文件、225.53 MiB；未加载的 `onnxruntime.dll` 与 `DirectML.dll` 合计 38.49 MiB，来自 WindowsAppSDK AI 传递依赖；须验证部署依赖后再减包，不能直接删 DLL 或算成当前内存 |

后续每次只改一个方向；保持安装位置、功能开关和桌面布局一致，稳定 40 秒后采样至少 90 秒，
基线与新版交替各跑 3 轮。记录主进程和子进程、CPU 两种口径、私有提交、工作集、句柄、线程与窗口数。
涉及按需窗口还要比较首开延迟；涉及交互按第 2.4 节真机确认，不用静态检查代替。

其余维护项：

- `struct POINT` 在 8 个文件里各定义一份，`GetCursorPos` / `GetModuleHandle` / `GetMessage`
  等 30 多个 `DllImport` 重复声明，钩子线程样板在 `DesktopClickService` 和 `GlobalDragWatcher`
  里各写一遍。收敛到统一的 interop 层是纯机械改动，但要动 8+ 个文件。
- 优先统一卡片目录事件的刷新调度，消除卡片即时刷新与管理器防抖刷新的重复工作。
- 图标顺序支持分区重命名迁移、恢复默认排序，以及随预设导入导出。
- 发布过程增加旧版备份与失败回滚，避免删除旧目录后移动失败导致正式版暂时不可用。
- 文件打开和部分刷新路径仍静默吞掉异常，可按需补错误日志和可操作的失败提示。
- `DesktopCardWindow.xaml` 仍有历史写死的间距和字号，需逐步归入样式资源；
  `FeaturePagesHost.xaml` 经本次检索已无这些内联值，唯一 `MaxWidth` 是第 5.3 节允许的列限宽，
  原文「DataTemplate 还有约 10 处」已过时。

---

---

## 11. 主要文件

| 文件 | 职责 |
| --- | --- |
| `App.xaml/.cs` | 入口、单实例、主窗口与后台服务初始化 |
| `MainWindow.xaml/.cs` | 外壳：标题栏、导航、主题与状态圆点 |
| `MainWindow.Hotkeys.cs` | 全局快捷键注册与窗口过程子类化 |
| `MainWindow.Spotlight.cs` / `SpotlightWindow.xaml/.cs` | 悬浮搜索设置、快捷键入口与搜索窗口 |
| `MainWindow.DesktopCards.cs` | 桌面分区页：分区列表、卡片布局、预设与同步 |
| `MainWindow.Stash.cs` / `.Associations.cs` / `.Ime.cs` | 对应功能页的页面逻辑 |
| `MainWindow.PageControls.cs` | 按名取子页控件 |
| `FeaturePagesHost.xaml/.cs` | 全部功能子页面；事件转发给 `MainWindow` |
| `Styles/PageStyles.xaml` | UI 令牌与页面样式（唯一真源） |
| `DesktopCardManager.cs` | 卡片集合、同步节奏、呼出 / 收起与自动收起监测 |
| `DesktopCardWindow.xaml/.cs` | 单张卡片：Mica、图标、拖放、淡入淡出 |
| `DesktopCollectService.cs` / `DesktopZoneMatcher.cs` | 桌面枚举与实时分组 / 分区匹配规则（**不再移动文件**） |
| `Services/DesktopIconVisibilityService.cs` | 桌面图标显隐（等价于「显示桌面图标」开关） |
| `Services/DesktopShellItems.cs` | 系统虚拟图标（此电脑 / 回收站 / 网络…）接入卡片 |
| `Services/CardItemOrderStore.cs` | 分区内图标顺序、刷新恢复与独立持久化 |
| `Services/AppSearchIndex.cs` / `Pinyin.cs` / `PinyinData.cs` | 应用索引与中文拼音检索 |
| `Services/SettingsService.cs` / `Config.cs` | 设置中心（防抖写盘）/ 配置结构与读写 |
| `Services/ErrorReporter.cs` | 统一错误日志入口 |
| `Services/RunSession.cs` | 退出留痕：运行标记 + 心跳，识别上次是否被强行结束 |
| `FloatingStashWindow` | 文件悬浮暂存；关窗清空本次记录 |
| `GlobalDragWatcher` | 普通鼠标 + 三指全局拖动检测 |
| `ProgramDropWindow` | 拖放文件时的程序选择窗口 |
| `VoiceBallService` / `Services/FocusedTextProbe.cs` / `Services/MicaColorSampler.cs` | 语音小球：光标跟踪、Mica 小球绘制与快捷键模拟 |
| `DesktopClickService` | 桌面空白双击切换「显示桌面 / 恢复窗口」 |
| `DesktopContextMenuService` | 清理历史「整理桌面」注册表菜单 |
| `ThreeFingerDragService` | 三指帧拼接、稳定 Contact ID 位移追踪、超时与失联释放 |
| `NativeTouchpadInput` / `TouchpadGeometry` | HID 物理尺寸换算，单触点交给 Windows 原生触控板管线 |
| `WindowHelper.cs` | 窗口外观、标题栏、Mica 分层颜色、尺寸适配 |
| `UiStyleService.cs` / `ThemeService.cs` | Mica 风格 / 浅色深色跟随系统 |
| `AutostartService.cs` | 开机自启（HKCU Run） |
| `ExplorerPreviewService.cs` / `FilePreviewWindow` / `MainWindow.SpacePreview.cs` | 资源管理器空格预览：低级键盘钩子 + Shell COM 读选中项，见 8 节 |
| `Services/UpdateService.cs` / `MainWindow.Update.cs` | 在线更新：读 GitHub Release、校验 SHA-256、静默安装，见 3.7 |

改文件结构、发布位置或关键窗口行为时，同步更新本文件。

---

## 12. 功能补充记录

### 任务栏信息（2026-09-19）

「任务栏」页管理播放状态、Codex / Claude 额度和任务栏内的对齐位置。「快捷栏」页管理桌面分区、悬浮暂存、剪贴板、语音输入与音频切换的启用、排序及悬浮位置。隐藏快捷栏时仍保留这些偏好。

开启「正在播放声音」后，后台读取活动输出设备的 Core Audio 会话电平。任务栏显示一个应用名和其他来源数量，点击可看全部应用；没有检测到输出时会收起。短暂停顿保留约两秒，列表仅存在内存中。

功能图标由 `FeatureIcons.cs` 统一定义，沿用 [Segoe Fluent Icons](https://learn.microsoft.com/en-us/windows/apps/design/iconography/segoe-fluent-icons-font)，缺少该字体时回退 MDL2。侧栏、托盘菜单、搜索与暂存浮窗、语音小球和任务栏使用同一功能映射；桌面卡片用分区网格、暂存用图钉、关联用链接、语音用麦克风；音频设备选择独立为宽文字按钮，不混入功能图标。通用新增、删除、刷新等动作保留原有标准图标。原生任务栏缓存字体矢量轮廓，只在 DPI 改变时重建，并在服务释放时回收。

左侧独立「任务栏信息」功能页：默认开启 Codex / Claude 剩余额度，可整体关闭；不再提供显示内容或自定义文字选项。显示位置支持偏左、居中两个选项，默认偏左；透明线框，不提供底色或偏移设置（悬浮在图标上方时例外，自动加底卡，见下文「小分辨率避让」）。旧版位置字段被忽略，新位置使用 taskbarInfoAlignment 保存。主屏幕底部横向任务栏隐藏或前台全屏时，左侧信息也会隐藏。左侧仍是独立分层窗口，不注入 Explorer；信息区域响应点击，不抢前台输入焦点。
左侧窗口通过 popup owner 跟随任务栏层级；仅在显示或位置尺寸变化时定位，不再每秒重新置顶，避免点击任务栏时反复遮挡。隐藏操作也仅在可见状态改变时执行。

快捷图标默认开启：四宫格调用现有 ShowDesktopCardsFromTray 呼出图标库，不最小化应用或切回桌面；
快捷按钮排列在信息区最左侧，额度或自定义文字在右侧；鼠标悬停时仅对应按钮显示圆角底框，移出即清除，仅悬停目标改变时重绘。
四宫格按钮再次点击会收起左侧卡片；外部点击检测忽略该按钮，避免按下时收起、松开时又打开。
设备入口为耳麦图标 + 设备文字按钮，设备与 Codex / 自定义信息使用无描边柔和底框；信息框按文字测量宽度，最长 240 DIP。弹窗移除额外边线和系统描边，保留真实 Mica；任务栏分层窗口的底框是半透明绘制效果。三个功能图标在最左侧。设备选择使用 WinUI + Mica 面板，扬声器与麦克风分别下拉选择，显示当前普通默认设备；选择后同时更新普通与通话默认并重新读取验证。后台枚举，不启动常驻轮询；失去焦点或 Esc 收起，提供声音设置入口。独立指定设备的应用仍使用其应用内设置。
设备枚举采用 [Windows Core Audio](https://learn.microsoft.com/en-us/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-immdeviceenumerator-getdefaultaudioendpoint)；默认设备写入使用非公开 IPolicyConfig 接口（[接口定义参考](https://github.com/frgnca/AudioDeviceCmdlets/blob/master/SOURCE/IPolicyConfig.cs)），异常会明确提示，菜单提供 Windows 声音设置入口。
只读音频集成检查：`dotnet run --project tests/AudioDevice.Tests`，验证设备标识、默认项及切换接口可用性，不实际修改设备。
收纳图标打开悬浮暂存；麦克风图标执行语音小球设置的快捷键（默认 Win+H），不抢输入焦点，关闭小球后仍可使用。图标为随 DPI 缩放的矢量线条。左键点击信息文字不弹菜单，右键打开托盘菜单，
可呼出悬浮搜索、桌面分区与刷新额度；菜单不再提供「任务栏信息」或「显示 / 恢复桌面」项。
设置页不再单列「快捷按钮」卡片，保留独立任务栏信息页中的额度与外观选项。
左侧信息区弹出的菜单向上、向右展开；从四宫格或该菜单呼出桌面图标库时，按需创建一组
独立的左侧浮层窗口，满列后向右排。常驻桌面卡片的左右位置由桌面分区页「卡片布局 → 位置」决定
（`desktopCardAlignment`，`"right"` 默认 / `"left"`，靠左时从左上角排、满列后向右排）。
**卡片靠左时不另建左侧浮层**：两组位置完全重合，四宫格 / 托盘菜单直接把常驻卡片抬到最前
（`LibraryReusesDesktopCards`），同样不播动画，再次点击或点到外面就放回桌面；切到靠左时释放
已预备的浮层窗口，切回靠右时重新预备。实测省下 9 个 WinUI 窗口、约 22MB 私有内存（见第 10 节）。
卡片关闭时从左侧呼出，仍按下文单独建浮层。
左侧浮层直接显示、直接收起，不播放过渡动画；点击浮层外部后将其隐藏，再次打开复用窗口；浮层不更改桌面图标显隐或桌面布局缓存。
日常收起使用 DWM 遮蔽，保留已准备的窗口表面；内容不变时再次打开跳过 Show 和渲染等待，整组解除遮蔽。
两组共用分区配置、排序存储和桌面监视器，同步时复用一次桌面枚举结果；排序和文件变动
通知两组同步。卡片靠右时，右侧桌面完成显示后，左侧窗口逐张提前创建并隐藏，点击时直接显示；内容变化后更新隐藏窗口，主管理器释放时一起回收。悬浮暂存保持原来的位置逻辑。
左侧打开时复用右侧现有分组快照、项目对象和已解码图标；两侧的窗口、集合和选中态独立。
内容未改变时跳过列表重建；左侧整组等待共享图标准备及统一渲染屏障后一起解除遮蔽，避免逐张出现和图标后闪；打开耗时写入 DesktopLibrary.Open 日志。
卡片内容变化采用增量插入、移动、删除，保留未变项目的界面容器；左侧复用右侧排序结果，避免重复查询 Shell 名称和文件类型。隐藏预备阶段也完成布局，布局快照不变时跳过磁盘读写。

布局回归：`dotnet run --project tests/DesktopCardLayout.Tests`，覆盖左右独立计算、列换行、
桌面原位置保留、负坐标屏幕和空列表。窗口交互仍按用户要求不做界面自动验收。
选择「仅系统托盘」会隐藏左侧窗口，但继续刷新额度；悬停 WinTools 原生托盘图标查看额度、
重置时间和更新时间，点击图标打开菜单。托盘位置由 Windows 管理，图标可能在折叠区。
这两种模式共用一个额度读取服务。左侧快捷按钮没有独立键盘焦点，可通过原生托盘菜单访问同样的动作。

2026-09-19：上述模式和快捷入口已通过 Release 编译；遵照用户要求不进行界面自动操作，
底色观感、按钮点击与自动隐藏效果仍需用户实际确认。

`TaskbarInfoService.cs` 管理显示与两分钟刷新，`MainWindow.TaskbarInfo.cs` 管理设置。

「任务栏信息」的快捷入口可分别开关并上下拖动排序。默认从左到右为桌面库、悬浮暂存、剪贴板、语音小球、音频切换。顺序保存在 `taskbarShortcutOrder`，桌面库和悬浮暂存入口还需要对应功能开启。暂存图标显示文件数，语音图标在听写中显示红点，音频入口用耳机图标打开扬声器和麦克风选择面板。

任务栏按钮与额度分区（2026-11-01）：`TaskbarInfoService.Layout.cs` 每 3 秒（任务栏尺寸变化时立即）用 UI Automation 只读扫描图标位置。「悬浮快捷按钮」是独立开关（`taskbarInfoFloating`，默认开启），不再由 Windows 图标是否冲突决定。「显示位置」仍只有「偏左 / 居中」；Codex / Claude 额度始终留在任务栏，仅快捷按钮悬浮。

| 悬浮快捷按钮 | 按钮 | Codex / Claude 额度 |
| --- | --- | --- |
| 开启 | 默认任务栏上方居中，可从最左侧把手自由拖动 | 按「偏左 / 居中」在任务栏安全空位显示 |
| 关闭 | 按「偏左 / 居中」在任务栏安全空位显示 | 尽量与按钮并排，避让系统图标 |

实际布局以系统图标、开始按钮、小组件、托盘和 WinTools 按钮的占用范围为约束，不能覆盖系统入口。非悬浮时优先把按钮与额度作为完整一组摆放；空间不足时缩短额度、压缩按钮并寻找安全空位，不能擅自切换为悬浮。若扫描失败或没有安全空位，对应区域暂时隐藏，账户摘要仍可在设置页查看。额度不会改到悬浮窗，也不会为腾位置单独丢掉已连接的 Claude 气泡。Claude 未连接时不占位。两区使用两个独立的非激活原生窗口，共享同一份读取状态和图标扫描缓存，不会启动第二套 Codex / Claude 查询；额度点击刷新仍调用同一个读取服务。

悬浮按钮使用半透明胶囊底卡，最左侧为专用拖动把手。初始距任务栏上沿 10 DIP（`taskbarFloatGap`，范围 0–400）；自由拖动后保存展开尺寸的中心与底边（`taskbarFloatCenterX` / `taskbarFloatBottomY`），重启后继续使用，并在显示器布局变化时限制到可见范围。跨屏拖动按目标显示器工作区限制位置，绘制尺寸沿用主任务栏 DPI。修改「悬浮高度」或点击「重置位置」恢复初始居中位置。未悬停时为 75%，以完整按钮条的底边中点为固定中心，向上、向两侧放大；220ms 减速展开 / 收回，移出后等待 160ms 再收回。拖动时暂停缩放并捕获鼠标，松开不会触发快捷按钮。额度区不参与悬停放大，也不因按钮的拖动改变位置。暂存 / 音频弹窗仍从按钮区上沿弹出。
v1.3.24（2026-10-21）：新增悬浮条未悬停 75% / 悬停完整尺寸，默认间距调整为 10 DIP。Debug 构建 0 警告 / 0 错误，TaskbarInfo 与 Reliability 检查通过（同步补齐 Reliability 的配置替身字段）；正式版静态截图位于 `artifacts/ui-check/taskbar-hover/release-idle.png`，96 DPI 下窗口 277×36、距任务栏上沿 10px，进程响应正常。鼠标悬停展开、移出收回与按钮命中遵照约定未做自动交互验收，仍待用户真机确认。
v1.3.25（2026-10-21）：修复整条居中放大导致目标入口横向移位，改用最初瞄准入口的横向中心锚定、220ms 减速展开 / 收回与 160ms 离开缓冲。Debug 构建 0 警告 / 0 错误；TaskbarInfo 检查增加多入口 / DPI 下的锚点稳定、缓动端点、中途反向、收回对齐与屏幕边缘限制并通过。Debug 与安装版静态截图确认缩小状态及 10 DIP 间距；已覆盖安装（退出码 0），安装版 1.3.25 进程响应正常、WinTools.dll / WinTools.pri 与发布目录哈希一致，截图为 `artifacts/ui-check/taskbar-hover/installed-anchor-idle.png`。鼠标交互与动画观感仍待用户真机确认。
v1.3.26（2026-10-21）：按钮与额度拆成两个独立窗口，明确四种对齐组合；悬浮只含按钮，Codex / Claude 额度留在任务栏。新增四种对齐、系统图标 / 按钮避让、负坐标屏幕和任务栏已满的布局检查，连同额度与悬停检查通过。Debug 编译 0 警告 / 0 错误；当前全居中布局的静态截图确认中间悬浮按钮、任务栏左侧额度与 10 DIP 间距（`artifacts/ui-check/taskbar-hover/debug-split-buttons.png` / `debug-split-quota.png`）。已覆盖安装（退出码 0）并启动安装目录中的 1.3.26，进程响应正常，DLL / PRI 哈希与发布目录一致；安装版静态截图 `installed-split-buttons.png` / `installed-split-quota.png` 确认额度窗口完全位于任务栏内。其他三种布局由纯逻辑检查覆盖，未修改 Windows 图标对齐去做真机切换；鼠标交互仍待用户确认。
v1.3.27（2026-10-21）：悬浮按钮改为以完整按钮条的底边中点为固定中心缩放，移除鼠标 / 图标锚定和收回时的横向归位逻辑。保留 75% / 100%、220ms 过渡、160ms 离开缓冲与 10 DIP 默认间距，额度区及四种对齐规则不变。固定中点、不同 DPI、负坐标、动画反向、四种布局和额度检查通过，Debug 编译 0 警告 / 0 错误。覆盖安装退出码 0，安装版 1.3.27 响应正常，DLL / PRI 与发布目录哈希一致；静态截图 `artifacts/ui-check/taskbar-hover/installed-fixed-center.png` 确认按钮位置及 10 DIP 间距，额度仍在任务栏内。鼠标动画观感仍待用户真机确认。
**首次扫描完成前不显示额度及任务栏内的按钮**（`_scanSettled`，2026-10-02）：此前启动 / 资源管理器刚重启时，扫描还没返回就用旧规则贴在任务栏最左边，压在小组件等系统图标上，下一次扫描才跳开。现在扫描完成才摆放并立刻重排；UIA 连续 3 次返回空（任务栏还没填充）或抛异常才视为读不到并回退旧规则。
`Services/CodexQuotaReader.cs` 启动本机 `codex.exe app-server`，完成握手后只调用
`account/rateLimits/read`，请求结束即回收进程；不会创建模型任务或消费重置额度。
优先显示 `rateLimitsByLimitId.codex`，兼容旧 `rateLimits`；按真实周期标注，缺失窗口不虚构。
接口依据：[OpenAI App Server 文档](https://developers.openai.com/codex/app-server)。
需要已安装并登录的 Codex 桌面版或 PATH 上的原生 CLI。失败显示不可用，详细原因在设置页。

验证：`dotnet run --project tests/TaskbarInfo.Tests`；加 `-- --live` 可验证本机实际额度。
覆盖通用额度桶优先级、旧格式、空字段、周窗口单独存在、百分比边界与其他额度桶隔离。

### 按时间的补充说明

设备浮层外观补充：任务栏设备与 Codex 采用透明圆角细线框，不填底色；设备弹窗恢复最初的默认 MicaBackdrop，不设置 TintOpacity、LuminosityOpacity 或着色覆盖；不要与 DesktopAcrylicBackdrop 混用。标题使用不带章节外边距的样式，避免滚动和裁切。已通过限定范围实际截图检查（artifacts/ui-check/outline-default.png），未选择音频设备。

音频入口支持再次点击收起；弹窗打开期间监听外部鼠标按下，排除入口按钮和自身下拉菜单，收起即卸载监听。线框高度 34 DIP；图标组左内距 8 DIP、按钮宽 36 DIP、到音频入口间隔 4 DIP；耳麦与音频设备文字采用固定间距。已实际验证切换收起与点击 WinTools 信息区收起，并截图检查间距。

任务栏信息页新增 Codex 验证和 Claude / Claude Code 验证。Codex 使用官方 app-server `account/login/start`，在 Chrome 打开服务返回的授权网址；保持 app-server 存活等待 `account/login/completed`，5 分钟超时，可取消；成功后返回主窗口并读取额度。需要本机已安装 Codex 与 Chrome。不会为检测启动模型会话。

Claude 使用独立 OAuth + PKCE 的兼容流程（参考 https://github.com/ipangdz/claudexbar/blob/main/docs/AUTH.md ），在 Chrome 手动授权后，将官方回调页显示的 `code#state` 粘贴回软件。软件校验 state 与 5 分钟有效期，向固定的 platform.claude.com 令牌端点换取凭证，并向 api.anthropic.com/api/oauth/usage 验证权限。验证成功后凭证保存到 Windows PasswordVault 的 WinTools.ClaudeQuota 项；后台每 5 分钟查询，并在到期时刷新独立凭证。断开只删除 WinTools 的凭据，不影响浏览器或 Claude。此兼容登录使用 Claude Code 的公共客户端及其权限范围；没有官方 WinTools 集成保证，服务端变更可能使它不可用。实际账户授权需用户手动完成。

上述操作不修改 Claude 配置，不安装状态栏脚本，不扫描浏览器 Cookie；旧的 Claude statusLine 缓存方案已移除。检测失败不会显示伪造的百分比。Claude 气泡与 Codex 分开，支持五小时和每周剩余额度，兼容传统字段与 limits 数组；不使用 context_window 或本地 token 总数估算订阅额度。授权码、令牌及完整授权网址不写入日志。
Codex 登录与额度子进程现在继承已启用的 Windows 静态 HTTPS 代理（统一代理或 https= 条目），只在没有显式代理环境变量时补充；不修改系统设置。localhost 回调加入子进程 NO_PROXY。换取凭证失败时提示检查代理并重新授权，不直接展示可能含敏感内容的服务端错误。

Codex 和 Claude 气泡在未连接、读取失败、超时或没有有效额度窗口时，统一显示「额度暂不可用」；实际剩余额度为 0 时仍显示 0%，具体失败原因保留在验证设置中。

任务栏设置将 Codex 额度与验证合并为同一卡片，只保留 Codex、Claude 两个账户区域；刷新并检测与浏览器授权放在各自卡片中。授权/检测期间，后台额度刷新不会覆盖正在进行的状态提示。

任务栏信息页沿用共享页面标题、设置卡片、账户图标和表单样式；入口精简为连接、刷新、断开。卡片优先显示额度摘要，重置时间和诊断详情放入悬停提示；Claude 授权表单只在连接时展开，使用主题卡片和强调按钮。

额度气泡悬停显示刷新（宽度按额度原文保持），单击只刷新相应账户，进行中显示刷新中并合并重复点击。托盘提示固定为 WinTools；单击/右键显示菜单，双击打开主界面，单击采用系统双击等待以避免抢先弹菜单。

悬浮暂存与任务栏快捷图标联动（2026-09-23）：任务栏「悬浮暂存」图标可见时，拖文件弹出与点击图标打开都固定在图标正上方（水平以图标为中心、越界贴边，偏左布局即左下角，居中布局随之居中），窗口变大时底边不动、向上生长；用户手动拖动窗口后不再拉回。**2026-09-30 起暂存窗口不再跟随鼠标**：无论功能开关，窗口只出现在任务栏「悬浮暂存」图标正上方；图标不可见（覆盖层隐藏、全屏、入口关闭）时固定在屏幕右上角。设置页已删除「跟随鼠标时的位置」，配置项 `stashOffsetX/Y` 与 `MoveBelowCursor` 已移除。程序选择窗口始终叠放在暂存窗口正上方。

拖拽来源判断（2026-11-03 更新）：`FloatingStashManager.ShowForDrag` 除了要求按下点在资源管理器文件列表里，还排除空白处、重命名编辑框及列标题——拉框选择、选中文字、调整「名称」「大小」等列宽或列顺序都不是文件拖放。桌面用 `LVM_HITTEST`（`IsDesktopBlankArea`）；文件夹窗口（`CabinetWClass`）的列表是 DirectUI，改用 UI Automation 的 `ElementFromPoint`（`Services/ExplorerItemProbe.cs`）：空白处是 `List`（`UIItemsView`），文件 / 文件夹是 `ListItem`（`UIItem`）。沿 RawView 父级查找 `Header` / `HeaderItem`，排除列标题文字和分隔线；遇到文件项即停止，保留文件名、图标及属性单元格的正常拖拽。传统列表同时按 HWND 父级排除 `SysHeader32`。UIA 查询失败仍保留原来的放行策略；查询在后台进行，不加入低级鼠标钩子。自动检查只读命中结果，不自动拖动 WinTools 窗口；实际拖动效果需真机确认。

暂存图标与托盘菜单再次点击会收起暂存窗口（保留已暂存的文件），与音频按钮一致。点击打开的暂存窗口和音频设备弹窗共用 `PopupAnimator`：250ms 减速滑入淡入、150ms 加速下沉淡出，透明度通过仅在动画期间挂上的 WS_EX_LAYERED 实现（与 Mica 不能共存）。拖拽中弹出的暂存窗口仍不播放动画，避免拖动预览闪动。两个弹窗下沿到任务栏上沿统一为 12 DIP（`WindowHelper.TaskbarPopupGapDip`）。

暂存窗口尺寸与偏移改为读写共享的 `SettingsService.Current`：此前尺寸绕过它直接写文件，设置页任何改动或退出时整份保存 Current 都会把尺寸覆盖回旧值。Codex 额度自动刷新间隔由 2 分钟改为 5 分钟（每次读取都要启动 codex app-server 子进程），与 Claude 一致。

快捷键录制（2026-09-30）：悬浮搜索、桌面分区、语音小球的快捷键输入框都是「录制」模式（`HotkeyRecorder.cs`）：聚焦后直接按组合键，Esc 取消、退格 / Delete 清除。用 `WH_KEYBOARD_LL` 钩子而不是 KeyDown，因为 Win、Alt+Space 在窗口层面拦不住；钩子只在输入框获得焦点期间存在。只有语音小球允许纯修饰键组合（如 Ctrl+Win）；其余要求至少一个修饰键（F 键等除外）。

任务栏信息条自扫描图标位置时必须排除本进程的元素（UIA 树里会含有它自己），否则会在左右两个空隙之间每 3 秒横跳一次。

卡片项目的拖动数据（2026-09-30）：`DesktopCardWindow.ItemsGrid_DragItemsStarting` 除了自定义格式 `WinTools.DesktopCardItem`，还必须带真实的 `StorageItems`（`SetDataProvider` 延迟取）并声明 `Move | Copy`。只声明 Move 且没有文件项时，暂存窗口、资源管理器等目标全部显示「禁止」光标。卡片之间换区 / 排序的目标在 DragOver 里仍返回 Move。

暂存窗口高度随文件数自适应（2026-10-02）：高度 = 固定部分 54 DIP + 文件数（最多 6 行，超过后列表内滚动）× 50 DIP；宽度仍可拖动并保存，高度不再持久化。窗口底部不再有提示文字。音频设备弹窗与暂存窗口同一版式（36 高标题栏 + 左右下等距 8 的内卡片，圆角 8）；任务栏音频入口始终是只有耳机图标的圆形按钮，不再显示设备名，也不随空间分级变化。暂存窗口内框圆角由 XAML 控制，代码里不要再 `ContentBorder.CornerRadius = ...` 覆盖。

无响应排查（2026-10-02）：Windows 的 AppHang 报告（事件日志 Application，ID 1002 / 1001，事件名 AppHangB1）只说明「界面线程卡了」，不含堆栈。`Services/UiHangWatchdog.cs` 每 2 秒给界面线程投心跳，超过 8 秒没回应就把进程完整转储到 `%LocalAppData%\WinTools\hangs\hang-*.dmp`（保留 3 份、10 分钟一份）；用 `dotnet-dump analyze` 的 `clrstack` / `threads` 看界面线程卡在哪。`HotkeyRecorder` 的低级键盘钩子在前台窗口不是本进程时必须自动卸载，否则会吞掉全系统的按键。

### 历史核对（2026-09-10）

- 已核对构建脚本、当前 SDK、页面内联样式、目录监视链路和排序实现。
- 正式版构建与发布成功，已重新启动；Markdown 代码围栏与差异空白检查通过。
- 文件名圆角提示已在实际卡片界面确认。
- 独立临时目录中的顺序存储检查通过：首次读取、首尾换位、磁盘重载、新增追加、删除过滤、
  文件名大小写与分区隔离。未改写用户配置来运行这些检查。
- **拖动排序的界面验收待确认**：自动输入可触发拖动，但未观察到成功落下并保存。
  存储检查不等同于鼠标交互通过；需用真实鼠标复核分区内跨行拖动、跨分区移动、取消拖动和重启恢复。

后续完成界面复核后应更新此处，不要把未通过的检查写成「已实测支持」。

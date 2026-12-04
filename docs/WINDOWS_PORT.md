# Windows 移植开发入口

Windows 当前对齐 macOS 1.7.2 主分支 `0eecf249`。双架构发行文件见 [1.7.2 Release](https://github.com/ADsurfboard/MC-Harbor/releases/tag/v1.7.2)，后续改动通过 [PR #8](https://github.com/ADsurfboard/MC-Harbor/pull/8) 验证。页面位置和尺寸见 [WINDOWS_LAYOUT.md](WINDOWS_LAYOUT.md)。

正式负责人：**时咨月.**（[shiziyueyuan](https://github.com/shiziyueyuan)）。项目作者：**ADsurfboard**。

本分支以原项目 windows 分支的 macOS 源码为基线，新增 WinUI 3 / .NET 10 Windows x64 与 ARM64 客户端，并沿用仓库固定的 HMCL Java 后端。x64 面向 Windows 10 22H2 和 Windows 11；ARM64 面向 Windows 11 24H2 或更新版本，架构划分、兼容进程和验证边界见 [WINDOWS_ARM64.md](WINDOWS_ARM64.md)。窗口启动修复和便携发布已在 Windows 10 22H2 x64 上确认。账号续期、外置服务和不同网络环境下的联机仍须由用户实际账号验收。

开发分支为 [windows](https://github.com/ADsurfboard/MC-Harbor/tree/windows)。逐项移植决策、替代方案和验收范围见 [WINDOWS_PORT_PLAN.md](WINDOWS_PORT_PLAN.md)，视觉布局见 [WINDOWS_VISUAL_PLAN.md](WINDOWS_VISUAL_PLAN.md)，源码与发行附件的发布流程见 [WINDOWS_RELEASE.md](WINDOWS_RELEASE.md)。

## 本地构建

- Windows x64 或 ARM64 与 PowerShell 5.1 或更新版本。x64 开发机可以交叉生成 ARM64 发行包；运行 ARM64 主程序需要 ARM64 Windows。
- .NET SDK 10.0.404。global.json 固定 SDK 系列，可运行 tools/setup-dotnet-sdk.ps1 安装到仓库父目录 _tools/dotnet。
- 可在开发机运行的 JDK 21（推荐 Eclipse Temurin x64）。设置 JAVA_HOME 后编译 Java 后端；随包 Java 使用校验固定的 BellSoft Liberica 21.0.13.1+5，ARM64 运行时由原生 JavaFX jmods 交叉链接生成。
- OpenJFX 21.0.8 Windows x64。构建脚本优先使用 HMCL 缓存，否则按 tools/windows-javafx.lock.json 下载并校验。
- 可选的 JDSherbert 免费 UI 音效包；如需在本机构建版本中启用界面音效，将其 Mono/mp3 音频文件放入 voice-assets/jds-ui-free。原始音频不会进入源码包或发行包，构建时只嵌入 soundbank。
- vendor/HMCLCore.jar 需由仓库固定文件提供。Python 3 用于执行现有 Java 后端打包脚本。

开发构建与便携发行包的命令如下。

    tools\setup-dotnet-sdk.ps1
    $env:JAVA_HOME = "C:\Path\To\jdk-21"
    tools\build-windows.ps1
    tools\build-windows.ps1 -Mode Publish
    tools\build-windows.ps1 -Mode Installer

ARM64 使用同一入口，并明确指定目标架构。

    tools\build-windows.ps1 -Architecture arm64 -Mode Publish
    tools\build-windows.ps1 -Architecture arm64 -Mode Installer

ARM64 输出为 `build/MC-Harbor-Windows-arm64-portable.zip` 与 `build/MC-Harbor-Windows-arm64-Setup.msi`，兼容限制见 [ARM64 说明](WINDOWS_ARM64.md)。

`Publish` 生成便携 ZIP，`Installer` 生成中文 x64 MSI。MSI 构建使用 WiX 5.0.2 与同版本 `WixToolset.UI.wixext`，可以通过 `tools/package-windows.ps1` 的 `Wix` 和 `WixUiExtension` 参数指定本机工具路径。安装器默认将程序放到 `Program Files\MC Harbor`，创建开始菜单快捷方式，并支持 Windows 的修复与卸载入口。安装版数据放在 `%LOCALAPPDATA%\MCHarbor`。现有便携版数据可通过原便携目录继续使用。

已有自包含发布目录时，可直接生成两种发行包。

    tools\package-windows.ps1 -PublishDirectory build\MC-Harbor-Windows
    tools\package-windows.ps1 -PublishDirectory build\MC-Harbor-Windows -Format Installer

打包使用独立的文件副本，包含 Java、.NET、WinUI 和本机翻译运行库。脚本排除玩家数据与调试符号，并检查启动资源、程序图标和包内文件数量。便携 ZIP 带有 `MCHarbor.portable` 标记。程序与窗口图标由仓库 `Assets/Brand/Icon.png` 生成多尺寸 ICO，侧栏使用同一份正式图稿。

发行包位于 build/MC-Harbor-Windows-x64-portable.zip。解压后运行 MC Harbor.exe。首次使用本机 OPUS-MT 英译中补译时，程序会在用户选择后下载约 289 MB 的模型和运行库。普通安装模式将模型保存在 `%LOCALAPPDATA%\MCHarbor\translation`；带有 MCHarbor.portable 标记的发行目录会保存在 `MCHarborData\translation`。模型均不预置在便携包中。

## 已接入功能

1.7.2 将游戏进程与启动器分离。保留、隐藏或退出启动器均可继续运行游戏，下次打开可恢复游玩状态并关闭对应实例。后端边运行边发送短事件，显示日志有长度限制，完整游戏日志保存在实例目录。以下为早期 1.7.0 和 1.7.1 已接入的功能。

| 上游更新 | Windows 实现 |
| --- | --- |
| 1.7.0 壁纸库原生视频预览与生命周期修复 | 设置中的“壁纸库…”打开缩略图库，右侧使用 WinUI 原生播放器静音预览。切换、关闭和窗口失活时暂停或释放播放器，提供重命名、应用及移除操作 |
| 快捷启动交接确认 | 同一用户数据目录使用独立请求与接收回执，主窗口轮询接收并恢复窗口。每个请求消费一次，辅助进程等待接收确认并在 60 秒内结束 |
| 1.7.1 普通版背景调整 | 默认采用静态 Harbor 渐变，支持图片和视频壁纸 |
| 版本和发布信息 | Windows 程序、网络请求和 MSI 版本统一为 1.7.1，沿用稳定的安装升级标识 |

上述同步通过 x64 调试构建及 23 项隔离回归，包含旧壁纸索引、并发导入、文件保留、快捷启动接收、重复通知和超时清理。原生预览的实际播放观感及完整快捷启动流程仍需在窗口中确认。上游记录见 [1.7.0 验收说明](https://github.com/ADsurfboard/MC-Harbor/blob/2e101df72dd97618f5cdab44bf9145c830867d1f/docs/QA-1.7.0.md) 和 [1.7.1 发布说明](https://github.com/ADsurfboard/MC-Harbor/blob/2e101df72dd97618f5cdab44bf9145c830867d1f/RELEASE_NOTES.md)。

- WinUI 游戏库、实例扫描、版本与加载器安装、实例重定位、专用运行目录、游戏 Java 选择、快捷方式和普通窗口关闭。
- Microsoft、外置认证和离线账号。导入旧 HMCL 配置时，按已选目录或文件只读解析两代配置，可恢复旧凭据或标注需要重新登录；账号凭据使用 Windows DPAPI 保护。
- 实例模组、资源包、光影、地图和存档操作。地图和世界 ZIP 导入会验证 Windows 文件名、大小写冲突、条目路径、CRC 与解压容量。存档读取、NBT 编辑和原字节备份按世界目录执行。
- Modrinth 与 CurseForge 搜索、排序、兼容文件选择、哈希校验、必要依赖及下载暂存。实例模组可收藏为本地副本或在线项目，并在模组夹间批量管理及导入。
- 汉化工作区包含 CFPA 社区补全、人工编辑、格式校验、导入导出和 FTB／数据包文本应用。默认机器补译为按需加载的 CPU INT8 OPUS-MT 英译中。所有本机补译都要求游戏退出，游戏启动时停止推理并在游戏退出后续跑。
- 好友服务、聊天、恢复密钥、邀请及动态。联网后可使用服务器直连、Terracotta 房间和 Sakura Frp。
- 本地皮肤预览与 LittleSkin 浏览、主题、分层 GPU 磨砂与可调模糊半径、指针视差折射高光、Fluent System Icons、壁纸、欢迎语音与 JDSherbert 界面音效、性能模式、配置导入导出与游玩记录。

## Windows 启动故障修复

便携发布构建缺少 WinUI 资源索引和启动 XAML 页面会导致窗口无法激活。项目发布目标将 PRI 资源索引、App.xbf 和 MainWindow.xbf 写入自包含发布目录，并在打包时校验关键文件。应用激活失败时另外提供 Windows 原生错误对话框和日志。

## 验收范围

现有证据包括 Windows 10 22H2 x64 上 WinUI 主窗口正常显示、同一便携应用重复打开转到已运行窗口、正常关闭进程，以及固定 HMCL 后端的版本安装、实例扫描和 Minecraft 1.20.1 离线启动。独立后端检查覆盖 NBT 读写、原件备份、路径与哈希校验、翻译占位符、CFPA 导入和 Modrinth / CurseForge 文件计划。

### 先前要求核对

| 要求 | 当前交付与验证边界 |
| --- | --- |
| 双架构与安装 | x64 支持 Windows 10 1809 起，ARM64 需 Windows 11 24H2 起。两者具有自包含便携 ZIP 和 MSI，云端检查覆盖运行库架构、后台命令和真实注册表的版本判断。用户设备上的安装、升级和卸载仍需验收。 |
| 账号与迁移 | 按账号页“导入 HMCL 账号”只读导入两代配置。缺少可用在线凭据会标记重新登录，Windows 凭据由 DPAPI 保护。Mac 钥匙串授权需在原系统使用，Windows 客户端通过重新登录恢复在线账号。旧 Mac 加密迁移包入口已移除，好友身份仍支持恢复密钥。 |
| 汉化与游戏性能 | 实例管理的“汉化”页提供社区译文、本机 OPUS-MT INT8、在线补译与人工编辑。Windows 专有 2B 补译已移除。游戏运行时暂停本机推理，退出后从未译项继续。真实模型速度、内存和游戏帧时间尚需在目标硬件测量。 |
| 界面和交互 | 窗口内三色按钮、仓库品牌图标、思源宋体和 Fluent 图标已接入。玻璃卡片覆盖各主页面，可调通透、模糊和阴影。设置面板的圆角与边距依 Mac 源码核对。下拉菜单、折叠观感及各页面像素位置仍需实机对照。 |
| 声音与动画 | 本地欢迎语音和预览已接入。JDSherbert 界面音效使用按许可准备的 soundbank，未提供该素材的云端构建仍可运行。 |
| 源码和签名 | 对应源码与发行包已做隐私检查，Release 提供 SHA-256 校验。公开 MSI 仍未签名，免费申请路线见 [WINDOWS_RELEASE.md](WINDOWS_RELEASE.md)。 |

玻璃滚动采用固定窗口底图，卡片越过窗口边缘时会校正壁纸取样比例。真实账号、跨公网联机、不同游戏和模组的运行仍需实机验收。

只在 windows 分支提交 Windows 工作。跨平台公共改动按上游流程交由 ADsurfboard 审核。Windows 专用标签使用 windows-*。项目分工与署名见 [GOVERNANCE.md](../GOVERNANCE.md)。

# MC Harbor Light

MC Harbor 的轻量 macOS 版本。保留原生窗口、侧栏磨砂、浅色与深色主题，把默认背景、卡片和切换动效做得更轻。一个通用安装包可在 Intel 和 Apple 芯片 Mac 上使用。

[下载 Light 0.1.0](https://github.com/ADsurfboard/MC-Harbor/releases/tag/light-v0.1.0) · [普通版产品介绍](https://github.com/ADsurfboard/MC-Harbor/tree/main) · [问题和建议](https://github.com/ADsurfboard/MC-Harbor/issues/new/choose)

## 系统与芯片

| 芯片 | 最低部署目标 |
| --- | --- |
| Intel x86_64 | macOS Catalina 10.15 |
| Apple Silicon | macOS Big Sur 11.0 |

安装包包含两种架构，支持在更高版本 macOS 上选用对应的原生程序。macOS 10.0–10.14 早于当前界面和并发运行时的部署起点。实际验证覆盖和联网模块要求见[兼容性说明](docs/LIGHT.md)。

## 启动器功能

- Minecraft 和加载器安装、镜像与回退、实例管理、整合包导入导出、实例快捷方式及前置补全。
- 模组、光影、资源包的下载与批量管理，模组夹、备注和中英文搜索。
- lang、KubeJS、FTB Quests、存档数据包汉化工作区，手动编辑和导出，备份及存档编辑。
- Microsoft、离线与外置登录，LittleSkin 皮肤库和 HMCL 迁移。
- 好友、聊天、联机邀请、标准 Minecraft 服务器连接和联机模块。
- 可调主题、反色、壁纸库、动态壁纸与可选欢迎播报。

首次使用依赖启动器 Java 的功能时，优先复用同架构 Java 17 或更新版本。没有合适的本机运行时时会自动下载并校验约 54 MB 的 Liberica JRE 17。不同游戏版本所需的 Java、资源与模组各自占用磁盘空间。Light 的默认游戏库、配置和凭据单独存放，可在设置中选择既有游戏库。

## 构建与许可

[构建步骤](BUILDING.md) · [服务说明](docs/SERVICES.md) · [GPL-3.0 或更高版本](Licenses/LICENSE)

**ADsurfboard** 主导 MC Harbor，负责 macOS 与 iOS / iPadOS。**时咨月.** 负责 Windows、Android 和 Linux 的移植。完整贡献记录见[主仓库说明](https://github.com/ADsurfboard/MC-Harbor/tree/main)。

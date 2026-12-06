# MC Harbor Light 兼容性

## 启动器与游戏运行时

启动器对 Intel 使用 macOS 10.15 部署目标，对 Apple Silicon 使用 macOS 11.0 部署目标。旧系统使用 AppKit 窗口、表格、文本编辑和文件面板。系统版本可用时使用相应的 SwiftUI 组件。原生侧栏采用系统材质，面板用静态圆角和分隔线，默认背景为静态渐变。壁纸库仍可管理图片与视频。

首次使用游戏安装、启动、存档编辑、模组元数据等 Java 后端功能时，复用已安装的同架构 Java 17+。否则从 BellSoft 下载固定版本 Liberica 17.0.21.1，校验字节数与 SHA-256 后解压到 Light 的独立资料目录。游戏需要的 Java 版本随 Minecraft 版本、加载器及模组变化，仍由 HMCL 为实例选择或下载。系统、显卡及对应 JRE 也须符合游戏版本的要求。 [BellSoft 支持配置](https://bell-sw.com/pages/supported-configurations/)

Apple 系统翻译从 macOS 15 起可用。更旧系统可用内置与社区译文、手动编辑、AI 提取导回，或在确认后选择在线补全。Sakura Frp 官方客户端当前要求 macOS 13，旧系统可用标准服务器地址和陶瓦房间。联机服务的实际可用性受公共节点、账号及网络连通性影响。 [SakuraFrp 官方文档](https://doc.natfrp.com/launcher/usage.html)

## 数据目录

Light 默认使用 `~/Library/Application Support/MC Harbor Light`，并使用独立的启动器凭据服务。已有游戏库可以从设置中选取，HMCL 账号迁移可在账号页触发。便携模式使用应用旁的 `MCHarborLight.portable` 标记，资料目录为 `MCHarborLightData`。

## 验证范围

部署目标由编译器可用性检查与实际 Mach-O 元数据验证。macOS 10.15 和 26 的真实系统测试尚未覆盖。发行包 SHA-256、两个架构的验证环境与具体结果见对应 GitHub Release。

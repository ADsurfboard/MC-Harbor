MC Harbor Linux x64 第三个预览包，参考 macOS 1.7.1 Apple Silicon 的页面与交互。此为社区移植预览，不替代上游 macOS／Windows 正式版。

### 下载与安装

- Debian 12／13 amd64：下载 `mc-harbor_1.7.1~linux3_amd64.deb`，右键选择“GDebi 软件包安装程序”或“软件安装”，点击安装。系统依赖通过 Debian 软件源自动处理，需要联网。
- 从应用菜单打开 **MC Harbor**。已有 linux1／linux2 测试版时，打开此包即可升级；配置和游戏数据保存在用户目录。
- 自带 .NET、JRE 21、JavaFX、翻译 Python 和思源宋体，无需另装 SDK 或字体。系统媒体库使用 Debian 的 `libmpv2`。
- 同时提供对应源码 ZIP 与 SHA-256 校验文件。源码的 `SNAPSHOT.json` 及程序的 `source-manifest.json` 记录提交和逐文件摘要。

### 本次内容

- 七个主页面、实例管理与弹窗布局参考 Mac 版；按钮内容居中，嵌入思源宋体 Regular／Bold。
- 窗口内玻璃、磨砂、边缘折射与图片／视频壁纸；主题、通透度与减少动态效果设置。
- 兼容 Mesa／虚拟显卡的视频回退路径，持续更新动态玻璃；异步播放控制与窗口退出清理。
- 游戏库、下载与安装、账户与皮肤、资源管理、NBT 编辑、汉化、好友及联机的 Linux 界面与适配。
- 资源多选启停、筛选与拖入；汉化原文／草稿并列编辑和布局恢复；PNG／JPEG 图库、gzip 日志、LAN 端口及实例设置。
- Ubuntu 24.04／26.04 自动构建；Debian 12／13 安装、依赖解析、已安装程序检查及卸载。只有全部任务通过后，标签工作流才公开本预览包。

### 验证范围

自动化覆盖共享业务、真实 Java 桥接、生产页面渲染、玻璃像素检查、Xvfb／Mesa 下的窗口及媒体、随包 Python，以及 Debian 安装和卸载。发布附带 `MC-Harbor-Linux-checks.zip`，保存页面截图及 Ubuntu 24.04、Debian 12／13 检查报告；完整构建产物可在此标签的 **Actions → Linux build and regression checks** 下载。

实际 GPU、输入法、桌面钥匙环、Microsoft 授权、真实 Minecraft 启动及多人联机仍待人工验收。因此保留 **Pre-release** 标记，不声称全部功能已通过实机测试。发布资产以 Debian 安装包为主；其他打包形式保留为 CI 测试产物。

安装与构建细节见 [Linux 说明](https://github.com/shiziyueyuan/MC-Harbor/blob/linux-v1.7.1-preview.3/docs/LINUX_PORT.md)，页面对应见 [布局说明](https://github.com/shiziyueyuan/MC-Harbor/blob/linux-v1.7.1-preview.3/docs/LINUX_LAYOUT.md)，验收边界见 [QA 记录](https://github.com/shiziyueyuan/MC-Harbor/blob/linux-v1.7.1-preview.3/docs/QA-LINUX.md)。

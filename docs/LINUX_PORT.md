# MC Harbor Linux 开发版

本分支新增 Linux x64 客户端，视觉与功能参考 macOS 1.7.1 Apple Silicon 版，复用固定 HMCL 3.16.4 内核。版本为 1.7.1；当前属于开发版，尚未完成 Linux 桌面、真实游戏和在线服务的发布验收。实际证据见 [QA-LINUX.md](QA-LINUX.md)。

## 功能

- 游戏库扫描、搜索、收藏、名称和图标、独立实例设置；原版及 Fabric、Forge、NeoForge、Quilt、OptiFine、Legacy Fabric、Cleanroom 安装；修复、依赖检查与补全、整合包导入导出、备份、空间统计、快捷方式与回收站。
- Microsoft 设备码、离线及外置认证；角色选择、HMCL 只读迁移、加密登录包导入导出、皮肤和披风预览、皮肤应用及 LittleSkin 收藏。
- Modrinth／CurseForge、中英文搜索、分区与排序、按实例筛选兼容版本、必需依赖、摘要校验、模组夹；下载完成后，运行中的实例延迟到游戏退出再安装。
- 模组、资源包、光影、存档、截图和日志管理；NBT 存档编辑使用修订校验和原件备份。
- 汉化草稿、范围选择、人工编辑、CFPA、AI 原文模板、译文导入、资源包导出、任务／数据包应用；四种在线服务及 Qwen 自定义接口；本机 OPUS-MT INT8 按需下载模型，游戏启动时暂停本机推理，退出后续跑。
- 好友身份恢复、申请、聊天、草稿、备注、共享记录／皮肤、邀请、WebSocket 和轮询；服务器直连、Terracotta 房间、Sakura Frp。
- 210 px 导航、嵌入思源宋体 Regular／Bold、按钮内容居中、玻璃卡片、四种外观、十个配色范围、反色与对比度保护、图片／MP4 壁纸、皮肤拖动与动作、欢迎粒子和四种播报、界面音效、减少动态效果与性能模式。

Windows 独有的 2B 补译不在本次 Mac 功能对齐范围。原生 Wayland、ARM64 和 Flatpak 也未声明支持。Linux 的窗口内玻璃由 Skia 实现：清晰／漫射双层背景采样、沿圆角连续折射、方向高光、细颗粒和明暗可读性保护。通透度连续控制背景细节，磨砂为独立模式；拖动滑杆即时预览，停止后合并保存设置。

弹窗独立采样窗口背景，文字和控件保持清晰。视频壁纸经 OpenGL 缩小后采样，以约 6 次／秒更新玻璃；仅传回小尺寸背景帧，关闭、最小化和游戏运行时停止相应工作。Mesa 软件渲染和已识别的虚拟显卡使用最高 720 px 的软件视频转换，再通过 OpenGL 呈现与采样，以限制 CPU 负担。系统桌面背景模糊和 macOS 原生材质仍有视觉差异，真实 GPU 路径需在 Linux 验收。

页面已按 Mac SwiftUI 源码重排：下载顶部七分类、账号与好友分栏、设置四分类，以及带固定标签的实例管理。尺寸与验证记录见 [LINUX_LAYOUT.md](LINUX_LAYOUT.md)。

## 构建

### Debian 图形安装

Debian 12／13 amd64 可使用 `mc-harbor_1.7.1-linux3_amd64.deb` 预览包。把文件复制到虚拟机，右键选择用“软件安装”或“GDebi 软件包安装程序”打开，点击安装并输入管理员密码。安装器通过 Debian 软件源处理系统依赖，需要联网；安装后从应用菜单搜索 **MC Harbor**。已安装 linux1／linux2 时，同样打开 linux3 并点击升级即可；思源宋体随程序提供，无需额外安装。

如果文件默认被归档管理器打开，请改用 GDebi。系统没有 GDebi 时，可通过“新立得软件包管理器”搜索 `gdebi`，标记安装后点击应用。运行程序使用普通桌面账号；包管理器负责安装和卸载程序文件，个人配置和游戏保存在用户目录。

`.deb` 把程序安装到 `/opt/mc-harbor`，添加 `/usr/share/applications/mc-harbor.desktop` 和图标。Debian 12／13 的 ICU、OpenSSL、GTK 包名通过替代依赖声明兼容；媒体库使用 Debian 自己的 `libmpv2`，不带入 Ubuntu 媒体库。当前版本为开发测试包，实际 Debian 图形安装与运行仍待验收。

维护者运行 `bash tools/build-linux.sh --test --deb` 生成 `.deb` 和对应源码。`tools/check-linux-deb.py` 检查 Debian 容器格式、全部文件摘要、执行权限、菜单入口和依赖；Linux 上额外使用 `dpkg-deb` 解析。CI 新增 Debian 12／13 容器，检查依赖安装、已安装程序的图形／媒体路径，以及卸载。

### 从源码构建

目标环境为 Ubuntu 24.04／26.04 x64、GNOME／KDE、X11 或 XWayland。可移植发行包应在 24.04 上制作，以免引入更高版本 glibc 的媒体库。GitHub 已提供 [ubuntu-26.04 构建标签](https://github.com/actions/runner-images/blob/main/README.md)，仓库工作流按两版分别构建，不代表两版均已人工验收。

安装 .NET SDK 10.0.404、JDK 21、Python 3.12，并准备桌面依赖：

```bash
sudo apt-get update
sudo apt-get install -y libx11-6 libxext6 libxrandr2 libxi6 libice6 libsm6 \
  libfontconfig1 libgl1 libegl1 libgtk-3-0t64 libmpv2 libsecret-tools \
  libicu-dev libssl-dev zlib1g desktop-file-utils xvfb
python3 tools/setup-linux-deps.py
dotnet run --project tests/core-checks/CoreChecks.csproj
dotnet run --project tests/linux-ui-checks/LinuxUiChecks.csproj
python3 tools/build-backend-common.py
python3 tools/check-backend-common.py \
  --java build/linux-x64/Runtime/bin/java --javafx build/linux-x64/javafx
python3 tools/check-java-fixtures.py --jdk "$JAVA_HOME"
bash tools/build-linux.sh --test
```

依赖锁记录官方资源 URL、架构、大小和 SHA-256。准备脚本校验后解包，支持 Windows 构建机交叉准备 Linux 载荷。默认构建不刷新锁；`resolve-linux-deps.py` 仅在维护者明确升级依赖时运行。

测试包允许缺少许可限制下未提交到源码仓库的音效声库。完整打包前，按主 README 的约定准备 JDSherbert 音效素材并运行 `tools/make-soundbank.py`；无声库时完整发行构建会失败。已有声库会随包保留。源码压缩包不包含原始音效或声库。

```bash
# 完整 tar.gz；需要已准备音效声库和 Linux 媒体依赖
bash tools/build-linux.sh
# tar.gz 与 AppImage；打包工具按资源 ID 和 SHA-256 锁定
bash tools/build-linux.sh --appimage
# CI 可生成单独标注的测试 AppImage
bash tools/build-linux.sh --test --appimage
```

脚本输出在 `build/`。打包清单为 `payload-sha256.json`，归档摘要为 `SHA256SUMS-linux.txt`；`build-info.json` 标明声库、媒体和验收状态。公开发行前还要核对最终媒体库的许可证及对应源码交付。

在 Linux 构建机可执行 `xvfb-run -a python3 tools/check-linux-native.py`，验证发行包窗口、OpenGL 视频玻璃采样、MP3 解码、单实例转交，以及随包 Python／CTranslate2 的离线安装和导入。加 `--appimage build/MC-Harbor-Linux-x64.AppImage` 验证 AppImage 解包运行。CI 使用 Mesa 软件 OpenGL 与空音频设备，不代替实际显卡和扬声器验收。

## 运行与数据

```bash
tar -xzf MC-Harbor-Linux-x64-ci.tar.gz
./MC-Harbor-Linux/AppRun
# AppImage 在不能使用 FUSE 的环境中解包执行
chmod +x MC-Harbor-Linux-x64.AppImage
./MC-Harbor-Linux-x64.AppImage --appimage-extract-and-run
```

Windows 交叉生成的测试包没有 Linux 媒体库，测试机需要安装 `libmpv2`。Linux 主机打包时会收集媒体库；glibc、显卡驱动和桌面仍由系统提供。Wayland 会话必须有可用的 XWayland 与 `DISPLAY`。启动器自带 .NET、JRE 21、JavaFX、Python 和翻译 wheels，游戏 Java 由后端按游戏要求管理。

默认使用 `~/.config/mcharbor`、`~/.local/share/mcharbor`、`~/.cache/mcharbor`、`~/.local/state/mcharbor` 和 `$XDG_RUNTIME_DIR/mcharbor`，尊重有效的绝对 XDG 路径。默认游戏库为 `~/.minecraft`，可在设置中切换。

`SHENGGAN_DATA_DIR=/absolute/path` 可指定隔离数据根；tar.gz 目录或原 AppImage 旁的 `MCHarbor.portable` 标记使用旁边的 `MCHarborData`。应用数据目录为 0700，原子写入的私有文件为 0600；应用不会向 AppImage 挂载目录写入。

在线凭据通过 `secret-tool` 使用桌面 Secret Service，秘密只经标准输入传递。没有客户端时使用会话存储；钥匙环锁定时，可在设置开启“仅本次会话登录”。Windows DPAPI 和 macOS 钥匙串数据需要在来源系统导出加密登录包，或重新认证。

游戏运行时保留启动器，关闭窗口会提示先在游戏内保存退出。取消启动不会强行终止已经启动的游戏；明确的“请求终止”入口会提示未保存数据的风险。正常关闭会等待任务取消和文件写入结束，并释放联机辅助进程。

## 开发目录

`shared/MCHarbor.Core` 提供模型、账号、资源、文件事务、进程桥接及业务服务；`linux/MCHarbor.Linux` 提供 Avalonia 页面和 Linux 桌面／媒体／联机适配。共享核心由既有跨平台实现抽取，本 PR 不包含 Windows 界面改动。Java 后端保持 UTF-8 JSON Lines 协议和 Java 17 字节码。

Linux 的 Java 源码和回归夹具分别位于 `linux/backend`、`linux/backend-checks`，以已测试的兼容实现为起点；Linux 使用 `build-backend-common.py` 编译，不覆盖主线 `backend/`，避免回退 macOS 已发布的后端行为。后续公共后端合并可逐项对照回归夹具。macOS 原构建入口继续保留。所有测试在独立临时目录运行，不读取真实账号和游戏存档。对应源码导出入口为 `tools/package-linux-source.py`，未提交快照必须显式使用 `--snapshot` 并保留快照清单。

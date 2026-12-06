# 构建 MC Harbor Light

在 macOS 上准备带有 Swift concurrency back-deployment library 的 Xcode 或命令行工具、Python 3.9+ 和 JDK 21。可在 Intel 或 Apple Silicon 主机上交叉构建两个架构。在 Apple Silicon 上运行 Intel 验证需要 Rosetta。

```sh
python3 tools/build-native.py
python3 tools/check-light.py
```

构建脚本会按大小与 SHA-256 校验从 Maven Central 下载固定的 OpenJFX 依赖。也可通过 `HMCL_FX_DIR` 指向已有且匹配的三个 JAR。用 `JAVA_HOME` 选择构建 JDK。内置界面音效来自 [JDSherbert](https://jdsherbert.itch.io/ultimate-ui-sfx-pack)，正式构建使用依照其条款制作的 `build/Interface.soundbank`，或用 `JDS_WAV_DIR` 指向下载包中的 `Stereo/wav (HD)` 自动生成。原始音效与声库不随源码分发。纯测试构建可设置 `HARBOR_TEST_WITHOUT_SFX=1`。

输出 `build/MC Harbor Light.app`、通用 ZIP 和 SHA-256 校验文件。应用采用临时签名，未做 Apple 公证。`check-light.py` 会校验实际二进制的部署目标、解包签名与后端。可以重复传入 `--runtime /path/to/bin/java` 测试各自架构的 JRE 17。

`vendor/HMCLCore.jar` 对应 `upstream/HMCL-3.16.4-source.tar.gz`，无 GUI 桥接代码位于 `backend/`。OpenJFX 源码见 [OpenJFX 21.0.8](https://github.com/openjdk/jfx/tree/21.0.8%2B1)，发行用 JAR 移除了后端不使用的原生渲染库。

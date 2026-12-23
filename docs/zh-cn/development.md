# AegiNext Mobile 开发与维护

[English](../en/development.md) · **简体中文**

`Apple/` 包含 SwiftUI、UIKit、AVFoundation 和 iOS NativeAOT 桥接工程。安卓原生 C# 客户端位于 `Android/`，使用 Android 文档授权、原生媒体编解码与前台媒体处理服务。`Shared/` 存放双端托管引擎、锁定的桌面核心子模块、离线模型构建、图标、英文词表、默认设置、测试夹具和工作台设计原型。

## 开发环境

两端使用 .NET SDK 10.0.404。Apple 构建使用 Xcode 27.2。Android 构建使用 .NET Android workload、JDK 17、Android SDK 36、Build Tools 36 和支持 ARM64 的 Android NDK。使用安装了 Android workload 的 SDK 运行以下命令。

```bash
git submodule update --init Shared/Vendor/AegiNext
dotnet workload install android
./build-core.sh

./Apple/Distribution/build.sh
./Apple/Distribution/build.sh --test unit
./Apple/Distribution/build.sh --test ui --destination 'platform=iOS Simulator,name=iPhone 17 Pro,OS=26.0'

dotnet build Android/AegiNext.Mobile.Android.csproj
```

根目录的 `./build-core.sh` 默认准备两端的 Debug 构建依赖。只开发一端时，可传 `--platform android` 或 `--platform ios`，使用 `--configuration Release` 可选择 Release。Android 准备共享构建输入、OpenH264 编码器、语音运行库和 NuGet 依赖。iOS 生成真机与模拟器的 XCFramework，完成后可打开 `Apple/AegiNextMobile.xcodeproj` 进行开发。

Apple 测试结果位于 `Apple/build/TestResults/`。发布构建将 Git 锁定的桌面核心导出至隔离目录。开发联调可通过 `./Apple/Distribution/build-core.sh --core-source PATH` 指定桌面源码。

Android 联调也可以使用本地桌面源码。先准备带移动端构建补丁的副本，再将其传给 `AegiNextSourceRoot`。

```bash
desktop_core=$(cd ../aegi-next && pwd)
mobile_core=$(mktemp -d)
bash -euo pipefail -c '
    source Shared/Distribution/core-source.sh
    resolve_mobile_core "$1"
    prepare_mobile_core_source "$2" "$source_repository"
' prepare-mobile-core "$desktop_core" "$mobile_core"
dotnet build Android/AegiNext.Mobile.Android.csproj -p:AegiNextSourceRoot="$mobile_core"
```

两端随包分发 Koumori `2026.10.25.14` 模型及许可。构建脚本从子模块的 `Models/koumori` 或相邻训练仓库的 `aegi-next-koumori/artifacts/model` 读取八个文件，也可通过 `AEGINEXT_KOUMORI_MODEL_DIR` 指定目录。模型按固定清单校验 SHA-256。

两端还需要 Python 3.12 或更高版本、CMake 和 Ninja。`Shared/Distribution/Speech/build.py` 首次构建按 SHA-256 检查 whisper.cpp 1.9.6 源码与 sherpa-onnx 2.0.4 原生包，缓存到 `Shared/build/Speech`。Android 只打包一份 ONNX Runtime，iOS 将原生桥静态链接到设备与模拟器切片。锁定源码和本地覆盖均由 `Shared/Distribution/core-source.sh` 引入 `AegiNext.Inference` 与 `AegiNext.Speech`。移动补丁仅应用于构建副本。桌面核心提交尚未发布时，其他设备需要先取得对应的 Git 对象。

Android 的 sherpa-onnx 2.0.4 预编译库依赖 ONNX Runtime 1.28.2 的符号版本。构建脚本 `Android/Distribution/speech_ort.py` 核对输入摘要，再将打包副本中两个 C 入口的 ELF 版本要求绑定到本应用的 1.31.0。升级任一库时，核对 C API、符号和输入摘要，重跑 `python3 -B Android/Tests/test_speech_ort.py` 及原生模型测试。设置下文的 `AEGINEXT_SPEECH_FIXTURES` 后运行 `python3 -B Android/Tests/test_speech_models.py`，它从签名 Debug APK 提取实际库，在临时 ARM64 模拟器上运行。

## 双端验收

用户可见的功能、交互、设计或布局在同一个合并请求中完成双端更新。维护者按当前提交核对两端测试、配对截图和受影响的人工场景。运行 `python3 Shared/Tests/run-parity.py --check` 可检查场景清单，设备配置与验收命令见 [双端验收](../../Shared/Tests/Parity/README.md)。

### iOS 离线语音模型测试

在 Xcode 的 Test 操作环境变量或临时 `.xctestrun` 的 `EnvironmentVariables` 中，将 `AEGINEXT_SPEECH_FIXTURES` 设为测试进程可读的绝对目录。将以下文件的只读副本放在同一级，运行 `AegiNextMobileTests/MobileSpeechModelTests`。未设置该变量时两项测试都会跳过。

| 夹具 | 文件名 |
|---|---|
| whisper.cpp 示例音频 | `jfk.wav`，可取自 `Shared/build/Speech/whisper/samples/` |
| Whisper Large v3 Q5 | `ggml-large-v3-q5_0.bin` |
| pyannote 3.0 和 CAM++ | `model.onnx`、`embedding.onnx` |
| VoxLock v2 浮点权重 | `voxlock_enroll.onnx`、`voxlock_chunk.onnx` |

测试在临时目录导入和选用模型，使用独立资源库核对转写、候选填词、声纹训练、角色识别、定向提取、生成、撤销和重开。测试不下载模型。声纹登记和识别使用同一段录音，结果只能验证功能链路。真机加速和不同录音之间的识别质量需要另行评估。

## 发布与签名

在终端运行 `./release-ios.sh` 或 `./release-android.sh` 可以交互选择发布选项。已通过参数提供的选项会直接使用，交互菜单只补齐缺项。两个脚本都支持 `--help` 和 `--non-interactive`。应用版本使用三段数字，构建号使用正整数。脚本按平台分别建议下一个构建号。

### iOS

`--action install` 使用开发签名导出并安装至指定设备，`export` 导出本地 IPA，`upload` 通过 Xcode 上传到 App Store Connect。自动签名使用已有的 Xcode 配置，允许联网更新描述文件时添加 `--allow-provisioning-updates`。手动签名可传证书名称或 SHA-1，以及描述文件名称或 UUID。上传可用已登录的 Xcode 账号或 `--asc-key-path`、`--asc-key-id`、`--asc-issuer-id`，Xcode 返回结果保存到归档目录的 `upload-result.json`。

```bash
./release-ios.sh --list-devices
./release-ios.sh --action install --version 0.1.0
./release-ios.sh --non-interactive --action export --version 0.1.0 --build 10 --team TEAM_ID --auto-sign --ipa release-testing
./release-ios.sh --non-interactive --action install --archive Apple/Artifacts/0.1.0/10/AegiNextMobile.xcarchive --auto-sign --device DEVICE_ID
./release-ios.sh --non-interactive --action export --version 0.1.0 --build 11 --team TEAM_ID --signing manual --certificate "$CERTIFICATE_SHA1" --profile PROFILE_UUID --ipa release-testing
./release-ios.sh --non-interactive --action upload --version 0.1.0 --build 12 --team TEAM_ID --auto-sign
```

`Apple/Artifacts/<版本>/<构建号>/` 保存归档、调试符号和构建记录。归档会在导出、上传或真机安装之前保存。分发失败可使用同一 `--archive` 重试。旧入口 `./release.sh --version ... --build ... --team ... --bundle-id ... [--ipa debugging]` 继续支持，历史归档亦可向 `release-ios.sh` 显式传入路径。

### Android

使用仓库锁定的 .NET SDK 和 Android workload、JDK 17 与 Android SDK 36。可通过 `DOTNET_ROOT`、`JAVA_HOME` 和 `ANDROID_HOME` 指定工具位置。Release APK 支持 Android 14（API 34）及以上 ARM64 设备，目标 API 为 36。

```bash
./release-android.sh --non-interactive --version 0.1.0 --build 1 --create-keystore "$HOME/Library/Application Support/AegiNext/Signing/android-release.jks" --key-alias aeginext
./release-android.sh --non-interactive --version 0.1.0 --build 2 --keystore "$HOME/Library/Application Support/AegiNext/Signing/android-release.jks" --key-alias aeginext
```

Android 会使用 NDK 从固定的 Cisco OpenH264 2.7.0 源码编译备用 H.264 编码器。自动模式在系统视频编码器报错时使用它；硬件模式仅接受硬件编码。首次构建下载并校验源码，以后复用本地缓存。离线构建可通过 `AEGINEXT_OPENH264_ARCHIVE` 指向官方提交 `1bca62311e447fd9c39fc93de2c4b96cd5ce971c` 的源码 tar.gz，`ANDROID_NDK_HOME` 可指定工具链。[OpenH264 2.7.0 上游源码](https://github.com/cisco/openh264/tree/1bca62311e447fd9c39fc93de2c4b96cd5ce971c)

首次创建会生成长期自签名证书，随机密码存入 macOS 登录钥匙串，服务名为 `org.aeginext.mobile.android.release`，库密码账号为密钥库的绝对路径，兼容旧版的「绝对路径#别名」。后续发布应指定同一个密钥库和别名以支持覆盖升级。请自行备份密钥库及对应凭据。使用现有密钥库或 CI 时，可传 `--store-pass env:变量名`、`file:文件路径` 或 `keychain:服务名`；别名密码不同则增加 `--key-pass`。新建密钥库保存在仓库外。

成功后在 `Android/Artifacts/<版本>/<构建号>/` 获取 `AegiNextMobile.apk`、`SHA256SUMS` 和包含证书指纹的 `build-info.txt`。脚本核验签名、包标识、版本、架构、16 KB 对齐和包内离线模型。附带 `--install --device SERIAL` 可在校验后安装，设备列表可用 `--list-devices` 查看。

## 工作台与本机验收

从「工程」打开 .aeginext 文件，使用 Files 选取或重连媒体。时间线支持在空白区拖动、双指连续缩放、波形和语谱能量图。选中片段后可拖动片段及关键帧，或在字幕列表内修改文字和时码。富文本支持逐字样式和卡拉 OK 计时。特效面板提供关键帧、蒙版和图形编辑。样式库和特效库支持整卡选择。个人库、窗口布局和恢复快照保存在 App 沙盒中。

顶部「导出」可按全部或所选轨道生成 ASS、SRT、LRC 或增强 LRC 文件。增强 LRC 保留逐词时间。格式转换有损失或关联媒体的播放零点未知时，面板会展示诊断，确认后才打开文件保存位置。视频烧录支持 SDR H.264／AAC MP4。「工程 → 任务中心」可查看音频分析和视频压制进度、取消任务并存储已完成的影片。iOS 可为用户发起的压制提供后台继续时间。默认构建使用桌面共享的 Skia／HarfBuzz 渲染器，视频预览与烧录共用该渲染路径。开发时可用 `--system-renderer` 单独构建 Core Text 兼容路径。

「工程 → 设置」提供快捷键、外观与语言、配色、后续处理、音频分析、语音分析和预览。可导入桌面 v1–v6 的 `.aegisettings`。导出使用 v6，不带压制预设、计算设备偏好或本机模型目录。打开「资源库 → 压制预设」管理预设，导出面板读取同一份数据。首次迁移会保留已有库条目，并合并旧版设置包与移动端预设。仅供移动端使用的高度和质量偏好留在本机。

从欢迎页或工作台打开「资源库」管理个人样式、特效脚本、角色声库与压制预设。在「导入与导出」中混选 `.aegilibrary`、`.aegistyles`、`.ass`、`.aegivoice`、`.aegiexports`、`.aegieffect` 或 `.aegifx`，核对预览与冲突后确认导入。勾选要分享的已保存条目即可导出 `.aegilibrary`。所选样式的完整字体族都在个人库时，可以随包导出。特效脚本支持高亮和补全，调整样例文字、时长、样式和参数可预览当前草稿。

### 工程续编

手机从「更多」或字幕工具栏进入「语音分析」，平板使用停靠面板。自动打轴、多人声和独立转写复用本地 16 kHz 单声道音频。先复核候选，按需「转写所选」填入正文并保留原起止时间。生成字幕时一次写入新轨道，重叠候选拆轨，可整体撤销。换音轨或工程后需重新分析。任务中心可取消分析并查看设备详情。「时间线 → Koumori 智能吸附」分别匹配字幕起止点，最大距离在「设置 → 语音分析」调整，默认 250 ms，范围 1–1000 ms。

「管理模型」支持用户主动下载和本地导入。可选取 Whisper 的 GGML 文件或模型目录，分段和声纹模型按目录清单校验，VoxLock 需要同时选中两份配套权重。三类引擎分别记住设备。只有默认模式允许回退，手动指定失败需手动切换。Koumori 支持平台可用的 Core ML 或 QNN。NNAPI 不保证指定 GPU 或 NPU。iOS Whisper 可使用 Metal 或配套 Core ML 加速包。Android Whisper 和双端说话人运行库当前使用 CPU。真机加速验收需记录设备、请求、实际后端与错误原因。

「角色声库」可登记声样、训练并选用声纹版本。可指定角色进行人声提取。分享时显式选择声样或模型。v22 工程保存说话人快照，旧工程由共享核心迁移。富文本编辑器按 UTF-16 范围提交，未选择文字时的格式仅应用于后续输入，输入法上屏后写入草稿。

共享回归使用 `dotnet test Shared/Tests/Engine.Tests`。Android 的音频、语音复核、菜单与预设测试分别位于 `Android/Tests/AudioAnalysis`、`Speech`、`WorkbenchMenu` 和 `VideoPresets`。双端场景和采集命令见 [验收说明](../../Shared/Tests/Parity/README.md)。

「工程 → 合并工程」可一次选入多个画布尺寸、参考白一致的工程，合并后可整批撤销。「工程素材」管理图片、文件夹和时间线图片片段。默认将导入图片复制到工程，也可链接外部文件。授权失效后可重新选择原图。iPhone 从「更多」打开工程素材。

启动后先进入欢迎页，可以新建工程、从「文件」打开工程，或点选最近使用的 20 个工程之一。向左滑动工程行，再点「从列表移除」，工程文件会保留。窗口有未保存的草稿时，欢迎页会显示「恢复未保存的工程」。编辑时可通过「工程 → 返回欢迎页」切换工程。文件授权失效时可以继续查看本地保存的工程快照，通过「工程 → 重新授权工程」选择原文件。手动打开工程时，如果还没有该文件夹的授权，工作台会提示选择工程所在文件夹，以便读取引用的视频、图片和字体。同一文件夹的授权可以复用。也可以点「稍后」继续编辑，需要时再通过「工程 → 授权工程文件夹」选择目录。另存为会先选文件夹和文件名，跨目录复制托管资源并重新定位相对引用。

「工程 → 导入字幕」提供 ASS、SRT 和 LRC 导入预览与转换诊断。同一 `.lrc` 入口可读取普通行时间和增强逐词时间。编辑时可从轨道标题菜单管理轨道，从片段菜单复制及按播放头粘贴。动画检查器可编辑有序变换及普通关键帧。关闭轨道会影响本窗口的画面预览与压制默认选轨。

视频压制会冻结提交时的工程与参数。在 iOS 提供后台运行时间时，离开应用后压制可继续。系统结束任务后，可以在任务中心从头重试，必要时重新授权同一份源素材。

在本机通过 Files 打开「被搭讪了」的副本测试实际工作流。自动测试使用随测试目标打包的短 VFR 夹具。

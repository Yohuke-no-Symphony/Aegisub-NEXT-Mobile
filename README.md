# AegiNext Mobile

AegiNext 的 iPadOS／iOS 离线字幕工作台。支持 iOS 和 iPadOS 26.0 及以上版本。iPad 提供可调整的工作区，iPhone 在上方保留预览，下方按功能标签切换。

界面设计基准位于 `web-prototype/index.html`。原生 App 通过 SwiftUI、UIKit 和 AVFoundation 接入设备能力。C# 共享源码由 `Vendor/AegiNext` 子模块锁定。桥接工程和头文件位于 `NativeCore/`。NativeCore 编译共享的 Core、Application、SubtitleFormats 和 Rendering。移动端构建与运行均无需桌面 App 或 Avalonia。

## 开发环境

安装 Xcode 27.2 与 .NET SDK 10.0.404。默认用 Apple Silicon 构建。选用其他 Xcode 安装时设置 `DEVELOPER_DIR`。

```bash
git submodule update --init Vendor/AegiNext
./Distribution/build.sh
./Distribution/build.sh --test unit
./Distribution/build.sh --test ui --destination 'platform=iOS Simulator,name=iPhone 17 Pro,OS=26.0'
```

模拟器构建默认跳过签名。测试运行结果保存在 `build/TestResults/`。按 `xcrun simctl list devices available` 选择已安装的型号与系统。使用共享 Scheme `AegiNextMobile` 在 Xcode 中开发前，先执行 `./Distribution/build-core.sh --configuration Debug`，然后打开 `AegiNextMobile.xcodeproj`。

核心构建把锁定提交导出到构建目录，并分别发布设备和模拟器产物。使用桌面工作目录联调时可显式指定 `--core-source`。正式归档从锁定源码重建。

构建需要完整的 Koumori `2026.10.25.14` 模型目录。可设置 `AEGINEXT_KOUMORI_MODEL_DIR` 指向八个模型文件所在目录。默认先读取锁定桌面源码的 `Models/koumori`，也支持相邻训练仓库的 `aegi-next-koumori/artifacts/model`。脚本校验固定清单和各文件的 SHA-256，将模型、Whisper 许可及 ONNX Runtime 第三方声明一并封装。

## 真机与归档

从 `xcrun devicectl list devices` 获取已配对设备的标识，并使用自己的签名团队和 App 标识。

```bash
./Distribution/build.sh --install --device DEVICE_ID --team TEAM_ID --bundle-id BUNDLE_ID
./release.sh --version 0.1.0 --build 1 --team TEAM_ID --bundle-id BUNDLE_ID --ipa debugging
```

本地 Release 归档输出到 `Artifacts/0.1.0/1/`。要导出适用于注册设备的发行测试包，可使用 `--ipa release-testing`。需要 Xcode 联网更新签名配置时，显式添加 `--allow-provisioning-updates`。

## 工作台与本机验收

从「工程」打开 .aeginext 文件，使用 Files 选取或重连媒体。时间线支持在空白区拖动、双指连续缩放、波形和语谱能量图。选中片段后可拖动片段及关键帧，或在字幕列表内修改文字和时码。富文本支持逐字样式和卡拉 OK 计时。特效面板提供关键帧、蒙版和图形编辑。样式库和特效库支持整卡选择。个人库、窗口布局和恢复快照保存在 App 沙盒中。

顶部「导出」可按全部或所选轨道生成 ASS、SRT、LRC 或增强 LRC 文件。增强 LRC 保留逐词时间。格式转换有损失或关联媒体的播放零点未知时，面板会展示诊断，确认后才打开文件保存位置。视频烧录支持 SDR H.264／AAC MP4。「工程 → 任务中心」可查看音频分析和视频压制进度、取消任务并存储已完成的影片。iOS 可为用户发起的压制提供后台继续时间。默认构建使用桌面共享的 Skia／HarfBuzz 渲染器，视频预览与烧录共用该渲染路径。开发时可用 `--system-renderer` 单独构建 Core Text 兼容路径。

「工程 → 设置」提供快捷键、外观与语言、配色、后续处理、音频分析、预览和压制预设。可导入桌面版 v1–v4 的 `.aegisettings`，应用移动端支持的字段并保留桌面数据，重新导出后可回导 PC。

### 工程续编

在「字幕 → 字幕工具 → 自动打轴」中，分析当前音轨，试听、调整并采纳候选时间。重叠候选会分配到不同轨道，正文留空供填写。「时间线 → Koumori 智能吸附」在拖动字幕时分别匹配起点和终点。「设置 → 音频分析」可调整最大吸附距离。分析在本机执行，可从任务中心取消。

「工程 → 合并工程」可一次选入多个画布尺寸、参考白一致的工程，合并后可整批撤销。「工程素材」管理图片、文件夹和时间线图片片段。默认将导入图片复制到工程，也可链接外部文件。授权失效后可重新选择原图。iPhone 从「更多」打开工程素材。

启动后先进入欢迎页，可以新建工程、从「文件」打开工程，或点选最近使用的 20 个工程之一。向左滑动工程行，再点「从列表移除」，工程文件会保留。窗口有未保存的草稿时，欢迎页会显示「恢复未保存的工程」。编辑时可通过「工程 → 返回欢迎页」切换工程。文件授权失效时可以继续查看本地保存的工程快照，通过「工程 → 重新授权工程」选择原文件。手动打开工程时，如果还没有该文件夹的授权，工作台会提示选择工程所在文件夹，以便读取引用的视频、图片和字体。同一文件夹的授权可以复用。也可以点「稍后」继续编辑，需要时再通过「工程 → 授权工程文件夹」选择目录。另存为会先选文件夹和文件名，跨目录复制托管资源并重新定位相对引用。

「工程 → 导入字幕」提供 ASS、SRT 和 LRC 导入预览与转换诊断。同一 `.lrc` 入口可读取普通行时间和增强逐词时间。编辑时可从轨道标题菜单管理轨道，从片段菜单复制及按播放头粘贴。动画检查器可编辑有序变换及普通关键帧。关闭轨道会影响本窗口的画面预览与压制默认选轨。

视频压制会冻结提交时的工程与参数。在 iOS 提供后台运行时间时，离开应用后压制可继续。系统结束任务后，可以在任务中心从头重试，必要时重新授权同一份源素材。

在本机通过 Files 打开「被搭讪了」的副本测试实际工作流。自动测试使用随测试目标打包的短 VFR 夹具。

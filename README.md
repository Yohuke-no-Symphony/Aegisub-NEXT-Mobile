# AegiNext Mobile

AegiNext 的 iPadOS／iOS 离线字幕工作台。支持 iOS 和 iPadOS 26.0 及以上版本。iPad 提供可调整的工作区，iPhone 在上方保留预览，下方按功能标签切换。

界面设计基准位于 `web-prototype/index.html`。原生 App 通过 SwiftUI、UIKit 和 AVFoundation 接入设备能力。C# 桌面共享源码由 `Vendor/AegiNext` 子模块锁定。桥接工程、头文件和移动构建兼容补丁位于 `NativeCore/`。

## 开发环境

安装 Xcode 27.2 与 .NET SDK 10.0.404。默认用 Apple Silicon 构建。选用其他 Xcode 安装时设置 `DEVELOPER_DIR`。

```bash
git submodule update --init Vendor/AegiNext
./Distribution/build.sh
./Distribution/build.sh --test unit
./Distribution/build.sh --test ui --destination 'platform=iOS Simulator,name=iPhone 17 Pro,OS=26.0'
```

模拟器构建默认跳过签名。测试运行结果保存在 `build/TestResults/`。按 `xcrun simctl list devices available` 选择已安装的型号与系统。使用共享 Scheme `AegiNextMobile` 在 Xcode 中开发前，先执行 `./Distribution/build-core.sh --configuration Debug`，然后打开 `AegiNextMobile.xcodeproj`。

核心构建把锁定提交导出到构建目录，应用移动端兼容补丁，并分别发布设备和模拟器产物。使用桌面工作目录联调时可显式指定 `--core-source`。正式归档从锁定源码重建。

## 真机与归档

从 `xcrun devicectl list devices` 获取已配对设备的标识，并使用自己的签名团队和 App 标识。

```bash
./Distribution/build.sh --install --device DEVICE_ID --team TEAM_ID --bundle-id BUNDLE_ID
./release.sh --version 0.1.0 --build 1 --team TEAM_ID --bundle-id BUNDLE_ID --ipa debugging
```

本地 Release 归档输出到 `Artifacts/0.1.0/1/`。要导出适用于注册设备的发行测试包，可使用 `--ipa release-testing`。需要 Xcode 联网更新签名配置时，显式添加 `--allow-provisioning-updates`。

## 工作台与本机验收

从「工程」打开 .aeginext 文件，使用 Files 选取或重连媒体。在时间线点击波形定位，选择字幕片段后可编辑起止时间、文字、样式与特效。样式库和特效库支持整卡选择。个人库、窗口布局和恢复快照保存在 App 沙盒中。

顶部「导出」提供 ASS、SRT 及视频烧录。视频烧录支持 SDR H.264／AAC MP4。默认构建使用桌面共享的 Skia／HarfBuzz 渲染器，视频预览与烧录共用该渲染路径。开发时可用 `--system-renderer` 单独构建 Core Text 兼容路径。

在本机通过 Files 打开「被搭讪了」测试实际工作流。自动测试使用随测试目标打包的短 VFR 夹具。

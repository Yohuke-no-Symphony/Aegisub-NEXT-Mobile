# AegiNext Mobile 双端验收

当功能、界面、布局、交互、文案或默认值发生可见变化时，在同一个合并请求中更新 Apple 和 Android。维护者以同一提交构建、验收与签核。Android 的系统文件选择器、权限提示和系统键盘按系统行为验收，其前后的应用入口、状态和结果需与 Apple 对齐。

## 本机自动检查

从仓库根目录运行。准备仓库锁定的 .NET SDK、Android workload、Xcode、iOS 模拟器运行时、JDK 17 与 Android SDK。Android 需要 ARM64 的 API 33 或更新系统镜像和最新 Android 命令行工具。用 `sdkmanager --list_installed` 查询本机可用的系统镜像标识。

```bash
python3 Shared/Tests/run-parity.py --check

python3 Shared/Tests/run-parity.py \
  --output Shared/build/parity/phone-en-light \
  --profile phone --orientation portrait --language en --appearance light \
  --apple-unit-test AegiNextMobileTests/SubtitleImportAndTransformTests \
  --android-image 'system-images;android-37.1;google_apis_playstore_ps16k;arm64-v8a'
```

输出使用新目录。按影响范围重复传入 `--apple-unit-test`，单测结果保存在 `apple-unit.xcresult`。可用 `--ios-destination` 和 `--android-device` 指定机器上可用的模拟器模板。首次全面验收使用 `--matrix` 覆盖手机和平板、横竖屏、浅深色和中英文的 16 个组合。矩阵复用同一份 Android APK 和 iOS 模拟器测试构建，在 `matrix.json` 记录每组状态及报告路径。后续按变更影响选择组合，并在合并请求记录已执行的组合。每次采集会创建独立的 iOS 测试模拟器和 Android AVD，结束后关闭并删除临时设备。SDK 和项目的正常构建缓存可供下次使用。

`evidence.json` 记录移动仓库提交、子模块状态、设备型号、显示配置和结构比较。开发自查可用 `--allow-dirty`，合并签核使用干净提交生成的证据。自动检查覆盖欢迎页、工作台、样式、特效、资源库、脚本编辑与预览、资源包导出、设置、外观和语言以及任务中心。临时 Android 模拟器按其实际密度匹配 iOS 的逻辑视口，关键几何以 1 pt/dp 为容差。表单位置以应用窗口为原点，内部控件以表单内容区为原点，测量范围止于系统导航区域上沿。视口不匹配时，报告将对应几何标为待验收。打开 `review.html` 检查配对截图中的图标、字体、文字、间距、主题和应用内模态界面。

## 手势与数据验收

场景清单记录 iOS 基准提交和每项的入口、状态、操作、预期结果和证据。最终验收前对照当前源码中的 iOS 行为更新清单。《被搭讪了》的工程和关联媒体应保留相对路径并作为成对副本输入，核对同帧中日字幕、编辑、保存重开以及输出。用旧版工程测试兼容与恢复，用变帧率视频、混排字幕和逐词歌词补测重叠轨道、换行、卡拉 OK、逐帧与烧录，再用桌面设置包测试导入与回导。工程和字幕要检查双向往返后的数据，烧录需比对帧内容、轨道与音画同步。复杂手势、横竖屏窗口变化和系统文件操作须有手机和平板设备上的人工验收记录。 [场景清单](scenes.json) · [旧版工程](../Fixtures/LegacyProjectV3.aeginext) · [视频](../Fixtures/SubtitleExport.mp4) · [混排字幕](../Fixtures/ParitySubtitles.srt) · [逐词歌词](../Fixtures/ParityKaraoke.lrc) · [桌面设置包](../Fixtures/DesktopSettingsV4.aegisettings)

资源库测试可附加 `--apple-unit-test AegiNextMobileTests/EffectLibraryTests`。样例包由桌面 `EffectLibraryPackageStore` 生成，包含带线性色精度与时间后处理关联的样式、带类型化选项的特效脚本，以及沿用桌面测试夹具的 Noto Sans Arabic 原始字节与许可证。首次导入后改动样式，再导入同一份包可复现冲突确认场景。 [桌面资源包](../Fixtures/DesktopEffectLibrary.aegilibrary) · [字体许可](../Fixtures/NotoSansArabic-OFL.txt)

随同合并请求附上当前源码 SHA、双端证据目录或其归档、设备与场景及人工验收结果。SHA 变化后重跑受影响场景。任一端缺少证据或还存在应用内差异时，维护者退回对应变更。长线开发与发布分支均通过合并请求合入，维护者在 GitLab 将受保护分支设为禁止直接推送。 [GitLab 受保护分支](https://docs.gitlab.com/user/project/repository/branches/protected/)

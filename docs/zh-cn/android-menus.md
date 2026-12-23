# Android 菜单调用点核对表

以移动仓 `2348ef1a` 为基准。下表行号对应旧版 Android 源码，按调用次数计数。同一行嵌套两次调用记作两处。`Choose` 指 `WorkbenchUi.Choose`，`Show` 指 `EditingActionMenu.Show`。iOS 栏列出操作所在的 SwiftUI 视图或 UIKit 交互。表格用于追踪源码入口，设备上的验收范围以测试记录为准。

| Android 旧文件和行号 | Choose | Show | iOS 对应操作 | Android 当前入口 |
|---|---:|---:|---|---|
| `EffectInstancePanel.cs` 37 | 1 | 0 | `EffectInstanceEditor` 实例菜单 | 片段特效按钮展开查看脚本与移除，移除前确认 |
| `EffectScriptDraftPreview.cs` 88、317、341 | 3 | 0 | `EffectScriptPreview` 预览样式、参数选项、建议值 | 各自的字段旁展开，标出当前值 |
| `KaraokeTimingInspector.cs` 37 | 1 | 0 | `KaraokeTimingAxis` 的片段浮层，`KaraokeClipInspector` 高亮方式 | 在计时片段旁编辑，方式按钮展开列表 |
| `OrderedTransformEditor.cs` 133、155 | 2 | 0 | `OrderedTransformEditor` 变换模式、插值 | 当前字段旁展开 |
| `RichCueDialog.cs` 219、293、353、519、531 | 4 | 1 | `RichSubtitleEditor` 更多格式、字号、高亮样式，`SubtitleFormattingSheet` 和 `SubtitleStyleFields` 的属性及位置 | 更多格式、字号、预设、属性和位置使用菜单层级，字体搜索与数值输入保留编辑器 |
| `SceneAnimationPanel.cs` 339、340 | 2 | 0 | `SceneAnimationPanel` 特效顺序上下文菜单 | 省略号按钮或长按同一行 |
| `SceneEditor.cs` 36、66 两处、74、87、100 | 6 | 0 | `SceneGraphicPanel` 添加和编辑图形，`SceneAnimationPanel` 选择对象、绘制状态 | 添加图形、动画入口、片段、属性状态和图形操作共用菜单层级 |
| `SceneEditor.cs` 148、161、201、204 | 4 | 0 | `ScenePropertyEditor` 关键帧与插值，`OrderedTransformEditor` 顺序变换 | 从属性进入关键帧、插值或有序变换 |
| `SceneEditor.cs` 242、250、257 两处 | 4 | 0 | `SceneAnimationPanel` 文字范围、特效顺序 | 从文字范围选择或删除，特效顺序继续选择移动目标 |
| `SceneEditor.cs` 303、330、342、348 | 4 | 0 | `SceneMaskPanel` 轮廓、节点、定位与锚点 | 从蒙版进入节点或定位，再选择锚点预设 |
| `SceneGraphicsPanel.cs` 149、`SceneMaskPanel.cs` 163 | 2 | 0 | `SceneGraphicPanel` 图形操作、`SceneMaskPanel` 轮廓 | 图形按钮和轮廓字段各自展开 |
| `ScenePropertyEditor.cs` 184、256 | 2 | 0 | `ScenePropertyEditor` 插值和有序变换 | 在对应属性行展开 |
| `WorkbenchEditors.cs` 67、74、328、366、410 | 3 | 2 | `SubtitlesPanel` 轨道、筛选、字幕工具、字幕行与颜色标签 | 工具栏按钮、行长按和颜色标签子菜单，轨道管理复用 `TrackMenu` |
| `WorkbenchEditors.cs` 606、676 | 0 | 2 | `TimelineViewportView` 和 `TrackManagementMenu` 的片段、轨道和空白处操作 | 按长按点或无障碍目标区域展开 |
| `WorkbenchEditors.cs` 891、1134 | 2 | 0 | `StylesPanel` 样式卡片、`EffectsPanel` 特效卡片 | 点按选择，保留 Android 长按样式卡片保存或编辑的快捷入口，特效操作按来源区分 |
| `TaskCenterRow.cs` 63 | 1 | 0 | `TaskCenterView` 使用 `ShareLink` | 在任务行选择分享或保存，随后交给系统分享面板或文件选择器 |
| `WorkbenchScreen.cs` 709、721、819、820 | 4 | 0 | `DockSurface` 面板上下文菜单和 `LayoutPresetsView` 恢复隐藏面板 | 长按面板或点按隐藏面板，再选择停靠组和位置 |
| **合计** | **45** | **5** | | |

新增语音分析的范围、语言、角色筛选、候选确认、声样登记、设备和模型选择复用 `WorkbenchSelectionMenu`。复杂设置和模型管理仍使用 `WorkbenchForm` 内的子页面。压制预设从资源库进入，删除需要确认。

## 复核方法

在移动仓根目录运行以下命令。第一条统计基准调用次数，第二条检查当前源码是否仍使用旧接口。无匹配时 `rg` 返回 1。

```bash
git grep -oE '\.Choose\(|EditingActionMenu\.Show\(' 2348ef1a -- Android | cut -d : -f3 | sort | uniq -c
rg '\.Choose\(|EditingActionMenu\.Show\(' Android -g '*.cs'
dotnet test Android/Tests/WorkbenchMenu
python3 -B Android/Tests/speech_and_menus.py <已签名的独立安装包路径>
python3 Shared/Tests/run-parity.py --check
```

菜单单元测试覆盖布局边界、禁用项、长列表、子菜单返回及重复触发。手机专项使用临时模拟器检查锚点、多级返回、点按外部、设备偏好、压制预设和富文本草稿。对照深浅色、长英文、横竖屏、平板、系统键盘与无障碍朗读时，结合配对测试和人工场景记录结果。

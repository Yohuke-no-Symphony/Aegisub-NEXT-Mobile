using System.Text.Json.Nodes;
using Android.App;
using Android.Text;
using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneAnimationPanel(WorkbenchScreen screen)
{
    private static readonly string[] groups = ["变换", "排版", "填充", "描边", "阴影", "合成", "蒙版", "路径", "其他属性"];
    private static readonly (string Name, string Value)[] states =
    [
        ("普通", "NORMAL"), ("卡拉 OK 高亮", "ACTIVE"), ("卡拉 OK 未高亮", "INACTIVE")
    ];

    private string? range;
    private string state = "NORMAL";
    private string? expandedGroup = "变换";
    private (string Property, string State, string Range, string Node)? selectedProperty;
    private EditingTimestamp? selectedKey;
    private bool detailsExpanded;

    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;

    internal void Reset()
    {
        range = null;
        state = "NORMAL";
        expandedGroup = "变换";
        selectedProperty = null;
        selectedKey = null;
        detailsExpanded = false;
    }

    internal View Build(JsonObject clip, Action<string> openEffect)
    {
        var panel = Ui.Stack();
        panel.Id = Resource.Id.scene_animation_panel;
        var layerId = clip.Text("id");
        var phone = Ui.Activity.Resources!.Configuration!.SmallestScreenWidthDp < 600;
        var observedPosition = Host.PositionSeconds;
        panel.ViewAttachedToWindow += (_, _) => Host.PausedPositionChanged += PlayheadChanged;
        panel.ViewDetachedFromWindow += (_, _) => Host.PausedPositionChanged -= PlayheadChanged;
        Redraw();
        return panel;

        void PlayheadChanged()
        {
            if (selectedKey == null && panel.FindFocus() is not EditText && observedPosition != Host.PositionSeconds)
            {
                Ui.Run(Redraw);
            }
        }

        void Redraw()
        {
            if (screen.SelectedLayer != layerId)
            {
                return;
            }
            observedPosition = Host.PositionSeconds;
            var details = Host.Query(new()
            {
                ["kind"] = "sceneDetails",
                ["layerId"] = layerId,
                ["time"] = EditingTimestamp.FromSeconds(observedPosition).Write(),
                ["rangeId"] = range,
                ["state"] = state
            });
            panel.RemoveAllViews();
            if (clip["subtitleId"] is { } cueId && screen.Cue is { } cue && cue.Text("id") == cueId.ToString())
            {
                var ranges = details.Rows("ranges").ToArray();
                if (!ranges.Any(item => item.Text("id") == range))
                {
                    range = null;
                }
                BuildScope(panel, cue, ranges, Redraw);
            }

            var properties = details.Rows("properties").ToArray();
            var mask = details["mask"];
            var chosen = properties.FirstOrDefault(item => Identity(item) == selectedProperty);
            if (chosen == null)
            {
                chosen = properties.FirstOrDefault(item => Group(item) == expandedGroup) ?? properties.FirstOrDefault();
                selectedProperty = chosen == null ? null : Identity(chosen);
                selectedKey = null;
                detailsExpanded = false;
            }
            if (phone && chosen != null)
            {
                var section = Section();
                var name = PropertyName(chosen, mask);
                var picker = Ui.Stack(true);
                picker.SetGravity(GravityFlags.CenterVertical);
                picker.ContentDescription = $"{Ui.L("动画属性")}, {name}";
                picker.Focusable = true;
                picker.Click += (_, _) => Ui.Run(() => Ui.Menu(picker,
                    groups.SelectMany(group => properties.Where(item => Group(item) == group)
                        .Select(item => new WorkbenchMenuItem(PropertyName(item, mask), () => ChooseProperty(item),
                            Identity(item) == selectedProperty, GroupIcon(group))))));
                picker.AddView(Ui.Icon(GroupIcon(Group(chosen)), Ui.Foreground, 17), Ui.Unit(20), Ui.Unit(23));
                var title = Ui.Label(name, 15, true);
                title.SetSingleLine(true);
                title.Ellipsize = TextUtils.TruncateAt.End;
                title.ImportantForAccessibility = ImportantForAccessibility.No;
                picker.AddView(title, WorkbenchUi.Grow(true));
                picker.AddView(Ui.Icon("picker", Ui.Foreground, 14), Ui.Unit(18), Ui.Unit(22));
                picker.Id = Resource.Id.scene_animation_choose_property;
                section.AddView(picker, -1, Ui.Unit(44));
                section.AddView(Ui.Separator(WorkbenchDesign.Color("formSeparator", Ui.Dark)), -1, Ui.Unit(1));
                section.AddView(CreateEditor(chosen).Build());
                AddSection(panel, section);
            }
            else
            {
                foreach (var group in groups)
                {
                    var members = properties.Where(item => Group(item) == group).ToArray();
                    if (members.Length == 0)
                    {
                        continue;
                    }
                    var section = Section();
                    var expanded = expandedGroup == group;
                    var heading = Ui.Stack(true);
                    heading.SetGravity(GravityFlags.CenterVertical);
                    heading.Focusable = true;
                    heading.Click += (_, _) => Ui.Run(() =>
                    {
                        expandedGroup = expanded ? null : group;
                        if (expanded || members.All(item => Identity(item) != selectedProperty))
                        {
                            selectedProperty = expanded ? null : Identity(members[0]);
                            selectedKey = null;
                            detailsExpanded = false;
                        }
                        Redraw();
                    });
                    heading.AddView(Ui.Icon(GroupIcon(group), Ui.Foreground, 17), Ui.Unit(22), Ui.Unit(23));
                    var title = Ui.Label(Ui.L(group), 14, true);
                    title.ImportantForAccessibility = ImportantForAccessibility.No;
                    heading.AddView(title, WorkbenchUi.Grow(true));
                    heading.AddView(Ui.Icon(expanded ? "chevron" : "chevronForward", Ui.Secondary, 15), Ui.Unit(18), Ui.Unit(22));
                    heading.ContentDescription = Ui.L(group);
                    heading.Selected = expanded;
                    section.AddView(heading, -1, Ui.Unit(43));
                    if (expanded)
                    {
                        foreach (var item in members)
                        {
                            var selected = Identity(item) == selectedProperty;
                            section.AddView(Ui.Separator(), -1, Ui.Unit(1));
                            var name = PropertyName(item, mask);
                            var propertyButton = RowButton(name, () => ChooseProperty(item), selected);
                            propertyButton.Selected = selected;
                            var row = Ui.Stack(true);
                            row.AddView(propertyButton, WorkbenchUi.Grow(true));
                            if (!selected && item["values"] is JsonArray values)
                            {
                                var preview = Ui.Label(string.Join(", ", values.Select(value => value?.ToString())), 12);
                                preview.SetTextColor(Ui.Secondary);
                                preview.SetSingleLine(true);
                                preview.SetMaxWidth(Ui.Unit(110));
                                preview.Ellipsize = TextUtils.TruncateAt.End;
                                row.AddView(preview, -2, -1);
                            }
                            if (!selected && !item.Flag("ordered"))
                            {
                                var addKey = Ui.IconButton("添加关键帧", "diamondAdd", () => CreateEditor(item).AddCurrentKey(), Ui.Foreground);
                                addKey.ContentDescription = $"{Ui.L("添加关键帧")}, {name}";
                                row.AddView(addKey, Ui.Unit(44), -1);
                            }
                            section.AddView(row, -1, Ui.Unit(38));
                            if (selected)
                            {
                                section.AddView(CreateEditor(item).Build());
                            }
                        }
                    }
                    AddSection(panel, section);
                }
            }
            BuildStack(panel, details.Rows("effectRows").ToArray(), mask, layerId, openEffect, Redraw);
        }

        void ChooseProperty(JsonObject item)
        {
            if (selectedProperty != Identity(item))
            {
                selectedProperty = Identity(item);
                selectedKey = null;
                detailsExpanded = false;
            }
            Redraw();
        }

        ScenePropertyEditor CreateEditor(JsonObject item)
        {
            return new ScenePropertyEditor(screen, clip, item, selectedKey, key =>
            {
                if (key != selectedKey || Identity(item) != selectedProperty)
                {
                    detailsExpanded = false;
                }
                selectedProperty = Identity(item);
                selectedKey = key;
                Redraw();
            }, detailsExpanded, expanded => detailsExpanded = expanded);
        }
    }

    private void BuildScope(LinearLayout panel, JsonObject cue, JsonObject[] ranges, Action redraw)
    {
        var rangeName = ranges.FirstOrDefault(item => item.Text("id") == range).Text("text", Ui.L("整行"));
        var rangeRow = LabeledRow("文字范围");
        var options = ranges.Select(item => (item.Text("text"), (Action)(() => SetRange(item.Text("id")))))
            .Prepend(("整行", () => SetRange(null)));
        rangeRow.AddView(Choice("文字范围", rangeName, options), -2, -1);
        if (cue.Text("text").Length > 0)
        {
            var create = Ui.IconButton("使用选中文字", "textSelection", () => ChooseText(cue, redraw), Ui.Accent);
            rangeRow.AddView(create, Ui.Unit(32), -1);
        }
        if (range is { } current)
        {
            rangeRow.AddView(Ui.IconButton("删除范围", "trash", () =>
            {
                Ui.Command("sceneRemoveRange", new() { ["subtitleId"] = cue.Text("id"), ["rangeId"] = current });
                SetRange(null);
            }, Ui.Foreground), Ui.Unit(32), -1);
        }
        panel.AddView(rangeRow, -1, Ui.Unit(37));

        var stateRow = LabeledRow("绘制状态");
        stateRow.AddView(Choice("绘制状态", Ui.L(states.First(item => item.Value == state).Name),
            states.Select(item => (item.Name, (Action)(() =>
            {
                state = item.Value;
                selectedProperty = null;
                selectedKey = null;
                detailsExpanded = false;
                redraw();
            })))), -2, -1);
        panel.AddView(stateRow, -1, Ui.Unit(37));

        void SetRange(string? id)
        {
            range = id;
            selectedProperty = null;
            selectedKey = null;
            detailsExpanded = false;
            redraw();
        }
    }

    private void ChooseText(JsonObject cue, Action redraw)
    {
        var text = new SubtitleSelectionEditText(Ui.Activity) { Text = cue.Text("text"), TextSize = 17 };
        text.SetTextColor(Ui.Foreground);
        text.ContentDescription = Ui.L("正文");
        text.KeyListener = null;
        text.SetTextIsSelectable(true);
        var content = Ui.Stack();
        content.SetPadding(Ui.Unit(16), Ui.Unit(8), Ui.Unit(16), Ui.Unit(8));
        content.AddView(text, -1, -2);
        var dialog = new AlertDialog.Builder(Ui.Activity).SetTitle(Ui.L("使用选中文字"))!
            .SetView(Ui.Scroll(content))!.SetNegativeButton(Ui.L("取消"), (_, _) => { })!
            .SetPositiveButton(Ui.L("应用"), (_, _) => { })!.Show()!;
        var apply = dialog.GetButton((int)Android.Content.DialogButtonType.Positive)!;
        void Update() => apply.Enabled = text.SelectionStart >= 0 && text.SelectionEnd >= 0 && text.SelectionStart != text.SelectionEnd;
        text.SelectionChanged += Update;
        Update();
        apply.Click += (_, _) => Ui.Run(() =>
        {
            var start = Math.Min(text.SelectionStart, text.SelectionEnd);
            var length = Math.Abs(text.SelectionStart - text.SelectionEnd);
            if (start < 0 || length == 0 || screen.Cue.Text("id") != cue.Text("id"))
            {
                return;
            }
            var id = Guid.NewGuid().ToString();
            Ui.Command("sceneSetRange", new() { ["subtitleId"] = cue.Text("id"), ["rangeId"] = id, ["startIndex"] = start, ["length"] = length });
            range = id;
            selectedProperty = null;
            selectedKey = null;
            detailsExpanded = false;
            redraw();
            dialog.Dismiss();
        });
    }

    private void BuildStack(LinearLayout panel, JsonObject[] rows, JsonNode? mask, string layerId, Action<string> openEffect, Action redraw)
    {
        if (rows.Length == 0)
        {
            return;
        }
        var section = Section();
        section.AddView(Ui.Label(Ui.L("片段特效栈"), 15, true));
        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            var entryIndex = index;
            var title = row.Text("name", PropertyName(row, mask));
            var item = RowButton(title, () =>
            {
                if (row["instanceId"] is { } instance)
                {
                    openEffect(instance.ToString());
                    return;
                }
                range = row["rangeId"]?.ToString();
                state = row.Text("state", "NORMAL");
                expandedGroup = Group(row);
                selectedProperty = Identity(row);
                selectedKey = null;
                detailsExpanded = false;
                redraw();
            });
            var actions = new List<WorkbenchMenuItem>();
            if (index > 0)
            {
                actions.Add(new("上移", () => Move(row, rows[entryIndex - 1])));
            }
            if (index + 1 < rows.Length)
            {
                actions.Add(new("下移", () => Move(row, rows.ElementAtOrDefault(entryIndex + 2))));
            }
            var line = Ui.Stack(true);
            line.SetGravity(GravityFlags.CenterVertical);
            line.AddView(Ui.Icon(row["instanceId"] == null ? "diamond" : "effects", Ui.Foreground, 16), Ui.Unit(22), Ui.Unit(24));
            line.AddView(item, WorkbenchUi.Grow(true));
            if (actions.Count > 0)
            {
                line.AddView(Ui.IconButton("特效顺序", "more", anchor => Ui.Menu(anchor, actions), Ui.Foreground), Ui.Unit(44), -1);
                Ui.ContextMenu(item, () => actions);
            }
            section.AddView(Ui.Separator(), -1, Ui.Unit(1));
            section.AddView(line, -1, Ui.Unit(43));
        }
        AddSection(panel, section);

        void Move(JsonObject row, JsonObject? before)
        {
            Ui.Command("sceneMoveEffectRow", new() { ["layerId"] = layerId, ["row"] = row.DeepClone(), ["before"] = before?.DeepClone() });
        }
    }

    private LinearLayout LabeledRow(string label)
    {
        var row = Ui.Stack(true);
        var title = Ui.Label(Ui.L(label), 14);
        title.SetPadding(0, 0, 0, 0);
        row.AddView(title, WorkbenchUi.Grow(true));
        return row;
    }

    private LinearLayout Choice(string label, string value, IEnumerable<(string, Action)> options)
    {
        var button = Ui.Stack(true);
        button.SetGravity(GravityFlags.CenterVertical);
        button.Focusable = true;
        button.ContentDescription = $"{Ui.L(label)}, {value}";
        button.Click += (_, _) => Ui.Menu(button, options.Select(item => new WorkbenchMenuItem(item.Item1, item.Item2, Ui.L(item.Item1) == value)));
        var caption = Ui.Label(value, 14);
        caption.SetTextColor(Ui.Accent);
        caption.SetSingleLine(true);
        caption.SetMaxWidth(Ui.Unit(164));
        caption.Ellipsize = TextUtils.TruncateAt.End;
        caption.ImportantForAccessibility = ImportantForAccessibility.No;
        button.AddView(caption, -2, -1);
        button.AddView(Ui.Icon("picker", Ui.Accent, 13), Ui.Unit(16), Ui.Unit(18));
        return button;
    }

    private TextView RowButton(string label, Action action, bool selected = false)
    {
        var button = Ui.Button(label, action, selected);
        button.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        button.SetSingleLine(true);
        button.Ellipsize = TextUtils.TruncateAt.End;
        return button;
    }

    private LinearLayout Section()
    {
        var section = Ui.Stack();
        section.Background = Ui.Background(Ui.Inset, 8);
        section.SetPadding(Ui.Unit(10), 0, Ui.Unit(10), Ui.Unit(6));
        return section;
    }

    private void AddSection(LinearLayout panel, LinearLayout section)
    {
        panel.AddView(section, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Ui.Unit(8) });
    }

    private static (string Property, string State, string Range, string Node) Identity(JsonObject item) =>
        (item.Text("property"), item.Text("state", "NORMAL"), item.Text("rangeId"), item.Text("nodeId"));

    private static string Group(JsonObject item)
    {
        var property = item.Text("property");
        return property.Split('_', 2)[0] switch
        {
            "POSITION" or "SCALE" or "ROTATION" or "PERSPECTIVE" => "变换",
            "FONT" or "LETTER" => "排版",
            "FILL" => "填充",
            "STROKE" => "描边",
            "SHADOW" => "阴影",
            "OPACITY" or "BLUR" => "合成",
            "MASK" => "蒙版",
            "PATH" => "路径",
            _ => "其他属性"
        };
    }

    private static string GroupIcon(string group) => group switch
    {
        "变换" => "transform",
        "排版" => "typography",
        "填充" or "描边" => "styles",
        "阴影" or "合成" => "layers",
        "蒙版" => "mask",
        "路径" => "path",
        _ => "settings"
    };

    private string PropertyName(JsonObject item, JsonNode? mask)
    {
        var property = item.Text("property");
        var label = Ui.L(property switch
        {
            "POSITION" => "位置",
            "SCALE" => "缩放",
            "ROTATION" => "旋转",
            "ROTATION_3D" => "三轴旋转",
            "ROTATION_X" => "X 轴旋转",
            "ROTATION_Y" => "Y 轴旋转",
            "OPACITY" => "不透明度",
            "FILL" => "填充色",
            "STROKE" => "描边色",
            "STROKE_WIDTH" => "描边宽度",
            "BLUR" => "模糊",
            "PATH_PROGRESS" => "路径进度",
            "MASK_RECTANGLE_TOP_LEFT" => "蒙版左上角",
            "MASK_RECTANGLE_BOTTOM_RIGHT" => "蒙版右下角",
            "MASK_POSITION" => "蒙版位置",
            "MASK_SCALE" => "蒙版缩放",
            "MASK_ROTATION" => "蒙版旋转",
            "MASK_NODE_POSITION" => "蒙版节点位置",
            "MASK_NODE_IN_HANDLE" => "蒙版入向控制柄",
            "MASK_NODE_OUT_HANDLE" => "蒙版出向控制柄",
            "LETTER_SPACING" => "字距",
            "FONT_SIZE" => "字号",
            "FILL_BLUR" => "填充模糊",
            "STROKE_BLUR" => "描边模糊",
            "SHADOW_OFFSET" => "阴影偏移",
            "SHADOW_BLUR" => "阴影模糊",
            "SHADOW_COLOR" => "阴影色",
            "PERSPECTIVE_DISTANCE" => "透视距离",
            _ => property
        });
        if (item["nodeId"] is { } nodeId)
        {
            var nodes = mask.Rows("contours").SelectMany(contour => contour.Rows("nodes")).ToArray();
            var index = Array.FindIndex(nodes, node => node.Text("id") == nodeId.ToString());
            if (index >= 0)
            {
                return $"{label} {index + 1}";
            }
        }
        return label;
    }
}

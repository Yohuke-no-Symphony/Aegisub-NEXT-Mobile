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

    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;

    internal void Reset()
    {
        range = null;
        state = "NORMAL";
        expandedGroup = "变换";
        selectedProperty = null;
        selectedKey = null;
    }

    internal View Build(JsonObject clip, Action<string> openEffect)
    {
        var panel = Ui.Stack();
        panel.Id = Resource.Id.scene_animation_panel;
        var layerId = clip.Text("id");
        var phone = Ui.Activity.Resources!.Configuration!.SmallestScreenWidthDp < 600;
        Redraw();
        return panel;

        void Redraw()
        {
            if (screen.SelectedLayer != layerId)
            {
                return;
            }
            var details = Host.Query(new()
            {
                ["kind"] = "sceneDetails",
                ["layerId"] = layerId,
                ["time"] = EditingTimestamp.FromSeconds(Host.PositionSeconds).Write(),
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
            }
            if (phone && chosen != null)
            {
                var section = Section();
                var picker = RowButton(PropertyName(chosen, mask), () => Ui.Choose("动画属性",
                    groups.SelectMany(group => properties.Where(item => Group(item) == group)
                        .Select(item => ($"{Ui.L(group)} · {PropertyName(item, mask)}", (Action)(() => ChooseProperty(item)))))));
                picker.Id = Resource.Id.scene_animation_choose_property;
                section.AddView(picker, -1, Ui.Unit(44));
                section.AddView(Ui.Separator(), -1, Ui.Unit(1));
                section.AddView(Editor(chosen));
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
                    var heading = RowButton((expanded ? "⌄  " : "›  ") + Ui.L(group), () =>
                    {
                        expandedGroup = expanded ? null : group;
                        if (expanded || members.All(item => Identity(item) != selectedProperty))
                        {
                            selectedProperty = expanded ? null : Identity(members[0]);
                            selectedKey = null;
                        }
                        Redraw();
                    }, true);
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
                            var title = RowButton(name, () => ChooseProperty(item), selected);
                            title.Selected = selected;
                            var row = Ui.Stack(true);
                            row.AddView(title, WorkbenchUi.Grow(true));
                            if (!selected && item["values"] is JsonArray values)
                            {
                                var preview = Ui.Label(string.Join(", ", values.Select(value => value?.ToString())), 12);
                                preview.SetTextColor(Ui.Secondary);
                                preview.SetSingleLine(true);
                                preview.SetMaxWidth(Ui.Unit(110));
                                preview.Ellipsize = TextUtils.TruncateAt.End;
                                row.AddView(preview, -2, -1);
                            }
                            section.AddView(row, -1, Ui.Unit(38));
                            if (selected)
                            {
                                section.AddView(Editor(item));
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
            }
            Redraw();
        }

        View Editor(JsonObject item)
        {
            return new ScenePropertyEditor(screen, clip, item, selectedKey, key =>
            {
                selectedKey = key;
                Redraw();
            }).Build();
        }
    }

    private void BuildScope(LinearLayout panel, JsonObject cue, JsonObject[] ranges, Action redraw)
    {
        var rangeName = ranges.FirstOrDefault(item => item.Text("id") == range).Text("text", Ui.L("整行"));
        var rangeRow = LabeledRow("文字范围");
        var options = ranges.Select(item => (item.Text("text"), (Action)(() => SetRange(item.Text("id")))))
            .Prepend(("整行", () => SetRange(null)));
        rangeRow.AddView(Choice("文字范围", rangeName, options), WorkbenchUi.Grow(true));
        var create = Ui.Button("使用选中文字", () => ChooseText(cue, redraw), symbol: "＋");
        create.Enabled = cue.Text("text").Length > 0;
        rangeRow.AddView(create);
        if (range is { } current)
        {
            rangeRow.AddView(Ui.Button("删除范围", () =>
            {
                Ui.Command("sceneRemoveRange", new() { ["subtitleId"] = cue.Text("id"), ["rangeId"] = current });
                SetRange(null);
            }, symbol: "−"));
        }
        panel.AddView(rangeRow, -1, Ui.Unit(44));

        var stateRow = LabeledRow("绘制状态");
        stateRow.AddView(Choice("绘制状态", Ui.L(states.First(item => item.Value == state).Name),
            states.Select(item => (item.Name, (Action)(() =>
            {
                state = item.Value;
                selectedProperty = null;
                selectedKey = null;
                redraw();
            })))), WorkbenchUi.Grow(true));
        panel.AddView(stateRow, -1, Ui.Unit(44));

        void SetRange(string? id)
        {
            range = id;
            selectedProperty = null;
            selectedKey = null;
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
                redraw();
            });
            var actions = new List<(string, Action)>();
            if (index > 0)
            {
                actions.Add(("上移", () => Move(row, rows[entryIndex - 1])));
            }
            if (index + 1 < rows.Length)
            {
                actions.Add(("下移", () => Move(row, rows.ElementAtOrDefault(entryIndex + 2))));
            }
            var line = Ui.Stack(true);
            line.AddView(item, WorkbenchUi.Grow(true));
            if (actions.Count > 0)
            {
                line.AddView(Ui.IconButton("特效顺序", "more", () => Ui.Choose(title, actions), Ui.Foreground), Ui.Unit(44), -1);
                item.LongClick += (_, _) => Ui.Choose(title, actions);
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
        row.AddView(Ui.Label(Ui.L(label), 13), -2, -1);
        return row;
    }

    private TextView Choice(string label, string value, IEnumerable<(string, Action)> options)
    {
        var button = RowButton(value, () => Ui.Choose(label, options));
        button.ContentDescription = $"{Ui.L(label)}, {value}";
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
        section.SetPadding(Ui.Unit(8), Ui.Unit(3), Ui.Unit(8), Ui.Unit(5));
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

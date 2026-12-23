using System.Text.Json.Nodes;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneMaskPanel
{
    private readonly WorkbenchScreen screen;
    private readonly string layerId;
    private readonly JsonObject? mask;
    private readonly double time;
    private readonly SceneMaskFlow toolbar;
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private bool CanEditTopology => mask.Text("kind") == "VECTOR" && !mask.Flag("topologyLocked");

    internal SceneMaskPanel(WorkbenchScreen screen, string layerId, JsonObject? mask, double time)
    {
        this.screen = screen;
        this.layerId = layerId;
        this.mask = mask;
        this.time = time;
        toolbar = new(Ui, 8, 4);
    }

    internal View Build()
    {
        var panel = Ui.Stack();
        panel.Id = Resource.Id.scene_mask_panel;
        Add(panel, Ui.Label(Ui.L("字幕蒙版"), 16, true));
        UpdateTools();
        Add(panel, toolbar);
        if (mask is null)
        {
            return panel;
        }
        panel.AddView(Ui.Separator(), -1, Ui.Unit(1));
        Add(panel, Placement(mask));
        panel.AddView(Ui.Separator(), -1, Ui.Unit(1));
        if (mask["topLeft"] is { } first && mask["bottomRight"] is { } last)
        {
            Add(panel, Geometry("蒙版左上角", "MASK_RECTANGLE_TOP_LEFT", first));
            Add(panel, Geometry("蒙版右下角", "MASK_RECTANGLE_BOTTOM_RIGHT", last));
        }
        else
        {
            Add(panel, Contours(mask));
        }
        if (mask.Flag("topologyLocked"))
        {
            var warning = Ui.Label(Ui.L("节点动画或特效已锁定轮廓结构"), 12);
            warning.Id = Resource.Id.scene_mask_topology_locked;
            warning.SetTextColor(Ui.Secondary);
            Add(panel, warning);
            var clear = Ui.Button("清除节点关键帧", () => Send("sceneClearMaskKeys"));
            clear.Id = Resource.Id.scene_mask_clear_node_keys;
            Add(panel, clear);
        }
        return panel;
    }

    internal void UpdateTools()
    {
        toolbar.RemoveAllViews();
        var mode = screen.SceneSurface.Mode;
        var drawing = Ui.Stack(true);
        if (mask is null)
        {
            AddTool(drawing, Resource.Id.scene_mask_rectangle, "拖出矩形", "⬚", () => screen.ToggleSceneCanvas("rectangle"), mode == "rectangle");
            AddTool(drawing, Resource.Id.scene_mask_vector, "绘制闭合轮廓", "◇", () => screen.ToggleSceneCanvas("vector"), mode == "vector");
        }
        else
        {
            AddTool(drawing, Resource.Id.scene_mask_edit, "编辑蒙版", "✎", () => screen.ToggleSceneCanvas("mask"), mode == "mask");
        }
        toolbar.AddView(drawing);

        var contours = Ui.Stack(true);
        AddTool(contours, Resource.Id.scene_mask_add_contour, "追加轮廓", "⊞", () => screen.ToggleSceneCanvas("contour"),
            mode == "contour", CanEditTopology);
        AddTool(contours, Resource.Id.scene_mask_add_hole, "挖空轮廓", "◫", () => screen.ToggleSceneCanvas("hole"),
            mode == "hole", CanEditTopology);
        AddTool(contours, Resource.Id.scene_mask_remove_contour, "删除轮廓", "⊟", () => SendTopology("sceneRemoveContour"),
            enabled: CanEditTopology && screen.MaskContour is not null);
        toolbar.AddView(contours);

        var controls = Ui.Stack(true);
        var snap = Host.Settings.Flag("MaskSnapEnabled", true);
        AddTool(controls, Resource.Id.scene_mask_snap, "吸附到字幕边缘和中心", "⇥", () => Host.Perform("setSetting", new()
        {
            ["key"] = "MaskSnapEnabled",
            ["value"] = !snap
        }), snap);
        AddTool(controls, Resource.Id.scene_mask_invert, "反向蒙版", "◐", () => Send("sceneInvertMask"),
            mask.Flag("inverted"), mask is not null);
        AddTool(controls, Resource.Id.scene_mask_clear, "清除蒙版", "×", () =>
        {
            Send("sceneRemoveMask");
            screen.SceneSurface.Activate("");
        }, enabled: mask is not null);
        toolbar.AddView(controls);

        var nodes = Ui.Stack(true);
        var canEditNode = CanEditTopology && screen.MaskNode is not null;
        AddTool(nodes, Resource.Id.scene_mask_split, "在后方分割曲线", "⊕", () => SendTopology("sceneSplitSegment"),
            enabled: canEditNode && mask.Rows("contours").Sum(contour => contour.Rows("nodes").Count()) < 10_000);
        AddTool(nodes, Resource.Id.scene_mask_remove_node, "删除节点", "⊖", () => SendTopology("sceneRemoveNode"),
            enabled: canEditNode);
        toolbar.AddView(nodes);
    }

    private View Placement(JsonObject data)
    {
        var panel = Ui.Stack();
        Add(panel, Ui.Label(Ui.L("锚点预设"), 14));
        var placement = new SceneMaskFlow(Ui, 8, 4);
        var anchors = Ui.Stack();
        anchors.Id = Resource.Id.scene_mask_anchor_presets;
        var anchor = data["anchor"];
        for (var y = 0; y < 3; y++)
        {
            var row = Ui.Stack(true);
            for (var x = 0; x < 3; x++)
            {
                var horizontal = x / 2d;
                var vertical = y / 2d;
                var selected = anchor.Number("x") == horizontal && anchor.Number("y") == vertical;
                var label = $"{Ui.L("锚点")} {SceneNumberField.Format(horizontal)}, {SceneNumberField.Format(vertical)}";
                var button = Ui.Button(label, () => SetPoint("sceneMaskPlacement", "anchorPreset", horizontal, vertical),
                    selected, selected ? "●" : "○");
                button.Selected = selected;
                button.SetMinimumHeight(0);
                button.SetMinimumWidth(0);
                button.SetPadding(0, 0, 0, 0);
                button.TextSize = 13;
                button.Background = Ui.Background(Ui.Inset, 3);
                row.AddView(button, new LinearLayout.LayoutParams(Ui.Unit(34), Ui.Unit(34)) { RightMargin = Ui.Unit(2) });
            }
            anchors.AddView(row, new LinearLayout.LayoutParams(-2, -2) { BottomMargin = Ui.Unit(2) });
        }
        placement.AddView(anchors);
        var diagram = new SceneMaskPositionDiagram(Ui, data) { ImportantForAccessibility = ImportantForAccessibility.No };
        placement.AddView(diagram, new ViewGroup.LayoutParams(Ui.Unit(152), Ui.Unit(108)));
        Add(panel, placement);
        Add(panel, Coordinates("锚点", "anchor", data["anchor"], (x, y) => SetPoint("sceneMaskPlacement", "anchor", x, y)));
        Add(panel, Coordinates("轴心", "pivot", data["pivot"], (x, y) => SetPoint("sceneMaskPlacement", "pivot", x, y)));
        Add(panel, Coordinates("偏移", "offset", data["offset"], (x, y) => SetPoint("sceneMaskPlacement", "offset", x, y)));
        return panel;
    }

    private View Contours(JsonObject data)
    {
        var panel = Ui.Stack();
        var contours = data.Rows("contours").ToArray();
        var contourIndex = Array.FindIndex(contours, contour => contour.Text("id") == screen.MaskContour);
        if (contourIndex < 0)
        {
            return panel;
        }
        string ContourLabel(int index) => $"{Ui.L("轮廓")} {index + 1}";
        var picker = Ui.Button(ContourLabel(contourIndex), anchor => Ui.Menu(anchor, contours.Select((contour, index) =>
            new WorkbenchMenuItem(ContourLabel(index), () =>
            {
                if (contour.Rows("nodes").FirstOrDefault() is { } node)
                {
                    screen.SelectMaskNode(data, node.Text("id"));
                }
            }, index == contourIndex))));
        picker.Id = Resource.Id.scene_mask_contours;
        picker.SetTextColor(Ui.Accent);
        picker.Background = Ui.Background(Ui.Inset, 6, true);
        Add(panel, picker);

        var nodes = contours[contourIndex].Rows("nodes").ToArray();
        if (nodes.Length == 0)
        {
            return panel;
        }
        Add(panel, Ui.Label(Ui.L("节点"), 14));
        var list = new ListView(Ui.Activity)
        {
            Id = Resource.Id.scene_mask_nodes,
            Adapter = new SceneMaskNodeAdapter(Ui, nodes, screen.MaskNode),
            DividerHeight = 0,
            NestedScrollingEnabled = true,
            VerticalScrollBarEnabled = true
        };
        list.ItemClick += (_, args) => screen.SelectMaskNode(data, nodes[args.Position].Text("id"));
        panel.AddView(list, new LinearLayout.LayoutParams(-1, Ui.Unit(Math.Min(168, nodes.Length * 34))) { BottomMargin = Ui.Unit(8) });
        var nodeIndex = Array.FindIndex(nodes, node => node.Text("id") == screen.MaskNode);
        if (nodeIndex >= 0)
        {
            list.SetSelection(Math.Max(0, nodeIndex - 2));
            var node = nodes[nodeIndex];
            var id = node.Text("id");
            Add(panel, Geometry("蒙版节点位置", "MASK_NODE_POSITION", node["position"], id));
            Add(panel, Geometry("蒙版入向控制柄", "MASK_NODE_IN_HANDLE", node["inHandle"], id));
            Add(panel, Geometry("蒙版出向控制柄", "MASK_NODE_OUT_HANDLE", node["outHandle"], id));
        }
        return panel;
    }

    private View Geometry(string label, string property, JsonNode? value, string? nodeId = null)
    {
        return Coordinates(label, property["MASK_".Length..].ToLowerInvariant(), value,
            (x, y) => SetPoint("sceneDragMaskPoint", property, x, y, nodeId));
    }

    private View Coordinates(string label, string key, JsonNode? value, Action<double, double> save)
    {
        var panel = Ui.Stack();
        var title = Ui.Label(Ui.L(label), 12);
        title.SetTextColor(Ui.Secondary);
        panel.AddView(title);
        var row = Ui.Stack(true);
        row.SetGravity(GravityFlags.CenterVertical);
        var originalX = value.Number("x");
        var originalY = value.Number("y");
        var x = Axis("X", originalX);
        var y = Axis("Y", originalY);
        var apply = Ui.Button("应用", Commit, symbol: "✓");
        row.AddView(apply, Ui.Unit(38), Ui.Unit(38));
        panel.AddView(row);
        x.TextChanged += (_, _) => UpdateApply();
        y.TextChanged += (_, _) => UpdateApply();
        x.EditorAction += (_, args) => Submit(args);
        y.EditorAction += (_, args) => Submit(args);
        UpdateApply();
        return panel;

        EditText Axis(string axis, double number)
        {
            var caption = Ui.Label(axis, 11);
            caption.SetTextColor(Ui.Secondary);
            row.AddView(caption);
            var field = Ui.Identify(SceneNumberField.Create(Ui, $"{title.Text} {axis}", number, View.NoId),
                $"scene_mask_{key}_{axis.ToLowerInvariant()}");
            row.AddView(field, new LinearLayout.LayoutParams(0, Ui.Unit(36), 1));
            return field;
        }

        void UpdateApply()
        {
            var dirty = x.Text != SceneNumberField.Format(originalX) || y.Text != SceneNumberField.Format(originalY);
            apply.Visibility = dirty ? ViewStates.Visible : ViewStates.Gone;
            apply.Enabled = SceneNumberField.TryRead(x, originalX, out _) && SceneNumberField.TryRead(y, originalY, out _);
            apply.Alpha = apply.Enabled ? 1 : .45f;
        }

        void Commit()
        {
            if (SceneNumberField.TryRead(x, originalX, out var nextX) && SceneNumberField.TryRead(y, originalY, out var nextY))
            {
                if (nextX != originalX || nextY != originalY)
                {
                    save(nextX, nextY);
                }
                SceneNumberField.Finish(Ui, y.HasFocus ? y : x);
            }
        }

        void Submit(TextView.EditorActionEventArgs args)
        {
            if (args.ActionId == ImeAction.Done)
            {
                args.Handled = true;
                Ui.Run(Commit);
            }
        }
    }

    private void SetPoint(string command, string property, double x, double y, string? nodeId = null)
    {
        var request = new JsonObject
        {
            ["layerId"] = layerId,
            ["time"] = EditingTimestamp.FromSeconds(time).Write(),
            ["point"] = new JsonObject { ["x"] = x, ["y"] = y },
            ["property"] = property
        };
        if (command == "sceneDragMaskPoint")
        {
            request["absolute"] = true;
            request["nodeId"] = nodeId;
        }
        Ui.Command(command, request);
    }

    private void SendTopology(string command)
    {
        Ui.Command(command, new()
        {
            ["layerId"] = layerId,
            ["time"] = EditingTimestamp.FromSeconds(Host.PositionSeconds).Write(),
            ["contourId"] = screen.MaskContour,
            ["nodeId"] = screen.MaskNode
        });
    }

    private void Send(string command) => Ui.Command(command, new() { ["layerId"] = layerId });

    private void AddTool(LinearLayout row, int id, string title, string glyph, Action action, bool active = false, bool enabled = true)
    {
        var button = Ui.Button(title, action, active, glyph);
        button.Id = id;
        button.Background = Ui.Background(active ? WorkbenchUi.WithOpacity(Ui.Accent, .18f) : Ui.Inset, 6);
        button.Selected = active;
        button.Enabled = enabled;
        button.Alpha = enabled ? 1 : .45f;
        row.AddView(button, new LinearLayout.LayoutParams(Ui.Unit(44), Ui.Unit(44)) { RightMargin = Ui.Unit(2) });
    }

    private void Add(LinearLayout panel, View child)
    {
        panel.AddView(child, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Ui.Unit(8) });
    }
}

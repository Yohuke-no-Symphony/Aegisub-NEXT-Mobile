using System.Text.Json.Nodes;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneGraphicsPanel(WorkbenchScreen screen)
{
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;

    internal View Build()
    {
        var panel = Ui.Stack();
        panel.Id = Resource.Id.scene_graphics_panel;
        var tools = Ui.Stack(true);
        var add = Ui.Button("添加图形", anchor => Ui.Menu(anchor, SceneEditor.Shapes(screen)));
        add.Id = Resource.Id.scene_graphics_add;
        add.SetTextColor(Ui.Accent);
        tools.AddView(add, new LinearLayout.LayoutParams(0, -2, 1));
        var canvas = Ui.Button("编辑画布", () => screen.ToggleSceneCanvas(screen.SceneSurface.Mode == "" ? "select" : screen.SceneSurface.Mode));
        canvas.Id = Resource.Id.scene_graphics_canvas;
        canvas.SetTextColor(Ui.Accent);
        tools.AddView(canvas, new LinearLayout.LayoutParams(0, -2, 1));
        panel.AddView(tools, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Ui.Unit(10) });
        var body = Ui.Stack();
        panel.AddView(body, -1, -2);

        var clip = screen.Clip;
        var layerId = clip?["id"]?.ToString();
        var time = Host.PositionSeconds;
        JsonObject? lastMask = null;
        JsonObject? lastShape = null;
        SceneMaskPanel? maskPanel = null;
        panel.ViewAttachedToWindow += (_, _) =>
        {
            Host.PausedPositionChanged += PlayheadChanged;
            screen.MaskSelectionChanged += SelectionChanged;
            screen.SceneSurface.ToolChanged += ToolChanged;
        };
        panel.ViewDetachedFromWindow += (_, _) =>
        {
            Host.PausedPositionChanged -= PlayheadChanged;
            screen.MaskSelectionChanged -= SelectionChanged;
            screen.SceneSurface.ToolChanged -= ToolChanged;
        };
        ToolChanged();
        Refresh();
        return panel;

        void ToolChanged()
        {
            var active = screen.SceneSurface.Mode != "";
            var title = Ui.L(active ? "退出画布编辑" : "编辑画布");
            canvas.Selected = active;
            canvas.Text = title;
            canvas.ContentDescription = title;
            canvas.TooltipText = title;
            maskPanel?.UpdateTools();
        }

        void PlayheadChanged()
        {
            if (panel.FindFocus() is not EditText && layerId != null && time != Host.PositionSeconds)
            {
                Ui.Run(Refresh);
            }
        }

        void Refresh()
        {
            if (layerId is null || layerId != screen.SelectedLayer)
            {
                return;
            }
            time = Host.PositionSeconds;
            var details = Host.Query(new()
            {
                ["kind"] = "sceneDetails",
                ["layerId"] = layerId,
                ["time"] = EditingTimestamp.FromSeconds(time).Write()
            });
            var mask = details["mask"] as JsonObject;
            var shape = details["shape"] as JsonObject;
            if (body.ChildCount > 0 && mask is null && lastMask is null && JsonNode.DeepEquals(lastShape, shape))
            {
                return;
            }
            lastMask = mask;
            lastShape = shape;
            Rebuild();
        }

        void SelectionChanged()
        {
            if (layerId == screen.SelectedLayer)
            {
                Ui.Run(Rebuild);
            }
        }

        void Rebuild()
        {
            body.RemoveAllViews();
            maskPanel = null;
            if (layerId is null)
            {
                return;
            }
            if (lastShape is { } shape)
            {
                body.AddView(ShapeEditor(layerId, clip.Text("name", Ui.L("图形")), shape), -1, -2);
            }
            if (clip?["subtitleId"] is not null)
            {
                screen.SynchronizeMaskSelection(lastMask);
                maskPanel = new(screen, layerId, lastMask, time);
                body.AddView(maskPanel.Build(), -1, -2);
            }
        }
    }

    private View ShapeEditor(string layerId, string name, JsonObject shape)
    {
        var panel = Ui.Stack();
        panel.AddView(Ui.Label(name, 16, true));
        var fields = Ui.Stack(true);
        var width = shape.Number("width");
        var height = shape.Number("height");
        var radius = shape.Number("cornerRadius");
        var widthField = AddField("宽度", width, Resource.Id.scene_graphics_width);
        var heightField = AddField("高度", height, Resource.Id.scene_graphics_height);
        var radiusField = shape.Text("kind") == "ROUNDED_RECTANGLE" ? AddField("圆角", radius, Resource.Id.scene_graphics_radius) : null;
        panel.AddView(fields, -1, -2);
        var controls = Ui.Stack(true);
        var save = Ui.Button("保存几何", Commit);
        save.Id = Resource.Id.scene_graphics_save;
        save.SetTextColor(Ui.Accent);
        controls.AddView(save);
        var actions = Ui.Button("图形操作", anchor =>
        {
            var choices = new List<WorkbenchMenuItem>();
            if (shape.Text("kind") != "PATH")
            {
                choices.Add(new("转换为路径", () => Ui.Command("sceneShapePath", new() { ["layerId"] = layerId })));
            }
            choices.Add(new("删除图形", () => Ui.Confirm("删除图形", () => Ui.Command("sceneRemoveShape",
                new() { ["layerId"] = layerId })), Icon: "trash", Destructive: true));
            Ui.Menu(anchor, choices);
        }, symbol: "⋯");
        actions.Id = Resource.Id.scene_graphics_actions;
        controls.AddView(actions);
        panel.AddView(controls, new LinearLayout.LayoutParams(-1, -2) { TopMargin = Ui.Unit(8) });

        widthField.TextChanged += (_, _) => Validate();
        heightField.TextChanged += (_, _) => Validate();
        widthField.EditorAction += (_, args) => Submit(args);
        heightField.EditorAction += (_, args) => Submit(args);
        if (radiusField != null)
        {
            radiusField.TextChanged += (_, _) => Validate();
            radiusField.EditorAction += (_, args) => Submit(args);
        }
        Validate();
        return panel;

        EditText AddField(string label, double value, int id)
        {
            var column = Ui.Stack();
            var title = Ui.L(label);
            column.AddView(Ui.Label(title, 11));
            var field = SceneNumberField.Create(Ui, title, value, id);
            column.AddView(field, -1, Ui.Unit(36));
            fields.AddView(column, new LinearLayout.LayoutParams(0, -2, 1) { RightMargin = Ui.Unit(6) });
            return field;
        }

        JsonObject? GeometryRequest()
        {
            if (!SceneNumberField.TryRead(widthField, width, out var newWidth) || newWidth <= 0 ||
                !SceneNumberField.TryRead(heightField, height, out var newHeight) || newHeight <= 0)
            {
                return null;
            }
            var request = new JsonObject { ["layerId"] = layerId, ["width"] = newWidth, ["height"] = newHeight };
            if (radiusField != null)
            {
                if (!SceneNumberField.TryRead(radiusField, radius, out var newRadius) || newRadius < 0)
                {
                    return null;
                }
                request["cornerRadius"] = newRadius;
            }
            return request;
        }

        void Validate()
        {
            save.Enabled = GeometryRequest() is not null;
            save.Alpha = save.Enabled ? 1 : .45f;
        }

        void Commit()
        {
            if (GeometryRequest() is { } request)
            {
                Ui.Command("sceneShapeSize", request);
                SceneNumberField.Finish(Ui, panel.FindFocus() ?? widthField);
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
}

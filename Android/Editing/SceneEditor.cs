using System.Globalization;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneEditor(WorkbenchScreen screen, JsonObject? target, string? range = null, string state = "NORMAL")
{
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;

    private void SelectTarget()
    {
        if (target != null && target.Text("id") != screen.SelectedLayer)
        {
            screen.Select(target);
        }
    }

    private void Canvas(string mode = "select")
    {
        SelectTarget();
        screen.ToggleSceneCanvas(mode);
    }

    private JsonObject Target(JsonObject? property = null)
    {
        var args = new JsonObject { ["layerId"] = target.Text("id"), ["state"] = state };
        if (range != null)
        {
            args["rangeId"] = range;
        }
        if (property != null)
        {
            foreach (var key in new[] { "property", "rangeId", "state", "nodeId" })
            {
                if (property[key] != null)
                {
                    args[key] = property[key]!.DeepClone();
                }
            }
        }
        return args;
    }

    internal static IEnumerable<WorkbenchMenuItem> Shapes(WorkbenchScreen screen, string? track = null)
    {
        var choices = new[] { ("矩形", "RECTANGLE"), ("圆角矩形", "ROUNDED_RECTANGLE"), ("椭圆", "ELLIPSE"), ("直线", "LINE"), ("箭头", "ARROW") };
        return choices.Select(row => new WorkbenchMenuItem(row.Item1, () =>
        {
            var id = Guid.NewGuid().ToString();
            var host = screen.Host;
            var start = Math.Max(0, host.PositionSeconds);
            var origin = host.State["media"]?["playbackOrigin"].Seconds() ?? 0;
            var mediaEnd = host.State.Flag("mediaAttached") ? host.State.Number("mediaDuration") - origin : 0;
            var end = mediaEnd > start ? Math.Min(mediaEnd, start + 2) : start + 2;
            screen.Ui.Command("sceneCreateShape", new()
            {
                ["layerId"] = id,
                ["trackId"] = track ?? screen.SelectedTrack,
                ["shape"] = row.Item2,
                ["name"] = screen.Ui.L(row.Item1),
                ["start"] = EditingTimestamp.FromSeconds(start).Write(),
                ["end"] = EditingTimestamp.FromSeconds(end).Write()
            });
            var clip = screen.Host.State.Rows("sceneTracks").SelectMany(t => t.Rows("clips")).FirstOrDefault(c => c.Text("id") == id);
            if (clip != null)
            {
                screen.Select(clip);
                screen.SceneSurface.Activate("select");
            }
        }));
    }

    internal IEnumerable<WorkbenchMenuItem> Actions()
    {
        if (target == null)
        {
            var clips = Host.State.Rows("sceneTracks").SelectMany(t => t.Rows("clips"));
            return [
                new("添加图形", Children: () => Shapes(screen)),
                new("选择片段", Children: () => clips.Select(clip =>
                    new WorkbenchMenuItem(clip.Text("name"), Children: new SceneEditor(screen, clip).Actions)))
            ];
        }
        var args = Target();
        args["kind"] = "sceneDetails";
        args["time"] = WorkbenchData.Time(Host.PositionSeconds);
        var scene = Host.Query(args);
        var choices = new List<WorkbenchMenuItem> { new("画布", () => Canvas()) };
        if (target["subtitleId"] != null)
        {
            choices.Add(new("蒙版", Children: () => Mask(scene["mask"] as JsonObject)));
            choices.Add(new("文字范围", Children: () => Ranges(scene)));
            choices.Add(new("属性状态", Children: () => new[] { ("正文", "NORMAL"), ("演唱前", "INACTIVE"), ("高亮后", "ACTIVE") }
                .Select(option => new WorkbenchMenuItem(option.Item1, Selected: state == option.Item2,
                    Children: new SceneEditor(screen, target, range, option.Item2).Actions))));
        }
        if (scene.Rows("effectRows").Any())
        {
            choices.Add(new("特效顺序", Children: () => OrderRows(scene)));
        }
        if (scene["shape"] is JsonObject shape)
        {
            choices.Add(new("图形", Children: () => [
                new("尺寸", () => Ui.Fields("尺寸", [("宽度",shape.Text("width")),("高度",shape.Text("height")),("圆角",shape.Text("cornerRadius","0"))],v =>
                {
                    var req = Target();
                    req["width"] = Parse(v[0]);
                    req["height"] = Parse(v[1]);
                    req["cornerRadius"] = Parse(v[2]);
                    Ui.Command("sceneShapeSize", req);
                })),
                new("转换为路径", () => Ui.Command("sceneShapePath", Target())),
                new("删除图形", () => Ui.Confirm("删除图形", () => Ui.Command("sceneRemoveShape", Target())), Destructive: true)
            ]));
        }
        choices.AddRange(scene.Rows("properties").Select(p => new WorkbenchMenuItem(p.Text("property") + "   " + Values(p["values"]), Children: () => Property(p))));
        return choices;
    }

    private static double Parse(string value) => double.Parse(value.Trim(), CultureInfo.InvariantCulture);
    private static string Values(JsonNode? values) => values is JsonArray a ? string.Join(", ", a.Select(v => v?.ToString())) : "";
    private static JsonArray Numbers(string values) => new(values.Split([',', '，', ' '], StringSplitOptions.RemoveEmptyEntries).Select(n => (JsonNode?)JsonValue.Create(Parse(n))).ToArray());

    private IEnumerable<WorkbenchMenuItem> Property(JsonObject p)
    {
        void Set(bool atHead)
        {
            Ui.Prompt(p.Text("property"), Values(p["values"]), v =>
            {
                var args = Target(p);
                args["values"] = Numbers(v);
                if (atHead)
                {
                    args["time"] = WorkbenchData.Time(Host.PositionSeconds);
                }
                Ui.Command("sceneProperty", args);
            });
        }
        var choices = new List<WorkbenchMenuItem> { new("基础值", () => Set(false)) };
        if (!p.Flag("ordered"))
        {
            choices.Add(new("在播放头添加关键帧", () => Set(true)));
        }
        if (p.Flag("ordered") || !p.Rows("keys").Any())
        {
            choices.Add(new("新增有序变换", () => Transform(p, null)));
        }
        foreach (var key in p.Rows("keys"))
        {
            var originalTime = EditingTimestamp.From(key["time"]);
            var display = originalTime.Display();
            choices.Add(new(display, Children: () => [
                new("移动", () => Ui.Prompt("时间", display, v =>
                {
                    var destination = originalTime.ParseEdit(v);
                    if (destination.CompareTo(originalTime) == 0)
                    {
                        return;
                    }
                    var req = Target(p);
                    req["time"] = key["time"]!.DeepClone();
                    req["newTime"] = destination.Write();
                    Ui.Command("sceneMoveKey", req);
                })),
                new("插值", Children: () => OrderedTransformEditor.Interpolations.Select(item =>
                    new WorkbenchMenuItem(item.Label, () =>
                    {
                        var req = Target(p);
                        req["time"] = key["time"]!.DeepClone();
                        req["values"] = key["values"]!.DeepClone();
                        req["curves"] = new JsonArray(((JsonArray)req["values"]!).Select(_ => (JsonNode?)new JsonObject
                            { ["interpolation"] = item.Value, ["exponent"] = 1, ["start"] = 0, ["end"] = 1, ["reverse"] = false }).ToArray());
                        Ui.Command("sceneProperty", req);
                    }, key.Rows("curves").FirstOrDefault().Text("interpolation") == item.Value))),
                new("删除", () =>
                {
                    var req = Target(p);
                    req["time"] = key["time"]!.DeepClone();
                    Ui.Command("sceneRemoveKey", req);
                }, Icon: "trash", Destructive: true)
            ]));
        }
        var ops = p.Rows("operations").ToArray();
        foreach (var (op, index) in ops.Select((o, i) => (o, i)))
        {
            var label = Ui.L(OrderedTransformEditor.ModeLabel(op.Text("mode"))) + " · "
                + EditingTimestamp.From(op["start"]).Display() + " – " + EditingTimestamp.From(op["end"]).Display();
            choices.Add(new(label, Children: () =>
            {
                var actions = new List<WorkbenchMenuItem> { new("编辑", () => Transform(p, op)) };
                if (index > 0)
                {
                    actions.Add(new("上移", () => MoveTransform(p, op, index - 1)));
                }
                if (index + 1 < ops.Length)
                {
                    actions.Add(new("下移", () => MoveTransform(p, op, index + 1)));
                }
                actions.Add(new("删除变换", () =>
                {
                    var req = Target(p);
                    req["operationId"] = op.Text("id");
                    Ui.Command("sceneRemoveTransform", req);
                }, Icon: "trash", Destructive: true));
                return actions;
            }));
        }
        return choices;
    }

    private void MoveTransform(JsonObject p, JsonObject op, int index)
    {
        var req = Target(p);
        req["operationId"] = op.Text("id");
        req["index"] = index;
        Ui.Command("sceneMoveTransform", req);
    }

    private void Transform(JsonObject p, JsonObject? op)
    {
        SelectTarget();
        new OrderedTransformEditor(screen, p, Target(p), op).Show();
    }

    private IEnumerable<WorkbenchMenuItem> Ranges(JsonObject scene)
    {
        var cue = Host.State.Rows("tracks").SelectMany(t => t.Rows("cues"))
            .FirstOrDefault(c => c.Text("id") == target.Text("subtitleId"));
        if (cue == null)
        {
            yield break;
        }
        yield return new("全部文字", Selected: range == null, Children: new SceneEditor(screen, target, null, state).Actions);
        yield return new("添加文字范围", () => Ui.Fields("文字范围", [("起点", "0"), ("长度", cue.Text("text").Length.ToString())], v =>
        {
            Ui.Command("sceneSetRange", new()
            {
                ["subtitleId"] = cue.Text("id"), ["rangeId"] = Guid.NewGuid().ToString(),
                ["startIndex"] = int.Parse(v[0]), ["length"] = int.Parse(v[1])
            });
        }));
        foreach (var item in scene.Rows("ranges"))
        {
            var id = item.Text("id");
            yield return new(item.Text("text"), Selected: range == id, Children: () => [
                new("选择", Children: new SceneEditor(screen, target, id, state).Actions),
                new("删除", () => Ui.Command("sceneRemoveRange", new() { ["subtitleId"] = cue.Text("id"), ["rangeId"] = id }),
                    Icon: "trash", Destructive: true)
            ]);
        }
    }

    private IEnumerable<WorkbenchMenuItem> OrderRows(JsonObject scene)
    {
        var rows = scene.Rows("effectRows").ToArray();
        string Label(JsonObject row) => row.Text("name", row.Text("property"));
        foreach (var row in rows)
        {
            yield return new(Label(row), Children: () => rows.Where(other => other != row)
                .Select(other => new WorkbenchMenuItem(Label(other), () => Move(other)))
                .Append(new WorkbenchMenuItem("末尾", () => Move(null))));

            void Move(JsonObject? before)
            {
                var args = Target();
                args["row"] = row.DeepClone();
                args["before"] = before?.DeepClone();
                Ui.Command("sceneMoveEffectRow", args);
            }
        }
    }

    private IEnumerable<WorkbenchMenuItem> Mask(JsonObject? mask)
    {
        var choices = new List<WorkbenchMenuItem>
        {
            new("矩形蒙版", () => Canvas("rectangle")),
            new("贝塞尔蒙版", () => Canvas("vector")),
            new("吸附到字幕边缘和中心", () => Host.Perform("setSetting", new()
            {
                ["key"] = "MaskSnapEnabled",
                ["value"] = !Host.Settings.Flag("MaskSnapEnabled", true)
            }))
        };
        if (mask != null)
        {
            choices.AddRange([
                new("反转蒙版", () => Ui.Command("sceneInvertMask", Target())),
                new("编辑蒙版", () => Canvas("mask")),
                new("蒙版定位", Children: () => MaskPlacement(mask)),
                new("清除蒙版关键帧", () => Ui.Confirm("清除蒙版关键帧", () => Ui.Command("sceneClearMaskKeys", Target()))),
                new("删除蒙版", () => Ui.Confirm("删除蒙版", () => Ui.Command("sceneRemoveMask", Target())))
            ]);
            if (mask.Text("kind") == "VECTOR" && !mask.Flag("topologyLocked"))
            {
                choices.Add(new("追加轮廓", () => Canvas("contour")));
                choices.Add(new("添加孔洞", () => Canvas("hole")));
            }
            foreach (var contour in mask.Rows("contours"))
            {
                foreach (var node in contour.Rows("nodes"))
                {
                    choices.Add(new(Ui.L("节点") + " " + node.Text("id")[..8], Children: () => [
                        new("细分", () =>
                        {
                            var req = Target();
                            req["contourId"] = contour.Text("id");
                            req["nodeId"] = node.Text("id");
                            req["time"] = WorkbenchData.Time(Host.PositionSeconds);
                            Ui.Command("sceneSplitSegment", req);
                        }),
                        new("删除节点", () =>
                        {
                            var req = Target();
                            req["nodeId"] = node.Text("id");
                            req["time"] = WorkbenchData.Time(Host.PositionSeconds);
                            Ui.Command("sceneRemoveNode", req);
                        }),
                        new("删除轮廓", () =>
                        {
                            var req = Target();
                            req["contourId"] = contour.Text("id");
                            req["time"] = WorkbenchData.Time(Host.PositionSeconds);
                            Ui.Command("sceneRemoveContour", req);
                        })
                    ]));
                }
            }
        }
        return choices;
    }

    private IEnumerable<WorkbenchMenuItem> MaskPlacement(JsonObject mask)
    {
        var rows = new (string Label, string Field)[]
        {
            ("锚点", "anchor"), ("轴心", "pivot"), ("偏移", "offset")
        };
        var choices = rows.Select(row => new WorkbenchMenuItem(row.Label, () => Ui.Fields(row.Label,
            [("X", mask[row.Field].Text("x")), ("Y", mask[row.Field].Text("y"))],
            values => SetMaskPlacement(row.Field, Parse(values[0]), Parse(values[1]))))).ToList();
        choices.Insert(0, new("锚点预设", Children: () => new (string Label, double X, double Y)[]
        {
            ("左上", 0, 0), ("顶部居中", .5, 0), ("右上", 1, 0),
            ("居左", 0, .5), ("居中", .5, .5), ("居右", 1, .5),
            ("左下", 0, 1), ("底部居中", .5, 1), ("右下", 1, 1)
        }.Select(anchor => new WorkbenchMenuItem(anchor.Label, () => SetMaskPlacement("anchorPreset", anchor.X, anchor.Y),
            mask["anchor"].Number("x") == anchor.X && mask["anchor"].Number("y") == anchor.Y))));
        return choices;
    }

    private void SetMaskPlacement(string field, double x, double y)
    {
        var request = Target();
        request["property"] = field;
        request["time"] = EditingTimestamp.FromSeconds(Host.PositionSeconds).Write();
        request["point"] = new JsonObject { ["x"] = x, ["y"] = y };
        Ui.Command("sceneMaskPlacement", request);
    }
}

using System.Globalization;
using System.Text.Json.Nodes;
using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneEditor(WorkbenchScreen screen)
{
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private string? range;
    private string state = "NORMAL";
    private JsonObject Target(JsonObject? property = null)
    {
        var args = new JsonObject { ["layerId"] = screen.SelectedLayer, ["state"] = state };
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

    internal static void CreateShape(WorkbenchScreen screen)
    {
        var choices = new[] { ("矩形", "RECTANGLE"), ("圆角矩形", "ROUNDED_RECTANGLE"), ("椭圆", "ELLIPSE"), ("直线", "LINE"), ("箭头", "ARROW") };
        screen.Ui.Choose("添加图形", choices.Select(row => (row.Item1, (Action)(() =>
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
                ["trackId"] = screen.SelectedTrack,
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
        }))));
    }

    internal void Show()
    {
        if (screen.SelectedLayer == null)
        {
            Ui.Choose("动画", [("添加图形", () => CreateShape(screen)), ("选择片段", () => Ui.Choose("片段", Host.State.Rows("sceneTracks").SelectMany(t => t.Rows("clips")).Select(c =>
                (c.Text("name"), (Action)(() =>
                {
                    screen.Select(c, true);
                    Show();
                })))) )]);
            return;
        }
        Ui.Choose("动画", SceneActions());
    }

    private List<(string, Action)> SceneActions()
    {
        var args = Target();
        args["kind"] = "sceneDetails";
        args["time"] = WorkbenchData.Time(Host.PositionSeconds);
        var scene = Host.Query(args);
        var choices = new List<(string, Action)>
        {
            ("画布", () => screen.ToggleSceneCanvas()),
            ("文字范围", () => Ranges(scene)),
            ("属性状态", () => Ui.Choose("属性状态", new[] { "NORMAL","INACTIVE","ACTIVE" }.Select(s => (s,(Action)(() =>
            {
                state = s;
                Show();
            }))))),
            ("特效顺序", () => OrderRows(scene))
        };
        if (screen.Clip?["subtitleId"] != null)
        {
            choices.Insert(1, ("蒙版", () => Mask(scene["mask"] as JsonObject)));
        }
        if (scene["shape"] is JsonObject shape)
        {
            choices.Add(("图形", () => Ui.Choose("图形", [
                ("尺寸", () => Ui.Fields("尺寸", [("宽度",shape.Text("width")),("高度",shape.Text("height")),("圆角",shape.Text("cornerRadius","0"))],v =>
                {
                    var req = Target();
                    req["width"] = Parse(v[0]);
                    req["height"] = Parse(v[1]);
                    req["cornerRadius"] = Parse(v[2]);
                    Ui.Command("sceneShapeSize", req);
                })),
                ("转换为路径", () => Ui.Command("sceneShapePath",Target())), ("删除图形", () => Ui.Confirm("删除图形", () => Ui.Command("sceneRemoveShape",Target())))
            ])));
        }
        choices.AddRange(scene.Rows("properties").Select(p => (p.Text("property") + "   " + Values(p["values"]), (Action)(() => Property(p)))));
        return choices;
    }

    private static double Parse(string value) => double.Parse(value.Trim(), CultureInfo.InvariantCulture);
    private static string Values(JsonNode? values) => values is JsonArray a ? string.Join(", ", a.Select(v => v?.ToString())) : "";
    private static JsonArray Numbers(string values) => new(values.Split([',', '，', ' '], StringSplitOptions.RemoveEmptyEntries).Select(n => (JsonNode?)JsonValue.Create(Parse(n))).ToArray());

    private void Property(JsonObject p)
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
        var choices = new List<(string, Action)> { ("基础值", () => Set(false)) };
        if (!p.Flag("ordered"))
        {
            choices.Add(("在播放头添加关键帧", () => Set(true)));
        }
        if (p.Flag("ordered") || !p.Rows("keys").Any())
        {
            choices.Add(("新增有序变换", () => Transform(p, null)));
        }
        foreach (var key in p.Rows("keys"))
        {
            var originalTime = EditingTimestamp.From(key["time"]);
            var display = originalTime.Display();
            choices.Add((display, () => Ui.Choose("关键帧", [
                ("移动", () => Ui.Prompt("时间", display, v =>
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
                ("插值", () => Ui.Choose("插值", new[] { "HOLD","LINEAR","EASE_IN","EASE_OUT","EASE_IN_OUT","POWER" }.Select(mode =>
                    (mode,(Action)(() =>
                    {
                        var req = Target(p);
                        req["time"] = key["time"]!.DeepClone();
                        req["values"] = key["values"]!.DeepClone();
                        req["curves"] = new JsonArray(((JsonArray)req["values"]!).Select(_ => (JsonNode?)new JsonObject
                            { ["interpolation"] = mode, ["exponent"] = 1, ["start"] = 0, ["end"] = 1, ["reverse"] = false }).ToArray());
                        Ui.Command("sceneProperty", req);
                    }))))),
                ("删除", () =>
                {
                    var req = Target(p);
                    req["time"] = key["time"]!.DeepClone();
                    Ui.Command("sceneRemoveKey", req);
                })
            ])));
        }
        var ops = p.Rows("operations").ToArray();
        foreach (var (op, index) in ops.Select((o, i) => (o, i)))
        {
            var label = Ui.L(OrderedTransformEditor.ModeLabel(op.Text("mode"))) + " · "
                + EditingTimestamp.From(op["start"]).Display() + " – " + EditingTimestamp.From(op["end"]).Display();
            choices.Add((label, () =>
            {
                var actions = new List<(string, Action)> { ("编辑", () => Transform(p, op)) };
                if (index > 0)
                {
                    actions.Add(("上移", () => MoveTransform(p, op, index - 1)));
                }
                if (index + 1 < ops.Length)
                {
                    actions.Add(("下移", () => MoveTransform(p, op, index + 1)));
                }
                actions.Add(("删除变换", () =>
                {
                    var req = Target(p);
                    req["operationId"] = op.Text("id");
                    Ui.Command("sceneRemoveTransform", req);
                }));
                Ui.Choose("有序变换", actions);
            }));
        }
        Ui.Choose(p.Text("property"), choices);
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
        new OrderedTransformEditor(screen, p, Target(p), op).Show();
    }

    private void Ranges(JsonObject scene)
    {
        if (screen.Cue is not { } cue)
        {
            return;
        }
        var choices = new List<(string, Action)>
        {
            ("全部文字", () =>
            {
                range = null;
                Show();
            }),
            ("添加文字范围", () => Ui.Fields("文字范围", [("起点","0"),("长度",cue.Text("text").Length.ToString())], v =>
            {
                var id = Guid.NewGuid().ToString();
                Ui.Command("sceneSetRange",new() { ["subtitleId"] = cue.Text("id"), ["rangeId"] = id, ["startIndex"] = int.Parse(v[0]), ["length"] = int.Parse(v[1]) });
                range = id;
                Show();
            }))
        };
        choices.AddRange(scene.Rows("ranges").Select(r => (r.Text("text"), (Action)(() =>
            Ui.Choose(r.Text("text"), [
                ("选择", () =>
                {
                    range = r.Text("id");
                    Show();
                }),
                ("删除", () => Ui.Command("sceneRemoveRange",new() { ["subtitleId"] = cue.Text("id"), ["rangeId"] = r.Text("id") }))
            ])))));
        Ui.Choose("文字范围", choices);
    }

    private void OrderRows(JsonObject scene)
    {
        var rows = scene.Rows("effectRows").ToArray();
        string Label(JsonObject row) => row.Text("name", row.Text("property"));
        Ui.Choose("特效顺序", rows.Select(row => (Label(row), (Action)(() => Ui.Choose("移动到", rows.Where(r => r != row)
            .Select(r => (Label(r), (Action)(() =>
            {
                var args = Target();
                args["row"] = row.DeepClone();
                args["before"] = r.DeepClone();
                Ui.Command("sceneMoveEffectRow", args);
            }))).Append(("末尾", () =>
            {
                var args = Target();
                args["row"] = row.DeepClone();
                Ui.Command("sceneMoveEffectRow", args);
            }
        )))))));
    }

    private void Mask(JsonObject? mask)
    {
        var choices = new List<(string, Action)>
        {
            ("矩形蒙版", () => screen.ToggleSceneCanvas("rectangle")),
            ("贝塞尔蒙版", () => screen.ToggleSceneCanvas("vector")),
            ("吸附到字幕边缘和中心", () => Host.Perform("setSetting", new()
            {
                ["key"] = "MaskSnapEnabled",
                ["value"] = !Host.Settings.Flag("MaskSnapEnabled", true)
            }))
        };
        if (mask != null)
        {
            choices.AddRange([
                ("反转蒙版", () => Ui.Command("sceneInvertMask", Target())),
                ("编辑蒙版", () => screen.ToggleSceneCanvas("mask")),
                ("蒙版定位", () => MaskPlacement(mask)),
                ("清除蒙版关键帧", () => Ui.Confirm("清除蒙版关键帧", () => Ui.Command("sceneClearMaskKeys", Target()))),
                ("删除蒙版", () => Ui.Confirm("删除蒙版", () => Ui.Command("sceneRemoveMask", Target())))
            ]);
            if (mask.Text("kind") == "VECTOR" && !mask.Flag("topologyLocked"))
            {
                choices.Add(("追加轮廓", () => screen.ToggleSceneCanvas("contour")));
                choices.Add(("添加孔洞", () => screen.ToggleSceneCanvas("hole")));
            }
            foreach (var contour in mask.Rows("contours"))
            {
                foreach (var node in contour.Rows("nodes"))
                {
                    choices.Add((Ui.L("节点") + " " + node.Text("id")[..8], () => Ui.Choose("节点", [
                        ("细分", () =>
                        {
                            var req = Target();
                            req["contourId"] = contour.Text("id");
                            req["nodeId"] = node.Text("id");
                            req["time"] = WorkbenchData.Time(Host.PositionSeconds);
                            Ui.Command("sceneSplitSegment", req);
                        }),
                        ("删除节点", () =>
                        {
                            var req = Target();
                            req["nodeId"] = node.Text("id");
                            req["time"] = WorkbenchData.Time(Host.PositionSeconds);
                            Ui.Command("sceneRemoveNode", req);
                        }),
                        ("删除轮廓", () =>
                        {
                            var req = Target();
                            req["contourId"] = contour.Text("id");
                            req["time"] = WorkbenchData.Time(Host.PositionSeconds);
                            Ui.Command("sceneRemoveContour", req);
                        })
                    ])));
                }
            }
        }
        Ui.Choose("蒙版", choices);
    }

    private void MaskPlacement(JsonObject mask)
    {
        var rows = new (string Label, string Field)[]
        {
            ("锚点", "anchor"), ("轴心", "pivot"), ("偏移", "offset")
        };
        var choices = rows.Select(row => (row.Label, (Action)(() => Ui.Fields(row.Label,
            [("X", mask[row.Field].Text("x")), ("Y", mask[row.Field].Text("y"))],
            values => SetMaskPlacement(row.Field, Parse(values[0]), Parse(values[1])))))).ToList();
        choices.Insert(0, ("锚点预设", () => Ui.Choose("锚点预设", new (string Label, double X, double Y)[]
        {
            ("左上", 0, 0), ("顶部居中", .5, 0), ("右上", 1, 0),
            ("居左", 0, .5), ("居中", .5, .5), ("居右", 1, .5),
            ("左下", 0, 1), ("底部居中", .5, 1), ("右下", 1, 1)
        }.Select(anchor => (anchor.Label, (Action)(() => SetMaskPlacement("anchorPreset", anchor.X, anchor.Y)))))));
        Ui.Choose("蒙版定位", choices);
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

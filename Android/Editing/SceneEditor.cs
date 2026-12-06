using System.Globalization;
using System.Text.Json.Nodes;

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
            screen.Ui.Command("sceneCreateShape", new()
            {
                ["layerId"] = id,
                ["trackId"] = screen.SelectedTrack,
                ["shape"] = row.Item2,
                ["name"] = screen.Ui.L(row.Item1),
                ["start"] = WorkbenchData.Time(screen.Host.PositionSeconds),
                ["end"] = WorkbenchData.Time(screen.Host.PositionSeconds + 2)
            });
            var clip = screen.Host.State.Rows("sceneTracks").SelectMany(t => t.Rows("clips")).FirstOrDefault(c => c.Text("id") == id);
            if (clip != null)
            {
                screen.Select(clip);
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
        var args = Target();
        args["kind"] = "sceneDetails";
        args["time"] = WorkbenchData.Time(Host.PositionSeconds);
        var scene = Host.Query(args);
        var choices = new List<(string, Action)>
        {
            ("画布", () => screen.ToggleSceneCanvas()), ("蒙版", () => Mask(scene["mask"] as JsonObject)),
            ("文字范围", () => Ranges(scene)),
            ("属性状态", () => Ui.Choose("属性状态", new[] { "NORMAL","INACTIVE","ACTIVE" }.Select(s => (s,(Action)(() =>
            {
                state = s;
                Show();
            }))))),
            ("特效顺序", () => OrderRows(scene))
        };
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
        Ui.Choose("动画", choices);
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
        var choices = new List<(string, Action)> { ("基础值", () => Set(false)), ("在播放头添加关键帧", () => Set(true)), ("添加有序变换", () => Transform(p, null)) };
        foreach (var key in p.Rows("keys"))
        {
            choices.Add((WorkbenchData.Clock(key["time"].Seconds()), () => Ui.Choose("关键帧", [
                ("移动", () => Ui.Prompt("时间", WorkbenchData.Clock(key["time"].Seconds()), v =>
                {
                    var req = Target(p);
req["time"] = key["time"]!.DeepClone();
req["newTime"] = WorkbenchData.Time(WorkbenchData.ParseTime(v));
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
            choices.Add((WorkbenchData.Clock(op["start"].Seconds()) + " → " + WorkbenchData.Clock(op["end"].Seconds()), () =>
                Ui.Choose("有序变换", [
                    ("编辑", () => Transform(p,op)),
                    ("上移", () => MoveTransform(p,op,Math.Max(0,index-1))),
                    ("下移", () => MoveTransform(p,op,Math.Min(ops.Length-1,index+1))),
                    ("删除", () =>
                    {
                        var req = Target(p);
                        req["operationId"] = op.Text("id");
                        Ui.Command("sceneRemoveTransform", req);
                    })
                ])));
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
        var start = op?["start"].Seconds() ?? screen.Clip?["start"].Seconds() ?? Host.PositionSeconds;
        var end = op?["end"].Seconds() ?? screen.Clip?["end"].Seconds() ?? start + 1;
        Ui.Fields("有序变换", [("开始",WorkbenchData.Clock(start)),("结束",WorkbenchData.Clock(end)),("目标值",Values(op?["values"] ?? p["values"])),
            ("加速",op.Text("acceleration","1"))], v =>
        {
            var req = Target(p);
            req["operationId"] = op?.Text("id") ?? Guid.NewGuid().ToString();
            req["start"] = WorkbenchData.Time(WorkbenchData.ParseTime(v[0]));
            req["end"] = WorkbenchData.Time(WorkbenchData.ParseTime(v[1]));
            req["values"] = Numbers(v[2]);
            req["acceleration"] = Parse(v[3]);
            Ui.Command(op == null ? "sceneAddTransform" : "sceneUpdateTransform", req);
        });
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
            ("矩形蒙版", () => screen.ToggleSceneCanvas("rectangle")), ("贝塞尔蒙版", () => screen.ToggleSceneCanvas("vector"))
        };
        if (mask != null)
        {
            choices.AddRange([
                ("反转蒙版", () => Ui.Command("sceneInvertMask",Target())), ("追加轮廓", () => screen.ToggleSceneCanvas("contour")),
                ("添加孔洞", () => screen.ToggleSceneCanvas("hole")), ("清除蒙版关键帧", () => Ui.Command("sceneClearMaskKeys",Target())),
                ("编辑蒙版", () => screen.ToggleSceneCanvas("mask")), ("删除蒙版", () => Ui.Command("sceneRemoveMask",Target()))
            ]);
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
}

using Android.Graphics;
using Android.Views;
using System.Numerics;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneCanvas : View
{
    private readonly WorkbenchScreen screen;
    private readonly Paint pen = new(PaintFlags.AntiAlias);
    private readonly List<Vector2> vertices = [];
    private JsonObject geometry = new();
    private Vector2 start;
    private Vector2 end;
    private bool pressed;
    private double lastQuery = double.NaN;
    private string? lastLayer;
    internal string Mode { get; private set; } = "";
    internal SceneCanvas(WorkbenchScreen screen) : base(screen.Ui.Activity)
    {
        this.screen = screen;
    }
    internal void Activate(string mode)
    {
        Mode = mode;
        vertices.Clear();
        lastQuery = double.NaN;
        Invalidate();
    }
    private float Factor => Math.Max(0.00001f, Math.Min(Width / (float)screen.Host.State.Number("width", 1920), Height / (float)screen.Host.State.Number("height", 1080)));
    private Vector2 Offset => new((Width - Factor * (float)screen.Host.State.Number("width", 1920)) / 2, (Height - Factor * (float)screen.Host.State.Number("height", 1080)) / 2);
    private static JsonObject Point(Vector2 v) => new() { ["x"] = v.X, ["y"] = v.Y };
    private static Vector2 Point(JsonNode? v) => new((float)v.Number("x"), (float)v.Number("y"));
    private JsonObject Request() => new() { ["time"] = WorkbenchData.Time(screen.Host.PositionSeconds), ["layerId"] = screen.SelectedLayer };
    private JsonObject Query(Vector2? hit = null)
    {
        var req = Request();
        req["kind"] = "sceneGeometry";
        if (hit != null)
        {
            req["point"] = Point(hit.Value);
        }
        if (screen.Host.State["visibleTrackIds"] is JsonArray ids)
        {
            req["ids"] = ids.DeepClone();
        }
        return screen.Host.Query(req);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (Mode == "")
        {
            return;
        }
        var position = screen.Host.PositionSeconds;
        if (position != lastQuery || screen.SelectedLayer != lastLayer)
        {
            lastQuery = position;
            lastLayer = screen.SelectedLayer;
            try
            {
                geometry = Query();
            }
            catch (Exception error)
            {
                screen.Ui.Error(error.Message);
                Activate("");
                return;
            }
        }
        pen.Color = screen.Ui.Accent;
        pen.StrokeWidth = screen.Ui.Unit(2);
        var outline = geometry.Rows("outline").Select(row => Point(row)).ToArray();
        Draw(canvas, outline, true);
        pen.Color = Color.Orange;
        if (geometry["mask"] is JsonObject mask)
        {
            var matrix = mask["matrix"] as JsonArray;
            Vector2 Project(Vector2 p)
            {
                if (matrix?.Count != 9)
                {
                    return p;
                }
                float Cell(int i) => (float)(double)matrix[i]!;
                var z = Cell(6) * p.X + Cell(7) * p.Y + Cell(8);
                return new((Cell(0) * p.X + Cell(1) * p.Y + Cell(2)) / z, (Cell(3) * p.X + Cell(4) * p.Y + Cell(5)) / z);
            }
            if (mask["topLeft"] != null)
            {
                var first = Point(mask["topLeft"]);
                var second = Point(mask["bottomRight"]);
                Draw(canvas, new[] { first, new Vector2(second.X, first.Y), second, new Vector2(first.X, second.Y) }.Select(Project).ToArray(), true);
            }
            foreach (var contour in mask.Rows("contours"))
            {
                Draw(canvas, contour.Rows("nodes").Select(n => Project(Point(n["position"]))).ToArray(), true);
            }
        }
        Draw(canvas, vertices, false);
        if (pressed && Mode == "rectangle")
        {
            Draw(canvas, [start, new(end.X, start.Y), end, new(start.X, end.Y)], true);
        }
    }

    private void Draw(Canvas canvas, IReadOnlyList<Vector2> points, bool close)
    {
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i] * Factor + Offset;
            canvas.DrawCircle(a.X, a.Y, screen.Ui.Unit(3), pen);
            if (i == points.Count - 1 && !close)
            {
                break;
            }
            var b = points[(i + 1) % points.Count] * Factor + Offset;
            canvas.DrawLine(a.X, a.Y, b.X, b.Y, pen);
        }
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (Mode == "" || e == null)
        {
            return false;
        }
        var point = (new Vector2(e.GetX(), e.GetY()) - Offset) / Factor;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                start = end = point;
                pressed = true;
                break;
            case MotionEventActions.Move:
                end = point;
                break;
            case MotionEventActions.Up:
                end = point;
                pressed = false;
                screen.Ui.Run(Commit);
                break;
            case MotionEventActions.Cancel:
                pressed = false;
                break;
        }
        Invalidate();
        return true;
    }

    private void Commit()
    {
        var req = Request();
        var distance = Vector2.Distance(start, end) * Factor;
        if (Mode == "rectangle" && distance > screen.Ui.Unit(4))
        {
            req["shape"] = "RECTANGLE";
            req["points"] = new JsonArray(Point(start), Point(end));
            screen.Ui.Command("sceneCreateMask", req);
            Activate("mask");
        }
        else if (Mode is "vector" or "contour" or "hole")
        {
            if (vertices.Count >= 3 && Vector2.Distance(vertices[0], end) * Factor < screen.Ui.Unit(16))
            {
                req["shape"] = "VECTOR";
                req["points"] = new JsonArray(vertices.Select(v => (JsonNode?)Point(v)).ToArray());
                req["append"] = Mode != "vector";
                req["hole"] = Mode == "hole";
                screen.Ui.Command("sceneCreateMask", req);
                Activate("mask");
            }
            else
            {
                vertices.Add(end);
            }
        }
        else if (distance < screen.Ui.Unit(5))
        {
            var hit = Query(end).Text("hitLayerId");
            var clip = screen.Host.State.Rows("sceneTracks").SelectMany(t => t.Rows("clips")).FirstOrDefault(c => c.Text("id") == hit);
            if (clip != null)
            {
                screen.Select(clip);
            }
        }
        else if (Mode == "mask")
        {
            req["property"] = "MASK_POSITION";
            req["point"] = Point(end - start);
            screen.Ui.Command("sceneDragMaskPoint", req);
        }
        else if (Mode == "select" && screen.SelectedLayer != null)
        {
            var details = Request();
            details["kind"] = "sceneDetails";
            var position = screen.Host.Query(details).Rows("properties").FirstOrDefault(p => p.Text("property") == "POSITION");
            if (position?["values"] is JsonArray values && values.Count >= 2)
            {
                var delta = end - start;
                if (geometry["parentMatrix"] is JsonArray m && m.Count == 9)
                {
                    float V(int i) => (float)(double)m[i]!;
                    if (!Matrix3x2.Invert(new(V(0), V(3), V(1), V(4), V(2), V(5)), out var inverse))
                    {
                        return;
                    }
                    delta = Vector2.TransformNormal(delta, inverse);
                }
                var changed = values.DeepClone().AsArray();
                changed[0] = (double)values[0]! + delta.X;
                changed[1] = (double)values[1]! + delta.Y;
                req["property"] = "POSITION";
                req["state"] = position.Text("state", "NORMAL");
                req["values"] = changed;
                if (!position.Rows("keys").Any())
                {
                    req.Remove("time");
                }
                screen.Ui.Command("sceneProperty", req);
            }
        }
        lastQuery = double.NaN;
    }
}

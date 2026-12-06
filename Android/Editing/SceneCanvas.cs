using Android.Graphics;
using Android.Views;
using Android.Widget;
using System.Numerics;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneCanvas : FrameLayout
{
    private static readonly double[] identity = [1, 0, 0, 0, 1, 0, 0, 0, 1];
    private readonly WorkbenchScreen screen;
    private readonly Paint pen = new(PaintFlags.AntiAlias);
    private readonly List<Vector2> vertices = [];
    private readonly LinearLayout controls;
    private TextView? closeContour;
    private TextView? undoVertex;
    private JsonObject geometry = new();
    private JsonObject? lastState;
    private Vector2 start;
    private Vector2 end;
    private Vector2 rawStart;
    private bool pressed;
    private SceneCanvasDrag? drag;
    private (Vector2 Start, Vector2 End)[] guides = [];
    private double lastQuery = double.NaN;
    private string? lastLayer;
    private string? activeLayer;

    internal string Mode { get; private set; } = "";
    internal event Action? ToolChanged;
    private bool ContourTool => Mode is "vector" or "contour" or "hole";
    private bool EditTool => Mode is "select" or "mask";
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private Vector2 ProjectSize => new((float)Host.State.Number("width", 1920), (float)Host.State.Number("height", 1080));
    private float Factor => Math.Max(.00001f, Math.Min(Width / ProjectSize.X, Height / ProjectSize.Y));
    private Vector2 Origin => (new Vector2(Width, Height) - Factor * ProjectSize) / 2;

    internal SceneCanvas(WorkbenchScreen screen) : base(screen.Ui.Activity)
    {
        this.screen = screen;
        Id = Resource.Id.scene_canvas_edit_surface;
        SetWillNotDraw(false);
        controls = Ui.Stack(true);
        controls.SetPadding(Ui.Unit(4), 0, Ui.Unit(4), 0);
        controls.Visibility = ViewStates.Gone;
        var layout = new LayoutParams(-2, -2, GravityFlags.Top | GravityFlags.CenterHorizontal) { TopMargin = Ui.Unit(6) };
        AddView(controls, layout);
    }

    internal void Activate(string mode)
    {
        if (mode != "" && mode != "select")
        {
            if (screen.Clip is not { } clip || clip["subtitleId"] == null)
            {
                return;
            }
            if (Host.State["visibleTrackIds"] is JsonArray visible
                && !visible.Any(value => value?.ToString() == clip.Text("trackId")))
            {
                Ui.Error(Ui.L("请先显示所选字幕轨道。"));
                return;
            }
            var from = clip["start"].Seconds();
            var to = clip["end"].Seconds();
            if (Host.PositionSeconds < from || Host.PositionSeconds >= to)
            {
                var origin = Host.State["media"]?["playbackOrigin"].Seconds() ?? 0;
                var attached = Host.State.Flag("mediaAttached");
                var lower = Math.Max(from, attached ? -origin : 0);
                var upper = Math.Min(to, attached ? Host.State.Number("mediaDuration") - origin : Host.DurationSeconds);
                if (lower >= upper)
                {
                    Ui.Error(Ui.L("所选字幕位于媒体可预览范围外。"));
                    return;
                }
                var time = Math.Ceiling(lower * 1000) / 1000;
                Host.Seek(time < upper ? time : (lower + upper) / 2);
            }
        }
        if (mode != "" && Host.IsPlaying)
        {
            Host.TogglePlayback();
        }
        Mode = mode;
        activeLayer = screen.SelectedLayer;
        vertices.Clear();
        ResetGesture();
        lastQuery = double.NaN;
        BuildControls();
        Invalidate();
        ToolChanged?.Invoke();
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        Host.PausedPositionChanged += PlayheadChanged;
        Host.Changed += Invalidate;
    }

    protected override void OnDetachedFromWindow()
    {
        Host.Changed -= Invalidate;
        Host.PausedPositionChanged -= PlayheadChanged;
        base.OnDetachedFromWindow();
    }

    private void PlayheadChanged()
    {
        if (Mode is not ("" or "select") && screen.Clip is { } clip &&
            (Host.PositionSeconds < clip["start"].Seconds() || Host.PositionSeconds >= clip["end"].Seconds()))
        {
            Activate("");
        }
        Invalidate();
    }

    private void BuildControls()
    {
        controls.RemoveAllViews();
        controls.Visibility = Mode.Length == 0 ? ViewStates.Gone : ViewStates.Visible;
        controls.Background = Ui.Background(Ui.Panel, 8);
        closeContour = undoVertex = null;
        if (Mode == "rectangle")
        {
            controls.AddView(Ui.Label(Ui.L("拖动绘制矩形蒙版"), 12));
        }
        else if (ContourTool)
        {
            controls.AddView(Ui.Label(Ui.L("点按添加节点"), 12));
            closeContour = Ui.Button("闭合", CommitContour, symbol: "✓");
            closeContour.Id = Resource.Id.scene_canvas_close_contour;
            undoVertex = Ui.Button("撤回", () =>
            {
                if (vertices.Count > 0)
                {
                    vertices.RemoveAt(vertices.Count - 1);
                }
                RefreshVertexButtons();
                Invalidate();
            }, symbol: "↶");
            undoVertex.Id = Resource.Id.scene_canvas_undo_vertex;
            controls.AddView(closeContour);
            controls.AddView(undoVertex);
            RefreshVertexButtons();
        }
        if (Mode.Length > 0)
        {
            var exit = Ui.Button("退出画布编辑", () => Activate(""), symbol: "×");
            exit.Id = Resource.Id.scene_canvas_exit;
            controls.AddView(exit);
            ContentDescription = Ui.L("编辑画布");
        }
        else
        {
            ContentDescription = null;
        }
    }

    private void RefreshVertexButtons()
    {
        if (closeContour != null && undoVertex != null)
        {
            closeContour.Enabled = vertices.Count >= 3;
            undoVertex.Enabled = vertices.Count > 0;
            closeContour.Alpha = closeContour.Enabled ? 1 : .45f;
            undoVertex.Alpha = undoVertex.Enabled ? 1 : .45f;
        }
    }

    private static JsonObject Point(Vector2 point) => new() { ["x"] = point.X, ["y"] = point.Y };
    private static Vector2 Point(JsonNode? node) => new((float)node.Number("x"), (float)node.Number("y"));
    private Vector2 ToView(Vector2 point) => point * Factor + Origin;
    private Vector2 ToProject(Vector2 point) => (point - Origin) / Factor;
    private JsonObject Request() => new() { ["time"] = EditingTimestamp.FromSeconds(Host.PositionSeconds).Write(), ["layerId"] = screen.SelectedLayer };

    private JsonObject Query(Vector2? point = null)
    {
        var request = Request();
        request["kind"] = "sceneGeometry";
        if (point != null)
        {
            request["point"] = Point(point.Value);
        }
        if (Host.State["visibleTrackIds"] is JsonArray ids)
        {
            request["ids"] = ids.DeepClone();
        }
        return Host.Query(request);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (Mode.Length == 0)
        {
            return;
        }
        if (!RefreshGeometry())
        {
            return;
        }
        if (EditTool)
        {
            var delta = pressed && drag?.Property == "POSITION" ? end - start : Vector2.Zero;
            var outline = geometry.Rows("outline").Select(row => ToView(Point(row) + delta)).ToArray();
            DrawLines(canvas, outline, true, Ui.Accent, Ui.Unit(1));
            if (screen.Clip.Text("kind") == "SHAPE" && outline.Length > 0)
            {
                Dot(canvas, outline[^1], Ui.Unit(4), Ui.Accent);
            }
            if (geometry["mask"] is JsonObject mask)
            {
                DrawMask(canvas, PreviewMask(mask));
            }
        }
        foreach (var guide in guides)
        {
            DrawSegment(canvas, guide.Start, guide.End, Color.Cyan, Ui.Unit(1));
        }
        if (ContourTool)
        {
            var points = vertices.Select(ToView).ToArray();
            DrawLines(canvas, points, false, Color.Orange, Ui.Unit(2));
            foreach (var point in points)
            {
                Dot(canvas, point, Ui.Unit(4), Color.Orange);
            }
        }
        if (pressed && Mode == "rectangle")
        {
            DrawLines(canvas, Corners(start, end).Select(ToView).ToArray(), true, Color.Orange, Ui.Unit(2));
        }
    }

    private bool RefreshGeometry()
    {
        var layer = screen.SelectedLayer;
        var position = Host.PositionSeconds;
        if (Mode != "select" && Mode != "" && activeLayer != layer)
        {
            Activate("");
            return false;
        }
        if (position == lastQuery && layer == lastLayer && ReferenceEquals(lastState, Host.State))
        {
            return true;
        }
        if (lastState != null && (!ReferenceEquals(Host.State, lastState) || lastLayer != layer))
        {
            ResetGesture();
        }
        lastQuery = position;
        lastLayer = layer;
        lastState = Host.State;
        try
        {
            geometry = Query();
            if (geometry["mask"] is JsonObject mask)
            {
                screen.SynchronizeMaskSelection(mask);
            }
            return true;
        }
        catch (Exception error)
        {
            Activate("");
            Ui.Error(error.GetBaseException().Message);
            return false;
        }
    }

    private static Vector2[] Corners(Vector2 first, Vector2 last) => [first, new(last.X, first.Y), last, new(first.X, last.Y)];
    private static double[] ReadMatrix(JsonNode? node) => node is JsonArray values && values.Count == 9
        ? values.Select(item => item!.GetValue<double>()).ToArray() : identity;

    private static Vector2? Project(Vector2 point, double[] matrix)
    {
        var scale = matrix[6] * point.X + matrix[7] * point.Y + matrix[8];
        if (!double.IsFinite(scale) || Math.Abs(scale) <= 1e-12)
        {
            return null;
        }
        var x = (float)((matrix[0] * point.X + matrix[1] * point.Y + matrix[2]) / scale);
        var y = (float)((matrix[3] * point.X + matrix[4] * point.Y + matrix[5]) / scale);
        return float.IsFinite(x) && float.IsFinite(y) ? new(x, y) : null;
    }

    private static Vector2? Unproject(Vector2 point, double[] matrix)
    {
        var a = matrix[0] - point.X * matrix[6];
        var b = matrix[1] - point.X * matrix[7];
        var c = point.X * matrix[8] - matrix[2];
        var d = matrix[3] - point.Y * matrix[6];
        var e = matrix[4] - point.Y * matrix[7];
        var f = point.Y * matrix[8] - matrix[5];
        var determinant = a * e - b * d;
        if (!double.IsFinite(determinant) || Math.Abs(determinant) <= 1e-12)
        {
            return null;
        }
        return new((float)((c * e - b * f) / determinant), (float)((a * f - c * d) / determinant));
    }

    private Vector2? HandleLocation(SceneCanvasDrag handle)
        => Project(handle.Point, handle.Matrix) is { } point ? ToView(point) + handle.DisplayOffset : null;

    private IEnumerable<SceneCanvasDrag> MaskHandles(JsonObject mask)
    {
        var matrix = ReadMatrix(mask["matrix"]);
        if (mask["topLeft"] != null)
        {
            return Corners(Point(mask["topLeft"]), Point(mask["bottomRight"]))
                .Select((point, index) => new SceneCanvasDrag("MASK_RECTANGLE", point, matrix, Corner: index));
        }
        var handles = new List<SceneCanvasDrag>();
        foreach (var node in mask.Rows("contours").SelectMany(contour => contour.Rows("nodes")))
        {
            var position = Point(node["position"]);
            var id = node.Text("id");
            handles.Add(new("MASK_NODE_POSITION", position, matrix, id));
            if (screen.MaskNode != id || Project(position, matrix) is not { } world)
            {
                continue;
            }
            var center = ToView(world);
            var vectors = new[] { Point(node["inHandle"]), Point(node["outHandle"]) };
            var occupied = vectors.Where(vector => vector != Vector2.Zero).Select(vector => Project(position + vector, matrix))
                .OfType<Vector2>().Select(ToView).ToList();
            for (var index = 0; index < vectors.Length; index++)
            {
                var incoming = index == 0;
                var vector = vectors[index];
                var offset = vector == Vector2.Zero ? HandleOffset(center, incoming, occupied) : Vector2.Zero;
                if (offset != Vector2.Zero)
                {
                    occupied.Add(center + offset);
                }
                handles.Add(new(incoming ? "MASK_NODE_IN_HANDLE" : "MASK_NODE_OUT_HANDLE", position + vector, matrix, id,
                    DisplayOffset: offset, Parent: position));
            }
        }
        return handles;
    }

    private Vector2 HandleOffset(Vector2 center, bool incoming, IReadOnlyList<Vector2> occupied)
    {
        var direction = incoming ? -1 : 1;
        var diagonal = Ui.Unit(16);
        var cardinal = Ui.Unit(23);
        var padding = new Vector2(Ui.Unit(4));
        var origin = Origin + padding;
        var bottomRight = Origin + Factor * ProjectSize - padding;
        if (origin.X >= bottomRight.X || origin.Y >= bottomRight.Y)
        {
            return Vector2.Zero;
        }
        Vector2[] offsets = [new(diagonal, diagonal), new(cardinal, 0), new(0, cardinal), new(-diagonal, diagonal),
            new(diagonal, -diagonal), new(-cardinal, 0), new(0, -cardinal), new(-diagonal, -diagonal)];
        var candidates = new[] { 1f, 1.6f }.SelectMany(reach => offsets.Select(offset =>
            Vector2.Clamp(center + offset * reach * direction, origin, bottomRight))).ToArray();
        float Clearance(Vector2 point) => occupied.Select(other => Vector2.Distance(point, other)).Append(Vector2.Distance(point, center)).Min();
        return candidates.Where(point => Clearance(point) >= Ui.Unit(19)).Select(point => (Vector2?)point)
            .FirstOrDefault() is { } clear ? clear - center : candidates.MaxBy(Clearance) - center;
    }

    private JsonObject PreviewMask(JsonObject mask)
    {
        if (!pressed || drag is not { } target || !target.Property.StartsWith("MASK_", StringComparison.Ordinal)
            || !TryDelta(target, out var delta))
        {
            return mask;
        }
        var preview = mask.DeepClone().AsObject();
        if (target.Corner is { } corner)
        {
            var first = Point(preview["topLeft"]);
            var last = Point(preview["bottomRight"]);
            var left = corner is 0 or 3;
            var top = corner is 0 or 1;
            first += new Vector2(left ? delta.X : 0, top ? delta.Y : 0);
            last += new Vector2(left ? 0 : delta.X, top ? 0 : delta.Y);
            preview["topLeft"] = Point(Vector2.Min(first, last));
            preview["bottomRight"] = Point(Vector2.Max(first, last));
        }
        else if (target.Property == "MASK_POSITION" && preview["matrix"] is JsonArray matrix)
        {
            matrix[2] = matrix[2]!.GetValue<double>() + delta.X;
            matrix[5] = matrix[5]!.GetValue<double>() + delta.Y;
        }
        else if (preview.Rows("contours").SelectMany(row => row.Rows("nodes")).FirstOrDefault(node => node.Text("id") == target.NodeId) is { } node)
        {
            var field = target.Property switch { "MASK_NODE_IN_HANDLE" => "inHandle", "MASK_NODE_OUT_HANDLE" => "outHandle", _ => "position" };
            node[field] = Point(Point(node[field]) + delta);
        }
        return preview;
    }

    private void DrawMask(Canvas canvas, JsonObject mask)
    {
        using var path = MaskPath(mask);
        pen.Color = Color.Orange;
        pen.StrokeWidth = Ui.Unit(1.5f);
        pen.SetStyle(Paint.Style.Stroke);
        canvas.DrawPath(path, pen);
        pen.SetStyle(Paint.Style.Fill);
        foreach (var handle in MaskHandles(mask))
        {
            if (HandleLocation(handle) is not { } point)
            {
                continue;
            }
            if (handle.Parent is { } pivot && Project(pivot, handle.Matrix) is { } parent)
            {
                DrawSegment(canvas, ToView(parent), point, WorkbenchUi.WithOpacity(Color.Orange, .7f), Ui.Unit(1));
            }
            var selected = handle.NodeId != null && handle.NodeId == screen.MaskNode;
            Dot(canvas, point, Ui.Unit(selected && handle.Parent == null ? 6 : 4), selected ? Color.Cyan : Color.Orange);
        }
    }

    private Android.Graphics.Path MaskPath(JsonObject mask)
    {
        var path = new Android.Graphics.Path();
        var matrix = ReadMatrix(mask["matrix"]);
        Vector2 Map(Vector2 point) => ToView(Project(point, matrix) ?? point);
        if (mask["topLeft"] != null)
        {
            AddPolygon(Corners(Point(mask["topLeft"]), Point(mask["bottomRight"])).Select(Map).ToArray(), path);
        }
        foreach (var contour in mask.Rows("contours"))
        {
            var nodes = contour.Rows("nodes").ToArray();
            if (nodes.Length == 0)
            {
                continue;
            }
            var start = Map(Point(nodes[0]["position"]));
            path.MoveTo(start.X, start.Y);
            for (var index = 0; index < nodes.Length; index++)
            {
                var first = nodes[index];
                var last = nodes[(index + 1) % nodes.Length];
                var control1 = Map(Point(first["position"]) + Point(first["outHandle"]));
                var control2 = Map(Point(last["position"]) + Point(last["inHandle"]));
                var destination = Map(Point(last["position"]));
                path.CubicTo(control1.X, control1.Y, control2.X, control2.Y, destination.X, destination.Y);
            }
            path.Close();
        }
        return path;
    }

    private static void AddPolygon(Vector2[] points, Android.Graphics.Path path)
    {
        if (points.Length == 0)
        {
            return;
        }
        path.MoveTo(points[0].X, points[0].Y);
        foreach (var point in points.Skip(1))
        {
            path.LineTo(point.X, point.Y);
        }
        path.Close();
    }

    private void DrawLines(Canvas canvas, Vector2[] points, bool closed, Color color, float width)
    {
        for (var index = 1; index < points.Length; index++)
        {
            DrawSegment(canvas, points[index - 1], points[index], color, width);
        }
        if (closed && points.Length > 2)
        {
            DrawSegment(canvas, points[^1], points[0], color, width);
        }
    }

    private void DrawSegment(Canvas canvas, Vector2 from, Vector2 to, Color color, float width)
    {
        pen.Color = color;
        pen.StrokeWidth = width;
        canvas.DrawLine(from.X, from.Y, to.X, to.Y, pen);
    }

    private void Dot(Canvas canvas, Vector2 point, float radius, Color color)
    {
        pen.Color = color;
        canvas.DrawCircle(point.X, point.Y, radius, pen);
    }

    private SceneCanvasDrag? HitDrag(Vector2 location)
    {
        if (geometry["mask"] is JsonObject mask)
        {
            var hit = MaskHandles(mask).Select(handle => (Handle: handle, Location: HandleLocation(handle)))
                .Where(item => item.Location != null && Vector2.Distance(item.Location.Value, location) < Ui.Unit(15))
                .OrderBy(item => Vector2.Distance(item.Location!.Value, location)).FirstOrDefault().Handle;
            if (hit != null)
            {
                return hit;
            }
            if (Mode == "mask")
            {
                using var path = MaskPath(mask);
                return Contains(path, location) ? new("MASK_POSITION", Vector2.Zero, identity) : null;
            }
        }
        if (Mode != "select")
        {
            return null;
        }
        var outline = geometry.Rows("outline").Select(point => ToView(Point(point))).ToArray();
        if (outline.Length < 3)
        {
            return null;
        }
        var parent = ReadMatrix(geometry["parentMatrix"]);
        if (screen.Clip.Text("kind") == "SHAPE" && Vector2.Distance(outline[^1], location) <= Ui.Unit(13))
        {
            var first = new Vector2(outline.Min(point => point.X), outline.Min(point => point.Y));
            var last = new Vector2(outline.Max(point => point.X), outline.Max(point => point.Y));
            return new("SCALE", ToProject((first + last) / 2), parent);
        }
        using var shape = new Android.Graphics.Path();
        AddPolygon(outline, shape);
        return Contains(shape, location) ? new("POSITION", Vector2.Zero, parent) : null;
    }

    private bool Contains(Android.Graphics.Path path, Vector2 point)
    {
        using var clip = new Region(0, 0, Width, Height);
        using var region = new Region();
        region.SetPath(path, clip);
        return region.Contains((int)point.X, (int)point.Y);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (Mode.Length == 0 || e == null)
        {
            return false;
        }
        var location = new Vector2(e.GetX(), e.GetY());
        var point = ToProject(location);
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                if (point.X < 0 || point.Y < 0 || point.X > ProjectSize.X || point.Y > ProjectSize.Y)
                {
                    return false;
                }
                if (!RefreshGeometry())
                {
                    return false;
                }
                rawStart = location;
                pressed = true;
                drag = EditTool ? HitDrag(location) : null;
                if (drag?.NodeId is { } id && geometry["mask"] is JsonObject mask)
                {
                    screen.SelectMaskNode(mask, id);
                }
                start = end = Mode == "rectangle" ? ToProject(Snap(location)) : point;
                break;
            case MotionEventActions.Move when pressed:
                end = ToProject(Snap(location));
                break;
            case MotionEventActions.Up when pressed:
                end = ToProject(Snap(location));
                Ui.Run(() => Commit(Vector2.Distance(rawStart, location)));
                ResetGesture();
                break;
            case MotionEventActions.Cancel:
                ResetGesture();
                break;
        }
        Invalidate();
        return true;
    }

    private Vector2 Snap(Vector2 location)
    {
        guides = [];
        if (!Host.Settings.Flag("MaskSnapEnabled", true) || MaskCanvasSnapFrame.Create(geometry.Rows("snapFrame")
            .Select(row => ToView(Point(row))).ToArray(), Ui.Unit(8)) is not { } frame)
        {
            return location;
        }
        (Vector2 Offset, (Vector2 Start, Vector2 End)[] Guides) result;
        if (Mode == "rectangle" || ContourTool)
        {
            result = frame.Snap(location);
        }
        else if (drag?.Property == "MASK_POSITION" && geometry["mask"] is JsonObject mask)
        {
            using var path = MaskPath(mask);
            var points = path.Approximate(.5f);
            var rows = Enumerable.Range(0, points.Length / 3).Select(index => new Vector2(points[index * 3 + 1], points[index * 3 + 2]));
            result = frame.Snap(rows, location - rawStart);
        }
        else if (drag is { } target && (target.Corner != null || target.Property == "MASK_NODE_POSITION")
            && HandleLocation(target) is { } handle)
        {
            result = frame.Snap(handle + location - rawStart);
        }
        else
        {
            return location;
        }
        guides = result.Guides;
        return location + result.Offset;
    }

    private bool TryDelta(SceneCanvasDrag target, out Vector2 delta)
    {
        delta = Vector2.Zero;
        if (Unproject(start, target.Matrix) is not { } origin || Unproject(end + target.DisplayOffset / Factor, target.Matrix) is not { } destination)
        {
            return false;
        }
        delta = destination - origin;
        return true;
    }

    private void Commit(float distance)
    {
        if (Mode == "rectangle" && distance > Ui.Unit(3) && Math.Abs(start.X - end.X) > .001 && Math.Abs(start.Y - end.Y) > .001)
        {
            CreateMask("RECTANGLE", [start, end]);
        }
        else if (ContourTool && distance < Ui.Unit(8))
        {
            vertices.Add(end);
            RefreshVertexButtons();
        }
        else if (EditTool && distance > Ui.Unit(3) && drag is { } target && TryDelta(target, out var delta))
        {
            if (target.Property.StartsWith("MASK_", StringComparison.Ordinal))
            {
                var request = Request();
                request["property"] = target.Property;
                request["point"] = Point(delta);
                request["nodeId"] = target.NodeId;
                request["corner"] = target.Corner;
                Ui.Command("sceneDragMaskPoint", request);
            }
            else
            {
                CommitTransform(target, delta);
            }
        }
        else if (Mode == "select" && drag?.NodeId == null && distance <= Ui.Unit(3))
        {
            var hit = Query(start).Text("hitLayerId");
            var clip = Host.State.Rows("sceneTracks").SelectMany(track => track.Rows("clips")).FirstOrDefault(clip => clip.Text("id") == hit);
            if (clip != null)
            {
                screen.Select(clip);
            }
        }
        lastQuery = double.NaN;
    }

    private void CommitTransform(SceneCanvasDrag target, Vector2 delta)
    {
        var query = Request();
        query["kind"] = "sceneDetails";
        var property = Host.Query(query).Rows("properties").FirstOrDefault(item => item.Text("property") == target.Property);
        if (property == null || property.Flag("ordered") || property["values"] is not JsonArray values || values.Count < 2)
        {
            return;
        }
        var result = values.DeepClone().AsArray();
        if (target.Property == "SCALE")
        {
            if (Unproject(target.Point, target.Matrix) is not { } pivot || Unproject(start, target.Matrix) is not { } from
                || Unproject(end, target.Matrix) is not { } to)
            {
                return;
            }
            var initial = Vector2.Distance(from, pivot);
            if (initial <= 0)
            {
                return;
            }
            var ratio = Math.Max(.05, Vector2.Distance(to, pivot) / initial);
            for (var index = 0; index < result.Count; index++)
            {
                result[index] = (double)values[index]! * ratio;
            }
        }
        else
        {
            result[0] = (double)values[0]! + delta.X;
            result[1] = (double)values[1]! + delta.Y;
        }
        var request = Request();
        request["property"] = target.Property;
        request["state"] = property.Text("state", "NORMAL");
        request["values"] = result;
        if (!property.Rows("keys").Any())
        {
            request.Remove("time");
        }
        Ui.Command("sceneProperty", request);
    }

    private void CommitContour()
    {
        if (vertices.Count >= 3)
        {
            CreateMask("VECTOR", vertices);
        }
    }

    private void CreateMask(string kind, IEnumerable<Vector2> points)
    {
        var request = Request();
        request["shape"] = kind;
        request["points"] = new JsonArray(points.Select(value => (JsonNode?)Point(value)).ToArray());
        request["append"] = Mode is "contour" or "hole";
        request["hole"] = Mode == "hole";
        Ui.Command("sceneCreateMask", request);
        Activate("mask");
    }

    private void ResetGesture()
    {
        pressed = false;
        drag = null;
        guides = [];
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            pen.Dispose();
        }
        base.Dispose(disposing);
    }
}

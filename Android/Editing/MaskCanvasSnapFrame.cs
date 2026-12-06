using System.Numerics;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class MaskCanvasSnapFrame
{
    private readonly Matrix3x2 toCanvas;
    private readonly Matrix3x2 toLocal;
    private readonly float xDistance;
    private readonly float yDistance;
    private readonly float tolerance;

    private MaskCanvasSnapFrame(Matrix3x2 frame, Matrix3x2 inverse, float tolerance)
    {
        toCanvas = frame;
        toLocal = inverse;
        this.tolerance = tolerance;
        var area = Math.Abs(frame.GetDeterminant());
        xDistance = area / new Vector2(frame.M21, frame.M22).Length();
        yDistance = area / new Vector2(frame.M11, frame.M12).Length();
    }

    internal static MaskCanvasSnapFrame? Create(Vector2[] points, float tolerance)
    {
        if (points.Length != 3)
        {
            return null;
        }
        var horizontal = points[1] - points[0];
        var vertical = points[2] - points[0];
        var frame = new Matrix3x2(horizontal.X, horizontal.Y, vertical.X, vertical.Y, points[0].X, points[0].Y);
        return Math.Abs(frame.GetDeterminant()) > 1e-8 && Matrix3x2.Invert(frame, out var inverse)
            ? new(frame, inverse, tolerance) : null;
    }

    internal (Vector2 Offset, (Vector2 Start, Vector2 End)[] Guides) Snap(Vector2 point)
    {
        var local = Vector2.Transform(point, toLocal);
        return Snap([local.X], [local.Y]);
    }

    internal (Vector2 Offset, (Vector2 Start, Vector2 End)[] Guides) Snap(IEnumerable<Vector2> shape, Vector2 offset)
    {
        var points = shape.Select(point => Vector2.Transform(point + offset, toLocal)).ToArray();
        if (points.Length == 0)
        {
            return (Vector2.Zero, []);
        }
        var left = points.Min(point => point.X);
        var right = points.Max(point => point.X);
        var top = points.Min(point => point.Y);
        var bottom = points.Max(point => point.Y);
        return Snap([left, (left + right) / 2, right], [top, (top + bottom) / 2, bottom]);
    }

    private (Vector2 Offset, (Vector2 Start, Vector2 End)[] Guides) Snap(float[] xs, float[] ys)
    {
        var x = Nearest(xs, xDistance);
        var y = Nearest(ys, yDistance);
        var offset = Vector2.Zero;
        if (x is { } horizontal && y is { } vertical)
        {
            var both = Vector2.TransformNormal(new(horizontal.Offset, vertical.Offset), toCanvas);
            if (both.Length() <= tolerance * MathF.Sqrt(2))
            {
                offset = both;
            }
            else if (Math.Abs(horizontal.Offset) * xDistance <= Math.Abs(vertical.Offset) * yDistance)
            {
                y = null;
            }
            else
            {
                x = null;
            }
        }
        var guides = new List<(Vector2, Vector2)>();
        if (x is { } lineX)
        {
            guides.Add((Vector2.Transform(new(lineX.Guide, 0), toCanvas), Vector2.Transform(new(lineX.Guide, 1), toCanvas)));
            if (y == null)
            {
                var normal = new Vector2(toLocal.M11, toLocal.M21);
                offset = normal * (lineX.Offset / normal.LengthSquared());
            }
        }
        if (y is { } lineY)
        {
            guides.Add((Vector2.Transform(new(0, lineY.Guide), toCanvas), Vector2.Transform(new(1, lineY.Guide), toCanvas)));
            if (x == null)
            {
                var normal = new Vector2(toLocal.M12, toLocal.M22);
                offset = normal * (lineY.Offset / normal.LengthSquared());
            }
        }
        return (offset, guides.ToArray());
    }

    private (float Guide, float Offset)? Nearest(float[] values, float scale)
    {
        (float Guide, float Offset)? best = null;
        foreach (var value in values)
        {
            foreach (var guide in new[] { 0f, .5f, 1f })
            {
                var delta = guide - value;
                if (Math.Abs(delta) * scale <= tolerance && (best == null || Math.Abs(delta) < Math.Abs(best.Value.Offset)))
                {
                    best = (guide, delta);
                }
            }
        }
        return best;
    }
}

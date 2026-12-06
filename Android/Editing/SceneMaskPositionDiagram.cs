using System.Text.Json.Nodes;
using Android.Graphics;
using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class SceneMaskPositionDiagram(WorkbenchUi ui, JsonObject mask) : View(ui.Activity)
{
    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var projectWidth = (float)ui.Host.State.Number("width");
        var projectHeight = (float)ui.Host.State.Number("height");
        var padding = ui.Unit(4);
        if (projectWidth <= 0 || projectHeight <= 0 || Width <= 2 * padding || Height <= 2 * padding ||
            mask["matrix"] is not JsonArray { Count: 9 } matrix)
        {
            return;
        }

        var scale = Math.Min((Width - 2 * padding) / projectWidth, (Height - 2 * padding) / projectHeight);
        var left = (Width - projectWidth * scale) / 2;
        var top = (Height - projectHeight * scale) / 2;
        using var paint = new Paint(PaintFlags.AntiAlias) { Color = ui.Secondary, StrokeWidth = ui.Unit(1) };
        paint.SetStyle(Paint.Style.Stroke);
        canvas.DrawRect(left, top, left + projectWidth * scale, top + projectHeight * scale, paint);

        var anchorX = left + (float)mask["anchor"].Number("x") * projectWidth * scale;
        var anchorY = top + (float)mask["anchor"].Number("y") * projectHeight * scale;
        var x = (float)mask["referenceOrigin"].Number("x");
        var y = (float)mask["referenceOrigin"].Number("y");
        var width = (float)mask["referenceSize"].Number("x");
        var height = (float)mask["referenceSize"].Number("y");
        var pivotX = x + width * (float)mask["pivot"].Number("x");
        var pivotY = y + height * (float)mask["pivot"].Number("y");
        float[] points = [x, y, x + width, y, x + width, y + height, x, y + height, pivotX, pivotY];
        using var transform = new Matrix();
        transform.SetValues(matrix.Select(value => (float)value!.GetValue<double>()).ToArray());
        transform.MapPoints(points);
        if (points.Any(point => !float.IsFinite(point)))
        {
            return;
        }
        for (var index = 0; index < points.Length; index += 2)
        {
            points[index] = left + points[index] * scale;
            points[index + 1] = top + points[index + 1] * scale;
        }

        using var box = new global::Android.Graphics.Path();
        box.MoveTo(points[0], points[1]);
        box.LineTo(points[2], points[3]);
        box.LineTo(points[4], points[5]);
        box.LineTo(points[6], points[7]);
        box.Close();
        paint.Color = Color.Orange;
        canvas.DrawPath(box, paint);
        using var dash = new DashPathEffect([ui.Unit(2), ui.Unit(2)], 0);
        paint.Color = ui.Secondary;
        paint.SetPathEffect(dash);
        canvas.DrawLine(anchorX, anchorY, points[8], points[9], paint);
        paint.SetPathEffect(null);
        paint.Color = Color.Orange;
        canvas.DrawCircle(points[8], points[9], ui.Unit(4), paint);
        paint.SetStyle(Paint.Style.Fill);
        paint.Color = ui.Accent;
        canvas.DrawCircle(anchorX, anchorY, ui.Unit(3), paint);
    }
}

using Android.Content;
using Android.Graphics;
using Android.Views;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class WorkbenchIcon(Context context, string name, Color color, int size) : View(context)
{
    private readonly Paint paint = new(PaintFlags.AntiAlias)
    {
        Color = color,
        StrokeCap = Paint.Cap.Round,
        StrokeJoin = Paint.Join.Round
    };
    private readonly global::Android.Graphics.Path path = new();
    private string symbol = name;

    internal void SetSymbol(string value)
    {
        if (symbol != value)
        {
            symbol = value;
            Invalidate();
        }
    }

    internal void SetColor(Color value)
    {
        paint.Color = value;
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var side = Math.Min(size, Math.Min(Width, Height));
        canvas.Save();
        canvas.Translate((Width - side) * .5f, (Height - side) * .5f);
        canvas.Scale(side / 24f, side / 24f);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = 1.65f;
        switch (symbol)
        {
            case "preview":
                Rectangle(canvas, 2, 5, 22, 19);
                Rectangle(canvas, 5, 8, 19, 16);
                break;
            case "film":
                Rectangle(canvas, 1, 3.5f, 23, 20.5f, 1.5f);
                Line(canvas, 5, 4, 5, 20);
                Line(canvas, 19, 4, 19, 20);
                Line(canvas, 5, 12, 19, 12);
                for (var row = 8; row < 20; row += 4)
                {
                    Line(canvas, 1, row, 5, row);
                    Line(canvas, 19, row, 23, row);
                }
                break;
            case "timeline":
                Line(canvas, 2, 12, 22, 12);
                Rectangle(canvas, 5, 7, 11, 17);
                Rectangle(canvas, 14, 9, 20, 15);
                break;
            case "subtitles":
                Shape(canvas, false, 3, 5, 21, 5, 21, 16, 10, 16, 5, 20, 5, 16, 3, 16, 3, 5);
                Line(canvas, 7, 9, 17, 9);
                Line(canvas, 7, 12, 15, 12);
                break;
            case "styles":
                Shape(canvas, false, 9, 14, 16, 4, 20, 3, 21, 7, 13, 16);
                Shape(canvas, false, 9, 14, 6, 15, 6, 19, 3, 21, 10, 21, 13, 16, 9, 14);
                break;
            case "effects":
                Shape(canvas, false, 10, 3, 12, 9, 18, 11, 12, 13, 10, 19, 8, 13, 2, 11, 8, 9, 10, 3);
                Line(canvas, 19, 15, 19, 21);
                Line(canvas, 16, 18, 22, 18);
                break;
            case "assets":
                Rectangle(canvas, 3, 4, 18, 17);
                Shape(canvas, false, 7, 20, 21, 20, 21, 8);
                Shape(canvas, false, 4, 15, 8, 11, 11, 14, 13, 12, 17, 16);
                canvas.DrawCircle(13, 8, 1.1f, paint);
                break;
            case "more":
                canvas.DrawCircle(12, 12, 9, paint);
                paint.SetStyle(Paint.Style.Fill);
                for (var x = 8; x <= 16; x += 4)
                {
                    canvas.DrawCircle(x, 12, 1, paint);
                }
                break;
            case "project":
                Line(canvas, 5, 2, 19, 2);
                Line(canvas, 3, 5, 21, 5);
                Rectangle(canvas, 2, 8, 22, 22, 1.5f);
                Line(canvas, 6, 8, 6, 22);
                Line(canvas, 18, 8, 18, 22);
                Line(canvas, 6, 15, 18, 15);
                for (var row = 11.5f; row < 22; row += 3.5f)
                {
                    Line(canvas, 2, row, 6, row);
                    Line(canvas, 18, row, 22, row);
                }
                break;
            case "document":
            case "create":
                Shape(canvas, false, 5, 3, 14, 3, 19, 8, 19, 21, 5, 21, 5, 3);
                Shape(canvas, false, 14, 3, 14, 8, 19, 8);
                if (symbol == "create")
                {
                    Line(canvas, 9, 15, 15, 15);
                    Line(canvas, 12, 12, 12, 18);
                }
                break;
            case "folder":
                Shape(canvas, false, 2, 6, 9, 6, 11, 8, 22, 8, 22, 19, 2, 19, 2, 6);
                break;
            case "home":
                Shape(canvas, false, 2, 11, 12, 3, 22, 11);
                Shape(canvas, false, 5, 10, 5, 21, 10, 21, 10, 15, 14, 15, 14, 21, 19, 21, 19, 10);
                break;
            case "settings":
                canvas.DrawCircle(12, 12, 6, paint);
                canvas.DrawCircle(12, 12, 2.5f, paint);
                for (var index = 0; index < 8; index++)
                {
                    canvas.Save();
                    canvas.Rotate(index * 45, 12, 12);
                    Line(canvas, 12, 3, 12, 6);
                    canvas.Restore();
                }
                break;
            case "tasks":
                Shape(canvas, false, 2, 15, 6, 6, 18, 6, 22, 15, 22, 20, 2, 20, 2, 15, 8, 15, 10, 17, 14, 17, 16, 15, 22, 15);
                break;
            case "undo":
            case "redo":
                canvas.Save();
                if (symbol == "redo")
                {
                    canvas.Scale(-1, 1, 12, 12);
                }
                Shape(canvas, false, 8, 4, 3, 9, 8, 14);
                path.Reset();
                path.MoveTo(3, 9);
                path.LineTo(15, 9);
                path.CubicTo(25, 9, 23, 21, 15, 21);
                canvas.DrawPath(path, paint);
                canvas.Restore();
                break;
            case "export":
            case "save":
                Shape(canvas, false, 8, 9, 5, 9, 5, 21, 19, 21, 19, 9, 16, 9);
                Line(canvas, 12, 3, 12, 15);
                if (symbol == "export")
                {
                    Shape(canvas, false, 9, 6, 12, 3, 15, 6);
                }
                else
                {
                    Shape(canvas, false, 9, 12, 12, 15, 15, 12);
                }
                break;
            case "layouts":
                Rectangle(canvas, 2, 5, 22, 19);
                Line(canvas, 12, 5, 12, 19);
                break;
            case "search":
                canvas.DrawCircle(10, 10, 5.5f, paint);
                Line(canvas, 14, 14, 20, 20);
                break;
            case "relink":
                canvas.Save();
                canvas.Rotate(-45, 12, 12);
                Rectangle(canvas, 2, 8, 11, 16, 4);
                Rectangle(canvas, 13, 8, 22, 16, 4);
                Line(canvas, 9, 12, 15, 12);
                canvas.Restore();
                break;
            case "play":
                Shape(canvas, true, 7, 4, 21, 12, 7, 20);
                break;
            case "repeat":
                Shape(canvas, false, 4, 11, 4, 6, 19, 6);
                Shape(canvas, false, 16, 2, 20, 6, 16, 10);
                Shape(canvas, false, 20, 13, 20, 18, 5, 18);
                Shape(canvas, false, 8, 14, 4, 18, 8, 22);
                break;
            case "pause":
                paint.SetStyle(Paint.Style.Fill);
                Rectangle(canvas, 6, 4, 10, 20);
                Rectangle(canvas, 14, 4, 18, 20);
                break;
            case "previous":
            case "next":
                canvas.Save();
                if (symbol == "previous")
                {
                    canvas.Scale(-1, 1, 12, 12);
                }
                Shape(canvas, false, 8, 5, 20, 12, 8, 19, 8, 5);
                Line(canvas, 4, 5, 4, 19);
                canvas.Restore();
                break;
            case "chevron":
                Shape(canvas, false, 6, 9, 12, 15, 18, 9);
                break;
            case "chevronForward":
                Shape(canvas, false, 9, 5, 15, 12, 9, 19);
                break;
            case "picker":
                Shape(canvas, false, 6, 10, 12, 4, 18, 10);
                Shape(canvas, false, 6, 14, 12, 20, 18, 14);
                break;
            case "plus":
            case "minus":
                Line(canvas, 5, 12, 19, 12);
                if (symbol == "plus")
                {
                    Line(canvas, 12, 5, 12, 19);
                }
                break;
            case "check":
                Shape(canvas, false, 5, 12, 10, 17, 19, 7);
                break;
            case "diamond":
            case "diamondAdd":
            case "diamondUpdate":
                Shape(canvas, false, 12, 2, 22, 12, 12, 22, 2, 12, 12, 2);
                if (symbol == "diamondAdd")
                {
                    Line(canvas, 8, 12, 16, 12);
                    Line(canvas, 12, 8, 12, 16);
                }
                else if (symbol == "diamondUpdate")
                {
                    Shape(canvas, false, 8, 12, 11, 15, 16, 10);
                }
                break;
            case "transform":
                Shape(canvas, false, 12, 3, 12, 21, 12, 12, 4, 16);
                Line(canvas, 12, 12, 20, 16);
                Shape(canvas, false, 9, 6, 12, 3, 15, 6);
                Shape(canvas, false, 4, 12, 4, 16, 8, 17);
                Shape(canvas, false, 20, 12, 20, 16, 16, 17);
                break;
            case "typography":
                Shape(canvas, false, 3, 8, 3, 4, 21, 4, 21, 8);
                Line(canvas, 12, 4, 12, 20);
                Line(canvas, 8, 20, 16, 20);
                break;
            case "bold":
                DrawLetter(canvas, "B", TypefaceStyle.Bold);
                break;
            case "italic":
                DrawLetter(canvas, "I", TypefaceStyle.Italic);
                break;
            case "underline":
                DrawLetter(canvas, "U", TypefaceStyle.Normal, PaintFlags.UnderlineText);
                break;
            case "strikethrough":
                DrawLetter(canvas, "S", TypefaceStyle.Normal, PaintFlags.StrikeThruText);
                break;
            case "eraser":
                Shape(canvas, false, 3, 14, 13, 4, 21, 12, 13, 20, 9, 20, 3, 14);
                Line(canvas, 8, 9, 16, 17);
                Line(canvas, 13, 20, 21, 20);
                break;
            case "textSelection":
                Shape(canvas, false, 3, 8, 3, 4, 7, 4);
                Shape(canvas, false, 17, 4, 21, 4, 21, 8);
                Shape(canvas, false, 21, 16, 21, 20, 17, 20);
                Shape(canvas, false, 7, 20, 3, 20, 3, 16);
                Line(canvas, 7, 10, 17, 10);
                Line(canvas, 7, 14, 15, 14);
                break;
            case "layers":
                Rectangle(canvas, 3, 3, 15, 15, 2);
                Shape(canvas, false, 18, 6, 21, 6, 21, 21, 6, 21, 6, 18);
                break;
            case "mask":
                Rectangle(canvas, 3, 5, 21, 19, 2);
                Shape(canvas, false, 5, 16, 11, 10, 15, 14, 18, 11);
                break;
            case "path":
                path.Reset();
                path.MoveTo(5, 18);
                path.CubicTo(8, 5, 16, 18, 19, 5);
                canvas.DrawPath(path, paint);
                Rectangle(canvas, 3, 16, 7, 20);
                Rectangle(canvas, 17, 3, 21, 7);
                break;
            case "trash":
                Shape(canvas, false, 6, 7, 7, 21, 17, 21, 18, 7);
                Line(canvas, 4, 7, 20, 7);
                Line(canvas, 9, 4, 15, 4);
                Line(canvas, 10, 10, 10, 18);
                Line(canvas, 14, 10, 14, 18);
                break;
            case "filter":
                canvas.DrawCircle(12, 12, 9, paint);
                Line(canvas, 6.5f, 8, 17.5f, 8);
                Line(canvas, 8.5f, 12, 15.5f, 12);
                Line(canvas, 10.5f, 16, 13.5f, 16);
                break;
            case "scissors":
                canvas.DrawCircle(6, 6, 3, paint);
                canvas.DrawCircle(6, 18, 3, paint);
                Line(canvas, 8.5f, 8, 21, 19);
                Line(canvas, 8.5f, 16, 21, 5);
                break;
            case "merge":
                Shape(canvas, false, 5, 6, 12, 12, 12, 21);
                Line(canvas, 12, 12, 19, 6);
                break;
            case "timer":
                canvas.DrawCircle(12, 13, 8, paint);
                Line(canvas, 9, 2, 15, 2);
                Line(canvas, 12, 2, 12, 5);
                Shape(canvas, false, 12, 8, 12, 13, 15, 15);
                break;
            case "close":
                Line(canvas, 7, 7, 17, 17);
                Line(canvas, 17, 7, 7, 17);
                break;
            case "timelineTrash":
                paint.StrokeWidth = 1.8f;
                Line(canvas, 3, 6, 21, 6);
                path.Reset();
                path.MoveTo(8, 6);
                path.LineTo(8, 4);
                path.QuadTo(8, 2.5f, 9.5f, 2.5f);
                path.LineTo(14.5f, 2.5f);
                path.QuadTo(16, 2.5f, 16, 4);
                path.LineTo(16, 6);
                path.MoveTo(5, 6);
                path.LineTo(6, 20);
                path.QuadTo(6.1f, 21.5f, 7.5f, 21.5f);
                path.LineTo(16.5f, 21.5f);
                path.QuadTo(17.9f, 21.5f, 18, 20);
                path.LineTo(19, 6);
                canvas.DrawPath(path, paint);
                Line(canvas, 8.75f, 9, 9.25f, 18.5f);
                Line(canvas, 12, 9, 12, 18.5f);
                Line(canvas, 15.25f, 9, 14.75f, 18.5f);
                break;
            case "snap":
                paint.StrokeWidth = 1.9f;
                canvas.DrawCircle(6.5f, 4.5f, 2.5f, paint);
                canvas.DrawCircle(17.5f, 19.5f, 2.5f, paint);
                path.Reset();
                path.MoveTo(6.5f, 7);
                path.CubicTo(6.5f, 14, 17.5f, 10, 17.5f, 17);
                canvas.DrawPath(path, paint);
                break;
            case "ruler":
                paint.StrokeWidth = 1.8f;
                Rectangle(canvas, 1.5f, 7.5f, 22.5f, 16.5f, 1.5f);
                paint.StrokeWidth = 1.15f;
                for (var index = 0; index < 9; index++)
                {
                    var x = 4 + index * 2;
                    Line(canvas, x, 8, x, index % 2 == 0 ? 12.5f : 11);
                }
                break;
            case "waveform.path":
                paint.StrokeWidth = 1.75f;
                Shape(canvas, false, 1, 12, 4, 12, 5.2f, 8.5f, 7, 17, 8.8f, 5,
                    10.5f, 22, 12.3f, 2, 14.2f, 19, 16, 6, 17.8f, 16, 19.5f, 9, 20.8f, 12, 23, 12);
                break;
            case "wand.and.stars":
                paint.StrokeWidth = 1.6f;
                Line(canvas, 6.5f, 7, 20, 20.5f);
                paint.StrokeWidth = 2.9f;
                Line(canvas, 10, 10.5f, 20, 20.5f);
                Sparkle(canvas, 16, 5, 3.8f);
                Sparkle(canvas, 4.2f, 14.5f, 2.7f);
                Sparkle(canvas, 8, 19, 2);
                break;
            case "chart.bar.xaxis":
                paint.SetStyle(Paint.Style.Fill);
                Rectangle(canvas, 2, 8.5f, 6.25f, 17.8f);
                Rectangle(canvas, 7.25f, 3.5f, 11.5f, 17.8f);
                Rectangle(canvas, 12.5f, 6, 16.75f, 17.8f);
                Rectangle(canvas, 17.75f, 10.5f, 22, 17.8f);
                paint.SetStyle(Paint.Style.Stroke);
                paint.StrokeWidth = 1.8f;
                Line(canvas, 1.5f, 21, 22.5f, 21);
                break;
            case "waveformBars":
                paint.StrokeWidth = 1.9f;
                Line(canvas, 3, 10.5f, 3, 13.5f);
                Line(canvas, 6.6f, 6.5f, 6.6f, 17.5f);
                Line(canvas, 10.2f, 2.5f, 10.2f, 21.5f);
                Line(canvas, 13.8f, 7.5f, 13.8f, 16.5f);
                Line(canvas, 17.4f, 4.5f, 17.4f, 19.5f);
                Line(canvas, 21, 9, 21, 15);
                break;
            case "speechAnalysis":
            case "waveform":
                path.Reset();
                path.MoveTo(3, 13);
                path.CubicTo(5, 4, 7, 4, 9, 12);
                path.CubicTo(11, 20, 13, 20, 15, 12);
                path.CubicTo(17, 4, 19, 4, 21, 11);
                canvas.DrawPath(path, paint);
                break;
            case "scope":
                paint.StrokeWidth = 1.8f;
                canvas.DrawCircle(12, 12, 8.25f, paint);
                Line(canvas, 12, 1, 12, 7.75f);
                Line(canvas, 12, 16.25f, 12, 23);
                Line(canvas, 1, 12, 7.75f, 12);
                Line(canvas, 16.25f, 12, 23, 12);
                break;
            case "location.viewfinder":
                paint.StrokeWidth = 1.9f;
                path.Reset();
                path.MoveTo(3, 8);
                path.LineTo(3, 5.5f);
                path.QuadTo(3, 3, 5.5f, 3);
                path.LineTo(8, 3);
                path.MoveTo(16, 3);
                path.LineTo(18.5f, 3);
                path.QuadTo(21, 3, 21, 5.5f);
                path.LineTo(21, 8);
                path.MoveTo(21, 16);
                path.LineTo(21, 18.5f);
                path.QuadTo(21, 21, 18.5f, 21);
                path.LineTo(16, 21);
                path.MoveTo(8, 21);
                path.LineTo(5.5f, 21);
                path.QuadTo(3, 21, 3, 18.5f);
                path.LineTo(3, 16);
                canvas.DrawPath(path, paint);
                paint.StrokeWidth = 1.6f;
                Shape(canvas, false, 7, 12.5f, 17, 8, 12.5f, 17.5f, 12, 13, 7, 12.5f);
                break;
            case "expand":
            case "collapse":
                canvas.Save();
                if (symbol == "collapse")
                {
                    canvas.Rotate(180, 12, 12);
                }
                paint.StrokeWidth = 2.2f;
                Shape(canvas, false, 4.5f, 4.5f, 12, 12, 19.5f, 4.5f);
                Shape(canvas, false, 4.5f, 12.5f, 12, 20, 19.5f, 12.5f);
                canvas.Restore();
                break;
            case "cursorarrow.click.2":
                paint.StrokeWidth = 1.85f;
                canvas.DrawArc(2, 2, 22, 22, 119, 241, false, paint);
                canvas.DrawArc(6.1f, 6.1f, 17.9f, 17.9f, 124, 221, false, paint);
                Shape(canvas, true, 12, 11, 19.5f, 17.8f, 15.8f, 17.9f, 17.6f, 22, 15.6f, 23,
                    13.8f, 18.8f, 11.3f, 21.2f);
                break;
            case "clock.arrow.circlepath":
                paint.StrokeWidth = 1.9f;
                canvas.DrawArc(3, 2.5f, 22, 21.5f, 145, -317, false, paint);
                Shape(canvas, false, 12.5f, 7.5f, 12.5f, 12, 15, 15.8f);
                Shape(canvas, true, 0, 10, 6, 10, 3, 15);
                break;
            case "clock":
                canvas.DrawCircle(12, 12, 8, paint);
                Shape(canvas, false, 12, 7, 12, 12, 16, 12);
                break;
        }
        canvas.Restore();
    }

    private void DrawLetter(Canvas canvas, string letter, TypefaceStyle style, PaintFlags decoration = 0)
    {
        paint.SetStyle(Paint.Style.Fill);
        paint.SetTypeface(Typeface.Create(Typeface.Default, style));
        paint.TextAlign = Paint.Align.Center;
        paint.TextSize = 22;
        var originalFlags = paint.Flags;
        paint.Flags |= decoration;
        canvas.DrawText(letter, 12, 12 - (paint.Ascent() + paint.Descent()) / 2, paint);
        paint.Flags = originalFlags;
    }

    private void Line(Canvas canvas, float x1, float y1, float x2, float y2)
    {
        canvas.DrawLine(x1, y1, x2, y2, paint);
    }

    private void Rectangle(Canvas canvas, float left, float top, float right, float bottom, float radius = 1)
    {
        canvas.DrawRoundRect(left, top, right, bottom, radius, radius, paint);
    }

    private void Sparkle(Canvas canvas, float x, float y, float radius)
    {
        var inset = radius * .28f;
        Shape(canvas, true, x, y - radius, x + inset, y - inset, x + radius, y, x + inset, y + inset,
            x, y + radius, x - inset, y + inset, x - radius, y, x - inset, y - inset);
    }

    private void Shape(Canvas canvas, bool fill, params float[] points)
    {
        path.Reset();
        path.MoveTo(points[0], points[1]);
        for (var index = 2; index < points.Length; index += 2)
        {
            path.LineTo(points[index], points[index + 1]);
        }
        if (fill)
        {
            path.Close();
        }
        paint.SetStyle(fill ? Paint.Style.Fill : Paint.Style.Stroke);
        canvas.DrawPath(path, paint);
    }
}

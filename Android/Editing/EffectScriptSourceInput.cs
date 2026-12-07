using Android.Graphics;
using Android.Views.InputMethods;
using Android.Widget;
using System.Globalization;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class EffectScriptSourceInput : EditText
{
    private readonly List<int> lineStarts = [0];
    private readonly Paint lineNumberPaint = new(PaintFlags.AntiAlias) { TextAlign = global::Android.Graphics.Paint.Align.Right };
    private readonly int padding;
    private readonly Color separator;
    private readonly Color lineNumberColor;

    internal EffectScriptSourceInput(WorkbenchUi ui) : base(ui.Activity)
    {
        padding = ui.Unit(WorkbenchDesign.Metric("librarySpacing"));
        separator = ui.Line;
        lineNumberColor = ui.Secondary;
        lineNumberPaint.SetTypeface(Typeface.Monospace);
        TextChanged += (_, _) => UpdateLineStarts();
    }

    internal event Action? SelectionChanged;
    internal event Action? CompositionFinished;

    internal bool IsComposing => EditableText is { } buffer && BaseInputConnection.GetComposingSpanStart(buffer) >= 0;

    public override IInputConnection? OnCreateInputConnection(EditorInfo? outAttrs)
    {
        var connection = base.OnCreateInputConnection(outAttrs);
        return connection is null ? null : new EffectScriptInputConnection(connection, () =>
            Post(() => CompositionFinished?.Invoke()));
    }

    protected override void OnSelectionChanged(int selStart, int selEnd)
    {
        base.OnSelectionChanged(selStart, selEnd);
        SelectionChanged?.Invoke();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        lineNumberPaint.TextSize = TextSize;
        var digits = Math.Max(2, lineStarts.Count.ToString(CultureInfo.InvariantCulture).Length);
        var leftPadding = (int)Math.Ceiling(lineNumberPaint.MeasureText(new string('0', digits)) + 1.5f * padding);
        if (PaddingLeft != leftPadding)
        {
            SetPadding(leftPadding, padding, padding, padding);
        }
        base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (Layout is not { } layout)
        {
            return;
        }

        var right = ScrollX + PaddingLeft - padding / 2f;
        var top = TotalPaddingTop;
        lineNumberPaint.Color = separator;
        canvas.DrawRect(right - 1, ScrollY, right, ScrollY + Height, lineNumberPaint);

        var first = layout.GetLineForVertical(ScrollY - top);
        var last = layout.GetLineForVertical(ScrollY + Height - top);
        var index = lineStarts.BinarySearch(layout.GetLineStart(first));
        if (index < 0)
        {
            index = ~index;
        }
        lineNumberPaint.Color = lineNumberColor;
        for (var row = first; row <= last && index < lineStarts.Count; row++)
        {
            if (layout.GetLineStart(row) != lineStarts[index])
            {
                continue;
            }

            canvas.DrawText((index + 1).ToString(CultureInfo.InvariantCulture), right - padding / 2f,
                top + layout.GetLineBaseline(row), lineNumberPaint);
            index++;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lineNumberPaint.Dispose();
        }
        base.Dispose(disposing);
    }

    private void UpdateLineStarts()
    {
        var text = Text ?? "";
        var previousCount = lineStarts.Count;
        lineStarts.Clear();
        lineStarts.Add(0);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\n')
            {
                lineStarts.Add(index + 1);
            }
        }
        if (previousCount != lineStarts.Count)
        {
            RequestLayout();
        }
        Invalidate();
    }
}

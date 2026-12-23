using Android.Graphics;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using AegiNext.Mobile.Engine;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class EffectScriptLibraryEditor
{
    private readonly WorkbenchUi ui;
    private readonly WorkbenchForm parent;
    private readonly WorkbenchForm form;
    private readonly JsonObject? preset;
    private readonly bool editable;
    private readonly bool copy;
    private readonly Func<JsonObject, Task> save;
    private readonly Func<string, Task> delete;
    private readonly JsonObject library;
    private readonly EditText name;
    private readonly EffectScriptSourceInput source;
    private readonly LinearLayout completions;
    private readonly ScrollView completionScroll;
    private readonly TextView commit;
    private readonly TextView status;
    private readonly EffectScriptDraftPreview preview;
    private readonly MobileEngineSession analysisEngine = new();
    private readonly List<ForegroundColorSpan> syntaxSpans = [];
    private readonly Dictionary<string, Color> syntaxColors;
    private CancellationTokenSource? analysis;
    private JsonObject[] candidates = [];
    private string? highlightedText;
    private string? candidateSource;
    private int candidateCaret = -1;
    private int selectedCandidate;
    private Keycode? handledKey;
    private bool applying;
    private bool busy;
    private bool closed;

    internal EffectScriptLibraryEditor(WorkbenchUi ui, WorkbenchForm parent, string directory, JsonObject? preset,
        bool editable, JsonObject library, Func<JsonObject, Task> save, Func<string, Task> delete)
    {
        this.ui = ui;
        this.parent = parent;
        this.preset = preset;
        this.library = library;
        this.save = save;
        this.delete = delete;
        this.editable = preset is null || editable && Guid.TryParse(preset.Text("id"), out _);
        copy = preset is not null && !this.editable;
        syntaxColors = new[] { "keyword", "property", "number", "string", "comment", "function", "interpolation" }
            .ToDictionary(kind => kind, kind => WorkbenchDesign.Color("syntax" + char.ToUpperInvariant(kind[0]) + kind[1..], ui.Dark));
        form = new(ui, "特效脚本", close: "返回", fullScreen: true);
        form.IdentifyContent(Resource.Id.library_editor);
        form.CloseButton.Id = Resource.Id.library_back;
        form.Closed += Dispose;
        form.CaptureKeys(HandleKey);
        form.Rows.FocusableInTouchMode = true;
        var spacing = ui.Unit(WorkbenchDesign.Metric("librarySpacing"));
        var radius = WorkbenchDesign.Metric("libraryRadius");

        name = new EditText(ui.Activity)
        {
            Id = Resource.Id.library_name,
            Text = preset.Text("name"),
            Hint = ui.L("特效名称"),
            ContentDescription = ui.L("特效名称"),
            TextSize = 15,
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions
        };
        name.SetSingleLine();
        name.SetTextColor(ui.Foreground);
        if (!this.editable)
        {
            name.KeyListener = null;
            name.ShowSoftInputOnFocus = false;
        }
        var headerHeight = ui.Unit(WorkbenchDesign.Metric("libraryHeaderHeight"));
        var nameHeight = ui.Unit(34);
        name.Background = ui.Background(ui.Inset, radius);
        name.SetPadding(spacing, 0, spacing, 0);
        name.SetIncludeFontPadding(false);
        var nameRow = new FrameLayout(ui.Activity);
        nameRow.AddView(name, new FrameLayout.LayoutParams(-1, nameHeight, GravityFlags.CenterVertical));
        form.Rows.AddView(nameRow, new LinearLayout.LayoutParams(-1, headerHeight) { BottomMargin = spacing });

        var editor = ui.Stack();
        var heading = ui.Label(ui.L("源码"), form.TextSize, true);
        heading.SetIncludeFontPadding(false);
        heading.SetPadding(0, 0, 0, 0);
        editor.AddView(heading, new LinearLayout.LayoutParams(-1, ui.Unit(20.4f)) { BottomMargin = ui.Unit(6) });
        source = new EffectScriptSourceInput(ui)
        {
            Id = Resource.Id.library_source,
            Text = preset.Text("source"),
            ContentDescription = ui.L("源码"),
            TextSize = 14,
            Gravity = GravityFlags.Top | GravityFlags.Start,
            InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagNoSuggestions,
            Background = ui.Background(ui.Inset, radius)
        };
        source.Typeface = Typeface.Monospace;
        source.SetTextColor(ui.Foreground);
        if (!this.editable)
        {
            source.KeyListener = null;
            source.ShowSoftInputOnFocus = false;
            source.SetTextIsSelectable(true);
        }
        editor.AddView(source, -1, ui.Unit(WorkbenchDesign.Metric("libraryEditorHeight")));
        var suggest = ui.Button("代码提示", ShowHints);
        suggest.Id = Resource.Id.library_show_completions;
        suggest.Visibility = this.editable ? ViewStates.Visible : ViewStates.Gone;
        suggest.SetMinimumHeight(ui.Unit(34.4f));
        editor.AddView(suggest, new LinearLayout.LayoutParams(-2, ui.Unit(34.4f)) { TopMargin = ui.Unit(6) });
        completions = ui.Stack();
        completionScroll = ui.Scroll(completions);
        completionScroll.Id = Resource.Id.library_completions;
        completionScroll.ImportantForAccessibility = ImportantForAccessibility.Yes;
        completionScroll.Visibility = ViewStates.Gone;
        completionScroll.Background = ui.Background(ui.Panel, radius);
        completionScroll.NestedScrollingEnabled = true;
        editor.AddView(completionScroll, -1, -2);

        preview = new(ui, directory, library, () => source.Text ?? "", () => source.IsComposing, Locate);
        var columns = ui.Stack();
        form.Rows.AddView(columns, -1, -2);
        columns.AddView(editor, -1, -2);
        columns.AddView(preview.View, -1, -2);
        WorkbenchWindow? layout = null;
        columns.LayoutChange += (_, _) => Adapt();
        Adapt();

        status = ui.Label("");
        status.Visibility = ViewStates.Gone;
        form.Rows.AddView(status, -1, -2);
        commit = ui.Button(copy ? "另存副本" : "保存", Save);
        commit.Id = Resource.Id.library_save;
        form.Header.AddView(commit, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        if (this.editable && preset is not null)
        {
            var remove = ui.Button("删除特效", () => ui.Confirm("移除个人特效？", () =>
                _ = Store(() => delete(preset.Text("id")))));
            form.Rows.AddView(remove, -1, -2);
        }
        name.TextChanged += (_, _) => UpdateSave();
        source.TextChanged += (_, _) =>
        {
            UpdateSave();
            if (!applying)
            {
                ClearCandidates();
                Analyze(this.editable);
            }
            preview.Update();
        };
        source.SelectionChanged += () =>
        {
            if (!applying && completionScroll.Visibility == ViewStates.Visible)
            {
                ClearCandidates();
                Analyze(true);
            }
        };
        source.CompositionFinished += () =>
        {
            Analyze(this.editable);
            preview.Update();
        };
        source.FocusChange += (_, args) =>
        {
            if (!args.HasFocus)
            {
                ClearCandidates();
                Analyze(false);
            }
        };
        form.CaptureClose(() => EffectLibraryPanel.RequestDraftClose(ui, form,
            (name.Text?.Trim() ?? "") != preset.Text("name") || (source.Text ?? "") != preset.Text("source")));
        UpdateSave();

        void Adapt()
        {
            var size = WorkbenchWindow.Read(ui.Activity);
            var useColumns = !size.Compact;
            if (layout == size)
            {
                return;
            }
            layout = size;
            columns.Orientation = useColumns ? Orientation.Horizontal : Orientation.Vertical;
            var editorHeight = size.Height - 2 * headerHeight - 3 * spacing;
            source.LayoutParameters = useColumns
                ? new LinearLayout.LayoutParams(-1, 0, 1)
                : new LinearLayout.LayoutParams(-1, ui.Unit(WorkbenchDesign.Metric("libraryEditorHeight")));
            editor.LayoutParameters = useColumns
                ? new LinearLayout.LayoutParams(0, editorHeight, 1) { RightMargin = spacing }
                : new LinearLayout.LayoutParams(-1, -2);
            preview.View.LayoutParameters = useColumns
                ? new LinearLayout.LayoutParams(0, -2, 1)
                : new LinearLayout.LayoutParams(-1, -2) { TopMargin = spacing };
        }
    }

    internal event Action? Closed;

    internal void Show()
    {
        form.Rows.RequestFocus();
        form.Show(parent);
        Analyze(false);
        preview.Update();
    }

    internal void PausePreview() => preview.Pause();

    private void ShowHints()
    {
        if (editable && !source.IsComposing)
        {
            source.RequestFocus();
            Analyze(true, explicitRequest: true);
        }
    }

    private void Analyze(bool completionsRequested, bool explicitRequest = false)
    {
        analysis?.Cancel();
        if (closed || source.IsComposing)
        {
            return;
        }
        var text = source.Text ?? "";
        var caret = source.SelectionStart;
        var includeTokens = highlightedText != text;
        var includeCompletions = completionsRequested && source.HasFocus && caret >= 0 &&
            caret == source.SelectionEnd && caret <= text.Length;
        if (!includeTokens && !includeCompletions)
        {
            return;
        }
        var request = new CancellationTokenSource();
        analysis = request;
        _ = AnalyzeAsync(text, includeCompletions ? caret : null, includeTokens, explicitRequest, request);
    }

    private async Task AnalyzeAsync(string text, int? caret, bool includeTokens, bool explicitRequest, CancellationTokenSource request)
    {
        try
        {
            await Task.Delay(explicitRequest ? 0 : 110, request.Token);
            if (closed || source.IsComposing || source.Text != text)
            {
                return;
            }
            var command = EngineJson.Bytes(new JsonObject
            {
                ["kind"] = "analyzeEffectScript",
                ["source"] = text,
                ["caret"] = caret.HasValue ? JsonValue.Create(caret.Value) : null,
                ["includeTokens"] = includeTokens,
                ["language"] = ui.IsChinese ? "zh" : "en"
            });
            var response = await Task.Run(() => EngineJson.Object(analysisEngine.Query(command)), request.Token);
            if (request.IsCancellationRequested || closed || source.IsComposing || source.Text != text)
            {
                return;
            }
            if (includeTokens)
            {
                ApplyHighlight(response.Rows("tokens"), text);
            }
            if (caret is { } index && source.HasFocus && source.SelectionStart == index && source.SelectionEnd == index)
            {
                candidateSource = text;
                candidateCaret = index;
                candidates = response.Rows("completions").ToArray();
                selectedCandidate = 0;
                DrawCandidates(explicitRequest);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (!closed && !request.IsCancellationRequested && explicitRequest)
            {
                ShowStatus(error.GetBaseException().Message);
            }
        }
        finally
        {
            if (ReferenceEquals(analysis, request))
            {
                analysis = null;
            }
            request.Dispose();
        }
    }

    private void ApplyHighlight(IEnumerable<JsonObject> tokens, string text)
    {
        if ((source.EditableText ?? source.TextFormatted as ISpannable) is not { } buffer)
        {
            return;
        }
        foreach (var span in syntaxSpans)
        {
            buffer.RemoveSpan(span);
            span.Dispose();
        }
        syntaxSpans.Clear();
        foreach (var token in tokens)
        {
            var start = (int)token.Number("start");
            var length = (int)token.Number("length");
            if (start >= 0 && length > 0 && length <= text.Length - start &&
                syntaxColors.TryGetValue(token.Text("kind"), out var color))
            {
                var span = new ForegroundColorSpan(color);
                buffer.SetSpan(span, start, start + length, SpanTypes.ExclusiveExclusive);
                syntaxSpans.Add(span);
            }
        }
        highlightedText = text;
    }

    private void DrawCandidates(bool explicitRequest = false)
    {
        completions.RemoveAllViews();
        if (candidates.Length == 0 && explicitRequest)
        {
            completions.AddView(ui.Label(ui.L("此处暂无代码提示")), -1, -2);
        }
        for (var index = 0; index < candidates.Length; index++)
        {
            var choice = candidates[index];
            var rowIndex = index;
            var label = choice.Text("label");
            var button = ui.Button(label, () => Accept(rowIndex), rowIndex == selectedCandidate);
            button.Text = choice.Text("hintText") is { Length: > 0 } hint ? $"{label}\n{hint}" : label;
            button.ContentDescription = button.Text;
            button.Gravity = GravityFlags.CenterVertical | GravityFlags.Start;
            button.Focusable = false;
            if (rowIndex == selectedCandidate)
            {
                button.Background = ui.Background(ui.Inset, WorkbenchDesign.Metric("libraryRadius"));
            }
            button.SetMinimumHeight(ui.Unit(49));
            completions.AddView(button, -1, -2);
        }
        completionScroll.Visibility = candidates.Length > 0 || explicitRequest ? ViewStates.Visible : ViewStates.Gone;
        var bounds = (LinearLayout.LayoutParams)completionScroll.LayoutParameters!;
        bounds.Height = ui.Unit(Math.Min(144, Math.Max(1, candidates.Length) * 49));
        completionScroll.LayoutParameters = bounds;
        completionScroll.Post(() => completionScroll.ScrollTo(0, Math.Max(0, ui.Unit(selectedCandidate * 49 - 49))));
    }

    private void ClearCandidates()
    {
        candidates = [];
        candidateSource = null;
        candidateCaret = -1;
        completionScroll.Visibility = ViewStates.Gone;
        completions.RemoveAllViews();
    }

    private void Accept(int index)
    {
        if (!editable || source.IsComposing || source.EditableText is not { } buffer || index >= candidates.Length ||
            source.Text != candidateSource || source.SelectionStart != candidateCaret || source.SelectionEnd != candidateCaret)
        {
            ClearCandidates();
            return;
        }
        var choice = candidates[index];
        var insertion = choice.Text("insertion");
        var start = (int)choice.Number("start");
        var length = (int)choice.Number("length");
        if (start < 0 || length < 0 || length > buffer.Length() - start)
        {
            return;
        }
        applying = true;
        try
        {
            using var replacement = new Java.Lang.String(insertion);
            buffer.Replace(start, start + length, replacement);
            source.SetSelection(start + insertion.Length);
            source.RequestFocus();
        }
        finally
        {
            applying = false;
        }
        ClearCandidates();
        Analyze(false);
    }

    private bool HandleKey(KeyEvent key)
    {
        if (key.Action == KeyEventActions.Up && handledKey == key.KeyCode)
        {
            handledKey = null;
            return true;
        }
        if (key.Action != KeyEventActions.Down || !source.HasFocus || source.IsComposing)
        {
            return false;
        }
        if (key.KeyCode == Keycode.Space && (key.IsCtrlPressed || key.IsMetaPressed))
        {
            ShowHints();
        }
        else if (key.KeyCode == Keycode.Escape && completionScroll.Visibility == ViewStates.Visible)
        {
            analysis?.Cancel();
            ClearCandidates();
        }
        else if (candidates.Length > 0 && key.KeyCode is Keycode.Enter or Keycode.Tab)
        {
            Accept(selectedCandidate);
        }
        else if (candidates.Length > 0 && key.KeyCode is Keycode.DpadUp or Keycode.DpadDown)
        {
            selectedCandidate = Math.Clamp(selectedCandidate + (key.KeyCode == Keycode.DpadUp ? -1 : 1), 0, candidates.Length - 1);
            DrawCandidates();
        }
        else
        {
            return false;
        }
        handledKey = key.KeyCode;
        return true;
    }

    private void Locate(int line, int column)
    {
        var text = source.Text ?? "";
        var start = 0;
        for (var row = 1; row < line; row++)
        {
            var newline = text.IndexOf('\n', start);
            if (newline < 0)
            {
                return;
            }
            start = newline + 1;
        }
        var end = text.IndexOf('\n', start);
        end = end < 0 ? text.Length : end;
        source.RequestFocus();
        source.SetSelection(Math.Clamp(start + Math.Max(0, column - 1), start, end));
    }

    private void Save()
    {
        if (busy)
        {
            return;
        }
        var title = name.Text?.Trim() ?? "";
        if (copy)
        {
            var allNames = library.Rows("effectPresets").Select(item => item.Text("name"))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var baseName = $"{title} {ui.L("副本")}";
            var suggested = baseName;
            for (var index = 2; allNames.Contains(suggested); index++)
            {
                suggested = $"{baseName} {index}";
            }
            ui.Prompt("副本名称", suggested, value => SaveAs(value.Trim()));
            return;
        }
        SaveAs(title);
    }

    private void SaveAs(string title)
    {
        if (title.Length == 0 || string.IsNullOrEmpty(source.Text))
        {
            ShowStatus(ui.L("请输入特效名称。"));
            return;
        }
        var request = new JsonObject { ["name"] = title, ["source"] = source.Text, ["copy"] = copy };
        if (editable && preset is not null)
        {
            request["presetId"] = preset.Text("id");
        }
        _ = Store(() => save(request));
    }

    private async Task Store(Func<Task> action)
    {
        if (busy)
        {
            return;
        }
        busy = true;
        form.SetCancelable(false);
        form.CloseButton.Enabled = false;
        UpdateSave();
        try
        {
            await action();
            form.Dismiss();
        }
        catch (Exception error)
        {
            if (!closed)
            {
                ShowStatus(error.GetBaseException().Message);
            }
        }
        finally
        {
            busy = false;
            if (!closed)
            {
                form.SetCancelable(true);
                form.CloseButton.Enabled = true;
                UpdateSave();
            }
        }
    }

    private void UpdateSave() =>
        commit.Enabled = !busy && !string.IsNullOrWhiteSpace(name.Text) && !string.IsNullOrEmpty(source.Text);

    private void ShowStatus(string message)
    {
        status.Text = ui.L(message);
        status.Visibility = ViewStates.Visible;
    }

    private void Dispose()
    {
        closed = true;
        analysis?.Cancel();
        preview.Dispose();
        foreach (var span in syntaxSpans)
        {
            (source.EditableText ?? source.TextFormatted as ISpannable)?.RemoveSpan(span);
            span.Dispose();
        }
        syntaxSpans.Clear();
        _ = Task.Run(analysisEngine.Dispose);
        Closed?.Invoke();
    }
}

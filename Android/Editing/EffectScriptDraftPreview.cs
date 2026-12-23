using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using AegiNext.Core.Effects;
using AegiNext.Mobile.Engine;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class EffectScriptDraftPreview : IDisposable
{
    private const int FRAMES_PER_SECOND = 24;
    private const int FRAME_WIDTH = 640;
    private const int FRAME_HEIGHT = 360;
    private const int SEEK_STEPS = 1000;
    private readonly WorkbenchUi ui;
    private readonly string directory;
    private readonly Func<string> source;
    private readonly Func<bool> composing;
    private readonly MobileEngineSession session = new();
    private readonly Lock preparationGate = new();
    private readonly Dictionary<string, string> overrides = new(StringComparer.Ordinal);
    private readonly Stopwatch playback = new();
    private readonly Handler main = new(Looper.MainLooper!);
    private readonly Action tick;
    private readonly EditText example;
    private readonly EditText durationField;
    private readonly TextView style;
    private readonly ImageView image;
    private readonly TextView play;
    private readonly Switch loop;
    private readonly SeekBar seek;
    private readonly TextView status;
    private readonly TextView locate;
    private readonly LinearLayout parameterList;
    private CancellationTokenSource? preparation;
    private Bitmap? visibleFrame;
    private JsonNode? parameterDescriptions;
    private string? selectedStyle;
    private string? scene;
    private int errorLine;
    private int errorColumn;
    private double duration = 1;
    private double time;
    private double playbackStart;
    private long desiredFrame;
    private bool resumingAfterSeek;
    private bool rendering;
    private bool playing;
    private bool disposed;

    internal EffectScriptDraftPreview(WorkbenchUi ui, string directory, JsonObject library, Func<string> source,
        Func<bool> composing, Action<int, int> locateDiagnostic)
    {
        this.ui = ui;
        this.directory = directory;
        this.source = source;
        this.composing = composing;
        tick = Tick;
        View = ui.Stack();
        View.Id = Resource.Id.library_preview;
        View.ImportantForAccessibility = ImportantForAccessibility.Yes;
        View.AddView(ui.Label(ui.L("预览"), 16, true));

        var settings = ui.Stack(true);
        var sampleText = ui.Stack();
        sampleText.AddView(ui.Label(ui.L("预览文字"), 14, true));
        example = Field("预览文字", ui.L("示例字幕"), InputTypes.ClassText);
        sampleText.AddView(example, -1, ui.Unit(44));
        settings.AddView(sampleText, new LinearLayout.LayoutParams(0, -2, 1) { RightMargin = ui.Unit(8) });
        var durationSettings = ui.Stack();
        durationSettings.AddView(ui.Label(ui.L("时长（秒）"), 14, true));
        durationField = Field("时长（秒）", "1", InputTypes.ClassNumber | InputTypes.NumberFlagDecimal);
        durationSettings.AddView(durationField, -1, ui.Unit(44));
        settings.AddView(durationSettings, ui.Unit(110), -2);
        View.AddView(settings, -1, -2);
        View.AddView(ui.Label(ui.L("预览样式"), 14, true));
        var presets = library.Rows("stylePresets").ToArray();
        style = ui.Button("默认样式", anchor =>
        {
            var choices = presets.Select(preset => new WorkbenchMenuItem(preset.Text("name"),
                () => SetStyle(preset.Text("id"), preset.Text("name")), selectedStyle == preset.Text("id")));
            ui.Menu(anchor, choices.Prepend(new WorkbenchMenuItem("默认样式", () => SetStyle(null, ui.L("默认样式")), selectedStyle == null)));
        });
        style.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        View.AddView(style, -1, -2);

        image = new EffectScriptPreviewImage(ui.Activity)
        {
            Id = Resource.Id.library_preview_frame,
            ContentDescription = ui.L("预览画面"),
            Background = ui.Background(Color.ParseColor("#404040"), WorkbenchDesign.Metric("libraryRadius")),
            ClipToOutline = true
        };
        image.SetScaleType(ImageView.ScaleType.FitCenter);
        View.AddView(image, -1, -2);

        play = ui.Button("播放", Toggle);
        play.Id = Resource.Id.library_preview_play;
        play.Enabled = false;
        loop = new Switch(ui.Activity) { Text = ui.L("循环"), Checked = true };
        loop.SetTextColor(ui.Foreground);
        View.AddView(new WorkbenchAdaptiveActions(ui, play, loop), -1, -2);
        seek = new SeekBar(ui.Activity)
        {
            Id = Resource.Id.library_preview_position,
            Max = SEEK_STEPS,
            ContentDescription = ui.L("预览位置"),
            Enabled = false
        };
        seek.ProgressChanged += (_, args) =>
        {
            if (args.FromUser)
            {
                Seek((double)args.Progress / SEEK_STEPS * duration);
            }
        };
        seek.StartTrackingTouch += (_, _) =>
        {
            resumingAfterSeek = playing;
            Pause();
        };
        seek.StopTrackingTouch += (_, _) =>
        {
            if (resumingAfterSeek)
            {
                Start();
            }
        };
        View.AddView(seek, -1, ui.Unit(40));

        status = ui.Label("");
        status.Visibility = ViewStates.Gone;
        View.AddView(status, -1, -2);
        locate = ui.Button("定位错误", () => locateDiagnostic(errorLine, errorColumn));
        locate.Visibility = ViewStates.Gone;
        View.AddView(locate, -1, -2);
        parameterList = ui.Stack();
        View.AddView(parameterList, -1, -2);
        example.TextChanged += (_, _) => Update();
        durationField.TextChanged += (_, _) => Update();
    }

    internal LinearLayout View { get; }

    private EditText Field(string label, string value, InputTypes type)
    {
        var field = new EditText(ui.Activity)
        {
            Text = value,
            TextSize = 15,
            Hint = ui.L(label),
            ContentDescription = ui.L(label),
            InputType = type
        };
        field.SetSingleLine();
        field.SetTextColor(ui.Foreground);
        return field;
    }

    private void SetStyle(string? id, string title)
    {
        selectedStyle = id;
        style.Text = title;
        style.ContentDescription = $"{ui.L("预览样式")} · {title}";
        Update();
    }

    internal void Update()
    {
        preparation?.Cancel();
        if (disposed || composing())
        {
            return;
        }
        var code = source();
        if (code.Length == 0)
        {
            Invalidate();
            SetDiagnostic("");
            SetParameters(null);
            ClearImage();
            return;
        }
        if ((!double.TryParse(durationField.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var seconds) &&
            !double.TryParse(durationField.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) ||
            !double.IsFinite(seconds) || seconds is < 0.001 or > 86_400)
        {
            Invalidate();
            SetDiagnostic(ui.L("时长须为 0.001 至 86400 秒。"));
            ClearImage();
            return;
        }
        var values = new JsonObject();
        foreach (var (key, value) in overrides)
        {
            values[key] = value;
        }
        var input = EngineJson.Bytes(new JsonObject
        {
            ["kind"] = "prepareEffectScriptPreview",
            ["directory"] = directory,
            ["source"] = code,
            ["text"] = example.Text ?? "",
            ["duration"] = EngineJson.Time(seconds),
            ["styleId"] = selectedStyle,
            ["parameters"] = values
        });
        var request = new CancellationTokenSource();
        preparation = request;
        Invalidate();
        SetDiagnostic("");
        _ = PrepareAsync(input, seconds, request);
    }

    private async Task PrepareAsync(byte[] request, double seconds, CancellationTokenSource work)
    {
        try
        {
            await Task.Delay(200, work.Token);
            if (disposed || composing())
            {
                return;
            }
            var value = await Task.Run(() =>
            {
                lock (preparationGate)
                {
                    work.Token.ThrowIfCancellationRequested();
                    return EngineJson.Object(session.Query(request));
                }
            }, work.Token);
            if (work.IsCancellationRequested || disposed)
            {
                return;
            }
            SetParameters(value["parameters"]);
            if (value["diagnostic"] is JsonObject diagnostic)
            {
                SetDiagnostic(diagnostic.Text("message"), (int)diagnostic.Number("line"), (int)diagnostic.Number("column", 1));
                ClearImage();
                return;
            }
            scene = value.Text("id");
            if (scene.Length == 0)
            {
                scene = null;
                ClearImage();
                return;
            }
            duration = seconds;
            play.Enabled = seek.Enabled = true;
            Seek(time);
        }
        catch (System.OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (!disposed && !work.IsCancellationRequested)
            {
                SetDiagnostic(error.GetBaseException().Message);
                ClearImage();
            }
        }
        finally
        {
            if (ReferenceEquals(preparation, work))
            {
                preparation = null;
            }
            work.Dispose();
        }
    }

    private void SetParameters(JsonNode? descriptions)
    {
        if (JsonNode.DeepEquals(parameterDescriptions, descriptions))
        {
            return;
        }
        parameterDescriptions = descriptions?.DeepClone();
        parameterList.RemoveAllViews();
        if (descriptions is not JsonArray parameters || parameters.Count == 0)
        {
            return;
        }
        var definitions = parameters.OfType<JsonObject>().ToArray();
        foreach (var name in overrides.Keys.Except(definitions.Select(value => value.Text("name")), StringComparer.Ordinal).ToArray())
        {
            overrides.Remove(name);
        }
        parameterList.AddView(ui.Label(ui.L("脚本参数"), 15, true));
        foreach (var value in definitions)
        {
            AddParameter(value);
        }
    }

    private void AddParameter(JsonObject parameter)
    {
        var name = parameter.Text("name");
        var title = parameter.Text("label", name);
        var kind = parameter.Text("kind");
        var value = overrides.GetValueOrDefault(name, parameter.Text("defaultValue"));
        var options = parameter.Rows("options").ToArray();
        var suggestions = parameter.Rows("suggestions").ToArray();
        parameterList.AddView(ui.Label(title, 14, true));
        if (options.Length > 0)
        {
            var control = ui.Button(title, anchor => ui.Menu(anchor, options.Select(option => new WorkbenchMenuItem(option.Text("label"), () =>
            {
                ((TextView)anchor).Text = option.Text("label");
                value = option.Text("value");
                SetOverride(value);
            }, option.Text("value") == value))));
            control.Text = options.FirstOrDefault(option => option.Text("value") == value).Text("label", DisplayParameter(kind, value));
            control.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
            parameterList.AddView(control, -1, -2);
        }
        else if (kind == "boolean" && suggestions.Length == 0)
        {
            var check = new CheckBox(ui.Activity) { Text = title, Checked = value == "true" };
            check.SetTextColor(ui.Foreground);
            check.CheckedChange += (_, args) => SetOverride(args.IsChecked ? "true" : "false");
            parameterList.AddView(check, -1, -2);
        }
        else
        {
            var display = DisplayParameter(kind, value);
            var field = Field(title, display, InputTypes.ClassText | InputTypes.TextFlagNoSuggestions);
            field.TextChanged += ParameterChanged;
            parameterList.AddView(field, -1, ui.Unit(44));
            if (suggestions.Length > 0)
            {
                parameterList.AddView(ui.Button("建议值", anchor => ui.Menu(anchor, suggestions.Select(option =>
                    new WorkbenchMenuItem(option.Text("label"), () => SelectSuggestion(option),
                        option.Text("value") == overrides.GetValueOrDefault(name, value))))), -1, -2);
            }

            void ParameterChanged(object? sender, TextChangedEventArgs args)
            {
                var text = field.Text ?? "";
                var literal = kind == "string" ? JsonSerializer.Serialize(text) : text;
                SetOverride(text == display ? value : literal);
            }

            void SelectSuggestion(JsonObject option)
            {
                value = option.Text("value");
                display = DisplayParameter(kind, value);
                field.TextChanged -= ParameterChanged;
                field.Text = display;
                field.TextChanged += ParameterChanged;
                SetOverride(value);
            }
        }

        void SetOverride(string literal)
        {
            overrides[name] = literal;
            Update();
        }
    }

    private static string DisplayParameter(string kind, string literal)
    {
        if (kind == "string")
        {
            return ReadString(literal);
        }
        if (kind != "duration" || !literal.Contains('/'))
        {
            return literal;
        }
        try
        {
            var parameter = EffectScriptParameterValue.Parse(literal);
            if (parameter.Kind == EffectScriptParameterKind.DURATION)
            {
                var time = parameter.Duration;
                var seconds = (decimal)time.Numerator / time.Denominator;
                return seconds.ToString("0.##################", CultureInfo.InvariantCulture) + "s";
            }
        }
        catch (EffectScriptException)
        {
            return literal;
        }
        return literal;
    }

    private static string ReadString(string literal)
    {
        try
        {
            return JsonSerializer.Deserialize<string>(literal) ?? "";
        }
        catch (JsonException)
        {
            return literal;
        }
    }

    private void Invalidate()
    {
        Pause();
        scene = null;
        desiredFrame++;
        play.Enabled = seek.Enabled = false;
    }

    private void Toggle()
    {
        if (playing)
        {
            Pause();
        }
        else
        {
            if (time >= LastFrame())
            {
                Seek(0);
            }
            Start();
        }
    }

    private void Start()
    {
        if (disposed || playing || scene is null)
        {
            return;
        }
        playing = true;
        playbackStart = time;
        playback.Restart();
        play.Text = play.ContentDescription = ui.L("暂停");
        Tick();
    }

    internal void Pause()
    {
        if (!playing)
        {
            return;
        }
        playing = false;
        playback.Stop();
        main.RemoveCallbacks(tick);
        play.Text = play.ContentDescription = ui.L("播放");
    }

    private void Tick()
    {
        if (!playing || scene is null)
        {
            return;
        }
        var position = playbackStart + playback.Elapsed.TotalSeconds;
        if (position >= duration && !loop.Checked)
        {
            Present(LastFrame());
            Pause();
            return;
        }
        Present(position % duration);
        main.PostDelayed(tick, 1000 / FRAMES_PER_SECOND);
    }

    private void Seek(double position)
    {
        Present(position);
        if (playing)
        {
            playbackStart = time;
            playback.Restart();
        }
    }

    private double LastFrame() => Math.Max(0, Math.Ceiling(duration * FRAMES_PER_SECOND) - 1) / FRAMES_PER_SECOND;

    private void Present(double value)
    {
        time = Math.Clamp(Math.Floor(value * FRAMES_PER_SECOND) / FRAMES_PER_SECOND, 0, LastFrame());
        seek.Progress = (int)Math.Round(time / duration * SEEK_STEPS);
        if (!disposed && scene is not null)
        {
            desiredFrame++;
            if (!rendering)
            {
                _ = RenderFrames();
            }
        }
    }

    private async Task RenderFrames()
    {
        rendering = true;
        try
        {
            while (!disposed && scene is { } id)
            {
                var generation = desiredFrame;
                var request = EngineJson.Bytes(new JsonObject
                {
                    ["kind"] = "effectScriptPreview",
                    ["id"] = id,
                    ["time"] = EngineJson.Time(time),
                    ["previewWidth"] = FRAME_WIDTH,
                    ["previewHeight"] = FRAME_HEIGHT
                });
                Bitmap frame;
                try
                {
                    frame = await Task.Run(() => RenderFrame(request));
                }
                catch (Exception error)
                {
                    if (!disposed && scene == id)
                    {
                        Invalidate();
                        SetDiagnostic(error.GetBaseException().Message);
                        ClearImage();
                    }
                    continue;
                }
                if (disposed || scene != id)
                {
                    frame.Dispose();
                }
                else
                {
                    image.SetImageBitmap(frame);
                    visibleFrame?.Dispose();
                    visibleFrame = frame;
                }
                if (generation == desiredFrame)
                {
                    break;
                }
            }
        }
        finally
        {
            rendering = false;
        }
    }

    private Bitmap RenderFrame(byte[] request)
    {
        var frame = Bitmap.CreateBitmap(FRAME_WIDTH, FRAME_HEIGHT, Bitmap.Config.Argb8888!)!;
        try
        {
            session.ReadRenderedPixels(request, OverlayBitmap.CopyPixels, frame);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    private void SetDiagnostic(string message, int line = 0, int column = 1)
    {
        errorLine = line;
        errorColumn = column;
        status.Text = ui.L(message);
        status.Visibility = message.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
        locate.Visibility = line > 0 ? ViewStates.Visible : ViewStates.Gone;
    }

    private void ClearImage()
    {
        image.SetImageDrawable(null);
        visibleFrame?.Dispose();
        visibleFrame = null;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        Pause();
        disposed = true;
        preparation?.Cancel();
        main.Dispose();
        ClearImage();
        _ = Task.Run(session.Dispose);
    }
}

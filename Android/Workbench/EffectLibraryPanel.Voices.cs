using Android.Media;
using Android.Widget;
using System.Text.Json.Nodes;
using AegiNext.Speech;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class EffectLibraryPanel
{
    private JsonObject voices = new();
    private readonly HashSet<string> selectedSamples = [];
    private readonly HashSet<string> selectedModels = [];
    private string? expandedVoice;
    private MediaPlayer? samplePlayer;
    private string? auditionStage;

    private JsonObject VoiceOptions(string? action = null, string? id = null) => new()
    {
        ["root"] = ui.Activity.FilesDir!.AbsolutePath,
        ["action"] = action,
        ["id"] = id
    };

    private async Task VoiceOperation(Func<Task>? work = null)
    {
        if (busy || disposed)
        {
            return;
        }
        notice = null;
        SetBusy(form, true);
        Render();
        try
        {
            if (work is not null)
            {
                await work();
                library = await QueryAsync("effectLibrary");
            }
            voices = await QueryAsync("voices", VoiceOptions());
            var current = voices.Rows("voices").FirstOrDefault(item => item.Text("id") == expandedVoice);
            selectedSamples.IntersectWith(current.Rows("samples").Select(item => item.Text("hash")));
            selectedModels.IntersectWith(current.Rows("models").Select(item => item.Text("id")));
        }
        catch (Exception error)
        {
            notice = ui.L(error.GetBaseException().Message);
        }
        finally
        {
            SetBusy(form, false);
            Render();
        }
    }

    private void VoiceEdit(string action, string? id = null, string? key = null, string? value = null)
    {
        var request = VoiceOptions(action, id);
        if (key is not null)
        {
            request[key] = value;
        }
        if (action == "train")
        {
            var preferences = ui.Activity.GetSharedPreferences("speech", global::Android.Content.FileCreationMode.Private)!;
            if (preferences.GetString("speakers", "auto") is not ("auto" or "cpu"))
            {
                ui.Error("当前说话人运行库仅支持 CPU。");
                return;
            }
            request["hashes"] = WorkbenchData.List(selectedSamples);
        }
        _ = VoiceOperation(() => CommandAsync("voiceLibrary", request));
    }

    private void AddVoices()
    {
        var actions = ui.Stack(true);
        AddAction(actions, "新建角色", () => ui.Prompt("角色名称", "", name => VoiceEdit("create", null, "name", name)),
            Resource.Id.library_voice_create);
        var import = ui.Button("导入声库", () =>
        {
            page = "transfer";
            if (review is null)
            {
                BeginImport();
            }
            Render();
        });
        import.Enabled = !busy;
        import.TextSize = 15;
        import.SetMinimumWidth(ui.Unit(WorkbenchDesign.Metric("libraryActionWidth")));
        actions.AddView(import, new LinearLayout.LayoutParams(-2, -2) { LeftMargin = ui.Unit(8) });
        body.AddView(actions);
        if (busy)
        {
            AddLoadingRows();
            return;
        }
        if (!voices.Rows("voices").Any())
        {
            AddStatus(body, ui.L("暂无角色"));
        }
        foreach (var role in voices.Rows("voices"))
        {
            var id = role.Text("id");
            var card = ui.Stack();
            card.SetPadding(Spacing, Spacing, Spacing, Spacing);
            card.Background = ui.Background(ui.Panel, Radius);
            var header = ui.Stack(true);
            header.SetGravity(global::Android.Views.GravityFlags.CenterVertical);
            var dot = ui.Label("●", 19);
            dot.SetTextColor(WorkbenchUi.FromCss(role.Text("color"), "#6C9BDD"));
            header.AddView(dot);
            var title = ui.Button(role.Text("name"), () =>
            {
                StopVoice();
                expandedVoice = expandedVoice == id ? null : id;
                selectedSamples.Clear();
                selectedModels.Clear();
                Render();
            }, expandedVoice == id);
            title.ContentDescription = role.Text("name");
            header.AddView(title, WorkbenchUi.Grow(true));
            header.AddView(ui.Label($"{role.Rows("samples").Count()} / {role.Rows("models").Count()}"));
            header.AddView(ui.Button("⋯", anchor => ui.Menu(anchor, new WorkbenchMenuItem[]
            {
                new(ui.L("重命名"), () => ui.Prompt("角色名称", role.Text("name"), name => VoiceEdit("rename", id, "name", name))),
                new(ui.L("颜色"), Children: () => SpeakerVoiceTraining.SpeakerColors.Select(color =>
                    new WorkbenchMenuItem(color, () => VoiceEdit("color", id, "color", color), color == role.Text("color")))),
                new(ui.L("删除角色"), () => ui.Confirm("删除角色", () => VoiceEdit("delete", id)), Destructive: true)
            })));
            card.AddView(header);
            if (expandedVoice == id)
            {
                AddVoiceDetails(card, role);
            }
            body.AddView(card, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = Spacing });
        }
    }

    private void AddVoiceDetails(LinearLayout card, JsonObject role)
    {
        var id = role.Text("id");
        var guid = Guid.Parse(id);
        var add = ui.Button("添加声样", anchor => ui.Menu(anchor, new WorkbenchMenuItem[]
        {
            new(ui.L("从文件添加"), () => ui.Host.PickVoiceSample(guid)),
            new(ui.L("从播放选区添加"), ui.Host.TimelineSelection is null ? null :
                () => _ = VoiceOperation(() => ui.Host.RegisterVoiceSelection(guid, lifetime.Token)))
        }));
        add.Id = Resource.Id.library_voice_sample;
        card.AddView(add);
        AddStatus(card, ui.L("声样时长须大于 3 秒且不超过 30 秒。"));
        var train = ui.Button("训练所选声样", () => VoiceEdit("train", id));
        train.Id = Resource.Id.library_voice_train;
        foreach (var sample in role.Rows("samples"))
        {
            var hash = sample.Text("hash");
            var row = ui.Stack(true);
            var caption = sample.Text("fileName", hash[..10]);
            if (sample["start"] is not null && sample["end"] is not null)
            {
                var source = ui.L(sample.Text("source") == "utterance" ? "独讲候选" : "播放选区");
                caption += $"\n{source} {sample.Number("start"):0.000}–{sample.Number("end"):0.000} s";
            }
            var box = VoiceCheck(hash, selectedSamples, caption);
            box.CheckedChange += (_, _) => UpdateTraining();
            row.AddView(box, WorkbenchUi.Grow(true));
            row.AddView(ui.Label($"{sample.Number("duration"):0.0} s"));
            row.AddView(ui.Button("试听", () => _ = AuditionVoice(id, hash)));
            row.AddView(ui.Button("删除", () => ui.Confirm("删除声样", () => VoiceEdit("deleteSample", id, "hash", hash))));
            card.AddView(row);
            var peaks = sample["peaks"]!.AsArray().Select(node => node!.GetValue<float>()).ToArray();
            card.AddView(new VoiceWaveform(ui, peaks), -1, ui.Unit(24));
        }
        card.AddView(ui.Label(ui.L("声纹模型"), 16, true));
        AddStatus(card, voices.Text("extractor", ui.L("请先安装并选用声纹提取器。")));
        foreach (var model in role.Rows("models"))
        {
            var key = model.Text("id");
            var row = ui.Stack(true);
            var active = model.Flag("active");
            var caption = $"v{model.Text("version")} · {model.Text("extractor")}\n{ui.L("声样")} {model.Text("count")}";
            if (model["consistency"] is not null)
            {
                caption += $" · {ui.L("一致性")} {model.Number("consistency"):P1}";
            }
            row.AddView(VoiceCheck(key, selectedModels, caption), WorkbenchUi.Grow(true));
            var apply = ui.Button(active ? "取消应用" : "应用", () => VoiceEdit("applyModel", id, "modelId", active ? null : key), active);
            apply.Enabled = active || model.Flag("compatible");
            row.AddView(apply);
            row.AddView(ui.Button("删除", () => ui.Confirm("删除模型", () => VoiceEdit("deleteModel", id, "modelId", key))));
            card.AddView(row);
            if (!model.Flag("compatible"))
            {
                AddStatus(card, ui.L("提取器不兼容"));
            }
        }
        UpdateTraining();
        var export = ui.Button("导出所选", anchor => ui.Menu(anchor, new WorkbenchMenuItem[]
        {
            new(".aegivoice", () => _ = ExportVoice(id, "AegiNext.aegivoice")),
            new(".aegilibrary", () => _ = ExportVoice(id, EXPORT_NAME))
        }));
        export.Id = Resource.Id.library_voice_export;
        card.AddView(new WorkbenchAdaptiveActions(ui, train, export), -1, -2);

        void UpdateTraining()
        {
            train.Enabled = selectedSamples.Count > 0 && voices["extractor"] is not null &&
                role.Rows("samples").All(item => !selectedSamples.Contains(item.Text("hash")) || item.Flag("eligible"));
        }
    }

    private CheckBox VoiceCheck(string key, HashSet<string> selected, string title)
    {
        var box = new CheckBox(ui.Activity) { Checked = selected.Contains(key), Text = title };
        box.SetTextColor(form.Foreground);
        box.CheckedChange += (_, args) =>
        {
            if (args.IsChecked)
            {
                selected.Add(key);
            }
            else
            {
                selected.Remove(key);
            }
        };
        return box;
    }

    internal Task AddVoiceFile(Uri file, string id) => VoiceOperation(async () =>
    {
        var stage = NewStage();
        var token = lifetime.Token;
        try
        {
            var path = Path.Combine(stage, "sample");
            var pcm = Path.Combine(stage, "sample.f32");
            await documents.CopyToStage(file, path, token);
            await Task.Run(() =>
            {
                var streams = MediaStreams.Inspect(path);
                var audio = streams.FirstOrDefault(item => !item.Video) ?? throw new InvalidDataException("所选音轨没有可用的采样。");
                var length = Math.Min(30, audio.DurationUs > 0 ? audio.DurationUs / 1e6 : MediaStreams.ContainerDuration(path, streams));
                var decoded = Path.Combine(stage, "source.f32");
                AudioAnalysis.Decode(path, audio.Index, decoded, AudioPcmFile.WaveSamples(length), _ => { }, token);
                AudioPcmFile.WriteTimingInput(decoded, pcm, AudioPcmFile.TimingSamples(length), _ => { }, token);
            }, token);
            var request = VoiceOptions("addSample", id);
            request["path"] = pcm;
            request["source"] = "file";
            request["fileName"] = documents.Name(file);
            await CommandAsync("voiceLibrary", request);
        }
        finally
        {
            DeleteStage(stage);
        }
    });

    private void StopVoice()
    {
        samplePlayer?.Release();
        samplePlayer?.Dispose();
        samplePlayer = null;
        DeleteStage(auditionStage);
        auditionStage = null;
    }

    private async Task AuditionVoice(string id, string hash)
    {
        StopVoice();
        var stage = NewStage();
        auditionStage = stage;
        try
        {
            var request = VoiceOptions("audition", id);
            var path = Path.Combine(stage, "sample.wav");
            request["hash"] = hash;
            request["path"] = path;
            await CommandAsync("voiceLibrary", request);
            if (disposed || auditionStage != stage)
            {
                return;
            }
            var player = new MediaPlayer();
            samplePlayer = player;
            player.SetDataSource(path);
            player.Prepared += (_, _) =>
            {
                if (player == samplePlayer)
                {
                    player.Start();
                }
            };
            player.Completion += (_, _) =>
            {
                if (player == samplePlayer)
                {
                    StopVoice();
                }
            };
            player.PrepareAsync();
        }
        catch (Exception error)
        {
            if (!disposed && stage == auditionStage)
            {
                StopVoice();
                ui.Error(error.GetBaseException().Message);
            }
        }
    }

    private async Task ExportVoice(string id, string name)
    {
        if (busy || disposed)
        {
            return;
        }
        var stage = NewStage();
        SetBusy(form, true);
        try
        {
            var request = VoiceOptions("export", id);
            request["hashes"] = WorkbenchData.List(selectedSamples);
            request["modelIds"] = WorkbenchData.List(selectedModels);
            var path = Path.Combine(stage, name);
            request["path"] = path;
            await CommandAsync("voiceLibrary", request);
            if (disposed)
            {
                DeleteStage(stage);
                return;
            }
            exportPath = path;
            pick(path);
        }
        catch (Exception error)
        {
            DeleteStage(stage);
            exportPath = null;
            ui.Error(error.GetBaseException().Message);
        }
        finally
        {
            SetBusy(form, false);
        }
    }
}

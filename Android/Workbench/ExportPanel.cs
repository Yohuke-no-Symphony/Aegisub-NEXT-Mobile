using Android.Text;
using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class ExportPanel(WorkbenchUi ui)
{
    private static readonly string[] Formats = ["ass", "srt", "lrc", "enhancedLrc"];
    private IWorkbenchHost Host => ui.Host;

    internal void Show(bool video)
    {
        var form = new WorkbenchForm(ui, "导出", "export");
        var subtitleTracks = Host.State.Rows("tracks").ToArray();
        var sceneTracks = Host.State.Rows("sceneTracks").ToArray();
        var tracks = sceneTracks.Length == 0 ? subtitleTracks : sceneTracks;
        var visible = (Host.State["visibleTrackIds"] as JsonArray)?.Select(value => value!.ToString()).ToHashSet();
        var burned = tracks.Select(track => track.Text("id")).Where(id => visible?.Contains(id) ?? true).ToHashSet();
        JsonObject[]? presets = null;
        var resource = Host.State.Text("exportResource");
        var recoveryResource = Host.State.Text("exportRecoveryResource");
        var project = Host.State.Text("id");
        var formatIndex = 0;
        var trackIndex = 0;
        var presetIndex = 0;
        JsonObject? draft = null;
        Action? renderJob = null;
        Action? clearReview = null;
        void UpdateJob() => renderJob?.Invoke();

        void Render()
        {
            renderJob = null;
            form.Rows.RemoveAllViews();
            var types = ui.Stack(true);
            var subtitles = ui.Button("字幕", () => ChangeMode(false), !video);
            var movie = ui.Button("视频压制", () => ChangeMode(true), video);
            subtitles.Selected = !video;
            movie.Selected = video;
            types.SetPadding(ui.Unit(2), ui.Unit(2), ui.Unit(2), ui.Unit(2));
            types.Background = ui.Background(WorkbenchDesign.Color("formControl", ui.Dark), 18);
            foreach (var segment in new[] { subtitles, movie })
            {
                segment.SetMinimumHeight(ui.Unit(28));
                segment.TextSize = 13;
                segment.SetTextColor(form.Foreground);
                if (segment.Selected)
                {
                    segment.Background = ui.Background(form.Card, 16);
                }
            }
            types.AddView(subtitles, new LinearLayout.LayoutParams(0, -2, 1));
            types.AddView(movie, new LinearLayout.LayoutParams(0, -2, 1));
            var card = form.Section();
            card.AddView(types, new LinearLayout.LayoutParams(-1, ui.Unit(32))
            {
                TopMargin = ui.Unit(15), BottomMargin = ui.Unit(14), LeftMargin = form.HorizontalInset, RightMargin = form.HorizontalInset
            });
            if (video)
            {
                Video();
            }
            else
            {
                Subtitles();
            }
        }

        void ChangeMode(bool next)
        {
            if (next != video)
            {
                clearReview?.Invoke();
                video = next;
                Render();
            }
        }

        void Subtitles()
        {
            var section = form.Section("字幕文件");
            var format = BurnInOptionsForm.AddPicker(ui, form, section, "格式", ["ASS", "SRT", "LRC", "增强 LRC"]);
            var track = BurnInOptionsForm.AddPicker(ui, form, section, "轨道", new[] { "全部轨道" }
                .Concat(subtitleTracks.Select(row => row.Text("name"))).ToArray());
            format.SetSelection(formatIndex);
            track.SetSelection(trackIndex);
            View export = null!;
            export = form.LabeledAction("导出字幕文件", Export, "export");
            void Export()
            {
                var options = new JsonObject { ["kind"] = "prepareSubtitleExport", ["format"] = Formats[formatIndex] };
                if (trackIndex > 0)
                {
                    options["trackId"] = subtitleTracks[trackIndex - 1].Text("id");
                }
                var review = Host.Query(options);
                var messages = review.Rows("diagnostics").Select(row => row.Text("message")).ToArray();
                void Save() => Host.Perform("saveSubtitleExport", new() { ["format"] = Formats[formatIndex], ["text"] = review["text"]?.DeepClone() });
                if (messages.Length == 0)
                {
                    Save();
                    return;
                }
                var diagnostics = form.Section("转换诊断");
                var heading = form.Rows.GetChildAt(form.Rows.ChildCount - 2);
                void Clear()
                {
                    form.Rows.RemoveView(diagnostics);
                    form.Rows.RemoveView(heading);
                    export.Visibility = ViewStates.Visible;
                    clearReview = null;
                    Host.Changed -= Clear;
                }
                clearReview = Clear;
                Host.Changed += Clear;
                export.Visibility = ViewStates.Gone;
                foreach (var message in messages)
                {
                    var label = form.FieldLabel(message);
                    label.SetPaddingRelative(form.HorizontalInset, ui.Unit(8), form.HorizontalInset, ui.Unit(8));
                    form.AddRow(diagnostics, label);
                }
                form.AddRow(diagnostics, form.ActionRow("继续导出", () => { Clear(); Save(); }));
                form.AddRow(diagnostics, form.ActionRow("取消", Clear));
            }
            export.Enabled = subtitleTracks.Length > 0;
            form.AddRow(section, export);
            format.ItemSelected += (_, e) =>
            {
                if (formatIndex != e.Position)
                {
                    clearReview?.Invoke();
                }
                formatIndex = e.Position;
            };
            track.ItemSelected += (_, e) =>
            {
                if (trackIndex != e.Position)
                {
                    clearReview?.Invoke();
                }
                trackIndex = e.Position;
            };
        }

        void Video()
        {
            presets ??= Host.VideoPresets().OfType<JsonObject>().ToArray();
            var source = form.Section("媒体");
            AddMediaInfo(source, "源文件", Host.State.Text("mediaDisplayName", ui.L("未连接")));
            AddMediaInfo(source, "容器", "MP4");
            AddMediaInfo(source, "编码", "H.264／AAC · SDR");
            var output = form.Section("输出");
            var preset = presets.Length == 0 ? null : BurnInOptionsForm.AddPicker(ui, form, output, "压制预设",
                new[] { "自定义" }.Concat(presets.Select(row => row.Text("name"))).ToArray());
            var options = new BurnInOptionsForm(ui, form, output);
            options.Load(draft ?? (presetIndex > 0 ? presets[presetIndex - 1] : null));
            preset?.SetSelection(presetIndex);
            var tracksSection = form.Section("烧录轨道");
            foreach (var row in tracks)
            {
                var id = row.Text("id");
                var toggle = new Switch(ui.Activity)
                {
                    Text = row.Text("name"),
                    TextSize = form.TextSize,
                    Checked = burned.Contains(id)
                };
                toggle.SetTextColor(form.Foreground);
                toggle.SetPaddingRelative(form.HorizontalInset, 0, form.HorizontalInset, 0);
                toggle.CheckedChange += (_, e) =>
                {
                    if (e.IsChecked)
                    {
                        burned.Add(id);
                    }
                    else
                    {
                        burned.Remove(id);
                    }
                };
                form.AddRow(tracksSection, toggle);
            }
            var jobSection = form.Section();
            var button = ui.Identify(form.ActionRow("开始压制", () =>
            {
                if (options.Read() is { } outputOptions)
                {
                    Host.Perform("exportVideo", new() { ["ids"] = WorkbenchData.List(burned), ["videoPreset"] = outputOptions });
                }
            }), "export_video_start");
            var progress = new ProgressBar(ui.Activity, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 1000 };
            var status = form.FieldLabel("");
            status.SetPaddingRelative(form.HorizontalInset, ui.Unit(8), form.HorizontalInset, ui.Unit(8));
            var active = form.ActionRow("取消压制", () =>
            {
                if (VideoJob() is { } current)
                {
                    PerformJob("taskCancel", current);
                }
            });
            var share = form.ActionRow("存储或分享影片", () =>
            {
                if (VideoJob() is { } current)
                {
                    PerformJob("taskShare", current);
                }
            });
            foreach (var view in new View[] { button, progress, status, active, share })
            {
                jobSection.AddView(view, -1, -2);
            }
            renderJob = () =>
            {
                var current = VideoJob();
                var state = current.Text("state");
                var running = IsActive(state);
                progress.Visibility = active.Visibility = running ? ViewStates.Visible : ViewStates.Gone;
                active.Enabled = state != "cancelling";
                progress.Indeterminate = state == "preparing";
                progress.Progress = (int)Math.Clamp(current.Number("progress") * 1000, 0, 1000);
                share.Visibility = current.Flag("outputAvailable") ? ViewStates.Visible : ViewStates.Gone;
                status.Text = state == "preparing" ? ui.L("正在准备压制") : current.Text("message");
                status.Visibility = string.IsNullOrEmpty(status.Text) ? ViewStates.Gone : ViewStates.Visible;
                button.Visibility = running ? ViewStates.Gone : ViewStates.Visible;
                button.Enabled = Host.State.Flag("canExportVideo") && options.Read() is not null;
            };
            if (preset is not null)
            {
                preset.ItemSelected += (_, e) =>
                {
                    if (presetIndex != e.Position)
                    {
                        presetIndex = e.Position;
                        draft = null;
                        options.Load(presetIndex > 0 ? presets[presetIndex - 1] : null);
                    }
                };
            }
            options.Changed += () =>
            {
                draft = options.Read();
                UpdateJob();
            };
            UpdateJob();
        }

        void AddMediaInfo(LinearLayout section, string label, string value)
        {
            var row = form.FieldRow();
            row.AddView(form.FieldLabel(ui.L(label)), -2, -2);
            var detail = form.FieldLabel(value);
            detail.SetTextColor(form.Label);
            detail.Gravity = GravityFlags.End | GravityFlags.CenterVertical;
            detail.SetSingleLine(true);
            detail.Ellipsize = TextUtils.TruncateAt.Middle;
            row.AddView(detail, new LinearLayout.LayoutParams(0, -2, 1) { MarginStart = ui.Unit(12) });
            form.AddRow(section, row);
        }

        JsonObject? VideoJob()
        {
            var matching = Host.Tasks.OfType<JsonObject>().Where(row => row.Text("kind") == "video" &&
                VideoJobStore.MatchesProject(row, resource, recoveryResource, project)).ToArray();
            return matching.FirstOrDefault(row => IsActive(row.Text("state"))) ?? matching.FirstOrDefault();
        }

        form.Closed += () => { clearReview?.Invoke(); Host.Changed -= UpdateJob; };
        Host.Changed += UpdateJob;
        Render();
        form.Show();
    }

    internal static bool IsActive(string state) => VideoJobStore.IsActive(state);

    private void PerformJob(string action, JsonObject job) => Host.Perform(action, new() { ["id"] = job.Text("id") });
}

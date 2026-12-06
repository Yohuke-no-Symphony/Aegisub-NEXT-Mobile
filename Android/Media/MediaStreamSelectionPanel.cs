using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class MediaStreamSelectionPanel(WorkbenchUi ui)
{
    internal async Task Show(string name, string? issue, IReadOnlyList<MediaStreamInfo> streams, int? initialVideo, int? initialAudio,
        Func<int?, int?, Task> connect, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var form = new WorkbenchForm(ui, "选择媒体流", close: "取消");
        var source = form.Section();
        form.AddRow(source, ui.Label(name, 15, true));
        if (issue is not null)
        {
            form.AddRow(source, ui.Label(issue));
        }
        var video = streams.Where(stream => stream.Video).ToArray();
        var audio = streams.Where(stream => !stream.Video).ToArray();
        var videoPicker = Picker("视频流", video, initialVideo);
        var audioPicker = Picker("音频流", audio, initialAudio);
        var detail = ui.Label("");
        detail.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
        form.Rows.AddView(detail);
        var progress = new ProgressBar(ui.Activity) { Visibility = ViewStates.Gone };
        form.Rows.AddView(progress, ui.Unit(30), ui.Unit(30));
        var connecting = false;
        TextView confirmation = null!;
        confirmation = ui.Identify(ui.Button("连接", Connect), "media_relink_confirm");
        confirmation.SetTextColor(ui.Accent);
        form.Header.AddView(confirmation, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        videoPicker.ItemSelected += (_, _) => Update();
        audioPicker.ItemSelected += (_, _) => Update();
        form.Closed += () => completion.TrySetResult();
        Update();
        form.Show();
        using var registration = token.Register(() => ui.Activity.RunOnUiThread(form.Dismiss));
        await completion.Task;

        Spinner Picker(string name, MediaStreamInfo[] options, int? initial)
        {
            var picker = BurnInOptionsForm.AddPicker(ui, form, source, name, new[] { "无" }.Concat(options.Select(Label)).ToArray());
            picker.SetSelection(Array.FindIndex(options, item => item.Index == initial) + 1);
            return picker;
        }

        string Label(MediaStreamInfo item)
        {
            var stream = ui.L("流 %lld").Replace("%lld", item.Index.ToString(System.Globalization.CultureInfo.CurrentCulture), StringComparison.Ordinal);
            return item.Language.Length == 0 ? stream : stream + " · " + item.Language;
        }

        void Update()
        {
            confirmation.Enabled = !connecting && (videoPicker.SelectedItemPosition > 0 || audioPicker.SelectedItemPosition > 0);
            form.CloseButton.Enabled = videoPicker.Enabled = audioPicker.Enabled = !connecting;
            form.SetCancelable(!connecting);
            progress.Visibility = connecting ? ViewStates.Visible : ViewStates.Gone;
        }

        async void Connect()
        {
            var selectedVideo = videoPicker.SelectedItemPosition;
            var selectedAudio = audioPicker.SelectedItemPosition;
            connecting = true;
            detail.Text = "";
            Update();
            try
            {
                await connect(selectedVideo > 0 ? video[selectedVideo - 1].Index : null, selectedAudio > 0 ? audio[selectedAudio - 1].Index : null);
                form.Dismiss();
            }
            catch (OperationCanceledException)
            {
                form.Dismiss();
            }
            catch (Exception error)
            {
                detail.Text = ui.L(error.Message);
            }
            finally
            {
                connecting = false;
                Update();
            }
        }
    }
}

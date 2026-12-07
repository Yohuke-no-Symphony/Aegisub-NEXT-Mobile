using Android.Views;
using Android.Widget;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchToolbar(WorkbenchScreen screen)
{
    private WorkbenchUi Ui => screen.Ui;
    private IWorkbenchHost Host => screen.Host;
    private void Export(bool video) => new ExportPanel(Ui).Show(video);

    private void Tasks() => new TaskCenterPanel(Ui).Show();

    private void OpenEffectLibrary() => Host.Perform("effectLibrary");

    private void Audition(int command)
    {
        if (screen.Cue is not { } cue)
        {
            return;
        }
        var start = cue["start"].Seconds();
        var end = cue["end"].Seconds();
        var span = Host.Settings.Number("SubtitleAuditionMilliseconds", 500) / 1000;
        (start, end) = command switch
        {
            41 => (Math.Max(0, start - span), start),
            42 => (end, end + span),
            43 => (start, Math.Min(end, start + span)),
            64 => (Math.Max(start, end - span), end),
            _ => (start, end)
        };
        Host.Perform("audition", new()
        {
            ["start"] = start,
            ["end"] = end
        });
    }

    internal bool Key(KeyEvent key)
    {
        if (Host.State.Flag("projectBusy") || Ui.Activity.CurrentFocus is EditText || key.KeyCode == Keycode.Back)
        {
            return false;
        }
        var command = screen.Settings.KeyCommand(key);
        if (command is null || !CanRunShortcut(command.Value))
        {
            return false;
        }
        Ui.Run(() =>
        {
            var action = command switch
            {
                0 => "newProject",
                1 => "openProject",
                2 => "saveProject",
                3 => "saveProjectAs",
                4 => "openMedia",
                5 => "importSubtitles",
                48 => "mergeProjects",
                _ => null
            };
            if (action != null)
            {
                Host.Perform(action);
                return;
            }
            switch (command)
            {
                case 6:
                    Export(false);
                    break;
                case 7:
                    Ui.Command("undo");
                    break;
                case 8:
                    Ui.Command("redo");
                    break;
                case 9:
                    screen.Settings.Show();
                    break;
                case 10:
                    Host.TogglePlayback();
                    break;
                case 11:
                    Host.Seek(Math.Max(0, Host.PositionSeconds - 5));
                    break;
                case 12:
                    Host.Seek(Host.PositionSeconds + 5);
                    break;
                case 19:
                    Export(true);
                    break;
                case 34 when screen.Cue != null:
                    screen.EditCue(screen.Cue);
                    break;
                case 41 or 42 or 43 or 44 or 64:
                    Audition(command.Value);
                    break;
                case 49 or 50 when screen.Clip != null:
                    Host.Seek(screen.Clip[command == 49 ? "start" : "end"].Seconds());
                    break;
                case 65 or 66:
                    Host.Perform("stepFrame", new()
                    {
                        ["frames"] = command == 65 ? -1 : 1
                    });
                    break;
                default:
                    screen.EditingShortcut(command.Value);
                    break;
            }
        });
        return true;
    }

    private bool CanRunShortcut(int command)
    {
        return command switch
        {
            0 or 1 or 9 => true,
            _ when Host.State.Flag("welcome") => false,
            7 => Host.State.Flag("canUndo"),
            8 => Host.State.Flag("canRedo"),
            10 or 11 or 12 or 65 or 66 => Host.State.Flag("mediaAttached"),
            16 or 39 => screen.Selection.Count > 0 && screen.Clip is not null,
            17 => screen.Selection.Count == 1 && screen.Cue is not null,
            40 => Host.CanPasteClips && Host.State.Rows("sceneTracks").Any(track => track.Text("id") == screen.SelectedTrack),
            41 or 42 or 43 or 44 or 64 => screen.Cue is not null && Host.State.Flag("canAuditionSubtitle"),
            49 or 50 => screen.Clip is not null,
            _ => true
        };
    }
}

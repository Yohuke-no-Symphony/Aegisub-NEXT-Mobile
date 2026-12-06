using Android.Views;
using Android.Widget;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class ProjectMergePanel(WorkbenchUi ui)
{
    internal Action<Uri>? AddFolder { get; private set; }

    internal Task Show(IReadOnlyList<string> names, Func<Uri, string> folderName, Action browse, Func<Task> merge)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var form = new WorkbenchForm(ui, "合并工程", "merge", "取消");
        var sources = form.Section("来源工程");
        foreach (var name in names)
        {
            form.AddRow(sources, ui.Label(name));
        }
        var permissions = form.Section();
        var browseButton = form.ActionRow("授权工程文件夹", browse);
        form.AddRow(permissions, browseButton);
        var grants = new HashSet<string>(StringComparer.Ordinal);
        AddFolder = uri =>
        {
            if (grants.Add(uri.ToString()!))
            {
                form.AddRow(permissions, ui.Label(folderName(uri)));
            }
        };
        form.Rows.AddView(ui.Label(ui.L("如果 Files 中的工程使用随附图片或字体，请授权其所在文件夹。"), 13));
        var error = ui.Label("");
        error.SetTextColor(WorkbenchDesign.Color("warning", ui.Dark));
        form.Rows.AddView(error);
        var progress = new ProgressBar(ui.Activity) { Visibility = ViewStates.Gone };
        form.Rows.AddView(progress, ui.Unit(32), ui.Unit(32));
        var busy = false;
        TextView confirmation = null!;
        confirmation = ui.Identify(ui.Button("合并", Merge), "merge_confirm");
        confirmation.SetTextColor(ui.Accent);
        form.Header.AddView(confirmation, new FrameLayout.LayoutParams(-2, -1, GravityFlags.End));
        form.Closed += () => { AddFolder = null; completion.TrySetResult(); };
        form.Show();
        return completion.Task;

        async void Merge()
        {
            busy = true;
            Update();
            error.Text = "";
            try
            {
                await merge();
                form.Dismiss();
            }
            catch (Exception failure)
            {
                error.Text = ui.L(failure.GetBaseException().Message);
            }
            finally
            {
                busy = false;
                Update();
            }
        }

        void Update()
        {
            browseButton.Enabled = confirmation.Enabled = form.CloseButton.Enabled = !busy;
            form.SetCancelable(!busy);
            progress.Visibility = busy ? ViewStates.Visible : ViewStates.Gone;
        }
    }
}

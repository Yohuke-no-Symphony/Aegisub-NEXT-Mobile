using Android.Views;
using Android.Widget;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal sealed class TaskCenterPanel(WorkbenchUi ui)
{
    private IWorkbenchHost Host => ui.Host;

    internal void Show()
    {
        var form = new WorkbenchForm(ui, "任务中心", "tasks");
        var rows = new Dictionary<string, TaskCenterRow>();
        var empty = ui.Stack();
        empty.SetGravity(GravityFlags.Center);
        empty.AddView(ui.Icon("tasks", form.Label, 53), ui.Unit(58), ui.Unit(48));
        var caption = ui.Label(ui.L("暂无任务"), 22, true);
        caption.SetTextColor(form.Foreground);
        caption.Gravity = GravityFlags.Center;
        empty.AddView(caption, new LinearLayout.LayoutParams(-1, -2) { TopMargin = ui.Unit(16) });
        form.Rows.AddView(empty, -1, -2);
        var section = form.Section();
        var wasEmpty = false;

        void Update()
        {
            var entries = Host.Tasks.OfType<JsonObject>().OrderByDescending(row => row.Number("started")).ToArray();
            var isEmpty = entries.Length == 0;
            if (isEmpty != wasEmpty)
            {
                form.UsePlainBackground(isEmpty);
                form.Rows.SetGravity(isEmpty ? GravityFlags.Center : GravityFlags.Top);
                empty.Visibility = isEmpty ? ViewStates.Visible : ViewStates.Gone;
                section.Visibility = isEmpty ? ViewStates.Gone : ViewStates.Visible;
                wasEmpty = isEmpty;
            }
            var current = entries.Select(row => row.Text("id")).ToHashSet();
            foreach (var id in rows.Keys.Where(id => !current.Contains(id)).ToArray())
            {
                section.RemoveView(rows[id].View);
                rows.Remove(id);
            }
            var authorizing = entries.Any(row => row.Flag("checkingMedia"));
            for (var index = 0; index < entries.Length; index++)
            {
                var task = entries[index];
                var id = task.Text("id");
                if (!rows.TryGetValue(id, out var row))
                {
                    row = new(ui, id, task.Text("kind"));
                    rows.Add(id, row);
                    section.AddView(row.View, index, new LinearLayout.LayoutParams(-1, -2));
                }
                else if (section.IndexOfChild(row.View) != index)
                {
                    section.RemoveView(row.View);
                    section.AddView(row.View, index, new LinearLayout.LayoutParams(-1, -2));
                }
                row.Update(task, authorizing);
            }
        }

        empty.Visibility = ViewStates.Gone;
        form.Closed += () =>
        {
            Host.Changed -= Update;
            Host.TasksChanged -= Update;
        };
        Host.Changed += Update;
        Host.TasksChanged += Update;
        Update();
        form.Show();
    }
}

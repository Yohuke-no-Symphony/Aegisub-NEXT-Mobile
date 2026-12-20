using AegiNext.Application.Workspace;
using System.Collections.Concurrent;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    private static readonly ConcurrentDictionary<string, WorkspaceStateStore<AndroidWorkspacePreferences>> workspacePreferenceStores =
        new(StringComparer.Ordinal);
    private WorkspaceStateStore<AndroidWorkspacePreferences>? workspacePreferencesStore;
    private AndroidWorkspacePreferences workspacePreferences = new();

    private void LoadWorkspacePreferences()
    {
        var store = workspacePreferenceStores.GetOrAdd(Path.Combine(root, "config.user.json"), path => new(path));
        workspacePreferencesStore = store;
        try
        {
            var sectionPreferences = activity.GetSharedPreferences("workbench-layouts", global::Android.Content.FileCreationMode.Private)!;
            workspacePreferences = store.ReadAsync().GetAwaiter().GetResult() ??
                store.UpdateAsync(_ => AndroidWorkspacePreferences.FromLegacy(preferences,
                    sectionPreferences.GetString("style.section", null), sectionPreferences.GetString("effect.section", null)))
                    .GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            global::Android.Util.Log.Warn("AegiNextWorkspace", error.Message);
        }
        workspacePreferences.ApplyTo(preferences);
        store.Changed += WorkspacePreferencesChanged;
    }

    private void WorkspacePreferencesChanged(AndroidWorkspacePreferences next)
    {
        activity.RunOnUiThread(() =>
        {
            if (!disposed)
            {
                workspacePreferences = next;
                var wasSpectrumVisible = preferences.Flag("TimelineSpectrumVisible", false);
                next.ApplyTo(preferences);
                if (!wasSpectrumVisible && preferences.Flag("TimelineSpectrumVisible", false))
                {
                    BeginAudioAnalysis();
                }
                Refresh();
            }
        });
    }

    public string? WorkspaceSection(bool styles) => styles ? workspacePreferences.StyleSection : workspacePreferences.EffectSection;

    public void SetWorkspaceSection(bool styles, string value) => Guard(async () =>
    {
        if (workspacePreferencesStore is { } store)
        {
            await store.UpdateAsync(current => styles ? current with { StyleSection = value } : current with { EffectSection = value });
        }
    });
}

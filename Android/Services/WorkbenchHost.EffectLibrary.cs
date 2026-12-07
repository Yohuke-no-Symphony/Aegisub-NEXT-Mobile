using Android.Content;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    private EffectLibraryPanel? effectLibrary;

    private string LibraryTransferCache => Path.Combine(activity.CacheDir!.AbsolutePath, "effect-library");

    private EffectLibraryPanel OpenEffectLibrary(JsonObject options)
    {
        if (effectLibrary is not { } panel)
        {
            panel = new(new(activity, this), documents, library, LibraryTransferCache, StartEffectLibraryPicker,
                RefreshEffectLibrary);
            effectLibrary = panel;
            panel.Closed += () =>
            {
                if (ReferenceEquals(effectLibrary, panel))
                {
                    effectLibrary = null;
                }
            };
        }
        panel.Show(options);
        return panel;
    }

    private void StartEffectLibraryPicker(string? exportPath)
    {
        if (pendingAction is not null)
        {
            throw new InvalidOperationException("请先关闭当前文件选择器。");
        }
        if (exportPath is null)
        {
            Pick("effectLibraryImport", new(), many: true, persist: false);
        }
        else
        {
            Pick("effectLibraryExport", new() { ["path"] = exportPath }, create: Path.GetFileName(exportPath),
                mimeType: "application/vnd.aeginext.library", persist: false);
        }
    }

    private void FinishEffectLibraryPicker(string action, JsonObject options, IReadOnlyList<Uri> uris)
    {
        Guard(async () =>
        {
            try
            {
                if (action == "effectLibraryImport")
                {
                    var panel = effectLibrary;
                    if (panel is null && uris.Count > 0)
                    {
                        panel = OpenEffectLibrary(new() { ["page"] = "transfer" });
                    }
                    if (panel is not null)
                    {
                        await panel.ImportPicked(uris);
                    }
                    return;
                }

                if (effectLibrary is { } active)
                {
                    await active.ExportPicked(uris.FirstOrDefault());
                    return;
                }

                var path = Path.GetFullPath(options.Text("path"));
                var directory = Path.GetDirectoryName(path);
                if (directory is not null && Path.GetDirectoryName(directory) == LibraryTransferCache &&
                    Guid.TryParseExact(Path.GetFileName(directory), "N", out _) &&
                    Path.GetFileName(path) == EffectLibraryPanel.EXPORT_NAME && File.Exists(path))
                {
                    try
                    {
                        if (uris.FirstOrDefault() is { } destination)
                        {
                            await Task.Run(() => documents.Write(destination, output =>
                            {
                                using var input = File.OpenRead(path);
                                input.CopyTo(output);
                            }));
                        }
                    }
                    finally
                    {
                        EffectLibraryPanel.DeleteStage(directory);
                    }
                }
            }
            finally
            {
                DrainProjectOpen();
            }
        });
    }

    private void RefreshEffectLibrary()
    {
        if (!disposed)
        {
            state = Query(new() { ["kind"] = "state" });
            Refresh();
        }
    }
}

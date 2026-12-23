using Android.App;
using Android.Provider;
using AegiNext.Mobile.Engine;
using System.Text;
using System.Text.Json.Nodes;
using Uri = Android.Net.Uri;

namespace AegiNext.Mobile.AndroidApp;

internal sealed partial class WorkbenchHost
{
    public void Perform(string action, JsonObject? options = null)
    {
        var args = options ?? new();
        Guard(async () =>
        {
            if (action is "welcome" or "saveProject" or "saveProjectAs" or "exportSubtitles" or "exportVideo")
            {
                CommitSubtitleDrafts?.Invoke();
            }
            switch (action)
            {
                case "newProject": SwitchProject(CreateDocument); break;
                case "welcome":
                    SaveDraft();
                    media.Pause();
                    welcome = true;
                    Refresh();
                    break;
                case "openRecent":
                    var uri = Uri.Parse((string)args["uri"]!)!;
                    var previous = welcome && uri.ToString() == session.Text("projectUri");
                    if (previous && session.Flag("dirty") && File.Exists(DraftFile))
                    {
                        SwitchProject(() => { RestoreDraft(); return Task.CompletedTask; }, resume: true);
                    }
                    else
                    {
                        SwitchProject(() => OpenDocument(uri, useCachedCopy: true, restorePosition: previous ? session.Number("position") : null),
                            resume: previous);
                    }
                    break;
                case "removeRecent": RemoveRecent((string)args["uri"]!, true); break;
                case "recoverProject": SwitchProject(() => { RestoreDraft(); return Task.CompletedTask; }, resume: true); break;
                case "saveProject":
                    await RunProjectOperation(() =>
                    {
                        SaveDocument();
                        return Task.CompletedTask;
                    });
                    break;
                case "saveProjectAs": case "authorizeDirectory": Pick(action, args, folder: true); break;
                case "importImages": case "mergeProjects": Pick(action, args, many: true); break;
                case "cancelAssetOperation": CancelAssetOperation(); break;
                case "openProject":
                case "reauthorizeProject":
                case "importSubtitles":
                case "openMedia":
                case "relinkImage": Pick(action, args); break;
                case "effectLibrary":
                    await OpenEffectLibrary(args);
                    break;
                case "taskRelink":
                    if (authorizingVideoJob is null)
                    {
                        Pick(action, args);
                    }
                    break;
                case "importSettings": case "exportSettings":
                    if (settingsTransferStatus is null && pendingAction is not ("importSettings" or "exportSettings"))
                    {
                        Pick(action, args, create: action == "exportSettings" ? "AegiNext.aegisettings" : null);
                    }
                    break;
                case "setSetting":
                    var key = (string)args["key"]!;
                    var enableKoumori = key == "Koumori.SnapEnabled" && (bool?)args["value"] == true;
                    if (AndroidWorkspacePreferences.IsWorkspaceSetting(key) && workspacePreferencesStore is { } store)
                    {
                        var enabled = (bool?)args["value"] == true;
                        if (enableKoumori)
                        {
                            SetSetting("Koumori.Enabled", true);
                        }
                        await store.UpdateAsync(current => current with { Toggles = current.Toggles.SetItem(key, enabled) });
                    }
                    else
                    {
                        SetSetting(key, args["value"]);
                    }
                    if (enableKoumori)
                    {
                        BeginTimingIfNeeded();
                    }
                    break;
                case "setVisibleTracks":
                    visible = args["ids"]?.DeepClone().AsArray();
                    UpdateProjectWorkspace(ProjectWorkspace with { DisabledPreviewTrackIds = DisabledTracks(visible) },
                        "disabledPreviewTrackIds");
                    Refresh();
                    break;
                case "selectStreams":
                    if (mediaFile is not null)
                    {
                        await SelectMedia(mediaFile, true, media.Position);
                    }
                    break;
                case "exportSubtitles": await PrepareSubtitleExport(args); break;
                case "saveSubtitleExport": PickSubtitleOutput((string?)args["format"] ?? "ass", (string?)args["text"] ?? ""); break;
                case "exportVideo": await QueueVideo(args); break;
                case "analyzeSpeech": await AnalyzeSpeech(args); break;
                case "auditionIsolated": AuditionIsolatedAudio(args.Text("id")); break;
                case "clearSpeech":
                    StopIsolatedAudio();
                    SpeechReview.Clear(args.Text("mode"));
                    Refresh();
                    break;
                case "analyzeTiming": await AnalyzeTiming(); break;
                case "applyTiming": ApplyTiming(args); break;
                case "audition":
                    StopIsolatedAudio();
                    media.Audition(((double?)args["start"] ?? PositionSeconds) + Origin, ((double?)args["end"] ?? PositionSeconds + .5) + Origin,
                        (bool?)args["loop"] == true, (bool?)args["karaoke"] == true);
                    break;
                case "stopAudition": StopIsolatedAudio(); media.StopAudition(); break;
                case "setAuditionLoop": media.SetAuditionLoop((bool?)args["enabled"] == true); break;
                case "stepFrame":
                    await StepFrame((int?)args["frames"] ?? 1);
                    break;
                case "taskSave":
                    VideoJobStore.CompletedOutput(activity, args.Text("id"));
                    Pick(action, args, create: "AegiNext.mp4");
                    break;
                case "taskShare": ShareVideo((string)args["id"]!); break;
                case "taskRetry": case "taskCancel": case "taskDelete": HandleTask(action, (string)args["id"]!); break;
                default: throw new InvalidOperationException("未知工作台操作：" + action);
            }
        }, action is "importSettings" or "exportSettings" ? "设置传输失败" : "AegiNext");
    }

    private JsonObject LoadPreferences()
    {
        if (!File.Exists(settingsFile))
        {
            using var input = activity.Assets!.Open("DefaultDesktop.aegisettings");
            var baseline = settingsFile + ".baseline";
            try
            {
                DocumentStore.AtomicWrite(baseline, input.CopyTo);
                var mobile = InspectSettings(baseline)["preferences"]!.AsObject();
                mobile["TimelineSpectrumVisible"] = false;
                mobile["Koumori"] ??= new JsonObject();
                mobile["Koumori"]!["Enabled"] = true;
                core.Query(EngineJson.Bytes(new JsonObject
                {
                    ["kind"] = "writeSettings", ["path"] = baseline, ["target"] = settingsFile,
                    ["preferences"] = mobile.DeepClone()
                }));
            }
            finally
            {
                File.Delete(baseline);
            }
        }
        var package = InspectSettings(settingsFile);
        var local = ReadJson(MobileSettingsFile);
        if (!local.Flag("videoPresetsMigrated"))
        {
            try
            {
                MigrateVideoPresets(package, local);
                SaveMobileSettings(local);
            }
            catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException
                or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
            {
                // Keep both legacy sources for retry. A malformed preset must not block the workbench.
                main.Post(() => ShowError("压制预设", error));
            }
        }
        return DisplaySettings(package);
    }

    private JsonObject DisplaySettings(JsonObject package)
    {
        var prefs = package["preferences"]!.DeepClone().AsObject();
        var local = ReadJson(MobileSettingsFile);
        if (local["customAccent"]?.GetValue<bool>() != true)
        {
            prefs.Remove("AccentColor");
        }
        prefs["importedVersion"] = local.Flag("imported") ? package["version"]?.DeepClone() : null;
        if (workspacePreferencesStore != null)
        {
            workspacePreferences.ApplyTo(prefs);
        }
        return prefs;
    }

    private JsonObject InspectSettings(string path) => EngineJson.Object(core.Query(EngineJson.Bytes(new JsonObject { ["kind"] = "inspectSettings", ["path"] = path })));

    private void SetSetting(string key, JsonNode? value)
    {
        var package = InspectSettings(settingsFile);
        var updated = package["preferences"]!.AsObject();
        var local = ReadJson(MobileSettingsFile);
        if (key == "AccentColor")
        {
            local["customAccent"] = true;
        }
        if (key == "Koumori.SnapEnabled" && (bool?)value == true)
        {
            updated["Koumori"] ??= new JsonObject();
            updated["Koumori"]!["Enabled"] = true;
        }
        var path = key.Split('.');
        var parent = updated;
        foreach (var component in path[..^1])
        {
            parent[component] ??= new JsonObject();
            parent = parent[component]!.AsObject();
        }
        parent[path[^1]] = value?.DeepClone();
        var temporary = settingsFile + ".new";
        try
        {
            var request = new JsonObject { ["kind"] = "writeSettings", ["path"] = settingsFile, ["target"] = temporary, ["preferences"] = updated.DeepClone() };
            core.Query(EngineJson.Bytes(request));
            File.Move(temporary, settingsFile, true);
        }
        finally
        {
            File.Delete(temporary);
        }
        SaveMobileSettings(local);
        preferences = DisplaySettings(InspectSettings(settingsFile));
        media.SetVolume((double?)preferences["Volume"] ?? 1);
        if (key == "AudioAnalysis.Recipe")
        {
            BeginAudioAnalysis();
        }
        Refresh();
    }

    private async Task TransferSettings(string action, Uri uri)
    {
        if (settingsTransferStatus is not null)
        {
            return;
        }
        var importing = action == "importSettings";
        settingsTransferStatus = importing ? "正在导入设置…" : "正在导出设置…";
        try
        {
            Refresh();
            if (importing)
            {
                await ImportSettings(uri);
            }
            else
            {
                await Task.Run(() => ExportSettings(uri));
            }
        }
        finally
        {
            settingsTransferStatus = null;
            if (!disposed)
            {
                Refresh();
            }
        }
    }

    private async Task ImportSettings(Uri uri)
    {
        var file = await Task.Run(() => documents.LocalCopy(uri));
        if (disposed)
        {
            return;
        }
        var package = InspectSettings(file);
        var local = ReadJson(MobileSettingsFile);
        local["customAccent"] = true;
        local["imported"] = true;
        MigrateVideoPresets(package, local);
        using var input = File.OpenRead(file);
        DocumentStore.AtomicWrite(settingsFile, input.CopyTo);
        SaveMobileSettings(local);
        preferences = DisplaySettings(package);
        media.SetVolume((double?)preferences["Volume"] ?? 1);
        BeginAudioAnalysis();
        var acknowledged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var dialog = new AlertDialog.Builder(activity).SetTitle(L("已导入设置"))!
            .SetMessage(L("移动端支持的设置已应用，桌面专属配置会随设置包导回 PC。"))!
            .SetPositiveButton(L("好"), (_, _) => { })!.Create()!;
        dialog.DismissEvent += (_, _) => acknowledged.TrySetResult();
        dialog.Show();
        await acknowledged.Task;
    }

    private void ExportSettings(Uri uri)
    {
        var temporary = Path.Combine(root, "settings-export-" + Guid.NewGuid().ToString("N") + ".aegisettings");
        try
        {
            core.Query(EngineJson.Bytes(new JsonObject
            {
                ["kind"] = "writeSettings", ["path"] = settingsFile, ["target"] = temporary, ["portableWorkspace"] = true
            }));
            using var input = File.OpenRead(temporary);
            documents.Write(uri, input.CopyTo);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private async Task MergeProjectResources(IReadOnlyList<Uri> uris, JsonObject options)
    {
        var generation = documentGeneration;
        var bytes = core.Save();
        var directory = projectDirectory;
        var history = recent.DeepClone().AsArray();
        using var prepare = new MobileEngineSession();
        var request = options.DeepClone().AsObject();
        request["kind"] = "prepareProjectMerge";
        request["projectDirectory"] = directory;
        if (uris.Any(uri => uri.ToString() == projectUri))
        {
            throw new IOException("不能合并当前工程。");
        }
        await Task.Run(() =>
        {
            var paths = new JsonArray();
            foreach (var uri in uris)
            {
                var file = documents.LocalCopy(uri);
                var grant = (string?)history.FirstOrDefault(row => (string?)row?["uri"] == uri.ToString())?["tree"] ??
                    documents.ParentGrant(uri, Path.GetFileName(file))?.ToString();
                if (grant is not null)
                {
                    documents.PullResources(Uri.Parse(grant)!, Path.GetDirectoryName(file)!, File.ReadAllBytes(file));
                }
                paths.Add(file);
            }
            request["files"] = paths;
            prepare.Open(bytes);
            prepare.Query(EngineJson.Bytes(request));
        });
        if (generation != documentGeneration || disposed)
        {
            return;
        }
        state = EngineJson.Object(core.CommitResources(prepare));
        dirty = true;
        SaveDraft();
        Refresh();
    }

    private async Task ImportSubtitles(Uri uri, JsonObject options)
    {
        var generation = documentGeneration;
        var path = await Task.Run(() => documents.LocalCopy(uri));
        if (new FileInfo(path).Length > 16 * 1024 * 1024)
        {
            throw new IOException("字幕文件超过 16 MiB。");
        }
        if (generation != documentGeneration || disposed)
        {
            return;
        }
        using var prepare = new MobileEngineSession();
        var source = core.Save();
        var request = new JsonObject
        {
            ["kind"] = "prepareSubtitleImport",
            ["format"] = Path.GetExtension(path).TrimStart('.').ToLowerInvariant(),
            ["name"] = Path.GetFileNameWithoutExtension(path),
            ["text"] = await File.ReadAllTextAsync(path, new UTF8Encoding(false, true)),
            ["trackId"] = options["trackId"]?.DeepClone()
        };
        Scope(request);
        var report = await Task.Run(() =>
        {
            prepare.Open(source);
            return EngineJson.Object(prepare.Query(EngineJson.Bytes(request)));
        });
        if (generation != documentGeneration || disposed)
        {
            return;
        }
        await new SubtitleImportPanel(new(activity, this)).Show(Path.GetFileName(path), report, () =>
        {
            if (generation != documentGeneration || disposed)
            {
                throw new IOException("目标工程已切换。");
            }
            var bytes = prepare.Command(EngineJson.Bytes(new JsonObject { ["kind"] = "readPreparedSubtitleImport", ["id"] = report["id"]?.DeepClone() }));
            Execute(new() { ["kind"] = "commitSubtitleImport", ["fingerprint"] = report["fingerprint"]?.DeepClone(), ["project"] = Convert.ToBase64String(bytes) });
        });
    }

    private static string Diagnostics(JsonObject report) => string.Join("\n", (report["diagnostics"]?.AsArray() ?? [])
        .Select(diagnostic => (string?)diagnostic?["message"]));

    private async Task PrepareSubtitleExport(JsonObject args)
    {
        var format = (string?)args["format"] ?? "ass";
        var request = args.DeepClone().AsObject();
        request["kind"] = "prepareSubtitleExport";
        request["format"] = format;
        var review = Query(request);
        var message = Diagnostics(review);
        if (message.Length > 0 && !await Confirm("导出字幕", message))
        {
            return;
        }
        PickSubtitleOutput(format, (string?)review["text"] ?? "");
    }

    private void PickSubtitleOutput(string format, string content)
    {
        var file = Path.Combine(Path.GetDirectoryName(SessionFile)!, "subtitle-export.txt");
        DocumentStore.AtomicWrite(file, stream => stream.Write(Encoding.UTF8.GetBytes(content)));
        var title = (string?)state["name"] ?? L("字幕");
        Pick("exportSubtitles", new(), create: Path.GetFileNameWithoutExtension(title) + "." + (format == "enhancedLrc" ? "lrc" : format));
    }
}

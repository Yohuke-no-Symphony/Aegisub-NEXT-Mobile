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
            switch (action)
            {
                case "newProject": SwitchProject(() => { CreateDocument(); return Task.CompletedTask; }); break;
                case "welcome":
                    SaveDraft();
                    media.Pause();
                    welcome = true;
                    Refresh();
                    break;
                case "openRecent":
                    var uri = Uri.Parse((string)args["uri"]!)!;
                    SwitchProject(() => OpenDocument(uri, useCachedCopy: true));
                    break;
                case "removeRecent": RemoveRecent((string)args["uri"]!, true); break;
                case "recoverProject": RestoreDraft(); break;
                case "saveProject": SaveDocument(); break;
                case "saveProjectAs": case "authorizeDirectory": Pick(action, args, folder: true); break;
                case "importImages": case "mergeProjects": Pick(action, args, many: true); break;
                case "openProject":
                case "reauthorizeProject":
                case "importSubtitles":
                case "openMedia":
                case "importStyles":
                case "importSettings":
                case "relinkImage":
                case "taskRelink": Pick(action, args); break;
                case "exportSettings": Pick(action, args, create: "AegiNext.aegisettings"); break;
                case "setSetting": SetSetting((string)args["key"]!, args["value"]); break;
                case "setVisibleTracks":
                    visible = args["ids"]?.DeepClone().AsArray();
                    SaveDraft();
                    Refresh();
                    break;
                case "selectStreams":
                    if (mediaFile is not null)
                    {
                        await SelectMedia(mediaFile, true, media.Position);
                    }
                    break;
                case "exportSubtitles": await PrepareSubtitleExport(args); break;
                case "exportVideo": await QueueVideo(args); break;
                case "analyzeTiming": await AnalyzeTiming(); break;
                case "applyTiming": ApplyTiming(args); break;
                case "audition":
                    media.Audition(((double?)args["start"] ?? PositionSeconds) - Origin, ((double?)args["end"] ?? PositionSeconds + .5) - Origin,
                        (bool?)args["loop"] == true);
                    break;
                case "stepFrame":
                    var frameRate = EngineJson.Seconds(state["frameRate"]);
                    Seek(PositionSeconds + ((int?)args["frames"] ?? 1) / Math.Max(1, frameRate));
                    break;
                case "taskSave": Pick(action, args, create: "AegiNext.mp4"); break;
                case "taskRetry": case "taskCancel": case "taskDelete": HandleTask(action, (string)args["id"]!); break;
                default: throw new InvalidOperationException("未知工作台操作：" + action);
            }
        });
    }

    private JsonObject LoadPreferences()
    {
        if (!File.Exists(settingsFile))
        {
            using var input = activity.Assets!.Open("DefaultDesktop.aegisettings");
            DocumentStore.AtomicWrite(settingsFile, input.CopyTo);
        }
        return DisplaySettings(InspectSettings(settingsFile));
    }

    private JsonObject DisplaySettings(JsonObject package)
    {
        var prefs = package["preferences"]!.DeepClone().AsObject();
        var local = ReadJson(Path.Combine(root, "mobile-settings.json"));
        if (local["customAccent"]?.GetValue<bool>() != true)
        {
            prefs.Remove("AccentColor");
        }
        prefs["exportPresets"] = local["exportPresets"]?.DeepClone() ?? PortableVideoPresets.Read(package["exportPresets"]!.AsObject());
        return prefs;
    }

    private JsonObject InspectSettings(string path) => EngineJson.Object(core.Query(EngineJson.Bytes(new JsonObject { ["kind"] = "inspectSettings", ["path"] = path })));

    private void SetSetting(string key, JsonNode? value)
    {
        var package = InspectSettings(settingsFile);
        var updated = package["preferences"]!.AsObject();
        var localPath = Path.Combine(root, "mobile-settings.json");
        var local = ReadJson(localPath);
        JsonObject? exports = null;
        if (key == "AccentColor")
        {
            local["customAccent"] = true;
        }
        if (key == "exportPresets")
        {
            var rows = value!.AsArray();
            exports = PortableVideoPresets.Merge(package["exportPresets"]!.AsObject(), preferences["exportPresets"]!.AsArray(), rows);
            local["exportPresets"] = rows.DeepClone();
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
        if (key != "exportPresets")
        {
            parent[path[^1]] = value?.DeepClone();
        }
        var temporary = settingsFile + ".new";
        try
        {
            var request = new JsonObject { ["kind"] = "writeSettings", ["path"] = settingsFile, ["target"] = temporary, ["preferences"] = updated.DeepClone() };
            if (exports is not null)
            {
                request["exportPresets"] = exports;
            }
            core.Query(EngineJson.Bytes(request));
            File.Move(temporary, settingsFile, true);
        }
        finally
        {
            File.Delete(temporary);
        }
        DocumentStore.AtomicWrite(localPath, stream => stream.Write(EngineJson.Bytes(local)));
        preferences = DisplaySettings(InspectSettings(settingsFile));
        media.SetVolume((double?)preferences["Volume"] ?? 1);
        Refresh();
    }

    private async Task ImportSettings(Uri uri)
    {
        var file = await Task.Run(() => documents.LocalCopy(uri));
        var package = InspectSettings(file);
        using var input = File.OpenRead(file);
        DocumentStore.AtomicWrite(settingsFile, input.CopyTo);
        DocumentStore.AtomicWrite(Path.Combine(root, "mobile-settings.json"), stream => stream.Write(EngineJson.Bytes(new JsonObject { ["customAccent"] = true })));
        preferences = DisplaySettings(package);
        media.SetVolume((double?)preferences["Volume"] ?? 1);
        Refresh();
    }

    private void ExportSettings(Uri uri)
    {
        using var input = File.OpenRead(settingsFile);
        documents.Write(uri, input.CopyTo);
    }

    private async Task ResourceEdit(string kind, IReadOnlyList<Uri> uris, JsonObject options)
    {
        var generation = documentGeneration;
        var bytes = core.Save();
        var directory = projectDirectory;
        using var prepare = new MobileEngineSession();
        var request = options.DeepClone().AsObject();
        request["kind"] = kind switch { "mergeProjects" => "prepareProjectMerge", "importImages" => "prepareImageImport", _ => "prepareImageRelink" };
        request["projectDirectory"] = directory;
        if (kind == "mergeProjects" && uris.Any(uri => uri.ToString() == projectUri))
        {
            throw new IOException("不能合并当前工程。");
        }
        await Task.Run(() =>
        {
            var paths = new JsonArray();
            foreach (var uri in uris)
            {
                var file = kind == "mergeProjects" ? documents.LocalCopy(uri) :
                    documents.LocalAsset(uri, treeUri is null ? null : Uri.Parse(treeUri), directory);
                if (kind == "mergeProjects")
                {
                    var grant = (string?)recent.FirstOrDefault(row => (string?)row?["uri"] == uri.ToString())?["tree"] ??
                        documents.ParentGrant(uri, Path.GetFileName(file))?.ToString();
                    if (grant is not null)
                    {
                        documents.PullResources(Uri.Parse(grant)!, Path.GetDirectoryName(file)!, File.ReadAllBytes(file));
                    }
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
        var path = await Task.Run(() => documents.LocalCopy(uri));
        if (new FileInfo(path).Length > 16 * 1024 * 1024)
        {
            throw new IOException("字幕文件超过 16 MiB。");
        }
        using var prepare = new MobileEngineSession();
        prepare.Open(core.Save());
        var request = new JsonObject
        {
            ["kind"] = "prepareSubtitleImport",
            ["format"] = Path.GetExtension(path).TrimStart('.').ToLowerInvariant(),
            ["name"] = Path.GetFileNameWithoutExtension(path),
            ["text"] = await File.ReadAllTextAsync(path, new UTF8Encoding(false, true)),
            ["trackId"] = options["trackId"]?.DeepClone()
        };
        Scope(request);
        var report = EngineJson.Object(prepare.Query(EngineJson.Bytes(request)));
        var message = $"字幕 {report["subtitleCount"]}，图形 {report["graphicCount"]}\n" + Diagnostics(report);
        if (await Confirm("导入字幕", message))
        {
            var bytes = prepare.Command(EngineJson.Bytes(new JsonObject { ["kind"] = "readPreparedSubtitleImport", ["id"] = report["id"]?.DeepClone() }));
            Execute(new() { ["kind"] = "commitSubtitleImport", ["fingerprint"] = report["fingerprint"]?.DeepClone(), ["project"] = Convert.ToBase64String(bytes) });
        }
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
        Pick("exportSubtitles", new() { ["text"] = review["text"]?.DeepClone() }, create: "字幕." + (format == "enhancedLrc" ? "lrc" : format));
    }
}

using Android.Content;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class VideoJobStore
{
    private static readonly object gate = new();
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> Preparing = new();
    internal static event Action? Changed;

    internal static string Root(Context context) => Directory.CreateDirectory(Path.Combine(context.FilesDir!.AbsolutePath, "exports")).FullName;

    internal static string Folder(Context context, string id) => Path.Combine(Root(context), Guid.ParseExact(id, "N").ToString("N"));

    internal static JsonObject Read(string folder) => EngineJson.Object(File.ReadAllBytes(Path.Combine(folder, "job.json")));

    internal static bool IsActive(string state) => state is "queued" or "running" or "preparing" or "cancelling";

    internal static bool MatchesProject(JsonObject job, string resource, string recoveryResource, string projectId) =>
        job.Text("projectId", projectId) == projectId &&
        (job.Text("resource") == resource || job.Text("resource") == recoveryResource || job.Text("recoveryResource") == recoveryResource);

    internal static bool TryReserve(Context context, JsonObject job, string? previousState = null, CancellationTokenSource? preparation = null)
    {
        var id = job.Text("id");
        var folder = Folder(context, id);
        lock (gate)
        {
            var exists = File.Exists(Path.Combine(folder, "job.json"));
            if ((previousState is null && exists) || (previousState is not null && (!exists || Read(folder).Text("state") != previousState)))
            {
                return false;
            }
            var resource = job.Text("resource");
            var recovery = job.Text("recoveryResource", resource);
            var project = job.Text("projectId");
            if (resource.Length > 0 && List(context).OfType<JsonObject>().Any(other => other.Text("id") != id &&
                IsActive(other.Text("state")) && MatchesProject(other, resource, recovery, project)))
            {
                return false;
            }
            Directory.CreateDirectory(folder);
            DocumentStore.AtomicWrite(Path.Combine(folder, "job.json"), stream => stream.Write(EngineJson.Bytes(job)));
            if (preparation is not null)
            {
                Preparing.TryAdd(id, preparation);
            }
        }
        Changed?.Invoke();
        return true;
    }

    internal static void EndPreparing(string id) => Preparing.TryRemove(id, out _);

    internal static bool CancelPreparing(string id)
    {
        if (!Preparing.TryGetValue(id, out var cancellation))
        {
            return false;
        }
        cancellation.Cancel();
        return true;
    }

    internal static JsonArray List(Context context)
    {
        var entries = new JsonArray();
        lock (gate)
        {
            foreach (var folder in Directory.EnumerateDirectories(Root(context)))
            {
                if (File.Exists(Path.Combine(folder, "job.json")))
                {
                    var job = Read(folder);
                    job["outputAvailable"] = job.Text("state") == "completed" && File.Exists(Path.Combine(folder, "output.mp4"));
                    entries.Add(job);
                }
            }
        }
        return new JsonArray(entries.OrderByDescending(row => (long?)row?["started"] ?? 0)
            .Select(row => row?.DeepClone()).ToArray());
    }

    internal static string CompletedOutput(Context context, string id)
    {
        var folder = Folder(context, id);
        var file = Path.Combine(folder, "output.mp4");
        if (!File.Exists(file) || Read(folder).Text("state") != "completed")
        {
            throw new IOException("视频尚未完成。");
        }
        return file;
    }

    internal static void DeleteInactive(Context context, string id)
    {
        var folder = Folder(context, id);
        lock (gate)
        {
            if (!Directory.Exists(folder) || IsActive(Read(folder).Text("state")) || ExportService.IsActive(id))
            {
                return;
            }
            Directory.Delete(folder, true);
        }
        Changed?.Invoke();
    }

    internal static void Save(string folder, JsonObject job)
    {
        lock (gate)
        {
            DocumentStore.AtomicWrite(Path.Combine(folder, "job.json"), stream => stream.Write(EngineJson.Bytes(job)));
        }
        Changed?.Invoke();
    }

    internal static void State(string folder, string state, double progress = 0, string? message = null, bool reportProgress = false)
    {
        lock (gate)
        {
            var job = Read(folder);
            if (reportProgress && ((string?)job["state"] != "running" || (double?)job["progress"] >= progress))
            {
                return;
            }
            job["state"] = state;
            job["progress"] = progress;
            job["message"] = message;
            Save(folder, job);
        }
    }

    internal static void Recover(Context context)
    {
        foreach (var row in List(context).OfType<JsonObject>())
        {
            var state = (string?)row["state"];
            var id = (string)row["id"]!;
            if (state is "running" or "queued" or "preparing" or "cancelling" && !ExportService.IsActive(id) && !Preparing.ContainsKey(id))
            {
                var folder = Folder(context, id);
                foreach (var pattern in new[] { ".export-*.mp4", ".streams-*.mp4", "output.partial.mp4" })
                {
                    foreach (var partial in Directory.EnumerateFiles(folder, pattern))
                    {
                        File.Delete(partial);
                    }
                }
                var completed = File.Exists(Path.Combine(folder, "output.mp4"));
                var ready = row.Text("sha256").Length > 0 && File.Exists(Path.Combine(folder, "project.aeginext"));
                if (completed)
                {
                    State(folder, "completed", 1);
                }
                else if (state == "cancelling")
                {
                    State(folder, "cancelled");
                }
                else if (state != "queued" || !ready)
                {
                    State(folder, "interrupted");
                }
            }
        }
    }

    internal static void ResumeQueued(Context context)
    {
        foreach (var row in List(context).OfType<JsonObject>().Where(row => row.Text("state") == "queued"))
        {
            var id = row.Text("id");
            if (ExportService.IsActive(id) || Preparing.ContainsKey(id))
            {
                continue;
            }
            try
            {
                ExportService.Start(context, id);
            }
            catch (Java.Lang.IllegalStateException error)
            {
                State(Folder(context, id), "interrupted", message: error.GetBaseException().Message);
            }
        }
    }
}

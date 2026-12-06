using Android.Content;
using System.Text.Json.Nodes;

namespace AegiNext.Mobile.AndroidApp;

internal static class VideoJobStore
{
    private static readonly object gate = new();
    internal static event Action? Changed;

    internal static string Root(Context context) => Directory.CreateDirectory(Path.Combine(context.FilesDir!.AbsolutePath, "exports")).FullName;

    internal static string Folder(Context context, string id) => Path.Combine(Root(context), Guid.ParseExact(id, "N").ToString("N"));

    internal static JsonObject Read(string folder) => EngineJson.Object(File.ReadAllBytes(Path.Combine(folder, "job.json")));

    internal static JsonArray List(Context context)
    {
        var entries = new JsonArray();
        lock (gate)
        {
            foreach (var folder in Directory.EnumerateDirectories(Root(context)))
            {
                if (File.Exists(Path.Combine(folder, "job.json")))
                {
                    entries.Add(Read(folder));
                }
            }
        }
        return new JsonArray(entries.OrderByDescending(row => (long?)row?["started"] ?? 0)
            .Select(row => row?.DeepClone()).ToArray());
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
            if (state is "running" or "queued" or "preparing" or "cancelling" && !ExportService.IsActive(id))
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
                State(folder, completed ? "completed" : "interrupted", completed ? 1 : 0);
            }
        }
    }
}

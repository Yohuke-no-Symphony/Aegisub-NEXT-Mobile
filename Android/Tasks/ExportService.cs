using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace AegiNext.Mobile.AndroidApp;

[Service(Name = "com.yosymph.aeginext.mobile.ExportService", Exported = false)]
internal sealed class ExportService : Service
{
    private const string CHANNEL = "video-export";
    private const int NOTIFICATION = 13541;
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> active = new();
    private static readonly SemaphoreSlim encoder = new(1);

    private static readonly ConcurrentDictionary<string, byte> pending = new();
    private static readonly ConcurrentDictionary<string, byte> interrupted = new();
    private int latestStart;

    internal static bool IsActive(string id) => active.ContainsKey(id) || pending.ContainsKey(id);

    internal static void Start(Context context, string id)
    {
        var intent = new Intent(context, typeof(ExportService));
        intent.PutExtra("job", id);
        if (!pending.TryAdd(id, 0))
        {
            return;
        }
        try
        {
            context.StartForegroundService(intent);
        }
        catch
        {
            pending.TryRemove(id, out _);
            throw;
        }
    }

    internal static void Cancel(string id)
    {
        if (active.TryGetValue(id, out var cancellation))
        {
            cancellation.Cancel();
        }
        else if (pending.TryUpdate(id, 1, 0) && active.TryGetValue(id, out cancellation))
        {
            cancellation.Cancel();
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        latestStart = startId;
        try
        {
            Promote();
        }
        catch (Java.Lang.RuntimeException error)
        {
            if (intent?.GetStringExtra("job") is { } failed)
            {
                pending.TryRemove(failed, out _);
                VideoJobStore.State(VideoJobStore.Folder(this, failed), "failed", message: error.Message);
            }
            StopSelfResult(startId);
            return StartCommandResult.NotSticky;
        }
        var id = intent?.GetStringExtra("job");
        if (id is null)
        {
            StopSelfResult(startId);
            return StartCommandResult.NotSticky;
        }
        var cancellation = new CancellationTokenSource();
        if (active.TryAdd(id, cancellation))
        {
            if (pending.TryRemove(id, out var cancel) && cancel != 0)
            {
                cancellation.Cancel();
            }
            _ = RunJob(id, cancellation);
        }
        else
        {
            pending.TryRemove(id, out _);
            cancellation.Dispose();
        }
        return StartCommandResult.NotSticky;
    }

    private void Promote()
    {
        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        using var channel = new NotificationChannel(CHANNEL, "视频压制", NotificationImportance.Low);
        manager.CreateNotificationChannel(channel);
        using var notification = new Notification.Builder(this, CHANNEL)
            .SetContentTitle("AegiNext").SetContentText("正在压制视频")
            .SetSmallIcon(global::Android.Resource.Drawable.IcMediaPlay).SetOngoing(true).Build();
        var type = OperatingSystem.IsAndroidVersionAtLeast(35) ? ForegroundService.TypeMediaProcessing : ForegroundService.TypeDataSync;
        StartForeground(NOTIFICATION, notification, type);
    }

    private async Task RunJob(string id, CancellationTokenSource cancellation)
    {
        var folder = VideoJobStore.Folder(this, id);
        var token = cancellation.Token;
        try
        {
            await encoder.WaitAsync(token);
            try
            {
                var job = VideoJobStore.Read(folder);
                var source = (string)job["source"]!;
                using (var input = File.OpenRead(source))
                {
                    var hash = await SHA256.HashDataAsync(input, token);
                    if (Convert.ToHexString(hash) != (string?)job["sha256"])
                    {
                        throw new FileNotFoundException("源素材内容已变化，请重新选择提交时的文件。");
                    }
                }
                VideoJobStore.State(folder, "running");
                var reported = -1d;
                var progress = new Progress<double>(value =>
                {
                    if (active.ContainsKey(id) && value - reported >= 0.01)
                    {
                        reported = value;
                        VideoJobStore.State(folder, "running", value, reportProgress: true);
                    }
                });
                await VideoBurner.ExportAsync(this, source, folder, (int)job["video"]!, (int?)job["audio"],
                    job["options"]!.AsObject(), progress, token);
                VideoJobStore.State(folder, "completed", 1);
            }
            finally
            {
                encoder.Release();
            }
        }
        catch (System.OperationCanceledException)
        {
            VideoJobStore.State(folder, interrupted.ContainsKey(id) ? "interrupted" : "cancelled");
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            VideoJobStore.State(folder, "needsMedia", message: error.Message);
        }
        catch (Exception error)
        {
            VideoJobStore.State(folder, "failed", message: error.Message);
        }
        finally
        {
            active.TryRemove(id, out _);
            interrupted.TryRemove(id, out _);
            cancellation.Dispose();
            if (active.IsEmpty && pending.IsEmpty)
            {
                StopSelfResult(latestStart);
            }
        }
    }

    public override void OnTimeout(int startId, ForegroundService fgsType)
    {
        foreach (var job in active)
        {
            interrupted.TryAdd(job.Key, 0);
            job.Value.Cancel();
        }
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Koumori;
using AegiNext.Speech;

namespace AegiNext.Mobile.Engine;

public sealed partial class MobileSpeech
{
    private readonly string root;
    private readonly WhisperModelStore whisper;
    private readonly SpeakerModelStore speakers;

    public MobileSpeech(string directory)
    {
        root = Path.GetFullPath(directory);
        whisper = new(root, probeModel: (path, token) =>
        {
            using var probe = new SpeechRuntime(token);
            return Task.FromResult(probe.OpenWhisper(path, "cpu"));
        });
        speakers = new(root);
    }

    public async Task<byte[]> ExecuteAsync(byte[] request, IProgress<double>? progress, CancellationToken token)
    {
        using var json = JsonDocument.Parse(request);
        var command = json.RootElement;
        token.ThrowIfCancellationRequested();
        var action = command.RequiredString("action");
        if (action == "analyze")
        {
            return await AnalyzeAsync(command, progress, token).ConfigureAwait(false);
        }
        if (action != "list")
        {
            await ManageAsync(command, action, progress, token).ConfigureAwait(false);
        }
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteStartArray("models");
            var active = whisper.ReadActiveModel();
            foreach (var model in WhisperModels())
            {
                var present = whisper.IsPresent(model);
                Row("whisper", model.Id, model.DisplayName, model.ByteLength,
                    model.IsLocal ? "" : WhisperModelCatalog.GetDownloadUri(model).AbsoluteUri,
                    present, present && active?.Id == model.Id);
            }
            if (OperatingSystem.IsIOS() && WhisperAccelerationAssets.ForActiveModel(whisper) is { } encoder)
            {
                var available = WhisperAccelerationAssets.GetCapability(whisper, encoder.Model, encoder.Variant).IsAvailable;
                Row("encoder", encoder.Model.Id, "Core ML · " + encoder.Model.DisplayName, encoder.ByteLength,
                    encoder.Source.AbsoluteUri, available, available);
            }
            foreach (var package in speakers.Catalog)
            {
                Row(package.Kind.ToString().ToLowerInvariant(), package.Id, package.Name, package.ByteLength,
                    string.Join("\n", package.Files.Select(file => file.Url)), speakers.HasFiles(package),
                    speakers.ReadActive(package.Kind)?.Id == package.Id);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();

            void Row(string kind, string id, string name, long bytes, string source, bool installed, bool selected)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", kind);
                writer.WriteString("id", id);
                writer.WriteString("name", name);
                writer.WriteNumber("bytes", bytes);
                writer.WriteString("source", source);
                writer.WriteBoolean("installed", installed);
                writer.WriteBoolean("selected", selected);
                writer.WriteEndObject();
            }
        });
    }

    public byte[] SelectedModelIds() => EngineSnapshot.Write(writer =>
    {
        writer.WriteStartObject();
        if (whisper.ReadActiveModel() is { } selected && whisper.IsPresent(selected))
        {
            writer.WriteString("whisper", selected.Id);
        }
        foreach (var kind in Enum.GetValues<SpeakerModelKind>())
        {
            if (speakers.ReadActive(kind) is { } package)
            {
                writer.WriteString(kind.ToString().ToLowerInvariant(), package.Id);
            }
        }
        writer.WriteEndObject();
    });

    internal WhisperModel? RequestedWhisper(JsonElement command)
    {
        if (!command.TryGetProperty("modelIds", out var ids))
        {
            return whisper.ReadActiveModel();
        }
        var id = ids.OptionalString("whisper");
        return id is null ? null : WhisperModels().FirstOrDefault(model => model.Id == id);
    }

    private async Task<SpeakerModelLease> AcquireSpeakersAsync(JsonElement command, bool targeted, CancellationToken token)
    {
        if (!command.TryGetProperty("modelIds", out var ids))
        {
            return speakers.AcquireActive(targeted);
        }
        var segmentation = Selected(SpeakerModelKind.SEGMENTATION);
        var embedding = Selected(SpeakerModelKind.EMBEDDING);
        var extraction = targeted || ids.OptionalString("extraction") is not null
            ? Selected(SpeakerModelKind.EXTRACTION) : null;
        var leases = new List<FileStream>();
        try
        {
            foreach (var package in new[] { segmentation, embedding, extraction }.OfType<SpeakerModelPackage>())
            {
                token.ThrowIfCancellationRequested();
                // Match SpeakerModelStore.AcquireUsage. Resolve all names from the trusted catalog.
                var path = Path.Combine(speakers.DirectoryPath, "." + package.Id + ".lock");
                leases.Add(new FileStream(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read));
            }
            foreach (var package in new[] { segmentation, embedding, extraction }.OfType<SpeakerModelPackage>())
            {
                foreach (var file in package.Files)
                {
                    token.ThrowIfCancellationRequested();
                    using var input = File.OpenRead(Path.Combine(speakers.DirectoryPath, package.Id, file.Name));
                    if (input.Length != file.Length ||
                        Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token).ConfigureAwait(false)) != file.Sha256)
                    {
                        throw new InvalidDataException("An installed speaker model failed its integrity check.");
                    }
                }
            }
            return new(FilePath(segmentation, 0), FilePath(embedding, 0), extraction is null ? null : FilePath(extraction, 0),
                extraction is null ? null : FilePath(extraction, 1), leases, embedding.Id);
        }
        catch
        {
            foreach (var lease in leases)
            {
                lease.Dispose();
            }
            throw;
        }

        string FilePath(SpeakerModelPackage package, int index) =>
            Path.Combine(speakers.DirectoryPath, package.Id, package.Files[index].Name);

        SpeakerModelPackage Selected(SpeakerModelKind kind)
        {
            var id = ids.OptionalString(kind.ToString().ToLowerInvariant());
            var known = speakers.Catalog.FirstOrDefault(row => row.Kind == kind && row.Id == id);
            if (known is null || !speakers.IsInstalled(known))
            {
                throw new FileNotFoundException(kind == SpeakerModelKind.EXTRACTION
                    ? "Install both VoxLock weights." : "Install the speaker segmentation and embedding models.");
            }
            return known;
        }
    }

    private IEnumerable<WhisperModel> WhisperModels() => WhisperModelCatalog.Models.Concat(whisper.ReadLocalModels());

    private async Task ManageAsync(JsonElement command, string action, IProgress<double>? progress, CancellationToken token)
    {
        var kind = command.RequiredString("kind");
        var id = command.OptionalString("id");
        var paths = command.Field("paths").ValueKind == JsonValueKind.Array
            ? command.GetProperty("paths").EnumerateArray().Select(path => path.GetString()!).ToArray() : [];
        var transfer = new SpeechTransferProgress(progress);
        if (kind == "koumori" && action == "import")
        {
            await ImportKoumoriAsync(paths.Single(), progress, token).ConfigureAwait(false);
            return;
        }
        if (kind == "encoder")
        {
            var encoder = WhisperAccelerationAssets.ForActiveModel(whisper);
            if (encoder is null || encoder.Model.Id != id || !OperatingSystem.IsIOS())
            {
                throw new InvalidDataException("Whisper 模型已更换或不支持该加速包。");
            }
            using var lease = EncoderLock(encoder, true);
            if (action == "download")
            {
                await WhisperAccelerationAssets.InstallAsync(whisper, encoder, transfer, token).ConfigureAwait(false);
            }
            else if (action == "remove")
            {
                Directory.Delete(Path.Combine(whisper.DirectoryPath, encoder.TargetName), true);
            }
            else
            {
                throw new InvalidDataException("Unknown encoder action.");
            }
            return;
        }
        if (kind == "whisper")
        {
            if (action == "import")
            {
                var path = paths.Single();
                var files = Directory.Exists(path)
                    ? Directory.EnumerateFiles(path, "*.bin", new EnumerationOptions
                    {
                        AttributesToSkip = FileAttributes.ReparsePoint,
                        MatchCasing = MatchCasing.CaseInsensitive
                    }).Where(file => !file.EndsWith("-encoder-openvino.bin", StringComparison.OrdinalIgnoreCase))
                      .Order(StringComparer.Ordinal).ToArray()
                    : [path];
                if (files.Length == 0)
                {
                    throw new InvalidDataException("未找到 Whisper 模型文件。");
                }
                // Each GGML file is checked and published independently. Activate only after all imports succeed.
                var selection = new FileInfo(Path.Combine(path, "active-model"));
                var selected = selection.Exists && selection.LinkTarget is null
                    ? (await File.ReadAllTextAsync(selection.FullName, token).ConfigureAwait(false)).Trim() : null;
                WhisperModel? choice = null;
                foreach (var file in files)
                {
                    var imported = await whisper.ImportAsync(file, transfer, token).ConfigureAwait(false);
                    if (choice is null || imported.Id == selected)
                    {
                        choice = imported;
                    }
                }
                await whisper.ActivateAsync(choice!, token).ConfigureAwait(false);
                return;
            }
            var model = WhisperModels().Single(row => row.Id == id);
            switch (action)
            {
                case "download":
                    await whisper.DownloadAsync(model, transfer, token).ConfigureAwait(false);
                    break;
                case "activate":
                    await whisper.ActivateAsync(model, token).ConfigureAwait(false);
                    break;
                case "remove":
                    await whisper.UninstallAsync(model, token).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidDataException("Unknown Whisper action.");
            }
            return;
        }
        var package = speakers.Catalog.Single(item => item.Id == id && item.Kind.ToString().ToLowerInvariant() == kind);
        var report = new SpeechTransferProgress(progress, package.ByteLength);
        await (action switch
        {
            "activate" => speakers.ActivateAsync(package, token),
            "download" => speakers.DownloadAsync(package, report, token),
            "import" => speakers.ImportAsync(package, paths, report, token),
            "remove" => speakers.RemoveAsync(package, token),
            _ => throw new InvalidDataException("Unknown speaker model action.")
        }).ConfigureAwait(false);
    }

    private FileStream EncoderLock(WhisperAccelerationPackage package, bool exclusive) =>
        new(Path.Combine(whisper.DirectoryPath, package.TargetName + ".lock"), FileMode.OpenOrCreate,
            exclusive ? FileAccess.ReadWrite : FileAccess.Read, exclusive ? FileShare.None : FileShare.Read);

    private async Task ImportKoumoriAsync(string source, IProgress<double>? progress, CancellationToken token)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, "models", "koumori")).FullName;
        var temporary = Directory.CreateDirectory(Path.Combine(directory, Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var identity = await KoumoriModelIdentity.ReadAsync(source, token).ConfigureAwait(false);
            var files = identity.Files.Select(path => new FileInfo(path)).ToArray();
            var total = files.Sum(file => file.Length);
            long copied = 0;
            var buffer = new byte[131072];
            foreach (var file in files)
            {
                var path = KoumoriModelIdentity.ResolveFile(source, file.Name);
                await using var input = File.OpenRead(path);
                await using var output = File.Create(Path.Combine(temporary, file.Name));
                int read;
                while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    copied += read;
                    progress?.Report((double)copied / total);
                }
            }
            await using var verified = await KoumoriAnalyzer.LoadAsync(temporary, token).ConfigureAwait(false);
            var installed = Path.Combine(directory, identity.ManifestSha256);
            token.ThrowIfCancellationRequested();
            if (!Directory.Exists(installed))
            {
                Directory.Move(temporary, installed);
            }
            var pointer = Path.Combine(directory, "active");
            var stage = pointer + "." + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllTextAsync(stage, identity.ManifestSha256, token).ConfigureAwait(false);
                File.Move(stage, pointer, true);
            }
            finally
            {
                File.Delete(stage);
            }
        }
        finally
        {
            if (Directory.Exists(temporary))
            {
                Directory.Delete(temporary, true);
            }
        }
    }
}

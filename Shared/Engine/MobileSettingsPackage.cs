using System.IO.Compression;
using System.Text.Json;
using AegiNext.Core.Projects;

namespace AegiNext.Mobile.Engine;

internal static class MobileSettingsPackage
{
    private const string MANIFEST = "manifest.json";
    private const string PREFERENCES = "preferences.json";
    private const string EXPORTS = "export-presets.aegiexports";
    private const string TAGS = "subtitle-color-tags.json";
    private const string LAYOUTS = "layouts.json";
    private const string MCP = "mcp-settings.json";
    private const string STYLES = "subtitle-styles.aegistyles";
    private const string SCRIPTS = "effect-scripts.json";
    private const int PORTABLE_WORKSPACE_VERSION = 5;
    private const int LOCAL_PRESETS_VERSION = 6;
    private const int MIB = 1024 * 1024;
    private const int MAXIMUM_BYTES = 128 * MIB;
    private static readonly string[] sharedFiles = [MANIFEST, PREFERENCES, LAYOUTS];
    private static readonly Dictionary<string, int> budgets = new(StringComparer.Ordinal)
    {
        [MANIFEST] = 1024, [PREFERENCES] = 64 * 1024, [EXPORTS] = 4 * MIB, [LAYOUTS] = 4 * MIB,
        [TAGS] = 8 * MIB, [MCP] = 64 * 1024, [STYLES] = MAXIMUM_BYTES, [SCRIPTS] = 8 * MIB
    };
    private static readonly JsonDocumentOptions options = new() { AllowDuplicateProperties = false, MaxDepth = 32 };
    private static readonly HashSet<string> localPreferenceFields = new(StringComparer.Ordinal)
    {
        "TimelineHeaderWidth", "TimelineClassicTimingEnabled", "TimelineSnapEnabled", "TimelineStepEnabled",
        "TimelineAutoSeekEnabled", "TimelineSpectrumVisible", "TimelineWaveformVisible", "MaskSnapEnabled",
        "SubtitleListHideTimes", "SubtitleListHideDuration", "CollapsedEffectCategories", "AssetBrowser"
    };

    internal static byte[] Inspect(string source)
    {
        using var archive = Open(source);
        var version = Validate(archive);
        return EngineSnapshot.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", version);
            WriteJson(writer, "preferences", archive.GetEntry(PREFERENCES)!);
            if (archive.GetEntry(EXPORTS) is { } presets)
            {
                WriteJson(writer, "exportPresets", presets);
            }
            else
            {
                writer.WriteStartObject("exportPresets");
                writer.WriteNumber("version", 3);
                writer.WriteStartArray("presets");
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            if (archive.GetEntry(TAGS) is { } tags)
            {
                WriteJson(writer, "colorTags", tags);
            }
            writer.WriteEndObject();
        });
    }

    internal static byte[] Write(string source, string target, JsonElement preferences, JsonElement exports,
        bool portableWorkspace = false)
    {
        using var archive = Open(source);
        Validate(archive);
        if (preferences.ValueKind != JsonValueKind.Undefined)
        {
            ValidatePreferences(preferences);
        }
        if (exports.ValueKind != JsonValueKind.Undefined)
        {
            ValidateExports(exports);
        }
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var output = new ZipArchive(stream, ZipArchiveMode.Create);
                foreach (var entry in archive.Entries)
                {
                    if (portableWorkspace && entry.FullName is STYLES or SCRIPTS or EXPORTS)
                    {
                        continue;
                    }

                    var destination = output.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                    using var writer = destination.Open();
                    var replacement = entry.FullName switch
                    {
                        PREFERENCES => preferences,
                        EXPORTS => exports,
                        _ => default
                    };
                    if (portableWorkspace && entry.FullName is MANIFEST or PREFERENCES or LAYOUTS)
                    {
                        using var json = new Utf8JsonWriter(writer);
                        WritePortable(json, entry, replacement);
                        continue;
                    }

                    if (replacement.ValueKind == JsonValueKind.Undefined)
                    {
                        var bytes = Read(entry);
                        writer.Write(bytes);
                    }
                    else
                    {
                        using var json = new Utf8JsonWriter(writer);
                        replacement.WriteTo(json);
                    }
                }
            }
            using (var written = Open(temporary))
            {
                Validate(written);
            }
            File.Move(temporary, target, overwrite: true);
            return "{}"u8.ToArray();
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void WritePortable(Utf8JsonWriter writer, ZipArchiveEntry entry, JsonElement replacement)
    {
        writer.WriteStartObject();
        if (entry.FullName == MANIFEST)
        {
            writer.WriteNumber("version", LOCAL_PRESETS_VERSION);
        }
        else
        {
            using var original = replacement.ValueKind == JsonValueKind.Undefined ? ReadJson(entry) : null;
            var settings = original?.RootElement ?? replacement;
            foreach (var property in settings.EnumerateObject())
            {
                if (entry.FullName == LAYOUTS)
                {
                    if (property.Name is "Version" or "Presets")
                    {
                        property.WriteTo(writer);
                    }
                }
                else if (!localPreferenceFields.Contains(property.Name))
                {
                    if (property.Name == "Koumori")
                    {
                        writer.WriteStartObject(property.Name);
                        foreach (var koumori in property.Value.EnumerateObject())
                        {
                            if (koumori.Name is "Enabled" or "MaximumSnapMilliseconds")
                            {
                                koumori.WriteTo(writer);
                            }
                        }
                        writer.WriteEndObject();
                    }
                    else
                    {
                        property.WriteTo(writer);
                    }
                }
            }
        }
        writer.WriteEndObject();
    }

    private static ZipArchive Open(string path)
    {
        var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length > MAXIMUM_BYTES)
            {
                throw new InvalidDataException("用户设置包超过 128 MiB。");
            }
            return new(stream, ZipArchiveMode.Read);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static int Validate(ZipArchive archive)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            if (!budgets.TryGetValue(entry.FullName, out var maximum) || !names.Add(entry.FullName) || entry.Length > maximum)
            {
                throw new InvalidDataException("用户设置包含未知、重复或超出大小预算的文件。");
            }
            total = checked(total + entry.Length);
        }
        if (total > MAXIMUM_BYTES || !sharedFiles.All(names.Contains))
        {
            throw new InvalidDataException("用户设置包缺少必需文件或超过 128 MiB。");
        }
        using var manifest = ReadJson(archive.GetEntry(MANIFEST)!);
        var fields = manifest.RootElement.EnumerateObject().ToArray();
        if (fields.Length != 1 || fields[0].Name != "version" || !fields[0].Value.TryGetInt32(out var version) ||
            version is < 1 or > LOCAL_PRESETS_VERSION)
        {
            throw new InvalidDataException("用户设置包版本不受支持或清单无效。");
        }
        var expected = new HashSet<string>(sharedFiles, StringComparer.Ordinal);
        if (version < LOCAL_PRESETS_VERSION)
        {
            expected.Add(EXPORTS);
        }
        if (version < 3)
        {
            expected.Add(STYLES);
            expected.Add(SCRIPTS);
        }
        if (version == 2 || version >= 3 && names.Contains(TAGS))
        {
            expected.Add(TAGS);
        }
        if (version == 4 || version >= PORTABLE_WORKSPACE_VERSION && names.Contains(MCP))
        {
            expected.Add(MCP);
        }
        if (!expected.SetEquals(names))
        {
            throw new InvalidDataException("用户设置包文件与版本清单不一致。");
        }

        using var preferences = ReadJson(archive.GetEntry(PREFERENCES)!);
        ValidatePreferences(preferences.RootElement);
        if (archive.GetEntry(EXPORTS) is { } exportEntry)
        {
            using var exports = ReadJson(exportEntry);
            ValidateExports(exports.RootElement);
        }
        using var layouts = ReadJson(archive.GetEntry(LAYOUTS)!);
        ValidateVersion(layouts.RootElement, "Version", 1, 11);
        if (version >= PORTABLE_WORKSPACE_VERSION &&
            (layouts.RootElement.EnumerateObject().Count() != 2 ||
                !layouts.RootElement.TryGetProperty("Presets", out var presets) || presets.ValueKind != JsonValueKind.Array))
        {
            throw new InvalidDataException("Invalid portable layout presets.");
        }
        if (archive.GetEntry(TAGS) is { } tags)
        {
            using var document = ReadJson(tags);
            ValidateTags(document.RootElement);
        }
        if (archive.GetEntry(SCRIPTS) is { } scripts)
        {
            using var document = ReadJson(scripts);
        }
        if (archive.GetEntry(STYLES) is { } styles)
        {
            using var package = new ZipArchive(new MemoryStream(Read(styles)), ZipArchiveMode.Read);
            if (package.Entries.Count == 0)
            {
                throw new InvalidDataException("样式库为空或已损坏。");
            }
        }
        if (archive.GetEntry(MCP) is { } mcp)
        {
            using var document = ReadJson(mcp);
        }
        return version;
    }

    private static void ValidatePreferences(JsonElement preferences) => ValidateVersion(preferences, "Version", 1, 1);

    private static void ValidateExports(JsonElement exports)
    {
        ValidateVersion(exports, "version", 1, 3);
        if (!exports.TryGetProperty("presets", out var values) || values.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("缺少压制预设列表。");
        }
    }

    private static void ValidateTags(JsonElement document)
    {
        ValidateVersion(document, "version", 1, 1);
        if (!document.TryGetProperty("tags", out var rows) || rows.ValueKind != JsonValueKind.Array ||
            rows.GetArrayLength() > SubtitleColorTagValidator.MAXIMUM_TAGS)
        {
            throw new InvalidDataException("字幕颜色标记无效。");
        }
        var identities = new HashSet<Guid>();
        foreach (var row in rows.EnumerateArray())
        {
            var tag = new SubtitleColorTag
            {
                Id = row.GetProperty("id").GetGuid(),
                Name = row.RequiredString("name"),
                ColorHex = row.RequiredString("colorHex")
            };
            SubtitleColorTagValidator.Validate(tag);
            if (!identities.Add(tag.Id))
            {
                throw new InvalidDataException("字幕颜色标记的 ID 重复。");
            }
        }
    }

    private static void ValidateVersion(JsonElement value, string key, int minimum, int maximum)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(key, out var property) ||
            !property.TryGetInt32(out var version) || version < minimum || version > maximum)
        {
            throw new InvalidDataException("设置文件的版本无效或不受支持。");
        }
    }

    private static void WriteJson(Utf8JsonWriter writer, string name, ZipArchiveEntry entry)
    {
        using var document = ReadJson(entry);
        writer.WritePropertyName(name);
        document.RootElement.WriteTo(writer);
    }

    private static JsonDocument ReadJson(ZipArchiveEntry entry) => JsonDocument.Parse(Read(entry), options);

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        var bytes = new byte[checked((int)entry.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
        {
            throw new InvalidDataException("设置文件解压长度与 ZIP 声明不一致。");
        }
        return bytes;
    }
}

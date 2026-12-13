using System.Text.Json;

namespace Offside.Core.Settings;

/// <summary>
/// Guarda as definições num ficheiro JSON, com as enumerações pelo nome. Um valor desconhecido
/// (de outra versão, ou escrito à mão) volta ao valor por omissão só nesse campo.
/// </summary>
public sealed class SettingsStore(string filePath)
{
    private const string LatencyKey = "latency";
    private const string FrameRateKey = "frameRate";
    private const string FormatKey = "format";
    private const string HardwareDecodingKey = "hardwareDecoding";
    private const string StatsKey = "stats";
    private const string VideoFitKey = "videoFit";
    private const string DiagnosticsKey = "diagnostics";
    private const string LanguageKey = "language";
    private const string VolumeKey = "volume";

    /// <summary>Avisa depois de cada <see cref="Save"/>, com as definições guardadas.</summary>
    public event Action<PlayerSettings>? Changed;

    /// <summary>Sem ficheiro, ou com um ficheiro estragado, ficam as definições por omissão.</summary>
    public PlayerSettings Load()
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(filePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new PlayerSettings();
        }

        try
        {
            using var document = JsonDocument.Parse(bytes);
            return Read(document.RootElement);
        }
        catch (JsonException)
        {
            return new PlayerSettings();
        }
    }

    public void Save(PlayerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString(LatencyKey, settings.Latency.ToString());
            writer.WriteString(FrameRateKey, settings.FrameRate.ToString());
            writer.WriteString(FormatKey, settings.Format.ToString());
            writer.WriteBoolean(HardwareDecodingKey, settings.HardwareDecoding);
            writer.WriteString(StatsKey, settings.Stats.ToString());
            writer.WriteString(VideoFitKey, settings.VideoFit.ToString());
            writer.WriteBoolean(DiagnosticsKey, settings.Diagnostics);
            if (settings.Language is null) writer.WriteNull(LanguageKey);
            else writer.WriteString(LanguageKey, settings.Language);
            writer.WriteNumber(VolumeKey, settings.Volume);
            writer.WriteEndObject();
        }
        AtomicFile.WriteAllBytes(filePath, buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        Changed?.Invoke(settings);
    }

    private static PlayerSettings Read(JsonElement root)
    {
        var defaults = new PlayerSettings();
        if (root.ValueKind != JsonValueKind.Object) return defaults;
        return new PlayerSettings(
            Latency: EnumOf(root, LatencyKey, defaults.Latency),
            FrameRate: EnumOf(root, FrameRateKey, defaults.FrameRate),
            Format: EnumOf(root, FormatKey, defaults.Format),
            HardwareDecoding: BoolOf(root, HardwareDecodingKey, defaults.HardwareDecoding),
            Stats: EnumOf(root, StatsKey, defaults.Stats),
            VideoFit: EnumOf(root, VideoFitKey, defaults.VideoFit),
            Diagnostics: BoolOf(root, DiagnosticsKey, defaults.Diagnostics),
            Language: LanguageOf(root),
            Volume: VolumeOf(root, defaults.Volume));
    }

    /// <summary>Só aceita o nome exato de um valor; números e nomes desconhecidos dão o valor por omissão.</summary>
    private static T EnumOf<T>(JsonElement root, string key, T fallback) where T : struct, Enum
    {
        if (!root.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String) return fallback;
        var name = value.GetString();
        foreach (var candidate in Enum.GetValues<T>())
        {
            if (candidate.ToString() == name) return candidate;
        }
        return fallback;
    }

    private static bool BoolOf(JsonElement root, string key, bool fallback) =>
        root.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;

    private static string? LanguageOf(JsonElement root)
    {
        if (!root.TryGetProperty(LanguageKey, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var language = value.GetString()?.Trim();
        return string.IsNullOrEmpty(language) ? null : language;
    }

    private static int VolumeOf(JsonElement root, int fallback) =>
        root.TryGetProperty(VolumeKey, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var volume)
            ? Math.Clamp(volume, 0, 100)
            : fallback;
}

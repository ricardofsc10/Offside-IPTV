using System.Text.Json;

namespace Offside.App.Mpv;

/// <summary>Uma faixa do <c>track-list</c> do mpv.</summary>
public sealed record MpvTrack(
    long Id,
    string Type,
    string? Title,
    string? Language,
    bool Selected,
    bool Forced,
    bool Default,
    string? Codec,
    int? Width,
    int? Height,
    double? Fps,
    int? Channels);

public static class MpvTracks
{
    /// <summary>O mpv dá o <c>track-list</c> como JSON quando é lido como texto.</summary>
    public static IReadOnlyList<MpvTrack> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
            var tracks = new List<MpvTrack>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var id) || !item.TryGetProperty("type", out var type)) continue;
                tracks.Add(new MpvTrack(
                    id.GetInt64(),
                    type.GetString() ?? "",
                    Text(item, "title"),
                    Text(item, "lang"),
                    Flag(item, "selected"),
                    Flag(item, "forced"),
                    Flag(item, "default"),
                    Text(item, "codec"),
                    Int(item, "demux-w"),
                    Int(item, "demux-h"),
                    Number(item, "demux-fps"),
                    Int(item, "demux-channel-count")));
            }
            return tracks;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Flag(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static int? Int(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static double? Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}

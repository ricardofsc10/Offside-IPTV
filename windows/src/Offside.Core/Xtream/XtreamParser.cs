using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Offside.Core.Xtream;

/// <summary>
/// Lê as respostas Xtream. Os servidores variam muito: o mesmo campo pode vir como número,
/// texto, nulo ou até lista vazia, por isso todos os campos passam por <see cref="Flex"/>.
/// </summary>
public static class XtreamParser
{
    // Quase todos os servidores enviam a extensão. Sem ela, MP4 é a mais comum.
    private const string DefaultExtension = "mp4";

    private static readonly HashSet<string> NonLiveTypes = ["movie", "series", "radio_streams"];

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static AccountInfo ParseAccount(string text) =>
        WithObject(text, root =>
        {
            if (!root.TryGetProperty("user_info", out var user) || user.ValueKind != JsonValueKind.Object)
            {
                throw new XtreamException.MalformedResponse();
            }
            if (Text(user, "auth") != "1") throw new XtreamException.InvalidCredentials();

            var status = Text(user, "status");
            if (status is not null && !string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase))
            {
                throw new XtreamException.AccountInactive(status);
            }
            return new AccountInfo(
                status,
                ToLong(Text(user, "exp_date")),
                ToInt(Text(user, "max_connections")),
                ToInt(Text(user, "active_cons")),
                AllowedFormats(user));
        });

    public static IReadOnlyList<XtreamCategory> ParseCategories(string text) =>
        WithRoot(text, root =>
        {
            if (root.ValueKind != JsonValueKind.Array) throw new XtreamException.MalformedResponse();
            var categories = new List<XtreamCategory>();
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) throw new XtreamException.MalformedResponse();
                var id = Text(item, "category_id");
                var name = Text(item, "category_name");
                if (id is null || name is null) continue;
                categories.Add(new XtreamCategory(id, name));
            }
            return categories;
        });

    /// <summary>
    /// Lê os canais um a um, sem carregar a resposta inteira em memória. O <paramref name="stream"/> tem
    /// de ficar aberto enquanto a sequência é percorrida. Um formato inválido só falha ao chegar a esse ponto.
    /// </summary>
    public static IAsyncEnumerable<LiveChannel> Channels(Stream stream, CancellationToken ct = default) =>
        ReadArray<LiveChannel>(stream, ToChannel, ct);

    /// <summary>Lê os filmes um a um, como <see cref="Channels"/>.</summary>
    public static IAsyncEnumerable<Movie> Movies(Stream stream, CancellationToken ct = default) =>
        ReadArray<Movie>(stream, ToMovie, ct);

    /// <summary>Lê as séries uma a uma, como <see cref="Channels"/>.</summary>
    public static IAsyncEnumerable<Series> Series(Stream stream, CancellationToken ct = default) =>
        ReadArray<Series>(stream, ToSeries, ct);

    /// <summary>
    /// Episódios de uma série, ordenados por temporada e número. Os servidores enviam <c>episodes</c>
    /// como objeto com uma lista por temporada ou como lista de listas.
    /// </summary>
    public static IReadOnlyList<Episode> ParseSeriesEpisodes(string text) =>
        WithObject(text, root =>
        {
            var episodes = new List<Episode>();
            if (root.TryGetProperty("episodes", out var groups))
            {
                if (groups.ValueKind == JsonValueKind.Object)
                {
                    foreach (var season in groups.EnumerateObject()) AddEpisodes(episodes, season.Value, season.Name);
                }
                else if (groups.ValueKind == JsonValueKind.Array)
                {
                    foreach (var list in groups.EnumerateArray()) AddEpisodes(episodes, list, null);
                }
            }
            return episodes
                .DistinctBy(e => e.Id)
                .OrderBy(e => e.Season)
                .ThenBy(e => e.Number ?? int.MaxValue)
                .ToList();
        });

    /// <summary>Detalhe de um filme. Um servidor sem dados envia <c>info</c> como lista vazia.</summary>
    public static MovieInfo ParseMovieInfo(string text) =>
        WithObject(text, root =>
        {
            if (!root.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object)
            {
                return new MovieInfo(null, null, null, null, null);
            }
            return new MovieInfo(
                Text(info, "plot") ?? Text(info, "description"),
                Duration(info),
                Text(info, "releasedate") ?? Text(info, "release_date"),
                Text(info, "genre"),
                Text(info, "movie_image") ?? Text(info, "cover_big"));
        });

    /// <summary>
    /// O conteúdo de um valor simples, como texto. Nulo, listas e objetos dão texto vazio;
    /// verdadeiro e falso dão "1" e "0", como os servidores que enviam números.
    /// </summary>
    internal static string Flex(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        JsonValueKind.Number => element.GetRawText(),
        JsonValueKind.True => "1",
        JsonValueKind.False => "0",
        _ => "",
    };

    internal static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Equals("null", StringComparison.OrdinalIgnoreCase)
            ? null
            : trimmed;
    }

    private static async IAsyncEnumerable<T> ReadArray<T>(
        Stream stream,
        Func<JsonElement, T?> map,
        [EnumeratorCancellation] CancellationToken ct = default)
        where T : class
    {
        var items = JsonSerializer.DeserializeAsyncEnumerable(stream, XtreamJsonContext.Default.JsonElement, ct);
        await using var enumerator = items.GetAsyncEnumerator(ct);
        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync();
            }
            catch (JsonException)
            {
                // O erro original pode citar conteúdo, por isso é descartado.
                throw new XtreamException.MalformedResponse();
            }
            if (!hasNext) yield break;

            var element = enumerator.Current;
            if (element.ValueKind != JsonValueKind.Object) throw new XtreamException.MalformedResponse();
            var mapped = map(element);
            if (mapped is not null) yield return mapped;
        }
    }

    private static LiveChannel? ToChannel(JsonElement item)
    {
        var type = Text(item, "stream_type")?.ToLowerInvariant();
        if (type is not null && NonLiveTypes.Contains(type)) return null;
        var streamId = ToLong(Text(item, "stream_id"));
        var name = Text(item, "name");
        if (streamId is null || name is null) return null;

        var archiveDays = ToInt(Text(item, "tv_archive_duration"));
        return new LiveChannel(
            streamId.Value,
            ToInt(Text(item, "num")),
            name,
            Text(item, "category_id"),
            Text(item, "stream_icon"),
            Text(item, "epg_channel_id"),
            archiveDays > 0 && Text(item, "tv_archive") == "1" ? archiveDays : null);
    }

    private static Movie? ToMovie(JsonElement item)
    {
        var streamId = ToLong(Text(item, "stream_id"));
        var name = Text(item, "name");
        if (streamId is null || name is null) return null;
        return new Movie(
            streamId.Value,
            name,
            Text(item, "category_id"),
            Text(item, "stream_icon"),
            Text(item, "container_extension")?.ToLowerInvariant() ?? DefaultExtension,
            Text(item, "rating"),
            ToLong(Text(item, "added")));
    }

    private static Series? ToSeries(JsonElement item)
    {
        var seriesId = ToLong(Text(item, "series_id"));
        var name = Text(item, "name");
        if (seriesId is null || name is null) return null;
        return new Series(
            seriesId.Value,
            name,
            Text(item, "category_id"),
            Text(item, "cover"),
            Text(item, "plot"),
            Text(item, "releaseDate") ?? Text(item, "release_date"),
            Text(item, "rating"),
            ToLong(Text(item, "last_modified")));
    }

    private static void AddEpisodes(List<Episode> episodes, JsonElement list, string? seasonKey)
    {
        if (list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (ToEpisode(item, seasonKey) is { } episode) episodes.Add(episode);
            }
        }
        else if (ToEpisode(list, seasonKey) is { } episode)
        {
            episodes.Add(episode);
        }
    }

    private static Episode? ToEpisode(JsonElement item, string? seasonKey)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        var id = ToLong(Text(item, "id"));
        if (id is null) return null;

        var hasInfo = item.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object;
        return new Episode(
            id.Value,
            ToInt(Text(item, "season")) ?? ToInt(seasonKey) ?? 0,
            ToInt(Text(item, "episode_num")),
            Text(item, "title"),
            Text(item, "container_extension")?.ToLowerInvariant() ?? DefaultExtension,
            hasInfo ? Duration(info) : null,
            hasInfo ? Text(info, "plot") : null,
            hasInfo ? Text(info, "movie_image") : null);
    }

    private static int? Duration(JsonElement info)
    {
        var seconds = ToInt(Text(info, "duration_secs"));
        if (seconds > 0) return seconds;
        var text = Text(info, "duration");
        return text is null ? null : ParseDuration(text);
    }

    /// <summary>Duração em <c>HH:MM:SS</c> ou <c>MM:SS</c>.</summary>
    private static int? ParseDuration(string text)
    {
        var parts = text.Split(':');
        if (parts.Length is < 2 or > 3) return null;
        var total = 0;
        foreach (var part in parts)
        {
            var value = ToInt(part.Trim());
            if (value is null) return null;
            total = total * 60 + value.Value;
        }
        return total > 0 ? total : null;
    }

    private static List<string> AllowedFormats(JsonElement user)
    {
        var formats = new List<string>();
        if (!user.TryGetProperty("allowed_output_formats", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return formats;
        }
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                formats.Add(Flex(item).ToLowerInvariant());
            }
        }
        return formats;
    }

    /// <summary>O valor de um campo, já limpo. O objeto tem de ser um objeto JSON.</summary>
    private static string? Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) ? Clean(Flex(value)) : null;

    private static long? ToLong(string? text) =>
        long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static int? ToInt(string? text) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static T WithObject<T>(string text, Func<JsonElement, T> read) =>
        WithRoot(text, root =>
        {
            if (root.ValueKind != JsonValueKind.Object) throw new XtreamException.MalformedResponse();
            return read(root);
        });

    private static T WithRoot<T>(string text, Func<JsonElement, T> read)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, DocumentOptions);
        }
        catch (JsonException)
        {
            throw new XtreamException.MalformedResponse();
        }
        using (document)
        {
            return read(document.RootElement);
        }
    }
}

/// <summary>Sem reflexão, para a app poder ser publicada com trimming.</summary>
[JsonSourceGenerationOptions(AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(JsonElement))]
internal partial class XtreamJsonContext : JsonSerializerContext
{
}

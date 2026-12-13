using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Offside.Core.Xtream;

/// <summary>
/// Fala com a API Xtream. Os URLs têm as credenciais, por isso nunca vão para os registos nem
/// para as mensagens de erro. O <see cref="HttpClient.Timeout"/> vale também para cada leitura do corpo.
/// </summary>
public sealed class XtreamClient(HttpClient http) : IXtreamSource, IVodSource
{
    /// <summary>O tamanho dos lotes quando quem chama não tem preferência.</summary>
    public const int DefaultBatchSize = 500;

    private const int ProbeBytes = 16 * 1024;

    public async Task<AccountInfo> LoginAsync(XtreamCredentials credentials, CancellationToken ct = default) =>
        XtreamParser.ParseAccount(await FetchTextAsync(ApiUrl(credentials, null), ct).ConfigureAwait(false));

    public async Task<IReadOnlyList<XtreamCategory>> CategoriesAsync(
        XtreamCredentials credentials,
        CancellationToken ct = default) =>
        XtreamParser.ParseCategories(
            await FetchTextAsync(ApiUrl(credentials, "get_live_categories"), ct).ConfigureAwait(false));

    /// <summary>Lê todos os canais por lotes, sem manter a resposta em memória, e devolve o total.</summary>
    public async Task<int> ForEachChannelBatchAsync(
        XtreamCredentials credentials,
        int batchSize,
        Func<IReadOnlyList<LiveChannel>, Task> onBatch,
        CancellationToken ct = default) =>
        await ForEachBatchAsync<LiveChannel>(
            ApiUrl(credentials, "get_live_streams"), batchSize, XtreamParser.Channels, onBatch, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<XtreamCategory>> MovieCategoriesAsync(
        XtreamCredentials credentials,
        CancellationToken ct = default) =>
        XtreamParser.ParseCategories(
            await FetchTextAsync(ApiUrl(credentials, "get_vod_categories"), ct).ConfigureAwait(false));

    public async Task<IReadOnlyList<XtreamCategory>> SeriesCategoriesAsync(
        XtreamCredentials credentials,
        CancellationToken ct = default) =>
        XtreamParser.ParseCategories(
            await FetchTextAsync(ApiUrl(credentials, "get_series_categories"), ct).ConfigureAwait(false));

    public async Task<int> ForEachMovieBatchAsync(
        XtreamCredentials credentials,
        int batchSize,
        Func<IReadOnlyList<Movie>, Task> onBatch,
        CancellationToken ct = default) =>
        await ForEachBatchAsync<Movie>(
            ApiUrl(credentials, "get_vod_streams"), batchSize, XtreamParser.Movies, onBatch, ct).ConfigureAwait(false);

    public async Task<int> ForEachSeriesBatchAsync(
        XtreamCredentials credentials,
        int batchSize,
        Func<IReadOnlyList<Series>, Task> onBatch,
        CancellationToken ct = default) =>
        await ForEachBatchAsync<Series>(
            ApiUrl(credentials, "get_series"), batchSize, XtreamParser.Series, onBatch, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<Episode>> SeriesEpisodesAsync(
        XtreamCredentials credentials,
        long seriesId,
        CancellationToken ct = default)
    {
        var url = ApiUrl(credentials, "get_series_info", ("series_id", Invariant(seriesId)));
        return XtreamParser.ParseSeriesEpisodes(await FetchTextAsync(url, ct).ConfigureAwait(false));
    }

    public async Task<MovieInfo> MovieInfoAsync(XtreamCredentials credentials, long streamId, CancellationToken ct = default)
    {
        var url = ApiUrl(credentials, "get_vod_info", ("vod_id", Invariant(streamId)));
        return XtreamParser.ParseMovieInfo(await FetchTextAsync(url, ct).ConfigureAwait(false));
    }

    /// <summary>URL de um filme ou episódio. Contém as credenciais, por isso nunca vai para os registos.</summary>
    public string MediaUrl(XtreamCredentials credentials, MediaKind kind, long id, string extension) =>
        PathUrl(credentials, kind.Path(), $"{Invariant(id)}.{extension}");

    /// <summary>URL de um canal em direto. Contém as credenciais, por isso nunca vai para os registos.</summary>
    public string StreamUrl(XtreamCredentials credentials, long streamId, StreamFormat format) =>
        PathUrl(credentials, "live", $"{Invariant(streamId)}.{format.Extension()}");

    /// <summary>
    /// Abre um canal e lê os primeiros bytes, para confirmar que os streams respondem e não só a API.
    /// Devolve os milissegundos até chegarem os dados.
    /// </summary>
    public async Task<long> ProbeStreamAsync(
        XtreamCredentials credentials,
        long streamId,
        StreamFormat format,
        CancellationToken ct = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        if (!Uri.TryCreate(StreamUrl(credentials, streamId, format), UriKind.Absolute, out var url))
        {
            throw new XtreamException.Network();
        }
        using (var response = await OpenAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            await GuardedAsync(
                async () =>
                {
                    await using var body = await BodyAsync(response, ct).ConfigureAwait(false);
                    var read = await body.ReadAsync(new byte[ProbeBytes], ct).ConfigureAwait(false);
                    if (read <= 0) throw new XtreamException.MalformedResponse();
                    return read;
                },
                ct).ConfigureAwait(false);
        }
        return (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
    }

    private async Task<int> ForEachBatchAsync<T>(
        Uri url,
        int batchSize,
        Func<Stream, CancellationToken, IAsyncEnumerable<T>> parse,
        Func<IReadOnlyList<T>, Task> onBatch,
        CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        ArgumentNullException.ThrowIfNull(onBatch);
        var capacity = Math.Min(batchSize, DefaultBatchSize);

        using var response = await OpenAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        return await GuardedAsync(
            async () =>
            {
                await using var body = await BodyAsync(response, ct).ConfigureAwait(false);
                var total = 0;
                var batch = new List<T>(capacity);
                await foreach (var item in parse(body, ct).ConfigureAwait(false))
                {
                    batch.Add(item);
                    if (batch.Count < batchSize) continue;
                    await onBatch(batch).ConfigureAwait(false);
                    total += batch.Count;
                    batch = new List<T>(capacity);
                }
                if (batch.Count > 0)
                {
                    await onBatch(batch).ConfigureAwait(false);
                    total += batch.Count;
                }
                return total;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>As respostas de texto são pequenas: lidas de uma vez, ficam dentro do limite do HttpClient.</summary>
    private async Task<string> FetchTextAsync(Uri url, CancellationToken ct)
    {
        using var response = await OpenAsync(url, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        return await GuardedAsync(() => response.Content.ReadAsStringAsync(ct), ct).ConfigureAwait(false);
    }

    private async Task<Stream> BodyAsync(HttpResponseMessage response, CancellationToken ct) =>
        new IdleTimeoutStream(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), http.Timeout);

    private async Task<HttpResponseMessage> OpenAsync(Uri url, HttpCompletionOption completion, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        var response = await GuardedAsync(() => http.SendAsync(request, completion, ct), ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode) return response;

        var code = (int)response.StatusCode;
        response.Dispose();
        if (code is 401 or 403) throw new XtreamException.InvalidCredentials();
        throw new XtreamException.ServerError(code);
    }

    /// <summary>
    /// Traduz os erros sem manter a causa original, que pode citar o URL. Um cancelamento pedido
    /// por quem chama passa como está; qualquer outro é o limite de tempo.
    /// </summary>
    private static async Task<T> GuardedAsync<T>(Func<Task<T>> block, CancellationToken ct)
    {
        try
        {
            return await block().ConfigureAwait(false);
        }
        catch (XtreamException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new XtreamException.Timeout();
        }
        catch (HttpRequestException)
        {
            throw new XtreamException.Network();
        }
        catch (IOException)
        {
            throw new XtreamException.Network();
        }
        catch (JsonException)
        {
            throw new XtreamException.MalformedResponse();
        }
        catch (FormatException)
        {
            throw new XtreamException.MalformedResponse();
        }
    }

    private static Uri ApiUrl(XtreamCredentials credentials, string? action, params (string Name, string Value)[] extra)
    {
        var query = new StringBuilder();
        AddQuery(query, "username", credentials.Username);
        AddQuery(query, "password", credentials.Password);
        if (action is not null) AddQuery(query, "action", action);
        foreach (var (name, value) in extra) AddQuery(query, name, value);
        return ToUri($"{Base(credentials)}/player_api.php?{query}");
    }

    private static string PathUrl(XtreamCredentials credentials, string folder, string file) =>
        string.Join(
            '/',
            Base(credentials),
            folder,
            Uri.EscapeDataString(credentials.Username),
            Uri.EscapeDataString(credentials.Password),
            Uri.EscapeDataString(file));

    private static void AddQuery(StringBuilder query, string name, string value)
    {
        if (query.Length > 0) query.Append('&');
        query.Append(name).Append('=').Append(Uri.EscapeDataString(value));
    }

    /// <summary>O endereço do servidor, sem barra final. Um endereço inválido é um erro de rede.</summary>
    private static string Base(XtreamCredentials credentials)
    {
        if (!Uri.TryCreate(credentials.Server, UriKind.Absolute, out var server)
            || (server.Scheme != Uri.UriSchemeHttp && server.Scheme != Uri.UriSchemeHttps))
        {
            throw new XtreamException.Network();
        }
        return server.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    private static Uri ToUri(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) ? uri : throw new XtreamException.Network();

    private static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);
}

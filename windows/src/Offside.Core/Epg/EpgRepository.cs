using System.IO.Compression;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using Offside.Core.Library;

namespace Offside.Core.Epg;

/// <summary>Só números, para o registo.</summary>
public sealed record EpgImportReport(int Channels, int Programs, EpgLinkReport Link, long DownloadMs, long TotalMs)
{
    public string LogLine() =>
        $"epgSync channels={Channels} programs={Programs} linkedById={Link.ById} linkedByName={Link.ByName} " +
        $"unlinked={Link.Unlinked} parseMs={DownloadMs} ms={TotalMs}";
}

/// <summary>
/// Uma falha a importar o guia, com um código fixo: <c>invalid address</c>, <c>http NNN</c>,
/// <c>network timeout|dns|connect|tls|socket|io</c>, <c>malformed</c> ou <c>empty</c>. Nunca tem o endereço.
/// </summary>
public sealed class EpgException(string reason) : Exception(reason)
{
    public string Reason { get; } = reason;
}

/// <summary>
/// Descarrega o guia XMLTV do endereço das definições, guarda a janela que interessa e liga os
/// canais do guia aos do fornecedor. Nunca regista o endereço, porque pode ter credenciais.
/// </summary>
public sealed class EpgRepository
{
    private const long RefreshMs = 12L * 60 * 60 * 1000;
    private const long KeepBeforeMs = 3L * 60 * 60 * 1000;
    private const long KeepAfterMs = 36L * 60 * 60 * 1000;

    private const string LinkedChannelsSql = """
        SELECT ch.streamId, ch.number, ch.name, ch.categoryId, ch.iconUrl, ch.position,
            (f.streamId IS NOT NULL) AS favorite
        FROM channels ch
        JOIN epg_links l ON l.streamId = ch.streamId
        LEFT JOIN favorites f ON f.streamId = ch.streamId
        LEFT JOIN categories c ON c.id = ch.categoryId
        WHERE l.channelId IN {0} AND (c.hidden IS NULL OR c.hidden = 0)
        ORDER BY ch.position
        """;

    private readonly LibraryDatabase database;
    private readonly HttpClient http;
    private readonly Func<long> clock;

    public EpgRepository(LibraryDatabase database, HttpClient http, Func<long>? clock = null)
    {
        this.database = database;
        this.http = http;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public async Task<bool> IsRefreshDueAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (await InfoAsync(ct).ConfigureAwait(false) is not { } info) return true;
        var now = clock();
        return info.SourceKey != SourceKey(url) || now < info.ImportedAt || now - info.ImportedAt >= RefreshMs;
    }

    public async Task<EpgImportReport> RefreshAsync(string url, CancellationToken ct = default)
    {
        var startedAt = clock();
        var windowStart = startedAt - KeepBeforeMs;
        var windowEnd = startedAt + KeepAfterMs;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new EpgException("invalid address");
        }

        var channels = new List<XmltvChannel>();
        var programs = new List<XmltvProgram>();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new EpgException($"http {(int)response.StatusCode}");
            using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            // A leitura é síncrona: cancelar fecha a resposta, para não ficar à espera do servidor.
            using var abort = ct.Register(response.Dispose);
            await Task.Run(
                () =>
                {
                    using var input = UnzipIfNeeded(body);
                    XmltvParser.Parse(
                        input,
                        (start, stop) =>
                        {
                            ct.ThrowIfCancellationRequested();
                            return stop > windowStart && start < windowEnd;
                        },
                        channels.Add,
                        programs.Add);
                },
                ct).ConfigureAwait(false);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (EpgException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // Sem cancelamento pedido, é o tempo limite do HttpClient.
            throw new EpgException("network timeout");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException or AuthenticationException
            or InvalidDataException)
        {
            throw new EpgException("network " + NetworkReason(e));
        }
        var parsedAt = clock();
        if (channels.Count == 0 && programs.Count == 0) throw new EpgException("empty");

        // Um guia pode repetir o mesmo programa. A chave é o canal e a hora de início.
        var uniquePrograms = programs.DistinctBy(it => (it.ChannelId, it.StartMs)).ToList();
        var uniqueChannels = channels.DistinctBy(it => it.Id).ToList();
        var sourceKey = SourceKey(url);
        await database.WriteAsync(
            DataChange.Epg,
            (c, tx) =>
            {
                c.Execute(tx, "DELETE FROM epg_programs");
                c.Execute(tx, "DELETE FROM epg_channels");
                using (var insert = c.Command(tx, "INSERT INTO epg_channels (id, names) VALUES ($id, $names)"))
                {
                    insert.Declare("$id", "$names");
                    foreach (var channel in uniqueChannels)
                    {
                        insert.Set("$id", channel.Id);
                        insert.Set("$names", string.Join("\n", channel.Names));
                        insert.ExecuteNonQuery();
                    }
                }
                using (var insert = c.Command(
                    tx,
                    """
                    INSERT INTO epg_programs (channelId, startMs, stopMs, title, description, sport)
                    VALUES ($channelId, $startMs, $stopMs, $title, $description, $sport)
                    """))
                {
                    insert.Declare("$channelId", "$startMs", "$stopMs", "$title", "$description", "$sport");
                    foreach (var program in uniquePrograms)
                    {
                        insert.Set("$channelId", program.ChannelId);
                        insert.Set("$startMs", program.StartMs);
                        insert.Set("$stopMs", program.StopMs);
                        insert.Set("$title", program.Title);
                        insert.Set("$description", program.Description);
                        insert.Set("$sport", Sql.Bit(program.Sport));
                        insert.ExecuteNonQuery();
                    }
                }
                c.Execute(
                    tx,
                    """
                    INSERT OR REPLACE INTO epg_info (id, importedAt, sourceKey, channels, programs, linked)
                    VALUES (1, $importedAt, $sourceKey, $channels, $programs, 0)
                    """,
                    ("$importedAt", startedAt),
                    ("$sourceKey", sourceKey),
                    ("$channels", uniqueChannels.Count),
                    ("$programs", uniquePrograms.Count));
            },
            ct).ConfigureAwait(false);
        var link = await RelinkAsync(ct).ConfigureAwait(false);
        return new EpgImportReport(uniqueChannels.Count, uniquePrograms.Count, link, parsedAt - startedAt, clock() - startedAt);
    }

    /// <summary>Volta a ligar os canais. Também é preciso depois de cada sincronização dos canais.</summary>
    public Task<EpgLinkReport> RelinkAsync(CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.Epg,
            (c, tx) =>
            {
                var guide = c.Query(
                    tx,
                    "SELECT id, names FROM epg_channels",
                    r => new XmltvChannel(r.GetString(0), r.GetString(1).Split('\n', StringSplitOptions.RemoveEmptyEntries)));
                var library = c.Query(
                    tx,
                    "SELECT streamId, epgChannelId, name FROM channels",
                    r => new ChannelEpgKey(r.GetInt64(0), r.StringOrNull(1), r.GetString(2)));
                var (links, report) = EpgMatcher.Link(library, guide);
                c.Execute(tx, "DELETE FROM epg_links");
                using (var insert = c.Command(tx, "INSERT INTO epg_links (streamId, channelId) VALUES ($streamId, $channelId)"))
                {
                    insert.Declare("$streamId", "$channelId");
                    foreach (var (streamId, channelId) in links)
                    {
                        insert.Set("$streamId", streamId);
                        insert.Set("$channelId", channelId);
                        insert.ExecuteNonQuery();
                    }
                }
                c.Execute(tx, "UPDATE epg_info SET linked = $linked WHERE id = 1", ("$linked", links.Count));
                return report;
            },
            ct);

    public Task<EpgGuide> LoadGuideAsync(CancellationToken ct = default)
    {
        var now = clock();
        return database.ReadAsync(
            c =>
            {
                var links = new Dictionary<long, string>();
                foreach (var (streamId, channelId) in c.Query(
                    null,
                    "SELECT streamId, channelId FROM epg_links",
                    r => (r.GetInt64(0), r.GetString(1))))
                {
                    links[streamId] = channelId;
                }
                if (links.Count == 0) return EpgGuide.Empty;
                // Só os que ainda não acabaram e só de canais ligados, para o guia em memória ficar pequeno.
                var rows = c.Query(
                    null,
                    """
                    SELECT channelId, startMs, stopMs, title, sport FROM epg_programs
                    WHERE stopMs > $nowMs AND channelId IN (SELECT DISTINCT channelId FROM epg_links)
                    ORDER BY channelId, startMs
                    """,
                    r => new EpgProgram(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.Bool(4)),
                    ("$nowMs", now));
                var programs = new Dictionary<string, IReadOnlyList<EpgProgram>>(StringComparer.Ordinal);
                foreach (var group in rows.GroupBy(it => it.ChannelId, StringComparer.Ordinal))
                {
                    programs[group.Key] = group.ToList();
                }
                return new EpgGuide(links, programs);
            },
            ct);
    }

    /// <summary>
    /// Um canal por cada programa de desporto a dar agora, o primeiro da lista do fornecedor.
    /// As versões HD, FHD e 4K do mesmo canal ligam-se ao mesmo canal do guia e só aparecem uma vez.
    /// </summary>
    public async Task<IReadOnlyList<(ChannelRow Channel, EpgProgram Program)>> SportNowAsync(
        EpgGuide guide,
        long nowMs,
        int limit,
        CancellationToken ct = default)
    {
        var programs = guide.SportNow(nowMs);
        if (programs.Count == 0) return [];
        var channels = await database.ReadAsync(
            c =>
            {
                var rows = new List<ChannelRow>();
                foreach (var chunk in programs.Keys.Chunk(Sql.IdsPerQuery))
                {
                    var args = new List<(string Name, object? Value)>();
                    var ids = Sql.InList("id", chunk, args);
                    rows.AddRange(c.Query(null, string.Format(LinkedChannelsSql, ids), LibraryRepository.ReadRow, args.ToArray()));
                }
                return rows;
            },
            ct).ConfigureAwait(false);
        var result = new List<(ChannelRow Channel, EpgProgram Program)>();
        foreach (var channel in channels.OrderBy(it => it.Position).DistinctBy(it => guide.ChannelId(it.StreamId)))
        {
            if (result.Count >= limit) break;
            if (guide.ChannelId(channel.StreamId) is { } id && programs.TryGetValue(id, out var program))
            {
                result.Add((channel, program));
            }
        }
        return result;
    }

    public Task<string?> DescriptionAsync(EpgProgram program, CancellationToken ct = default) =>
        database.ReadAsync(
            c => c.ScalarString(
                null,
                "SELECT description FROM epg_programs WHERE channelId = $channelId AND startMs = $startMs",
                ("$channelId", program.ChannelId),
                ("$startMs", program.StartMs)),
            ct);

    public Task<EpgInfo?> InfoAsync(CancellationToken ct = default) =>
        database.ReadAsync(
            c => c.Query(
                null,
                "SELECT importedAt, sourceKey, channels, programs, linked FROM epg_info WHERE id = 1",
                r => new EpgInfo(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4)))
                .FirstOrDefault(),
            ct);

    /// <summary>Quantos favoritos e canais visíveis têm guia. Só números, para o registo.</summary>
    public Task<string> CoverageLineAsync(CancellationToken ct = default) =>
        database.ReadAsync(
            c =>
            {
                var linkedFavorites = c.Count(null, "SELECT COUNT(*) FROM favorites f JOIN epg_links l ON l.streamId = f.streamId");
                var favorites = c.Count(null, "SELECT COUNT(*) FROM favorites");
                var linkedVisible = c.Count(
                    null,
                    """
                    SELECT COUNT(*) FROM channels ch JOIN epg_links l ON l.streamId = ch.streamId
                    LEFT JOIN categories c ON c.id = ch.categoryId
                    WHERE c.hidden IS NULL OR c.hidden = 0
                    """);
                var visible = c.Count(
                    null,
                    """
                    SELECT COUNT(*) FROM channels ch LEFT JOIN categories c ON c.id = ch.categoryId
                    WHERE c.hidden IS NULL OR c.hidden = 0
                    """);
                var archivedFavorites = c.Count(
                    null,
                    "SELECT COUNT(*) FROM favorites f JOIN channels ch ON ch.streamId = f.streamId WHERE ch.archiveDays > 0");
                var archivedVisible = c.Count(
                    null,
                    """
                    SELECT COUNT(*) FROM channels ch LEFT JOIN categories c ON c.id = ch.categoryId
                    WHERE (c.hidden IS NULL OR c.hidden = 0) AND ch.archiveDays > 0
                    """);
                return $"epgCoverage favorites={linkedFavorites}/{favorites} visible={linkedVisible}/{visible} " +
                    $"archiveFavorites={archivedFavorites} archiveVisible={archivedVisible}";
            },
            ct);

    /// <summary>Apaga o guia guardado. O resumo da última importação fica.</summary>
    public Task ClearAsync(CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.Epg,
            (c, tx) =>
            {
                c.Execute(tx, "DELETE FROM epg_links");
                c.Execute(tx, "DELETE FROM epg_programs");
                c.Execute(tx, "DELETE FROM epg_channels");
            },
            ct);

    /// <summary>
    /// O tipo de falha de rede num código fixo. Nunca usa a mensagem da exceção, que pode ter o endereço.
    /// </summary>
    internal static string NetworkReason(Exception e)
    {
        for (var current = e; current != null; current = current.InnerException)
        {
            switch (current)
            {
                case TimeoutException:
                    return "timeout";
                case AuthenticationException:
                    return "tls";
                case HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError }:
                    return "dns";
                case HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError }:
                    return "tls";
                case SocketException socket:
                    return socket.SocketErrorCode switch
                    {
                        SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => "dns",
                        SocketError.TimedOut => "timeout",
                        SocketError.ConnectionRefused or SocketError.HostUnreachable or SocketError.NetworkUnreachable => "connect",
                        _ => "socket",
                    };
                case HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } when current.InnerException is null:
                    return "connect";
            }
        }
        return e is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } ? "connect" : "io";
    }

    /// <summary>Um guia comprimido com gzip começa por 1f 8b, seja qual for o nome do ficheiro.</summary>
    private static Stream UnzipIfNeeded(Stream stream)
    {
        var head = new byte[2];
        var read = 0;
        while (read < head.Length)
        {
            var n = stream.Read(head, read, head.Length - read);
            if (n == 0) break;
            read += n;
        }
        Stream input = new BufferedStream(new PrefixedStream(head, read, stream), 64 * 1024);
        if (read == 2 && head[0] == 0x1f && head[1] == 0x8b) input = new GZipStream(input, CompressionMode.Decompress);
        return input;
    }

    /// <summary>Os primeiros 8 bytes do SHA-256 do endereço, para saber se mudou sem o guardar.</summary>
    private static string SourceKey(string url) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url.Trim())).AsSpan(0, 8));
}

/// <summary>Devolve primeiro os bytes já lidos para espreitar o início, e depois o resto.</summary>
internal sealed class PrefixedStream(byte[] prefix, int prefixLength, Stream inner) : Stream
{
    private int consumed;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (consumed < prefixLength)
        {
            var n = Math.Min(buffer.Length, prefixLength - consumed);
            prefix.AsSpan(consumed, n).CopyTo(buffer);
            consumed += n;
            return n;
        }
        return inner.Read(buffer);
    }

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}

namespace Offside.Core.Xtream;

public sealed record XtreamCredentials(string Server, string Username, string Password)
{
    // Evita que as credenciais apareçam em registos ou em mensagens de erro.
    public override string ToString() => "XtreamCredentials(***)";
}

public sealed record AccountInfo(
    string? Status,
    long? ExpiresAtEpochSeconds,
    int? MaxConnections,
    int? ActiveConnections,
    IReadOnlyList<string> AllowedFormats);

public sealed record XtreamCategory(string Id, string Name);

public sealed record LiveChannel(
    long StreamId,
    int? Number,
    string Name,
    string? CategoryId,
    string? IconUrl,
    string? EpgChannelId,
    /// <summary>Dias de arquivo para ver para trás, quando o fornecedor os tem.</summary>
    int? ArchiveDays = null);

public sealed record Movie(
    long StreamId,
    string Name,
    string? CategoryId,
    string? PosterUrl,
    /// <summary>Extensão do ficheiro, como <c>mp4</c> ou <c>mkv</c>, que faz parte do URL.</summary>
    string ContainerExtension,
    string? Rating,
    long? AddedAtEpochSeconds);

public sealed record Series(
    long SeriesId,
    string Name,
    string? CategoryId,
    string? CoverUrl,
    string? Plot,
    string? ReleaseDate,
    string? Rating,
    long? LastModifiedEpochSeconds);

public sealed record Episode(
    long Id,
    int Season,
    int? Number,
    string? Title,
    string ContainerExtension,
    int? DurationSeconds,
    string? Plot,
    string? ImageUrl);

public sealed record MovieInfo(
    string? Plot,
    int? DurationSeconds,
    string? ReleaseDate,
    string? Genre,
    string? CoverUrl);

/// <summary>Pasta do URL de cada tipo de ficheiro no servidor.</summary>
public enum MediaKind { Movie, Episode }

public enum StreamFormat { MpegTs, Hls }

public static class XtreamEnums
{
    public static string Path(this MediaKind kind) => kind switch
    {
        MediaKind.Movie => "movie",
        _ => "series",
    };

    public static string Extension(this StreamFormat format) => format switch
    {
        StreamFormat.MpegTs => "ts",
        _ => "m3u8",
    };

    /// <summary>O nome curto para os registos e as estatísticas, igual ao da app Android.</summary>
    public static string Code(this StreamFormat format) => format switch
    {
        StreamFormat.MpegTs => "MPEG_TS",
        _ => "HLS",
    };
}

/// <summary>As mensagens nunca incluem URLs, porque os URLs Xtream contêm as credenciais.</summary>
public abstract class XtreamException : Exception
{
    private XtreamException(string message) : base(message) { }

    /// <summary>Um código fixo para o registo de diagnóstico.</summary>
    public abstract string Reason { get; }

    public sealed class Network() : XtreamException("network")
    {
        public override string Reason => "network";
    }

    public sealed class Timeout() : XtreamException("timeout")
    {
        public override string Reason => "timeout";
    }

    public sealed class InvalidCredentials() : XtreamException("invalid credentials")
    {
        public override string Reason => "invalid_credentials";
    }

    public sealed class AccountInactive(string status) : XtreamException("account inactive")
    {
        public string Status { get; } = status;
        public override string Reason => "account_inactive";
    }

    public sealed class ServerError(int code) : XtreamException("server error")
    {
        public int Code { get; } = code;
        public override string Reason => $"server_error_{Code}";
    }

    public sealed class MalformedResponse() : XtreamException("malformed response")
    {
        public override string Reason => "malformed_response";
    }

    public sealed class EmptyLibrary() : XtreamException("empty library")
    {
        public override string Reason => "empty_library";
    }
}

/// <summary>O que a biblioteca de canais precisa do servidor.</summary>
public interface IXtreamSource
{
    Task<AccountInfo> LoginAsync(XtreamCredentials credentials, CancellationToken ct = default);

    Task<IReadOnlyList<XtreamCategory>> CategoriesAsync(XtreamCredentials credentials, CancellationToken ct = default);

    /// <summary>Lê todos os canais por lotes, sem manter a resposta em memória, e devolve o total.</summary>
    Task<int> ForEachChannelBatchAsync(
        XtreamCredentials credentials,
        int batchSize,
        Func<IReadOnlyList<LiveChannel>, Task> onBatch,
        CancellationToken ct = default);
}

/// <summary>O que os filmes e as séries precisam do servidor. Fica à parte para não pesar no direto.</summary>
public interface IVodSource
{
    Task<IReadOnlyList<XtreamCategory>> MovieCategoriesAsync(XtreamCredentials credentials, CancellationToken ct = default);

    Task<IReadOnlyList<XtreamCategory>> SeriesCategoriesAsync(XtreamCredentials credentials, CancellationToken ct = default);

    Task<int> ForEachMovieBatchAsync(
        XtreamCredentials credentials,
        int batchSize,
        Func<IReadOnlyList<Movie>, Task> onBatch,
        CancellationToken ct = default);

    Task<int> ForEachSeriesBatchAsync(
        XtreamCredentials credentials,
        int batchSize,
        Func<IReadOnlyList<Series>, Task> onBatch,
        CancellationToken ct = default);

    Task<IReadOnlyList<Episode>> SeriesEpisodesAsync(XtreamCredentials credentials, long seriesId, CancellationToken ct = default);

    Task<MovieInfo> MovieInfoAsync(XtreamCredentials credentials, long streamId, CancellationToken ct = default);
}

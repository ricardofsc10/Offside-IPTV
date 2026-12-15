namespace Offside.Core.Library;

/// <summary>Os IDs de categoria podem repetir-se entre filmes, séries e canais, por isso o tipo faz parte da chave.</summary>
public enum VodKind { Movie, Series }

public enum ProgressKind { Movie, Episode }

/// <summary>Os nomes guardados na base de dados, iguais aos do Room: <c>MOVIE</c>, <c>SERIES</c>, <c>EPISODE</c>.</summary>
public static class LibraryEnums
{
    public static string DbName(this VodKind kind) => kind switch
    {
        VodKind.Movie => "MOVIE",
        _ => "SERIES",
    };

    public static string DbName(this ProgressKind kind) => kind switch
    {
        ProgressKind.Movie => "MOVIE",
        _ => "EPISODE",
    };

    public static ProgressKind ParseProgressKind(string value) => value switch
    {
        "MOVIE" => ProgressKind.Movie,
        "EPISODE" => ProgressKind.Episode,
        _ => throw new FormatException("unknown progress kind"),
    };
}

/// <summary>Um filme guardado, como está na tabela.</summary>
public sealed record MovieEntity(
    long StreamId,
    string Name,
    string NameNormalized,
    string? CategoryId,
    string? PosterUrl,
    string ContainerExtension,
    string? Rating,
    long? AddedAtEpochSeconds,
    int Position,
    long SyncStamp);

/// <summary>Uma série guardada, como está na tabela.</summary>
public sealed record SeriesEntity(
    long SeriesId,
    string Name,
    string NameNormalized,
    string? CategoryId,
    string? CoverUrl,
    string? Plot,
    string? ReleaseDate,
    string? Rating,
    long? LastModifiedEpochSeconds,
    int Position,
    long SyncStamp);

/// <summary>
/// Onde ficou cada filme ou episódio. Ligado ao ID do fornecedor, como os favoritos, para sobreviver
/// às sincronizações. Num episódio, <see cref="SeriesId"/> serve para "Continuar a ver" mostrar a série.
/// </summary>
public sealed record PlaybackProgress(
    ProgressKind Kind,
    long Id,
    long? SeriesId,
    long PositionMs,
    long DurationMs,
    bool Finished,
    long UpdatedAt);

/// <summary>Estado da última sincronização de filmes e séries.</summary>
public sealed record VodSyncInfo(long LastSyncAt, int MovieCount, int SeriesCount);

public sealed record VodCategorySummary(string Id, string Name, bool Hidden, int ItemCount);

public sealed record MovieRow(
    long StreamId,
    string Name,
    string? CategoryId,
    string? PosterUrl,
    string ContainerExtension,
    long? PositionMs,
    long? DurationMs,
    bool Favorite);

public sealed record SeriesRow(
    long SeriesId,
    string Name,
    string? CategoryId,
    string? CoverUrl,
    string? Plot,
    string? ReleaseDate,
    bool Favorite);

/// <summary>Uma linha de "Continuar a ver" no início: um filme ou uma série, com a hora em que foi visto.</summary>
public sealed record ContinueRow(
    long Id,
    string Title,
    string? ArtworkUrl,
    long? PositionMs,
    long? DurationMs,
    bool Favorite,
    long UpdatedAt);

public sealed record EpisodeRow(
    long Id,
    long SeriesId,
    int Season,
    int? Number,
    string? Title,
    string ContainerExtension,
    int? DurationSeconds,
    string? Plot,
    string? ImageUrl,
    long? PositionMs,
    long? DurationMs,
    bool? Finished);

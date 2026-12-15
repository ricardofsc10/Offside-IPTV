using Microsoft.Data.Sqlite;
using Offside.Core.Xtream;

namespace Offside.Core.Library;

/// <summary>Números de uma sincronização, para medir. Não tem títulos.</summary>
public sealed record VodSyncReport(
    int Movies,
    int Series,
    string MovieExtensions,
    long ElapsedMs,
    // Parte de ElapsedMs passada a escrever na base de dados. O resto é rede e leitura.
    long DatabaseMs = 0,
    // Títulos novos ou alterados, os únicos escritos. Os iguais ficam como estavam.
    int Written = 0,
    int Deleted = 0)
{
    public string LogLine() =>
        $"vodSync movies={Movies} series={Series} movieExt={MovieExtensions} elapsedMs={ElapsedMs} " +
        $"dbMs={DatabaseMs} written={Written} deleted={Deleted}";
}

/// <summary>Um cartão da grelha, igual para filmes e séries.</summary>
public sealed record VodItem(
    VodKind Kind,
    long Id,
    string Title,
    string? ArtworkUrl,
    // Fração já vista, de 0 a 1, ou null se nunca foi aberto.
    float? Progress,
    bool Favorite);

/// <summary>O que a coluna da esquerda escolhe para a grelha.</summary>
public abstract record VodShelf
{
    private VodShelf() { }

    public sealed record Search : VodShelf
    {
        public static Search Instance { get; } = new();
    }

    public sealed record Continue : VodShelf
    {
        public static Continue Instance { get; } = new();
    }

    public sealed record Favorites : VodShelf
    {
        public static Favorites Instance { get; } = new();
    }

    public sealed record Category(string Id, string Name) : VodShelf;
}

/// <summary>Filmes e séries. Sincroniza à parte dos canais: uma falha aqui não toca na lista de canais.</summary>
public sealed class VodRepository
{
    /// <summary>Quantos títulos cabem na fila "Continuar a ver" do início.</summary>
    public const int ContinueRowLimit = 12;

    /// <summary>Títulos escritos por transação na sincronização.</summary>
    private const int WriteBatch = 5_000;

    private const string MovieColumns =
        "m.streamId, m.name, m.categoryId, m.posterUrl, m.containerExtension, p.positionMs, p.durationMs, (f.id IS NOT NULL) AS favorite";

    private const string MovieJoins = """
        LEFT JOIN playback_progress p ON p.kind = 'MOVIE' AND p.id = m.streamId
        LEFT JOIN vod_favorites f ON f.kind = 'MOVIE' AND f.id = m.streamId
        """;

    private const string SeriesColumns =
        "s.seriesId, s.name, s.categoryId, s.coverUrl, s.plot, s.releaseDate, (f.id IS NOT NULL) AS favorite";

    private const string SeriesJoin = "LEFT JOIN vod_favorites f ON f.kind = 'SERIES' AND f.id = s.seriesId";

    private const string MovieEntityColumns =
        "streamId, name, nameNormalized, categoryId, posterUrl, containerExtension, rating, addedAtEpochSeconds, position, syncStamp";

    private const string SeriesEntityColumns =
        "seriesId, name, nameNormalized, categoryId, coverUrl, plot, releaseDate, rating, lastModifiedEpochSeconds, position, syncStamp";

    private const string EpisodeColumns = """
        e.id, e.seriesId, e.season, e.number, e.title, e.containerExtension, e.durationSeconds,
            e.plot, e.imageUrl, p.positionMs, p.durationMs, p.finished
        """;

    private const string MoviesInCategorySql = $"""
        SELECT {MovieColumns}
        FROM movies m
        {MovieJoins}
        WHERE m.categoryId = $categoryId
        ORDER BY m.position
        """;

    private const string SeriesInCategorySql = $"""
        SELECT {SeriesColumns}
        FROM series s
        {SeriesJoin}
        WHERE s.categoryId = $categoryId
        ORDER BY s.position
        """;

    // Como nos canais: um item de uma categoria escondida não aparece na pesquisa.
    private const string SearchMoviesSql = $"""
        SELECT {MovieColumns}
        FROM movies m
        {MovieJoins}
        LEFT JOIN vod_categories c ON c.kind = 'MOVIE' AND c.id = m.categoryId
        WHERE m.nameNormalized LIKE $pattern ESCAPE '\' AND (c.hidden IS NULL OR c.hidden = 0)
        ORDER BY m.position
        """;

    private const string SearchSeriesSql = $"""
        SELECT {SeriesColumns}
        FROM series s
        {SeriesJoin}
        LEFT JOIN vod_categories c ON c.kind = 'SERIES' AND c.id = s.categoryId
        WHERE s.nameNormalized LIKE $pattern ESCAPE '\' AND (c.hidden IS NULL OR c.hidden = 0)
        ORDER BY s.position
        """;

    private const string FavoriteMoviesSql = $"""
        SELECT {MovieColumns}
        FROM movies m
        {MovieJoins}
        JOIN vod_favorites ff ON ff.kind = 'MOVIE' AND ff.id = m.streamId
        ORDER BY ff.addedAt DESC
        """;

    private const string FavoriteSeriesSql = $"""
        SELECT {SeriesColumns}
        FROM series s
        {SeriesJoin}
        JOIN vod_favorites ff ON ff.kind = 'SERIES' AND ff.id = s.seriesId
        ORDER BY ff.addedAt DESC
        """;

    /// <summary>Filmes começados e por acabar, do mais recente para o mais antigo.</summary>
    private const string ContinueMoviesSql = $"""
        SELECT {MovieColumns}
        FROM movies m
        {MovieJoins}
        LEFT JOIN continue_dismissed d ON d.kind = 'MOVIE' AND d.id = m.streamId
        WHERE p.finished = 0 AND (d.dismissedAt IS NULL OR d.dismissedAt < p.updatedAt)
        ORDER BY p.updatedAt DESC
        LIMIT 50
        """;

    // As séries a meio: o último episódio visto está por acabar, ou já acabou mas há outro a seguir.
    // Uma série vista até ao último episódio sai da lista.
    private const string ContinueSeriesFrom = """
        FROM series s
        LEFT JOIN vod_favorites f ON f.kind = 'SERIES' AND f.id = s.seriesId
        JOIN (
            SELECT seriesId, MAX(updatedAt) AS lastAt FROM playback_progress
            WHERE kind = 'EPISODE' GROUP BY seriesId
        ) lp ON lp.seriesId = s.seriesId
        JOIN playback_progress p ON p.kind = 'EPISODE' AND p.seriesId = s.seriesId AND p.updatedAt = lp.lastAt
        LEFT JOIN episodes e ON e.id = p.id
        LEFT JOIN continue_dismissed d ON d.kind = 'SERIES' AND d.id = s.seriesId
        WHERE (d.dismissedAt IS NULL OR d.dismissedAt < lp.lastAt)
            AND (p.finished = 0
                OR EXISTS (SELECT 1 FROM episodes e2 WHERE e2.seriesId = s.seriesId AND e2.position > e.position))
        GROUP BY s.seriesId
        ORDER BY lp.lastAt DESC
        """;

    private const string ContinueSeriesSql = $"""
        SELECT {SeriesColumns}
        {ContinueSeriesFrom}
        LIMIT 50
        """;

    /// <summary>Os mesmos filmes de <see cref="ContinueMoviesSql"/>, numa lista curta para o início.</summary>
    private const string ContinueMovieRowsSql = """
        SELECT m.streamId AS id, m.name AS title, m.posterUrl AS artworkUrl, p.positionMs, p.durationMs,
            (f.id IS NOT NULL) AS favorite, p.updatedAt
        FROM movies m
        JOIN playback_progress p ON p.kind = 'MOVIE' AND p.id = m.streamId
        LEFT JOIN vod_favorites f ON f.kind = 'MOVIE' AND f.id = m.streamId
        LEFT JOIN continue_dismissed d ON d.kind = 'MOVIE' AND d.id = m.streamId
        WHERE p.finished = 0 AND (d.dismissedAt IS NULL OR d.dismissedAt < p.updatedAt)
        ORDER BY p.updatedAt DESC
        LIMIT $limit
        """;

    // As mesmas séries, numa lista curta para o início. A barra de progresso é a do último
    // episódio visto, só se ainda estiver a meio.
    private const string ContinueSeriesRowsSql = $"""
        SELECT s.seriesId AS id, s.name AS title, s.coverUrl AS artworkUrl,
            CASE WHEN p.finished = 0 THEN p.positionMs END AS positionMs,
            CASE WHEN p.finished = 0 THEN p.durationMs END AS durationMs,
            (f.id IS NOT NULL) AS favorite, lp.lastAt AS updatedAt
        {ContinueSeriesFrom}
        LIMIT $limit
        """;

    private const string EpisodesSql = $"""
        SELECT {EpisodeColumns}
        FROM episodes e LEFT JOIN playback_progress p ON p.kind = 'EPISODE' AND p.id = e.id
        WHERE e.seriesId = $seriesId
        ORDER BY e.position
        """;

    private const string NextEpisodeSql = $"""
        SELECT {EpisodeColumns}
        FROM episodes e LEFT JOIN playback_progress p ON p.kind = 'EPISODE' AND p.id = e.id
        WHERE e.seriesId = $seriesId AND e.position > (SELECT position FROM episodes WHERE id = $episodeId)
        ORDER BY e.position LIMIT 1
        """;

    // Como nos canais: não toca em `hidden` nem em `userPosition` de uma categoria que já existe.
    private const string UpsertCategorySql = """
        INSERT INTO vod_categories (kind, id, name, position, hidden, syncStamp)
        VALUES ($kind, $id, $name, $position, $hidden, $syncStamp)
        ON CONFLICT(kind, id) DO UPDATE SET
            name = excluded.name, position = excluded.position, syncStamp = excluded.syncStamp
        """;

    private const string MovieCategoriesSql = $"""
        SELECT c.id, c.name, c.hidden, COUNT(m.streamId) AS itemCount
        FROM vod_categories c LEFT JOIN movies m ON m.categoryId = c.id
        WHERE c.kind = 'MOVIE'
        GROUP BY c.id ORDER BY {Sql.CategoryOrderBy}
        """;

    private const string SeriesCategoriesSql = $"""
        SELECT c.id, c.name, c.hidden, COUNT(s.seriesId) AS itemCount
        FROM vod_categories c LEFT JOIN series s ON s.categoryId = c.id
        WHERE c.kind = 'SERIES'
        GROUP BY c.id ORDER BY {Sql.CategoryOrderBy}
        """;

    private readonly LibraryDatabase database;
    private readonly IVodSource source;
    private readonly Func<long> clock;
    private readonly Func<long> elapsed;

    public VodRepository(LibraryDatabase database, IVodSource source, Func<long>? clock = null, Func<long>? elapsed = null)
    {
        this.database = database;
        this.source = source;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        this.elapsed = elapsed ?? (() => Environment.TickCount64);
    }

    public Task<IReadOnlyList<VodCategorySummary>> MovieCategoriesAsync(CancellationToken ct = default) =>
        database.ReadAsync<IReadOnlyList<VodCategorySummary>>(c => c.Query(null, MovieCategoriesSql, ReadCategory), ct);

    public Task<IReadOnlyList<VodCategorySummary>> SeriesCategoriesAsync(CancellationToken ct = default) =>
        database.ReadAsync<IReadOnlyList<VodCategorySummary>>(c => c.Query(null, SeriesCategoriesSql, ReadCategory), ct);

    public Task<VodSyncInfo?> SyncInfoAsync(CancellationToken ct = default) =>
        database.ReadAsync(
            c => c.Query(
                null,
                "SELECT lastSyncAt, movieCount, seriesCount FROM vod_sync_info WHERE id = 1",
                r => new VodSyncInfo(r.GetInt64(0), r.GetInt32(1), r.GetInt32(2)))
                .FirstOrDefault(),
            ct);

    public Task<IReadOnlyList<MovieRow>> MoviesInCategoryAsync(string categoryId, CancellationToken ct = default) =>
        Movies(MoviesInCategorySql, ct, ("$categoryId", categoryId));

    public Task<IReadOnlyList<SeriesRow>> SeriesInCategoryAsync(string categoryId, CancellationToken ct = default) =>
        SeriesList(SeriesInCategorySql, ct, ("$categoryId", categoryId));

    public Task<IReadOnlyList<MovieRow>> SearchMoviesAsync(string query, CancellationToken ct = default) =>
        Movies(SearchMoviesSql, ct, ("$pattern", TextNormalizer.LikePattern(query)));

    public Task<IReadOnlyList<SeriesRow>> SearchSeriesAsync(string query, CancellationToken ct = default) =>
        SeriesList(SearchSeriesSql, ct, ("$pattern", TextNormalizer.LikePattern(query)));

    public Task<IReadOnlyList<MovieRow>> FavoriteMoviesAsync(CancellationToken ct = default) => Movies(FavoriteMoviesSql, ct);

    public Task<IReadOnlyList<SeriesRow>> FavoriteSeriesAsync(CancellationToken ct = default) => SeriesList(FavoriteSeriesSql, ct);

    /// <summary>Filmes começados e por acabar, os mais recentes primeiro, até 50.</summary>
    public Task<IReadOnlyList<MovieRow>> ContinueMoviesAsync(CancellationToken ct = default) => Movies(ContinueMoviesSql, ct);

    /// <summary>Séries a meio, as mais recentes primeiro, até 50.</summary>
    public Task<IReadOnlyList<SeriesRow>> ContinueSeriesAsync(CancellationToken ct = default) => SeriesList(ContinueSeriesSql, ct);

    /// <summary>A grelha de uma prateleira. Na pesquisa, um texto vazio dá uma grelha vazia.</summary>
    public async Task<IReadOnlyList<VodItem>> ItemsAsync(VodKind kind, VodShelf shelf, string query = "", CancellationToken ct = default)
    {
        if (shelf is VodShelf.Search && string.IsNullOrWhiteSpace(query)) return [];
        if (kind == VodKind.Movie)
        {
            IReadOnlyList<MovieRow> movies = shelf switch
            {
                VodShelf.Search => await SearchMoviesAsync(query, ct).ConfigureAwait(false),
                VodShelf.Continue => await ContinueMoviesAsync(ct).ConfigureAwait(false),
                VodShelf.Favorites => await FavoriteMoviesAsync(ct).ConfigureAwait(false),
                VodShelf.Category category => await MoviesInCategoryAsync(category.Id, ct).ConfigureAwait(false),
                _ => [],
            };
            return movies.Select(ToItem).ToList();
        }
        IReadOnlyList<SeriesRow> series = shelf switch
        {
            VodShelf.Search => await SearchSeriesAsync(query, ct).ConfigureAwait(false),
            VodShelf.Continue => await ContinueSeriesAsync(ct).ConfigureAwait(false),
            VodShelf.Favorites => await FavoriteSeriesAsync(ct).ConfigureAwait(false),
            VodShelf.Category category => await SeriesInCategoryAsync(category.Id, ct).ConfigureAwait(false),
            _ => [],
        };
        return series.Select(ToItem).ToList();
    }

    public Task SetFavoriteAsync(VodKind kind, long id, bool favorite, CancellationToken ct = default)
    {
        var addedAt = clock();
        return database.WriteAsync(
            DataChange.VodFavorites,
            (c, tx) =>
            {
                if (favorite)
                {
                    c.Execute(
                        tx,
                        "INSERT OR REPLACE INTO vod_favorites (kind, id, addedAt) VALUES ($kind, $id, $addedAt)",
                        ("$kind", kind.DbName()),
                        ("$id", id),
                        ("$addedAt", addedAt));
                }
                else
                {
                    c.Execute(
                        tx,
                        "DELETE FROM vod_favorites WHERE kind = $kind AND id = $id",
                        ("$kind", kind.DbName()),
                        ("$id", id));
                }
            },
            ct);
    }

    /// <summary>Filmes e séries a meio, os mais recentes primeiro, para a fila do início.</summary>
    public Task<IReadOnlyList<VodItem>> ContinueWatchingAsync(int limit = ContinueRowLimit, CancellationToken ct = default) =>
        database.ReadAsync<IReadOnlyList<VodItem>>(
            c =>
            {
                var movies = c.Query(null, ContinueMovieRowsSql, ReadContinueRow, ("$limit", limit));
                var series = c.Query(null, ContinueSeriesRowsSql, ReadContinueRow, ("$limit", limit));
                return movies.Select(row => (Kind: VodKind.Movie, Row: row))
                    .Concat(series.Select(row => (Kind: VodKind.Series, Row: row)))
                    .OrderByDescending(it => it.Row.UpdatedAt)
                    .Take(limit)
                    .Select(it => new VodItem(
                        it.Kind,
                        it.Row.Id,
                        it.Row.Title,
                        it.Row.ArtworkUrl,
                        ProgressFraction.Of(it.Row.PositionMs, it.Row.DurationMs),
                        it.Row.Favorite))
                    .ToList();
            },
            ct);

    /// <summary>O episódio por onde retomar uma série, com a posição. <c>null</c> se os episódios não estiverem guardados.</summary>
    public async Task<EpisodeRow?> ContinueEpisodeAsync(long seriesId, CancellationToken ct = default)
    {
        if (await ContinueEpisodeIdAsync(seriesId, ct).ConfigureAwait(false) is not { } id) return null;
        var episodes = await EpisodesAsync(seriesId, ct).ConfigureAwait(false);
        return episodes.FirstOrDefault(it => it.Id == id);
    }

    /// <summary>Tira um filme ou série de "Continuar a ver" até voltar a ser visto.</summary>
    public Task RemoveFromContinueAsync(VodKind kind, long id, CancellationToken ct = default)
    {
        var dismissedAt = clock();
        return database.WriteAsync(
            DataChange.ContinueDismissed,
            (c, tx) => c.Execute(
                tx,
                "INSERT OR REPLACE INTO continue_dismissed (kind, id, dismissedAt) VALUES ($kind, $id, $dismissedAt)",
                ("$kind", kind.DbName()),
                ("$id", id),
                ("$dismissedAt", dismissedAt)),
            ct);
    }

    public Task<bool> IsFavoriteAsync(VodKind kind, long id, CancellationToken ct = default) =>
        database.ReadAsync(
            c => c.Count(
                null,
                "SELECT COUNT(*) FROM vod_favorites WHERE kind = $kind AND id = $id",
                ("$kind", kind.DbName()),
                ("$id", id)) > 0,
            ct);

    /// <summary>O episódio por onde continuar: o último visto, ou o seguinte se esse já acabou.</summary>
    public Task<long?> ContinueEpisodeIdAsync(long seriesId, CancellationToken ct = default) =>
        database.ReadAsync<long?>(
            c =>
            {
                var last = c.ScalarLong(
                    null,
                    """
                    SELECT p.id FROM playback_progress p
                    WHERE p.kind = 'EPISODE' AND p.seriesId = $seriesId
                    ORDER BY p.updatedAt DESC LIMIT 1
                    """,
                    ("$seriesId", seriesId));
                if (last is not { } lastId) return null;
                var finished = ReadProgress(c, ProgressKind.Episode, lastId)?.Finished == true;
                if (!finished) return lastId;
                var next = c.Query(null, NextEpisodeSql, ReadEpisode, ("$seriesId", seriesId), ("$episodeId", lastId))
                    .FirstOrDefault();
                return next?.Id ?? lastId;
            },
            ct);

    /// <summary>Como em <see cref="LibraryRepository.SetCategoriesHiddenAsync"/>: uma transação para todas as mudanças.</summary>
    public Task SetCategoriesHiddenAsync(VodKind kind, IReadOnlyDictionary<string, bool> changes, CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.VodCategories,
            (c, tx) =>
            {
                foreach (var group in changes.GroupBy(it => it.Value, it => it.Key))
                {
                    foreach (var chunk in group.Chunk(Sql.IdsPerQuery))
                    {
                        var args = new List<(string Name, object? Value)>
                        {
                            ("$hidden", Sql.Bit(group.Key)),
                            ("$kind", kind.DbName()),
                        };
                        var ids = Sql.InList("id", chunk, args);
                        c.Execute(tx, $"UPDATE vod_categories SET hidden = $hidden WHERE kind = $kind AND id IN {ids}", args.ToArray());
                    }
                }
            },
            ct);

    public Task SetAllCategoriesHiddenAsync(VodKind kind, bool hidden, CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.VodCategories,
            (c, tx) => c.Execute(
                tx,
                "UPDATE vod_categories SET hidden = $hidden WHERE kind = $kind",
                ("$hidden", Sql.Bit(hidden)),
                ("$kind", kind.DbName())),
            ct);

    /// <summary>Como em <see cref="LibraryRepository.SetCategoryOrderAsync"/>.</summary>
    public Task SetCategoryOrderAsync(VodKind kind, IReadOnlyList<string> orderedIds, CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.VodCategories,
            (c, tx) =>
            {
                var current = c.Query(
                    tx,
                    $"SELECT c.id FROM vod_categories c WHERE c.kind = $kind ORDER BY {Sql.CategoryOrderBy}",
                    r => r.GetString(0),
                    ("$kind", kind.DbName()));
                var merged = CategoryOrder.Merge(current, orderedIds);
                using var update = c.Command(
                    tx,
                    "UPDATE vod_categories SET userPosition = $userPosition WHERE kind = $kind AND id = $id",
                    ("$kind", kind.DbName()));
                update.Declare("$userPosition", "$id");
                for (var i = 0; i < merged.Count; i++)
                {
                    update.Set("$userPosition", i);
                    update.Set("$id", merged[i]);
                    update.ExecuteNonQuery();
                }
            },
            ct);

    public Task ResetCategoryOrderAsync(VodKind kind, CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.VodCategories,
            (c, tx) => c.Execute(tx, "UPDATE vod_categories SET userPosition = NULL WHERE kind = $kind", ("$kind", kind.DbName())),
            ct);

    public async Task<bool> IsSyncDueAsync(CancellationToken ct = default)
    {
        var last = await database.ReadAsync(
            c => c.ScalarLong(null, "SELECT lastSyncAt FROM vod_sync_info WHERE id = 1"),
            ct).ConfigureAwait(false);
        return SyncPolicy.IsDue(last, clock());
    }

    /// <summary>
    /// Atualiza filmes e séries. Como nos canais, só apaga o que desapareceu depois de ler tudo,
    /// por isso uma falha a meio não perde nada. Uma conta sem VOD fica simplesmente vazia.
    /// </summary>
    public async Task<VodSyncReport> SyncAsync(
        XtreamCredentials credentials,
        bool hideNewCategories = false,
        Action<int>? onProgress = null,
        CancellationToken ct = default)
    {
        var startedAt = elapsed();
        var stamp = clock();
        var movieCategories = await source.MovieCategoriesAsync(credentials, ct).ConfigureAwait(false);
        var seriesCategories = await source.SeriesCategoriesAsync(credentials, ct).ConfigureAwait(false);

        var extensions = new ExtensionCounter();
        var databaseMs = 0L;
        // Só se escreve o que é novo ou mudou. Numa lista de 200 000 títulos quase todos ficam
        // iguais de uma sincronização para a outra, e reescrevê-los levava minutos.
        var written = 0;
        var seenMovies = new IdCollector();
        var moviePosition = 0;
        await source.ForEachMovieBatchAsync(
            credentials,
            WriteBatch,
            async batch =>
            {
                var entities = new List<MovieEntity>(batch.Count);
                foreach (var movie in batch)
                {
                    extensions.Add(movie.ContainerExtension);
                    var entity = ToEntity(movie, moviePosition++, stamp);
                    seenMovies.Add(entity.StreamId);
                    entities.Add(entity);
                }
                // Uma transação por lote grande: fechar cada transação custa, e eram centenas.
                var start = elapsed();
                var changed = await database.WriteAsync(
                    DataChange.None,
                    (c, tx) => WriteChangedMovies(c, tx, entities),
                    ct).ConfigureAwait(false);
                databaseMs += elapsed() - start;
                written += changed;
                if (changed > 0) database.NotifyChanged(DataChange.Movies);
                onProgress?.Invoke(moviePosition);
            },
            ct).ConfigureAwait(false);

        var seenSeries = new IdCollector();
        var seriesPosition = 0;
        await source.ForEachSeriesBatchAsync(
            credentials,
            WriteBatch,
            async batch =>
            {
                var entities = new List<SeriesEntity>(batch.Count);
                foreach (var series in batch)
                {
                    var entity = ToEntity(series, seriesPosition++, stamp);
                    seenSeries.Add(entity.SeriesId);
                    entities.Add(entity);
                }
                var start = elapsed();
                var changed = await database.WriteAsync(
                    DataChange.None,
                    (c, tx) => WriteChangedSeries(c, tx, entities),
                    ct).ConfigureAwait(false);
                databaseMs += elapsed() - start;
                written += changed;
                if (changed > 0) database.NotifyChanged(DataChange.Series);
                onProgress?.Invoke(moviePosition + seriesPosition);
            },
            ct).ConfigureAwait(false);

        var cleanupStart = elapsed();
        var deleted = await database.WriteAsync(
            DataChange.VodCategories | DataChange.Movies | DataChange.Series | DataChange.Episodes
                | DataChange.Progress | DataChange.VodFavorites | DataChange.VodSyncInfo,
            (c, tx) =>
            {
                UpsertCategories(c, tx, VodKind.Movie, movieCategories, stamp, hideNewCategories);
                UpsertCategories(c, tx, VodKind.Series, seriesCategories, stamp, hideNewCategories);
                foreach (var kind in new[] { VodKind.Movie, VodKind.Series })
                {
                    c.Execute(
                        tx,
                        "DELETE FROM vod_categories WHERE kind = $kind AND syncStamp != $s",
                        ("$kind", kind.DbName()),
                        ("$s", stamp));
                }
                var count = 0;
                var movieIds = c.Query(tx, "SELECT streamId FROM movies", r => r.GetInt64(0));
                count += DeleteIds(c, tx, "DELETE FROM movies WHERE streamId IN ", seenMovies.MissingFrom(movieIds));
                var seriesIds = c.Query(tx, "SELECT seriesId FROM series", r => r.GetInt64(0));
                count += DeleteIds(c, tx, "DELETE FROM series WHERE seriesId IN ", seenSeries.MissingFrom(seriesIds));
                c.Execute(tx, "DELETE FROM episodes WHERE seriesId NOT IN (SELECT seriesId FROM series)");
                c.Execute(tx, "DELETE FROM episodes_fetch WHERE seriesId NOT IN (SELECT seriesId FROM series)");
                c.Execute(
                    tx,
                    """
                    DELETE FROM playback_progress
                    WHERE (kind = 'MOVIE' AND id NOT IN (SELECT streamId FROM movies))
                        OR (kind = 'EPISODE' AND seriesId NOT IN (SELECT seriesId FROM series))
                    """);
                c.Execute(
                    tx,
                    """
                    DELETE FROM vod_favorites
                    WHERE (kind = 'MOVIE' AND id NOT IN (SELECT streamId FROM movies))
                        OR (kind = 'SERIES' AND id NOT IN (SELECT seriesId FROM series))
                    """);
                c.Execute(
                    tx,
                    "INSERT OR REPLACE INTO vod_sync_info (id, lastSyncAt, movieCount, seriesCount) VALUES (1, $at, $movies, $series)",
                    ("$at", stamp),
                    ("$movies", moviePosition),
                    ("$series", seriesPosition));
                return count;
            },
            ct).ConfigureAwait(false);
        databaseMs += elapsed() - cleanupStart;
        return new VodSyncReport(
            moviePosition, seriesPosition, extensions.ToString(), elapsed() - startedAt, databaseMs, written, deleted);
    }

    public Task<IReadOnlyList<EpisodeRow>> EpisodesAsync(long seriesId, CancellationToken ct = default) =>
        database.ReadAsync<IReadOnlyList<EpisodeRow>>(
            c => c.Query(null, EpisodesSql, ReadEpisode, ("$seriesId", seriesId)),
            ct);

    /// <summary>Pede os episódios ao servidor se ainda não os houver ou se forem antigos.</summary>
    public async Task RefreshEpisodesIfStaleAsync(XtreamCredentials credentials, long seriesId, CancellationToken ct = default)
    {
        var fetchedAt = await database.ReadAsync(
            c => c.ScalarLong(null, "SELECT fetchedAt FROM episodes_fetch WHERE seriesId = $seriesId", ("$seriesId", seriesId)),
            ct).ConfigureAwait(false);
        if (!EpisodesPolicy.IsStale(fetchedAt, clock())) return;
        var episodes = await source.SeriesEpisodesAsync(credentials, seriesId, ct).ConfigureAwait(false);
        await database.WriteAsync(
            DataChange.Episodes,
            (c, tx) =>
            {
                c.Execute(tx, "DELETE FROM episodes WHERE seriesId = $seriesId", ("$seriesId", seriesId));
                using (var upsert = c.Command(
                    tx,
                    """
                    INSERT OR REPLACE INTO episodes
                        (id, seriesId, season, number, title, containerExtension, durationSeconds, plot, imageUrl, position)
                    VALUES ($id, $seriesId, $season, $number, $title, $containerExtension, $durationSeconds, $plot, $imageUrl, $position)
                    """))
                {
                    upsert.Declare(
                        "$id", "$seriesId", "$season", "$number", "$title", "$containerExtension", "$durationSeconds",
                        "$plot", "$imageUrl", "$position");
                    for (var i = 0; i < episodes.Count; i++)
                    {
                        var episode = episodes[i];
                        upsert.Set("$id", episode.Id);
                        upsert.Set("$seriesId", seriesId);
                        upsert.Set("$season", episode.Season);
                        upsert.Set("$number", episode.Number);
                        upsert.Set("$title", episode.Title);
                        upsert.Set("$containerExtension", episode.ContainerExtension);
                        upsert.Set("$durationSeconds", episode.DurationSeconds);
                        upsert.Set("$plot", episode.Plot);
                        upsert.Set("$imageUrl", episode.ImageUrl);
                        upsert.Set("$position", i);
                        upsert.ExecuteNonQuery();
                    }
                }
                c.Execute(
                    tx,
                    "INSERT OR REPLACE INTO episodes_fetch (seriesId, fetchedAt) VALUES ($seriesId, $fetchedAt)",
                    ("$seriesId", seriesId),
                    ("$fetchedAt", clock()));
            },
            ct).ConfigureAwait(false);
    }

    public Task<EpisodeRow?> NextEpisodeAsync(long seriesId, long episodeId, CancellationToken ct = default) =>
        database.ReadAsync(
            c => c.Query(null, NextEpisodeSql, ReadEpisode, ("$seriesId", seriesId), ("$episodeId", episodeId)).FirstOrDefault(),
            ct);

    public Task<MovieInfo> MovieInfoAsync(XtreamCredentials credentials, long streamId, CancellationToken ct = default) =>
        source.MovieInfoAsync(credentials, streamId, ct);

    public Task<MovieEntity?> MovieAsync(long streamId, CancellationToken ct = default) =>
        database.ReadAsync(
            c => c.Query(null, $"SELECT {MovieEntityColumns} FROM movies WHERE streamId = $id", ReadMovieEntity, ("$id", streamId))
                .FirstOrDefault(),
            ct);

    public Task<SeriesEntity?> SeriesAsync(long seriesId, CancellationToken ct = default) =>
        database.ReadAsync(
            c => c.Query(null, $"SELECT {SeriesEntityColumns} FROM series WHERE seriesId = $id", ReadSeriesEntity, ("$id", seriesId))
                .FirstOrDefault(),
            ct);

    public Task<PlaybackProgress?> ProgressAsync(ProgressKind kind, long id, CancellationToken ct = default) =>
        database.ReadAsync(c => ReadProgress(c, kind, id), ct);

    public Task SaveProgressAsync(
        ProgressKind kind,
        long id,
        long? seriesId,
        long positionMs,
        long durationMs,
        CancellationToken ct = default)
    {
        var updatedAt = clock();
        return database.WriteAsync(
            DataChange.Progress,
            (c, tx) => c.Execute(
                tx,
                """
                INSERT OR REPLACE INTO playback_progress (kind, id, seriesId, positionMs, durationMs, finished, updatedAt)
                VALUES ($kind, $id, $seriesId, $positionMs, $durationMs, $finished, $updatedAt)
                """,
                ("$kind", kind.DbName()),
                ("$id", id),
                ("$seriesId", seriesId),
                ("$positionMs", positionMs),
                ("$durationMs", durationMs),
                ("$finished", Sql.Bit(ProgressPolicy.IsFinished(positionMs, durationMs))),
                ("$updatedAt", updatedAt)),
            ct);
    }

    private Task<IReadOnlyList<MovieRow>> Movies(string sql, CancellationToken ct, params (string Name, object? Value)[] args) =>
        database.ReadAsync<IReadOnlyList<MovieRow>>(c => c.Query(null, sql, ReadMovieRow, args), ct);

    private Task<IReadOnlyList<SeriesRow>> SeriesList(string sql, CancellationToken ct, params (string Name, object? Value)[] args) =>
        database.ReadAsync<IReadOnlyList<SeriesRow>>(c => c.Query(null, sql, ReadSeriesRow, args), ct);

    private static int WriteChangedMovies(SqliteConnection c, SqliteTransaction tx, List<MovieEntity> entities)
    {
        var written = 0;
        using var upsert = c.Command(
            tx,
            $"""
            INSERT OR REPLACE INTO movies ({MovieEntityColumns})
            VALUES ($streamId, $name, $nameNormalized, $categoryId, $posterUrl, $containerExtension, $rating,
                $addedAtEpochSeconds, $position, $syncStamp)
            """);
        upsert.Declare(
            "$streamId", "$name", "$nameNormalized", "$categoryId", "$posterUrl", "$containerExtension", "$rating",
            "$addedAtEpochSeconds", "$position", "$syncStamp");
        foreach (var chunk in entities.Chunk(Sql.IdsPerQuery))
        {
            var args = new List<(string Name, object? Value)>();
            var ids = Sql.InList("id", chunk.Select(it => it.StreamId).ToList(), args);
            var existing = c.Query(tx, $"SELECT {MovieEntityColumns} FROM movies WHERE streamId IN {ids}", ReadMovieEntity, args.ToArray())
                .ToDictionary(it => it.StreamId);
            foreach (var movie in chunk)
            {
                if (existing.TryGetValue(movie.StreamId, out var old) && (old with { SyncStamp = 0 }) == (movie with { SyncStamp = 0 })) continue;
                upsert.Set("$streamId", movie.StreamId);
                upsert.Set("$name", movie.Name);
                upsert.Set("$nameNormalized", movie.NameNormalized);
                upsert.Set("$categoryId", movie.CategoryId);
                upsert.Set("$posterUrl", movie.PosterUrl);
                upsert.Set("$containerExtension", movie.ContainerExtension);
                upsert.Set("$rating", movie.Rating);
                upsert.Set("$addedAtEpochSeconds", movie.AddedAtEpochSeconds);
                upsert.Set("$position", movie.Position);
                upsert.Set("$syncStamp", movie.SyncStamp);
                upsert.ExecuteNonQuery();
                written++;
            }
        }
        return written;
    }

    private static int WriteChangedSeries(SqliteConnection c, SqliteTransaction tx, List<SeriesEntity> entities)
    {
        var written = 0;
        using var upsert = c.Command(
            tx,
            $"""
            INSERT OR REPLACE INTO series ({SeriesEntityColumns})
            VALUES ($seriesId, $name, $nameNormalized, $categoryId, $coverUrl, $plot, $releaseDate, $rating,
                $lastModifiedEpochSeconds, $position, $syncStamp)
            """);
        upsert.Declare(
            "$seriesId", "$name", "$nameNormalized", "$categoryId", "$coverUrl", "$plot", "$releaseDate", "$rating",
            "$lastModifiedEpochSeconds", "$position", "$syncStamp");
        foreach (var chunk in entities.Chunk(Sql.IdsPerQuery))
        {
            var args = new List<(string Name, object? Value)>();
            var ids = Sql.InList("id", chunk.Select(it => it.SeriesId).ToList(), args);
            var existing = c.Query(tx, $"SELECT {SeriesEntityColumns} FROM series WHERE seriesId IN {ids}", ReadSeriesEntity, args.ToArray())
                .ToDictionary(it => it.SeriesId);
            foreach (var series in chunk)
            {
                if (existing.TryGetValue(series.SeriesId, out var old) && (old with { SyncStamp = 0 }) == (series with { SyncStamp = 0 })) continue;
                upsert.Set("$seriesId", series.SeriesId);
                upsert.Set("$name", series.Name);
                upsert.Set("$nameNormalized", series.NameNormalized);
                upsert.Set("$categoryId", series.CategoryId);
                upsert.Set("$coverUrl", series.CoverUrl);
                upsert.Set("$plot", series.Plot);
                upsert.Set("$releaseDate", series.ReleaseDate);
                upsert.Set("$rating", series.Rating);
                upsert.Set("$lastModifiedEpochSeconds", series.LastModifiedEpochSeconds);
                upsert.Set("$position", series.Position);
                upsert.Set("$syncStamp", series.SyncStamp);
                upsert.ExecuteNonQuery();
                written++;
            }
        }
        return written;
    }

    private static void UpsertCategories(
        SqliteConnection c,
        SqliteTransaction tx,
        VodKind kind,
        IReadOnlyList<XtreamCategory> categories,
        long stamp,
        bool hidden)
    {
        using var upsert = c.Command(tx, UpsertCategorySql, ("$kind", kind.DbName()), ("$hidden", Sql.Bit(hidden)), ("$syncStamp", stamp));
        upsert.Declare("$id", "$name", "$position");
        for (var i = 0; i < categories.Count; i++)
        {
            upsert.Set("$id", categories[i].Id);
            upsert.Set("$name", categories[i].Name);
            upsert.Set("$position", i);
            upsert.ExecuteNonQuery();
        }
    }

    private static int DeleteIds(SqliteConnection c, SqliteTransaction tx, string sqlPrefix, IReadOnlyList<long> ids)
    {
        var deleted = 0;
        foreach (var chunk in ids.Chunk(Sql.IdsPerQuery))
        {
            var args = new List<(string Name, object? Value)>();
            c.Execute(tx, sqlPrefix + Sql.InList("id", chunk, args), args.ToArray());
            deleted += chunk.Length;
        }
        return deleted;
    }

    private static PlaybackProgress? ReadProgress(SqliteConnection c, ProgressKind kind, long id) =>
        c.Query(
            null,
            "SELECT kind, id, seriesId, positionMs, durationMs, finished, updatedAt FROM playback_progress WHERE kind = $kind AND id = $id",
            r => new PlaybackProgress(
                LibraryEnums.ParseProgressKind(r.GetString(0)),
                r.GetInt64(1),
                r.LongOrNull(2),
                r.GetInt64(3),
                r.GetInt64(4),
                r.Bool(5),
                r.GetInt64(6)),
            ("$kind", kind.DbName()),
            ("$id", id))
            .FirstOrDefault();

    private static VodItem ToItem(MovieRow row) =>
        new(VodKind.Movie, row.StreamId, row.Name, row.PosterUrl, ProgressFraction.Of(row.PositionMs, row.DurationMs), row.Favorite);

    private static VodItem ToItem(SeriesRow row) =>
        new(VodKind.Series, row.SeriesId, row.Name, row.CoverUrl, null, row.Favorite);

    private static MovieEntity ToEntity(Movie movie, int position, long stamp) => new(
        movie.StreamId,
        movie.Name,
        TextNormalizer.Normalize(movie.Name),
        movie.CategoryId,
        movie.PosterUrl,
        movie.ContainerExtension,
        movie.Rating,
        movie.AddedAtEpochSeconds,
        position,
        stamp);

    private static SeriesEntity ToEntity(Series series, int position, long stamp) => new(
        series.SeriesId,
        series.Name,
        TextNormalizer.Normalize(series.Name),
        series.CategoryId,
        series.CoverUrl,
        series.Plot,
        series.ReleaseDate,
        series.Rating,
        series.LastModifiedEpochSeconds,
        position,
        stamp);

    private static VodCategorySummary ReadCategory(SqliteDataReader r) =>
        new(r.GetString(0), r.GetString(1), r.Bool(2), r.GetInt32(3));

    private static MovieRow ReadMovieRow(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.StringOrNull(2), r.StringOrNull(3), r.GetString(4), r.LongOrNull(5), r.LongOrNull(6), r.Bool(7));

    private static SeriesRow ReadSeriesRow(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.StringOrNull(2), r.StringOrNull(3), r.StringOrNull(4), r.StringOrNull(5), r.Bool(6));

    private static ContinueRow ReadContinueRow(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.StringOrNull(2), r.LongOrNull(3), r.LongOrNull(4), r.Bool(5), r.GetInt64(6));

    private static EpisodeRow ReadEpisode(SqliteDataReader r) =>
        new(
            r.GetInt64(0),
            r.GetInt64(1),
            r.GetInt32(2),
            r.IntOrNull(3),
            r.StringOrNull(4),
            r.GetString(5),
            r.IntOrNull(6),
            r.StringOrNull(7),
            r.StringOrNull(8),
            r.LongOrNull(9),
            r.LongOrNull(10),
            r.BoolOrNull(11));

    private static MovieEntity ReadMovieEntity(SqliteDataReader r) =>
        new(
            r.GetInt64(0),
            r.GetString(1),
            r.GetString(2),
            r.StringOrNull(3),
            r.StringOrNull(4),
            r.GetString(5),
            r.StringOrNull(6),
            r.LongOrNull(7),
            r.GetInt32(8),
            r.GetInt64(9));

    private static SeriesEntity ReadSeriesEntity(SqliteDataReader r) =>
        new(
            r.GetInt64(0),
            r.GetString(1),
            r.GetString(2),
            r.StringOrNull(3),
            r.StringOrNull(4),
            r.StringOrNull(5),
            r.StringOrNull(6),
            r.StringOrNull(7),
            r.LongOrNull(8),
            r.GetInt32(9),
            r.GetInt64(10));
}

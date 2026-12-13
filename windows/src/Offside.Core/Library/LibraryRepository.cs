using Microsoft.Data.Sqlite;
using Offside.Core.Xtream;

namespace Offside.Core.Library;

/// <summary>Só números, para o registo.</summary>
public sealed record LiveSyncReport(int Channels, int WithEpgId, int WithArchive, int MaxArchiveDays, long ElapsedMs)
{
    public string LogLine() =>
        $"liveSync channels={Channels} epgIds={WithEpgId} archive={WithArchive} archiveDays={MaxArchiveDays} ms={ElapsedMs}";
}

/// <summary>A lista de onde um canal foi aberto. O zapping percorre sempre esta lista.</summary>
public abstract record ZapContext
{
    private ZapContext() { }

    public sealed record Favorites : ZapContext
    {
        public static Favorites Instance { get; } = new();
    }

    public sealed record Category(string Id) : ZapContext;

    public sealed record Search(string Query) : ZapContext;
}

public sealed class LibraryRepository
{
    /// <summary>Canais pedidos ao servidor e escritos de cada vez.</summary>
    private const int ChannelBatch = 500;

    private const string RowColumns = "ch.streamId, ch.number, ch.name, ch.categoryId, ch.iconUrl, ch.position";

    private const string CategoriesSql = $"""
        SELECT c.id, c.name, c.hidden, COUNT(ch.streamId) AS channelCount
        FROM categories c LEFT JOIN channels ch ON ch.categoryId = c.id
        GROUP BY c.id ORDER BY {Sql.CategoryOrderBy}
        """;

    private const string FavoritesSql = $"""
        SELECT {RowColumns}, 1 AS favorite
        FROM channels ch JOIN favorites f ON f.streamId = ch.streamId
        ORDER BY f.addedAt, ch.position
        """;

    private const string CategoryChannelsSql = $"""
        SELECT {RowColumns}, (f.streamId IS NOT NULL) AS favorite
        FROM channels ch LEFT JOIN favorites f ON f.streamId = ch.streamId
        WHERE ch.categoryId = $categoryId
        ORDER BY ch.position
        """;

    // Um canal de uma categoria escondida não aparece. Um canal sem categoria conhecida aparece.
    private const string SearchFrom = """
        FROM channels ch
        LEFT JOIN favorites f ON f.streamId = ch.streamId
        LEFT JOIN categories c ON c.id = ch.categoryId
        WHERE ch.nameNormalized LIKE $pattern ESCAPE '\' AND (c.hidden IS NULL OR c.hidden = 0)
        """;

    private const string SearchSql = $"""
        SELECT {RowColumns}, (f.streamId IS NOT NULL) AS favorite
        {SearchFrom}
        ORDER BY ch.position
        """;

    // Zapping: o canal seguinte ou anterior na ordem da lista.
    private const string NextInCategorySql = $"""
        SELECT {RowColumns}, (f.streamId IS NOT NULL) AS favorite
        FROM channels ch LEFT JOIN favorites f ON f.streamId = ch.streamId
        WHERE ch.categoryId = $categoryId AND ch.position > $position
        ORDER BY ch.position LIMIT 1
        """;

    private const string PreviousInCategorySql = $"""
        SELECT {RowColumns}, (f.streamId IS NOT NULL) AS favorite
        FROM channels ch LEFT JOIN favorites f ON f.streamId = ch.streamId
        WHERE ch.categoryId = $categoryId AND ch.position < $position
        ORDER BY ch.position DESC LIMIT 1
        """;

    private const string NextInSearchSql = $"""
        SELECT {RowColumns}, (f.streamId IS NOT NULL) AS favorite
        {SearchFrom}
            AND ch.position > $position
        ORDER BY ch.position LIMIT 1
        """;

    private const string PreviousInSearchSql = $"""
        SELECT {RowColumns}, (f.streamId IS NOT NULL) AS favorite
        {SearchFrom}
            AND ch.position < $position
        ORDER BY ch.position DESC LIMIT 1
        """;

    // Não toca em `hidden` nem em `userPosition`, para as escolhas do utilizador sobreviverem às
    // sincronizações. Uma categoria nova entra com $hidden, que a conta pode pôr a verdadeiro.
    private const string UpsertCategorySql = """
        INSERT INTO categories (id, name, position, hidden, syncStamp)
        VALUES ($id, $name, $position, $hidden, $syncStamp)
        ON CONFLICT(id) DO UPDATE SET
            name = excluded.name, position = excluded.position, syncStamp = excluded.syncStamp
        """;

    private const string UpsertChannelSql = """
        INSERT OR REPLACE INTO channels
            (streamId, number, name, nameNormalized, categoryId, iconUrl, epgChannelId, position, syncStamp, archiveDays)
        VALUES ($streamId, $number, $name, $nameNormalized, $categoryId, $iconUrl, $epgChannelId, $position, $syncStamp, $archiveDays)
        """;

    private readonly LibraryDatabase database;
    private readonly IXtreamSource source;
    private readonly Func<long> clock;

    public LibraryRepository(LibraryDatabase database, IXtreamSource source, Func<long>? clock = null)
    {
        this.database = database;
        this.source = source;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public Task<IReadOnlyList<CategorySummary>> CategoriesAsync(CancellationToken ct = default) =>
        database.ReadAsync<IReadOnlyList<CategorySummary>>(
            c => c.Query(null, CategoriesSql, r => new CategorySummary(r.GetString(0), r.GetString(1), r.Bool(2), r.GetInt32(3))),
            ct);

    public Task<IReadOnlyList<ChannelRow>> FavoriteChannelsAsync(CancellationToken ct = default) =>
        database.ReadAsync<IReadOnlyList<ChannelRow>>(c => c.Query(null, FavoritesSql, ReadRow), ct);

    public Task<SyncInfo?> SyncInfoAsync(CancellationToken ct = default) =>
        database.ReadAsync(
            c => c.Query(
                null,
                "SELECT lastSyncAt, accountStatus, expiresAtEpochSeconds, maxConnections, allowedFormats FROM sync_info WHERE id = 1",
                r => new SyncInfo(r.GetInt64(0), r.StringOrNull(1), r.LongOrNull(2), r.IntOrNull(3), r.GetString(4)))
                .FirstOrDefault(),
            ct);

    public Task<IReadOnlyList<ChannelRow>> CategoryChannelsAsync(string categoryId, CancellationToken ct = default) =>
        database.ReadAsync<IReadOnlyList<ChannelRow>>(
            c => c.Query(null, CategoryChannelsSql, ReadRow, ("$categoryId", categoryId)),
            ct);

    public Task<IReadOnlyList<ChannelRow>> SearchChannelsAsync(string query, CancellationToken ct = default)
    {
        var pattern = TextNormalizer.LikePattern(query);
        return database.ReadAsync<IReadOnlyList<ChannelRow>>(
            c => c.Query(null, SearchSql, ReadRow, ("$pattern", pattern)),
            ct);
    }

    /// <summary>Canal seguinte ou anterior na lista de onde o canal foi aberto, a dar a volta nas pontas.</summary>
    public async Task<ChannelRow?> NeighborAsync(ZapContext context, ChannelRow current, bool forward, CancellationToken ct = default)
    {
        switch (context)
        {
            case ZapContext.Favorites:
            {
                var favorites = await FavoriteChannelsAsync(ct).ConfigureAwait(false);
                if (favorites.Count == 0) return null;
                var index = -1;
                for (var i = 0; i < favorites.Count; i++)
                {
                    if (favorites[i].StreamId == current.StreamId)
                    {
                        index = i;
                        break;
                    }
                }
                if (forward) return favorites[(index + 1) % favorites.Count];
                return index <= 0 ? favorites[^1] : favorites[index - 1];
            }
            case ZapContext.Category category:
                return await database.ReadAsync(
                    c => forward
                        ? Neighbor(c, NextInCategorySql, current.Position, -1, ("$categoryId", category.Id))
                        : Neighbor(c, PreviousInCategorySql, current.Position, int.MaxValue, ("$categoryId", category.Id)),
                    ct).ConfigureAwait(false);
            case ZapContext.Search search:
            {
                var pattern = TextNormalizer.LikePattern(search.Query);
                return await database.ReadAsync(
                    c => forward
                        ? Neighbor(c, NextInSearchSql, current.Position, -1, ("$pattern", pattern))
                        : Neighbor(c, PreviousInSearchSql, current.Position, int.MaxValue, ("$pattern", pattern)),
                    ct).ConfigureAwait(false);
            }
            default:
                return null;
        }
    }

    public Task<int> IndexInCategoryAsync(string categoryId, int position, CancellationToken ct = default) =>
        database.ReadAsync(
            c => c.Count(
                null,
                "SELECT COUNT(*) FROM channels WHERE categoryId = $categoryId AND position < $position",
                ("$categoryId", categoryId),
                ("$position", position)),
            ct);

    public async Task<IReadOnlyList<string>> AllowedFormatsAsync(CancellationToken ct = default)
    {
        var formats = await database.ReadAsync(
            c => c.ScalarString(null, "SELECT allowedFormats FROM sync_info WHERE id = 1"),
            ct).ConfigureAwait(false);
        return (formats ?? "").Split(',').Where(it => !string.IsNullOrWhiteSpace(it)).ToList();
    }

    public async Task<bool> IsSyncDueAsync(CancellationToken ct = default)
    {
        var last = await database.ReadAsync(
            c => c.ScalarLong(null, "SELECT lastSyncAt FROM sync_info WHERE id = 1"),
            ct).ConfigureAwait(false);
        return SyncPolicy.IsDue(last, clock());
    }

    /// <summary>
    /// Atualiza a biblioteca a partir do servidor. Só apaga o que desapareceu depois de ler tudo
    /// com sucesso, por isso uma falha a meio não perde canais nem favoritos. Com
    /// <paramref name="hideNewCategories"/>, as categorias que aparecem pela primeira vez ficam escondidas.
    /// </summary>
    public async Task<LiveSyncReport> SyncAsync(
        XtreamCredentials credentials,
        bool hideNewCategories = false,
        Action<int>? onProgress = null,
        CancellationToken ct = default)
    {
        var stamp = clock();
        var account = await source.LoginAsync(credentials, ct).ConfigureAwait(false);
        var categories = await source.CategoriesAsync(credentials, ct).ConfigureAwait(false);

        var position = 0;
        var withEpgId = 0;
        var withArchive = 0;
        var maxArchiveDays = 0;
        var total = await source.ForEachChannelBatchAsync(
            credentials,
            ChannelBatch,
            async batch =>
            {
                var first = position;
                foreach (var channel in batch)
                {
                    if (channel.EpgChannelId != null) withEpgId++;
                    if (channel.ArchiveDays is { } days)
                    {
                        withArchive++;
                        maxArchiveDays = Math.Max(maxArchiveDays, days);
                    }
                }
                position += batch.Count;
                await database.WriteAsync(
                    DataChange.Channels,
                    (c, tx) => UpsertChannels(c, tx, batch, first, stamp),
                    ct).ConfigureAwait(false);
                onProgress?.Invoke(position);
            },
            ct).ConfigureAwait(false);
        // Uma resposta vazia é mais provável num problema do servidor do que numa conta sem canais.
        if (total == 0) throw new XtreamException.EmptyLibrary();

        await database.WriteAsync(
            DataChange.Categories | DataChange.Channels | DataChange.Favorites | DataChange.SyncInfo,
            (c, tx) =>
            {
                using (var upsert = c.Command(tx, UpsertCategorySql))
                {
                    upsert.Declare("$id", "$name", "$position", "$hidden", "$syncStamp");
                    for (var i = 0; i < categories.Count; i++)
                    {
                        upsert.Set("$id", categories[i].Id);
                        upsert.Set("$name", categories[i].Name);
                        upsert.Set("$position", i);
                        upsert.Set("$hidden", Sql.Bit(hideNewCategories));
                        upsert.Set("$syncStamp", stamp);
                        upsert.ExecuteNonQuery();
                    }
                }
                c.Execute(tx, "DELETE FROM categories WHERE syncStamp != $s", ("$s", stamp));
                c.Execute(tx, "DELETE FROM channels WHERE syncStamp != $s", ("$s", stamp));
                c.Execute(tx, "DELETE FROM favorites WHERE streamId NOT IN (SELECT streamId FROM channels)");
                c.Execute(
                    tx,
                    """
                    INSERT OR REPLACE INTO sync_info
                        (id, lastSyncAt, accountStatus, expiresAtEpochSeconds, maxConnections, allowedFormats)
                    VALUES (1, $lastSyncAt, $accountStatus, $expires, $maxConnections, $allowedFormats)
                    """,
                    ("$lastSyncAt", stamp),
                    ("$accountStatus", account.Status),
                    ("$expires", account.ExpiresAtEpochSeconds),
                    ("$maxConnections", account.MaxConnections),
                    ("$allowedFormats", string.Join(",", account.AllowedFormats)));
            },
            ct).ConfigureAwait(false);
        return new LiveSyncReport(total, withEpgId, withArchive, maxArchiveDays, clock() - stamp);
    }

    /// <summary>
    /// Várias categorias numa só transação. Cada escrita faz o ecrã voltar a ler as categorias,
    /// por isso gravar uma de cada vez tornava a lista lenta.
    /// </summary>
    public Task SetCategoriesHiddenAsync(IReadOnlyDictionary<string, bool> changes, CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.Categories,
            (c, tx) =>
            {
                foreach (var group in changes.GroupBy(it => it.Value, it => it.Key))
                {
                    foreach (var chunk in group.Chunk(Sql.IdsPerQuery))
                    {
                        var args = new List<(string Name, object? Value)> { ("$hidden", Sql.Bit(group.Key)) };
                        var ids = Sql.InList("id", chunk, args);
                        c.Execute(tx, $"UPDATE categories SET hidden = $hidden WHERE id IN {ids}", args.ToArray());
                    }
                }
            },
            ct);

    public Task SetAllCategoriesHiddenAsync(bool hidden, CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.Categories,
            (c, tx) => c.Execute(tx, "UPDATE categories SET hidden = $hidden", ("$hidden", Sql.Bit(hidden))),
            ct);

    /// <summary>
    /// Guarda a ordem das categorias escolhida pelo utilizador. Pode vir só parte delas, como as
    /// visíveis no ecrã principal: as outras ficam onde estavam (<see cref="CategoryOrder.Merge"/>).
    /// As que o fornecedor acrescentar depois aparecem no fim.
    /// </summary>
    public Task SetCategoryOrderAsync(IReadOnlyList<string> orderedIds, CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.Categories,
            (c, tx) =>
            {
                var current = c.Query(tx, $"SELECT c.id FROM categories c ORDER BY {Sql.CategoryOrderBy}", r => r.GetString(0));
                var merged = CategoryOrder.Merge(current, orderedIds);
                using var update = c.Command(tx, "UPDATE categories SET userPosition = $userPosition WHERE id = $id");
                update.Declare("$userPosition", "$id");
                for (var i = 0; i < merged.Count; i++)
                {
                    update.Set("$userPosition", i);
                    update.Set("$id", merged[i]);
                    update.ExecuteNonQuery();
                }
            },
            ct);

    /// <summary>Volta à ordem do fornecedor.</summary>
    public Task ResetCategoryOrderAsync(CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.Categories,
            (c, tx) => c.Execute(tx, "UPDATE categories SET userPosition = NULL"),
            ct);

    public Task AddFavoriteAsync(long streamId, CancellationToken ct = default)
    {
        var addedAt = clock();
        return database.WriteAsync(
            DataChange.Favorites,
            (c, tx) => c.Execute(
                tx,
                "INSERT OR REPLACE INTO favorites (streamId, addedAt) VALUES ($streamId, $addedAt)",
                ("$streamId", streamId),
                ("$addedAt", addedAt)),
            ct);
    }

    public Task RemoveFavoriteAsync(long streamId, CancellationToken ct = default) =>
        database.WriteAsync(
            DataChange.Favorites,
            (c, tx) => c.Execute(tx, "DELETE FROM favorites WHERE streamId = $streamId", ("$streamId", streamId)),
            ct);

    /// <summary>Apaga tudo o que está na base de dados da conta, filmes, séries e guia incluídos.</summary>
    public Task ClearAsync(CancellationToken ct = default) => database.ClearAllAsync(ct);

    private static ChannelRow? Neighbor(
        SqliteConnection c,
        string sql,
        int position,
        int wrapPosition,
        (string Name, object? Value) filter) =>
        c.Query(null, sql, ReadRow, filter, ("$position", position)).FirstOrDefault()
            ?? c.Query(null, sql, ReadRow, filter, ("$position", wrapPosition)).FirstOrDefault();

    private static void UpsertChannels(
        SqliteConnection c,
        SqliteTransaction tx,
        IReadOnlyList<LiveChannel> batch,
        int firstPosition,
        long stamp)
    {
        using var upsert = c.Command(tx, UpsertChannelSql);
        upsert.Declare(
            "$streamId", "$number", "$name", "$nameNormalized", "$categoryId", "$iconUrl", "$epgChannelId",
            "$position", "$syncStamp", "$archiveDays");
        for (var i = 0; i < batch.Count; i++)
        {
            var channel = batch[i];
            upsert.Set("$streamId", channel.StreamId);
            upsert.Set("$number", channel.Number);
            upsert.Set("$name", channel.Name);
            upsert.Set("$nameNormalized", TextNormalizer.Normalize(channel.Name));
            upsert.Set("$categoryId", channel.CategoryId);
            upsert.Set("$iconUrl", channel.IconUrl);
            upsert.Set("$epgChannelId", channel.EpgChannelId);
            upsert.Set("$position", firstPosition + i);
            upsert.Set("$syncStamp", stamp);
            upsert.Set("$archiveDays", channel.ArchiveDays);
            upsert.ExecuteNonQuery();
        }
    }

    internal static ChannelRow ReadRow(SqliteDataReader r) =>
        new(r.GetInt64(0), r.IntOrNull(1), r.GetString(2), r.StringOrNull(3), r.StringOrNull(4), r.GetInt32(5), r.Bool(6));
}

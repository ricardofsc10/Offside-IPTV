using Microsoft.Data.Sqlite;

namespace Offside.Core.Library;

/// <summary>
/// O que mudou numa escrita, para o ecrã voltar a ler só o que precisa. Cada valor é um grupo de
/// tabelas: uma consulta que junta várias tabelas depende de todos os grupos delas (a pesquisa de
/// canais, por exemplo, depende de <see cref="Channels"/>, <see cref="Favorites"/> e <see cref="Categories"/>).
/// </summary>
[Flags]
public enum DataChange
{
    None = 0,
    Channels = 1,
    Categories = 2,
    Favorites = 4,
    SyncInfo = 8,
    Movies = 16,
    Series = 32,
    VodCategories = 64,
    VodFavorites = 128,
    Progress = 256,
    /// <summary>Os episódios e a hora em que foram pedidos.</summary>
    Episodes = 512,
    ContinueDismissed = 1024,
    VodSyncInfo = 2048,
    /// <summary>Todas as tabelas do guia.</summary>
    Epg = 4096,
}

public sealed record ChannelRow(
    long StreamId,
    int? Number,
    string Name,
    string? CategoryId,
    string? IconUrl,
    int Position,
    bool Favorite);

public sealed record CategorySummary(string Id, string Name, bool Hidden, int ChannelCount);

/// <summary>Estado da última sincronização bem-sucedida. Nunca guarda credenciais.</summary>
public sealed record SyncInfo(
    long LastSyncAt,
    string? AccountStatus,
    long? ExpiresAtEpochSeconds,
    int? MaxConnections,
    string AllowedFormats);

/// <summary>
/// A base de dados de uma conta: canais, filmes, séries e guia. Cada operação abre a sua ligação
/// (do conjunto de ligações), por isso as leituras não esperam por uma sincronização a correr.
/// As escritas passam uma de cada vez, para não darem SQLITE_BUSY entre si.
/// </summary>
public sealed class LibraryDatabase : IDisposable
{
    /// <summary>O esquema da versão 7 da base de dados Room da app Android, todo de uma vez.</summary>
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS categories (
            id TEXT NOT NULL, name TEXT NOT NULL, position INTEGER NOT NULL, hidden INTEGER NOT NULL,
            syncStamp INTEGER NOT NULL, userPosition INTEGER DEFAULT NULL, PRIMARY KEY(id));
        CREATE TABLE IF NOT EXISTS channels (
            streamId INTEGER NOT NULL, number INTEGER, name TEXT NOT NULL, nameNormalized TEXT NOT NULL,
            categoryId TEXT, iconUrl TEXT, epgChannelId TEXT, position INTEGER NOT NULL, syncStamp INTEGER NOT NULL,
            archiveDays INTEGER DEFAULT NULL, PRIMARY KEY(streamId));
        CREATE INDEX IF NOT EXISTS index_channels_categoryId_position ON channels (categoryId, position);
        CREATE INDEX IF NOT EXISTS index_channels_nameNormalized ON channels (nameNormalized);
        CREATE TABLE IF NOT EXISTS favorites (
            streamId INTEGER NOT NULL, addedAt INTEGER NOT NULL, PRIMARY KEY(streamId));
        CREATE TABLE IF NOT EXISTS sync_info (
            id INTEGER NOT NULL, lastSyncAt INTEGER NOT NULL, accountStatus TEXT, expiresAtEpochSeconds INTEGER,
            maxConnections INTEGER, allowedFormats TEXT NOT NULL, PRIMARY KEY(id));
        CREATE TABLE IF NOT EXISTS vod_categories (
            kind TEXT NOT NULL, id TEXT NOT NULL, name TEXT NOT NULL, position INTEGER NOT NULL, hidden INTEGER NOT NULL,
            syncStamp INTEGER NOT NULL, userPosition INTEGER DEFAULT NULL, PRIMARY KEY(kind, id));
        CREATE TABLE IF NOT EXISTS movies (
            streamId INTEGER NOT NULL, name TEXT NOT NULL, nameNormalized TEXT NOT NULL, categoryId TEXT, posterUrl TEXT,
            containerExtension TEXT NOT NULL, rating TEXT, addedAtEpochSeconds INTEGER, position INTEGER NOT NULL,
            syncStamp INTEGER NOT NULL, PRIMARY KEY(streamId));
        CREATE INDEX IF NOT EXISTS index_movies_categoryId_position ON movies (categoryId, position);
        CREATE TABLE IF NOT EXISTS series (
            seriesId INTEGER NOT NULL, name TEXT NOT NULL, nameNormalized TEXT NOT NULL, categoryId TEXT, coverUrl TEXT,
            plot TEXT, releaseDate TEXT, rating TEXT, lastModifiedEpochSeconds INTEGER, position INTEGER NOT NULL,
            syncStamp INTEGER NOT NULL, PRIMARY KEY(seriesId));
        CREATE INDEX IF NOT EXISTS index_series_categoryId_position ON series (categoryId, position);
        CREATE TABLE IF NOT EXISTS episodes (
            id INTEGER NOT NULL, seriesId INTEGER NOT NULL, season INTEGER NOT NULL, number INTEGER, title TEXT,
            containerExtension TEXT NOT NULL, durationSeconds INTEGER, plot TEXT, imageUrl TEXT, position INTEGER NOT NULL,
            PRIMARY KEY(id));
        CREATE INDEX IF NOT EXISTS index_episodes_seriesId_season_number ON episodes (seriesId, season, number);
        CREATE TABLE IF NOT EXISTS episodes_fetch (
            seriesId INTEGER NOT NULL, fetchedAt INTEGER NOT NULL, PRIMARY KEY(seriesId));
        CREATE TABLE IF NOT EXISTS playback_progress (
            kind TEXT NOT NULL, id INTEGER NOT NULL, seriesId INTEGER, positionMs INTEGER NOT NULL,
            durationMs INTEGER NOT NULL, finished INTEGER NOT NULL, updatedAt INTEGER NOT NULL, PRIMARY KEY(kind, id));
        CREATE INDEX IF NOT EXISTS index_playback_progress_updatedAt ON playback_progress (updatedAt);
        CREATE TABLE IF NOT EXISTS vod_favorites (
            kind TEXT NOT NULL, id INTEGER NOT NULL, addedAt INTEGER NOT NULL, PRIMARY KEY(kind, id));
        CREATE TABLE IF NOT EXISTS vod_sync_info (
            id INTEGER NOT NULL, lastSyncAt INTEGER NOT NULL, movieCount INTEGER NOT NULL, seriesCount INTEGER NOT NULL,
            PRIMARY KEY(id));
        CREATE TABLE IF NOT EXISTS continue_dismissed (
            kind TEXT NOT NULL, id INTEGER NOT NULL, dismissedAt INTEGER NOT NULL, PRIMARY KEY(kind, id));
        CREATE TABLE IF NOT EXISTS epg_channels (
            id TEXT NOT NULL, names TEXT NOT NULL, PRIMARY KEY(id));
        CREATE TABLE IF NOT EXISTS epg_programs (
            channelId TEXT NOT NULL, startMs INTEGER NOT NULL, stopMs INTEGER NOT NULL, title TEXT NOT NULL,
            description TEXT, sport INTEGER NOT NULL, PRIMARY KEY(channelId, startMs));
        CREATE INDEX IF NOT EXISTS index_epg_programs_stopMs ON epg_programs (stopMs);
        CREATE TABLE IF NOT EXISTS epg_links (
            streamId INTEGER NOT NULL, channelId TEXT NOT NULL, PRIMARY KEY(streamId));
        CREATE INDEX IF NOT EXISTS index_epg_links_channelId ON epg_links (channelId);
        CREATE TABLE IF NOT EXISTS epg_info (
            id INTEGER NOT NULL, importedAt INTEGER NOT NULL, sourceKey TEXT NOT NULL, channels INTEGER NOT NULL,
            programs INTEGER NOT NULL, linked INTEGER NOT NULL, PRIMARY KEY(id));
        PRAGMA user_version = 1;
        """;

    private static readonly string[] Tables =
    [
        "categories", "channels", "favorites", "sync_info", "vod_categories", "movies", "series", "episodes",
        "episodes_fetch", "playback_progress", "vod_favorites", "vod_sync_info", "continue_dismissed",
        "epg_channels", "epg_programs", "epg_links", "epg_info",
    ];

    private const DataChange Everything = (DataChange)((int)DataChange.Epg * 2 - 1);

    private readonly string connectionString;
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private volatile bool disposed;

    private LibraryDatabase(string filePath)
    {
        FilePath = filePath;
        connectionString = ConnectionString(filePath);
    }

    /// <summary>O ficheiro da base de dados. Não tem credenciais, só o nome guardado na conta.</summary>
    public string FilePath { get; }

    /// <summary>
    /// Depois de cada escrita confirmada, com as tabelas que mudaram. Pode chegar fora do fio da
    /// interface: quem ouve tem de passar para lá.
    /// </summary>
    public event Action<DataChange>? Changed;

    /// <summary>Abre o ficheiro da conta, ou cria-o com o esquema completo.</summary>
    public static LibraryDatabase Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var database = new LibraryDatabase(path);
        using var connection = database.OpenConnection();
        // O modo WAL fica guardado no ficheiro e não pode mudar dentro de uma transação.
        using (var wal = connection.Command(null, "PRAGMA journal_mode=WAL"))
        {
            wal.ExecuteScalar();
        }
        using var transaction = connection.BeginTransaction();
        connection.Execute(transaction, Schema);
        transaction.Commit();
        return database;
    }

    /// <summary>Apaga o ficheiro de uma conta e os ficheiros auxiliares. A base de dados tem de estar fechada.</summary>
    public static void DeleteFiles(string path)
    {
        // As ligações guardadas no conjunto mantêm os ficheiros abertos, e no Windows isso impede apagá-los.
        using (var connection = new SqliteConnection(ConnectionString(path)))
        {
            SqliteConnection.ClearPool(connection);
        }
        foreach (var file in new[] { path, path + "-wal", path + "-shm" })
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    /// <summary>Uma leitura numa ligação própria, fora do fio de quem chama.</summary>
    public Task<T> ReadAsync<T>(Func<SqliteConnection, T> read, CancellationToken ct = default) =>
        Task.Run(
            () =>
            {
                using var connection = OpenConnection();
                return read(connection);
            },
            ct);

    /// <summary>
    /// Uma escrita numa transação, uma de cada vez. Depois de confirmada, avisa [Changed] com
    /// <paramref name="changes"/> (nada com <see cref="DataChange.None"/>).
    /// </summary>
    public async Task<T> WriteAsync<T>(
        DataChange changes,
        Func<SqliteConnection, SqliteTransaction, T> write,
        CancellationToken ct = default)
    {
        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        T result;
        try
        {
            result = await Task.Run(
                () =>
                {
                    using var connection = OpenConnection();
                    using var transaction = connection.BeginTransaction();
                    var value = write(connection, transaction);
                    transaction.Commit();
                    return value;
                },
                ct).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
        NotifyChanged(changes);
        return result;
    }

    public Task WriteAsync(
        DataChange changes,
        Action<SqliteConnection, SqliteTransaction> write,
        CancellationToken ct = default) =>
        WriteAsync<bool>(
            changes,
            (connection, transaction) =>
            {
                write(connection, transaction);
                return true;
            },
            ct);

    /// <summary>Avisa quem ouve de uma mudança feita sem passar por [WriteAsync] com essas tabelas.</summary>
    public void NotifyChanged(DataChange changes)
    {
        if (changes != DataChange.None) Changed?.Invoke(changes);
    }

    /// <summary>Apaga o conteúdo de todas as tabelas, como o <c>clearAllTables</c> do Room.</summary>
    public Task ClearAllAsync(CancellationToken ct = default) =>
        WriteAsync(
            Everything,
            (connection, transaction) =>
            {
                foreach (var table in Tables) connection.Execute(transaction, "DELETE FROM " + table);
            },
            ct);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        using (var connection = new SqliteConnection(connectionString))
        {
            SqliteConnection.ClearPool(connection);
        }
        writeLock.Dispose();
    }

    internal SqliteConnection OpenConnection()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();
            // Valem só para esta ligação, por isso vão em cada abertura.
            connection.Execute(null, "PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=5000;");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static string ConnectionString(string path) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Private,
        Pooling = true,
        ForeignKeys = false,
        DefaultTimeout = 30,
    }.ToString();
}

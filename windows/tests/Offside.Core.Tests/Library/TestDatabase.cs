using Offside.Core.Library;
using Offside.Core.Xtream;

namespace Offside.Core.Tests.Library;

/// <summary>Uma base de dados num ficheiro numa pasta temporária, apagada no fim do teste.</summary>
internal sealed class TestDatabase : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "offside-tests-" + Guid.NewGuid().ToString("N"));

    public TestDatabase()
    {
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, "library.db");
        Database = LibraryDatabase.Open(FilePath);
    }

    public string FilePath { get; }

    public LibraryDatabase Database { get; }

    public Task<List<long>> Ids(string sql) =>
        Database.ReadAsync(c => c.Query(null, sql, r => r.GetInt64(0)));

    public void Dispose()
    {
        Database.Dispose();
        try
        {
            LibraryDatabase.DeleteFiles(FilePath);
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // Uma pasta temporária esquecida não deve fazer falhar o teste.
        }
    }
}

internal sealed class FakeXtreamSource : IXtreamSource
{
    public IReadOnlyList<XtreamCategory> Categories { get; set; } = [];
    public IReadOnlyList<LiveChannel> Channels { get; set; } = [];
    public bool FailAfterBatch { get; set; }

    public Task<AccountInfo> LoginAsync(XtreamCredentials credentials, CancellationToken ct = default) =>
        Task.FromResult(new AccountInfo("Active", 1_893_456_000L, 1, 0, ["m3u8", "ts"]));

    public Task<IReadOnlyList<XtreamCategory>> CategoriesAsync(XtreamCredentials credentials, CancellationToken ct = default) =>
        Task.FromResult(Categories);

    // Um canal por lote, para testar uma falha a meio.
    public async Task<int> ForEachChannelBatchAsync(
        XtreamCredentials credentials,
        int batchSize,
        Func<IReadOnlyList<LiveChannel>, Task> onBatch,
        CancellationToken ct = default)
    {
        foreach (var channel in Channels)
        {
            await onBatch([channel]);
            if (FailAfterBatch) throw new XtreamException.Network();
        }
        return Channels.Count;
    }
}

internal sealed class FakeVodSource : IVodSource
{
    public IReadOnlyList<XtreamCategory> MovieCategories { get; set; } = [];
    public IReadOnlyList<XtreamCategory> SeriesCategories { get; set; } = [];
    public IReadOnlyList<Movie> Movies { get; set; } = [];
    public IReadOnlyList<Series> SeriesList { get; set; } = [];
    public IReadOnlyList<Episode> Episodes { get; set; } = [];
    public bool FailSeries { get; set; }
    public int EpisodeRequests { get; private set; }

    public Task<IReadOnlyList<XtreamCategory>> MovieCategoriesAsync(XtreamCredentials credentials, CancellationToken ct = default) =>
        Task.FromResult(MovieCategories);

    public Task<IReadOnlyList<XtreamCategory>> SeriesCategoriesAsync(XtreamCredentials credentials, CancellationToken ct = default) =>
        Task.FromResult(SeriesCategories);

    public async Task<int> ForEachMovieBatchAsync(
        XtreamCredentials credentials,
        int batchSize,
        Func<IReadOnlyList<Movie>, Task> onBatch,
        CancellationToken ct = default)
    {
        foreach (var movie in Movies) await onBatch([movie]);
        return Movies.Count;
    }

    public async Task<int> ForEachSeriesBatchAsync(
        XtreamCredentials credentials,
        int batchSize,
        Func<IReadOnlyList<Series>, Task> onBatch,
        CancellationToken ct = default)
    {
        if (FailSeries) throw new XtreamException.Network();
        foreach (var series in SeriesList) await onBatch([series]);
        return SeriesList.Count;
    }

    public Task<IReadOnlyList<Episode>> SeriesEpisodesAsync(XtreamCredentials credentials, long seriesId, CancellationToken ct = default)
    {
        EpisodeRequests++;
        return Task.FromResult(Episodes);
    }

    public Task<MovieInfo> MovieInfoAsync(XtreamCredentials credentials, long streamId, CancellationToken ct = default) =>
        Task.FromResult(new MovieInfo(null, null, null, null, null));
}

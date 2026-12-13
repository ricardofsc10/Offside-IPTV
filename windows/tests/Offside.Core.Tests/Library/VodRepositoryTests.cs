using Offside.Core.Library;
using Offside.Core.Xtream;

namespace Offside.Core.Tests.Library;

public sealed class VodRepositoryTests : IDisposable
{
    private static readonly XtreamCredentials Credentials = new("http://example.test", "test", "test");

    private readonly FakeVodSource source = new();
    private readonly TestDatabase test = new();
    private readonly VodRepository repository;
    private long now = 1_000L;

    public VodRepositoryTests()
    {
        repository = new VodRepository(test.Database, source, clock: () => now, elapsed: () => now);
    }

    public void Dispose() => test.Dispose();

    [Fact]
    public async Task GuardaFilmesESeriesComAsCategoriasDeCadaTipo()
    {
        // O mesmo ID de categoria nos filmes e nas séries não pode colidir.
        source.MovieCategories = [Category("1", "Ação"), Category("2", "Drama")];
        source.SeriesCategories = [Category("1", "Comédia")];
        source.Movies = [NewMovie(10, "1"), NewMovie(11, "2"), NewMovie(12, "1", "mkv")];
        source.SeriesList = [NewSeries(20, "1")];
        var report = await repository.SyncAsync(Credentials);

        Assert.Equal(3, report.Movies);
        Assert.Equal(1, report.Series);
        Assert.Equal("mkv:1,mp4:2", report.MovieExtensions);
        Assert.Equal(
            [("Ação", 2), ("Drama", 1)],
            (await repository.MovieCategoriesAsync()).Select(it => (it.Name, it.ItemCount)));
        Assert.Equal([("Comédia", 1)], (await repository.SeriesCategoriesAsync()).Select(it => (it.Name, it.ItemCount)));
        Assert.Equal([10L, 12L], (await repository.MoviesInCategoryAsync("1")).Select(it => it.StreamId));
    }

    [Fact]
    public async Task SoEscreveOQueMudou()
    {
        source.Movies = [NewMovie(10, null), NewMovie(11, null)];
        Assert.Equal(2, (await repository.SyncAsync(Credentials)).Written);

        now += 1;
        Assert.Equal(0, (await repository.SyncAsync(Credentials)).Written);

        now += 1;
        source.Movies = [NewMovie(10, null), NewMovie(11, null) with { Name = "Outro nome" }];
        var report = await repository.SyncAsync(Credentials);
        Assert.Equal(1, report.Written);
        Assert.Equal("Outro nome", (await repository.MovieAsync(11))?.Name);
    }

    [Fact]
    public async Task CategoriaEscondidaSobreviveASincronizacao()
    {
        source.MovieCategories = [Category("1")];
        source.Movies = [NewMovie(10, "1")];
        await repository.SyncAsync(Credentials);
        await repository.SetCategoriesHiddenAsync(VodKind.Movie, new Dictionary<string, bool> { ["1"] = true });

        now += 1;
        await repository.SyncAsync(Credentials);
        Assert.True(Assert.Single(await repository.MovieCategoriesAsync()).Hidden);
        Assert.Empty(await Search("filme"));
    }

    [Fact]
    public async Task OrdemDasCategoriasDeFilmesNaoMexeNasSeries()
    {
        source.MovieCategories = [Category("1", "Ação"), Category("2", "Drama"), Category("3", "Terror")];
        source.SeriesCategories = [Category("1", "Comédia"), Category("2", "Crime")];
        await repository.SyncAsync(Credentials);

        await repository.SetCategoryOrderAsync(VodKind.Movie, ["3", "1"]);
        source.MovieCategories = [Category("4", "Novos"), Category("1", "Ação"), Category("2", "Drama"), Category("3", "Terror")];
        now += 1;
        await repository.SyncAsync(Credentials);

        // Só se moveram "3" e "1", que trocam de lugar. "2" fica onde estava e "4", nova, vai para o fim.
        Assert.Equal(["3", "2", "1", "4"], (await repository.MovieCategoriesAsync()).Select(it => it.Id));
        Assert.Equal(["1", "2"], (await repository.SeriesCategoriesAsync()).Select(it => it.Id));

        await repository.ResetCategoryOrderAsync(VodKind.Movie);
        Assert.Equal(["4", "1", "2", "3"], (await repository.MovieCategoriesAsync()).Select(it => it.Id));
    }

    [Fact]
    public async Task ApagaOQueDesapareceuEOProgressoDele()
    {
        source.Movies = [NewMovie(10, null), NewMovie(11, null)];
        source.SeriesList = [NewSeries(20, null)];
        await repository.SyncAsync(Credentials);
        await repository.SaveProgressAsync(ProgressKind.Movie, 10, null, 60_000, 6_000_000);
        await repository.SaveProgressAsync(ProgressKind.Movie, 11, null, 60_000, 6_000_000);
        await repository.SaveProgressAsync(ProgressKind.Episode, 2001, 20, 60_000, 2_700_000);

        now += 1;
        source.Movies = [NewMovie(11, null)];
        source.SeriesList = [];
        var report = await repository.SyncAsync(Credentials);

        Assert.Equal(2, report.Deleted);
        Assert.Null(await repository.ProgressAsync(ProgressKind.Movie, 10));
        Assert.Equal(60_000L, (await repository.ProgressAsync(ProgressKind.Movie, 11))?.PositionMs);
        Assert.Null(await repository.ProgressAsync(ProgressKind.Episode, 2001));
    }

    [Fact]
    public async Task FalhaAMeioNaoApagaNada()
    {
        source.Movies = [NewMovie(10, null)];
        await repository.SyncAsync(Credentials);

        now += 1;
        source.Movies = [NewMovie(11, null)];
        source.FailSeries = true;
        await Assert.ThrowsAsync<XtreamException.Network>(() => repository.SyncAsync(Credentials));

        Assert.Equal([10L, 11L], (await Search("filme")).Order());
    }

    [Fact]
    public async Task EpisodiosSaoPedidosSoQuandoEstaoAntigos()
    {
        source.SeriesList = [NewSeries(20, null)];
        await repository.SyncAsync(Credentials);
        source.Episodes = [NewEpisode(2001, 1, 1), NewEpisode(2002, 1, 2)];

        await repository.RefreshEpisodesIfStaleAsync(Credentials, 20);
        await repository.RefreshEpisodesIfStaleAsync(Credentials, 20);
        Assert.Equal(1, source.EpisodeRequests);
        Assert.Equal([2001L, 2002L], (await repository.EpisodesAsync(20)).Select(it => it.Id));
        Assert.Equal(2002L, (await repository.NextEpisodeAsync(20, 2001))?.Id);
        Assert.Null(await repository.NextEpisodeAsync(20, 2002));

        now += EpisodesPolicy.RefreshMs;
        source.Episodes = [NewEpisode(2002, 1, 2)];
        await repository.RefreshEpisodesIfStaleAsync(Credentials, 20);
        Assert.Equal(2, source.EpisodeRequests);
        Assert.Equal([2002L], (await repository.EpisodesAsync(20)).Select(it => it.Id));
    }

    [Fact]
    public async Task ProgressoMarcaVistoESaiDeContinuarAVer()
    {
        source.Movies = [NewMovie(10, null), NewMovie(11, null)];
        await repository.SyncAsync(Credentials);
        await repository.SaveProgressAsync(ProgressKind.Movie, 10, null, 600_000, 6_000_000);
        now += 1;
        await repository.SaveProgressAsync(ProgressKind.Movie, 11, null, 5_900_000, 6_000_000);

        Assert.True((await repository.ProgressAsync(ProgressKind.Movie, 11))!.Finished);
        Assert.False((await repository.ProgressAsync(ProgressKind.Movie, 10))!.Finished);
        Assert.Equal([10L], (await repository.ContinueMoviesAsync()).Select(it => it.StreamId));
    }

    [Fact]
    public async Task RemoverDeContinuarAVerDuraAteVoltarAVer()
    {
        source.Movies = [NewMovie(10, null)];
        source.SeriesList = [NewSeries(20, null)];
        await repository.SyncAsync(Credentials);
        source.Episodes = [NewEpisode(2001, 1, 1), NewEpisode(2002, 1, 2)];
        await repository.RefreshEpisodesIfStaleAsync(Credentials, 20);
        await repository.SaveProgressAsync(ProgressKind.Movie, 10, null, 600_000, 6_000_000);
        await repository.SaveProgressAsync(ProgressKind.Episode, 2001, 20, 600_000, 2_700_000);
        Assert.Equal([10L], (await repository.ContinueMoviesAsync()).Select(it => it.StreamId));
        Assert.Equal([20L], (await repository.ContinueSeriesAsync()).Select(it => it.SeriesId));

        now += 1;
        await repository.RemoveFromContinueAsync(VodKind.Movie, 10);
        await repository.RemoveFromContinueAsync(VodKind.Series, 20);
        Assert.Empty(await repository.ContinueMoviesAsync());
        Assert.Empty(await repository.ContinueSeriesAsync());
        // A posição fica guardada.
        Assert.Equal(600_000L, (await repository.ProgressAsync(ProgressKind.Movie, 10))!.PositionMs);

        now += 1;
        await repository.SaveProgressAsync(ProgressKind.Movie, 10, null, 700_000, 6_000_000);
        await repository.SaveProgressAsync(ProgressKind.Episode, 2002, 20, 60_000, 2_700_000);
        Assert.Equal([10L], (await repository.ContinueMoviesAsync()).Select(it => it.StreamId));
        Assert.Equal([20L], (await repository.ContinueSeriesAsync()).Select(it => it.SeriesId));
    }

    [Fact]
    public async Task ContinuarAVerJuntaFilmesESeriesPelaHoraEPassaAoEpisodioSeguinte()
    {
        source.Movies = [NewMovie(10, null)];
        source.SeriesList = [NewSeries(20, null)];
        await repository.SyncAsync(Credentials);
        source.Episodes = [NewEpisode(2001, 1, 1), NewEpisode(2002, 1, 2)];
        await repository.RefreshEpisodesIfStaleAsync(Credentials, 20);

        await repository.SaveProgressAsync(ProgressKind.Movie, 10, null, 3_000_000, 6_000_000);
        now += 1;
        // O episódio 1 acabou, por isso a série continua no 2 e a barra não aparece.
        await repository.SaveProgressAsync(ProgressKind.Episode, 2001, 20, 2_700_000, 2_700_000);

        var items = await repository.ContinueWatchingAsync();
        Assert.Equal([(VodKind.Series, 20L), (VodKind.Movie, 10L)], items.Select(it => (it.Kind, it.Id)));
        Assert.Null(items[0].Progress);
        Assert.Equal(0.5f, items[1].Progress);
        Assert.Equal(2002L, await repository.ContinueEpisodeIdAsync(20));
        Assert.Equal(2002L, (await repository.ContinueEpisodeAsync(20))?.Id);
    }

    [Fact]
    public async Task GrelhaDasPrateleiras()
    {
        source.MovieCategories = [Category("1")];
        source.Movies = [NewMovie(10, "1"), NewMovie(11, "1")];
        await repository.SyncAsync(Credentials);
        await repository.SetFavoriteAsync(VodKind.Movie, 11, true);

        Assert.Empty(await repository.ItemsAsync(VodKind.Movie, VodShelf.Search.Instance, "  "));
        Assert.Equal([10L], (await repository.ItemsAsync(VodKind.Movie, VodShelf.Search.Instance, "filme 10")).Select(it => it.Id));
        Assert.Equal([11L], (await repository.ItemsAsync(VodKind.Movie, VodShelf.Favorites.Instance)).Select(it => it.Id));
        Assert.Equal(
            [false, true],
            (await repository.ItemsAsync(VodKind.Movie, new VodShelf.Category("1", "Categoria 1"))).Select(it => it.Favorite));
        Assert.True(await repository.IsFavoriteAsync(VodKind.Movie, 11));

        await repository.SetFavoriteAsync(VodKind.Movie, 11, false);
        Assert.False(await repository.IsFavoriteAsync(VodKind.Movie, 11));
    }

    private async Task<List<long>> Search(string query) =>
        (await repository.SearchMoviesAsync(query)).Select(it => it.StreamId).ToList();

    private static XtreamCategory Category(string id, string? name = null) => new(id, name ?? $"Categoria {id}");

    private static Movie NewMovie(long id, string? categoryId, string extension = "mp4") =>
        new(id, $"Filme {id}", categoryId, null, extension, null, null);

    private static Series NewSeries(long id, string? categoryId) =>
        new(id, $"Série {id}", categoryId, null, null, null, null, null);

    private static Episode NewEpisode(long id, int season, int number) =>
        new(id, season, number, $"Episódio {number}", "mkv", 2700, null, null);
}

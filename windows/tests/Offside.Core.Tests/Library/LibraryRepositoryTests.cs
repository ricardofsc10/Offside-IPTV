using Offside.Core.Library;
using Offside.Core.Xtream;

namespace Offside.Core.Tests.Library;

public sealed class LibraryRepositoryTests : IDisposable
{
    private static readonly XtreamCredentials Credentials = new("http://example.test", "test", "test");

    private readonly FakeXtreamSource source = new();
    private readonly TestDatabase test = new();
    private readonly LibraryRepository repository;
    private long now = 1_000L;

    public LibraryRepositoryTests()
    {
        repository = new LibraryRepository(test.Database, source, () => now);
    }

    public void Dispose() => test.Dispose();

    [Fact]
    public async Task GuardaCategoriasECanaisPelaOrdemDoFornecedor()
    {
        source.Categories = [Category("b"), Category("a")];
        source.Channels = [Channel(2, "b"), Channel(1, "a"), Channel(3, "b")];
        await repository.SyncAsync(Credentials);

        var categories = await repository.CategoriesAsync();
        Assert.Equal(["b", "a"], categories.Select(it => it.Id));
        Assert.Equal([2, 1], categories.Select(it => it.ChannelCount));
        Assert.Equal([2L, 1L, 3L], await StoredChannelIds());
    }

    [Fact]
    public async Task CategoriaEscondidaSobreviveASincronizacao()
    {
        source.Categories = [Category("a"), Category("b")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);
        await repository.SetCategoriesHiddenAsync(new Dictionary<string, bool> { ["a"] = true });

        source.Categories = [Category("a", name: "Novo nome"), Category("b")];
        now += 1;
        await repository.SyncAsync(Credentials);

        var categories = await repository.CategoriesAsync();
        var a = categories.First(it => it.Id == "a");
        Assert.True(a.Hidden);
        Assert.Equal("Novo nome", a.Name);
        Assert.False(categories.First(it => it.Id == "b").Hidden);
    }

    [Fact]
    public async Task CategoriasNovasEscondidasNaoMexemNasQueJaExistem()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);

        source.Categories = [Category("a"), Category("b")];
        now += 1;
        await repository.SyncAsync(Credentials, hideNewCategories: true);

        var categories = (await repository.CategoriesAsync()).ToDictionary(it => it.Id, it => it.Hidden);
        Assert.Equal(2, categories.Count);
        Assert.False(categories["a"]);
        Assert.True(categories["b"]);
    }

    [Fact]
    public async Task EsconderEmLoteEMostrarTodas()
    {
        source.Categories = [Category("a"), Category("b"), Category("c")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);

        await repository.SetAllCategoriesHiddenAsync(true);
        await repository.SetCategoriesHiddenAsync(new Dictionary<string, bool> { ["b"] = false, ["c"] = false });
        Assert.Equal(["a"], (await repository.CategoriesAsync()).Where(it => it.Hidden).Select(it => it.Id));

        await repository.SetAllCategoriesHiddenAsync(false);
        Assert.DoesNotContain(await repository.CategoriesAsync(), it => it.Hidden);
    }

    [Fact]
    public async Task OrdemDoUtilizadorSobreviveASincronizacaoENovasVaoParaOFim()
    {
        source.Categories = [Category("a"), Category("b"), Category("c")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);
        await repository.SetCategoryOrderAsync(["c", "a", "b"]);
        Assert.Equal(["c", "a", "b"], (await repository.CategoriesAsync()).Select(it => it.Id));

        // O fornecedor troca a ordem, tira "a" e acrescenta "e" e "d".
        source.Categories = [Category("e"), Category("b"), Category("d"), Category("c")];
        now += 1;
        await repository.SyncAsync(Credentials);

        Assert.Equal(["c", "b", "e", "d"], (await repository.CategoriesAsync()).Select(it => it.Id));
    }

    [Fact]
    public async Task VoltarAOrdemDoFornecedor()
    {
        source.Categories = [Category("a"), Category("b"), Category("c")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);
        await repository.SetCategoryOrderAsync(["b", "c", "a"]);

        await repository.ResetCategoryOrderAsync();

        Assert.Equal(["a", "b", "c"], (await repository.CategoriesAsync()).Select(it => it.Id));
    }

    [Fact]
    public async Task FavoritoSobreviveEDesapareceComOCanal()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a"), Channel(2, "a")];
        await repository.SyncAsync(Credentials);
        await repository.AddFavoriteAsync(1);
        await repository.AddFavoriteAsync(2);

        source.Channels = [Channel(2, "a")];
        now += 1;
        await repository.SyncAsync(Credentials);

        Assert.Equal([2L], (await repository.FavoriteChannelsAsync()).Select(it => it.StreamId));
        Assert.Equal([2L], await StoredChannelIds());
    }

    [Fact]
    public async Task RemoveCategoriaQueDesapareceu()
    {
        source.Categories = [Category("a"), Category("b")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);

        source.Categories = [Category("a")];
        now += 1;
        await repository.SyncAsync(Credentials);

        Assert.Equal(["a"], (await repository.CategoriesAsync()).Select(it => it.Id));
    }

    [Fact]
    public async Task FalhaAMeioNaoPerdeDados()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a"), Channel(2, "a")];
        await repository.SyncAsync(Credentials);
        await repository.AddFavoriteAsync(1);
        var firstSync = (await repository.SyncInfoAsync())?.LastSyncAt;

        source.FailAfterBatch = true;
        now += 1;
        await Assert.ThrowsAsync<XtreamException.Network>(() => repository.SyncAsync(Credentials));

        Assert.Equal([1L, 2L], (await StoredChannelIds()).Order());
        Assert.Equal([1L], (await repository.FavoriteChannelsAsync()).Select(it => it.StreamId));
        Assert.Equal(firstSync, (await repository.SyncInfoAsync())?.LastSyncAt);
    }

    [Fact]
    public async Task ListaVaziaDoServidorNaoApagaNada()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);

        source.Channels = [];
        now += 1;
        await Assert.ThrowsAsync<XtreamException.EmptyLibrary>(() => repository.SyncAsync(Credentials));

        Assert.Equal([1L], await StoredChannelIds());
    }

    [Fact]
    public async Task GuardaEstadoDaContaSemCredenciais()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);

        var info = await repository.SyncInfoAsync();
        Assert.NotNull(info);
        Assert.Equal(1_000L, info.LastSyncAt);
        Assert.Equal("Active", info.AccountStatus);
        Assert.Equal("m3u8,ts", info.AllowedFormats);
        Assert.DoesNotContain("test", info.ToString());
        Assert.Equal(["m3u8", "ts"], await repository.AllowedFormatsAsync());
    }

    [Fact]
    public async Task SincronizacaoDevidaSegueOIntervalo()
    {
        Assert.True(await repository.IsSyncDueAsync());
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);
        Assert.False(await repository.IsSyncDueAsync());

        now += SyncPolicy.IntervalMs;
        Assert.True(await repository.IsSyncDueAsync());
    }

    [Fact]
    public async Task LimparApagaTudo()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);
        await repository.AddFavoriteAsync(1);

        await repository.ClearAsync();

        Assert.Empty(await repository.CategoriesAsync());
        Assert.Empty(await repository.FavoriteChannelsAsync());
        Assert.Null(await repository.SyncInfoAsync());
    }

    [Fact]
    public async Task CanaisDaCategoriaVemPorOrdemEMarcamFavoritos()
    {
        source.Categories = [Category("a"), Category("b")];
        source.Channels = [Channel(3, "a"), Channel(1, "b"), Channel(2, "a")];
        await repository.SyncAsync(Credentials);
        await repository.AddFavoriteAsync(2);

        var rows = await repository.CategoryChannelsAsync("a");
        Assert.Equal([3L, 2L], rows.Select(it => it.StreamId));
        Assert.Equal([false, true], rows.Select(it => it.Favorite));
        Assert.Equal(1, await repository.IndexInCategoryAsync("a", rows[1].Position));
    }

    [Fact]
    public async Task PesquisaIgnoraAcentosMaiusculasEProcuraNoMeio()
    {
        source.Categories = [Category("a")];
        source.Channels =
        [
            new LiveChannel(1, 1, "SPORT São João HD", "a", null, null),
            new LiveChannel(2, 2, "Outro", "a", null, null),
        ];
        await repository.SyncAsync(Credentials);

        Assert.Equal([1L], await Search("sao joao"));
        Assert.Equal([1L], await Search("JOÃO"));
        Assert.Empty(await Search("inexistente"));
    }

    [Fact]
    public async Task PesquisaNaoInterpretaCaracteresEspeciais()
    {
        source.Categories = [Category("a")];
        source.Channels =
        [
            new LiveChannel(1, 1, "Canal 100%", "a", null, null),
            new LiveChannel(2, 2, "Canal 1000", "a", null, null),
        ];
        await repository.SyncAsync(Credentials);

        Assert.Equal([1L], await Search("100%"));
        Assert.Empty(await Search("c_nal"));
    }

    [Fact]
    public async Task PesquisaExcluiCategoriasEscondidasMasFavoritoContinua()
    {
        source.Categories = [Category("a"), Category("b")];
        source.Channels = [Channel(1, "a"), Channel(2, "b"), Channel(3, "desconhecida")];
        await repository.SyncAsync(Credentials);
        await repository.AddFavoriteAsync(1);
        await repository.SetCategoriesHiddenAsync(new Dictionary<string, bool> { ["a"] = true });

        Assert.Equal([2L, 3L], await Search("canal"));
        Assert.Equal([1L], (await repository.FavoriteChannelsAsync()).Select(it => it.StreamId));
    }

    [Fact]
    public async Task RemoverFavoritoTiraDaLista()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);
        await repository.AddFavoriteAsync(1);

        await repository.RemoveFavoriteAsync(1);

        Assert.Empty(await repository.FavoriteChannelsAsync());
    }

    [Fact]
    public async Task ZappingNaCategoriaDaAVoltaNasPontasEIgnoraOutras()
    {
        source.Categories = [Category("a"), Category("b")];
        source.Channels = [Channel(1, "a"), Channel(2, "b"), Channel(3, "a"), Channel(4, "a")];
        await repository.SyncAsync(Credentials);
        var context = new ZapContext.Category("a");

        Assert.Equal(3L, await Zap(context, 1, forward: true));
        Assert.Equal(4L, await Zap(context, 3, forward: true));
        Assert.Equal(1L, await Zap(context, 4, forward: true));
        Assert.Equal(4L, await Zap(context, 1, forward: false));
        Assert.Equal(1L, await Zap(context, 3, forward: false));
    }

    [Fact]
    public async Task ZappingNaPesquisaSoPassaPelosResultadosVisiveis()
    {
        source.Categories = [Category("a"), Category("b")];
        source.Channels =
        [
            new LiveChannel(1, 1, "Sport Um", "a", null, null),
            new LiveChannel(2, 2, "Outro", "a", null, null),
            new LiveChannel(3, 3, "Sport Dois", "b", null, null),
            new LiveChannel(4, 4, "Sport Três", "a", null, null),
        ];
        await repository.SyncAsync(Credentials);
        await repository.SetCategoriesHiddenAsync(new Dictionary<string, bool> { ["b"] = true });
        var context = new ZapContext.Search("sport");

        Assert.Equal(4L, await Zap(context, 1, forward: true));
        Assert.Equal(1L, await Zap(context, 4, forward: true));
        Assert.Equal(4L, await Zap(context, 1, forward: false));
    }

    [Fact]
    public async Task ZappingNosFavoritosSegueAOrdemEmQueForamMarcados()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a"), Channel(2, "a"), Channel(3, "a")];
        await repository.SyncAsync(Credentials);
        await repository.AddFavoriteAsync(3);
        now += 1;
        await repository.AddFavoriteAsync(1);

        Assert.Equal(1L, await Zap(ZapContext.Favorites.Instance, 3, forward: true));
        Assert.Equal(3L, await Zap(ZapContext.Favorites.Instance, 1, forward: true));
        Assert.Equal(1L, await Zap(ZapContext.Favorites.Instance, 3, forward: false));
    }

    [Fact]
    public async Task ZappingComUmSoCanalFicaNoMesmo()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);

        Assert.Equal(1L, await Zap(new ZapContext.Category("a"), 1, forward: true));
        Assert.Equal(1L, await Zap(new ZapContext.Category("a"), 1, forward: false));
    }

    [Fact]
    public async Task EscritasAvisamQuemOuveDoQueMudou()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);
        var changes = new List<DataChange>();
        test.Database.Changed += changes.Add;

        await repository.AddFavoriteAsync(1);
        await repository.SetAllCategoriesHiddenAsync(true);

        Assert.Equal([DataChange.Favorites, DataChange.Categories], changes);
    }

    [Fact]
    public async Task ReabrirOFicheiroMantemOsDados()
    {
        source.Categories = [Category("a")];
        source.Channels = [Channel(1, "a")];
        await repository.SyncAsync(Credentials);

        using var reopened = LibraryDatabase.Open(test.FilePath);
        var again = new LibraryRepository(reopened, source, () => now);
        Assert.Equal(["a"], (await again.CategoriesAsync()).Select(it => it.Id));
    }

    private async Task<long?> Zap(ZapContext context, long fromId, bool forward)
    {
        var current = (await repository.CategoryChannelsAsync("a")).FirstOrDefault(it => it.StreamId == fromId)
            ?? (await repository.CategoryChannelsAsync("b")).First(it => it.StreamId == fromId);
        return (await repository.NeighborAsync(context, current, forward))?.StreamId;
    }

    private async Task<List<long>> Search(string query) =>
        (await repository.SearchChannelsAsync(query)).Select(it => it.StreamId).ToList();

    private Task<List<long>> StoredChannelIds() => test.Ids("SELECT streamId FROM channels ORDER BY position");

    private static XtreamCategory Category(string id, string? name = null) => new(id, name ?? $"Categoria {id}");

    private static LiveChannel Channel(long id, string categoryId) =>
        new(id, (int)id, $"Canal {id}", categoryId, null, null);
}

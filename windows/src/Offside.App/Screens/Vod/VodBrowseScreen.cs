using System.Collections.ObjectModel;
using System.Windows.Threading;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Library;
using Offside.Core.Text;

namespace Offside.App.Screens.Vod;

/// <summary>Uma prateleira da coluna da esquerda: pesquisa, continuar, favoritos ou uma categoria.</summary>
public sealed class ShelfEntry(VodShelf shelf, string label) : Observable
{
    private bool _selected;
    private bool _picked;

    public VodShelf Shelf { get; } = shelf;
    public string Label { get; } = label;
    public string? CategoryId => (Shelf as VodShelf.Category)?.Id;
    public string Key => VodBrowseScreen.KeyOf(Shelf);

    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value)) Raise(nameof(Highlighted));
        }
    }

    /// <summary>Apanhada para mudar de lugar.</summary>
    public bool IsPicked
    {
        get => _picked;
        set
        {
            if (!Set(ref _picked, value)) return;
            Raise(nameof(Trailing));
            Raise(nameof(Highlighted));
        }
    }

    /// <summary>A barra branca: a prateleira aberta, ou a categoria apanhada.</summary>
    public bool Highlighted => IsSelected || IsPicked;

    public string? Trailing => IsPicked ? "↑↓" : null;
}

/// <summary>Uma linha da grelha de capas. A grelha virtualiza linhas, não capas.</summary>
public sealed class PosterRow(int index, IReadOnlyList<VodItem> items)
{
    public int Index { get; } = index;
    public IReadOnlyList<VodItem> Items { get; } = items;
}

/// <summary>
/// Filmes ou séries: prateleiras à esquerda e capas à direita (o VodBrowser da TV). O ecrã fica na
/// pilha ao abrir um título, por isso a prateleira, a pesquisa e a capa aberta mantêm-se ao voltar.
/// </summary>
public sealed class VodBrowseScreen : Screen
{
    private const int SearchDebounceMs = 250;
    // As escritas da sincronização chegam em rajadas: uma leitura no fim chega.
    private const int ReloadDelayMs = 300;
    private const DataChange CategoryChanges = DataChange.VodCategories | DataChange.Movies | DataChange.Series;
    private const DataChange ItemChanges = CategoryChanges | DataChange.VodFavorites | DataChange.Progress |
        DataChange.ContinueDismissed | DataChange.Episodes;

    private readonly AppModel _app;
    private readonly AccountSession _session;
    private readonly DispatcherTimer _searchTimer;
    private readonly DispatcherTimer _reloadTimer;
    private DataChange _pendingChanges;
    // A ordem mostrada enquanto se move uma categoria e até a base de dados ter a nova.
    private readonly List<string> _order = [];
    private string? _pickedId;
    private VodShelf? _shelf;
    private string _query = "";
    private string _searchedQuery = "";
    private ObservableCollection<ShelfEntry> _shelves = [];
    private IReadOnlyList<VodItem> _items = [];
    private IReadOnlyList<PosterRow> _rows = [];
    private int _columns = 5;
    private double _posterHeight = 270;
    private bool _loading = true;
    private int _loadVersion;
    private bool _closed;

    public VodBrowseScreen(AppModel app, VodKind kind)
    {
        _app = app;
        Kind = kind;
        _session = app.Session;
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SearchDebounceMs) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            ApplyQuery();
        };
        _reloadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ReloadDelayMs) };
        _reloadTimer.Tick += (_, _) =>
        {
            _reloadTimer.Stop();
            var changes = _pendingChanges;
            _pendingChanges = DataChange.None;
            if ((changes & CategoryChanges) != 0) _ = LoadCategories();
            if ((changes & ItemChanges) != 0) LoadItems(clear: false);
        };
        _session.DataChanged += OnDataChanged;
        _ = LoadCategories();
    }

    public VodKind Kind { get; }
    public Section HeaderSection => Kind == VodKind.Movie ? Section.Movies : Section.Series;
    public string SearchLabel => Strings.Get(Kind == VodKind.Movie ? "search_movie" : "search_series");

    /// <summary>A capa que tinha o foco, ou a última aberta. Ao voltar, o foco regressa a ela.</summary>
    public long? FocusItemId { get; set; }

    /// <summary>A vista acabou de abrir a prateleira com o teclado: o foco passa para a grelha quando ela carregar.</summary>
    public bool FocusGridWhenLoaded { get; set; }

    public ObservableCollection<ShelfEntry> Shelves
    {
        get => _shelves;
        private set => Set(ref _shelves, value);
    }

    public VodShelf? Shelf => _shelf;
    public bool IsSearch => _shelf is VodShelf.Search;
    public bool IsContinue => _shelf is VodShelf.Continue;
    public bool IsMoving => _pickedId != null;
    public string MoveHint => Strings.Get("categories_move_active");

    public string Query
    {
        get => _query;
        set
        {
            if (!Set(ref _query, value)) return;
            _searchTimer.Stop();
            _searchTimer.Start();
        }
    }

    public IReadOnlyList<VodItem> Items
    {
        get => _items;
        private set
        {
            if (!Set(ref _items, value)) return;
            BuildRows();
            Raise(nameof(EmptyMessage));
        }
    }

    public IReadOnlyList<PosterRow> Rows
    {
        get => _rows;
        private set => Set(ref _rows, value);
    }

    public int Columns => _columns;

    /// <summary>A altura das capas, 2:3 da largura de cada coluna.</summary>
    public double PosterHeight
    {
        get => _posterHeight;
        private set => Set(ref _posterHeight, value);
    }

    public bool Loading
    {
        get => _loading;
        private set
        {
            if (Set(ref _loading, value)) Raise(nameof(EmptyMessage));
        }
    }

    public string? EmptyMessage
    {
        get
        {
            if (Loading || Items.Count > 0 || _shelf == null) return null;
            var movies = Kind == VodKind.Movie;
            return _shelf switch
            {
                VodShelf.Search => Strings.Get(string.IsNullOrWhiteSpace(_query) ? "search_name_hint" : "no_results"),
                VodShelf.Continue => Strings.Get(movies ? "movies_in_progress_none" : "series_in_progress_none"),
                VodShelf.Favorites => Strings.Get(movies ? "favorite_movies_none" : "favorite_series_none"),
                _ => Strings.Get("category_empty"),
            };
        }
    }

    /// <summary>Quantas capas cabem por linha e a altura delas, medidas pela vista.</summary>
    public void SetLayout(int columns, double posterHeight)
    {
        columns = Math.Max(1, columns);
        PosterHeight = posterHeight;
        if (columns == _columns) return;
        _columns = columns;
        Raise(nameof(Columns));
        BuildRows();
    }

    public static string KeyOf(VodShelf shelf) => shelf switch
    {
        VodShelf.Search => "search",
        VodShelf.Continue => "continue",
        VodShelf.Favorites => "favorites",
        VodShelf.Category category => "category-" + category.Id,
        _ => "",
    };

    public ShelfEntry? SelectedEntry => Shelves.FirstOrDefault(e => e.IsSelected);
    public ShelfEntry? PickedEntry => _pickedId == null ? null : Shelves.FirstOrDefault(e => e.CategoryId == _pickedId);

    public void Select(ShelfEntry entry)
    {
        if (IsMoving) return;
        if (_shelf != null && KeyOf(_shelf) == entry.Key) return;
        _shelf = entry.Shelf;
        foreach (var shelf in Shelves) shelf.IsSelected = shelf.Key == entry.Key;
        Raise(nameof(Shelf));
        Raise(nameof(IsSearch));
        Raise(nameof(IsContinue));
        LoadItems(clear: true);
    }

    public void Open(VodItem item)
    {
        FocusItemId = item.Id;
        if (item.Kind == VodKind.Movie) _app.OpenMovie(item.Id);
        else _app.OpenSeries(item.Id);
    }

    public void ToggleFavorite(VodItem item) => _session.SetVodFavorite(item, !item.Favorite);

    public void RemoveFromContinue(VodItem item) => _session.RemoveFromContinue(item);

    // ---- Mover categorias ----

    /// <summary>Apanha a categoria. As setas movem-na e Enter, um clique ou Esc fixam-na.</summary>
    public void Pick(ShelfEntry entry)
    {
        if (IsMoving || entry.CategoryId is not { } id) return;
        _order.Clear();
        _order.AddRange(Shelves.Select(e => e.CategoryId).OfType<string>());
        _pickedId = id;
        entry.IsPicked = true;
        Raise(nameof(IsMoving));
    }

    /// <summary>Um passo para cima ou para baixo. Devolve falso se já estava na ponta.</summary>
    public bool MovePicked(bool up)
    {
        if (PickedEntry is not { } entry) return false;
        var from = Shelves.IndexOf(entry);
        var to = up ? from - 1 : from + 1;
        // Pesquisa, continuar e favoritos ficam sempre em cima.
        if (from < 0 || to < 0 || to >= Shelves.Count || Shelves[to].CategoryId == null) return false;
        Shelves.Move(from, to);
        _order.Clear();
        _order.AddRange(Shelves.Select(e => e.CategoryId).OfType<string>());
        return true;
    }

    public void Drop()
    {
        if (_pickedId == null) return;
        if (PickedEntry is { } entry) entry.IsPicked = false;
        _pickedId = null;
        Raise(nameof(IsMoving));
        _session.SetCategoryOrder(Kind, _order.ToList());
    }

    // ---- Teclas ----

    public override bool OnBack()
    {
        if (!IsMoving) return false;
        Drop();
        return true;
    }

    public override void OnClosed()
    {
        _closed = true;
        _searchTimer.Stop();
        _reloadTimer.Stop();
        _session.DataChanged -= OnDataChanged;
    }

    // ---- Dados ----

    private void OnDataChanged(DataChange change)
    {
        if ((change & ItemChanges) == 0) return;
        _pendingChanges |= change;
        if (!_reloadTimer.IsEnabled) _reloadTimer.Start();
    }

    private async Task LoadCategories()
    {
        IReadOnlyList<VodCategorySummary> all;
        try
        {
            all = Kind == VodKind.Movie
                ? await _session.Vod.MovieCategoriesAsync()
                : await _session.Vod.SeriesCategoriesAsync();
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            return;
        }
        if (_closed) return;
        var visible = all.Where(c => !c.Hidden).ToList();
        if (_pickedId == null && _order.Count > 0 && visible.Select(c => c.Id).SequenceEqual(_order)) _order.Clear();
        // Na primeira visita, abre a primeira categoria. Depois, fica a última escolha.
        var first = _shelf == null;
        if (first)
        {
            _shelf = visible.Count > 0 ? new VodShelf.Category(visible[0].Id, visible[0].Name) : VodShelf.Search.Instance;
        }
        BuildShelves(visible);
        if (!first) return;
        Raise(nameof(Shelf));
        Raise(nameof(IsSearch));
        Raise(nameof(IsContinue));
        LoadItems(clear: true);
    }

    private void BuildShelves(List<VodCategorySummary> visible)
    {
        var selected = _shelf == null ? null : KeyOf(_shelf);
        var arranged = Arrange(visible).ToList();
        // Na sincronização as categorias quase nunca mudam: sem nada novo, a lista e o foco ficam.
        var fixedCount = 3;
        if (_shelves.Count == fixedCount + arranged.Count &&
            arranged.Select((c, i) => (c, i)).All(p => _shelves[fixedCount + p.i].CategoryId == p.c.Id && _shelves[fixedCount + p.i].Label == p.c.Name))
        {
            return;
        }
        var list = new ObservableCollection<ShelfEntry>
        {
            new(VodShelf.Search.Instance, Strings.Get("search")),
            new(VodShelf.Continue.Instance, Strings.Get("continue_watching")),
            new(VodShelf.Favorites.Instance, Strings.Get("favorites")),
        };
        foreach (var category in arranged) list.Add(new ShelfEntry(new VodShelf.Category(category.Id, category.Name), category.Name));
        foreach (var entry in list)
        {
            entry.IsSelected = entry.Key == selected;
            entry.IsPicked = entry.CategoryId != null && entry.CategoryId == _pickedId;
            // O nome da categoria escolhida pode ter mudado na sincronização.
            if (entry.IsSelected) _shelf = entry.Shelf;
        }
        Shelves = list;
    }

    /// <summary>As categorias pela ordem local. Uma que entretanto apareça vai para o fim.</summary>
    private IEnumerable<VodCategorySummary> Arrange(List<VodCategorySummary> visible)
    {
        if (_order.Count == 0) return visible;
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < _order.Count; i++) rank.TryAdd(_order[i], i);
        return visible.OrderBy(c => rank.TryGetValue(c.Id, out var r) ? r : int.MaxValue);
    }

    private void ApplyQuery()
    {
        var trimmed = _query.Trim();
        if (trimmed == _searchedQuery) return;
        _searchedQuery = trimmed;
        // O texto só conta para a pesquisa. Noutras prateleiras, mudar o texto não recarrega a grelha.
        if (IsSearch) LoadItems(clear: true);
    }

    /// <summary>Lê a grelha. Ao mudar de prateleira, a grelha fica vazia primeiro, para a anterior não aparecer.</summary>
    private async void LoadItems(bool clear)
    {
        var version = ++_loadVersion;
        if (_shelf is not { } shelf) return;
        var query = shelf is VodShelf.Search ? _searchedQuery : "";
        // Primeiro o estado de carregamento, para a vista não tomar a grelha vazia por uma prateleira vazia.
        Loading = true;
        if (clear) Items = [];
        IReadOnlyList<VodItem> items;
        try
        {
            items = await _session.Vod.ItemsAsync(Kind, shelf, query);
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            if (version == _loadVersion) Loading = false;
            return;
        }
        if (version != _loadVersion || _closed) return;
        Loading = false;
        Items = items;
    }

    private void BuildRows()
    {
        var rows = new List<PosterRow>((_items.Count + _columns - 1) / _columns);
        var index = 0;
        foreach (var chunk in _items.Chunk(_columns)) rows.Add(new PosterRow(index++, chunk));
        Rows = rows;
    }
}

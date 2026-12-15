using System.Windows.Threading;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Library;
using Offside.Core.Text;

namespace Offside.App.Screens.Settings;

public enum CategoryTab { Channels, Movies, Series }

/// <summary>Uma linha da lista, igual para os três tipos. Mostrar ou esconder muda-a no sítio, sem refazer a lista.</summary>
public sealed class CategoryLine(string id, string name, int count, bool hidden, CategoryTab tab) : Observable
{
    private bool _hidden = hidden;

    public string Id { get; } = id;
    public string Name { get; } = name;
    public int Count { get; } = count;

    public string Supporting { get; } = Strings.Plural(
        tab switch
        {
            CategoryTab.Channels => "channels_count",
            CategoryTab.Movies => "movies_count",
            _ => "series_count",
        },
        count);

    public bool Hidden
    {
        get => _hidden;
        set
        {
            if (Set(ref _hidden, value)) Raise(nameof(Trailing));
        }
    }

    public string Trailing => Strings.Get(Hidden ? "hidden" : "visible");
}

/// <summary>
/// Mostrar e esconder categorias de canais, filmes e séries, e a ordem delas. A lista mostra logo a
/// escolha; as escritas juntam-se e gravam pouco depois, porque cada uma volta a contar tudo.
/// </summary>
public sealed class ManageCategoriesScreen : Screen
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(800);

    private readonly AppModel _app;
    private readonly AccountSession _session;
    private readonly DispatcherTimer _saveTimer;
    private readonly Dictionary<CategoryTab, IReadOnlyList<CategoryLine>> _db = new();
    // O que a lista mostra antes de a base de dados o ter.
    private readonly Dictionary<CategoryTab, Dictionary<string, bool>> _shown = new();
    private readonly Dictionary<CategoryTab, Dictionary<string, bool>> _unsaved = new();
    private CategoryTab _tab = CategoryTab.Channels;
    private IReadOnlyList<CategoryLine> _lines = [];
    private IReadOnlyList<CategoryLine> _listed = [];
    private Dictionary<string, string> _searchKeys = new(StringComparer.Ordinal);
    private string _query = "";
    private bool _hideNew;
    private bool _closed;

    public ManageCategoriesScreen(AppModel app)
    {
        _app = app;
        _session = app.Session;
        _hideNew = app.HideNewCategories;
        _saveTimer = new DispatcherTimer { Interval = SaveDelay };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            Save();
        };
        _session.DataChanged += OnDataChanged;
        Reload(CategoryTab.Channels);
    }

    public CategoryTab Tab => _tab;
    public bool IsChannels { get => _tab == CategoryTab.Channels; set { if (value) SelectTab(CategoryTab.Channels); } }
    public bool IsMovies { get => _tab == CategoryTab.Movies; set { if (value) SelectTab(CategoryTab.Movies); } }
    public bool IsSeries { get => _tab == CategoryTab.Series; set { if (value) SelectTab(CategoryTab.Series); } }

    public IReadOnlyList<CategoryLine> Listed
    {
        get => _listed;
        private set => Set(ref _listed, value);
    }

    public bool HasLines => _lines.Count > 0;
    public bool IsEmpty => !HasLines && _db.ContainsKey(_tab);

    public string Query
    {
        get => _query;
        set
        {
            if (!Set(ref _query, value)) return;
            Raise(nameof(IsFiltering));
            Filter();
        }
    }

    /// <summary>Com texto na pesquisa, os botões passam a ser "Esconder estas" e "Mostrar estas".</summary>
    public bool IsFiltering => TextNormalizer.Normalize(_query).Length > 0;

    public string VisibleCountText => Strings.Get("categories_visible_count", _lines.Count(l => !l.Hidden), _lines.Count);

    public string HideNewText => Strings.Get(_hideNew ? "on" : "off");

    /// <summary>A categoria que tinha o foco, para voltar a ela quando a lista é refeita.</summary>
    public string? FocusLineId { get; set; }

    public Command ToggleHideNew => new(() =>
    {
        _hideNew = !_hideNew;
        Raise(nameof(HideNewText));
        _app.SetHideNewCategories(_hideNew);
    });

    public Command HideAll => new(() => SetAll(true));
    public Command ShowAll => new(() => SetAll(false));
    public Command HideMatching => new(() => SetSome(true, Listed));
    public Command ShowMatching => new(() => SetSome(false, Listed));

    public Command SortAlphabetically => new(() =>
        _session.SetCategoryOrder(VodKindOf(_tab), _lines.OrderBy(l => TextNormalizer.Normalize(l.Name), StringComparer.Ordinal).Select(l => l.Id).ToList()));

    public Command ResetOrder => new(() => _session.SetCategoryOrder(VodKindOf(_tab), null));

    public Command Toggle => new(p =>
    {
        if (p is not CategoryLine line) return;
        var hidden = !line.Hidden;
        Local(_tab)[line.Id] = hidden;
        Pending(_tab)[line.Id] = hidden;
        line.Hidden = hidden;
        Raise(nameof(VisibleCountText));
        _saveTimer.Stop();
        _saveTimer.Start();
    });

    public void SelectTab(CategoryTab tab)
    {
        if (tab == _tab) return;
        _tab = tab;
        Raise(nameof(Tab));
        Raise(nameof(IsChannels));
        Raise(nameof(IsMovies));
        Raise(nameof(IsSeries));
        UpdateLines(rebuild: true);
        Reload(tab);
    }

    // Ao sair do ecrã grava o que faltar. As escritas correm na sessão, por isso não se perdem.
    public override void OnClosed()
    {
        _closed = true;
        _saveTimer.Stop();
        Save();
        _session.DataChanged -= OnDataChanged;
    }

    private static VodKind? VodKindOf(CategoryTab tab) => tab switch
    {
        CategoryTab.Movies => VodKind.Movie,
        CategoryTab.Series => VodKind.Series,
        _ => null,
    };

    private Dictionary<string, bool> Local(CategoryTab tab) => GetOrAdd(_shown, tab);
    private Dictionary<string, bool> Pending(CategoryTab tab) => GetOrAdd(_unsaved, tab);

    private static Dictionary<string, bool> GetOrAdd(Dictionary<CategoryTab, Dictionary<string, bool>> map, CategoryTab tab)
    {
        if (!map.TryGetValue(tab, out var value))
        {
            value = new Dictionary<string, bool>(StringComparer.Ordinal);
            map[tab] = value;
        }
        return value;
    }

    private void Save()
    {
        foreach (var (tab, changes) in _unsaved)
        {
            if (changes.Count == 0) continue;
            var batch = new Dictionary<string, bool>(changes, StringComparer.Ordinal);
            if (VodKindOf(tab) is { } kind) _session.SetVodCategoriesHidden(kind, batch);
            else _session.SetCategoriesHidden(batch);
            changes.Clear();
        }
    }

    /// <summary>Esconde ou mostra várias de uma vez, por exemplo as que a pesquisa encontrou. Grava logo.</summary>
    private void SetSome(bool hidden, IReadOnlyList<CategoryLine> targets)
    {
        var local = Local(_tab);
        var pending = Pending(_tab);
        foreach (var line in targets)
        {
            local[line.Id] = hidden;
            pending[line.Id] = hidden;
            line.Hidden = hidden;
        }
        Raise(nameof(VisibleCountText));
        _saveTimer.Stop();
        Save();
    }

    private void SetAll(bool hidden)
    {
        Pending(_tab).Clear();
        var local = Local(_tab);
        local.Clear();
        foreach (var line in _lines)
        {
            local[line.Id] = hidden;
            line.Hidden = hidden;
        }
        Raise(nameof(VisibleCountText));
        if (VodKindOf(_tab) is { } kind) _session.SetAllVodCategoriesHidden(kind, hidden);
        else _session.SetAllCategoriesHidden(hidden);
    }

    private void OnDataChanged(DataChange change)
    {
        if ((change & (DataChange.Categories | DataChange.Channels)) != 0) Reload(CategoryTab.Channels);
        if ((change & (DataChange.VodCategories | DataChange.Movies)) != 0) Reload(CategoryTab.Movies);
        if ((change & (DataChange.VodCategories | DataChange.Series)) != 0) Reload(CategoryTab.Series);
    }

    private async void Reload(CategoryTab tab)
    {
        // Só a aba aberta se lê. As outras leem-se ao abri-las.
        if (tab != _tab) return;
        IReadOnlyList<CategoryLine> lines;
        try
        {
            lines = tab switch
            {
                CategoryTab.Channels => (await _session.Library.CategoriesAsync())
                    .Select(c => new CategoryLine(c.Id, c.Name, c.ChannelCount, c.Hidden, tab)).ToList(),
                CategoryTab.Movies => (await _session.Vod.MovieCategoriesAsync())
                    .Select(c => new CategoryLine(c.Id, c.Name, c.ItemCount, c.Hidden, tab)).ToList(),
                _ => (await _session.Vod.SeriesCategoriesAsync())
                    .Select(c => new CategoryLine(c.Id, c.Name, c.ItemCount, c.Hidden, tab)).ToList(),
            };
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            return;
        }
        if (_closed) return;
        _db[tab] = lines;
        // Quando a base de dados já tem o valor mostrado, a cópia local deixa de ser precisa.
        if (_shown.TryGetValue(tab, out var local))
        {
            var pending = Pending(tab);
            foreach (var line in lines)
            {
                if (local.TryGetValue(line.Id, out var shown) && shown == line.Hidden && !pending.ContainsKey(line.Id)) local.Remove(line.Id);
            }
        }
        if (tab == _tab) UpdateLines(rebuild: false);
    }

    /// <summary>
    /// As linhas da aba aberta, com a escolha local por cima da base de dados. Se só mudou o estado
    /// escondido, as linhas mudam no sítio e o foco não salta.
    /// </summary>
    private void UpdateLines(bool rebuild)
    {
        var db = _db.TryGetValue(_tab, out var stored) ? stored : Array.Empty<CategoryLine>();
        var local = _shown.TryGetValue(_tab, out var overrides) ? overrides : null;
        bool Effective(CategoryLine line) => local != null && local.TryGetValue(line.Id, out var hidden) ? hidden : line.Hidden;
        var same = !rebuild && db.Count == _lines.Count &&
            db.Select((line, i) => (line, i)).All(p => _lines[p.i].Id == p.line.Id && _lines[p.i].Name == p.line.Name && _lines[p.i].Count == p.line.Count);
        if (same)
        {
            for (var i = 0; i < db.Count; i++) _lines[i].Hidden = Effective(db[i]);
        }
        else
        {
            _lines = db.Select(line => new CategoryLine(line.Id, line.Name, line.Count, Effective(line), _tab)).ToList();
            _searchKeys = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in _lines) _searchKeys.TryAdd(line.Id, TextNormalizer.Normalize(line.Name));
            Filter();
        }
        Raise(nameof(HasLines));
        Raise(nameof(IsEmpty));
        Raise(nameof(VisibleCountText));
    }

    private void Filter()
    {
        var needle = TextNormalizer.Normalize(_query);
        Listed = needle.Length == 0
            ? _lines
            : _lines.Where(l => _searchKeys.TryGetValue(l.Id, out var key) && key.Contains(needle, StringComparison.Ordinal)).ToList();
    }
}

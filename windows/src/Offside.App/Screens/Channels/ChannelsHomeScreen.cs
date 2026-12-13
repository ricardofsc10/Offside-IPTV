using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using Offside.App.Screens.Live;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Epg;
using Offside.Core.Library;
using Offside.Core.Text;

namespace Offside.App.Screens.Channels;

/// <summary>
/// A secção Canais (o HomeScreen da TV): os jogos a dar agora, os favoritos e as categorias
/// visíveis, com a pesquisa no cabeçalho. Uma categoria muda de lugar com o botão direito → Mover:
/// ↑ e ↓ (ou a roda) movem-na, Enter ou um clique fixa-a e Esc desiste. A ordem nova só se grava
/// ao fixar, numa escrita.
/// </summary>
public sealed class ChannelsHomeScreen : Screen, IChannelFocus
{
    public const string SearchKey = "search";
    private const string FavoritePrefix = "favorite-";
    private const string SportPrefix = "sport-";
    private const int SportLimit = 6;
    private const DataChange ListChanges = DataChange.Channels | DataChange.Categories | DataChange.Favorites;

    private readonly AppModel _app;
    private readonly NowTicker _ticker;
    private readonly DispatcherTimer _reload;
    private readonly OpenGuard _guard = new();
    // A ordem mostrada enquanto a base de dados ainda não tem a nova (o CategoryMover da TV).
    private readonly List<string> _order = [];
    private List<string> _orderBeforePick = [];
    private AccountSession? _session;
    private IReadOnlyList<CategorySummary>? _visible;
    private IReadOnlyList<ChannelRow>? _favorites;
    private IReadOnlyList<(ChannelRow Channel, EpgProgram Program)> _sport = [];
    private IReadOnlyList<object> _rows = [];
    private ChannelRow? _focusChannel;
    private string? _picked;
    private string? _status;
    private long _minute;
    private int _listVersion;
    private int _sportVersion;

    public ChannelsHomeScreen(AppModel app)
    {
        _app = app;
        _ticker = new NowTicker(OnTick);
        // Uma sincronização escreve os canais aos bocados: lê-se uma vez no fim de cada rajada.
        _reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _reload.Tick += (_, _) =>
        {
            _reload.Stop();
            Load(lists: true);
        };
    }

    /// <summary>Os títulos das secções, os jogos aos pares, os favoritos e as categorias, por esta ordem.</summary>
    public IReadOnlyList<object> Rows
    {
        get => _rows;
        private set => Set(ref _rows, value);
    }

    /// <summary>A lista só aparece com os dados carregados, para não voltar ao topo ao regressar.</summary>
    public bool IsReady => _visible != null && _favorites != null;

    public bool IsMoving => _picked != null;

    public string? PickedKey => _picked == null ? null : CategoryItem.KeyPrefix + _picked;

    /// <summary>O item que abriu o ecrã seguinte, para o foco voltar a ele.</summary>
    public string? FocusKey { get; private set; }

    /// <summary>Onde a lista estava, para a vista nova começar no mesmo sítio.</summary>
    public double ScrollOffset { get; set; }

    /// <summary>O estado da sincronização dos canais, por baixo do cabeçalho.</summary>
    public string? Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    /// <summary>
    /// O canal que o player estava a ver ao sair. Depois do zapping nos favoritos, o foco vai para o
    /// canal onde ficou. Aberto de "A dar agora", fica no jogo que o abriu.
    /// </summary>
    public ChannelRow? FocusChannel
    {
        get => _focusChannel;
        set
        {
            _focusChannel = value;
            if (value != null && FocusKey?.StartsWith(FavoritePrefix, StringComparison.Ordinal) == true)
            {
                FocusKey = FavoritePrefix + value.StreamId.ToString(CultureInfo.InvariantCulture);
            }
            Raise();
        }
    }

    public void Activate()
    {
        if (_session != null || !_app.HasSession) return;
        _session = _app.Session;
        _session.DataChanged += OnDataChanged;
        _session.PropertyChanged += OnSessionChanged;
        _minute = EpgTime.NowMs / 60_000;
        _ticker.Start();
        UpdateStatus();
        Load(lists: true);
    }

    public void Deactivate()
    {
        // Sair a meio de uma mudança de lugar não grava nada, como na TV.
        if (IsMoving) CancelMove();
        _ticker.Stop();
        _reload.Stop();
        if (_session == null) return;
        _session.DataChanged -= OnDataChanged;
        _session.PropertyChanged -= OnSessionChanged;
        _session = null;
    }

    public override void OnClosed() => Deactivate();

    /// <summary>O item onde pôr o foco: o que abriu o ecrã seguinte, ou o primeiro da lista.</summary>
    public string FocusTarget()
    {
        if (FocusKey == SearchKey) return SearchKey;
        if (FocusKey != null && IndexOfKey(FocusKey) >= 0) return FocusKey;
        foreach (var row in _rows)
        {
            switch (row)
            {
                case LivePair pair:
                    return pair.First.Key;
                case IKeyed keyed:
                    return keyed.Key;
            }
        }
        return SearchKey;
    }

    /// <summary>A linha da lista com o item desta chave, ou -1.</summary>
    public int IndexOfKey(string key)
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (row is LivePair pair && pair.Items.Any(m => m.Key == key)) return i;
            if (row is IKeyed keyed && keyed.Key == key) return i;
        }
        return -1;
    }

    // ---- Abrir ----

    /// <summary>O zapping a partir de "A dar agora" percorre a categoria do canal.</summary>
    public void OpenSport(LiveMatch match)
    {
        if (DropIfMoving() || !_guard.TryOpen()) return;
        FocusKey = match.Key;
        _app.OpenPlayerInCategory(match.Channel);
    }

    public void OpenFavorite(ChannelItem item)
    {
        if (DropIfMoving() || !_guard.TryOpen()) return;
        FocusKey = item.Key;
        _app.OpenPlayer(item.Channel, ZapContext.Favorites.Instance);
    }

    public void OpenCategory(CategoryItem item)
    {
        if (DropIfMoving() || !_guard.TryOpen()) return;
        FocusKey = item.Key;
        _app.Navigator.Push(new CategoryScreen(_app, item.Id, item.Name));
    }

    public void OpenSearch()
    {
        if (DropIfMoving() || !_guard.TryOpen()) return;
        FocusKey = SearchKey;
        _app.Navigator.Push(new SearchScreen(_app));
    }

    public void ToggleFavorite(ChannelRow channel) => _session?.SetFavorite(channel.StreamId, !channel.Favorite);

    // ---- Mudar uma categoria de lugar ----

    public void Pick(CategoryItem item)
    {
        if (IsMoving) return;
        FocusKey = item.Key;
        _orderBeforePick = [.. _order];
        var ids = Arranged().Select(c => c.Id).ToList();
        _order.Clear();
        _order.AddRange(ids);
        _picked = item.Id;
        Raise(nameof(IsMoving));
        BuildRows();
    }

    public void Move(bool up)
    {
        if (_picked is not { } id) return;
        var from = _order.IndexOf(id);
        var to = up ? from - 1 : from + 1;
        if (from < 0 || to < 0 || to >= _order.Count) return;
        _order.RemoveAt(from);
        _order.Insert(to, id);
        BuildRows();
    }

    /// <summary>Fixa a categoria e grava a ordem das categorias visíveis, numa escrita.</summary>
    public void Drop()
    {
        if (_picked == null) return;
        _picked = null;
        Raise(nameof(IsMoving));
        _session?.SetCategoryOrder(null, _order.ToList());
        BuildRows();
    }

    /// <summary>Esc: a categoria volta para onde estava.</summary>
    public void CancelMove()
    {
        if (_picked == null) return;
        _picked = null;
        _order.Clear();
        _order.AddRange(_orderBeforePick);
        Raise(nameof(IsMoving));
        BuildRows();
    }

    private bool DropIfMoving()
    {
        if (!IsMoving) return false;
        Drop();
        return true;
    }

    public override bool OnKey(KeyEventArgs e)
    {
        if (!IsMoving) return false;
        switch (e.Key)
        {
            case Key.Up:
                Move(up: true);
                return true;
            case Key.Down:
                Move(up: false);
                return true;
            case Key.Enter:
            case Key.Space:
                Drop();
                return true;
            // O foco não sai da categoria apanhada.
            case Key.Left:
            case Key.Right:
            case Key.Tab:
            case Key.PageUp:
            case Key.PageDown:
            case Key.Home:
            case Key.End:
                return true;
            default:
                return false;
        }
    }

    public override bool OnBack()
    {
        if (!IsMoving) return false;
        CancelMove();
        return true;
    }

    public override bool OnWheel(int delta)
    {
        if (!IsMoving || delta == 0) return false;
        Move(up: delta > 0);
        return true;
    }

    // ---- Leituras ----

    private void Load(bool lists) => SafeLoad.Run(async () =>
    {
        var session = _session;
        if (session == null) return;
        var listVersion = lists ? ++_listVersion : _listVersion;
        var sportVersion = ++_sportVersion;
        IReadOnlyList<CategorySummary>? categories = null;
        IReadOnlyList<ChannelRow>? favorites = null;
        if (lists)
        {
            categories = await session.Library.CategoriesAsync();
            favorites = await session.Library.FavoriteChannelsAsync();
        }
        var sport = await session.Epg.SportNowAsync(session.Guide, EpgTime.NowMs, SportLimit);
        if (session != _session) return;
        var changed = false;
        if (categories != null && favorites != null && listVersion == _listVersion)
        {
            _visible = categories.Where(c => !c.Hidden).ToList();
            _favorites = favorites;
            Settle();
            changed = true;
        }
        if (sportVersion == _sportVersion && !sport.SequenceEqual(_sport))
        {
            _sport = sport;
            changed = true;
        }
        if (changed) BuildRows();
    });

    /// <summary>Quando a base de dados já tem a ordem nova, a cópia local deixa de ser precisa.</summary>
    private void Settle()
    {
        if (_picked == null && _order.Count > 0 && _visible != null && _visible.Select(c => c.Id).SequenceEqual(_order)) _order.Clear();
    }

    /// <summary>As categorias visíveis pela ordem local. Uma categoria que entretanto apareça vai para o fim.</summary>
    private IReadOnlyList<CategorySummary> Arranged()
    {
        var visible = _visible ?? [];
        if (_order.Count == 0) return visible;
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < _order.Count; i++) rank.TryAdd(_order[i], i);
        return visible.OrderBy(c => rank.TryGetValue(c.Id, out var r) ? r : int.MaxValue).ToList();
    }

    private void BuildRows()
    {
        if (_visible == null || _favorites == null) return;
        var wasReady = _rows.Count > 0;
        var now = EpgTime.NowMs;
        var guide = _session?.Guide ?? EpgGuide.Empty;
        var rows = new List<object>();
        if (_sport.Count > 0)
        {
            rows.Add(SectionRow.Of("live_now"));
            rows.AddRange(LivePair.Of(_sport.Select(s => new LiveMatch(s.Channel, s.Program, SportPrefix, now)).ToList()));
        }
        if (_favorites.Count > 0)
        {
            rows.Add(SectionRow.Of("favorites"));
            rows.AddRange(_favorites.Select(f => ChannelItem.Create(f, FavoritePrefix, guide, now, showFavoriteTag: false)));
        }
        var categories = Arranged();
        if (categories.Count > 0)
        {
            rows.Add(SectionRow.Of("categories", IsMoving ? Strings.Get("categories_move_active") : null));
            rows.AddRange(categories.Select(c => new CategoryItem(c, c.Id == _picked)));
        }
        else
        {
            rows.Add(new TextRow(Strings.Get("no_visible_categories")));
        }
        Rows = rows;
        if (!wasReady) Raise(nameof(IsReady));
    }

    private void OnDataChanged(DataChange change)
    {
        if ((change & ListChanges) == 0) return;
        if (!_reload.IsEnabled) _reload.Start();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AccountSession.Guide):
                OnTick(EpgTime.NowMs);
                Load(lists: false);
                break;
            case nameof(AccountSession.SyncState):
                UpdateStatus();
                break;
        }
    }

    private void OnTick(long now)
    {
        var guide = _session?.Guide ?? EpgGuide.Empty;
        foreach (var row in _rows)
        {
            switch (row)
            {
                case ChannelItem item:
                    item.Update(guide, now);
                    break;
                case LivePair pair:
                    foreach (var match in pair.Items) match.Update(now);
                    break;
            }
        }
        // Os jogos a dar agora mudam de minuto a minuto.
        var minute = now / 60_000;
        if (minute == _minute) return;
        _minute = minute;
        Load(lists: false);
    }

    private void UpdateStatus()
    {
        var state = _session?.SyncState ?? SyncState.Idle;
        Status = state.Running ? Strings.Get("list_updating", state.Count)
            : state.Error is { } error ? Strings.Get("update_failed", error)
            : null;
    }
}

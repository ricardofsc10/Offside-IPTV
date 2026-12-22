using System.ComponentModel;
using System.Globalization;
using System.Windows.Threading;
using Offside.App.Screens.Channels;
using Offside.App.Screens.Live;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Epg;
using Offside.Core.Library;
using Offside.Core.Text;

namespace Offside.App.Screens.Start;

/// <summary>Um filme ou série a meio, na fila "Continuar a ver".</summary>
public sealed class ContinueCard(VodItem item) : IKeyed
{
    public VodItem Item { get; } = item;
    public string Key { get; } = $"continue-{item.Kind}-{item.Id.ToString(CultureInfo.InvariantCulture)}";
    public string Title => Item.Title;
    public string? ArtworkUrl => Item.ArtworkUrl;
    public bool Favorite => Item.Favorite;
    public double Progress => Item.Progress ?? 0;
    public bool HasProgress => Item.Progress != null;
}

/// <summary>Um quadrado do início vazio, para escolher a secção.</summary>
public sealed class StartTile(Section section, string label, string description) : IKeyed
{
    public Section Section { get; } = section;
    public string Key { get; } = StartScreen.TilePrefix + section;
    public string Title { get; } = Strings.Get(label).ToUpper(Strings.Culture);
    public string Description { get; } = Strings.Get(description);
}

/// <summary>
/// O ecrã de arranque. Nada começa a tocar sozinho, mas o jogo que está a dar fica a um clique.
/// Por ordem: os jogos em direto, os canais favoritos e os filmes e séries a meio. As secções
/// estão no cabeçalho. Esc duas vezes seguidas fecha a app (<see cref="AppModel.Back"/>).
/// </summary>
public sealed class StartScreen : Screen, IChannelFocus
{
    public const string SectionKey = "section";
    public const string TilePrefix = "tile-";
    private const string LivePrefix = "live-";
    private const string FavoritePrefix = "favorite-";
    private const string ContinuePrefix = "continue-";
    private const int LiveLimit = 6;
    private const int FavoritesOnStart = 5;
    private const DataChange ChannelChanges = DataChange.Channels | DataChange.Categories | DataChange.Favorites;
    private const DataChange VodChanges = DataChange.Progress | DataChange.ContinueDismissed | DataChange.VodFavorites
        | DataChange.Movies | DataChange.Series | DataChange.Episodes;

    private readonly AppModel _app;
    private readonly NowTicker _ticker;
    private readonly DispatcherTimer _reload;
    private readonly OpenGuard _guard = new();
    private AccountSession? _session;
    private DataChange _pending;
    private IReadOnlyList<(ChannelRow Channel, EpgProgram Program)>? _liveRows;
    private IReadOnlyList<LivePair>? _live;
    private IReadOnlyList<ChannelRow>? _favoriteRows;
    private IReadOnlyList<VodItem>? _continueRows;
    private IReadOnlyList<ChannelItem>? _favorites;
    private IReadOnlyList<ContinueCard>? _continue;
    private bool _guideMissing;
    private string? _status;
    private Section? _focusedSection;
    private ChannelRow? _focusChannel;
    private long _minute;
    private int _liveVersion;
    private int _favoritesVersion;
    private int _continueVersion;

    public StartScreen(AppModel app)
    {
        _app = app;
        _ticker = new NowTicker(OnTick);
        _reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _reload.Tick += (_, _) =>
        {
            _reload.Stop();
            var change = _pending;
            _pending = DataChange.None;
            if ((change & ChannelChanges) != 0)
            {
                LoadFavorites();
                LoadLive();
            }
            if ((change & VodChanges) != 0) LoadContinue();
        };
    }

    /// <summary>A secção do cabeçalho com o foco, normalmente a última aberta. Escrita por <see cref="AppModel.OpenSection"/>.</summary>
    public Section? FocusedSection
    {
        get => _focusedSection;
        set
        {
            _focusedSection = value;
            FocusKey = SectionKey;
            Raise();
        }
    }

    /// <summary>O item que abriu o ecrã seguinte. Nulo ao abrir a app: o foco começa no primeiro jogo em direto.</summary>
    public string? FocusKey { get; private set; }

    /// <summary>Os jogos a dar agora, aos pares, ou nulo enquanto carregam.</summary>
    public IReadOnlyList<LivePair>? Live
    {
        get => _live;
        private set
        {
            if (!Set(ref _live, value)) return;
            Raise(nameof(HasLive));
            Raise(nameof(ShowGuideHint));
            Raise(nameof(IsReady));
            Raise(nameof(IsEmpty));
        }
    }

    public bool HasLive => _live is { Count: > 0 };

    /// <summary>Sem guia, explica onde se liga em vez dos marcadores.</summary>
    public bool ShowGuideHint => _live is { Count: 0 } && _guideMissing;

    public IReadOnlyList<ChannelItem>? Favorites
    {
        get => _favorites;
        private set
        {
            if (!Set(ref _favorites, value)) return;
            Raise(nameof(IsReady));
            Raise(nameof(IsEmpty));
        }
    }

    public IReadOnlyList<ContinueCard>? Continue
    {
        get => _continue;
        private set
        {
            if (!Set(ref _continue, value)) return;
            Raise(nameof(IsReady));
            Raise(nameof(IsEmpty));
        }
    }

    /// <summary>O estado das sincronizações, na linha de baixo.</summary>
    public string? Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    /// <summary>O foco só se põe com as três listas carregadas, para não ir para um sítio e saltar logo a seguir.</summary>
    public bool IsReady => _live != null && _favorites != null && _continue != null;

    /// <summary>Sem jogos, favoritos nem nada a meio: em vez de uma página em branco, os quadrados das secções.</summary>
    public bool IsEmpty => IsReady && _live!.Count == 0 && _favorites!.Count == 0 && _continue!.Count == 0;

    public IReadOnlyList<StartTile> Tiles { get; } =
    [
        new(Section.Channels, "tab_channels", "start_channels_desc"),
        new(Section.Movies, "tab_movies", "start_movies_desc"),
        new(Section.Series, "tab_series", "start_series_desc"),
        new(Section.Settings, "tab_settings", "start_settings_desc"),
    ];

    /// <summary>O canal que o player estava a ver ao sair. Depois do zapping nos favoritos, o foco vai para ele.</summary>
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
        UpdateGuideMissing();
        Status = _app.StartStatus();
        LoadLive();
        LoadFavorites();
        LoadContinue();
    }

    public void Deactivate()
    {
        _ticker.Stop();
        _reload.Stop();
        _pending = DataChange.None;
        if (_session == null) return;
        _session.DataChanged -= OnDataChanged;
        _session.PropertyChanged -= OnSessionChanged;
        _session = null;
    }

    public override void OnClosed() => Deactivate();

    /// <summary>
    /// Onde pôr o foco: o item pedido se ainda existir, senão o primeiro da mesma fila (como na TV,
    /// o jogo em direto ao abrir e "Continuar a ver" ao voltar de um filme), senão a secção.
    /// </summary>
    public string FocusTarget(string? preferred = null)
    {
        var key = preferred ?? FocusKey;
        if (key == SectionKey) return SectionKey;
        if (key != null && AllKeys().Contains(key)) return key;
        if (key?.StartsWith(TilePrefix, StringComparison.Ordinal) == true)
        {
            // Os quadrados saíram porque chegou um jogo, um favorito ou algo a meio: o foco vai para o primeiro.
            return AllKeys().FirstOrDefault() ?? SectionKey;
        }
        if (key == null || key.StartsWith(LivePrefix, StringComparison.Ordinal))
        {
            if (_live is { Count: > 0 } live) return live[0].First.Key;
        }
        else if (key.StartsWith(ContinuePrefix, StringComparison.Ordinal))
        {
            if (_continue is { Count: > 0 } items) return items[0].Key;
        }
        else if (key.StartsWith(FavoritePrefix, StringComparison.Ordinal))
        {
            if (_favorites is { Count: > 0 } favorites) return favorites[0].Key;
        }
        return IsEmpty ? Tiles[0].Key : SectionKey;
    }

    private IEnumerable<string> AllKeys()
    {
        foreach (var pair in _live ?? [])
        {
            foreach (var match in pair.Items) yield return match.Key;
        }
        foreach (var item in _favorites ?? []) yield return item.Key;
        foreach (var card in _continue ?? []) yield return card.Key;
        if (IsEmpty)
        {
            foreach (var tile in Tiles) yield return tile.Key;
        }
    }

    // ---- Abrir ----

    /// <summary>O zapping a partir de um jogo percorre a categoria do canal.</summary>
    public void WatchLive(LiveMatch match)
    {
        if (!_guard.TryOpen()) return;
        FocusKey = match.Key;
        _app.OpenPlayerInCategory(match.Channel);
    }

    public void WatchFavorite(ChannelItem item)
    {
        if (!_guard.TryOpen()) return;
        FocusKey = item.Key;
        _app.OpenPlayer(item.Channel, ZapContext.Favorites.Instance);
    }

    /// <summary>Retoma logo no player, sem passar pelo detalhe.</summary>
    public void Resume(ContinueCard card)
    {
        if (!_guard.TryOpen()) return;
        FocusKey = card.Key;
        _app.Resume(card.Item);
    }

    /// <summary>Ao voltar, o foco fica no quadrado que abriu a secção.</summary>
    public void OpenTile(StartTile tile)
    {
        if (!_guard.TryOpen()) return;
        _app.OpenSection(tile.Section);
        FocusKey = tile.Key;
    }

    public void ToggleFavorite(ContinueCard card) => _session?.SetVodFavorite(card.Item, !card.Item.Favorite);

    public void RemoveFromContinue(ContinueCard card) => _session?.RemoveFromContinue(card.Item);

    // ---- Leituras ----

    private void LoadLive() => SafeLoad.Run(async () =>
    {
        var session = _session;
        if (session == null) return;
        var version = ++_liveVersion;
        var now = EpgTime.NowMs;
        var rows = await session.Epg.SportNowAsync(session.Guide, now, LiveLimit);
        if (session != _session || version != _liveVersion) return;
        if (_live != null && _liveRows != null && rows.SequenceEqual(_liveRows)) return;
        _liveRows = rows;
        Live = LivePair.Of(rows.Select(r => new LiveMatch(r.Channel, r.Program, LivePrefix, now)).ToList());
    });

    private void LoadFavorites() => SafeLoad.Run(async () =>
    {
        var session = _session;
        if (session == null) return;
        var version = ++_favoritesVersion;
        var all = await session.Library.FavoriteChannelsAsync();
        if (session != _session || version != _favoritesVersion) return;
        var rows = all.Take(FavoritesOnStart).ToList();
        // Sem mudanças, as barras ficam: o foco e o rato não saltam.
        if (_favorites != null && _favoriteRows != null && rows.SequenceEqual(_favoriteRows)) return;
        _favoriteRows = rows;
        var now = EpgTime.NowMs;
        var guide = session.Guide;
        Favorites = rows.Select(row => ChannelItem.Create(row, FavoritePrefix, guide, now, showFavoriteTag: false)).ToList();
    });

    private void LoadContinue() => SafeLoad.Run(async () =>
    {
        var session = _session;
        if (session == null) return;
        var version = ++_continueVersion;
        var items = await session.Vod.ContinueWatchingAsync();
        if (session != _session || version != _continueVersion) return;
        if (_continue != null && _continueRows != null && items.SequenceEqual(_continueRows)) return;
        _continueRows = items;
        Continue = items.Select(item => new ContinueCard(item)).ToList();
    });

    private void OnDataChanged(DataChange change)
    {
        if ((change & (ChannelChanges | VodChanges)) == 0) return;
        _pending |= change;
        if (!_reload.IsEnabled) _reload.Start();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AccountSession.Guide):
                UpdateGuideMissing();
                OnTick(EpgTime.NowMs);
                LoadLive();
                break;
            case nameof(AccountSession.SyncState):
            case nameof(AccountSession.VodSyncState):
                Status = _app.StartStatus();
                break;
        }
    }

    private void UpdateGuideMissing()
    {
        var missing = _session?.Guide.IsEmpty ?? true;
        if (missing == _guideMissing) return;
        _guideMissing = missing;
        Raise(nameof(ShowGuideHint));
    }

    private void OnTick(long now)
    {
        var guide = _session?.Guide ?? EpgGuide.Empty;
        foreach (var item in _favorites ?? []) item.Update(guide, now);
        foreach (var pair in _live ?? [])
        {
            foreach (var match in pair.Items) match.Update(now);
        }
        // Os jogos a dar agora mudam de minuto a minuto.
        var minute = now / 60_000;
        if (minute == _minute) return;
        _minute = minute;
        LoadLive();
    }
}

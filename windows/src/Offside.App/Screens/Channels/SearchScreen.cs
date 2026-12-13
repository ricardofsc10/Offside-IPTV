using System.ComponentModel;
using System.Windows.Threading;
using Offside.App.Screens.Live;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Epg;
using Offside.Core.Library;
using Offside.Core.Text;

namespace Offside.App.Screens.Channels;

/// <summary>
/// A pesquisa de canais: um campo de texto e os resultados, que se atualizam enquanto se escreve.
/// O zapping a partir daqui percorre os resultados da pesquisa.
/// </summary>
public sealed class SearchScreen : Screen, IChannelFocus
{
    private const DataChange RelevantChanges = DataChange.Channels | DataChange.Favorites | DataChange.Categories;

    private readonly AppModel _app;
    private readonly NowTicker _ticker;
    private readonly OpenGuard _guard = new();
    private readonly DispatcherTimer _debounce;
    private AccountSession? _session;
    private string _query = "";
    private string _searched = "";
    private IReadOnlyList<ChannelItem>? _results;
    private ChannelRow? _focusChannel;
    private int _version;

    public SearchScreen(AppModel app)
    {
        _app = app;
        _ticker = new NowTicker(OnTick);
        // A mesma espera da TV: só pesquisa quando se para de escrever.
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Search();
        };
    }

    public string Query
    {
        get => _query;
        set
        {
            if (!Set(ref _query, value ?? "")) return;
            Raise(nameof(Hint));
            _debounce.Stop();
            _debounce.Start();
        }
    }

    public IReadOnlyList<ChannelItem>? Results
    {
        get => _results;
        private set
        {
            if (!Set(ref _results, value)) return;
            Raise(nameof(Hint));
        }
    }

    /// <summary>"Escreve o nome do canal" com o campo vazio, ou "Sem resultados".</summary>
    public string? Hint =>
        string.IsNullOrWhiteSpace(_query) ? Strings.Get("search_channel_hint")
        : _results is { Count: 0 } && _searched == _query ? Strings.Get("no_results")
        : null;

    public long? LastFocusedId { get; private set; }

    /// <summary>O canal que o player estava a ver ao sair. A vista dá-lhe foco e limpa-o.</summary>
    public ChannelRow? FocusChannel
    {
        get => _focusChannel;
        set
        {
            _focusChannel = value;
            if (value != null) LastFocusedId = value.StreamId;
            Raise();
        }
    }

    /// <summary>O canal onde pôr o foco ao voltar, ou nulo para começar no campo de texto.</summary>
    public long? TakeFocusTarget()
    {
        var target = _focusChannel?.StreamId ?? LastFocusedId;
        _focusChannel = null;
        return target;
    }

    public void Activate()
    {
        if (_session != null || !_app.HasSession) return;
        _session = _app.Session;
        _session.DataChanged += OnDataChanged;
        _session.PropertyChanged += OnSessionChanged;
        _ticker.Start();
        Search();
    }

    public void Deactivate()
    {
        _ticker.Stop();
        _debounce.Stop();
        if (_session == null) return;
        _session.DataChanged -= OnDataChanged;
        _session.PropertyChanged -= OnSessionChanged;
        _session = null;
    }

    public override void OnClosed() => Deactivate();

    public void Focused(ChannelItem item) => LastFocusedId = item.Channel.StreamId;

    public void Open(ChannelItem item)
    {
        if (!_guard.TryOpen()) return;
        LastFocusedId = item.Channel.StreamId;
        _app.OpenPlayer(item.Channel, new ZapContext.Search(_searched));
    }

    public void ToggleFavorite(ChannelItem item) => _session?.SetFavorite(item.Channel.StreamId, !item.Channel.Favorite);

    private void Search()
    {
        var session = _session;
        if (session == null) return;
        var query = _query;
        var version = ++_version;
        if (string.IsNullOrWhiteSpace(query))
        {
            _searched = query;
            Results = [];
            return;
        }
        SafeLoad.Run(async () =>
        {
            var rows = await session.Library.SearchChannelsAsync(query);
            if (session != _session || version != _version) return;
            var now = EpgTime.NowMs;
            var guide = session.Guide;
            _searched = query;
            Results = rows.Select(row => ChannelItem.Create(row, "channel-", guide, now)).ToList();
            Raise(nameof(Hint));
        });
    }

    private void OnDataChanged(DataChange change)
    {
        if ((change & RelevantChanges) == 0) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AccountSession.Guide)) OnTick(EpgTime.NowMs);
    }

    private void OnTick(long now)
    {
        var guide = _session?.Guide ?? EpgGuide.Empty;
        foreach (var item in _results ?? []) item.Update(guide, now);
    }
}

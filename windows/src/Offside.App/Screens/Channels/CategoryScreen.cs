using System.ComponentModel;
using System.Windows.Threading;
using Offside.App.Screens.Live;
using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Epg;
using Offside.Core.Library;

namespace Offside.App.Screens.Channels;

/// <summary>
/// Os canais de uma categoria (o ChannelsScreen da TV), com o painel do guia do canal com foco.
/// Ao voltar do player, o foco vai para o canal que estava a ver (<see cref="FocusChannel"/>).
/// </summary>
public sealed class CategoryScreen : Screen, IChannelFocus
{
    private const DataChange RelevantChanges = DataChange.Channels | DataChange.Favorites;

    private readonly AppModel _app;
    private readonly NowTicker _ticker;
    private readonly OpenGuard _guard = new();
    private readonly DispatcherTimer _reload;
    private AccountSession? _session;
    private IReadOnlyList<ChannelItem>? _channels;
    private ChannelRow? _focusChannel;
    private ChannelRow? _shown;
    private bool _hasGuide;
    private int _version;

    public CategoryScreen(AppModel app, string id, string name)
    {
        _app = app;
        Id = id;
        Title = name;
        Guide = new ChannelGuide(LoadDescription);
        _ticker = new NowTicker(OnTick);
        // Uma sincronização escreve os canais aos bocados: lê-se uma vez no fim de cada rajada.
        _reload = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _reload.Tick += (_, _) =>
        {
            _reload.Stop();
            Load();
        };
    }

    public string Id { get; }
    public string Title { get; }
    public ChannelGuide Guide { get; }

    public IReadOnlyList<ChannelItem>? Channels
    {
        get => _channels;
        private set
        {
            if (!Set(ref _channels, value)) return;
            Raise(nameof(IsEmpty));
        }
    }

    public bool IsEmpty => _channels is { Count: 0 };

    /// <summary>Sem guia, a lista fica com o ecrã todo.</summary>
    public bool HasGuide
    {
        get => _hasGuide;
        private set => Set(ref _hasGuide, value);
    }

    /// <summary>O último canal com foco, para voltar a ele quando a vista é criada de novo.</summary>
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

    /// <summary>O canal onde pôr o foco quando a lista aparece.</summary>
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
        HasGuide = !_session.Guide.IsEmpty;
        _ticker.Start();
        Load();
    }

    public void Deactivate()
    {
        _ticker.Stop();
        _reload.Stop();
        Guide.Stop();
        if (_session == null) return;
        _session.DataChanged -= OnDataChanged;
        _session.PropertyChanged -= OnSessionChanged;
        _session = null;
    }

    public override void OnClosed() => Deactivate();

    /// <summary>O canal com foco do teclado: aparece no painel e é para onde o foco volta.</summary>
    public void Focused(ChannelItem item)
    {
        LastFocusedId = item.Channel.StreamId;
        ShowInGuide(item.Channel);
    }

    /// <summary>O canal debaixo do rato aparece no painel, como o foco na TV.</summary>
    public void Hovered(ChannelItem item) => ShowInGuide(item.Channel);

    public void Open(ChannelItem item)
    {
        if (!_guard.TryOpen()) return;
        LastFocusedId = item.Channel.StreamId;
        _app.OpenPlayer(item.Channel, new ZapContext.Category(Id));
    }

    public void ToggleFavorite(ChannelItem item) => _session?.SetFavorite(item.Channel.StreamId, !item.Channel.Favorite);

    private void ShowInGuide(ChannelRow channel)
    {
        _shown = channel;
        Guide.Show(channel, _session?.Guide ?? EpgGuide.Empty, EpgTime.NowMs);
    }

    private Task<string?> LoadDescription(EpgProgram program, CancellationToken ct) =>
        _session?.Epg.DescriptionAsync(program, ct) ?? Task.FromResult<string?>(null);

    private void Load() => SafeLoad.Run(async () =>
    {
        var session = _session;
        if (session == null) return;
        var version = ++_version;
        var rows = await session.Library.CategoryChannelsAsync(Id);
        if (session != _session || version != _version) return;
        var now = EpgTime.NowMs;
        var guide = session.Guide;
        Channels = rows.Select(row => ChannelItem.Create(row, "channel-", guide, now)).ToList();
        // O painel mostra a versão nova do canal (o favorito pode ter mudado).
        if (_shown != null && rows.FirstOrDefault(r => r.StreamId == _shown.StreamId) is { } fresh) ShowInGuide(fresh);
    });

    private void OnDataChanged(DataChange change)
    {
        if ((change & RelevantChanges) == 0) return;
        if (!_reload.IsEnabled) _reload.Start();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AccountSession.Guide) || _session == null) return;
        HasGuide = !_session.Guide.IsEmpty;
        OnTick(EpgTime.NowMs);
    }

    private void OnTick(long now)
    {
        var guide = _session?.Guide ?? EpgGuide.Empty;
        foreach (var item in _channels ?? []) item.Update(guide, now);
        if (_shown != null) Guide.Show(_shown, guide, now);
    }
}

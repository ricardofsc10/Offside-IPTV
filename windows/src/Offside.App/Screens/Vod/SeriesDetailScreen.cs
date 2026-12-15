using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Library;
using Offside.Core.Text;
using Offside.Core.Xtream;

namespace Offside.App.Screens.Vod;

/// <summary>Uma temporada na coluna da esquerda.</summary>
public sealed class SeasonEntry(int number, bool selected)
{
    public int Number { get; } = number;
    public string Label { get; } = VodFormat.SeasonLabel(number);
    public bool IsSelected { get; } = selected;
}

/// <summary>Um episódio da lista: título, duração, "Visto" e a barra do que já se viu.</summary>
public sealed class EpisodeEntry(EpisodeRow episode)
{
    public EpisodeRow Episode { get; } = episode;
    public long Id => Episode.Id;
    public string Title { get; } = VodFormat.EpisodeTitle(episode.Number, episode.Title);

    public string? Details { get; } = Describe(episode);

    /// <summary>Só nos episódios a meio: um visto não mostra a barra.</summary>
    public float? Progress { get; } =
        episode.Finished == true ? null : ProgressFraction.Of(episode.PositionMs, episode.DurationMs);

    private static string? Describe(EpisodeRow episode)
    {
        var parts = new List<string>();
        if (episode.DurationSeconds is { } seconds) parts.Add(VodFormat.FormatDuration(seconds));
        if (episode.Finished == true) parts.Add(Strings.Get("watched"));
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }
}

/// <summary>
/// Temporadas e episódios de uma série. Ao voltar do player, o foco vai para
/// <see cref="FocusEpisodeId"/>; na primeira visita, para o episódio por onde continuar.
/// </summary>
public sealed class SeriesDetailScreen : Screen, IEpisodeFocus
{
    private readonly AppModel _app;
    private readonly AccountSession _session;
    private SeriesEntity? _series;
    private IReadOnlyList<EpisodeRow>? _episodes;
    private long? _continueId;
    private int? _season;
    private bool _loading;
    private string? _loadError;
    private bool _favorite;
    private bool _closed;
    private IReadOnlyList<SeasonEntry> _seasons = [];
    private IReadOnlyList<EpisodeEntry> _shown = [];

    public SeriesDetailScreen(AppModel app, long seriesId)
    {
        _app = app;
        _session = app.Session;
        SeriesId = seriesId;
        _session.DataChanged += OnDataChanged;
        LoadSeries();
        LoadFavorite();
        LoadEpisodes();
        Refresh();
    }

    public long SeriesId { get; }

    /// <summary>O episódio que fica com o foco ao voltar do player. O player muda-o se passar ao seguinte.</summary>
    public long? FocusEpisodeId { get; set; }

    public bool IsLoaded => _series != null;
    public string Title => _series?.Name ?? "";
    public string? CoverUrl => _series?.CoverUrl;
    public string? Plot => _series?.Plot;
    public string FavoriteText => Strings.Get(_favorite ? "favorite_remove" : "favorite_add");

    public IReadOnlyList<SeasonEntry> Seasons
    {
        get => _seasons;
        private set => Set(ref _seasons, value);
    }

    public IReadOnlyList<EpisodeEntry> Shown
    {
        get => _shown;
        private set => Set(ref _shown, value);
    }

    public int? Season => _season;

    private bool NoEpisodes => _episodes is not { Count: > 0 };
    public bool ShowLoading => NoEpisodes && _loading;
    public bool ShowError => NoEpisodes && !_loading && _loadError != null;
    public bool ShowNone => NoEpisodes && !_loading && _loadError == null && _episodes != null;
    public bool ShowList => !NoEpisodes;
    public string? LoadError => _loadError;

    /// <summary>O episódio por onde começar: o do player, o de continuar ou o primeiro.</summary>
    public long? StartEpisodeId => FocusEpisodeId ?? _continueId ?? _episodes?.FirstOrDefault()?.Id;

    /// <summary>O episódio da temporada mostrada que deve ter o foco.</summary>
    public EpisodeEntry? FocusTarget => _shown.FirstOrDefault(e => e.Id == StartEpisodeId) ?? _shown.FirstOrDefault();

    public Command ToggleFavorite => new(() =>
    {
        if (_series is not { } series) return;
        _favorite = !_favorite;
        Raise(nameof(FavoriteText));
        _session.SetVodFavorite(new VodItem(VodKind.Series, series.SeriesId, series.Name, series.CoverUrl, null, !_favorite), _favorite);
    });

    public Command Retry => new(Refresh);

    /// <summary>Muda a temporada mostrada. Devolve falso se já era essa.</summary>
    public bool SelectSeason(int number)
    {
        if (_season == number) return false;
        _season = number;
        Build();
        return true;
    }

    public void Play(EpisodeEntry entry)
    {
        if (_series is not { } series) return;
        var episode = entry.Episode;
        FocusEpisodeId = episode.Id;
        var start = ProgressPolicy.ResumePositionMs(episode.PositionMs, episode.DurationMs, episode.Finished);
        _app.OpenVodPlayer(_app.EpisodeRequest(series.Name, episode, start));
    }

    // Ao voltar do player, a lista mostra o progresso novo.
    public override void OnShown() => LoadEpisodes();

    public override void OnClosed()
    {
        _closed = true;
        _session.DataChanged -= OnDataChanged;
    }

    private void OnDataChanged(DataChange change)
    {
        if ((change & DataChange.Series) != 0) LoadSeries();
        if ((change & DataChange.VodFavorites) != 0) LoadFavorite();
        if ((change & (DataChange.Episodes | DataChange.Progress)) != 0) LoadEpisodes();
    }

    /// <summary>Pede os episódios ao servidor se ainda não os houver ou se forem antigos.</summary>
    private async void Refresh()
    {
        if (_loading) return;
        _loading = true;
        _loadError = null;
        RaiseState();
        try
        {
            await _session.Vod.RefreshEpisodesIfStaleAsync(_session.Credentials, SeriesId);
        }
        catch (XtreamException)
        {
            _loadError = Strings.Get("episodes_error");
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            _loadError = Strings.Get("episodes_error");
        }
        if (_closed) return;
        _loading = false;
        RaiseState();
        LoadEpisodes();
    }

    private async void LoadSeries()
    {
        try
        {
            var series = await _session.Vod.SeriesAsync(SeriesId);
            if (_closed || series == null) return;
            var first = _series == null;
            _series = series;
            Raise(nameof(Title));
            Raise(nameof(CoverUrl));
            Raise(nameof(Plot));
            if (first) Raise(nameof(IsLoaded));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
        }
    }

    private async void LoadFavorite()
    {
        try
        {
            var favorite = await _session.Vod.IsFavoriteAsync(VodKind.Series, SeriesId);
            if (_closed) return;
            _favorite = favorite;
            Raise(nameof(FavoriteText));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
        }
    }

    private async void LoadEpisodes()
    {
        IReadOnlyList<EpisodeRow> episodes;
        long? continueId;
        try
        {
            episodes = await _session.Vod.EpisodesAsync(SeriesId);
            continueId = await _session.Vod.ContinueEpisodeIdAsync(SeriesId);
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            return;
        }
        if (_closed) return;
        _episodes = episodes;
        _continueId = continueId;
        // O episódio por onde continuar decide a temporada inicial.
        var seasons = episodes.Select(e => e.Season).Distinct().ToList();
        if (_season is not { } current || !seasons.Contains(current))
        {
            var start = StartEpisodeId;
            _season = episodes.FirstOrDefault(e => e.Id == start)?.Season ?? (seasons.Count > 0 ? seasons[0] : (int?)null);
        }
        Build();
        RaiseState();
    }

    private void Build()
    {
        var episodes = _episodes ?? Array.Empty<EpisodeRow>();
        Seasons = episodes.Select(e => e.Season).Distinct().Select(n => new SeasonEntry(n, n == _season)).ToList();
        Shown = episodes.Where(e => e.Season == _season).Select(e => new EpisodeEntry(e)).ToList();
        Raise(nameof(Season));
    }

    private void RaiseState()
    {
        Raise(nameof(ShowLoading));
        Raise(nameof(ShowError));
        Raise(nameof(ShowNone));
        Raise(nameof(ShowList));
        Raise(nameof(LoadError));
    }
}

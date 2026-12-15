using Offside.App.Services;
using Offside.App.Ui;
using Offside.Core.Library;
using Offside.Core.Text;
using Offside.Core.Xtream;

namespace Offside.App.Screens.Vod;

/// <summary>O detalhe de um filme: capa, sinopse e os botões para ver.</summary>
public sealed class MovieDetailScreen : Screen
{
    private readonly AppModel _app;
    private readonly AccountSession _session;
    private MovieEntity? _movie;
    private MovieInfo? _info;
    private string? _infoError;
    private PlaybackProgress? _progress;
    private bool _favorite;
    private bool _closed;

    public MovieDetailScreen(AppModel app, long streamId)
    {
        _app = app;
        _session = app.Session;
        StreamId = streamId;
        _session.DataChanged += OnDataChanged;
        LoadMovie();
        LoadProgress();
        LoadFavorite();
        LoadInfo();
    }

    public long StreamId { get; }

    public bool IsLoaded => _movie != null;
    public string Title => _movie?.Name ?? "";
    public string? PosterUrl => _info?.CoverUrl ?? _movie?.PosterUrl;
    public string? Plot => _info?.Plot;

    /// <summary>Sem a informação do servidor, a mensagem do erro no lugar da sinopse.</summary>
    public string? InfoError => _infoError;

    /// <summary>Ano, duração e género, os que existirem, separados por pontos, em maiúsculas.</summary>
    public string? Meta
    {
        get
        {
            if (_info is not { } info) return null;
            var parts = new List<string>();
            if (info.ReleaseDate is { Length: > 0 } date)
            {
                var year = date.Length > 4 ? date[..4] : date;
                if (year.All(char.IsDigit)) parts.Add(year);
            }
            if (info.DurationSeconds is { } seconds) parts.Add(VodFormat.FormatDuration(seconds));
            if (!string.IsNullOrWhiteSpace(info.Genre)) parts.Add(info.Genre);
            return parts.Count == 0 ? null : string.Join(" · ", parts).ToUpper(Strings.Culture);
        }
    }

    public long? ResumeMs => ProgressPolicy.ResumePositionMs(_progress?.PositionMs, _progress?.DurationMs, _progress?.Finished);
    public bool CanResume => ResumeMs != null;
    public string ResumeText => ResumeMs is { } ms ? Strings.Get("resume_at", VodFormat.FormatClock(ms)) : "";
    public string FavoriteText => Strings.Get(_favorite ? "favorite_remove" : "favorite_add");

    public Command Resume => new(() => Play(ResumeMs));
    public Command PlayFromStart => new(() => Play(null));
    public Command ToggleFavorite => new(() =>
    {
        if (_movie is not { } movie) return;
        _favorite = !_favorite;
        Raise(nameof(FavoriteText));
        _session.SetVodFavorite(new VodItem(VodKind.Movie, movie.StreamId, movie.Name, movie.PosterUrl, null, !_favorite), _favorite);
    });

    private void Play(long? startMs)
    {
        if (_movie is not { } movie) return;
        _app.OpenVodPlayer(_app.MovieRequest(movie.StreamId, movie.Name, movie.ContainerExtension, startMs));
    }

    // Ao voltar do player, o botão "Continuar" mostra a posição nova.
    public override void OnShown() => LoadProgress();

    public override void OnClosed()
    {
        _closed = true;
        _session.DataChanged -= OnDataChanged;
    }

    private void OnDataChanged(DataChange change)
    {
        if ((change & DataChange.Movies) != 0) LoadMovie();
        if ((change & DataChange.Progress) != 0) LoadProgress();
        if ((change & DataChange.VodFavorites) != 0) LoadFavorite();
    }

    private async void LoadMovie()
    {
        try
        {
            var movie = await _session.Vod.MovieAsync(StreamId);
            if (_closed || movie == null) return;
            var first = _movie == null;
            _movie = movie;
            Raise(nameof(Title));
            Raise(nameof(PosterUrl));
            if (first) Raise(nameof(IsLoaded));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
        }
    }

    private async void LoadProgress()
    {
        try
        {
            var progress = await _session.Vod.ProgressAsync(ProgressKind.Movie, StreamId);
            if (_closed) return;
            _progress = progress;
            Raise(nameof(ResumeMs));
            Raise(nameof(CanResume));
            Raise(nameof(ResumeText));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
        }
    }

    private async void LoadFavorite()
    {
        try
        {
            var favorite = await _session.Vod.IsFavoriteAsync(VodKind.Movie, StreamId);
            if (_closed) return;
            _favorite = favorite;
            Raise(nameof(FavoriteText));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
        }
    }

    private async void LoadInfo()
    {
        try
        {
            var info = await _session.Vod.MovieInfoAsync(_session.Credentials, StreamId);
            if (_closed) return;
            _info = info;
        }
        catch (XtreamException e)
        {
            if (_closed) return;
            _infoError = e.UserMessage();
            Raise(nameof(InfoError));
            return;
        }
        Raise(nameof(PosterUrl));
        Raise(nameof(Plot));
        Raise(nameof(Meta));
    }
}

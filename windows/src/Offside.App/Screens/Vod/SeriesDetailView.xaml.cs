using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Offside.App.Screens.Vod;

public partial class SeriesDetailView : UserControl
{
    private SeriesDetailScreen? _screen;
    private bool _initialFocusDone;
    private bool _episodeFocused;
    private bool _seasonFocused;
    private long? _focusedEpisodeId;
    // A temporada mudou com o teclado: o foco passa para os episódios quando a lista mudar.
    private bool _focusEpisodesAfterChange;

    public SeriesDetailView()
    {
        InitializeComponent();
        PreviewGotKeyboardFocus += (_, e) =>
        {
            _episodeFocused = e.NewFocus is FrameworkElement { DataContext: EpisodeEntry };
            _seasonFocused = e.NewFocus is FrameworkElement { DataContext: SeasonEntry };
            if (e.NewFocus is FrameworkElement { DataContext: EpisodeEntry episode }) _focusedEpisodeId = episode.Id;
        };
        Loaded += (_, _) =>
        {
            Attach(DataContext as SeriesDetailScreen);
            ListFocus.Later(this, InitialFocus);
        };
        Unloaded += (_, _) => Attach(null);
    }

    private void Attach(SeriesDetailScreen? screen)
    {
        if (ReferenceEquals(screen, _screen)) return;
        if (_screen != null) _screen.PropertyChanged -= OnScreenChanged;
        _screen = screen;
        if (_screen != null) _screen.PropertyChanged += OnScreenChanged;
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SeriesDetailScreen.Shown):
                if (!_initialFocusDone) ListFocus.Later(this, InitialFocus);
                else if (_focusEpisodesAfterChange)
                {
                    _focusEpisodesAfterChange = false;
                    ListFocus.Later(this, () => FocusEpisode(_screen?.FocusTarget));
                }
                else if (_episodeFocused) ListFocus.Later(this, RefocusEpisode);
                break;
            case nameof(SeriesDetailScreen.Seasons):
                if (_seasonFocused && !_focusEpisodesAfterChange) ListFocus.Later(this, FocusSeason);
                break;
            case nameof(SeriesDetailScreen.ShowError):
            case nameof(SeriesDetailScreen.IsLoaded):
                if (!_initialFocusDone) ListFocus.Later(this, InitialFocus);
                break;
        }
    }

    /// <summary>O episódio por onde continuar, ou "Tentar de novo" se os episódios não vieram.</summary>
    private void InitialFocus()
    {
        if (_initialFocusDone || _screen is not { } screen) return;
        if (screen.Shown.Count > 0)
        {
            _initialFocusDone = FocusEpisode(screen.FocusTarget);
            return;
        }
        UpdateLayout();
        if (screen.ShowError) RetryButton.Focus();
        else if (screen.IsLoaded && !FavoriteButton.IsKeyboardFocused) FavoriteButton.Focus();
    }

    private bool FocusEpisode(EpisodeEntry? entry) => entry != null && ListFocus.Focus(EpisodeList, entry);

    /// <summary>A lista foi relida (o progresso mudou): o foco fica no mesmo episódio.</summary>
    private void RefocusEpisode()
    {
        if (_screen is not { } screen) return;
        var entry = screen.Shown.FirstOrDefault(e => e.Id == _focusedEpisodeId) ?? screen.FocusTarget;
        FocusEpisode(entry);
    }

    private void FocusSeason()
    {
        if (_screen?.Seasons.FirstOrDefault(s => s.IsSelected) is not { } season) return;
        SeasonList.UpdateLayout();
        if (SeasonList.ItemContainerGenerator.ContainerFromItem(season) is DependencyObject container) ListFocus.FocusFirst(container);
    }

    private void OnSeasonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SeasonEntry season } || _screen is not { } screen) return;
        var keyboard = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        _focusEpisodesAfterChange = keyboard;
        // Com Enter na temporada já escolhida, o foco passa para os episódios.
        if (!screen.SelectSeason(season.Number))
        {
            _focusEpisodesAfterChange = false;
            if (keyboard) FocusEpisode(screen.FocusTarget);
        }
    }

    private void OnSeasonKey(object sender, KeyEventArgs e)
    {
        if (_screen is not { } screen) return;
        var rtl = FlowDirection == FlowDirection.RightToLeft;
        if ((e.Key == Key.Right && !rtl) || (e.Key == Key.Left && rtl))
        {
            FocusEpisode(screen.FocusTarget);
            e.Handled = true;
        }
    }

    private void OnEpisodeClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: EpisodeEntry entry } && _screen is { } screen) screen.Play(entry);
    }

    private void OnEpisodeKey(object sender, KeyEventArgs e)
    {
        if (_screen is not { } screen || e.OriginalSource is not FrameworkElement { DataContext: EpisodeEntry entry }) return;
        var shown = screen.Shown;
        var index = -1;
        for (var i = 0; i < shown.Count; i++)
        {
            if (shown[i].Id == entry.Id) index = i;
        }
        if (index < 0) return;
        var rtl = FlowDirection == FlowDirection.RightToLeft;
        switch (e.Key)
        {
            case Key.Up:
                if (index > 0) FocusEpisode(shown[index - 1]);
                else ListFocus.MoveOut(FocusNavigationDirection.Up);
                break;
            case Key.Down:
                if (index < shown.Count - 1) FocusEpisode(shown[index + 1]);
                break;
            case Key.Home:
                FocusEpisode(shown[0]);
                break;
            case Key.End:
                FocusEpisode(shown[^1]);
                break;
            case Key.PageUp:
                FocusEpisode(shown[Math.Max(0, index - 8)]);
                break;
            case Key.PageDown:
                FocusEpisode(shown[Math.Min(shown.Count - 1, index + 8)]);
                break;
            case Key.Left when !rtl:
            case Key.Right when rtl:
                // Volta à temporada escolhida e não à que estiver à mesma altura.
                FocusSeason();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Offside.App.Screens.Vod;

public partial class MovieDetailView : UserControl
{
    private MovieDetailScreen? _screen;

    public MovieDetailView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Attach(DataContext as MovieDetailScreen);
            ListFocus.Later(this, FocusPlay);
        };
        Unloaded += (_, _) => Attach(null);
    }

    private void Attach(MovieDetailScreen? screen)
    {
        if (ReferenceEquals(screen, _screen)) return;
        if (_screen != null) _screen.PropertyChanged -= OnScreenChanged;
        _screen = screen;
        if (_screen != null) _screen.PropertyChanged += OnScreenChanged;
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MovieDetailScreen.IsLoaded) or nameof(MovieDetailScreen.CanResume)) ListFocus.Later(this, FocusPlay);
    }

    /// <summary>O foco começa em "Continuar", ou em "Ver" se o filme ainda não foi começado.</summary>
    private void FocusPlay()
    {
        if (_screen is not { IsLoaded: true } screen) return;
        // Se o utilizador já escolheu outro botão, a posição lida depois não lhe tira o foco.
        var focused = Keyboard.FocusedElement as UIElement;
        if (focused is { IsVisible: true } && focused != PlayButton && focused != ResumeButton && Buttons.IsKeyboardFocusWithin) return;
        UpdateLayout();
        (screen.CanResume ? ResumeButton : PlayButton).Focus();
    }
}

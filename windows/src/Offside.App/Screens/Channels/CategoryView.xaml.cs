using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Offside.Core.Text;

namespace Offside.App.Screens.Channels;

public partial class CategoryView : UserControl
{
    private readonly ChannelListInput _input;
    private CategoryScreen? _screen;
    private bool _focusPending = true;

    public CategoryView()
    {
        InitializeComponent();
        _input = new ChannelListInput(List);
        _input.Opened += item => _screen?.Open(item);
        _input.Focused += item => _screen?.Focused(item);
        _input.Hovered += item => _screen?.Hovered(item);
        _input.MenuRequested += OpenMenu;
        // ↑ no primeiro canal sobe para o cabeçalho, como na TV.
        _input.UpFromTop += () => TopBar.ButtonFor(Section.Channels)?.Focus();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CategoryScreen screen || _screen != null) return;
        _screen = screen;
        screen.PropertyChanged += OnScreenChanged;
        ShowPane();
        if (screen.Channels != null) ShowChannels();
        screen.Activate();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_screen == null) return;
        _screen.PropertyChanged -= OnScreenChanged;
        _screen.Deactivate();
        _screen = null;
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(CategoryScreen.Channels):
                ShowChannels();
                break;
            case nameof(CategoryScreen.HasGuide):
                ShowPane();
                break;
            case nameof(CategoryScreen.FocusChannel):
                // O player escreveu o canal depois de a vista aparecer.
                if (_screen?.FocusChannel != null) ViewTools.Later(this, () => _input.Focus(_screen?.TakeFocusTarget()));
                break;
        }
    }

    private void ShowChannels()
    {
        if (_screen == null) return;
        _input.Show(_screen.Channels);
        if (!_focusPending || _screen.Channels is not { Count: > 0 }) return;
        _focusPending = false;
        // Ao abrir, o primeiro canal. Ao voltar do player, o canal que estava a ver.
        ViewTools.Later(this, () => _input.Focus(_screen?.TakeFocusTarget()));
    }

    private void ShowPane()
    {
        var shown = _screen?.HasGuide == true;
        Pane.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        GapColumn.Width = new GridLength(shown ? 12 : 0);
        PaneColumn.Width = shown ? new GridLength(42, GridUnitType.Star) : new GridLength(0);
    }

    private void OpenMenu(ChannelItem item, FrameworkElement target, bool fromKeyboard)
    {
        var text = Strings.Get(item.Channel.Favorite ? "favorite_remove" : "favorite_mark");
        ViewTools.OpenMenu(target, fromKeyboard, (text, () => _screen?.ToggleFavorite(item)));
    }
}

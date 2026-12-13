using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Offside.Core.Text;

namespace Offside.App.Screens.Channels;

public partial class SearchView : UserControl
{
    private readonly ChannelListInput _input;
    private SearchScreen? _screen;
    private long? _pendingFocus;

    public SearchView()
    {
        InitializeComponent();
        _input = new ChannelListInput(List);
        _input.Opened += item => _screen?.Open(item);
        _input.Focused += item => _screen?.Focused(item);
        _input.MenuRequested += OpenMenu;
        // ↑ no primeiro resultado volta ao campo de texto.
        _input.UpFromTop += () => QueryBox.Focus();
        QueryBox.PreviewKeyDown += OnQueryKey;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SearchScreen screen || _screen != null) return;
        _screen = screen;
        screen.PropertyChanged += OnScreenChanged;
        // Ao abrir, o foco vai para o campo. Ao voltar do player, para o canal que estava a ver.
        _pendingFocus = screen.TakeFocusTarget();
        if (_pendingFocus == null)
        {
            ViewTools.Later(this, () =>
            {
                QueryBox.Focus();
                QueryBox.CaretIndex = QueryBox.Text.Length;
            });
        }
        if (screen.Results != null) ShowResults();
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
            case nameof(SearchScreen.Results):
                ShowResults();
                break;
            case nameof(SearchScreen.FocusChannel) when _screen?.FocusChannel != null:
                _pendingFocus = _screen.TakeFocusTarget();
                ShowResults();
                break;
        }
    }

    private void ShowResults()
    {
        if (_screen == null) return;
        if (!ReferenceEquals(List.ItemsSource, _screen.Results)) _input.Show(_screen.Results);
        if (_pendingFocus is not { } target || _screen.Results is not { Count: > 0 }) return;
        _pendingFocus = null;
        ViewTools.Later(this, () => _input.Focus(target));
    }

    private void OnQueryKey(object sender, KeyEventArgs e)
    {
        // ↓ ou Enter no campo passa para os resultados.
        if (e.Key is not (Key.Down or Key.Enter) || _input.Items.Count == 0) return;
        e.Handled = true;
        _input.Focus(null);
    }

    private void OpenMenu(ChannelItem item, FrameworkElement target, bool fromKeyboard)
    {
        var text = Strings.Get(item.Channel.Favorite ? "favorite_remove" : "favorite_mark");
        ViewTools.OpenMenu(target, fromKeyboard, (text, () => _screen?.ToggleFavorite(item)));
    }
}

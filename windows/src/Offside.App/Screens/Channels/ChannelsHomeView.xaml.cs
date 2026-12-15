using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Offside.Core.Library;
using Offside.Core.Text;

namespace Offside.App.Screens.Channels;

public partial class ChannelsHomeView : UserControl
{
    private ChannelsHomeScreen? _screen;
    private bool _focusPending = true;
    private bool _shown;
    private string? _lastFocusedKey;
    private readonly Button SearchButton;

    public ChannelsHomeView()
    {
        InitializeComponent();
        SearchButton = new Button
        {
            Content = Strings.Get("search_caps"),
            Height = 44,
            Padding = new Thickness(18, 0, 18, 0),
            FontSize = 16,
        };
        SearchButton.Click += OnSearchClick;
        TopBar.Trailing = SearchButton;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        PreviewKeyDown += OnPreviewKey;
        PreviewMouseWheel += OnPreviewWheel;
        MouseUp += OnMouseUp;
        // O item com foco, para voltar a ele quando a lista é lida de novo.
        PreviewGotKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is FrameworkElement { DataContext: IKeyed keyed }) _lastFocusedKey = keyed.Key;
            else if (ReferenceEquals(e.NewFocus, SearchButton)) _lastFocusedKey = ChannelsHomeScreen.SearchKey;
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ChannelsHomeScreen screen || _screen != null) return;
        _screen = screen;
        screen.PropertyChanged += OnScreenChanged;
        if (screen.IsReady) ShowRows();
        screen.Activate();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_screen == null) return;
        _screen.ScrollOffset = Scroller()?.VerticalOffset ?? 0;
        _screen.PropertyChanged -= OnScreenChanged;
        _screen.Deactivate();
        _screen = null;
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ChannelsHomeScreen.Rows):
                ShowRows();
                break;
            case nameof(ChannelsHomeScreen.FocusChannel) when _screen?.IsReady == true:
                // O player escreveu o canal depois de a vista aparecer.
                ViewTools.Later(this, () =>
                {
                    if (_screen != null) FocusKey(_screen.FocusTarget());
                });
                break;
        }
    }

    private ScrollViewer? Scroller() => Page.Template?.FindName("Scroller", Page) as ScrollViewer;

    /// <summary>
    /// Mostra as linhas novas sem perder o sítio: a lista fica na mesma posição e o foco volta ao
    /// mesmo item, ou à categoria que está a mudar de lugar.
    /// </summary>
    private void ShowRows()
    {
        if (_screen == null) return;
        var hadFocus = ViewTools.HasFocusWithin(Page);
        var focusedKey = hadFocus ? _lastFocusedKey : null;
        var offset = _shown ? Scroller()?.VerticalOffset ?? 0 : _screen.ScrollOffset;
        _shown = true;
        Page.ItemsSource = _screen.Rows;
        Page.Visibility = _screen.IsReady ? Visibility.Visible : Visibility.Hidden;
        if (!_screen.IsReady) return;
        ViewTools.Later(this, () =>
        {
            if (_screen == null) return;
            if (offset > 0) Scroller()?.ScrollToVerticalOffset(offset);
            string? key = null;
            if (_screen.IsMoving) key = _screen.PickedKey;
            else if (_focusPending) key = _screen.FocusTarget();
            else if (hadFocus) key = focusedKey != null && _screen.IndexOfKey(focusedKey) >= 0 ? focusedKey : _screen.FocusTarget();
            if (key != null && FocusKey(key)) _focusPending = false;
        });
    }

    /// <summary>Dá foco ao item da chave. Primeiro desliza até à linha, que pode ainda não existir.</summary>
    private bool FocusKey(string key)
    {
        if (key == ChannelsHomeScreen.SearchKey) return SearchButton.Focus();
        var index = _screen?.IndexOfKey(key) ?? -1;
        if (index < 0) return false;
        ViewTools.FindDescendant<VirtualizingStackPanel>(Page)?.BringIndexIntoViewPublic(index);
        Page.UpdateLayout();
        var target = ViewTools.FindKeyed(Page.ItemContainerGenerator.ContainerFromIndex(index), key);
        if (target == null || !target.Focus()) return false;
        target.BringIntoView();
        return true;
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || _screen == null) return;
        if (ViewTools.IsMenuKey(e))
        {
            if (Keyboard.FocusedElement is FrameworkElement focused && OpenMenu(focused, fromKeyboard: true)) e.Handled = true;
            return;
        }
        if (ViewTools.MoveFocusVertically(e)) e.Handled = true;
    }

    /// <summary>A roda move a categoria apanhada em vez de deslizar a lista.</summary>
    private void OnPreviewWheel(object sender, MouseWheelEventArgs e)
    {
        if (_screen?.IsMoving != true || e.Delta == 0) return;
        _screen.Move(up: e.Delta > 0);
        e.Handled = true;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right || _screen == null || _screen.IsMoving) return;
        if (ViewTools.FindAncestor<ButtonBase>(e.OriginalSource as DependencyObject) is not { } button) return;
        if (button.DataContext is not (LiveMatch or ChannelItem or CategoryItem)) return;
        button.Focus();
        if (OpenMenu(button, fromKeyboard: false)) e.Handled = true;
    }

    /// <summary>O botão direito (a pressão longa da TV): favoritos num canal, mudar de lugar numa categoria.</summary>
    private bool OpenMenu(FrameworkElement target, bool fromKeyboard)
    {
        if (_screen is not { } screen || screen.IsMoving) return false;
        switch (target.DataContext)
        {
            case LiveMatch match:
                ChannelMenu(target, match.Channel, fromKeyboard);
                return true;
            case ChannelItem item:
                ChannelMenu(target, item.Channel, fromKeyboard);
                return true;
            case CategoryItem category:
                ViewTools.OpenMenu(target, fromKeyboard, (Strings.Get("category_move"), () => screen.Pick(category)));
                return true;
            default:
                return false;
        }
    }

    private void ChannelMenu(FrameworkElement target, ChannelRow channel, bool fromKeyboard)
    {
        var text = Strings.Get(channel.Favorite ? "favorite_remove" : "favorite_mark");
        ViewTools.OpenMenu(target, fromKeyboard, (text, () => _screen?.ToggleFavorite(channel)));
    }

    private void OnSportClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LiveMatch match) _screen?.OpenSport(match);
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ChannelItem item) _screen?.OpenFavorite(item);
    }

    private void OnCategoryClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CategoryItem item) _screen?.OpenCategory(item);
    }

    private void OnSearchClick(object sender, RoutedEventArgs e) => _screen?.OpenSearch();
}

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Offside.App.Screens.Channels;
using Offside.Core.Text;

namespace Offside.App.Screens.Start;

public partial class StartView : UserControl
{
    private StartScreen? _screen;
    private bool _focusPending = true;
    private string? _lastFocusedKey;
    private Section? _lastSection;

    public StartView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        PreviewKeyDown += OnPreviewKey;
        MouseUp += OnMouseUp;
        // O item com foco, para voltar a ele quando uma fila é lida de novo.
        PreviewGotKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is FrameworkElement { DataContext: IKeyed keyed }) _lastFocusedKey = keyed.Key;
            else if (e.NewFocus is Button { Tag: Section section })
            {
                _lastFocusedKey = StartScreen.SectionKey;
                _lastSection = section;
            }
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not StartScreen screen || _screen != null) return;
        _screen = screen;
        screen.PropertyChanged += OnScreenChanged;
        Refocus();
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
            case nameof(StartScreen.Live):
            case nameof(StartScreen.Favorites):
            case nameof(StartScreen.Continue):
            case nameof(StartScreen.ShowGuideHint):
            case nameof(StartScreen.IsEmpty):
                Refocus();
                break;
            case nameof(StartScreen.FocusChannel):
                // O player escreveu o canal depois de a vista aparecer.
                _focusPending = true;
                Refocus();
                break;
        }
    }

    /// <summary>
    /// Depois de as filas mudarem: ao abrir, o foco vai para onde o ecrã pede (o primeiro jogo, a
    /// secção ou o item aberto). Depois, só se o foco se perdeu, por exemplo porque o item com foco
    /// saiu da fila; nesse caso vai para o mesmo item, se ainda existir, ou para o primeiro da fila.
    /// </summary>
    private void Refocus() => ViewTools.Later(this, () =>
    {
        if (_screen is not { IsReady: true } screen) return;
        string key;
        if (_focusPending)
        {
            key = screen.FocusTarget();
        }
        else
        {
            if (ViewTools.HasFocusWithin(this) || ViewTools.MenuHasFocus()) return;
            key = screen.FocusTarget(_lastFocusedKey);
        }
        if (FocusKey(key)) _focusPending = false;
    });

    private bool FocusKey(string key)
    {
        if (key == StartScreen.SectionKey)
        {
            // A secção que tinha o foco nesta vista, senão a última aberta, senão Canais.
            var button = TopBar.ButtonFor(_lastSection ?? _screen?.FocusedSection ?? Section.Channels);
            return button != null && button.Focus();
        }
        UpdateLayout();
        var target = ViewTools.FindKeyed(Scroller, key);
        if (target == null || !target.Focus()) return false;
        target.BringIntoView();
        return true;
    }

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        if (e.Handled || _screen == null) return;
        if (ViewTools.IsMenuKey(e))
        {
            if (Keyboard.FocusedElement is FrameworkElement { DataContext: ContinueCard card } focused)
            {
                OpenMenu(focused, card, fromKeyboard: true);
                e.Handled = true;
            }
            return;
        }
        if (ViewTools.MoveFocusVertically(e)) e.Handled = true;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right) return;
        if (ViewTools.FindAncestor<ButtonBase>(e.OriginalSource as DependencyObject) is not { DataContext: ContinueCard card } button) return;
        button.Focus();
        OpenMenu(button, card, fromKeyboard: false);
        e.Handled = true;
    }

    /// <summary>O botão direito num filme ou série a meio: favorito e tirar de "Continuar a ver".</summary>
    private void OpenMenu(FrameworkElement target, ContinueCard card, bool fromKeyboard)
    {
        var favorite = Strings.Get(card.Favorite ? "favorite_remove" : "favorite_mark");
        ViewTools.OpenMenu(
            target,
            fromKeyboard,
            (favorite, () => _screen?.ToggleFavorite(card)),
            (Strings.Get("continue_remove"), () => _screen?.RemoveFromContinue(card)));
    }

    private void OnLiveClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LiveMatch match) _screen?.WatchLive(match);
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ChannelItem item) _screen?.WatchFavorite(item);
    }

    private void OnTileClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is StartTile tile) _screen?.OpenTile(tile);
    }

    private void OnContinueClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ContinueCard card) _screen?.Resume(card);
    }
}

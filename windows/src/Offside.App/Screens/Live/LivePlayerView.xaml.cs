using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Offside.App.Player;

namespace Offside.App.Screens.Live;

public partial class LivePlayerView : UserControl
{
    private LivePlayerScreen? _screen;
    private readonly List<Window> _windows = [];
    private Point? _lastMouse;
    private bool _leftDown;
    // Se o foco do painel estava nas faixas de áudio, para lá voltar quando os botões se refazem.
    private bool _audioHadFocus;
    private bool _panelShown;

    public LivePlayerView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        AudioList.GotKeyboardFocus += (_, _) => _audioHadFocus = true;
        FavoriteButton.GotKeyboardFocus += (_, _) => _audioHadFocus = false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Detach();
        _screen = DataContext as LivePlayerScreen;
        if (_screen == null) return;
        _screen.PropertyChanged += OnScreenChanged;
        // As teclas largadas dizem que a tecla deixou de repetir. Chegam à janela sobreposta ou, se
        // a janela principal tiver ficado ativa, a ela.
        if (Window.GetWindow(this) is { } overlay)
        {
            overlay.Deactivated += OnDeactivated;
            _windows.Add(overlay);
        }
        if (Application.Current?.MainWindow is { } main && !_windows.Contains(main)) _windows.Add(main);
        foreach (var window in _windows) window.PreviewKeyUp += OnKeyUp;
        _screen.OnViewLoaded();
        UpdateCursor();
        UpdateFocus();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();

    private void Detach()
    {
        if (_screen != null) _screen.PropertyChanged -= OnScreenChanged;
        foreach (var window in _windows)
        {
            window.PreviewKeyUp -= OnKeyUp;
            window.Deactivated -= OnDeactivated;
        }
        _windows.Clear();
        _screen = null;
        ForceCursor = false;
        Cursor = null;
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LivePlayerScreen.CursorHidden):
                UpdateCursor();
                break;
            case nameof(LivePlayerScreen.ShowPanel):
                // O painel volta sempre a abrir com o foco em "Favoritos".
                var shown = _screen?.ShowPanel == true;
                if (shown != _panelShown && shown) _audioHadFocus = false;
                _panelShown = shown;
                UpdateFocus();
                break;
            case nameof(LivePlayerScreen.Failed):
            case nameof(LivePlayerScreen.AudioOptions):
                UpdateFocus();
                break;
        }
    }

    private void OnKeyUp(object sender, KeyEventArgs e) =>
        _screen?.OnKeyUp(e.Key == Key.System ? e.SystemKey : e.Key);

    private void OnDeactivated(object? sender, EventArgs e) => _screen?.OnDeactivated();

    private void UpdateCursor()
    {
        var hidden = _screen?.CursorHidden == true;
        ForceCursor = hidden;
        Cursor = hidden ? Cursors.None : null;
    }

    /// <summary>
    /// O painel abre com o foco em "Favoritos" e o erro com o foco em "Tentar de novo". Sem nenhum
    /// dos dois, o foco volta ao vídeo para as setas mudarem de canal.
    /// </summary>
    private void UpdateFocus()
    {
        // Depois da disposição: um botão que acabou de aparecer ainda não aceita o foco.
        Dispatcher.InvokeAsync(() =>
        {
            if (_screen is not { } screen) return;
            if (screen.Failed)
            {
                if (!RetryButton.IsKeyboardFocused) RetryButton.Focus();
            }
            else if (screen.ShowPanel)
            {
                // Escolher uma faixa refaz os botões do áudio e o foco perdia-se com eles.
                if (ChannelPanel.IsKeyboardFocusWithin) return;
                var selected = screen.AudioOptions.ToList().FindIndex(o => o.Selected);
                if (_audioHadFocus && screen.ShowAudio && selected >= 0 && ButtonAt(AudioList, selected) is { } audio)
                {
                    audio.Focus();
                }
                else
                {
                    FavoriteButton.Focus();
                }
            }
            else if (!IsKeyboardFocused)
            {
                Keyboard.Focus(this);
            }
        }, DispatcherPriority.Input);
    }

    private static Button? ButtonAt(ItemsControl list, int index)
    {
        if (list.ItemContainerGenerator.ContainerFromIndex(index) is not ContentPresenter presenter) return null;
        presenter.ApplyTemplate();
        return VisualTreeHelper.GetChildrenCount(presenter) > 0 ? VisualTreeHelper.GetChild(presenter, 0) as Button : null;
    }

    private void OnMouseMoved(object sender, MouseEventArgs e)
    {
        // O WPF repete o último movimento quando o que está por baixo do rato muda: só conta se mexeu.
        var position = e.GetPosition(this);
        if (_lastMouse == position) return;
        _lastMouse = position;
        _screen?.OnMouseMoved();
    }

    private void OnLeftDown(object sender, MouseButtonEventArgs e)
    {
        _leftDown = !Inside(e.OriginalSource as DependencyObject);
    }

    private void OnLeftUp(object sender, MouseButtonEventArgs e)
    {
        if (!_leftDown) return;
        _leftDown = false;
        if (Inside(e.OriginalSource as DependencyObject)) return;
        // O duplo clique muda o ecrã inteiro e abre e fecha o painel: fica como estava.
        _screen?.OnClick();
        e.Handled = true;
    }

    /// <summary>Um clique num painel ou num botão não conta como clique no vídeo.</summary>
    private bool Inside(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is ButtonBase || ReferenceEquals(element, ChannelPanel) || ReferenceEquals(element, FailurePanel)) return true;
            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }
        return false;
    }
}

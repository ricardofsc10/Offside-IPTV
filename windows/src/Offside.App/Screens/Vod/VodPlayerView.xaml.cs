using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Offside.App.Screens.Vod;

public partial class VodPlayerView : UserControl
{
    private VodPlayerScreen? _screen;
    private readonly List<Window> _windows = [];
    private Point? _lastMouse;
    private bool _leftDown;
    private bool _seeking;

    public VodPlayerView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Detach();
        _screen = DataContext as VodPlayerScreen;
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
        UpdateFocus(choicesChanged: true);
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
            case nameof(VodPlayerScreen.CursorHidden):
                UpdateCursor();
                break;
            case nameof(VodPlayerScreen.Choices):
                UpdateFocus(choicesChanged: true);
                break;
            case nameof(VodPlayerScreen.ShowPanel):
            case nameof(VodPlayerScreen.ShowNext):
            case nameof(VodPlayerScreen.Failed):
                UpdateFocus(choicesChanged: false);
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
    /// O erro dá o foco a "Tentar de novo", a contagem a "Ver agora" e o painel à opção escolhida.
    /// Sem nenhum, o foco volta ao vídeo para as setas saltarem.
    /// </summary>
    private void UpdateFocus(bool choicesChanged)
    {
        // Depois da disposição: um botão que acabou de aparecer ainda não aceita o foco.
        Dispatcher.InvokeAsync(() =>
        {
            if (_screen is not { } screen) return;
            if (screen.Failed)
            {
                if (!FailurePanel.IsKeyboardFocusWithin) RetryButton.Focus();
            }
            else if (screen.ShowNext)
            {
                if (!NextPanel.IsKeyboardFocusWithin) PlayNowButton.Focus();
            }
            else if (screen.ShowPanel)
            {
                // Mudar de separador ou escolher uma faixa refaz os botões: o foco vai para a opção ligada.
                if (!choicesChanged && OptionsPanel.IsKeyboardFocusWithin) return;
                if (screen.ShowEmpty) EmptyButton.Focus();
                else ButtonAt(ChoicesList, screen.FocusIndex)?.Focus();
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

    private void OnLeftDown(object sender, MouseButtonEventArgs e) =>
        _leftDown = !Inside(e.OriginalSource as DependencyObject);

    private void OnLeftUp(object sender, MouseButtonEventArgs e)
    {
        if (!_leftDown) return;
        _leftDown = false;
        if (Inside(e.OriginalSource as DependencyObject)) return;
        // O duplo clique muda o ecrã inteiro e pausa e continua: fica como estava.
        _screen?.OnClick();
        e.Handled = true;
    }

    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        if (IsButton(e.OriginalSource as DependencyObject)) return;
        _screen?.OnRightClick();
        e.Handled = true;
    }

    // ---- A barra do tempo ----

    private void OnSeekDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_screen == null) return;
        _seeking = SeekArea.CaptureMouse();
        Seek(e, apply: !_seeking);
    }

    private void OnSeekMove(object sender, MouseEventArgs e)
    {
        if (_seeking) Seek(e, apply: false);
    }

    private void OnSeekUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_seeking) return;
        _seeking = false;
        Seek(e, apply: true);
        SeekArea.ReleaseMouseCapture();
    }

    private void OnSeekLost(object sender, MouseEventArgs e) => _seeking = false;

    private void Seek(MouseEventArgs e, bool apply)
    {
        var width = SeekArea.ActualWidth;
        if (width <= 0) return;
        _screen?.SeekToFraction(e.GetPosition(SeekArea).X / width, apply);
    }

    /// <summary>Um clique num painel, num botão ou na barra do tempo não conta como clique no vídeo.</summary>
    private bool Inside(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is ButtonBase
                || ReferenceEquals(element, OptionsPanel)
                || ReferenceEquals(element, NextPanel)
                || ReferenceEquals(element, FailurePanel)
                || ReferenceEquals(element, SeekArea))
            {
                return true;
            }
            element = ParentOf(element);
        }
        return false;
    }

    private static bool IsButton(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is ButtonBase) return true;
            element = ParentOf(element);
        }
        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject element) =>
        element is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(element)
            : LogicalTreeHelper.GetParent(element);
}

using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Offside.App.Player;
using Offside.App.Ui;
using Offside.App.Win32;
using Offside.Core.Text;

namespace Offside.App;

/// <summary>
/// A janela da app. Mostra o ecrã de cima da navegação e, no player, o vídeo com os controlos
/// numa janela transparente por cima. Trata das teclas comuns: Esc, F11 e o botão "anterior" do rato.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppModel _model;
    private readonly OverlayWindow _overlay;
    private readonly ContentControl _overlayHost = new() { Focusable = false, IsTabStop = false };
    private readonly Border _overlayToast;
    private readonly TextBlock _overlayToastText;
    private WindowState _stateBeforeFullScreen = WindowState.Normal;
    private bool _fullScreen;
    private bool _minimized;

    public MainWindow(AppModel model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        FlowDirection = Strings.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        _overlayToastText = new TextBlock { Style = (Style)FindResource("Title") };
        _overlayToast = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 48),
            Background = (Brush)FindResource("Bar2"),
            Padding = new Thickness(20, 10, 20, 10),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = _overlayToastText,
        };
        var overlayRoot = new Grid();
        overlayRoot.Children.Add(_overlayHost);
        overlayRoot.Children.Add(_overlayToast);
        _overlay = new OverlayWindow(this) { Content = overlayRoot };
        _overlay.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && !InsideControl(e.OriginalSource as DependencyObject))
            {
                ToggleFullScreen();
                e.Handled = true;
            }
        };
        _overlay.MouseUp += OnMouseButton;
        _overlay.MouseWheel += OnWheel;

        PreviewKeyDown += OnKey;
        MouseUp += OnMouseButton;
        MouseWheel += OnWheel;
        StateChanged += OnStateChanged;
        Closing += OnClosing;
        GameDetector.Changed += OnGameModeChanged;
        SourceInitialized += (_, _) =>
        {
            GameDetector.Start(Dispatcher);
            App.Services.Mpv = new MpvHost(Video, Dispatcher, () => _model.Settings);
        };

        model.Navigator.CurrentChanged += ShowCurrent;
        model.PropertyChanged += OnModelChanged;
        model.ExitRequested += Close;
        model.FullScreenRequested += ToggleFullScreen;
    }

    public bool IsFullScreen => _fullScreen;

    private void ShowCurrent()
    {
        var screen = _model.Navigator.Current;
        if (screen?.ShowsVideo == true)
        {
            ScreenHost.Content = null;
            ShowVideo(true);
            _overlayHost.Content = screen;
            _overlay.FlowDirection = FlowDirection;
            if (!_minimized) _overlay.ShowOver();
            // As teclas vão para a janela sobreposta, que as passa a esta.
            _overlay.Activate();
            SetPriority(PlayingPriority);
        }
        else
        {
            _overlayHost.Content = null;
            _overlay.Hide();
            ShowVideo(false);
            // Um ContentControl novo por ecrã: com o mesmo DataTemplate (Filmes e depois Séries, ou a
            // mesma secção aberta de novo pelo cabeçalho), o WPF reaproveitava a vista anterior sem
            // Loaded, e ela continuava ligada ao ecrã já fechado.
            ScreenHost.Content = screen == null ? null : new ContentControl { Content = screen, Focusable = false, IsTabStop = false };
            Activate();
            SleepBlocker.Set(false);
            DisplayModes.Restore();
            SetPriority(ProcessPriorityClass.Normal);
        }
    }

    private void ShowVideo(bool shown)
    {
        Video.Width = shown ? double.NaN : 0;
        Video.Height = shown ? double.NaN : 0;
        Video.HorizontalAlignment = shown ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        Video.VerticalAlignment = shown ? VerticalAlignment.Stretch : VerticalAlignment.Top;
    }

    /// <summary>
    /// Durante o vídeo, a app passa à frente do que corre por trás, para não perder imagens. Com um
    /// jogo aberto fica ao lado dele: o processador é do jogo, e o vídeo precisa de muito pouco.
    /// </summary>
    private static ProcessPriorityClass PlayingPriority =>
        GameDetector.Active ? ProcessPriorityClass.Normal : ProcessPriorityClass.AboveNormal;

    private void OnGameModeChanged()
    {
        if (_model.Navigator.Current?.ShowsVideo == true) SetPriority(PlayingPriority);
    }

    private static void SetPriority(ProcessPriorityClass priority)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            if (process.PriorityClass != priority) process.PriorityClass = priority;
        }
        catch (Win32Exception)
        {
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppModel.Toast)) return;
        var text = _model.Toast;
        var visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        ToastText.Text = text;
        ToastBox.Visibility = visibility;
        _overlayToastText.Text = text;
        _overlayToast.Visibility = visibility;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.F11 || (key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Alt))
        {
            ToggleFullScreen();
            e.Handled = true;
            return;
        }
        // Com um menu do botão direito aberto, as teclas (Esc incluído) são do menu.
        if (Keyboard.FocusedElement is MenuItem or System.Windows.Controls.ContextMenu) return;
        var typing = Keyboard.FocusedElement is TextBox or PasswordBox;
        if (key == Key.Escape || key == Key.BrowserBack || (key == Key.Back && !typing))
        {
            // Em ecrã inteiro fora do player, Esc sai primeiro do ecrã inteiro, como num browser.
            if (key == Key.Escape && _fullScreen && _model.Navigator.Current?.ShowsVideo != true)
            {
                ToggleFullScreen();
            }
            else
            {
                _model.Back();
            }
            e.Handled = true;
            return;
        }
        if (_model.Navigator.Current?.OnKey(e) == true) e.Handled = true;
    }

    private void OnMouseButton(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1)
        {
            _model.Back();
            e.Handled = true;
        }
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        if (_model.Navigator.Current?.OnWheel(e.Delta) == true) e.Handled = true;
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        var minimized = WindowState == WindowState.Minimized;
        if (minimized == _minimized) return;
        _minimized = minimized;
        if (minimized)
        {
            _overlay.Hide();
            SleepBlocker.Set(false);
            DisplayModes.Restore();
            _model.Navigator.Current?.OnMinimized();
        }
        else
        {
            _model.Navigator.Current?.OnRestored();
            if (_model.Navigator.Current?.ShowsVideo == true) _overlay.ShowOver();
        }
    }

    public void ToggleFullScreen()
    {
        if (_fullScreen)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _stateBeforeFullScreen;
            _fullScreen = false;
        }
        else
        {
            _stateBeforeFullScreen = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
            // Normal primeiro: maximizar já maximizado não cobriria a barra de tarefas.
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            _fullScreen = true;
        }
        _model.IsFullScreen = _fullScreen;
        _overlay.Follow();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        GameDetector.Stop();
        GameDetector.Changed -= OnGameModeChanged;
        _model.Shutdown();
        // O mpv fecha antes da janela onde desenha (o wid).
        App.Services.Mpv?.Dispose();
        _overlay.Close();
        SleepBlocker.Set(false);
        DisplayModes.Restore();
    }

    /// <summary>Um duplo clique num botão ou numa lista do player não muda o ecrã inteiro.</summary>
    private static bool InsideControl(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is System.Windows.Controls.Primitives.ButtonBase or ListBoxItem or System.Windows.Controls.Primitives.ScrollBar or Slider) return true;
            // Uma área clicável que não é um controlo, como a barra de progresso dos filmes, marca-se com Tag="control".
            if (element is FrameworkElement { Tag: "control" }) return true;
            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }
        return false;
    }
}

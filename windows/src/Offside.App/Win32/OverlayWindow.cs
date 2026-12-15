using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Offside.App.Win32;

/// <summary>
/// Os controlos do player por cima do vídeo. O WPF não desenha por cima de uma janela nativa (o
/// vídeo do mpv), por isso esta janela transparente acompanha a janela principal, por cima dela.
/// O fundo quase invisível apanha o rato, para os cliques e a roda chegarem à app.
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly Window _owner;
    private bool _ownerClosing;

    public OverlayWindow(Window owner)
    {
        _owner = owner;
        // O WPF lança uma exceção se a dona ainda não tiver HWND, e a principal cria esta janela no construtor.
        if (new WindowInteropHelper(owner).Handle != IntPtr.Zero) Owner = owner;
        else owner.SourceInitialized += (_, _) => Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Focusable = true;
        FlowDirection = owner.FlowDirection;

        owner.LocationChanged += (_, _) => Follow();
        owner.SizeChanged += (_, _) => Follow();
        owner.StateChanged += (_, _) => Follow();
        owner.Closing += (_, _) => _ownerClosing = true;
        // As teclas carregadas aqui são tratadas pela janela principal. Uma cópia do evento não traz o
        // SystemKey, por isso as teclas com Alt (Alt+Enter) vão já com a tecla verdadeira.
        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            var args = new System.Windows.Input.KeyEventArgs(e.KeyboardDevice, e.InputSource, e.Timestamp, key)
            {
                RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
            };
            _owner.RaiseEvent(args);
            e.Handled = args.Handled;
        };
    }

    /// <summary>
    /// Alt+F4 com o player aberto fechava só esta janela: o vídeo continuava sem controlos e o
    /// próximo Show rebentava. Fecha antes a janela principal, que fecha esta.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_ownerClosing || e.Cancel) return;
        e.Cancel = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (!_ownerClosing) _owner.Close();
        });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        style = (style | Native.WS_EX_TOOLWINDOW) & ~(long)Native.WS_EX_APPWINDOW;
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(style));
    }

    /// <summary>Ocupa exatamente a área de conteúdo da janela principal.</summary>
    public void Follow()
    {
        if (!IsVisible) return;
        if (_owner.WindowState == WindowState.Minimized)
        {
            Hide();
            return;
        }
        if (_owner.Content is not FrameworkElement content || PresentationSource.FromVisual(content) == null) return;
        var topLeft = content.PointToScreen(new Point(0, 0));
        var bottomRight = content.PointToScreen(new Point(content.ActualWidth, content.ActualHeight));
        var source = PresentationSource.FromVisual(_owner);
        var transform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var a = transform.Transform(topLeft);
        var b = transform.Transform(bottomRight);
        Left = Math.Min(a.X, b.X);
        Top = Math.Min(a.Y, b.Y);
        Width = Math.Abs(b.X - a.X);
        Height = Math.Abs(b.Y - a.Y);
    }

    public void ShowOver()
    {
        if (!IsVisible) Show();
        Follow();
    }
}

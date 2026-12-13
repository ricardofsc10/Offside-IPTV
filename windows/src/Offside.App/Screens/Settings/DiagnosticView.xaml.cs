using System.ComponentModel;
using System.Windows.Controls;
using Offside.App.Screens.Vod;

namespace Offside.App.Screens.Settings;

public partial class DiagnosticView : UserControl
{
    private DiagnosticScreen? _screen;

    public DiagnosticView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Attach(DataContext as DiagnosticScreen);
            ListFocus.Later(this, FocusFirst);
        };
        Unloaded += (_, _) => Attach(null);
    }

    private void Attach(DiagnosticScreen? screen)
    {
        if (ReferenceEquals(screen, _screen)) return;
        if (_screen != null) _screen.PropertyChanged -= OnScreenChanged;
        _screen = screen;
        if (_screen != null) _screen.PropertyChanged += OnScreenChanged;
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiagnosticScreen.IsReady) && EmailChoice.IsKeyboardFocused) ListFocus.Later(this, FocusFirst);
    }

    /// <summary>"Abrir no email", que no PC é o caminho mais curto. Enquanto o relatório prepara, a escolha do QR.</summary>
    private void FocusFirst()
    {
        if (_screen is { IsReady: true }) EmailButton.Focus();
        else EmailChoice.Focus();
    }
}

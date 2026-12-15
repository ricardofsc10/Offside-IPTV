using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Offside.App.Screens.Vod;

namespace Offside.App.Screens.Settings;

public partial class SettingsView : UserControl
{
    private SettingsScreen? _screen;

    public SettingsView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Attach(DataContext as SettingsScreen);
            ListFocus.Later(this, RestoreFocus);
        };
        Unloaded += (_, _) =>
        {
            _screen?.ResetLanguage();
            Attach(null);
        };
    }

    private void Attach(SettingsScreen? screen)
    {
        if (ReferenceEquals(screen, _screen)) return;
        if (_screen != null) _screen.PropertyChanged -= OnScreenChanged;
        _screen = screen;
        if (_screen != null) _screen.PropertyChanged += OnScreenChanged;
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SettingsScreen.IsManaging):
            case nameof(SettingsScreen.ConfirmingRemove):
                ListFocus.Later(this, RestoreFocus);
                break;
        }
    }

    /// <summary>
    /// Nas ações de uma conta, o primeiro botão. Na lista, o item de onde se saiu (uma conta, o
    /// relatório, as categorias) ou o primeiro.
    /// </summary>
    private void RestoreFocus()
    {
        if (_screen is not { } screen) return;
        UpdateLayout();
        if (screen.IsManaging)
        {
            if (screen.ConfirmingRemove) CancelRemoveButton.Focus();
            else if (UseButton.IsVisible) UseButton.Focus();
            else EditButton.Focus();
            return;
        }
        var key = screen.FocusKey ?? "manage";
        var target = ListFocus.Find<FrameworkElement>(SettingsList, e => e.Tag as string == key && e.IsVisible && e.Focusable)
            ?? ListFocus.Find<FrameworkElement>(SettingsList, e => e.Tag as string == "manage");
        target?.Focus();
        target?.BringIntoView();
    }

    // ---- Língua ----

    private void OnLanguageKey(object sender, KeyEventArgs e)
    {
        if (_screen is not { } screen || e.Key is not (Key.Left or Key.Right)) return;
        // Em árabe a linha está espelhada, e a seta da direita aponta para trás.
        var rtl = FlowDirection == FlowDirection.RightToLeft;
        screen.StepLanguage(forward: (e.Key == Key.Right) != rtl);
        e.Handled = true;
    }

    private void OnLanguageLostFocus(object sender, KeyboardFocusChangedEventArgs e) => _screen?.ResetLanguage();

    private void OnLanguagePrevious(object sender, RoutedEventArgs e) => _screen?.StepLanguage(forward: false);

    private void OnLanguageNext(object sender, RoutedEventArgs e) => _screen?.StepLanguage(forward: true);
}

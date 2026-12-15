using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Offside.App.Screens.Vod;

namespace Offside.App.Screens.Settings;

public partial class ManageCategoriesView : UserControl
{
    private ManageCategoriesScreen? _screen;
    private bool _lineFocused;

    public ManageCategoriesView()
    {
        InitializeComponent();
        PreviewGotKeyboardFocus += (_, e) => _lineFocused = e.NewFocus is FrameworkElement { DataContext: CategoryLine };
        Loaded += (_, _) =>
        {
            Attach(DataContext as ManageCategoriesScreen);
            // O foco começa na aba escolhida.
            ListFocus.Later(this, () => SelectedTab().Focus());
        };
        Unloaded += (_, _) => Attach(null);
    }

    private void Attach(ManageCategoriesScreen? screen)
    {
        if (ReferenceEquals(screen, _screen)) return;
        if (_screen != null) _screen.PropertyChanged -= OnScreenChanged;
        _screen = screen;
        if (_screen != null) _screen.PropertyChanged += OnScreenChanged;
    }

    private RadioButton SelectedTab() => _screen?.Tab switch
    {
        CategoryTab.Movies => MoviesTab,
        CategoryTab.Series => SeriesTab,
        _ => ChannelsTab,
    };

    /// <summary>A lista foi refeita (outra categoria apareceu, a ordem mudou): o foco volta à mesma linha.</summary>
    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ManageCategoriesScreen.Listed) || !_lineFocused) return;
        ListFocus.Later(this, () =>
        {
            if (_screen is not { } screen) return;
            var listed = screen.Listed;
            var line = listed.FirstOrDefault(l => l.Id == screen.FocusLineId) ?? listed.FirstOrDefault();
            if (line != null) ListFocus.Focus(Lines, line);
            else SelectedTab().Focus();
        });
    }

    private void OnLineFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CategoryLine line } && _screen is { } screen) screen.FocusLineId = line.Id;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        // Enter vai logo para a primeira categoria encontrada. Para baixo, os botões.
        if (e.Key != Key.Enter || _screen is not { Listed.Count: > 0 } screen) return;
        ListFocus.Focus(Lines, screen.Listed[0]);
        e.Handled = true;
    }

    private void OnLineKey(object sender, KeyEventArgs e)
    {
        if (_screen is not { } screen || e.OriginalSource is not FrameworkElement { DataContext: CategoryLine line }) return;
        var listed = screen.Listed;
        var index = -1;
        for (var i = 0; i < listed.Count; i++)
        {
            if (ReferenceEquals(listed[i], line)) index = i;
        }
        if (index < 0) return;
        switch (e.Key)
        {
            case Key.Up:
                if (index > 0) ListFocus.Focus(Lines, listed[index - 1]);
                else ListFocus.MoveOut(FocusNavigationDirection.Up);
                break;
            case Key.Down:
                if (index < listed.Count - 1) ListFocus.Focus(Lines, listed[index + 1]);
                break;
            case Key.Home:
                ListFocus.Focus(Lines, listed[0]);
                break;
            case Key.End:
                ListFocus.Focus(Lines, listed[^1]);
                break;
            case Key.PageUp:
                ListFocus.Focus(Lines, listed[Math.Max(0, index - 8)]);
                break;
            case Key.PageDown:
                ListFocus.Focus(Lines, listed[Math.Min(listed.Count - 1, index + 8)]);
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}

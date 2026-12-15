using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Offside.Core.Library;
using Offside.Core.Text;

namespace Offside.App.Screens.Vod;

public partial class VodBrowseView : UserControl
{
    // A grelha tem tantas colunas quantas couberem com esta largura mínima.
    private const double MinCardWidth = 170;
    private const double CardGap = 14;
    private const double ScrollBarWidth = 10;
    // O foco tem de parar numa prateleira este tempo para a grelha mudar, como na TV.
    private static readonly TimeSpan ShelfFocusDelay = TimeSpan.FromMilliseconds(300);

    private readonly DispatcherTimer _shelfTimer = new() { Interval = ShelfFocusDelay };
    private VodBrowseScreen? _screen;
    private ShelfEntry? _focusedShelf;
    // Uma capa tinha o foco. Se a grelha mudar por baixo (um favorito tirado, a janela mais larga), volta a ela.
    private bool _posterFocused;
    private bool _shelfFocused;
    private bool _initialFocusDone;

    public VodBrowseView()
    {
        InitializeComponent();
        _shelfTimer.Tick += (_, _) =>
        {
            _shelfTimer.Stop();
            if (_screen is { IsMoving: false } screen && _focusedShelf is { } entry && ShelfList.IsKeyboardFocusWithin &&
                ListFocus.FocusedData<ShelfEntry>() == entry)
            {
                screen.Select(entry);
            }
        };
        PreviewGotKeyboardFocus += (_, e) =>
        {
            _posterFocused = e.NewFocus is FrameworkElement { DataContext: VodItem };
            _shelfFocused = e.NewFocus is FrameworkElement { DataContext: ShelfEntry };
        };
        Loaded += (_, _) =>
        {
            Attach(DataContext as VodBrowseScreen);
            ListFocus.Later(this, InitialFocus);
        };
        Unloaded += (_, _) =>
        {
            _shelfTimer.Stop();
            Attach(null);
        };
    }

    private void Attach(VodBrowseScreen? screen)
    {
        if (ReferenceEquals(screen, _screen)) return;
        if (_screen != null) _screen.PropertyChanged -= OnScreenChanged;
        _screen = screen;
        if (_screen == null) return;
        _screen.PropertyChanged += OnScreenChanged;
        // A grelha já foi medida antes de a vista ficar ligada ao ecrã, e esse SizeChanged perdeu-se.
        MeasureGrid();
    }

    /// <summary>Ao voltar do detalhe, a capa aberta. Na primeira visita, a prateleira escolhida.</summary>
    private void InitialFocus()
    {
        if (_screen is not { } screen || _initialFocusDone) return;
        if (screen.FocusItemId is { } id && IndexOf(id) >= 0)
        {
            _initialFocusDone = FocusGrid();
            return;
        }
        if (screen.SelectedEntry is { } entry) _initialFocusDone = ListFocus.Focus(ShelfList, entry);
    }

    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_screen is not { } screen) return;
        switch (e.PropertyName)
        {
            case nameof(VodBrowseScreen.Shelves):
                if (!_initialFocusDone) ListFocus.Later(this, InitialFocus);
                else if (screen.IsMoving) ListFocus.Later(this, FocusPicked);
                else if (_shelfFocused) ListFocus.Later(this, RefocusShelf);
                break;
            case nameof(VodBrowseScreen.Rows):
                if (!_initialFocusDone) ListFocus.Later(this, InitialFocus);
                else if (_posterFocused) ListFocus.Later(this, () => FocusGrid(fallbackToShelf: true));
                break;
            case nameof(VodBrowseScreen.Loading):
                if (screen.Loading || !screen.FocusGridWhenLoaded) break;
                screen.FocusGridWhenLoaded = false;
                ListFocus.Later(this, () => FocusGrid());
                break;
        }
    }

    // ---- Prateleiras ----

    private void OnShelfFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ShelfEntry entry }) return;
        _focusedShelf = entry;
        _shelfTimer.Stop();
        if (_screen is { IsMoving: false } && !entry.IsSelected) _shelfTimer.Start();
    }

    private void OnShelfClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ShelfEntry entry } || _screen is not { } screen) return;
        if (screen.IsMoving)
        {
            if (entry.IsPicked) screen.Drop();
            return;
        }
        _shelfTimer.Stop();
        var keyboard = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        screen.Select(entry);
        if (entry.Shelf is VodShelf.Search)
        {
            ListFocus.Later(this, () => SearchBox.Focus());
            return;
        }
        // Com Enter, o foco passa para a grelha, como o OK na TV. Com o rato fica onde está.
        if (keyboard) FocusGridSoon();
    }

    private void FocusGridSoon()
    {
        if (_screen is not { } screen) return;
        if (screen.Loading) screen.FocusGridWhenLoaded = true;
        else ListFocus.Later(this, () => FocusGrid());
    }

    private void OnShelfKey(object sender, KeyEventArgs e)
    {
        if (_screen is not { } screen || e.OriginalSource is not FrameworkElement { DataContext: ShelfEntry entry }) return;
        var rtl = FlowDirection == FlowDirection.RightToLeft;
        if (screen.IsMoving)
        {
            switch (e.Key)
            {
                case Key.Up or Key.Down:
                    if (screen.MovePicked(up: e.Key == Key.Up)) ListFocus.Later(this, FocusPicked);
                    e.Handled = true;
                    break;
                case Key.Left or Key.Right or Key.Tab or Key.Home or Key.End or Key.PageUp or Key.PageDown:
                    // Enquanto se move, o foco não sai da categoria.
                    e.Handled = true;
                    break;
            }
            return;
        }
        var shelves = screen.Shelves;
        var index = shelves.IndexOf(entry);
        switch (e.Key)
        {
            case Key.Up:
                if (index > 0) ListFocus.Focus(ShelfList, shelves[index - 1]);
                else ListFocus.MoveOut(FocusNavigationDirection.Up);
                e.Handled = true;
                break;
            case Key.Down:
                if (index >= 0 && index < shelves.Count - 1) ListFocus.Focus(ShelfList, shelves[index + 1]);
                e.Handled = true;
                break;
            case Key.Home when shelves.Count > 0:
                ListFocus.Focus(ShelfList, shelves[0]);
                e.Handled = true;
                break;
            case Key.End when shelves.Count > 0:
                ListFocus.Focus(ShelfList, shelves[^1]);
                e.Handled = true;
                break;
            case Key.Right when !rtl:
            case Key.Left when rtl:
                // Para a direita, a grelha da prateleira com foco, mesmo antes de o tempo de espera acabar.
                _shelfTimer.Stop();
                screen.Select(entry);
                if (entry.Shelf is VodShelf.Search) SearchBox.Focus();
                else FocusGridSoon();
                e.Handled = true;
                break;
        }
    }

    private void OnShelfWheel(object sender, MouseWheelEventArgs e)
    {
        if (_screen is not { IsMoving: true } screen) return;
        if (screen.MovePicked(up: e.Delta > 0)) ListFocus.Later(this, FocusPicked);
        e.Handled = true;
    }

    /// <summary>Se o foco sair das prateleiras a meio de uma mudança de lugar, a categoria fica onde está.</summary>
    private void OnShelfFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (ShelfList.IsKeyboardFocusWithin || _screen is not { IsMoving: true }) return;
        // Ao mover, a linha sai e volta à lista e o foco perde-se por instantes: só conta se não voltar.
        Dispatcher.InvokeAsync(() =>
        {
            if (!ShelfList.IsKeyboardFocusWithin && _screen is { IsMoving: true } screen && IsLoaded) screen.Drop();
        }, DispatcherPriority.Background);
    }

    /// <summary>A lista de prateleiras foi refeita: o foco volta à mesma prateleira.</summary>
    private void RefocusShelf()
    {
        if (_screen is not { } screen) return;
        var key = _focusedShelf?.Key;
        var entry = screen.Shelves.FirstOrDefault(s => s.Key == key) ?? screen.SelectedEntry;
        if (entry != null) ListFocus.Focus(ShelfList, entry);
    }

    private void FocusPicked()
    {
        if (_screen?.PickedEntry is { } entry) ListFocus.Focus(ShelfList, entry);
    }

    private void OnShelfMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: ShelfEntry entry } element || _screen is not { } screen) return;
        if (entry.CategoryId == null || screen.IsMoving) return;
        OpenMenu(element, e, (Strings.Get("category_move"), () =>
        {
            _shelfTimer.Stop();
            screen.Pick(entry);
            ListFocus.Later(this, FocusPicked);
        }));
    }

    // ---- Pesquisa ----

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (_screen is not { } screen) return;
        if (e.Key is Key.Down or Key.Enter && screen.Items.Count > 0)
        {
            FocusGrid();
            e.Handled = true;
        }
    }

    // ---- Grelha ----

    private void OnGridSize(object sender, SizeChangedEventArgs e) => MeasureGrid();

    private void MeasureGrid()
    {
        if (_screen is not { } screen) return;
        var width = GridList.ActualWidth - ScrollBarWidth;
        if (width <= MinCardWidth) return;
        var columns = Math.Max(2, (int)((width + CardGap) / (MinCardWidth + CardGap)));
        var cell = width / columns;
        screen.SetLayout(columns, Math.Round((cell - CardGap) * 1.5));
    }

    private void OnPosterClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: VodItem item } && _screen is { } screen) screen.Open(item);
    }

    private void OnPosterFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: VodItem item } && _screen is { } screen) screen.FocusItemId = item.Id;
    }

    private void OnPosterMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: VodItem item } element || _screen is not { } screen) return;
        // Pelo teclado, a capa tinha o foco: se sair da lista, o foco passa para a primeira.
        var hadFocus = element.IsKeyboardFocused;
        var actions = new List<(string, Action)>
        {
            (Strings.Get(item.Favorite ? "favorite_remove" : "favorite_mark"), () =>
            {
                screen.FocusItemId = item.Id;
                _posterFocused = hadFocus;
                screen.ToggleFavorite(item);
            }),
        };
        if (screen.IsContinue)
        {
            actions.Add((Strings.Get("continue_remove"), () =>
            {
                screen.FocusItemId = item.Id;
                _posterFocused = hadFocus;
                screen.RemoveFromContinue(item);
            }));
        }
        OpenMenu(element, e, actions.ToArray());
    }

    private void OnGridKey(object sender, KeyEventArgs e)
    {
        if (_screen is not { } screen || e.OriginalSource is not FrameworkElement { DataContext: VodItem item }) return;
        var items = screen.Items;
        var count = items.Count;
        var columns = screen.Columns;
        var index = IndexOf(item.Id);
        if (index < 0 || count == 0) return;
        var rtl = FlowDirection == FlowDirection.RightToLeft;
        int target;
        switch (e.Key)
        {
            case Key.Left or Key.Right:
                var forward = (e.Key == Key.Right) != rtl;
                if (!forward && index % columns == 0)
                {
                    // Da primeira coluna, volta à prateleira escolhida e não à que estiver à mesma altura.
                    if (screen.SelectedEntry is { } entry) ListFocus.Focus(ShelfList, entry);
                    e.Handled = true;
                    return;
                }
                target = forward ? Math.Min(index + 1, count - 1) : index - 1;
                break;
            case Key.Up:
                if (index < columns)
                {
                    if (screen.IsSearch) SearchBox.Focus();
                    else ListFocus.MoveOut(FocusNavigationDirection.Up);
                    e.Handled = true;
                    return;
                }
                target = index - columns;
                break;
            case Key.Down:
                // Da penúltima linha, desce para a última capa se a de baixo não existir.
                if (index / columns == (count - 1) / columns)
                {
                    e.Handled = true;
                    return;
                }
                target = Math.Min(index + columns, count - 1);
                break;
            case Key.PageUp:
                target = Math.Max(index - columns * 3, index % columns);
                break;
            case Key.PageDown:
                target = Math.Min(index + columns * 3, count - 1);
                break;
            case Key.Home:
                target = 0;
                break;
            case Key.End:
                target = count - 1;
                break;
            default:
                return;
        }
        e.Handled = true;
        FocusItem(items[target]);
    }

    /// <summary>A capa com <see cref="VodBrowseScreen.FocusItemId"/>, a primeira se já não estiver, ou a prateleira se a grelha ficou vazia.</summary>
    private bool FocusGrid(bool fallbackToShelf = false)
    {
        if (_screen is not { } screen) return false;
        var items = screen.Items;
        if (items.Count == 0)
        {
            if (fallbackToShelf && screen.SelectedEntry is { } entry) return ListFocus.Focus(ShelfList, entry);
            return false;
        }
        var index = screen.FocusItemId is { } id ? IndexOf(id) : -1;
        return FocusItem(items[Math.Max(index, 0)]);
    }

    private bool FocusItem(VodItem item)
    {
        if (_screen is not { } screen) return false;
        var index = IndexOf(item.Id);
        var rows = screen.Rows;
        var row = index / Math.Max(1, screen.Columns);
        if (index < 0 || row >= rows.Count) return false;
        return ListFocus.Focus(GridList, rows[row], b => b.DataContext is VodItem shown && shown.Id == item.Id);
    }

    private int IndexOf(long id)
    {
        if (_screen is not { } screen) return -1;
        var items = screen.Items;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Id == id) return i;
        }
        return -1;
    }

    // ---- Menu do botão direito ----

    /// <summary>
    /// O menu da pressão longa da TV. Abre com o botão direito, a tecla de menu ou Shift+F10; pelo
    /// teclado aparece por baixo do item, com o rato onde se clicou.
    /// </summary>
    internal static void OpenMenu(FrameworkElement target, ContextMenuEventArgs e, params (string Text, Action Run)[] actions)
    {
        if (actions.Length == 0) return;
        var menu = new ContextMenu
        {
            PlacementTarget = target,
            Placement = e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint,
            FlowDirection = target.FlowDirection,
        };
        foreach (var (text, run) in actions)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}

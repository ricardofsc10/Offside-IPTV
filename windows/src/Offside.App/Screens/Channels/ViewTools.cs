using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace Offside.App.Screens.Channels;

/// <summary>Ajudas das vistas de canais e do início: procurar na árvore, o foco e os menus do botão direito.</summary>
internal static class ViewTools
{
    public static T? FindDescendant<T>(DependencyObject? root, Func<T, bool>? match = null) where T : DependencyObject
    {
        if (root is not (Visual or Visual3D)) return null;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found && (match == null || match(found))) return found;
            if (FindDescendant(child, match) is { } deeper) return deeper;
        }
        return null;
    }

    public static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null)
        {
            if (element is T found) return found;
            element = element is Visual or Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return null;
    }

    /// <summary>O botão de um item com esta chave, entre os que já estão desenhados.</summary>
    public static ButtonBase? FindKeyed(DependencyObject? root, string key) =>
        FindDescendant<ButtonBase>(root, b => b.DataContext is IKeyed keyed && keyed.Key == key && b.IsVisible);

    /// <summary>O foco do teclado está dentro de <paramref name="root"/>.</summary>
    public static bool HasFocusWithin(Visual root) =>
        Keyboard.FocusedElement is Visual focused && (ReferenceEquals(focused, root) || root.IsAncestorOf(focused));

    /// <summary>Um menu do botão direito está aberto e tem o foco: uma lista lida de novo não o pode roubar.</summary>
    public static bool MenuHasFocus() =>
        Keyboard.FocusedElement is DependencyObject focused && FindAncestor<ContextMenu>(focused) != null;

    /// <summary>A tecla de menu do teclado ou Shift+F10, as alternativas ao botão direito.</summary>
    public static bool IsMenuKey(KeyEventArgs e)
    {
        if (e.Key == Key.Apps) return true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        return key == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
    }

    /// <summary>
    /// O menu de um item (a pressão longa da TV). Aberto pelo teclado, aparece por baixo do item com
    /// a primeira opção marcada. Pelo rato, aparece onde se clicou.
    /// </summary>
    public static void OpenMenu(FrameworkElement target, bool fromKeyboard, params (string Header, Action Run)[] options)
    {
        if (options.Length == 0) return;
        var menu = new ContextMenu
        {
            PlacementTarget = target,
            Placement = fromKeyboard ? PlacementMode.Bottom : PlacementMode.MousePoint,
            FlowDirection = target.FlowDirection,
        };
        foreach (var (header, run) in options)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        if (fromKeyboard)
        {
            menu.Opened += (_, _) => menu.Dispatcher.InvokeAsync(() => { (menu.Items[0] as MenuItem)?.Focus(); }, DispatcherPriority.Input);
        }
        menu.IsOpen = true;
    }

    /// <summary>Corre depois de as listas desenharem os itens novos.</summary>
    public static void Later(DispatcherObject owner, Action action) =>
        owner.Dispatcher.InvokeAsync(action, DispatcherPriority.Loaded);

    /// <summary>
    /// ↑ e ↓ nas páginas com secções: o foco vai para o elemento mais perto nessa direção, mesmo fora
    /// da parte à vista (a lista desliza até ele) ou no cabeçalho. O ScrollViewer sozinho só deslizava.
    /// </summary>
    public static bool MoveFocusVertically(KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || Keyboard.Modifiers != ModifierKeys.None) return false;
        if (Keyboard.FocusedElement is not UIElement focused || focused is TextBox) return false;
        var direction = e.Key == Key.Up ? FocusNavigationDirection.Up : FocusNavigationDirection.Down;
        if (focused.PredictFocus(direction) is not UIElement next) return false;
        if (!next.Focus()) return false;
        (next as FrameworkElement)?.BringIntoView();
        return true;
    }
}

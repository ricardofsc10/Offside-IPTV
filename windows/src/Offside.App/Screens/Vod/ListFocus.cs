using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Offside.App.Screens.Vod;

/// <summary>
/// Foco nas listas virtualizadas. Os itens fora do ecrã ainda não existem, por isso primeiro desliza-se
/// até ao item e só depois se procura o botão dentro dele.
/// </summary>
internal static class ListFocus
{
    /// <summary>Mostra o item da lista e dá foco ao botão dele (o primeiro, ou o que <paramref name="match"/> escolher).</summary>
    public static bool Focus(ListBox list, object item, Func<FrameworkElement, bool>? match = null)
    {
        list.ScrollIntoView(item);
        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromItem(item) is not DependencyObject container) return false;
        var target = Find<ButtonBase>(container, b => b.IsVisible && b.Focusable && (match == null || match(b)));
        return target != null && target.Focus();
    }

    /// <summary>Dá foco ao primeiro elemento que aceite foco dentro de <paramref name="root"/>.</summary>
    public static bool FocusFirst(DependencyObject root)
    {
        var target = Find<UIElement>(root, e => e.Focusable && e.IsVisible && e.IsEnabled && e is ButtonBase or TextBox);
        return target != null && target.Focus();
    }

    /// <summary>O primeiro descendente do tipo pedido que cumpra a condição, em largura.</summary>
    public static T? Find<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is T match && predicate(match)) return match;
            if (node is not Visual) continue;
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return null;
    }

    /// <summary>O item de dados do elemento com foco, se for do tipo pedido.</summary>
    public static T? FocusedData<T>() where T : class =>
        (Keyboard.FocusedElement as FrameworkElement)?.DataContext as T;

    /// <summary>Corre depois de a lista desenhar os itens novos.</summary>
    public static void Later(DependencyObject owner, Action action) =>
        owner.Dispatcher.InvokeAsync(action, System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>As setas pelo Windows, para sair da lista para o que estiver ao lado.</summary>
    public static void MoveOut(FocusNavigationDirection direction)
    {
        if (Keyboard.FocusedElement is UIElement element) element.MoveFocus(new TraversalRequest(direction));
    }
}

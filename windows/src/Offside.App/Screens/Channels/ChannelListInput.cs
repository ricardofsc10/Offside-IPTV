using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Offside.App.Screens.Channels;

/// <summary>
/// O rato e o teclado de uma lista de canais (o ChannelList da TV): clique ou Enter abre o canal,
/// botão direito ou a tecla de menu abre o menu dos favoritos. Também diz que canal tem o foco ou
/// está debaixo do rato, para o painel do guia, e volta a pôr o foco num canal depois de a lista
/// ser lida de novo.
/// </summary>
internal sealed class ChannelListInput
{
    private readonly ListBox _list;
    private ListBoxItem? _pressed;
    private ChannelItem? _hovered;

    public ChannelListInput(ListBox list)
    {
        _list = list;
        list.PreviewMouseLeftButtonDown += (_, e) => _pressed = ContainerOf(e.OriginalSource);
        list.PreviewMouseLeftButtonUp += OnLeftUp;
        list.MouseUp += OnRightUp;
        // Antes da ListBox, que trata as setas e marcaria ↑ no primeiro canal como tratada.
        list.PreviewKeyDown += OnKeyDown;
        list.GotKeyboardFocus += (_, e) =>
        {
            if (ContainerOf(e.NewFocus)?.DataContext is ChannelItem item) Focused?.Invoke(item);
        };
        list.MouseMove += (_, e) =>
        {
            if (ContainerOf(e.OriginalSource)?.DataContext is not ChannelItem item || ReferenceEquals(item, _hovered)) return;
            _hovered = item;
            Hovered?.Invoke(item);
        };
        list.MouseLeave += (_, _) => _hovered = null;
    }

    public event Action<ChannelItem>? Opened;
    public event Action<ChannelItem>? Focused;
    public event Action<ChannelItem>? Hovered;

    /// <summary>O item, o elemento onde o menu aparece e se foi pelo teclado.</summary>
    public event Action<ChannelItem, FrameworkElement, bool>? MenuRequested;

    /// <summary>↑ no primeiro canal: para sair da lista, por exemplo para o campo de pesquisa.</summary>
    public event Action? UpFromTop;

    public IReadOnlyList<ChannelItem> Items => _list.ItemsSource as IReadOnlyList<ChannelItem> ?? [];

    /// <summary>
    /// Troca os canais da lista. Se o foco estava nela, volta ao mesmo canal. A posição da lista
    /// fica onde estava, para quem só usa o rato.
    /// </summary>
    public void Show(IReadOnlyList<ChannelItem>? items)
    {
        var focused = HasFocus() ? (Keyboard.FocusedElement as FrameworkElement)?.DataContext as ChannelItem : null;
        var scroller = ViewTools.FindDescendant<ScrollViewer>(_list);
        var offset = scroller?.VerticalOffset ?? 0;
        _hovered = null;
        _list.ItemsSource = items;
        if (items == null || items.Count == 0) return;
        ViewTools.Later(_list, () =>
        {
            if (!ReferenceEquals(_list.ItemsSource, items)) return;
            if (offset > 0) ViewTools.FindDescendant<ScrollViewer>(_list)?.ScrollToVerticalOffset(offset);
            if (focused != null) Focus(focused.Channel.StreamId);
        });
    }

    public bool HasFocus() => ViewTools.HasFocusWithin(_list);

    /// <summary>Dá foco ao canal pedido, ou ao primeiro se não estiver na lista. Desliza até ele.</summary>
    public bool Focus(long? streamId)
    {
        var items = Items;
        if (items.Count == 0) return false;
        var item = (streamId is { } id ? items.FirstOrDefault(i => i.Channel.StreamId == id) : null) ?? items[0];
        _list.SelectedItem = item;
        _list.ScrollIntoView(item);
        _list.UpdateLayout();
        return _list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container && container.Focus();
    }

    private ListBoxItem? ContainerOf(object? source)
    {
        var container = ViewTools.FindAncestor<ListBoxItem>(source as DependencyObject);
        return container != null && ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(container), _list) ? container : null;
    }

    private void OnLeftUp(object sender, MouseButtonEventArgs e)
    {
        var container = ContainerOf(e.OriginalSource);
        var pressed = _pressed;
        _pressed = null;
        if (container == null || !ReferenceEquals(container, pressed) || container.DataContext is not ChannelItem item) return;
        e.Handled = true;
        Opened?.Invoke(item);
    }

    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right) return;
        if (ContainerOf(e.OriginalSource) is not { DataContext: ChannelItem item } container) return;
        container.Focus();
        e.Handled = true;
        MenuRequested?.Invoke(item, container, false);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        var container = ContainerOf(Keyboard.FocusedElement);
        if (container?.DataContext is not ChannelItem item) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Opened?.Invoke(item);
        }
        else if (ViewTools.IsMenuKey(e))
        {
            e.Handled = true;
            MenuRequested?.Invoke(item, container, true);
        }
        else if (e.Key == Key.Up && UpFromTop != null && _list.ItemContainerGenerator.IndexFromContainer(container) == 0)
        {
            e.Handled = true;
            UpFromTop();
        }
    }
}

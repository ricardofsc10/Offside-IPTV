using System.Windows;
using System.Windows.Controls;

namespace Offside.App.Ui;

/// <summary>Uma barra das listas (o BarListItem da TV): título, texto por baixo e valor à direita.</summary>
public class BarItem : Button
{
    public static readonly DependencyProperty HeadlineProperty =
        DependencyProperty.Register(nameof(Headline), typeof(string), typeof(BarItem));

    public static readonly DependencyProperty SupportingProperty =
        DependencyProperty.Register(nameof(Supporting), typeof(string), typeof(BarItem));

    public static readonly DependencyProperty TrailingProperty =
        DependencyProperty.Register(nameof(Trailing), typeof(string), typeof(BarItem));

    public static readonly DependencyProperty IsSelectedProperty =
        DependencyProperty.Register(nameof(IsSelected), typeof(bool), typeof(BarItem));

    public string? Headline
    {
        get => (string?)GetValue(HeadlineProperty);
        set => SetValue(HeadlineProperty, value);
    }

    public string? Supporting
    {
        get => (string?)GetValue(SupportingProperty);
        set => SetValue(SupportingProperty, value);
    }

    public string? Trailing
    {
        get => (string?)GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }
}

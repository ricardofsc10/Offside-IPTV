using System.Windows;
using System.Windows.Media;

namespace Offside.App.Screens.Channels;

/// <summary>
/// A barra fina de progresso de um programa ou de um filme (o ProgressRail da TV). Desenha dois
/// retângulos, sem modelo de controlo, porque aparece em cada linha das listas.
/// </summary>
public sealed class Rail : FrameworkElement
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
        nameof(Fraction), typeof(double), typeof(Rail), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(Rail), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(Rail), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Fraction
    {
        get => (double)GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush? Track
    {
        get => (Brush?)GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;
        if (Track != null) drawing.DrawRectangle(Track, null, new Rect(0, 0, width, height));
        var fraction = double.IsNaN(Fraction) ? 0 : Math.Clamp(Fraction, 0, 1);
        // Da esquerda para a direita, ou ao contrário em árabe: o espelho do RTL já vem da janela.
        if (Fill != null && fraction > 0) drawing.DrawRectangle(Fill, null, new Rect(0, 0, width * fraction, height));
    }
}

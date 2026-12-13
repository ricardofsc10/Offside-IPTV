using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Offside.Core.Text;

namespace Offside.App.Ui;

/// <summary>
/// A barra do topo (o BroadcastHeader da TV). <see cref="Current"/> marca a secção onde se está;
/// um clique numa secção abre-a, por cima do início.
/// </summary>
public partial class Header : UserControl
{
    public static readonly DependencyProperty CurrentProperty = DependencyProperty.Register(
        nameof(Current), typeof(Section?), typeof(Header), new PropertyMetadata(null, (o, _) => ((Header)o).Build()));

    public static readonly DependencyProperty TrailingProperty = DependencyProperty.Register(
        nameof(Trailing), typeof(object), typeof(Header));

    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };

    public Header()
    {
        InitializeComponent();
        _clock.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            Build();
            Tick();
            _clock.Start();
        };
        Unloaded += (_, _) => _clock.Stop();
    }

    public Section? Current
    {
        get => (Section?)GetValue(CurrentProperty);
        set => SetValue(CurrentProperty, value);
    }

    /// <summary>Algo à direita das secções, antes do relógio, como o estado da sincronização.</summary>
    public object? Trailing
    {
        get => GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }

    /// <summary>Os botões das secções, para o início dar foco à última aberta.</summary>
    public Button? ButtonFor(Section section) =>
        Sections.Children.OfType<Button>().FirstOrDefault(b => b.Tag is Section s && s == section);

    private void Build()
    {
        Sections.Children.Clear();
        foreach (var section in Enum.GetValues<Section>())
        {
            var button = new Button
            {
                Content = Label(section).ToUpper(Strings.Culture),
                Tag = section,
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(18, 0, 18, 0),
                FontSize = 16,
            };
            if (section == Current)
            {
                button.Background = (System.Windows.Media.Brush)FindResource("Text");
                button.Foreground = (System.Windows.Media.Brush)FindResource("Ink");
            }
            button.Click += (_, _) => AppModel.Instance.OpenSection(section);
            Sections.Children.Add(button);
        }
    }

    private static string Label(Section section) => Strings.Get(section switch
    {
        Section.Channels => "tab_channels",
        Section.Movies => "tab_movies",
        Section.Series => "tab_series",
        _ => "tab_settings",
    });

    private void Tick() => Clock.Text = DateTime.Now.ToString("HH:mm", Strings.Culture);
}

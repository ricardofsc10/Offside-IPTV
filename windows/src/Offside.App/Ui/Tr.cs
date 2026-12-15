using System.Windows.Markup;
using Offside.Core.Text;

namespace Offside.App.Ui;

/// <summary>
/// Um texto traduzido no XAML: <c>Text="{ui:Tr sign_in}"</c>. Os nomes são os do strings.xml da
/// app Android. A língua só muda ao reiniciar, por isso o texto é lido uma vez.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class Tr(string name) : MarkupExtension
{
    public string Name { get; set; } = name;

    /// <summary>Em maiúsculas, para as etiquetas das secções.</summary>
    public bool Upper { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var text = Strings.Get(Name);
        return Upper ? text.ToUpper(Strings.Culture) : text;
    }
}

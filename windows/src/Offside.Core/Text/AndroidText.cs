using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Offside.Core.Text;

/// <summary>Um texto já lido: tal como está, e no formato de <see cref="string.Format(IFormatProvider, string, object[])"/>.</summary>
internal sealed record TextValue(string Raw, string Format);

/// <summary>Um ficheiro strings.xml da app Android, já pronto para .NET.</summary>
internal sealed class TextTable
{
    public Dictionary<string, TextValue> Strings { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, Dictionary<string, TextValue>> Plurals { get; } = new(StringComparer.Ordinal);

    public static TextTable Parse(Stream stream)
    {
        var table = new TextTable();
        var root = XDocument.Load(stream).Root;
        if (root == null) return table;
        foreach (var element in root.Elements())
        {
            var name = (string?)element.Attribute("name");
            if (string.IsNullOrEmpty(name)) continue;
            switch (element.Name.LocalName)
            {
                case "string":
                    table.Strings[name] = AndroidText.Value(element.Value);
                    break;
                case "plurals":
                    var items = new Dictionary<string, TextValue>(StringComparer.Ordinal);
                    foreach (var item in element.Elements("item"))
                    {
                        var quantity = (string?)item.Attribute("quantity");
                        if (!string.IsNullOrEmpty(quantity)) items[quantity] = AndroidText.Value(item.Value);
                    }
                    table.Plurals[name] = items;
                    break;
            }
        }
        return table;
    }
}

/// <summary>As regras dos textos dos recursos Android: escapes, aspas, espaços e <c>%1$s</c>.</summary>
internal static class AndroidText
{
    public static TextValue Value(string xmlText)
    {
        var raw = Unescape(xmlText);
        return new TextValue(raw, ToComposite(raw));
    }

    /// <summary>
    /// Como o aapt2: junta os espaços seguidos e corta os das pontas, menos entre aspas; tira as
    /// aspas; e trata <c>\'</c>, <c>\"</c>, <c>\n</c>, <c>\t</c>, <c>\uXXXX</c>, <c>\@</c> e <c>\?</c>.
    /// Os espaços vindos de escapes, como <c>\u0020</c>, ficam sempre.
    /// </summary>
    public static string Unescape(string text)
    {
        var sb = new StringBuilder(text.Length);
        var quoted = false;
        var kept = 0;
        var pendingSpace = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                var next = text[++i];
                char value;
                if (next == 'n') value = '\n';
                else if (next == 't') value = '\t';
                else if (next == 'u' && i + 4 < text.Length &&
                    int.TryParse(text.AsSpan(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                {
                    value = (char)code;
                    i += 4;
                }
                else value = next;
                AppendKept(value);
                continue;
            }
            if (c == '"')
            {
                quoted = !quoted;
                continue;
            }
            // Só os espaços ASCII: um espaço inseparável é de propósito e fica.
            if (!quoted && c is ' ' or '\t' or '\n' or '\r' or '\f' or '\v')
            {
                // Só conta se vier depois de texto e antes de mais texto.
                if (sb.Length > 0) pendingSpace = true;
                continue;
            }
            AppendKept(c);
        }
        return sb.ToString(0, kept);

        void AppendKept(char ch)
        {
            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }
            sb.Append(ch);
            kept = sb.Length;
        }
    }

    /// <summary>
    /// Passa <c>%1$s</c>, <c>%2$d</c>, <c>%s</c>, <c>%d</c> e <c>%.1f</c> para <c>{0}</c>, <c>{1}</c>, …,
    /// <c>%%</c> para <c>%</c>, e protege as chavetas.
    /// </summary>
    public static string ToComposite(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        var next = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '{' || c == '}')
            {
                sb.Append(c).Append(c);
                continue;
            }
            if (c != '%' || i + 1 >= text.Length)
            {
                sb.Append(c);
                continue;
            }
            if (text[i + 1] == '%')
            {
                sb.Append('%');
                i++;
                continue;
            }
            // %[n$][flags][largura][.precisão]conversão
            var j = i + 1;
            var digitsStart = j;
            while (j < text.Length && char.IsAsciiDigit(text[j])) j++;
            int? position = null;
            if (j < text.Length && text[j] == '$' && j > digitsStart)
            {
                position = int.Parse(text.AsSpan(digitsStart, j - digitsStart), CultureInfo.InvariantCulture) - 1;
                j++;
            }
            else
            {
                j = i + 1;
            }
            while (j < text.Length && "-#+ 0,(".Contains(text[j])) j++;
            while (j < text.Length && char.IsAsciiDigit(text[j])) j++;
            int? precision = null;
            if (j < text.Length && text[j] == '.')
            {
                var precisionStart = ++j;
                while (j < text.Length && char.IsAsciiDigit(text[j])) j++;
                if (j > precisionStart) precision = int.Parse(text.AsSpan(precisionStart, j - precisionStart), CultureInfo.InvariantCulture);
            }
            if (j >= text.Length || text[j] is not ('s' or 'S' or 'd' or 'f'))
            {
                // Não é um formato que a app use: fica como está.
                sb.Append(c);
                continue;
            }
            var conversion = text[j];
            var index = position ?? next++;
            sb.Append('{').Append(index.ToString(CultureInfo.InvariantCulture));
            if (conversion == 'f') sb.Append(":F").Append((precision ?? 6).ToString(CultureInfo.InvariantCulture));
            sb.Append('}');
            i = j;
        }
        return sb.ToString();
    }
}

/// <summary>As categorias de plural do CLDR para números inteiros, nas línguas da app.</summary>
internal static class PluralRules
{
    public static string Category(string language, int n)
    {
        switch (language)
        {
            case "ar":
                var mod = Math.Abs(n % 100);
                if (n == 0) return "zero";
                if (n == 1) return "one";
                if (n == 2) return "two";
                if (mod is >= 3 and <= 10) return "few";
                if (mod is >= 11 and <= 99) return "many";
                return "other";
            default:
                // Inglês e português (de Portugal): só "one" para 1.
                return n == 1 ? "one" : "other";
        }
    }
}

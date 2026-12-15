using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Offside.App.Ui;

/// <summary>Verdadeiro, texto não vazio, lista não vazia ou objeto não nulo: visível. <c>ConverterParameter=not</c> inverte.</summary>
public sealed class VisibleIf : IValueConverter
{
    public static readonly VisibleIf Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var shown = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            ICollection c => c.Count > 0,
            IEnumerable e => e.GetEnumerator().MoveNext(),
            int i => i != 0,
            _ => true,
        };
        if (parameter as string == "not") shown = !shown;
        return shown ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class Not : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>Um link M3U traz a password depois do "?": quem está ao lado não precisa de a ver.</summary>
public sealed class MaskLink : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string ?? "";
        var at = text.IndexOf('?');
        return at < 0 ? text : text[..at] + "?…";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Em maiúsculas, na língua da app.</summary>
public sealed class Upper : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value as string)?.ToUpper(Offside.Core.Text.Strings.Culture) ?? "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

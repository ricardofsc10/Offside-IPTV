using System.Globalization;

namespace Offside.Core.Text;

public static class VodFormat
{
    /// <summary>Por exemplo "1 h 35 min", "2 h" ou "45 min".</summary>
    public static string FormatDuration(int seconds)
    {
        var hours = seconds / 3600;
        var minutes = seconds % 3600 / 60;
        if (hours > 0 && minutes > 0) return Inv($"{hours} h {minutes} min");
        if (hours > 0) return Inv($"{hours} h");
        return Inv($"{minutes} min");
    }

    /// <summary>Por exemplo "1:05:09" ou "12:34".</summary>
    public static string FormatClock(long ms)
    {
        var total = ms / 1000;
        var hours = total / 3600;
        var minutes = total % 3600 / 60;
        var seconds = total % 60;
        return hours > 0 ? Inv($"{hours}:{minutes:00}:{seconds:00}") : Inv($"{minutes}:{seconds:00}");
    }

    /// <summary>"Temporada 2", ou "Extras" para a temporada zero.</summary>
    public static string SeasonLabel(int season, Func<int, string> numbered, Func<string> extras) =>
        season > 0 ? numbered(season) : extras();

    /// <summary>Com os textos da app.</summary>
    public static string SeasonLabel(int season) =>
        SeasonLabel(season, n => Strings.Get("season_n", n), () => Strings.Get("extras"));

    /// <summary>Por exemplo "3. O regresso", ou "Episódio 3" sem título.</summary>
    public static string EpisodeTitle(int? number, string? title, Func<string, string> numbered, Func<string> plain)
    {
        var name = string.IsNullOrWhiteSpace(title) ? null : title;
        if (number != null && name != null) return Inv($"{number}. {name}");
        if (name != null) return name;
        if (number != null) return numbered(number.Value.ToString(CultureInfo.InvariantCulture));
        return plain();
    }

    /// <summary>Com os textos da app.</summary>
    public static string EpisodeTitle(int? number, string? title) =>
        EpisodeTitle(number, title, n => Strings.Get("episode_n", n), () => Strings.Get("episode"));

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

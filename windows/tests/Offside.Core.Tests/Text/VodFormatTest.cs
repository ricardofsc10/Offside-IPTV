using Offside.Core.Text;

namespace Offside.Core.Tests.Text;

public class VodFormatTest
{
    [Fact]
    public void FormatsDurations()
    {
        Assert.Equal("45 min", VodFormat.FormatDuration(2_700));
        Assert.Equal("1 h 35 min", VodFormat.FormatDuration(5_700));
        Assert.Equal("2 h", VodFormat.FormatDuration(7_200));
    }

    [Fact]
    public void FormatsPositions()
    {
        Assert.Equal("0:05", VodFormat.FormatClock(5_000));
        Assert.Equal("12:34", VodFormat.FormatClock(754_000));
        Assert.Equal("1:05:09", VodFormat.FormatClock(3_909_000));
    }

    // Os textos vêm dos recursos na app. Aqui passam-se os portugueses.
    private static string Title(int? number, string? title) =>
        VodFormat.EpisodeTitle(number, title, n => $"Episódio {n}", () => "Episódio");

    private static string Season(int n) => VodFormat.SeasonLabel(n, s => $"Temporada {s}", () => "Extras");

    [Fact]
    public void EpisodeTitleWithAndWithoutNumberOrName()
    {
        Assert.Equal("3. O regresso", Title(3, "O regresso"));
        Assert.Equal("O regresso", Title(null, "O regresso"));
        Assert.Equal("Episódio 3", Title(3, " "));
        Assert.Equal("Episódio", Title(null, null));
    }

    [Fact]
    public void SeasonZeroIsExtras()
    {
        Assert.Equal("Temporada 2", Season(2));
        Assert.Equal("Extras", Season(0));
    }
}

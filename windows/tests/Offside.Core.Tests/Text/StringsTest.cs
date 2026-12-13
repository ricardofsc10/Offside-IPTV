using System.Xml.Linq;
using Offside.Core.Text;

namespace Offside.Core.Tests.Text;

// Strings guarda a língua num sítio só: os testes que a mudam ficam todos nesta classe.
public class StringsTest
{
    [Theory]
    [InlineData("%1$s of %2$s", "{0} of {1}")]
    [InlineData("%2$d then %1$s", "{1} then {0}")]
    [InlineData("%d channels", "{0} channels")]
    [InlineData("%s and %s", "{0} and {1}")]
    [InlineData("100%% done", "100% done")]
    [InlineData("{braces}", "{{braces}}")]
    [InlineData("%.1f s", "{0:F1} s")]
    [InlineData("50% off", "50% off")]
    [InlineData("ends with %", "ends with %")]
    public void ConvertsAndroidFormatsToDotNet(string android, string expected)
    {
        Assert.Equal(expected, AndroidText.ToComposite(android));
    }

    [Theory]
    [InlineData(@"The account isn\'t active", "The account isn't active")]
    [InlineData(@"with status \""%1$s\""", "with status \"%1$s\"")]
    [InlineData(@"\u0020· account in use", " · account in use")]
    [InlineData(@"line\nbreak\ttab", "line\nbreak\ttab")]
    [InlineData(@"\@home \?", "@home ?")]
    [InlineData("  spaced \n   out  ", "spaced out")]
    [InlineData(@"""  quoted  """, "  quoted  ")]
    [InlineData(@"back\\slash", @"back\slash")]
    public void UnescapesAndroidText(string android, string expected)
    {
        Assert.Equal(expected, AndroidText.Unescape(android));
    }

    [Theory]
    [InlineData("en", 1, "one")]
    [InlineData("en", 0, "other")]
    [InlineData("en", 2, "other")]
    [InlineData("pt", 1, "one")]
    [InlineData("pt", 0, "other")]
    [InlineData("pt", 21, "other")]
    [InlineData("ar", 0, "zero")]
    [InlineData("ar", 1, "one")]
    [InlineData("ar", 2, "two")]
    [InlineData("ar", 3, "few")]
    [InlineData("ar", 10, "few")]
    [InlineData("ar", 11, "many")]
    [InlineData("ar", 99, "many")]
    [InlineData("ar", 100, "other")]
    [InlineData("ar", 102, "other")]
    [InlineData("ar", 103, "few")]
    [InlineData("ar", 111, "many")]
    public void PicksThePluralCategory(string language, int count, string category)
    {
        Assert.Equal(category, PluralRules.Category(language, count));
    }

    [Fact]
    public void EnglishTextsAreFormattedLikeOnAndroid()
    {
        Strings.Initialize("en");
        Assert.Equal("en", Strings.Language);
        Assert.False(Strings.IsRightToLeft);
        Assert.Equal("The account isn't active (status: x).", Strings.Get("err_inactive", "x"));
        Assert.Equal("with status \"a\"", Strings.Get("status_other", "a"));
        Assert.Equal(" · account in use", Strings.Get("account_in_use_suffix"));
        Assert.Equal("Season 2", Strings.Get("season_n", 2));
        // Sem argumentos o texto fica como está, como no getString do Android.
        Assert.Equal("Season %1$d", Strings.Get("season_n"));
        Assert.Equal("1 channel", Strings.Plural("channels_count", 1));
        Assert.Equal("5 channels", Strings.Plural("channels_count", 5));
        Assert.Equal("no_such_text", Strings.Get("no_such_text"));
        Assert.Equal("no_such_plural", Strings.Plural("no_such_plural", 2));
    }

    [Fact]
    public void PortugueseUsesPortugalAndFallsBackToEnglish()
    {
        Strings.Initialize("pt-PT");
        Assert.Equal("pt", Strings.Language);
        Assert.Equal("pt-PT", Strings.Culture.Name);
        Assert.Equal("1 canal", Strings.Plural("channels_count", 1));
        Assert.Equal("2 canais", Strings.Plural("channels_count", 2));
        Assert.Equal("Temporada 2", Strings.Get("season_n", 2));
        // Só existe em inglês: não se traduz.
        Assert.Equal("Offside IPTV 1.0", Strings.Get("app_version", "1.0"));

        Strings.Initialize("pt");
        Assert.Equal("pt-PT", Strings.Culture.Name);
    }

    [Fact]
    public void ArabicIsRightToLeftWithAllPluralForms()
    {
        Strings.Initialize("ar");
        Assert.True(Strings.IsRightToLeft);
        Assert.Equal("لا قنوات", Strings.Plural("channels_count", 0));
        Assert.Equal("قناة واحدة", Strings.Plural("channels_count", 1));
        Assert.Equal("قناتان", Strings.Plural("channels_count", 2));
        Assert.Equal("3 قنوات", Strings.Plural("channels_count", 3));
        Assert.Equal("11 قناة", Strings.Plural("channels_count", 11));
        Assert.Equal("100 قناة", Strings.Plural("channels_count", 100));
    }

    [Fact]
    public void LanguageWithoutTranslationIsEnglish()
    {
        Strings.Initialize("fr-FR");
        Assert.Equal("en", Strings.Language);
        Assert.Equal("Season 2", Strings.Get("season_n", 2));
    }

    [Fact]
    public void AvailableLanguagesComeFromTheResources()
    {
        Assert.Equal("en", Strings.Available[0]);
        Assert.Contains("pt-PT", Strings.Available);
        Assert.Contains("ar", Strings.Available);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pt")]
    [InlineData("ar")]
    public void WindowsTextsReplaceTheAndroidOnes(string language)
    {
        using var stream = typeof(Strings).Assembly.GetManifestResourceStream($"strings.windows.{language}.xml");
        if (stream == null) return;
        var table = TextTable.Parse(stream);

        Strings.Initialize(language);
        foreach (var (name, value) in table.Strings)
        {
            Assert.Equal(value.Raw, Strings.Get(name));
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pt")]
    [InlineData("ar")]
    public void EveryEnglishKeyExistsAfterLoading(string language)
    {
        using var stream = typeof(Strings).Assembly.GetManifestResourceStream("strings.android.en.xml");
        Assert.NotNull(stream);
        var root = XDocument.Load(stream).Root!;
        var strings = root.Elements("string").Select(e => (string)e.Attribute("name")!).ToList();
        var plurals = root.Elements("plurals").Select(e => (string)e.Attribute("name")!).ToList();
        Assert.NotEmpty(strings);

        Strings.Initialize(language);
        foreach (var name in strings)
        {
            Assert.True(Strings.Contains(name), name);
            Assert.NotEqual(name, Strings.Get(name));
        }
        foreach (var name in plurals)
        {
            Assert.True(Strings.Contains(name), name);
            Assert.NotEqual(name, Strings.Plural(name, 2));
        }
    }
}

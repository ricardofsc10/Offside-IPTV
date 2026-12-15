using Offside.Core.Text;

namespace Offside.Core.Tests.Text;

public class LanguageChoicesTest
{
    private static readonly string[] Available = ["en", "ar", "pt-PT"];

    [Fact]
    public void LanguagesComeFromTheFoldersWithPortugueseFromPortugal()
    {
        Assert.Equal(Available, LanguageChoices.FromFolders("en,ar,pt"));
        Assert.Equal(new[] { "en", "pt-BR" }, LanguageChoices.FromFolders("en,pt-BR"));
    }

    [Fact]
    public void ChoiceFromOldVersionsStillWorks()
    {
        Assert.Equal("pt-PT", LanguageChoices.Stored("PORTUGUESE", Available));
        Assert.Equal("en", LanguageChoices.Stored("ENGLISH", Available));
        Assert.Null(LanguageChoices.Stored("AUTOMATIC", Available));
        Assert.Null(LanguageChoices.Stored(null, Available));
    }

    [Fact]
    public void LanguageThatNoLongerExistsGoesBackToAutomatic()
    {
        Assert.Equal("ar", LanguageChoices.Stored("ar", Available));
        Assert.Null(LanguageChoices.Stored("fr", Available));
    }

    [Fact]
    public void ArrowsGoThroughTheLanguagesBothWays()
    {
        Assert.Equal("en", LanguageChoices.Step(null, Available));
        Assert.Equal("ar", LanguageChoices.Step("en", Available));
        Assert.Equal("pt-PT", LanguageChoices.Step("ar", Available));
        Assert.Null(LanguageChoices.Step("pt-PT", Available));
        Assert.Equal("pt-PT", LanguageChoices.Step(null, Available, forward: false));
        Assert.Equal("en", LanguageChoices.Step("ar", Available, forward: false));
    }

    [Fact]
    public void LanguageNameInItself()
    {
        Assert.Equal("English", LanguageChoices.NativeName("en"));
        Assert.Equal("Português", LanguageChoices.NativeName("pt-PT"));
        Assert.Equal("العربية", LanguageChoices.NativeName("ar"));
    }
}

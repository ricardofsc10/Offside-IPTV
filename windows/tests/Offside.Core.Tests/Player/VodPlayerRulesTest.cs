using Offside.Core.Player;

namespace Offside.Core.Tests.Player;

public class VodPlayerRulesTest
{
    [Fact]
    public void JumpsGrowWhileTheKeyIsHeld()
    {
        Assert.Equal(10_000L, SeekSteps.StepMs(0));
        Assert.Equal(10_000L, SeekSteps.StepMs(4));
        Assert.Equal(30_000L, SeekSteps.StepMs(5));
        Assert.Equal(60_000L, SeekSteps.StepMs(15));
    }

    [Fact]
    public void JumpDoesNotGoPastTheStartOrTheEnd()
    {
        Assert.Equal(0L, SeekSteps.Target(fromMs: 5_000, deltaMs: -10_000, durationMs: 60_000));
        Assert.Equal(60_000L, SeekSteps.Target(fromMs: 55_000, deltaMs: 10_000, durationMs: 60_000));
        Assert.Equal(25_000L, SeekSteps.Target(fromMs: 15_000, deltaMs: 10_000, durationMs: 60_000));
        // Sem duração conhecida, só há limite no início.
        Assert.Equal(70_000L, SeekSteps.Target(fromMs: 60_000, deltaMs: 10_000, durationMs: null));
    }

    [Fact]
    public void UnsupportedFormatIsNotRetried()
    {
        var kind = VodFailurePolicy.Classify(new PlaybackError("DECODER", FormatUnsupported: true), hasNetwork: true);
        Assert.Equal(VodFailureKind.UnsupportedFormat, kind);
        Assert.False(VodFailurePolicy.ShouldRetry(kind));
    }

    [Fact]
    public void MalformedFileCountsAsUnavailableAndIsRetried()
    {
        var kind = VodFailurePolicy.Classify(new PlaybackError("DEMUX"), hasNetwork: true);
        Assert.Equal(VodFailureKind.Unavailable, kind);
        Assert.True(VodFailurePolicy.ShouldRetry(kind));
    }

    [Fact]
    public void NetworkErrorsAndRefusalsFollowTheLiveRule()
    {
        Assert.Equal(VodFailureKind.Refused, VodFailurePolicy.Classify(new PlaybackError("HTTP", 403), hasNetwork: true));
        Assert.Equal(VodFailureKind.Unavailable, VodFailurePolicy.Classify(new PlaybackError("HTTP", 404), hasNetwork: true));
        Assert.Equal(VodFailureKind.NoNetwork, VodFailurePolicy.Classify(new PlaybackError("HTTP", 404), hasNetwork: false));
        Assert.Equal(
            VodFailureKind.ServerUnreachable,
            VodFailurePolicy.Classify(new PlaybackError("CONNECT", ConnectionFailed: true), hasNetwork: true));
    }

    [Fact]
    public void SubtitleLanguageFromCodeAndName()
    {
        Assert.Equal(TrackLanguage.Portuguese, TrackLanguages.Of("pt", "Portuguese (European)"));
        Assert.Equal(TrackLanguage.Portuguese, TrackLanguages.Of("pt", null));
        Assert.Equal(TrackLanguage.Portuguese, TrackLanguages.Of(null, "European"));
        Assert.Equal(TrackLanguage.Brazilian, TrackLanguages.Of("pt", "Portuguese (Brazilian)"));
        Assert.Equal(TrackLanguage.Brazilian, TrackLanguages.Of("pt-BR", null));
        Assert.Equal(TrackLanguage.Brazilian, TrackLanguages.Of("pt_BR", null));
        Assert.Equal(TrackLanguage.English, TrackLanguages.Of("en", "English SDH"));
        Assert.Equal(TrackLanguage.English, TrackLanguages.Of("eng", null));
        Assert.Equal(TrackLanguage.Other, TrackLanguages.Of("es", "Spanish"));
        Assert.Equal("Português", TrackLanguages.DisplayName(TrackLanguage.Portuguese, "European"));
        Assert.Equal("English SDH", TrackLanguages.DisplayName(TrackLanguage.English, "English SDH"));
    }

    [Fact]
    public void TurnsOnFullPortugueseSubtitlesBeforeBrazilianOnes()
    {
        var forcedPt = Option("Portuguese (forçadas)", TrackLanguage.Portuguese, forced: true);
        var brazil = Option("Portuguese (Brazil)", TrackLanguage.Brazilian);
        var portugal = Option("Portuguese", TrackLanguage.Portuguese);
        var english = Option("English", TrackLanguage.English);
        Assert.Equal(portugal, TrackLanguages.PreferredSubtitle([english, forcedPt, brazil, portugal]));
        Assert.Equal(brazil, TrackLanguages.PreferredSubtitle([english, forcedPt, brazil]));
        Assert.Null(TrackLanguages.PreferredSubtitle([english]));
    }

    private static TrackOption Option(string label, TrackLanguage language, bool forced = false) =>
        new(label, TrackId: 1, Selected: false, Language: language, Forced: forced);
}

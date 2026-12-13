using Offside.Core.Player;
using Offside.Core.Settings;
using Offside.Core.Xtream;

namespace Offside.Core.Tests.Player;

public class PlayerRulesTest
{
    private static readonly DisplayModeInfo[] Modes =
    [
        new(13, 1920, 1080, 29.97f),
        new(14, 1920, 1080, 23.976f),
        new(17, 1920, 1080, 25f),
        new(18, 1920, 1080, 24f),
        new(20, 1920, 1080, 50f),
        new(21, 1920, 1080, 60f),
        new(22, 1280, 720, 50f),
        new(23, 1920, 1080, 59.94f),
    ];

    private static readonly DisplayModeInfo Tv5994 = Modes.First(m => m.Id == 23);
    private static readonly DisplayModeInfo Tv50 = Modes.First(m => m.Id == 20);

    // O buffer máximo do modo de atraso mínimo.
    private const int MinimumMaxBufferMs = 6_000;

    [Fact]
    public void AutomaticTriesMpegTsFirst()
    {
        Assert.Equal(
            new[] { StreamFormat.MpegTs, StreamFormat.Hls },
            StreamPlan.Formats(["m3u8", "ts"], FormatPreference.Automatic));
    }

    [Fact]
    public void AutomaticFollowsTheAccountFormats()
    {
        Assert.Equal(new[] { StreamFormat.Hls }, StreamPlan.Formats(["m3u8"], FormatPreference.Automatic));
    }

    [Fact]
    public void WithoutAccountInfoTriesBoth()
    {
        Assert.Equal(2, StreamPlan.Formats([], FormatPreference.Automatic).Count);
    }

    [Fact]
    public void UnknownAccountFormatsDoNotLeaveTheListEmpty()
    {
        Assert.Equal(new[] { StreamFormat.MpegTs }, StreamPlan.Formats(["rtmp"], FormatPreference.Automatic));
    }

    [Fact]
    public void ManualPreferenceUsesOnlyThatFormat()
    {
        Assert.Equal(new[] { StreamFormat.Hls }, StreamPlan.Formats(["ts"], FormatPreference.Hls));
        Assert.Equal(new[] { StreamFormat.MpegTs }, StreamPlan.Formats(["m3u8"], FormatPreference.MpegTs));
    }

    [Fact]
    public void ThreeAttemptsWithGrowingWaits()
    {
        Assert.Equal(
            new long?[] { 1_000L, 2_000L, 4_000L, null },
            Enumerable.Range(0, 4).Select(RetryPolicy.DelayBefore).ToArray());
    }

    [Fact]
    public void ClassifiesRefusalsNetworkAndUnavailableChannels()
    {
        Assert.Equal(FailureKind.Refused, FailureClassifier.Classify(new PlaybackError("HTTP", 403), hasNetwork: true));
        Assert.Equal(FailureKind.Refused, FailureClassifier.Classify(new PlaybackError("HTTP", 458), hasNetwork: true));
        Assert.Equal(FailureKind.Unavailable, FailureClassifier.Classify(new PlaybackError("HTTP", 404), hasNetwork: true));
        Assert.Equal(
            FailureKind.ServerUnreachable,
            FailureClassifier.Classify(new PlaybackError("CONNECT", ConnectionFailed: true), hasNetwork: true));
        Assert.Equal(
            FailureKind.ServerUnreachable,
            FailureClassifier.Classify(new PlaybackError("TIMEOUT", ConnectionFailed: true), hasNetwork: true));
        Assert.Equal(FailureKind.Unavailable, FailureClassifier.Classify(new PlaybackError("DEMUX"), hasNetwork: true));
    }

    [Fact]
    public void RefusalWinsOverAFailedConnection()
    {
        Assert.Equal(
            FailureKind.Refused,
            FailureClassifier.Classify(new PlaybackError("HTTP", 509, ConnectionFailed: true), hasNetwork: true));
    }

    [Fact]
    public void WithoutImageOrErrorTellsAStoppedServerFromAChannelWithoutImage()
    {
        Assert.Equal(FailureKind.ServerUnreachable, FailureClassifier.ClassifyNoImage(hasNetwork: true, receivedData: false));
        Assert.Equal(FailureKind.Unavailable, FailureClassifier.ClassifyNoImage(hasNetwork: true, receivedData: true));
        Assert.Equal(FailureKind.NoNetwork, FailureClassifier.ClassifyNoImage(hasNetwork: false, receivedData: true));
    }

    [Fact]
    public void WithoutNetworkEveryFailureIsMissingInternet()
    {
        var errors = new[]
        {
            new PlaybackError("CONNECT", ConnectionFailed: true),
            new PlaybackError("EOF"),
            new PlaybackError("HTTP", 403),
        };
        foreach (var error in errors)
        {
            Assert.Equal(FailureKind.NoNetwork, FailureClassifier.Classify(error, hasNetwork: false));
        }
    }

    [Fact]
    public void ErrorLogCodeHasNoAddress()
    {
        Assert.Equal("HTTP http=403", new PlaybackError("HTTP", 403).LogCode());
        Assert.Equal("NO_FIRST_FRAME", new PlaybackError("NO_FIRST_FRAME").LogCode());
    }

    [Fact]
    public void FirstAttemptOnlyStartsOnAFullImage()
    {
        Assert.Equal(new[] { false, true, true }, Enumerable.Range(0, 3).Select(RetryPolicy.AllowPartialKeyframes).ToArray());
    }

    [Fact]
    public void OnlyChangesFormatOnTheLastAttempt()
    {
        Assert.Equal(new[] { 0, 0, 0, 1 }, Enumerable.Range(0, 4).Select(RetryPolicy.FormatIndexFor).ToArray());
    }

    [Fact]
    public void SnapsTheMeasuredRate()
    {
        Assert.Equal(50f, DisplayModeMatcher.SnapFrameRate(48.5f));
        Assert.Equal(50f, DisplayModeMatcher.SnapFrameRate(49.9f));
        Assert.Equal(25f, DisplayModeMatcher.SnapFrameRate(25f));
        Assert.Equal(59.94f, DisplayModeMatcher.SnapFrameRate(60f));
    }

    [Fact]
    public void RateWithoutMatchIsNotTrusted()
    {
        Assert.Null(DisplayModeMatcher.SnapFrameRate(12f));
        Assert.Null(DisplayModeMatcher.SnapFrameRate(38f));
    }

    [Fact]
    public void FiftyFramesOnA5994TvSwitchesTo50Hz()
    {
        Assert.Equal(20, DisplayModeMatcher.BestMode(Modes, Tv5994, 50f)?.Id);
    }

    [Fact]
    public void TwentyFiveFramesSwitchTo50HzAndNot25Hz()
    {
        Assert.Equal(20, DisplayModeMatcher.BestMode(Modes, Tv5994, 25f)?.Id);
    }

    [Fact]
    public void NoChangeWhenTheCurrentRefreshAlreadyFits()
    {
        Assert.Null(DisplayModeMatcher.BestMode(Modes, Tv50, 50f));
        Assert.Null(DisplayModeMatcher.BestMode(Modes, Tv50, 25f));
        Assert.Null(DisplayModeMatcher.BestMode(Modes, Tv5994, 59.94f));
        Assert.Null(DisplayModeMatcher.BestMode(Modes, Tv5994, 29.97f));
    }

    [Fact]
    public void A5994VideoOnA50HzTvGoesBackTo5994()
    {
        Assert.Equal(23, DisplayModeMatcher.BestMode(Modes, Tv50, 59.94f)?.Id);
    }

    [Fact]
    public void NoCompatibleModeNoChange()
    {
        var only60 = new[] { new DisplayModeInfo(1, 1920, 1080, 60f) };
        Assert.Null(DisplayModeMatcher.BestMode(only60, only60[0], 50f));
    }

    [Fact]
    public void DoesNotChangeResolution()
    {
        var tv720 = new DisplayModeInfo(11, 1280, 720, 60f);
        Assert.Equal(22, DisplayModeMatcher.BestMode([.. Modes, tv720], tv720, 50f)?.Id);
    }

    [Fact]
    public void SlowsWithLittleBufferAndOnlyReturnsToNormalWhenItRecovers()
    {
        Assert.False(BufferRecovery.ShouldSlow(4_000, slowing: false, MinimumMaxBufferMs));
        Assert.True(BufferRecovery.ShouldSlow(2_900, slowing: false, MinimumMaxBufferMs));
        Assert.True(BufferRecovery.ShouldSlow(4_000, slowing: true, MinimumMaxBufferMs));
        Assert.False(BufferRecovery.ShouldSlow(4_600, slowing: true, MinimumMaxBufferMs));
    }

    [Fact]
    public void FrameRateNeedsTwoEqualMeasurements()
    {
        var detector = new FrameRateDetector();
        Assert.Null(detector.Add(frames: 100, seconds: 2f, speed: 1f));
        Assert.Equal(50f, detector.Add(frames: 99, seconds: 2f, speed: 1f));
    }

    [Fact]
    public void UnstableMeasurementDoesNotConfirmTheRate()
    {
        var detector = new FrameRateDetector();
        Assert.Null(detector.Add(frames: 60, seconds: 2f, speed: 1f));
        Assert.Null(detector.Add(frames: 100, seconds: 2f, speed: 1f));
    }

    [Fact]
    public void RateMeasuredWhileSlowingIsCorrectedBySpeed()
    {
        var detector = new FrameRateDetector();
        detector.Add(frames: 48, seconds: 2f, speed: 0.96f);
        Assert.Equal(25f, detector.Add(frames: 48, seconds: 2f, speed: 0.96f));
    }
}

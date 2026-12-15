using System.Globalization;
using System.Text.Json;
using Offside.Core.Player;
using Offside.Core.Xtream;

namespace Offside.Core.Tests.Player;

public class SessionRecorderTest
{
    private long now;

    private SessionRecorder Recorder() => new("abcd1234", "MINIMUM", 0L, () => now);

    /// <summary>Avança o relógio em amostras de meio segundo, como o monitor do leitor.</summary>
    private void Play(SessionRecorder recorder, long ms, long bufferMs, bool slow = false)
    {
        var end = now + ms;
        while (now < end)
        {
            now += 500;
            recorder.OnSample(bufferMs, playing: true, slow: slow);
        }
    }

    private void Wait(SessionRecorder recorder, long ms)
    {
        var end = now + ms;
        while (now < end)
        {
            now += 500;
            recorder.OnSample(0, playing: false, slow: false);
        }
    }

    [Fact]
    public void ZappingWithoutProblemsIsNotKept()
    {
        var recorder = Recorder();
        recorder.OnOpen("MPEG_TS");
        now = 1_500;
        recorder.OnFirstFrame();
        Play(recorder, 5_000, bufferMs: 4_000);
        Assert.Null(recorder.Finish(new PlaybackStats()));
    }

    [Fact]
    public void ChannelLeftBeforeTheImageAndWithoutErrorIsNotKept()
    {
        var recorder = Recorder();
        recorder.OnOpen("MPEG_TS");
        Wait(recorder, 3_000);
        Assert.Null(recorder.Finish(new PlaybackStats()));
    }

    [Fact]
    public void StallInTheFirstSecondsIsKeptEvenWithLittleTime()
    {
        var recorder = Recorder();
        recorder.OnOpen("MPEG_TS");
        now = 2_000;
        recorder.OnFirstFrame();
        Play(recorder, 8_000, bufferMs: 1_500);
        recorder.OnStallStarted(bufferedMs: 0);
        Wait(recorder, 3_000);
        recorder.OnStallEnded();
        Play(recorder, 10_000, bufferMs: 2_000);

        var summary = recorder.Finish(new PlaybackStats(Rebuffers: 1));
        Assert.NotNull(summary);
        Assert.Equal("problem", summary.Outcome);
        Assert.Equal(23L, summary.OpenS);
        Assert.Equal(21L, summary.WatchedS);
        Assert.Equal(3_000L, summary.StalledMs);
        Assert.Equal(new[] { "open", "first_frame", "stall", "stall_end", "close" }, summary.Events.Select(e => e.Type));
        Assert.Equal(10_000L, summary.Events.First(e => e.Type == "stall").T);
        // No primeiro minuto há uma amostra a cada 5 segundos.
        Assert.Equal(new[] { 5, 10, 15, 20 }, summary.Samples.Select(s => s.T));
    }

    [Fact]
    public void ChannelThatNeverOpensIsKeptWithTheRetriesAndTheError()
    {
        var recorder = Recorder();
        recorder.OnOpen("MPEG_TS");
        Wait(recorder, 8_000);
        recorder.OnRetry("NO_FIRST_FRAME");
        recorder.OnOpen("HLS");
        Wait(recorder, 2_000);
        recorder.OnFailed("HTTP http=403");
        Wait(recorder, 2_000);

        var summary = recorder.Finish(new PlaybackStats())!;
        Assert.Equal("problem", summary.Outcome);
        Assert.Equal(0L, summary.WatchedS);
        Assert.Equal(1, summary.Retries);
        Assert.Equal("HTTP http=403", summary.Failure);
        Assert.Null(summary.FirstFrameMs);
        Assert.Equal(new[] { "open", "retry", "open", "failed", "close" }, summary.Events.Select(e => e.Type));
        Assert.Equal("HLS", summary.Events[2].Detail);
    }

    [Fact]
    public void ReconnectionAlsoCountsAsAProblem()
    {
        var recorder = Recorder();
        recorder.OnFirstFrame();
        Play(recorder, 10_000, bufferMs: 3_000);
        recorder.OnReconnect();
        Assert.Equal("problem", recorder.Finish(new PlaybackStats())?.Outcome);
    }

    [Fact]
    public void ChannelWatchedOneMinuteWithoutProblemsIsWatched()
    {
        var recorder = Recorder();
        now = 3_000;
        recorder.OnFirstFrame();
        Play(recorder, 30_000, bufferMs: 5_000);
        Play(recorder, 30_000, bufferMs: 2_000, slow: true);
        recorder.OnFlow(new FlowReport(Bytes: 5_000_000, WaitedMs: 9_900, ElapsedMs: 10_000, MaxReadMs: 300));
        recorder.OnFlow(new FlowReport(Bytes: 5_000_000, WaitedMs: 11_000, ElapsedMs: 10_000, MaxReadMs: 1_800));

        var summary = recorder.Finish(new PlaybackStats(Slowdowns: 1))!;
        Assert.Equal("watched", summary.Outcome);
        Assert.Equal(60L, summary.WatchedS);
        Assert.Equal(30_000L, summary.SlowedMs);
        Assert.Equal(2_000L, summary.BufferMinMs);
        Assert.Equal(3_500L, summary.BufferAvgMs);
        Assert.Equal(4_000, summary.KbpsAvg);
        Assert.Equal(1, summary.DeliveryGaps);
        Assert.Equal(1_800L, summary.LongestReadMs);
        Assert.Contains(summary.Events, e => e.Type == "gap" && e.Detail == "maxReadMs=1800");
    }

    [Fact]
    public void AfterTheFirstMinuteSamplesAreEveryTenSeconds()
    {
        var recorder = Recorder();
        recorder.OnFirstFrame();
        Play(recorder, 90_000, bufferMs: 4_000);
        var times = recorder.Finish(new PlaybackStats())!.Samples.Select(s => s.T);
        Assert.Equal(new[] { 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60, 70, 80, 90 }, times);
    }

    [Fact]
    public void FormatAndVideoComeFromTheStats()
    {
        var recorder = Recorder();
        recorder.OnRetry("NO_FIRST_FRAME");
        var stats = new PlaybackStats(Format: StreamFormat.Hls, Width: 1280, Height: 720, Fps: 50f, Codec: "h264");
        var summary = recorder.Finish(stats)!;
        Assert.Equal("HLS", summary.Format);
        Assert.Equal(1280, summary.Width);
        Assert.Equal(50f, summary.Fps);
        Assert.Equal("h264", summary.Codec);
    }

    [Fact]
    public void ChannelKeyIsShortStableAndNotTheId()
    {
        var key = SessionPolicy.ChannelKey(1234);
        Assert.Equal(8, key.Length);
        Assert.Equal(key, SessionPolicy.ChannelKey(1234));
        Assert.NotEqual(key, SessionPolicy.ChannelKey(1235));
        Assert.DoesNotContain("1234", key);
        Assert.Matches("^[0-9a-f]{8}$", key);
    }

    [Fact]
    public void StartedAtIsLikeJava()
    {
        var summary = KeptSummary(0L);
        var offset = TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds(0));
        var expected = DateTimeOffset.FromUnixTimeMilliseconds(0).ToOffset(offset)
            .ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        Assert.StartsWith(expected, summary.StartedAt);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}[+-]\d{4}$", summary.StartedAt);
    }

    [Fact]
    public void JsonUsesTheAndroidNames()
    {
        var dir = Directory.CreateTempSubdirectory("sessions").FullName;
        try
        {
            var store = new SessionStore(dir);
            var file = store.Save(KeptSummary(0L), 1_000L);
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            var root = json.RootElement;
            foreach (var name in new[] { "version", "startedAt", "channel", "latencyMode", "outcome", "openS", "watchedS",
                         "format", "firstFrameMs", "rebuffers", "stalledMs", "longestStallMs", "retries", "failure",
                         "droppedFrames", "slowedMs", "bufferMinMs", "bufferAvgMs", "kbpsAvg", "deliveryGaps",
                         "longestReadMs", "events", "samples" })
            {
                Assert.True(root.TryGetProperty(name, out _), name);
            }
            var firstEvent = root.GetProperty("events")[0];
            Assert.Equal("retry", firstEvent.GetProperty("type").GetString());
            Assert.True(firstEvent.TryGetProperty("t", out _));

            var read = Assert.Single(store.Recent(10));
            Assert.Equal("problem", read.Outcome);
            Assert.Equal("NO_FIRST_FRAME", read.Events[0].Detail);
            Assert.Equal(1, store.Count());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ReadsAFileWrittenByTheAndroidApp()
    {
        var dir = Directory.CreateTempSubdirectory("sessions").FullName;
        try
        {
            // Sem "version" e sem "detail" nulo, como o kotlinx.serialization escreve.
            File.WriteAllText(Path.Combine(dir, "2026-11-24_21-00-00.json"), """
                {"startedAt":"2026-11-24T21:00:00+0000","channel":"ab12cd34","latencyMode":"MINIMUM","outcome":"problem",
                 "openS":12,"watchedS":0,"format":"MPEG_TS","width":null,"height":null,"fps":50.0,"codec":null,
                 "firstFrameMs":null,"rebuffers":0,"stalledMs":0,"longestStallMs":0,"reconnects":0,"retries":1,
                 "failure":"NO_FIRST_FRAME","droppedFrames":0,"slowdowns":0,"slowedMs":0,"bufferMinMs":null,
                 "bufferAvgMs":null,"kbpsAvg":null,"deliveryGaps":0,"longestReadMs":0,
                 "events":[{"t":0,"type":"open","detail":"MPEG_TS"},{"t":12000,"type":"close"}],
                 "samples":[{"t":5,"bufferMs":0,"kbps":null,"maxReadMs":null,"slow":false}],"extra":1}
                """);
            File.WriteAllText(Path.Combine(dir, "2026-11-24_22-00-00.json"), "not json");
            var read = Assert.Single(new SessionStore(dir).Recent(10));
            Assert.Equal(2, read.Version);
            Assert.Equal(50f, read.Fps);
            Assert.Null(read.Events[1].Detail);
            Assert.Equal(5, read.Samples[0].T);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void KeepsTwoChannelsOpenedInTheSameSecondAndDeletesTheOldest()
    {
        var dir = Directory.CreateTempSubdirectory("sessions").FullName;
        try
        {
            var store = new SessionStore(dir, maxFiles: 2);
            var summary = KeptSummary(0L);
            var first = store.Save(summary, 1_000L);
            var sameSecond = store.Save(summary, 1_400L);
            Assert.NotEqual(Path.GetFileName(first), Path.GetFileName(sameSecond));
            Assert.EndsWith("_2.json", sameSecond);
            store.Save(summary, 3_000L);
            Assert.Equal(2, Directory.GetFiles(dir).Length);
            Assert.False(File.Exists(first));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private SessionSummary KeptSummary(long startedAt)
    {
        var recorder = new SessionRecorder("abcd1234", "MINIMUM", startedAt, () => now);
        recorder.OnRetry("NO_FIRST_FRAME");
        return recorder.Finish(new PlaybackStats())!;
    }
}

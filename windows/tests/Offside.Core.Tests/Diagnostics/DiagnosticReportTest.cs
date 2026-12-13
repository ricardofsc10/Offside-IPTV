using System.Globalization;
using Offside.Core.Diagnostics;
using Offside.Core.Player;

namespace Offside.Core.Tests.Diagnostics;

public class DiagnosticReportTest
{
    private readonly ReportContext context = new("0.3.0 (3)", "Lenovo ThinkPad", "Windows 11 (26100)", "lat=MINIMUM");

    private static SessionSummary Session(int n, string outcome = "problem") => new()
    {
        StartedAt = string.Create(CultureInfo.InvariantCulture, $"2026-11-24T21:{n % 60:00}:00+0000"),
        Channel = string.Create(CultureInfo.InvariantCulture, $"ab12cd{n % 100:00}"),
        LatencyMode = "MINIMUM",
        Outcome = outcome,
        OpenS = 3600,
        WatchedS = 3590,
        Format = "MPEG_TS",
        Width = 1920,
        Height = 1080,
        Fps = 50f,
        Codec = "avc",
        FirstFrameMs = 850,
        Rebuffers = 3,
        StalledMs = 4200,
        LongestStallMs = 2100,
        Reconnects = 1,
        Retries = 0,
        Failure = null,
        DroppedFrames = 12,
        Slowdowns = 4,
        SlowedMs = 30_000,
        BufferMinMs = 800,
        BufferAvgMs = 2400,
        KbpsAvg = 8200,
        DeliveryGaps = 5,
        LongestReadMs = 3100,
        Events = Enumerable.Range(0, 200).Select(i => new SessionEvent(i * 1000L, "stall", "bufferMs=0")).ToList(),
        Samples = [],
    };

    [Fact]
    public void TheLinkAlwaysFitsInAQr()
    {
        var sessions = Enumerable.Range(0, 40).Select(i => Session(i)).ToList();
        var log = Enumerable.Range(0, 400).Select(i => $"11-24 21:00:00 retry attempt={i} format=MPEG_TS code=HTTP http=502").ToList();
        var crash = "crash 11-24 21:00:00 thread=main\nSystem.InvalidOperationException: boom\n" +
            string.Concat(Enumerable.Repeat(" at A.B.C() in B.cs:line 1\n", 80));
        var title = DiagnosticReport.Title(sessions, [crash]);
        var body = DiagnosticReport.Body(context, sessions, log, [crash]);
        var url = DiagnosticReport.IssueUrl(title, body);
        Assert.True(url.Length <= DiagnosticReport.MaxUrl);
        // O email leva o mesmo texto e também tem de caber.
        var mail = DiagnosticReport.MailUrl(title, body);
        Assert.StartsWith($"mailto:{DiagnosticReport.Email}?subject=", mail);
        Assert.DoesNotContain("+", mail);
        Assert.True(mail.Length <= DiagnosticReport.MaxUrl);
        // O mais importante entra sempre: o aparelho, o erro e a sessão mais recente.
        Assert.Contains("dev Lenovo ThinkPad · Windows 11", body);
        Assert.Contains("System.InvalidOperationException: boom", body);
        Assert.Contains("#1 2026-11-24T21:00", body);
    }

    [Fact]
    public void ProblemSessionsComeBeforeTheGoodOnes()
    {
        // Sem eventos, para as duas sessões caberem e se poder ver a ordem.
        var sessions = new[] { Session(1, "watched"), Session(2) }.Select(s => s with { Events = [] }).ToList();
        var body = DiagnosticReport.Body(context, sessions, [], []);
        Assert.True(body.IndexOf("problem lat=", StringComparison.Ordinal) < body.IndexOf("watched lat=", StringComparison.Ordinal));
    }

    [Fact]
    public void TheNewestLogLinesAreKeptInOrder()
    {
        var log = Enumerable.Range(0, 400).Select(i => $"line{i}").ToList();
        var body = DiagnosticReport.Body(context, [], log, []);
        Assert.Contains("line399", body);
        Assert.DoesNotContain("line0\n", body);
        Assert.True(body.IndexOf("line398", StringComparison.Ordinal) < body.IndexOf("line399", StringComparison.Ordinal));
    }

    [Fact]
    public void TitleCountsErrorsAndProblemSessions()
    {
        Assert.Equal("Diagnóstico: sem problemas registados", DiagnosticReport.Title([], []));
        Assert.Equal(
            "Diagnóstico: 1 erro, 2 sessões com problemas",
            DiagnosticReport.Title([Session(1), Session(2), Session(3, "watched")], ["x"]));
    }

    [Fact]
    public void SessionLinesShowTheNumbers()
    {
        var session = Session(1) with { Events = [new SessionEvent(1250, "stall", "bufferMs=0")], Fps = 29.97f };
        var body = DiagnosticReport.Body(context, [session], [], []);
        Assert.Contains("problem lat=MINIMUM MPEG_TS 1920x1080 30fps avc", body);
        Assert.Contains(" open=3600s watch=3590s ff=850ms rebuf=3 stall=4200/2100ms rc=1 retry=0 fail=-", body);
        Assert.Contains(" drop=12 slow=4/30000ms buf=800/2400ms kbps=8200 gaps=5 maxread=3100ms", body);
        // Como o Java: 1,25 s arredonda para cima.
        Assert.Contains(" ev 1.3 stall:bufferMs=0", body);
    }

    [Fact]
    public void UrlEncodingMatchesJava()
    {
        Assert.Equal("a+b%2Bc%26d.-*_%C3%A9%E2%80%94%0A", JavaUrlEncoder.Encode("a b+c&d.-*_é—\n"));
        Assert.Equal(
            "mailto:offsideiptv@gmail.com?subject=a%20b&body=c%20d%2B",
            DiagnosticReport.MailUrl("a b", "c d+"));
        Assert.Equal(
            "https://github.com/ricardofsc10/Offside-IPTV/issues/new?title=a+b&body=%7E",
            DiagnosticReport.IssueUrl("a b", "~"));
    }

    [Fact]
    public void RedactRemovesAddressesIpsAndAccountValues()
    {
        var text = "Failed to connect to provider.example:8080 from 192.168.1.20:5555 at " +
            "http://provider.example/get.php?username=test&password=test user TEST";
        var clean = Redact.Text(text, ["provider.example", "test"]);
        Assert.DoesNotContain("provider.example", clean);
        Assert.DoesNotContain("192.168", clean);
        Assert.DoesNotContain("test", clean.ToLowerInvariant());
        Assert.Contains("<url>", clean);
        Assert.Contains("<ip>", clean);
        Assert.Contains("<conta>", clean);
    }

    [Fact]
    public void CrashFormatKeepsAppFramesAndHidesSecrets()
    {
        var error = new InvalidOperationException("cannot reach provider.example", new Exception("inner"));
        var text = CrashFormat.Format(error, 0L, "main", ["provider.example"]);
        Assert.StartsWith("crash ", text);
        Assert.Contains("System.InvalidOperationException: cannot reach <conta>", text);
        Assert.Contains("caused by System.Exception: inner", text);
    }

    [Fact]
    public void CrashFormatShowsTheFramesOfAThrownError()
    {
        Exception error;
        try
        {
            Throw();
            return;
        }
        catch (Exception e)
        {
            error = e;
        }
        var text = CrashFormat.Format(error, 0L, "main", []);
        Assert.Contains(" at Offside.Core.Tests.Diagnostics.DiagnosticReportTest.", text);
    }

    private static void Throw() => throw new InvalidOperationException("boom");

    [Fact]
    public void LogKeepsOnlyTheLastLines()
    {
        var dir = Directory.CreateTempSubdirectory("diag").FullName;
        try
        {
            var log = new DiagnosticLog(Path.Combine(dir, "log.txt"), maxLines: 8, clock: () => 0L);
            for (var i = 0; i < 30; i++) log.Append($"event {i}");
            var lines = log.Lines();
            Assert.Equal(8, lines.Count);
            Assert.EndsWith("event 29", lines[^1]);
            log.Clear();
            Assert.Empty(log.Lines());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void CrashStoreKeepsTheNewestOnes()
    {
        var dir = Directory.CreateTempSubdirectory("crash").FullName;
        try
        {
            var store = new CrashStore(dir, keep: 2);
            store.Save("one", 1);
            store.Save("two", 2);
            store.Save("three", 3);
            Assert.Equal(new[] { "three", "two" }, store.All());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

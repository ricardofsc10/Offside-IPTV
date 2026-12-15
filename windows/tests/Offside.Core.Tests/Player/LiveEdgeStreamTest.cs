using Offside.Core.Player;

namespace Offside.Core.Tests.Player;

public class LiveEdgeStreamTest
{
    [Fact]
    public void DetectsTheRateDropAfterTheBacklog()
    {
        var detector = new BacklogDetector();
        var now = 0L;
        // 5 MB/s durante 400 ms: ainda há atraso.
        for (var i = 0; i < 8; i++)
        {
            now += 50;
            Assert.False(detector.OnBytes(250_000, now));
        }
        // 1 MB/s: chegou ao direto.
        var detected = false;
        for (var i = 0; i < 6; i++)
        {
            now += 50;
            detected = detected || detector.OnBytes(50_000, now);
        }
        Assert.True(detected);
        Assert.True(now < 1_000);
    }

    [Fact]
    public void DoesNotStopBeforeTheMinimumObservationTime()
    {
        var detector = new BacklogDetector();
        Assert.False(detector.OnBytes(1_000_000, 100));
        Assert.False(detector.OnBytes(10, 210));
    }

    [Fact]
    public void SteadyRateEndsAtTheTimeBudget()
    {
        var detector = new BacklogDetector();
        var now = 0L;
        var done = false;
        while (!done && now < 5_000)
        {
            now += 50;
            done = detector.OnBytes(100_000, now);
        }
        Assert.True(done);
        Assert.Equal(1_550L, now);
    }

    [Fact]
    public void TailKeepsOnlyTheLastBytesInOrder()
    {
        var tail = new TailBuffer(4);
        tail.Write([1, 2, 3], 3);
        Assert.Equal(new byte[] { 1, 2, 3 }, tail.ToArray());
        tail.Write([4, 5, 6], 3);
        Assert.Equal(new byte[] { 3, 4, 5, 6 }, tail.ToArray());
        tail.Write([7, 8, 9, 10, 11, 12], 6);
        Assert.Equal(new byte[] { 9, 10, 11, 12 }, tail.ToArray());
    }

    [Fact]
    public void TailRespectsTheGivenCount()
    {
        var tail = new TailBuffer(4);
        tail.Write([1, 2, 9, 9], 2);
        Assert.Equal(new byte[] { 1, 2 }, tail.ToArray());
    }

    [Fact]
    public void DropsTheBacklogAndServesTheTailFollowedByTheRestOfTheStream()
    {
        // Três blocos seguidos com tempo a passar até ao fim do stream.
        var upstream = new ScriptedStream([[1, 2, 3], [4, 5, 6], [7, 8, 9]]);
        var now = 0L;
        SkipReport? report = null;
        using var stream = new LiveEdgeStream(upstream, keepBytes: 4, clock: () => (now += 600) - 600, onSkip: r => report = r);

        Assert.Equal(new byte[] { 6, 7, 8, 9 }, ReadAll(stream));
        Assert.Equal(9L, report?.ReadBytes);
        Assert.Equal(4, report?.KeptBytes);
    }

    [Fact]
    public async Task DropsTheBacklogAlsoWhenReadAsynchronously()
    {
        var upstream = new ScriptedStream([[1, 2, 3], [4, 5, 6], [7, 8, 9]]);
        var now = 0L;
        SkipReport? report = null;
        await using var stream = new LiveEdgeStream(upstream, keepBytes: 4, clock: () => (now += 600) - 600, onSkip: r => report = r);

        Assert.Equal(new byte[] { 6, 7, 8, 9 }, await ReadAllAsync(stream));
        Assert.Equal(9L, report?.ReadBytes);
        Assert.Equal(4, report?.KeptBytes);
    }

    [Fact]
    public void StopsDroppingWhenTheBudgetRunsOutAndKeepsReading()
    {
        // O relógio avança 600 ms por chamada: o limite de 1,5 s acaba ao quarto bloco.
        var upstream = new ScriptedStream([[1, 2, 3], [4, 5, 6], [7, 8, 9], [10, 11, 12], [13]]);
        var now = 0L;
        SkipReport? report = null;
        using var stream = new LiveEdgeStream(upstream, keepBytes: 2, clock: () => (now += 600) - 600, onSkip: r => report = r);

        Assert.Equal(new byte[] { 11, 12, 13 }, ReadAll(stream));
        Assert.Equal(12L, report?.ReadBytes);
        Assert.Equal(2, report?.KeptBytes);
    }

    [Fact]
    public void WithNothingToKeepTheStreamIsUntouched()
    {
        var upstream = new ScriptedStream([[1, 2], [3]]);
        var reported = false;
        using var stream = new LiveEdgeStream(upstream, keepBytes: 0, clock: () => 0L, onSkip: _ => reported = true);

        Assert.Equal(new byte[] { 1, 2, 3 }, ReadAll(stream));
        Assert.False(reported);
    }

    [Fact]
    public void ReportsTheFlowEveryTenSeconds()
    {
        var upstream = new ScriptedStream([[1, 2], [3, 4], [5]]);
        var now = 1_000L;
        var reports = new List<FlowReport>();
        // Cada leitura espera 3 s e começa 3 s depois da anterior: a terceira fecha a janela de 10 s.
        using var stream = new LiveEdgeStream(
            upstream,
            keepBytes: 0,
            clock: () => (now += 3_000) - 3_000,
            onSkip: _ => { },
            onFlow: reports.Add);

        ReadAll(stream);
        var report = Assert.Single(reports);
        Assert.Equal(5L, report.Bytes);
        Assert.Equal(9_000L, report.WaitedMs);
        Assert.Equal(12_000L, report.ElapsedMs);
        Assert.Equal(3_000L, report.MaxReadMs);
    }

    [Fact]
    public void IsReadOnlyAndNotSeekable()
    {
        using var stream = new LiveEdgeStream(new ScriptedStream([]), keepBytes: 0, clock: () => 0L, onSkip: _ => { });
        Assert.True(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.False(stream.CanWrite);
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.Length);
    }

    [Fact]
    public void DisposesTheUpstreamUnlessAskedNotTo()
    {
        var upstream = new ScriptedStream([]);
        new LiveEdgeStream(upstream, keepBytes: 0, clock: () => 0L, onSkip: _ => { }, leaveOpen: true).Dispose();
        Assert.False(upstream.Disposed);
        new LiveEdgeStream(upstream, keepBytes: 0, clock: () => 0L, onSkip: _ => { }).Dispose();
        Assert.True(upstream.Disposed);
    }

    private static byte[] ReadAll(Stream stream)
    {
        var result = new List<byte>();
        var buffer = new byte[16];
        while (true)
        {
            var count = stream.Read(buffer, 0, buffer.Length);
            if (count == 0) return result.ToArray();
            result.AddRange(buffer.Take(count));
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        var result = new List<byte>();
        var buffer = new byte[16];
        while (true)
        {
            var count = await stream.ReadAsync(buffer.AsMemory());
            if (count == 0) return result.ToArray();
            result.AddRange(buffer.Take(count));
        }
    }

    /// <summary>Entrega um bloco por leitura, como uma ligação que recebe pacotes.</summary>
    private sealed class ScriptedStream(IEnumerable<byte[]> chunks) : Stream
    {
        private readonly Queue<byte[]> remaining = new(chunks);

        public bool Disposed { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!remaining.TryDequeue(out var chunk)) return 0;
            chunk.CopyTo(buffer, offset);
            return chunk.Length;
        }

        public override int Read(Span<byte> buffer)
        {
            if (!remaining.TryDequeue(out var chunk)) return 0;
            chunk.CopyTo(buffer);
            return chunk.Length;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}

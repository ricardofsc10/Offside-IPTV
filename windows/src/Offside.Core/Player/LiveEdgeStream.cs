namespace Offside.Core.Player;

/// <summary>
/// Deteta o fim do conteúdo em atraso que o servidor envia ao abrir um stream: enquanto há atraso,
/// os dados chegam muito mais depressa do que o direto, e depois o ritmo cai.
/// </summary>
public sealed class BacklogDetector(
    long windowMs = 100,
    long minObserveMs = 300,
    long budgetMs = 1_500,
    double dropRatio = 0.4)
{
    private long startedAt = -1;
    private long windowStart;
    private long windowBytes;
    private double peakRate;

    /// <summary>Devolve verdadeiro quando já se pode parar de descartar.</summary>
    public bool OnBytes(int bytes, long nowMs)
    {
        if (startedAt < 0)
        {
            startedAt = nowMs;
            windowStart = nowMs;
        }
        windowBytes += bytes;
        var windowElapsed = nowMs - windowStart;
        if (windowElapsed >= windowMs)
        {
            var rate = (double)windowBytes / windowElapsed;
            if (rate > peakRate)
            {
                peakRate = rate;
            }
            else if (nowMs - startedAt >= minObserveMs && rate < peakRate * dropRatio)
            {
                return true;
            }
            windowStart = nowMs;
            windowBytes = 0;
        }
        return nowMs - startedAt >= budgetMs;
    }
}

/// <summary>Guarda só os últimos bytes escritos, por ordem.</summary>
public sealed class TailBuffer(int capacity)
{
    private readonly byte[] data = new byte[capacity];
    private int writeAt;
    private bool filled;

    public void Write(byte[] source, int count) => Write(source.AsSpan(0, count));

    public void Write(ReadOnlySpan<byte> source)
    {
        var count = source.Length;
        if (data.Length == 0) return;
        if (count >= data.Length)
        {
            source[(count - data.Length)..].CopyTo(data);
            writeAt = 0;
            filled = true;
            return;
        }
        var first = Math.Min(count, data.Length - writeAt);
        source[..first].CopyTo(data.AsSpan(writeAt));
        source[first..].CopyTo(data);
        if (writeAt + count >= data.Length) filled = true;
        writeAt = (writeAt + count) % data.Length;
    }

    public byte[] ToArray()
    {
        if (!filled) return data.AsSpan(0, writeAt).ToArray();
        var result = new byte[data.Length];
        var tail = data.Length - writeAt;
        data.AsSpan(writeAt).CopyTo(result);
        data.AsSpan(0, writeAt).CopyTo(result.AsSpan(tail));
        return result;
    }
}

public sealed record SkipReport(long ReadBytes, int KeptBytes, long ElapsedMs);

/// <summary><paramref name="MaxReadMs"/> é a espera mais longa de uma só leitura na janela. Mostra uma falha de entrega do servidor.</summary>
public sealed record FlowReport(long Bytes, long WaitedMs, long ElapsedMs, long MaxReadMs = 0);

/// <summary>
/// Em MPEG-TS, começa perto do ponto mais recente: lê depressa o que o servidor tem em atraso, deita-o
/// fora e entrega só os últimos <c>keepBytes</c>, que servem de buffer inicial. O desmultiplexador de
/// TS volta a alinhar-se sozinho, por isso os dados podem começar a meio de um pacote.
/// Só de leitura e sem posição, como uma ligação HTTP. <c>clock</c> dá milissegundos monotónicos.
/// </summary>
public sealed class LiveEdgeStream : Stream
{
    private const int ChunkBytes = 64 * 1024;
    private const long FlowWindowMs = 10_000L;

    private readonly Stream upstream;
    private readonly int keepBytes;
    private readonly Func<long> clock;
    private readonly Action<SkipReport> onSkip;
    private readonly Action<FlowReport>? onFlow;
    private readonly bool leaveOpen;

    private long flowStart;
    private long flowBytes;
    private long flowWaitedMs;
    private long flowMaxReadMs;
    private byte[] pending = [];
    private int pendingAt;
    private bool skipDone;
    private bool ended;

    public LiveEdgeStream(
        Stream upstream,
        int keepBytes,
        Func<long> clock,
        Action<SkipReport> onSkip,
        Action<FlowReport>? onFlow = null,
        bool leaveOpen = false)
    {
        this.upstream = upstream;
        this.keepBytes = keepBytes;
        this.clock = clock;
        this.onSkip = onSkip;
        this.onFlow = onFlow;
        this.leaveOpen = leaveOpen;
        skipDone = keepBytes <= 0;
    }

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
        ValidateBufferArguments(buffer, offset, count);
        return Read(buffer.AsSpan(offset, count));
    }

    public override int Read(Span<byte> buffer)
    {
        if (buffer.Length == 0) return 0;
        if (!skipDone) SkipBacklog();
        if (pendingAt < pending.Length) return ServePending(buffer);
        if (ended) return 0;
        var readStart = clock();
        var count = upstream.Read(buffer);
        TrackFlow(count, clock() - readStart, readStart);
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0) return 0;
        if (!skipDone) await SkipBacklogAsync(cancellationToken).ConfigureAwait(false);
        if (pendingAt < pending.Length) return ServePending(buffer.Span);
        if (ended) return 0;
        var readStart = clock();
        var count = await upstream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        TrackFlow(count, clock() - readStart, readStart);
        return count;
    }

    private int ServePending(Span<byte> buffer)
    {
        var count = Math.Min(buffer.Length, pending.Length - pendingAt);
        pending.AsSpan(pendingAt, count).CopyTo(buffer);
        pendingAt += count;
        return count;
    }

    /// <summary>
    /// Mede quanto tempo a leitura fica à espera de dados. Quase nada significa que os dados já
    /// estavam à espera, isto é, que ainda há atraso acumulado na ligação.
    /// </summary>
    private void TrackFlow(int count, long waitedMs, long now)
    {
        if (flowStart == 0L) flowStart = now;
        if (count > 0) flowBytes += count;
        flowWaitedMs += waitedMs;
        if (waitedMs > flowMaxReadMs) flowMaxReadMs = waitedMs;
        var elapsed = now - flowStart;
        if (elapsed >= FlowWindowMs)
        {
            onFlow?.Invoke(new FlowReport(flowBytes, flowWaitedMs, elapsed, flowMaxReadMs));
            flowStart = now;
            flowBytes = 0;
            flowWaitedMs = 0;
            flowMaxReadMs = 0;
        }
    }

    private void SkipBacklog()
    {
        skipDone = true;
        var detector = new BacklogDetector();
        var tail = new TailBuffer(keepBytes);
        var chunk = new byte[ChunkBytes];
        var startedAt = clock();
        var total = 0L;
        while (true)
        {
            var count = upstream.Read(chunk, 0, chunk.Length);
            if (count <= 0)
            {
                ended = true;
                break;
            }
            tail.Write(chunk, count);
            total += count;
            if (detector.OnBytes(count, clock())) break;
        }
        FinishSkip(tail, total, startedAt);
    }

    private async Task SkipBacklogAsync(CancellationToken cancellationToken)
    {
        skipDone = true;
        var detector = new BacklogDetector();
        var tail = new TailBuffer(keepBytes);
        var chunk = new byte[ChunkBytes];
        var startedAt = clock();
        var total = 0L;
        while (true)
        {
            var count = await upstream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (count <= 0)
            {
                ended = true;
                break;
            }
            tail.Write(chunk, count);
            total += count;
            if (detector.OnBytes(count, clock())) break;
        }
        FinishSkip(tail, total, startedAt);
    }

    private void FinishSkip(TailBuffer tail, long total, long startedAt)
    {
        pending = tail.ToArray();
        pendingAt = 0;
        onSkip(new SkipReport(total, pending.Length, clock() - startedAt));
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !leaveOpen) upstream.Dispose();
        base.Dispose(disposing);
    }
}

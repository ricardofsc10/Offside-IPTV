using System.Buffers;

namespace Offside.App.Player;

/// <summary>
/// O corpo de uma resposta HTTP lido de forma síncrona, na thread do mpv, com limite de espera por
/// cada leitura. Um servidor que deixa de enviar dados acaba numa falha, e não numa espera sem fim.
/// </summary>
internal sealed class BlockingReadStream(Stream inner, TimeSpan timeout, IDisposable owner, Action onData) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var rented = ArrayPool<byte>.Shared.Rent(buffer.Length);
        try
        {
            using var limit = new CancellationTokenSource(timeout);
            int count;
            try
            {
                count = inner.ReadAsync(rented.AsMemory(0, buffer.Length), limit.Token).AsTask().GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                throw new IOException("read timed out");
            }
            if (count > 0)
            {
                rented.AsSpan(0, count).CopyTo(buffer);
                onData();
            }
            return count;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
            owner.Dispose();
        }
        base.Dispose(disposing);
    }
}

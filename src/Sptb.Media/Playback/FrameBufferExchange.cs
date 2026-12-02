using System.Collections.Concurrent;

namespace Sptb.Media.Playback;

/// <summary>A decoded frame waiting to be shown.</summary>
internal readonly record struct ReadyFrame(byte[] Buffer, long FrameIndex, long Pts);

/// <summary>
/// The A/B buffers between the playback decoder and the presenter (fix for T04 review risk (d)). Each buffer is
/// always in exactly one place: free, held by the writer, ready, or held by the reader. The writer only ever gets a
/// free buffer, so it can never overwrite pixels that a FrameShown handler is still reading.
/// </summary>
internal sealed class FrameBufferExchange : IDisposable
{
    private enum Owner
    {
        Free,
        Writer,
        Ready,
        Reader,
    }

    private readonly BlockingCollection<byte[]> _free;
    private readonly BlockingCollection<ReadyFrame> _ready;
    private readonly ConcurrentDictionary<byte[], Owner> _owners = new(ReferenceEqualityComparer.Instance);

    public FrameBufferExchange(int bufferBytes, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 2);
        _free = new BlockingCollection<byte[]>(new ConcurrentQueue<byte[]>(), count);
        _ready = new BlockingCollection<ReadyFrame>(new ConcurrentQueue<ReadyFrame>(), count);
        for (var i = 0; i < count; i++)
        {
            var buffer = new byte[bufferBytes];
            _owners[buffer] = Owner.Free;
            _free.Add(buffer);
        }
    }

    /// <summary>Blocks until a buffer is free and gives it to the writer.</summary>
    public byte[] RentForWrite(CancellationToken cancellationToken)
    {
        var buffer = _free.Take(cancellationToken);
        Move(buffer, Owner.Free, Owner.Writer);
        return buffer;
    }

    /// <summary>The writer filled <paramref name="buffer"/> with frame <paramref name="frameIndex"/>.</summary>
    public void PublishWritten(byte[] buffer, long frameIndex, long pts)
    {
        Move(buffer, Owner.Writer, Owner.Ready);
        _ready.Add(new ReadyFrame(buffer, frameIndex, pts));
    }

    /// <summary>The writer gives back a buffer it did not fill (for example when stopping).</summary>
    public void ReturnUnwritten(byte[] buffer)
    {
        Move(buffer, Owner.Writer, Owner.Free);
        _free.Add(buffer);
    }

    /// <summary>Blocks until a frame is ready; false when writing is complete and nothing is left.</summary>
    public bool TryTakeForRead(CancellationToken cancellationToken, out ReadyFrame frame)
    {
        try
        {
            frame = _ready.Take(cancellationToken);
        }
        catch (InvalidOperationException) when (_ready.IsCompleted)
        {
            frame = default;
            return false;
        }

        Move(frame.Buffer, Owner.Ready, Owner.Reader);
        return true;
    }

    /// <summary>The reader is done with <paramref name="buffer"/> (the FrameShown handler returned).</summary>
    public void ReturnAfterRead(byte[] buffer)
    {
        Move(buffer, Owner.Reader, Owner.Free);
        _free.Add(buffer);
    }

    /// <summary>No more frames will be published.</summary>
    public void CompleteWriting() => _ready.CompleteAdding();

    public void Dispose()
    {
        _free.Dispose();
        _ready.Dispose();
    }

    private void Move(byte[] buffer, Owner from, Owner to)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (!_owners.TryGetValue(buffer, out var current))
        {
            throw new InvalidOperationException("The buffer does not belong to this exchange.");
        }

        if (current != from || !_owners.TryUpdate(buffer, to, from))
        {
            throw new InvalidOperationException($"The buffer is {current}, expected {from}.");
        }
    }
}

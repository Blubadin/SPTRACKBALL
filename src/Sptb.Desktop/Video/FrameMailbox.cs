using Sptb.Media.Playback;

namespace Sptb.Desktop.Video;

/// <summary>One copied frame.</summary>
public sealed class FrameBuffer
{
    /// <summary>Gets the 0-based frame index.</summary>
    public long Index { get; internal set; }

    /// <summary>Gets the width in pixels.</summary>
    public int Width { get; internal set; }

    /// <summary>Gets the height in pixels.</summary>
    public int Height { get; internal set; }

    /// <summary>Gets the bytes per row.</summary>
    public int Stride { get; internal set; }

    /// <summary>Gets the BGRA32 pixels (may be longer than <see cref="Stride"/> × <see cref="Height"/>).</summary>
    public byte[] Pixels { get; internal set; } = [];
}

/// <summary>
/// Latest-frame hand-over from the player thread to the UI thread. <see cref="Post"/> copies the player's buffer (valid only during the event) into a buffer the UI does not
/// hold; <see cref="TryTake"/> hands the newest one to the UI, which gives it back with <see cref="Return"/>. Older frames that were never taken are dropped (the UI shows the
/// newest), so a slow UI never queues frames. At most three buffers exist: the one being written, the pending one and the one the UI reads.
/// </summary>
public sealed class FrameMailbox
{
    private readonly Lock _gate = new();
    private FrameBuffer? _pending;
    private FrameBuffer? _spare;

    /// <summary>Copies the frame (call from the <see cref="IVideoPlayer.FrameShown"/> handler).</summary>
    public void Post(FrameShownEventArgs frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var length = frame.Stride * frame.Height;

        // 1) Reserve a buffer under the lock: the spare, else the pending frame nobody took yet (it is about to be replaced anyway, so it is taken out of the
        //    mailbox first); never the one the UI holds. Nobody else can see the reserved buffer while it is written.
        FrameBuffer buffer;
        lock (_gate)
        {
            if (_spare is not null)
            {
                buffer = _spare;
                _spare = null;
            }
            else if (_pending is not null)
            {
                buffer = _pending;
                _pending = null;
            }
            else
            {
                buffer = new FrameBuffer();
            }
        }

        // 2) Copy outside the lock (a 4K frame is ~33 MB), so the UI thread's TryTake/Return never waits for it.
        if (buffer.Pixels.Length < length)
        {
            buffer.Pixels = new byte[length];
        }

        frame.Bgra.Span[..Math.Min(length, frame.Bgra.Length)].CopyTo(buffer.Pixels);
        buffer.Index = frame.FrameIndex;
        buffer.Width = frame.Width;
        buffer.Height = frame.Height;
        buffer.Stride = frame.Stride;

        // 3) Publish it; a frame published meanwhile by another thread becomes the spare.
        lock (_gate)
        {
            if (_pending is not null)
            {
                _spare ??= _pending;
            }

            _pending = buffer;
        }
    }

    /// <summary>Takes the newest posted frame, or null. Give it back with <see cref="Return"/> when done.</summary>
    public FrameBuffer? TryTake()
    {
        lock (_gate)
        {
            var taken = _pending;
            _pending = null;
            return taken;
        }
    }

    /// <summary>Gives a taken buffer back for reuse.</summary>
    public void Return(FrameBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        lock (_gate)
        {
            _spare ??= buffer;
        }
    }
}

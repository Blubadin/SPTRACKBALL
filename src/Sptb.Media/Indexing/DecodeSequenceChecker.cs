using System.Globalization;

namespace Sptb.Media.Indexing;

/// <summary>
/// Checks every decoded frame against the index: its PTS must be in the index exactly, frames must arrive one by
/// one without gaps, and the decoder must end exactly at the last index frame. Any difference throws
/// <see cref="FrameIndexMismatchException"/> (capsule T05m: the decoded count must equal the index count).
/// </summary>
internal sealed class DecodeSequenceChecker
{
    private readonly FrameIndex _index;
    private int _expectedFirst;

    public DecodeSequenceChecker(FrameIndex index)
    {
        _index = index ?? throw new ArgumentNullException(nameof(index));
        LastFrame = -1;
    }

    /// <summary>Last frame accepted since the last seek; -1 right after a seek.</summary>
    public int LastFrame { get; private set; }

    /// <summary>
    /// Starts a new decode run at a keyframe. The first frame accepted must be exactly <paramref name="expectedFirstFrame"/>:
    /// open-GOP leading frames (PTS below the keyframe, possibly broken) are dropped by the decoder before they get here.
    /// </summary>
    public void ResetAfterSeek(int expectedFirstFrame)
    {
        _expectedFirst = expectedFirstFrame;
        LastFrame = -1;
    }

    /// <summary>Accepts the next decoded frame and returns its index.</summary>
    public int Accept(long pts)
    {
        var frame = _index.IndexOfPts(pts);
        if (frame < 0)
        {
            throw new FrameIndexMismatchException(string.Create(
                CultureInfo.InvariantCulture,
                $"The decoder produced a frame with PTS {pts}, which is not in the frame index ({_index.FrameCount} frames)."));
        }

        if (LastFrame < 0)
        {
            if (frame != _expectedFirst)
            {
                throw new FrameIndexMismatchException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"After seeking, the first decoded frame was {frame} but exactly frame {_expectedFirst} was expected first."));
            }
        }
        else if (frame != LastFrame + 1)
        {
            throw new FrameIndexMismatchException(string.Create(
                CultureInfo.InvariantCulture,
                $"The decoder produced frame {frame} after frame {LastFrame}; the frame index and the decoded frames disagree."));
        }

        LastFrame = frame;
        return frame;
    }

    /// <summary>The decoder has no more frames: that must be exactly after the last index frame.</summary>
    public void AcceptEndOfStream()
    {
        if (LastFrame != _index.FrameCount - 1)
        {
            throw new FrameIndexMismatchException(string.Create(
                CultureInfo.InvariantCulture,
                $"The decoder ended after frame {LastFrame} but the frame index has {_index.FrameCount} frames."));
        }
    }
}

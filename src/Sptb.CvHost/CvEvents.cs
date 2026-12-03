namespace Sptb.CvHost;

/// <summary>One thing that happened in a CV run: a message of the CV process (cv-io-v1 §4) or something the host noticed.</summary>
public abstract record CvEvent;

/// <summary><c>started</c> (once, after hashing and indexing).</summary>
/// <param name="Contract">Contract version of the process (<c>cv-io-v1</c>).</param>
/// <param name="VideoId">SHA-256 the CV computed for the video.</param>
/// <param name="TotalFrames">The CV's <c>index_frame_count</c>.</param>
/// <param name="Device">The device that is really used (<c>cpu</c>, <c>dml</c>, <c>cuda</c>).</param>
/// <param name="Providers">ONNX Runtime providers of the session.</param>
/// <param name="ResumeFrom">First frame this process works on (0 for a fresh run).</param>
public sealed record CvStarted(string Contract, string VideoId, long TotalFrames, string Device, IReadOnlyList<string> Providers, long ResumeFrom) : CvEvent;

/// <summary><c>progress</c>. Stages <c>hash</c> and <c>index</c> come before <see cref="CvStarted"/> and count bytes or packets (<see cref="Done"/>, <see cref="Total"/>);
/// <c>detect</c>, <c>track</c>, <c>team</c> and <c>write</c> count frames (<see cref="Frame"/>, <see cref="Total"/>).</summary>
/// <param name="Stage">Stage name.</param>
/// <param name="Done">Bytes or packets done (stages hash/index).</param>
/// <param name="Total">Total for the stage; null when the CV does not know it (index of a file without a frame count).</param>
/// <param name="Frame">Frames done (later stages).</param>
/// <param name="Fps">Frames per second measured by the CV.</param>
/// <param name="EtaSeconds">Estimated seconds left; null when unknown.</param>
public sealed record CvProgress(string Stage, long? Done, long? Total, long? Frame, double? Fps, double? EtaSeconds) : CvEvent
{
    /// <summary>Share of the stage that is done (0..1), or null when it cannot be told.</summary>
    public double? Fraction => (Done ?? Frame, Total) switch
    {
        ({ } done, { } total) when total > 0 => Math.Clamp((double)done / total, 0.0, 1.0),
        _ => null,
    };
}

/// <summary><c>warning</c> (for example <c>provider_fallback</c>).</summary>
/// <param name="Code">Warning code.</param>
/// <param name="Message">English text from the CV.</param>
public sealed record CvWarning(string Code, string Message) : CvEvent;

/// <summary><c>completed</c>.</summary>
/// <param name="OutDir">The result folder the CV reports.</param>
/// <param name="FramesDone">Frames processed.</param>
/// <param name="ElapsedSeconds">Seconds the CV worked.</param>
public sealed record CvCompleted(string OutDir, long FramesDone, double ElapsedSeconds) : CvEvent;

/// <summary><c>cancelled</c>.</summary>
/// <param name="FramesDone">Frames processed before the stop.</param>
/// <param name="Resumable">A checkpoint was written and the run can continue with <c>--resume</c>.</param>
public sealed record CvCancelled(long FramesDone, bool Resumable) : CvEvent;

/// <summary><c>failed</c>.</summary>
/// <param name="Code">One of the codes of cv-io-v1 §4.</param>
/// <param name="Message">English text from the CV.</param>
/// <param name="Resumable">The run can continue with <c>--resume</c>.</param>
public sealed record CvFailed(string Code, string Message, bool Resumable) : CvEvent;

/// <summary>A stdout line that is not a valid cv-io-v1 message (not JSON, wrong shape, wrong field type). Reported and skipped; the run goes on.</summary>
/// <param name="Line">The line, cut to 200 characters.</param>
/// <param name="Reason">What is wrong with it (English).</param>
public sealed record CvProtocolError(string Line, string Reason) : CvEvent;

/// <summary>The CV said nothing for longer than the stall timeout; the whole process tree is being killed (T15 item 3).</summary>
/// <param name="SilentSeconds">How long it had been silent.</param>
public sealed record CvStalled(double SilentSeconds) : CvEvent;

namespace Sptb.Media.Playback;

/// <summary>
/// Frame-exact video player contract shared by Sptb.Media (implementation, T05m) and
/// Sptb.Desktop (VideoSurface, T05). Frame index = 0-based ordinal of decoded frames in
/// presentation (PTS) order of the primary video stream (MASTER §3 invariant 2, domain-v1 §2).
/// </summary>
/// <remarks>
/// Threading and ordering rules (all implementations):
/// <list type="bullet">
/// <item>A new <see cref="SeekAsync"/> or <see cref="StepAsync"/> supersedes one still pending: the
/// earlier task completes with <see cref="OperationCanceledException"/>. Calls are never queued.</item>
/// <item>Seek/Step while playing pauses playback first, then shows the requested frame.</item>
/// <item>A target outside [0, FrameCount-1] throws <see cref="ArgumentOutOfRangeException"/>;
/// Step clamps nothing and follows the same rule.</item>
/// <item>Calling any member before a successful <see cref="OpenAsync"/> throws <see cref="InvalidOperationException"/>.</item>
/// </list>
/// </remarks>
public interface IVideoPlayer : IDisposable
{
    /// <summary>
    /// Opens a file by absolute path and builds (or loads the cached) frame index. Rotated videos
    /// (non-zero display rotation) are rejected with <see cref="NotSupportedException"/>.
    /// </summary>
    Task<VideoInfo> OpenAsync(string absolutePath, IProgress<double>? indexProgress, CancellationToken cancellationToken);

    /// <summary>Information about the open file, or null when nothing is open.</summary>
    VideoInfo? Info { get; }

    /// <summary>
    /// Index of the frame most recently delivered through <see cref="FrameShown"/>; -1 before the first frame.
    /// This is the decoder's view. Tagging must use the frame the UI actually presented, which
    /// VideoSurface (T05) reports from the frame it last painted.
    /// </summary>
    long CurrentFrame { get; }

    /// <summary>True while playing.</summary>
    bool IsPlaying { get; }

    /// <summary>Playback speed multiplier, 0.25 to 2.0; other values throw <see cref="ArgumentOutOfRangeException"/>.</summary>
    double Speed { get; set; }

    /// <summary>Decodes and shows exactly <paramref name="frame"/>.</summary>
    Task SeekAsync(long frame, CancellationToken cancellationToken);

    /// <summary>Moves by <paramref name="delta"/> frames (negative = backwards) and shows that frame.</summary>
    Task StepAsync(int delta, CancellationToken cancellationToken);

    /// <summary>Starts playback from <see cref="CurrentFrame"/>.</summary>
    void Play();

    /// <summary>Pauses playback, keeping the current frame on screen.</summary>
    void Pause();

    /// <summary>
    /// Raised for every frame that becomes the displayed frame, on a background thread. The buffer in the
    /// event args is only valid until the handler returns: handlers must copy the pixels and return
    /// without blocking (never call Dispatcher.Invoke; use BeginInvoke after copying). Blocking can
    /// deadlock against Seek, Step or Dispose.
    /// </summary>
    event EventHandler<FrameShownEventArgs>? FrameShown;

    /// <summary>Raised when playback starts, pauses, or stops at the last frame.</summary>
    event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;

    /// <summary>
    /// Exports frames [<paramref name="startFrame"/>, <paramref name="endFrame"/>] (inclusive) to MP4.
    /// Tries <paramref name="preferredEncoder"/> first, then the others in <see cref="ClipEncoder"/> order,
    /// and returns the encoder that was actually used. When every encoder fails it throws
    /// <see cref="ClipExportException"/> listing each encoder tried and its error.
    /// </summary>
    Task<ClipEncoder> ExportClipAsync(
        long startFrame,
        long endFrame,
        string outputPath,
        ClipEncoder preferredEncoder,
        IProgress<double>? progress,
        CancellationToken cancellationToken);
}

namespace Sptb.Media.Playback;

/// <summary>
/// Frame-exact video player contract shared by Sptb.Media (implementation, T05m) and
/// Sptb.Desktop (VideoSurface, T05). Frame index = 0-based ordinal of decoded frames in
/// presentation (PTS) order of the primary video stream (MASTER §3 invariant 2).
/// </summary>
public interface IVideoPlayer : IDisposable
{
    /// <summary>Opens a file by absolute path and builds (or loads cached) the frame index.</summary>
    Task<VideoInfo> OpenAsync(string absolutePath, CancellationToken cancellationToken);

    /// <summary>Information about the open file, or null when nothing is open.</summary>
    VideoInfo? Info { get; }

    /// <summary>Index of the frame that was last delivered through <see cref="FrameShown"/>; -1 before the first frame.</summary>
    long CurrentFrame { get; }

    /// <summary>True while playing.</summary>
    bool IsPlaying { get; }

    /// <summary>Playback speed multiplier, 0.25 to 2.0.</summary>
    double Speed { get; set; }

    /// <summary>Decodes and shows exactly <paramref name="frame"/>.</summary>
    Task SeekAsync(long frame, CancellationToken cancellationToken);

    /// <summary>Moves by <paramref name="delta"/> frames (negative = backwards) and shows that frame.</summary>
    Task StepAsync(int delta, CancellationToken cancellationToken);

    /// <summary>Starts playback from <see cref="CurrentFrame"/>.</summary>
    void Play();

    /// <summary>Pauses playback, keeping the current frame on screen.</summary>
    void Pause();

    /// <summary>Raised for every frame that becomes the displayed frame. Raised on a background thread.</summary>
    event EventHandler<FrameShownEventArgs>? FrameShown;

    /// <summary>
    /// Exports frames [<paramref name="startFrame"/>, <paramref name="endFrame"/>] (inclusive) to MP4.
    /// Tries <paramref name="preferredEncoder"/> first, then the others in <see cref="ClipEncoder"/> order,
    /// and returns the encoder that was actually used.
    /// </summary>
    Task<ClipEncoder> ExportClipAsync(
        long startFrame,
        long endFrame,
        string outputPath,
        ClipEncoder preferredEncoder,
        IProgress<double>? progress,
        CancellationToken cancellationToken);
}

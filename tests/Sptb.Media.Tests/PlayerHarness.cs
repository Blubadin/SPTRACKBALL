using System.Collections.Concurrent;
using Sptb.Media.Playback;

namespace Sptb.Media.Tests;

/// <summary>Opens a player with a private index cache folder and records what FrameShown delivered.</summary>
internal sealed class PlayerHarness : IDisposable
{
    private readonly string _cacheDir;

    public PlayerHarness(bool reuseVideoId = true, Func<ClipEncoder, string>? encoderNames = null, string? cacheDir = null)
    {
        _cacheDir = cacheDir ?? NewTempDir();
        OwnsCache = cacheDir is null;
        Player = new FfmpegVideoPlayer(new FfmpegPlayerOptions
        {
            IndexCacheDirectory = _cacheDir,
            FrameCacheBytes = 256L * 1024 * 1024,
            ReuseVideoIdForUnchangedFile = reuseVideoId,
            EncoderNameOverride = encoderNames,
        });
        Player.FrameShown += OnFrameShown;
        Player.PlaybackStateChanged += (_, e) => States.Enqueue((e.IsPlaying, e.ReachedEnd));
    }

    public FfmpegVideoPlayer Player { get; }

    public bool OwnsCache { get; }

    public string CacheDir => _cacheDir;

    public ConcurrentQueue<Shown> Frames { get; } = new();

    public ConcurrentQueue<(bool IsPlaying, bool ReachedEnd)> States { get; } = new();

    /// <summary>Optional extra work inside the handler (still copying and returning quickly).</summary>
    public Action<FrameShownEventArgs>? InHandler { get; set; }

    public Shown? Last { get; private set; }

    public static string NewTempDir() => Path.Combine(Path.GetTempPath(), "sptb-media-tests", Guid.NewGuid().ToString("N"));

    public async Task<Shown> SeekAsync(long frame)
    {
        await Player.SeekAsync(frame, CancellationToken.None);
        return Last!;
    }

    public async Task<Shown> StepAsync(int delta)
    {
        await Player.StepAsync(delta, CancellationToken.None);
        return Last!;
    }

    public void Dispose()
    {
        Player.Dispose();
        if (OwnsCache && Directory.Exists(_cacheDir))
        {
            Directory.Delete(_cacheDir, recursive: true);
        }
    }

    private void OnFrameShown(object? sender, FrameShownEventArgs e)
    {
        // Contract: the buffer is valid only inside the handler. Read what is needed now, do not keep it.
        var span = e.Bgra.Span;
        var barcode = Barcode.Read(span, e.Stride, e.Width, e.Height);
        InHandler?.Invoke(e);
        var shown = new Shown(e.FrameIndex, e.Pts, barcode, e.Width, e.Height);
        Last = shown;
        Frames.Enqueue(shown);
    }

    public sealed record Shown(long FrameIndex, long Pts, int Barcode, int Width, int Height);
}

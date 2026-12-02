using Sptb.Media.Playback;

namespace Sptb.Desktop.Video;

/// <summary>
/// Facts some players know beyond the <see cref="IVideoPlayer"/> v1.1 contract. The real player has them as members of <see cref="FfmpegVideoPlayer"/>;
/// the pages read them through this interface so they can be tested without FFmpeg.
/// </summary>
public interface IPlayerDiagnostics
{
    /// <summary>Gets a value indicating whether the VideoId of the open file is a full SHA-256 of its bytes (false: reused from the file fingerprint, not re-hashed).</summary>
    bool VideoIdFullyVerified { get; }

    /// <summary>Gets the error that stopped playback, or null.</summary>
    Exception? LastPlaybackError { get; }
}

/// <summary>Finds the <see cref="IPlayerDiagnostics"/> of a player.</summary>
public static class PlayerDiagnostics
{
    /// <summary>The diagnostics of <paramref name="player"/>, or null when the player does not report them (the UI then says UNKNOWN).</summary>
    public static IPlayerDiagnostics? For(IVideoPlayer player) => player switch
    {
        IPlayerDiagnostics diagnostics => diagnostics,
        FfmpegVideoPlayer ffmpeg => new FfmpegDiagnostics(ffmpeg),
        _ => null,
    };

    private sealed class FfmpegDiagnostics(FfmpegVideoPlayer player) : IPlayerDiagnostics
    {
        public bool VideoIdFullyVerified => player.VideoIdFullyVerified;

        public Exception? LastPlaybackError => player.LastPlaybackError;
    }
}

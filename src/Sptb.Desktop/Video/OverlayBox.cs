namespace Sptb.Desktop.Video;

/// <summary>What an overlay shape stands for (decides its colour token and label).</summary>
public enum OverlayKind
{
    /// <summary>A box of team A (token <c>Overlay.TeamA</c>).</summary>
    TeamA,

    /// <summary>A box of team B (token <c>Overlay.TeamB</c>).</summary>
    TeamB,

    /// <summary>A box whose team is unknown or neutral (token <c>Overlay.Unknown</c>).</summary>
    Unknown,
}

/// <summary>A rectangle drawn over the video, in source pixels of the frame (same origin as <see cref="LetterboxMapper"/>).</summary>
/// <param name="Kind">What the box stands for.</param>
/// <param name="X">Left edge in source pixels.</param>
/// <param name="Y">Top edge in source pixels.</param>
/// <param name="Width">Width in source pixels.</param>
/// <param name="Height">Height in source pixels.</param>
/// <param name="Label">Optional custom label (e.g. CV track ID); null uses the default localized kind label.</param>
public sealed record OverlayBox(OverlayKind Kind, double X, double Y, double Width, double Height, string? Label = null);

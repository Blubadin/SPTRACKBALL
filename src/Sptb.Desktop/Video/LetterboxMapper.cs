// Copied from SportScout v2 src/SportScout.Media/LetterboxMapper.cs (read-only reference, C:\dev\SportScout); namespace changed to Sptb.Desktop.Video.
// SPTRACKBALL keeps the overlay mapping in Desktop (T05 owns it); the player contract (Sptb.Media.Playback) has no rotation, so callers pass 0.
namespace Sptb.Desktop.Video;

/// <summary>
/// Maps source pixels (origin = top-left corner of the top-left pixel of the frame, centre of pixel (i, j) = (i + 0.5, j + 0.5), the image spans [0, W] × [0, H]) to a
/// control that shows the frame turned by <paramref name="RotationCw"/> (clockwise, 0/90/180/270), uniformly scaled and centred (letterbox / pillarbox), and back.
/// The decode size does not matter: a scaled frame still spans the same rectangle.
/// </summary>
/// <param name="SourceWidth">Frame width in source pixels.</param>
/// <param name="SourceHeight">Frame height in source pixels.</param>
/// <param name="ControlWidth">Width of the control that shows the frame.</param>
/// <param name="ControlHeight">Height of the control that shows the frame.</param>
/// <param name="RotationCw">Display rotation, clockwise degrees.</param>
public readonly record struct LetterboxMapper(double SourceWidth, double SourceHeight, double ControlWidth, double ControlHeight, int RotationCw = 0)
{
    private bool Turned => RotationCw is 90 or 270;

    /// <summary>Gets the displayed (rotated) frame width in source pixels.</summary>
    public double DisplayWidth => Turned ? SourceHeight : SourceWidth;

    /// <summary>Gets the displayed (rotated) frame height in source pixels.</summary>
    public double DisplayHeight => Turned ? SourceWidth : SourceHeight;

    /// <summary>Gets the source-pixel to control-unit scale; 0 when either size is empty.</summary>
    public double Scale => SourceWidth > 0 && SourceHeight > 0 && ControlWidth > 0 && ControlHeight > 0
        ? Math.Min(ControlWidth / DisplayWidth, ControlHeight / DisplayHeight)
        : 0;

    /// <summary>Gets the left bar width.</summary>
    public double OffsetX => (ControlWidth - (DisplayWidth * Scale)) / 2;

    /// <summary>Gets the top bar height.</summary>
    public double OffsetY => (ControlHeight - (DisplayHeight * Scale)) / 2;

    /// <summary>Gets the rectangle the video occupies in the control: (x, y, width, height).</summary>
    public (double X, double Y, double Width, double Height) VideoRect => (OffsetX, OffsetY, DisplayWidth * Scale, DisplayHeight * Scale);

    /// <summary>Maps a source-pixel point to control units.</summary>
    public (double X, double Y) SourceToControl(double x, double y)
    {
        var (u, v) = RotationCw switch
        {
            90 => (SourceHeight - y, x),
            180 => (SourceWidth - x, SourceHeight - y),
            270 => (y, SourceWidth - x),
            _ => (x, y),
        };
        return (OffsetX + (u * Scale), OffsetY + (v * Scale));
    }

    /// <summary>Inverse of <see cref="SourceToControl"/>; null when the control is empty. Points outside the video map outside [0, W] × [0, H].</summary>
    public (double X, double Y)? ControlToSource(double x, double y)
    {
        if (Scale <= 0)
        {
            return null;
        }

        var u = (x - OffsetX) / Scale;
        var v = (y - OffsetY) / Scale;
        return RotationCw switch
        {
            90 => (v, SourceHeight - u),
            180 => (SourceWidth - u, SourceHeight - v),
            270 => (SourceWidth - v, u),
            _ => (u, v),
        };
    }
}

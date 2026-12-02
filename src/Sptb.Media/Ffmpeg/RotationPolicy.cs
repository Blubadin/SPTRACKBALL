namespace Sptb.Media.Ffmpeg;

/// <summary>IVideoPlayer v1.1: rotated video (non-zero display rotation) is not supported.</summary>
internal static class RotationPolicy
{
    /// <param name="degrees">Rotation from the display matrix; null when the stream has none, NaN when the matrix is not a rotation.</param>
    internal static void EnsureNotRotated(double? degrees)
    {
        if (degrees is not { } value || double.IsNaN(value))
        {
            return;
        }

        var turned = Math.Round(value) % 360;
        if (turned != 0)
        {
            throw new NotSupportedException(
                $"The video has a display rotation of {value:0.##} degrees. Rotated video is not supported; re-encode it upright first.");
        }
    }
}

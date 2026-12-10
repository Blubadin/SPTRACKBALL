using Sptb.Domain;

namespace Sptb.Analytics.Calibration;

/// <summary>
/// A way to turn picture points into pitch points and back (T16p). Both directions give null for a point that cannot be used: not a number, behind the camera, or so far round a curved
/// panorama that the model says nothing sensible. Implemented by <see cref="HomographyMap"/> (the T16 homography) and <see cref="CylinderModel"/> (a curved panorama).
/// </summary>
public interface ICalibrationMap
{
    /// <summary>Maps a picture point (pixels) to the pitch (metres); null when it cannot be used.</summary>
    /// <param name="x">Picture x.</param>
    /// <param name="y">Picture y.</param>
    /// <returns>The pitch point, or null.</returns>
    PitchPoint? ImageToPitch(double x, double y);

    /// <summary>Maps a pitch point (metres) to the picture (pixels); null when it cannot be used.</summary>
    /// <param name="x">Pitch X.</param>
    /// <param name="y">Pitch Y.</param>
    /// <returns>The picture point, or null.</returns>
    ImagePoint? PitchToImage(double x, double y);
}

/// <summary>The T16 homography as an <see cref="ICalibrationMap"/>. The picture-to-pitch direction is exactly what the projector did before T16p (w must be positive, then <see cref="Homography.Apply"/>).</summary>
public sealed class HomographyMap : ICalibrationMap
{
    private readonly Homography _imageToPitch;
    private readonly Homography? _pitchToImage;

    /// <summary>Wraps a fitted image-to-pitch homography.</summary>
    /// <param name="imageToPitch">The homography (w positive in front of the camera, as <see cref="Homography.Fit"/> makes it).</param>
    public HomographyMap(Homography imageToPitch)
    {
        _imageToPitch = imageToPitch ?? throw new ArgumentNullException(nameof(imageToPitch));
        _pitchToImage = imageToPitch.Inverse();
    }

    /// <inheritdoc />
    public PitchPoint? ImageToPitch(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !(_imageToPitch.W(x, y) > 0) || _imageToPitch.Apply(x, y) is not { } mapped)
        {
            return null;
        }

        return new PitchPoint(mapped.X, mapped.Y);
    }

    /// <inheritdoc />
    public ImagePoint? PitchToImage(double x, double y)
    {
        if (_pitchToImage is null || !double.IsFinite(x) || !double.IsFinite(y) || !(_pitchToImage.W(x, y) > 0) || _pitchToImage.Apply(x, y) is not { } mapped)
        {
            return null;
        }

        return new ImagePoint(mapped.X, mapped.Y);
    }
}

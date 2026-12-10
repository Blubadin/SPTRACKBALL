using Sptb.Domain;

namespace Sptb.Analytics.Calibration;

/// <summary>Draws the pitch lines back over the picture: the lines of <see cref="PitchModel.Lines"/> go through the inverse of the calibration (pitch to picture).</summary>
public static class CalibrationOverlay
{
    /// <summary>Largest picture coordinate (in pixels) that is still drawn; points further out are cut away so the drawing never gets absurd numbers.</summary>
    public const double MaxCoordinate = 1e6;

    /// <summary>
    /// Maps <paramref name="lines"/> (pitch metres) to the picture with the inverse of <paramref name="imageToPitch"/>. A line is cut where a point would be behind the camera (w not positive) or too far away;
    /// pieces with fewer than two points are dropped. Returns nothing when the homography cannot be inverted.
    /// </summary>
    /// <param name="imageToPitch">The image-to-pitch homography of a calibration (fitted, so w is positive in front of the camera).</param>
    /// <param name="lines">The lines in pitch metres.</param>
    /// <returns>Polylines in picture pixels.</returns>
    public static IReadOnlyList<IReadOnlyList<ImagePoint>> ProjectLines(Homography imageToPitch, IReadOnlyList<IReadOnlyList<PitchPoint>> lines)
    {
        ArgumentNullException.ThrowIfNull(imageToPitch);
        ArgumentNullException.ThrowIfNull(lines);
        var pitchToImage = imageToPitch.Inverse();
        var result = new List<IReadOnlyList<ImagePoint>>();
        if (pitchToImage is null)
        {
            return result;
        }

        foreach (var line in lines)
        {
            var piece = new List<ImagePoint>();
            foreach (var point in line)
            {
                if (pitchToImage.W(point.X, point.Y) > 0 && pitchToImage.Apply(point.X, point.Y) is { } image
                    && Math.Abs(image.X) <= MaxCoordinate && Math.Abs(image.Y) <= MaxCoordinate)
                {
                    piece.Add(new ImagePoint(image.X, image.Y));
                }
                else
                {
                    Flush(piece, result);
                }
            }

            Flush(piece, result);
        }

        return result;
    }

    /// <summary>Longest piece, in metres, a straight pitch segment is cut into before it goes through a curved model (a straight line is curved in the picture, so its two ends are not enough).</summary>
    public const double MaxSegmentM = 1.0;

    /// <summary>
    /// Maps <paramref name="lines"/> (pitch metres) to the picture with the pitch-to-picture direction of <paramref name="map"/>. Every segment is cut into pieces of at most <see cref="MaxSegmentM"/> so a model that
    /// curves straight lines (T16p cylinder) draws them curved. A line is cut where a point cannot be used or is too far away; pieces with fewer than two points are dropped.
    /// </summary>
    /// <param name="map">The map of a fitted calibration.</param>
    /// <param name="lines">The lines in pitch metres.</param>
    /// <returns>Polylines in picture pixels.</returns>
    public static IReadOnlyList<IReadOnlyList<ImagePoint>> ProjectLines(ICalibrationMap map, IReadOnlyList<IReadOnlyList<PitchPoint>> lines)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(lines);
        var result = new List<IReadOnlyList<ImagePoint>>();
        foreach (var line in lines)
        {
            var piece = new List<ImagePoint>();
            for (var i = 0; i < line.Count; i++)
            {
                // the first point as it is, then every later segment in pieces of at most MaxSegmentM
                var steps = i == 0 ? 0 : Math.Max(1, (int)Math.Ceiling(double.Hypot(line[i].X - line[i - 1].X, line[i].Y - line[i - 1].Y) / MaxSegmentM));
                for (var s = i == 0 ? 0 : 1; s <= steps || (i == 0 && s == 0); s++)
                {
                    var x = line[i].X;
                    var y = line[i].Y;
                    if (i > 0)
                    {
                        var t = (double)s / steps;
                        x = line[i - 1].X + ((line[i].X - line[i - 1].X) * t);
                        y = line[i - 1].Y + ((line[i].Y - line[i - 1].Y) * t);
                    }

                    if (map.PitchToImage(x, y) is { } image && Math.Abs(image.X) <= MaxCoordinate && Math.Abs(image.Y) <= MaxCoordinate)
                    {
                        piece.Add(image);
                    }
                    else
                    {
                        Flush(piece, result);
                    }

                    if (i == 0)
                    {
                        break;
                    }
                }
            }

            Flush(piece, result);
        }

        return result;
    }

    private static void Flush(List<ImagePoint> piece, List<IReadOnlyList<ImagePoint>> result)
    {
        if (piece.Count >= 2)
        {
            result.Add([.. piece]);
        }

        piece.Clear();
    }
}

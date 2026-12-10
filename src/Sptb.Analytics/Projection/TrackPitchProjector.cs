using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Sptb.Analytics.Calibration;
using Sptb.Domain;

namespace Sptb.Analytics.Projection;

/// <summary>The pitch position worked out from one foot point, and whether it lies inside the pitch (domain-v1.6). Both are UNKNOWN together, with the same reason.</summary>
/// <param name="Pitch">Pitch metres, or UNKNOWN: <see cref="UnknownReason.NoCalibration"/> (no calibration can be used for the frame) or <see cref="UnknownReason.Ambiguous"/> (behind the camera, not a number, or two calibrations claim the frame).</param>
/// <param name="InPitch">0 ≤ X ≤ L and 0 ≤ Y ≤ W (a point on a line counts as inside), or UNKNOWN for the same reason as <paramref name="Pitch"/>.</param>
public readonly record struct PitchProjection(Known<PitchPoint> Pitch, Known<bool> InPitch);

/// <summary>
/// Converts the foot point of a track point to pitch metres (domain-v1 section 4 rows Calibration / TrackPoint, v1.5 and v1.6). Pure: no storage, no clock.
/// <list type="bullet">
/// <item>A calibration is used only when it is <b>valid now</b>: its row says valid, <see cref="CalibrationEvaluator"/> still says valid for the pitch size the match has confirmed at this moment, and
/// <see cref="Homography.FromValues"/> makes a matrix from its nine stored numbers (nine zeros or a singular matrix give none). Everything else stays UNKNOWN(<see cref="UnknownReason.NoCalibration"/>).</item>
/// <item>A frame belongs to the calibration whose <c>ValidSpan</c> holds it. Calibrations of one video must not overlap; if two usable ones do, the frames they share are
/// UNKNOWN(<see cref="UnknownReason.Ambiguous"/>) and nothing is chosen.</item>
/// <item>A point that maps behind the camera (w ≤ 0) or to a number that is not finite is UNKNOWN(<see cref="UnknownReason.Ambiguous"/>). A position outside the pitch is real data and is kept.</item>
/// </list>
/// </summary>
public sealed class TrackPitchProjector
{
    /// <summary>Version of the method. It is part of the fingerprint, so a change of the method makes every video compute again.</summary>
    public const string AlgorithmVersion = "pitch-projection-v1";

    /// <summary>Rounding allowance of <c>InPitch</c> in metres: a point 1 micrometre outside a line still counts as on it (the stored matrix has 15 digits). It never moves the position itself.</summary>
    public const double LineToleranceM = 1e-6;

    private static readonly Known<PitchPoint> NoPitch = Known.Unknown<PitchPoint>(UnknownReason.NoCalibration);
    private static readonly Known<bool> NoInPitch = Known.Unknown<bool>(UnknownReason.NoCalibration);
    private static readonly Known<PitchPoint> AmbiguousPitch = Known.Unknown<PitchPoint>(UnknownReason.Ambiguous);
    private static readonly Known<bool> AmbiguousInPitch = Known.Unknown<bool>(UnknownReason.Ambiguous);

    private readonly Usable[] _usable;
    private readonly double _length;
    private readonly double _width;

    private TrackPitchProjector(Usable[] usable, double length, double width, string fingerprintInput)
    {
        _usable = usable;
        _length = length;
        _width = width;
        FingerprintInput = fingerprintInput;
        Fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprintInput)));
    }

    /// <summary>Gets the SHA-256 (64 lower-case hex digits) of <see cref="FingerprintInput"/>: the same for the same inputs on every run and machine, whatever the order of the calibrations.</summary>
    public string Fingerprint { get; }

    /// <summary>Gets the text the fingerprint is made of (for tests and logs): the method version, the picture size, the pitch size and, for each calibration that can be used, its id, frames and matrix.</summary>
    public string FingerprintInput { get; }

    /// <summary>Gets how many calibrations can be used.</summary>
    public int UsableCalibrationCount => _usable.Length;

    /// <summary>
    /// Takes the calibrations of a video and the pitch size the match has confirmed, and keeps those that can be used (see the class remarks). Never throws for bad data.
    /// </summary>
    /// <param name="calibrations">Every stored calibration of the video.</param>
    /// <param name="pitchLengthM">Confirmed pitch length (UNKNOWN until a person confirms it).</param>
    /// <param name="pitchWidthM">Confirmed pitch width.</param>
    /// <param name="imageWidthPx">Picture width in pixels.</param>
    /// <param name="imageHeightPx">Picture height in pixels.</param>
    /// <returns>The projector.</returns>
    public static TrackPitchProjector Create(IReadOnlyList<Sptb.Domain.Calibration> calibrations, Known<double> pitchLengthM, Known<double> pitchWidthM, double imageWidthPx, double imageHeightPx)
    {
        ArgumentNullException.ThrowIfNull(calibrations);
        var lengthKnown = pitchLengthM.TryGetValue(out var length);
        var widthKnown = pitchWidthM.TryGetValue(out var width);
        var sizeKnown = lengthKnown && widthKnown && PitchModel.IsUsableSize(length, width);
        var usable = new List<Usable>();
        if (sizeKnown)
        {
            foreach (var calibration in calibrations)
            {
                if (TryUse(calibration, pitchLengthM, pitchWidthM, imageWidthPx, imageHeightPx) is { } use)
                {
                    usable.Add(use);
                }
            }
        }

        usable.Sort((a, b) =>
        {
            var byStart = a.Span.Start.CompareTo(b.Span.Start);
            if (byStart != 0) return byStart;
            var byEnd = a.Span.End.CompareTo(b.Span.End);
            return byEnd != 0 ? byEnd : string.CompareOrdinal(a.Id.ToString("D"), b.Id.ToString("D"));
        });

        var text = new StringBuilder();
        text.Append("algorithm=").Append(AlgorithmVersion).Append('\n');
        text.Append("image=").Append(Number(imageWidthPx)).Append('x').Append(Number(imageHeightPx)).Append('\n');
        text.Append("pitch=").Append(sizeKnown ? Number(length) + "x" + Number(width) : "UNKNOWN").Append('\n');
        foreach (var use in usable)
        {
            text.Append("calibration=").Append(use.Id.ToString("D")).Append('|').Append(use.Span.Start.ToString(CultureInfo.InvariantCulture)).Append('-').Append(use.Span.End.ToString(CultureInfo.InvariantCulture)).Append('|');
            if (use.Kind != CalibrationModelKind.Homography)
            {
                // a model other than the homography adds its kind and numbers; a homography row keeps the line it always had, so the stored claims of old projects stay true
                text.Append("kind=").Append(use.Kind).Append('|').Append(string.Join(',', use.Parameters.Select(Number))).Append('|');
            }

            text.Append(string.Join(',', use.Values.Select(Number))).Append('\n');
        }

        return new TrackPitchProjector([.. usable], sizeKnown ? length : 0, sizeKnown ? width : 0, text.ToString());
    }

    /// <summary>True when some usable calibration holds <paramref name="frame"/> (two of them count too).</summary>
    public bool Covers(long frame)
    {
        foreach (var use in _usable)
        {
            if (use.Span.Contains(frame)) return true;
        }

        return false;
    }

    /// <summary>The pitch position of <paramref name="foot"/> in <paramref name="frame"/>, or the UNKNOWN that says why not.</summary>
    /// <param name="frame">The frame of the track point.</param>
    /// <param name="foot">The foot point in picture pixels.</param>
    /// <returns>The position and whether it is inside the pitch.</returns>
    public PitchProjection Project(long frame, ImagePoint foot)
    {
        Usable? found = null;
        foreach (var use in _usable)
        {
            if (!use.Span.Contains(frame)) continue;
            if (found is not null) return new PitchProjection(AmbiguousPitch, AmbiguousInPitch); // two calibrations claim this frame: choose none
            found = use;
        }

        if (found is not { } calibration)
        {
            return new PitchProjection(NoPitch, NoInPitch);
        }

        if (calibration.Map.ImageToPitch(foot.X, foot.Y) is not { } mapped)
        {
            return new PitchProjection(AmbiguousPitch, AmbiguousInPitch);
        }

        var inside = mapped.X >= -LineToleranceM && mapped.X <= _length + LineToleranceM && mapped.Y >= -LineToleranceM && mapped.Y <= _width + LineToleranceM;
        return new PitchProjection(Known.Of(new PitchPoint(mapped.X, mapped.Y)), Known.Of(inside));
    }

    private static Usable? TryUse(Domain.Calibration calibration, Known<double> length, Known<double> width, double imageWidthPx, double imageHeightPx)
    {
        if (!calibration.IsValid || calibration.Homography is null)
        {
            return null;
        }

        ICalibrationMap map;
        IReadOnlyList<double> parameters = [];
        if (calibration.ModelKind == CalibrationModelKind.Homography)
        {
            if (Homography.FromValues(calibration.Homography) is not { } matrix)
            {
                return null;
            }

            map = new HomographyMap(matrix);
        }
        else if (calibration.ModelKind == CalibrationModelKind.Cylinder)
        {
            if (CylinderModel.FromStored(calibration.Homography, calibration.ModelParams, imageWidthPx) is not { } cylinder)
            {
                return null;
            }

            map = cylinder;
            parameters = [.. calibration.ModelParams];
        }
        else
        {
            return null; // a kind this version does not know is never used
        }

        var evaluation = CalibrationEvaluator.Evaluate(new CalibrationInput(calibration.Pairs, calibration.G1Side, length, width, imageWidthPx, imageHeightPx, calibration.ModelKind));
        return evaluation.IsValid ? new Usable(calibration.Id, calibration.ValidSpan, map, calibration.ModelKind, parameters, [.. calibration.Homography]) : null;
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private readonly record struct Usable(Guid Id, FrameSpan Span, ICalibrationMap Map, CalibrationModelKind Kind, IReadOnlyList<double> Parameters, IReadOnlyList<double> Values);
}

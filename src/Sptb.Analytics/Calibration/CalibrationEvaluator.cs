using Sptb.Domain;

namespace Sptb.Analytics.Calibration;

/// <summary>A reason a calibration is not valid (domain-v1 section 4). The page shows one line of Thai and English text for each.</summary>
public enum CalibrationIssue
{
    /// <summary>Fewer than four pairs are used for the computation (check points do not count).</summary>
    TooFewPairs,

    /// <summary>No four of the used points stand in general position (three on one line, or two on one spot).</summary>
    DegeneratePoints,

    /// <summary>The matrix is nearly singular.</summary>
    NearSingular,

    /// <summary>A clicked point would be behind the camera.</summary>
    PointBehindCamera,

    /// <summary>A coordinate is not a finite number.</summary>
    NonFiniteInput,

    /// <summary>The size of the picture is not known, so the pixel error cannot be judged.</summary>
    ImageSizeUnknown,

    /// <summary>Nobody has said which goal of the picture is G1.</summary>
    G1SideUnknown,

    /// <summary>The pitch size of the match is UNKNOWN (not confirmed by a person) or unusable.</summary>
    PitchSizeUnknown,

    /// <summary>A pair has a pitch point that is no ready-made point of the confirmed pitch size (the pairs were made for another size).</summary>
    PairsNotOnPitchModel,

    /// <summary>The reprojection error is above 0.5 % of the diagonal of the picture.</summary>
    ReprojectionTooLarge,

    /// <summary>The check points are off by more than 1.0 m on average.</summary>
    CheckErrorTooLarge,

    /// <summary>The pairs make a mirror image: the map from picture to pitch reverses orientation, so T1 and T2 (or G1 and G2) are swapped on exactly one axis.</summary>
    MirroredPairs,

    /// <summary>The curved (cylinder) model could not be fitted to the clicks: the iteration did not settle (T16p).</summary>
    ModelNotConverged,

    /// <summary>The clicks of the curved (cylinder) model span less than half the picture width, so the curve cannot be measured (T16p).</summary>
    ClicksTooNarrow,

    /// <summary>The curved model settled on a focal length that cannot be right (T16p).</summary>
    ModelImplausible,

    /// <summary>Some clicks lie outside the field of view of the curved model, about 160 degrees across (T16p).</summary>
    OutsideFieldOfView,
}

/// <summary>What <see cref="CalibrationEvaluator"/> works from.</summary>
/// <param name="Pairs">All pairs; those with <see cref="CalibrationPair.IsCheck"/> are only used to measure.</param>
/// <param name="G1Side">Which side of the picture holds G1.</param>
/// <param name="PitchLengthM">Pitch length of the match, Known only after a person confirmed it (domain-v1 section 3).</param>
/// <param name="PitchWidthM">Pitch width of the match, Known only after a person confirmed it.</param>
/// <param name="ImageWidthPx">Width of the picture in pixels.</param>
/// <param name="ImageHeightPx">Height of the picture in pixels.</param>
/// <param name="ModelKind">The model to fit: the T16 homography (default) or the curved-panorama cylinder (T16p).</param>
public sealed record CalibrationInput(
    IReadOnlyList<CalibrationPair> Pairs,
    Known<ImageSide> G1Side,
    Known<double> PitchLengthM,
    Known<double> PitchWidthM,
    double ImageWidthPx,
    double ImageHeightPx,
    CalibrationModelKind ModelKind = CalibrationModelKind.Homography);

/// <summary>The worked-out calibration: the homography, the two errors and whether it is valid, with every reason when it is not.</summary>
/// <param name="IsValid">True when every rule holds.</param>
/// <param name="Issues">Why it is not valid (empty when valid), in a fixed order.</param>
/// <param name="Homography">The image-to-pitch homography, null when none could be made. For the cylinder kind: the homography from the straightened picture to the pitch.</param>
/// <param name="HomographyValues">The nine values to store: the homography, or nine zeros when there is none (an invalid calibration is kept but never used to convert).</param>
/// <param name="ReprojectionErrorPx">Root mean square distance in pixels between the clicked points and the pitch points mapped back to the picture; <c>Unknown(NotApplicable)</c> with exactly four pairs.</param>
/// <param name="CheckErrorM">Mean distance in metres of the check points; <c>Unknown(NotObserved)</c> without check points.</param>
/// <param name="UsedPairCount">Pairs used for the computation.</param>
/// <param name="CheckPairCount">Check points.</param>
public sealed record CalibrationEvaluation(
    bool IsValid,
    IReadOnlyList<CalibrationIssue> Issues,
    Homography? Homography,
    IReadOnlyList<double> HomographyValues,
    Known<double> ReprojectionErrorPx,
    Known<double> CheckErrorM,
    int UsedPairCount,
    int CheckPairCount)
{
    /// <summary>Gets the model the result was made with (T16p).</summary>
    public CalibrationModelKind ModelKind { get; init; } = CalibrationModelKind.Homography;

    /// <summary>Gets the model numbers to store next to <see cref="HomographyValues"/>: empty for a homography, [focal length, axis row] for a cylinder (empty when there is no model).</summary>
    public IReadOnlyList<double> ModelParameters { get; init; } = [];

    /// <summary>Gets the picture-to-pitch map of the fitted model (both directions), or null when none could be made.</summary>
    public ICalibrationMap? Map { get; init; }
}

/// <summary>
/// The IsValid rules of a calibration (domain-v1 section 4, T16). Valid only when all hold: at least four used pairs in general position and a homography that can be inverted with every clicked point in front of the camera;
/// G1 side known; pitch size of the match Known; every pair on the ready-made points of that pitch size; reprojection error at most 0.5 % of the picture diagonal (when it can be computed); check error at most 1.0 m (when there are
/// check points). The two limits are PROPOSED (MASTER section 7) and are tuned after real clips are measured. Never throws for bad data.
/// </summary>
public static class CalibrationEvaluator
{
    /// <summary>Largest reprojection error as a fraction of the picture diagonal (PROPOSED).</summary>
    public const double MaxReprojectionFractionOfDiagonal = 0.005;

    /// <summary>Largest mean check error in metres (PROPOSED, MASTER section 7).</summary>
    public const double MaxCheckErrorM = 1.0;

    /// <summary>How close a pair's pitch point must be to a ready-made point of the pitch model.</summary>
    public const double LandmarkToleranceM = 1e-3;

    /// <summary>Works out the calibration.</summary>
    /// <param name="input">The pairs and the facts about the video and the match.</param>
    /// <returns>The evaluation.</returns>
    public static CalibrationEvaluation Evaluate(CalibrationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var issues = new List<CalibrationIssue>();
        var used = input.Pairs.Where(p => !p.IsCheck).ToList();
        var checks = input.Pairs.Where(p => p.IsCheck).ToList();
        if (input.ModelKind == CalibrationModelKind.Cylinder)
        {
            return EvaluateCylinder(input, used, checks);
        }

        var fit = Homography.Fit([.. used.Select(p => new PointCorrespondence(p.Image.X, p.Image.Y, p.Pitch.X, p.Pitch.Y))]);
        var h = fit.Homography;
        if (fit.Error is { } error)
        {
            issues.Add(error switch
            {
                HomographyErrorCode.TooFewPairs => CalibrationIssue.TooFewPairs,
                HomographyErrorCode.NonFinite => CalibrationIssue.NonFiniteInput,
                HomographyErrorCode.CollinearPoints => CalibrationIssue.DegeneratePoints,
                HomographyErrorCode.PointBehindCamera => CalibrationIssue.PointBehindCamera,
                _ => CalibrationIssue.NearSingular,
            });
        }

        var inverse = h?.Inverse();
        if (h is not null && inverse is null)
        {
            issues.Add(CalibrationIssue.NearSingular); // a matrix that cannot be inverted can neither measure the error nor convert back
        }

        if (h is not null && IsMirrored(h, used))
        {
            issues.Add(CalibrationIssue.MirroredPairs);
        }

        var imageOk = input.ImageWidthPx > 0 && input.ImageHeightPx > 0 && double.IsFinite(input.ImageWidthPx) && double.IsFinite(input.ImageHeightPx);
        if (!imageOk)
        {
            issues.Add(CalibrationIssue.ImageSizeUnknown);
        }

        if (!input.G1Side.IsKnown)
        {
            issues.Add(CalibrationIssue.G1SideUnknown);
        }

        PitchModel? model = null;
        if (input.PitchLengthM.TryGetValue(out var length) && input.PitchWidthM.TryGetValue(out var width))
        {
            model = PitchModel.Create(length, width);
        }

        if (model is null)
        {
            issues.Add(CalibrationIssue.PitchSizeUnknown);
        }
        else if (input.Pairs.Any(p => model.FindByPoint(p.Pitch, LandmarkToleranceM) is null))
        {
            issues.Add(CalibrationIssue.PairsNotOnPitchModel);
        }

        var reprojection = Known.Unknown<double>(UnknownReason.NoCalibration);
        if (h is not null && inverse is not null)
        {
            if (used.Count == 4)
            {
                reprojection = Known.Unknown<double>(UnknownReason.NotApplicable);
            }
            else if (ReprojectionRms(inverse, used) is { } rms)
            {
                reprojection = Known.Of(rms);
                if (imageOk && rms > MaxReprojectionFractionOfDiagonal * double.Hypot(input.ImageWidthPx, input.ImageHeightPx))
                {
                    issues.Add(CalibrationIssue.ReprojectionTooLarge);
                }
            }
            else
            {
                issues.Add(CalibrationIssue.PointBehindCamera);
            }
        }

        var check = Known.Unknown<double>(UnknownReason.NotObserved);
        if (checks.Count > 0)
        {
            check = Known.Unknown<double>(UnknownReason.NoCalibration);
            if (h is not null)
            {
                if (CheckMean(h, checks) is { } mean)
                {
                    check = Known.Of(mean);
                    if (mean > MaxCheckErrorM)
                    {
                        issues.Add(CalibrationIssue.CheckErrorTooLarge);
                    }
                }
                else
                {
                    issues.Add(CalibrationIssue.PointBehindCamera);
                }
            }
        }

        var distinct = issues.Distinct().ToList();
        double[] values = h is null ? new double[9] : [.. h.Values];
        return new CalibrationEvaluation(distinct.Count == 0, distinct, h, values, reprojection, check, used.Count, checks.Count)
        {
            Map = h is null ? null : new HomographyMap(h),
        };
    }

    /// <summary>The same rules for the curved-panorama model (T16p): the rules about the picture size, G1, the pitch size and the ready-made points are the ones of <see cref="Evaluate"/>; the fit, the orientation, the reprojection error and the check error go through the cylinder model.</summary>
    private static CalibrationEvaluation EvaluateCylinder(CalibrationInput input, List<CalibrationPair> used, List<CalibrationPair> checks)
    {
        var issues = new List<CalibrationIssue>();
        var imageOk = input.ImageWidthPx > 0 && input.ImageHeightPx > 0 && double.IsFinite(input.ImageWidthPx) && double.IsFinite(input.ImageHeightPx);
        CylinderModel? model = null;
        if (imageOk)
        {
            var fit = CylinderModel.Fit([.. used.Select(p => new PointCorrespondence(p.Image.X, p.Image.Y, p.Pitch.X, p.Pitch.Y))], input.ImageWidthPx, input.ImageHeightPx);
            model = fit.Model;
            if (fit.Error is { } error)
            {
                issues.Add(error switch
                {
                    HomographyErrorCode.TooFewPairs => CalibrationIssue.TooFewPairs,
                    HomographyErrorCode.NonFinite => CalibrationIssue.NonFiniteInput,
                    HomographyErrorCode.CollinearPoints => CalibrationIssue.DegeneratePoints,
                    HomographyErrorCode.PointBehindCamera => CalibrationIssue.PointBehindCamera,
                    HomographyErrorCode.NoConvergence => CalibrationIssue.ModelNotConverged,
                    HomographyErrorCode.ClicksTooNarrow => CalibrationIssue.ClicksTooNarrow,
                    HomographyErrorCode.ModelImplausible => CalibrationIssue.ModelImplausible,
                    HomographyErrorCode.OutsideFieldOfView => CalibrationIssue.OutsideFieldOfView,
                    _ => CalibrationIssue.NearSingular,
                });
            }
        }
        else
        {
            issues.Add(CalibrationIssue.ImageSizeUnknown);
            if (used.Count < CylinderModel.MinPairs)
            {
                issues.Add(CalibrationIssue.TooFewPairs);
            }

            if (used.Any(p => !double.IsFinite(p.Image.X) || !double.IsFinite(p.Image.Y) || !double.IsFinite(p.Pitch.X) || !double.IsFinite(p.Pitch.Y)))
            {
                issues.Add(CalibrationIssue.NonFiniteInput);
            }
        }

        if (model is not null && IsMirrored(model, used))
        {
            issues.Add(CalibrationIssue.MirroredPairs);
        }

        if (!input.G1Side.IsKnown)
        {
            issues.Add(CalibrationIssue.G1SideUnknown);
        }

        PitchModel? pitch = null;
        if (input.PitchLengthM.TryGetValue(out var length) && input.PitchWidthM.TryGetValue(out var width))
        {
            pitch = PitchModel.Create(length, width);
        }

        if (pitch is null)
        {
            issues.Add(CalibrationIssue.PitchSizeUnknown);
        }
        else if (input.Pairs.Any(p => pitch.FindByPoint(p.Pitch, LandmarkToleranceM) is null))
        {
            issues.Add(CalibrationIssue.PairsNotOnPitchModel);
        }

        var reprojection = Known.Unknown<double>(UnknownReason.NoCalibration);
        if (model is not null)
        {
            if (CylinderReprojectionRms(model, used) is { } rms)
            {
                reprojection = Known.Of(rms);
                if (imageOk && rms > MaxReprojectionFractionOfDiagonal * double.Hypot(input.ImageWidthPx, input.ImageHeightPx))
                {
                    issues.Add(CalibrationIssue.ReprojectionTooLarge);
                }
            }
            else
            {
                issues.Add(CalibrationIssue.PointBehindCamera);
            }
        }

        var check = Known.Unknown<double>(UnknownReason.NotObserved);
        if (checks.Count > 0)
        {
            check = Known.Unknown<double>(UnknownReason.NoCalibration);
            if (model is not null)
            {
                if (CylinderCheckMean(model, checks) is { } mean)
                {
                    check = Known.Of(mean);
                    if (mean > MaxCheckErrorM)
                    {
                        issues.Add(CalibrationIssue.CheckErrorTooLarge);
                    }
                }
                else
                {
                    issues.Add(CalibrationIssue.PointBehindCamera);
                }
            }
        }

        var distinct = issues.Distinct().ToList();
        double[] values = model is null ? new double[9] : [.. model.PlaneToPitch.Values];
        return new CalibrationEvaluation(distinct.Count == 0, distinct, model?.PlaneToPitch, values, reprojection, check, used.Count, checks.Count)
        {
            ModelKind = CalibrationModelKind.Cylinder,
            ModelParameters = model is null ? [] : model.Parameters,
            Map = model,
        };
    }

    /// <summary>Orientation rule of <see cref="IsMirrored(Homography, List{CalibrationPair})"/> for the cylinder: the straightening keeps orientation, so the homography from the straightened picture to the pitch decides.</summary>
    private static bool IsMirrored(CylinderModel model, List<CalibrationPair> used)
    {
        var det = model.PlaneToPitch.Determinant;
        if (!double.IsFinite(det))
        {
            return true;
        }

        foreach (var pair in used)
        {
            if (model.ToPlane(pair.Image.X, pair.Image.Y) is not { } plane)
            {
                return true;
            }

            var w = model.PlaneToPitch.W(plane.X, plane.Y);
            if (!double.IsFinite(w) || !(det * Math.Sign(w) > 0))
            {
                return true;
            }
        }

        return false;
    }

    private static double? CylinderReprojectionRms(CylinderModel model, List<CalibrationPair> used)
    {
        double sum = 0;
        foreach (var pair in used)
        {
            if (model.PitchToImage(pair.Pitch.X, pair.Pitch.Y) is not { } back)
            {
                return null;
            }

            var d = double.Hypot(back.X - pair.Image.X, back.Y - pair.Image.Y);
            sum += d * d;
        }

        return Math.Sqrt(sum / used.Count);
    }

    private static double? CylinderCheckMean(CylinderModel model, List<CalibrationPair> checks)
    {
        double sum = 0;
        foreach (var pair in checks)
        {
            if (model.ImageToPitch(pair.Image.X, pair.Image.Y) is not { } pitch)
            {
                return null;
            }

            sum += double.Hypot(pitch.X - pair.Pitch.X, pitch.Y - pair.Pitch.Y);
        }

        return sum / checks.Count;
    }

    /// <summary>True when two frame spans of one video share a frame (spans are inclusive). Calibrations of one video may not overlap.</summary>
    public static bool Overlaps(FrameSpan a, FrameSpan b) => a.Start <= b.End && b.Start <= a.End;

    /// <summary>
    /// True when the map picture -> pitch turns the clicked points the wrong way round. A real camera over a pitch labelled as domain-v1 section 3 says (G1 left: T1 at the top; G1 right: the half turn) keeps the orientation:
    /// the Jacobian determinant of x -> H x at a point is det(H) / w^3, so with w > 0 (the fit guarantees it) a positive det(H) is needed. A negative one means T1/T2 (or G1/G2) were swapped on one axis, which
    /// fits just as exactly and would silently flip every Y (or X) that comes out.
    /// </summary>
    private static bool IsMirrored(Homography imageToPitch, List<CalibrationPair> used)
    {
        var det = imageToPitch.Determinant;
        if (!double.IsFinite(det))
        {
            return true;
        }

        foreach (var pair in used)
        {
            var w = imageToPitch.W(pair.Image.X, pair.Image.Y);
            if (!double.IsFinite(w) || !(det * Math.Sign(w) > 0))
            {
                return true;
            }
        }

        return false;
    }

    private static double? ReprojectionRms(Homography pitchToImage, List<CalibrationPair> used)
    {
        double sum = 0;
        foreach (var pair in used)
        {
            if (pitchToImage.Apply(pair.Pitch.X, pair.Pitch.Y) is not { } back)
            {
                return null;
            }

            var d = double.Hypot(back.X - pair.Image.X, back.Y - pair.Image.Y);
            sum += d * d;
        }

        return Math.Sqrt(sum / used.Count);
    }

    private static double? CheckMean(Homography imageToPitch, List<CalibrationPair> checks)
    {
        double sum = 0;
        foreach (var pair in checks)
        {
            if (imageToPitch.Apply(pair.Image.X, pair.Image.Y) is not { } pitch)
            {
                return null;
            }

            sum += double.Hypot(pitch.X - pair.Pitch.X, pitch.Y - pair.Pitch.Y);
        }

        return sum / checks.Count;
    }
}

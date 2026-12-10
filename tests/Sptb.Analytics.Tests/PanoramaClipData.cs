using Sptb.Analytics.Calibration;
using Sptb.Domain;

namespace Sptb.Analytics.Tests;

/// <summary>
/// The clicked points of the SoccerTrack panorama clip 117093 (4096 x 1080) used to measure T16p phase A: picture pixels of ready-made pitch points, taken from the human-labelled pitch lines of the dataset
/// (CC BY 4.0, Scott et al.; numbers only, no picture or data file). The pitch size is 105 x 68 as confirmed from the dataset's own pitch grid. The first 13 points are the fit set, the 12 after them are held out.
/// </summary>
internal static class PanoramaClipData
{
    public const double Width = 4096;
    public const double Height = 1080;

    public static readonly (string Id, double X, double Y)[] Fit =
    [
        ("corner.g1.t1", 1156.007, 219.623), ("corner.g1.t2", 111.399, 598.321), ("corner.g2.t1", 2895.986, 198.894), ("corner.g2.t2", 3935.257, 552.040),
        ("halfway.t1", 2033.257, 156.373), ("halfway.t2", 2129.340, 714.498), ("centre.spot", 2050.104, 245.278), ("centre_circle.t1", 2043.104, 211.278),
        ("centre_circle.t2", 2059.104, 297.778), ("penalty_box.g1.inner.t1", 1293.819, 225.561), ("penalty_box.g1.inner.t2", 711.569, 455.561),
        ("penalty_box.g2.inner.t1", 2770.278, 208.811), ("penalty_box.g2.inner.t2", 3364.111, 423.227),
    ];

    public static readonly (string Id, double X, double Y)[] HeldOut =
    [
        ("penalty_box.g1.goal_line.t1", 1034.319, 258.436), ("penalty_box.g1.goal_line.t2", 434.819, 475.561),
        ("penalty_box.g2.goal_line.t1", 3017.319, 234.249), ("penalty_box.g2.goal_line.t2", 3619.069, 437.477),
        ("goal_area.g1.inner.t1", 991.069, 289.311), ("goal_area.g1.inner.t2", 730.819, 386.311),
        ("goal_area.g2.inner.t1", 3067.944, 265.811), ("goal_area.g2.inner.t2", 3333.944, 355.561),
        ("goal_area.g1.goal_line.t1", 913.319, 299.186), ("goal_area.g1.goal_line.t2", 646.944, 395.686),
        ("goal_area.g2.goal_line.t1", 3143.694, 274.311), ("goal_area.g2.goal_line.t2", 3412.944, 364.311),
    ];

    public static readonly PitchModel Pitch = PitchModel.Create(105, 68)!;

    public static CalibrationPair[] Pairs(IEnumerable<(string Id, double X, double Y)> points, bool check = false) =>
        [.. points.Select(p => new CalibrationPair(new ImagePoint(p.X, p.Y), Pitch.Find(p.Id)!.Point, check))];

    public static PointCorrespondence[] Correspondences(IEnumerable<(string Id, double X, double Y)> points) =>
        [.. points.Select(p => new PointCorrespondence(p.X, p.Y, Pitch.Find(p.Id)!.Point.X, Pitch.Find(p.Id)!.Point.Y))];

    public static CalibrationInput Input(bool heldOutAsChecks = true) => new(
        [.. Pairs(Fit), .. (heldOutAsChecks ? Pairs(HeldOut, check: true) : [])],
        Known.Of(ImageSide.Left), Known.Of(105.0), Known.Of(68.0), Width, Height);
}

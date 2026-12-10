using Sptb.Analytics.Calibration;
using Sptb.Analytics.Projection;
using Sptb.Domain;
using Sptb.Storage;
using StoredCalibration = Sptb.Domain.Calibration;

namespace Sptb.Desktop.Tests;

/// <summary>T16m test helpers: a synthetic camera over a 105 x 68 pitch, calibrations the way the Calibrate page stores them, and the expected value of every track point.</summary>
internal static class ProjectionKit
{
    public const int ImageWidth = 3840;
    public const int ImageHeight = 2160;
    public const double FootYOffset = 1300;
    public const string Actor = "test";

    private static readonly PitchModel Model = PitchModel.Create(105, 68)!;

    private static readonly string[] EightIds =
    [
        "corner.g1.t1", "corner.g2.t1", "corner.g2.t2", "corner.g1.t2", "halfway.t1", "halfway.t2", "penalty_box.g1.inner.t1", "penalty_box.g2.inner.t2",
    ];

    /// <summary>The picture point of a pitch point seen from a camera on a mast beside the near touchline (G1 on the left): the same camera the Analytics tests use.</summary>
    public static ImagePoint ToImage(PitchPoint p)
    {
        const double focal = 1500;
        double[] c = [52.5, 68 + 40, 22];
        var f = Normalize([52.5 - c[0], 34 - c[1], -c[2]]);
        var right = Normalize(Cross(f, [0, 0, 1]));
        var down = Cross(f, right);
        double[][] rows = [right, down, f];
        double[][] k = [[focal, 0, ImageWidth / 2.0], [0, focal, ImageHeight / 2.0], [0, 0, 1]];
        double[][] cols = [[1, 0, 0], [0, 1, 0], [-c[0], -c[1], -c[2]]];
        var m = new double[9];
        for (var col = 0; col < 3; col++)
        {
            var rotated = rows.Select(r => Dot(r, cols[col])).ToArray();
            for (var row = 0; row < 3; row++)
            {
                m[(row * 3) + col] = Dot(k[row], rotated);
            }
        }

        var xw = 105 - p.X;
        var yw = p.Y;
        var w = (m[6] * xw) + (m[7] * yw) + m[8];
        return new ImagePoint(((m[0] * xw) + (m[1] * yw) + m[2]) / w, ((m[3] * xw) + (m[4] * yw) + m[5]) / w);
    }

    /// <summary>A calibration of the camera with eight ready-made points, evaluated for the given pitch size the way the Calibrate page does.</summary>
    public static StoredCalibration Calibrate(VideoId video, long start, long end, Guid? id = null, double length = 105, double width = 68)
    {
        var pairs = EightIds.Select(landmark =>
        {
            var truth = Model.Find(landmark)!.Point;
            return new CalibrationPair(ToImage(truth), truth);
        }).ToList();
        var evaluation = CalibrationEvaluator.Evaluate(new CalibrationInput(pairs, Known.Of(ImageSide.Left), Known.Of(length), Known.Of(width), ImageWidth, ImageHeight));
        return new StoredCalibration
        {
            Id = id ?? Guid.NewGuid(),
            VideoId = video,
            ValidSpan = new FrameSpan(start, end),
            G1Side = Known.Of(ImageSide.Left),
            Pairs = pairs,
            Homography = evaluation.HomographyValues,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx,
            CheckErrorM = evaluation.CheckErrorM,
            IsValid = evaluation.IsValid,
            ConfirmedBy = Known.Of("user"),
        };
    }

    /// <summary>The match of a synthetic project, with the pitch size confirmed (or UNKNOWN when <paramref name="length"/> is null).</summary>
    public static void SaveMatch(SyntheticMatchProject project, double? length, double? width, Guid? id = null)
    {
        project.Store.SaveMatch(new Sptb.Domain.Match
        {
            Id = id ?? MatchId,
            Title = "Synthetic",
            Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
            Competition = Known.Unknown<string>(UnknownReason.NotTagged),
            Venue = Known.Unknown<string>(UnknownReason.NotTagged),
            PitchLength = length is { } l ? Known.Of(l) : Known.Unknown<double>(UnknownReason.NotTagged),
            PitchWidth = width is { } w ? Known.Of(w) : Known.Unknown<double>(UnknownReason.NotTagged),
            HomeTeamId = project.TeamA,
            AwayTeamId = project.TeamB,
        }, Actor);
    }

    /// <summary>The id the helper gives the match, so a second call replaces it.</summary>
    public static Guid MatchId { get; } = Guid.Parse("11111111-2222-3333-4444-555555555555");

    /// <summary>What the pure projector says for every point of the video's frames <paramref name="start"/>..<paramref name="end"/> with the calibrations and the pitch size stored now.</summary>
    public static Dictionary<(Guid Track, long Frame), PitchProjection> Expected(ProjectStore store, VideoId video, long start, long end, Known<double>? length = null, Known<double>? width = null)
    {
        var info = store.GetVideo(video)!;
        var matches = store.ListMatches();
        var match = matches.Count > 0 ? matches[0] : null;
        var projector = TrackPitchProjector.Create(
            store.ListCalibrations(video),
            length ?? match?.PitchLength ?? Known.Unknown<double>(UnknownReason.NotTagged),
            width ?? match?.PitchWidth ?? Known.Unknown<double>(UnknownReason.NotTagged),
            info.Width,
            info.Height);
        var expected = new Dictionary<(Guid, long), PitchProjection>();
        for (var from = start; from <= end; from += 2000)
        {
            foreach (var point in store.ListTrackPointsInRange(video, from, Math.Min(end, from + 1999)))
            {
                expected[(point.TrackId, point.Frame)] = projector.Project(point.Frame, point.Foot);
            }
        }

        return expected;
    }

    /// <summary>The stored pitch columns of every point of frames <paramref name="start"/>..<paramref name="end"/>.</summary>
    public static Dictionary<(Guid Track, long Frame), (Known<PitchPoint> Pitch, Known<bool> InPitch)> Stored(ProjectStore store, VideoId video, long start, long end)
    {
        var stored = new Dictionary<(Guid, long), (Known<PitchPoint>, Known<bool>)>();
        for (var from = start; from <= end; from += 2000)
        {
            foreach (var point in store.ListTrackPointsInRange(video, from, Math.Min(end, from + 1999)))
            {
                stored[(point.TrackId, point.Frame)] = (point.Pitch, point.InPitch);
            }
        }

        return stored;
    }

    /// <summary>Counts the points that differ between the stored columns and the expected values (0 means the project holds exactly what the projector says).</summary>
    public static int Mismatches(ProjectStore store, VideoId video, long start, long end, Known<double>? length = null, Known<double>? width = null)
    {
        var expected = Expected(store, video, start, end, length, width);
        var stored = Stored(store, video, start, end);
        var wrong = expected.Count == stored.Count ? 0 : Math.Abs(expected.Count - stored.Count);
        foreach (var (key, want) in expected)
        {
            if (!stored.TryGetValue(key, out var have) || !want.Pitch.Equals(have.Pitch) || !want.InPitch.Equals(have.InPitch))
            {
                wrong++;
            }
        }

        return wrong;
    }

    private static double Dot(double[] a, double[] b) => (a[0] * b[0]) + (a[1] * b[1]) + (a[2] * b[2]);

    private static double[] Cross(double[] a, double[] b) => [(a[1] * b[2]) - (a[2] * b[1]), (a[2] * b[0]) - (a[0] * b[2]), (a[0] * b[1]) - (a[1] * b[0])];

    private static double[] Normalize(double[] a)
    {
        var n = Math.Sqrt(Dot(a, a));
        return [a[0] / n, a[1] / n, a[2] / n];
    }
}

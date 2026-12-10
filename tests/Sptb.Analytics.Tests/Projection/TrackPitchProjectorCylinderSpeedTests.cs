using System.Diagnostics;
using Sptb.Analytics.Calibration;
using Sptb.Analytics.Projection;
using Sptb.Domain;
using Xunit;
using StoredCalibration = Sptb.Domain.Calibration;

namespace Sptb.Analytics.Tests.Projection;

/// <summary>Tests that measure time must not share the processor with other test classes, which xUnit would otherwise run at the same time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SequentialTimingDefinition
{
    /// <summary>Name of the collection.</summary>
    public const string Name = "SequentialTiming";
}

/// <summary>T16p acceptance 5: projecting with the cylinder model costs at most twice what projecting with the homography costs (one tracked foot at a time through <see cref="TrackPitchProjector.Project"/>).</summary>
[Collection(SequentialTimingDefinition.Name)]
public sealed class TrackPitchProjectorCylinderSpeedTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly VideoId Video = VideoId.Parse(new string('c', 64));

    private static StoredCalibration Stored(CalibrationModelKind kind, long start = 0, long end = 99, Guid? id = null)
    {
        var input = PanoramaClipData.Input() with { ModelKind = kind };
        var evaluation = CalibrationEvaluator.Evaluate(input);
        return new StoredCalibration
        {
            Id = id ?? Guid.Parse("00000000-0000-0000-0000-0000000000c1"),
            VideoId = Video,
            ValidSpan = new FrameSpan(start, end),
            G1Side = Known.Of(ImageSide.Left),
            Pairs = input.Pairs,
            Homography = evaluation.HomographyValues,
            ModelKind = kind,
            ModelParams = evaluation.ModelParameters,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx,
            CheckErrorM = evaluation.CheckErrorM,
            IsValid = evaluation.IsValid,
            ConfirmedBy = Known.Of("user"),
        };
    }

    private static TrackPitchProjector Projector(params StoredCalibration[] calibrations) =>
        TrackPitchProjector.Create(calibrations, Known.Of(105.0), Known.Of(68.0), PanoramaClipData.Width, PanoramaClipData.Height);

    [Fact]
    public void Projecting_with_the_cylinder_is_at_most_twice_as_slow_as_with_a_homography()
    {
        var cylinder = Projector(Stored(CalibrationModelKind.Cylinder));
        // the homography side: a valid calibration of the synthetic camera of T16, timed through the same projector API
        var camera = SyntheticCamera.Typical();
        var model = PitchModel.Create(105, 68)!;
        string[] ids = ["corner.g1.t1", "corner.g2.t1", "corner.g2.t2", "corner.g1.t2", "halfway.t1", "halfway.t2", "penalty_box.g1.inner.t1", "penalty_box.g2.inner.t2"];
        var pairs = ids.Select(i => new CalibrationPair(camera.ToImage(model.Find(i)!.Point), model.Find(i)!.Point)).ToList();
        var ev = CalibrationEvaluator.Evaluate(new CalibrationInput(pairs, Known.Of(ImageSide.Left), Known.Of(105.0), Known.Of(68.0), SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight));
        var homography = TrackPitchProjector.Create(
            [new StoredCalibration { Id = Guid.NewGuid(), VideoId = Video, ValidSpan = new FrameSpan(0, 99), G1Side = Known.Of(ImageSide.Left), Pairs = pairs, Homography = ev.HomographyValues, ReprojectionErrorPx = ev.ReprojectionErrorPx, CheckErrorM = ev.CheckErrorM, IsValid = true, ConfirmedBy = Known.Of("user") }],
            Known.Of(105.0), Known.Of(68.0), SyntheticCamera.ImageWidth, SyntheticCamera.ImageHeight);
        Assert.Equal(1, homography.UsableCalibrationCount);

        // the same random pitch points, as each camera would see them
        const int points = 400_000;
        var cylinderModel = CylinderModel.FromStored(Stored(CalibrationModelKind.Cylinder).Homography, Stored(CalibrationModelKind.Cylinder).ModelParams, PanoramaClipData.Width)!;
        var cylinderFeet = new ImagePoint[points];
        var homographyFeet = new ImagePoint[points];
        var rng = new Random(7);
        for (var i = 0; i < points; i++)
        {
            var pitch = new PitchPoint(2 + (rng.NextDouble() * 101), 2 + (rng.NextDouble() * 64));
            cylinderFeet[i] = cylinderModel.PitchToImage(pitch.X, pitch.Y)!.Value;
            homographyFeet[i] = camera.ToImage(pitch);
        }

        static double Once(TrackPitchProjector p, ImagePoint[] pts)
        {
            var sw = Stopwatch.StartNew();
            var sum = 0.0;
            for (var i = 0; i < pts.Length; i++)
            {
                var r = p.Project(i % 100, pts[i]);
                if (r.Pitch.IsKnown) sum += r.Pitch.Value.X;
            }

            sw.Stop();
            GC.KeepAlive(sum);
            return sw.Elapsed.TotalMilliseconds;
        }

        // warm up, then alternate the two many times; each repetition gives a ratio of two runs made back to back, so a busy machine (other builds, the GC) hits both the same way
        _ = Once(cylinder, cylinderFeet);
        _ = Once(homography, homographyFeet);
        double cylinderMs = double.MaxValue, homographyMs = double.MaxValue;
        var ratios = new List<double>();
        for (var rep = 0; rep < 21; rep++)
        {
            var c = Once(cylinder, cylinderFeet);
            var h = Once(homography, homographyFeet);
            cylinderMs = Math.Min(cylinderMs, c);
            homographyMs = Math.Min(homographyMs, h);
            ratios.Add(c / h);
        }

        ratios.Sort();
        var median = ratios[ratios.Count / 2];
        output.WriteLine($"SPEED best cylinder {cylinderMs:0.0} ms, best homography {homographyMs:0.0} ms for {points} points; ratio of the best {cylinderMs / homographyMs:0.00}, median ratio {median:0.00}, worst {ratios[^1]:0.00}");
        Assert.True(median <= 2.0, $"median ratio {median:0.00} (best cylinder {cylinderMs:0.0} ms, best homography {homographyMs:0.0} ms for {points} points)");
    }
}

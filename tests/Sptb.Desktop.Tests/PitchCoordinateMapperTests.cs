using Sptb.Desktop.Pages;
using Sptb.Domain;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T12 acceptance 2: pure C# PitchCoordinateMapper round-trip <= 0.05 m on corners, penalty spots, and center spot for 105x68 and custom pitch sizes.</summary>
public sealed class PitchCoordinateMapperTests
{
    public static TheoryData<double, double, double, double> PitchAndControlSizes() => new()
    {
        { 105.0, 68.0, 420.0, 272.0 },
        { 105.0, 68.0, 500.0, 200.0 },
        { 105.0, 68.0, 300.0, 400.0 },
        { 100.0, 64.0, 420.0, 272.0 },
        { 95.5, 60.2, 373.0, 291.0 },
        { 110.0, 72.0, 440.0, 288.0 },
    };

    [Theory]
    [MemberData(nameof(PitchAndControlSizes))]
    public void Four_corners_penalty_spots_and_center_spot_round_trip_within_0_05m(double lengthM, double widthM, double controlW, double controlH)
    {
        var mapper = new PitchCoordinateMapper(lengthM, widthM, controlW, controlH);
        Assert.True(mapper.Scale > 0);

        PitchPoint[] landmarks =
        [
            new(0.0, 0.0),               // G1 / T1 corner
            new(lengthM, 0.0),           // G2 / T1 corner
            new(0.0, widthM),            // G1 / T2 corner
            new(lengthM, widthM),        // G2 / T2 corner
            new(11.0, widthM / 2.0),     // G1 penalty spot
            new(lengthM - 11.0, widthM / 2.0), // G2 penalty spot
            new(lengthM / 2.0, widthM / 2.0),  // Center spot
        ];

        foreach (var expected in landmarks)
        {
            var (cx, cy) = mapper.PitchToControl(expected);
            var actual = mapper.ControlToPitch(cx, cy);
            Assert.NotNull(actual);
            var dist = double.Hypot(actual.Value.X - expected.X, actual.Value.Y - expected.Y);
            Assert.True(dist <= 0.05, $"Round-trip error {dist:F6}m > 0.05m for ({expected.X}, {expected.Y}) on {lengthM}x{widthM} in {controlW}x{controlH}");
        }
    }

    [Fact]
    public void Outside_pitch_points_are_preserved_and_round_trip_without_clamping()
    {
        var mapper = new PitchCoordinateMapper(105.0, 68.0, 420.0, 272.0);
        PitchPoint[] outside = [new(-1.5, 34.0), new(106.5, 69.2), new(52.5, -2.0)];

        foreach (var expected in outside)
        {
            var (cx, cy) = mapper.PitchToControl(expected);
            var actual = mapper.ControlToPitch(cx, cy);
            Assert.NotNull(actual);
            Assert.InRange(double.Hypot(actual.Value.X - expected.X, actual.Value.Y - expected.Y), 0.0, 0.05);
        }
    }

    [Fact]
    public void Empty_or_non_positive_sizes_return_zero_scale_and_null_inverse()
    {
        Assert.Equal(0.0, new PitchCoordinateMapper(105, 68, 0, 272).Scale);
        Assert.Equal(0.0, new PitchCoordinateMapper(105, 68, 420, 0).Scale);
        Assert.Equal(0.0, new PitchCoordinateMapper(0, 68, 420, 272).Scale);
        Assert.Null(new PitchCoordinateMapper(105, 68, 0, 272).ControlToPitch(10, 10));
        Assert.Null(new PitchCoordinateMapper(105, 0, 420, 272).ControlToPitch(10, 10));
    }
}

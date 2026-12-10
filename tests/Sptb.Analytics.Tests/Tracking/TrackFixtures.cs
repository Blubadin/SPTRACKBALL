using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;

namespace Sptb.Analytics.Tests.Tracking;

/// <summary>Builders for track-statistics tests. Standard setup: pitch 105 x 68, 25 fps, half 1 = V1 [0..3999], half 2 = V2 [0..3999]; home attacks G2 in half 1 and G1 in half 2.</summary>
internal static class TrackFixtures
{
    public const double Fps = 25;

    public static Guid TrackGuid(int n) => G(2000 + n);

    public static Track MakeTrack(
        int n,
        Known<Guid>? team = null,
        Known<TrackRole>? role = null,
        Known<Guid>? player = null,
        VideoId? video = null,
        bool deleted = false) => new()
        {
            Id = TrackGuid(n),
            VideoId = video ?? V1,
            CvRunId = null,
            CvTrackId = null,
            IsPinned = false,
            NeedsReview = false,
            Role = role ?? K(TrackRole.Player),
            TeamId = team ?? K(Home),
            TeamConfidence = U<double>(),
            KitColourLab = U<LabColour>(),
            PlayerId = player ?? U<Guid>(),
            IdentitySource = Source.Cv,
            Source = Source.Cv,
            Confidence = U<double>(),
            IsDeleted = deleted,
        };

    public static TrackPoint Pt(Track track, long frame, Known<PitchPoint> pitch) => new()
    {
        TrackId = track.Id,
        Frame = frame,
        BBox = new ImageBox(0, 0, 10, 20),
        Foot = new ImagePoint(5, 20),
        Pitch = pitch,
        InPitch = U<bool>(UnknownReason.MissingData),
        Source = Source.Cv,
        Confidence = U<double>(),
    };

    /// <summary>Points at frames start..start+count-1 whose position is <paramref name="pos"/>(i) for i = 0..count-1.</summary>
    public static List<TrackPoint> Points(Track track, long start, int count, Func<int, (double X, double Y)> pos)
    {
        var list = new List<TrackPoint>(count);
        for (var i = 0; i < count; i++)
        {
            var (x, y) = pos(i);
            list.Add(Pt(track, start + i, P(x, y)));
        }

        return list;
    }

    /// <summary>Walk along X at <paramref name="metresPerSecond"/> from (x0, y).</summary>
    public static List<TrackPoint> Run(Track track, long start, int count, double x0, double y, double metresPerSecond) =>
        Points(track, start, count, i => (x0 + metresPerSecond * i / Fps, y));

    public static List<TrackPoint> Stand(Track track, long start, int count, double x, double y) => Points(track, start, count, _ => (x, y));

    public static TrackWithPoints With(Track track, IReadOnlyList<TrackPoint> points) => new(track, points);

    public static TrackStatsInput Input(
        IReadOnlyList<TrackWithPoints> tracks,
        TrackStatsFilter? filter = null,
        Known<double>? length = null,
        Known<double>? width = null,
        IReadOnlyList<AttackingDirection>? directions = null,
        IReadOnlyList<Video>? videos = null,
        IReadOnlyList<Player>? players = null) => new()
        {
            Match = MakeMatch(length, width),
            Teams = [MakeTeam(Home, "Home"), MakeTeam(Away, "Away")],
            Players = players ?? [MakePlayer(H1, Home, "Hanna"), MakePlayer(H2, Home, "Hugo"), MakePlayer(A1, Away, "Anna"), MakePlayer(A2, Away, "Axel")],
            Periods = [MakePeriod(1, V1, K(0L), K(3999L)), MakePeriod(2, V2, K(0L), K(3999L))],
            AttackingDirections = directions ??
            [
                Dir(1, Home, K(PlayDirection.TowardG2)),
                Dir(1, Away, K(PlayDirection.TowardG1)),
                Dir(2, Home, K(PlayDirection.TowardG1)),
                Dir(2, Away, K(PlayDirection.TowardG2)),
            ],
            Videos = videos ?? [MakeVideo(V1), MakeVideo(V2)],
            Tracks = tracks,
            Filter = filter ?? TrackStatsFilter.All,
        };

    public static TrackStatsInput One(Track track, IReadOnlyList<TrackPoint> points, TrackStatsFilter? filter = null) => Input([With(track, points)], filter);

    public static TrackStatsResult Compute(TrackStatsInput input, TrackStatsOptions? options = null) => TrackStatsCalculator.Compute(input, options);

    public static void AssertPoint(double x, double y, Known<PitchPoint> actual)
    {
        Assert.True(actual.IsKnown, "the point is unknown");
        Assert.Equal(x, actual.Value.X, 9);
        Assert.Equal(y, actual.Value.Y, 9);
    }

    public static GroupStats TotalOf(TrackStatsResult r) => r.Subjects[0].Total;

    public static GroupStats PeriodOf(SubjectStats s, int index) => s.Periods.First(p => p.Period.TryGetValue(out var i) && i == index);

    /// <summary>Gaussian numbers from a seeded generator (Box-Muller), the same on every run.</summary>
    public sealed class Gauss(int seed)
    {
        private readonly Random _rng = new(seed);

        public double Next(double sigma)
        {
            var u1 = 1.0 - _rng.NextDouble();
            var u2 = _rng.NextDouble();
            return sigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }
    }
}

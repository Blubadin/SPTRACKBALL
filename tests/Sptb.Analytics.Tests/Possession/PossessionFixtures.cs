using Sptb.Analytics.Possession;
using Sptb.Analytics.Tracking;
using Sptb.Domain;
using Xunit;
using static Sptb.Analytics.Tests.Possession.PossessionFixtures;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Analytics.Tests.Possession;

/// <summary>
/// A small scripted match: the ball stands at (50, 34), the home player ("A") is placed to its left and the away player ("B") to its right, 20 m away unless a
/// method brings them closer. One half [0..frames-1] of V1 at 25 fps and, unless removed, ball in play over all of it.
/// </summary>
internal sealed class Scene
{
    public const double BallX = 50;
    public const double BallY = 34;
    private readonly double[] _a;
    private readonly double[] _b;
    private readonly bool[] _noBall;

    public Scene(int frames)
    {
        Frames = frames;
        _a = Enumerable.Repeat(20.0, frames).ToArray();
        _b = Enumerable.Repeat(20.0, frames).ToArray();
        _noBall = new bool[frames];
        InPlay = [(0, frames - 1)];
    }

    public int Frames { get; }

    public List<(long From, long To)> InPlay { get; }

    public Scene A(int from, int to, double metres = 1.0) => Set(_a, from, to, metres);

    public Scene B(int from, int to, double metres = 1.0) => Set(_b, from, to, metres);

    public Scene NoBall(int from, int to)
    {
        for (var f = from; f <= to; f++) _noBall[f] = true;
        return this;
    }

    public PossessionInput Build()
    {
        var home = MakeTrack(1, team: K(Home));
        var away = MakeTrack(2, team: K(Away));
        return MakeInput(
            [
                With(home, [.. Enumerable.Range(0, Frames).Select(f => Pt(home, f, P(BallX - _a[f], BallY)))]),
                With(away, [.. Enumerable.Range(0, Frames).Select(f => Pt(away, f, P(BallX + _b[f], BallY)))]),
            ],
            [.. Enumerable.Range(0, Frames).Where(f => !_noBall[f]).Select(f => Ball(f))],
            [.. InPlay.Select((s, i) => Play(i, s.From, s.To))],
            [MakePeriod(1, V1, K(0L), K((long)(Frames - 1)))]);
    }

    private Scene Set(double[] target, int from, int to, double metres)
    {
        for (var f = from; f <= to; f++) target[f] = metres;
        return this;
    }
}

internal static class PossessionFixtures
{
    public static BallPoint Ball(long frame, VideoId? video = null, Known<PitchPoint>? pitch = null, Known<BallState>? state = null, Source source = Source.Cv) => new()
    {
        VideoId = video ?? V1,
        Frame = frame,
        State = state ?? K(BallState.Visible),
        Image = U<ImagePoint>(),
        Pitch = pitch ?? P(Scene.BallX, Scene.BallY),
        Source = source,
        Confidence = U<double>(),
    };

    public static BallInPlay Play(int n, long from, long to, VideoId? video = null, Guid? matchId = null) => new()
    {
        Id = G(7000 + n),
        MatchId = matchId ?? MatchId,
        VideoId = video ?? V1,
        Span = new FrameSpan(from, to),
        Source = Source.Human,
        Confidence = U<double>(),
    };

    public static PossessionInput MakeInput(
        IReadOnlyList<TrackWithPoints> tracks,
        IReadOnlyList<BallPoint> ball,
        IReadOnlyList<BallInPlay> inPlay,
        IReadOnlyList<Period> periods,
        IReadOnlyList<Video>? videos = null,
        IReadOnlyList<Player>? players = null,
        Match? match = null,
        PossessionFilter? filter = null) => new()
        {
            Match = match ?? MakeMatch(),
            Teams = [MakeTeam(Home, "Home"), MakeTeam(Away, "Away")],
            Players = players ?? [MakePlayer(H1, Home, "Hanna"), MakePlayer(H2, Home, "Hugo"), MakePlayer(A1, Away, "Anna"), MakePlayer(A2, Away, "Axel")],
            Periods = periods,
            Videos = videos ?? [MakeVideo(V1), MakeVideo(V2)],
            Tracks = tracks,
            BallPoints = ball,
            BallInPlay = inPlay,
            Filter = filter ?? PossessionFilter.All,
        };

    public static PossessionResult Run(PossessionInput input, PossessionOptions? options = null) => PossessionCalculator.Compute(input, options);

    /// <summary>One line per interval: "A[0..124]", "B[..]", "loose[..]", "contested[..]", "out[..]", "unknown:Reason[..]".</summary>
    public static string Text(PossessionResult r) => string.Join(" ", r.Timeline.Select(i => Name(r, i) + i.Span));

    public static string Name(PossessionResult r, PossessionInterval i) => i.State switch
    {
        PossessionState.Held => i.Team.Value == r.HomeTeamId ? "A" : "B",
        PossessionState.Loose => "loose",
        PossessionState.Contested => "contested",
        PossessionState.OutOfPlay => "out",
        _ => "unknown:" + i.Reason.Value,
    };

    public static void Near(double expected, Known<double> actual)
    {
        Assert.True(actual.IsKnown, "unknown: " + actual);
        Assert.Equal(expected, actual.Value, 9);
    }

    public static Known<double> Share(PossessionSummary s, int team) => s.Teams[team].Share;
}

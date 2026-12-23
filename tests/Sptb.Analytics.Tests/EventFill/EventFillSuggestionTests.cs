using System.Diagnostics;
using Sptb.Analytics.EventFill;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;
using static Sptb.Analytics.Tests.EventFill.Scene;

namespace Sptb.Analytics.Tests.EventFill;

/// <summary>T19a acceptance 6 (suggestions) and 9 (speed).</summary>
public sealed class EventFillSuggestionTests(ITestOutputHelper output)
{
    [Fact]
    public void Players_are_ordered_by_frames_with_the_ball_then_distance_then_id_and_cut_to_three()
    {
        var s = new Scene();
        s.Add(NewEvent());
        var h1 = s.Confirmed(1, H1);
        var h2 = s.Confirmed(2, H2);
        var h3 = s.Confirmed(3, H3);
        var h4 = s.Confirmed(4, H4);
        var a1 = s.Confirmed(5, A1); // other team: left out
        var unnamed = s.Unnamed(6); // never becomes a name
        for (var f = 90; f <= 99; f++)
        {
            s.Balls.Add(BallAt(f, 10, 20));
            // h2 owns 90..93 (4 frames), h1 owns 94..95 (2 frames) from two tracks
            s.Points.Add(PointAt(h2, f, f <= 93 ? 10.4 : 12.5, 20));
            s.Points.Add(PointAt(h1, f, f is 94 or 95 ? 10.6 : 12.8, 20, 0.5));
            s.Points.Add(PointAt(h3, f, 10, f == 97 ? 22.2 : 25));
            s.Points.Add(PointAt(h4, f, 10, f == 98 ? 17.8 : 15));
            s.Points.Add(PointAt(a1, f, 10, 20.1));
            s.Points.Add(PointAt(unnamed, f, f >= 96 ? 10.2 : 40, 20));
        }

        // a1 is nearest everywhere, so it owns the frames where nobody is within 0.5 m of it: move it away where others should own
        s.Points.RemoveAll(p => p.TrackId == a1 && p.Frame != 99);

        var r = s.One();

        Assert.Equal([H2, H1, H3], r.Suggestions.Select(x => x.PlayerId)); // h3 and h4 are 2.2 m, h3 has the lower id; h4 is cut
        Assert.Equal(new PlayerSuggestion(H2, K(Home), h2, 90, r.Suggestions[0].DistanceMetres, 4, K(0.8)), r.Suggestions[0]);
        Assert.Equal(0.4, r.Suggestions[0].DistanceMetres, 9);
        Assert.Equal((h1, 94L, 2, 0.5), (r.Suggestions[1].TrackId, r.Suggestions[1].Frame, r.Suggestions[1].FramesWithBall, r.Suggestions[1].Confidence.Value));
        Assert.Equal(0.6, r.Suggestions[1].DistanceMetres, 9);
        Assert.Equal((97L, 0), (r.Suggestions[2].Frame, r.Suggestions[2].FramesWithBall));
        Assert.Equal(2.2, r.Suggestions[2].DistanceMetres, 9);
        var t = Assert.Single(r.TracksNeedingIdentity);
        Assert.Equal((unnamed, 96L, 3), (t.TrackId, t.Frame, t.FramesWithBall)); // 96..98; in 99 a1 is nearer
        Assert.Equal(U<Guid>(), t.TeamId);
        Assert.DoesNotContain(typeof(TrackNeedingIdentity).GetProperties(), p => p.Name.Contains("Player", StringComparison.Ordinal));
    }

    [Fact]
    public void Several_tracks_of_one_player_are_one_suggestion_and_three_metres_is_inside()
    {
        var s = new Scene();
        s.Add(NewEvent() with { TeamId = U<Guid>() });
        var one = s.Confirmed(1, H1);
        var two = s.Confirmed(2, H1);
        var far = s.Confirmed(3, A1);
        var tooFar = s.Confirmed(4, H2);
        s.Ball(98, 103);
        s.Near(one, 98, 100, dx: 1.0);
        s.Near(two, 101, 103, dx: 0.7);
        s.Near(far, 98, 98, dx: 3.0);
        s.Near(tooFar, 98, 98, dx: 3.01);

        var r = s.One();

        Assert.Equal([H1, A1], r.Suggestions.Select(x => x.PlayerId));
        Assert.Equal((two, 101L, 6), (r.Suggestions[0].TrackId, r.Suggestions[0].Frame, r.Suggestions[0].FramesWithBall));
        Assert.Equal(K(Away), r.Suggestions[1].TeamId);
    }

    [Fact]
    public void Skipped_and_unknown_events_still_get_suggestions_but_tagged_or_deleted_events_do_not()
    {
        var s = new Scene();
        var t = s.Confirmed(1, H1);
        s.Ball(98, 102);
        s.Near(t, 98, 102);
        s.Add(NewEvent(100, 501) with { Location = K(new PitchPoint(1, 1)), LocationSource = K(Source.Human) });
        s.Add(NewEvent(100, 502) with { Code = "SHOT" });
        s.Add(NewEvent(100, 503) with { Code = "NOPE" });
        s.Add(NewEvent(100, 504) with { PlayerId = K(H2) });
        s.Add(NewEvent(100, 505) with { IsDeleted = true });
        s.Add(NewEvent(100, 506) with { VideoId = V2 });
        s.Buttons[new(TemplateId, 1, "SHOT")] = Button(true, "SHOT");

        var results = s.Plan().Events;

        Assert.Equal([1, 1, 1, 0, 0, 0], results.Select(r => r.Suggestions.Count));
    }

    [Fact]
    [Trait("Category", "Perf")]
    public void Planning_500_events_over_64_frames_and_25_tracks_is_fast_enough()
    {
        var s = new Scene();
        var tracks = new List<Guid>();
        for (var n = 0; n < 25; n++) tracks.Add(s.Unnamed(n + 1));
        for (var i = 0; i < 500; i++)
        {
            var press = 100 + (i * 64);
            s.Add(NewEvent(press, 1000 + i));
            for (var f = press - 50; f <= press + 13; f++)
            {
                s.Balls.Add(BallAt(f, 10, 20));
                for (var n = 0; n < 25; n++) s.Points.Add(PointAt(tracks[n], f, 10.5 + (n * 1.5), 20));
            }
        }

        s.Video = VideoOf(25, 1, 100_000);
        var input = s.Input();
        var watch = Stopwatch.StartNew();
        var plan = EventLocationPlanner.Plan(input);
        watch.Stop();

        output.WriteLine($"500 events x 64 frames x 25 tracks: {watch.Elapsed.TotalMilliseconds:F0} ms (target 2000 ms is PROPOSED)");
        Assert.Equal(500, plan.Events.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed}");
    }
}

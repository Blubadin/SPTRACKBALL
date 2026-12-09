using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Storage.Tests;

/// <summary>T18a (S2-3): the track points of a frame window are read by range, through the primary key (track_id, frame), without scanning track_points.</summary>
public sealed class TrackRangeTests(ITestOutputHelper output)
{
    private static readonly CvTeamMapping Mapping = new(Known.Of(Kit.Home), Known.Of(Kit.Away));
    private static readonly VideoId OtherVideo = VideoId.Parse(new string('d', 64));

    /// <summary>Six tracks; track n exists in frames [n * 10, n * 10 + 249] (so a window sees only some of them).</summary>
    private static async Task<ProjectStore> NewStoreAsync(TempFolder temp)
    {
        var store = ProjectStore.Create(temp.File("range.sptb"));
        Kit.Seed(store);
        var run = new CvRunBuilder
        {
            Tracks = [.. Enumerable.Range(1, 6).SelectMany(n => CvRunBuilder.Walk(n, n * 10, (n * 10) + 249, 100 + (n * 50), 200))],
            Teams = [.. Enumerable.Range(1, 6).Select(n => new TeamRow(n, "player", n % 2 == 0 ? "a" : "b"))],
            RowsPerPart = 400,
        };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run")), Mapping, Kit.Actor);
        return store;
    }

    [Fact]
    public async Task A_range_returns_exactly_the_points_of_every_track_in_those_frames_in_frame_then_track_order()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var tracks = store.ListTracks(Kit.VideoId);
        Assert.Equal(6, tracks.Count);
        // A point drawn by a person has Source=Human, no confidence and an UNKNOWN in_pitch: the range read must give exactly what ListTrackPoints gives for it.
        store.SetTrackPoint(tracks[2].Id, 60, new ImageBox(1, 2, 3, 4), new ImagePoint(2, 4), Kit.Actor);

        var expected = tracks.SelectMany(t => store.ListTrackPoints(t.Id))
            .Where(p => p.Frame is >= 45 and <= 74)
            .OrderBy(p => p.Frame).ThenBy(p => p.TrackId.ToString("D"), StringComparer.Ordinal)
            .ToList();
        var actual = store.ListTrackPointsInRange(Kit.VideoId, 45, 74);

        Assert.Equal(expected, actual);
        Assert.Contains(actual, p => p.Source == Source.Human && p.Frame == 60 && !p.Confidence.IsKnown && !p.InPitch.IsKnown);
        Assert.NotEmpty(actual);
        Assert.Equal(45, actual[0].Frame); // inclusive start
        Assert.Equal(74, actual[^1].Frame); // inclusive end
        Assert.Equal(actual.OrderBy(p => p.Frame).Select(p => p.Frame), actual.Select(p => p.Frame));
        Assert.All(actual.Where(p => p.Frame == 45), p => Assert.Contains(p.TrackId, tracks.Where(t => t.CvTrackId is >= 1 and <= 4).Select(t => t.Id))); // tracks 5 and 6 start at 50 and 60
    }

    [Fact]
    public async Task A_single_frame_range_and_ranges_outside_the_data_work_and_a_reversed_range_is_empty()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);

        var one = store.ListTrackPointsInRange(Kit.VideoId, 100, 100);
        Assert.Equal(6, one.Count);
        Assert.All(one, p => Assert.Equal(100, p.Frame));

        Assert.Empty(store.ListTrackPointsInRange(Kit.VideoId, 5000, 6000));
        Assert.Equal(10, Assert.Single(store.ListTrackPointsInRange(Kit.VideoId, -10, 10)).Frame); // a start before frame 0 is fine; only track 1 has a point at frame 10
        Assert.Empty(store.ListTrackPointsInRange(Kit.VideoId, 200, 100));
    }

    [Fact]
    public async Task Points_of_another_video_are_never_returned()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        store.BindVideo(Kit.Verified(id: OtherVideo), @"C:\video\other.mp4", Kit.Actor);

        Assert.Empty(store.ListTrackPointsInRange(OtherVideo, 0, 1000));
        Assert.NotEmpty(store.ListTrackPointsInRange(Kit.VideoId, 0, 1000));
    }

    [Fact]
    public async Task The_range_query_searches_track_points_by_its_primary_key_and_never_scans_the_table()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var path = temp.File("range.sptb");

        using var raw = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
#pragma warning disable CA2100 // test code: the SQL is a constant of the assembly under test
        command.CommandText = "explain query plan " + ProjectStore.TrackPointsInRangeSql;
#pragma warning restore CA2100
        command.Parameters.AddWithValue("$p0", Kit.VideoId.Hex);
        command.Parameters.AddWithValue("$p1", 45L);
        command.Parameters.AddWithValue("$p2", 74L);
        var plan = new List<string>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                plan.Add(reader.GetString(3));
            }
        }

        output.WriteLine("EXPLAIN QUERY PLAN: " + string.Join(" | ", plan));
        // The plan names the tables by their alias (k = tracks, p = track_points).
        Assert.Contains(plan, line => line.StartsWith("SEARCH k USING INDEX tracks_by_video (video_id=?)", StringComparison.Ordinal));
        Assert.Contains(plan, line => line.StartsWith("SEARCH p USING PRIMARY KEY (track_id=? AND frame>? AND frame<?)", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, line => line.StartsWith("SCAN", StringComparison.Ordinal)); // no table is read whole
    }
}

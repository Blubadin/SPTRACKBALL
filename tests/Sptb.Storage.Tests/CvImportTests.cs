using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T06 acceptance 4 and cv-io-v1 §9 import checks, on synthetic part-Parquet folders written with Parquet.Net.</summary>
public sealed class CvImportTests
{
    private static readonly CvTeamMapping Mapping = new(Known.Of(Kit.Home), Known.Of(Kit.Away));

    /// <summary>Two players walking across frames 0..199; track 1 is team a, track 2 team b; ball visible every 10th frame.</summary>
    private static CvRunBuilder Run(string status = "completed", long framesEnd = Kit.FrameCount - 1, float shift = 0, string ptsSha = Kit.PtsSha) => new()
    {
        Status = status,
        FramesEnd = framesEnd,
        PtsSha256 = ptsSha,
        Tracks = [.. CvRunBuilder.Walk(1, 0, Math.Min(199, framesEnd), 100 + shift, 200), .. CvRunBuilder.Walk(2, 0, Math.Min(199, framesEnd), 900 + shift, 400, dx: -1)],
        Teams = [new TeamRow(1, "player", "a"), new TeamRow(2, "goalkeeper", "b")],
        Ball = [.. Enumerable.Range(0, 20).Select(i => (long)i * 10).Where(f => f <= framesEnd).Select(f => new BallRow(f, "visible", 500 + f, 300))],
    };

    private static ProjectStore NewStore(TempFolder temp)
    {
        var store = ProjectStore.Create(temp.File("cv.sptb"));
        Kit.Seed(store);
        return store;
    }

    private static Dictionary<Guid, IReadOnlyList<TrackPoint>> PointsOf(ProjectStore store, IEnumerable<Track> tracks) =>
        tracks.ToDictionary(t => t.Id, t => store.ListTrackPoints(t.Id));

    [Fact]
    public async Task Importing_twice_keeps_pinned_tracks_whole_and_human_rows_unchanged()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var first = await store.ImportCvRunAsync(Kit.Verified(), await Run().WriteAsync(temp.File("run1")), Mapping, Kit.Actor);
        Assert.Equal(2, first.TracksAdded);
        Assert.Equal(400, first.PointsAdded);
        Assert.Equal(20, first.BallPointsAdded);

        var tracks = store.ListTracks(Kit.VideoId);
        var player = tracks.Single(t => t.CvTrackId == 1);
        var keeper = tracks.Single(t => t.CvTrackId == 2);
        Assert.Equal(Kit.Home, player.TeamId.Value);
        Assert.Equal(TrackRole.Goalkeeper, keeper.Role.Value);
        Assert.Equal(Kit.Away, keeper.TeamId.Value);
        Assert.Equal(Source.Cv, store.ListTrackPoints(player.Id)[0].Source);
        Assert.Equal(UnknownReason.NoCalibration, store.ListTrackPoints(player.Id)[0].Pitch.Reason);

        // A person touches ONE point of track 1 and sets the identity of track 2: both are pinned whole.
        store.SetTrackPoint(player.Id, 50, new ImageBox(1, 2, 3, 4), new ImagePoint(2, 4), Kit.Actor);
        var playerId = Guid.NewGuid();
        store.SavePlayer(new Player { Id = playerId, TeamId = Kit.Away, DisplayName = "GK", ShirtNumber = Known.Of(1), Position = Known.Of("GK") }, Kit.Actor);
        store.SetTrackIdentity(keeper.Id, Known.Of(TrackRole.Goalkeeper), Known.Of(Kit.Away), Known.Of(playerId), Kit.Actor);
        var pinnedBefore = store.ListTracks(Kit.VideoId).Where(t => t.IsPinned).ToList();
        Assert.Equal(2, pinnedBefore.Count);
        var pointsBefore = PointsOf(store, pinnedBefore);
        var human = pointsBefore.Values.SelectMany(p => p).Where(p => p.Source == Source.Human).ToList();
        Assert.Single(human);

        // Re-import twice: the second and third runs are slightly shifted CV results of the same scene.
        await store.ImportCvRunAsync(Kit.Verified(), await Run(shift: 2).WriteAsync(temp.File("run2")), Mapping, Kit.Actor);
        var third = await store.ImportCvRunAsync(Kit.Verified(), await Run(shift: 3).WriteAsync(temp.File("run3")), Mapping, Kit.Actor);

        var pinnedAfter = store.ListTracks(Kit.VideoId).Where(t => t.IsPinned).ToList();
        Assert.Equal(pinnedBefore.Select(t => t.Id).Order(), pinnedAfter.Select(t => t.Id).Order());
        foreach (var track in pinnedAfter)
        {
            Assert.Equal(pointsBefore[track.Id], store.ListTrackPoints(track.Id)); // every point, CV ones included, unchanged
        }

        Assert.Equal(human, pinnedAfter.SelectMany(t => store.ListTrackPoints(t.Id)).Where(p => p.Source == Source.Human).ToList());
        var keeperAfter = pinnedAfter.Single(t => t.Id == keeper.Id);
        Assert.Equal(Source.Human, keeperAfter.IdentitySource);
        Assert.Equal(playerId, keeperAfter.PlayerId.Value);

        // Unpinned CV tracks of older runs were replaced: only the third run's two tracks remain besides the pinned ones.
        var current = store.ListTracks(Kit.VideoId).Where(t => !t.IsPinned).ToList();
        Assert.Equal(2, current.Count);
        Assert.All(current, t => Assert.Equal(third.CvRunId, t.CvRunId));
        Assert.Equal(3, store.ListCvRuns(Kit.VideoId).Count);

        // Identity transfer: each pinned track has exactly one clear match in the new run → proposals, no review flag.
        Assert.Equal(2, third.IdentityProposals);
        Assert.Equal(0, third.TracksFlaggedForReview);
        var proposals = store.ListIdentityProposals(Kit.VideoId);
        Assert.Contains(proposals, p => p.PinnedTrackId == player.Id && current.Single(t => t.CvTrackId == 1).Id == p.NewTrackId);
        Assert.Contains(store.ListAudit(), a => a.Command == "ImportCvRun");
        Assert.True(store.CheckIntegrity().IsOk);
    }

    [Fact]
    public async Task A_pinned_track_without_a_clear_match_is_flagged_for_review()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        await store.ImportCvRunAsync(Kit.Verified(), await Run().WriteAsync(temp.File("run1")), Mapping, Kit.Actor);
        var track = store.ListTracks(Kit.VideoId).Single(t => t.CvTrackId == 1);
        store.PinTrack(track.Id, Kit.Actor);

        // The new run sees the player far away (no overlap): no candidate → flag, never a guess.
        var result = await store.ImportCvRunAsync(Kit.Verified(), await Run(shift: 3000).WriteAsync(temp.File("run2")), Mapping, Kit.Actor);
        Assert.Equal(1, result.TracksFlaggedForReview);
        Assert.True(store.GetTrack(track.Id)!.NeedsReview);
        Assert.Empty(store.ListIdentityProposals(Kit.VideoId));
    }

    [Fact]
    public async Task A_run_whose_pts_sha256_differs_is_refused_whole_and_nothing_changes()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        await store.ImportCvRunAsync(Kit.Verified(), await Run().WriteAsync(temp.File("run1")), Mapping, Kit.Actor);
        var tracks = store.ListTracks(Kit.VideoId);
        var points = PointsOf(store, tracks);
        var audit = store.ListAudit().Count;

        var bad = await Run(shift: 5, ptsSha: new string('9', 64)).WriteAsync(temp.File("bad"));
        var error = await Assert.ThrowsAsync<StorageException>(() => store.ImportCvRunAsync(Kit.Verified(), bad, Mapping, Kit.Actor));
        Assert.Equal(StorageErrorCodes.CvVideoMismatch, error.Code);
        Assert.Contains("pts_sha256", error.Message, StringComparison.Ordinal);

        Assert.Single(store.ListCvRuns(Kit.VideoId));
        Assert.Equal(tracks, store.ListTracks(Kit.VideoId));
        Assert.All(tracks, t => Assert.Equal(points[t.Id], store.ListTrackPoints(t.Id)));
        Assert.Equal(audit, store.ListAudit().Count);
    }

    [Theory]
    [InlineData("width")]
    [InlineData("frames")]
    [InlineData("video")]
    [InlineData("contract")]
    [InlineData("failed")]
    [InlineData("running")]
    [InlineData("decoded")]
    [InlineData("type")]
    [InlineData("outside")]
    public async Task Runs_that_break_the_contract_are_refused_whole(string fault)
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var verified = Kit.Verified();
        var builder = Run();
        builder = fault switch
        {
            "width" => new CvRunBuilder { Width = 1280, Tracks = builder.Tracks },
            "frames" => new CvRunBuilder { IndexFrameCount = 999, Tracks = builder.Tracks },
            "video" => new CvRunBuilder { VideoId = new string('e', 64), Tracks = builder.Tracks },
            "contract" => new CvRunBuilder { Contract = "cv-io-v2", Tracks = builder.Tracks },
            "failed" => new CvRunBuilder { Status = "failed", Tracks = builder.Tracks },
            "running" => new CvRunBuilder { Status = "running", Tracks = builder.Tracks },
            "decoded" => new CvRunBuilder { DecodedFrameCount = null, Tracks = builder.Tracks },
            "type" => new CvRunBuilder { WrongTypeX1 = true, Tracks = builder.Tracks },
            _ => new CvRunBuilder { FramesEnd = 99, Status = "cancelled", Tracks = builder.Tracks }, // rows up to frame 199 lie outside frames_done
        };
        if (fault == "decoded") verified = Kit.Verified(decoded: null); // neither side decoded the whole file
        var expected = fault switch
        {
            "width" or "frames" or "video" => StorageErrorCodes.CvVideoMismatch,
            "contract" => StorageErrorCodes.CvContract,
            "failed" or "running" => StorageErrorCodes.CvStatus,
            "decoded" => StorageErrorCodes.CvFrameCountUnverified,
            _ => StorageErrorCodes.CvPartInvalid,
        };

        var error = await Assert.ThrowsAsync<StorageException>(async () => await store.ImportCvRunAsync(verified, await builder.WriteAsync(temp.File("run")), Mapping, Kit.Actor));
        Assert.Equal(expected, error.Code);
        if (fault == "type") Assert.Contains("'x1'", error.Message, StringComparison.Ordinal);
        if (fault == "outside") Assert.Contains("outside frames_done", error.Message, StringComparison.Ordinal);
        Assert.Empty(store.ListCvRuns(Kit.VideoId));
        Assert.Empty(store.ListTracks(Kit.VideoId));
    }

    [Fact]
    public async Task A_cancelled_run_replaces_only_frames_done_and_needs_the_apps_decoded_count()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        await store.ImportCvRunAsync(Kit.Verified(), await Run().WriteAsync(temp.File("run1")), Mapping, Kit.Actor);

        var cancelled = await (Run(status: "cancelled", framesEnd: 99, shift: 7) with { DecodedFrameCount = null }).WriteAsync(temp.File("run2"));
        // The CV run did not decode the whole file; the app has not either → refused.
        Assert.Equal(StorageErrorCodes.CvFrameCountUnverified,
            (await Assert.ThrowsAsync<StorageException>(() => store.ImportCvRunAsync(Kit.Verified(decoded: null), cancelled, Mapping, Kit.Actor))).Code);

        var result = await store.ImportCvRunAsync(Kit.Verified(decoded: Kit.FrameCount), cancelled, Mapping, Kit.Actor);
        Assert.Equal(CvRunStatus.Cancelled, result.Status);
        Assert.Equal(new FrameSpan(0, 99), result.FramesReplaced);
        var tracks = store.ListTracks(Kit.VideoId);
        var oldRun = store.ListCvRuns(Kit.VideoId)[0].Id;
        // Old tracks keep frames 100..199 only; new tracks hold 0..99.
        Assert.All(tracks.Where(t => t.CvRunId == oldRun), t => Assert.All(store.ListTrackPoints(t.Id), p => Assert.InRange(p.Frame, 100, 199)));
        Assert.All(tracks.Where(t => t.CvRunId == result.CvRunId), t => Assert.All(store.ListTrackPoints(t.Id), p => Assert.InRange(p.Frame, 0, 99)));
        Assert.Equal(4, tracks.Count);
        Assert.Equal(20, store.ListBallPoints(Kit.VideoId).Count);
    }

    [Fact]
    public async Task An_inferred_event_location_on_a_replaced_track_becomes_unknown_and_is_queued()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        await store.ImportCvRunAsync(Kit.Verified(), await Run().WriteAsync(temp.File("run1")), Mapping, Kit.Actor);
        var track = store.ListTracks(Kit.VideoId).Single(t => t.CvTrackId == 1);
        var inferred = Kit.Event() with
        {
            Code = "PASS",
            Location = Known.Of(new PitchPoint(30, 20)),
            LocationSource = Known.Of(Source.Inferred),
            LocationTrackId = Known.Of(track.Id),
            LocationFrame = Known.Of(100L),
            LocationConfidence = Known.Of(0.6),
        };
        var tapped = Kit.Event() with { Location = Known.Of(new PitchPoint(95, 34)), LocationSource = Known.Of(Source.Human) };
        store.CreateEvent(Kit.Create(inferred));
        store.CreateEvent(Kit.Create(tapped));

        var result = await store.ImportCvRunAsync(Kit.Verified(), await Run(shift: 1).WriteAsync(temp.File("run2")), Mapping, Kit.Actor);

        Assert.Equal([inferred.Id], result.EventsRelocationQueued);
        var after = store.GetEvent(inferred.Id)!;
        Assert.Equal(UnknownReason.MissingData, after.Location.Reason);
        Assert.Equal(UnknownReason.MissingData, after.LocationTrackId.Reason);
        Assert.Equal([inferred.Id], store.ListRelocationQueue());
        Assert.Equal(new PitchPoint(95, 34), store.GetEvent(tapped.Id)!.Location.Value); // a person's location is never touched
    }

    [Fact]
    public async Task Ball_rows_follow_the_contract_and_unknown_is_never_stored_as_not_visible()
    {
        using var temp = new TempFolder();
        using var store = NewStore(temp);
        var run = Run() with { Ball = [new BallRow(0, "visible", 10, 20), new BallRow(1, "not_visible", null, null), new BallRow(2, "unknown", null, null)] };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run1")), Mapping, Kit.Actor);
        var ball = store.ListBallPoints(Kit.VideoId);
        Assert.Equal(BallState.Visible, ball[0].State.Value);
        Assert.Equal(new ImagePoint(10, 20), ball[0].Image.Value);
        Assert.Equal(BallState.NotVisible, ball[1].State.Value);
        Assert.False(ball[2].State.IsKnown);
        Assert.Equal(3, ball.Count); // frames without a row stay UNKNOWN (no row)
    }
}

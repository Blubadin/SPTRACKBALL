using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Sptb.Storage.Sqlite;
using Xunit;

namespace Sptb.Storage.Tests;

public sealed class ProjectStoreTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void Loaded_sqlite_meets_the_wal_reset_fix_version()
    {
        var runtime = ProjectDatabase.ReadRuntime(ProjectStoreOptions.Default);
        output.WriteLine($"sqlite_version={runtime.Version} sqlite_source_id={runtime.SourceId}");
        Assert.True(Version.Parse(runtime.Version) >= SqliteVersionPolicy.Required);
        Assert.False(SqliteVersionPolicy.IsAcceptable("3.51.2", "x", new HashSet<string>()));
    }

    [Fact]
    public void New_project_uses_wal_full_sync_foreign_keys_and_application_id()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        using (var store = ProjectStore.Create(path))
        {
            var info = store.GetProjectInfo();
            Assert.Equal(5, info.SchemaVersion);
            Assert.True(store.CheckIntegrity().IsOk);
            Assert.True(File.Exists(path + ".lock"));
            Assert.True(SqliteVersionPolicy.IsAcceptable(store.Runtime.Version, store.Runtime.SourceId, new HashSet<string>()));
        }

        Assert.False(File.Exists(path + ".lock"));
        using var raw = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
        command.CommandText = "pragma journal_mode";
        Assert.Equal("wal", command.ExecuteScalar());
        command.CommandText = "pragma application_id";
        Assert.Equal((long)ProjectDatabase.ApplicationId, command.ExecuteScalar());
    }

    [Fact]
    public void Create_refuses_an_existing_file_and_open_refuses_a_missing_one()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        File.WriteAllText(path, "x");
        Assert.Equal(StorageErrorCodes.AlreadyExists, Assert.Throws<StorageException>(() => ProjectStore.Create(path)).Code);
        Assert.Equal(StorageErrorCodes.Missing, Assert.Throws<StorageException>(() => ProjectStore.Open(temp.File("none.sptb"))).Code);
        Assert.Equal(StorageErrorCodes.InvalidPath, Assert.Throws<StorageException>(() => ProjectStore.Create("relative.sptb")).Code);
    }

    [Fact]
    public void Entities_round_trip_with_unknowns_kept_as_unknown()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            store.SavePlayer(new Player { Id = Guid.NewGuid(), TeamId = Kit.Home, DisplayName = "Somchai", ShirtNumber = Known.Unknown<int>(UnknownReason.NotTagged), Position = Known.Of("GK") }, Kit.Actor);
            store.SavePeriod(new Period { MatchId = Kit.MatchId, Index = 1, VideoId = Kit.VideoId, Span = new KnownFrameSpan(Known.Of(0L), Known.Unknown<long>(UnknownReason.NotTagged)) }, Kit.Actor);
            store.SaveAttackingDirection(new AttackingDirection { MatchId = Kit.MatchId, PeriodIndex = 1, TeamId = Kit.Home, Direction = Known.Unknown<PlayDirection>(UnknownReason.NotTagged) }, Kit.Actor);
            store.SaveBallInPlay(new BallInPlay { Id = Guid.NewGuid(), MatchId = Kit.MatchId, VideoId = Kit.VideoId, Span = new FrameSpan(10, 20), Source = Source.Human, Confidence = Known.Unknown<double>(UnknownReason.NotApplicable) }, Kit.Actor);
            store.SaveCalibration(new Calibration
            {
                Id = Guid.NewGuid(), VideoId = Kit.VideoId, ValidSpan = new FrameSpan(0, 999), G1Side = Known.Unknown<ImageSide>(UnknownReason.NotTagged),
                Pairs = [new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(0, 0))], Homography = [1, 0, 0, 0, 1, 0, 0, 0, 1],
                ReprojectionErrorPx = Known.Unknown<double>(UnknownReason.NotApplicable), CheckErrorM = Known.Unknown<double>(UnknownReason.MissingData),
                IsValid = false, ConfirmedBy = Known.Unknown<string>(UnknownReason.NotTagged),
            }, Kit.Actor);
        }

        using var reopened = ProjectStore.Open(path);
        var match = reopened.GetMatch(Kit.MatchId)!;
        Assert.Equal(UnknownReason.NotTagged, match.PitchLength.Reason);
        Assert.Equal(68.0, match.PitchWidth.Value);
        Assert.Equal(new DateOnly(2026, 12, 1), match.Date.Value);
        var home = reopened.ListTeams().Single(t => t.Id == Kit.Home);
        Assert.Equal(UnknownReason.NotTagged, home.KitSecondary.Reason);
        Assert.Equal(new Rgb(0, 200, 0), home.GoalkeeperKit.Value);
        Assert.Equal(UnknownReason.NotTagged, reopened.ListPlayers(Kit.Home).Single().ShirtNumber.Reason);
        Assert.Equal(UnknownReason.NotTagged, reopened.ListPeriods(Kit.MatchId).Single().Span.End.Reason);
        Assert.Equal(UnknownReason.NotTagged, reopened.ListAttackingDirections(Kit.MatchId).Single().Direction.Reason);
        Assert.Single(reopened.ListBallInPlay(Kit.MatchId));
        var calibration = reopened.ListCalibrations(Kit.VideoId).Single();
        Assert.Equal(9, calibration.Homography.Count);
        Assert.Equal(new PitchPoint(0, 0), calibration.Pairs[0].Pitch);
        var button = reopened.ListButtons(Kit.TemplateId).Single();
        Assert.Equal("ยิง", button.LabelTh);
        Assert.Equal(["goal", "saved"], button.Outcomes);
        Assert.Equal(Kit.PtsSha, reopened.GetVideo(Kit.VideoId)!.PtsSha256);
        Assert.Contains(reopened.ListAudit(), a => a.Command == "SaveMatch");
    }

    [Fact]
    public void Binding_the_same_video_id_with_a_different_frame_index_is_refused()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.BindVideo(Kit.Verified(), @"C:\a.mp4", Kit.Actor);
        store.BindVideo(Kit.Verified(), @"C:\b.mp4", Kit.Actor); // same facts: no-op
        var error = Assert.Throws<StorageException>(() => store.BindVideo(Kit.Verified(ptsSha: new string('2', 64)), @"C:\a.mp4", Kit.Actor));
        Assert.Equal(StorageErrorCodes.VideoMismatch, error.Code);
        Assert.Equal(@"C:\a.mp4", store.GetVideo(Kit.VideoId)!.OriginalPath);
    }

    [Fact]
    public void Event_round_trips_and_a_resent_command_is_a_duplicate_that_changes_nothing()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var e = Kit.Event();
        Assert.Equal(CommandOutcome.Applied, store.CreateEvent(Kit.Create(e)));
        Assert.Equal(CommandOutcome.Duplicate, store.CreateEvent(Kit.Create(e)));

        var stored = store.GetEvent(e.Id)!;
        Assert.Equal(e.Span, stored.Span);
        Assert.Equal(UnknownReason.NotTagged, stored.PlayerId.Reason);
        Assert.Equal(UnknownReason.NotTagged, stored.Location.Reason);
        Assert.Equal("left", stored.Descriptors["foot"]);
        Assert.Equal(e.CreatedAt, stored.CreatedAt);
        Assert.Single(store.ListEvents(Kit.MatchId));
        Assert.Single(store.ListAudit(), a => a.Command == "CreateEvent");
    }

    [Fact]
    public void An_inferred_location_without_track_frame_and_confidence_is_refused()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var e = Kit.Event() with { Location = Known.Of(new PitchPoint(10, 20)), LocationSource = Known.Of(Source.Inferred) };
        Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() => store.CreateEvent(Kit.Create(e))).Code);
        Assert.Empty(store.ListEvents(Kit.MatchId, includeDeleted: true));
    }

    [Fact]
    public void An_event_on_an_unbound_video_is_refused()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var e = Kit.Event() with { VideoId = VideoId.Parse(new string('c', 64)) };
        Assert.Equal(StorageErrorCodes.VideoNotBound, Assert.Throws<StorageException>(() => store.CreateEvent(Kit.Create(e))).Code);
    }

    [Fact]
    public void Undo_and_redo_work_per_undo_group_and_a_new_command_clears_redo()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var a = Kit.Event(frame: 10);
        var b = Kit.Event(frame: 20);
        store.CreateEvent(Kit.Create(a));
        var group = Guid.NewGuid();
        store.CreateEvent(Kit.Create(b, group));
        store.EditEvent(new EditEventCommand(Guid.NewGuid(), group, Kit.Actor, b with { Outcome = Known.Of("saved"), Location = Known.Of(new PitchPoint(90, 30)), LocationSource = Known.Of(Source.Human) }));
        Assert.Equal("saved", store.GetEvent(b.Id)!.Outcome.Value);

        // The group (create b + edit b) is undone together.
        var undone = store.Undo(Guid.NewGuid(), Kit.Actor);
        Assert.Equal(group, undone.UndoGroupId);
        Assert.True(store.GetEvent(b.Id)!.IsDeleted);
        Assert.Single(store.ListEvents(Kit.MatchId));

        var redone = store.Redo(Guid.NewGuid(), Kit.Actor);
        Assert.Equal(group, redone.UndoGroupId);
        var back = store.GetEvent(b.Id)!;
        Assert.False(back.IsDeleted);
        Assert.Equal("saved", back.Outcome.Value);
        Assert.Equal(new PitchPoint(90, 30), back.Location.Value);

        // Delete + undo restores; then a new command clears the redo stack.
        store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, a.Id));
        Assert.True(store.GetEvent(a.Id)!.IsDeleted);
        store.Undo(Guid.NewGuid(), Kit.Actor);
        Assert.False(store.GetEvent(a.Id)!.IsDeleted);
        store.CreateEvent(Kit.Create(Kit.Event(frame: 30)));
        Assert.Equal(StorageErrorCodes.NothingToUndo, Assert.Throws<StorageException>(() => store.Redo(Guid.NewGuid(), Kit.Actor)).Code);
        Assert.Contains(store.ListAudit(), x => x.Command == "Undo");
    }

    [Fact]
    public void Editing_a_deleted_event_is_refused()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var e = Kit.Event();
        store.CreateEvent(Kit.Create(e));
        store.DeleteEvent(new DeleteEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, e.Id));
        var error = Assert.Throws<StorageException>(() => store.EditEvent(new EditEventCommand(Guid.NewGuid(), Guid.NewGuid(), Kit.Actor, e)));
        Assert.Equal(StorageErrorCodes.EventDeleted, error.Code);
    }

    [Fact]
    public void ListMatches_returns_saved_matches_in_order()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Assert.Empty(store.ListMatches());
        Kit.Seed(store);
        var match = Assert.Single(store.ListMatches());
        Assert.Equal(Kit.MatchId, match.Id);
        Assert.Equal("Home v Away", match.Title);
    }
}

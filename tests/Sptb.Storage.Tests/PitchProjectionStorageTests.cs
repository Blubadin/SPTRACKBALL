using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>
/// T16m: the derived pitch positions of track points (domain-v1.6). Only the five pitch columns of track_points are ever written here; the fingerprint that says "computed completely for these inputs"
/// is written only after everything else, in one step, and a CV import or a person's edit makes the old one useless.
/// </summary>
public sealed class PitchProjectionStorageTests
{
    private static readonly CvTeamMapping Mapping = new(Known.Of(Kit.Home), Known.Of(Kit.Away));
    private const string Fingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static async Task<ProjectStore> NewStoreAsync(TempFolder temp, string name = "pitch.sptb")
    {
        var store = ProjectStore.Create(temp.File(name));
        Kit.Seed(store);
        var run = new CvRunBuilder
        {
            Tracks = [.. Enumerable.Range(1, 4).SelectMany(n => CvRunBuilder.Walk(n, 0, 59, 100 + (n * 50), 200 + n))],
            Teams = [.. Enumerable.Range(1, 4).Select(n => new TeamRow(n, n == 4 ? "referee" : "player", n % 2 == 0 ? "a" : "b"))],
            RowsPerPart = 100,
        };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run-" + name)), Mapping, Kit.Actor);
        return store;
    }

    private static PitchUpdate UpdateFor(TrackPoint p, double x, double y, bool inside = true) =>
        new(p.TrackId, p.Frame, p.Foot, Known.Of(new PitchPoint(x, y)), Known.Of(inside));

    private static string Snapshot(string path, string sql)
    {
        using var raw = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        raw.Open();
        using var command = raw.CreateCommand();
#pragma warning disable CA2100 // test code: constant SQL
        command.CommandText = sql;
#pragma warning restore CA2100
        using var reader = command.ExecuteReader();
        var text = new System.Text.StringBuilder();
        while (reader.Read())
        {
            for (var i = 0; i < reader.FieldCount; i++)
            {
                text.Append(reader.IsDBNull(i) ? "NULL" : reader.GetValue(i) + "/" + reader.GetFieldType(i).Name).Append('|');
            }

            text.Append('\n');
        }

        return text.ToString();
    }

    private const string NonPitchColumns = "select track_id, frame, x1, y1, x2, y2, foot_x, foot_y, source, confidence, confidence_unk from track_points order by track_id, frame";

    [Fact]
    public async Task Writing_pitch_positions_touches_only_the_five_pitch_columns_and_nothing_else_changes_a_byte()
    {
        using var temp = new TempFolder();
        var path = temp.File("pitch.sptb");
        using var store = await NewStoreAsync(temp);
        var tracks = store.ListTracks(Kit.VideoId);
        store.SetTrackPoint(tracks[1].Id, 30, new ImageBox(5, 6, 7, 8), new ImagePoint(6, 8), Kit.Actor); // a pinned track with a human point
        store.SetTrackIdentity(tracks[0].Id, Known.Of(TrackRole.Goalkeeper), Known.Of(Kit.Home), Known.Unknown<Guid>(UnknownReason.NotTagged), Kit.Actor);
        var points = store.ListTrackPointsInRange(Kit.VideoId, 0, 59);
        var beforePoints = Snapshot(path, NonPitchColumns);
        var beforeTracks = Snapshot(path, "select * from tracks order by id");
        var beforeTrackList = store.ListTracks(Kit.VideoId);

        var updates = points.Select((p, i) => i % 3 == 0
            ? new PitchUpdate(p.TrackId, p.Frame, p.Foot, Known.Unknown<PitchPoint>(UnknownReason.Ambiguous), Known.Unknown<bool>(UnknownReason.Ambiguous))
            : UpdateFor(p, 10 + (i * 0.01), 20 + (i * 0.02), inside: i % 2 == 0)).ToList();
        var result = store.UpdatePitchPositions(Kit.VideoId, updates);

        Assert.Equal(new PitchWriteResult(updates.Count, 0), result);
        Assert.Equal(beforePoints, Snapshot(path, NonPitchColumns)); // box, foot, source, confidence of every row: identical
        Assert.Equal(beforeTracks, Snapshot(path, "select * from tracks order by id")); // pin and identity: identical
        Assert.Equal(beforeTrackList, store.ListTracks(Kit.VideoId));
        Assert.True(store.CheckIntegrity().IsOk); // foreign_key_check is empty

        var after = store.ListTrackPointsInRange(Kit.VideoId, 0, 59);
        for (var i = 0; i < after.Count; i++)
        {
            Assert.Equal(updates[i].Pitch, after[i].Pitch);
            Assert.Equal(updates[i].InPitch, after[i].InPitch);
            Assert.Equal(points[i].BBox, after[i].BBox);
            Assert.Equal(points[i].Foot, after[i].Foot);
            Assert.Equal(points[i].Source, after[i].Source);
            Assert.Equal(points[i].Confidence, after[i].Confidence);
        }
    }

    [Fact]
    public async Task A_row_whose_foot_changed_since_it_was_read_is_skipped_and_counted_so_a_person_edit_is_never_overwritten_with_a_position_of_the_old_foot()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var track = store.ListTracks(Kit.VideoId)[0];
        var stale = store.ListTrackPointsInRange(Kit.VideoId, 10, 11).Where(p => p.TrackId == track.Id).ToList();
        store.SetTrackPoint(track.Id, 10, new ImageBox(1, 2, 3, 4), new ImagePoint(2, 4), Kit.Actor); // a person moves the point after it was read

        var result = store.UpdatePitchPositions(Kit.VideoId, [.. stale.Select(p => UpdateFor(p, 50, 30))]);

        Assert.Equal(new PitchWriteResult(1, 1), result);
        var points = store.ListTrackPointsInRange(Kit.VideoId, 10, 11).Where(p => p.TrackId == track.Id).OrderBy(p => p.Frame).ToList();
        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), points[0].Pitch); // the human point is still as the person left it
        Assert.Equal(new ImagePoint(2, 4), points[0].Foot);
        Assert.Equal(Known.Of(new PitchPoint(50, 30)), points[1].Pitch);
    }

    [Fact]
    public async Task A_row_that_is_not_in_the_video_or_not_in_the_table_is_skipped_not_created()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var point = store.ListTrackPointsInRange(Kit.VideoId, 0, 0)[0];
        var other = VideoId.Parse(new string('d', 64));
        store.BindVideo(Kit.Verified(id: other), @"C:\video\other.mp4", Kit.Actor);

        Assert.Equal(new PitchWriteResult(0, 1), store.UpdatePitchPositions(other, [UpdateFor(point, 1, 1)])); // the track belongs to another video
        Assert.Equal(new PitchWriteResult(0, 1), store.UpdatePitchPositions(Kit.VideoId, [new PitchUpdate(Guid.NewGuid(), 0, point.Foot, Known.Of(new PitchPoint(1, 1)), Known.Of(true))]));
        Assert.Equal(new PitchWriteResult(0, 1), store.UpdatePitchPositions(Kit.VideoId, [point.Frame is 0 ? UpdateFor(point, 1, 1) with { Frame = 5000 } : UpdateFor(point, 1, 1)]));
        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), store.ListTrackPointsInRange(Kit.VideoId, 0, 0)[0].Pitch);
        Assert.Equal(new PitchWriteResult(0, 0), store.UpdatePitchPositions(Kit.VideoId, []));
    }

    [Fact]
    public async Task Bad_values_are_refused_before_anything_is_written()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var points = store.ListTrackPointsInRange(Kit.VideoId, 0, 3);
        var good = UpdateFor(points[0], 12, 34);

        foreach (var bad in new[]
        {
            UpdateFor(points[1], double.NaN, 1),
            UpdateFor(points[1], 1, double.PositiveInfinity),
            new PitchUpdate(points[1].TrackId, points[1].Frame, points[1].Foot, Known.Of(new PitchPoint(1, 1)), Known.Unknown<bool>(UnknownReason.NoCalibration)), // a position with no in-pitch answer
            new PitchUpdate(points[1].TrackId, points[1].Frame, points[1].Foot, Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), Known.Of(true)), // an answer with no position
        })
        {
            var error = Assert.Throws<StorageException>(() => store.UpdatePitchPositions(Kit.VideoId, [good, bad]));
            Assert.Equal(StorageErrorCodes.InvalidValue, error.Code);
        }

        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), store.ListTrackPointsInRange(Kit.VideoId, 0, 0)[0].Pitch); // not even the good row of those batches
    }

    [Fact]
    public async Task A_large_batch_is_written_in_transactions_of_at_most_50000_rows()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var point = store.ListTrackPointsInRange(Kit.VideoId, 0, 0)[0];
        var commits = 0;
        store.Database.BeforeCommit = () => commits++;

        // 120,001 rows, none of them in the table: every row is skipped, but each chunk is still one transaction.
        var updates = Enumerable.Range(0, 120_001).Select(i => new PitchUpdate(point.TrackId, 100_000 + i, point.Foot, Known.Of(new PitchPoint(1, 1)), Known.Of(true))).ToList();
        var result = store.UpdatePitchPositions(Kit.VideoId, updates);

        Assert.Equal(new PitchWriteResult(0, 120_001), result);
        Assert.Equal(3, commits);
        Assert.Equal(50_000, ProjectStore.MaxPitchRowsPerTransaction);
    }

    [Fact]
    public async Task The_fingerprint_is_written_only_by_the_complete_call_and_only_when_nothing_changed_meanwhile()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        Assert.Null(store.GetPitchProjection(Kit.VideoId));
        var points = store.ListTrackPointsInRange(Kit.VideoId, 0, 9);
        store.UpdatePitchPositions(Kit.VideoId, [.. points.Select(p => UpdateFor(p, 1, 2))]);
        Assert.Null(store.GetPitchProjection(Kit.VideoId)); // rows written, but no claim of completeness

        var revision = store.GetTrackDataRevision(Kit.VideoId);
        Assert.True(store.CompletePitchProjection(Kit.VideoId, Fingerprint, points.Count, revision, "app:test"));
        var state = store.GetPitchProjection(Kit.VideoId)!;
        Assert.Equal(Fingerprint, state.Fingerprint);
        Assert.Equal(points.Count, state.Rows);

        // A person edit after the revision was read: the claim is refused and nothing changes.
        var track = store.ListTracks(Kit.VideoId)[0];
        var revisionBefore = store.GetTrackDataRevision(Kit.VideoId);
        store.SetTrackPoint(track.Id, 5, new ImageBox(1, 1, 2, 2), new ImagePoint(1, 2), Kit.Actor);
        Assert.True(store.GetTrackDataRevision(Kit.VideoId) > revisionBefore);
        Assert.False(store.CompletePitchProjection(Kit.VideoId, "b" + Fingerprint[1..], 1, revisionBefore, "app:test"));
        Assert.Null(store.GetPitchProjection(Kit.VideoId)); // the edit itself made the old claim void (the edited point has no position now) and the late claim was refused
    }

    [Fact]
    public async Task A_revision_read_in_the_middle_of_a_person_edit_cannot_claim_completeness_after_the_edit_commits()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var track = store.ListTracks(Kit.VideoId)[0];
        long revisionMidWrite = -1;
        store.Database.BeforeCommit = () => revisionMidWrite = store.GetTrackDataRevision(Kit.VideoId); // a calculation that starts now reads the old rows (lock-free snapshot) but sees this revision
        store.SetTrackPoint(track.Id, 5, new ImageBox(1, 1, 2, 2), new ImagePoint(1, 2), Kit.Actor);
        store.Database.BeforeCommit = null;

        Assert.True(revisionMidWrite >= 0);
        Assert.False(store.CompletePitchProjection(Kit.VideoId, Fingerprint, 1, revisionMidWrite, "app:test"));
        Assert.Null(store.GetPitchProjection(Kit.VideoId));
    }

    [Fact]
    public async Task A_revision_read_in_the_middle_of_a_cv_import_cannot_claim_completeness_after_the_import_commits()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        long revisionMidWrite = -1;
        store.Database.BeforeCommit = () => revisionMidWrite = store.GetTrackDataRevision(Kit.VideoId);
        var run = new CvRunBuilder
        {
            Tracks = [.. CvRunBuilder.Walk(1, 0, 59, 300, 300)],
            Teams = [new TeamRow(1, "player", "a")],
        };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run3")), Mapping, Kit.Actor);
        store.Database.BeforeCommit = null;

        Assert.True(revisionMidWrite >= 0);
        Assert.False(store.CompletePitchProjection(Kit.VideoId, Fingerprint, 1, revisionMidWrite, "app:test"));
        Assert.Null(store.GetPitchProjection(Kit.VideoId));
    }

    [Fact]
    public async Task An_edit_or_an_import_of_one_video_never_refuses_the_claim_of_another_video()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var other = VideoId.Parse(new string('d', 64));
        store.BindVideo(Kit.Verified(id: other), @"C:\video\other.mp4", Kit.Actor);
        var revisionA = store.GetTrackDataRevision(Kit.VideoId);
        var revisionB = store.GetTrackDataRevision(other);

        var run = new CvRunBuilder
        {
            VideoId = other.Hex,
            Tracks = [.. CvRunBuilder.Walk(1, 0, 59, 300, 300)],
            Teams = [new TeamRow(1, "player", "a")],
        };
        await store.ImportCvRunAsync(Kit.Verified(id: other), await run.WriteAsync(temp.File("run-other")), Mapping, Kit.Actor);

        Assert.Equal(revisionA, store.GetTrackDataRevision(Kit.VideoId)); // video A is untouched
        Assert.True(store.GetTrackDataRevision(other) > revisionB);
        Assert.True(store.CompletePitchProjection(Kit.VideoId, Fingerprint, 240, revisionA, "app:test"));

        var trackOfOther = store.ListTracks(other)[0];
        store.SetTrackPoint(trackOfOther.Id, 5, new ImageBox(1, 1, 2, 2), new ImagePoint(1, 2), Kit.Actor);
        Assert.Equal(revisionA, store.GetTrackDataRevision(Kit.VideoId));
        Assert.NotNull(store.GetPitchProjection(Kit.VideoId)); // the claim of A stands
    }

    [Fact]
    public async Task One_audit_row_per_calculation_not_one_per_row()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var auditBefore = store.ListAudit().Count;
        var points = store.ListTrackPointsInRange(Kit.VideoId, 0, 59);
        store.UpdatePitchPositions(Kit.VideoId, [.. points.Select(p => UpdateFor(p, 1, 2))]);
        Assert.Equal(auditBefore, store.ListAudit().Count); // writing the rows is not audited row by row

        Assert.True(store.CompletePitchProjection(Kit.VideoId, Fingerprint, points.Count, store.GetTrackDataRevision(Kit.VideoId), "app:test"));
        var added = store.ListAudit().Skip(auditBefore).ToList();
        var entry = Assert.Single(added);
        Assert.Equal("ComputePitchProjection", entry.Command);
        Assert.Equal(Kit.VideoId.Hex, entry.EntityId);
        Assert.Equal("app:test", entry.Actor);
        Assert.Contains(Fingerprint, entry.After, StringComparison.Ordinal);
        Assert.Contains(points.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), entry.After, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Importing_a_cv_run_makes_the_old_fingerprint_useless()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        Assert.True(store.CompletePitchProjection(Kit.VideoId, Fingerprint, 240, store.GetTrackDataRevision(Kit.VideoId), "app:test"));
        var revision = store.GetTrackDataRevision(Kit.VideoId);

        var run = new CvRunBuilder
        {
            Tracks = [.. CvRunBuilder.Walk(1, 0, 59, 300, 300)],
            Teams = [new TeamRow(1, "player", "a")],
        };
        await store.ImportCvRunAsync(Kit.Verified(), await run.WriteAsync(temp.File("run2")), Mapping, Kit.Actor);

        Assert.Null(store.GetPitchProjection(Kit.VideoId)); // new rows have no position: "computed completely" is not true any more
        Assert.True(store.GetTrackDataRevision(Kit.VideoId) > revision);
        Assert.All(store.ListTrackPointsInRange(Kit.VideoId, 0, 59), p => Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), p.Pitch));
    }

    [Fact]
    public async Task A_person_edit_still_writes_NoCalibration_for_the_point_as_before()
    {
        using var temp = new TempFolder();
        using var store = await NewStoreAsync(temp);
        var track = store.ListTracks(Kit.VideoId)[0];
        var point = store.ListTrackPointsInRange(Kit.VideoId, 20, 20).First(p => p.TrackId == track.Id);
        store.UpdatePitchPositions(Kit.VideoId, [UpdateFor(point, 40, 30)]);

        store.SetTrackPoint(track.Id, 20, new ImageBox(1, 2, 3, 4), new ImagePoint(2, 4), Kit.Actor);

        var edited = store.ListTrackPointsInRange(Kit.VideoId, 20, 20).First(p => p.TrackId == track.Id);
        Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), edited.Pitch);
        Assert.Equal(Source.Human, edited.Source);
    }

    [Fact]
    public async Task A_project_from_the_previous_build_opens_and_keeps_every_row()
    {
        using var temp = new TempFolder();
        var path = temp.File("old.sptb");
        int pointCount;
        List<TrackPoint> before;
        using (var store = await NewStoreAsync(temp, "old.sptb"))
        {
            before = [.. store.ListTrackPointsInRange(Kit.VideoId, 0, 59)];
            pointCount = before.Count;
            store.SaveCalibration(new Calibration
            {
                Id = Guid.NewGuid(), VideoId = Kit.VideoId, ValidSpan = new FrameSpan(0, 99), G1Side = Known.Of(ImageSide.Left),
                Pairs = [new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(0, 0))], Homography = new double[9],
                ReprojectionErrorPx = Known.Unknown<double>(UnknownReason.NotApplicable), CheckErrorM = Known.Unknown<double>(UnknownReason.NotObserved), IsValid = false,
                ConfirmedBy = Known.Unknown<string>(UnknownReason.NotObserved),
            }, Kit.Actor);
        }

        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "drop table video_pitch_masks; alter table calibrations drop column model_kind; alter table calibrations drop column model_params_json; drop table project_settings; drop table pitch_projection; alter table tracks drop column is_deleted; alter table tracks drop column cv_team_label; pragma user_version = 4;";
            command.ExecuteNonQuery();
        }

        using (var migrated = ProjectStore.Open(path))
        {
            Assert.Equal(9, migrated.GetProjectInfo().SchemaVersion);
            Assert.Equal(path + ".bak-4", migrated.MigrationBackupPath);
            Assert.True(migrated.CheckIntegrity().IsOk);
            Assert.Equal(pointCount, migrated.ListTrackPointsInRange(Kit.VideoId, 0, 59).Count);
            Assert.Equal(before, migrated.ListTrackPointsInRange(Kit.VideoId, 0, 59));
            Assert.Equal(4, migrated.ListTracks(Kit.VideoId).Count);
            Assert.Single(migrated.ListCalibrations(Kit.VideoId));
            Assert.Null(migrated.GetPitchProjection(Kit.VideoId)); // nothing computed yet: the app computes on the next open
            Assert.True(migrated.CompletePitchProjection(Kit.VideoId, Fingerprint, 1, migrated.GetTrackDataRevision(Kit.VideoId), "app:test"));
        }

        using var again = ProjectStore.Open(path);
        Assert.Equal(Fingerprint, again.GetPitchProjection(Kit.VideoId)!.Fingerprint);
    }
}

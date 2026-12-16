using Microsoft.Data.Sqlite;
using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

public sealed class PitchMaskStorageTests
{
    private static readonly IReadOnlyList<ImagePoint> Quad =
    [
        new(100, 180),
        new(1180, 180),
        new(1240, 680),
        new(40, 680),
    ];

    [Fact]
    public void Save_get_list_and_delete_round_trip_and_write_audit_entries()
    {
        using var temp = new TempFolder();
        var path = temp.File("pitch-mask.sptb");
        using var store = ProjectStore.Create(path);
        Kit.Seed(store);

        Assert.Null(store.GetPitchMask(Kit.VideoId));
        Assert.Empty(store.ListPitchMasks());

        var savedAt = new DateTimeOffset(2026, 12, 15, 7, 30, 0, TimeSpan.Zero);
        var mask = new PitchMask(Kit.VideoId, Quad, Source.Human, Kit.Actor, savedAt);
        store.SavePitchMask(mask, Kit.Actor);

        var loaded = store.GetPitchMask(Kit.VideoId);
        Assert.NotNull(loaded);
        Assert.Equal(Kit.VideoId, loaded!.VideoId);
        Assert.Equal(Quad, loaded.Vertices);
        Assert.Equal(Source.Human, loaded.Source);
        Assert.Equal(Kit.Actor, loaded.UpdatedBy);
        Assert.Single(store.ListPitchMasks());

        // Update existing mask (upsert)
        IReadOnlyList<ImagePoint> updatedVertices = [new(120, 200), new(1100, 200), new(1200, 650), new(60, 650), new(80, 420)];
        store.SavePitchMask(mask with { Vertices = updatedVertices, Source = Source.Cv }, Kit.Actor);
        var reloaded = store.GetPitchMask(Kit.VideoId)!;
        Assert.Equal(updatedVertices, reloaded.Vertices);
        Assert.Equal(Source.Cv, reloaded.Source);

        var auditCommands = store.ListAudit().Select(a => a.Command).ToList();
        Assert.Equal(2, auditCommands.Count(c => c == "SavePitchMask"));

        // Delete writes audit entry and removes row
        Assert.True(store.DeletePitchMask(Kit.VideoId, Kit.Actor));
        Assert.Null(store.GetPitchMask(Kit.VideoId));
        Assert.Empty(store.ListPitchMasks());
        Assert.Contains(store.ListAudit(), a => a.Command == "DeletePitchMask" && a.EntityId == Kit.VideoId.Hex);

        // Deleting absent mask is a safe no-op
        Assert.False(store.DeletePitchMask(Kit.VideoId, Kit.Actor));
    }

    [Fact]
    public void Invalid_vertex_counts_non_finite_coordinates_and_bad_sources_are_refused()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("bad-mask.sptb"));
        Kit.Seed(store);
        var now = DateTimeOffset.UtcNow;

        // Fewer than 3 vertices
        var tooFew = new PitchMask(Kit.VideoId, [new(10, 20), new(30, 40)], Source.Human, Kit.Actor, now);
        Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() => store.SavePitchMask(tooFew, Kit.Actor)).Code);

        // NaN coordinate
        var nanPoint = new PitchMask(Kit.VideoId, [new(10, 20), new(double.NaN, 40), new(50, 60)], Source.Human, Kit.Actor, now);
        Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() => store.SavePitchMask(nanPoint, Kit.Actor)).Code);

        // Infinity coordinate
        var infPoint = new PitchMask(Kit.VideoId, [new(10, 20), new(30, double.PositiveInfinity), new(50, 60)], Source.Human, Kit.Actor, now);
        Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() => store.SavePitchMask(infPoint, Kit.Actor)).Code);

        // Unsupported source (only Human or Cv allowed)
        var badSource = new PitchMask(Kit.VideoId, Quad, Source.Interpolated, Kit.Actor, now);
        Assert.Equal(StorageErrorCodes.InvalidValue, Assert.Throws<StorageException>(() => store.SavePitchMask(badSource, Kit.Actor)).Code);

        Assert.Null(store.GetPitchMask(Kit.VideoId));
    }

    [Fact]
    public void Migrating_v8_project_to_v9_creates_bak_8_and_preserves_all_data()
    {
        using var temp = new TempFolder();
        var path = temp.File("v8.sptb");
        Guid eventId;
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            var ev = Kit.Event(frame: 15);
            store.CreateEvent(Kit.Create(ev));
            eventId = ev.Id;
            store.SetSetting("track_stats.coverage_min_pct", "55", Kit.Actor);
        }

        // Downgrade to v8 by dropping the v9 table and resetting user_version to 8.
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "drop table video_pitch_masks; pragma user_version = 8;";
            command.ExecuteNonQuery();
        }

        using (var migrated = ProjectStore.Open(path))
        {
            Assert.Equal(9, migrated.GetProjectInfo().SchemaVersion);
            Assert.Equal(path + ".bak-8", migrated.MigrationBackupPath);
            Assert.True(File.Exists(path + ".bak-8"));
            Assert.True(migrated.CheckIntegrity().IsOk);

            // Existing data preserved
            Assert.NotNull(migrated.GetEvent(eventId));
            Assert.Equal("55", migrated.GetSetting("track_stats.coverage_min_pct"));
            Assert.Null(migrated.GetPitchMask(Kit.VideoId));

            // New table works immediately after migration
            migrated.SavePitchMask(new PitchMask(Kit.VideoId, Quad, Source.Human, Kit.Actor, DateTimeOffset.UtcNow), Kit.Actor);
        }

        using var reopened = ProjectStore.Open(path);
        Assert.Equal(Quad, reopened.GetPitchMask(Kit.VideoId)!.Vertices);
    }
}

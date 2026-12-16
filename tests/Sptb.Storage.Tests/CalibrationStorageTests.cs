using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T16: check-point flag survives a save and reopen, old 4-number pairs read back as normal pairs, DeleteCalibration removes the row and leaves an audit entry.</summary>
public sealed class CalibrationStorageTests
{
    private static Calibration Make(Guid id, FrameSpan span, params CalibrationPair[] pairs) => new()
    {
        Id = id, VideoId = Kit.VideoId, ValidSpan = span, G1Side = Known.Of(ImageSide.Left), Pairs = pairs,
        Homography = [1, 0, 0, 0, 1, 0, 0, 0, 1], ReprojectionErrorPx = Known.Of(1.5), CheckErrorM = Known.Of(0.25), IsValid = true, ConfirmedBy = Known.Of("user"),
    };

    [Fact]
    public void The_check_point_flag_round_trips()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        var id = Guid.NewGuid();
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            store.SaveCalibration(Make(id, new FrameSpan(0, 99),
                new CalibrationPair(new ImagePoint(10.5, 20.25), new PitchPoint(0, 0)),
                new CalibrationPair(new ImagePoint(30, 40), new PitchPoint(52.5, 34), IsCheck: true)), Kit.Actor);
        }

        using var reopened = ProjectStore.Open(path);
        var saved = reopened.ListCalibrations(Kit.VideoId).Single();
        Assert.False(saved.Pairs[0].IsCheck);
        Assert.True(saved.Pairs[1].IsCheck);
        Assert.Equal(new ImagePoint(10.5, 20.25), saved.Pairs[0].Image);
        Assert.Equal(new PitchPoint(52.5, 34), saved.Pairs[1].Pitch);
    }

    [Fact]
    public void Delete_removes_the_calibration_and_writes_an_audit_entry_with_the_old_row()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var keep = Guid.NewGuid();
        var drop = Guid.NewGuid();
        store.SaveCalibration(Make(keep, new FrameSpan(0, 9), new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(0, 0))), Kit.Actor);
        store.SaveCalibration(Make(drop, new FrameSpan(10, 19), new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(0, 0))), Kit.Actor);

        store.DeleteCalibration(drop, Kit.Actor);

        Assert.Equal(keep, store.ListCalibrations(Kit.VideoId).Single().Id);
        var entry = store.ListAudit().Last(a => a.Command == "DeleteCalibration");
        Assert.Equal(drop.ToString("D"), entry.EntityId);
        Assert.NotNull(entry.Before);
        Assert.Null(entry.After);
    }

    [Fact]
    public void Delete_of_a_missing_calibration_is_refused_with_not_found()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var error = Assert.Throws<StorageException>(() => store.DeleteCalibration(Guid.NewGuid(), Kit.Actor));
        Assert.Equal(StorageErrorCodes.NotFound, error.Code);
    }

    // ---------------------------------------------------------------- T16p: model kind and parameters (migration 0007)

    [Fact]
    public void A_cylinder_calibration_round_trips_with_its_kind_and_parameters()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        var id = Guid.NewGuid();
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            store.SaveCalibration(Make(id, new FrameSpan(0, 99), new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(0, 0))) with
            {
                ModelKind = CalibrationModelKind.Cylinder,
                ModelParams = [1519.2845, 511.149],
            }, Kit.Actor);
        }

        using var reopened = ProjectStore.Open(path);
        var saved = reopened.ListCalibrations(Kit.VideoId).Single();
        Assert.Equal(CalibrationModelKind.Cylinder, saved.ModelKind);
        Assert.Equal([1519.2845, 511.149], saved.ModelParams);
        Assert.Equal(9, reopened.GetProjectInfo().SchemaVersion);
    }

    [Fact]
    public void A_calibration_saved_without_a_kind_is_a_homography_with_no_parameters()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        store.SaveCalibration(Make(Guid.NewGuid(), new FrameSpan(0, 9), new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(0, 0))), Kit.Actor);
        var saved = store.ListCalibrations(Kit.VideoId).Single();
        Assert.Equal(CalibrationModelKind.Homography, saved.ModelKind);
        Assert.Empty(saved.ModelParams);
    }

    [Theory]
    [InlineData(CalibrationModelKind.Cylinder, new double[0])]
    [InlineData(CalibrationModelKind.Cylinder, new[] { 1500.0 })]
    [InlineData(CalibrationModelKind.Cylinder, new[] { 1500.0, 500.0, 3.0 })]
    [InlineData(CalibrationModelKind.Cylinder, new[] { double.NaN, 500.0 })]
    [InlineData(CalibrationModelKind.Homography, new[] { 1500.0, 500.0 })]
    [InlineData((CalibrationModelKind)99, new double[0])]
    public void A_kind_with_the_wrong_parameters_is_refused_and_nothing_is_written(CalibrationModelKind kind, double[] parameters)
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var error = Assert.Throws<StorageException>(() => store.SaveCalibration(
            Make(Guid.NewGuid(), new FrameSpan(0, 9), new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(0, 0))) with { ModelKind = kind, ModelParams = parameters }, Kit.Actor));
        Assert.Equal(StorageErrorCodes.InvalidValue, error.Code);
        Assert.Empty(store.ListCalibrations(Kit.VideoId));
    }

    [Fact]
    public void A_not_valid_calibration_of_the_curved_kind_may_have_no_parameters_but_a_valid_one_may_not()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Kit.Seed(store);
        var pair = new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(0, 0));
        var invalid = Make(Guid.NewGuid(), new FrameSpan(0, 9), pair) with { IsValid = false, Homography = new double[9], ModelKind = CalibrationModelKind.Cylinder, ModelParams = [] };
        store.SaveCalibration(invalid, Kit.Actor);
        Assert.Equal(CalibrationModelKind.Cylinder, store.ListCalibrations(Kit.VideoId).Single().ModelKind);
        Assert.Throws<StorageException>(() => store.SaveCalibration(Make(Guid.NewGuid(), new FrameSpan(10, 19), pair) with { ModelKind = CalibrationModelKind.Cylinder, ModelParams = [] }, Kit.Actor));
    }

    [Fact]
    public void A_v6_project_opens_with_its_calibrations_as_homographies_and_the_foreign_keys_are_clean()
    {
        using var temp = new TempFolder();
        var path = temp.File("old.sptb");
        var id = Guid.NewGuid();
        using (var store = ProjectStore.Create(path))
        {
            Kit.Seed(store);
            store.SaveCalibration(Make(id, new FrameSpan(0, 99), new CalibrationPair(new ImagePoint(1, 2), new PitchPoint(0, 0))), Kit.Actor);
        }

        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = "drop table video_pitch_masks; alter table calibrations drop column model_kind; alter table calibrations drop column model_params_json; drop table project_settings; pragma user_version = 6;";
            command.ExecuteNonQuery();
        }

        using (var migrated = ProjectStore.Open(path))
        {
            Assert.Equal(9, migrated.GetProjectInfo().SchemaVersion);
            Assert.Equal(path + ".bak-6", migrated.MigrationBackupPath);
            var calibration = migrated.ListCalibrations(Kit.VideoId).Single();
            Assert.Equal(id, calibration.Id);
            Assert.Equal(CalibrationModelKind.Homography, calibration.ModelKind);
            Assert.Empty(calibration.ModelParams);
            Assert.True(migrated.CheckIntegrity().IsOk);
        }

        using var check = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        check.Open();
        using var fk = check.CreateCommand();
        fk.CommandText = "select count(*) from pragma_foreign_key_check";
        Assert.Equal(0L, fk.ExecuteScalar());
    }
}

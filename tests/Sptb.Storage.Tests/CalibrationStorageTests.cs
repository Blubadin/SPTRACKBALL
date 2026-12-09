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
}

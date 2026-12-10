using System.Diagnostics;
using Sptb.Analytics.Calibration;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Projection;
using Sptb.Desktop.Resources;
using Sptb.Domain;
using Sptb.Storage;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// T16m acceptance 3 to 5 and 8: the background calculation of pitch positions. Each test makes a small synthetic project (4 tracks, a synthetic camera calibrated for 105 x 68) in a temp folder and checks
/// the stored columns against what the pure projector says for the same inputs.
/// </summary>
public sealed class PitchProjectionServiceTests : IDisposable
{
    private const int Tracks = 4;
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        for (var i = _disposables.Count - 1; i >= 0; i--)
        {
            _disposables[i].Dispose();
        }
    }

    private SyntheticMatchProject NewProject(long frames = 600, bool confirmSize = true, bool calibrate = true, long calibratedTo = long.MaxValue)
    {
        var project = new SyntheticMatchProject(Tracks, frames, ProjectionKit.ImageWidth, ProjectionKit.ImageHeight, ProjectionKit.FootYOffset);
        _disposables.Add(project);
        if (confirmSize)
        {
            ProjectionKit.SaveMatch(project, 105, 68);
        }

        if (calibrate)
        {
            project.Store.SaveCalibration(ProjectionKit.Calibrate(project.VideoId, 0, Math.Min(frames - 1, calibratedTo)), ProjectionKit.Actor);
        }

        return project;
    }

    private PitchProjectionService NewService(Func<ProjectStore?> store, IUiDispatcher? ui = null, Action<string>? log = null)
    {
        var service = new PitchProjectionService(store, ui, log: log ?? (_ => { }));
        _disposables.Add(service);
        return service;
    }

    private static async Task RunToEndAsync(PitchProjectionService service)
    {
        service.RequestRecompute();
        await service.WaitIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task Frames_inside_a_valid_calibration_get_a_position_and_the_rest_stay_UNKNOWN_NoCalibration_and_the_fingerprint_is_stored_after_the_last_row()
    {
        var project = NewProject(frames: 600, calibratedTo: 299);
        var service = NewService(() => project.Store);

        await RunToEndAsync(service);

        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 599));
        var stored = ProjectionKit.Stored(project.Store, project.VideoId, 0, 599);
        Assert.Equal(Tracks * 600, stored.Count);
        Assert.All(stored.Where(s => s.Key.Frame <= 299), s => Assert.True(s.Value.Pitch.IsKnown && s.Value.InPitch.IsKnown));
        Assert.All(stored.Where(s => s.Key.Frame > 299), s =>
        {
            Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), s.Value.Pitch);
            Assert.Equal(Known.Unknown<bool>(UnknownReason.NoCalibration), s.Value.InPitch);
        });
        var state = project.Store.GetPitchProjection(project.VideoId)!;
        Assert.Equal(64, state.Fingerprint.Length);
        Assert.Equal(Tracks * 600, state.Rows);
    }

    [Fact]
    public async Task With_no_confirmed_pitch_size_every_position_stays_UNKNOWN_and_the_status_says_there_is_no_usable_calibration()
    {
        var project = NewProject(confirmSize: false);
        var service = NewService(() => project.Store);

        await RunToEndAsync(service);

        Assert.Equal(PitchProjectionPhase.NoCalibration, service.Phase);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 599));
        Assert.All(ProjectionKit.Stored(project.Store, project.VideoId, 0, 599).Values, v => Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), v.Pitch));
        Assert.Equal(Loc.Instance[Strings.ProjectionStatusNoCalibration], service.StatusText);
    }

    [Fact]
    public async Task The_same_inputs_again_compute_and_write_nothing()
    {
        var project = NewProject();
        var service = NewService(() => project.Store);
        await RunToEndAsync(service);
        Assert.Equal(1, service.ComputedVideoCount);
        var audit = project.Store.ListAudit().Count;
        var revision = project.Store.GetTrackDataRevision(project.VideoId);
        var fingerprint = project.Store.GetPitchProjection(project.VideoId)!;

        await RunToEndAsync(service);
        await RunToEndAsync(service);

        Assert.Equal(1, service.ComputedVideoCount);
        Assert.Equal(2, service.SkippedVideoCount);
        Assert.Equal(audit, project.Store.ListAudit().Count);
        Assert.Equal(revision, project.Store.GetTrackDataRevision(project.VideoId));
        Assert.Equal(fingerprint, project.Store.GetPitchProjection(project.VideoId)); // not even the completion time moved
    }

    [Fact]
    public async Task A_fresh_service_on_a_finished_project_skips_it_so_opening_a_project_again_costs_nothing()
    {
        var project = NewProject();
        await RunToEndAsync(NewService(() => project.Store));

        var second = NewService(() => project.Store);
        await RunToEndAsync(second);

        Assert.Equal(0, second.ComputedVideoCount);
        Assert.Equal(1, second.SkippedVideoCount);
    }

    [Fact]
    public async Task Saving_changing_and_deleting_a_calibration_makes_the_positions_follow()
    {
        var project = NewProject(calibrate: false);
        var service = NewService(() => project.Store);
        await RunToEndAsync(service);
        Assert.Equal(PitchProjectionPhase.NoCalibration, service.Phase);

        var first = ProjectionKit.Calibrate(project.VideoId, 0, 199);
        project.Store.SaveCalibration(first, ProjectionKit.Actor);
        await RunToEndAsync(service);
        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 599));
        Assert.True(ProjectionKit.Stored(project.Store, project.VideoId, 199, 199).Values.All(v => v.Pitch.IsKnown));
        Assert.True(ProjectionKit.Stored(project.Store, project.VideoId, 200, 200).Values.All(v => !v.Pitch.IsKnown));

        project.Store.SaveCalibration(first with { ValidSpan = new FrameSpan(100, 399) }, ProjectionKit.Actor);
        await RunToEndAsync(service);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 599));
        Assert.True(ProjectionKit.Stored(project.Store, project.VideoId, 99, 99).Values.All(v => !v.Pitch.IsKnown));
        Assert.True(ProjectionKit.Stored(project.Store, project.VideoId, 399, 399).Values.All(v => v.Pitch.IsKnown));

        project.Store.DeleteCalibration(first.Id, ProjectionKit.Actor);
        await RunToEndAsync(service);
        Assert.Equal(PitchProjectionPhase.NoCalibration, service.Phase);
        Assert.All(ProjectionKit.Stored(project.Store, project.VideoId, 0, 599).Values, v => Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), v.Pitch));
        Assert.Equal(4, service.ComputedVideoCount); // the first run, the new calibration, the changed span and the deletion each had other inputs
    }

    [Fact]
    public async Task A_cylinder_calibration_is_projected_with_its_model_and_a_change_of_its_parameters_makes_the_positions_follow()
    {
        var project = NewProject(calibrate: false);
        var service = NewService(() => project.Store);
        var homography = ProjectionKit.Calibrate(project.VideoId, 0, 599);
        var evaluation = CalibrationEvaluator.Evaluate(new CalibrationInput(homography.Pairs, Known.Of(ImageSide.Left), Known.Of(105.0), Known.Of(68.0), ProjectionKit.ImageWidth, ProjectionKit.ImageHeight, CalibrationModelKind.Cylinder));
        Assert.True(evaluation.IsValid, string.Join(",", evaluation.Issues));
        var cylinder = homography with
        {
            Homography = evaluation.HomographyValues,
            ModelKind = CalibrationModelKind.Cylinder,
            ModelParams = evaluation.ModelParameters,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx,
            CheckErrorM = evaluation.CheckErrorM,
            IsValid = true,
        };

        project.Store.SaveCalibration(cylinder, ProjectionKit.Actor);
        await RunToEndAsync(service);
        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 599));
        var first = ProjectionKit.Stored(project.Store, project.VideoId, 10, 10).Values.Select(v => v.Pitch.Value).ToList();

        // the same nine values with half the focal length: a curved picture where there was a flat one, so other positions and a recomputation (the fingerprint holds kind and numbers)
        project.Store.SaveCalibration(cylinder with { ModelParams = [cylinder.ModelParams[0] * 0.5, cylinder.ModelParams[1]] }, ProjectionKit.Actor);
        await RunToEndAsync(service);
        Assert.Equal(2, service.ComputedVideoCount);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 599));
        var second = ProjectionKit.Stored(project.Store, project.VideoId, 10, 10).Values.Select(v => v.Pitch.Value).ToList();
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task The_export_projection_current_fingerprint_equals_the_one_the_service_stores_for_a_cylinder_calibration_and_follows_its_parameters()
    {
        var project = NewProject(calibrate: false);
        var service = NewService(() => project.Store);
        var homography = ProjectionKit.Calibrate(project.VideoId, 0, 599);
        var evaluation = CalibrationEvaluator.Evaluate(new CalibrationInput(homography.Pairs, Known.Of(ImageSide.Left), Known.Of(105.0), Known.Of(68.0), ProjectionKit.ImageWidth, ProjectionKit.ImageHeight, CalibrationModelKind.Cylinder));
        Assert.True(evaluation.IsValid, string.Join(",", evaluation.Issues));
        var cylinder = homography with
        {
            Homography = evaluation.HomographyValues, ModelKind = CalibrationModelKind.Cylinder, ModelParams = evaluation.ModelParameters,
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx, CheckErrorM = evaluation.CheckErrorM, IsValid = true,
        };

        project.Store.SaveCalibration(cylinder, ProjectionKit.Actor);
        await RunToEndAsync(service);
        var stored = project.Store.GetPitchProjection(project.VideoId)!.Fingerprint;
        var current = Sptb.Desktop.Export.ProjectionCurrency.Fingerprints(project.Store)[project.VideoId.Hex];
        Assert.Equal(stored, current); // the manifest says "projection current" for a cylinder calibration too

        // a changed parameter changes the fingerprint the export computes, so a stale projection is seen as stale before the service has run again
        project.Store.SaveCalibration(cylinder with { ModelParams = [cylinder.ModelParams[0] * 0.5, cylinder.ModelParams[1]] }, ProjectionKit.Actor);
        var changed = Sptb.Desktop.Export.ProjectionCurrency.Fingerprints(project.Store)[project.VideoId.Hex];
        Assert.NotEqual(stored, changed);
        await RunToEndAsync(service);
        Assert.Equal(changed, project.Store.GetPitchProjection(project.VideoId)!.Fingerprint);

        // and the same nine values read as a homography are another fingerprint (the kind is in it)
        project.Store.SaveCalibration(cylinder with { ModelKind = CalibrationModelKind.Homography, ModelParams = [] }, ProjectionKit.Actor);
        Assert.NotEqual(changed, Sptb.Desktop.Export.ProjectionCurrency.Fingerprints(project.Store)[project.VideoId.Hex]);
    }

    [Fact]
    public async Task A_new_pitch_size_makes_the_old_calibration_unusable_at_once_even_though_its_row_still_says_valid()
    {
        var project = NewProject();
        var service = NewService(() => project.Store);
        await RunToEndAsync(service);
        Assert.True(ProjectionKit.Stored(project.Store, project.VideoId, 10, 10).Values.All(v => v.Pitch.IsKnown));

        ProjectionKit.SaveMatch(project, 100, 64); // the calibration row is not touched here: the evaluation for the new size decides

        await RunToEndAsync(service);

        Assert.True(project.Store.ListCalibrations(project.VideoId).Single().IsValid);
        Assert.All(ProjectionKit.Stored(project.Store, project.VideoId, 0, 599).Values, v => Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.NoCalibration), v.Pitch));
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 599));
    }

    [Fact]
    public async Task Two_calibrations_that_claim_the_same_frames_make_those_frames_Ambiguous_and_nothing_is_chosen()
    {
        var project = NewProject(calibrate: false);
        project.Store.SaveCalibration(ProjectionKit.Calibrate(project.VideoId, 0, 299), ProjectionKit.Actor);
        project.Store.SaveCalibration(ProjectionKit.Calibrate(project.VideoId, 200, 599), ProjectionKit.Actor);
        var service = NewService(() => project.Store);

        await RunToEndAsync(service);

        var overlap = ProjectionKit.Stored(project.Store, project.VideoId, 250, 250).Values;
        Assert.All(overlap, v => Assert.Equal(Known.Unknown<PitchPoint>(UnknownReason.Ambiguous), v.Pitch));
        Assert.True(ProjectionKit.Stored(project.Store, project.VideoId, 100, 100).Values.All(v => v.Pitch.IsKnown));
        Assert.True(ProjectionKit.Stored(project.Store, project.VideoId, 400, 400).Values.All(v => v.Pitch.IsKnown));
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 599));
    }

    [Fact]
    public async Task Nothing_but_the_five_pitch_columns_changes_in_the_whole_run()
    {
        var project = NewProject();
        var before = Snapshot(project);
        var tracksBefore = project.Store.ListTracks(project.VideoId);

        await RunToEndAsync(NewService(() => project.Store));

        Assert.Equal(before, Snapshot(project)); // box, foot, source, confidence of every row, byte for byte
        Assert.Equal(tracksBefore, project.Store.ListTracks(project.VideoId));
        Assert.True(project.Store.CheckIntegrity().IsOk);
    }

    private static List<string> Snapshot(SyntheticMatchProject project)
    {
        var rows = new List<string>();
        foreach (var point in project.Store.ListTrackPointsInRange(project.VideoId, 0, 100_000))
        {
            rows.Add($"{point.TrackId}|{point.Frame}|{point.BBox}|{point.Foot}|{point.Source}|{point.Confidence}");
        }

        return rows;
    }

    [Fact]
    public async Task A_run_that_was_cancelled_and_then_run_again_gives_exactly_the_same_rows_as_a_run_that_was_never_cancelled()
    {
        var straight = NewProject(frames: 12_000);
        await RunToEndAsync(NewService(() => straight.Store));

        var project = NewProject(frames: 12_000);
        var service = NewService(() => project.Store);
        var writes = 0;
        service.FramesWritten += (_, _) =>
        {
            if (Interlocked.Increment(ref writes) == 2)
            {
                service.Cancel(); // a person pressed "stop" after the second window
            }
        };
        service.RequestRecompute();
        await service.WaitIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(PitchProjectionPhase.Cancelled, service.Phase);
        Assert.Null(project.Store.GetPitchProjection(project.VideoId)); // no claim of completeness
        Assert.NotEqual(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 11_999)); // partly new, partly old
        Assert.True(service.CanRetry);

        service.Retry();
        await service.WaitIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 11_999));
        Assert.Equal(ProjectionKit.Stored(straight.Store, straight.VideoId, 0, 11_999).Select(kv => kv.Value).OrderBy(v => v.Pitch.IsKnown ? v.Pitch.Value.X : -1).ToList(),
            ProjectionKit.Stored(project.Store, project.VideoId, 0, 11_999).Select(kv => kv.Value).OrderBy(v => v.Pitch.IsKnown ? v.Pitch.Value.X : -1).ToList());
    }

    [Fact]
    public async Task Stopping_for_a_closing_project_ends_the_run_quietly_it_is_not_shown_as_cancelled_by_a_person_and_a_later_request_runs_normally()
    {
        var project = NewProject(frames: 12_000);
        var service = NewService(() => project.Store);
        var writes = 0;
        service.FramesWritten += (_, _) =>
        {
            if (Interlocked.Increment(ref writes) == 2)
            {
                service.Stop();
            }
        };
        service.RequestRecompute();
        await service.WaitIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(PitchProjectionPhase.Idle, service.Phase); // not "Cancelled": nobody pressed stop
        Assert.False(service.CanRetry);
        Assert.Null(project.Store.GetPitchProjection(project.VideoId));

        await RunToEndAsync(service); // the next project open asks again: no "stopped by a person" state is in the way
        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 11_999));
    }

    [Fact]
    public async Task Closing_during_the_calculation_ends_it_without_an_exception_without_a_claim_and_the_next_open_finishes_it()
    {
        var project = NewProject(frames: 12_000);
        var service = NewService(() => project.Store);
        Task? shutdown = null;
        var started = new TaskCompletionSource();
        var first = 0;
        service.FramesWritten += (_, _) =>
        {
            if (Interlocked.Increment(ref first) == 1)
            {
                shutdown = service.PrepareForShutdownAsync(); // the window is closing: not awaited here, it waits for this very calculation
                started.SetResult();
            }
        };
        service.RequestRecompute();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));

        await shutdown!.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(service.HasPendingWork);
        Assert.Null(project.Store.GetPitchProjection(project.VideoId));
        var after = project.Store.GetTrackDataRevision(project.VideoId);
        await Task.Delay(200);
        Assert.Equal(after, project.Store.GetTrackDataRevision(project.VideoId));
        service.RequestRecompute(); // after closing nothing starts again
        Assert.False(service.HasPendingWork);

        var reopened = NewService(() => project.Store);
        await RunToEndAsync(reopened);
        Assert.Equal(PitchProjectionPhase.UpToDate, reopened.Phase);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 11_999));
    }

    [Fact]
    public async Task A_calibration_saved_while_the_calculation_runs_stops_it_and_starts_again_with_the_new_inputs()
    {
        var project = NewProject(frames: 12_000, calibratedTo: 5999);
        var service = NewService(() => project.Store);
        var changed = 0;
        service.FramesWritten += (_, _) =>
        {
            if (Interlocked.Increment(ref changed) == 1)
            {
                project.Store.SaveCalibration(project.Store.ListCalibrations(project.VideoId).Single() with { ValidSpan = new FrameSpan(0, 8999) }, ProjectionKit.Actor);
                service.RequestRecompute();
            }
        };

        await RunToEndAsync(service);

        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 11_999));
        Assert.True(ProjectionKit.Stored(project.Store, project.VideoId, 8999, 8999).Values.All(v => v.Pitch.IsKnown));
        Assert.True(ProjectionKit.Stored(project.Store, project.VideoId, 9000, 9000).Values.All(v => !v.Pitch.IsKnown));
        Assert.Equal(1, service.ComputedVideoCount); // the first, outdated calculation was dropped, not counted
        Assert.True(service.RunCount >= 2);
    }

    [Fact]
    public async Task A_calibration_of_another_video_saved_while_one_video_is_calculated_is_not_lost_it_is_calculated_after_the_run_with_a_claim_that_matches_it()
    {
        var project = NewProject(frames: 12_000, calibratedTo: 5999);
        var second = project.AddVideo('b', 4, 3000);
        project.Store.SaveCalibration(ProjectionKit.Calibrate(second, 0, 999), ProjectionKit.Actor);
        var service = NewService(() => project.Store);
        var changed = 0;
        service.FramesWritten += (_, e) =>
        {
            if (Interlocked.Increment(ref changed) == 1)
            {
                // The video being calculated is not the one whose calibration changes: the request must not be dropped because "the current video's inputs are the same".
                var other = e.VideoId == project.VideoId ? second : project.VideoId;
                var calibration = project.Store.ListCalibrations(other).Single();
                project.Store.SaveCalibration(calibration with { ValidSpan = new FrameSpan(0, other == second ? 1999 : 8999) }, ProjectionKit.Actor);
                service.RequestRecompute();
            }
        };

        await RunToEndAsync(service);

        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 11_999));
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, second, 0, 2999));
        foreach (var video in new[] { project.VideoId, second })
        {
            var claim = project.Store.GetPitchProjection(video);
            Assert.NotNull(claim);
            var projector = Sptb.Analytics.Projection.TrackPitchProjector.Create(project.Store.ListCalibrations(video), Known.Of(105.0), Known.Of(68.0), ProjectionKit.ImageWidth, ProjectionKit.ImageHeight);
            Assert.Equal(projector.Fingerprint, claim!.Fingerprint); // a claim for the inputs of now, not for the ones the plan was made with
        }
    }

    [Fact]
    public async Task A_person_edit_while_the_calculation_runs_makes_it_refuse_the_claim_and_run_again()
    {
        var project = NewProject(frames: 12_000);
        var service = NewService(() => project.Store);
        var edited = 0;
        service.FramesWritten += (_, _) =>
        {
            if (Interlocked.Increment(ref edited) == 1)
            {
                project.Store.SetTrackPoint(SyntheticMatchProject.TrackId(1), 11_000, new ImageBox(100, 1200, 140, 1300), new ImagePoint(120, 1300), ProjectionKit.Actor);
            }
        };

        await RunToEndAsync(service);

        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.True(service.RunCount >= 2);
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 11_999));
        var point = project.Store.ListTrackPointsInRange(project.VideoId, 11_000, 11_000).Single(p => p.TrackId == SyntheticMatchProject.TrackId(1));
        Assert.Equal(Source.Human, point.Source);
        Assert.True(point.Pitch.IsKnown); // the edited point has the position of its new foot
    }

    [Fact]
    public async Task A_point_a_person_edited_gets_its_position_at_once_and_the_whole_video_is_made_current_afterwards()
    {
        var project = NewProject();
        var service = NewService(() => project.Store);
        await RunToEndAsync(service);
        var track = SyntheticMatchProject.TrackId(2);
        project.Store.SetTrackPoint(track, 50, new ImageBox(200, 1250, 240, 1350), new ImagePoint(220, 1350), ProjectionKit.Actor);
        Assert.Null(project.Store.GetPitchProjection(project.VideoId)); // the edit voided the claim: a person who forgets to ask is still covered at the next open
        Assert.False(ProjectionKit.Stored(project.Store, project.VideoId, 50, 50)[(track, 50)].Pitch.IsKnown);

        var known = await service.RecomputePointAsync(project.VideoId, track, 50);
        Assert.True(known);
        await service.WaitIdleAsync().WaitAsync(TimeSpan.FromSeconds(30));

        Assert.NotNull(project.Store.GetPitchProjection(project.VideoId));
        Assert.Equal(0, ProjectionKit.Mismatches(project.Store, project.VideoId, 0, 599));
    }

    [Fact]
    public async Task A_failure_shows_the_failed_text_and_run_again_works_once_the_project_can_be_read()
    {
        var project = NewProject();
        var good = project.Store;
        var brokenPath = Path.Combine(Path.GetTempPath(), "sptb-t16m-broken-" + Guid.NewGuid().ToString("N") + ".sptb");
        var broken = ProjectStore.Create(brokenPath);
        broken.Dispose(); // a store whose file is closed: every call refuses
        ProjectStore? current = broken;
        var logged = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var service = NewService(() => current, log: logged.Enqueue);

        await RunToEndAsync(service);

        Assert.Equal(PitchProjectionPhase.Failed, service.Phase);
        var line = Assert.Single(logged); // the details of a failure go to the application log, not only to the debugger
        Assert.Contains("StorageException", line, StringComparison.Ordinal);
        Assert.True(service.CanRetry);
        Assert.Equal(Loc.Instance[Strings.ProjectionStatusFailed], service.StatusText);
        Assert.True(service.RetryCommand.CanExecute(null));

        current = good;
        service.RetryCommand.Execute(null);
        await service.WaitIdleAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(PitchProjectionPhase.UpToDate, service.Phase);
        Assert.False(service.CanRetry);
        foreach (var leftover in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(brokenPath) + "*"))
        {
            File.Delete(leftover);
        }
    }

    [Fact]
    public async Task The_status_is_in_thai_and_in_english_and_follows_the_language()
    {
        var project = NewProject();
        var service = NewService(() => project.Store);
        await RunToEndAsync(service);
        Sta.Run(() => // the language is global and a window of another test may still listen to it: change it only on the shared UI thread
        {
            var before = Loc.Instance.Language;
            try
            {
                Loc.Instance.Language = AppLanguage.English;
                var english = service.StatusText;
                Loc.Instance.Language = AppLanguage.Thai;
                var thai = service.StatusText;
                Assert.NotEqual(english, thai);
                Assert.Contains(thai, t => t is >= '\u0E00' and <= '\u0E7F');
                Assert.Equal("Pitch positions are up to date", english);
            }
            finally
            {
                Loc.Instance.Language = before;
            }
        });
    }

    [Fact]
    public async Task State_changes_reach_the_ui_only_through_the_dispatcher_and_asking_for_a_calculation_returns_at_once()
    {
        var project = NewProject(frames: 12_000);
        var ui = new QueueDispatcher();
        var service = NewService(() => project.Store, ui);
        var draining = 0;
        var raisedOutsideTheQueue = 0; // a change that did not come out of the dispatcher queue (the test thread plays the UI thread while it drains)
        service.PropertyChanged += (_, _) =>
        {
            if (Volatile.Read(ref draining) == 0)
            {
                Interlocked.Increment(ref raisedOutsideTheQueue);
            }
        };

        void Drain()
        {
            Volatile.Write(ref draining, 1);
            try
            {
                ui.Drain();
            }
            finally
            {
                Volatile.Write(ref draining, 0);
            }
        }

        var timer = Stopwatch.StartNew();
        service.RequestRecompute();
        var asked = timer.Elapsed;
        var worstTick = TimeSpan.Zero;
        while (service.HasPendingWork)
        {
            var tick = Stopwatch.StartNew();
            Drain();
            _ = service.StatusText;
            _ = service.ProgressPercent;
            _ = service.IsBusy;
            tick.Stop();
            worstTick = tick.Elapsed > worstTick ? tick.Elapsed : worstTick;
            await Task.Delay(5);
        }

        Drain();
        Assert.True(asked < TimeSpan.FromMilliseconds(50), $"RequestRecompute took {asked.TotalMilliseconds:F1} ms");
        Assert.True(worstTick < TimeSpan.FromMilliseconds(50), $"one ui tick took {worstTick.TotalMilliseconds:F1} ms");
        Assert.Equal(0, Volatile.Read(ref raisedOutsideTheQueue));
        Assert.True(ui.Posted > 2);
        Assert.Equal(100, service.ProgressPercent);
    }

    [Fact]
    public async Task Progress_goes_up_to_one_hundred_percent_in_whole_numbers_and_never_back()
    {
        var project = NewProject(frames: 12_000);
        var service = NewService(() => project.Store);
        var seen = new List<double>();
        service.PropertyChanged += (_, _) => seen.Add(service.ProgressPercent);

        await RunToEndAsync(service);

        Assert.Equal(100, seen[^1]);
        Assert.All(seen, p => Assert.Equal(Math.Floor(p), p));
        Assert.True(seen.Count > 5);
        for (var i = 1; i < seen.Count; i++)
        {
            Assert.True(seen[i] >= seen[i - 1] || seen[i - 1] == 100 || seen[i] == 0, $"progress went back: {seen[i - 1]} -> {seen[i]}");
        }
    }

    private sealed class QueueDispatcher : IUiDispatcher
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _queue = new();
        private int _posted;

        public int Posted => Volatile.Read(ref _posted);

        public void Post(Action action)
        {
            Interlocked.Increment(ref _posted);
            _queue.Enqueue(action);
        }

        public void Drain()
        {
            while (_queue.TryDequeue(out var action))
            {
                action();
            }
        }
    }
}

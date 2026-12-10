using System.Security.Cryptography;
using Sptb.Analytics.Calibration;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Project;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Storage;
using Sptb.Storage.Sqlite;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T16 acceptance 6: the Calibrate page view model (pairs, errors, overlay, save, reopen, overlap, delete) on a real project store and the fake player.</summary>
public sealed class CalibratePageViewModelTests : IDisposable
{
    private const int FrameCount = 60;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t16-vm-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];
    private readonly PitchModel _model = PitchModel.Create(105, 68)!;

    public CalibratePageViewModelTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        for (var i = _disposables.Count - 1; i >= 0; i--)
        {
            _disposables[i].Dispose();
        }

        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // A locked temp file only leaves a folder in the temp directory.
        }
    }

    private sealed class NoPicker : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => null;
    }

    private sealed class RecordingTheme : Sptb.Desktop.Theming.IThemeService
    {
        public Sptb.Desktop.Theming.ThemeKind Current { get; private set; } = Sptb.Desktop.Theming.ThemeKind.Dark;

        public void Apply(Sptb.Desktop.Theming.ThemeKind theme) => Current = theme;
    }

    private sealed class StubPickers : IProjectFilePicker, IFilePicker
    {
        public string? PickNewProjectPath(string title, string filter, string initialFolder, string suggestedFileName) => null;

        public string? PickOpenProjectPath(string title, string filter, string initialFolder) => null;

        public string? PickVideoFile(string title, string filter) => null;
    }

    private sealed class StubVerifier : IVideoVerifier
    {
        public async Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            await using var stream = File.OpenRead(path);
            var hex = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
            return ReviewTracksConfigAndCacheTests.MakeVerified(hex, FrameCount, true, FrameCount, width: 1280, height: 384);
        }
    }

    private sealed record Rig(ProjectViewModel Project, VideoViewModel Video, string ProjectPath);

    /// <summary>A project with one bound video that is also open in the (fake) player: 1280 x 384, 60 frames.</summary>
    private async Task<Rig> SetupAsync()
    {
        var videoPath = Path.Combine(_dir, "clip.mp4");
        await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4, 5, 6, 7, 8]);
        var player = new FakeVideoPlayer(1280, 384, FrameCount, 25, 1);
        _disposables.Add(player);
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        _disposables.Add(video);
        var project = new ProjectViewModel(
            new ProjectStoreOpener(),
            new RecentProjectsStore(Path.Combine(_dir, "recent.json")),
            new StubPickers(),
            new StubPickers(),
            new ProjectFolderAdvisor(SystemStorageLocationEnvironment.Instance, [_dir]),
            new StubVerifier());
        _disposables.Add(project);
        var path = Path.Combine(_dir, "test.sptb");
        await project.CreateAsync(path);
        await project.AddVideoAsync(videoPath, null);
        await video.OnOpenedAsync(await player.OpenAsync(videoPath, null, CancellationToken.None));
        await Sta.DrainAsync();
        return new Rig(project, video, path);
    }

    /// <summary>A plain camera: pitch metres to picture pixels (T1 at the top, G1 on the left, mild perspective). Every ready-made point lands inside 1280 x 384.</summary>
    private static ImagePoint Camera(PitchPoint p, bool g1Right = false)
    {
        var w = 1 + (0.004 * (68 - p.Y));
        var u = (120 + (10.8 * p.X)) / w;
        var v = (40 + (4.4 * p.Y)) / w;
        return g1Right ? new ImagePoint(1280 - u, 384 - v) : new ImagePoint(u, v);
    }

    private static readonly string[] UsedIds = ["corner.g1.t1", "corner.g1.t2", "corner.g2.t1", "corner.g2.t2"];
    private static readonly string[] CheckIds = ["centre.spot", "halfway.t1"];

    private void Add(CalibratePageViewModel vm, string id, bool g1Right = false)
    {
        var landmark = _model.Find(id)!;
        Assert.True(vm.BeginPoint(Camera(landmark.Point, g1Right)), id);
        Assert.True(vm.AssignLandmark(id), id);
    }

    private static async Task<CalibratePageViewModel> ActiveAsync(Rig rig)
    {
        var vm = new CalibratePageViewModel(rig.Video, rig.Project);
        await vm.ActivateAsync();
        await Sta.DrainAsync();
        return vm;
    }

    private static async Task ConfirmSizeAsync(CalibratePageViewModel vm)
    {
        await vm.ConfirmPitchSizeCommand.ExecuteAsync();
        await vm.FlushAsync();
        await Sta.DrainAsync();
    }

    [Fact]
    public Task Pairs_added_update_the_error_and_the_overlay_and_the_validity_rules_show_why() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);

        Assert.True(vm.CanWork);
        Assert.False(vm.IsValid);
        Assert.Empty(vm.OverlayPolylines);

        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        // 4 pairs: the homography exists, the overlay is drawn, the pixel error is NotApplicable (exactly 4), but nothing is valid yet: G1 side and the pitch size are UNKNOWN.
        Assert.Equal(4, vm.Pairs.Count);
        Assert.NotNull(vm.Evaluation!.Homography);
        Assert.NotEmpty(vm.OverlayPolylines);
        Assert.False(vm.Evaluation.ReprojectionErrorPx.TryGetValue(out _));
        Assert.Equal(UnknownReason.NotApplicable, vm.Evaluation.ReprojectionErrorPx.Reason);
        Assert.Contains(CalibrationIssue.G1SideUnknown, vm.Evaluation.Issues);
        Assert.Contains(CalibrationIssue.PitchSizeUnknown, vm.Evaluation.Issues);
        Assert.False(vm.IsValid);
        Assert.Equal(vm.Evaluation.Issues.Count, vm.IssueLines.Count);

        // The 105 x 68 on screen is only a proposal: choosing G1 is not enough, the size must be confirmed.
        vm.SetG1(ImageSide.Left);
        Assert.False(vm.IsValid);
        Assert.False(vm.IsPitchSizeConfirmed);
        await ConfirmSizeAsync(vm);
        Assert.True(vm.IsPitchSizeConfirmed);
        Assert.True(vm.IsValid);
        Assert.Equal(UnknownReason.NotObserved, vm.Evaluation!.CheckErrorM.Reason);

        // Two more pairs marked as check points: the check error appears (the camera is exact, so it is ~0); the used pairs stay 4, so the pixel error stays NotApplicable.
        foreach (var id in CheckIds)
        {
            Add(vm, id);
            vm.SetCheck(vm.Pairs.Count - 1, true);
        }

        Assert.Equal(6, vm.Pairs.Count);
        Assert.True(vm.Pairs[4].IsCheck);
        Assert.True(vm.Evaluation!.CheckErrorM.TryGetValue(out var check));
        Assert.True(check < 1e-6, $"check error {check}");
        Assert.Equal(2, vm.Evaluation.CheckPairCount);
        Assert.Equal(4, vm.Evaluation.UsedPairCount);
        Assert.True(vm.IsValid);

        // A 5th used pair gives a measured pixel error.
        Add(vm, "penalty.spot.g1");
        Assert.True(vm.Evaluation!.ReprojectionErrorPx.TryGetValue(out var px));
        Assert.True(px < 1e-6, $"reprojection error {px}");
        Assert.Contains("px", vm.ReprojectionText, StringComparison.Ordinal);
    });

    [Fact]
    public Task A_wrong_pair_makes_the_calibration_not_valid_with_the_reason_and_the_text_follows_the_language() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in UsedIds.Concat(["penalty.spot.g1"]))
        {
            Add(vm, id);
        }

        Assert.True(vm.IsValid);

        // Move one clicked point 120 px away: the reprojection error is far over 0.5% of the picture diagonal (~6.7 px).
        var first = vm.PairStates[0].Image;
        Assert.True(vm.MovePair(0, new ImagePoint(first.X + 120, first.Y)));
        Assert.False(vm.IsValid);
        Assert.Contains(CalibrationIssue.ReprojectionTooLarge, vm.Evaluation!.Issues);

        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            Assert.Contains("reprojection", string.Join(' ', vm.IssueLines), StringComparison.OrdinalIgnoreCase);
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.DoesNotContain("reprojection", string.Join(' ', vm.IssueLines), StringComparison.OrdinalIgnoreCase);
            Assert.Matches("[฀-๿]", string.Join(' ', vm.IssueLines));
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public Task Swapping_T1_and_T2_labels_gives_an_exact_fit_but_is_refused_as_mirrored_with_a_reason_in_both_languages() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in UsedIds.Concat(["penalty.spot.g1"]))
        {
            // the picture point is where the landmark really is, but the person names the touchline-mirrored landmark
            var truth = _model.Find(id)!.Point;
            var mirrored = _model.FindByPoint(new PitchPoint(truth.X, 68 - truth.Y), 1e-6)!;
            Assert.True(vm.BeginPoint(Camera(truth)));
            Assert.True(vm.AssignLandmark(mirrored.Id));
        }

        Assert.False(vm.IsValid);
        Assert.Contains(CalibrationIssue.MirroredPairs, vm.Evaluation!.Issues);
        Assert.True(vm.Evaluation.ReprojectionErrorPx.Value < 1e-6, "the mirrored fit is exact");
        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            Assert.Contains("mirror", string.Join(' ', vm.IssueLines), StringComparison.OrdinalIgnoreCase);
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Matches("[\\u0E00-\\u0E7F]", string.Join(' ', vm.IssueLines));
            Assert.DoesNotContain("[Calibrate", string.Join(' ', vm.IssueLines), StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = old;
        }

        // The right labelling of the same clicks is valid.
        vm.StartNew();
        foreach (var id in UsedIds.Concat(["penalty.spot.g1"]))
        {
            Add(vm, id);
        }

        Assert.True(vm.IsValid);
    });

    [Fact]
    public Task Landmark_names_say_which_touchline_is_T1_as_seen_standing_at_G1_facing_G2() => Sta.RunAsync(async () =>
    {
        await Task.CompletedTask;
        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var t1 = CalibratePageViewModel.LabelFor(_model.Find("corner.g1.t1")!);
            var t2 = CalibratePageViewModel.LabelFor(_model.Find("corner.g1.t2")!);
            Assert.Contains("T1", t1, StringComparison.Ordinal);
            Assert.Contains("left of G1, facing G2", t1, StringComparison.Ordinal);
            Assert.Contains("T2", t2, StringComparison.Ordinal);
            Assert.Contains("right of G1, facing G2", t2, StringComparison.Ordinal);
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Contains("ซ้ายเมื่อยืนที่ G1 หันหน้าไป G2", CalibratePageViewModel.LabelFor(_model.Find("halfway.t1")!), StringComparison.Ordinal);
            Assert.Contains("ขวาเมื่อยืนที่ G1 หันหน้าไป G2", CalibratePageViewModel.LabelFor(_model.Find("halfway.t2")!), StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public Task Without_check_points_a_valid_calibration_shows_a_visible_accuracy_warning_that_goes_away_with_a_check_point() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        Assert.Equal(string.Empty, vm.AccuracyWarningText); // nothing computed yet
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        Assert.True(vm.IsValid);
        Assert.True(vm.HasAccuracyWarning);
        Assert.Contains("check points", vm.AccuracyWarningText, StringComparison.OrdinalIgnoreCase);
        Add(vm, "penalty.spot.g1"); // five used pairs, still no check point
        Assert.True(vm.IsValid);
        Assert.True(vm.HasAccuracyWarning);
        Add(vm, "centre.spot");
        vm.SetCheck(vm.Pairs.Count - 1, true);
        Assert.True(vm.IsValid);
        Assert.False(vm.HasAccuracyWarning);
        Assert.Equal(string.Empty, vm.AccuracyWarningText);
    });

    [Fact]
    public Task Changing_the_confirmed_pitch_size_turns_saved_valid_calibrations_into_not_valid_with_a_visible_reason() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        var videoId = VideoId.Parse(rig.Video.Info!.VideoId);
        Assert.True(rig.Project.Store!.ListCalibrations(videoId).Single().IsValid);

        // Confirming the same size again changes nothing.
        await ConfirmSizeAsync(vm);
        Assert.True(rig.Project.Store.ListCalibrations(videoId).Single().IsValid);

        // A different confirmed size: the saved calibration was made for 105 x 68 and is no longer valid for the match.
        vm.PitchLengthText = "100";
        vm.PitchWidthText = "64";
        await ConfirmSizeAsync(vm);
        var stored = rig.Project.Store.ListCalibrations(videoId).Single();
        Assert.False(stored.IsValid);
        Assert.All(stored.Homography, v => Assert.Equal(0, v));
        Assert.False(stored.ConfirmedBy.IsKnown); // the confirmation was withdrawn with the old size
        Assert.Equal(4, stored.Pairs.Count); // the pairs are kept
        Assert.Contains(rig.Project.Store.ListAudit(), a => a.Command == "SaveCalibration" && a.Actor == ProjectViewModel.Actor);

        var row = Assert.Single(vm.Saved);
        Assert.Contains("pitch size changed", row.DisplayText, StringComparison.Ordinal);
        Assert.Contains("pitch size changed", vm.StatusText, StringComparison.OrdinalIgnoreCase);

        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Contains("ขนาดสนามเปลี่ยน", row.DisplayText, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = old;
        }

        // Opening it says the same, and saving it again with the new size makes a new confirmation.
        vm.SelectedSaved = row;
        vm.OpenSavedCommand.Execute(null);
        Assert.Contains("pitch size changed", vm.StatusText, StringComparison.OrdinalIgnoreCase);
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.True(rig.Project.Store.ListCalibrations(videoId).Single().ConfirmedBy.IsKnown);
    });

    [Fact]
    public Task A_failing_activation_is_shown_on_the_page_and_does_not_throw() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = new CalibratePageViewModel(rig.Video, rig.Project);
        rig.Project.Store!.Dispose();
        await vm.ActivateAsync();
        await Sta.DrainAsync();
        Assert.NotEqual(string.Empty, vm.StatusText);
        Assert.Contains("Could not read", vm.StatusText, StringComparison.Ordinal);
    });

    [Fact]
    public Task Save_close_reopen_the_project_and_the_calibration_comes_back_complete() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in UsedIds.Concat(["penalty.spot.g1", "penalty.spot.g2"]))
        {
            Add(vm, id);
        }

        foreach (var id in CheckIds)
        {
            Add(vm, id);
            vm.SetCheck(vm.Pairs.Count - 1, true);
        }

        vm.SpanStartText = "10";
        vm.SpanEndText = "39";
        var expected = vm.PairStates.ToList();
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        await Sta.DrainAsync();
        Assert.Equal(string.Empty, vm.SpanErrorText);
        Assert.NotNull(vm.EditingId);
        var saved = Assert.Single(vm.Saved).Calibration;
        Assert.True(saved.IsValid);
        vm.Dispose();

        // Close and open the project again: a fresh page reads the calibration from the file.
        await rig.Project.CloseAsync();
        await rig.Project.OpenAsync(rig.ProjectPath);
        await Sta.DrainAsync();
        using var again = await ActiveAsync(rig);
        var row = Assert.Single(again.Saved);
        Assert.True(again.IsPitchSizeConfirmed);
        again.SelectedSaved = row;
        again.OpenSavedCommand.Execute(null);
        await Sta.DrainAsync();

        Assert.Equal(saved.Id, again.EditingId);
        Assert.Equal(ImageSide.Left, again.G1Side);
        Assert.Equal("10", again.SpanStartText);
        Assert.Equal("39", again.SpanEndText);
        Assert.Equal(expected, again.PairStates.ToList());
        Assert.Equal(2, again.PairStates.Count(p => p.IsCheck));
        Assert.True(again.IsValid);
        Assert.Equal(string.Empty, again.DroppedNote);

        // The stored row holds the same numbers: pitch metres of the ready-made points, homography, errors, who confirmed.
        var stored = rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)).Single();
        Assert.Equal(new FrameSpan(10, 39), stored.ValidSpan);
        Assert.Equal(ImageSide.Left, stored.G1Side.Value);
        Assert.Equal(6, stored.Pairs.Count(p => !p.IsCheck));
        Assert.Equal(2, stored.Pairs.Count(p => p.IsCheck));
        Assert.Equal(new PitchPoint(0, 0), stored.Pairs[0].Pitch);
        Assert.True(stored.IsValid);
        Assert.True(stored.ReprojectionErrorPx.TryGetValue(out _));
        Assert.True(stored.CheckErrorM.TryGetValue(out _));
        Assert.Equal(9, stored.Homography.Count);
        Assert.Contains(stored.Homography, v => v != 0);
        Assert.True(stored.ConfirmedBy.TryGetValue(out var by));
        Assert.Equal(ProjectViewModel.Actor, by);
    });

    [Fact]
    public Task A_calibration_that_is_not_valid_is_saved_as_not_valid_with_zeros_and_the_unknowns_stay_unknown() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);

        // No G1 side and no confirmed size: the pairs are kept, the calibration is saved, and it says so.
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        var stored = rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)).Single();
        Assert.False(stored.IsValid);
        Assert.All(stored.Homography, v => Assert.Equal(0, v));
        Assert.False(stored.G1Side.TryGetValue(out _));
        Assert.False(stored.ReprojectionErrorPx.TryGetValue(out _));
        Assert.False(stored.CheckErrorM.TryGetValue(out _));
        Assert.Equal(4, stored.Pairs.Count);

        // Fixing what was missing makes the same pairs valid, and then the matrix is stored.
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        var fixedRow = rig.Project.Store.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)).Single();
        Assert.True(fixedRow.IsValid);
        Assert.Contains(fixedRow.Homography, v => v != 0);
    });

    // ---------------------------------------------------------------- T16p: model kind

    private static readonly string[] EightIds = [.. UsedIds, "halfway.t1", "halfway.t2", "penalty_box.g1.inner.t1", "penalty_box.g2.inner.t2"];

    [Fact]
    public Task The_model_kind_is_a_homography_until_a_person_chooses_the_curved_model_and_the_radios_follow() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        Assert.Equal(CalibrationModelKind.Homography, vm.ModelKind);
        Assert.True(vm.IsModelHomography);
        Assert.False(vm.IsModelCylinder);

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.IsModelCylinder = true;
        Assert.Equal(CalibrationModelKind.Cylinder, vm.ModelKind);
        Assert.False(vm.IsModelHomography);
        Assert.Contains(nameof(CalibratePageViewModel.IsModelCylinder), raised);
        Assert.Contains(nameof(CalibratePageViewModel.IsModelHomography), raised);
        vm.IsModelHomography = true;
        Assert.Equal(CalibrationModelKind.Homography, vm.ModelKind);
    });

    [Fact]
    public Task The_curved_model_needs_eight_ready_made_points_draws_curved_lines_and_shows_the_check_error() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in EightIds.Take(5))
        {
            Add(vm, id);
        }

        Assert.True(vm.IsValid); // five points are enough for the homography...
        var homographyOverlay = vm.OverlayPolylines;
        vm.IsModelCylinder = true;
        Assert.False(vm.IsValid); // ...but not for the curved model
        Assert.Contains(CalibrationIssue.TooFewPairs, vm.Evaluation!.Issues);
        Assert.Equal(CalibrationModelKind.Cylinder, vm.Evaluation.ModelKind);

        foreach (var id in EightIds.Skip(5))
        {
            Add(vm, id);
        }

        foreach (var id in CheckIds)
        {
            Add(vm, id);
            vm.SetCheck(vm.Pairs.Count - 1, true);
        }

        Assert.True(vm.IsValid, string.Join(",", vm.Evaluation!.Issues));
        Assert.Equal(2, vm.Evaluation.ModelParameters.Count);
        Assert.True(vm.Evaluation.CheckErrorM.TryGetValue(out var check));
        Assert.True(check < 0.05, $"check error {check}"); // the test camera is exact and the flat limit of the cylinder reproduces it
        Assert.Matches("[0-9]", vm.CheckErrorText); // the number is shown (the unit is in the language of the moment)
        Assert.NotEmpty(vm.OverlayPolylines);
        // the curved model cuts every straight segment into pieces of at most a metre, so it has more points than the homography overlay
        Assert.True(vm.OverlayPolylines.Sum(l => l.Count) > homographyOverlay.Sum(l => l.Count), $"{vm.OverlayPolylines.Sum(l => l.Count)} vs {homographyOverlay.Sum(l => l.Count)}");

        vm.IsModelHomography = true;
        Assert.Equal(CalibrationModelKind.Homography, vm.Evaluation!.ModelKind);
        Assert.Empty(vm.Evaluation.ModelParameters);
        Assert.Equal(homographyOverlay.Count, vm.OverlayPolylines.Count);
    });

    [Fact]
    public Task A_curved_calibration_is_saved_with_its_kind_and_numbers_and_opening_it_brings_the_kind_back() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        vm.IsModelCylinder = true;
        foreach (var id in EightIds)
        {
            Add(vm, id);
        }

        Assert.True(vm.IsValid);
        vm.SpanStartText = "0";
        vm.SpanEndText = "29";
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        await Sta.DrainAsync();
        var videoId = VideoId.Parse(rig.Video.Info!.VideoId);
        var stored = rig.Project.Store!.ListCalibrations(videoId).Single();
        Assert.True(stored.IsValid);
        Assert.Equal(CalibrationModelKind.Cylinder, stored.ModelKind);
        Assert.Equal(2, stored.ModelParams.Count);
        Assert.Contains(stored.Homography, v => v != 0);

        // a second calibration, a homography, in other frames; opening each brings its own kind back
        vm.StartNew();
        vm.IsModelHomography = true;
        foreach (var id in UsedIds.Concat(["penalty.spot.g1"]))
        {
            Add(vm, id);
        }

        vm.SpanStartText = "30";
        vm.SpanEndText = "59";
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        await Sta.DrainAsync();
        var rows = rig.Project.Store.ListCalibrations(videoId);
        Assert.Equal([CalibrationModelKind.Cylinder, CalibrationModelKind.Homography], rows.Select(c => c.ModelKind));
        Assert.Empty(rows[1].ModelParams);

        vm.Open(rows[0]);
        Assert.True(vm.IsModelCylinder);
        Assert.True(vm.IsValid);
        vm.Open(rows[1]);
        Assert.True(vm.IsModelHomography);
        Assert.True(vm.IsValid);
    });

    [Fact]
    public Task A_curved_calibration_that_is_not_valid_is_saved_as_not_valid_with_zeros_and_no_numbers() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        vm.IsModelCylinder = true;
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        Assert.False(vm.IsValid); // four points: too few for the curved model
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        var stored = rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)).Single();
        Assert.False(stored.IsValid);
        Assert.Equal(CalibrationModelKind.Cylinder, stored.ModelKind);
        Assert.Empty(stored.ModelParams);
        Assert.All(stored.Homography, v => Assert.Equal(0, v));
    });

    [Fact]
    public Task Changing_the_pitch_size_turns_a_saved_curved_calibration_into_not_valid_without_losing_its_kind() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        vm.IsModelCylinder = true;
        foreach (var id in EightIds)
        {
            Add(vm, id);
        }

        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.True(rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)).Single().IsValid);

        vm.PitchLengthText = "100";
        vm.PitchWidthText = "64";
        await ConfirmSizeAsync(vm);
        var stored = rig.Project.Store.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)).Single();
        Assert.False(stored.IsValid);
        Assert.Equal(CalibrationModelKind.Cylinder, stored.ModelKind);
        Assert.All(stored.Homography, v => Assert.Equal(0, v));
    });

    [Fact]
    public Task The_issue_that_the_curve_did_not_settle_has_a_text_in_both_languages() => Sta.RunAsync(() =>
    {
        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var english = Loc.Instance[Sptb.Desktop.Resources.Strings.CalibrateIssueNotConverged];
            Loc.Instance.Language = AppLanguage.Thai;
            var thai = Loc.Instance[Sptb.Desktop.Resources.Strings.CalibrateIssueNotConverged];
            Assert.NotEqual(english, thai);
            Assert.Matches("[\\u0E00-\\u0E7F]", thai);
            Assert.DoesNotContain("[Calibrate", english, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = old;
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task Overlapping_frame_ranges_are_refused_and_touching_ranges_are_fine() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        vm.SpanStartText = "0";
        vm.SpanEndText = "29";
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.Single(vm.Saved);

        vm.NewCommand.Execute(null);
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        vm.SpanStartText = "29";
        vm.SpanEndText = "45";
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.NotEqual(string.Empty, vm.SpanErrorText);
        Assert.Contains("29", vm.SpanErrorText, StringComparison.Ordinal);
        Assert.Single(rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)));
        Assert.Null(vm.EditingId);

        vm.SpanStartText = "30";
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.Equal(string.Empty, vm.SpanErrorText);
        Assert.Equal(2, rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)).Count);

        // A range outside the video, or reversed, is refused with a message and nothing is saved.
        vm.NewCommand.Execute(null);
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        vm.SpanStartText = "50";
        vm.SpanEndText = "60";
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.NotEqual(string.Empty, vm.SpanErrorText);
        vm.SpanStartText = "50";
        vm.SpanEndText = "40";
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.NotEqual(string.Empty, vm.SpanErrorText);
        Assert.Equal(2, rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)).Count);
    });

    [Fact]
    public Task Editing_a_saved_calibration_replaces_it_and_does_not_clash_with_itself() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        var id0 = vm.EditingId;
        Assert.NotNull(id0);

        Add(vm, "centre.spot");
        vm.SetCheck(4, true);
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        var stored = Assert.Single(rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)));
        Assert.Equal(id0, stored.Id);
        Assert.Equal(5, stored.Pairs.Count);
        Assert.True(stored.CheckErrorM.TryGetValue(out _));
    });

    [Fact]
    public Task Delete_removes_the_calibration_from_the_file_and_the_list() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.Single(vm.Saved);
        Assert.NotNull(vm.SelectedSaved);

        await vm.DeleteCommand.ExecuteAsync();
        await vm.FlushAsync();
        await Sta.DrainAsync();
        Assert.Empty(vm.Saved);
        Assert.True(vm.HasNoSaved);
        Assert.Empty(rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)));
        Assert.Null(vm.EditingId);
        Assert.Empty(vm.Pairs);
        Assert.Contains(rig.Project.Store.ListAudit(), a => a.Command == "DeleteCalibration");
    });

    [Fact]
    public Task Confirming_the_size_saving_and_deleting_a_calibration_each_ask_for_the_pitch_positions_to_be_worked_out_again_and_a_refused_save_does_not() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        var asked = 0;
        vm.ProjectionInputsChanged = () => asked++;
        vm.SetG1(ImageSide.Left);

        await ConfirmSizeAsync(vm);
        Assert.Equal(1, asked);

        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        vm.SpanStartText = "0";
        vm.SpanEndText = "29";
        await vm.SaveCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.Equal(2, asked);

        vm.NewCommand.Execute(null);
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        vm.SpanStartText = "29";
        vm.SpanEndText = "45";
        await vm.SaveCommand.ExecuteAsync(); // overlaps the first one: refused, nothing was written
        await vm.FlushAsync();
        Assert.Equal(2, asked);

        vm.SelectedSaved = vm.Saved[0];
        await vm.DeleteCommand.ExecuteAsync();
        await vm.FlushAsync();
        Assert.Equal(3, asked);
    });

    [Fact]
    public Task Confirming_the_size_writes_it_to_the_active_match_and_a_new_page_sees_it() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);
        Assert.Null(vm.ConfirmedLengthM);
        vm.PitchLengthText = "100,5";
        vm.PitchWidthText = "64";
        Assert.False(vm.IsPitchSizeConfirmed);
        await ConfirmSizeAsync(vm);
        Assert.Equal(100.5, vm.ConfirmedLengthM);
        Assert.Equal(64.0, vm.ConfirmedWidthM);
        Assert.True(vm.IsPitchSizeConfirmed);

        var match = ActiveMatchResolver.Resolve(rig.Project.Store!)!;
        Assert.Equal(100.5, match.PitchLength.Value);
        Assert.Equal(64.0, match.PitchWidth.Value);

        // Editing the size makes it unconfirmed again until the next confirm.
        vm.PitchLengthText = "105";
        Assert.False(vm.IsPitchSizeConfirmed);
        Assert.Equal(100.5, vm.ConfirmedLengthM);

        using var other = await ActiveAsync(rig);
        Assert.Equal("100.5", other.PitchLengthText);
        Assert.True(other.IsPitchSizeConfirmed);

        // An unusable size is refused and nothing is written.
        vm.PitchLengthText = "12";
        await vm.ConfirmPitchSizeCommand.ExecuteAsync();
        Assert.NotEqual(string.Empty, vm.SizeErrorText);
        Assert.Equal(100.5, vm.ConfirmedLengthM);
        Assert.Null(vm.WorkingModel);
        Assert.Null(vm.Evaluation);
    });

    [Fact]
    public Task The_same_landmark_has_the_same_pitch_coordinates_whichever_side_G1_is_on() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var left = await ActiveAsync(rig);
        left.SetG1(ImageSide.Left);
        foreach (var id in UsedIds)
        {
            Add(left, id);
        }

        using var right = new CalibratePageViewModel(rig.Video, rig.Project);
        right.SetG1(ImageSide.Right);
        foreach (var id in UsedIds)
        {
            Add(right, id, g1Right: true);
        }

        Assert.Equal(ImageSide.Left, left.DiagramSide);
        Assert.Equal(ImageSide.Right, right.DiagramSide);
        Assert.NotNull(left.Evaluation!.Homography);
        Assert.NotNull(right.Evaluation!.Homography);

        // The picture is turned half a circle for the right-side camera, the pitch coordinates are not: the same landmark maps to the same metres.
        foreach (var p in new[] { new PitchPoint(52.5, 34), new PitchPoint(16.5, 20), new PitchPoint(100, 60) })
        {
            var a = left.Evaluation.Homography!.Apply(Camera(p).X, Camera(p).Y);
            var b = right.Evaluation.Homography!.Apply(Camera(p, g1Right: true).X, Camera(p, g1Right: true).Y);
            Assert.Equal(p.X, a!.Value.X, 6);
            Assert.Equal(p.Y, a.Value.Y, 6);
            Assert.Equal(p.X, b!.Value.X, 6);
            Assert.Equal(p.Y, b.Value.Y, 6);
        }

        // Saving stores the model's own metres for the landmark, never a side-dependent value.
        left.SpanStartText = "0";
        left.SpanEndText = "9";
        right.SpanStartText = "10";
        right.SpanEndText = "19";
        await left.ConfirmPitchSizeCommand.ExecuteAsync();
        await left.FlushAsync();
        await left.SaveCommand.ExecuteAsync();
        await left.FlushAsync();
        await right.SaveCommand.ExecuteAsync();
        await right.FlushAsync();
        var rows = rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)).OrderBy(c => c.ValidSpan.Start).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(ImageSide.Left, rows[0].G1Side.Value);
        Assert.Equal(ImageSide.Right, rows[1].G1Side.Value);
        Assert.Equal(rows[0].Pairs.Select(p => p.Pitch), rows[1].Pairs.Select(p => p.Pitch));
    });

    [Fact]
    public Task Pair_editing_one_pair_per_landmark_drag_undo_redo_and_refused_points() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        using var vm = await ActiveAsync(rig);

        Assert.False(vm.BeginPoint(new ImagePoint(-1, 10)));
        Assert.False(vm.BeginPoint(new ImagePoint(10, 385)));
        Assert.False(vm.BeginPoint(new ImagePoint(double.NaN, 10)));
        Assert.False(vm.AssignLandmark("corner.g1.t1")); // nothing waits

        Assert.True(vm.BeginPoint(new ImagePoint(100, 100)));
        Assert.False(vm.AssignLandmark("not.a.landmark"));
        Assert.True(vm.AssignLandmark("corner.g1.t1"));
        Assert.Null(vm.PendingPoint);

        // The same landmark again moves its pair instead of adding a second one.
        Assert.True(vm.BeginPoint(new ImagePoint(110, 105)));
        Assert.True(vm.AssignLandmark("corner.g1.t1"));
        Assert.Single(vm.Pairs);
        Assert.Equal(new ImagePoint(110, 105), vm.PairStates[0].Image);

        // A drag is one undo step.
        vm.BeginDrag(0);
        Assert.True(vm.MovePair(0, new ImagePoint(120, 110), remember: false));
        Assert.True(vm.MovePair(0, new ImagePoint(130, 115), remember: false));
        Assert.False(vm.MovePair(0, new ImagePoint(2000, 115), remember: false));
        Assert.Equal(new ImagePoint(130, 115), vm.PairStates[0].Image);
        vm.Undo();
        Assert.Equal(new ImagePoint(110, 105), vm.PairStates[0].Image);
        vm.Redo();
        Assert.Equal(new ImagePoint(130, 115), vm.PairStates[0].Image);

        vm.RemovePair(0);
        Assert.Empty(vm.Pairs);
        Assert.False(vm.HasPairs);
        vm.Undo();
        Assert.Single(vm.Pairs);
        Assert.True(vm.Landmarks.Single(l => l.Id == "corner.g1.t1").IsUsed);
        vm.Pairs[0].RemoveCommand.Execute(null);
        Assert.False(vm.Landmarks.Single(l => l.Id == "corner.g1.t1").IsUsed);

        // Picking from the list completes a waiting point too.
        Assert.True(vm.BeginPoint(new ImagePoint(300, 200)));
        vm.SelectedLandmark = vm.Landmarks.Single(l => l.Id == "centre.spot");
        Assert.Single(vm.Pairs);
        Assert.Null(vm.SelectedLandmark);

        // Escape / cancel forgets a waiting point.
        Assert.True(vm.BeginPoint(new ImagePoint(1, 1)));
        vm.CancelPending();
        Assert.Null(vm.PendingPoint);
    });

    [Fact]
    public Task Saved_pairs_that_do_not_fit_the_confirmed_size_are_reported_not_hidden() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        var store = rig.Project.Store!;
        var videoId = VideoId.Parse(rig.Video.Info!.VideoId);
        store.SaveCalibration(
            new Calibration
            {
                Id = Guid.NewGuid(),
                VideoId = videoId,
                ValidSpan = new FrameSpan(0, 59),
                G1Side = Known.Of(ImageSide.Left),
                Pairs =
                [
                    new CalibrationPair(new ImagePoint(100, 100), new PitchPoint(0, 0)),
                    new CalibrationPair(new ImagePoint(200, 100), new PitchPoint(33.3, 12.4)), // not on any ready-made point
                ],
                Homography = new double[9],
                ReprojectionErrorPx = Known.Unknown<double>(UnknownReason.NotApplicable),
                CheckErrorM = Known.Unknown<double>(UnknownReason.NotObserved),
                IsValid = false,
                ConfirmedBy = Known.Of("user"),
            },
            "user");
        using var vm = await ActiveAsync(rig);
        vm.SelectedSaved = Assert.Single(vm.Saved);
        vm.OpenSavedCommand.Execute(null);
        Assert.Single(vm.Pairs);
        Assert.NotEqual(string.Empty, vm.DroppedNote);
        Assert.Contains("1", vm.DroppedNote, StringComparison.Ordinal);
    });

    [Fact]
    public Task Shutdown_waits_for_a_running_save_and_never_throws() => Sta.RunAsync(async () =>
    {
        var rig = await SetupAsync();
        var vm = await ActiveAsync(rig);
        vm.SetG1(ImageSide.Left);
        await ConfirmSizeAsync(vm);
        foreach (var id in UsedIds)
        {
            Add(vm, id);
        }

        var saving = vm.SaveCommand.ExecuteAsync();
        await vm.PrepareForShutdownAsync();
        Assert.False(vm.HasPendingWork);
        await saving;
        Assert.Single(rig.Project.Store!.ListCalibrations(VideoId.Parse(rig.Video.Info!.VideoId)));

        // Once the page is disposed and the project is closed, queued work is dropped quietly and shutdown still ends.
        vm.Dispose();
        await rig.Project.CloseAsync();
        await vm.PrepareForShutdownAsync();
        await vm.FlushAsync();
    });

    [Fact]
    public Task Without_a_project_or_a_video_the_page_says_what_is_missing_and_cannot_save() => Sta.RunAsync(async () =>
    {
        var player = new FakeVideoPlayer();
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        using var vm = new CalibratePageViewModel(video, null);
        Assert.False(vm.CanWork);
        Assert.True(vm.IsMissing);
        Assert.NotEqual(string.Empty, vm.MissingText);
        Assert.False(vm.BeginPoint(new ImagePoint(10, 10)));
        Assert.False(vm.SaveCommand.CanExecute(null));
        await vm.ActivateAsync();
        await vm.PrepareForShutdownAsync();
        player.Dispose();
    });

    [Fact]
    public Task The_shell_shows_the_calibrate_page_and_shutdown_has_nothing_to_wait_for_when_idle() => Sta.RunAsync(async () =>
    {
        await Task.CompletedTask;
        var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var import = new ImportPageViewModel(player, new NoPicker(), video, simulatedPlayer: true);
        using var shell = new ShellViewModel(video, import, new RecordingTheme(), simulatedPlayer: true);
        Assert.IsType<CalibratePageViewModel>(shell.CurrentPage is CalibratePageViewModel ? shell.CurrentPage : shell.CalibratePage);
        shell.Select(WorkspaceId.Calibrate);
        Assert.Same(shell.CalibratePage, shell.CurrentPage);
        Assert.Equal("Page.Calibrate", shell.CalibratePage.AutomationId);
        Assert.False(shell.HasPendingCalibrateWork);
        await shell.PrepareCalibrateForShutdownAsync();
        player.Dispose();
    });

    [Fact]
    public Task Every_landmark_has_a_name_in_both_languages_and_the_names_are_all_different() => Sta.RunAsync(async () =>
    {
        await Task.CompletedTask;
        var old = Loc.Instance.Language;
        try
        {
            foreach (var language in new[] { AppLanguage.English, AppLanguage.Thai })
            {
                Loc.Instance.Language = language;
                var labels = _model.Landmarks.Select(CalibratePageViewModel.LabelFor).ToList();
                Assert.All(labels, l => Assert.DoesNotContain("[", l, StringComparison.Ordinal));
                Assert.Equal(labels.Count, labels.Distinct(StringComparer.Ordinal).Count());
            }
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public void The_page_root_id_is_the_calibrate_page_id()
    {
        Assert.Equal("Page.Calibrate", AutomationIds.Page(WorkspaceId.Calibrate));
        Assert.True(AutomationIds.IsWellFormed(AutomationIds.CalibratePair(3, AutomationIds.CalibratePartCheck)));
        Assert.Equal("Calibrate.Pair.Row3.Remove", AutomationIds.CalibratePair(3, AutomationIds.CalibratePartRemove));
    }
}

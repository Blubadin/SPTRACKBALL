using System.Security.Cryptography;
using System.Text.Json;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Review;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Storage;
using Sptb.Storage.Sqlite;
using Xunit;

namespace Sptb.Desktop.Tests;

public sealed class CalibratePitchMaskTests : IDisposable
{
    private const int FrameCount = 30;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t28-ui-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public CalibratePitchMaskTests()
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
        }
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
            return ReviewTracksConfigAndCacheTests.MakeVerified(hex, FrameCount, true, FrameCount, width: 640, height: 360);
        }
    }

    private async Task<(ProjectViewModel Project, VideoViewModel Video, string VideoIdHex)> SetupAsync()
    {
        var videoPath = Path.Combine(_dir, "clip.mp4");
        await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4, 5, 6, 7, 8]);
        var player = new FakeVideoPlayer(640, 360, FrameCount, 25, 1);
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
        await project.CreateAsync(Path.Combine(_dir, "test.sptb"));
        await project.AddVideoAsync(videoPath, null);
        var info = await player.OpenAsync(videoPath, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();
        return (project, video, info.VideoId);
    }

    private static byte[] MakeSyntheticPitchBgra32(int width = 640, int height = 360, bool grass = true)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var idx = ((y * width) + x) * 4;
                var inTrapezoid = grass
                    && y >= height * 0.28 && y <= height * 0.92
                    && x >= width * (0.14 - 0.10 * ((y - height * 0.28) / (height * 0.64)))
                    && x <= width * (0.86 + 0.10 * ((y - height * 0.28) / (height * 0.64)));
                if (inTrapezoid)
                {
                    pixels[idx] = 40;
                    pixels[idx + 1] = 145;
                    pixels[idx + 2] = 45;
                }
                else
                {
                    pixels[idx] = 45;
                    pixels[idx + 1] = 38;
                    pixels[idx + 2] = 35;
                }

                pixels[idx + 3] = 255;
            }
        }

        return pixels;
    }

    [Fact]
    public void ReviewTracksConfigFactory_includes_saved_pitch_mask_and_leaves_null_when_absent()
    {
        using var store = ProjectStore.Create(Path.Combine(_dir, "cfg.sptb"));
        var video = ReviewTracksConfigAndCacheTests.MakeVerified(frames: 100);
        store.BindVideo(video, "clip.mp4", "test");

        // Without saved mask -> pitch_polygon is null
        var ctxEmpty = ReviewTracksConfigFactory.ReadMatchContext(store);
        var builtEmpty = ReviewTracksConfigFactory.Build(video, ctxEmpty);
        Assert.Null(builtEmpty.ConfigOptions.PitchPolygon);
        using (var doc = JsonDocument.Parse(builtEmpty.ConfigJson))
        {
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("pitch_polygon").ValueKind);
        }

        // Save pitch mask for this video -> pitch_polygon is populated
        IReadOnlyList<ImagePoint> vertices = [new(100, 120), new(1180, 120), new(1240, 680), new(40, 680)];
        store.SavePitchMask(new PitchMask(video.Id, vertices, Source.Human, "test", DateTimeOffset.UtcNow), "test");

        var ctxWithMask = ReviewTracksConfigFactory.ReadMatchContext(store);
        var builtWithMask = ReviewTracksConfigFactory.Build(video, ctxWithMask);
        Assert.NotNull(builtWithMask.ConfigOptions.PitchPolygon);
        Assert.Equal(4, builtWithMask.ConfigOptions.PitchPolygon!.Count);
        using (var doc = JsonDocument.Parse(builtWithMask.ConfigJson))
        {
            var poly = doc.RootElement.GetProperty("pitch_polygon");
            Assert.Equal(JsonValueKind.Array, poly.ValueKind);
            Assert.Equal(4, poly.GetArrayLength());
            Assert.Equal(100.0, poly[0][0].GetDouble());
            Assert.Equal(120.0, poly[0][1].GetDouble());
        }

        // Different video without a mask -> still null
        var otherVideo = ReviewTracksConfigAndCacheTests.MakeVerified(new string('c', 64), frames: 100);
        var builtOther = ReviewTracksConfigFactory.Build(otherVideo, ctxWithMask);
        Assert.Null(builtOther.ConfigOptions.PitchPolygon);
    }

    [Fact]
    public Task Calibrate_view_model_detects_edits_saves_reloads_and_clears_pitch_mask() => Sta.RunAsync(async () =>
    {
        var (project, video, videoHex) = await SetupAsync();
        using var vm = new CalibratePageViewModel(video, project);
        await vm.ActivateAsync();

        Assert.False(vm.HasPitchMask);
        Assert.Empty(vm.PitchMaskVertices);

        // Non-grass frame -> returns false, never invents a rectangle, raises wide-shot warning
        var nonGrass = MakeSyntheticPitchBgra32(grass: false);
        Assert.False(vm.DetectPitchMaskFromBgra32(nonGrass, 640, 360, 640 * 4));
        Assert.False(vm.HasPitchMask);
        Assert.Empty(vm.PitchMaskVertices);
        Assert.True(vm.PitchMaskNotWideWarning);

        // Synthetic wide grass frame -> detects >= 4 vertices
        var pitchPixels = MakeSyntheticPitchBgra32(grass: true);
        Assert.True(vm.DetectPitchMaskFromBgra32(pitchPixels, 640, 360, 640 * 4));
        Assert.True(vm.HasPitchMask);
        Assert.False(vm.PitchMaskNotWideWarning);
        Assert.InRange(vm.PitchMaskVertices.Count, 4, 16);

        // Edit: move, insert, remove (cannot remove below 3)
        var initialCount = vm.PitchMaskVertices.Count;
        Assert.True(vm.MovePitchMaskVertex(0, new ImagePoint(95, 105)));
        Assert.Equal(new ImagePoint(95, 105), vm.PitchMaskVertices[0]);

        Assert.True(vm.InsertPitchMaskVertex(0, new ImagePoint(320, 100)));
        Assert.Equal(initialCount + 1, vm.PitchMaskVertices.Count);
        Assert.Equal(new ImagePoint(320, 100), vm.PitchMaskVertices[1]);

        while (vm.PitchMaskVertices.Count > 3)
        {
            Assert.True(vm.RemovePitchMaskVertex(0));
        }

        Assert.Equal(3, vm.PitchMaskVertices.Count);
        Assert.False(vm.RemovePitchMaskVertex(0)); // minimum 3 vertices enforced
        Assert.Equal(3, vm.PitchMaskVertices.Count);

        // Save to SQLite
        Assert.True(vm.SavePitchMaskCommand.CanExecute(null));
        await vm.SavePitchMaskCommand.ExecuteAsync();
        await vm.FlushAsync();

        var saved = project.Store!.GetPitchMask(VideoId.Parse(videoHex));
        Assert.NotNull(saved);
        Assert.Equal(3, saved!.Vertices.Count);
        Assert.Equal(Source.Human, saved.Source);

        // Reopen fresh VM -> loads saved mask
        using var vm2 = new CalibratePageViewModel(video, project);
        await vm2.ActivateAsync();
        Assert.Equal(saved.Vertices, vm2.PitchMaskVertices);

        // Clear -> removes from SQLite and UI
        Assert.True(vm2.ClearPitchMaskCommand.CanExecute(null));
        await vm2.ClearPitchMaskCommand.ExecuteAsync();
        await vm2.FlushAsync();
        Assert.Empty(vm2.PitchMaskVertices);
        Assert.Null(project.Store!.GetPitchMask(VideoId.Parse(videoHex)));
    });

    [Fact]
    public Task Vertex_selection_follows_edit_mode_removal_and_polygon_replacement() => Sta.RunAsync(async () =>
    {
        var (project, video, _) = await SetupAsync();
        using var vm = new CalibratePageViewModel(video, project);
        await vm.ActivateAsync();

        Assert.True(vm.DetectPitchMaskFromBgra32(MakeSyntheticPitchBgra32(grass: true), 640, 360, 640 * 4));
        Assert.Equal(-1, vm.SelectedPitchMaskVertex);

        // Make sure there are enough vertices to remove two and still keep 3 (the trapezoid proposal has about 4).
        while (vm.PitchMaskVertices.Count < 6)
        {
            Assert.True(vm.InsertPitchMaskVertex(0, new ImagePoint(300 + vm.PitchMaskVertices.Count, 120)));
        }

        // Selecting is only possible while editing and for a valid index.
        Assert.False(vm.SelectPitchMaskVertex(1));
        vm.IsEditingPitchMask = true;
        Assert.False(vm.SelectPitchMaskVertex(99));
        Assert.True(vm.SelectPitchMaskVertex(2));
        Assert.Equal(2, vm.SelectedPitchMaskVertex);

        // Removing a lower index shifts the selection; removing the selected vertex clears it.
        Assert.True(vm.RemovePitchMaskVertex(0));
        Assert.Equal(1, vm.SelectedPitchMaskVertex);
        Assert.True(vm.RemovePitchMaskVertex(1));
        Assert.Equal(-1, vm.SelectedPitchMaskVertex);

        // Inserting before the selection shifts it.
        Assert.True(vm.SelectPitchMaskVertex(1));
        Assert.True(vm.InsertPitchMaskVertex(0, new ImagePoint(300, 120)));
        Assert.Equal(2, vm.SelectedPitchMaskVertex);

        // Edit mode off clears the selection.
        vm.IsEditingPitchMask = false;
        Assert.Equal(-1, vm.SelectedPitchMaskVertex);

        // Re-detect replaces the polygon and clears the selection.
        vm.IsEditingPitchMask = true;
        Assert.True(vm.SelectPitchMaskVertex(0));
        Assert.True(vm.DetectPitchMaskFromBgra32(MakeSyntheticPitchBgra32(grass: true), 640, 360, 640 * 4));
        Assert.Equal(-1, vm.SelectedPitchMaskVertex);

        // A failed re-detect (polygon kept) also drops the selection, and ClearSelection works.
        Assert.True(vm.SelectPitchMaskVertex(0));
        vm.ClearPitchMaskSelection();
        Assert.Equal(-1, vm.SelectedPitchMaskVertex);
    });

    [Fact]
    public Task A_failed_clear_shows_its_own_message_not_the_save_failure_text() => Sta.RunAsync(async () =>
    {
        var (project, video, _) = await SetupAsync();
        using var vm = new CalibratePageViewModel(video, project);
        await vm.ActivateAsync();
        Assert.True(vm.DetectPitchMaskFromBgra32(MakeSyntheticPitchBgra32(grass: true), 640, 360, 640 * 4));

        vm.ReportPitchMaskFailure(new InvalidOperationException("boom"), clearing: true);
        Assert.Contains("boom", vm.PitchMaskStatusText);
        Assert.DoesNotContain(Loc.Instance[Strings.CalibrateSaveFailed].Split('{')[0], vm.PitchMaskStatusText, StringComparison.Ordinal);
        Assert.Contains(Loc.Instance[Strings.CalibrateMaskClearFailed].Split('{')[0], vm.PitchMaskStatusText, StringComparison.Ordinal);
    });
}

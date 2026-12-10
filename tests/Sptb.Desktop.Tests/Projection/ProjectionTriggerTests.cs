using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Projection;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T16m: what asks the background calculation to look again (the cheap pass that skips every video whose inputs did not change).</summary>
public sealed class ProjectionTriggerTests
{
    private sealed class NoPicker : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => null;
    }

    private sealed class RecordingTheme : IThemeService
    {
        public ThemeKind Current { get; private set; } = ThemeKind.Dark;

        public void Apply(ThemeKind theme) => Current = theme;
    }

    [Fact]
    public Task Showing_the_Review_or_the_Calibrate_workspace_asks_for_a_check_of_the_positions_because_Match_Setup_may_have_changed_the_pitch_size_and_other_pages_do_not() => Sta.RunAsync(async () =>
    {
        var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var import = new ImportPageViewModel(player, new NoPicker(), video, simulatedPlayer: true);
        using var service = new PitchProjectionService(() => null, new DispatcherUiDispatcher(Sta.Dispatcher), log: _ => { });
        using var shell = new ShellViewModel(video, import, new RecordingTheme(), simulatedPlayer: true, projection: service);
        await service.WaitIdleAsync();

        var before = service.RunCount;
        shell.Select(WorkspaceId.Review);
        await service.WaitIdleAsync();
        Assert.True(service.RunCount > before, "Review must ask");

        before = service.RunCount;
        shell.Select(WorkspaceId.Calibrate);
        await service.WaitIdleAsync();
        Assert.True(service.RunCount > before, "Calibrate must ask");

        before = service.RunCount;
        shell.Select(WorkspaceId.Import);
        await service.WaitIdleAsync();
        Assert.Equal(before, service.RunCount);
        player.Dispose();
    });
}

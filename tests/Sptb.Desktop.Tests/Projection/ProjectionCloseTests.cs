using System.Windows;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Projection;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Domain;
using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T16m acceptance 8: closing the window while the pitch positions are being calculated.</summary>
public sealed class ProjectionCloseTests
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
    public Task Closing_the_window_during_the_calculation_waits_for_it_to_stop_closes_without_an_exception_and_leaves_no_completed_claim() => Sta.RunAsync(async () =>
    {
        using var synthetic = new SyntheticMatchProject(4, 24_000, ProjectionKit.ImageWidth, ProjectionKit.ImageHeight, ProjectionKit.FootYOffset);
        ProjectionKit.SaveMatch(synthetic, 105, 68);
        synthetic.Store.SaveCalibration(ProjectionKit.Calibrate(synthetic.VideoId, 0, 23_999), ProjectionKit.Actor);

        var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var import = new ImportPageViewModel(player, new NoPicker(), video, simulatedPlayer: true);
        var service = new PitchProjectionService(() => synthetic.Store, new DispatcherUiDispatcher(Sta.Dispatcher));
        var writes = 0;
        service.FramesWritten += (_, _) =>
        {
            Interlocked.Increment(ref writes);
            Thread.Sleep(40); // keeps the calculation running while the window is asked to close
        };
        var shell = new ShellViewModel(video, import, new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark), simulatedPlayer: true, projection: service);
        var window = new MainWindow
        {
            DataContext = shell,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1024,
            Height = 640,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            service.RequestRecompute();
            for (var i = 0; i < 400 && Volatile.Read(ref writes) < 2; i++)
            {
                await Task.Delay(25);
            }

            Assert.True(Volatile.Read(ref writes) >= 2, "the calculation must be running");
            Assert.True(shell.HasPendingProjectionWork);

            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();
            window.Close();
            await Sta.DrainAsync();
            Assert.True(window.IsVisible || closed.Task.IsCompleted); // closing began: the window waits for the calculation instead of throwing
            for (var i = 0; i < 400 && !closed.Task.IsCompleted; i++)
            {
                await Sta.DrainAsync();
                await Task.Delay(25);
            }

            Assert.True(closed.Task.IsCompleted, "the window must close once the calculation has stopped");
            Assert.False(service.HasPendingWork);
            Assert.Null(synthetic.Store.GetPitchProjection(synthetic.VideoId)); // a video that was not finished has no claim, so the next open does it again
            var revision = synthetic.Store.GetTrackDataRevision(synthetic.VideoId);
            await Task.Delay(150);
            Assert.Equal(revision, synthetic.Store.GetTrackDataRevision(synthetic.VideoId));
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }

            player.Dispose();
        }
    });

    [Fact]
    public Task An_idle_service_does_not_hold_the_window_back() => Sta.RunAsync(async () =>
    {
        await Task.CompletedTask;
        var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var import = new ImportPageViewModel(player, new NoPicker(), video, simulatedPlayer: true);
        using var shell = new ShellViewModel(video, import, new RecordingTheme(), simulatedPlayer: true);
        Assert.False(shell.HasPendingProjectionWork);
        await shell.PrepareProjectionForShutdownAsync();
        Assert.False(shell.HasPendingProjectionWork);
        player.Dispose();
    });
}

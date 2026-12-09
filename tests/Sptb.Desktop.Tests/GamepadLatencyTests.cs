using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Sptb.Desktop.Input;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Sptb.Input;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Desktop.Tests;

/// <summary>
/// T09 acceptance 5 (tagging spec section 8.6): the time from a change of the pad state to the painted highlight of the event button, measured with a fake pad through the real
/// polling thread, the real UI thread and the real rendered Tag page, plus the rendered lost-pad bar and pad map.
/// </summary>
public sealed class GamepadLatencyTests(ITestOutputHelper output)
{
    private sealed class FakePadSource : IGamepadSource
    {
        private volatile object _state = GamepadState.Neutral;

        public GamepadState State
        {
            get => (GamepadState)_state;
            set => _state = value;
        }

        public GamepadState Read() => State;
    }

    private sealed class NoPicker : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => null;
    }

    private static T? Find<T>(DependencyObject root, string automationId)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && AutomationProperties.GetAutomationId(child) == automationId) return match;
            if (Find<T>(child, automationId) is { } found) return found;
        }

        return null;
    }

    private static async Task<(MainWindow Window, ShellViewModel Shell, TagPageViewModel Tag, FakeVideoPlayer Player, VideoViewModel Video)> ShowAsync()
    {
        var theme = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        var player = new FakeVideoPlayer();
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var import = new ImportPageViewModel(player, new NoPicker(), video, simulatedPlayer: true);
        var shell = new ShellViewModel(video, import, theme, simulatedPlayer: true);
        var window = new MainWindow
        {
            DataContext = shell,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1440,
            Height = 900,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        shell.Select(WorkspaceId.Tag);
        await Sta.DrainAsync();
        window.UpdateLayout();
        return (window, shell, (TagPageViewModel)shell.CurrentPage, player, video);
    }

    [Fact]
    public Task Pad_state_change_to_painted_highlight_p95_is_within_50_ms() => Sta.RunAsync(async () =>
    {
        var (window, shell, tag, player, video) = await ShowAsync();
        var source = new FakePadSource();
        using var service = new GamepadInputService(tag, () => ReferenceEquals(shell.CurrentPage, tag), () => true, () => false);
        try
        {
            service.StartPolling(source, Sta.Dispatcher);
            await Task.Delay(150); // the pad is seen, resting
            var held = GamepadButtons.LeftBumper;
            source.State = GamepadState.Neutral with { Buttons = held };
            await Task.Delay(150);

            var samples = new List<double>(40);
            var polled = new List<double>(40);
            for (var i = 0; i < 43; i++)
            {
                var button = i % 2 == 0 ? GamepadButtons.A : GamepadButtons.B; // LB+A = BALL_WON (slot 6), LB+B = BALL_LOST (slot 7)
                var slot = i % 2 == 0 ? 6 : 7;
                var vmButton = tag.VisibleButtons[slot - 1];
                var highlighted = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                long polledTicks = 0;
                void OnHighlight(object? s, ButtonHighlightEventArgs e)
                {
                    polledTicks = e.StartTimestamp;
                    highlighted.TrySetResult(Stopwatch.GetTimestamp());
                }

                tag.ButtonHighlighted += OnHighlight;
                var t0 = Stopwatch.GetTimestamp();
                source.State = GamepadState.Neutral with { Buttons = held | button };
                var winner = await Task.WhenAny(highlighted.Task, Task.Delay(2000));
                tag.ButtonHighlighted -= OnHighlight;
                Assert.True(winner == highlighted.Task, $"sample {i}: the button was never highlighted");
                await Sta.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                var t1 = Stopwatch.GetTimestamp();
                Assert.True(vmButton.IsHighlighted);
                if (i >= 3)
                {
                    samples.Add(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds);
                    polled.Add(Stopwatch.GetElapsedTime(polledTicks, t1).TotalMilliseconds);
                }

                source.State = GamepadState.Neutral with { Buttons = held };
                await Task.Delay(35);
            }

            samples.Sort();
            polled.Sort();
            double P(List<double> list, double q) => list[Math.Min(list.Count - 1, (int)Math.Ceiling(list.Count * q) - 1)];
            output.WriteLine($"Pad change -> painted highlight (n={samples.Count}): p50={P(samples, 0.5):F2} ms, p95={P(samples, 0.95):F2} ms, max={samples[^1]:F2} ms");
            output.WriteLine($"  of which polled reading -> painted (n={polled.Count}): p50={P(polled, 0.5):F2} ms, p95={P(polled, 0.95):F2} ms, max={polled[^1]:F2} ms");
            Assert.True(P(samples, 0.95) <= 50.0, $"p95 pad latency {P(samples, 0.95):F2} ms exceeded the 50 ms budget");
            Assert.Null(service.PollFault);
        }
        finally
        {
            service.Dispose();
            window.Close();
            shell.Dispose();
            video.Dispose();
            player.Dispose();
        }
    });

    [Fact]
    public Task The_lost_pad_bar_and_the_pad_map_are_on_the_rendered_page() => Sta.RunAsync(async () =>
    {
        var (window, shell, tag, player, video) = await ShowAsync();
        using var service = new GamepadInputService(tag, () => ReferenceEquals(shell.CurrentPage, tag), () => true, () => false);
        try
        {
            var banner = Find<TextBlock>(window, AutomationIds.TagPadBanner);
            Assert.NotNull(banner);
            Assert.False(banner.IsVisible);

            service.Process(new GamepadSnapshot(GamepadState.Neutral, 1000, Stopwatch.GetTimestamp()));
            service.Process(new GamepadSnapshot(GamepadState.Disconnected, 1010, Stopwatch.GetTimestamp()));
            window.UpdateLayout();
            Assert.True(banner.IsVisible);
            Assert.Equal(tag.GamepadBannerText, banner.Text);

            service.Process(new GamepadSnapshot(GamepadState.Neutral, 1020, Stopwatch.GetTimestamp()));
            window.UpdateLayout();
            Assert.False(banner.IsVisible);

            Assert.Null(Find<ItemsControl>(window, AutomationIds.TagPadMapList) is { IsVisible: true } visible ? visible : null);
            tag.IsKeyMapOverlayOpen = true;
            window.UpdateLayout();
            var map = Find<ItemsControl>(window, AutomationIds.TagPadMapList);
            Assert.NotNull(map);
            Assert.True(map.IsVisible);
            Assert.Equal(24, map.Items.Count); // 4 headings + 5 face buttons in 4 groups
        }
        finally
        {
            service.Dispose();
            window.Close();
            shell.Dispose();
            video.Dispose();
            player.Dispose();
        }
    });
}

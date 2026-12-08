using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Desktop.Tests;

/// <summary>
/// Measures real WPF key-press-to-highlight p95 latency on the rendered Tag page (tagging spec §8.6, target &lt;= 50 ms).
/// </summary>
public sealed class TagLatencyTests(ITestOutputHelper output)
{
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
            if (child is T match && AutomationProperties.GetAutomationId(child) == automationId)
            {
                return match;
            }

            if (Find<T>(child, automationId) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    [Fact]
    public Task Key_press_to_button_highlight_p95_is_within_50_ms() => Sta.RunAsync(async () =>
    {
        var theme = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        using var player = new FakeVideoPlayer();
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var import = new ImportPageViewModel(player, new NoPicker(), video, simulatedPlayer: true);
        using var shell = new ShellViewModel(video, import, theme, simulatedPlayer: true);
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

        try
        {
            window.Show();
            shell.Select(WorkspaceId.Tag);
            await Sta.DrainAsync();
            window.UpdateLayout();

            var tagPage = (TagPageViewModel)shell.CurrentPage;
            var source = PresentationSource.FromVisual(window)!;
            var button0 = Find<Button>(window, AutomationIds.TagButton(1))!;
            Assert.NotNull(button0);

            // Warmup JIT/layout once
            var warmDown = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.D6) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            window.RaiseEvent(warmDown);
            window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.D6) { RoutedEvent = Keyboard.KeyUpEvent });
            await Sta.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);

            var samplesMs = new List<double>(40);
            Key[] keys = [Key.D6, Key.D7]; // BALL_WON / BALL_LOST (no outcome picker)
            for (var i = 0; i < 40; i++)
            {
                var key = keys[i % keys.Length];
                var btn = Find<Button>(window, AutomationIds.TagButton((i % keys.Length) + 6))!;
                var vm = (CodeButtonViewModel)btn.DataContext;

                var start = Stopwatch.GetTimestamp();
                window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                await Sta.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Assert.True(vm.IsHighlighted);
                samplesMs.Add(elapsedMs);

                window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyUpEvent });
            }

            samplesMs.Sort();
            var p50 = samplesMs[samplesMs.Count / 2];
            var p95Index = Math.Min(samplesMs.Count - 1, (int)Math.Ceiling(samplesMs.Count * 0.95) - 1);
            var p95 = samplesMs[p95Index];
            var max = samplesMs[^1];
            output.WriteLine($"Key-to-highlight latency (n={samplesMs.Count}): p50={p50:F3} ms, p95={p95:F3} ms, max={max:F3} ms");
            Assert.True(p95 <= 50.0, $"p95 highlight latency {p95:F3} ms exceeded 50 ms budget");
        }
        finally
        {
            window.Close();
        }
    });
}

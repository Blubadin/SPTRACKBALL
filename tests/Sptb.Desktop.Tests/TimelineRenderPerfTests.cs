using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Timeline;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Desktop.Tests;

/// <summary>
/// Measures real WPF frame render time during timeline scrolling with 2,000 events (T10 acceptance 5: p95 &lt;= 16 ms).
/// </summary>
public sealed class TimelineRenderPerfTests(ITestOutputHelper output)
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
    public Task Scrolling_timeline_with_2000_events_has_p95_frame_render_within_16_ms() => Sta.RunAsync(async () =>
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"sptb-perf-{Guid.NewGuid():N}.mp4");
        await File.WriteAllBytesAsync(tempPath, [1, 2, 3, 4]).ConfigureAwait(true);
        var theme = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        using var player = new FakeVideoPlayer(640, 360, 135000, 50, 1);
        var info = await player.OpenAsync(tempPath, null, CancellationToken.None).ConfigureAwait(true);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        await video.OnOpenedAsync(info).ConfigureAwait(true);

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
            var tl = tagPage.Timeline;
            var canvas = Find<TimelineTrackCanvas>(window, AutomationIds.TagTimelineCanvas)!;
            Assert.NotNull(canvas);

            // Seed 2,000 realistic events across 135,000 frames (45 min @ 50 fps)
            var buttons = BuiltInTemplates.Definitions[0].Buttons;
            var videoId = VideoId.Parse(info.VideoId);
            var templateId = BuiltInTemplates.BasicId;
            var matchId = Guid.NewGuid();
            var events = new List<Event>(2000);
            var resolved = new Dictionary<(Guid, int, string), CodeButton?>();
            foreach (var b in buttons) resolved[(templateId, 1, b.Code)] = b;

            for (var i = 0; i < 2000; i++)
            {
                var btn = buttons[i % buttons.Count];
                var start = (i * 67L) % 134800L;
                var span = btn.Kind == ButtonKind.Duration ? new FrameSpan(start, start + 120) : FrameSpan.Instant(start);
                events.Add(new Event
                {
                    Id = Guid.NewGuid(),
                    CommandId = Guid.NewGuid(),
                    MatchId = matchId,
                    VideoId = videoId,
                    TemplateId = templateId,
                    TemplateVersion = 1,
                    Code = btn.Code,
                    Span = span,
                    TeamId = Known.Unknown<Guid>(UnknownReason.NotTagged),
                    PlayerId = Known.Unknown<Guid>(UnknownReason.NotTagged),
                    Location = Known.Unknown<PitchPoint>(UnknownReason.NotTagged),
                    EndLocation = Known.Unknown<PitchPoint>(UnknownReason.NotApplicable),
                    Outcome = Known.Unknown<string>(UnknownReason.NotTagged),
                    Descriptors = new Dictionary<string, string>(),
                    TimeQuality = Known.Of(TimeQuality.VideoTagged),
                    LocationSource = Known.Unknown<Source>(UnknownReason.NotTagged),
                    LocationTrackId = Known.Unknown<Guid>(UnknownReason.NotApplicable),
                    LocationFrame = Known.Unknown<long>(UnknownReason.NotApplicable),
                    LocationConfidence = Known.Unknown<double>(UnknownReason.NotApplicable),
                    Source = Source.Human,
                    Confidence = Known.Unknown<double>(UnknownReason.NotApplicable),
                    CreatedBy = "perf",
                    CreatedAt = DateTimeOffset.UtcNow,
                });
            }

            tl.ApplyData(info, 500, null, null, null, [], [], [], templateId, 1, buttons, events, resolved);
            await Sta.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);

            // Zoom to 8x and pan across 40 frames (warmup 2 frames first)
            tl.SetZoom(8.0);
            for (var w = 0; w < 2; w++)
            {
                tl.PanBy(120);
                await Sta.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            }

            var samplesMs = new List<double>(40);
            var onRenderSamplesMs = new List<double>(40);
            for (var i = 0; i < 40; i++)
            {
                var swStart = Stopwatch.GetTimestamp();
                tl.PanBy(120);
                await Sta.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                samplesMs.Add(Stopwatch.GetElapsedTime(swStart).TotalMilliseconds);
                onRenderSamplesMs.Add(canvas.LastOnRenderMs);
            }

            samplesMs.Sort();
            onRenderSamplesMs.Sort();
            var p50 = samplesMs[samplesMs.Count / 2];
            var p95Index = Math.Min(samplesMs.Count - 1, (int)Math.Ceiling(samplesMs.Count * 0.95) - 1);
            var p95 = samplesMs[p95Index];
            var max = samplesMs[^1];
            var onRenderP95 = onRenderSamplesMs[p95Index];
            output.WriteLine($"Timeline 2,000-event scroll render (n={samplesMs.Count}, zoom=8x): DispatcherRender p50={p50:F3} ms, p95={p95:F3} ms, max={max:F3} ms | OnRender p95={onRenderP95:F3} ms");
            Assert.True(p95 <= 16.0, $"p95 timeline render {p95:F3} ms exceeded 16 ms target");
        }
        finally
        {
            window.Close();
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    });
}

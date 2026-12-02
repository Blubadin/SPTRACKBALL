using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>Import page: choose a file, show what the player read from it (size, fps, frames, CFR/VFR, videoId). Nothing is saved (T06).</summary>
public sealed class ImportPageTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"sptb-t05-{Guid.NewGuid():N}.mp4");

    public ImportPageTests()
    {
        File.WriteAllBytes(_file, [0, 1, 2, 3]);
    }

    public void Dispose()
    {
        File.Delete(_file);
    }

    private sealed class Picker(string? path) : IFilePicker
    {
        public int Calls { get; private set; }

        public string? PickVideoFile(string title, string filter)
        {
            Calls++;
            Assert.False(string.IsNullOrWhiteSpace(title));
            Assert.Contains('|', filter);
            return path;
        }
    }

    [Fact]
    public Task Choosing_a_file_shows_its_information_and_opens_it_for_the_video_pages() => Sta.RunAsync(async () =>
    {
        var before = Loc.Instance.Language;
        Loc.Instance.Language = AppLanguage.English;
        try
        {
            using var player = new FakeVideoPlayer(1280, 720, 1500, 30000, 1001);
            using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
            var picker = new Picker(_file);
            var page = new ImportPageViewModel(player, picker, video, simulatedPlayer: true);
            Assert.False(page.HasInfo);
            Assert.True(page.ShowSimulatedNote);

            await page.ChooseFileAsync();
            await Sta.DrainAsync();

            Assert.Equal(1, picker.Calls);
            Assert.True(page.HasInfo);
            Assert.Equal(_file, page.FileText);
            Assert.Contains("1280", page.SizeText, StringComparison.Ordinal);
            Assert.Contains("720", page.SizeText, StringComparison.Ordinal);
            Assert.Contains("29.97", page.FrameRateText, StringComparison.Ordinal);
            Assert.Contains("30000/1001", page.FrameRateText, StringComparison.Ordinal);
            Assert.Contains("1500", page.FrameCountText, StringComparison.Ordinal);
            Assert.Contains("CFR", page.RateModeText, StringComparison.Ordinal);
            Assert.Equal(player.Info!.VideoId, page.VideoIdText);
            Assert.Equal(64, page.VideoIdText.Length);
            Assert.True(video.HasVideo);
            Assert.Equal(0, video.PresentedFrame);

            // The same facts in Thai right after the switch, without reopening.
            var english = page.FrameRateText;
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.NotEqual(english, page.FrameRateText);
            Assert.Contains("29.97", page.FrameRateText, StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.Language = before;
        }
    });

    [Fact]
    public Task Cancelling_the_dialog_changes_nothing() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer();
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var page = new ImportPageViewModel(player, new Picker(null), video, simulatedPlayer: false);
        Assert.False(page.ShowSimulatedNote);
        await page.ChooseFileAsync();
        Assert.False(page.HasInfo);
        Assert.False(video.HasVideo);
    });

    [Fact]
    public Task A_file_that_cannot_be_opened_gives_a_message_not_a_crash() => Sta.RunAsync(async () =>
    {
        using var player = new FakeVideoPlayer();
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var page = new ImportPageViewModel(player, new Picker(_file + ".gone"), video, simulatedPlayer: true);
        await page.ChooseFileAsync();
        Assert.False(page.HasInfo);
        Assert.True(page.HasError);
        Assert.False(string.IsNullOrWhiteSpace(page.StatusText));
        Assert.False(video.HasVideo);
    });
}

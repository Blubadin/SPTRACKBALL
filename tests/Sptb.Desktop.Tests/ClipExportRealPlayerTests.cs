using Sptb.Desktop.Present;
using Sptb.Domain;
using Sptb.Media.Playback;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// T11 acceptance 3 and 4 on the real FFmpeg player and the barcode fixture (needs the LGPL FFmpeg DLLs and <c>%SPTB_DATA_DIR%\fixtures-video\cfr-bframes.mp4</c>; Skipped with the
/// reason otherwise): the exported clip's first and last frame carry the barcodes the clip maths gives, and a cancelled export leaves no .mp4 behind.
/// </summary>
public sealed class ClipExportRealPlayerTests
{
    private const string Fixture = "cfr-bframes.mp4";

    private static string FixturePath => RealVideoFactAttribute.PathOf("fixtures-video", Fixture);

    private static FfmpegVideoPlayer NewPlayer() => new(new FfmpegPlayerOptions());

    /// <summary>Reads the 16-bit barcode of scripts/make-frame-fixtures.ps1 (bit b at x = 48 + 40b, y = 40 of the 1920x1080 picture) from a shown frame.</summary>
    private static int ReadBarcode(ReadOnlySpan<byte> bgra, int stride, int width, int height)
    {
        static double Luma(ReadOnlySpan<byte> bgra, int stride, int x, int y)
        {
            var o = (y * stride) + (x * 4);
            return (0.299 * bgra[o + 2]) + (0.587 * bgra[o + 1]) + (0.114 * bgra[o]);
        }

        Assert.Equal((1920, 1080), (width, height));
        Assert.True(Luma(bgra, stride, 16, 40) > 140 && Luma(bgra, stride, 684, 40) > 140, "barcode anchors not found");
        var value = 0;
        for (var b = 0; b < 16; b++)
        {
            if (Luma(bgra, stride, 48 + (b * 40), 40) > 128)
            {
                value |= 1 << b;
            }
        }

        return value;
    }

    private static async Task<int> BarcodeAtAsync(FfmpegVideoPlayer player, long frame)
    {
        var code = -1;
        void OnShown(object? sender, FrameShownEventArgs e) => code = ReadBarcode(e.Bgra.Span, e.Stride, e.Width, e.Height);
        player.FrameShown += OnShown;
        try
        {
            await player.SeekAsync(frame, CancellationToken.None);
        }
        finally
        {
            player.FrameShown -= OnShown;
        }

        return code;
    }

    [RealVideoFact("fixtures-video", Fixture)]
    public Task Exporting_an_event_at_frame_500_with_one_second_lead_and_lag_gives_a_clip_whose_first_and_last_frame_match_the_barcodes() => Sta.RunAsync(async () =>
    {
        var player = NewPlayer();
        using var rig = await PresentRig.CreateAsync(player, FixturePath, activate: false);
        var ev = rig.AddEvent("SHOT", 500);
        rig.NewPlaylist("Barcode", ev.Id);
        await rig.Vm.ActivateAsync();
        rig.Vm.ExportFolder = rig.ExportDir;
        var info = rig.Info;
        var frames = ClipPlanner.MillisecondsToFramesRoundedUp(1000, info.FrameRateNumerator, info.FrameRateDenominator);

        await rig.Vm.ExportCommand.ExecuteAsync();

        Assert.False(rig.Vm.HasExportError, rig.Vm.ExportErrorText);
        var file = Assert.Single(Directory.GetFiles(rig.ExportDir, "*.mp4"));
        var seconds = ClipPlanner.WholeSecondsAt(500, ClipVideoTiming.From(rig.Store.GetVideo(rig.VideoId)!));
        Assert.Equal($"001_SHOT_{seconds / 60:D2}-{seconds % 60:D2}.mp4", Path.GetFileName(file));
        using var check = NewPlayer();
        var clip = await check.OpenAsync(file, null, CancellationToken.None);
        Assert.Equal((2 * frames) + 1, clip.FrameCount);
        Assert.Equal(500 - frames, await BarcodeAtAsync(check, 0));
        Assert.Equal(500 + frames, await BarcodeAtAsync(check, clip.FrameCount - 1));
        Assert.Equal(500, await BarcodeAtAsync(check, frames)); // the event frame itself sits where the lead ends
    });

    [RealVideoFact("fixtures-video", Fixture)]
    public Task Cancelling_a_running_export_leaves_no_mp4_and_no_partial_file() => Sta.RunAsync(async () =>
    {
        var player = NewPlayer();
        using var rig = await PresentRig.CreateAsync(player, FixturePath, activate: false);
        var ev = rig.AddEvent("LONG", 3000); // lead and lag of 40 s each: a clip of about 2000 frames, so there is time to cancel
        rig.NewPlaylist("Long", ev.Id);
        await rig.Vm.ActivateAsync();
        rig.Vm.ExportFolder = rig.ExportDir;

        var run = rig.Vm.ExportCommand.ExecuteAsync();
        var deadline = Environment.TickCount64 + 60_000;
        while (rig.Vm.ExportProgressValue <= 0 && !run.IsCompleted)
        {
            Assert.True(Environment.TickCount64 < deadline, "the export never reported progress");
            await Task.Delay(20);
        }

        Assert.False(run.IsCompleted, "the export finished before it could be cancelled");
        rig.Vm.CancelExportCommand.Execute(null);
        await run;

        Assert.False(rig.Vm.IsExporting);
        Assert.False(rig.Vm.HasExportError, rig.Vm.ExportErrorText);
        Assert.Empty(Directory.GetFiles(rig.ExportDir, "*.mp4"));
        Assert.Empty(Directory.GetFiles(rig.ExportDir, "*.partial"));
        Assert.Empty(Directory.GetFiles(rig.ExportDir));
    });
}

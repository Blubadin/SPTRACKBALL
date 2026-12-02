using System.Diagnostics;
using System.Globalization;
using Sptb.Media.Playback;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Media.Tests;

/// <summary>Capsule T05m acceptance 5: exported clips start and end on the requested frames; the encoder used is reported.</summary>
[Collection("Video")]
public sealed class ClipExportTests(ITestOutputHelper output)
{
    private const string BFrames = "fixtures-video/cfr-bframes.mp4";
    private const string EditList = "fixtures-video/edit-list.mp4";

    [MediaTheory(BFrames)]
    [InlineData(ClipEncoder.MediaFoundation)]
    [InlineData(ClipEncoder.Nvenc)]
    [InlineData(ClipEncoder.Amf)]
    [InlineData(ClipEncoder.Qsv)]
    public async Task Clip_from_non_keyframes_has_exact_first_and_last_frame(ClipEncoder preferred)
    {
        await ExportAndCheck(BFrames, 123, 247, 0, preferred);
    }

    [MediaFact(EditList)]
    public async Task Clip_from_the_first_frame_of_an_edit_list_file_is_exact()
    {
        await ExportAndCheck(EditList, 0, 30, FrameAccuracyTests.EditListOffset, ClipEncoder.MediaFoundation);
    }

    [MediaFact(BFrames)]
    public async Task When_every_encoder_fails_the_error_lists_each_attempt()
    {
        using var h = new PlayerHarness(encoderNames: e => "sptb_missing_" + e.ToString().ToLowerInvariant());
        await h.Player.OpenAsync(Path.Combine(TestPaths.DataDir, BFrames), null, CancellationToken.None);
        var outPath = Path.Combine(h.CacheDir, "never.mp4");
        var ex = await Assert.ThrowsAsync<ClipExportException>(
            () => h.Player.ExportClipAsync(10, 20, outPath, ClipEncoder.Amf, null, CancellationToken.None));
        Assert.Equal(
            [ClipEncoder.Amf, ClipEncoder.MediaFoundation, ClipEncoder.Nvenc, ClipEncoder.Qsv],
            ex.Attempts.Select(a => a.Encoder).ToArray());
        Assert.All(ex.Attempts, a => Assert.Contains("sptb_missing_", a.Error, StringComparison.Ordinal));
        Assert.False(File.Exists(outPath));
        Assert.Empty(Directory.Exists(h.CacheDir) ? Directory.GetFiles(h.CacheDir, "*.partial") : []);
    }

    private async Task ExportAndCheck(string fixture, long start, long end, int offset, ClipEncoder preferred)
    {
        var outDir = PlayerHarness.NewTempDir();
        Directory.CreateDirectory(outDir);
        try
        {
            var outPath = Path.Combine(outDir, string.Create(CultureInfo.InvariantCulture, $"clip-{preferred}-{start}-{end}.mp4"));
            ClipEncoder used;
            var sw = Stopwatch.StartNew();
            using (var h = new PlayerHarness())
            {
                await h.Player.OpenAsync(Path.Combine(TestPaths.DataDir, fixture), null, CancellationToken.None);
                var progress = new List<double>();
                used = await h.Player.ExportClipAsync(start, end, outPath, preferred, new Progress(progress), CancellationToken.None);
                Assert.NotEmpty(progress);
            }

            sw.Stop();
            using var check = new PlayerHarness();
            var info = await check.Player.OpenAsync(outPath, null, CancellationToken.None);
            var first = await check.SeekAsync(0);
            var last = await check.SeekAsync(info.FrameCount - 1);
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{fixture} [{start},{end}] preferred {preferred} -> used {used}: {info.FrameCount} frames, barcodes {first.Barcode}..{last.Barcode}, {sw.Elapsed.TotalMilliseconds:0} ms"));
            Assert.Equal(end - start + 1, info.FrameCount);
            Assert.Equal(start + offset, first.Barcode);
            Assert.Equal(end + offset, last.Barcode);
            Assert.True(info.IsConstantFrameRate);
        }
        finally
        {
            Directory.Delete(outDir, recursive: true);
        }
    }

    private sealed class Progress(List<double> values) : IProgress<double>
    {
        public void Report(double value)
        {
            lock (values)
            {
                values.Add(value);
            }
        }
    }
}

using Sptb.Media.Playback;
// Prints the .NET (T05m) VideoInfo of each file: FrameCount, PtsSha256, time base, size. Read-only cross-check for T13.
foreach (var path in args)
{
    using var p = new FfmpegVideoPlayer(new FfmpegPlayerOptions { IndexCacheDirectory = Path.Combine(Path.GetTempPath(), "t13-ptsx-index"), ReuseVideoIdForUnchangedFile = false });
    var info = await p.OpenAsync(path, null, CancellationToken.None);
    Console.WriteLine($"{Path.GetFileName(path)}\t{info.FrameCount}\t{info.PtsSha256}\t{info.TimeBaseNumerator}/{info.TimeBaseDenominator}\t{info.Width}x{info.Height}\t{info.VideoId}\tcfr={info.IsConstantFrameRate}");
}

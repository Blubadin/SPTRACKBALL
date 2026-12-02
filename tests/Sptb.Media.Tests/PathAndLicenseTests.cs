using Sptb.Media.Ffmpeg;
using Xunit;

namespace Sptb.Media.Tests;

public sealed class PathAndLicenseTests
{
    [Fact]
    public void Data_dir_defaults_when_env_is_missing()
    {
        Assert.Equal(@"C:\SPTRACKBALL\data", MediaPaths.ResolveDataDir(null));
        Assert.Equal(@"C:\SPTRACKBALL\data", MediaPaths.ResolveDataDir("  "));
        Assert.Equal(@"D:\x\data", MediaPaths.ResolveDataDir(@"D:\x\data"));
    }

    [Fact]
    public void Relative_env_paths_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => MediaPaths.ResolveDataDir("data"));
        Assert.Throws<ArgumentException>(() => MediaPaths.ResolveFfmpegSearchRoot(@"tools\ffmpeg", null));
    }

    [Fact]
    public void Ffmpeg_dir_prefers_SPTB_FFMPEG_DIR_then_data_dir()
    {
        Assert.Equal(@"E:\ff", MediaPaths.ResolveFfmpegSearchRoot(@"E:\ff", @"D:\data"));
        Assert.Equal(@"D:\data\tools\ffmpeg-lgpl", MediaPaths.ResolveFfmpegSearchRoot(null, @"D:\data"));
        Assert.Equal(@"C:\SPTRACKBALL\data\tools\ffmpeg-lgpl", MediaPaths.ResolveFfmpegSearchRoot(string.Empty, null));
    }

    [Fact]
    public void Index_cache_dir_is_under_data_dir()
    {
        Assert.Equal(@"D:\data\cache\index", MediaPaths.ResolveIndexCacheDir(@"D:\data"));
    }

    [Fact]
    public void Lgpl_build_is_accepted()
    {
        FfmpegLicenseGuard.EnsureRedistributable("avcodec", "--enable-version3 --enable-shared --disable-static", "LGPL version 3 or later");
    }

    [Theory]
    [InlineData("--enable-gpl --enable-version3", "GPL version 3 or later")]
    [InlineData("--enable-version3 --enable-gpl", "LGPL version 3 or later")]
    [InlineData("--enable-nonfree", "LGPL version 3 or later")]
    [InlineData("--enable-version3", "nonfree and unredistributable")]
    [InlineData("--enable-version3", "GPL version 2 or later")]
    public void Gpl_or_nonfree_build_is_refused(string configuration, string license)
    {
        var ex = Assert.Throws<FfmpegLicenseException>(() => FfmpegLicenseGuard.EnsureRedistributable("avcodec", configuration, license));
        Assert.Contains("avcodec", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(0.0, false)]
    [InlineData(-0.0001, false)]
    [InlineData(360.0, false)]
    [InlineData(90.0, true)]
    [InlineData(-90.0, true)]
    [InlineData(180.0, true)]
    [InlineData(double.NaN, false)]
    public void Rotation_policy_rejects_any_non_zero_turn(double? degrees, bool rejected)
    {
        if (rejected)
        {
            Assert.Throws<NotSupportedException>(() => RotationPolicy.EnsureNotRotated(degrees));
        }
        else
        {
            RotationPolicy.EnsureNotRotated(degrees);
        }
    }
}

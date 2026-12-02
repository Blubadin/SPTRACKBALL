using Sptb.Media.Indexing;
using Xunit;

namespace Sptb.Media.Tests;

public sealed class IndexCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-media-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static CachedIndex Sample()
    {
        var index = FrameIndex.FromPackets(
        [
            new PacketEntry(-1024, -2048, true, true, 512),
            new PacketEntry(0, -1024, false, false, 512),
            new PacketEntry(512, -512, false, false, 512),
            new PacketEntry(1024, 0, true, false, 640),
        ]);
        var facts = new StreamFacts(StreamIndex: 0, TimeBaseNum: 1, TimeBaseDen: 12800, Width: 1920, Height: 1080, CodecId: 27, HeaderFrameCount: 4);
        return new CachedIndex(new string('a', 64), "avformat 1/avcodec 2", facts, index);
    }

    [Fact]
    public void Round_trip_keeps_every_fact()
    {
        var path = FrameIndexCache.IndexPath(_dir, new string('a', 64));
        Assert.Equal(Path.Combine(_dir, new string('a', 64) + ".bin"), path);
        var original = Sample();
        FrameIndexCache.Write(path, original);

        var read = FrameIndexCache.TryRead(path);
        Assert.NotNull(read);
        Assert.Equal(original.VideoId, read.VideoId);
        Assert.Equal(original.DecoderVersion, read.DecoderVersion);
        Assert.Equal(original.Facts, read.Facts);
        Assert.Equal(original.Index.FramePts.ToArray(), read.Index.FramePts.ToArray());
        Assert.Equal(original.Index.Keyframes, read.Index.Keyframes);
        Assert.Equal(original.Index.LastFrameDuration, read.Index.LastFrameDuration);
        Assert.True(read.Index.IsDiscardedPts(-1024));
    }

    [Fact]
    public void Missing_or_corrupt_cache_reads_as_null()
    {
        var path = FrameIndexCache.IndexPath(_dir, new string('b', 64));
        Assert.Null(FrameIndexCache.TryRead(path));

        FrameIndexCache.Write(path, Sample());
        var bytes = File.ReadAllBytes(path);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
        Assert.Null(FrameIndexCache.TryRead(path));

        File.WriteAllBytes(path, [1, 2, 3]);
        Assert.Null(FrameIndexCache.TryRead(path));
    }

    private static FileIdentity Identity() =>
        new(@"C:\Videos\Match.mp4", 100, 200, 300, 0x1234UL, new string('1', 32), new string('2', 64));

    [Fact]
    public void Fingerprint_changes_when_any_identity_field_changes()
    {
        var baseKey = FileFingerprint.Compute(Identity());
        Assert.Equal(64, baseKey.Length);
        Assert.Equal(baseKey, FileFingerprint.Compute(Identity() with { FullPath = @"c:\videos\match.MP4" }));
        Assert.NotEqual(baseKey, FileFingerprint.Compute(Identity() with { Length = 101 }));
        Assert.NotEqual(baseKey, FileFingerprint.Compute(Identity() with { LastWriteUtcTicks = 201 }));
        Assert.NotEqual(baseKey, FileFingerprint.Compute(Identity() with { ChangeTimeTicks = 301 }));
        Assert.NotEqual(baseKey, FileFingerprint.Compute(Identity() with { VolumeSerial = 0x1235UL }));
        Assert.NotEqual(baseKey, FileFingerprint.Compute(Identity() with { FileId = new string('3', 32) }));
        Assert.NotEqual(baseKey, FileFingerprint.Compute(Identity() with { HeadTailSha256 = new string('4', 64) }));
    }

    [Fact]
    public void File_identity_reads_ntfs_ids_and_sees_a_same_size_rewrite()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "video.bin");
        var bytes = new byte[3 << 20];
        new Random(1).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        var mtime = File.GetLastWriteTimeUtc(path);

        var before = FileIdentity.TryRead(path);
        Assert.NotNull(before);
        Assert.Equal(bytes.LongLength, before.Length);
        Assert.NotEqual(0UL, before.VolumeSerial);
        Assert.Equal(32, before.FileId.Length);
        Assert.NotEqual(0, before.ChangeTimeTicks);
        Assert.Equal(before, FileIdentity.TryRead(path));

        // Same size, last write time put back: the change time and the head/tail hash still differ.
        Thread.Sleep(20);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, mtime);
        var after = FileIdentity.TryRead(path);
        Assert.NotNull(after);
        Assert.Equal(before.LastWriteUtcTicks, after.LastWriteUtcTicks);
        Assert.NotEqual(before.HeadTailSha256, after.HeadTailSha256);
        Assert.NotEqual(before.ChangeTimeTicks, after.ChangeTimeTicks);
        Assert.NotEqual(FileFingerprint.Compute(before), FileFingerprint.Compute(after));
    }

    [Fact]
    public void Fingerprint_map_round_trips_and_ignores_garbage()
    {
        var key = FileFingerprint.Compute(Identity());
        Assert.Null(FrameIndexCache.TryReadVideoId(_dir, key));
        FrameIndexCache.WriteVideoId(_dir, key, new string('c', 64));
        Assert.Equal(new string('c', 64), FrameIndexCache.TryReadVideoId(_dir, key));
        FrameIndexCache.DeleteVideoId(_dir, key);
        Assert.Null(FrameIndexCache.TryReadVideoId(_dir, key));

        FrameIndexCache.WriteVideoId(_dir, key, new string('c', 64));
        File.WriteAllText(FrameIndexCache.FingerprintPath(_dir, key), "not-a-hash");
        Assert.Null(FrameIndexCache.TryReadVideoId(_dir, key));
    }

    [Theory]
    [InlineData(48, 512L * 1024 * 1024, 3840L * 2160 * 4, 16)]
    [InlineData(48, 512L * 1024 * 1024, 1920L * 1080 * 4, 48)]
    [InlineData(48, 10, 100, 1)]
    [InlineData(0, 512L * 1024 * 1024, 100, 1)]
    public void Backward_window_never_exceeds_the_cache_budget(int requested, long cacheBytes, long frameBytes, int expected)
    {
        Assert.Equal(expected, Sptb.Media.Playback.FfmpegVideoPlayer.BackwardWindow(requested, cacheBytes, frameBytes));
    }
}

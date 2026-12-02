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
        return new CachedIndex(new string('a', 64), 123456, 638000000000000000, facts, index);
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
        Assert.Equal(original.FileLength, read.FileLength);
        Assert.Equal(original.LastWriteUtcTicks, read.LastWriteUtcTicks);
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

    [Fact]
    public void Fingerprint_map_round_trips_and_ignores_garbage()
    {
        var key = FileFingerprint.Compute(@"C:\Videos\Match.mp4", 100, 200);
        Assert.Equal(key, FileFingerprint.Compute(@"c:\videos\match.MP4", 100, 200));
        Assert.NotEqual(key, FileFingerprint.Compute(@"C:\Videos\Match.mp4", 101, 200));
        Assert.NotEqual(key, FileFingerprint.Compute(@"C:\Videos\Match.mp4", 100, 201));

        Assert.Null(FrameIndexCache.TryReadVideoId(_dir, key));
        FrameIndexCache.WriteVideoId(_dir, key, new string('c', 64));
        Assert.Equal(new string('c', 64), FrameIndexCache.TryReadVideoId(_dir, key));

        File.WriteAllText(FrameIndexCache.FingerprintPath(_dir, key), "not-a-hash");
        Assert.Null(FrameIndexCache.TryReadVideoId(_dir, key));
    }
}

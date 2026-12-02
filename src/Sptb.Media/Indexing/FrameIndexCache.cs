using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Sptb.Media.Indexing;

/// <summary>Stream facts that a cached index must still match (idea from SportScout v2 FileFrameIndexGuard.cs).</summary>
internal sealed record StreamFacts(int StreamIndex, int TimeBaseNum, int TimeBaseDen, int Width, int Height, int CodecId, long HeaderFrameCount);

/// <summary>A frame index stored on disk together with the file identity it was built from.</summary>
internal sealed record CachedIndex(string VideoId, long FileLength, long LastWriteUtcTicks, StreamFacts Facts, FrameIndex Index);

/// <summary>
/// Frame index cache at %SPTB_DATA_DIR%\cache\index\&lt;videoId&gt;.bin, plus a small map
/// by-file\&lt;fingerprint&gt;.txt (path + size + last write time to videoId) so a second open of a large file does
/// not need to hash it again. Files are written atomically and carry a SHA-256 trailer; anything unreadable is
/// treated as "no cache" and rebuilt.
/// </summary>
internal static class FrameIndexCache
{
    private const string Magic = "SPTBIDX1";
    private const int Version = 1;

    public static string IndexPath(string dir, string videoId)
    {
        ArgumentNullException.ThrowIfNull(dir);
        ArgumentNullException.ThrowIfNull(videoId);
        return Path.Combine(dir, videoId + ".bin");
    }

    public static string FingerprintPath(string dir, string key)
    {
        ArgumentNullException.ThrowIfNull(dir);
        ArgumentNullException.ThrowIfNull(key);
        return Path.Combine(dir, "by-file", key + ".txt");
    }

    public static void Write(string path, CachedIndex value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);
        using var payload = new MemoryStream();
        using (var w = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Magic);
            w.Write(Version);
            w.Write(value.VideoId);
            w.Write(value.FileLength);
            w.Write(value.LastWriteUtcTicks);
            var f = value.Facts;
            w.Write(f.StreamIndex);
            w.Write(f.TimeBaseNum);
            w.Write(f.TimeBaseDen);
            w.Write(f.Width);
            w.Write(f.Height);
            w.Write(f.CodecId);
            w.Write(f.HeaderFrameCount);
            var index = value.Index;
            w.Write(index.LastFrameDuration);
            w.Write(index.FrameCount);
            foreach (var pts in index.FramePts)
            {
                w.Write(pts);
            }

            w.Write(index.Keyframes.Count);
            foreach (var k in index.Keyframes)
            {
                w.Write(k.Pts);
                w.Write(k.Dts);
            }

            w.Write(index.DiscardedPts.Length);
            foreach (var pts in index.DiscardedPts)
            {
                w.Write(pts);
            }
        }

        var bytes = payload.ToArray();
        var hash = SHA256.HashData(bytes);
        WriteAtomically(path, stream =>
        {
            stream.Write(bytes);
            stream.Write(hash);
        });
    }

    public static CachedIndex? TryRead(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        byte[] all;
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            all = File.ReadAllBytes(path);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        if (all.Length < 32 + 8)
        {
            return null;
        }

        var body = all.AsSpan(0, all.Length - 32);
        if (!SHA256.HashData(body).AsSpan().SequenceEqual(all.AsSpan(all.Length - 32)))
        {
            return null;
        }

        try
        {
            using var r = new BinaryReader(new MemoryStream(all, 0, all.Length - 32), Encoding.UTF8);
            if (r.ReadString() != Magic || r.ReadInt32() != Version)
            {
                return null;
            }

            var videoId = r.ReadString();
            var length = r.ReadInt64();
            var ticks = r.ReadInt64();
            var facts = new StreamFacts(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt64());
            var lastDuration = r.ReadInt64();
            var frames = new long[r.ReadInt32()];
            for (var i = 0; i < frames.Length; i++)
            {
                frames[i] = r.ReadInt64();
            }

            var keys = new KeyframeEntry[r.ReadInt32()];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = new KeyframeEntry(r.ReadInt64(), r.ReadInt64());
            }

            var discarded = new long[r.ReadInt32()];
            for (var i = 0; i < discarded.Length; i++)
            {
                discarded[i] = r.ReadInt64();
            }

            return new CachedIndex(videoId, length, ticks, facts, new FrameIndex(frames, keys, discarded, lastDuration));
        }
        catch (EndOfStreamException)
        {
            return null;
        }
        catch (FrameIndexMismatchException)
        {
            return null;
        }
        catch (OverflowException)
        {
            return null;
        }
        catch (OutOfMemoryException)
        {
            return null;
        }
    }

    public static string? TryReadVideoId(string dir, string key)
    {
        var path = FingerprintPath(dir, key);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var text = File.ReadAllText(path).Trim();
            return text.Length == 64 && text.All(char.IsAsciiHexDigitLower) ? text : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void WriteVideoId(string dir, string key, string videoId)
    {
        ArgumentNullException.ThrowIfNull(videoId);
        WriteAtomically(FingerprintPath(dir, key), stream => stream.Write(Encoding.ASCII.GetBytes(videoId)));
    }

    private static void WriteAtomically(string path, Action<Stream> write)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp"));
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}

/// <summary>Key for the by-file map: SHA-256 of the full path (case-insensitive), length and last write time.</summary>
internal static class FileFingerprint
{
    public static string Compute(string fullPath, long length, long lastWriteUtcTicks)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"{fullPath.ToUpperInvariant()}|{length}|{lastWriteUtcTicks}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}

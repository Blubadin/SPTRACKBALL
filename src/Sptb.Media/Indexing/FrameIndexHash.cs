using System.Globalization;
using System.Security.Cryptography;

namespace Sptb.Media.Indexing;

/// <summary>
/// Hash of a frame index PTS list, shared by the player (VideoInfo.PtsSha256) and the CV import check (T06):
/// lower-case hex SHA-256 of the UTF-8 text made of every PTS in frame order as a decimal integer followed by a
/// line feed (cv-io-v1 §3). Example: [0, 512, 1024] hashes the text "0\n512\n1024\n".
/// </summary>
public static class FrameIndexHash
{
    /// <summary>Hashes <paramref name="framePts"/> as described on the type.</summary>
    public static string Compute(IReadOnlyList<long> framePts)
    {
        ArgumentNullException.ThrowIfNull(framePts);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> line = stackalloc byte[24];
        for (var i = 0; i < framePts.Count; i++)
        {
            if (!framePts[i].TryFormat(line, out var written, default, CultureInfo.InvariantCulture))
            {
                throw new InvalidOperationException("A PTS did not fit its text buffer.");
            }

            line[written] = (byte)'\n';
            sha.AppendData(line[..(written + 1)]);
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }
}

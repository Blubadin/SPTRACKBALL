using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>The pitch position computed for one ball point: written only while the row still has <see cref="Image"/>.</summary>
/// <param name="Frame">The frame.</param>
/// <param name="Image">The image point the pitch position was computed from (guard against concurrent <c>Source=Human</c> edits).</param>
/// <param name="Pitch">Pitch metres, or UNKNOWN with its reason.</param>
public sealed record BallPitchUpdate(long Frame, ImagePoint Image, Known<PitchPoint> Pitch);

public sealed partial class ProjectStore
{
    /// <summary>Ball points of <paramref name="videoId"/> in [<paramref name="startFrame"/>, <paramref name="endFrame"/>] ordered by frame.</summary>
    public IReadOnlyList<BallPoint> ListBallPointsInRange(VideoId videoId, long startFrame, long endFrame)
    {
        if (endFrame < startFrame) return [];
        return _db.Read((c, t) =>
            Sql.Query(c, t,
                "select * from ball_points where video_id = $p0 and frame between $p1 and $p2 order by frame",
                videoId.Hex, startFrame, endFrame)
                .Select(ToBallPoint)
                .ToList());
    }

    /// <summary>
    /// Writes the pitch positions of ball points of <paramref name="videoId"/>. Only <c>pitch_x</c>, <c>pitch_y</c> and <c>pitch_unk</c>
    /// change; a row is written only while <c>img_x</c>/<c>img_y</c> still match <see cref="BallPitchUpdate.Image"/> so a concurrent
    /// <c>Source=Human</c> edit is never overwritten with stale coordinates.
    /// </summary>
    public PitchWriteResult UpdateBallPitchPositions(VideoId videoId, IReadOnlyList<BallPitchUpdate> updates)
    {
        ArgumentNullException.ThrowIfNull(updates);
        foreach (var u in updates)
        {
            if (u.Frame < 0)
                throw new StorageException(StorageErrorCodes.InvalidValue, $"Frame must be >= 0, got {u.Frame}.");
            if (!double.IsFinite(u.Image.X) || !double.IsFinite(u.Image.Y))
                throw new StorageException(StorageErrorCodes.InvalidValue, "Ball image coordinates must be finite.");
            if (u.Pitch.IsKnown && (!double.IsFinite(u.Pitch.Value.X) || !double.IsFinite(u.Pitch.Value.Y)))
                throw new StorageException(StorageErrorCodes.InvalidValue, "Ball pitch coordinates must be finite.");
        }

        var written = 0;
        var skipped = 0;
        for (var start = 0; start < updates.Count; start += MaxPitchRowsPerTransaction)
        {
            var count = Math.Min(MaxPitchRowsPerTransaction, updates.Count - start);
            var (w, s) = _db.Write((c, t) =>
            {
                var done = 0;
                var missed = 0;
                using var command = Sql.Command(c, t,
                    "update ball_points set pitch_x = $p0, pitch_y = $p1, pitch_unk = $p2 "
                    + "where video_id = $p3 and frame = $p4 and img_x = $p5 and img_y = $p6",
                    new object?[7]);
                var p = command.Parameters;
                p["$p3"].Value = videoId.Hex;
                for (var i = start; i < start + count; i++)
                {
                    var u = updates[i];
                    p["$p0"].Value = u.Pitch.IsKnown ? u.Pitch.Value.X : DBNull.Value;
                    p["$p1"].Value = u.Pitch.IsKnown ? u.Pitch.Value.Y : DBNull.Value;
                    p["$p2"].Value = u.Pitch.IsKnown ? DBNull.Value : u.Pitch.Reason!.Value.ToString();
                    p["$p4"].Value = u.Frame;
                    p["$p5"].Value = u.Image.X;
                    p["$p6"].Value = u.Image.Y;
                    if (command.ExecuteNonQuery() == 1) done++;
                    else missed++;
                }

                return (done, missed);
            });
            written += w;
            skipped += s;
        }

        return new PitchWriteResult(written, skipped);
    }
}

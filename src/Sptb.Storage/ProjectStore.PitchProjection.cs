using System.Globalization;
using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>The pitch position the app worked out for one track point (domain-v1.6): written to the track point whose foot is still <see cref="Foot"/>.</summary>
/// <param name="TrackId">The track.</param>
/// <param name="Frame">The frame.</param>
/// <param name="Foot">The foot point the position was worked out from. The row is written only while it still has exactly this foot, so a person's edit made meanwhile is never given the position of the old foot.</param>
/// <param name="Pitch">Pitch metres, or UNKNOWN with its reason.</param>
/// <param name="InPitch">Inside the pitch, or UNKNOWN with its reason. Known exactly when <paramref name="Pitch"/> is.</param>
public sealed record PitchUpdate(Guid TrackId, long Frame, ImagePoint Foot, Known<PitchPoint> Pitch, Known<bool> InPitch);

/// <summary>What <see cref="ProjectStore.UpdatePitchPositions"/> did.</summary>
/// <param name="Written">Rows written.</param>
/// <param name="Skipped">Rows not written: the track point does not exist (any more), is of another video, or its foot is no longer the one the position was worked out from.</param>
public sealed record PitchWriteResult(int Written, int Skipped);

/// <summary>The stored "computed completely" claim of a video.</summary>
/// <param name="Fingerprint">SHA-256 hex of the inputs the positions were computed from.</param>
/// <param name="Rows">Track points the computation covered.</param>
/// <param name="CompletedAt">When it finished (UTC).</param>
public sealed record PitchProjectionState(string Fingerprint, long Rows, DateTimeOffset CompletedAt);

/// <summary>Derived pitch positions of track points (T16m, domain-v1.6). The positions are the app's own calculation from the foot point and the calibrations; this part only stores them.</summary>
public sealed partial class ProjectStore
{
    /// <summary>The most rows written in one transaction by <see cref="UpdatePitchPositions"/>, so a long calculation never locks the file for long.</summary>
    public const int MaxPitchRowsPerTransaction = 50_000;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> _trackDataRevisions = new(StringComparer.Ordinal);

    /// <summary>
    /// Counts, per video, the changes of track points that make a finished calculation out of date: a person's edit of a point and a CV import (this opened project only). A calculation reads it
    /// before it reads any row and hands it back to <see cref="CompletePitchProjection"/>, which refuses the claim if it moved. It moves only after the change is committed (inside the write lock), because
    /// reads are lock-free snapshots: a revision that moved before the commit would let a calculation that reads the old rows keep the new revision.
    /// </summary>
    /// <param name="videoId">The video.</param>
    /// <returns>The revision; edits of other videos never change it.</returns>
    public long GetTrackDataRevision(VideoId videoId) => _trackDataRevisions.TryGetValue(videoId.Hex, out var revision) ? Interlocked.Read(ref revision) : 0;

    private void BumpTrackDataRevision(string videoHex) => _trackDataRevisions.AddOrUpdate(videoHex, 1, (_, old) => old + 1);

    /// <summary>The "computed completely" claim of a video, or null when none (never computed, or a CV import since).</summary>
    public PitchProjectionState? GetPitchProjection(VideoId videoId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select fingerprint, row_count, completed_at from pitch_projection where video_id = $p0", videoId.Hex)
            .Select(r => new PitchProjectionState(r.Str("fingerprint"), r.Long("row_count"), r.Time("completed_at"))).SingleOrDefault());

    /// <summary>
    /// Writes the pitch positions of track points of <paramref name="videoId"/>. Only <c>pitch_x</c>, <c>pitch_y</c>, <c>pitch_unk</c>, <c>in_pitch</c> and <c>in_pitch_unk</c> change: never the box, foot, source,
    /// confidence, the pin or the identity. A row is written only while the track point still has the foot of the update (see <see cref="PitchUpdate.Foot"/>); other rows are counted as skipped. Everything is checked
    /// before anything is written (a bad value throws <see cref="StorageErrorCodes.InvalidValue"/> and writes nothing); the rows go in transactions of at most <see cref="MaxPitchRowsPerTransaction"/>.
    /// This is not audited row by row and it does not claim completeness: that is <see cref="CompletePitchProjection"/>.
    /// </summary>
    public PitchWriteResult UpdatePitchPositions(VideoId videoId, IReadOnlyList<PitchUpdate> updates)
    {
        ArgumentNullException.ThrowIfNull(updates);
        foreach (var update in updates) Validate(update);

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
                    "update track_points set pitch_x = $p0, pitch_y = $p1, pitch_unk = $p2, in_pitch = $p3, in_pitch_unk = $p4 "
                    + "where track_id = $p5 and frame = $p6 and foot_x = $p7 and foot_y = $p8 and exists (select 1 from tracks k where k.id = $p5 and k.video_id = $p9)",
                    new object?[10]);
                var p = command.Parameters;
                p["$p9"].Value = videoId.Hex;
                for (var i = start; i < start + count; i++)
                {
                    var u = updates[i];
                    p["$p0"].Value = u.Pitch.IsKnown ? u.Pitch.Value.X : DBNull.Value;
                    p["$p1"].Value = u.Pitch.IsKnown ? u.Pitch.Value.Y : DBNull.Value;
                    p["$p2"].Value = u.Pitch.IsKnown ? DBNull.Value : u.Pitch.Reason!.Value.ToString();
                    p["$p3"].Value = u.InPitch.IsKnown ? (u.InPitch.Value ? 1L : 0L) : DBNull.Value;
                    p["$p4"].Value = u.InPitch.IsKnown ? DBNull.Value : u.InPitch.Reason!.Value.ToString();
                    p["$p5"].Value = Sql.Id(u.TrackId);
                    p["$p6"].Value = u.Frame;
                    p["$p7"].Value = u.Foot.X;
                    p["$p8"].Value = u.Foot.Y;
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

    /// <summary>
    /// Claims that every track point of the video was computed from the inputs with this <paramref name="fingerprint"/> (writes the <c>pitch_projection</c> row and one audit row), but only when
    /// <see cref="GetTrackDataRevision"/> of the video is still <paramref name="expectedTrackDataRevision"/> (nothing a person or an import changed since the calculation began). Returns false, and writes nothing, otherwise.
    /// </summary>
    /// <param name="videoId">The video.</param>
    /// <param name="fingerprint">SHA-256 hex (64 digits) made by the app.</param>
    /// <param name="rows">Track points the calculation covered.</param>
    /// <param name="expectedTrackDataRevision">The revision read when the calculation began.</param>
    /// <param name="actor">Who is asking (the app).</param>
    /// <returns>True when the claim was stored.</returns>
    public bool CompletePitchProjection(VideoId videoId, string fingerprint, long rows, long expectedTrackDataRevision, string actor)
    {
        RequireActor(actor);
        if (fingerprint is not { Length: 64 } || fingerprint.Any(ch => !char.IsAsciiHexDigitLower(ch)) || rows < 0)
            throw new StorageException(StorageErrorCodes.InvalidValue, "A fingerprint is 64 lower-case hex digits and a row count is not negative.");
        return _db.Write((c, t) =>
        {
            if (GetTrackDataRevision(videoId) != expectedTrackDataRevision) return false; // writes are serialised, so nothing can slip in between this check and the commit
            var before = Sql.Query(c, t, "select fingerprint from pitch_projection where video_id = $p0", videoId.Hex).SingleOrDefault()?.Str("fingerprint");
            Upsert(c, t, "pitch_projection", ["video_id"], new Cols
            {
                ["video_id"] = videoId.Hex,
                ["fingerprint"] = fingerprint,
                ["row_count"] = rows,
                ["completed_at"] = Sql.Time(Now),
            });
            Audit(c, t, actor, "ComputePitchProjection", Guid.NewGuid(), null, videoId.Hex,
                before is null ? null : Json(new SortedDictionary<string, object>(StringComparer.Ordinal) { ["fingerprint"] = before }),
                Json(new SortedDictionary<string, object>(StringComparer.Ordinal) { ["fingerprint"] = fingerprint, ["rows"] = rows.ToString(CultureInfo.InvariantCulture) }));
            return true;
        });
    }

    private static void Validate(PitchUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (update.Pitch.IsKnown != update.InPitch.IsKnown)
            throw new StorageException(StorageErrorCodes.InvalidValue, "A pitch position and its in-pitch answer are both known or both unknown.");
        if (update.Pitch.IsKnown && (!double.IsFinite(update.Pitch.Value.X) || !double.IsFinite(update.Pitch.Value.Y)))
            throw new StorageException(StorageErrorCodes.InvalidValue, "A pitch position is a finite number of metres.");
        if (update.Frame < 0 || !double.IsFinite(update.Foot.X) || !double.IsFinite(update.Foot.Y))
            throw new StorageException(StorageErrorCodes.InvalidValue, "A frame is not negative and a foot point is finite.");
    }
}

using System.Text.Json;
using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>Per-video pitch boundary polygons (domain-v1.9, T28). Every save and delete writes an audit row.</summary>
public sealed partial class ProjectStore
{
    /// <summary>
    /// Inserts or replaces the pitch mask polygon of a bound video.
    /// Requires at least 3 finite vertices and <see cref="PitchMask.Source"/> of <see cref="Source.Human"/> or <see cref="Source.Cv"/>.
    /// Writes an <see cref="AuditEntry"/> (<c>SavePitchMask</c>).
    /// </summary>
    /// <param name="mask">The pitch mask to save.</param>
    /// <param name="actor">Who saves it.</param>
    public void SavePitchMask(PitchMask mask, string actor)
    {
        ArgumentNullException.ThrowIfNull(mask);
        RequireActor(actor);

        if (mask.Source is not (Source.Human or Source.Cv))
        {
            throw new StorageException(StorageErrorCodes.InvalidValue, "A pitch mask source must be Human or Cv.");
        }

        if (mask.Vertices is null || mask.Vertices.Count < 3)
        {
            throw new StorageException(StorageErrorCodes.InvalidValue, "A pitch mask polygon must have at least 3 vertices.");
        }

        foreach (var v in mask.Vertices)
        {
            if (!double.IsFinite(v.X) || !double.IsFinite(v.Y))
            {
                throw new StorageException(StorageErrorCodes.InvalidValue, "Every pitch mask vertex must have finite X and Y coordinates.");
            }
        }

        var updatedBy = string.IsNullOrWhiteSpace(mask.UpdatedBy) ? actor : mask.UpdatedBy;
        var updatedAt = mask.UpdatedAt == default ? Now : mask.UpdatedAt;

        SaveRow("video_pitch_masks", "video_id", mask.VideoId.Hex, "SavePitchMask", actor, new Cols
        {
            ["video_id"] = mask.VideoId.Hex,
            ["vertices_json"] = Json(mask.Vertices.Select(p => new[] { p.X, p.Y }).ToArray()),
            ["source"] = mask.Source.ToString(),
            ["updated_by"] = updatedBy,
            ["updated_at"] = Sql.Time(updatedAt),
        });
    }

    /// <summary>Gets the saved pitch mask for <paramref name="videoId"/>, or <see langword="null"/> when none is saved (UNKNOWN).</summary>
    /// <param name="videoId">The video id.</param>
    /// <returns>The pitch mask, or <see langword="null"/>.</returns>
    public PitchMask? GetPitchMask(VideoId videoId) => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from video_pitch_masks where video_id = $p0", videoId.Hex)
            .Select(ToPitchMask)
            .SingleOrDefault());

    /// <summary>Lists all saved pitch masks in the project ordered by video id.</summary>
    /// <returns>All saved pitch masks.</returns>
    public IReadOnlyList<PitchMask> ListPitchMasks() => _db.Read((c, t) =>
        Sql.Query(c, t, "select * from video_pitch_masks order by video_id")
            .Select(ToPitchMask)
            .ToList());

    /// <summary>
    /// Deletes the saved pitch mask of <paramref name="videoId"/> and writes an <see cref="AuditEntry"/> (<c>DeletePitchMask</c>).
    /// Does nothing and returns <see langword="false"/> when no pitch mask is saved for that video.
    /// </summary>
    /// <param name="videoId">The video id.</param>
    /// <param name="actor">Who deletes it.</param>
    /// <returns><see langword="true"/> when a row was deleted; <see langword="false"/> when none existed.</returns>
    public bool DeletePitchMask(VideoId videoId, string actor)
    {
        RequireActor(actor);
        return _db.Write((c, t) =>
        {
            var before = Snapshot(c, t, "video_pitch_masks", "video_id", videoId.Hex);
            if (before is null)
            {
                return false;
            }

            Sql.Exec(c, t, "delete from video_pitch_masks where video_id = $p0", videoId.Hex);
            Audit(c, t, actor, "DeletePitchMask", Guid.NewGuid(), null, videoId.Hex, before, null);
            return true;
        });
    }

    private static PitchMask ToPitchMask(Row r)
    {
        var raw = JsonSerializer.Deserialize<double[][]>(r.Str("vertices_json")) ?? [];
        var vertices = new ImagePoint[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            vertices[i] = new ImagePoint(raw[i][0], raw[i][1]);
        }

        return new PitchMask(
            VideoId.Parse(r.Str("video_id")),
            vertices,
            r.Enum<Source>("source"),
            r.Str("updated_by"),
            r.Time("updated_at"));
    }
}

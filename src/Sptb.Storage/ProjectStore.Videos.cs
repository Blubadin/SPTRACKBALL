using Sptb.Domain;
using Sptb.Storage.Sqlite;

namespace Sptb.Storage;

/// <summary>Listing the bound videos and moving the path of one (T31). The project file is the truth about which videos a project has and where each was last found.</summary>
public sealed partial class ProjectStore
{
    /// <summary>Every video bound to the project, ordered by video id (so the order never depends on when they were bound). Empty when none is bound.</summary>
    public IReadOnlyList<Video> ListVideos() => _db.Read((c, t) =>
    {
        var ids = Sql.Query(c, t, "select video_id from videos order by video_id").Select(r => r.Str("video_id")).ToList();
        return (IReadOnlyList<Video>)[.. ids.Select(id => ReadVideo(c, t, VideoId.Parse(id))!)];
    });

    /// <summary>
    /// Records a new place for a bound video: changes only <c>original_path</c> and writes an audit entry in the same transaction. The video id must already be bound
    /// (<see cref="StorageErrorCodes.RelocateUnboundVideo"/> otherwise; relocating never binds). A <see cref="VerifiedVideo"/> comes only from a whole-file check
    /// (<c>CreateVerifiedVideoAsync</c>), so a file with another id cannot be passed here; a file with the same id but another frame index is refused with
    /// <see cref="StorageErrorCodes.VideoMismatch"/>. The same path again changes and audits nothing.
    /// </summary>
    public Video RelocateVideo(VerifiedVideo video, string newPath, string actor)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentException.ThrowIfNullOrWhiteSpace(newPath);
        RequireActor(actor);
        return _db.Write((c, t) =>
        {
            var existing = ReadVideo(c, t, video.Id)
                ?? throw new StorageException(StorageErrorCodes.RelocateUnboundVideo, "The video is not bound to the project, so there is no path to change (bind it with BindVideo first).");
            RequireSameIndex(existing, video);
            if (string.Equals(existing.OriginalPath, newPath, StringComparison.Ordinal))
            {
                return existing;
            }

            var before = Snapshot(c, t, "videos", "video_id", video.Id.Hex);
            UpdateRow(c, t, "videos", ["video_id"], new Cols { ["video_id"] = video.Id.Hex, ["original_path"] = newPath });
            Audit(c, t, actor, "RelocateVideo", Guid.NewGuid(), null, video.Id.Hex, before, Snapshot(c, t, "videos", "video_id", video.Id.Hex));
            return ReadVideo(c, t, video.Id)!;
        });
    }
}

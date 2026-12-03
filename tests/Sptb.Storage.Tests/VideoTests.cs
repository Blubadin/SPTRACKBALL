using Sptb.Domain;
using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T31: listing the bound videos and moving the path of a bound video (the project file is the truth about which videos it has and where they were last found).</summary>
public sealed class VideoTests
{
    private static readonly VideoId Other = VideoId.Parse(new string('c', 64));

    [Fact]
    public void ListVideos_is_empty_for_a_new_project_and_lists_every_bound_video_in_a_stable_order()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        Assert.Empty(store.ListVideos());

        store.BindVideo(Kit.Verified(id: Other), @"C:\video\second.mp4", Kit.Actor);
        store.BindVideo(Kit.Verified(), @"C:\video\first.mp4", Kit.Actor);
        store.BindVideo(Kit.Verified(), @"C:\video\elsewhere.mp4", Kit.Actor); // same id again: no-op, not a third row

        var videos = store.ListVideos();
        Assert.Equal(2, videos.Count);
        Assert.Equal(new[] { Kit.VideoId.Hex, Other.Hex }.Order(StringComparer.Ordinal).ToList(), videos.Select(v => v.Id.Hex).ToList()); // ordered by id
        Assert.Equal(@"C:\video\first.mp4", videos.Single(v => v.Id == Kit.VideoId).OriginalPath);
        Assert.Equal(store.GetVideo(Other), videos.Single(v => v.Id == Other));
    }

    [Fact]
    public void ListVideos_survives_a_reopen()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        using (var store = ProjectStore.Create(path))
        {
            store.BindVideo(Kit.Verified(), @"C:\video\match.mp4", Kit.Actor);
        }

        using var again = ProjectStore.Open(path);
        var video = Assert.Single(again.ListVideos());
        Assert.Equal(Kit.VideoId, video.Id);
        Assert.Equal(@"C:\video\match.mp4", video.OriginalPath);
        Assert.Equal(Kit.FrameCount, video.FrameCount);
    }

    [Fact]
    public void RelocateVideo_changes_only_the_path_keeps_it_after_a_reopen_and_writes_an_audit_row()
    {
        using var temp = new TempFolder();
        var path = temp.File("p.sptb");
        Video before;
        using (var store = ProjectStore.Create(path))
        {
            before = store.BindVideo(Kit.Verified(), @"C:\video\match.mp4", Kit.Actor);
            var audits = store.ListAudit().Count;

            var moved = store.RelocateVideo(Kit.Verified(), @"D:\moved\match-renamed.mp4", Kit.Actor);

            Assert.Equal(@"D:\moved\match-renamed.mp4", moved.OriginalPath);
            Assert.Equal(before with { OriginalPath = @"D:\moved\match-renamed.mp4" }, moved); // nothing else changed
            Assert.Equal(moved, store.GetVideo(Kit.VideoId));
            var audit = store.ListAudit();
            Assert.Equal(audits + 1, audit.Count);
            var row = audit[^1];
            Assert.Equal("RelocateVideo", row.Command);
            Assert.Equal(Kit.Actor, row.Actor);
            Assert.Equal(Kit.VideoId.Hex, row.EntityId);
            Assert.Equal(@"C:\video\match.mp4", System.Text.Json.JsonDocument.Parse(row.Before!).RootElement.GetProperty("original_path").GetString());
            Assert.Equal(@"D:\moved\match-renamed.mp4", System.Text.Json.JsonDocument.Parse(row.After!).RootElement.GetProperty("original_path").GetString());
            Assert.True(store.CheckIntegrity().IsOk);
        }

        using var again = ProjectStore.Open(path);
        Assert.Equal(@"D:\moved\match-renamed.mp4", Assert.Single(again.ListVideos()).OriginalPath);
    }

    [Fact]
    public void RelocateVideo_to_the_same_path_changes_and_audits_nothing()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.BindVideo(Kit.Verified(), @"C:\video\match.mp4", Kit.Actor);
        var audits = store.ListAudit().Count;
        store.RelocateVideo(Kit.Verified(), @"C:\video\match.mp4", Kit.Actor);
        Assert.Equal(audits, store.ListAudit().Count);
    }

    [Fact]
    public void RelocateVideo_of_a_video_that_is_not_bound_is_refused_with_its_own_code_and_changes_nothing()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.BindVideo(Kit.Verified(), @"C:\video\match.mp4", Kit.Actor);
        var audits = store.ListAudit().Count;

        var error = Assert.Throws<StorageException>(() => store.RelocateVideo(Kit.Verified(id: Other), @"D:\other.mp4", Kit.Actor));

        Assert.Equal(StorageErrorCodes.RelocateUnboundVideo, error.Code);
        Assert.NotNull(StorageErrorText.English(error.Code));
        Assert.NotNull(StorageErrorText.Thai(error.Code));
        Assert.Null(store.GetVideo(Other));
        Assert.Equal(@"C:\video\match.mp4", Assert.Single(store.ListVideos()).OriginalPath);
        Assert.Equal(audits, store.ListAudit().Count);
    }

    [Fact]
    public void RelocateVideo_with_the_same_id_but_a_different_frame_index_is_refused()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.BindVideo(Kit.Verified(), @"C:\video\match.mp4", Kit.Actor);

        var error = Assert.Throws<StorageException>(() => store.RelocateVideo(Kit.Verified(ptsSha: new string('2', 64)), @"D:\x.mp4", Kit.Actor));

        Assert.Equal(StorageErrorCodes.VideoMismatch, error.Code);
        Assert.Equal(@"C:\video\match.mp4", store.GetVideo(Kit.VideoId)!.OriginalPath);
    }

    [Fact]
    public void RelocateVideo_needs_a_path_and_an_actor()
    {
        using var temp = new TempFolder();
        using var store = ProjectStore.Create(temp.File("p.sptb"));
        store.BindVideo(Kit.Verified(), @"C:\video\match.mp4", Kit.Actor);
        Assert.ThrowsAny<ArgumentException>(() => store.RelocateVideo(Kit.Verified(), " ", Kit.Actor));
        Assert.ThrowsAny<ArgumentException>(() => store.RelocateVideo(Kit.Verified(), @"D:\x.mp4", " "));
        Assert.Throws<ArgumentNullException>(() => store.RelocateVideo(null!, @"D:\x.mp4", Kit.Actor));
    }
}

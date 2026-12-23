using Xunit;

namespace Sptb.Storage.Tests;

/// <summary>T19b: the one-connection window read gives the same rows as the range reads it replaces.</summary>
public sealed class EventWindowsTests
{
    [Fact]
    public async Task The_window_read_equals_the_range_reads()
    {
        using var rig = await EventLocationRig.CreateAsync();
        (long, long)[] windows = [(0, 3), (50, 50), (190, 260)];
        var tracks = rig.Store.ListTracks(Kit.VideoId).Select(t => t.Id).ToList();

        var (ball, points) = rig.Store.ReadEventWindows(Kit.VideoId, tracks, windows);

        var expected = windows.SelectMany(w => rig.Store.ListTrackPointsInRange(Kit.VideoId, w.Item1, w.Item2)).OrderBy(p => p.TrackId).ThenBy(p => p.Frame);
        Assert.Equal(expected, points.OrderBy(p => p.TrackId).ThenBy(p => p.Frame));
        Assert.Equal(windows.SelectMany(w => rig.Store.ListBallPointsInRange(Kit.VideoId, w.Item1, w.Item2)), ball);
        Assert.Equal((0, 0), (rig.Store.ReadEventWindows(Kit.VideoId, tracks, []).Ball.Count, rig.Store.ReadEventWindows(Kit.VideoId, [], windows).Points.Count));
    }
}

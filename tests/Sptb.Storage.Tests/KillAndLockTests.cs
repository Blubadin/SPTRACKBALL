using Xunit;
using Xunit.Abstractions;

namespace Sptb.Storage.Tests;

/// <summary>
/// T06 acceptance 2 (a child process writing events is killed mid-way 20 times; every committed event survives, integrity_check passes) and
/// acceptance 5 (a second process opening the same project gets a clear ST-LOCKED, the file is not damaged). The kill is TerminateProcess from outside;
/// a real power cut is NOT RUN (it cannot be produced in a unit test).
/// </summary>
public sealed class KillAndLockTests(ITestOutputHelper output)
{
    private const int Seed = 20261202;
    private const int Rounds = 20;

    private static string SeededProject(TempFolder temp)
    {
        var path = temp.File("kill.sptb");
        using var store = ProjectStore.Create(path);
        Kit.Seed(store);
        return path;
    }

    [Fact]
    public void Twenty_random_kills_lose_no_acknowledged_event_and_leave_a_sound_file()
    {
        using var temp = new TempFolder();
        var path = SeededProject(temp);
        var random = new Random(Seed);
        var acknowledged = new HashSet<Guid>();
        var totalAcks = 0;
        var roundsWithAcks = 0;
        for (var round = 0; round < Rounds; round++)
        {
            int before;
            using (var store = ProjectStore.Open(path)) before = store.ListEvents(Kit.MatchId, includeDeleted: true).Count;

            using var child = HelperProcess.Start(out var ready, "events", path, "100000");
            Assert.StartsWith("READY", ready, StringComparison.Ordinal);
            var delay = TimeSpan.FromMilliseconds(random.Next(5, 300));
            child.RunThenKill(delay);
            foreach (var id in child.Acks) acknowledged.Add(id);
            totalAcks += child.Acks.Count;
            if (child.Acks.Count > 0) roundsWithAcks++;

            using var reopened = ProjectStore.Open(path);
            var stored = reopened.ListEvents(Kit.MatchId, includeDeleted: true).Select(e => e.Id).ToHashSet();
            var missing = acknowledged.Where(id => !stored.Contains(id)).ToList();
            Assert.True(missing.Count == 0, $"round {round}: {missing.Count} acknowledged events lost");
            // At most one event can be committed without its ACK having been printed (killed between COMMIT and the print).
            Assert.InRange(stored.Count - before - child.Acks.Count, 0, 1);
            var report = reopened.CheckIntegrity();
            Assert.True(report.IsOk, $"round {round}: integrity_check failed: {string.Join("; ", report.Problems)}");
            output.WriteLine($"round {round}: killed after {delay.TotalMilliseconds:0} ms, acks {child.Acks.Count}, stored {stored.Count}");
        }

        output.WriteLine($"total acknowledged {totalAcks}, rounds with acks {roundsWithAcks}/{Rounds}");
        Assert.Equal(Rounds, roundsWithAcks); // every round was killed while it was writing
    }

    [Fact]
    public void Killed_at_the_pre_commit_gate_the_event_is_not_saved()
    {
        using var temp = new TempFolder();
        var path = SeededProject(temp);
        using var child = HelperProcess.Start(out var ready, "gate", path, "pre");
        Assert.StartsWith("READY", ready, StringComparison.Ordinal);
        var gated = child.WaitForGate();
        child.Kill();

        using var store = ProjectStore.Open(path);
        Assert.Equal(3, child.Acks.Count);
        Assert.Null(store.GetEvent(gated));
        Assert.All(child.Acks, id => Assert.NotNull(store.GetEvent(id)));
        Assert.True(store.CheckIntegrity().IsOk);
    }

    [Fact]
    public void Killed_at_the_post_commit_gate_the_event_is_saved_though_never_acknowledged()
    {
        using var temp = new TempFolder();
        var path = SeededProject(temp);
        using var child = HelperProcess.Start(out var ready, "gate", path, "post");
        Assert.StartsWith("READY", ready, StringComparison.Ordinal);
        var gated = child.WaitForGate();
        child.Kill();

        using var store = ProjectStore.Open(path);
        Assert.DoesNotContain(gated, child.Acks);
        Assert.NotNull(store.GetEvent(gated));
        Assert.True(store.CheckIntegrity().IsOk);
    }

    [Fact]
    public void A_second_process_gets_ST_LOCKED_and_the_file_stays_sound()
    {
        using var temp = new TempFolder();
        var path = SeededProject(temp);
        using var holder = HelperProcess.Start(out var ready, "hold", path);
        Assert.StartsWith("READY", ready, StringComparison.Ordinal);

        var error = Assert.Throws<StorageException>(() => ProjectStore.Open(path));
        Assert.Equal(StorageErrorCodes.Locked, error.Code);
        Assert.Contains("another SPTRACKBALL process", error.Message, StringComparison.Ordinal);
        Assert.NotNull(StorageErrorText.Thai(error.Code));
        Assert.NotNull(StorageErrorText.English(error.Code));

        // The other direction: the helper as second opener reports the same code.
        using (var second = HelperProcess.Start(out var secondLine, "hold", path))
        {
            Assert.Equal("FAILED " + StorageErrorCodes.Locked, secondLine);
            Assert.True(second.WaitForExit());
        }

        holder.Send("CLOSE");
        Assert.True(holder.WaitForExit());
        using var store = ProjectStore.Open(path);
        Assert.True(store.CheckIntegrity().IsOk);
        Assert.NotNull(store.GetMatch(Kit.MatchId));
    }

    [Fact]
    public void A_killed_holder_releases_the_lock()
    {
        using var temp = new TempFolder();
        var path = SeededProject(temp);
        using var holder = HelperProcess.Start(out var ready, "hold", path);
        Assert.StartsWith("READY", ready, StringComparison.Ordinal);
        holder.Kill();
        using var store = ProjectStore.Open(path);
        Assert.True(store.CheckIntegrity().IsOk);
    }

    [Fact]
    public void A_second_store_in_the_same_process_gets_ST_LOCKED()
    {
        using var temp = new TempFolder();
        var path = SeededProject(temp);
        using var first = ProjectStore.Open(path);
        Assert.Equal(StorageErrorCodes.Locked, Assert.Throws<StorageException>(() => ProjectStore.Open(path)).Code);
    }
}

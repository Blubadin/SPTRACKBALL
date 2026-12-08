using Sptb.Desktop.Input;
using Sptb.Input;
using Xunit;

namespace Sptb.Desktop.Tests;

public sealed class KeyBindingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t08-kb-" + Guid.NewGuid().ToString("N"));

    public KeyBindingsStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Saved_rebinds_and_unbound_commands_round_trip_atomically()
    {
        var path = Path.Combine(_dir, "keybindings.json");
        var store = new KeyBindingsStore(path);

        var source = CommandRegistry.CreateDefault();
        Assert.Equal(RebindStatus.Applied, source.TryRebindKey("team.a", 0, new KeyChord(VirtualKey.F5)).Status);
        var clash = source.TryRebindKey("team.b", 0, new KeyChord(VirtualKey.D1));
        Assert.Equal(RebindStatus.Applied, source.Resolve(clash, RebindChoice.Replace).Status);
        store.Save(source);

        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        var reloaded = CommandRegistry.CreateDefault();
        store.LoadInto(reloaded);
        Assert.Equal(["F5"], reloaded.KeysOf("team.a").Select(k => k.Label));
        Assert.Equal(["1"], reloaded.KeysOf("team.b").Select(k => k.Label));
        Assert.Empty(reloaded.KeysOf("event.01"));
    }

    [Fact]
    public void Missing_or_corrupt_file_leaves_defaults_intact()
    {
        var path = Path.Combine(_dir, "broken.json");
        var store = new KeyBindingsStore(path);

        var r1 = CommandRegistry.CreateDefault();
        store.LoadInto(r1);
        Assert.Equal(["Q"], r1.KeysOf("team.a").Select(k => k.Label));

        File.WriteAllText(path, "{ not valid json");
        var r2 = CommandRegistry.CreateDefault();
        store.LoadInto(r2);
        Assert.Equal(["Q"], r2.KeysOf("team.a").Select(k => k.Label));
    }
}

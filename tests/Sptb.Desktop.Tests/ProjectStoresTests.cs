using Sptb.Desktop.Project;
using Sptb.Storage.Sqlite;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T31: the recent-project list, the per-computer video index and the folder suggestion.</summary>
public sealed class ProjectStoresTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t31-" + Guid.NewGuid().ToString("N"));

    public ProjectStoresTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // OS temp cleanup removes the rest.
        }
    }

    private string Abs(string name) => Path.Combine(_dir, name);

    [Fact]
    public void The_recent_list_is_most_recent_first_without_duplicates_and_keeps_ten()
    {
        var store = new RecentProjectsStore(Abs("recent.json"));
        Assert.Empty(store.Load());
        store.Add(Abs("a.sptb"));
        store.Add(Abs("b.sptb"));
        store.Add(Abs("A.SPTB")); // the same file with another spelling moves to the top, not a second entry
        Assert.Equal([Abs("A.SPTB"), Abs("b.sptb")], store.Load());

        for (var i = 0; i < 15; i++)
        {
            store.Add(Abs($"p{i}.sptb"));
        }

        var all = store.Load();
        Assert.Equal(RecentProjectsStore.MaxEntries, all.Count);
        Assert.Equal(Abs("p14.sptb"), all[0]);
        Assert.Equal(Abs("p5.sptb"), all[^1]);
    }

    [Fact]
    public void The_recent_list_survives_a_new_instance_and_remove_works()
    {
        new RecentProjectsStore(Abs("recent.json")).Add(Abs("a.sptb"));
        var again = new RecentProjectsStore(Abs("recent.json"));
        Assert.Equal([Abs("a.sptb")], again.Load());
        again.Remove(Abs("A.sptb"));
        Assert.Empty(again.Load());
    }

    [Fact]
    public void The_recent_file_is_written_whole_and_leaves_no_temporary_file()
    {
        var file = Abs("sub" + Path.DirectorySeparatorChar + "recent.json"); // the folder does not exist yet
        var store = new RecentProjectsStore(file);
        for (var i = 0; i < 5; i++)
        {
            store.Add(Abs($"p{i}.sptb"));
        }

        Assert.Equal(["recent.json"], Directory.GetFiles(Path.GetDirectoryName(file)!).Select(Path.GetFileName));
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)); // valid JSON
        Assert.Equal(5, json.RootElement.GetProperty("Projects").GetArrayLength());
    }

    [Fact]
    public void Null_entries_in_the_recent_file_are_skipped_not_a_crash()
    {
        File.WriteAllText(Abs("recent.json"), "{\"Projects\":[null,{\"Path\":null},{\"Path\":" + System.Text.Json.JsonSerializer.Serialize(Abs("ok.sptb")) + "}]}");
        var store = new RecentProjectsStore(Abs("recent.json"));
        Assert.Equal([Abs("ok.sptb")], store.Load());

        File.WriteAllText(Abs("recent.json"), "{\"Projects\":[null,{\"Path\":null}]}");
        Assert.Empty(store.Load());
        store.Add(Abs("a.sptb")); // and it can be written again
        Assert.Equal([Abs("a.sptb")], store.Load());
    }

    [Fact]
    public void A_damaged_recent_file_is_an_empty_list_not_a_crash()
    {
        File.WriteAllText(Abs("recent.json"), "{ this is not json");
        var store = new RecentProjectsStore(Abs("recent.json"));
        Assert.Empty(store.Load());
        store.Add(Abs("a.sptb")); // and it can be written again
        Assert.Equal([Abs("a.sptb")], store.Load());
    }

    [Fact]
    public void The_default_recent_file_is_under_local_app_data()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(local, "SPTRACKBALL", "recent.json"), RecentProjectsStore.DefaultPath);
    }

    /// <summary>A machine whose OneDrive is <c>C:\Users\someone\OneDrive</c>; every other folder is local.</summary>
    private sealed class FakeMachine : IStorageLocationEnvironment
    {
        public string? GetEnvironmentVariable(string name) => name == "OneDrive" ? @"C:\Users\someone\OneDrive" : null;

        public DriveType? GetDriveType(string driveRoot) => DriveType.Fixed;

        public string? GetVolumeLabel(string driveRoot) => null;

        public bool TryGetAttributes(string path, out FileAttributes attributes)
        {
            attributes = FileAttributes.Directory;
            return Directory.Exists(path);
        }

        public bool TryGetReparseTag(string path, out uint reparseTag)
        {
            reparseTag = 0;
            return false;
        }
    }

    [Fact]
    public void The_suggested_folder_skips_a_documents_folder_that_lives_in_onedrive()
    {
        var local = Abs("Projects");
        var advisor = new ProjectFolderAdvisor(new FakeMachine(), [@"C:\Users\someone\OneDrive\Documents\SPTRACKBALL Projects", local]);
        Assert.Equal(local, advisor.SuggestFolder());
    }

    [Fact]
    public void The_suggested_folder_is_the_first_candidate_when_it_is_local_and_null_when_none_is()
    {
        var first = Abs("first");
        Assert.Equal(first, new ProjectFolderAdvisor(new FakeMachine(), [first, Abs("second")]).SuggestFolder());
        Assert.Null(new ProjectFolderAdvisor(new FakeMachine(), [@"C:\Users\someone\OneDrive\Projects"]).SuggestFolder());
    }

    [Fact]
    public void The_default_suggestion_on_this_machine_is_never_in_a_sync_folder_or_on_a_network()
    {
        var folder = ProjectFolderAdvisor.Default.SuggestFolder();
        Assert.NotNull(folder);
        Assert.True(Path.IsPathFullyQualified(folder));
        var kind = StorageLocationPolicy.Classify(Path.Combine(folder, "x.sptb"), SystemStorageLocationEnvironment.Instance).Kind;
        Assert.DoesNotContain(kind, new[] { StorageLocationKind.CloudSync, StorageLocationKind.Network });
        Assert.Contains("SPTRACKBALL", folder, StringComparison.OrdinalIgnoreCase);
    }
}

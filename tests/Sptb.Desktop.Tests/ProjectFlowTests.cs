using System.Reflection;
using System.Security.Cryptography;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Project;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Sptb.Storage.Sqlite;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// T31: create, open, close and remember projects; add a verified video; list the bound videos after reopening; find a moved video again. Storage is the real
/// <see cref="ProjectStore"/> on temporary files; only the whole-file check is replaced by one that hashes small test files the same way (SHA-256 of the bytes).
/// </summary>
public sealed class ProjectFlowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t31-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _open = [];

    public ProjectFlowTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        foreach (var item in _open)
        {
            item.Dispose();
        }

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

    private string Video(string name, string content)
    {
        var path = Abs(name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string IdOf(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>Builds the proof the way the real checker does, but from a small file: id = SHA-256 of the whole file (VerifiedVideo's constructor is internal to Sptb.Media).</summary>
    private static VerifiedVideo MakeVerified(string hex, bool constantFrameRate = true)
    {
        var ctor = typeof(VerifiedVideo).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Single(c => c.GetParameters().Length == 12);
        return (VerifiedVideo)ctor.Invoke(
        [
            VideoId.Parse(hex), 1280, 720, 1500L, new string('c', 64), 1, 30000, 30000, 1001, constantFrameRate, TimeSpan.FromSeconds(50).Ticks, Known.Of(1500L),
        ]);
    }

    private sealed class HashingVerifier : IVideoVerifier
    {
        public bool Cfr { get; set; } = true;

        public Exception? Fail { get; set; }

        public int Calls { get; private set; }

        public async Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            Calls++;
            progress?.Report(0.25);
            await Task.Yield();
            if (Fail is not null)
            {
                throw Fail;
            }

            await using var stream = File.OpenRead(path);
            var hex = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
            progress?.Report(1.0);
            return MakeVerified(hex, Cfr);
        }
    }

    private sealed class Pickers : IProjectFilePicker, IFilePicker
    {
        public Queue<string?> NewAnswers { get; } = new();

        public Queue<string?> OpenAnswers { get; } = new();

        public Queue<string?> VideoAnswers { get; } = new();

        public string? LastInitialFolder { get; private set; }

        public string? LastSuggestedName { get; private set; }

        public string? PickNewProjectPath(string title, string filter, string initialFolder, string suggestedFileName)
        {
            Assert.False(string.IsNullOrWhiteSpace(title));
            Assert.Contains('|', filter);
            LastInitialFolder = initialFolder;
            LastSuggestedName = suggestedFileName;
            return NewAnswers.Count > 0 ? NewAnswers.Dequeue() : null;
        }

        public string? PickOpenProjectPath(string title, string filter, string initialFolder)
        {
            Assert.False(string.IsNullOrWhiteSpace(title));
            Assert.Contains('|', filter);
            return OpenAnswers.Count > 0 ? OpenAnswers.Dequeue() : null;
        }

        public string? PickVideoFile(string title, string filter) => VideoAnswers.Count > 0 ? VideoAnswers.Dequeue() : null;
    }

    /// <summary>The real store, but it remembers whether Create/Open ran on the UI thread, and it can refuse like Storage does.</summary>
    private sealed class SpyOpener : IProjectStoreOpener
    {
        public List<bool> OnUiThread { get; } = [];

        public StorageException? Refuse { get; set; }

        public ProjectStore Create(string path)
        {
            OnUiThread.Add(Sta.Dispatcher.CheckAccess());
            return Refuse is { } r ? throw r : ProjectStore.Create(path);
        }

        public ProjectStore Open(string path)
        {
            OnUiThread.Add(Sta.Dispatcher.CheckAccess());
            return Refuse is { } r ? throw r : ProjectStore.Open(path);
        }
    }

    private sealed class Rig
    {
        public required ProjectViewModel Project { get; init; }

        public required Pickers Pick { get; init; }

        public required HashingVerifier Verifier { get; init; }

        public required SpyOpener Opener { get; init; }

        public required RecentProjectsStore Recents { get; init; }

        public required string SuggestedFolder { get; init; }

        public required FakeMachine Machine { get; init; }

        /// <summary>Name and thread (true = UI thread) of every Storage call the view model made.</summary>
        public required List<(string Call, bool OnUi)> StorageCalls { get; init; }
    }

    private Rig NewRig(RecentProjectsStore? recents = null, SpyOpener? opener = null, IVideoVerifier? verifier = null)
    {
        var suggested = Abs("suggested");
        var pickers = new Pickers();
        var hashing = verifier as HashingVerifier ?? new HashingVerifier();
        var spy = opener ?? new SpyOpener();
        var r = recents ?? new RecentProjectsStore(Abs("recent.json"));
        var machine = new FakeMachine();
        var project = new ProjectViewModel(spy, r, pickers, pickers, new ProjectFolderAdvisor(machine, [suggested]), verifier ?? hashing);
        var calls = new List<(string Call, bool OnUi)>();
        project.StorageCallObserver = call => calls.Add((call, Sta.Dispatcher.CheckAccess()));
        _open.Add(project);
        return new Rig { Project = project, Pick = pickers, Verifier = hashing, Opener = spy, Recents = r, SuggestedFolder = suggested, Machine = machine, StorageCalls = calls };
    }

    private sealed class FakeMachine : IStorageLocationEnvironment
    {
        /// <summary>Whether each question the folder policy asked ran on the UI thread.</summary>
        public List<bool> OnUiThread { get; } = [];

        public string? GetEnvironmentVariable(string name) => null;

        public DriveType? GetDriveType(string driveRoot)
        {
            OnUiThread.Add(Sta.Dispatcher.CheckAccess());
            return DriveType.Fixed;
        }

        public string? GetVolumeLabel(string driveRoot) => null;

        public bool TryGetAttributes(string path, out FileAttributes attributes)
        {
            OnUiThread.Add(Sta.Dispatcher.CheckAccess());
            attributes = FileAttributes.Directory;
            return Directory.Exists(path);
        }

        public bool TryGetReparseTag(string path, out uint reparseTag)
        {
            reparseTag = 0;
            return false;
        }
    }

    private static Task InEnglish(Func<Task> test) => Sta.RunAsync(async () =>
    {
        var before = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            await test();
        }
        finally
        {
            Loc.Instance.Language = before;
        }
    });

    // ------------------------------------------------------------------ create / open / close

    [Fact]
    public Task Creating_a_project_opens_it_and_remembers_it() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var path = Abs("Derby.sptb");
        await rig.Project.CreateAsync(path);

        Assert.True(rig.Project.IsOpen, rig.Project.ErrorText);
        Assert.False(rig.Project.HasError);
        Assert.Equal("Derby", rig.Project.ProjectName);
        Assert.Equal(path, rig.Project.ProjectPath);
        Assert.NotNull(rig.Project.Store);
        Assert.True(File.Exists(path));
        Assert.Equal([path], rig.Recents.Load());
        Assert.Single(rig.Project.Recent);
        Assert.Empty(rig.Project.Videos);
    });

    [Fact]
    public Task A_name_without_the_extension_gets_it() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        await rig.Project.CreateAsync(Abs("NoExtension"));
        Assert.True(rig.Project.IsOpen);
        Assert.Equal(Abs("NoExtension.sptb"), rig.Project.ProjectPath);
        Assert.True(File.Exists(Abs("NoExtension.sptb")));
    });

    [Fact]
    public Task The_new_project_dialog_starts_in_the_suggested_folder_and_cancelling_changes_nothing() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        await rig.Project.NewProjectAsync(); // the dialog answers null: cancelled
        Assert.False(rig.Project.IsOpen);
        Assert.False(rig.Project.HasError);
        Assert.Equal(rig.SuggestedFolder, rig.Pick.LastInitialFolder);
        Assert.False(string.IsNullOrWhiteSpace(rig.Pick.LastSuggestedName));

        Directory.CreateDirectory(rig.SuggestedFolder);
        rig.Pick.NewAnswers.Enqueue(Abs("FromDialog.sptb"));
        await rig.Project.NewProjectAsync();
        Assert.True(rig.Project.IsOpen);
        Assert.Equal("FromDialog", rig.Project.ProjectName);
    });

    [Fact]
    public Task Open_close_and_open_again_through_the_commands_and_the_recent_list() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var path = Abs("Cup.sptb");
        await rig.Project.CreateAsync(path);
        await rig.Project.CloseAsync();
        Assert.False(rig.Project.IsOpen);
        Assert.Null(rig.Project.Store);
        Assert.Null(rig.Project.ProjectName);
        Assert.Single(rig.Project.Recent); // closing keeps the recent entry

        await rig.Project.Recent[0].OpenCommand.ExecuteAsync();
        Assert.True(rig.Project.IsOpen, rig.Project.ErrorText);
        Assert.Equal("Cup", rig.Project.ProjectName);
        await rig.Project.CloseAsync();

        rig.Pick.OpenAnswers.Enqueue(path);
        await rig.Project.OpenProjectAsync();
        Assert.True(rig.Project.IsOpen);
        Assert.Single(rig.Recents.Load());
    });

    [Fact]
    public Task Opening_a_project_that_is_missing_says_so_and_drops_it_from_the_recent_list() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var path = Abs("Gone.sptb");
        await rig.Project.CreateAsync(path);
        await rig.Project.CloseAsync();
        File.Delete(path);

        await rig.Project.OpenAsync(path);

        Assert.False(rig.Project.IsOpen);
        Assert.True(rig.Project.HasError);
        Assert.False(string.IsNullOrWhiteSpace(rig.Project.ErrorText));
        Assert.Empty(rig.Recents.Load());
        Assert.Empty(rig.Project.Recent);
    });

    [Fact]
    public Task Storage_calls_for_create_and_open_run_off_the_ui_thread() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        await rig.Project.CreateAsync(Abs("Thread.sptb"));
        await rig.Project.CloseAsync();
        await rig.Project.OpenAsync(Abs("Thread.sptb"));
        Assert.Equal(2, rig.Opener.OnUiThread.Count);
        Assert.All(rig.Opener.OnUiThread, onUi => Assert.False(onUi, "Storage ran on the UI thread"));
    });

    [Fact]
    public Task Every_storage_call_of_the_view_model_runs_off_the_ui_thread() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var video = Video("a.mp4", "thread test video");
        await rig.Project.CreateAsync(Abs("T.sptb"));
        await rig.Project.AddVideoAsync(video, shownVideoId: null);
        var moved = Abs("moved.mp4");
        File.Copy(video, moved);
        await rig.Project.RelocateAsync(Assert.Single(rig.Project.Videos), moved);
        await rig.Project.CloseAsync();
        await rig.Project.OpenAsync(Abs("T.sptb"));

        var names = rig.StorageCalls.Select(c => c.Call).ToHashSet();
        Assert.Superset(new HashSet<string> { "Create", "Open", "Bind", "Relocate", "ListVideos", "Dispose" }, names);
        Assert.All(rig.StorageCalls, c => Assert.False(c.OnUi, $"{c.Call} ran on the UI thread"));
    });

    [Fact]
    public Task The_folder_suggestion_runs_off_the_ui_thread_in_every_place_it_is_used() => Sta.RunAsync(async () =>
    {
        var rig = NewRig(opener: new SpyOpener { Refuse = new StorageException(StorageErrorCodes.SyncFolder, "cloud sync") });
        await rig.Project.NewProjectAsync(); // the dialog start folder
        Assert.NotEmpty(rig.Machine.OnUiThread);
        Assert.All(rig.Machine.OnUiThread, onUi => Assert.False(onUi, "the folder policy ran on the UI thread (new project dialog)"));
        rig.Machine.OnUiThread.Clear();

        await rig.Project.OpenProjectAsync(); // the open dialog start folder (no project open yet)
        Assert.NotEmpty(rig.Machine.OnUiThread);
        Assert.All(rig.Machine.OnUiThread, onUi => Assert.False(onUi, "the folder policy ran on the UI thread (open dialog)"));
        rig.Machine.OnUiThread.Clear();

        await rig.Project.CreateAsync(@"C:\Users\someone\OneDrive\x\Final.sptb"); // the refused place: the offered folder
        Assert.True(rig.Project.HasSuggestion);
        Assert.NotEmpty(rig.Machine.OnUiThread);
        Assert.All(rig.Machine.OnUiThread, onUi => Assert.False(onUi, "the folder policy ran on the UI thread (offered folder)"));
    });

    /// <summary>Holds Create until the test lets it go (so the view model can be disposed in the middle of an open).</summary>
    private sealed class GateOpener : IProjectStoreOpener
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ProjectStore Create(string path)
        {
            Entered.SetResult();
            Release.Task.Wait();
            return ProjectStore.Create(path);
        }

        public ProjectStore Open(string path) => ProjectStore.Open(path);
    }

    [Fact]
    public Task A_project_that_finishes_opening_after_the_view_model_was_disposed_is_closed() => Sta.RunAsync(async () =>
    {
        var gate = new GateOpener();
        var pickers = new Pickers();
        var project = new ProjectViewModel(gate, new RecentProjectsStore(Abs("recent.json")), pickers, pickers, new ProjectFolderAdvisor(new FakeMachine(), [Abs("suggested")]), new HashingVerifier());
        var opening = project.CreateAsync(Abs("Late.sptb"));
        await gate.Entered.Task;

        project.Dispose(); // the app is closing while the project is still being opened
        gate.Release.SetResult();
        await opening;

        Assert.False(project.IsOpen);
        Assert.Null(project.Store);
        using var again = ProjectStore.Open(Abs("Late.sptb")); // not left locked by the abandoned open
        Assert.NotNull(again);
    });

    [Fact]
    public Task Opening_another_project_closes_the_first_and_a_failed_open_keeps_it() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        await rig.Project.CreateAsync(Abs("One.sptb"));
        await rig.Project.CreateAsync(Abs("Two.sptb"));
        Assert.Equal("Two", rig.Project.ProjectName);
        // One's lock was released when Two replaced it: it can be opened again.
        await rig.Project.OpenAsync(Abs("One.sptb"));
        Assert.Equal("One", rig.Project.ProjectName);

        File.WriteAllText(Abs("Bad.sptb"), "this is not a project");
        await rig.Project.OpenAsync(Abs("Bad.sptb"));
        Assert.True(rig.Project.HasError);
        Assert.Equal("One", rig.Project.ProjectName); // the open project stays
        Assert.True(rig.Project.IsOpen);
    });

    [Fact]
    public Task A_project_open_in_another_window_gives_the_thai_and_english_message() => InEnglish(() => Sta.RunAsync(async () =>
    {
        var first = NewRig();
        var second = NewRig(recents: new RecentProjectsStore(Abs("recent2.json")));
        var path = Abs("Shared.sptb");
        await first.Project.CreateAsync(path);

        await second.Project.OpenAsync(path);

        Assert.False(second.Project.IsOpen);
        Assert.True(second.Project.HasError);
        Assert.Equal(StorageErrorText.English(StorageErrorCodes.Locked), second.Project.ErrorText);
        Loc.Instance.Language = AppLanguage.Thai;
        Assert.Equal(StorageErrorText.Thai(StorageErrorCodes.Locked), second.Project.ErrorText);
        Assert.True(first.Project.IsOpen);
    }));

    // ------------------------------------------------------------------ OneDrive / network

    [Fact]
    public Task A_project_in_onedrive_is_refused_with_thai_and_english_text_and_a_folder_outside_is_offered() => InEnglish(() => Sta.RunAsync(async () =>
    {
        var rig = NewRig(opener: new SpyOpener { Refuse = new StorageException(StorageErrorCodes.SyncFolder, "cloud sync") });
        await rig.Project.CreateAsync(@"C:\Users\someone\OneDrive\Documents\Final.sptb");

        Assert.False(rig.Project.IsOpen);
        Assert.True(rig.Project.HasError);
        Assert.Equal(StorageErrorText.English(StorageErrorCodes.SyncFolder), rig.Project.ErrorText);
        Assert.Contains("OneDrive", rig.Project.ErrorText, StringComparison.Ordinal);
        Loc.Instance.Language = AppLanguage.Thai;
        Assert.Equal(StorageErrorText.Thai(StorageErrorCodes.SyncFolder), rig.Project.ErrorText);
        Assert.Contains("OneDrive", rig.Project.ErrorText, StringComparison.Ordinal);

        Assert.True(rig.Project.HasSuggestion);
        Assert.Equal(rig.SuggestedFolder, rig.Project.SuggestedFolder);
        Assert.Contains(rig.SuggestedFolder, rig.Project.SuggestionText, StringComparison.Ordinal);
        Assert.Empty(rig.Recents.Load());
    }));

    [Fact]
    public Task The_offered_folder_is_created_and_the_project_is_made_there() => Sta.RunAsync(async () =>
    {
        var rig = NewRig(opener: new SpyOpener { Refuse = new StorageException(StorageErrorCodes.SyncFolder, "cloud sync") });
        await rig.Project.CreateAsync(@"C:\Users\someone\OneDrive\Documents\Final.sptb");
        Assert.False(Directory.Exists(rig.SuggestedFolder)); // offered, not created yet

        rig.Opener.Refuse = null;
        await rig.Project.UseSuggestedFolderAsync();

        Assert.True(rig.Project.IsOpen, rig.Project.ErrorText);
        Assert.Equal(Path.Combine(rig.SuggestedFolder, "Final.sptb"), rig.Project.ProjectPath);
        Assert.True(File.Exists(rig.Project.ProjectPath));
        Assert.False(rig.Project.HasError);
        Assert.False(rig.Project.HasSuggestion);
    });

    [Fact]
    public Task A_network_drive_gets_its_own_thai_and_english_text() => InEnglish(() => Sta.RunAsync(async () =>
    {
        var rig = NewRig(opener: new SpyOpener { Refuse = new StorageException(StorageErrorCodes.NetworkPath, "network") });
        await rig.Project.CreateAsync(@"\\server\share\Match.sptb");
        Assert.Equal(StorageErrorText.English(StorageErrorCodes.NetworkPath), rig.Project.ErrorText);
        Loc.Instance.Language = AppLanguage.Thai;
        Assert.Equal(StorageErrorText.Thai(StorageErrorCodes.NetworkPath), rig.Project.ErrorText);
        Assert.True(rig.Project.HasSuggestion);
    }));

    [Fact]
    public Task The_real_store_refuses_the_real_onedrive_folder_of_this_machine() => Sta.RunAsync(async () =>
    {
        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (string.IsNullOrWhiteSpace(oneDrive) || !Directory.Exists(oneDrive))
        {
            return; // a machine without OneDrive: the fake-store tests above cover the message; this one needs the real folder
        }

        var rig = NewRig(opener: new SpyOpener()); // the real ProjectStore, no fake
        var path = Path.Combine(oneDrive, $"sptb-t31-{Guid.NewGuid():N}.sptb");
        await rig.Project.CreateAsync(path);

        Assert.False(rig.Project.IsOpen);
        Assert.True(rig.Project.HasError);
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".lock"));
    });

    [Fact]
    public Task The_resource_text_of_the_storage_refusals_is_the_text_storage_ships() => InEnglish(() =>
    {
        foreach (var code in new[] { StorageErrorCodes.SyncFolder, StorageErrorCodes.NetworkPath, StorageErrorCodes.Locked })
        {
            var key = ProjectViewModel.ErrorKeyFor(code);
            Assert.NotNull(key);
            Loc.Instance.Language = AppLanguage.English;
            Assert.Equal(StorageErrorText.English(code), Loc.Instance[key]);
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Equal(StorageErrorText.Thai(code), Loc.Instance[key]);
        }

        return Task.CompletedTask;
    });

    // ------------------------------------------------------------------ videos

    [Fact]
    public Task Adding_a_video_binds_it_with_the_whole_file_id_and_lists_it() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var video = Video("a.mp4", "pretend this is a match video");
        await rig.Project.CreateAsync(Abs("M.sptb"));

        await rig.Project.AddVideoAsync(video, shownVideoId: IdOf(video));

        Assert.False(rig.Project.HasError, rig.Project.ErrorText + " / " + rig.Project.ErrorDetail);
        Assert.Equal(1, rig.Verifier.Calls);
        var row = Assert.Single(rig.Project.Videos);
        Assert.Equal(IdOf(video), row.VideoIdText);
        Assert.Equal(video, row.PathText);
        Assert.True(row.FileFound);
        Assert.False(row.HasVfrWarning);
        var bound = rig.Project.Store!.GetVideo(VideoId.Parse(IdOf(video)));
        Assert.NotNull(bound);
        Assert.Equal(video, bound.OriginalPath);
        Assert.Equal(1500, bound.FrameCount);
        Assert.True(rig.Project.IsVideoBound(IdOf(video)));

        // Adding the same video again is not a second row.
        await rig.Project.AddVideoAsync(video, shownVideoId: null);
        Assert.Single(rig.Project.Videos);
    });

    [Fact]
    public Task A_variable_frame_rate_video_is_added_with_a_warning_that_cv_will_not_take_it() => InEnglish(() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        rig.Verifier.Cfr = false;
        var video = Video("vfr.mp4", "variable frame rate video");
        await rig.Project.CreateAsync(Abs("V.sptb"));

        await rig.Project.AddVideoAsync(video, shownVideoId: null);

        var row = Assert.Single(rig.Project.Videos); // it can be tagged: it is bound
        Assert.True(row.HasVfrWarning);
        Assert.True(rig.Project.HasVfrWarning);
        Assert.Contains("CV", row.VfrWarningText, StringComparison.Ordinal);
        var english = row.VfrWarningText;
        Loc.Instance.Language = AppLanguage.Thai;
        Assert.NotEqual(english, row.VfrWarningText);
        Assert.Contains("CV", row.VfrWarningText, StringComparison.Ordinal);
        Assert.False(rig.Project.Store!.GetVideo(VideoId.Parse(IdOf(video)))!.IsConstantFrameRate);
    }));

    [Fact]
    public Task A_file_that_changed_since_it_was_shown_is_not_bound() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var video = Video("a.mp4", "first content");
        await rig.Project.CreateAsync(Abs("M.sptb"));

        await rig.Project.AddVideoAsync(video, shownVideoId: new string('9', 64)); // the page showed another id than the whole-file check found

        Assert.True(rig.Project.HasError);
        Assert.Empty(rig.Project.Videos);
        Assert.Null(rig.Project.Store!.GetVideo(VideoId.Parse(IdOf(video))));
    });

    [Fact]
    public Task A_failed_whole_file_check_binds_nothing_and_shows_the_error() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        rig.Verifier.Fail = new VideoIdMismatchException(new string('1', 64), new string('2', 64));
        var video = Video("a.mp4", "content");
        await rig.Project.CreateAsync(Abs("M.sptb"));

        await rig.Project.AddVideoAsync(video, shownVideoId: null);

        Assert.True(rig.Project.HasError);
        Assert.False(string.IsNullOrWhiteSpace(rig.Project.ErrorText));
        Assert.Empty(rig.Project.Videos);
        Assert.Null(rig.Project.Store!.GetVideo(VideoId.Parse(IdOf(video))));
        Assert.False(rig.Project.IsBusy);
    });

    [Fact]
    public Task Adding_a_video_without_a_project_does_nothing() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var video = Video("a.mp4", "content");
        await rig.Project.AddVideoAsync(video, shownVideoId: null);
        Assert.Equal(0, rig.Verifier.Calls);
        Assert.False(rig.Project.CanAddVideo);
    });

    private sealed class WaitingVerifier : IVideoVerifier
    {
        public async Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            progress?.Report(0.1);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }

    [Fact]
    public Task Cancelling_the_check_stops_it_and_binds_nothing() => Sta.RunAsync(async () =>
    {
        var rig = NewRig(verifier: new WaitingVerifier());
        var video = Video("a.mp4", "content");
        await rig.Project.CreateAsync(Abs("M.sptb"));

        var adding = rig.Project.AddVideoAsync(video, shownVideoId: null);
        Assert.True(rig.Project.IsBusy);
        rig.Project.CancelCommand.Execute(null);
        await adding;

        Assert.False(rig.Project.IsBusy);
        Assert.False(rig.Project.HasError); // a cancel is not a failure
        Assert.Empty(rig.Project.Videos);
    });

    private sealed class GatedVerifier : IVideoVerifier
    {
        public TaskCompletionSource FirstReported { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource SecondReported { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ContinueToSecond { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            progress?.Report(0.2);
            FirstReported.SetResult();
            await ContinueToSecond.Task;
            progress?.Report(0.75);
            SecondReported.SetResult();
            await Finish.Task;
            progress?.Report(1.0);
            return MakeVerified(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))));
        }
    }

    [Fact]
    public Task The_progress_of_the_check_is_one_bar_and_the_text_names_the_step() => InEnglish(() => Sta.RunAsync(async () =>
    {
        var gate = new GatedVerifier();
        var rig = NewRig(verifier: gate);
        var video = Video("a.mp4", "content");
        await rig.Project.CreateAsync(Abs("M.sptb"));

        var adding = rig.Project.AddVideoAsync(video, shownVideoId: null);
        await gate.FirstReported.Task;
        await Sta.DrainAsync();
        Assert.True(rig.Project.IsBusy);
        Assert.False(rig.Project.IsProgressUnknown);
        Assert.Equal(20, rig.Project.ProgressValue); // the bar is 0.2 full: the first half is hashing the whole file
        var hashing = rig.Project.ProgressText;
        Assert.Contains("40", hashing, StringComparison.Ordinal); // 0.2 of the bar = 40% of the hashing step

        gate.ContinueToSecond.SetResult();
        await gate.SecondReported.Task;
        await Sta.DrainAsync();
        var counting = rig.Project.ProgressText;
        Assert.NotEqual(hashing, counting); // the second half is counting frames
        Assert.Contains("50", counting, StringComparison.Ordinal); // 0.75 of the bar = 50% of the counting step

        gate.Finish.SetResult();
        await adding;
        await Sta.DrainAsync();
        Assert.False(rig.Project.IsBusy);
        Assert.Equal(string.Empty, rig.Project.ProgressText);
    }));

    // ------------------------------------------------------------------ reopen

    [Fact]
    public Task A_reopened_project_lists_its_videos_with_the_same_ids() => Sta.RunAsync(async () =>
    {
        var video = Video("a.mp4", "match video one");
        var second = Video("b.mp4", "match video two");
        var firstRun = NewRig();
        await firstRun.Project.CreateAsync(Abs("M.sptb"));
        await firstRun.Project.AddVideoAsync(video, shownVideoId: null);
        await firstRun.Project.AddVideoAsync(second, shownVideoId: null);
        await firstRun.Project.CloseAsync();
        firstRun.Project.Dispose();

        // "Restart": a new view model and new stores over the same files.
        var secondRun = NewRig(new RecentProjectsStore(Abs("recent.json")));
        Assert.Single(secondRun.Project.Recent);
        await secondRun.Project.Recent[0].OpenCommand.ExecuteAsync();

        Assert.True(secondRun.Project.IsOpen, secondRun.Project.ErrorText);
        Assert.Equal(2, secondRun.Project.Videos.Count);
        Assert.Equal(
            new[] { IdOf(video), IdOf(second) }.Order(StringComparer.Ordinal).ToList(),
            secondRun.Project.Videos.Select(v => v.VideoIdText).Order(StringComparer.Ordinal).ToList());
        Assert.All(secondRun.Project.Videos, v => Assert.True(v.FileFound));
        Assert.Equal(video, secondRun.Project.Videos.Single(v => v.VideoIdText == IdOf(video)).PathText);
    });

    [Fact]
    public Task The_videos_come_from_the_project_file_alone_with_no_local_memory_of_them() => Sta.RunAsync(async () =>
    {
        var video = Video("a.mp4", "match video");
        var first = NewRig();
        await first.Project.CreateAsync(Abs("M.sptb"));
        await first.Project.AddVideoAsync(video, shownVideoId: null);
        await first.Project.CloseAsync();

        // Another "computer": no recent list, nothing written anywhere but the project file itself.
        var other = NewRig(new RecentProjectsStore(Abs("other-recent.json")));
        await other.Project.OpenAsync(Abs("M.sptb"));

        var row = Assert.Single(other.Project.Videos);
        Assert.Equal(IdOf(video), row.VideoIdText);
        Assert.Equal(video, row.PathText);
        Assert.False(File.Exists(Abs("video-paths.json")));
    });


    // ------------------------------------------------------------------ moved video

    [Fact]
    public Task A_moved_video_is_found_again_when_the_id_matches() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var video = Video("a.mp4", "the match");
        await rig.Project.CreateAsync(Abs("M.sptb"));
        await rig.Project.AddVideoAsync(video, shownVideoId: null);
        await rig.Project.CloseAsync();

        var moved = Abs("elsewhere.mp4"); // the user moved (and renamed) the file
        File.Move(video, moved);
        await rig.Project.OpenAsync(Abs("M.sptb"));
        var row = Assert.Single(rig.Project.Videos);
        Assert.False(row.FileFound);
        Assert.False(string.IsNullOrWhiteSpace(row.StatusText));

        var accepted = await rig.Project.RelocateAsync(row, moved);

        Assert.True(accepted, rig.Project.ErrorText);
        row = Assert.Single(rig.Project.Videos);
        Assert.True(row.FileFound);
        Assert.Equal(moved, row.PathText);
        Assert.False(rig.Project.HasError);

        // And it is remembered for the next start.
        await rig.Project.CloseAsync();
        await rig.Project.OpenAsync(Abs("M.sptb"));
        Assert.Equal(moved, Assert.Single(rig.Project.Videos).PathText);
    });

    [Fact]
    public Task A_different_file_in_place_of_the_moved_one_is_refused_and_nothing_changes() => InEnglish(() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var video = Video("a.mp4", "the match");
        await rig.Project.CreateAsync(Abs("M.sptb"));
        await rig.Project.AddVideoAsync(video, shownVideoId: null);
        var boundId = IdOf(video);
        await rig.Project.CloseAsync();
        File.Delete(video);
        await rig.Project.OpenAsync(Abs("M.sptb"));
        var row = Assert.Single(rig.Project.Videos);
        var other = Video("other.mp4", "a different video entirely");

        var accepted = await rig.Project.RelocateAsync(row, other);

        Assert.False(accepted);
        Assert.True(rig.Project.HasError);
        var english = rig.Project.ErrorText;
        Loc.Instance.Language = AppLanguage.Thai;
        Assert.NotEqual(english, rig.Project.ErrorText);
        row = Assert.Single(rig.Project.Videos);
        Assert.False(row.FileFound);
        Assert.Equal(video, row.PathText); // still the old path
        Assert.Equal(boundId, row.VideoIdText); // still the same video
        Assert.Null(rig.Project.Store!.GetVideo(VideoId.Parse(IdOf(other)))); // the other file was not bound
        await rig.Project.CloseAsync();
        await rig.Project.OpenAsync(Abs("M.sptb"));
        Assert.Equal(video, Assert.Single(rig.Project.Videos).PathText); // nothing was remembered either
    }));

    [Fact]
    public Task The_locate_button_asks_for_a_file_and_cancelling_changes_nothing() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var video = Video("a.mp4", "the match");
        await rig.Project.CreateAsync(Abs("M.sptb"));
        await rig.Project.AddVideoAsync(video, shownVideoId: null);
        var row = Assert.Single(rig.Project.Videos);
        var calls = rig.Verifier.Calls;

        rig.Pick.VideoAnswers.Enqueue(null);
        await row.LocateCommand.ExecuteAsync();
        Assert.Equal(calls, rig.Verifier.Calls);
        Assert.False(rig.Project.HasError);

        var moved = Abs("moved.mp4");
        File.Copy(video, moved);
        rig.Pick.VideoAnswers.Enqueue(moved);
        await row.LocateCommand.ExecuteAsync();
        Assert.Equal(moved, Assert.Single(rig.Project.Videos).PathText);
    });

    // ------------------------------------------------------------------ import page + shell

    /// <summary>A player that can hold an open until the test lets it go (or the open is cancelled); everything else is the test player.</summary>
    private sealed class GatedPlayer : IVideoPlayer, IPlayerDiagnostics
    {
        private readonly FakeVideoPlayer _inner = new(320, 180, 200, 25, 1);

        public TaskCompletionSource? Gate { get; set; }

        public int OpenCalls { get; private set; }

        public event EventHandler<FrameShownEventArgs>? FrameShown
        {
            add => _inner.FrameShown += value;
            remove => _inner.FrameShown -= value;
        }

        public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged
        {
            add => _inner.PlaybackStateChanged += value;
            remove => _inner.PlaybackStateChanged -= value;
        }

        public VideoInfo? Info => _inner.Info;

        public long CurrentFrame => _inner.CurrentFrame;

        public bool IsPlaying => _inner.IsPlaying;

        public double Speed
        {
            get => _inner.Speed;
            set => _inner.Speed = value;
        }

        public bool VideoIdFullyVerified => true;

        public Exception? LastPlaybackError => null;

        public async Task<VideoInfo> OpenAsync(string absolutePath, IProgress<double>? indexProgress, CancellationToken cancellationToken)
        {
            OpenCalls++;
            if (Gate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            return await _inner.OpenAsync(absolutePath, indexProgress, cancellationToken);
        }

        public Task SeekAsync(long frame, CancellationToken cancellationToken) => _inner.SeekAsync(frame, cancellationToken);

        public Task StepAsync(int delta, CancellationToken cancellationToken) => _inner.StepAsync(delta, cancellationToken);

        public void Play() => _inner.Play();

        public void Pause() => _inner.Pause();

        public Task<ClipEncoder> ExportClipAsync(long startFrame, long endFrame, string outputPath, ClipEncoder preferredEncoder, IProgress<double>? progress, CancellationToken cancellationToken) =>
            _inner.ExportClipAsync(startFrame, endFrame, outputPath, preferredEncoder, progress, cancellationToken);

        public void Dispose() => _inner.Dispose();
    }

    private (ImportPageViewModel Page, VideoViewModel Video, Rig Rig) NewPage(IVideoPlayer? playerOverride = null)
    {
        var rig = NewRig();
        var player = playerOverride ?? new FakeVideoPlayer(320, 180, 200, 25, 1);
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        _open.Add(player);
        _open.Add(video);
        var page = new ImportPageViewModel(player, rig.Pick, video, simulatedPlayer: true, libraryCheck: null, project: rig.Project);
        return (page, video, rig);
    }

    [Fact]
    public Task The_add_button_needs_a_project_and_a_shown_video_and_adds_it_once() => Sta.RunAsync(async () =>
    {
        var (page, _, rig) = NewPage();
        var video = Video("a.mp4", "shown on the import page");
        Assert.False(page.AddToProjectCommand.CanExecute(null)); // no file, no project

        rig.Pick.VideoAnswers.Enqueue(video);
        await page.ChooseFileAsync();
        await Sta.DrainAsync();
        Assert.True(page.HasInfo);
        Assert.False(page.AddToProjectCommand.CanExecute(null)); // a file but no project
        Assert.False(string.IsNullOrWhiteSpace(page.AddHintText));

        await rig.Project.CreateAsync(Abs("M.sptb"));
        await Sta.DrainAsync();
        Assert.True(page.AddToProjectCommand.CanExecute(null));

        await page.AddToProjectCommand.ExecuteAsync();
        await Sta.DrainAsync();
        Assert.Single(rig.Project.Videos);
        Assert.Equal(page.VideoIdText, rig.Project.Videos[0].VideoIdText); // the id shown on the page is the id that was bound
        Assert.False(page.AddToProjectCommand.CanExecute(null)); // already in the project
        Assert.False(string.IsNullOrWhiteSpace(page.AddHintText));
    });

    [Fact]
    public Task The_add_button_is_off_when_the_app_has_no_real_checker() => Sta.RunAsync(async () =>
    {
        var rig = NewRig();
        var player = new FakeVideoPlayer(320, 180, 200, 25, 1);
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        _open.Add(player);
        _open.Add(video);
        var noChecker = new ProjectViewModel(new SpyOpener(), rig.Recents, rig.Pick, rig.Pick, new ProjectFolderAdvisor(new FakeMachine(), [rig.SuggestedFolder]), verifier: null);
        _open.Add(noChecker);
        var page = new ImportPageViewModel(player, rig.Pick, video, simulatedPlayer: true, libraryCheck: null, project: noChecker);
        rig.Pick.VideoAnswers.Enqueue(Video("a.mp4", "x"));
        await page.ChooseFileAsync();
        await noChecker.CreateAsync(Abs("N.sptb"));
        await Sta.DrainAsync();
        Assert.False(page.AddToProjectCommand.CanExecute(null));
        Assert.False(noChecker.CanAddVideo);
    });

    [Fact]
    public Task Opening_a_bound_video_checks_the_player_id_against_the_bound_one() => Sta.RunAsync(async () =>
    {
        var (page, video, rig) = NewPage();
        var file = Video("a.mp4", "the match");
        await rig.Project.CreateAsync(Abs("M.sptb"));
        await rig.Project.AddVideoAsync(file, shownVideoId: null);
        var row = Assert.Single(rig.Project.Videos);

        await row.OpenCommand.ExecuteAsync(); // same bytes: the player's id equals the bound id
        await Sta.DrainAsync();
        Assert.True(page.HasInfo);
        Assert.Equal(row.VideoIdText, page.VideoIdText);
        Assert.True(video.HasVideo);

        // The file at the saved path is replaced by something else: it must not be opened as that video.
        File.WriteAllText(file, "someone replaced this file");
        await row.OpenCommand.ExecuteAsync();
        await Sta.DrainAsync();
        Assert.False(page.HasInfo);
        Assert.True(page.HasError);
        Assert.False(video.HasVideo);
        Assert.False(string.IsNullOrWhiteSpace(page.StatusText));
    });

    [Fact]
    public Task A_row_cannot_open_its_video_while_the_import_page_is_busy_opening_a_file() => Sta.RunAsync(async () =>
    {
        var player = new GatedPlayer();
        var (page, _, rig) = NewPage(player);
        var bound = Video("bound.mp4", "the bound match video");
        var other = Video("other.mp4", "another file the user is opening");
        await rig.Project.CreateAsync(Abs("M.sptb"));
        await rig.Project.AddVideoAsync(bound, shownVideoId: null);
        var row = Assert.Single(rig.Project.Videos);
        Assert.True(row.OpenCommand.CanExecute(null));

        player.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opening = page.OpenAsync(other);
        Assert.True(page.IsBusy);
        Assert.False(row.OpenCommand.CanExecute(null), "the row button must follow the page's busy state");
        var opensBefore = player.OpenCalls;

        await page.OpenBoundVideoAsync(row); // would otherwise cancel the file the user is opening

        Assert.Equal(opensBefore, player.OpenCalls);
        Assert.True(page.IsBusy);
        player.Gate.SetResult();
        await opening;
        await Sta.DrainAsync();
        Assert.Equal(other, page.FileText);
        Assert.True(row.OpenCommand.CanExecute(null)); // free again
    });

    [Fact]
    public Task A_cancelled_open_of_a_row_does_not_judge_the_file_that_was_already_shown() => Sta.RunAsync(async () =>
    {
        var player = new GatedPlayer();
        var (page, video, rig) = NewPage(player);
        var shown = Video("shown.mp4", "the file on screen");
        var bound = Video("bound.mp4", "the bound match video");
        await rig.Project.CreateAsync(Abs("M.sptb"));
        await rig.Project.AddVideoAsync(bound, shownVideoId: null);
        var row = Assert.Single(rig.Project.Videos);
        await page.OpenAsync(shown);
        await Sta.DrainAsync();
        Assert.Equal(shown, page.FileText);

        player.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opening = page.OpenBoundVideoAsync(row);
        Assert.True(page.IsBusy);
        page.CancelCommand.Execute(null);
        await opening;
        await Sta.DrainAsync();

        // The shown file has another id than the row's video, but it was not the one that was being opened: no error, still shown.
        Assert.False(page.HasError);
        Assert.True(page.HasInfo);
        Assert.Equal(shown, page.FileText);
        Assert.True(video.HasVideo);
    });

    private sealed class NullTheme : IThemeService
    {
        public ThemeKind Current => ThemeKind.Dark;

        public void Apply(ThemeKind theme)
        {
        }
    }

    [Fact]
    public Task The_status_bar_shows_the_project_name_and_follows_the_language() => Sta.RunAsync(async () =>
    {
        var before = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var (page, video, rig) = NewPage();
            var shell = new ShellViewModel(video, page, new NullTheme(), simulatedPlayer: true);
            var noProject = shell.ProjectText;
            Assert.DoesNotContain("T06", noProject, StringComparison.Ordinal);

            var changed = new List<string?>();
            shell.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            await rig.Project.CreateAsync(Abs("Derby.sptb"));
            Assert.Contains("Derby", shell.ProjectText, StringComparison.Ordinal);
            Assert.Contains(nameof(ShellViewModel.ProjectText), changed);

            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Contains("Derby", shell.ProjectText, StringComparison.Ordinal);
            await rig.Project.CloseAsync();
            Assert.DoesNotContain("Derby", shell.ProjectText, StringComparison.Ordinal);
            Assert.NotEqual(noProject, shell.ProjectText); // Thai now
        }
        finally
        {
            Loc.Instance.Language = before;
        }
    });

    [Fact]
    public void The_ids_the_project_rows_build_follow_the_automation_id_rule_and_are_unique()
    {
        var ids = Enumerable.Range(0, 12).SelectMany(i => new[]
        {
            AutomationIds.ProjectRecent(i),
            AutomationIds.ProjectVideo(i, AutomationIds.ProjectVideoPartOpen),
            AutomationIds.ProjectVideo(i, AutomationIds.ProjectVideoPartLocate),
            AutomationIds.ProjectVideo(i, AutomationIds.ProjectVideoPartStatus),
            AutomationIds.ProjectVideo(i, AutomationIds.ProjectVideoPartVideoId),
            AutomationIds.ProjectVideo(i, AutomationIds.ProjectVideoPartPath),
            AutomationIds.ProjectVideo(i, AutomationIds.ProjectVideoPartSummary),
            AutomationIds.ProjectVideo(i, AutomationIds.ProjectVideoPartVfr),
        }).ToList();
        Assert.All(ids, id => Assert.True(AutomationIds.IsWellFormed(id), id));
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }
}

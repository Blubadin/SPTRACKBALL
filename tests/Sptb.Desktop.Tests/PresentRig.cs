using System.Reflection;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Present;
using Sptb.Desktop.Project;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using DomainMatch = Sptb.Domain.Match;

namespace Sptb.Desktop.Tests;

/// <summary>An <see cref="IVideoPlayer"/> that forwards everything to another player, except clip export, which a test can replace.</summary>
internal sealed class ExportingPlayer(IVideoPlayer inner) : IVideoPlayer
{
    public Func<long, long, string, ClipEncoder, IProgress<double>?, CancellationToken, Task<ClipEncoder>>? OnExport { get; set; }

    public int OpenCalls { get; private set; }

    /// <summary>When set, the player reports this instead of what it really has open (a player that shows another video than the clip needs).</summary>
    public VideoInfo? InfoOverride { get; set; }

    public VideoInfo? Info => InfoOverride ?? inner.Info;

    public long CurrentFrame => inner.CurrentFrame;

    public bool IsPlaying => inner.IsPlaying;

    public double Speed
    {
        get => inner.Speed;
        set => inner.Speed = value;
    }

    public event EventHandler<FrameShownEventArgs>? FrameShown
    {
        add => inner.FrameShown += value;
        remove => inner.FrameShown -= value;
    }

    public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged
    {
        add => inner.PlaybackStateChanged += value;
        remove => inner.PlaybackStateChanged -= value;
    }

    public Task<VideoInfo> OpenAsync(string absolutePath, IProgress<double>? indexProgress, CancellationToken cancellationToken)
    {
        OpenCalls++;
        return inner.OpenAsync(absolutePath, indexProgress, cancellationToken);
    }

    public Task SeekAsync(long frame, CancellationToken cancellationToken) => inner.SeekAsync(frame, cancellationToken);

    public Task StepAsync(int delta, CancellationToken cancellationToken) => inner.StepAsync(delta, cancellationToken);

    public void Play() => inner.Play();

    public void Pause() => inner.Pause();

    public Task<ClipEncoder> ExportClipAsync(long startFrame, long endFrame, string outputPath, ClipEncoder preferredEncoder, IProgress<double>? progress, CancellationToken cancellationToken) =>
        OnExport is { } handler
            ? handler(startFrame, endFrame, outputPath, preferredEncoder, progress, cancellationToken)
            : inner.ExportClipAsync(startFrame, endFrame, outputPath, preferredEncoder, progress, cancellationToken);

    public void Dispose() => inner.Dispose();
}

/// <summary>A folder picker that returns a fixed folder.</summary>
internal sealed class FixedFolderPicker(string? folder) : IFolderPicker
{
    public int Calls { get; private set; }

    public string? PickFolder(string title, string initialFolder)
    {
        Calls++;
        return folder;
    }
}

/// <summary>
/// A project with one bound video, a match with two teams and a template with the buttons SHOT (lead/lag 1000/1000), PASS (2000/500) and QUICK (200/200), a player and
/// the Present page on it. With the test player (640x360, 1000 frames, 25 fps) or with a real file.
/// </summary>
internal sealed class PresentRig : IDisposable
{
    private readonly string _dir;

    private PresentRig(string dir, IVideoPlayer player, VideoViewModel video, ProjectViewModel project, PresentPageViewModel vm, VideoInfo info, string projectPath)
    {
        _dir = dir;
        Player = player;
        Video = video;
        Project = project;
        Vm = vm;
        Info = info;
        ProjectPath = projectPath;
        VideoId = VideoId.Parse(info.VideoId);
    }

    public IVideoPlayer Player { get; }

    public VideoViewModel Video { get; }

    public ProjectViewModel Project { get; }

    public PresentPageViewModel Vm { get; private set; }

    public VideoInfo Info { get; }

    public VideoId VideoId { get; }

    public string ProjectPath { get; }

    public string ExportDir => Path.Combine(_dir, "export");

    public Guid MatchId { get; private set; }

    public Guid HomeId { get; private set; }

    public Guid AwayId { get; private set; }

    public Guid TemplateId { get; private set; }

    public ProjectStore Store => Project.Store!;

    public static async Task<PresentRig> CreateAsync(IVideoPlayer? player = null, string? videoFile = null, bool activate = true)
    {
        var dir = Path.Combine(Path.GetTempPath(), "sptb-t11-vm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = videoFile;
        if (file is null)
        {
            file = Path.Combine(dir, "clip.mp4");
            await File.WriteAllBytesAsync(file, [1, 2, 3, 4]).ConfigureAwait(true);
        }

        player ??= new ExportingPlayer(new FakeVideoPlayer(640, 360, 1000, 25, 1));
        var info = await player.OpenAsync(file, null, CancellationToken.None).ConfigureAwait(true);
        var ctor = typeof(VerifiedVideo).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Single(c => c.GetParameters().Length == 12);
        var verified = (VerifiedVideo)ctor.Invoke(
        [
            VideoId.Parse(info.VideoId), info.Width, info.Height, info.FrameCount, info.PtsSha256, info.TimeBaseNumerator, info.TimeBaseDenominator,
            info.FrameRateNumerator, info.FrameRateDenominator, info.IsConstantFrameRate, info.Duration.Ticks, Known.Of(info.FrameCount),
        ]);
        var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        await video.OnOpenedAsync(info).ConfigureAwait(true);
        var project = new ProjectViewModel(
            new ProjectStoreOpener(),
            new TagPageViewModelTests.NoRecentProjects(),
            new TagPageViewModelTests.NoProjectPicker(),
            new TagPageViewModelTests.NoVideoPicker(),
            new ProjectFolderAdvisor(new LocalEnv(), [dir]),
            new TagPageViewModelTests.FixedVerifier(verified));
        var projectPath = Path.Combine(dir, "match.sptb");
        await project.CreateAsync(projectPath).ConfigureAwait(true);
        await project.AddVideoAsync(file, info.VideoId).ConfigureAwait(true);

        var vm = new PresentPageViewModel(video, project, player, defaultExportRoot: Path.Combine(dir, "export"));
        var rig = new PresentRig(dir, player, video, project, vm, info, projectPath);
        rig.Seed();
        if (activate)
        {
            await vm.ActivateAsync().ConfigureAwait(true);
        }

        return rig;
    }

    /// <summary>A second page on the same project (what the app has after it was closed and opened again).</summary>
    public PresentPageViewModel NewPage() => new(Video, Project, Player, defaultExportRoot: ExportDir);

    /// <summary>Closes the project and opens the same file again (a new store) and puts a fresh page on it.</summary>
    public async Task ReopenProjectAsync()
    {
        Vm.Dispose();
        await Project.CloseAsync().ConfigureAwait(true);
        await Project.OpenAsync(ProjectPath).ConfigureAwait(true);
        Vm = NewPage();
        await Vm.ActivateAsync().ConfigureAwait(true);
    }

    public Event AddEvent(string code, long start, long? end = null, Guid? team = null, string? outcome = null)
    {
        var ev = PresentTestKit.MakeEvent(VideoId, start, end, code, TemplateId, MatchId, team ?? HomeId, outcome);
        Store.CreateEvent(new CreateEventCommand(ev.CommandId, Guid.NewGuid(), "test", ev));
        return ev;
    }

    public Guid NewPlaylist(string name, params Guid[] eventIds)
    {
        var id = Guid.NewGuid();
        Store.CreatePlaylist(new CreatePlaylistCommand(Guid.NewGuid(), Guid.NewGuid(), "test", id, name));
        if (eventIds.Length > 0)
        {
            Store.AddPlaylistItems(new AddPlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), "test", id, eventIds));
        }

        return id;
    }

    public void Dispose()
    {
        Vm.Dispose();
        Project.Dispose();
        Video.Dispose();
        Player.Dispose();
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (IOException)
        {
            // The store releases its file a moment after Dispose returns; a leftover temp folder is harmless.
        }
    }

    private void Seed()
    {
        var store = Store;
        HomeId = Guid.NewGuid();
        AwayId = Guid.NewGuid();
        MatchId = Guid.NewGuid();
        TemplateId = Guid.NewGuid();
        var unknownRgb = Known.Unknown<Rgb>(UnknownReason.NotTagged);
        store.SaveTeam(new Team { Id = HomeId, Name = "Home FC", ShortName = "HOM", KitPrimary = Known.Of(new Rgb(255, 0, 0)), KitSecondary = unknownRgb, GoalkeeperKit = unknownRgb, IsSavedForReuse = false }, "test");
        store.SaveTeam(new Team { Id = AwayId, Name = "Away SC", ShortName = "AWY", KitPrimary = Known.Of(new Rgb(0, 0, 255)), KitSecondary = unknownRgb, GoalkeeperKit = unknownRgb, IsSavedForReuse = false }, "test");
        store.SaveMatch(new DomainMatch
        {
            Id = MatchId,
            Title = "Home v Away",
            Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
            Competition = Known.Unknown<string>(UnknownReason.NotTagged),
            Venue = Known.Unknown<string>(UnknownReason.NotTagged),
            PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
            PitchWidth = Known.Unknown<double>(UnknownReason.NotTagged),
            HomeTeamId = HomeId,
            AwayTeamId = AwayId,
        }, "test");
        store.SaveTemplate(
            new CodeTemplate { Id = TemplateId, Name = "T11 test", Level = TemplateLevel.Basic, Version = 1 },
            [PresentTestKit.MakeButton(TemplateId, "SHOT", 1000, 1000), PresentTestKit.MakeButton(TemplateId, "PASS", 2000, 500), PresentTestKit.MakeButton(TemplateId, "QUICK", 200, 200), PresentTestKit.MakeButton(TemplateId, "LONG", 40_000, 40_000)],
            "test");
    }

    private sealed class LocalEnv : Storage.Sqlite.IStorageLocationEnvironment
    {
        public string? GetEnvironmentVariable(string name) => null;

        public DriveType? GetDriveType(string driveRoot) => DriveType.Fixed;

        public string? GetVolumeLabel(string driveRoot) => "Local";

        public bool TryGetAttributes(string path, out FileAttributes attributes)
        {
            attributes = FileAttributes.Directory;
            return true;
        }

        public bool TryGetReparseTag(string path, out uint reparseTag)
        {
            reparseTag = 0;
            return false;
        }
    }
}

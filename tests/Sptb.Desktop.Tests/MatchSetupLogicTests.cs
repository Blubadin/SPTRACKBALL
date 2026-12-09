using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using Sptb.CvHost;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Project;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Sptb.Storage.Sqlite;
using Xunit;

namespace Sptb.Desktop.Tests;

public sealed class MatchSetupLogicTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sptb-t07-" + Guid.NewGuid().ToString("N"));

    public MatchSetupLogicTests()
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
        }
    }

    private string Abs(string name) => Path.Combine(_dir, name);

    [Fact]
    public void Eyedropper_averages_5x5_bgra_pixels_clamps_edges_and_rejects_outside()
    {
        const int w = 10;
        const int h = 10;
        const int stride = w * 4;
        var pixels = new byte[stride * h];

        // Fill background with (10, 20, 30) RGB.
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * stride) + (x * 4);
                pixels[i] = 30;     // B
                pixels[i + 1] = 20; // G
                pixels[i + 2] = 10; // R
                pixels[i + 3] = 255;
            }
        }

        // Paint a 5x5 patch around (5,5) with known varying RGB values:
        // center (5,5) = (100, 150, 200), others in 5x5 = (50, 100, 150).
        // Expected average = (100 + 24*50)/25 = 52, (150 + 24*100)/25 = 102, (200 + 24*150)/25 = 152.
        for (var y = 3; y <= 7; y++)
        {
            for (var x = 3; x <= 7; x++)
            {
                var i = (y * stride) + (x * 4);
                var isCenter = x == 5 && y == 5;
                pixels[i] = isCenter ? (byte)200 : (byte)150;
                pixels[i + 1] = isCenter ? (byte)150 : (byte)100;
                pixels[i + 2] = isCenter ? (byte)100 : (byte)50;
            }
        }

        Assert.Equal(new Rgb(52, 102, 152), FrameEyedropper.SampleAverage5x5(pixels, w, h, stride, 5, 5));
        Assert.Equal(new Rgb(52, 102, 152), FrameEyedropper.SampleAverage5x5(pixels, w, h, stride, 5.7, 5.2));

        // Corner (0,0): clamped to 3x3 ([0..2] x [0..2]) -> all background (10, 20, 30).
        Assert.Equal(new Rgb(10, 20, 30), FrameEyedropper.SampleAverage5x5(pixels, w, h, stride, 0, 0));

        // Out of bounds -> null.
        Assert.Null(FrameEyedropper.SampleAverage5x5(pixels, w, h, stride, -1, 0));
        Assert.Null(FrameEyedropper.SampleAverage5x5(pixels, w, h, stride, 10, 5));
        Assert.Null(FrameEyedropper.SampleAverage5x5(pixels, w, h, stride, 5, 10));
    }

    [Fact]
    public Task Eyedropper_samples_real_rendered_pixels_from_VideoViewModel() => Sta.RunAsync(async () =>
    {
        var videoFile = Abs("fake.mp4");
        File.WriteAllBytes(videoFile, [1, 2, 3, 4]);
        using var player = new FakeVideoPlayer(320, 180, 50, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var info = await player.OpenAsync(videoFile, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        // Inside MarkerA (FakeFrameRenderer paints solid RGB 225,225,225).
        var marker = FakeFrameRenderer.MarkerPixels(FakeFrameRenderer.MarkerA, 320, 180);
        var cx = marker.X + (marker.Width / 2.0);
        var cy = marker.Y + (marker.Height / 2.0);
        var sampled = video.TrySamplePresentedColor(cx, cy);
        Assert.Equal(new Rgb(225, 225, 225), sampled);

        // Outside the frame -> null.
        Assert.Null(video.TrySamplePresentedColor(-5, 10));
        Assert.Null(video.TrySamplePresentedColor(320, 10));
    });

    [Theory]
    [InlineData(255, 0, 0)]
    [InlineData(0, 255, 0)]
    [InlineData(0, 0, 255)]
    [InlineData(255, 255, 255)]
    [InlineData(0, 0, 0)]
    [InlineData(123, 45, 210)]
    [InlineData(92, 168, 50)]
    public void ColorMath_round_trips_rgb_hsv_and_hex(byte r, byte g, byte b)
    {
        var original = new Rgb(r, g, b);
        var (h, s, v) = ColorMath.RgbToHsv(original);
        var roundTrip = ColorMath.HsvToRgb(h, s, v);
        Assert.Equal(original, roundTrip);

        var hex = ColorMath.FormatHex(original);
        Assert.True(ColorMath.TryParseHex(hex, out var parsed));
        Assert.Equal(original, parsed);
    }

    [Fact]
    public void ColorMath_rejects_bad_hex_and_renders_hue_and_sv_buffers()
    {
        Assert.False(ColorMath.TryParseHex(null, out _));
        Assert.False(ColorMath.TryParseHex("", out _));
        Assert.False(ColorMath.TryParseHex("#12345", out _));
        Assert.False(ColorMath.TryParseHex("ZZZZZZ", out _));
        Assert.True(ColorMath.TryParseHex("ff8010", out var parsed));
        Assert.Equal(new Rgb(255, 128, 16), parsed);

        var sv = ColorMath.RenderSvSquareBgra(0, 16, 16);
        // Top-left (s=0, v=1) is white (255,255,255)
        Assert.Equal((byte)255, sv[0]);
        Assert.Equal((byte)255, sv[1]);
        Assert.Equal((byte)255, sv[2]);
        // Top-right (s=1, v=1, hue=0 red) is B=0, G=0, R=255
        var tr = 15 * 4;
        Assert.Equal((byte)0, sv[tr]);
        Assert.Equal((byte)0, sv[tr + 1]);
        Assert.Equal((byte)255, sv[tr + 2]);
        // Bottom-left (v=0) is black (0,0,0)
        var bl = 15 * 16 * 4;
        Assert.Equal((byte)0, sv[bl]);
        Assert.Equal((byte)0, sv[bl + 1]);
        Assert.Equal((byte)0, sv[bl + 2]);

        var hueBar = ColorMath.RenderHueBarBgra(4, 32);
        Assert.Equal(4 * 32 * 4, hueBar.Length);
    }

    [Fact]
    public void SavedTeamsStore_uses_local_app_data_writes_atomically_and_round_trips()
    {
        var expectedDefault = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SPTRACKBALL",
            "teams.json");
        Assert.Equal(expectedDefault, SavedTeamsStore.DefaultPath);

        var file = Abs("sub" + Path.DirectorySeparatorChar + "teams.json");
        var store = new SavedTeamsStore(file);
        Assert.Empty(store.Load());

        var teamId = Guid.NewGuid();
        store.Save(new SavedTeamEntry
        {
            Id = teamId,
            Name = "Bangkok United",
            ShortName = "BKK",
            KitPrimary = new Rgb(220, 30, 30),
            KitSecondary = null,
            GoalkeeperKit = new Rgb(30, 200, 90),
            Players =
            [
                new SavedPlayerEntry { DisplayName = "Chanathip", ShirtNumber = 18, Position = "AM" },
                new SavedPlayerEntry { DisplayName = "Trialist", ShirtNumber = null, Position = null },
            ],
        });

        Assert.Equal(["teams.json"], Directory.GetFiles(Path.GetDirectoryName(file)!).Select(Path.GetFileName));

        var loaded = Assert.Single(new SavedTeamsStore(file).Load());
        Assert.Equal(teamId, loaded.Id);
        Assert.Equal("Bangkok United", loaded.Name);
        Assert.Equal("BKK", loaded.ShortName);
        Assert.Equal(new Rgb(220, 30, 30), loaded.KitPrimary);
        Assert.Null(loaded.KitSecondary);
        Assert.Equal(new Rgb(30, 200, 90), loaded.GoalkeeperKit);
        Assert.Equal(2, loaded.Players.Count);
        Assert.Equal(18, loaded.Players[0].ShirtNumber);
        Assert.Null(loaded.Players[1].ShirtNumber);

        // Damaged JSON does not crash.
        File.WriteAllText(file, "{broken");
        Assert.Empty(new SavedTeamsStore(file).Load());

        store.Save(loaded);
        store.Remove(teamId);
        Assert.Empty(store.Load());
    }

    [Fact]
    public void MatchCvMapping_produces_valid_CvConfigBuilder_team_references_and_pitch_status()
    {
        var home = new Team
        {
            Id = Guid.NewGuid(),
            Name = "Home",
            ShortName = "HOM",
            KitPrimary = Known.Of(new Rgb(255, 100, 20)),
            KitSecondary = Known.Unknown<Rgb>(UnknownReason.NotTagged),
            GoalkeeperKit = Known.Of(new Rgb(40, 200, 60)),
            IsSavedForReuse = true,
        };
        var away = new Team
        {
            Id = Guid.NewGuid(),
            Name = "Away",
            ShortName = "AWY",
            KitPrimary = Known.Of(new Rgb(20, 120, 255)),
            KitSecondary = Known.Of(new Rgb(255, 255, 255)),
            GoalkeeperKit = Known.Unknown<Rgb>(UnknownReason.NotTagged),
            IsSavedForReuse = false,
        };
        var unconfirmedMatch = new Domain.Match
        {
            Id = Guid.NewGuid(),
            Title = "M",
            Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
            Competition = Known.Unknown<string>(UnknownReason.NotTagged),
            Venue = Known.Unknown<string>(UnknownReason.NotTagged),
            PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
            PitchWidth = Known.Unknown<double>(UnknownReason.NotTagged),
            HomeTeamId = home.Id,
            AwayTeamId = away.Id,
        };

        var video = MakeVerified(new string('a', 64));
        var json = CvConfigBuilder.Build(video, new CvConfigOptions
        {
            Team = MatchCvMapping.ToCvTeamOptions(home, away),
            Camera = MatchCvMapping.ToCvCameraOptions(unconfirmedMatch),
        });

        using var doc = JsonDocument.Parse(json);
        var team = doc.RootElement.GetProperty("team");
        Assert.True(team.GetProperty("enabled").GetBoolean());
        var refs = team.GetProperty("references");
        Assert.Equal([255, 100, 20], refs.GetProperty("a").GetProperty("kit").EnumerateArray().Select(e => e.GetInt32()).ToArray());
        Assert.Equal([40, 200, 60], refs.GetProperty("a").GetProperty("goalkeeper").EnumerateArray().Select(e => e.GetInt32()).ToArray());
        Assert.Equal([20, 120, 255], refs.GetProperty("b").GetProperty("kit").EnumerateArray().Select(e => e.GetInt32()).ToArray());
        Assert.Equal(JsonValueKind.Null, refs.GetProperty("b").GetProperty("goalkeeper").ValueKind);

        Assert.Equal("assumed", doc.RootElement.GetProperty("camera").GetProperty("pitch").GetProperty("status").GetString());
    }

    [Fact]
    public Task MatchSetupViewModel_validates_unknowns_duplicate_shirts_periods_and_persists_off_ui_thread() => Sta.RunAsync(async () =>
    {
        var videoFile = Abs("v.mp4");
        File.WriteAllBytes(videoFile, [9, 8, 7, 6]);
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(videoFile)));

        var projectPath = Abs("match.sptb");
        var verifier = new FakeVerifier(hash, frameCount: 500);
        var recents = new RecentProjectsStore(Abs("recent.json"));
        var savedTeams = new SavedTeamsStore(Abs("teams.json"));
        var project = new ProjectViewModel(
            new ProjectStoreOpener(),
            recents,
            new DummyProjectPicker(),
            new DummyVideoPicker(),
            ProjectFolderAdvisor.Default,
            verifier);
        using var player = new FakeVideoPlayer(320, 180, 500, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var setup = new MatchSetupViewModel(project, video, savedTeams);

        Assert.False(setup.CanSave); // no project open

        await project.CreateAsync(projectPath);
        await project.AddVideoAsync(videoFile, hash);
        if (setup.PendingLoad is { } load1)
        {
            await load1;
        }

        await Sta.DrainAsync();

        // Blank pitch dimensions show "assumed" in both English and Thai.
        var beforeLang = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            Assert.Contains("assumed", setup.PitchStatusText, StringComparison.OrdinalIgnoreCase);
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Contains("assumed", setup.PitchStatusText, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Loc.Instance.Language = beforeLang;
        }

        // Fill match metadata (leaving Date, Competition, Venue, PitchLength, PitchWidth empty -> UNKNOWN).
        setup.MatchTitle = "Test Match";
        setup.HomeTeam.Name = "Home Team";
        setup.HomeTeam.ShortName = "HOM";
        setup.HomeTeam.KitPrimary = new Rgb(200, 50, 50);
        setup.AwayTeam.Name = "Away Team";
        setup.AwayTeam.ShortName = "AWY";
        setup.AwayTeam.KitPrimary = new Rgb(50, 50, 200);

        // Add players with duplicate shirt number in Home team -> warns, while same number on Away team does not warn on Away.
        setup.HomeTeam.AddPlayerCommand.Execute(null);
        setup.HomeTeam.AddPlayerCommand.Execute(null);
        setup.HomeTeam.Players[0].DisplayName = "H1";
        setup.HomeTeam.Players[0].ShirtNumberText = "10";
        setup.HomeTeam.Players[1].DisplayName = "H2";
        setup.HomeTeam.Players[1].ShirtNumberText = "10";
        Assert.True(setup.HomeTeam.HasDuplicateShirtWarning);

        // Fix duplicate shirt number and leave one optional.
        setup.HomeTeam.Players[1].ShirtNumberText = string.Empty;
        Assert.False(setup.HomeTeam.HasDuplicateShirtWarning);

        setup.AwayTeam.AddPlayerCommand.Execute(null);
        setup.AwayTeam.Players[0].DisplayName = "A1";
        setup.AwayTeam.Players[0].ShirtNumberText = "10";
        Assert.False(setup.AwayTeam.HasDuplicateShirtWarning);

        // Add period with out-of-range end frame -> validation fails and does not save.
        setup.AddPeriodCommand.Execute(null);
        var period = Assert.Single(setup.Periods);
        period.StartFrameText = "0";
        period.EndFrameText = "500"; // valid range is 0..499
        await setup.SaveCommand.ExecuteAsync();
        Assert.True(setup.HasError);

        // Fix period end frame and set attacking directions.
        period.EndFrameText = "499";
        period.HomeDirection = PlayDirectionOption.TowardG2;
        period.AwayDirection = PlayDirectionOption.TowardG1;

        var storageThreads = new List<bool>();
        setup.StorageCallObserver = _ => storageThreads.Add(Sta.Dispatcher.CheckAccess());

        await setup.SaveCommand.ExecuteAsync();
        Assert.False(setup.HasError);
        Assert.NotEmpty(storageThreads);
        Assert.All(storageThreads, onUi => Assert.False(onUi));

        // Close and reopen project -> verify everything reloaded with UNKNOWNs intact.
        await project.CloseAsync();
        await project.OpenAsync(projectPath);
        if (setup.PendingLoad is { } load2)
        {
            await load2;
        }

        await Sta.DrainAsync();

        Assert.Equal("Test Match", setup.MatchTitle);
        Assert.Equal(string.Empty, setup.DateText);
        Assert.Equal(string.Empty, setup.CompetitionText);
        Assert.Equal(string.Empty, setup.VenueText);
        Assert.Equal(string.Empty, setup.PitchLengthText);
        Assert.Equal(string.Empty, setup.PitchWidthText);
        Assert.Equal("Home Team", setup.HomeTeam.Name);
        Assert.Equal(2, setup.HomeTeam.Players.Count);
        Assert.Equal("10", setup.HomeTeam.Players[0].ShirtNumberText);
        Assert.Equal(string.Empty, setup.HomeTeam.Players[1].ShirtNumberText);
        Assert.Single(setup.Periods);
        Assert.Equal("0", setup.Periods[0].StartFrameText);
        Assert.Equal("499", setup.Periods[0].EndFrameText);
        Assert.Equal(PlayDirectionOption.TowardG2, setup.Periods[0].HomeDirection);
        Assert.Equal(PlayDirectionOption.TowardG1, setup.Periods[0].AwayDirection);

        await project.CloseAsync();
    });

    [Fact]
    public Task Eyedropper_command_and_color_picker_update_team_kit_colors() => Sta.RunAsync(async () =>
    {
        var videoFile = Abs("eyedrop.mp4");
        File.WriteAllBytes(videoFile, [5, 4, 3, 2]);
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(videoFile)));

        var project = new ProjectViewModel(
            new ProjectStoreOpener(),
            new RecentProjectsStore(Abs("recent2.json")),
            new DummyProjectPicker(),
            new DummyVideoPicker(),
            ProjectFolderAdvisor.Default,
            new FakeVerifier(hash, frameCount: 100));
        using var player = new FakeVideoPlayer(320, 180, 100, 25, 1);
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        var savedTeams = new SavedTeamsStore(Abs("teams2.json"));
        using var setup = new MatchSetupViewModel(project, video, savedTeams);

        var info = await player.OpenAsync(videoFile, null, CancellationToken.None);
        await video.OnOpenedAsync(info);
        await Sta.DrainAsync();

        // Trigger eyedropper for Home Primary, click inside MarkerA (solid RGB 225,225,225).
        setup.HomeTeam.EyedropPrimaryCommand.Execute(null);
        Assert.True(setup.IsEyedropperActive);
        var marker = FakeFrameRenderer.MarkerPixels(FakeFrameRenderer.MarkerA, 320, 180);
        Assert.True(video.HandleFrameClick(marker.X + (marker.Width / 2.0), marker.Y + (marker.Height / 2.0)));
        Assert.False(setup.IsEyedropperActive);
        Assert.Equal(new Rgb(225, 225, 225), setup.HomeTeam.KitPrimary);

        // Open custom color picker for Away Secondary, set color, then clear to UNKNOWN.
        setup.AwayTeam.PickSecondaryCommand.Execute(null);
        Assert.True(setup.IsColorPickerOpen);
        setup.PickerColor = new Rgb(12, 34, 56);
        Assert.Equal(new Rgb(12, 34, 56), setup.AwayTeam.KitSecondary);
        setup.CloseColorPickerCommand.Execute(null);
        Assert.False(setup.IsColorPickerOpen);
        setup.AwayTeam.ClearSecondaryCommand.Execute(null);
        Assert.Null(setup.AwayTeam.KitSecondary);

        // Render MatchSetupView on STA thread in both themes and languages.
        Theming.ThemeManager.Apply(System.Windows.Application.Current.Resources, Theming.ThemeKind.Dark);
        var view = new MatchSetupView { DataContext = setup };
        view.Measure(new System.Windows.Size(1280, 800));
        view.Arrange(new System.Windows.Rect(0, 0, 1280, 800));
        view.UpdateLayout();
        Theming.ThemeManager.Apply(System.Windows.Application.Current.Resources, Theming.ThemeKind.Light);
        view.UpdateLayout();
        Theming.ThemeManager.Apply(System.Windows.Application.Current.Resources, Theming.ThemeKind.Dark);
    });

    private static VerifiedVideo MakeVerified(string hex, long frameCount = 1500)
    {
        var ctor = typeof(VerifiedVideo).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
            .Single(c => c.GetParameters().Length == 12);
        return (VerifiedVideo)ctor.Invoke(
        [
            VideoId.Parse(hex), 1280, 720, frameCount, new string('c', 64), 1, 30000, 30000, 1001, true, TimeSpan.FromSeconds(50).Ticks, Known.Of(frameCount),
        ]);
    }

    private sealed class FakeVerifier(string hex, long frameCount) : IVideoVerifier
    {
        public Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken) =>
            Task.FromResult(MakeVerified(hex, frameCount));
    }

    private sealed class DummyProjectPicker : IProjectFilePicker
    {
        public string? PickNewProjectPath(string title, string filter, string initialFolder, string suggestedFileName) => null;
        public string? PickOpenProjectPath(string title, string filter, string initialFolder) => null;
    }

    private sealed class DummyVideoPicker : IFilePicker
    {
        public string? PickVideoFile(string title, string filter) => null;
    }
}

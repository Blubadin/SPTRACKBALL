using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Timeline;
using Sptb.Domain;
using Sptb.Media.Playback;
using Sptb.Storage;
using Xunit;
using DomainMatch = Sptb.Domain.Match;

namespace Sptb.Desktop.Tests;

/// <summary>T33 (F-33): a main kit colour the user did not pick is UNKNOWN everywhere: never invented, never sent to the CV, and drawn with a theme colour.</summary>
public sealed class KitUnknownTests
{
    private static readonly Known<Rgb> Unpicked = Known.Unknown<Rgb>(UnknownReason.NotTagged);

    private static async Task<MatchSetupViewModel> NewSetupAsync(TagPageViewModelTests.TagRig rig, string teamsFileName = "teams.json")
    {
        var teamsFile = Path.Combine(Path.GetDirectoryName(rig.VideoFilePath)!, teamsFileName);
        var setup = new MatchSetupViewModel(rig.Project, rig.Video, new SavedTeamsStore(teamsFile));
        if (setup.PendingLoad is { } load)
        {
            await load;
        }

        await Sta.DrainAsync();
        return setup;
    }

    private static async Task WaitForSavedTeamsAsync(MatchSetupViewModel setup, int count)
    {
        for (var i = 0; i < 100 && setup.SavedTeams.Count < count; i++)
        {
            await Sta.DrainAsync();
            await Task.Delay(20);
        }

        Assert.Equal(count, setup.SavedTeams.Count);
    }

    // ------------------------------------------------------------------ Match Setup

    [Fact]
    public Task A_new_match_setup_starts_with_both_main_kit_colours_unknown_and_says_so_in_thai_and_english() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        using var setup = await NewSetupAsync(rig);

        foreach (var team in new[] { setup.HomeTeam, setup.AwayTeam })
        {
            Assert.Null(team.KitPrimary);
            Assert.False(team.HasKitPrimary);
            Assert.Equal(Unpicked, team.ToDomainTeam().KitPrimary);
            Assert.Equal(Unpicked, team.ToDomainTeam().KitSecondary);
        }

        var before = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.Thai;
            Assert.Contains("ยังไม่ได้เลือกสี", setup.HomeTeam.KitPrimaryText, StringComparison.Ordinal);
            Loc.Instance.Language = AppLanguage.English;
            Assert.Contains("not picked", setup.HomeTeam.KitPrimaryText, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Loc.Instance.Language = before;
        }

        // The swatch is a hatched pattern, not a colour of a team (and never black/invented).
        Assert.IsNotType<SolidColorBrush>(setup.HomeTeam.KitPrimaryBrush);
        Assert.True(setup.HomeTeam.KitPrimaryBrush.IsFrozen);
        Assert.False(string.IsNullOrEmpty(setup.HomeTeam.PrimaryClearId));
    });

    [Fact]
    public Task Picking_a_main_colour_makes_it_known_and_clearing_it_makes_it_unknown_again() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        using var setup = await NewSetupAsync(rig);

        setup.HomeTeam.PickPrimaryCommand.Execute(null);
        Assert.True(setup.IsColorPickerOpen);
        Assert.Null(setup.HomeTeam.KitPrimary); // just opening the picker picks nothing
        Assert.Equal(new Rgb(0x80, 0x80, 0x80), setup.PickerColor); // and shows a neutral grey, not a colour that looks chosen
        setup.PickerColor = new Rgb(12, 34, 56);
        setup.CloseColorPickerCommand.Execute(null);

        Assert.Equal(new Rgb(12, 34, 56), setup.HomeTeam.KitPrimary);
        Assert.True(setup.HomeTeam.HasKitPrimary);
        Assert.Equal(Known.Of(new Rgb(12, 34, 56)), setup.HomeTeam.ToDomainTeam().KitPrimary);
        Assert.Null(setup.AwayTeam.KitPrimary);

        setup.HomeTeam.ClearPrimaryCommand.Execute(null);
        Assert.Null(setup.HomeTeam.KitPrimary);
        Assert.Equal(Unpicked, setup.HomeTeam.ToDomainTeam().KitPrimary);
    });

    [Fact]
    public Task Opening_the_secondary_picker_while_the_main_colour_is_unknown_does_not_invent_a_secondary_colour() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        using var setup = await NewSetupAsync(rig);

        setup.AwayTeam.PickSecondaryCommand.Execute(null);
        Assert.True(setup.IsColorPickerOpen);
        Assert.Null(setup.AwayTeam.KitSecondary);

        // With a picked main colour the secondary picker still starts from it (the old behaviour).
        setup.CloseColorPickerCommand.Execute(null);
        setup.AwayTeam.KitPrimary = new Rgb(50, 60, 70);
        setup.AwayTeam.PickSecondaryCommand.Execute(null);
        Assert.Equal(new Rgb(50, 60, 70), setup.AwayTeam.KitSecondary);
    });

    [Fact]
    public Task Saving_a_match_without_picking_colours_stores_unknown_and_reopening_shows_unknown() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        using (var setup = await NewSetupAsync(rig))
        {
            setup.MatchTitle = "Cup final";
            setup.HomeTeam.Name = "Red Team";
            setup.HomeTeam.ShortName = "RED";
            setup.AwayTeam.Name = "Blue Team";
            setup.AwayTeam.ShortName = "BLU";
            setup.AwayTeam.KitPrimary = new Rgb(10, 20, 200); // only the away colour is picked
            await setup.SaveCommand.ExecuteAsync();
            Assert.False(setup.HasError);
        }

        var store = rig.Project.Store!;
        var match = Assert.Single(store.ListMatches());
        Assert.Equal(Unpicked, store.GetTeam(match.HomeTeamId)!.KitPrimary);
        Assert.Equal(Known.Of(new Rgb(10, 20, 200)), store.GetTeam(match.AwayTeamId)!.KitPrimary);

        using var again = await NewSetupAsync(rig);
        Assert.Null(again.HomeTeam.KitPrimary);
        Assert.Equal(new Rgb(10, 20, 200), again.AwayTeam.KitPrimary);
    });

    [Fact]
    public Task A_team_from_the_library_keeps_its_saved_colour_and_an_entry_without_a_colour_loads_as_unknown() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        var teamsFile = Path.Combine(Path.GetDirectoryName(rig.VideoFilePath)!, "library.json");
        var oldId = Guid.NewGuid();
        var newId = Guid.NewGuid();

        // A file exactly as the previous build wrote it (the main colour is always an object), plus an entry saved now without a colour.
        await File.WriteAllTextAsync(teamsFile, $$"""
            {"Teams":[
              {"Id":"{{oldId}}","Name":"Old Team","ShortName":"OLD","KitPrimary":{"R":220,"G":30,"B":30},"KitSecondary":null,"GoalkeeperKit":null,"Players":[]},
              {"Id":"{{newId}}","Name":"New Team","ShortName":"NEW","KitPrimary":null,"KitSecondary":null,"GoalkeeperKit":null,"Players":[]}
            ]}
            """);
        var store = new SavedTeamsStore(teamsFile);
        var entries = store.Load();
        Assert.Equal(new Rgb(220, 30, 30), entries.Single(e => e.Id == oldId).KitPrimary);
        Assert.Null(entries.Single(e => e.Id == newId).KitPrimary);

        using var setup = new MatchSetupViewModel(rig.Project, rig.Video, store);
        await WaitForSavedTeamsAsync(setup, 2);
        setup.SelectedSavedTeam = setup.SavedTeams.Single(t => t.Id == oldId);
        setup.LoadSavedIntoHomeCommand.Execute(null);
        Assert.Equal(new Rgb(220, 30, 30), setup.HomeTeam.KitPrimary);
        setup.SelectedSavedTeam = setup.SavedTeams.Single(t => t.Id == newId);
        setup.LoadSavedIntoAwayCommand.Execute(null);
        Assert.Null(setup.AwayTeam.KitPrimary);

        // Saving a team without a main colour into the library and reading it back keeps it unknown.
        var entry = setup.AwayTeam.ToSavedTeamEntry(Guid.NewGuid());
        store.Save(entry);
        Assert.Null(store.Load().Single(e => e.Id == entry.Id).KitPrimary);
        Assert.Contains("\"KitPrimary\": null", File.ReadAllText(teamsFile), StringComparison.Ordinal);
    });

    // ------------------------------------------------------------------ the placeholder match that Tag makes

    [Fact]
    public Task The_placeholder_teams_made_by_tag_have_unknown_main_colours_and_match_setup_shows_them_unknown() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        await rig.Video.GoToFrameAsync(10);
        await Sta.DrainAsync();
        Assert.True(rig.Vm.HandlePreviewKeyDown(Key.D6, ModifierKeys.None, false, false, false));
        rig.Vm.HandleKeyUp(Key.D6);
        await rig.Vm.FlushPendingWritesAsync();

        var store = rig.Project.Store!;
        var placeholder = Assert.Single(store.ListMatches());
        Assert.True(ActiveMatchResolver.IsPlaceholder(placeholder));
        Assert.Equal(Unpicked, store.GetTeam(placeholder.HomeTeamId)!.KitPrimary);
        Assert.Equal(Unpicked, store.GetTeam(placeholder.AwayTeamId)!.KitPrimary);

        using var setup = await NewSetupAsync(rig);
        Assert.Null(setup.HomeTeam.KitPrimary);
        Assert.Null(setup.AwayTeam.KitPrimary);

        // Tag, Timeline (by team) and Review Tracks all work on the placeholder without throwing.
        rig.Vm.Timeline.GroupMode = TimelineGroupMode.ByTeam;
        Assert.NotEmpty(rig.Vm.Timeline.Rows);
        var context = Review.ReviewTracksConfigFactory.ReadMatchContext(store);
        Assert.False(context.HasConfiguredMatch);
        var built = Review.ReviewTracksConfigFactory.Build(ReviewTracksConfigAndCacheTests.MakeVerified(frames: 1000), context);
        Assert.False(built.SendsTeamReferences);
    });

    [Fact]
    public Task A_placeholder_made_by_the_previous_build_has_its_invented_orange_and_blue_shown_as_unknown_in_match_setup() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        var store = rig.Project.Store!;
        var placeholder = await Task.Run(() => ActiveMatchResolver.EnsureActiveMatch(store, "test"));
        await Task.Run(() =>
        {
            // What the previous build wrote: a made-up colour for each placeholder team.
            store.SaveTeam(store.GetTeam(placeholder.HomeTeamId)! with { KitPrimary = Known.Of(ActiveMatchResolver.LegacyPlaceholderHomeKit) }, "test");
            store.SaveTeam(store.GetTeam(placeholder.AwayTeamId)! with { KitPrimary = Known.Of(ActiveMatchResolver.LegacyPlaceholderAwayKit) }, "test");
        });

        using var setup = await NewSetupAsync(rig);
        Assert.Null(setup.HomeTeam.KitPrimary);
        Assert.Null(setup.AwayTeam.KitPrimary);

        // A colour a person chose on a REAL match is never hidden, even if it equals the old made-up value.
        using var real = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        var realStore = real.Project.Store!;
        var home = Guid.NewGuid();
        var away = Guid.NewGuid();
        await Task.Run(() =>
        {
            realStore.SaveTeam(NewTeam(home, "Orange", Known.Of(ActiveMatchResolver.LegacyPlaceholderHomeKit)), "test");
            realStore.SaveTeam(NewTeam(away, "Sky", Known.Of(ActiveMatchResolver.LegacyPlaceholderAwayKit)), "test");
            realStore.SaveMatch(NewMatch("Real", home, away), "test");
        });
        using var realSetup = await NewSetupAsync(real);
        Assert.Equal(ActiveMatchResolver.LegacyPlaceholderHomeKit, realSetup.HomeTeam.KitPrimary);
        Assert.Equal(ActiveMatchResolver.LegacyPlaceholderAwayKit, realSetup.AwayTeam.KitPrimary);
    });

    private static Team NewTeam(Guid id, string name, Known<Rgb> primary) => new()
    {
        Id = id,
        Name = name,
        ShortName = name[..3].ToUpperInvariant(),
        KitPrimary = primary,
        KitSecondary = Unpicked,
        GoalkeeperKit = Unpicked,
        IsSavedForReuse = false,
    };

    private static DomainMatch NewMatch(string title, Guid home, Guid away) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
        Competition = Known.Unknown<string>(UnknownReason.NotTagged),
        Venue = Known.Unknown<string>(UnknownReason.NotTagged),
        PitchLength = Known.Unknown<double>(UnknownReason.NotTagged),
        PitchWidth = Known.Unknown<double>(UnknownReason.NotTagged),
        HomeTeamId = home,
        AwayTeamId = away,
    };

    // ------------------------------------------------------------------ drawing

    [Fact]
    public Task The_timeline_draws_a_team_row_of_an_unknown_kit_in_the_neutral_colour_never_a_team_token_and_a_known_kit_with_its_own_colour() => Sta.RunAsync(async () =>
    {
        await Task.CompletedTask;
        // The dark theme's Team.A is the orange #FF9E4A that builds before T33 invented for a team: an unknown colour must not look like it.
        var resources = Application.Current!.Resources;
        var hadA = resources.Contains("Team.A");
        var hadB = resources.Contains("Team.B");
        if (!hadA)
        {
            resources["Team.A"] = new SolidColorBrush(Color.FromRgb(0xFF, 0x9E, 0x4A));
        }

        if (!hadB)
        {
            resources["Team.B"] = new SolidColorBrush(Color.FromRgb(0x5C, 0xB8, 0xFF));
        }

        try
        {
            var tl = new TimelineViewModel((_, _) => { }, _ => { }, _ => Task.CompletedTask);
            var home = NewTeam(Guid.NewGuid(), "Home FC", Unpicked);
            var away = NewTeam(Guid.NewGuid(), "Away SC", Known.Of(new Rgb(40, 140, 255)));
            var match = NewMatch("Real", home.Id, away.Id);
            tl.GroupMode = TimelineGroupMode.ByTeam;
            tl.ApplyData(null, 0, match, home, away, [], [], [], Guid.NewGuid(), 1, [], [], new Dictionary<(Guid, int, string), CodeButton?>());

            var homeRow = tl.Rows.Single(r => r.Key == home.Id.ToString("D"));
            var awayRow = tl.Rows.Single(r => r.Key == away.Id.ToString("D"));
            var unassignedRow = tl.Rows.Single(r => r.Key == "UNASSIGNED");
            Assert.True(homeRow.AccentBrush.IsFrozen);
            Assert.Equal(unassignedRow.AccentBrush.Color, homeRow.AccentBrush.Color);
            Assert.NotEqual(((SolidColorBrush)resources["Team.A"]).Color, homeRow.AccentBrush.Color);
            Assert.Equal(Color.FromRgb(40, 140, 255), awayRow.AccentBrush.Color);

            // The other side too: an unknown away colour is neutral, not Team.B.
            var tl2 = new TimelineViewModel((_, _) => { }, _ => { }, _ => Task.CompletedTask);
            var away2 = NewTeam(Guid.NewGuid(), "Away SC", Unpicked);
            tl2.GroupMode = TimelineGroupMode.ByTeam;
            tl2.ApplyData(null, 0, match with { AwayTeamId = away2.Id }, home, away2, [], [], [], Guid.NewGuid(), 1, [], [], new Dictionary<(Guid, int, string), CodeButton?>());
            Assert.Equal(unassignedRow.AccentBrush.Color, tl2.Rows.Single(r => r.Key == away2.Id.ToString("D")).AccentBrush.Color);
        }
        finally
        {
            if (!hadA)
            {
                resources.Remove("Team.A");
            }

            if (!hadB)
            {
                resources.Remove("Team.B");
            }
        }
    });

    [Fact]
    public Task The_match_setup_page_draws_with_unknown_main_colours_in_both_themes_and_languages() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync(seedMatch: false);
        using var setup = await NewSetupAsync(rig);
        var before = Loc.Instance.Language;
        try
        {
            foreach (var language in new[] { AppLanguage.Thai, AppLanguage.English })
            {
                Loc.Instance.Language = language;
                foreach (var theme in new[] { Theming.ThemeKind.Dark, Theming.ThemeKind.Light })
                {
                    Theming.ThemeManager.Apply(Application.Current.Resources, theme);
                    var view = new MatchSetupView { DataContext = setup };
                    view.Measure(new Size(1280, 800));
                    view.Arrange(new Rect(0, 0, 1280, 800));
                    view.UpdateLayout();
                }
            }
        }
        finally
        {
            Loc.Instance.Language = before;
            Theming.ThemeManager.Apply(Application.Current.Resources, Theming.ThemeKind.Dark);
        }
    });

    // ------------------------------------------------------------------ the saved-teams file

    [Fact]
    public void The_saved_teams_file_writes_an_unknown_main_colour_as_null_and_reads_both_forms_back()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sptb-t33-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "teams.json");
            var store = new SavedTeamsStore(file);
            var unknownId = Guid.NewGuid();
            var knownId = Guid.NewGuid();
            store.Save(new SavedTeamEntry { Id = unknownId, Name = "A", ShortName = "A", KitPrimary = null });
            store.Save(new SavedTeamEntry { Id = knownId, Name = "B", ShortName = "B", KitPrimary = new Rgb(1, 2, 3) });

            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var teams = doc.RootElement.GetProperty("Teams").EnumerateArray().ToList();
            Assert.Equal(JsonValueKind.Null, teams.Single(t => t.GetProperty("Id").GetGuid() == unknownId).GetProperty("KitPrimary").ValueKind);
            Assert.Equal(JsonValueKind.Object, teams.Single(t => t.GetProperty("Id").GetGuid() == knownId).GetProperty("KitPrimary").ValueKind);

            var loaded = new SavedTeamsStore(file).Load();
            Assert.Null(loaded.Single(t => t.Id == unknownId).KitPrimary);
            Assert.Equal(new Rgb(1, 2, 3), loaded.Single(t => t.Id == knownId).KitPrimary);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

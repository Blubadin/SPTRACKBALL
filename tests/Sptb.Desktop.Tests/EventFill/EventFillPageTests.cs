using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Controls;
using Sptb.Desktop.EventFill;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Domain;
using Sptb.Storage;
using Xunit;
using Xunit.Abstractions;

namespace Sptb.Desktop.Tests.EventFill;

/// <summary>T19b part B with the real Tag page view model and in a real window.</summary>
public sealed class EventFillPageTests(ITestOutputHelper output)
{
    /// <summary>A page at frame 100 of a seeded video.</summary>
    private static async Task<(TagPageViewModelTests.TagRig Rig, EventFillSeed Seed)> SeededPageAsync()
    {
        var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        var seed = EventFillSeed.Apply(rig.Project.Store!, rig.Project.ProjectPath!, VideoId.Parse(rig.Video.Info!.VideoId));
        await rig.Video.GoToFrameAsync(100);
        await Sta.DrainAsync();
        await rig.Vm.ActivateAsync();
        rig.Vm.SelectedTemplate = rig.Vm.Templates.Single(t => t.Level == TemplateLevel.Standard);
        await rig.Vm.FlushPendingWritesAsync();
        return (rig, seed);
    }

    private static void TriggerPass(TagPageViewModel vm) => vm.TriggerButton(vm.VisibleButtons.Single(b => b.Code == "PASS"));

    [Fact]
    public Task Opening_the_panel_commits_the_open_picker_so_that_undo_reaches_the_start() => Sta.RunAsync(async () =>
    {
        var (rig, _) = await SeededPageAsync();
        using var owned = rig;
        var vm = rig.Vm;
        var store = rig.Project.Store!;
        TriggerPass(vm);
        TriggerPass(vm); // highlights the first outcome
        Assert.True(vm.IsOutcomePickerOpen);

        vm.EventFill.OpenCommand.Execute(null);
        Assert.False(vm.IsOutcomePickerOpen);
        await vm.EventFill.Running;
        vm.EventFill.SaveCommand.Execute(null);
        await vm.EventFill.Running;
        rig.OutcomeTimer.Fire();
        await vm.FlushPendingWritesAsync();
        var e = Assert.Single(store.ListEvents(vm.ActiveMatchId!.Value));
        Assert.True(e.Location.IsKnown);
        Assert.Equal("success", e.Outcome.Value);

        for (var i = 0; i < 4; i++)
        {
            vm.UndoCommand.Execute(null);
            await vm.FlushPendingWritesAsync();
            Assert.DoesNotContain("ST-UNDO", vm.StatusText ?? string.Empty, StringComparison.Ordinal);
        }

        Assert.Empty(store.ListEvents(vm.ActiveMatchId!.Value));
        Assert.Equal(StorageErrorCodes.NothingToUndo, Assert.Throws<StorageException>(() => store.Undo(Guid.NewGuid(), "user")).Code);
    });

    [Fact]
    public Task A_tag_that_closes_the_panel_while_a_save_plans_is_not_written_over_and_the_status_says_so() => Sta.RunAsync(async () =>
    {
        var (rig, seed) = await SeededPageAsync();
        using var owned = rig;
        var vm = rig.Vm;
        var e = seed.Add();
        vm.EventFill.OpenCommand.Execute(null);
        await vm.EventFill.Running;

        vm.EventFill.SaveCommand.Execute(null);
        var save = vm.EventFill.Running;
        TriggerPass(vm);
        Assert.False(vm.EventFill.IsOpen);
        await save;
        await vm.FlushPendingWritesAsync();

        Assert.True(vm.IsOutcomePickerOpen); // the person's picker is left alone
        Assert.False(rig.Project.Store!.GetEvent(e.Id)!.Location.IsKnown);
        Assert.Contains(vm.StatusText, new[] { Loc.Instance[Strings.TagFillNotSaved], Loc.Instance[Strings.TagFillChanged] });
    });

    [Fact]
    public Task Closing_the_program_while_a_save_plans_waits_for_it_and_an_open_panel_holds_nothing() => Sta.RunAsync(async () =>
    {
        var (rig, seed) = await SeededPageAsync();
        using var owned = rig;
        var vm = rig.Vm;
        var e = seed.Add();
        vm.EventFill.OpenCommand.Execute(null);
        Assert.False(vm.HasPendingWork); // loading
        await vm.EventFill.Running;
        Assert.False(vm.HasPendingWork); // open

        vm.EventFill.Replanning = _ => Thread.Sleep(500);
        vm.EventFill.SaveCommand.Execute(null);
        Assert.True(vm.HasPendingWork);
        Assert.Null(await vm.PrepareForShutdownAsync());

        Assert.True(rig.Project.Store!.GetEvent(e.Id)!.Location.IsKnown);
        Assert.False(vm.HasPendingWork);
    });

    [Fact]
    public Task A_save_that_never_finishes_planning_is_reported_by_the_close_and_writes_nothing() => Sta.RunAsync(async () =>
    {
        var (rig, seed) = await SeededPageAsync();
        using var owned = rig;
        var vm = rig.Vm;
        var e = seed.Add();
        vm.EventFill.OpenCommand.Execute(null);
        await vm.EventFill.Running;

        vm.EventFill.Replanning = cancel => cancel.WaitHandle.WaitOne(TimeSpan.FromMinutes(1));
        vm.EventFill.SaveCommand.Execute(null);
        var save = vm.EventFill.Running;

        Assert.Equal(Loc.Instance[Strings.TagShutdownTimeout], await vm.PrepareForShutdownAsync());
        await save;
        Assert.False(rig.Project.Store!.GetEvent(e.Id)!.Location.IsKnown);
    });

    [Theory]
    [InlineData(ThemeKind.Dark)]
    [InlineData(ThemeKind.Light)]
    public Task The_recompute_checkbox_is_written_in_the_theme_text_colour(ThemeKind theme) => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, theme);
        using var vm = new EventFillViewModel(new EventFillHost(() => null, () => null, _ => Task.CompletedTask, _ => Task.CompletedTask, _ => string.Empty, "user"));
        var panel = new EventFillPanel { DataContext = vm };
        var window = Host(panel);
        try
        {
            vm.Open();
            window.Show();
            await Sta.DrainAsync();
            var box = Descendants(panel).OfType<CheckBox>().Single(c => AutomationProperties.GetAutomationId(c) == "Tag.EventFill.Recompute");
            var text = Assert.IsType<SolidColorBrush>(panel.FindResource("Text.Primary"));
            Assert.Equal(text.Color, Assert.IsType<SolidColorBrush>(box.Foreground).Color);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task Undo_and_redo_plan_the_open_panel_again_and_drop_the_saved_line() => Sta.RunAsync(async () =>
    {
        var (rig, seed) = await SeededPageAsync();
        using var owned = rig;
        var vm = rig.Vm;
        seed.Add();
        vm.EventFill.OpenCommand.Execute(null);
        await vm.EventFill.Running;
        vm.EventFill.SaveCommand.Execute(null);
        await vm.EventFill.Running;
        var saved = vm.EventFill.MessageText;
        Assert.False(vm.EventFill.CanSave);

        vm.UndoCommand.Execute(null);
        await vm.FlushPendingWritesAsync();
        await vm.EventFill.Running;
        Assert.True(vm.EventFill.CanSave); // the row says it will fill again
        Assert.NotEqual(saved, vm.EventFill.MessageText);

        vm.RedoCommand.Execute(null);
        await vm.FlushPendingWritesAsync();
        await vm.EventFill.Running;
        Assert.False(vm.EventFill.CanSave);
    });

    [Fact]
    public Task An_undo_while_a_save_plans_leaves_the_save_to_say_how_it_ended() => Sta.RunAsync(async () =>
    {
        var (rig, seed) = await SeededPageAsync();
        using var owned = rig;
        var vm = rig.Vm;
        var first = seed.Add();
        seed.Add(150);
        vm.EventFill.OpenCommand.Execute(null);
        await vm.EventFill.Running;

        vm.EventFill.Replanning = _ => Thread.Sleep(1000);
        vm.EventFill.SaveCommand.Execute(null);
        var save = vm.EventFill.Running;
        vm.UndoCommand.Execute(null); // takes the second event back
        await vm.FlushPendingWritesAsync();
        await save;

        Assert.True(vm.EventFill.IsOpen);
        Assert.Equal(Loc.Instance[Strings.TagFillChanged], vm.EventFill.MessageText);
        Assert.False(rig.Project.Store!.GetEvent(first.Id)!.Location.IsKnown);
    });

    [Fact]
    public Task The_page_saves_in_its_own_queue_marks_CV_filled_and_explains_a_refused_redo() => Sta.RunAsync(async () =>
    {
        using var rig = await TagPageViewModelTests.TagRig.CreateAsync();
        var store = rig.Project.Store!;
        var videoId = VideoId.Parse(rig.Video.Info!.VideoId);
        var seed = EventFillSeed.Apply(store, rig.Project.ProjectPath!, videoId);
        var e = seed.Add();
        var vm = rig.Vm;
        await vm.ActivateAsync();

        vm.EventFill.OpenCommand.Execute(null);
        await vm.EventFill.Running;
        vm.EventFill.SaveCommand.Execute(null);
        await vm.EventFill.Running;
        await vm.FlushPendingWritesAsync();

        var row = Assert.Single(vm.RecentEvents);
        Assert.Equal(string.Format(CultureInfo.InvariantCulture, Loc.Instance[Strings.TagFillCvFilled], "10.0", "20.0"), row.LocationButtonText);
        row.EditLocationCommand.Execute(null);
        Assert.True(vm.MiniPitch.IsCvFilled);
        vm.MiniPitch.Skip();

        vm.UndoCommand.Execute(null);
        await vm.FlushPendingWritesAsync();
        Assert.False(store.GetEvent(e.Id)!.Location.IsKnown);

        store.DeleteTrack(new DeleteTrackCommand(Guid.NewGuid(), Guid.NewGuid(), "user", seed.Tracks[0]));
        vm.RedoCommand.Execute(null);
        await vm.FlushPendingWritesAsync();
        Assert.False(store.GetEvent(e.Id)!.Location.IsKnown);
        Assert.Contains(Loc.Instance[Strings.TagFillUndoTrack], vm.StatusText, StringComparison.Ordinal);

        Assert.False(vm.EventFill.IsOpen);
        vm.EventFill.OpenCommand.Execute(null);
        await vm.EventFill.Running;
        vm.RedoCommand.Execute(null);
        await vm.FlushPendingWritesAsync();
        Assert.Equal(Loc.Instance[Strings.TagFillUndoTrack], vm.EventFill.MessageText); // said in the panel too

        // a person's tap over a CV location is a person's location again
        store.UndoTrackEdit(Guid.NewGuid(), "user");
        vm.RedoCommand.Execute(null);
        await vm.FlushPendingWritesAsync();
        Assert.True(vm.EventFill.IsOpen);
        Assert.Single(vm.RecentEvents).EditLocationCommand.Execute(null);
        Assert.False(vm.EventFill.IsOpen); // it would hide the mini-pitch
        vm.MiniPitch.ConfirmClick(new PitchPoint(30, 30));
        await vm.FlushPendingWritesAsync();
        Assert.Equal(Known.Of(Source.Human), store.GetEvent(e.Id)!.LocationSource);
        Assert.Equal("(30.0, 30.0)", Assert.Single(vm.RecentEvents).LocationButtonText);

        // the panel does not survive another video or project
        vm.EventFill.OpenCommand.Execute(null);
        rig.Video.Clear();
        Assert.False(vm.EventFill.IsOpen);
    });

    [Fact]
    public Task The_panel_names_an_unidentified_track_and_disables_its_row_buttons_while_busy() => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        using var project = new SyntheticMatchProject(trackCount: 0, frameCount: 600);
        var seed = EventFillSeed.Apply(project.Store, project.ProjectPath, project.VideoId, 2, 600);
        project.Store.SetTrackIdentity(seed.Tracks[0], Known.Of(TrackRole.Player), Known.Of(seed.Home), Known.Unknown<Guid>(UnknownReason.NotTagged), "user");
        seed.ClaimProjection();
        seed.Add(100, "SHOT");
        using var vm = new EventFillViewModel(new EventFillHost(
            () => project.Store, () => project.VideoId, work => { work(project.Store); return Task.CompletedTask; }, _ => Task.CompletedTask, frame => frame.ToString(CultureInfo.InvariantCulture), "user"));
        var panel = new EventFillPanel { DataContext = vm };
        var window = Host(panel);
        try
        {
            window.Show();
            vm.Open();
            await vm.Running;
            await Sta.DrainAsync();
            var note = Descendants(panel).OfType<System.Windows.Controls.TextBlock>().Single(t => t.Text == Loc.Instance[Strings.TagFillIdentify]);
            Assert.True(note.IsVisible);
            var ask = Descendants(panel).OfType<System.Windows.Controls.Button>().Single(b => AutomationProperties.GetAutomationId(b) == AutomationIds.TagEventFillAsk(0));
            Assert.True(ask.IsEnabled);

            ask.Command.Execute(null);
            Assert.False(vm.IsIdle);
            Assert.False(Descendants(panel).OfType<System.Windows.Controls.CheckBox>().Single().IsEnabled);
            Assert.False(ask.IsEnabled);
            await Sta.DrainAsync();
            await vm.Running;
            await Sta.DrainAsync();
            Assert.True(vm.IsIdle);
        }
        finally
        {
            window.Close();
        }
    });

    private static Window Host(FrameworkElement content) => new()
    {
        Content = content,
        Width = 500,
        Height = 800,
        ShowInTaskbar = false,
        ShowActivated = false,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -10000,
        Top = -10000,
    };

    private static IEnumerable<FrameworkElement> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element) yield return element;
            foreach (var below in Descendants(child)) yield return below;
        }
    }

    [Fact]
    [Trait("Category", "Perf")]
    public Task Five_hundred_events_on_a_full_match_show_within_5_s_and_hold_the_window_250_ms_on_first_open_80_ms_after() => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        using var project = new SyntheticMatchProject(trackCount: 0, frameCount: SyntheticMatchProject.FrameCount);
        var seed = EventFillSeed.Apply(project.Store, project.ProjectPath, project.VideoId, SyntheticMatchProject.TrackCount, SyntheticMatchProject.FrameCount);
        for (var i = 0; i < 500; i++)
        {
            seed.Add(100 + (i * 160), i % 5 == 0 ? "SHOT" : "PASS");
        }

        using var vm = new EventFillViewModel(new EventFillHost(
            () => project.Store, () => project.VideoId, work => { work(project.Store); return Task.CompletedTask; }, _ => Task.CompletedTask,
            frame => frame.ToString(CultureInfo.InvariantCulture), "user"));
        var panel = new EventFillPanel { DataContext = vm };
        var window = Host(panel);
        try
        {
            window.Show();
            await Sta.DrainAsync();
            GC.Collect(); // the garbage of generating the project is not the panel's
            var measured = new List<(double Seconds, double Held)>();
            for (var round = 1; round <= 3; round++)
            {
                var longest = 0.0;
                var total = Stopwatch.StartNew();
                var beat = Stopwatch.StartNew();
                vm.Open();
                longest = Math.Max(longest, beat.Elapsed.TotalMilliseconds);
                beat.Restart();
                var shown = false;
                while (!shown && total.Elapsed < TimeSpan.FromSeconds(30))
                {
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    if (vm.Rows.Count == 500)
                    {
                        window.UpdateLayout();
                        shown = true;
                    }

                    longest = Math.Max(longest, beat.Elapsed.TotalMilliseconds);
                    beat.Restart();
                }

                var seconds = total.Elapsed.TotalSeconds;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"round {round}: shown in {seconds:F2} s, UI thread held at most {longest:F1} ms"));
                Assert.True(shown);
                measured.Add((seconds, longest));

                var realized = Descendants(panel).Select(AutomationProperties.GetAutomationId).Where(id => id.StartsWith("Tag.EventFill.Row", StringComparison.Ordinal)).ToList();
                Assert.Contains(AutomationIds.TagEventFillRow(0), realized);
                Assert.DoesNotContain(AutomationIds.TagEventFillRow(499), realized); // virtualized
                vm.Close();
                await Sta.DrainAsync();
            }

            Assert.All(measured, m => Assert.True(m.Seconds <= 5, $"shown in {m.Seconds:F2} s"));
            Assert.True(measured[0].Held <= 250, $"first open held the UI thread {measured[0].Held:F1} ms"); // F-62: the first open may hold longer
            Assert.All(measured.Skip(1), m => Assert.True(m.Held <= 80, $"UI thread held {m.Held:F1} ms"));
        }
        finally
        {
            window.Close();
        }
    });
}

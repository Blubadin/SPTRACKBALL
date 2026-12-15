using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Sptb.Analytics.Tagging;
using Sptb.Analytics.Tests.Tagging;
using Sptb.Analytics.Tests.Tracking;
using Sptb.Analytics.Tracking;
using Sptb.Desktop.Analyze;
using Sptb.Desktop.Export;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Theming;
using Sptb.Domain;
using Sptb.Media;
using Sptb.Storage;
using Sptb.Storage.Export;
using Xunit;
using Xunit.Abstractions;
using static Sptb.Analytics.Tests.Tagging.TagFixtures;
using static Sptb.Analytics.Tests.Tracking.TrackFixtures;

namespace Sptb.Desktop.Tests;

/// <summary>
/// T21b: when the "from tracks" tab recalculates, that an old result never replaces a new one, the speed zone editor (validation, persistence, old projects), the export of the same numbers,
/// the speed of opening the tab on a full match, and how the tab looks and shows up in the automation tree.
/// </summary>
public sealed class TrackAnalyzeBehaviourTests(ITestOutputHelper output)
{
    private static string Dash => TrackAnalyzeViewBuilder.Dash;

    // ------------------------------------------------------------------ recalculation and stale results

    private static (TrackAnalyzeViewModel Vm, Func<int> Loads) Counting(TrackStatsInput input, Func<TrackStatsInput, TrackStatsOptions, TrackStatsResult>? compute = null)
    {
        var loads = 0;
        var vm = new TrackAnalyzeViewModel(null, () =>
        {
            Interlocked.Increment(ref loads);
            return new TrackAnalyzeLoaded(input, TrackAnalyzeSettingsValues.Default);
        }, compute)
        {
            DataChangeDebounce = TimeSpan.Zero,
        };
        return (vm, () => Volatile.Read(ref loads));
    }

    [Fact]
    public Task Entering_the_tab_reads_the_project_and_leaving_it_stops_the_live_updates() => Sta.RunAsync(async () =>
    {
        var (vm, loads) = Counting(TrackAnalyzeViewModelTests.Data());
        using var _ = vm;
        Assert.Equal(0, loads());
        await vm.ActivateAsync();
        Assert.Equal(1, loads());
        await vm.ActivateAsync(); // entering again always reads again: edits made on other pages are picked up
        Assert.Equal(2, loads());

        vm.Deactivate();
        await vm.NotifyDataChanged(TrackDataChange.CvImport);
        await Sta.DrainAsync();
        await vm.WhenIdleAsync();
        Assert.Equal(2, loads()); // a tab that is not shown reads when it is shown next
    });

    [Theory]
    [InlineData(TrackDataChange.PitchPositions)]
    [InlineData(TrackDataChange.Tracks)]
    [InlineData(TrackDataChange.CvImport)]
    [InlineData(TrackDataChange.MatchSetup)]
    public Task A_change_of_the_data_while_the_tab_is_shown_reads_and_calculates_again(TrackDataChange kind) => Sta.RunAsync(async () =>
    {
        var (vm, loads) = Counting(TrackAnalyzeViewModelTests.Data());
        using var _ = vm;
        await vm.ActivateAsync();
        var computes = vm.ComputeCount;
        await vm.NotifyDataChanged(kind);
        await Sta.DrainAsync();
        await vm.WhenIdleAsync();
        Assert.Equal(2, loads());
        Assert.Equal(computes + 1, vm.ComputeCount);
        Assert.Equal(2, vm.AppliedCount);
    });

    [Fact]
    public Task Many_changes_in_a_row_are_merged_into_one_run() => Sta.RunAsync(async () =>
    {
        var (vm, loads) = Counting(TrackAnalyzeViewModelTests.Data());
        using var _ = vm;
        vm.DataChangeDebounce = TimeSpan.FromMilliseconds(150);
        await vm.ActivateAsync();
        var tasks = Enumerable.Range(0, 200).Select(_ => vm.NotifyDataChanged(TrackDataChange.PitchPositions)).ToList();
        await Task.WhenAll(tasks);
        await Sta.DrainAsync();
        await vm.WhenIdleAsync();
        Assert.Equal(2, loads());
    });

    [Fact]
    public Task A_change_of_the_filter_calculates_again_without_reading_and_a_change_of_the_sort_or_choice_does_neither() => Sta.RunAsync(async () =>
    {
        var (vm, loads) = Counting(TrackAnalyzeViewModelTests.Data());
        using var _ = vm;
        await vm.ActivateAsync();
        Assert.Equal((1, 1), (loads(), vm.ComputeCount));

        vm.IncludeReferees = true;
        await vm.WhenIdleAsync();
        Assert.Equal((1, 2), (loads(), vm.ComputeCount));

        vm.SortCommand.Execute("Name");
        await vm.WhenIdleAsync();
        vm.SelectedMetric = vm.MetricChoices[1];
        await vm.WhenIdleAsync();
        Assert.Equal((1, 2), (loads(), vm.ComputeCount));
        Assert.Equal(ShapeMetric.Length, Enum.Parse<ShapeMetric>(vm.SelectedMetric!.Key));
    });

    [Fact]
    public Task Changing_the_language_builds_the_texts_again_without_calculating() => Sta.RunAsync(async () =>
    {
        var old = Loc.Instance.Language;
        try
        {
            Loc.Instance.Language = AppLanguage.English;
            var (vm, loads) = Counting(TrackAnalyzeViewModelTests.Data());
            using var _ = vm;
            await vm.ActivateAsync();
            var english = vm.Headers[2].Text;
            Loc.Instance.Language = AppLanguage.Thai;
            await Sta.DrainAsync();
            await vm.WhenIdleAsync();
            Assert.NotEqual(english, vm.Headers[2].Text);
            Assert.Equal(Loc.Instance.Get(Strings.TrackAnalyzeColObserved), vm.Headers[2].Text);
            Assert.Equal((1, 1), (loads(), vm.ComputeCount));
        }
        finally
        {
            Loc.Instance.Language = old;
        }
    });

    [Fact]
    public Task An_old_result_never_replaces_a_newer_one() => Sta.RunAsync(async () =>
    {
        // The second calculation is held until a newer request has arrived: when it is released its result must be thrown away.
        var input = TrackAnalyzeViewModelTests.Data();
        using var gate = new ManualResetEventSlim(false);
        using var entered = new ManualResetEventSlim(false);
        var calls = 0;
        var (vm, _) = Counting(input, (i, o) =>
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                entered.Set();
                gate.Wait();
            }

            return TrackStatsCalculator.Compute(i, o);
        });
        using var __ = vm;
        await vm.ActivateAsync();
        var shown = new List<int>();
        vm.ViewApplied += (_, _) => shown.Add(vm.Rows.Count(r => !r.IsTeamTotal));

        var slow = vm.RefreshAsync(); // calculation 2: all people, held
        await Task.Run(() => Assert.True(entered.Wait(TimeSpan.FromSeconds(10))));
        vm.SelectedTeam = vm.TeamOptions.First(o => o.Key == "t:" + Away.ToString("N")); // request 3 arrives while 2 is running
        gate.Set();
        await slow;
        await vm.WhenIdleAsync();

        var expected = TrackStatsCalculator.Compute(input with { Filter = new TrackStatsFilter { Team = Selector.Is(Away) } }).Subjects.Count;
        Assert.Equal(expected, vm.Rows.Count(r => !r.IsTeamTotal));
        Assert.Equal([expected], shown); // the held result (every team) was never put on the page
        Assert.Equal(3, vm.ComputeCount);
    });

    [Fact]
    public Task A_failed_run_is_shown_and_the_next_run_reads_again() => Sta.RunAsync(async () =>
    {
        var input = TrackAnalyzeViewModelTests.Data();
        var fail = true;
        var vm = new TrackAnalyzeViewModel(null, () => fail ? throw new InvalidOperationException("disk gone") : new TrackAnalyzeLoaded(input, TrackAnalyzeSettingsValues.Default));
        using var _ = vm;
        await vm.ActivateAsync();
        Assert.True(vm.HasError);
        Assert.Equal(Loc.Instance.Get(Strings.TrackAnalyzeFailed), vm.ErrorText);
        Assert.Equal("disk gone", vm.ErrorDetailText);

        fail = false;
        await vm.RefreshAsync();
        Assert.False(vm.HasError);
        Assert.True(vm.HasData);
    });

    [Fact]
    public Task A_click_on_a_chart_point_opens_that_frame_in_the_video_and_a_failure_is_said() => Sta.RunAsync(async () =>
    {
        var tracks = new List<TrackWithPoints>();
        for (var n = 1; n <= 8; n++)
        {
            var t = MakeTrack(n);
            tracks.Add(With(t, Points(t, 0, 500, i => (20 + (n * 8), 10 + (n * 5) + (2 * Math.Sin(i / 50.0))))));
        }

        var (vm, _) = Counting(TrackFixtures.Input(tracks));
        using var _ = vm;
        await vm.ActivateAsync();
        var point = vm.Shape.Data!.Series[0].Points.First(p => p.Y is not null);
        (VideoId, long)? opened = null;
        vm.JumpHandler = (v, f) =>
        {
            opened = (v, f);
            return Task.FromResult(true);
        };
        Assert.True(await vm.JumpAsync(point));
        Assert.Equal((point.VideoId, point.Frame), opened);
        Assert.False(vm.HasJumpText);

        vm.JumpHandler = (_, _) => Task.FromResult(false);
        Assert.False(await vm.JumpAsync(point));
        Assert.True(vm.HasJumpText);
    });

    [Fact]
    public Task The_page_has_a_second_tab_that_is_only_active_while_shown() => Sta.RunAsync(async () =>
    {
        var (track, loads) = Counting(TrackAnalyzeViewModelTests.Data());
        using var _ = track;
        using var page = new AnalyzeViewModel(null, SyntheticMatch.Input) { TrackAnalyze = track };
        await page.ActivateAsync();
        Assert.False(track.IsActive);
        Assert.Equal(0, loads());

        page.SelectedTab = 1;
        await track.WhenIdleAsync();
        Assert.True(track.IsActive);
        Assert.Equal(1, loads());

        page.SelectedTab = 0;
        Assert.False(track.IsActive);

        page.SelectedTab = 1;
        page.Deactivate();
        Assert.False(track.IsActive);
        await page.ActivateAsync();
        Assert.True(track.IsActive);
    });

    // ------------------------------------------------------------------ pitch projection, cache, cancellation (R1 review of T21b)

    private sealed class Probe
    {
        public string Token = "t1";

        public int Loads;

        public int Probes;
    }

    private static TrackAnalyzeViewModel WithProbe(Probe probe, TrackStatsInput input, Func<CancellationToken, TrackAnalyzeLoaded?>? loader = null)
    {
        var vm = new TrackAnalyzeViewModel(
            null,
            loader ?? (_ =>
            {
                Interlocked.Increment(ref probe.Loads);
                return new TrackAnalyzeLoaded(input, TrackAnalyzeSettingsValues.Default, probe.Token);
            }),
            () =>
            {
                Interlocked.Increment(ref probe.Probes);
                return probe.Token;
            }) { DataChangeDebounce = TimeSpan.Zero };
        return vm;
    }

    [Fact]
    public Task While_pitch_positions_are_recalculated_changes_do_not_read_the_points_the_note_is_shown_and_one_read_follows_the_end() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data());
        await vm.ActivateAsync();
        Assert.Equal(1, probe.Loads);
        Assert.False(vm.HasProjectionNote);

        vm.SetProjectionBusy(true);
        Assert.True(vm.HasProjectionNote);
        Assert.Equal(Loc.Instance.Get(Strings.TrackAnalyzeProjectionBusy), vm.ProjectionNoteText);
        for (var i = 0; i < 20; i++)
        {
            await vm.NotifyDataChanged(TrackDataChange.PitchPositions); // a projection writes batch after batch
            await Sta.DrainAsync();
        }

        await vm.WhenIdleAsync();
        Assert.Equal(1, probe.Loads); // nothing was read while the positions were being written
        Assert.True(vm.HasData); // the numbers that were read before stay on the screen

        vm.SetProjectionBusy(false);
        await vm.WhenIdleAsync();
        Assert.Equal(2, probe.Loads); // one read, not twenty
        Assert.False(vm.HasProjectionNote);
        Assert.Equal(string.Empty, vm.ProjectionNoteText);
    });

    [Fact]
    public Task A_projection_that_changed_nothing_does_not_make_the_tab_read_again() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data());
        await vm.ActivateAsync();
        vm.SetProjectionBusy(true);
        vm.SetProjectionBusy(false);
        await vm.WhenIdleAsync();
        Assert.Equal(1, probe.Loads);
    });

    [Fact]
    public Task Entering_the_tab_during_a_projection_shows_the_numbers_from_memory_and_reads_once_after_it() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data());
        await vm.ActivateAsync();
        vm.Deactivate();
        vm.SetProjectionBusy(true);
        await vm.ActivateAsync(); // the data is in memory: no read that could meet half written positions
        Assert.Equal(1, probe.Loads);
        Assert.True(vm.HasData);
        vm.SetProjectionBusy(false);
        await vm.WhenIdleAsync();
        Assert.Equal(2, probe.Loads);

        // A tab that has nothing in memory must read (it would be empty otherwise), and then reads once more when the projection has ended.
        using var fresh = WithProbe(new Probe(), TrackAnalyzeViewModelTests.Data());
        fresh.SetProjectionBusy(true);
        await fresh.ActivateAsync();
        Assert.True(fresh.HasData);
        Assert.True(fresh.HasProjectionNote);
        fresh.SetProjectionBusy(false);
        await fresh.WhenIdleAsync();
        Assert.False(fresh.HasProjectionNote);
        Assert.True(fresh.HasData);
    });

    [Fact]
    public Task A_change_while_the_tab_is_hidden_is_read_when_it_is_shown_even_when_the_token_has_not_moved() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data());
        await vm.ActivateAsync();
        vm.Deactivate();
        await vm.NotifyDataChanged(TrackDataChange.PitchPositions); // one point recalculated by hand: the token does not move for that
        await Sta.DrainAsync();
        await vm.ActivateAsync();
        Assert.Equal(2, probe.Loads);
    });

    [Fact]
    public Task Entering_the_tab_again_with_the_same_token_reads_nothing_and_a_new_token_reads() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data());
        await vm.ActivateAsync();
        var applied = vm.AppliedCount;
        vm.Deactivate();
        await vm.ActivateAsync();
        Assert.Equal(1, probe.Loads); // instant: nothing but a few small queries
        Assert.Equal(1, probe.Probes);
        Assert.Equal(1, vm.ComputeCount);
        Assert.True(vm.AppliedCount > applied);
        Assert.True(vm.HasData);

        vm.Deactivate();
        probe.Token = "t2";
        await vm.ActivateAsync();
        Assert.Equal(2, probe.Loads);
        Assert.Equal(2, vm.ComputeCount);
    });

    [Fact]
    public Task The_data_is_dropped_after_the_cache_lifetime_and_read_again_when_the_tab_is_shown() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data());
        vm.CacheLifetime = TimeSpan.FromMilliseconds(80);
        await vm.ActivateAsync();
        Assert.True(vm.HasCachedData);
        vm.Deactivate();
        for (var i = 0; i < 100 && vm.HasCachedData; i++)
        {
            await Task.Delay(50);
            await Sta.DrainAsync();
        }

        Assert.False(vm.HasCachedData);
        Assert.True(vm.HasData); // the numbers already on the page are small and stay
        await vm.ActivateAsync();
        Assert.Equal(2, probe.Loads); // the token is the same but there is nothing to compare it with
        Assert.True(vm.HasCachedData);
    });

    [Fact]
    public Task A_tab_that_is_shown_again_in_time_keeps_its_data() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data());
        vm.CacheLifetime = TimeSpan.FromMinutes(5);
        await vm.ActivateAsync();
        vm.Deactivate();
        await vm.ActivateAsync();
        Assert.True(vm.HasCachedData);
        Assert.Equal(1, probe.Loads);
    });

    [Fact]
    public Task The_old_data_is_let_go_before_the_new_is_read() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        TrackAnalyzeViewModel? vm = null;
        var heldDuringRead = new List<bool>();
        vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data(), _ =>
        {
            heldDuringRead.Add(vm!.HasCachedData);
            Interlocked.Increment(ref probe.Loads);
            return new TrackAnalyzeLoaded(TrackAnalyzeViewModelTests.Data(), TrackAnalyzeSettingsValues.Default, probe.Token);
        });
        using var _ = vm;
        await vm.ActivateAsync();
        await vm.RefreshAsync();
        Assert.Equal([false, false], heldDuringRead); // the second read began with nothing in memory (not the first data plus the new)
        Assert.True(vm.HasCachedData);
    });

    [Fact]
    public Task Leaving_the_tab_abandons_a_read_that_is_going_and_nothing_is_shown_from_it() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var entered = new ManualResetEventSlim(false);
        var sawCancel = 0;
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data(), ct =>
        {
            entered.Set();
            try
            {
                Task.Delay(Timeout.Infinite, ct).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                Interlocked.Exchange(ref sawCancel, 1);
                throw;
            }

            return null;
        });
        var run = vm.ActivateAsync();
        await Task.Run(() => Assert.True(entered.Wait(TimeSpan.FromSeconds(10))));
        vm.Deactivate();
        await run;
        Assert.Equal(1, Volatile.Read(ref sawCancel)); // the read was told to stop
        Assert.Equal(0, vm.AppliedCount); // and nothing from it reached the page
        Assert.False(vm.IsBusy);
        Assert.False(vm.HasError); // abandoning is not a failure
        Assert.Equal(0, vm.ComputeCount); // the calculation never started
    });

    [Fact]
    public Task A_newer_request_that_needs_a_read_abandons_the_read_that_is_going_and_only_the_newer_one_is_shown() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var entered = new ManualResetEventSlim(false);
        var calls = 0;
        var cancelled = 0;
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data(), ct =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.Set();
                try
                {
                    Task.Delay(Timeout.Infinite, ct).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref cancelled);
                    throw;
                }
            }

            return new TrackAnalyzeLoaded(TrackAnalyzeViewModelTests.Data(), TrackAnalyzeSettingsValues.Default, "t9");
        });
        var first = vm.ActivateAsync();
        await Task.Run(() => Assert.True(entered.Wait(TimeSpan.FromSeconds(10))));
        var second = vm.RefreshAsync(); // asks for a read too: the first is of no use any more
        await Task.WhenAll(first, second);
        await vm.WhenIdleAsync();
        Assert.Equal(2, calls);
        Assert.Equal(1, cancelled);
        Assert.Equal(1, vm.AppliedCount);
        Assert.True(vm.HasData);
    });

    [Fact]
    public Task A_filter_change_during_a_read_does_not_abandon_the_read() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var cancelled = 0;
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data(), ct =>
        {
            entered.Set();
            release.Wait(CancellationToken.None);
            if (ct.IsCancellationRequested) Interlocked.Increment(ref cancelled);
            return new TrackAnalyzeLoaded(TrackAnalyzeViewModelTests.Data(), TrackAnalyzeSettingsValues.Default, "t1");
        });
        var run = vm.ActivateAsync();
        await Task.Run(() => Assert.True(entered.Wait(TimeSpan.FromSeconds(10))));
        vm.IncludeReferees = true; // a calculation only: the read in flight is still the read that is needed
        release.Set();
        await run;
        await vm.WhenIdleAsync();
        Assert.Equal(0, Volatile.Read(ref cancelled));
        Assert.Equal(1, vm.LoadCount);
    });

    [Fact]
    public Task The_counters_that_the_pool_threads_write_are_exact_under_many_requests() => Sta.RunAsync(async () =>
    {
        var probe = new Probe();
        using var vm = WithProbe(probe, TrackAnalyzeViewModelTests.Data());
        await vm.ActivateAsync();
        for (var i = 0; i < 25; i++)
        {
            vm.IncludeReferees = i % 2 == 0;
            await vm.WhenIdleAsync();
        }

        Assert.Equal(26, vm.ComputeCount);
        Assert.Equal(1, vm.LoadCount);
        var work = vm.LastWorkMilliseconds;
        Assert.True(work.Compute >= 0 && work.Build >= 0);
    });

    // ------------------------------------------------------------------ numbers a person types

    [Theory]
    [InlineData("12.5", 12.5)]
    [InlineData("12,5", 12.5)]
    [InlineData(" 7 ", 7.0)]
    [InlineData("0", 0.0)]
    [InlineData("1e1", 10.0)]
    [InlineData("1,234.5", null)]
    [InlineData("1.234,5", null)]
    [InlineData("1,234,5", null)]
    [InlineData("1.2.3", null)]
    [InlineData("1 234", null)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("NaN", null)]
    [InlineData("Infinity", null)]
    public void A_number_with_both_separators_or_more_than_one_is_refused_not_guessed(string text, double? expected)
    {
        var parsed = TrackAnalyzeSettings.ParseNumber(text);
        if (expected is null)
        {
            Assert.Null(parsed);
        }
        else
        {
            Assert.Equal(expected.Value, parsed!.Value, 9);
        }
    }

    [Theory]
    [InlineData("1,234.5")]
    [InlineData("1.234,5")]
    public Task A_zone_typed_with_both_separators_is_refused_with_the_message_of_that_zone(string typed) => Sta.RunAsync(async () =>
    {
        using var rig = await OpenRigAsync(2, 1500);
        using var vm = new TrackAnalyzeViewModel(rig.Project);
        await vm.ActivateAsync();
        vm.Zone2Text = typed;
        await vm.ApplySettingsAsync();
        Assert.True(vm.ZoneMessageIsError);
        Assert.Equal(Loc.Instance.Format(Strings.TrackZonesErrorNumber, "2"), vm.ZoneMessageText);
        Assert.Null(rig.Store.GetSetting(TrackAnalyzeSettings.ZonesKey));
        await rig.Project.CloseAsync();
    });

    // ------------------------------------------------------------------ settings: one transaction, a failure leaves the boxes as stored, a stored value that cannot be read is said

    [Fact]
    public Task A_failed_save_leaves_the_boxes_and_the_numbers_as_the_project_has_them() => Sta.RunAsync(async () =>
    {
        using var rig = await OpenRigAsync(2, 1500);
        using var vm = new TrackAnalyzeViewModel(rig.Project);
        await vm.ActivateAsync();
        var before = vm.Settings;
        var zone2Before = vm.Zone2Text;
        var view = vm.View;
        vm.Zone2Text = "3";
        vm.Zone3Text = "6";
        vm.Zone4Text = "9";
        vm.Zone5Text = "12";
        rig.Store.Dispose(); // the file can no longer be written: the save fails
        await vm.ApplySettingsCommand.ExecuteAsync(); // the command is what the button runs: it turns the failure into a message
        await Sta.DrainAsync();
        Assert.True(vm.ZoneMessageIsError, vm.ZoneMessageText);
        Assert.Contains(Loc.Instance.Format(Strings.TrackZonesSaveFailed, string.Empty).TrimEnd(), vm.ZoneMessageText, StringComparison.Ordinal);
        Assert.Same(before, vm.Settings);
        Assert.Equal(zone2Before, vm.Zone2Text); // the boxes show what is stored, not what was typed and lost
        Assert.Equal("14.4", vm.Zone3Text);
        Assert.Same(view, vm.View);
    });

    [Fact]
    public Task A_stored_zone_value_that_cannot_be_read_is_said_on_the_tab_and_in_the_export_not_dropped_silently() => Sta.RunAsync(async () =>
    {
        using var rig = await OpenRigAsync(2, 1500);
        rig.Store.SetSetting(TrackAnalyzeSettings.ZonesKey, "walk=0;jog=oops;run=14;high_speed=19;sprint=25", "test");
        rig.Store.SetSetting(TrackAnalyzeSettings.CoverageKey, "0.4", "test");
        using var vm = new TrackAnalyzeViewModel(rig.Project);
        await vm.ActivateAsync();
        Assert.Equal([TrackAnalyzeSettings.ZonesKey], vm.Settings.UnreadableKeys);
        Assert.Equal(TrackStatsOptions.DefaultSpeedZones.Select(z => z.LowerKmh), vm.Settings.Zones.Select(z => z.LowerKmh)); // the defaults
        Assert.Equal(0.4, vm.Settings.CoverageMinFraction, 9); // the readable value is kept
        Assert.True(vm.HasZoneMessage);
        Assert.True(vm.ZoneMessageIsError);
        Assert.Contains(TrackAnalyzeSettings.ZonesKey, vm.ZoneMessageText, StringComparison.Ordinal);
        Assert.Equal(Loc.Instance.Format(Strings.TrackZonesStoredUnreadable, TrackAnalyzeSettings.ZonesKey), vm.ZoneMessageText);

        // The export says it too.
        var source = rig.Store.ReadTrackStatsSource(Sptb.Desktop.MatchSetup.ActiveMatchResolver.Resolve(rig.Store)!.Id);
        var data = TrackStatsExportMapper.Request(vm.Settings).Compute(source);
        Assert.Contains(data.Options, o => o.Key == TrackStatsExportMapper.UnreadableSettingsOption && o.Value == TrackAnalyzeSettings.ZonesKey);

        // Saving good values clears the note; a project with only readable values has no such entry.
        vm.Zone2Text = "5";
        vm.Zone3Text = "10";
        vm.Zone4Text = "15";
        vm.Zone5Text = "20";
        await vm.ApplySettingsAsync();
        Assert.False(vm.ZoneMessageIsError, vm.ZoneMessageText);
        Assert.Empty(vm.Settings.UnreadableKeys);
        var clean = TrackStatsExportMapper.Request(TrackAnalyzeSettings.Load(rig.Store)).Compute(source);
        Assert.DoesNotContain(clean.Options, o => o.Key == TrackStatsExportMapper.UnreadableSettingsOption);
        await rig.Project.CloseAsync();
    });

    [Fact]
    public Task The_coverage_bar_takes_the_deadband_and_the_sums_from_the_libraries_team_totals() => Sta.RunAsync(async () =>
    {
        var input = TrackAnalyzeViewModelTests.Data();
        var (vm, _) = Counting(input);
        using var _ = vm;
        await vm.ActivateAsync();
        var result = vm.LastResult!;
        var totals = result.Teams.Select(t => t.Total).ToList();
        Assert.Equal(totals.Max(g => g.Physical.ZoneDeadbandKmh), vm.Coverage.ZoneDeadbandKmh);
        Assert.Equal(totals.Sum(g => g.Physical.NoSpeedSeconds), vm.Coverage.NoSpeedSeconds, 9);
        Assert.Equal(totals.Sum(g => g.Physical.HeldEdgeSeconds), vm.Coverage.HeldEdgeSeconds, 9);
        Assert.Equal(totals.Sum(g => g.Coverage.PointsGiven), vm.Coverage.PointsGiven);
    });

    // ------------------------------------------------------------------ a real project: settings, zones, export

    private sealed class Rig(SyntheticMatchProject synthetic, ProjectViewModel project) : IDisposable
    {
        public SyntheticMatchProject Synthetic { get; } = synthetic;

        public ProjectViewModel Project { get; } = project;

        public ProjectStore Store => Project.Store!;

        public void Dispose()
        {
            Synthetic.Dispose();
        }
    }

    private static ProjectViewModel NewProjectViewModel() => new(
        new ProjectStoreOpener(),
        new TagPageViewModelTests.NoRecentProjects(),
        new TagPageViewModelTests.NoProjectPicker(),
        new TagPageViewModelTests.NoVideoPicker(),
        ProjectFolderAdvisor.Default,
        new NoVerifier());

    private sealed class NoVerifier : IVideoVerifier
    {
        public Task<VerifiedVideo> VerifyAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>A project on disk with a match, one half and tracks whose pitch positions move in the speed zones (the T18a synthetic match with positions written next to it).</summary>
    private static async Task<Rig> OpenRigAsync(int tracks, long frames, bool open = true)
    {
        var synthetic = new SyntheticMatchProject(tracks, frames);
        var home = synthetic.TeamA;
        var away = synthetic.TeamB;
        var matchId = Guid.NewGuid();
        synthetic.Store.SaveMatch(new Match
        {
            Id = matchId,
            Title = "Home v Away",
            Date = Known.Unknown<DateOnly>(UnknownReason.NotTagged),
            Competition = Known.Unknown<string>(UnknownReason.NotTagged),
            Venue = Known.Unknown<string>(UnknownReason.NotTagged),
            PitchLength = Known.Of(105.0),
            PitchWidth = Known.Of(68.0),
            HomeTeamId = home,
            AwayTeamId = away,
        }, "test");
        synthetic.Store.SavePeriod(new Period { MatchId = matchId, Index = 1, VideoId = synthetic.VideoId, Span = new KnownFrameSpan(Known.Of(0L), Known.Of(frames - 1)) }, "test");
        synthetic.Store.SaveAttackingDirection(new AttackingDirection { MatchId = matchId, PeriodIndex = 1, TeamId = home, Direction = Known.Of(PlayDirection.TowardG2) }, "test");
        synthetic.Store.SaveAttackingDirection(new AttackingDirection { MatchId = matchId, PeriodIndex = 1, TeamId = away, Direction = Known.Of(PlayDirection.TowardG1) }, "test");

        // Pitch positions next to the open store (test code only): x moves with the picture column, so the speeds reach about 18 km/h.
        var connectionString = new SqliteConnectionStringBuilder { DataSource = synthetic.ProjectPath, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString();
        await Task.Run(() =>
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandTimeout = 600;
            command.CommandText = "update track_points set pitch_x = 5 + ((foot_x - 15) - 200 * cast((foot_x - 15) / 200 as integer)) / 2.0, pitch_y = 5 + foot_y / 20.0, pitch_unk = null, in_pitch = 1, in_pitch_unk = null";
            command.ExecuteNonQuery();
        });

        synthetic.Store.Dispose(); // the project allows one open store: the view model below opens the file
        var project = NewProjectViewModel();
        if (open)
        {
            await project.OpenAsync(synthetic.ProjectPath);
        }

        return new Rig(synthetic, project);
    }

    private static string[] ZoneColumn(TrackAnalyzeViewModel vm, int zone) => vm.Rows.Where(r => !r.IsTeamTotal).Select(r => r.Cells[4 + zone].Text).ToArray();

    [Fact]
    public Task Zone_edits_change_the_numbers_persist_across_reopen_and_restoring_defaults_forgets_them() => Sta.RunAsync(async () =>
    {
        using var rig = await OpenRigAsync(4, 3000);
        using var vm = new TrackAnalyzeViewModel(rig.Project);
        await vm.ActivateAsync();
        Assert.True(vm.HasData, vm.EmptyText + vm.ErrorText + vm.ErrorDetailText);
        Assert.Null(rig.Store.GetSetting("track_stats.speed_zones_kmh")); // a project that never had zones: the defaults
        Assert.Equal(TrackStatsOptions.DefaultSpeedZones.Select(z => z.LowerKmh), vm.Settings.Zones.Select(z => z.LowerKmh));
        var before = Enumerable.Range(1, 5).Select(z => ZoneColumn(vm, z).ToArray()).ToArray();
        var distanceBefore = vm.Rows.Select(r => r.Cells[4].Text).ToArray();

        vm.Zone2Text = "3";
        vm.Zone3Text = "6";
        vm.Zone4Text = "9";
        vm.Zone5Text = "12";
        await vm.ApplySettingsAsync();
        await vm.WhenIdleAsync();
        Assert.False(vm.ZoneMessageIsError, vm.ZoneMessageText);
        Assert.Equal(Loc.Instance.Get(Strings.TrackZonesSaved), vm.ZoneMessageText);
        var after = Enumerable.Range(1, 5).Select(z => ZoneColumn(vm, z).ToArray()).ToArray();
        Assert.NotEqual(before.SelectMany(x => x), after.SelectMany(x => x)); // the zones moved, so the distances in them moved
        Assert.Equal(distanceBefore, vm.Rows.Select(r => r.Cells[4].Text).ToArray()); // the total distance does not depend on the zones

        // The numbers are the calculator's with the new zones.
        var loaded = await Task.Run(() => TrackAnalyzeDataSource.Load(rig.Store))!;
        var options = TrackStatsOptions.Default with { SpeedZones = TrackAnalyzeSettings.WithBounds([0, 3, 6, 9, 12]), SprintThresholdKmh = 12 };
        var expected = TrackStatsCalculator.Compute(loaded!.Input, options);
        Assert.Equal(expected.Subjects.Select(s => s.Total.Physical.Zones[4].Metres.Value.ToString("N0", Loc.Instance.Culture)).Order(), ZoneColumn(vm, 5).Order());

        // Persisted: a new window on the same file shows the same zones.
        var stored = rig.Store.GetSetting("track_stats.speed_zones_kmh");
        Assert.False(string.IsNullOrEmpty(stored));
        await vm.WhenIdleAsync();
        await rig.Project.CloseAsync(); // one open store per file
        var again = NewProjectViewModel();
        await again.OpenAsync(rig.Synthetic.ProjectPath);
        Assert.True(again.IsOpen);
        using var vm2 = new TrackAnalyzeViewModel(again);
        await vm2.ActivateAsync();
        Assert.Equal([0.0, 3, 6, 9, 12], vm2.Settings.Zones.Select(z => z.LowerKmh));
        Assert.Equal("3", vm2.Zone2Text);
        Assert.Equal("12", vm2.Zone5Text);
        Assert.Equal(after.SelectMany(x => x), Enumerable.Range(1, 5).SelectMany(z => ZoneColumn(vm2, z)));

        // The column headings carry the zone ranges.
        Assert.Contains("3", vm2.Headers[6].Text, StringComparison.Ordinal);

        // Restore: the project forgets the zones and the numbers are the old ones.
        await vm2.RestoreDefaultsAsync();
        await vm2.WhenIdleAsync();
        Assert.Null(again.Store!.GetSetting("track_stats.speed_zones_kmh"));
        Assert.Equal(before.SelectMany(x => x), Enumerable.Range(1, 5).SelectMany(z => ZoneColumn(vm2, z)));
        Assert.Equal("14.4", vm2.Zone3Text);
        await again.CloseAsync();
    });

    [Theory]
    [InlineData("3", "6", "9", "-1", Strings.TrackZonesErrorNegative, "5")]
    [InlineData("10", "6", "9", "12", Strings.TrackZonesErrorOrder, "3")]
    [InlineData("3", "3", "9", "12", Strings.TrackZonesErrorOrder, "3")]
    [InlineData("3", "abc", "9", "12", Strings.TrackZonesErrorNumber, "3")]
    [InlineData("3", "", "9", "12", Strings.TrackZonesErrorNumber, "3")]
    public Task Zones_that_are_negative_not_ascending_or_not_numbers_are_refused_with_a_message_and_nothing_is_saved(string z2, string z3, string z4, string z5, string errorKey, string zoneNumber) => Sta.RunAsync(async () =>
    {
        using var rig = await OpenRigAsync(2, 1500);
        using var vm = new TrackAnalyzeViewModel(rig.Project);
        await vm.ActivateAsync();
        var before = vm.View;
        vm.Zone2Text = z2;
        vm.Zone3Text = z3;
        vm.Zone4Text = z4;
        vm.Zone5Text = z5;
        await vm.ApplySettingsAsync();
        await vm.WhenIdleAsync();
        Assert.True(vm.ZoneMessageIsError);
        Assert.Equal(Loc.Instance.Format(errorKey, zoneNumber), vm.ZoneMessageText);
        Assert.Null(rig.Store.GetSetting("track_stats.speed_zones_kmh"));
        Assert.Same(before, vm.View); // nothing was calculated with bad zones
        await rig.Project.CloseAsync();
    });

    [Fact]
    public Task The_coverage_threshold_must_be_a_percentage_and_a_comma_is_a_decimal_point() => Sta.RunAsync(async () =>
    {
        using var rig = await OpenRigAsync(2, 1500);
        using var vm = new TrackAnalyzeViewModel(rig.Project);
        await vm.ActivateAsync();
        vm.CoveragePercentText = "150";
        await vm.ApplySettingsAsync();
        Assert.True(vm.ZoneMessageIsError);
        Assert.Equal(Loc.Instance.Get(Strings.TrackZonesErrorCoverage), vm.ZoneMessageText);
        Assert.Null(rig.Store.GetSetting("track_stats.coverage_min_fraction"));

        vm.CoveragePercentText = "12,5";
        vm.Zone3Text = "14,4";
        await vm.ApplySettingsAsync();
        await vm.WhenIdleAsync();
        Assert.False(vm.ZoneMessageIsError, vm.ZoneMessageText);
        Assert.Equal(0.125, vm.Settings.CoverageMinFraction, 9);
        Assert.Equal(0.125, TrackAnalyzeSettings.Load(rig.Store).CoverageMinFraction, 9);
        await rig.Project.CloseAsync();
    });

    [Fact]
    public Task The_tab_follows_the_project_it_is_shown_for_without_a_project_with_no_match_and_with_one() => Sta.RunAsync(async () =>
    {
        var project = NewProjectViewModel();
        using var vm = new TrackAnalyzeViewModel(project);
        await vm.ActivateAsync();
        Assert.Equal(Loc.Instance.Get(Strings.AnalyzeNoProject), vm.EmptyText);
        Assert.False(vm.HasData);

        using var rig = await OpenRigAsync(2, 1500, open: false);
        await project.OpenAsync(rig.Synthetic.ProjectPath); // a project that was opened: the shown tab reads it
        await vm.WhenIdleAsync();
        Assert.True(vm.HasData, vm.EmptyText + vm.ErrorText);
        Assert.Equal(2, vm.Rows.Count(r => !r.IsTeamTotal));

        await project.CloseAsync();
        await vm.WhenIdleAsync();
        Assert.Equal(Loc.Instance.Get(Strings.AnalyzeNoProject), vm.EmptyText);
        Assert.Empty(vm.Rows);
    });

    [Fact]
    public Task The_export_of_the_whole_match_has_the_same_numbers_as_the_screen() => Sta.RunAsync(async () =>
    {
        var input = TrackAnalyzeViewModelTests.Data();
        var (vm, _) = Counting(input);
        using var _ = vm;
        await vm.ActivateAsync();
        var data = TrackStatsExportMapper.Map(vm.LastResult!);

        string Format(Known<double> k, string f) => k.TryGetValue(out var v) ? v.ToString(f, Loc.Instance.Culture) : Dash;
        var exportedSubjects = data.Subjects.Where(r => r.Scope == TrackStatsExportConstants.ScopeTotal)
            .Select(r => string.Join("|", Format(r.Metrics.TotalDistanceMetres, "N0"), string.Join(",", r.Metrics.ZoneMetres.Select(z => Format(z, "N0"))), Format(r.Metrics.MaxSpeedKmh, "0.0"))).Order().ToList();
        var screenSubjects = vm.Rows.Where(r => !r.IsTeamTotal)
            .Select(r => string.Join("|", r.Cells[4].Text, string.Join(",", r.Cells.Skip(5).Take(5).Select(c => c.Text)), r.Cells[10].Text)).Order().ToList();
        Assert.Equal(screenSubjects, exportedSubjects);

        var exportedTeams = data.Teams.Where(r => r.Scope == TrackStatsExportConstants.ScopeTotal).Select(r => Format(r.Metrics.TotalDistanceMetres, "N0")).Order().ToList();
        Assert.Equal(vm.Rows.Where(r => r.IsTeamTotal).Select(r => r.Cells[4].Text).Order(), exportedTeams);
        Assert.Equal(TrackStatsExportMapper.EngineName, data.EngineName);
        Assert.Contains(data.Options, o => o.Key == "stationary_below_kmh");
        Assert.Equal(vm.LastResult!.Options.ToKeyValues().Count, data.Options.Count);
    });

    [Fact]
    public Task The_export_panel_adds_the_track_tables_only_when_asked_and_uses_the_projects_zones() => Sta.RunAsync(async () =>
    {
        using var rig = await OpenRigAsync(2, 1500);
        rig.Store.SetSetting("track_stats.speed_zones_kmh", "walk=0;jog=4;run=8;high_speed=12;sprint=20", "test");
        var requests = new List<ExportRequest>();
        var vm = new DataExportViewModel(rig.Project, null, (store, request, progress, token) =>
        {
            requests.Add(request);
            return new ExportResult(request.DestinationFolder, [new ExportFile("events.csv", "table", "csv", "events", 0, 10, new string('a', 64))], new string('b', 64), 2);
        }, Path.Combine(Path.GetTempPath(), "sptb-t21b-export-" + Guid.NewGuid().ToString("N")), () => new DateTime(2026, 12, 11, 9, 0, 0));
        Assert.False(vm.IncludeTrackStats);
        vm.Parquet = false;
        vm.Sportscode = false;

        await vm.StartCommand.ExecuteAsync();
        await Sta.DrainAsync();
        Assert.Null(requests[^1].TrackStats); // off: the export is the one of before T21b

        vm.IncludeTrackStats = true;
        await vm.StartCommand.ExecuteAsync();
        await Sta.DrainAsync();
        var request = requests[^1].TrackStats;
        Assert.NotNull(request);

        // The request's function calculates with the project's zones.
        var source = rig.Store.ReadTrackStatsSource(requests[^1].MatchId);
        var exported = request!.Compute(source);
        Assert.Contains(exported.Options, o => o.Key.StartsWith("speed_zones", StringComparison.Ordinal) && o.Value.Contains('4', StringComparison.Ordinal));
        await rig.Project.CloseAsync();
    });

    [Fact]
    public Task A_real_export_of_the_project_has_the_three_track_tables_in_csv_and_parquet_and_the_manifest_entries() => Sta.RunAsync(async () =>
    {
        using var rig = await OpenRigAsync(4, 3000);
        var parent = Path.Combine(Path.GetTempPath(), "sptb-t21b-real-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new DataExportViewModel(rig.Project, null, null, parent, () => new DateTime(2026, 12, 11, 9, 0, 0)) { IncludeTrackStats = true, Sportscode = false };
            await vm.StartCommand.ExecuteAsync();
            await Sta.DrainAsync();
            Assert.False(vm.HasError, vm.ErrorText);
            var folder = Directory.GetDirectories(parent).Single();
            foreach (var name in new[] { "track_stats_subjects", "track_stats_teams", "team_shape" })
            {
                Assert.True(File.Exists(Path.Combine(folder, name + ".csv")), name + ".csv");
                Assert.True(File.Exists(Path.Combine(folder, name + ".parquet")), name + ".parquet");
            }

            var loaded = await Task.Run(() => TrackAnalyzeDataSource.Load(rig.Store))!;
            var expected = TrackStatsExportMapper.Map(TrackStatsCalculator.Compute(loaded!.Input, loaded.Settings.ToOptions()));
            var lines = File.ReadAllLines(Path.Combine(folder, "track_stats_subjects.csv"));
            Assert.Equal(expected.Subjects.Count + 1, lines.Length);
            var manifest = File.ReadAllText(Path.Combine(folder, "manifest.json"));
            Assert.Contains("track_stats_engine", manifest, StringComparison.Ordinal);
            Assert.Contains("track_stats_options", manifest, StringComparison.Ordinal);
            if (Environment.GetEnvironmentVariable("SPTB_T21B_DUMP") is { Length: > 0 } dump)
            {
                Directory.CreateDirectory(dump);
                foreach (var file in Directory.GetFiles(folder))
                {
                    File.Copy(file, Path.Combine(dump, Path.GetFileName(file)), overwrite: true);
                }
            }
        }
        finally
        {
            await rig.Project.CloseAsync();
            if (Directory.Exists(parent))
            {
                Directory.Delete(parent, recursive: true);
            }
        }
    });

    // ------------------------------------------------------------------ speed on a full match

    [Fact]
    public Task A_full_match_of_22_tracks_with_81000_points_each_opens_the_tab_and_the_numbers_are_measured() => Sta.RunAsync(async () =>
    {
        var build = Stopwatch.StartNew();
        using var rig = await OpenRigAsync(SyntheticMatchProject.TrackCount, SyntheticMatchProject.FrameCount);
        output.WriteLine($"fixture: {SyntheticMatchProject.TrackCount} tracks x {SyntheticMatchProject.FrameCount} points built in {build.Elapsed.TotalSeconds:0.0} s");
        using var vm = new TrackAnalyzeViewModel(rig.Project);
        var window = await ShowAsync(vm, ThemeKind.Dark);
        try
        {
            // The longest gap between ticks of a 5 ms timer is how long the UI thread was blocked.
            var watch = Stopwatch.StartNew();
            var last = watch.Elapsed;
            var maxBlock = TimeSpan.Zero;
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(5) };
            timer.Tick += (_, _) =>
            {
                var now = watch.Elapsed;
                maxBlock = TimeSpan.FromTicks(Math.Max(maxBlock.Ticks, (now - last - TimeSpan.FromMilliseconds(5)).Ticks));
                last = now;
            };
            timer.Start();
            await Task.Delay(100);
            last = watch.Elapsed;
            maxBlock = TimeSpan.Zero;

            var pauseBefore = GC.GetTotalPauseDuration();
            var gcBefore = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
            var open = Stopwatch.StartNew();
            await vm.ActivateAsync();
            await Sta.DrainAsync();
            open.Stop();
            var firstBlock = maxBlock;
            var info = GC.GetGCMemoryInfo(GCKind.Any);
            var pauses = info.PauseDurations;
            output.WriteLine($"last collection (gen {info.Generation}, index {info.Index}): memory load {info.MemoryLoadBytes / 1_048_576.0:0} MB of {info.TotalAvailableMemoryBytes / 1_048_576.0:0} MB ({100.0 * info.MemoryLoadBytes / Math.Max(1, info.TotalAvailableMemoryBytes):0} %), heap {info.HeapSizeBytes / 1_048_576.0:0} MB, pause time {info.PauseTimePercentage:0.0} % of the time since the last, pauses of that collection: {pauses[0].TotalMilliseconds:0.0} ms{(pauses.Length > 1 ? " and " + pauses[1].TotalMilliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms" : string.Empty)}; latency mode {System.Runtime.GCSettings.LatencyMode}");
            output.WriteLine($"garbage collections while opening: gen0 {GC.CollectionCount(0) - gcBefore.Item1}, gen1 {GC.CollectionCount(1) - gcBefore.Item2}, gen2 {GC.CollectionCount(2) - gcBefore.Item3}, all threads stopped for {(GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds:0} ms; server GC {System.Runtime.GCSettings.IsServerGC}, processors {Environment.ProcessorCount}");
            Assert.True(vm.HasData, vm.EmptyText + vm.ErrorText + vm.ErrorDetailText);
            Assert.Equal(SyntheticMatchProject.TrackCount, vm.Rows.Count(r => !r.IsTeamTotal));
            Assert.Equal(SyntheticMatchProject.TrackCount * SyntheticMatchProject.FrameCount, vm.Coverage.PointsGiven);
            output.WriteLine($"open tab to result on 22 x 81,000 points: {open.Elapsed.TotalMilliseconds:0} ms (read + calculate + build off the UI thread); worker thread: read {vm.LastWorkMilliseconds.Read:0} ms, calculate {vm.LastWorkMilliseconds.Compute:0} ms, build view {vm.LastWorkMilliseconds.Build:0} ms; our apply step on the UI thread {vm.LastApplyMilliseconds:0.0} ms; longest UI-thread block while opening {firstBlock.TotalMilliseconds:0} ms");

            last = watch.Elapsed;
            maxBlock = TimeSpan.Zero;
            var again = Stopwatch.StartNew();
            vm.IncludeReferees = true; // calculate again from the data already read
            await vm.WhenIdleAsync();
            await Sta.DrainAsync();
            again.Stop();
            output.WriteLine($"filter change (calculate again, no read): {again.Elapsed.TotalMilliseconds:0} ms (calculate {vm.LastWorkMilliseconds.Compute:0} ms, build {vm.LastWorkMilliseconds.Build:0} ms); longest UI-thread block {maxBlock.TotalMilliseconds:0} ms");
            timer.Stop();

            // Capsule T21b acceptance 7 asks for 3 s from opening the tab to the result and at most 50 ms of blocked UI thread. Both are NOT MET on the dev machine (see the handoff: the garbage collector stops
            // every thread while 1.8 million TrackPoint objects are made). They are printed above, not turned into a pass; what is asserted here is what holds and guards against going back to the 34 s of the first version.
            output.WriteLine($"acceptance 7 (3 s and 50 ms): open {open.Elapsed.TotalMilliseconds:0} ms {(open.Elapsed < TimeSpan.FromSeconds(3) ? "MET" : "NOT MET")}; UI thread blocked {firstBlock.TotalMilliseconds:0} ms {(firstBlock.TotalMilliseconds < 50 ? "MET" : "NOT MET")}");
            Assert.True(open.Elapsed < TimeSpan.FromSeconds(20), $"opening the tab took {open.Elapsed.TotalMilliseconds:0} ms");
            Assert.True(vm.LastApplyMilliseconds < 50, $"putting the view on the tab blocked the UI thread for {vm.LastApplyMilliseconds:0} ms");
        }
        finally
        {
            window.Close();
            await rig.Project.CloseAsync();
        }
    });

    // ------------------------------------------------------------------ the page itself

    private static async Task<Window> ShowAsync(TrackAnalyzeViewModel vm, ThemeKind theme)
    {
        _ = new ApplicationThemeService(Application.Current.Resources, theme);
        var window = new Window
        {
            Content = new AnalyzeTrackPanel { DataContext = vm },
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1400,
            Height = 1000,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        await Sta.DrainAsync();
        return window;
    }

    private static IEnumerable<T> AllOf<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var inner in AllOf<T>(child))
            {
                yield return inner;
            }
        }
    }

    private static void CollectIds(AutomationPeer peer, List<(string Id, string Name)> into)
    {
        var id = peer.GetAutomationId();
        if (!string.IsNullOrEmpty(id))
        {
            into.Add((id, peer.GetName()));
        }

        foreach (var child in peer.GetChildren() ?? [])
        {
            CollectIds(child, into);
        }
    }

    [Fact]
    public Task The_tab_shows_in_both_themes_with_the_numbers_the_ids_and_the_three_drawings() => Sta.RunAsync(async () =>
    {
        foreach (var theme in new[] { ThemeKind.Dark, ThemeKind.Light })
        {
            var (vm, _) = Counting(TrackAnalyzeViewModelTests.Data());
            using var _ = vm;
            var window = await ShowAsync(vm, theme);
            try
            {
                await vm.ActivateAsync();
                await Sta.DrainAsync();
                var panel = (AnalyzeTrackPanel)window.Content;
                Assert.True(panel.IsLoaded);
                var texts = AllOf<TextBlock>(panel).Select(t => t.Text).ToList();
                Assert.Contains(vm.StatusText, texts);
                Assert.Contains(vm.Rows[0].Cells[0].Text, texts);
                Assert.Single(AllOf<AnalyzeHeatmapView>(panel));
                Assert.Single(AllOf<AnalyzeMeanMapView>(panel));
                Assert.Single(AllOf<AnalyzeShapeChartView>(panel));

                var peer = UIElementAutomationPeer.CreatePeerForElement(panel)!;
                var ids = new List<(string Id, string Name)>();
                CollectIds(peer, ids);
                foreach (var wanted in new[]
                {
                    "Analyze.Track.Table", "Analyze.Track.Sort.Distance", "Analyze.Track.Filter.Period", "Analyze.Track.Filter.Team", "Analyze.Track.Filter.Player", "Analyze.Track.Window.Start",
                    "Analyze.Track.Zone.Three", "Analyze.Track.Zones.Apply", "Analyze.Track.Zones.Restore", "Analyze.Track.Heatmap.Pitch", "Analyze.Track.Mean.Pitch", "Analyze.Track.Shape.Chart",
                    "Analyze.Track.Row0", "Analyze.Track.Limitations.Toggle",
                })
                {
                    Assert.Contains(ids, x => x.Id == wanted);
                }

                Assert.All(ids.Where(x => x.Id is "Analyze.Track.Heatmap.Pitch" or "Analyze.Track.Mean.Pitch" or "Analyze.Track.Shape.Chart"), x => Assert.False(string.IsNullOrWhiteSpace(x.Name), x.Id));
                var duplicates = ids.Where(x => x.Id.StartsWith("Analyze.", StringComparison.Ordinal)).GroupBy(x => x.Id, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key + " x" + g.Count()).ToList();
                Assert.True(duplicates.Count == 0, string.Join(", ", duplicates));
            }
            finally
            {
                window.Close();
            }
        }
    });

    [Fact]
    public Task The_page_tabs_switch_through_ui_automation_and_the_second_tab_loads_the_numbers() => Sta.RunAsync(async () =>
    {
        var (track, loads) = Counting(TrackAnalyzeViewModelTests.Data());
        using var _ = track;
        using var page = new AnalyzeViewModel(null, SyntheticMatch.Input) { TrackAnalyze = track };
        var theme = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        Assert.NotNull(theme);
        var window = new Window { Content = new AnalyzePage { DataContext = page }, Left = -20000, Top = -20000, Width = 1280, Height = 900, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        try
        {
            await page.ActivateAsync();
            await Sta.DrainAsync();
            var tabs = AllOf<TabItem>((AnalyzePage)window.Content).ToList();
            Assert.Equal(["Analyze.Tab.Tags", "Analyze.Tab.Tracks"], tabs.Select(t => (string)t.GetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty)));
            Assert.Equal(0, loads());

            var tabControl = AllOf<TabControl>((AnalyzePage)window.Content).First();
            var items = UIElementAutomationPeer.CreatePeerForElement(tabControl)!.GetChildren()!.Where(c => c.GetAutomationId() == "Analyze.Tab.Tracks").ToList();
            Assert.Single(items);
            ((ISelectionItemProvider)items[0].GetPattern(PatternInterface.SelectionItem)!).Select();
            await Sta.DrainAsync();
            await track.WhenIdleAsync();
            await Sta.DrainAsync();
            Assert.Equal(1, page.SelectedTab);
            Assert.Equal(1, loads());
            Assert.True(track.HasData);
            Assert.NotEmpty(AllOf<AnalyzeTrackPanel>((AnalyzePage)window.Content));
        }
        finally
        {
            window.Close();
        }
    });

    private static TrackTableRow MakeTableRow(int index)
    {
        var cells = Enumerable.Range(0, 12).Select(c => new TrackCell(c == 0 ? $"Player {index}" : $"{index}-{c}", null, false)).ToArray();
        var sorts = Enumerable.Repeat<double?>(index, 12).ToArray();
        return new TrackTableRow($"k{index}", $"Analyze.Track.Row{index}", false, false, cells, sorts);
    }

    [Fact]
    public Task Unloading_the_panel_mid_reveal_and_reloading_resumes_and_reveals_all_sections() => Sta.RunAsync(async () =>
    {
        var tracks = new List<TrackWithPoints>();
        for (var n = 1; n <= 10; n++)
        {
            var t = MakeTrack(n);
            tracks.Add(With(t, Points(t, 0, 200, i => (20 + (n * 5), 10 + (n * 3)))));
        }

        var (vm, _) = Counting(TrackFixtures.Input(tracks));
        using var disposeVm = vm;
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        var panel = new AnalyzeTrackPanel { DataContext = vm };
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Events", Content = new Border() });
        tabs.Items.Add(new TabItem { Header = "Tracks", Content = panel });
        tabs.SelectedIndex = 1;
        var window = new Window
        {
            Content = tabs,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1280,
            Height = 900,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            await Sta.DrainAsync();
            Assert.True(panel.IsLoaded);

            // Start loading data: HasData becomes true and queues progressive ContextIdle reveals.
            await vm.ActivateAsync();
            Assert.True(vm.HasData);
            Assert.True(vm.Rows.Count > 8);

            // Let at most one ContextIdle tick run (TableSection may reveal, later sections remain Collapsed), then switch tabs to trigger OnUnloaded mid-reveal.
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            Assert.Equal(Visibility.Collapsed, panel.ZonesSection.Visibility);
            tabs.SelectedIndex = 0;
            await Sta.DrainAsync();
            Assert.False(panel.IsLoaded);
            Assert.Equal(Visibility.Collapsed, panel.ZonesSection.Visibility);

            // Switch back to the Tracks tab: OnLoaded must resume revealing every still-collapsed section and all remaining table rows.
            tabs.SelectedIndex = 1;
            await Sta.DrainAsync();
            Assert.True(panel.IsLoaded);
            Assert.Equal(Visibility.Visible, panel.DataContainer.Visibility);
            Assert.Equal(Visibility.Visible, panel.TableSection.Visibility);
            Assert.Equal(Visibility.Visible, panel.HeatmapSection.Visibility);
            Assert.Equal(Visibility.Visible, panel.MeanSection.Visibility);
            Assert.Equal(Visibility.Visible, panel.ShapeSection.Visibility);
            Assert.Equal(Visibility.Visible, panel.ZonesSection.Visibility);
            Assert.Equal(vm.Rows.Count, panel.RowsTable.Children.Count);
            Assert.All(panel.RowsTable.Children.Cast<UIElement>(), child => Assert.Equal(Visibility.Visible, child.Visibility));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task Growing_table_rows_while_invisible_materializes_all_rows_when_visible_again_without_duplicates() => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        var table = new AnalyzeTrackTableView();
        var window = new Window
        {
            Content = table,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            Width = 1280,
            Height = 900,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            // Seed 2 rows while visible.
            table.Rows = Enumerable.Range(0, 2).Select(MakeTableRow).ToList();
            await Sta.DrainAsync();
            Assert.Equal(2, table.Children.Count);

            // Phase A: Hide the table, grow Rows past _pool.Count, then make visible WITHOUT calling StartPendingRows.
            table.Visibility = Visibility.Collapsed;
            await Sta.DrainAsync();
            Assert.False(table.IsVisible);

            table.Rows = Enumerable.Range(0, 9).Select(MakeTableRow).ToList();
            await Sta.DrainAsync();
            Assert.Equal(2, table.Children.Count); // deferred while invisible

            table.Visibility = Visibility.Visible;
            Assert.True(table.IsVisible);
            await Sta.DrainAsync();
            Assert.Equal(9, table.Children.Count);

            // Phase B: Hide again, grow further, then make visible AND invoke StartPendingRows twice (must supersede without duplicate rows or duplicate callbacks).
            table.Visibility = Visibility.Collapsed;
            await Sta.DrainAsync();
            Assert.False(table.IsVisible);

            table.Rows = Enumerable.Range(0, 16).Select(MakeTableRow).ToList();
            await Sta.DrainAsync();
            Assert.Equal(9, table.Children.Count);

            var doneCalls = 0;
            table.Visibility = Visibility.Visible;
            Assert.True(table.IsVisible);
            table.StartPendingRows(() => doneCalls++);
            table.StartPendingRows(() => doneCalls++);
            await Sta.DrainAsync();

            Assert.Equal(16, table.Children.Count);
            Assert.Equal(1, doneCalls);
            for (var i = 0; i < 16; i++)
            {
                var border = Assert.IsType<Border>(table.Children[i]);
                Assert.Equal(Visibility.Visible, border.Visibility);
                var firstCell = AllOf<TextBlock>(border).First();
                Assert.Equal($"Player {i}", firstCell.Text);
            }
        }
        finally
        {
            window.Close();
        }
    });

    private static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
    }

    private static Color PixelAt(BitmapSource bitmap, int x, int y)
    {
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    [Theory]
    [InlineData(ThemeKind.Dark)]
    [InlineData(ThemeKind.Light)]
    public Task The_heatmap_cells_stand_out_from_the_empty_pitch_in_both_themes(ThemeKind theme) => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, theme);
        var view = new AnalyzeHeatmapView { Width = 400, Height = 280, Data = new HeatmapData(2, 2, [100.0, 50.0, 0, 0], 100, 105, 68, 52.5, 150) };
        var window = new Window { Content = view, Left = -20000, Top = -20000, Width = 420, Height = 300, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        await Sta.DrainAsync();
        view.Measure(new Size(400, 280));
        view.Arrange(new Rect(0, 0, 400, 280));
        var bitmap = new RenderTargetBitmap(400, 280, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        window.Close();

        // The pitch is letterboxed in the control: find the cells from the real geometry instead of guessing.
        var mapper = new PitchCoordinateMapper(105, 68, 400 - 24, 280 - 24 - 22);
        var (rx, ry, rw, rh) = mapper.PitchRect;
        int Cx(int col) => (int)(12 + rx + (rw / 2 * col) + (rw / 4));
        int Cy(int row) => (int)(12 + ry + (rh / 2 * row) + (rh / 4));
        var hot = PixelAt(bitmap, Cx(0), Cy(0));
        var warm = PixelAt(bitmap, Cx(1), Cy(0));
        var empty = PixelAt(bitmap, Cx(1), Cy(1));
        double Ratio(Color a, Color b)
        {
            var (hi, lo) = Luminance(a) > Luminance(b) ? (Luminance(a), Luminance(b)) : (Luminance(b), Luminance(a));
            return (hi + 0.05) / (lo + 0.05);
        }

        output.WriteLine($"{theme}: hot {hot} warm {warm} empty {empty}; contrast hot/empty {Ratio(hot, empty):0.0}, warm/empty {Ratio(warm, empty):0.0}, hot/warm {Ratio(hot, warm):0.0}");
        Assert.True(Ratio(hot, empty) >= 3.0, $"{theme}: the busiest cell has contrast {Ratio(hot, empty):0.0} against an empty cell");
        Assert.True(Ratio(warm, empty) >= 1.5, $"{theme}: a half-busy cell has contrast {Ratio(warm, empty):0.0} against an empty cell");
        Assert.NotEqual(hot, warm); // the scale is visible: more seconds look different
    });

    [Fact]
    public void The_charts_and_the_panel_write_no_colour_of_their_own()
    {
        var files = new[] { "Pages/AnalyzeTrackCharts.cs", "Pages/AnalyzeTrackPanel.xaml", "Pages/AnalyzeTrackPanel.xaml.cs", "Analyze/TrackAnalyzeView.cs", "Analyze/TrackAnalyzeViewBuilder.cs", "Analyze/TrackAnalyzeViewModel.cs" };
        foreach (var file in files)
        {
            var text = File.ReadAllText(Path.Combine(Repo.Root, "src", "Sptb.Desktop", file.Replace('/', Path.DirectorySeparatorChar)));
            Assert.DoesNotMatch(@"#[0-9A-Fa-f]{6,8}\b", text);
            Assert.DoesNotContain("Colors.", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Color.From", text, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"Brushes\.(?!Transparent)", text);
        }
    }
}

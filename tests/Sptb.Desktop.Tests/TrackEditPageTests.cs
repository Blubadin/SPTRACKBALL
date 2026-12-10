using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Pages;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Theming;
using Sptb.Desktop.Video;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>T18b: the Review Tracks page with its track editing panels loads (XAML, resources, bindings) and every control is reachable by its AutomationId in the UI Automation tree.</summary>
public sealed class TrackEditPageTests
{
    private static readonly string[] ControlIds =
    [
        AutomationIds.ReviewEditPickSecond, AutomationIds.ReviewEditClearSecond, AutomationIds.ReviewEditMerge, AutomationIds.ReviewEditSplit, AutomationIds.ReviewEditDelete,
        AutomationIds.ReviewEditUndo, AutomationIds.ReviewEditRedo, AutomationIds.ReviewEditRole, AutomationIds.ReviewEditTeam, AutomationIds.ReviewEditShirt, AutomationIds.ReviewEditShirtApply,
        AutomationIds.ReviewEditReviewList, AutomationIds.ReviewGroupsTeamA, AutomationIds.ReviewGroupsTeamB, AutomationIds.ReviewGroupsApply, AutomationIds.ReviewGroupsSwap,
    ];

    private static DependencyObject? Find(DependencyObject root, string automationId)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (AutomationProperties.GetAutomationId(child) == automationId)
            {
                return child;
            }

            if (Find(child, automationId) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    [Fact]
    public Task The_page_loads_and_every_editing_control_has_its_id_in_the_automation_tree() => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark); // loads the styles and colours the page asks for
        using var player = new FakeVideoPlayer();
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        using var vm = new ReviewTracksViewModel(video, null);
        var page = new ReviewTracksPage { DataContext = vm, Width = 1200, Height = 900 };
        var window = new Window
        {
            Content = page,
            Width = 1200,
            Height = 900,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            await Sta.DrainAsync();

            foreach (var id in ControlIds)
            {
                var element = Find(page, id);
                Assert.True(element is not null, "Not in the visual tree: " + id);
                var peer = UIElementAutomationPeer.CreatePeerForElement((UIElement)element!);
                Assert.True(peer is not null, "No automation peer: " + id);
                Assert.Equal(id, peer!.GetAutomationId());
                Assert.False(string.IsNullOrWhiteSpace(peer.GetName()), "No accessible name: " + id);
            }

            Assert.NotNull(Find(page, AutomationIds.ReviewEditNone)); // nothing is selected yet
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task A_language_switch_from_another_thread_never_raises_CanExecuteChanged_off_the_dispatcher() => Sta.RunAsync(async () =>
    {
        _ = new ApplicationThemeService(Application.Current.Resources, ThemeKind.Dark);
        using var player = new FakeVideoPlayer();
        using var video = new VideoViewModel(player, new DispatcherUiDispatcher(Sta.Dispatcher));
        using var vm = new ReviewTracksViewModel(video, null);
        var page = new ReviewTracksPage { DataContext = vm, Width = 1200, Height = 900 };
        var window = new Window
        {
            Content = page,
            Width = 1200,
            Height = 900,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        var old = Localization.Loc.Instance.Language;
        try
        {
            window.Show();
            window.UpdateLayout();
            await Sta.DrainAsync();

            // The buttons of the page are bound to the commands now. A switch of the language from a thread that is not the dispatcher (a test, a worker) used to reach them through
            // VideoViewModel -> ReviewTracksViewModel -> RaiseCanExecuteChanged, and a button refuses to be asked from another thread.
            var other = old == Localization.AppLanguage.Thai ? Localization.AppLanguage.English : Localization.AppLanguage.Thai;
            var failure = await Task.Run(() =>
            {
                try
                {
                    Localization.Loc.Instance.Language = other;
                    return null;
                }
                catch (InvalidOperationException error)
                {
                    return error;
                }
            });
            Assert.Null(failure);
            await Sta.DrainAsync();
        }
        finally
        {
            Localization.Loc.Instance.Language = old;
            window.Close();
        }
    });
}

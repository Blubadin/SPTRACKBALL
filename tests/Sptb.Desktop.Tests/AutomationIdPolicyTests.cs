// Adapted from SportScout v2 tests/SportScout.Foundation.Tests/Shell/AutomationIdPolicyTests.cs (read-only reference, C:\dev\SportScout); namespace, areas and file set changed.
using System.Reflection;
using System.Xml.Linq;
using Sptb.Desktop.Shell;
using Xunit;

namespace Sptb.Desktop.Tests;

/// <summary>
/// Acceptance 3 / capsule item 7 / AGENTS.md rule 10: the XAML of the desktop app is scanned (no WPF needed). Every id follows the policy in <see cref="AutomationIds"/>,
/// every literal id is a constant there and every constant is used, no literal id repeats, every binding-built id is a reviewed one, and every window, operable control and
/// control of our own has an id.
/// </summary>
public sealed class AutomationIdPolicyTests
{
    private const string IdProperty = "AutomationProperties.AutomationId";

    /// <summary>Ids that are bindings, each reviewed: the view model builds it with an <see cref="AutomationIds"/> builder.</summary>
    private static readonly Dictionary<string, string> ReviewedBindings = new(StringComparer.Ordinal)
    {
        ["{Binding AutomationId}"] = "page-bar item: AutomationIds.NavPage(id) = Nav.Page.<WorkspaceId>; placeholder and video page hosts: AutomationIds.Page(id) = Page.<WorkspaceId>; recent-project button (T31): AutomationIds.ProjectRecent(index) = Project.Recent.Row<index>",
        ["{Binding AskAutomationId}"] = "fill-from-CV row (T19b): AutomationIds.TagEventFillAsk(index) = Tag.EventFill.Row<index>.Ask",
        ["{Binding PlayersAutomationId}"] = "fill-from-CV row (T19b): AutomationIds.TagEventFillSuggestions(index) = Tag.EventFill.Row<index>.Players",
        ["{Binding OpenId}"] = "bound-video row (T31): AutomationIds.ProjectVideo(index, ProjectVideoPartOpen) = Project.Video.Row<index>.Open",
        ["{Binding LocateId}"] = "bound-video row (T31): AutomationIds.ProjectVideo(index, ProjectVideoPartLocate)",
        ["{Binding StatusId}"] = "bound-video row (T31): AutomationIds.ProjectVideo(index, ProjectVideoPartStatus)",
        ["{Binding VideoIdId}"] = "bound-video row (T31): AutomationIds.ProjectVideo(index, ProjectVideoPartVideoId)",
        ["{Binding PathId}"] = "bound-video row (T31): AutomationIds.ProjectVideo(index, ProjectVideoPartPath)",
        ["{Binding SummaryId}"] = "bound-video row (T31): AutomationIds.ProjectVideo(index, ProjectVideoPartSummary)",
        ["{Binding VfrId}"] = "bound-video row (T31): AutomationIds.ProjectVideo(index, ProjectVideoPartVfr)",
        ["{Binding ClipCheckId}"] = "Present clip row (T11): AutomationIds.PresentClip(index, PresentPartCheck) = Present.Clip.Row<index>.Check",
        ["{Binding ClipLabelId}"] = "Present clip row (T11): AutomationIds.PresentClip(index, PresentPartLabel)",
        ["{Binding ClipPlayId}"] = "Present clip row (T11): AutomationIds.PresentClip(index, PresentPartPlay)",
        ["{Binding ItemLabelId}"] = "Present playlist item row (T11): AutomationIds.PresentItem(index, PresentPartLabel) = Present.Item.Row<index>.Label",
        ["{Binding DataContext.SurfaceAutomationId, ElementName=Root}"] = "video surface of the Tag / Review Tracks / Present page: AutomationIds.PageVideo(id) = Page.<WorkspaceId>.Video",
        ["{Binding TextId}"] = "Review Tracks needs-review row (T18b): AutomationIds.ReviewEditRow(index, ReviewRowPartText) = Review.Edit.Row<index>.Text",
        ["{Binding JumpId}"] = "Review Tracks needs-review row (T18b): AutomationIds.ReviewEditRow(index, ReviewRowPartJump)",
        ["{Binding DismissId}"] = "Review Tracks needs-review row (T18b): AutomationIds.ReviewEditRow(index, ReviewRowPartDismiss)",
        ["{Binding AcceptId}"] = "Review Tracks needs-review row (T18b): AutomationIds.ReviewEditRow(index, ReviewRowPartAccept)",
        ["{Binding RejectId}"] = "Review Tracks needs-review row (T18b): AutomationIds.ReviewEditRow(index, ReviewRowPartReject)",
        ["{Binding SaveLibraryId}"] = "team editor (T07): AutomationIds.MatchTeam(side, SaveLibrary)",
        ["{Binding NameId}"] = "team/player editor (T07): AutomationIds.MatchTeam / AutomationIds.MatchPlayer",
        ["{Binding ShortNameId}"] = "team editor (T07): AutomationIds.MatchTeam(side, ShortName)",
        ["{Binding PrimaryPickId}"] = "team editor (T07): AutomationIds.MatchTeam(side, PrimaryPick)",
        ["{Binding PrimaryEyedropId}"] = "team editor (T07): AutomationIds.MatchTeam(side, PrimaryEyedrop)",
        ["{Binding PrimaryClearId}"] = "team editor (T33): AutomationIds.MatchTeam(side, PrimaryClear)",
        ["{Binding SecondaryPickId}"] = "team editor (T07): AutomationIds.MatchTeam(side, SecondaryPick)",
        ["{Binding SecondaryEyedropId}"] = "team editor (T07): AutomationIds.MatchTeam(side, SecondaryEyedrop)",
        ["{Binding SecondaryClearId}"] = "team editor (T07): AutomationIds.MatchTeam(side, SecondaryClear)",
        ["{Binding GkPickId}"] = "team editor (T07): AutomationIds.MatchTeam(side, GkPick)",
        ["{Binding GkEyedropId}"] = "team editor (T07): AutomationIds.MatchTeam(side, GkEyedrop)",
        ["{Binding GkClearId}"] = "team editor (T07): AutomationIds.MatchTeam(side, GkClear)",
        ["{Binding AddPlayerId}"] = "team editor (T07): AutomationIds.MatchTeam(side, AddPlayer)",
        ["{Binding DuplicateWarnId}"] = "team editor (T07): AutomationIds.MatchTeam(side, DuplicateWarn)",
        ["{Binding PlayersListId}"] = "team editor (T07): AutomationIds.MatchTeam(side, PlayersList)",
        ["{Binding ShirtId}"] = "player row (T07): AutomationIds.MatchPlayer(side, index, Shirt)",
        ["{Binding PositionId}"] = "player row (T07): AutomationIds.MatchPlayer(side, index, Position)",
        ["{Binding RemoveId}"] = "player/period row (T07): AutomationIds.MatchPlayer / AutomationIds.MatchPeriod; template editor row (T08): AutomationIds.TagEditorRow(index, \"Remove\")",
        ["{Binding VideoId}"] = "period row (T07): AutomationIds.MatchPeriod(index, Video)",
        ["{Binding StartFrameId}"] = "period row (T07): AutomationIds.MatchPeriod(index, StartFrame)",
        ["{Binding EndFrameId}"] = "period row (T07): AutomationIds.MatchPeriod(index, EndFrame)",
        ["{Binding HomeDirId}"] = "period row (T07): AutomationIds.MatchPeriod(index, HomeDir)",
        ["{Binding AwayDirId}"] = "period row (T07): AutomationIds.MatchPeriod(index, AwayDir)",
        ["{Binding RangeHintId}"] = "period row (T07): AutomationIds.MatchPeriod(index, RangeHint)",
        ["{Binding CodeId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"Code\")",
        ["{Binding LabelThId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"LabelTh\")",
        ["{Binding LabelEnId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"LabelEn\")",
        ["{Binding KindId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"Kind\")",
        ["{Binding LeadId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"Lead\")",
        ["{Binding LagId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"Lag\")",
        ["{Binding LocationId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"Location\")",
        ["{Binding OutcomesId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"Outcomes\")",
        ["{Binding UpId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"Up\")",
        ["{Binding DownId}"] = "template editor row (T08): AutomationIds.TagEditorRow(index, \"Down\")",
        ["{Binding PairCheckId}"] = "Calibrate pair row (T16): AutomationIds.CalibratePair(index, CalibratePartCheck) = Calibrate.Pair.Row<index>.Check",
        ["{Binding PairRemoveId}"] = "Calibrate pair row (T16): AutomationIds.CalibratePair(index, CalibratePartRemove)",
        ["{Binding PairLabelId}"] = "Calibrate pair row (T16): AutomationIds.CalibratePair(index, CalibratePartLabel)",
        ["{Binding LocationAutomationId}"] = "missing/recent event row location button (T12): AutomationIds.TagMissingLocation / AutomationIds.TagRecentLocation",
        ["{Binding LabelId}"] = "Review Tracks seen-bar row (T39): AutomationIds.ReviewSeenRow(index, ReviewSeenRowPartLabel) = Review.Seen.Row<index>.Label",
        ["{Binding BarId}"] = "Review Tracks seen-bar row (T39): AutomationIds.ReviewSeenRow(index, ReviewSeenRowPartBar)",
        ["{Binding SeenId}"] = "Review Tracks seen-bar row (T39): AutomationIds.ReviewSeenRow(index, ReviewSeenRowPartSeen)",
        // Analyze page (T20b): one block, built by the AutomationIds.Analyze* builders.
        ["{Binding TitleId}"] = "Analyze team card (T20b): AutomationIds.AnalyzeCard(index, \"Title\") = Analyze.Card.Row<index>.Title",
        ["{Binding LinesId}"] = "Analyze team card (T20b): AutomationIds.AnalyzeCard(index, \"Lines\")",
        ["{Binding ValueId}"] = "Analyze card line (T20b): AutomationIds.AnalyzeCardLine(index, key) = Analyze.Card.Row<index>.Line.<key>",
        ["{Binding CellsId}"] = "Analyze set-piece row (T20b): AutomationIds.AnalyzeSetPiece(index, \"Cells\") = Analyze.SetPieces.Row<index>.Cells",
    };

    /// <summary>Elements a person can operate.</summary>
    private static readonly HashSet<string> Interactive = new(StringComparer.Ordinal)
    {
        "Button", "ToggleButton", "RadioButton", "CheckBox", "ComboBox", "TextBox", "PasswordBox", "ListBox", "ListView", "Menu", "MenuItem", "Slider",
        "TabControl", "TabItem", "GridSplitter", "Hyperlink", "RepeatButton", "Expander", "DataGrid", "TreeView", "ScrollViewer", "ProgressBar", "Image", "ItemsControl", "ContentControl",
    };

    private sealed record XamlId(string File, string Element, string Value, bool IsLiteral);

    private static IEnumerable<XamlId> IdsIn(string file)
    {
        var relative = Path.GetRelativePath(Repo.Root, file).Replace('\\', '/');
        foreach (var element in XDocument.Load(file).Descendants())
        {
            var value = element.Attributes().FirstOrDefault(a => a.Name.LocalName == IdProperty)?.Value;
            if (value is not null)
            {
                yield return new XamlId(relative, element.Name.LocalName, value, !value.StartsWith('{'));
            }
        }
    }

    private static List<XamlId> AllIds() => [.. Repo.DesktopFiles("*.xaml").SelectMany(IdsIn)];

    private static List<string> Constants() =>
        [.. typeof(AutomationIds).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true, IsInitOnly: false } && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)];

    [Theory]
    [InlineData("Shell.Window")]
    [InlineData("Nav.Page.Import")]
    [InlineData("Page.Tag.Video")]
    [InlineData("Video.StepBack10")]
    public void The_rule_accepts_well_formed_ids(string id) => Assert.True(AutomationIds.IsWellFormed(id), id);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Shell")]
    [InlineData("shell.Window")]
    [InlineData("Shell.window")]
    [InlineData("Shell..Window")]
    [InlineData("Shell.Wind-ow")]
    [InlineData("Shell.Window_1")]
    [InlineData("Shell.ไทย")]
    [InlineData("Unknown.Window")]
    [InlineData("MainWindow")]
    public void The_rule_rejects_bad_ids(string? id) => Assert.False(AutomationIds.IsWellFormed(id), id);

    [Fact]
    public void The_scan_finds_the_ids_of_the_app()
    {
        var ids = AllIds();
        Assert.True(ids.Count >= 40, $"only {ids.Count} ids found: did the scan break?");
        Assert.Contains(ids, i => i.Value == AutomationIds.ShellWindow && i.File.EndsWith("MainWindow.xaml", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_literal_id_is_well_formed_and_a_constant()
    {
        var known = Constants().ToHashSet(StringComparer.Ordinal);
        var bad = AllIds().Where(i => i.IsLiteral && (!AutomationIds.IsWellFormed(i.Value) || !known.Contains(i.Value))).Select(i => $"{i.File}: {i.Element} '{i.Value}'").ToList();
        Assert.True(bad.Count == 0, "Ids that break the policy or are not constants of AutomationIds:\n" + string.Join('\n', bad));
    }

    [Fact]
    public void Every_constant_is_well_formed_unique_and_used_in_xaml()
    {
        var constants = Constants();
        var inXaml = AllIds().Where(i => i.IsLiteral).Select(i => i.Value).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(constants.Count, constants.Distinct(StringComparer.Ordinal).Count());
        Assert.All(constants, c => Assert.True(AutomationIds.IsWellFormed(c), c));
        var dead = constants.Where(c => !inXaml.Contains(c)).ToList();
        Assert.True(dead.Count == 0, "Constants no XAML uses:\n" + string.Join('\n', dead));
    }

    [Fact]
    public void No_literal_id_is_used_twice()
    {
        var dupes = AllIds().Where(i => i.IsLiteral).GroupBy(i => i.Value, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => $"'{g.Key}' in {string.Join(", ", g.Select(i => i.File))}").ToList();
        Assert.True(dupes.Count == 0, "Duplicate AutomationIds:\n" + string.Join('\n', dupes));
    }

    [Fact]
    public void Every_binding_built_id_was_reviewed_and_every_reviewed_binding_is_used()
    {
        var ids = AllIds();
        var unreviewed = ids.Where(i => !i.IsLiteral && !ReviewedBindings.ContainsKey(i.Value)).Select(i => $"{i.File}: {i.Element} '{i.Value}'").ToList();
        Assert.True(unreviewed.Count == 0, "Binding-built AutomationIds that were not reviewed:\n" + string.Join('\n', unreviewed));
        Assert.All(ReviewedBindings.Keys, key => Assert.Contains(ids, i => i.Value == key));
    }

    [Fact]
    public void The_ids_the_view_models_build_follow_the_rule_and_are_unique()
    {
        var ids = Enum.GetValues<WorkspaceId>().SelectMany(w => new[] { AutomationIds.NavPage(w), AutomationIds.Page(w), AutomationIds.PageVideo(w) }).ToList();
        Assert.All(ids, id => Assert.True(AutomationIds.IsWellFormed(id), id));
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(ids, id => Constants().Contains(id) && id != AutomationIds.PageImport);

        Assert.True(AutomationIds.IsWellFormed(AutomationIds.TimelineEvent(Guid.Empty)));
        Assert.True(AutomationIds.IsWellFormed(AutomationIds.TimelineEvent(Guid.Parse("abcdef12-3456-7890-abcd-ef1234567890"))));
    }

    [Fact]
    public void Every_window_operable_control_and_own_control_has_an_id()
    {
        var problems = new List<string>();
        foreach (var file in Repo.DesktopFiles("*.xaml"))
        {
            var relative = Path.GetRelativePath(Repo.Root, file).Replace('\\', '/');
            var document = XDocument.Load(file);
            foreach (var element in document.Descendants())
            {
                var name = element.Name.LocalName;
                var own = element.Name.NamespaceName.StartsWith("clr-namespace:Sptb.", StringComparison.Ordinal) && element.Parent is not null;
                var templatePart = element.Ancestors().Any(a => a.Name.LocalName is "ControlTemplate" or "ItemsPanelTemplate") || IsInsideStyleSetter(element);
                var needsId = (name == "Window" && element.Parent is null) || (Interactive.Contains(name) && !templatePart) || own;
                if (needsId && !element.Attributes().Any(a => a.Name.LocalName == IdProperty))
                {
                    problems.Add($"{relative}: <{name}> has no AutomationId");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Fact]
    public void A_named_element_that_ui_automation_shows_has_an_explicit_id()
    {
        // WPF reports x:Name as the AutomationId when none is set, so a name would leak into the tree as a malformed id.
        var shown = new HashSet<string>(Interactive.Append("TextBlock"), StringComparer.Ordinal);
        var leaks = Repo.DesktopFiles("*.xaml")
            .SelectMany(f => XDocument.Load(f).Descendants().Select(e => (File: Path.GetFileName(f), Element: e)))
            .Where(x => shown.Contains(x.Element.Name.LocalName)
                        && !x.Element.Ancestors().Any(a => a.Name.LocalName == "ControlTemplate")
                        && x.Element.Attributes().Any(a => a.Name.LocalName == "Name")
                        && !x.Element.Attributes().Any(a => a.Name.LocalName == IdProperty))
            .Select(x => $"{x.File}: <{x.Element.Name.LocalName}>").ToList();
        Assert.True(leaks.Count == 0, string.Join('\n', leaks));
    }

    private static bool IsInsideStyleSetter(XElement element) => element.Ancestors().Any(a => a.Name.LocalName is "Setter.Value");
}

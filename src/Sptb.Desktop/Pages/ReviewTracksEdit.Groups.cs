using System.Globalization;
using System.Windows.Media;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Review;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Pages;

public sealed partial class TrackEditViewModel
{
    /// <summary>What the colour group panel shows for the newest CV run of the video, read in the background.</summary>
    private sealed record GroupsData(CvRun Run, int CountA, int CountB, Rgb? ColourA, Rgb? ColourB, bool LabelsMissing, Known<Guid> TeamA, Known<Guid> TeamB);

    private TrackEditChoice _groupNotSet = null!;
    private GroupsData? _groups;
    private bool _hasMatch;
    private TrackEditChoice? _groupATeam;
    private TrackEditChoice? _groupBTeam;

    /// <summary>Gets the teams a colour group can be given: "not set", then the home and the away team.</summary>
    public IReadOnlyList<TrackEditChoice> GroupTeamChoices { get; private set; } = [];

    /// <summary>Gets the command that saves the teams chosen for the colour groups.</summary>
    public RelayCommand ApplyGroupsCommand { get; private set; } = null!;

    /// <summary>Gets the command that swaps the teams of group A and group B and saves.</summary>
    public RelayCommand SwapGroupsCommand { get; private set; } = null!;

    /// <summary>Gets whether the video has a CV run whose colour groups are known.</summary>
    public bool HasGroups => _groups is { LabelsMissing: false };

    /// <summary>Gets the line that says why there is nothing to choose (no run, groups unknown, no match), or empty.</summary>
    public string GroupsStatusText => _groups switch
    {
        null => Text[Strings.TrackEditGroupsNoRun],
        { LabelsMissing: true } => Text[Strings.TrackEditGroupsMissing],
        _ when !_hasMatch => Text[Strings.TrackEditGroupsNoMatch],
        _ => string.Empty,
    };

    /// <summary>Gets whether <see cref="GroupsStatusText"/> has something to say.</summary>
    public bool HasGroupsStatus => GroupsStatusText.Length > 0;

    /// <summary>Gets whether the teams of the groups can be chosen (groups known and a match with two teams).</summary>
    public bool CanChooseGroups => HasGroups && _hasMatch;

    /// <summary>Gets the line about group A: how many tracks and about which shirt colour.</summary>
    public string GroupATextLine => GroupLine(Strings.TrackEditGroupsA, _groups?.CountA, _groups?.ColourA);

    /// <summary>Gets the line about group B.</summary>
    public string GroupBTextLine => GroupLine(Strings.TrackEditGroupsB, _groups?.CountB, _groups?.ColourB);

    /// <summary>Gets the swatch of group A (grey when the colour is UNKNOWN; the line next to it says so).</summary>
    public SolidColorBrush SwatchA => SwatchOf(_groups?.ColourA);

    /// <summary>Gets the swatch of group B.</summary>
    public SolidColorBrush SwatchB => SwatchOf(_groups?.ColourB);

    /// <summary>Gets or sets the team chosen for group A (nothing is saved until the person saves).</summary>
    public TrackEditChoice? SelectedGroupATeam
    {
        get => _groupATeam;
        set
        {
            if (SetProperty(ref _groupATeam, value))
            {
                RaiseGroupCommands();
            }
        }
    }

    /// <summary>Gets or sets the team chosen for group B (nothing is saved until the person saves).</summary>
    public TrackEditChoice? SelectedGroupBTeam
    {
        get => _groupBTeam;
        set
        {
            if (SetProperty(ref _groupBTeam, value))
            {
                RaiseGroupCommands();
            }
        }
    }

    private void InitGroups()
    {
        _groupNotSet = new TrackEditChoice(null, null, () => Text[Strings.TrackEditGroupsChoiceNone]);
        GroupTeamChoices = [_groupNotSet];
        _groupATeam = _groupNotSet;
        _groupBTeam = _groupNotSet;
        ApplyGroupsCommand = new RelayCommand(_ => _ = ApplyGroupsAsync(swap: false), _ => CanChooseGroups && !HasPendingWork);
        SwapGroupsCommand = new RelayCommand(_ => _ = ApplyGroupsAsync(swap: true), _ => CanChooseGroups && !HasPendingWork);
    }

    private string GroupLine(string key, int? count, Rgb? colour)
    {
        if (count is not { } n)
        {
            return string.Empty;
        }

        var tracks = Text.Format(key, n.ToString(CultureInfo.InvariantCulture));
        var look = colour is { } c ? Text.Format(Strings.TrackEditGroupsColour, $"#{c.R:X2}{c.G:X2}{c.B:X2}") : Text[Strings.TrackEditGroupsColourUnknown];
        return $"{tracks}; {look}";
    }

    private static SolidColorBrush SwatchOf(Rgb? colour)
    {
        var brush = new SolidColorBrush(colour is { } c ? Color.FromRgb(c.R, c.G, c.B) : Color.FromRgb(128, 128, 128));
        brush.Freeze();
        return brush;
    }

    /// <summary>Reads the newest CV run of the video and the colour groups of its tracks (off the UI thread).</summary>
    private static GroupsData? ReadGroups(ProjectStore store, VideoId video, ReviewMatchContext match)
    {
        _ = match;
        var run = store.ListCvRuns(video).OrderByDescending(r => r.ImportedAt).FirstOrDefault();
        if (run is null)
        {
            return null;
        }

        var tracks = store.ListTracks(video).Where(t => t.CvRunId == run.Id).ToList();
        var groupA = tracks.Where(t => t.CvTeamLabel.TryGetValue(out var l) && l == CvTeamLabel.A).ToList();
        var groupB = tracks.Where(t => t.CvTeamLabel.TryGetValue(out var l) && l == CvTeamLabel.B).ToList();
        var missing = tracks.Count > 0 && tracks.All(t => !t.CvTeamLabel.IsKnown);
        return new GroupsData(run, groupA.Count, groupB.Count, MeanColour(groupA), MeanColour(groupB), missing, run.TeamA, run.TeamB);
    }

    /// <summary>The mean kit colour (CIELAB, as the CV measured it) of the tracks that have one, shown as an approximate sRGB colour; null when none has a known colour.</summary>
    private static Rgb? MeanColour(List<Track> tracks)
    {
        double l = 0, a = 0, b = 0;
        var n = 0;
        foreach (var track in tracks)
        {
            if (track.KitColourLab.TryGetValue(out var lab))
            {
                l += lab.L;
                a += lab.A;
                b += lab.B;
                n++;
            }
        }

        return n == 0 ? null : LabToRgb(l / n, a / n, b / n);
    }

    /// <summary>CIELAB (D65) to sRGB, rounded; only used for a swatch that says "approximate".</summary>
    internal static Rgb LabToRgb(double l, double a, double b)
    {
        var fy = (l + 16) / 116;
        var fx = fy + (a / 500);
        var fz = fy - (b / 200);
        static double Inverse(double t) => t * t * t > 0.008856 ? t * t * t : (t - (16.0 / 116)) / 7.787;
        var x = 0.95047 * Inverse(fx);
        var y = Inverse(fy);
        var z = 1.08883 * Inverse(fz);
        var rl = (3.2406 * x) - (1.5372 * y) - (0.4986 * z);
        var gl = (-0.9689 * x) + (1.8758 * y) + (0.0415 * z);
        var bl = (0.0557 * x) - (0.2040 * y) + (1.0570 * z);
        static byte Gamma(double c)
        {
            c = Math.Clamp(c, 0, 1);
            var v = c <= 0.0031308 ? 12.92 * c : (1.055 * Math.Pow(c, 1 / 2.4)) - 0.055;
            return (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        }

        return new Rgb(Gamma(rl), Gamma(gl), Gamma(bl));
    }

    private void ApplyGroups(GroupsData? groups, ReviewMatchContext? match)
    {
        _groups = groups;
        _hasMatch = match is { HasConfiguredMatch: true, HomeTeam: not null, AwayTeam: not null };
        var choices = new List<TrackEditChoice> { _groupNotSet };
        choices.AddRange(TeamChoices.Where(c => c.TeamId is not null));
        GroupTeamChoices = choices;
        _groupATeam = ChoiceFor(groups?.TeamA);
        _groupBTeam = ChoiceFor(groups?.TeamB);
        OnPropertyChanged(nameof(GroupTeamChoices));
        OnPropertyChanged(nameof(SelectedGroupATeam));
        OnPropertyChanged(nameof(SelectedGroupBTeam));
        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(GroupsStatusText));
        OnPropertyChanged(nameof(HasGroupsStatus));
        OnPropertyChanged(nameof(CanChooseGroups));
        OnPropertyChanged(nameof(GroupATextLine));
        OnPropertyChanged(nameof(GroupBTextLine));
        OnPropertyChanged(nameof(SwatchA));
        OnPropertyChanged(nameof(SwatchB));
        RaiseGroupCommands();
    }

    private TrackEditChoice ChoiceFor(Known<Guid>? team) =>
        team is { } known && known.TryGetValue(out var id) ? GroupTeamChoices.FirstOrDefault(c => c.TeamId == id) ?? _groupNotSet : _groupNotSet;

    private void RaiseGroupCommands()
    {
        ApplyGroupsCommand?.RaiseCanExecuteChanged();
        SwapGroupsCommand?.RaiseCanExecuteChanged();
        RaiseReviewCommands();
    }

    private async Task ApplyGroupsAsync(bool swap)
    {
        if (_groups is not { } groups)
        {
            return;
        }

        if (swap)
        {
            (_groupATeam, _groupBTeam) = (_groupBTeam, _groupATeam);
            OnPropertyChanged(nameof(SelectedGroupATeam));
            OnPropertyChanged(nameof(SelectedGroupBTeam));
        }

        if (_groupATeam?.TeamId is not { } teamA || _groupBTeam?.TeamId is not { } teamB)
        {
            ShowError(() => Text[Strings.TrackEditGroupsNeedBoth], null);
            return;
        }

        if (teamA == teamB)
        {
            ShowError(() => Text[Strings.TrackEditGroupsSame], null);
            return;
        }

        await RunEditAsync(store =>
        {
            var result = store.SetCvRunTeamMapping(new SetCvRunTeamMappingCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, groups.Run.Id, Known.Of(teamA), Known.Of(teamB)));
            return new EditOutcome(() => Text.Format(Strings.TrackEditDoneMapping, result.TrackIds.Count.ToString(CultureInfo.InvariantCulture)), null, ClearSecond: false);
        }).ConfigureAwait(true);
    }

    /// <summary>The text the groups hint line shows.</summary>
    public string GroupsHintText => Text[Strings.TrackEditGroupsHint];
}

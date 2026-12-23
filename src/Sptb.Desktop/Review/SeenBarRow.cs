using Sptb.Analytics.Tracking;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Shell;

namespace Sptb.Desktop.Review;

/// <summary>One track of the list "all tracks in this range" (T39). The playhead is not here: every row's bar takes it from the list's view model.</summary>
public sealed class SeenBarRow : ObservableObject
{
    private readonly Func<string> _seenText;
    private readonly Func<string> _barName;

    internal SeenBarRow(int index, Guid trackId, string label, TrackCoverage coverage, Func<string> seenText, Func<string> barName, RelayCommand seek)
    {
        Index = index;
        TrackId = trackId;
        Label = label;
        Coverage = coverage;
        _seenText = seenText;
        _barName = barName;
        SeekCommand = seek;
    }

    /// <summary>Gets the position in the list (0-based; the AutomationIds are built from it).</summary>
    public int Index { get; }

    /// <summary>Gets the track.</summary>
    public Guid TrackId { get; }

    /// <summary>Gets the short name of the track.</summary>
    public string Label { get; }

    /// <summary>Gets the coverage of the track in the shown range.</summary>
    public TrackCoverage Coverage { get; }

    /// <summary>Gets the share seen, in the language of the moment it is read.</summary>
    public string SeenText => _seenText();

    /// <summary>Gets the accessible name of the row's bar.</summary>
    public string BarName => _barName();

    /// <summary>Gets the command of a click on the bar (parameter: the frame): selects the track and shows the frame.</summary>
    public RelayCommand SeekCommand { get; }

    /// <summary>Gets the AutomationId of the label.</summary>
    public string LabelId => AutomationIds.ReviewSeenRow(Index, AutomationIds.ReviewSeenRowPartLabel);

    /// <summary>Gets the AutomationId of the bar.</summary>
    public string BarId => AutomationIds.ReviewSeenRow(Index, AutomationIds.ReviewSeenRowPartBar);

    /// <summary>Gets the AutomationId of the share seen.</summary>
    public string SeenId => AutomationIds.ReviewSeenRow(Index, AutomationIds.ReviewSeenRowPartSeen);

    internal void RaiseText()
    {
        OnPropertyChanged(nameof(SeenText));
        OnPropertyChanged(nameof(BarName));
    }

    /// <inheritdoc/>
    public override string ToString() => Label + " " + SeenText;
}

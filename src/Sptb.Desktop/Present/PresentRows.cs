using System.Globalization;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;
using Sptb.Media.Playback;

namespace Sptb.Desktop.Present;

/// <summary>Text shared by the rows of the clip list and the playlist.</summary>
internal static class RowText
{
    /// <summary>Button label in the current language plus the outcome when it is known, or the bare code when the button is not known.</summary>
    public static string EventLabel(Event ev, CodeButton? button)
    {
        var label = button is null ? ev.Code : (Loc.Instance.Language == AppLanguage.Thai ? button.LabelTh : button.LabelEn);
        return ev.Outcome.IsKnown ? $"{label} [{ev.Outcome.Value}]" : label;
    }

    /// <summary>"Clip: frames a to b" or "Clip: UNKNOWN" with the note that the default lead/lag were used.</summary>
    public static string Range(ClipPlan plan)
    {
        if (plan.Range is not { } range)
        {
            return Loc.Instance[Strings.PresentClipRangeUnknown];
        }

        var text = Loc.Instance.Format(
            Strings.PresentClipRange,
            range.Span.Start.ToString(CultureInfo.InvariantCulture),
            range.Span.End.ToString(CultureInfo.InvariantCulture));
        return plan.UsedDefaultLeadLag ? text + " " + Loc.Instance[Strings.PresentClipDefaultLeadLag] : text;
    }

    /// <summary>The reason a clip cannot be cut, in the current language.</summary>
    public static string Problem(ClipPlanProblem problem) => Loc.Instance[problem switch
    {
        ClipPlanProblem.EventMissing => Strings.PresentSkipMissing,
        ClipPlanProblem.EventDeleted => Strings.PresentEventDeleted,
        ClipPlanProblem.VideoNotInProject => Strings.PresentSkipNoVideo,
        ClipPlanProblem.OutsideVideo => Strings.PresentSkipOutside,
        _ => Strings.PresentSkipMissing,
    }];

    /// <summary>Short name of an encoder (the same in both languages: they are product names).</summary>
    public static string EncoderName(ClipEncoder encoder) => encoder switch
    {
        ClipEncoder.MediaFoundation => "MF",
        ClipEncoder.Nvenc => "NVENC",
        ClipEncoder.Amf => "AMF",
        ClipEncoder.Qsv => "QSV",
        _ => encoder.ToString(),
    };
}

/// <summary>One event in the clip list.</summary>
public sealed class ClipRowViewModel : LocalizedObject
{
    private readonly PresentPageViewModel _owner;
    private readonly string? _teamName;
    private readonly string? _playerName;
    private bool _isChecked;

    internal ClipRowViewModel(PresentPageViewModel owner, int index, Event ev, CodeButton? button, ClipPlan plan, string? teamName, string? playerName)
    {
        _owner = owner;
        Index = index;
        Event = ev;
        Button = button;
        Plan = plan;
        _teamName = teamName;
        _playerName = playerName;
        PreviewCommand = new AsyncRelayCommand(() => _owner.PreviewClipAsync(this), _owner.ShowPlaybackFailure, () => Plan.IsPlayable && !_owner.IsExporting);
    }

    /// <summary>Gets the position in the list (0 is the first row).</summary>
    public int Index { get; }

    /// <summary>Gets the stored event.</summary>
    public Event Event { get; }

    /// <summary>Gets the button definition the event was tagged with, or null when it cannot be found.</summary>
    public CodeButton? Button { get; }

    /// <summary>Gets the clip of the event.</summary>
    public ClipPlan Plan { get; }

    /// <summary>Gets the first frame of the clip, or null (UNKNOWN) when the event has no clip.</summary>
    public long? StartFrame => Plan.Range?.Span.Start;

    /// <summary>Gets the last frame of the clip, or null (UNKNOWN) when the event has no clip.</summary>
    public long? EndFrame => Plan.Range?.Span.End;

    /// <summary>Gets or sets a value indicating whether the row is checked for "add to playlist".</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
            {
                _owner.OnCheckedChanged();
            }
        }
    }

    /// <summary>Gets the button label (and outcome) in the current language.</summary>
    public string Label => RowText.EventLabel(Event, Button);

    /// <summary>Gets mm:ss of the event in its video; "--:--" (UNKNOWN) when the video is not bound.</summary>
    public string TimeText => ClipText.TimeAt(Event.Span.Start, Plan.Timing);

    /// <summary>Gets the team and the player of the event, in the current language.</summary>
    public string DetailText
    {
        get
        {
            var team = _teamName ?? Text[Strings.TagDraftUnassigned];
            return _playerName is null ? team : $"{team} / {_playerName}";
        }
    }

    /// <summary>Gets the frames of the clip, or UNKNOWN.</summary>
    public string RangeText => RowText.Range(Plan);

    /// <summary>Gets the command that plays this clip in the video area.</summary>
    public AsyncRelayCommand PreviewCommand { get; }

    /// <summary>Gets the UI Automation id of the check box.</summary>
    public string ClipCheckId => AutomationIds.PresentClip(Index, AutomationIds.PresentPartCheck);

    /// <summary>Gets the UI Automation id of the label.</summary>
    public string ClipLabelId => AutomationIds.PresentClip(Index, AutomationIds.PresentPartLabel);

    /// <summary>Gets the UI Automation id of the play button.</summary>
    public string ClipPlayId => AutomationIds.PresentClip(Index, AutomationIds.PresentPartPlay);

    internal void RaiseCanPreview() => PreviewCommand.RaiseCanExecuteChanged();
}

/// <summary>One place in the playlist. An item whose event was deleted is still here and says so.</summary>
public sealed class PlaylistItemViewModel : LocalizedObject
{
    internal PlaylistItemViewModel(int index, PlaylistEntry entry, CodeButton? button, ClipPlan plan)
    {
        Index = index;
        Entry = entry;
        Button = button;
        Plan = plan;
    }

    /// <summary>Gets the position in the list (0 is the first).</summary>
    public int Index { get; }

    /// <summary>Gets the playlist item and the event it points at (a deleted event is still there).</summary>
    public PlaylistEntry Entry { get; }

    /// <summary>Gets the button definition of the event, or null.</summary>
    public CodeButton? Button { get; }

    /// <summary>Gets the clip of the event, or why there is none.</summary>
    public ClipPlan Plan { get; }

    /// <summary>Gets a value indicating whether the event was deleted after it was added.</summary>
    public bool IsEventDeleted => Entry.IsEventDeleted;

    /// <summary>Gets the number shown before the label (1, 2, 3, ...).</summary>
    public string NumberText => (Index + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>Gets the label: the button label, or "Event deleted" when the event is gone.</summary>
    public string Label => IsEventDeleted ? Text[Strings.PresentEventDeleted] : RowText.EventLabel(Entry.Event, Button);

    /// <summary>Gets the code and the time of the event, and the frames of the clip.</summary>
    public string DetailText
    {
        get
        {
            var time = ClipText.TimeAt(Entry.Event.Span.Start, Plan.Timing);
            return IsEventDeleted ? $"{Entry.Event.Code} @ {time}" : $"@ {time}  {RowText.Range(Plan)}";
        }
    }

    /// <summary>Gets the UI Automation id of the label.</summary>
    public string ItemLabelId => AutomationIds.PresentItem(Index, AutomationIds.PresentPartLabel);
}

/// <summary>An encoder in the encoder list.</summary>
public sealed class EncoderOption : LocalizedObject
{
    internal EncoderOption(ClipEncoder encoder) => Encoder = encoder;

    /// <summary>Gets the encoder.</summary>
    public ClipEncoder Encoder { get; }

    /// <summary>Gets the name in the current language.</summary>
    public string DisplayName => Text[Encoder switch
    {
        ClipEncoder.Nvenc => Strings.PresentEncoderNvenc,
        ClipEncoder.Amf => Strings.PresentEncoderAmf,
        ClipEncoder.Qsv => Strings.PresentEncoderQsv,
        _ => Strings.PresentEncoderMf,
    }];
}

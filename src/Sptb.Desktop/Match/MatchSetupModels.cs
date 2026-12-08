using System.Collections.ObjectModel;
using System.Globalization;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using DomainVideo = Sptb.Domain.Video;

namespace Sptb.Desktop.MatchSetup;

/// <summary>Attacking direction choice in the Match Setup UI (domain-v1 §3).</summary>
public enum PlayDirectionOption
{
    /// <summary>Not yet tagged (<c>Known.Unknown(NotTagged)</c>).</summary>
    Unknown = 0,

    /// <summary>Attacking toward G2.</summary>
    TowardG2 = 1,

    /// <summary>Attacking toward G1.</summary>
    TowardG1 = 2,
}

/// <summary>Which kit colour slot is currently targeted by the colour picker or frame eyedropper.</summary>
public enum KitColorSlot
{
    /// <summary>None active.</summary>
    None = 0,

    /// <summary>Home primary kit.</summary>
    HomePrimary = 1,

    /// <summary>Home secondary kit.</summary>
    HomeSecondary = 2,

    /// <summary>Home goalkeeper kit.</summary>
    HomeGoalkeeper = 3,

    /// <summary>Away primary kit.</summary>
    AwayPrimary = 4,

    /// <summary>Away secondary kit.</summary>
    AwaySecondary = 5,

    /// <summary>Away goalkeeper kit.</summary>
    AwayGoalkeeper = 6,
}

/// <summary>Localized item for an attacking-direction combo box.</summary>
public sealed class PlayDirectionChoice : LocalizedObject
{
    private readonly string _key;

    /// <summary>Creates a choice.</summary>
    public PlayDirectionChoice(PlayDirectionOption value, string resourceKey)
    {
        Value = value;
        _key = resourceKey;
    }

    /// <summary>Gets the option value.</summary>
    public PlayDirectionOption Value { get; }

    /// <summary>Gets the translated label.</summary>
    public string Label => Text[_key];

    /// <inheritdoc/>
    public override string ToString() => Label;
}

/// <summary>Editable row for one player on a team's roster.</summary>
public sealed class PlayerRowViewModel : LocalizedObject
{
    private readonly Action _onChanged;
    private int _index;
    private string _displayName = string.Empty;
    private string _shirtNumberText = string.Empty;
    private string _positionText = string.Empty;
    private bool _isDuplicateShirt;

    /// <summary>Creates a player row.</summary>
    public PlayerRowViewModel(Guid id, string sideTag, int index, Action onChanged, Action<PlayerRowViewModel> onRemove)
    {
        Id = id;
        SideTag = sideTag;
        _index = index;
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
        RemoveCommand = new RelayCommand(_ => onRemove(this));
    }

    /// <summary>Gets the domain player id.</summary>
    public Guid Id { get; }

    /// <summary>Gets <c>Home</c> or <c>Away</c>.</summary>
    public string SideTag { get; }

    /// <summary>Gets or sets the row index for AutomationIds.</summary>
    public int Index
    {
        get => _index;
        internal set
        {
            if (SetProperty(ref _index, value))
            {
                OnPropertyChanged(nameof(NameId));
                OnPropertyChanged(nameof(ShirtId));
                OnPropertyChanged(nameof(PositionId));
                OnPropertyChanged(nameof(RemoveId));
            }
        }
    }

    /// <summary>Gets or sets the player's display name.</summary>
    public string DisplayName
    {
        get => _displayName;
        set => SetProperty(ref _displayName, value ?? string.Empty);
    }

    /// <summary>Gets or sets the optional jersey number text (empty = UNKNOWN).</summary>
    public string ShirtNumberText
    {
        get => _shirtNumberText;
        set
        {
            if (SetProperty(ref _shirtNumberText, value ?? string.Empty))
            {
                _onChanged();
            }
        }
    }

    /// <summary>Gets or sets the optional position text (empty = UNKNOWN).</summary>
    public string PositionText
    {
        get => _positionText;
        set => SetProperty(ref _positionText, value ?? string.Empty);
    }

    /// <summary>Gets whether this player's shirt number duplicates another player on the same team.</summary>
    public bool IsDuplicateShirt
    {
        get => _isDuplicateShirt;
        internal set => SetProperty(ref _isDuplicateShirt, value);
    }

    /// <summary>Gets the remove command.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Gets the AutomationId of the name box.</summary>
    public string NameId => AutomationIds.MatchPlayer(SideTag, Index, "Name");

    /// <summary>Gets the AutomationId of the shirt number box.</summary>
    public string ShirtId => AutomationIds.MatchPlayer(SideTag, Index, "Shirt");

    /// <summary>Gets the AutomationId of the position box.</summary>
    public string PositionId => AutomationIds.MatchPlayer(SideTag, Index, "Position");

    /// <summary>Gets the AutomationId of the remove button.</summary>
    public string RemoveId => AutomationIds.MatchPlayer(SideTag, Index, "Remove");

    /// <summary>Tries to parse <see cref="ShirtNumberText"/> when non-empty.</summary>
    public bool TryParseShirtNumber(out int? number)
    {
        if (string.IsNullOrWhiteSpace(ShirtNumberText))
        {
            number = null;
            return true;
        }

        if (int.TryParse(ShirtNumberText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0)
        {
            number = parsed;
            return true;
        }

        number = null;
        return false;
    }
}

/// <summary>Display item for a bound video in the period video selector.</summary>
public sealed class PeriodVideoItem
{
    /// <summary>Creates a video choice.</summary>
    public PeriodVideoItem(DomainVideo video)
    {
        Video = video ?? throw new ArgumentNullException(nameof(video));
    }

    /// <summary>Gets the bound video.</summary>
    public DomainVideo Video { get; }

    /// <summary>Gets the display label.</summary>
    public string Label => string.Create(
        CultureInfo.InvariantCulture,
        $"{Path.GetFileName(Video.OriginalPath)} ({Video.FrameCount} frames)");

    /// <inheritdoc/>
    public override string ToString() => Label;
}

/// <summary>Editable row for one match period and its Home/Away attacking directions.</summary>
public sealed class PeriodRowViewModel : LocalizedObject
{
    private int _index;
    private PeriodVideoItem? _selectedVideo;
    private string _startFrameText = string.Empty;
    private string _endFrameText = string.Empty;
    private PlayDirectionOption _homeDirection = PlayDirectionOption.Unknown;
    private PlayDirectionOption _awayDirection = PlayDirectionOption.Unknown;

    /// <summary>Creates a period row.</summary>
    public PeriodRowViewModel(
        int index,
        ObservableCollection<PeriodVideoItem> availableVideos,
        IReadOnlyList<PlayDirectionChoice> directionChoices,
        Action<PeriodRowViewModel> onRemove)
    {
        _index = index;
        AvailableVideos = availableVideos ?? throw new ArgumentNullException(nameof(availableVideos));
        DirectionChoices = directionChoices ?? throw new ArgumentNullException(nameof(directionChoices));
        RemoveCommand = new RelayCommand(_ => onRemove(this));
    }

    /// <summary>Gets the project's bound videos.</summary>
    public ObservableCollection<PeriodVideoItem> AvailableVideos { get; }

    /// <summary>Gets the attacking-direction choices.</summary>
    public IReadOnlyList<PlayDirectionChoice> DirectionChoices { get; }

    /// <summary>Gets or sets the 1-based period index.</summary>
    public int Index
    {
        get => _index;
        internal set
        {
            if (SetProperty(ref _index, value))
            {
                OnPropertyChanged(nameof(TitleText));
                OnPropertyChanged(nameof(VideoId));
                OnPropertyChanged(nameof(StartFrameId));
                OnPropertyChanged(nameof(EndFrameId));
                OnPropertyChanged(nameof(HomeDirId));
                OnPropertyChanged(nameof(AwayDirId));
                OnPropertyChanged(nameof(RemoveId));
                OnPropertyChanged(nameof(RangeHintId));
            }
        }
    }

    /// <summary>Gets the translated period heading.</summary>
    public string TitleText => Text.Format(Strings.MatchPeriodLabel, Index.ToString(CultureInfo.InvariantCulture));

    /// <summary>Gets or sets the bound video for this period.</summary>
    public PeriodVideoItem? SelectedVideo
    {
        get => _selectedVideo;
        set
        {
            if (SetProperty(ref _selectedVideo, value))
            {
                OnPropertyChanged(nameof(RangeHintText));
            }
        }
    }

    /// <summary>Gets or sets the start frame text (empty = UNKNOWN).</summary>
    public string StartFrameText
    {
        get => _startFrameText;
        set => SetProperty(ref _startFrameText, value ?? string.Empty);
    }

    /// <summary>Gets or sets the end frame text (empty = UNKNOWN).</summary>
    public string EndFrameText
    {
        get => _endFrameText;
        set => SetProperty(ref _endFrameText, value ?? string.Empty);
    }

    /// <summary>Gets or sets the home team's attacking direction in this period.</summary>
    public PlayDirectionOption HomeDirection
    {
        get => _homeDirection;
        set => SetProperty(ref _homeDirection, value);
    }

    /// <summary>Gets or sets the away team's attacking direction in this period.</summary>
    public PlayDirectionOption AwayDirection
    {
        get => _awayDirection;
        set => SetProperty(ref _awayDirection, value);
    }

    /// <summary>Gets the valid frame range hint for the selected video.</summary>
    public string RangeHintText => SelectedVideo is { } item
        ? Text.Format(
            Strings.MatchPeriodRangeHint,
            (item.Video.FrameCount - 1).ToString(CultureInfo.InvariantCulture),
            item.Video.FrameCount.ToString(CultureInfo.InvariantCulture))
        : Text[Strings.MatchPeriodNoVideo];

    /// <summary>Gets the remove command.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Gets the AutomationId of the video combo box.</summary>
    public string VideoId => AutomationIds.MatchPeriod(Index, "Video");

    /// <summary>Gets the AutomationId of the start frame box.</summary>
    public string StartFrameId => AutomationIds.MatchPeriod(Index, "StartFrame");

    /// <summary>Gets the AutomationId of the end frame box.</summary>
    public string EndFrameId => AutomationIds.MatchPeriod(Index, "EndFrame");

    /// <summary>Gets the AutomationId of the home attacking direction combo box.</summary>
    public string HomeDirId => AutomationIds.MatchPeriod(Index, "HomeDir");

    /// <summary>Gets the AutomationId of the away attacking direction combo box.</summary>
    public string AwayDirId => AutomationIds.MatchPeriod(Index, "AwayDir");

    /// <summary>Gets the AutomationId of the remove period button.</summary>
    public string RemoveId => AutomationIds.MatchPeriod(Index, "Remove");

    /// <summary>Gets the AutomationId of the range hint text.</summary>
    public string RangeHintId => AutomationIds.MatchPeriod(Index, "RangeHint");
}

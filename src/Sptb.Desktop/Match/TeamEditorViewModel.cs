using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Domain;

namespace Sptb.Desktop.MatchSetup;

/// <summary>Editor view model for one team (Home or Away), including kit colours, player roster, duplicate shirt warning, and saved-library export.</summary>
public sealed class TeamEditorViewModel : LocalizedObject
{
    private readonly Action<TeamEditorViewModel, KitColorSlot> _onPickColor;
    private readonly Action<TeamEditorViewModel, KitColorSlot> _onEyedropColor;
    private readonly Action<TeamEditorViewModel> _onSaveToLibrary;
    private readonly List<Guid> _deletedPlayerIds = [];
    private string _name = string.Empty;
    private string _shortName = string.Empty;
    private Rgb? _kitPrimary;
    private Rgb? _kitSecondary;
    private Rgb? _goalkeeperKit;
    private List<int> _duplicateShirts = [];

    /// <summary>Creates a team editor.</summary>
    public TeamEditorViewModel(
        string sideTag,
        string headerKey,
        Action<TeamEditorViewModel, KitColorSlot> onPickColor,
        Action<TeamEditorViewModel, KitColorSlot> onEyedropColor,
        Action<TeamEditorViewModel> onSaveToLibrary)
    {
        SideTag = sideTag;
        HeaderKey = headerKey;
        _onPickColor = onPickColor;
        _onEyedropColor = onEyedropColor;
        _onSaveToLibrary = onSaveToLibrary;

        AddPlayerCommand = new RelayCommand(_ => AddNewPlayer());
        PickPrimaryCommand = new RelayCommand(_ => _onPickColor(this, IsHome ? KitColorSlot.HomePrimary : KitColorSlot.AwayPrimary));
        PickSecondaryCommand = new RelayCommand(_ => _onPickColor(this, IsHome ? KitColorSlot.HomeSecondary : KitColorSlot.AwaySecondary));
        PickGoalkeeperCommand = new RelayCommand(_ => _onPickColor(this, IsHome ? KitColorSlot.HomeGoalkeeper : KitColorSlot.AwayGoalkeeper));
        EyedropPrimaryCommand = new RelayCommand(_ => _onEyedropColor(this, IsHome ? KitColorSlot.HomePrimary : KitColorSlot.AwayPrimary));
        EyedropSecondaryCommand = new RelayCommand(_ => _onEyedropColor(this, IsHome ? KitColorSlot.HomeSecondary : KitColorSlot.AwaySecondary));
        EyedropGoalkeeperCommand = new RelayCommand(_ => _onEyedropColor(this, IsHome ? KitColorSlot.HomeGoalkeeper : KitColorSlot.AwayGoalkeeper));
        ClearPrimaryCommand = new RelayCommand(_ => KitPrimary = null);
        ClearSecondaryCommand = new RelayCommand(_ => KitSecondary = null);
        ClearGoalkeeperCommand = new RelayCommand(_ => GoalkeeperKit = null);
        SaveToLibraryCommand = new RelayCommand(_ => _onSaveToLibrary(this));
    }

    /// <summary>Gets <c>Home</c> or <c>Away</c>.</summary>
    public string SideTag { get; }

    /// <summary>Gets whether this is the home team.</summary>
    public bool IsHome => string.Equals(SideTag, "Home", StringComparison.Ordinal);

    /// <summary>Gets the header resource key.</summary>
    public string HeaderKey { get; }

    /// <summary>Gets the localized section heading.</summary>
    public string HeaderText => Text[HeaderKey];

    /// <summary>Gets or sets the domain team id.</summary>
    public Guid TeamId { get; internal set; } = Guid.NewGuid();

    /// <summary>Gets or sets whether this team was marked saved for reuse.</summary>
    public bool IsSavedForReuse { get; set; }

    /// <summary>Gets or sets the team name.</summary>
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value ?? string.Empty);
    }

    /// <summary>Gets or sets the team short name.</summary>
    public string ShortName
    {
        get => _shortName;
        set => SetProperty(ref _shortName, value ?? string.Empty);
    }

    /// <summary>Gets or sets the primary kit colour (null = UNKNOWN: the user has not picked one; F-33).</summary>
    public Rgb? KitPrimary
    {
        get => _kitPrimary;
        set
        {
            if (SetProperty(ref _kitPrimary, value))
            {
                OnPropertyChanged(nameof(HasKitPrimary));
                OnPropertyChanged(nameof(KitPrimaryText));
                OnPropertyChanged(nameof(KitPrimaryBrush));
            }
        }
    }

    /// <summary>Gets whether the primary kit colour was picked.</summary>
    public bool HasKitPrimary => KitPrimary.HasValue;

    /// <summary>Gets the primary kit hex, or "colour not picked" while it is UNKNOWN.</summary>
    public string KitPrimaryText => KitPrimary is { } rgb ? ColorMath.FormatHex(rgb) : Text[Strings.MatchTeamKitNotPicked];

    /// <summary>Gets a frozen brush for <see cref="KitPrimary"/>, or a hatched pattern while it is UNKNOWN (never a team colour that nobody picked).</summary>
    public Brush KitPrimaryBrush => KitPrimary is { } rgb ? FrozenBrush(rgb) : NotPickedBrush;

    /// <summary>Gets or sets the optional secondary kit colour (null = UNKNOWN).</summary>
    public Rgb? KitSecondary
    {
        get => _kitSecondary;
        set
        {
            if (SetProperty(ref _kitSecondary, value))
            {
                OnPropertyChanged(nameof(HasKitSecondary));
                OnPropertyChanged(nameof(KitSecondaryText));
                OnPropertyChanged(nameof(KitSecondaryBrush));
            }
        }
    }

    /// <summary>Gets whether secondary kit colour is set.</summary>
    public bool HasKitSecondary => KitSecondary.HasValue;

    /// <summary>Gets the secondary kit hex or translated UNKNOWN.</summary>
    public string KitSecondaryText => KitSecondary is { } rgb ? ColorMath.FormatHex(rgb) : Text[Strings.MatchTeamColorUnknown];

    /// <summary>Gets a frozen brush for <see cref="KitSecondary"/> (or transparent when UNKNOWN).</summary>
    public Brush KitSecondaryBrush => KitSecondary is { } rgb ? FrozenBrush(rgb) : Brushes.Transparent;

    /// <summary>Gets or sets the optional goalkeeper kit colour (null = UNKNOWN).</summary>
    public Rgb? GoalkeeperKit
    {
        get => _goalkeeperKit;
        set
        {
            if (SetProperty(ref _goalkeeperKit, value))
            {
                OnPropertyChanged(nameof(HasGoalkeeperKit));
                OnPropertyChanged(nameof(GoalkeeperKitText));
                OnPropertyChanged(nameof(GoalkeeperKitBrush));
            }
        }
    }

    /// <summary>Gets whether goalkeeper kit colour is set.</summary>
    public bool HasGoalkeeperKit => GoalkeeperKit.HasValue;

    /// <summary>Gets the goalkeeper kit hex or translated UNKNOWN.</summary>
    public string GoalkeeperKitText => GoalkeeperKit is { } rgb ? ColorMath.FormatHex(rgb) : Text[Strings.MatchTeamColorUnknown];

    /// <summary>Gets a frozen brush for <see cref="GoalkeeperKit"/> (or transparent when UNKNOWN).</summary>
    public Brush GoalkeeperKitBrush => GoalkeeperKit is { } rgb ? FrozenBrush(rgb) : Brushes.Transparent;

    /// <summary>Gets the team's player roster.</summary>
    public ObservableCollection<PlayerRowViewModel> Players { get; } = [];

    /// <summary>Gets whether duplicate jersey numbers exist in this team.</summary>
    public bool HasDuplicateShirtWarning => _duplicateShirts.Count > 0;

    /// <summary>Gets the localized duplicate jersey warning.</summary>
    public string DuplicateShirtWarningText => _duplicateShirts.Count > 0
        ? Text.Format(Strings.MatchPlayersDuplicateShirt, string.Join(", ", _duplicateShirts.Select(n => n.ToString(CultureInfo.InvariantCulture))))
        : string.Empty;

    /// <summary>Gets player ids deleted from this team since the last load/save.</summary>
    internal IReadOnlyList<Guid> DeletedPlayerIds => _deletedPlayerIds;

    /// <summary>Adds a player row.</summary>
    public RelayCommand AddPlayerCommand { get; }

    /// <summary>Opens the custom colour picker for primary kit.</summary>
    public RelayCommand PickPrimaryCommand { get; }

    /// <summary>Opens the custom colour picker for secondary kit.</summary>
    public RelayCommand PickSecondaryCommand { get; }

    /// <summary>Opens the custom colour picker for goalkeeper kit.</summary>
    public RelayCommand PickGoalkeeperCommand { get; }

    /// <summary>Activates frame eyedropper for primary kit.</summary>
    public RelayCommand EyedropPrimaryCommand { get; }

    /// <summary>Activates frame eyedropper for secondary kit.</summary>
    public RelayCommand EyedropSecondaryCommand { get; }

    /// <summary>Activates frame eyedropper for goalkeeper kit.</summary>
    public RelayCommand EyedropGoalkeeperCommand { get; }

    /// <summary>Clears primary kit back to UNKNOWN.</summary>
    public RelayCommand ClearPrimaryCommand { get; }

    /// <summary>Clears secondary kit back to UNKNOWN.</summary>
    public RelayCommand ClearSecondaryCommand { get; }

    /// <summary>Clears goalkeeper kit back to UNKNOWN.</summary>
    public RelayCommand ClearGoalkeeperCommand { get; }

    /// <summary>Saves this team to the reusable library (<c>teams.json</c>).</summary>
    public RelayCommand SaveToLibraryCommand { get; }

    /// <summary>AutomationId for team name input.</summary>
    public string NameId => AutomationIds.MatchTeam(SideTag, "Name");

    /// <summary>AutomationId for short name input.</summary>
    public string ShortNameId => AutomationIds.MatchTeam(SideTag, "ShortName");

    /// <summary>AutomationId for primary colour picker button.</summary>
    public string PrimaryPickId => AutomationIds.MatchTeam(SideTag, "PrimaryPick");

    /// <summary>AutomationId for primary eyedropper button.</summary>
    public string PrimaryEyedropId => AutomationIds.MatchTeam(SideTag, "PrimaryEyedrop");

    /// <summary>AutomationId for primary clear button.</summary>
    public string PrimaryClearId => AutomationIds.MatchTeam(SideTag, "PrimaryClear");

    /// <summary>AutomationId for secondary colour picker button.</summary>
    public string SecondaryPickId => AutomationIds.MatchTeam(SideTag, "SecondaryPick");

    /// <summary>AutomationId for secondary eyedropper button.</summary>
    public string SecondaryEyedropId => AutomationIds.MatchTeam(SideTag, "SecondaryEyedrop");

    /// <summary>AutomationId for secondary clear button.</summary>
    public string SecondaryClearId => AutomationIds.MatchTeam(SideTag, "SecondaryClear");

    /// <summary>AutomationId for goalkeeper colour picker button.</summary>
    public string GkPickId => AutomationIds.MatchTeam(SideTag, "GkPick");

    /// <summary>AutomationId for goalkeeper eyedropper button.</summary>
    public string GkEyedropId => AutomationIds.MatchTeam(SideTag, "GkEyedrop");

    /// <summary>AutomationId for goalkeeper clear button.</summary>
    public string GkClearId => AutomationIds.MatchTeam(SideTag, "GkClear");

    /// <summary>AutomationId for save-to-library button.</summary>
    public string SaveLibraryId => AutomationIds.MatchTeam(SideTag, "SaveLibrary");

    /// <summary>AutomationId for add-player button.</summary>
    public string AddPlayerId => AutomationIds.MatchTeam(SideTag, "AddPlayer");

    /// <summary>AutomationId for players list.</summary>
    public string PlayersListId => AutomationIds.MatchTeam(SideTag, "PlayersList");

    /// <summary>AutomationId for duplicate shirt warning text.</summary>
    public string DuplicateWarnId => AutomationIds.MatchTeam(SideTag, "DuplicateWarn");

    /// <summary>Loads domain <paramref name="team"/> and <paramref name="players"/> into this editor.</summary>
    public void LoadFrom(Team team, IReadOnlyList<Player> players)
    {
        ArgumentNullException.ThrowIfNull(team);
        ArgumentNullException.ThrowIfNull(players);
        TeamId = team.Id;
        IsSavedForReuse = team.IsSavedForReuse;
        Name = team.Name;
        ShortName = team.ShortName;
        KitPrimary = team.KitPrimary.TryGetValue(out var primary) ? primary : null;
        KitSecondary = team.KitSecondary.TryGetValue(out var sec) ? sec : null;
        GoalkeeperKit = team.GoalkeeperKit.TryGetValue(out var gk) ? gk : null;
        _deletedPlayerIds.Clear();
        Players.Clear();
        foreach (var p in players)
        {
            var row = new PlayerRowViewModel(p.Id, SideTag, Players.Count, RecomputeDuplicates, RemovePlayer)
            {
                DisplayName = p.DisplayName,
                ShirtNumberText = p.ShirtNumber.TryGetValue(out var num) ? num.ToString(CultureInfo.InvariantCulture) : string.Empty,
                PositionText = p.Position.TryGetValue(out var pos) ? pos : string.Empty,
            };
            Players.Add(row);
        }

        RecomputeDuplicates();
    }

    /// <summary>Applies a saved team template while keeping this slot's <see cref="TeamId"/> distinct.</summary>
    public void ApplySavedTeam(SavedTeamEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Name = entry.Name;
        ShortName = entry.ShortName;
        KitPrimary = entry.KitPrimary;
        KitSecondary = entry.KitSecondary;
        GoalkeeperKit = entry.GoalkeeperKit;
        foreach (var existing in Players)
        {
            _deletedPlayerIds.Add(existing.Id);
        }

        Players.Clear();
        foreach (var p in entry.Players)
        {
            var row = new PlayerRowViewModel(Guid.NewGuid(), SideTag, Players.Count, RecomputeDuplicates, RemovePlayer)
            {
                DisplayName = p.DisplayName,
                ShirtNumberText = p.ShirtNumber is { } num ? num.ToString(CultureInfo.InvariantCulture) : string.Empty,
                PositionText = p.Position ?? string.Empty,
            };
            Players.Add(row);
        }

        RecomputeDuplicates();
    }

    /// <summary>Resets to a blank team; no kit colour is picked (all UNKNOWN).</summary>
    public void Reset()
    {
        TeamId = Guid.NewGuid();
        Name = string.Empty;
        ShortName = string.Empty;
        KitPrimary = null;
        KitSecondary = null;
        GoalkeeperKit = null;
        _deletedPlayerIds.Clear();
        Players.Clear();
        RecomputeDuplicates();
    }

    /// <summary>Converts current inputs to a domain <see cref="Team"/>.</summary>
    public Team ToDomainTeam() => new()
    {
        Id = TeamId,
        Name = Name.Trim(),
        ShortName = ShortName.Trim(),
        KitPrimary = KitPrimary is { } primary ? Known.Of(primary) : Known.Unknown<Rgb>(UnknownReason.NotTagged),
        KitSecondary = KitSecondary is { } sec ? Known.Of(sec) : Known.Unknown<Rgb>(UnknownReason.NotTagged),
        GoalkeeperKit = GoalkeeperKit is { } gk ? Known.Of(gk) : Known.Unknown<Rgb>(UnknownReason.NotTagged),
        IsSavedForReuse = IsSavedForReuse,
    };

    /// <summary>Converts current inputs to a <see cref="SavedTeamEntry"/> for <c>teams.json</c>.</summary>
    public SavedTeamEntry ToSavedTeamEntry(Guid libraryId) => new()
    {
        Id = libraryId,
        Name = Name.Trim(),
        ShortName = ShortName.Trim(),
        KitPrimary = KitPrimary,
        KitSecondary = KitSecondary,
        GoalkeeperKit = GoalkeeperKit,
        Players =
        [
            .. Players
                .Where(p => !string.IsNullOrWhiteSpace(p.DisplayName))
                .Select(p => new SavedPlayerEntry
                {
                    DisplayName = p.DisplayName.Trim(),
                    ShirtNumber = p.TryParseShirtNumber(out var n) ? n : null,
                    Position = string.IsNullOrWhiteSpace(p.PositionText) ? null : p.PositionText.Trim(),
                }),
        ],
    };

    /// <summary>Clears tracked deletions after a successful commit.</summary>
    internal void ClearDeletedIds() => _deletedPlayerIds.Clear();

    private void AddNewPlayer()
    {
        var row = new PlayerRowViewModel(Guid.NewGuid(), SideTag, Players.Count, RecomputeDuplicates, RemovePlayer);
        Players.Add(row);
        RecomputeDuplicates();
    }

    private void RemovePlayer(PlayerRowViewModel row)
    {
        if (Players.Remove(row))
        {
            _deletedPlayerIds.Add(row.Id);
            for (var i = 0; i < Players.Count; i++)
            {
                Players[i].Index = i;
            }

            RecomputeDuplicates();
        }
    }

    private void RecomputeDuplicates()
    {
        var counts = new Dictionary<int, int>();
        foreach (var row in Players)
        {
            if (row.TryParseShirtNumber(out var n) && n is { } num)
            {
                counts[num] = counts.TryGetValue(num, out var c) ? c + 1 : 1;
            }
        }

        var dupes = counts.Where(kv => kv.Value > 1).Select(kv => kv.Key).Order().ToList();
        foreach (var row in Players)
        {
            row.IsDuplicateShirt = row.TryParseShirtNumber(out var n) && n is { } num && counts.TryGetValue(num, out var c) && c > 1;
        }

        _duplicateShirts = dupes;
        OnPropertyChanged(nameof(HasDuplicateShirtWarning));
        OnPropertyChanged(nameof(DuplicateShirtWarningText));
    }

    /// <summary>The swatch of a colour nobody picked: a grey check pattern from theme-neutral greys.</summary>
    private static readonly Brush NotPickedBrush = CreateNotPickedBrush();

    private static DrawingBrush CreateNotPickedBrush()
    {
        var light = new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0));
        var dark = new SolidColorBrush(Color.FromRgb(0x70, 0x70, 0x70));
        light.Freeze();
        dark.Freeze();
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(light, null, new RectangleGeometry(new System.Windows.Rect(0, 0, 8, 8))));
        group.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new System.Windows.Rect(0, 0, 4, 4))));
        group.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new System.Windows.Rect(4, 4, 4, 4))));
        group.Freeze();
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new System.Windows.Rect(0, 0, 8, 8),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new System.Windows.Rect(0, 0, 8, 8),
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush FrozenBrush(Rgb rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B));
        brush.Freeze();
        return brush;
    }
}

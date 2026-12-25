using System.Globalization;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Domain;

namespace Sptb.Desktop.Pages;

/// <summary>
/// ViewModel for the T12 Mini-pitch location picker (tagging spec §4, domain-v1 §3).
/// Always displays and saves coordinates in the canonical G1 (left, X=0) -> G2 (right, X=L) axis;
/// team attacking direction is shown as an arrow for orientation only and never flips saved coordinates.
/// </summary>
public sealed class MiniPitchViewModel : LocalizedObject
{
    private readonly Action<PitchPoint> _onConfirm;
    private readonly Action _onSkip;

    private bool _isOpen;
    private string _eventLabel = string.Empty;
    private double _pitchLengthM = PitchCoordinateMapper.DefaultPitchLengthM;
    private double _pitchWidthM = PitchCoordinateMapper.DefaultPitchWidthM;
    private bool _isPitchAssumed = true;
    private Known<PlayDirection> _teamAttackDirection = Known.Unknown<PlayDirection>(UnknownReason.NotTagged);
    private string? _teamName;
    private bool _isHomeTeam;
    private bool _isAwayTeam;
    private bool _isCvFilled;
    private PitchPoint _cursorLocation = new(PitchCoordinateMapper.DefaultPitchLengthM / 2.0, PitchCoordinateMapper.DefaultPitchWidthM / 2.0);

    /// <summary>Creates the Mini-pitch ViewModel.</summary>
    public MiniPitchViewModel(Action<PitchPoint> onConfirm, Action onSkip)
    {
        _onConfirm = onConfirm ?? throw new ArgumentNullException(nameof(onConfirm));
        _onSkip = onSkip ?? throw new ArgumentNullException(nameof(onSkip));
        ConfirmCommand = new RelayCommand(_ => Confirm(), _ => IsOpen);
        SkipCommand = new RelayCommand(_ => Skip(), _ => IsOpen);
    }

    /// <summary>Gets whether the Mini-pitch is currently open.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        private set
        {
            if (SetProperty(ref _isOpen, value))
            {
                ConfirmCommand.RaiseCanExecuteChanged();
                SkipCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the localized header title for the event being located.</summary>
    public string TitleText => Text.Format(Strings.TagMiniPitchTitle, _eventLabel);

    /// <summary>Gets the active pitch length in metres (confirmed match length, or 105 m fallback).</summary>
    public double PitchLengthM => _pitchLengthM;

    /// <summary>Gets the active pitch width in metres (confirmed match width, or 68 m fallback).</summary>
    public double PitchWidthM => _pitchWidthM;

    /// <summary>Gets whether pitch dimensions are assumed (105×68 m fallback because Match dimensions are UNKNOWN).</summary>
    public bool IsPitchAssumed => _isPitchAssumed;

    /// <summary>Gets whether pitch dimensions are confirmed.</summary>
    public bool IsPitchConfirmed => !_isPitchAssumed;

    /// <summary>Gets the localized "assumed" badge text.</summary>
    public string AssumedBadgeText => Text[Strings.TagMiniPitchAssumed];

    /// <summary>Gets the localized confirmed pitch dimensions text.</summary>
    public string DimensionsText => Text.Format(
        Strings.TagMiniPitchDimensions,
        _pitchLengthM.ToString("0.##", CultureInfo.InvariantCulture),
        _pitchWidthM.ToString("0.##", CultureInfo.InvariantCulture));

    /// <summary>Gets the attacking direction of the selected/event team in this period (or UNKNOWN).</summary>
    public Known<PlayDirection> TeamAttackDirection => _teamAttackDirection;

    /// <summary>Gets whether a known attacking direction arrow should be shown.</summary>
    public bool HasAttackDirection => _teamAttackDirection.IsKnown;

    /// <summary>Gets whether the team attacks toward G2 (right).</summary>
    public bool IsAttackingTowardG2 => _teamAttackDirection.IsKnown && _teamAttackDirection.Value == PlayDirection.TowardG2;

    /// <summary>Gets whether the team attacks toward G1 (left).</summary>
    public bool IsAttackingTowardG1 => _teamAttackDirection.IsKnown && _teamAttackDirection.Value == PlayDirection.TowardG1;

    /// <summary>Gets whether the arrow belongs to the home team (Team.A brush).</summary>
    public bool IsHomeTeam => _isHomeTeam;

    /// <summary>Gets whether the arrow belongs to the away team (Team.B brush).</summary>
    public bool IsAwayTeam => _isAwayTeam;

    /// <summary>Gets whether the location being edited was filled by CV (not tapped by a person).</summary>
    public bool IsCvFilled => _isCvFilled;

    /// <summary>Gets the localized note that CV filled the location.</summary>
    public string CvFilledText => Text[Strings.TagFillCvFilledNote];

    /// <summary>Gets the localized attacking direction text.</summary>
    public string DirectionText
    {
        get
        {
            if (!_teamAttackDirection.IsKnown || string.IsNullOrWhiteSpace(_teamName))
            {
                return Text[Strings.TagMiniPitchDirUnknown];
            }

            var key = _teamAttackDirection.Value == PlayDirection.TowardG2
                ? Strings.TagMiniPitchDirG2
                : Strings.TagMiniPitchDirG1;
            return Text.Format(key, _teamName);
        }
    }

    /// <summary>Gets the current cursor position in canonical G1->G2 pitch metres.</summary>
    public PitchPoint CursorLocation
    {
        get => _cursorLocation;
        private set
        {
            if (SetProperty(ref _cursorLocation, value))
            {
                OnPropertyChanged(nameof(CursorText));
            }
        }
    }

    /// <summary>Gets the localized coordinate readout of <see cref="CursorLocation"/>.</summary>
    public string CursorText => Text.Format(
        Strings.TagMiniPitchCursor,
        _cursorLocation.X.ToString("0.0", CultureInfo.InvariantCulture),
        _cursorLocation.Y.ToString("0.0", CultureInfo.InvariantCulture));

    /// <summary>Confirms the current cursor location.</summary>
    public RelayCommand ConfirmCommand { get; }

    /// <summary>Skips location tagging (leaves Unknown/NotTagged on new events, or unchanged on edits).</summary>
    public RelayCommand SkipCommand { get; }

    /// <summary>Opens the Mini-pitch for an event with match pitch dimensions and optional team attacking direction.</summary>
    public void Open(
        string eventLabel,
        double pitchLengthM,
        double pitchWidthM,
        bool isPitchAssumed,
        Known<PlayDirection> teamAttackDirection,
        string? teamName,
        bool isHomeTeam,
        bool isAwayTeam,
        PitchPoint? initialLocation = null,
        bool isCvFilled = false)
    {
        _eventLabel = string.IsNullOrWhiteSpace(eventLabel) ? "-" : eventLabel;
        _pitchLengthM = pitchLengthM > 0 && double.IsFinite(pitchLengthM) ? pitchLengthM : PitchCoordinateMapper.DefaultPitchLengthM;
        _pitchWidthM = pitchWidthM > 0 && double.IsFinite(pitchWidthM) ? pitchWidthM : PitchCoordinateMapper.DefaultPitchWidthM;
        _isPitchAssumed = isPitchAssumed;
        _teamAttackDirection = teamAttackDirection;
        _teamName = teamName;
        _isHomeTeam = isHomeTeam;
        _isAwayTeam = isAwayTeam;
        _isCvFilled = isCvFilled;
        _cursorLocation = initialLocation ?? new PitchPoint(_pitchLengthM / 2.0, _pitchWidthM / 2.0);
        _isOpen = true;
        OnPropertyChanged(string.Empty);
        ConfirmCommand.RaiseCanExecuteChanged();
        SkipCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Closes the Mini-pitch without confirming or invoking skip callback.</summary>
    public void CloseSilent()
    {
        if (!_isOpen) return;
        IsOpen = false;
    }

    /// <summary>Moves the cursor by (<paramref name="deltaXMeters"/>, <paramref name="deltaYMeters"/>) clamped to pitch boundaries.</summary>
    public void MoveCursor(double deltaXMeters, double deltaYMeters)
    {
        if (!_isOpen) return;
        var nextX = Math.Clamp(_cursorLocation.X + deltaXMeters, 0.0, _pitchLengthM);
        var nextY = Math.Clamp(_cursorLocation.Y + deltaYMeters, 0.0, _pitchWidthM);
        CursorLocation = new PitchPoint(nextX, nextY);
    }

    /// <summary>Sets the cursor from a mouse click in canonical G1->G2 pitch coordinates and confirms immediately.</summary>
    public void ConfirmClick(PitchPoint canonicalPoint)
    {
        if (!_isOpen) return;
        if (!double.IsFinite(canonicalPoint.X) || !double.IsFinite(canonicalPoint.Y)) return;
        CursorLocation = canonicalPoint;
        Confirm();
    }

    /// <summary>Confirms the current <see cref="CursorLocation"/>.</summary>
    public void Confirm()
    {
        if (!_isOpen) return;
        var point = _cursorLocation;
        IsOpen = false;
        _onConfirm(point);
    }

    /// <summary>Skips location selection.</summary>
    public void Skip()
    {
        if (!_isOpen) return;
        IsOpen = false;
        _onSkip();
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        OnPropertyChanged(string.Empty);
    }
}

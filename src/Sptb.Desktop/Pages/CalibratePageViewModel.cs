using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sptb.Analytics.Calibration;
using Sptb.Desktop.Localization;
using Sptb.Desktop.MatchSetup;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Shell;
using Sptb.Desktop.Video;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Pages;

/// <summary>One pair of a calibration being edited: which ready-made pitch point, where it was clicked in the picture (pixels of the video), and whether it only checks.</summary>
/// <param name="LandmarkId">Id of the ready-made pitch point (<see cref="PitchLandmark.Id"/>).</param>
/// <param name="Image">The clicked point in video pixels.</param>
/// <param name="IsCheck">True: a check point, not used to compute the homography.</param>
public sealed record CalibratePairState(string LandmarkId, ImagePoint Image, bool IsCheck);

/// <summary>A ready-made pitch point offered in the list (and drawn on the diagram).</summary>
public sealed class LandmarkOptionViewModel : LocalizedObject
{
    private bool _isUsed;

    internal LandmarkOptionViewModel(PitchLandmark landmark)
    {
        Landmark = landmark;
    }

    /// <summary>Gets the pitch point.</summary>
    public PitchLandmark Landmark { get; }

    /// <summary>Gets the stable id.</summary>
    public string Id => Landmark.Id;

    /// <summary>Gets or sets whether a pair already uses this point.</summary>
    public bool IsUsed
    {
        get => _isUsed;
        internal set
        {
            if (SetProperty(ref _isUsed, value))
            {
                OnPropertyChanged(nameof(DisplayText));
            }
        }
    }

    /// <summary>Gets the name of the point in the current language.</summary>
    public string Label => CalibratePageViewModel.LabelFor(Landmark);

    /// <summary>Gets the list text: the name, with a tick when a pair uses the point.</summary>
    public string DisplayText => (IsUsed ? "✓ " : string.Empty) + Label;
}

/// <summary>One row of the pair list.</summary>
public sealed class CalibratePairRowViewModel : LocalizedObject
{
    private readonly CalibratePageViewModel _owner;
    private bool _isCheck;

    internal CalibratePairRowViewModel(CalibratePageViewModel owner, int index, CalibratePairState state)
    {
        _owner = owner;
        Index = index;
        LandmarkId = state.LandmarkId;
        Image = state.Image;
        _isCheck = state.IsCheck;
        RemoveCommand = new RelayCommand(_ => _owner.RemovePair(Index - 1));
    }

    /// <summary>Gets the 1-based number of the pair (also the number drawn on its marker).</summary>
    public int Index { get; }

    /// <summary>Gets the id of the pitch point.</summary>
    public string LandmarkId { get; }

    /// <summary>Gets where it was clicked.</summary>
    public ImagePoint Image { get; }

    /// <summary>Gets or sets whether this is a check point (not used to compute).</summary>
    public bool IsCheck
    {
        get => _isCheck;
        set
        {
            if (_isCheck != value)
            {
                _isCheck = value;
                OnPropertyChanged();
                _owner.SetCheck(Index - 1, value);
            }
        }
    }

    /// <summary>Gets the row text.</summary>
    public string LabelText => Text.Format(
        Strings.CalibratePairRow,
        Index.ToString(CultureInfo.InvariantCulture),
        CalibratePageViewModel.LabelFor(LandmarkId),
        Image.X.ToString("0", CultureInfo.InvariantCulture),
        Image.Y.ToString("0", CultureInfo.InvariantCulture));

    /// <summary>Gets the remove command.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Gets the AutomationId of the check box.</summary>
    public string PairCheckId => AutomationIds.CalibratePair(Index, AutomationIds.CalibratePartCheck);

    /// <summary>Gets the AutomationId of the remove button.</summary>
    public string PairRemoveId => AutomationIds.CalibratePair(Index, AutomationIds.CalibratePartRemove);

    /// <summary>Gets the AutomationId of the label.</summary>
    public string PairLabelId => AutomationIds.CalibratePair(Index, AutomationIds.CalibratePartLabel);
}

/// <summary>A saved calibration of the video, in the list.</summary>
public sealed class SavedCalibrationRowViewModel : LocalizedObject
{
    internal SavedCalibrationRowViewModel(Calibration calibration)
    {
        Calibration = calibration;
    }

    /// <summary>Gets the stored calibration.</summary>
    public Calibration Calibration { get; }

    /// <summary>Gets the list text: frames, number of pairs and whether it is valid.</summary>
    public string DisplayText => Text.Format(
        Strings.CalibrateSavedRow,
        Calibration.ValidSpan.Start.ToString(CultureInfo.InvariantCulture),
        Calibration.ValidSpan.End.ToString(CultureInfo.InvariantCulture),
        Calibration.Pairs.Count.ToString(CultureInfo.InvariantCulture),
        Text[Calibration.IsValid ? Strings.CalibrateRowValid : IsStale ? Strings.CalibrateRowStale : Strings.CalibrateRowInvalid]);

    /// <summary>Gets whether the calibration was turned not valid because the confirmed pitch size changed (its confirmation was withdrawn: not valid and nobody is recorded as confirming it).</summary>
    public bool IsStale => IsStaleCalibration(Calibration);

    /// <summary>True for a calibration that is not valid and has no confirming person: made so by a change of the confirmed pitch size.</summary>
    /// <param name="calibration">The stored calibration.</param>
    /// <returns>True when its confirmation was withdrawn.</returns>
    internal static bool IsStaleCalibration(Calibration calibration) => !calibration.IsValid && !calibration.ConfirmedBy.IsKnown;
}

/// <summary>
/// The Calibrate page (T16): click points of the pitch lines in a still frame, name the same points on the pitch diagram, and get the image-to-pitch homography with its errors and the IsValid rules (domain-v1 section 4).
/// <list type="bullet">
/// <item>The pitch size is a proposal (105 × 68) until a person presses Confirm: only then does the match hold it (Known) and can a calibration be valid (domain-v1 section 3).</item>
/// <item>Pairs are kept as (pitch point id, clicked picture point, check flag); the pitch coordinates come from the pitch model of the size on screen, so a changed size can never leave a pair with old metres.</item>
/// <item>Every <see cref="ProjectStore"/> call runs on a worker thread, one at a time; the active match comes from <see cref="ActiveMatchResolver"/>. A save that is still running is waited for when the window closes (<see cref="PrepareForShutdownAsync"/>).</item>
/// </list>
/// </summary>
public sealed class CalibratePageViewModel : LocalizedObject, IDisposable
{
    /// <summary>Proposed pitch length shown before a person confirms a size.</summary>
    public const double ProposedLengthM = 105;

    /// <summary>Proposed pitch width shown before a person confirms a size.</summary>
    public const double ProposedWidthM = 68;

    private const string Actor = ProjectViewModel.Actor;
    private static readonly PitchModel LabelModel = PitchModel.Create(ProposedLengthM, ProposedWidthM)!;

    private readonly VideoViewModel _video;
    private readonly ProjectViewModel? _project;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Stack<List<CalibratePairState>> _undo = new();
    private readonly Stack<List<CalibratePairState>> _redo = new();
    private List<CalibratePairState> _state = [];
    private Task _tail = Task.CompletedTask;
    private bool _active;
    private bool _disposed;
    private string? _videoIdHex;

    private string _pitchLengthText = FormatMetres(ProposedLengthM);
    private string _pitchWidthText = FormatMetres(ProposedWidthM);
    private double? _confirmedLength;
    private double? _confirmedWidth;
    private Func<string>? _sizeError;
    private ImageSide? _g1Side;
    private CalibrationModelKind _modelKind = CalibrationModelKind.Homography;
    private ImagePoint? _pending;
    private CalibrationEvaluation? _evaluation;
    private IReadOnlyList<IReadOnlyList<ImagePoint>> _overlay = [];
    private Guid? _editingId;
    private string _spanStartText = "0";
    private string _spanEndText = "0";
    private Func<string>? _spanError;
    private Func<string>? _status;
    private Func<string>? _droppedNote;
    private SavedCalibrationRowViewModel? _selectedSaved;
    private double _zoom = 1;
    private double _panX;
    private double _panY;
    private int _frameSliderChanging;

    private List<ImagePoint> _pitchMaskVertices = [];
    private bool _isEditingPitchMask;
    private int _selectedPitchMaskVertex = -1;
    private bool _pitchMaskSavedInStore;
    private bool _pitchMaskUnsaved;
    private double? _pitchMaskGrassRatio;
    private bool _pitchMaskNotWideWarning;
    private Func<string>? _pitchMaskStatusOverride;

    /// <summary>Gets or sets what is called after a calibration was saved or deleted or the pitch size was confirmed (T16m: the pitch positions of the track points are worked out again). Called on the UI thread; it must return at once.</summary>
    internal Action? ProjectionInputsChanged { get; set; }

    /// <summary>Creates the page.</summary>
    /// <param name="video">The shared video area (its frame is the picture to click on).</param>
    /// <param name="project">The project the page reads and writes; null: the page only shows a message.</param>
    public CalibratePageViewModel(VideoViewModel video, ProjectViewModel? project)
    {
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _project = project;
        Landmarks = [.. LabelModel.Landmarks.Select(l => new LandmarkOptionViewModel(l))];

        ConfirmPitchSizeCommand = new AsyncRelayCommand(ConfirmPitchSizeAsync, ShowFailure, () => HasProject);
        SetG1Command = new RelayCommand(p => SetG1(p is ImageSide side ? side : null));
        CancelPendingCommand = new RelayCommand(_ => CancelPending(), _ => _pending is not null);
        UndoCommand = new RelayCommand(_ => Undo(), _ => _undo.Count > 0);
        RedoCommand = new RelayCommand(_ => Redo(), _ => _redo.Count > 0);
        ZoomInCommand = new RelayCommand(_ => ZoomRequested?.Invoke(this, 1.25), _ => HasVideo);
        ZoomOutCommand = new RelayCommand(_ => ZoomRequested?.Invoke(this, 0.8), _ => HasVideo);
        ZoomFitCommand = new RelayCommand(_ => FitView(), _ => HasVideo);
        SpanStartCurrentCommand = new RelayCommand(_ => UseCurrentFrame(start: true), _ => HasVideo && _video.PresentedFrame >= 0);
        SpanEndCurrentCommand = new RelayCommand(_ => UseCurrentFrame(start: false), _ => HasVideo && _video.PresentedFrame >= 0);
        SpanWholeCommand = new RelayCommand(_ => ResetSpan(), _ => HasVideo);
        SaveCommand = new AsyncRelayCommand(SaveAsync, ShowFailure, () => CanSave);
        NewCommand = new RelayCommand(_ => StartNew(), _ => HasVideo);
        OpenSavedCommand = new RelayCommand(_ => OpenSelectedSaved(), _ => _selectedSaved is not null);
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, ShowFailure, () => _selectedSaved is not null && HasProject);

        DetectPitchMaskCommand = new RelayCommand(_ => DetectPitchMaskFromPresentedFrame(), _ => HasVideo && _video.Frame is BitmapSource);
        SavePitchMaskCommand = new AsyncRelayCommand(SavePitchMaskAsync, error => ReportPitchMaskFailure(error, clearing: false), () => CanWork && _pitchMaskVertices.Count >= 3);
        ClearPitchMaskCommand = new AsyncRelayCommand(ClearPitchMaskAsync, error => ReportPitchMaskFailure(error, clearing: true), () => CanWork && (_pitchMaskVertices.Count > 0 || _pitchMaskSavedInStore));

        _video.PropertyChanged += OnVideoChanged;
        if (_project is not null)
        {
            _project.PropertyChanged += OnProjectChanged;
        }

        _videoIdHex = _video.Info?.VideoId;
        ResetSpan();
        Recompute();
    }

    // ------------------------------------------------------------------ identity and availability

    /// <summary>Gets the workspace id.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance property for view-model consistency across pages.")]
    public WorkspaceId Id => WorkspaceId.Calibrate;

    /// <summary>Gets the page root AutomationId.</summary>
    public string AutomationId => AutomationIds.Page(Id);

    /// <summary>Gets the shared video area (the frame shown here is the picture to click on).</summary>
    public VideoViewModel Video => _video;

    /// <summary>Gets whether a project is open.</summary>
    public bool HasProject => _project?.IsOpen == true;

    /// <summary>Gets whether a video is open in the player.</summary>
    public bool HasVideo => _video.Info is not null;

    /// <summary>Gets whether the page can work (a project and a video).</summary>
    public bool CanWork => HasProject && HasVideo;

    /// <summary>Gets the text that says what is missing (no project, or no video), empty when nothing is.</summary>
    public string MissingText => !HasProject ? Text[Strings.CalibrateNoProject] : !HasVideo ? Text[Strings.CalibrateNoVideo] : string.Empty;

    /// <summary>Gets whether <see cref="MissingText"/> has something to say.</summary>
    public bool IsMissing => !CanWork;

    /// <summary>Gets the size of the video picture in pixels; (0, 0) when no video is open.</summary>
    public (int Width, int Height) SourceSize => _video.Info is { } info ? (info.Width, info.Height) : (0, 0);

    // ------------------------------------------------------------------ view (zoom and pan)

    /// <summary>Gets the zoom (1 = whole picture).</summary>
    public double Zoom => _zoom;

    /// <summary>Gets the horizontal pan in control units.</summary>
    public double PanX => _panX;

    /// <summary>Gets the vertical pan in control units.</summary>
    public double PanY => _panY;

    /// <summary>Gets or sets the frame number of the slider; setting it shows that frame.</summary>
    public double FrameSliderValue
    {
        get => _video.PresentedFrame >= 0 ? _video.PresentedFrame : 0;
        set
        {
            if (_frameSliderChanging > 0 || !_video.HasVideo)
            {
                return;
            }

            var frame = (long)Math.Round(value);
            if (frame != _video.PresentedFrame)
            {
                _ = _video.GoToFrameAsync(frame); // GoToFrameAsync never throws: a failure is shown by the video area
            }
        }
    }

    /// <summary>Gets the last frame number (the slider maximum).</summary>
    public double FrameSliderMaximum => _video.Info is { } info ? Math.Max(0, info.FrameCount - 1) : 0;

    /// <summary>Gets the zoom in command.</summary>
    public RelayCommand ZoomInCommand { get; }

    /// <summary>Gets the zoom out command.</summary>
    public RelayCommand ZoomOutCommand { get; }

    /// <summary>Gets the fit-to-area command.</summary>
    public RelayCommand ZoomFitCommand { get; }

    /// <summary>Raised when a zoom button is pressed: the view zooms by the given factor about the middle of its area (it knows its own size).</summary>
    public event EventHandler<double>? ZoomRequested;

    /// <summary>Gets the mapper for a control of the given size, with the current zoom and pan.</summary>
    /// <param name="controlWidth">Width of the image area.</param>
    /// <param name="controlHeight">Height of the image area.</param>
    /// <returns>The mapper.</returns>
    public CalibrateViewMapper MapperFor(double controlWidth, double controlHeight)
    {
        var (w, h) = SourceSize;
        return new CalibrateViewMapper(w, h, controlWidth, controlHeight, _zoom, _panX, _panY);
    }

    /// <summary>Applies the zoom and pan of a mapper (the view calls this after a wheel or drag).</summary>
    /// <param name="mapper">The new view.</param>
    public void SetView(CalibrateViewMapper mapper)
    {
        _zoom = mapper.Zoom;
        _panX = mapper.PanX;
        _panY = mapper.PanY;
        OnPropertyChanged(nameof(Zoom));
    }

    private void FitView()
    {
        _zoom = 1;
        _panX = 0;
        _panY = 0;
        OnPropertyChanged(nameof(Zoom));
    }

    // ------------------------------------------------------------------ pitch size

    /// <summary>Gets or sets the typed pitch length in metres.</summary>
    public string PitchLengthText
    {
        get => _pitchLengthText;
        set
        {
            if (SetProperty(ref _pitchLengthText, value ?? string.Empty))
            {
                OnSizeTextChanged();
            }
        }
    }

    /// <summary>Gets or sets the typed pitch width in metres.</summary>
    public string PitchWidthText
    {
        get => _pitchWidthText;
        set
        {
            if (SetProperty(ref _pitchWidthText, value ?? string.Empty))
            {
                OnSizeTextChanged();
            }
        }
    }

    /// <summary>Gets the typed pitch size when it can hold the markings, else null.</summary>
    public (double Length, double Width)? WorkingSize =>
        TryParseMetres(_pitchLengthText, out var l) && TryParseMetres(_pitchWidthText, out var w) && PitchModel.IsUsableSize(l, w) ? (l, w) : null;

    /// <summary>Gets the pitch model of the typed size (a proposal until confirmed), or null when the typed size is unusable.</summary>
    public PitchModel? WorkingModel => WorkingSize is { } size ? PitchModel.Create(size.Length, size.Width) : null;

    /// <summary>Gets the confirmed pitch length of the match, or null while it is UNKNOWN.</summary>
    public double? ConfirmedLengthM => _confirmedLength;

    /// <summary>Gets the confirmed pitch width of the match, or null while it is UNKNOWN.</summary>
    public double? ConfirmedWidthM => _confirmedWidth;

    /// <summary>Gets whether the typed size is the one the match holds as confirmed (Known).</summary>
    public bool IsPitchSizeConfirmed =>
        WorkingSize is { } size && _confirmedLength is { } l && _confirmedWidth is { } w && Math.Abs(size.Length - l) < 1e-9 && Math.Abs(size.Width - w) < 1e-9;

    /// <summary>Gets the line that says whether the size is confirmed, proposed or edited.</summary>
    public string PitchStatusText
    {
        get
        {
            if (WorkingSize is not { } size)
            {
                return Text[Strings.CalibrateSizeBad];
            }

            var l = FormatMetres(size.Length);
            var w = FormatMetres(size.Width);
            return IsPitchSizeConfirmed
                ? Text.Format(Strings.CalibrateSizeConfirmed, l, w)
                : _confirmedLength is not null ? Text.Format(Strings.CalibrateSizeEdited, l, w) : Text.Format(Strings.CalibrateSizeProposed, l, w);
        }
    }

    /// <summary>Gets the error of the last confirm, or empty.</summary>
    public string SizeErrorText => _sizeError?.Invoke() ?? string.Empty;

    /// <summary>Gets the confirm-size command.</summary>
    public AsyncRelayCommand ConfirmPitchSizeCommand { get; }

    private static string FormatMetres(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static bool TryParseMetres(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && value > 0;

    private bool IsSizeTextEdited => !string.Equals(_pitchLengthText, FormatMetres(ProposedLengthM), StringComparison.Ordinal)
                                    || !string.Equals(_pitchWidthText, FormatMetres(ProposedWidthM), StringComparison.Ordinal);

    private void OnSizeTextChanged()
    {
        _sizeError = null;
        Recompute();
        RaiseSizeState();
        OnPropertyChanged(nameof(WorkingSize));
        OnPropertyChanged(nameof(WorkingModel));
    }

    private void RaiseSizeState()
    {
        OnPropertyChanged(nameof(IsPitchSizeConfirmed));
        OnPropertyChanged(nameof(PitchStatusText));
        OnPropertyChanged(nameof(SizeErrorText));
        OnPropertyChanged(nameof(ConfirmedLengthM));
        OnPropertyChanged(nameof(ConfirmedWidthM));
    }

    /// <summary>Confirms the typed pitch size as the size of the active match (it becomes Known). Makes the placeholder match first when the project has none.</summary>
    private async Task ConfirmPitchSizeAsync()
    {
        if (WorkingSize is not { } size)
        {
            _sizeError = () => Text[Strings.CalibrateSizeBad];
            OnPropertyChanged(nameof(SizeErrorText));
            return;
        }

        var invalidated = 0;
        IReadOnlyList<Calibration> after = [];
        var videoHex = _video.Info?.VideoId;
        await RunQueuedAsync(store =>
        {
            var match = ActiveMatchResolver.EnsureActiveMatch(store, Actor);
            var changed = match.PitchLength.TryGetValue(out var oldLength) && match.PitchWidth.TryGetValue(out var oldWidth)
                          && (Math.Abs(oldLength - size.Length) > 1e-9 || Math.Abs(oldWidth - size.Width) > 1e-9);
            store.SaveMatch(match with { PitchLength = Known.Of(size.Length), PitchWidth = Known.Of(size.Width) }, Actor);
            if (changed)
            {
                // A calibration is only valid for the size it was confirmed with: withdraw the confirmation of every valid one of the project's videos (pairs stay, the matrix goes).
                foreach (var video in store.ListVideos())
                {
                    foreach (var calibration in store.ListCalibrations(video.Id).Where(c => c.IsValid))
                    {
                        store.SaveCalibration(calibration with { IsValid = false, Homography = new double[9], ConfirmedBy = Known.Unknown<string>(UnknownReason.NotObserved) }, Actor);
                        invalidated++;
                    }
                }
            }

            after = VideoId.TryParse(videoHex, out var current) ? store.ListCalibrations(current) : [];
        }).ConfigureAwait(true);
        ProjectionInputsChanged?.Invoke();
        _confirmedLength = size.Length;
        _confirmedWidth = size.Width;
        _sizeError = null;
        if (invalidated > 0)
        {
            var count = invalidated;
            _status = () => Text.Format(Strings.CalibrateStaleStatus, count.ToString(CultureInfo.InvariantCulture));
            ShowSaved(after, _editingId);
        }
        else
        {
            _status = () => Text[Strings.CalibrateSizeSaved];
        }

        Recompute();
        RaiseSizeState();
        OnPropertyChanged(nameof(StatusText));
    }

    // ------------------------------------------------------------------ G1

    /// <summary>Gets the side of the picture that holds G1, or null while nobody chose (it is UNKNOWN then).</summary>
    public ImageSide? G1Side => _g1Side;

    /// <summary>Gets or sets whether G1 is on the left of the picture.</summary>
    public bool IsG1Left
    {
        get => _g1Side == ImageSide.Left;
        set
        {
            if (value)
            {
                SetG1(ImageSide.Left);
            }
        }
    }

    /// <summary>Gets or sets whether G1 is on the right of the picture.</summary>
    public bool IsG1Right
    {
        get => _g1Side == ImageSide.Right;
        set
        {
            if (value)
            {
                SetG1(ImageSide.Right);
            }
        }
    }

    /// <summary>Gets the side the diagram is drawn with: the chosen side, or left while nothing is chosen.</summary>
    public ImageSide DiagramSide => _g1Side ?? ImageSide.Left;

    /// <summary>Gets the line under the diagram that says how it is drawn.</summary>
    public string DiagramText => _g1Side switch
    {
        ImageSide.Left => Text[Strings.CalibrateDiagramLeft],
        ImageSide.Right => Text[Strings.CalibrateDiagramRight],
        _ => Text[Strings.CalibrateDiagramNoSide],
    };

    /// <summary>Gets the set-G1 command (parameter: <see cref="ImageSide"/>).</summary>
    public RelayCommand SetG1Command { get; }

    /// <summary>Chooses which side of the picture holds G1 (null forgets the choice).</summary>
    /// <param name="side">The side.</param>
    public void SetG1(ImageSide? side)
    {
        if (_g1Side == side)
        {
            return;
        }

        _g1Side = side;
        Recompute();
        RaiseG1State();
    }

    private void RaiseG1State()
    {
        OnPropertyChanged(nameof(G1Side));
        OnPropertyChanged(nameof(IsG1Left));
        OnPropertyChanged(nameof(IsG1Right));
        OnPropertyChanged(nameof(DiagramSide));
        OnPropertyChanged(nameof(DiagramText));
    }

    // ------------------------------------------------------------------ pitch mask (T28)

    /// <summary>Gets the current pitch boundary polygon vertices in display image pixels (empty when UNKNOWN).</summary>
    public IReadOnlyList<ImagePoint> PitchMaskVertices => _pitchMaskVertices;

    /// <summary>Gets whether a valid pitch mask polygon (at least 3 vertices) is currently present.</summary>
    public bool HasPitchMask => _pitchMaskVertices.Count >= 3;

    /// <summary>Gets or sets whether interactive polygon vertex/edge editing is enabled in the image view.</summary>
    public bool IsEditingPitchMask
    {
        get => _isEditingPitchMask;
        set
        {
            if (SetProperty(ref _isEditingPitchMask, value))
            {
                if (!value)
                {
                    SetSelectedPitchMaskVertex(-1);
                }

                OnPropertyChanged(nameof(PitchMaskStatusText));
            }
        }
    }

    /// <summary>Gets the selected polygon vertex (for the arrow keys and Delete), or -1 when none; always -1 unless editing.</summary>
    public int SelectedPitchMaskVertex => _selectedPitchMaskVertex;

    /// <summary>Selects vertex <paramref name="index"/> while editing. Returns false (and selects nothing) when not editing or the index is out of range.</summary>
    public bool SelectPitchMaskVertex(int index)
    {
        if (!_isEditingPitchMask || index < 0 || index >= _pitchMaskVertices.Count)
        {
            SetSelectedPitchMaskVertex(-1);
            return false;
        }

        SetSelectedPitchMaskVertex(index);
        return true;
    }

    /// <summary>Clears the selected polygon vertex.</summary>
    public void ClearPitchMaskSelection() => SetSelectedPitchMaskVertex(-1);

    private void SetSelectedPitchMaskVertex(int index)
    {
        if (_selectedPitchMaskVertex != index)
        {
            _selectedPitchMaskVertex = index;
            OnPropertyChanged(nameof(SelectedPitchMaskVertex));
        }
    }

    /// <summary>Gets the grass ratio from the last auto-detection run, or null if loaded from storage or cleared.</summary>
    public double? PitchMaskGrassRatio => _pitchMaskGrassRatio;

    /// <summary>Gets whether the last auto-detection flagged the frame as not a wide pitch shot.</summary>
    public bool PitchMaskNotWideWarning => _pitchMaskNotWideWarning;

    /// <summary>Gets the warning text when the frame is not a wide pitch shot, or empty.</summary>
    public string PitchMaskWarningText => _pitchMaskNotWideWarning ? Text[Strings.CalibrateMaskNotWide] : string.Empty;

    /// <summary>Gets the status text for the Pitch Mask card.</summary>
    public string PitchMaskStatusText
    {
        get
        {
            if (_pitchMaskStatusOverride is not null)
            {
                return _pitchMaskStatusOverride();
            }

            if (_pitchMaskVertices.Count < 3)
            {
                return Text[Strings.CalibrateMaskNone];
            }

            var detail = _pitchMaskGrassRatio is { } r
                ? Text.Format(Strings.CalibrateMaskGrassPct, Math.Round(r * 100.0).ToString("0", CultureInfo.InvariantCulture))
                : Text[Strings.CalibrateMaskSavedTag];

            return Text.Format(
                _pitchMaskUnsaved ? Strings.CalibrateMaskStatusUnsaved : Strings.CalibrateMaskStatus,
                _pitchMaskVertices.Count.ToString(CultureInfo.InvariantCulture),
                detail);
        }
    }

    /// <summary>Gets the auto-detect from grass command.</summary>
    public RelayCommand DetectPitchMaskCommand { get; }

    /// <summary>Gets the save pitch mask command.</summary>
    public AsyncRelayCommand SavePitchMaskCommand { get; }

    /// <summary>Gets the clear pitch mask command.</summary>
    public AsyncRelayCommand ClearPitchMaskCommand { get; }

    /// <summary>Detects a pitch mask polygon from a BGRA32 pixel buffer of the current frame.</summary>
    /// <returns>True when a wide pitch polygon was detected; false when the frame is not a wide pitch shot (UNKNOWN).</returns>
    public bool DetectPitchMaskFromBgra32(ReadOnlySpan<byte> bgra32, int width, int height, int stride)
    {
        var proposal = GrassPitchMask.DetectFromBgra32(bgra32, width, height, stride);
        _pitchMaskGrassRatio = proposal.GrassRatio;
        _pitchMaskNotWideWarning = !proposal.IsWideShot;
        SetSelectedPitchMaskVertex(-1);

        if (proposal.Polygon is { Count: >= 3 } poly)
        {
            _pitchMaskVertices = [.. poly];
            _pitchMaskUnsaved = true;
            _pitchMaskStatusOverride = null;
            RaisePitchMaskChanged();
            return true;
        }

        _pitchMaskStatusOverride = () => Text[Strings.CalibrateMaskDetectFailed];
        RaisePitchMaskChanged();
        return false;
    }

    /// <summary>Moves polygon vertex <paramref name="index"/> to <paramref name="point"/> (clamped to image bounds).</summary>
    public bool MovePitchMaskVertex(int index, ImagePoint point)
    {
        var (w, h) = SourceSize;
        if (index < 0 || index >= _pitchMaskVertices.Count || w <= 0 || h <= 0 || !double.IsFinite(point.X) || !double.IsFinite(point.Y))
        {
            return false;
        }

        _pitchMaskVertices =
        [
            .. _pitchMaskVertices.Select((p, i) => i == index
                ? new ImagePoint(Math.Clamp(point.X, 0, w), Math.Clamp(point.Y, 0, h))
                : p),
        ];
        _pitchMaskUnsaved = true;
        _pitchMaskStatusOverride = null;
        RaisePitchMaskChanged();
        return true;
    }

    /// <summary>Inserts a new vertex after <paramref name="edgeIndex"/> at <paramref name="point"/> (clamped to image bounds).</summary>
    public bool InsertPitchMaskVertex(int edgeIndex, ImagePoint point)
    {
        var (w, h) = SourceSize;
        if (edgeIndex < 0 || edgeIndex >= _pitchMaskVertices.Count || w <= 0 || h <= 0 || !double.IsFinite(point.X) || !double.IsFinite(point.Y))
        {
            return false;
        }

        var clamped = new ImagePoint(Math.Clamp(point.X, 0, w), Math.Clamp(point.Y, 0, h));
        var next = new List<ImagePoint>(_pitchMaskVertices);
        next.Insert(edgeIndex + 1, clamped);
        _pitchMaskVertices = next;
        if (_selectedPitchMaskVertex > edgeIndex)
        {
            SetSelectedPitchMaskVertex(_selectedPitchMaskVertex + 1);
        }

        _pitchMaskUnsaved = true;
        _pitchMaskStatusOverride = null;
        RaisePitchMaskChanged();
        return true;
    }

    /// <summary>Removes polygon vertex <paramref name="index"/> while enforcing at least 3 vertices.</summary>
    public bool RemovePitchMaskVertex(int index)
    {
        if (index < 0 || index >= _pitchMaskVertices.Count || _pitchMaskVertices.Count <= 3)
        {
            return false;
        }

        var next = new List<ImagePoint>(_pitchMaskVertices);
        next.RemoveAt(index);
        _pitchMaskVertices = next;
        if (_selectedPitchMaskVertex == index)
        {
            SetSelectedPitchMaskVertex(-1);
        }
        else if (_selectedPitchMaskVertex > index)
        {
            SetSelectedPitchMaskVertex(_selectedPitchMaskVertex - 1);
        }

        _pitchMaskUnsaved = true;
        _pitchMaskStatusOverride = null;
        RaisePitchMaskChanged();
        return true;
    }

    private void DetectPitchMaskFromPresentedFrame()
    {
        if (_video.Frame is not BitmapSource bitmap)
        {
            return;
        }

        BitmapSource bgra = bitmap.Format == PixelFormats.Bgra32
            ? bitmap
            : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var width = bgra.PixelWidth;
        var height = bgra.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[height * stride];
        bgra.CopyPixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        DetectPitchMaskFromBgra32(pixels, width, height, stride);
    }

    private async Task SavePitchMaskAsync()
    {
        if (_video.Info is not { } info || _pitchMaskVertices.Count < 3)
        {
            return;
        }

        var videoId = VideoId.Parse(info.VideoId);
        var vertices = _pitchMaskVertices.ToList();
        await RunQueuedAsync(store =>
        {
            store.SavePitchMask(new PitchMask(videoId, vertices, Source.Human, Actor, DateTimeOffset.UtcNow), Actor);
        }).ConfigureAwait(true);

        _pitchMaskSavedInStore = true;
        _pitchMaskUnsaved = false;
        var count = vertices.Count;
        _pitchMaskStatusOverride = () => Text.Format(Strings.CalibrateMaskSaved, count.ToString(CultureInfo.InvariantCulture));
        RaisePitchMaskChanged();
    }

    private async Task ClearPitchMaskAsync()
    {
        if (_video.Info is not { } info)
        {
            return;
        }

        var videoId = VideoId.Parse(info.VideoId);
        await RunQueuedAsync(store =>
        {
            store.DeletePitchMask(videoId, Actor);
        }).ConfigureAwait(true);

        _pitchMaskVertices = [];
        _isEditingPitchMask = false;
        SetSelectedPitchMaskVertex(-1);
        _pitchMaskSavedInStore = false;
        _pitchMaskUnsaved = false;
        _pitchMaskGrassRatio = null;
        _pitchMaskNotWideWarning = false;
        _pitchMaskStatusOverride = () => Text[Strings.CalibrateMaskCleared];
        OnPropertyChanged(nameof(IsEditingPitchMask));
        RaisePitchMaskChanged();
    }

    internal void ReportPitchMaskFailure(Exception error, bool clearing)
    {
        var message = error.Message;
        var key = clearing ? Strings.CalibrateMaskClearFailed : Strings.CalibrateSaveFailed;
        _pitchMaskStatusOverride = () => Text.Format(key, message);
        OnPropertyChanged(nameof(PitchMaskStatusText));
    }

    private void RaisePitchMaskChanged()
    {
        OnPropertyChanged(nameof(PitchMaskVertices));
        OnPropertyChanged(nameof(HasPitchMask));
        OnPropertyChanged(nameof(PitchMaskGrassRatio));
        OnPropertyChanged(nameof(PitchMaskNotWideWarning));
        OnPropertyChanged(nameof(PitchMaskWarningText));
        OnPropertyChanged(nameof(PitchMaskStatusText));
        DetectPitchMaskCommand.RaiseCanExecuteChanged();
        SavePitchMaskCommand.RaiseCanExecuteChanged();
        ClearPitchMaskCommand.RaiseCanExecuteChanged();
    }

    // ------------------------------------------------------------------ camera model (T16p)

    /// <summary>Gets the model the calibration on screen is fitted with: the straight-picture homography (default) or the curved-panorama cylinder.</summary>
    public CalibrationModelKind ModelKind => _modelKind;

    /// <summary>Gets or sets whether the straight-picture model (homography) is chosen.</summary>
    public bool IsModelHomography
    {
        get => _modelKind == CalibrationModelKind.Homography;
        set
        {
            if (value)
            {
                SetModelKind(CalibrationModelKind.Homography);
            }
        }
    }

    /// <summary>Gets or sets whether the curved-panorama model (cylinder) is chosen.</summary>
    public bool IsModelCylinder
    {
        get => _modelKind == CalibrationModelKind.Cylinder;
        set
        {
            if (value)
            {
                SetModelKind(CalibrationModelKind.Cylinder);
            }
        }
    }

    /// <summary>Chooses the model the pairs are fitted with. The pairs stay; the result, the errors and the lines drawn over the picture are worked out again with the new model.</summary>
    /// <param name="kind">The model.</param>
    public void SetModelKind(CalibrationModelKind kind)
    {
        if (_modelKind == kind)
        {
            return;
        }

        _modelKind = kind;
        Recompute();
        RaiseModelState();
    }

    private void RaiseModelState()
    {
        OnPropertyChanged(nameof(ModelKind));
        OnPropertyChanged(nameof(IsModelHomography));
        OnPropertyChanged(nameof(IsModelCylinder));
    }

    // ------------------------------------------------------------------ pairs

    /// <summary>Gets the ready-made pitch points (always the same 27, in a fixed order).</summary>
    public IReadOnlyList<LandmarkOptionViewModel> Landmarks { get; }

    /// <summary>Gets the pairs of the calibration being edited.</summary>
    public ObservableCollection<CalibratePairRowViewModel> Pairs { get; } = [];

    /// <summary>Gets the pairs as plain data (what the diagram and the image draw).</summary>
    public IReadOnlyList<CalibratePairState> PairStates => _state;

    /// <summary>Gets whether there is a pair at all.</summary>
    public bool HasPairs => _state.Count > 0;

    /// <summary>Gets the text that says there is no pair yet.</summary>
    public string NoPairsText => _state.Count == 0 ? Text[Strings.CalibratePairsEmpty] : string.Empty;

    /// <summary>Gets the picture point that was clicked and waits for its pitch point, or null.</summary>
    public ImagePoint? PendingPoint => _pending;

    /// <summary>Gets the line that says what to click next.</summary>
    public string PendingText => _pending is { } p
        ? Text.Format(Strings.CalibratePendingSet, p.X.ToString("0", CultureInfo.InvariantCulture), p.Y.ToString("0", CultureInfo.InvariantCulture))
        : Text[Strings.CalibratePendingNone];

    /// <summary>Gets or sets the pitch point picked from the list: with a picture point waiting, it completes the pair. The list shows no selection afterwards.</summary>
    public LandmarkOptionViewModel? SelectedLandmark
    {
        get => null;
        set
        {
            if (value is not null && _pending is not null)
            {
                AssignLandmark(value.Id);
            }

            OnPropertyChanged();
        }
    }

    /// <summary>Gets the cancel-pending command.</summary>
    public RelayCommand CancelPendingCommand { get; }

    /// <summary>Gets the undo command.</summary>
    public RelayCommand UndoCommand { get; }

    /// <summary>Gets the redo command.</summary>
    public RelayCommand RedoCommand { get; }

    /// <summary>Remembers a clicked picture point; the next pitch point chosen (diagram or list) completes the pair. Refused (false) outside the picture or without a video.</summary>
    /// <param name="point">The point in video pixels.</param>
    /// <returns>True when the point was taken.</returns>
    public bool BeginPoint(ImagePoint point)
    {
        var (w, h) = SourceSize;
        if (w <= 0 || h <= 0 || !double.IsFinite(point.X) || !double.IsFinite(point.Y) || point.X < 0 || point.Y < 0 || point.X > w || point.Y > h)
        {
            return false;
        }

        _pending = point;
        RaisePending();
        return true;
    }

    /// <summary>Forgets the waiting picture point.</summary>
    public void CancelPending()
    {
        if (_pending is null)
        {
            return;
        }

        _pending = null;
        RaisePending();
    }

    /// <summary>
    /// Makes a pair of the waiting picture point and the pitch point <paramref name="landmarkId"/>. One pair per pitch point: choosing a point that already has a pair moves that pair to the new picture point.
    /// Refused (false) with no picture point waiting or an unknown id.
    /// </summary>
    /// <param name="landmarkId">Id of the ready-made pitch point.</param>
    /// <returns>True when a pair was made or moved.</returns>
    public bool AssignLandmark(string landmarkId)
    {
        if (_pending is not { } point || Landmarks.All(l => l.Id != landmarkId))
        {
            return false;
        }

        PushUndo();
        var next = _state.ToList();
        var existing = next.FindIndex(s => s.LandmarkId == landmarkId);
        if (existing >= 0)
        {
            next[existing] = next[existing] with { Image = point };
        }
        else
        {
            next.Add(new CalibratePairState(landmarkId, point, false));
        }

        _pending = null;
        ApplyState(next);
        RaisePending();
        return true;
    }

    /// <summary>Starts a drag of pair <paramref name="index"/> (0-based): one undo step covers the whole drag, whose moves are made with <see cref="MovePair"/>.</summary>
    /// <param name="index">The pair.</param>
    public void BeginDrag(int index)
    {
        if (index >= 0 && index < _state.Count)
        {
            PushUndo();
        }
    }

    /// <summary>Moves the picture point of pair <paramref name="index"/> (0-based). <paramref name="remember"/> true makes this move one undo step; a drag passes false after <see cref="BeginDrag"/>.</summary>
    /// <param name="index">The pair.</param>
    /// <param name="point">New place in video pixels.</param>
    /// <param name="remember">True to make this move one undo step.</param>
    /// <returns>True when moved.</returns>
    public bool MovePair(int index, ImagePoint point, bool remember = true)
    {
        var (w, h) = SourceSize;
        if (index < 0 || index >= _state.Count || !double.IsFinite(point.X) || !double.IsFinite(point.Y) || point.X < 0 || point.Y < 0 || point.X > w || point.Y > h)
        {
            return false;
        }

        if (remember)
        {
            PushUndo();
        }

        var next = _state.ToList();
        next[index] = next[index] with { Image = point };
        ApplyState(next);
        return true;
    }

    /// <summary>Removes pair <paramref name="index"/> (0-based).</summary>
    /// <param name="index">The pair.</param>
    public void RemovePair(int index)
    {
        if (index < 0 || index >= _state.Count)
        {
            return;
        }

        PushUndo();
        var next = _state.ToList();
        next.RemoveAt(index);
        ApplyState(next);
    }

    /// <summary>Marks pair <paramref name="index"/> as a check point (not used to compute) or not.</summary>
    /// <param name="index">The pair.</param>
    /// <param name="isCheck">True for a check point.</param>
    public void SetCheck(int index, bool isCheck)
    {
        if (index < 0 || index >= _state.Count || _state[index].IsCheck == isCheck)
        {
            return;
        }

        PushUndo();
        var next = _state.ToList();
        next[index] = next[index] with { IsCheck = isCheck };
        _state = next;
        AfterStateChanged(rebuildRows: false);
    }

    /// <summary>Undoes the last change to the pairs.</summary>
    public void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        _redo.Push(_state);
        _state = _undo.Pop();
        AfterStateChanged(rebuildRows: true);
    }

    /// <summary>Does again what was undone.</summary>
    public void Redo()
    {
        if (_redo.Count == 0)
        {
            return;
        }

        _undo.Push(_state);
        _state = _redo.Pop();
        AfterStateChanged(rebuildRows: true);
    }

    private void PushUndo()
    {
        _undo.Push(_state);
        _redo.Clear();
    }

    private void ApplyState(List<CalibratePairState> next)
    {
        _state = next;
        AfterStateChanged(rebuildRows: true);
    }

    private void AfterStateChanged(bool rebuildRows)
    {
        if (rebuildRows)
        {
            Pairs.Clear();
            for (var i = 0; i < _state.Count; i++)
            {
                Pairs.Add(new CalibratePairRowViewModel(this, i + 1, _state[i]));
            }
        }

        var used = _state.Select(s => s.LandmarkId).ToHashSet(StringComparer.Ordinal);
        foreach (var option in Landmarks)
        {
            option.IsUsed = used.Contains(option.Id);
        }

        Recompute();
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(PairStates));
        OnPropertyChanged(nameof(HasPairs));
        OnPropertyChanged(nameof(NoPairsText));
    }

    private void RaisePending()
    {
        OnPropertyChanged(nameof(PendingPoint));
        OnPropertyChanged(nameof(PendingText));
        CancelPendingCommand.RaiseCanExecuteChanged();
    }

    // ------------------------------------------------------------------ result

    /// <summary>Gets the evaluation of the pairs on screen, or null when the typed pitch size cannot be used.</summary>
    public CalibrationEvaluation? Evaluation => _evaluation;

    /// <summary>Gets whether the calibration on screen is valid (every IsValid rule holds).</summary>
    public bool IsValid => _evaluation?.IsValid == true;

    /// <summary>Gets the pitch lines mapped back to the picture (video pixels), drawn over the picture; empty while there is no homography.</summary>
    public IReadOnlyList<IReadOnlyList<ImagePoint>> OverlayPolylines => _overlay;

    /// <summary>Gets the reprojection error line (pixels).</summary>
    public string ReprojectionText
    {
        get
        {
            if (_evaluation is not { } e)
            {
                return Text[Strings.CalibrateReprojNone];
            }

            return e.ReprojectionErrorPx.TryGetValue(out var px)
                ? Text.Format(Strings.CalibrateReprojPx, px.ToString("0.00", CultureInfo.InvariantCulture))
                : e.ReprojectionErrorPx.Reason == UnknownReason.NotApplicable ? Text[Strings.CalibrateReprojNa] : Text[Strings.CalibrateReprojNone];
        }
    }

    /// <summary>Gets the check error line (metres).</summary>
    public string CheckErrorText
    {
        get
        {
            if (_evaluation is not { } e)
            {
                return Text[Strings.CalibrateCheckNotComputed];
            }

            if (e.CheckErrorM.TryGetValue(out var m))
            {
                return Text.Format(Strings.CalibrateCheckM, m.ToString("0.00", CultureInfo.InvariantCulture), e.CheckPairCount.ToString(CultureInfo.InvariantCulture));
            }

            return e.CheckErrorM.Reason == UnknownReason.NotObserved ? Text[Strings.CalibrateCheckNone] : Text[Strings.CalibrateCheckNotComputed];
        }
    }

    /// <summary>Gets the line that says whether the calibration is valid.</summary>
    public string ResultStatusText => _evaluation is null || _state.Count == 0
        ? Text[Strings.CalibrateStatusEmpty]
        : Text[IsValid ? Strings.CalibrateStatusValid : Strings.CalibrateStatusInvalid];

    /// <summary>Gets one line of text for every reason the calibration is not valid (empty when valid).</summary>
    public IReadOnlyList<string> IssueLines => _evaluation is { } e ? [.. e.Issues.Select(IssueText)] : [];

    /// <summary>Gets whether a matrix exists but nothing measures its accuracy (no check point; exactly 4 pairs have no pixel error either), so the person must see that the result is untested.</summary>
    public bool HasAccuracyWarning => _evaluation is { Homography: not null, CheckPairCount: 0 };

    /// <summary>Gets the warning that the accuracy was not measured, or empty.</summary>
    public string AccuracyWarningText => HasAccuracyWarning ? Text[Strings.CalibrateAccuracyWarning] : string.Empty;

    /// <summary>Gets the note about saved pairs that did not fit the pitch size, or empty.</summary>
    public string DroppedNote => _droppedNote?.Invoke() ?? string.Empty;

    private string IssueText(CalibrationIssue issue) => Text[issue switch
    {
        CalibrationIssue.TooFewPairs => Strings.CalibrateIssueTooFew,
        CalibrationIssue.DegeneratePoints => Strings.CalibrateIssueDegenerate,
        CalibrationIssue.NearSingular => Strings.CalibrateIssueSingular,
        CalibrationIssue.PointBehindCamera => Strings.CalibrateIssueBehind,
        CalibrationIssue.NonFiniteInput => Strings.CalibrateIssueNotNumber,
        CalibrationIssue.ImageSizeUnknown => Strings.CalibrateIssueImageSize,
        CalibrationIssue.G1SideUnknown => Strings.CalibrateIssueG1,
        CalibrationIssue.PitchSizeUnknown => Strings.CalibrateIssuePitchSize,
        CalibrationIssue.PairsNotOnPitchModel => Strings.CalibrateIssueNotOnModel,
        CalibrationIssue.ReprojectionTooLarge => Strings.CalibrateIssueReproj,
        CalibrationIssue.MirroredPairs => Strings.CalibrateIssueMirrored,
        CalibrationIssue.ModelNotConverged => Strings.CalibrateIssueNotConverged,
        CalibrationIssue.ClicksTooNarrow => Strings.CalibrateIssueClicksTooNarrow,
        CalibrationIssue.ModelImplausible => Strings.CalibrateIssueModelImplausible,
        CalibrationIssue.OutsideFieldOfView => Strings.CalibrateIssueOutsideFieldOfView,
        _ => Strings.CalibrateIssueCheck,
    }];

    private void Recompute()
    {
        var model = WorkingModel;
        var (w, h) = SourceSize;
        if (model is null)
        {
            _evaluation = null;
            _overlay = [];
        }
        else
        {
            var pairs = new List<CalibrationPair>();
            foreach (var s in _state)
            {
                if (model.Find(s.LandmarkId) is { } landmark)
                {
                    pairs.Add(new CalibrationPair(s.Image, landmark.Point, s.IsCheck));
                }
            }

            var confirmed = IsPitchSizeConfirmed;
            var input = new CalibrationInput(
                pairs,
                _g1Side is { } side ? Known.Of(side) : Known.Unknown<ImageSide>(UnknownReason.NotTagged),
                confirmed ? Known.Of(model.Length) : Known.Unknown<double>(UnknownReason.NotTagged),
                confirmed ? Known.Of(model.Width) : Known.Unknown<double>(UnknownReason.NotTagged),
                w,
                h,
                _modelKind);
            _evaluation = CalibrationEvaluator.Evaluate(input);
            _overlay = _modelKind == CalibrationModelKind.Cylinder
                ? (_evaluation.Map is { } map ? CalibrationOverlay.ProjectLines(map, model.Lines) : [])
                : (_evaluation.Homography is { } homography ? CalibrationOverlay.ProjectLines(homography, model.Lines) : []);
        }

        OnPropertyChanged(nameof(Evaluation));
        OnPropertyChanged(nameof(IsValid));
        OnPropertyChanged(nameof(OverlayPolylines));
        OnPropertyChanged(nameof(ReprojectionText));
        OnPropertyChanged(nameof(CheckErrorText));
        OnPropertyChanged(nameof(ResultStatusText));
        OnPropertyChanged(nameof(IssueLines));
        OnPropertyChanged(nameof(HasAccuracyWarning));
        OnPropertyChanged(nameof(AccuracyWarningText));
        RaiseCanSave();
    }

    // ------------------------------------------------------------------ frame range

    /// <summary>Gets or sets the first frame the calibration is valid for (typed).</summary>
    public string SpanStartText
    {
        get => _spanStartText;
        set
        {
            if (SetProperty(ref _spanStartText, value ?? string.Empty))
            {
                _spanError = null;
                OnPropertyChanged(nameof(SpanErrorText));
            }
        }
    }

    /// <summary>Gets or sets the last frame the calibration is valid for (typed).</summary>
    public string SpanEndText
    {
        get => _spanEndText;
        set
        {
            if (SetProperty(ref _spanEndText, value ?? string.Empty))
            {
                _spanError = null;
                OnPropertyChanged(nameof(SpanErrorText));
            }
        }
    }

    /// <summary>Gets the error of the frame range (bad numbers or an overlap), or empty.</summary>
    public string SpanErrorText => _spanError?.Invoke() ?? string.Empty;

    /// <summary>Gets the start-is-current-frame command.</summary>
    public RelayCommand SpanStartCurrentCommand { get; }

    /// <summary>Gets the end-is-current-frame command.</summary>
    public RelayCommand SpanEndCurrentCommand { get; }

    /// <summary>Gets the whole-video command.</summary>
    public RelayCommand SpanWholeCommand { get; }

    /// <summary>Sets the range to the whole video (the default).</summary>
    public void ResetSpan()
    {
        SpanStartText = "0";
        SpanEndText = _video.Info is { } info ? Math.Max(0, info.FrameCount - 1).ToString(CultureInfo.InvariantCulture) : "0";
    }

    private void UseCurrentFrame(bool start)
    {
        if (_video.PresentedFrame < 0)
        {
            return;
        }

        var text = _video.PresentedFrame.ToString(CultureInfo.InvariantCulture);
        if (start)
        {
            SpanStartText = text;
        }
        else
        {
            SpanEndText = text;
        }
    }

    private bool TryParseSpan(out FrameSpan span)
    {
        span = default;
        var last = _video.Info is { } info ? info.FrameCount - 1 : -1;
        if (!long.TryParse(_spanStartText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var start)
            || !long.TryParse(_spanEndText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var end)
            || last < 0 || end > last || start > end)
        {
            _spanError = () => Text.Format(Strings.CalibrateSpanBad, Math.Max(0, last).ToString(CultureInfo.InvariantCulture));
            return false;
        }

        span = new FrameSpan(start, end);
        return true;
    }

    // ------------------------------------------------------------------ saved calibrations

    /// <summary>Gets the calibrations saved for the open video.</summary>
    public ObservableCollection<SavedCalibrationRowViewModel> Saved { get; } = [];

    /// <summary>Gets whether no calibration is saved for the video.</summary>
    public bool HasNoSaved => Saved.Count == 0;

    /// <summary>Gets or sets the saved calibration picked in the list.</summary>
    public SavedCalibrationRowViewModel? SelectedSaved
    {
        get => _selectedSaved;
        set
        {
            if (SetProperty(ref _selectedSaved, value))
            {
                OpenSavedCommand.RaiseCanExecuteChanged();
                DeleteCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the id of the saved calibration being edited, or null for a new one.</summary>
    public Guid? EditingId => _editingId;

    /// <summary>Gets the line that says whether this is a new calibration or a saved one being edited.</summary>
    public string ModeText => Text[_editingId is null ? Strings.CalibrateModeNew : Strings.CalibrateModeEdit];

    /// <summary>Gets the status line (saved, deleted, or a failure), or empty.</summary>
    public string StatusText => _status?.Invoke() ?? string.Empty;

    /// <summary>Gets the open-selected command.</summary>
    public RelayCommand OpenSavedCommand { get; }

    /// <summary>Gets the delete-selected command.</summary>
    public AsyncRelayCommand DeleteCommand { get; }

    /// <summary>Gets the new-calibration command.</summary>
    public RelayCommand NewCommand { get; }

    /// <summary>Gets the save command.</summary>
    public AsyncRelayCommand SaveCommand { get; }

    /// <summary>Gets whether the calibration on screen can be saved (a project, a video, at least one pair and a usable pitch size).</summary>
    public bool CanSave => CanWork && _state.Count > 0 && WorkingModel is not null;

    private void RaiseCanSave() => SaveCommand.RaiseCanExecuteChanged();

    /// <summary>Starts an empty calibration for the open video (pairs, undo history and the frame range are cleared; the pitch size and G1 stay).</summary>
    public void StartNew()
    {
        _editingId = null;
        _pending = null;
        _undo.Clear();
        _redo.Clear();
        _droppedNote = null;
        SetSelectedSavedSilently(null);
        ApplyState([]);
        ResetSpan();
        RaisePending();
        OnPropertyChanged(nameof(EditingId));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(DroppedNote));
    }

    private void SetSelectedSavedSilently(SavedCalibrationRowViewModel? row)
    {
        _selectedSaved = row;
        OnPropertyChanged(nameof(SelectedSaved));
        OpenSavedCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }

    private void OpenSelectedSaved()
    {
        if (_selectedSaved is { } row)
        {
            Open(row.Calibration);
        }
    }

    /// <summary>Loads a saved calibration into the page for editing: its pairs, check points, frame range and G1 side. A pair whose pitch point is no ready-made point of the current pitch size is left out and counted in <see cref="DroppedNote"/>.</summary>
    /// <param name="calibration">The stored calibration.</param>
    public void Open(Calibration calibration)
    {
        ArgumentNullException.ThrowIfNull(calibration);
        if (_confirmedLength is { } l && _confirmedWidth is { } w)
        {
            _pitchLengthText = FormatMetres(l);
            _pitchWidthText = FormatMetres(w);
            OnPropertyChanged(nameof(PitchLengthText));
            OnPropertyChanged(nameof(PitchWidthText));
        }

        var model = WorkingModel;
        var states = new List<CalibratePairState>();
        var dropped = 0;
        foreach (var pair in calibration.Pairs)
        {
            if (model?.FindByPoint(pair.Pitch, CalibrationEvaluator.LandmarkToleranceM) is { } landmark && states.All(s => s.LandmarkId != landmark.Id))
            {
                states.Add(new CalibratePairState(landmark.Id, pair.Image, pair.IsCheck));
            }
            else
            {
                dropped++;
            }
        }

        _editingId = calibration.Id;
        _pending = null;
        _undo.Clear();
        _redo.Clear();
        _g1Side = calibration.G1Side.TryGetValue(out var side) ? side : null;
        _modelKind = calibration.ModelKind;
        _droppedNote = dropped > 0 ? () => Text.Format(Strings.CalibrateDroppedPairs, dropped.ToString(CultureInfo.InvariantCulture)) : null;
        _status = SavedCalibrationRowViewModel.IsStaleCalibration(calibration) ? () => Text[Strings.CalibrateRowStale] : null;
        SpanStartText = calibration.ValidSpan.Start.ToString(CultureInfo.InvariantCulture);
        SpanEndText = calibration.ValidSpan.End.ToString(CultureInfo.InvariantCulture);
        _spanError = null;
        ApplyState(states);
        RaisePending();
        RaiseG1State();
        RaiseModelState();
        RaiseSizeState();
        OnPropertyChanged(nameof(EditingId));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(DroppedNote));
        OnPropertyChanged(nameof(SpanErrorText));
        OnPropertyChanged(nameof(StatusText));
    }

    private async Task SaveAsync()
    {
        if (_video.Info is not { } info || WorkingModel is not { } model || _evaluation is not { } evaluation)
        {
            return;
        }

        if (!TryParseSpan(out var span))
        {
            OnPropertyChanged(nameof(SpanErrorText));
            return;
        }

        var videoId = VideoId.Parse(info.VideoId);
        var id = _editingId ?? Guid.NewGuid();
        var pairs = _state.Select(s => new CalibrationPair(s.Image, model.Find(s.LandmarkId)!.Point, s.IsCheck)).ToList();
        var calibration = new Calibration
        {
            Id = id,
            VideoId = videoId,
            ValidSpan = span,
            G1Side = _g1Side is { } side ? Known.Of(side) : Known.Unknown<ImageSide>(UnknownReason.NotTagged),
            Pairs = pairs,
            Homography = evaluation.IsValid ? evaluation.HomographyValues : new double[9], // an invalid calibration keeps its pairs but no matrix, so nothing can convert with it by accident
            ModelKind = _modelKind,
            ModelParams = evaluation.IsValid ? evaluation.ModelParameters : [],
            ReprojectionErrorPx = evaluation.ReprojectionErrorPx,
            CheckErrorM = evaluation.CheckErrorM,
            IsValid = evaluation.IsValid,
            ConfirmedBy = Known.Of(Actor),
        };

        FrameSpan? clash = null;
        IReadOnlyList<Calibration> after = [];
        await RunQueuedAsync(store =>
        {
            // The overlap rule is checked against the stored rows at the moment of saving, not against the list on screen.
            var other = store.ListCalibrations(videoId).FirstOrDefault(c => c.Id != id && CalibrationEvaluator.Overlaps(c.ValidSpan, span));
            if (other is null)
            {
                store.SaveCalibration(calibration, Actor);
            }
            else
            {
                clash = other.ValidSpan;
            }

            after = store.ListCalibrations(videoId);
        }).ConfigureAwait(true);

        if (clash is null)
        {
            ProjectionInputsChanged?.Invoke();
        }

        if (clash is { } overlapping)
        {
            _spanError = () => Text.Format(Strings.CalibrateSpanOverlap, overlapping.Start.ToString(CultureInfo.InvariantCulture), overlapping.End.ToString(CultureInfo.InvariantCulture));
            ShowSaved(after, _editingId);
            OnPropertyChanged(nameof(SpanErrorText));
            return;
        }

        _spanError = null;
        _editingId = id;
        var valid = calibration.IsValid;
        _status = () => Text.Format(Strings.CalibrateSaved, Text[valid ? Strings.CalibrateRowValid : Strings.CalibrateRowInvalid]);
        ShowSaved(after, id);
        OnPropertyChanged(nameof(SpanErrorText));
        OnPropertyChanged(nameof(EditingId));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(StatusText));
    }

    private async Task DeleteAsync()
    {
        if (_selectedSaved is not { } row || _video.Info is not { } info)
        {
            return;
        }

        var id = row.Calibration.Id;
        var videoId = VideoId.Parse(info.VideoId);
        IReadOnlyList<Calibration> after = [];
        await RunQueuedAsync(store =>
        {
            store.DeleteCalibration(id, Actor);
            after = store.ListCalibrations(videoId);
        }).ConfigureAwait(true);

        ProjectionInputsChanged?.Invoke();
        var wasEditing = _editingId == id;
        _status = () => Text[Strings.CalibrateDeleted];
        ShowSaved(after, null);
        if (wasEditing)
        {
            StartNew();
        }

        OnPropertyChanged(nameof(StatusText));
    }

    private void ShowSaved(IReadOnlyList<Calibration> calibrations, Guid? select)
    {
        Saved.Clear();
        foreach (var c in calibrations)
        {
            Saved.Add(new SavedCalibrationRowViewModel(c));
        }

        SetSelectedSavedSilently(select is { } id ? Saved.FirstOrDefault(r => r.Calibration.Id == id) : null);
        OnPropertyChanged(nameof(HasNoSaved));
    }

    // ------------------------------------------------------------------ store queue, activation, shutdown

    /// <summary>Gets whether a store call is queued or running (a save the window must wait for when it closes).</summary>
    public bool HasPendingWork => !_tail.IsCompleted;

    /// <summary>The page is shown: the video is paused and the match and the saved calibrations are read again.</summary>
    /// <returns>A task that ends when the read is shown.</returns>
    public Task ActivateAsync()
    {
        _active = true;
        _video.Pause();
        return RefreshAsync();
    }

    /// <summary>The page is no longer shown.</summary>
    public void Deactivate() => _active = false;

    /// <summary>Waits for every queued store call (for tests and for closing).</summary>
    /// <returns>A task that ends when the queue is empty.</returns>
    public async Task FlushAsync()
    {
        Task seen;
        do
        {
            seen = _tail;
            try
            {
                await seen.ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // The failure was shown by the call that queued it; flushing only waits.
            }
        }
        while (!ReferenceEquals(seen, _tail));
    }

    /// <summary>Waits (at most 10 s) for a save that is still running so the window can close without losing it. Never throws.</summary>
    /// <returns>A task that ends when the wait is over.</returns>
    public async Task PrepareForShutdownAsync()
    {
        try
        {
            await FlushAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Closing goes on whatever happened (a timeout, a store failure that was already shown).
        }
    }

    /// <summary>Reads the active match's pitch size and the saved calibrations of the open video again.</summary>
    /// <returns>A task that ends when they are shown.</returns>
    public async Task RefreshAsync()
    {
        try
        {
            await RefreshCoreAsync().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Callers start this without awaiting (page shown, project or video changed): a failure goes to the status line, never to the void.
            _status = () => Text.Format(Strings.CalibrateLoadFailed, error.Message);
            OnPropertyChanged(nameof(StatusText));
        }
    }

    private Task RefreshCoreAsync()
    {
        var videoHex = _video.Info?.VideoId;
        double? length = null;
        double? width = null;
        IReadOnlyList<Calibration> calibrations = [];
        PitchMask? pitchMask = null;
        return RunQueuedAsync(
            store =>
            {
                var match = ActiveMatchResolver.Resolve(store);
                length = match is not null && match.PitchLength.TryGetValue(out var l) ? l : null;
                width = match is not null && match.PitchWidth.TryGetValue(out var w) ? w : null;
                if (VideoId.TryParse(videoHex, out var id))
                {
                    calibrations = store.ListCalibrations(id);
                    pitchMask = store.GetPitchMask(id);
                }
            },
            () =>
            {
                _pitchMaskSavedInStore = pitchMask is not null;
                if (!_pitchMaskUnsaved)
                {
                    _pitchMaskVertices = pitchMask is not null ? [.. pitchMask.Vertices] : [];
                    SetSelectedPitchMaskVertex(-1);
                    _pitchMaskGrassRatio = null;
                    _pitchMaskNotWideWarning = false;
                    _pitchMaskStatusOverride = null;
                    RaisePitchMaskChanged();
                }
                var known = length is not null && width is not null;
                _confirmedLength = known ? length : null;
                _confirmedWidth = known ? width : null;
                if (known && !IsSizeTextEdited)
                {
                    _pitchLengthText = FormatMetres(length!.Value);
                    _pitchWidthText = FormatMetres(width!.Value);
                    OnPropertyChanged(nameof(PitchLengthText));
                    OnPropertyChanged(nameof(PitchWidthText));
                }

                var keep = _editingId;
                Saved.Clear();
                foreach (var c in calibrations)
                {
                    Saved.Add(new SavedCalibrationRowViewModel(c));
                }

                SetSelectedSavedSilently(keep is { } k ? Saved.FirstOrDefault(r => r.Calibration.Id == k) : null);
                OnPropertyChanged(nameof(HasNoSaved));
                Recompute();
                RaiseSizeState();
            });
    }

    private Task RunQueuedAsync(Action<ProjectStore> work, Action? show = null)
    {
        var task = RunQueuedCoreAsync(work, show);
        _tail = task;
        return task;
    }

    private async Task RunQueuedCoreAsync(Action<ProjectStore> work, Action? show)
    {
        await _gate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (_disposed)
            {
                return;
            }

            var store = _project?.Store;
            if (store is null)
            {
                show?.Invoke();
                return;
            }

            await Task.Run(() => work(store)).ConfigureAwait(true);
            if (!_disposed)
            {
                show?.Invoke();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private void ShowFailure(Exception error)
    {
        var message = error.Message;
        _status = () => Text.Format(Strings.CalibrateSaveFailed, message);
        OnPropertyChanged(nameof(StatusText));
    }

    private void OnVideoChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VideoViewModel.Info) or "" or null)
        {
            var hex = _video.Info?.VideoId;
            if (!string.Equals(hex, _videoIdHex, StringComparison.Ordinal))
            {
                _videoIdHex = hex;
                _editingId = null;
                _pending = null;
                _undo.Clear();
                _redo.Clear();
                _state = [];
                _droppedNote = null;
                _pitchMaskVertices = [];
                _isEditingPitchMask = false;
                SetSelectedPitchMaskVertex(-1);
                _pitchMaskSavedInStore = false;
                _pitchMaskUnsaved = false;
                _pitchMaskGrassRatio = null;
                _pitchMaskNotWideWarning = false;
                _pitchMaskStatusOverride = null;
                OnPropertyChanged(nameof(IsEditingPitchMask));
                RaisePitchMaskChanged();
                Saved.Clear();
                SetSelectedSavedSilently(null);
                ResetSpan();
                FitView();
                AfterStateChanged(rebuildRows: true);
                RaisePending();
                OnPropertyChanged(nameof(EditingId));
                OnPropertyChanged(nameof(ModeText));
                OnPropertyChanged(nameof(DroppedNote));
                OnPropertyChanged(nameof(HasNoSaved));
                if (_active)
                {
                    _ = RefreshAsync();
                }
            }

            RaiseAvailability();
        }

        if (e.PropertyName is nameof(VideoViewModel.Frame) or "" or null)
        {
            DetectPitchMaskCommand.RaiseCanExecuteChanged();
        }

        if (e.PropertyName is nameof(VideoViewModel.PresentedFrame) or "" or null)
        {
            _frameSliderChanging++;
            try
            {
                OnPropertyChanged(nameof(FrameSliderValue));
            }
            finally
            {
                _frameSliderChanging--;
            }

            SpanStartCurrentCommand.RaiseCanExecuteChanged();
            SpanEndCurrentCommand.RaiseCanExecuteChanged();
        }
    }

    private void OnProjectChanged(object? sender, PropertyChangedEventArgs e)
    {
        RaiseAvailability();
        if (_active && e.PropertyName is nameof(ProjectViewModel.IsOpen) or "" or null)
        {
            _ = RefreshAsync();
        }
    }

    private void RaiseAvailability()
    {
        OnPropertyChanged(nameof(HasProject));
        OnPropertyChanged(nameof(HasVideo));
        OnPropertyChanged(nameof(CanWork));
        OnPropertyChanged(nameof(IsMissing));
        OnPropertyChanged(nameof(MissingText));
        OnPropertyChanged(nameof(SourceSize));
        OnPropertyChanged(nameof(FrameSliderMaximum));
        OnPropertyChanged(nameof(FrameSliderValue));
        foreach (var command in new[] { ZoomInCommand, ZoomOutCommand, ZoomFitCommand, SpanWholeCommand, NewCommand, DetectPitchMaskCommand })
        {
            command.RaiseCanExecuteChanged();
        }

        SavePitchMaskCommand.RaiseCanExecuteChanged();
        ClearPitchMaskCommand.RaiseCanExecuteChanged();
        ConfirmPitchSizeCommand.RaiseCanExecuteChanged();
        Recompute();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _video.PropertyChanged -= OnVideoChanged;
        if (_project is not null)
        {
            _project.PropertyChanged -= OnProjectChanged;
        }
    }

    // ------------------------------------------------------------------ labels

    internal static string LabelFor(string landmarkId) => LabelModel.Find(landmarkId) is { } landmark ? LabelFor(landmark) : landmarkId;

    internal static string LabelFor(PitchLandmark landmark)
    {
        var text = Loc.Instance;
        var kind = text[landmark.Kind switch
        {
            LandmarkKind.Corner => Strings.CalibrateKindCorner,
            LandmarkKind.HalfwayLineEnd => Strings.CalibrateKindHalfway,
            LandmarkKind.CentreSpot => Strings.CalibrateKindCentreSpot,
            LandmarkKind.PenaltySpot => Strings.CalibrateKindPenaltySpot,
            LandmarkKind.PenaltyBoxGoalLineCorner => Strings.CalibrateKindPenaltyGoalLine,
            LandmarkKind.PenaltyBoxInnerCorner => Strings.CalibrateKindPenaltyInner,
            LandmarkKind.GoalAreaGoalLineCorner => Strings.CalibrateKindGoalAreaGoalLine,
            LandmarkKind.GoalAreaInnerCorner => Strings.CalibrateKindGoalAreaInner,
            _ => Strings.CalibrateKindCentreCircle,
        }];
        var details = new List<string>();
        if (landmark.Goal is { } goal)
        {
            details.Add(text.Format(Strings.CalibrateGoalName, goal == PitchGoal.G1 ? "G1" : "G2"));
        }

        if (landmark.Side is { } side)
        {
            details.Add(text[side == PitchSide.T1 ? Strings.CalibrateSideT1 : Strings.CalibrateSideT2]);
        }

        return details.Count == 0 ? kind : $"{kind} ({string.Join(", ", details)})";
    }
}

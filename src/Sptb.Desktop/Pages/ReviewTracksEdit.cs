using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Sptb.Desktop.Localization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Desktop.Review;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Pages;

/// <summary>One entry of a role or team combo box of the track editor (T18b): the label follows the language.</summary>
public sealed class TrackEditChoice : ObservableObject
{
    private readonly Func<string> _label;

    internal TrackEditChoice(TrackRole? role, Guid? teamId, Func<string> label)
    {
        Role = role;
        TeamId = teamId;
        _label = label;
    }

    /// <summary>Gets the role this entry stands for; null for "not set" (and for team entries).</summary>
    public TrackRole? Role { get; }

    /// <summary>Gets the team this entry stands for; null for "not set" (and for role entries).</summary>
    public Guid? TeamId { get; }

    /// <summary>Gets the text shown.</summary>
    public string Label => _label();

    /// <inheritdoc/>
    public override string ToString() => Label;

    /// <summary>Tells the combo box the text changed (the language was switched).</summary>
    internal void RaiseLabel() => OnPropertyChanged(nameof(Label));
}

/// <summary>
/// Editing the tracks of the Review Tracks page (T18b): the selected track and its facts, merge / split / delete, role / team / shirt number, undo and redo, the list of what needs review and the CV colour groups.
/// Every change is one command of the project store (one transaction: done whole or not at all), run off the UI thread, one at a time; afterwards the page reads the changed frames again and the pitch positions
/// are worked out again. Closing the program waits for the command that is running (it cannot be half done) and starts no other.
/// </summary>
public sealed partial class TrackEditViewModel : LocalizedObject, IDisposable
{
    private const string Actor = ProjectViewModel.Actor;

    private readonly MiniMapViewModel _map;
    private readonly Func<ProjectStore?> _store;
    private readonly Func<VideoId?> _video;
    private readonly Func<long> _presentedFrame;
    private readonly Func<Task> _afterEdit;
    private readonly Func<long, Task> _goToFrame;

    private readonly TrackEditChoice _roleNotSet;
    private readonly TrackEditChoice _teamNotSet;
    private readonly List<TrackEditChoice> _roleChoices;

    private Guid? _lastSelected;
    private Guid? _lastSecond;
    private long _snapshotSerial;
    private int _busy;
    private Task _current = Task.CompletedTask;
    private bool _shuttingDown;
    private bool _disposed;
    private bool _syncing;

    private Snapshot _snap = Snapshot.Empty;
    private TrackEditChoice? _selectedRole;
    private TrackEditChoice? _selectedTeam;
    private string _shirtText = string.Empty;
    private Func<string>? _notice;
    private Func<string>? _error;

    /// <summary>Creates the editor.</summary>
    /// <param name="map">The pitch map whose selection (and second selection) names the tracks.</param>
    /// <param name="store">The open project's store, or null.</param>
    /// <param name="video">The video the page shows, or null.</param>
    /// <param name="presentedFrame">The frame on screen (-1 when none).</param>
    /// <param name="afterEdit">Called on the UI thread after a command changed the tracks: the page forgets its cached frames, asks for the positions to be worked out again and reads the shown frame again.</param>
    /// <param name="goToFrame">Shows a frame of the video.</param>
    public TrackEditViewModel(MiniMapViewModel map, Func<ProjectStore?> store, Func<VideoId?> video, Func<long> presentedFrame, Func<Task> afterEdit, Func<long, Task> goToFrame)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _presentedFrame = presentedFrame ?? throw new ArgumentNullException(nameof(presentedFrame));
        _afterEdit = afterEdit ?? throw new ArgumentNullException(nameof(afterEdit));
        _goToFrame = goToFrame ?? throw new ArgumentNullException(nameof(goToFrame));

        _roleNotSet = new TrackEditChoice(null, null, () => Text[Strings.TrackEditRoleUnknownChoice]);
        _teamNotSet = new TrackEditChoice(null, null, () => Text[Strings.TrackEditTeamUnknownChoice]);
        _roleChoices =
        [
            _roleNotSet,
            new TrackEditChoice(TrackRole.Player, null, () => Text[Strings.TrackEditRolePlayer]),
            new TrackEditChoice(TrackRole.Goalkeeper, null, () => Text[Strings.TrackEditRoleGoalkeeper]),
            new TrackEditChoice(TrackRole.Referee, null, () => Text[Strings.TrackEditRoleReferee]),
            new TrackEditChoice(TrackRole.Other, null, () => Text[Strings.TrackEditRoleOther]),
        ];
        RoleChoices = _roleChoices;
        TeamChoices = [_teamNotSet];
        GroupTeamChoices = [];
        _selectedRole = _roleNotSet;
        _selectedTeam = _teamNotSet;

        MergeCommand = new RelayCommand(_ => _ = MergeAsync(), _ => CanMerge);
        SplitCommand = new RelayCommand(_ => _ = SplitAsync(), _ => CanSplit);
        DeleteCommand = new RelayCommand(_ => _ = DeleteAsync(), _ => CanDelete);
        UndoCommand = new RelayCommand(_ => _ = UndoRedoAsync(undo: true), _ => CanUndo);
        RedoCommand = new RelayCommand(_ => _ = UndoRedoAsync(undo: false), _ => CanRedo);
        PickSecondCommand = new RelayCommand(_ => PickSecond(), _ => CanPickSecond);
        ClearSecondCommand = new RelayCommand(_ => _map.SelectSecond(null), _ => HasSecond);
        ApplyShirtCommand = new RelayCommand(_ => _ = ApplyShirtAsync(), _ => CanApplyShirt);
        InitGroups();

        _map.PropertyChanged += OnMapChanged;
    }

    /// <summary>Gets the roles a track can be given (the first entry is "not set").</summary>
    public IReadOnlyList<TrackEditChoice> RoleChoices { get; }

    /// <summary>Gets the teams a track can be given: "not set", then the home and the away team of the match when there is one.</summary>
    public IReadOnlyList<TrackEditChoice> TeamChoices { get; private set; }

    /// <summary>Gets the merge command (two tracks are chosen).</summary>
    public RelayCommand MergeCommand { get; }

    /// <summary>Gets the split command (splits at the frame on screen).</summary>
    public RelayCommand SplitCommand { get; }

    /// <summary>Gets the delete command.</summary>
    public RelayCommand DeleteCommand { get; }

    /// <summary>Gets the undo command (track edits only).</summary>
    public RelayCommand UndoCommand { get; }

    /// <summary>Gets the redo command (track edits only).</summary>
    public RelayCommand RedoCommand { get; }

    /// <summary>Gets the command that makes the selected track the second track of a merge.</summary>
    public RelayCommand PickSecondCommand { get; }

    /// <summary>Gets the command that clears the second track.</summary>
    public RelayCommand ClearSecondCommand { get; }

    /// <summary>Gets the command that looks the typed shirt number up in the roster of the track's team.</summary>
    public RelayCommand ApplyShirtCommand { get; }

    /// <summary>Gets whether a command is running or waiting to be shown (closing waits for it).</summary>
    public bool HasPendingWork => Volatile.Read(ref _busy) == 1;

    /// <summary>Gets whether the project store is open and a video is shown.</summary>
    public bool HasContext => _store() is not null && _video() is not null;

    // ---------------------------------------------------------------- the selected track

    /// <summary>Gets whether a track is selected on the map or on the video.</summary>
    public bool HasSelection => _map.SelectedTrackId is not null;

    /// <summary>Gets whether no track is selected.</summary>
    public bool HasNoSelection => !HasSelection;

    /// <summary>Gets the text shown while no track is selected.</summary>
    public string NoneText => Text[Strings.TrackEditNone];

    /// <summary>Gets whether the facts of the selected track were read.</summary>
    public bool HasInfo => HasSelection && _snap.Selected is not null;

    /// <summary>Gets the line with the track's id.</summary>
    public string InfoIdText => _snap.Selected is { } d ? Text.Format(Strings.TrackEditInfoId, d.Label) + (d.Track.IsDeleted ? " " + Text[Strings.TrackEditDeletedMark] : string.Empty) : string.Empty;

    /// <summary>Gets the line with the frames the track covers.</summary>
    public string InfoSpanText => _snap.Selected is not { } d
        ? string.Empty
        : d.Span is { } s
            ? Text.Format(Strings.TrackEditInfoSpan, s.Start.ToString(CultureInfo.InvariantCulture), s.End.ToString(CultureInfo.InvariantCulture), s.Count.ToString(CultureInfo.InvariantCulture))
            : Text[Strings.TrackEditInfoNoPoints];

    /// <summary>Gets the line with the role.</summary>
    public string InfoRoleText => _snap.Selected is { } d ? Text.Format(Strings.TrackEditInfoRole, RoleName(d.Track.Role)) : string.Empty;

    /// <summary>Gets the line with the team.</summary>
    public string InfoTeamText => _snap.Selected is { } d ? Text.Format(Strings.TrackEditInfoTeam, d.TeamName ?? Text[Strings.TrackEditUnknown]) : string.Empty;

    /// <summary>Gets the line with the player.</summary>
    public string InfoPlayerText => _snap.Selected is { } d ? Text.Format(Strings.TrackEditInfoPlayer, d.PlayerName ?? Text[Strings.TrackEditUnknown]) : string.Empty;

    /// <summary>Gets the line that says who set the identity (a person or the CV).</summary>
    public string InfoSourceText => _snap.Selected is { } d ? Text.Format(Strings.TrackEditInfoSource, SourceName(d.Track.IdentitySource)) : string.Empty;

    /// <summary>Gets the line that says whether the track needs review.</summary>
    public string InfoReviewText => _snap.Selected is { } d ? Text.Format(Strings.TrackEditInfoReview, Text[d.Track.NeedsReview ? Strings.TrackEditYes : Strings.TrackEditNo]) : string.Empty;

    /// <summary>Gets the line about the second track of a merge.</summary>
    public string SecondText => _snap.SecondLabel is { } label ? Text.Format(Strings.TrackEditSecondSet, label) : Text[Strings.TrackEditSecondNone];

    /// <summary>Gets whether a second track is marked.</summary>
    public bool HasSecond => _map.SecondTrackId is not null;

    /// <summary>Gets whether the selected track can be given a role, a team or a shirt number (it exists and is not deleted).</summary>
    public bool CanEditIdentity => !HasPendingWork && _snap.Selected is { Track.IsDeleted: false };

    /// <summary>Gets or sets the role shown for the selected track; choosing another one sets it.</summary>
    public TrackEditChoice? SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (ReferenceEquals(_selectedRole, value) || value is null)
            {
                return;
            }

            _selectedRole = value;
            OnPropertyChanged();
            if (!_syncing)
            {
                _ = ApplyIdentityAsync(role: value.Role is { } chosen ? Known.Of(chosen) : Known.Unknown<TrackRole>(UnknownReason.NotTagged), team: null);
            }
        }
    }

    /// <summary>Gets or sets the team shown for the selected track; choosing another one sets it.</summary>
    public TrackEditChoice? SelectedTeam
    {
        get => _selectedTeam;
        set
        {
            if (ReferenceEquals(_selectedTeam, value) || value is null)
            {
                return;
            }

            _selectedTeam = value;
            OnPropertyChanged();
            if (!_syncing)
            {
                _ = ApplyIdentityAsync(role: null, team: value.TeamId is { } id ? Known.Of(id) : Known.Unknown<Guid>(UnknownReason.NotTagged));
            }
        }
    }

    /// <summary>Gets or sets the shirt number typed.</summary>
    public string ShirtText
    {
        get => _shirtText;
        set
        {
            if (SetProperty(ref _shirtText, value ?? string.Empty))
            {
                ApplyShirtCommand.RaiseCanExecuteChanged();
            }
        }
    }

    // ---------------------------------------------------------------- state of the commands

    /// <summary>Gets whether two different tracks are chosen and nothing else is running.</summary>
    public bool CanMerge => !HasPendingWork && _map.SelectedTrackId is { } a && _map.SecondTrackId is { } b && a != b;

    /// <summary>Gets whether a track is selected, a frame is shown and nothing else is running.</summary>
    public bool CanSplit => !HasPendingWork && HasSelection && _snap.Selected is { Track.IsDeleted: false } && _presentedFrame() >= 0;

    /// <summary>Gets whether the selected track can be deleted.</summary>
    public bool CanDelete => !HasPendingWork && _snap.Selected is { Track.IsDeleted: false };

    /// <summary>Gets whether a track edit can be undone.</summary>
    public bool CanUndo => !HasPendingWork && _snap.CanUndo;

    /// <summary>Gets whether an undone track edit can be redone.</summary>
    public bool CanRedo => !HasPendingWork && _snap.CanRedo;

    /// <summary>Gets whether the selected track can be marked as the second track.</summary>
    public bool CanPickSecond => HasSelection && _map.SelectedTrackId != _map.SecondTrackId;

    /// <summary>Gets whether the shirt number can be looked up.</summary>
    public bool CanApplyShirt => CanEditIdentity && !string.IsNullOrWhiteSpace(_shirtText);

    /// <summary>Gets the text for what was just done (or not found); empty when there is none.</summary>
    public string NoticeText => _notice?.Invoke() ?? string.Empty;

    /// <summary>Gets whether there is a notice.</summary>
    public bool HasNotice => _notice is not null;

    /// <summary>Gets the error text; empty when there is none.</summary>
    public string ErrorText => _error?.Invoke() ?? string.Empty;

    /// <summary>Gets whether the last command was refused or failed.</summary>
    public bool HasError => _error is not null;

    /// <summary>Gets the hint about undo and pinning.</summary>
    public string KeysHintText => Text[Strings.TrackEditKeysHint];

    // ---------------------------------------------------------------- life cycle

    /// <summary>
    /// Reads what the panels show (the selected track, the entries to review, the colour groups, whether undo and redo are possible) off the UI thread and shows it. Call it when the page is entered, when the
    /// video or the project changes and after a CV import. Never throws.
    /// </summary>
    /// <returns>A task that ends when the panels show the new state.</returns>
    public async Task RefreshAsync()
    {
        if (_disposed || _shuttingDown)
        {
            return;
        }

        var store = _store();
        var video = _video();
        var selected = _map.SelectedTrackId;
        var second = _map.SecondTrackId;
        var serial = Interlocked.Increment(ref _snapshotSerial);
        Snapshot snapshot;
        if (store is null)
        {
            snapshot = Snapshot.Empty;
        }
        else
        {
            try
            {
                snapshot = await Task.Run(() => ReadSnapshot(store, video, selected, second)).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Debug.WriteLine("TrackEditViewModel snapshot failed: " + error.Message);
                return;
            }
        }

        if (_disposed || _shuttingDown || serial != Interlocked.Read(ref _snapshotSerial))
        {
            return;
        }

        ApplySnapshot(snapshot);
    }

    /// <summary>The frame on screen changed (Split uses it).</summary>
    public void NotifyFrameChanged() => SplitCommand.RaiseCanExecuteChanged();

    /// <summary>Waits (at most 10 s) for the command that is running, which is always finished whole (a command is one transaction), and refuses new ones. Never throws.</summary>
    /// <returns>A task that ends when no command is running or the wait ran out.</returns>
    public async Task PrepareForShutdownAsync()
    {
        _shuttingDown = true;
        try
        {
            await Task.WhenAny(_current, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Debug.WriteLine("TrackEditViewModel shutdown wait error: " + error.Message);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shuttingDown = true;
        _map.PropertyChanged -= OnMapChanged;

        // No wait here: Dispose runs on the UI thread. A command that already started is one transaction; closing waits for it in PrepareForShutdownAsync before the project closes.
    }

    /// <inheritdoc/>
    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        if (_disposed)
        {
            return; // the subscription of a LocalizedObject is never removed: a disposed editor must not touch its (possibly still bound) lists
        }

        foreach (var choice in _roleChoices.Concat(TeamChoices.ToArray()).Concat(GroupTeamChoices.ToArray()))
        {
            choice.RaiseLabel();
        }

        RaiseReviewTexts();
    }

    // ---------------------------------------------------------------- selection

    /// <summary>
    /// A click on the video (T18b): the track whose box holds the point (source pixels of the frame) is selected; with <paramref name="second"/> it becomes the second track of a merge instead. When boxes overlap,
    /// the smallest one wins (a person standing in front of another); a click on no box selects nothing and clears the choice.
    /// </summary>
    /// <param name="overlay">The boxes and dots of the frame on screen.</param>
    /// <param name="x">Horizontal place in source pixels.</param>
    /// <param name="y">Vertical place in source pixels.</param>
    /// <param name="second">True for a Ctrl+click.</param>
    public void SelectAtSource(FrameOverlay? overlay, double x, double y, bool second)
    {
        Guid? hit = null;
        if (overlay is not null)
        {
            var best = double.MaxValue;
            var count = Math.Min(overlay.Boxes.Count, overlay.Dots.Count);
            for (var i = 0; i < count; i++)
            {
                var box = overlay.Boxes[i];
                if (x < box.X || x > box.X + box.Width || y < box.Y || y > box.Y + box.Height)
                {
                    continue;
                }

                var area = box.Width * box.Height;
                if (area < best)
                {
                    best = area;
                    hit = overlay.Dots[i].TrackId; // Boxes and Dots are made from the same points in the same order (TrackOverlayCache)
                }
            }
        }

        if (second)
        {
            _map.SelectSecond(hit);
        }
        else
        {
            _map.SelectTrack(hit);
        }
    }

    private void PickSecond()
    {
        if (_map.SelectedTrackId is { } id)
        {
            _map.SelectSecond(id);
        }
    }

    private void OnMapChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The map raises "everything changed" for every frame it shows: only a real change of the selection matters here.
        var selected = _map.SelectedTrackId;
        var second = _map.SecondTrackId;
        if (selected == _lastSelected && second == _lastSecond)
        {
            return;
        }

        _lastSelected = selected;
        _lastSecond = second;
        _notice = null;
        _error = null;
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasNoSelection));
        OnPropertyChanged(nameof(HasSecond));
        OnPropertyChanged(nameof(NoticeText));
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
        RaiseCommands();
        _ = RefreshAsync();
    }

    // ---------------------------------------------------------------- commands

    private async Task MergeAsync()
    {
        if (_map.SelectedTrackId is not { } first || _map.SecondTrackId is not { } second)
        {
            return;
        }

        if (first == second)
        {
            ShowError(() => Text[Strings.TrackEditErrSameTrack]);
            return;
        }

        await RunEditAsync(store =>
        {
            // The track with MORE points stays (fewer rows move, and it is the one the person was mostly looking at); on a tie the earlier one stays, then the one that was selected first.
            var spanFirst = store.GetTrackSpan(first);
            var spanSecond = store.GetTrackSpan(second);
            var (keep, absorb) = KeepSecond(spanFirst, spanSecond) ? (second, first) : (first, second);
            TrackEditResult result;
            try
            {
                result = store.MergeTracks(new MergeTracksCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, keep, absorb));
            }
            catch (StorageException refused) when (refused.Code == StorageErrorCodes.TrackOverlap)
            {
                // The page says which frames the two tracks share, in the language of the page (the store's message is English).
                var overlap = store.GetTrackOverlap(keep, absorb);
                throw new EditRefusedException(() => Text.Format(Strings.TrackEditErrOverlap, overlap is { } span
                    ? Text.Format(Strings.TrackEditErrOverlapFrames, span.Start.ToString(CultureInfo.InvariantCulture), span.End.ToString(CultureInfo.InvariantCulture))
                    : string.Empty));
            }

            var label = LabelOf(store.GetTrack(keep), keep);
            return new EditOutcome(() => Text.Format(Strings.TrackEditDoneMerge, result.PointsMoved.ToString(CultureInfo.InvariantCulture), label), keep, ClearSecond: true);
        }).ConfigureAwait(true);
    }

    /// <summary>True when the second track is the one to keep: it has more points, or as many and starts earlier.</summary>
    private static bool KeepSecond(TrackSpanInfo? first, TrackSpanInfo? second)
    {
        if (second is not { } b)
        {
            return false;
        }

        if (first is not { } a)
        {
            return true;
        }

        return b.Count != a.Count ? b.Count > a.Count : b.Start < a.Start;
    }

    private async Task SplitAsync()
    {
        if (_map.SelectedTrackId is not { } id)
        {
            return;
        }

        var frame = _presentedFrame();
        if (frame < 0)
        {
            ShowError(() => Text[Strings.TrackEditErrNoFrame]);
            return;
        }

        await RunEditAsync(store =>
        {
            var newId = Guid.NewGuid();
            var result = store.SplitTrack(new SplitTrackCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, id, frame, newId));
            var label = LabelOf(store.GetTrack(newId), newId);
            return new EditOutcome(() => Text.Format(Strings.TrackEditDoneSplit, result.PointsMoved.ToString(CultureInfo.InvariantCulture), label), null, ClearSecond: false);
        }).ConfigureAwait(true);
    }

    private async Task DeleteAsync()
    {
        if (_map.SelectedTrackId is not { } id)
        {
            return;
        }

        await RunEditAsync(store =>
        {
            var label = LabelOf(store.GetTrack(id), id);
            store.DeleteTrack(new DeleteTrackCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, id));
            return new EditOutcome(() => Text.Format(Strings.TrackEditDoneDelete, label), ClearSelection: true, ClearSecondIf: id);
        }).ConfigureAwait(true);
    }

    private async Task UndoRedoAsync(bool undo)
    {
        await RunEditAsync(store =>
        {
            if (undo)
            {
                store.UndoTrackEdit(Guid.NewGuid(), Actor);
            }
            else
            {
                store.RedoTrackEdit(Guid.NewGuid(), Actor);
            }

            return new EditOutcome(() => Text[undo ? Strings.TrackEditDoneUndo : Strings.TrackEditDoneRedo], null, ClearSecond: false);
        }).ConfigureAwait(true);
    }

    /// <summary>Undoes the last track edit (the Ctrl+Z of the Review page); does nothing when there is nothing to undo or a command is running.</summary>
    /// <returns>A task that ends when the undo (if any) was shown.</returns>
    public Task UndoAsync() => CanUndo ? UndoRedoAsync(undo: true) : Task.CompletedTask;

    /// <summary>Redoes the last undone track edit (the Ctrl+Y of the Review page); does nothing when there is nothing to redo or a command is running.</summary>
    /// <returns>A task that ends when the redo (if any) was shown.</returns>
    public Task RedoAsync() => CanRedo ? UndoRedoAsync(undo: false) : Task.CompletedTask;

    private async Task ApplyIdentityAsync(Known<TrackRole>? role, Known<Guid>? team)
    {
        if (_map.SelectedTrackId is not { } id)
        {
            return;
        }

        await RunEditAsync(store =>
        {
            var track = store.GetTrack(id) ?? throw new StorageException(StorageErrorCodes.NotFound, "No track with that id.");
            var newRole = role ?? track.Role;
            var newTeam = team ?? track.TeamId;
            // A player belongs to one team: when the team changes, the player is no longer right (it is UNKNOWN again, never guessed).
            var newPlayer = track.PlayerId;
            if (team is not null && newPlayer.TryGetValue(out var playerId) && !(newTeam.TryGetValue(out var teamId) && store.ListPlayers(teamId).Any(p => p.Id == playerId)))
            {
                newPlayer = Known.Unknown<Guid>(UnknownReason.NotTagged);
            }

            store.EditTrackIdentity(new EditTrackIdentityCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, id, newRole, newTeam, newPlayer));
            var label = LabelOf(track, id);
            return new EditOutcome(() => Text.Format(Strings.TrackEditDoneIdentity, label), null, ClearSecond: false);
        }).ConfigureAwait(true);
    }

    private async Task ApplyShirtAsync()
    {
        if (_map.SelectedTrackId is not { } id)
        {
            return;
        }

        if (!int.TryParse(_shirtText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 0 or > 999)
        {
            ShowError(() => Text[Strings.TrackEditShirtInvalid]);
            return;
        }

        await RunEditAsync(store =>
        {
            var found = store.ResolveShirtNumber(id, number);
            switch (found.Status)
            {
                case ShirtNumberLookupStatus.TeamUnknown:
                    return new EditOutcome(() => Text[Strings.TrackEditShirtTeamUnknown], null, ClearSecond: false, IsNotice: true);
                case ShirtNumberLookupStatus.NotFound:
                    return new EditOutcome(() => Text.Format(Strings.TrackEditShirtNotFound, number.ToString(CultureInfo.InvariantCulture)), null, ClearSecond: false, IsNotice: true);
                case ShirtNumberLookupStatus.Ambiguous:
                    return new EditOutcome(() => Text.Format(Strings.TrackEditShirtAmbiguous, number.ToString(CultureInfo.InvariantCulture)), null, ClearSecond: false, IsNotice: true);
            }

            var track = store.GetTrack(id) ?? throw new StorageException(StorageErrorCodes.NotFound, "No track with that id.");
            var team = track.TeamId; // known: ResolveShirtNumber says TeamUnknown otherwise
            var player = Known.Of(found.PlayerId!.Value);
            store.EditTrackIdentity(new EditTrackIdentityCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, id, track.Role, team, player));
            var name = store.ListPlayers(found.TeamId!.Value).FirstOrDefault(p => p.Id == found.PlayerId)?.DisplayName ?? number.ToString(CultureInfo.InvariantCulture);
            var label = LabelOf(track, id);
            return new EditOutcome(() => Text.Format(Strings.TrackEditDonePlayer, name, label), null, ClearSecond: false);
        }).ConfigureAwait(true);
    }

    /// <summary>What a command did, for the page: the notice, and what to select afterwards.</summary>
    private sealed record EditOutcome(Func<string> Notice, Guid? Select = null, bool ClearSecond = false, bool ClearSelection = false, Guid? ClearSecondIf = null, bool IsNotice = false);

    /// <summary>
    /// Runs one command of the project store off the UI thread (one at a time), then makes the page current: the cached frames are dropped, the pitch positions are worked out again and the shown frame is read
    /// again. A refusal (<see cref="StorageException"/>) is shown as an error and changes nothing; the panels then show the track as it really is.
    /// </summary>
    private async Task RunEditAsync(Func<ProjectStore, EditOutcome> work)
    {
        if (_shuttingDown || _disposed)
        {
            return;
        }

        var store = _store();
        if (store is null)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return;
        }

        RaiseBusyChanged();
        var tcs = new TaskCompletionSource();
        _current = tcs.Task;
        try
        {
            EditOutcome? outcome = null;
            Exception? failure = null;
            try
            {
                outcome = await Task.Run(() => work(store)).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                failure = error;
            }

            if (failure is not null)
            {
                ShowError(ErrorTextFor(failure));
            }
            else if (outcome is not null)
            {
                if (!outcome.IsNotice)
                {
                    // Change the selection first: a new selection clears the old notice, and the notice of this command must stay.
                    if (outcome.Select is { } select)
                    {
                        _map.SelectTrack(select);
                    }

                    if (outcome.ClearSelection)
                    {
                        _map.SelectTrack(null);
                    }

                    if (outcome.ClearSecond || (outcome.ClearSecondIf is { } second && _map.SecondTrackId == second))
                    {
                        _map.SelectSecond(null);
                    }
                }

                ShowNotice(outcome.Notice);
                if (!outcome.IsNotice && !_shuttingDown && !_disposed)
                {
                    await _afterEdit().ConfigureAwait(true);
                }
            }
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
            tcs.TrySetResult();
            RaiseBusyChanged();
        }

        await RefreshAsync().ConfigureAwait(true);
    }

    private void ShowNotice(Func<string> text)
    {
        _notice = text;
        _error = null;
        RaiseFeedback();
    }

    private void ShowError(Func<string> text)
    {
        _error = text;
        _notice = null;
        RaiseFeedback();
    }

    /// <summary>A refusal the page worded itself (it knows more than the store's code does, for example the frames two tracks share): carries the text, never shown raw from the store.</summary>
    private sealed class EditRefusedException(Func<string> text) : Exception("track edit refused")
    {
        public Func<string> Text { get; } = text;
    }

    /// <summary>
    /// The text for a refusal or failure of a command, in the language of the moment it is read. It is made from the store's error CODE only: the store's own message is English technical text for logs and is never shown.
    /// </summary>
    /// <param name="error">What the command threw.</param>
    /// <returns>The text.</returns>
    internal Func<string> ErrorTextFor(Exception error)
    {
        if (error is EditRefusedException refused)
        {
            return refused.Text;
        }

        if (error is not StorageException storage)
        {
            Debug.WriteLine("TrackEditViewModel command failed: " + error);
            var name = error.GetType().Name;
            return () => Text.Format(Strings.TrackEditErrGeneric, name);
        }

        Debug.WriteLine("TrackEditViewModel command refused: " + storage.Message);
        var code = storage.Code;
        return code switch
        {
            StorageErrorCodes.TrackOverlap => () => Text.Format(Strings.TrackEditErrOverlap, string.Empty).TrimEnd(),
            StorageErrorCodes.TrackIdentityConflict => () => Text[Strings.TrackEditErrConflict],
            StorageErrorCodes.TrackDeleted => () => Text[Strings.TrackEditErrDeleted],
            StorageErrorCodes.TrackSplitRange => () => Text[Strings.TrackEditErrSplitRange],
            StorageErrorCodes.TrackVideoMismatch => () => Text[Strings.TrackEditErrVideo],
            StorageErrorCodes.TrackMergeSame => () => Text[Strings.TrackEditErrSameTrack],
            StorageErrorCodes.TrackPlayerNeedsTeam => () => Text[Strings.TrackEditErrPlayerNeedsTeam],
            StorageErrorCodes.TrackPlayerTeamMismatch => () => Text[Strings.TrackEditErrPlayerTeam],
            StorageErrorCodes.TrackNotFlagged => () => Text[Strings.TrackEditErrNotFlagged],
            StorageErrorCodes.TrackNewIdInUse => () => Text[Strings.TrackEditErrNewIdInUse],
            StorageErrorCodes.GroupsSameTeam => () => Text[Strings.TrackEditGroupsSame],
            StorageErrorCodes.ProposalHumanPoints => () => Text[Strings.TrackEditErrProposalHumanPoints],
            StorageErrorCodes.NotFound => () => Text[Strings.TrackEditErrNotFound],
            StorageErrorCodes.ProposalNotFound => () => Text[Strings.TrackEditErrProposal],
            StorageErrorCodes.UndoConflict => () => Text[Strings.TrackEditErrUndoConflict],
            StorageErrorCodes.NothingToUndo => () => Text[Strings.TrackEditErrNothing],
            _ => () => Text.Format(Strings.TrackEditErrGeneric, code),
        };
    }

    private void RaiseBusyChanged()
    {
        OnPropertyChanged(nameof(HasPendingWork));
        OnPropertyChanged(nameof(CanEditIdentity));
        OnPropertyChanged(nameof(CanMerge));
        OnPropertyChanged(nameof(CanSplit));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        RaiseCommands();
    }

    private void RaiseFeedback()
    {
        OnPropertyChanged(nameof(NoticeText));
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
    }

    private void RaiseCommands()
    {
        MergeCommand.RaiseCanExecuteChanged();
        SplitCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
        PickSecondCommand.RaiseCanExecuteChanged();
        ClearSecondCommand.RaiseCanExecuteChanged();
        ApplyShirtCommand.RaiseCanExecuteChanged();
        RaiseGroupCommands();
    }

    // ---------------------------------------------------------------- reading the project

    /// <summary>The facts of one track, read in the background.</summary>
    private sealed record TrackDetails(Track Track, TrackSpanInfo? Span, string? TeamName, string? PlayerName, string Label);

    /// <summary>Everything the panels show, read in one pass off the UI thread.</summary>
    private sealed record Snapshot(
        TrackDetails? Selected,
        string? SecondLabel,
        ReviewMatchContext? Match,
        IReadOnlyList<ReviewEntry> Entries,
        GroupsData? Groups,
        bool CanUndo,
        bool CanRedo)
    {
        public static Snapshot Empty { get; } = new(null, null, null, [], null, false, false);
    }

    private static Snapshot ReadSnapshot(ProjectStore store, VideoId? video, Guid? selected, Guid? second)
    {
        var match = ReviewTracksConfigFactory.ReadMatchContext(store);
        TrackDetails? details = null;
        if (selected is { } id && store.GetTrack(id) is { } track)
        {
            string? teamName = track.TeamId.TryGetValue(out var teamId) ? TeamName(store, match, teamId) : null;
            string? playerName = null;
            if (track.PlayerId.TryGetValue(out var playerId) && track.TeamId.TryGetValue(out var playerTeam))
            {
                var player = store.ListPlayers(playerTeam).FirstOrDefault(p => p.Id == playerId);
                playerName = player is null ? null : player.ShirtNumber.TryGetValue(out var shirt) ? $"{shirt.ToString(CultureInfo.InvariantCulture)} {player.DisplayName}" : player.DisplayName;
            }

            details = new TrackDetails(track, store.GetTrackSpan(id), teamName, playerName, LabelOf(track, id));
        }

        string? secondLabel = second is { } sid ? LabelOf(store.GetTrack(sid), sid) : null;
        var entries = video is { } v ? ReadReviewEntries(store, v) : [];
        var groups = video is { } gv ? ReadGroups(store, gv, match) : null;
        return new Snapshot(details, secondLabel, match, entries, groups, store.CanUndoTrackEdit(), store.CanRedoTrackEdit());
    }

    private static string? TeamName(ProjectStore store, ReviewMatchContext match, Guid teamId)
    {
        if (match.HomeTeam is { } home && home.Id == teamId)
        {
            return home.ShortName;
        }

        if (match.AwayTeam is { } away && away.Id == teamId)
        {
            return away.ShortName;
        }

        return store.GetTeam(teamId)?.ShortName;
    }

    private void ApplySnapshot(Snapshot snapshot)
    {
        _snap = snapshot;
        RebuildTeamChoices();
        SyncChoices();
        RebuildReviewRows();
        ApplyGroups(snapshot.Groups, snapshot.Match);
        OnPropertyChanged(nameof(HasInfo));
        OnPropertyChanged(nameof(InfoIdText));
        OnPropertyChanged(nameof(InfoSpanText));
        OnPropertyChanged(nameof(InfoRoleText));
        OnPropertyChanged(nameof(InfoTeamText));
        OnPropertyChanged(nameof(InfoPlayerText));
        OnPropertyChanged(nameof(InfoSourceText));
        OnPropertyChanged(nameof(InfoReviewText));
        OnPropertyChanged(nameof(SecondText));
        OnPropertyChanged(nameof(CanEditIdentity));
        OnPropertyChanged(nameof(CanMerge));
        OnPropertyChanged(nameof(CanSplit));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(CanPickSecond));
        OnPropertyChanged(nameof(CanApplyShirt));
        RaiseCommands();
    }

    private void RebuildTeamChoices()
    {
        var choices = new List<TrackEditChoice> { _teamNotSet };
        if (_snap.Match is { HasConfiguredMatch: true, HomeTeam: { } home, AwayTeam: { } away })
        {
            choices.Add(new TrackEditChoice(null, home.Id, () => Text.Format(Strings.TrackEditTeamHome, home.ShortName)));
            choices.Add(new TrackEditChoice(null, away.Id, () => Text.Format(Strings.TrackEditTeamAway, away.ShortName)));
        }

        TeamChoices = choices;
        OnPropertyChanged(nameof(TeamChoices));
    }

    /// <summary>Puts the role and team combo boxes on what the selected track really has (without setting anything).</summary>
    private void SyncChoices()
    {
        _syncing = true;
        try
        {
            var track = _snap.Selected?.Track;
            _selectedRole = track is not null && track.Role.TryGetValue(out var role) ? _roleChoices.First(c => c.Role == role) : _roleNotSet;
            _selectedTeam = track is not null && track.TeamId.TryGetValue(out var team) ? TeamChoices.FirstOrDefault(c => c.TeamId == team) : _teamNotSet;
            OnPropertyChanged(nameof(SelectedRole));
            OnPropertyChanged(nameof(SelectedTeam));
        }
        finally
        {
            _syncing = false;
        }
    }

    private string RoleName(Known<TrackRole> role) => !role.TryGetValue(out var r)
        ? Text[Strings.TrackEditUnknown]
        : r switch
        {
            TrackRole.Player => Text[Strings.TrackEditRolePlayer],
            TrackRole.Goalkeeper => Text[Strings.TrackEditRoleGoalkeeper],
            TrackRole.Referee => Text[Strings.TrackEditRoleReferee],
            _ => Text[Strings.TrackEditRoleOther],
        };

    private string SourceName(Source source) => source switch
    {
        Source.Human => Text[Strings.TrackEditSourceHuman],
        Source.Cv => Text[Strings.TrackEditSourceCv],
        Source.Interpolated => Text[Strings.TrackEditSourceInterpolated],
        Source.Inferred => Text[Strings.TrackEditSourceInferred],
        _ => Text[Strings.TrackEditSourceImported],
    };

    /// <summary>The short name of a track: <c>#12</c> for a CV track (the number the video shows), <c>new-ab12</c> for a track a person made by a split.</summary>
    internal static string LabelOf(Track? track, Guid id) =>
        track?.CvTrackId is { } cv ? "#" + cv.ToString(CultureInfo.InvariantCulture) : "new-" + id.ToString("N")[..4];
}

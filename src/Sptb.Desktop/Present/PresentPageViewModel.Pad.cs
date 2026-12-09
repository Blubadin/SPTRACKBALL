using Sptb.Desktop.Project;
using Sptb.Desktop.Resources;
using Sptb.Input;
using Sptb.Storage;

namespace Sptb.Desktop.Present;

/// <summary>
/// The gamepad on the Present page (T34, F-34): play or pause, the clip before or after, scrub with the left stick, pick a clip up or down with the cross and add the picked clip to the
/// playlist. It is the <see cref="CommandLayer.Present"/> layer of the command table and has no tag command: this page never creates or edits an event, and (F-32) has no Undo.
/// </summary>
public sealed partial class PresentPageViewModel
{
    private readonly PadScrubber _padScrubber = new();
    private ClipRowViewModel? _selectedClip;
    private int? _padScrubOwner;

    /// <summary>Gets or sets the clip that is picked (the cross of the gamepad moves it; "add" and "play" use it). Kept across a reload of the list when the event is still in it.</summary>
    public ClipRowViewModel? SelectedClip
    {
        get => _selectedClip;
        set
        {
            if (_applying) return; // the list is being rebuilt: Apply puts the pick back
            SetProperty(ref _selectedClip, value);
        }
    }

    /// <summary>Runs one thing the gamepad asked for in the Present layer. Called on the UI thread.</summary>
    internal void HandlePadResult(PadDispatchResult result) => HandlePadResult(0, result);

    /// <summary>Runs one thing controller <paramref name="lane"/> (0 or 1) asked for in the Present layer.</summary>
    internal void HandlePadResult(int lane, PadDispatchResult result)
    {
        if (_disposed) return;
        switch (result.Kind)
        {
            case PadDispatchKind.Ended:
                if (_padScrubOwner == lane) // only the pad that scrubs can end the scrub: the other pad's let-go changes nothing
                {
                    _padScrubber.Reset();
                    _padScrubOwner = null;
                }

                return;
            case PadDispatchKind.Analog:
                ApplyPadScrub(lane, result);
                return;
            case not (PadDispatchKind.Fired or PadDispatchKind.Repeated):
                return;
        }

        switch (result.Command.Id)
        {
            case "present.select.up": MovePick(-1); break;
            case "present.select.down": MovePick(1); break;
            case "present.play.toggle": PadPlayOrPause(); break;
            case "present.clip.prev": SkipClip(-1); break;
            case "present.clip.next": SkipClip(1); break;
            case "present.add": _ = AddPickedClipAsync(); break;
        }
    }

    private void ApplyPadScrub(int lane, PadDispatchResult result)
    {
        if (IsExporting) return;
        if (_padScrubOwner is { } owner && owner != lane) return; // one pad scrubs at a time (the one that began)
        _padScrubOwner = lane;
        if (_video.Info is not { } info) return;
        var fps = info.FrameRateNumerator / (double)info.FrameRateDenominator;
        var signed = result.Command.Id == "present.scrub.back" ? -result.Pressure : result.Pressure;
        var frames = _padScrubber.Advance(signed, result.TimestampMs, fps);
        if (frames != 0) _ = _video.StepAsync(frames);
    }

    private void MovePick(int delta)
    {
        if (Clips.Count == 0 || IsExporting) return;
        var index = _selectedClip is null ? (delta > 0 ? -1 : Clips.Count) : Clips.IndexOf(_selectedClip);
        SelectedClip = Clips[Math.Clamp(index + delta, 0, Clips.Count - 1)];
    }

    private void PadPlayOrPause()
    {
        if (NeedsProject || IsExporting) return;
        if (_steps is not null)
        {
            _video.TogglePlay();
            return;
        }

        if (_selectedClip is null)
        {
            ShowPlaybackText(Strings.PresentPadNothingSelected);
        }
        else if (_selectedClip.PreviewCommand.CanExecute(null))
        {
            _selectedClip.PreviewCommand.Execute(null);
        }
        else
        {
            ShowPlaybackText(Strings.PresentPlayNothing);
        }
    }

    /// <summary>Plays the clip before (-1) or after (1) the one that plays now; after the last one the run finishes, before the first one it starts that clip again.</summary>
    private void SkipClip(int delta)
    {
        if (_steps is null || IsExporting) return;
        _stepArmed = false;
        _video.Pause();
        _stepIndex = Math.Max(-1, _stepIndex + delta - 1); // AdvanceAsync steps forward by one first
        _ = AdvanceAsync();
    }

    private async Task AddPickedClipAsync()
    {
        if (NeedsProject || IsExporting) return;
        if (_selectedClip is not { } clip)
        {
            ShowPlaybackText(Strings.PresentPadNothingSelected);
            return;
        }

        if (_selectedPlaylist is not { } playlist)
        {
            _playlistError = () => Text[Strings.PresentPadNoPlaylist];
            OnPropertyChanged(nameof(PlaylistErrorText));
            return;
        }

        var eventId = clip.Event.Id;
        if (await RunAsync(store =>
            {
                store.AddPlaylistItems(new AddPlaylistItemsCommand(Guid.NewGuid(), Guid.NewGuid(), ProjectViewModel.Actor, playlist.Id, [eventId]));
                return playlist.Id;
            }).ConfigureAwait(true))
        {
            ClearPlaylistError();
        }
    }

    private void ShowPlaybackText(string key)
    {
        _playbackText = () => Text[key];
        OnPropertyChanged(nameof(PlaybackText));
    }
}

using System.Collections.ObjectModel;
using System.Globalization;
using Sptb.Desktop.Mvvm;
using Sptb.Desktop.Resources;
using Sptb.Domain;
using Sptb.Storage;

namespace Sptb.Desktop.Pages;

/// <summary>One row of the "needs review" list (T18b): a track flagged for review, or a proposal to move a person's edit to a track of a newer CV run.</summary>
public sealed class TrackReviewItem : ObservableObject
{
    internal TrackReviewItem(int index, bool isProposal, Func<string> text, Guid trackId, long jumpFrame, RelayCommand jump, RelayCommand primary, RelayCommand? secondary)
    {
        Index = index;
        IsProposal = isProposal;
        _text = text;
        TrackId = trackId;
        JumpFrame = jumpFrame;
        JumpCommand = jump;
        if (isProposal)
        {
            AcceptCommand = primary;
            RejectCommand = secondary;
        }
        else
        {
            DismissCommand = primary;
        }
    }

    private readonly Func<string> _text;

    /// <summary>Gets the position in the list (0-based; the AutomationIds are built from it).</summary>
    public int Index { get; }

    /// <summary>Gets whether the row is a proposal (accept or reject) and not a flagged track (mark as checked).</summary>
    public bool IsProposal { get; }

    /// <summary>Gets whether the row is a flagged track.</summary>
    public bool IsFlag => !IsProposal;

    /// <summary>Gets what the row says, in the language of the moment it is read.</summary>
    public string Text => _text();

    /// <summary>Tells the list the text changed (the language was switched). The rows are not rebuilt, so the bound collection is never changed from the thread that switched the language.</summary>
    internal void RaiseText() => OnPropertyChanged(nameof(Text));

    /// <summary>Gets the track the row is about (selected when the row is used).</summary>
    public Guid TrackId { get; }

    /// <summary>Gets the frame "go to frame" shows.</summary>
    public long JumpFrame { get; }

    /// <summary>Gets the go to frame command.</summary>
    public RelayCommand JumpCommand { get; }

    /// <summary>Gets the mark as checked command (flagged tracks).</summary>
    public RelayCommand? DismissCommand { get; }

    /// <summary>Gets the accept command (proposals).</summary>
    public RelayCommand? AcceptCommand { get; }

    /// <summary>Gets the reject command (proposals).</summary>
    public RelayCommand? RejectCommand { get; }

    /// <summary>Gets the AutomationId of the row's text.</summary>
    public string TextId => Shell.AutomationIds.ReviewEditRow(Index, Shell.AutomationIds.ReviewRowPartText);

    /// <summary>Gets the AutomationId of the go to frame button.</summary>
    public string JumpId => Shell.AutomationIds.ReviewEditRow(Index, Shell.AutomationIds.ReviewRowPartJump);

    /// <summary>Gets the AutomationId of the mark as checked button.</summary>
    public string DismissId => Shell.AutomationIds.ReviewEditRow(Index, Shell.AutomationIds.ReviewRowPartDismiss);

    /// <summary>Gets the AutomationId of the accept button.</summary>
    public string AcceptId => Shell.AutomationIds.ReviewEditRow(Index, Shell.AutomationIds.ReviewRowPartAccept);

    /// <summary>Gets the AutomationId of the reject button.</summary>
    public string RejectId => Shell.AutomationIds.ReviewEditRow(Index, Shell.AutomationIds.ReviewRowPartReject);

    internal void RaiseCanExecute()
    {
        JumpCommand.RaiseCanExecuteChanged();
        DismissCommand?.RaiseCanExecuteChanged();
        AcceptCommand?.RaiseCanExecuteChanged();
        RejectCommand?.RaiseCanExecuteChanged();
    }
}

public sealed partial class TrackEditViewModel
{
    /// <summary>The most rows the list shows (the rest are counted in the heading).</summary>
    private const int MaxReviewRows = 200;

    private enum ReviewKind
    {
        Flagged,
        FlaggedDeleted,
        Proposal,
        ProposalDeleted,
    }

    /// <summary>One thing that needs a person's look, read in the background.</summary>
    private sealed record ReviewEntry(ReviewKind Kind, Guid TrackId, Guid NewTrackId, string Label, string OtherLabel, long? First, long? Last, long JumpFrame, double MeanIou, long OverlapFrames);

    private int _reviewTotal;

    /// <summary>Gets the rows of the "needs review" list.</summary>
    public ObservableCollection<TrackReviewItem> ReviewItems { get; } = [];

    /// <summary>Gets whether the list has rows.</summary>
    public bool HasReviewItems => ReviewItems.Count > 0;

    /// <summary>Gets whether the list is empty.</summary>
    public bool HasNoReviewItems => ReviewItems.Count == 0;

    /// <summary>Gets the text shown when nothing needs review.</summary>
    public string ReviewEmptyText => Text[Strings.TrackEditReviewEmpty];

    /// <summary>Gets how many entries wait for a look.</summary>
    public string ReviewCountText => Text.Format(Strings.TrackEditReviewCount, _reviewTotal.ToString(CultureInfo.InvariantCulture));

    private static List<ReviewEntry> ReadReviewEntries(ProjectStore store, VideoId video)
    {
        var all = store.ListTracks(video, includeDeleted: true).ToDictionary(t => t.Id);
        var entries = new List<ReviewEntry>();
        foreach (var track in all.Values.Where(t => t.NeedsReview).OrderBy(t => t.CvTrackId ?? long.MaxValue).ThenBy(t => t.Id))
        {
            var span = store.GetTrackSpan(track.Id);
            entries.Add(new ReviewEntry(track.IsDeleted ? ReviewKind.FlaggedDeleted : ReviewKind.Flagged, track.Id, Guid.Empty, LabelOf(track, track.Id), string.Empty, span?.Start, span?.End, span?.Start ?? 0, 0, 0));
        }

        foreach (var proposal in store.ListAllIdentityProposals(video))
        {
            if (!all.TryGetValue(proposal.PinnedTrackId, out var pinned) || !all.TryGetValue(proposal.NewTrackId, out var created))
            {
                continue;
            }

            var span = store.GetTrackSpan(created.Id);
            entries.Add(new ReviewEntry(pinned.IsDeleted ? ReviewKind.ProposalDeleted : ReviewKind.Proposal, pinned.Id, created.Id, LabelOf(pinned, pinned.Id), LabelOf(created, created.Id),
                span?.Start, span?.End, span?.Start ?? 0, proposal.MeanIoU, proposal.OverlapFrames));
        }

        return entries;
    }

    /// <summary>
    /// The language was switched (on any thread: tests do it from a pool thread): the rows say their new text through property changes, which WPF marshals to the UI thread; the collection itself is only ever changed
    /// by <see cref="RebuildReviewRows"/>, which runs on the UI thread after a read.
    /// </summary>
    private void RaiseReviewTexts()
    {
        foreach (var item in ReviewItems.ToArray())
        {
            item.RaiseText();
        }

        OnPropertyChanged(nameof(ReviewCountText));
        OnPropertyChanged(nameof(ReviewEmptyText));
    }

    private void RebuildReviewRows()
    {
        ReviewItems.Clear();
        var entries = _snap.Entries;
        _reviewTotal = entries.Count;
        var index = 0;
        foreach (var entry in entries.Take(MaxReviewRows))
        {
            var jump = new RelayCommand(_ => _ = GoToReviewEntryAsync(entry), _ => HasContext);
            TrackReviewItem item;
            if (entry.Kind is ReviewKind.Flagged or ReviewKind.FlaggedDeleted)
            {
                var key = entry.Kind == ReviewKind.FlaggedDeleted ? Strings.TrackEditReviewFlaggedDeleted : Strings.TrackEditReviewFlagged;
                item = new TrackReviewItem(index, false, () => Text.Format(key, entry.Label, FrameText(entry.First), FrameText(entry.Last)), entry.TrackId, entry.JumpFrame, jump, new RelayCommand(_ => _ = DismissAsync(entry), _ => !HasPendingWork), null);
            }
            else
            {
                var key = entry.Kind == ReviewKind.ProposalDeleted ? Strings.TrackEditReviewProposalDeleted : Strings.TrackEditReviewProposal;
                item = new TrackReviewItem(index, true, () => Text.Format(key, entry.Label, entry.OtherLabel, entry.OverlapFrames.ToString(CultureInfo.InvariantCulture), entry.MeanIou.ToString("0.00", Text.Culture)), entry.NewTrackId, entry.JumpFrame, jump,
                    new RelayCommand(_ => _ = ResolveAsync(entry, accept: true), _ => !HasPendingWork), new RelayCommand(_ => _ = ResolveAsync(entry, accept: false), _ => !HasPendingWork));
            }

            ReviewItems.Add(item);
            index++;
        }

        OnPropertyChanged(nameof(HasReviewItems));
        OnPropertyChanged(nameof(HasNoReviewItems));
        OnPropertyChanged(nameof(ReviewCountText));
        OnPropertyChanged(nameof(ReviewEmptyText));
    }

    private static string FrameText(long? frame) => frame?.ToString(CultureInfo.InvariantCulture) ?? "-";

    private async Task GoToReviewEntryAsync(ReviewEntry entry)
    {
        _map.SelectTrack(entry.Kind is ReviewKind.Flagged or ReviewKind.FlaggedDeleted ? entry.TrackId : entry.NewTrackId);
        await _goToFrame(entry.JumpFrame).ConfigureAwait(true);
    }

    private async Task DismissAsync(ReviewEntry entry) =>
        await RunEditAsync(store =>
        {
            store.DismissTrackReview(new DismissTrackReviewCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, entry.TrackId));
            return new EditOutcome(() => Text[Strings.TrackEditDoneDismiss], null, ClearSecond: false);
        }).ConfigureAwait(true);

    private async Task ResolveAsync(ReviewEntry entry, bool accept) =>
        await RunEditAsync(store =>
        {
            store.ResolveIdentityProposal(new ResolveIdentityProposalCommand(Guid.NewGuid(), Guid.NewGuid(), Actor, entry.TrackId, entry.NewTrackId, accept));
            return new EditOutcome(() => Text[accept ? Strings.TrackEditDoneAccept : Strings.TrackEditDoneReject], accept && entry.Kind == ReviewKind.Proposal ? entry.NewTrackId : null, ClearSecond: false);
        }).ConfigureAwait(true);

    private void RaiseReviewCommands()
    {
        foreach (var item in ReviewItems)
        {
            item.RaiseCanExecute();
        }
    }
}

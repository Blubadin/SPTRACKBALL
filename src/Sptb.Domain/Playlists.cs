namespace Sptb.Domain;

/// <summary>A named, ordered list of events to play or export as clips (domain-v1 §8, added by T11a).</summary>
public sealed record Playlist
{
    /// <summary>The longest allowed name, in characters.</summary>
    public const int MaxNameLength = 200;

    /// <summary>Id (a GUID the caller chooses, so a resent command is recognised).</summary>
    public required Guid Id { get; init; }

    /// <summary>Name shown to the user (trimmed, 1 to <see cref="MaxNameLength"/> characters).</summary>
    public required string Name { get; init; }

    /// <summary>When it was created (UTC).</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Who created it.</summary>
    public required string CreatedBy { get; init; }

    /// <summary>Soft-deleted (the audit log keeps it so a delete can be undone).</summary>
    public bool IsDeleted { get; init; }
}

/// <summary>One place in a playlist. It points at an Event by id and has its own id, so the same event can appear twice.</summary>
public sealed record PlaylistItem
{
    /// <summary>Id of this entry (stable across reorder, remove-and-undo).</summary>
    public required Guid Id { get; init; }

    /// <summary>The playlist it belongs to.</summary>
    public required Guid PlaylistId { get; init; }

    /// <summary>The event it points at. The event may be soft-deleted later: the entry stays (see <see cref="PlaylistEntry.IsEventDeleted"/>).</summary>
    public required Guid EventId { get; init; }

    /// <summary>Order in the playlist: 0, 1, 2, ... with no gaps.</summary>
    public required int Position { get; init; }
}

/// <summary>An item together with the event it points at, for display and export.</summary>
/// <param name="Item">The playlist entry.</param>
/// <param name="Event">The event row. A deleted event is still returned (events are soft-deleted), so its data stays readable.</param>
public sealed record PlaylistEntry(PlaylistItem Item, Event Event)
{
    /// <summary>True when the event was deleted: the UI shows "Event ถูกลบ / Event deleted" instead of dropping the entry silently.</summary>
    public bool IsEventDeleted => Event.IsDeleted;
}

/// <summary>A playlist with its entries in order.</summary>
/// <param name="Playlist">The playlist.</param>
/// <param name="Entries">Entries in playlist order.</param>
public sealed record PlaylistDetail(Playlist Playlist, IReadOnlyList<PlaylistEntry> Entries);

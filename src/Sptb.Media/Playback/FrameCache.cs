namespace Sptb.Media.Playback;

/// <summary>
/// Least-recently-used cache of decoded BGRA frames, bounded by bytes, so stepping backwards does not re-decode a
/// whole GOP per step (idea from the T04 spike ring cache). A cached array is never written again after Put.
/// Not thread-safe: the player uses it under its decode lock.
/// </summary>
internal sealed class FrameCache
{
    private readonly Dictionary<long, LinkedListNode<(long Index, byte[] Bgra)>> _map = [];
    private readonly LinkedList<(long Index, byte[] Bgra)> _lru = new();

    public FrameCache(long maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        MaxBytes = maxBytes;
    }

    public long MaxBytes { get; }

    public long Bytes { get; private set; }

    public void Put(long index, byte[] bgra)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        if (bgra.Length > MaxBytes)
        {
            return;
        }

        if (_map.TryGetValue(index, out var existing))
        {
            _lru.Remove(existing);
            Bytes -= existing.Value.Bgra.Length;
            _map.Remove(index);
        }

        while (Bytes + bgra.Length > MaxBytes && _lru.Last is { } last)
        {
            _lru.RemoveLast();
            _map.Remove(last.Value.Index);
            Bytes -= last.Value.Bgra.Length;
        }

        _map[index] = _lru.AddFirst((index, bgra));
        Bytes += bgra.Length;
    }

    public bool TryGet(long index, out byte[] bgra)
    {
        if (_map.TryGetValue(index, out var node))
        {
            _lru.Remove(node);
            _lru.AddFirst(node);
            bgra = node.Value.Bgra;
            return true;
        }

        bgra = [];
        return false;
    }

    public void Clear()
    {
        _map.Clear();
        _lru.Clear();
        Bytes = 0;
    }
}

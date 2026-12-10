using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Sptb.Desktop.Mvvm;

namespace Sptb.Desktop.Analyze;

/// <summary>
/// A line of a team card that stays in the visual tree: a new view changes its text, it is not re-created (building the page again on every refresh is what made the first version block the
/// UI thread for half a second).
/// </summary>
public sealed class LineItem : ObservableObject
{
    private string _key = string.Empty;
    private string _label = string.Empty;
    private string _value = string.Empty;
    private string _valueId = string.Empty;

    /// <summary>Gets the line key.</summary>
    public string Key
    {
        get => _key;
        private set => SetProperty(ref _key, value);
    }

    /// <summary>Gets the label.</summary>
    public string Label
    {
        get => _label;
        private set => SetProperty(ref _label, value);
    }

    /// <summary>Gets the value text.</summary>
    public string Value
    {
        get => _value;
        private set => SetProperty(ref _value, value);
    }

    /// <summary>Gets the AutomationId of the value.</summary>
    public string ValueId
    {
        get => _valueId;
        private set => SetProperty(ref _valueId, value);
    }

    /// <summary>Copies a line of a built view.</summary>
    /// <param name="line">The line.</param>
    public void Set(CardLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        Key = line.Key;
        Label = line.Label;
        Value = line.Value;
        ValueId = line.ValueId;
    }
}

/// <summary>A team card that stays in the visual tree (see <see cref="LineItem"/>).</summary>
public sealed class CardItem : ObservableObject
{
    private string _title = string.Empty;
    private string _titleId = string.Empty;
    private string _linesId = string.Empty;

    /// <summary>Gets the title.</summary>
    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    /// <summary>Gets the AutomationId of the title.</summary>
    public string TitleId
    {
        get => _titleId;
        private set => SetProperty(ref _titleId, value);
    }

    /// <summary>Gets the AutomationId of the line list.</summary>
    public string LinesId
    {
        get => _linesId;
        private set => SetProperty(ref _linesId, value);
    }

    /// <summary>Gets the lines.</summary>
    public ObservableCollection<LineItem> Lines { get; } = [];

    /// <summary>Copies a card of a built view; lines are changed in place when their number is the same.</summary>
    /// <param name="card">The card.</param>
    public void Set(TeamCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        Title = card.Title;
        TitleId = card.TitleId;
        LinesId = card.LinesId;
        PresentationSync.Sync(Lines, card.Lines, (item, line) => item.Set(line), line =>
        {
            var item = new LineItem();
            item.Set(line);
            return item;
        });
    }
}

/// <summary>A row of the set-piece table that stays in the visual tree.</summary>
public sealed class SetPieceItem : ObservableObject
{
    private string _kindLabel = string.Empty;
    private string _cellsId = string.Empty;

    /// <summary>Gets the kind label.</summary>
    public string KindLabel
    {
        get => _kindLabel;
        private set => SetProperty(ref _kindLabel, value);
    }

    /// <summary>Gets the AutomationId of the cells.</summary>
    public string CellsId
    {
        get => _cellsId;
        private set => SetProperty(ref _cellsId, value);
    }

    /// <summary>Gets the cells (one per team and a total).</summary>
    public ObservableCollection<string> Cells { get; } = [];

    /// <summary>Copies a row of a built view.</summary>
    /// <param name="row">The row.</param>
    public void Set(SetPieceRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        KindLabel = row.KindLabel;
        CellsId = row.CellsId;
        PresentationSync.SyncText(Cells, row.Cells);
    }
}

/// <summary>Changes a collection in place to match a list (only the differences are notified).</summary>
public static class PresentationSync
{
    /// <summary>Makes <paramref name="target"/> match <paramref name="source"/>: items are updated by position, extra ones are removed, missing ones are added.</summary>
    /// <typeparam name="TItem">The kind of item shown.</typeparam>
    /// <typeparam name="TSource">The kind of item in the built view.</typeparam>
    /// <param name="target">The shown collection.</param>
    /// <param name="source">The wanted content.</param>
    /// <param name="update">Copies a source item into a shown one.</param>
    /// <param name="create">Makes a shown item.</param>
    public static void Sync<TItem, TSource>(ObservableCollection<TItem> target, IReadOnlyList<TSource> source, Action<TItem, TSource> update, Func<TSource, TItem> create)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(create);
        for (var i = 0; i < source.Count; i++)
        {
            if (i < target.Count)
            {
                update(target[i], source[i]);
            }
            else
            {
                target.Add(create(source[i]));
            }
        }

        while (target.Count > source.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    /// <summary>Updates (or adds) the items of <paramref name="source"/> from <paramref name="from"/> up to <paramref name="to"/> (exclusive); items past the end are not touched (see <see cref="Trim{TItem}"/>).</summary>
    /// <typeparam name="TItem">The kind of item shown.</typeparam>
    /// <typeparam name="TSource">The kind of item in the built view.</typeparam>
    /// <param name="target">The shown collection.</param>
    /// <param name="source">The wanted content.</param>
    /// <param name="from">The first index.</param>
    /// <param name="to">The end index (exclusive).</param>
    /// <param name="update">Copies a source item into a shown one.</param>
    /// <param name="create">Makes a shown item.</param>
    public static void SyncRange<TItem, TSource>(ObservableCollection<TItem> target, IReadOnlyList<TSource> source, int from, int to, Action<TItem, TSource> update, Func<TSource, TItem> create)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(create);
        for (var i = from; i < to; i++)
        {
            if (i < target.Count)
            {
                update(target[i], source[i]);
            }
            else
            {
                target.Add(create(source[i]));
            }
        }
    }

    /// <summary>Removes the items past <paramref name="count"/>.</summary>
    /// <typeparam name="TItem">The kind of item.</typeparam>
    /// <param name="target">The shown collection.</param>
    /// <param name="count">How many items stay.</param>
    public static void Trim<TItem>(ObservableCollection<TItem> target, int count)
    {
        ArgumentNullException.ThrowIfNull(target);
        while (target.Count > count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    /// <summary>Makes a collection of texts match <paramref name="source"/>.</summary>
    /// <param name="target">The shown texts.</param>
    /// <param name="source">The wanted texts.</param>
    public static void SyncText(ObservableCollection<string> target, IReadOnlyList<string> source)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        for (var i = 0; i < source.Count; i++)
        {
            if (i < target.Count)
            {
                if (!string.Equals(target[i], source[i], StringComparison.Ordinal))
                {
                    target[i] = source[i];
                }
            }
            else
            {
                target.Add(source[i]);
            }
        }

        while (target.Count > source.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }
}

/// <summary>
/// The rows of the event table. It is changed in small steps (one row added, removed or replaced) so that a list box on it keeps the rows it has already built; a new <c>ItemsSource</c> or a Reset
/// throws all of them away and builds them again (about 10 ms a row, 19 rows on screen).
/// </summary>
/// <typeparam name="T">The kind of item.</typeparam>
public sealed class SwapList<T> : IList, IReadOnlyList<T>, INotifyCollectionChanged
{
    private readonly List<T> _items = [];

    /// <inheritdoc/>
    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    /// <inheritdoc/>
    public int Count => _items.Count;

    /// <inheritdoc/>
    public bool IsReadOnly => true;

    /// <inheritdoc/>
    public bool IsFixedSize => false;

    /// <inheritdoc/>
    public bool IsSynchronized => false;

    /// <inheritdoc/>
    public object SyncRoot => this;

    /// <inheritdoc/>
    public T this[int index] => _items[index];

    /// <inheritdoc/>
    object? IList.this[int index]
    {
        get => _items[index];
        set => throw new NotSupportedException();
    }

    /// <summary>Removes every item (one Reset notification).</summary>
    public void Clear()
    {
        if (_items.Count == 0)
        {
            return;
        }

        _items.Clear();
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Adds one item at the end.</summary>
    /// <param name="item">The item.</param>
    public void Add(T item)
    {
        _items.Add(item);
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, _items.Count - 1));
    }

    /// <summary>
    /// Makes the list match <paramref name="target"/> with single-item notifications when only a few items differ. An item that is the same event with the same content stays (the old object is kept).
    /// </summary>
    /// <param name="target">What the list should hold.</param>
    /// <param name="key">The identity of an item (an event id).</param>
    /// <param name="sameContent">Whether two items of the same identity show the same.</param>
    /// <param name="maxOperations">The most single-item changes that are worth it; with more, nothing is changed and false is returned (the caller starts again from an empty list).</param>
    /// <returns>True when the list matches <paramref name="target"/> now.</returns>
    public bool TryPatch(IReadOnlyList<T> target, Func<T, object> key, Func<T, T, bool> sameContent, int maxOperations)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(sameContent);
        var newIndex = new Dictionary<object, int>(target.Count);
        for (var n = 0; n < target.Count; n++)
        {
            newIndex[key(target[n])] = n;
        }

        var operations = new List<(NotifyCollectionChangedAction Kind, int Index, T Item)>();
        int i = 0, j = 0;
        while (i < _items.Count || j < target.Count)
        {
            if (operations.Count > maxOperations)
            {
                return false;
            }

            if (i == _items.Count)
            {
                operations.Add((NotifyCollectionChangedAction.Add, j, target[j]));
                j++;
            }
            else if (j == target.Count)
            {
                operations.Add((NotifyCollectionChangedAction.Remove, j, _items[i]));
                i++;
            }
            else if (Equals(key(_items[i]), key(target[j])))
            {
                if (!sameContent(_items[i], target[j]))
                {
                    operations.Add((NotifyCollectionChangedAction.Replace, j, target[j]));
                }

                i++;
                j++;
            }
            else if (!newIndex.TryGetValue(key(_items[i]), out var wanted) || wanted < j)
            {
                operations.Add((NotifyCollectionChangedAction.Remove, j, _items[i]));
                i++;
            }
            else
            {
                operations.Add((NotifyCollectionChangedAction.Add, j, target[j]));
                j++;
            }
        }

        if (operations.Count > maxOperations)
        {
            return false;
        }

        foreach (var (kind, index, item) in operations)
        {
            switch (kind)
            {
                case NotifyCollectionChangedAction.Add:
                    _items.Insert(index, item);
                    CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(kind, item, index));
                    break;
                case NotifyCollectionChangedAction.Remove:
                    var removed = _items[index];
                    _items.RemoveAt(index);
                    CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(kind, removed, index));
                    break;
                default:
                    var old = _items[index];
                    _items[index] = item;
                    CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(kind, item, old, index));
                    break;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    public bool Contains(object? value) => IndexOf(value) >= 0;

    /// <inheritdoc/>
    public int IndexOf(object? value)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (ReferenceEquals(_items[i], value) || Equals(_items[i], value))
            {
                return i;
            }
        }

        return -1;
    }

    /// <inheritdoc/>
    public void CopyTo(Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        for (var i = 0; i < _items.Count; i++)
        {
            array.SetValue(_items[i], index + i);
        }
    }

    /// <inheritdoc/>
    int IList.Add(object? value) => throw new NotSupportedException();

    /// <inheritdoc/>
    void IList.Clear() => throw new NotSupportedException();

    /// <inheritdoc/>
    void IList.Insert(int index, object? value) => throw new NotSupportedException();

    /// <inheritdoc/>
    void IList.Remove(object? value) => throw new NotSupportedException();

    /// <inheritdoc/>
    void IList.RemoveAt(int index) => throw new NotSupportedException();
}

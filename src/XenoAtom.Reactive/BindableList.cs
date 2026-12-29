using System.Collections;
using System.Runtime.InteropServices;

namespace XenoAtom.Reactive;

/// <summary>
/// A list that can change. Runs that read it run again after a change, and can ask which items have changed.
/// </summary>
/// <typeparam name="T">The type of the items.</typeparam>
/// <remarks>
/// <para>
/// A run depends on the whole list, whatever it has read of it. It does not depend on the properties of the items, except those that it
/// reads.
/// </para>
/// <para>
/// A run that shows the items does not have to compare them: <see cref="SynchronizeTo"/> creates and removes only what has changed, and
/// <see cref="TryGetChanges"/> gives the changes since the last time.
/// </para>
/// <para>
/// A class can derive from this one to get to know each item that comes and goes, see <see cref="OnAdding"/> and
/// <see cref="OnRemoving"/>.
/// </para>
/// </remarks>
public class BindableList<T> : ReactiveValue, IList<T>, IReadOnlyList<T>
{
    // With fewer changes than this, it is not worth it to count the items.
    private const int MaxChangesOfASmallList = 64;

    private readonly List<T> _items;

    // Only when somebody has asked for changes. The number of the last one is _position.
    private List<ListChange>? _changes;
    private long _position = 1;

    /// <summary>
    /// Initializes a new instance of the <see cref="BindableList{T}"/> class without items.
    /// </summary>
    public BindableList() => _items = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="BindableList{T}"/> class.
    /// </summary>
    /// <param name="items">The first items. <see cref="OnAdding"/> is not called for them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    public BindableList(IEnumerable<T> items) => _items = [.. items ?? throw new ArgumentNullException(nameof(items))];

    /// <summary>
    /// Gets a value indicating whether a run can change the list after it has read it. The run then runs again. By default such a change
    /// throws.
    /// </summary>
    public bool IsCorrected { get; init; }

    /// <summary>
    /// Gets the number of items.
    /// </summary>
    /// <exception cref="InvalidOperationException">The list belongs to another thread.</exception>
    public int Count => Read().Count;

    bool ICollection<T>.IsReadOnly => false;

    /// <summary>
    /// Gets or sets an item. Setting an equal item changes nothing.
    /// </summary>
    /// <param name="index">The index of the item.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not the index of an item.</exception>
    /// <exception cref="InvalidOperationException">
    /// The list belongs to another thread, or the current run cannot change it: it only reads, or has read the list before.
    /// </exception>
    public T this[int index]
    {
        get => Read()[index];
        set
        {
            VerifyAccess();
            var old = _items[index];
            if (EqualityComparer<T>.Default.Equals(old, value))
            {
                return;
            }

            var context = BeginChange();
            OnAdding(value);
            OnRemoving(old);
            _items[index] = value;
            EndChange(context, new ListChange(ListChangeKind.Replace, index, 1, index));
        }
    }

    /// <summary>
    /// Adds an item at the end.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <inheritdoc cref="this[int]" path="/exception[@cref='InvalidOperationException']"/>
    public void Add(T item) => Insert(_items.Count, item);

    /// <summary>
    /// Adds items at the end. This is one change.
    /// </summary>
    /// <param name="items">The items.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <inheritdoc cref="this[int]" path="/exception[@cref='InvalidOperationException']"/>
    public void AddRange(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        // A copy: the items can come from this list, and reading them can fail before anything has changed.
        T[] added = [.. items];
        AddRange(added);
    }

    /// <summary>
    /// Adds items at the end. This is one change.
    /// </summary>
    /// <param name="items">The items.</param>
    /// <inheritdoc cref="this[int]" path="/exception[@cref='InvalidOperationException']"/>
    public void AddRange(params ReadOnlySpan<T> items)
    {
        if (items.IsEmpty)
        {
            return;
        }

        var context = BeginChange();
        var index = _items.Count;
        var count = 0;
        try
        {
            foreach (var item in items)
            {
                OnAdding(item);
                _items.Add(item);
                count++;
            }
        }
        finally
        {
            // The items before one that is refused are in the list.
            if (count > 0)
            {
                EndChange(context, new ListChange(ListChangeKind.Insert, index, count, index));
            }
        }
    }

    /// <summary>
    /// Adds an item at an index.
    /// </summary>
    /// <param name="index">The index of the item in the changed list.</param>
    /// <param name="item">The item.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is neither the index of an item nor the number of items.</exception>
    /// <inheritdoc cref="this[int]" path="/exception[@cref='InvalidOperationException']"/>
    public void Insert(int index, T item)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)index, (uint)_items.Count, nameof(index));
        var context = BeginChange();
        OnAdding(item);
        _items.Insert(index, item);
        EndChange(context, new ListChange(ListChangeKind.Insert, index, 1, index));
    }

    /// <summary>
    /// Removes the first item that equals another one.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns><see langword="true"/> when an item was removed.</returns>
    /// <inheritdoc cref="this[int]" path="/exception[@cref='InvalidOperationException']"/>
    public bool Remove(T item)
    {
        VerifyAccess();
        var index = _items.IndexOf(item);
        if (index < 0)
        {
            return false;
        }

        RemoveAt(index);
        return true;
    }

    /// <summary>
    /// Removes the item at an index.
    /// </summary>
    /// <param name="index">The index.</param>
    /// <inheritdoc cref="this[int]" path="/exception"/>
    public void RemoveAt(int index) => RemoveRange(index, 1);

    /// <summary>
    /// Removes items. This is one change.
    /// </summary>
    /// <param name="index">The index of the first item.</param>
    /// <param name="count">The number of items.</param>
    /// <exception cref="ArgumentOutOfRangeException">The list does not have these items.</exception>
    /// <inheritdoc cref="this[int]" path="/exception[@cref='InvalidOperationException']"/>
    public void RemoveRange(int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, _items.Count - count);
        if (count == 0)
        {
            return;
        }

        var context = BeginChange();
        for (var i = 0; i < count; i++)
        {
            OnRemoving(_items[index + i]);
        }

        _items.RemoveRange(index, count);
        EndChange(context, new ListChange(ListChangeKind.Remove, index, count, index));
    }

    /// <summary>
    /// Removes all items.
    /// </summary>
    /// <inheritdoc cref="this[int]" path="/exception[@cref='InvalidOperationException']"/>
    public void Clear() => RemoveRange(0, _items.Count);

    /// <summary>
    /// Moves an item to another index.
    /// </summary>
    /// <param name="oldIndex">The index of the item.</param>
    /// <param name="newIndex">The index of the item in the changed list.</param>
    /// <inheritdoc cref="this[int]" path="/exception[@cref='InvalidOperationException']"/>
    /// <exception cref="ArgumentOutOfRangeException">One of the arguments is not the index of an item.</exception>
    public void Move(int oldIndex, int newIndex)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)oldIndex, (uint)_items.Count, nameof(oldIndex));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)newIndex, (uint)_items.Count, nameof(newIndex));
        if (oldIndex == newIndex)
        {
            return;
        }

        var context = BeginChange();
        var items = CollectionsMarshal.AsSpan(_items);
        var item = items[oldIndex];
        if (oldIndex < newIndex)
        {
            items[(oldIndex + 1)..(newIndex + 1)].CopyTo(items[oldIndex..]);
        }
        else
        {
            items[newIndex..oldIndex].CopyTo(items[(newIndex + 1)..]);
        }

        items[newIndex] = item;
        EndChange(context, new ListChange(ListChangeKind.Move, newIndex, 1, oldIndex));
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">The list belongs to another thread.</exception>
    public bool Contains(T item) => Read().Contains(item);

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">The list belongs to another thread.</exception>
    public int IndexOf(T item) => Read().IndexOf(item);

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">The list belongs to another thread.</exception>
    public void CopyTo(T[] array, int arrayIndex) => Read().CopyTo(array, arrayIndex);

    /// <summary>
    /// Gets an enumerator for the items. It allocates nothing in a <c>foreach</c> over the list itself.
    /// </summary>
    /// <returns>The enumerator.</returns>
    /// <exception cref="InvalidOperationException">The list belongs to another thread.</exception>
    public List<T>.Enumerator GetEnumerator() => Read().GetEnumerator();

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Gets what has changed since the last call. The current run depends on the list.
    /// </summary>
    /// <param name="position">
    /// Where the caller is in the history of the list. Start with 0, keep it for the next call, and use it for one list only.
    /// </param>
    /// <param name="changes">The changes in their order. They are valid until the list changes.</param>
    /// <returns>
    /// <see langword="false"/> when the changes are not known: at the first call, and when there were too many of them. Then the caller has
    /// to read all items.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The indexes of a change belong to the time of this change, and the list has only its last items: after
    /// <c>Insert(0, a)</c> and <c>Insert(0, b)</c>, the item at the index 0 of the first change is <c>a</c>, which is at 1 now. So use the
    /// changes to move what is there, such as the heights of rows, and read the new items at the end. <see cref="SynchronizeTo"/> does
    /// this for a list with one object for each item.
    /// </para>
    /// <para>
    /// The list keeps its history from the first call on, and not longer than it is worth it: at most as many changes as it has items,
    /// or 64 in a small list. Then it forgets the older half.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">The list belongs to another thread.</exception>
    public bool TryGetChanges(ref long position, out ReadOnlySpan<ListChange> changes)
    {
        Read();
        _changes ??= [];
        var count = _position - position;
        position = _position;
        if (count < 0 || count > _changes.Count)
        {
            changes = default;
            return false;
        }

        changes = CollectionsMarshal.AsSpan(_changes)[^(int)count..];
        return true;
    }

    /// <summary>
    /// Brings another list up to date that has one object for each item, such as the controls that show them. The objects of the items
    /// that are still there stay the same, also when they have moved. The current run depends on the list.
    /// </summary>
    /// <typeparam name="TResult">The type of the objects.</typeparam>
    /// <param name="results">The other list. Only this method changes it.</param>
    /// <param name="position">Where <paramref name="results"/> is in the history of this list. Start with 0 and an empty list.</param>
    /// <param name="create">Creates the object of a new item.</param>
    /// <param name="remove">Called with each object whose item is gone, after <paramref name="results"/> has changed.</param>
    /// <remarks>
    /// When <paramref name="create"/> throws, <paramref name="results"/> stays as it is, and the next call starts from there.
    /// </remarks>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The list belongs to another thread.</exception>
    public void SynchronizeTo<TResult>(List<TResult> results, ref long position, Func<T, TResult> create, Action<TResult> remove)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(remove);
        var newPosition = position;
        var isKnown = TryGetChanges(ref newPosition, out var changes);
        if (isKnown && changes.IsEmpty)
        {
            return;
        }

        // For each item its index in the results, or -1 for a new one.
        var origins = isKnown ? GetOrigins(results.Count, changes) : [.. Enumerable.Repeat(-1, _items.Count)];
        var updated = new TResult[origins.Count];
        var isUsed = new bool[results.Count];
        for (var i = 0; i < updated.Length; i++)
        {
            var origin = origins[i];
            if (origin < 0)
            {
                updated[i] = create(_items[i]);
            }
            else
            {
                updated[i] = results[origin];
                isUsed[origin] = true;
            }
        }

        var old = results.ToArray();
        results.Clear();
        results.AddRange(updated);
        position = newPosition;
        for (var i = 0; i < old.Length; i++)
        {
            if (!isUsed[i])
            {
                remove(old[i]);
            }
        }
    }

    /// <summary>
    /// Called before an item is added. By default nothing happens. An exception refuses the item, and the list stays as it is.
    /// </summary>
    /// <param name="item">The item.</param>
    protected virtual void OnAdding(T item)
    {
    }

    /// <summary>
    /// Called before an item is removed. By default nothing happens.
    /// </summary>
    /// <param name="item">The item.</param>
    protected virtual void OnRemoving(T item)
    {
    }

    internal override BindingAccessor GetAccessor() => ItemsAccessor.Instance;

    private List<T> Read()
    {
        TrackRead(ReactiveContext.Current);
        return _items;
    }

    private static List<int> GetOrigins(int count, ReadOnlySpan<ListChange> changes)
    {
        List<int> origins = [.. Enumerable.Range(0, count)];
        foreach (var change in changes)
        {
            switch (change.Kind)
            {
                case ListChangeKind.Insert:
                    origins.InsertRange(change.Index, Enumerable.Repeat(-1, change.Count));
                    break;

                case ListChangeKind.Remove:
                    origins.RemoveRange(change.Index, change.Count);
                    break;

                case ListChangeKind.Replace:
                    origins[change.Index] = -1;
                    break;

                case ListChangeKind.Move:
                    var origin = origins[change.OldIndex];
                    origins.RemoveAt(change.OldIndex);
                    origins.Insert(change.Index, origin);
                    break;
            }
        }

        return origins;
    }

    /// <summary>Checks a change before anything has changed.</summary>
    private ReactiveContext BeginChange()
    {
        var context = ReactiveContext.Current;
        VerifyAccess(context);
        VerifyWrite(context, IsCorrected);
        return context;
    }

    private void EndChange(ReactiveContext context, ListChange change)
    {
        if (_changes is not null)
        {
            AddToHistory(_changes, change);
        }

        NotifyChanged(context);
    }

    private void AddToHistory(List<ListChange> changes, ListChange change)
    {
        _position++;

        // Reading all items costs less than so many changes. Whoever asks from an older position is told so.
        if (changes.Count >= Math.Max(MaxChangesOfASmallList, _items.Count))
        {
            changes.RemoveRange(0, changes.Count / 2);
        }

        changes.Add(change);
    }

    private sealed class ItemsAccessor() : BindingAccessor("Items", isReadOnly: false, isCorrected: false)
    {
        public static readonly ItemsAccessor Instance = new();
    }
}

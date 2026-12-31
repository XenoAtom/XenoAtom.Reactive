// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using XenoAtom.Collections;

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
[DebuggerDisplay("Count = {_items.Count}")]
public class BindableList<T> : ReactiveValue, IList<T>, IReadOnlyList<T>
{
    // With fewer changes than this, it is not worth it to count the items.
    private const int MaxChangesOfASmallList = 64;

    // UnsafeList is a struct that changes itself: a readonly field or a local without "ref" would change a copy.
    private UnsafeList<T> _items;

    // Only when somebody has asked for changes. The number of the last one is _position.
    private UnsafeList<ListChange> _changes = new();
    private bool _hasHistory;
    private long _position = 1;

    /// <summary>
    /// Initializes a new instance of the <see cref="BindableList{T}"/> class without items.
    /// </summary>
    public BindableList() => _items = new UnsafeList<T>();

    /// <summary>
    /// Initializes a new instance of the <see cref="BindableList{T}"/> class.
    /// </summary>
    /// <param name="items">The first items. <see cref="OnAdding"/> is not called for them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    public BindableList(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        T[] copy = [.. items];
        _items = new UnsafeList<T>(copy);
    }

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
        get
        {
            ref var items = ref Read();
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)items.Count, nameof(index));
            return items.UnsafeGetRefAt(index);
        }
        set
        {
            VerifyAccess();
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_items.Count, nameof(index));
            var old = _items.UnsafeGetRefAt(index);
            if (EqualityComparer<T>.Default.Equals(old, value))
            {
                return;
            }

            var context = BeginChange();
            CallOnAdding(value);
            CallOnRemoving(old);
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
        VerifyAccess();
        if (items.IsEmpty)
        {
            return;
        }

        var context = BeginChange();
        var count = 0;
        try
        {
            // All of them before the first one is added: nobody can see an item that no change has told about.
            foreach (var item in items)
            {
                CallOnAdding(item);
                count++;
            }
        }
        finally
        {
            // The items before one that is refused are added.
            if (count > 0)
            {
                var index = _items.Count;
                _items.UnsafeSetCount(index + count);
                items[..count].CopyTo(_items.AsSpan()[index..]);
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
        VerifyAccess();
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)index, (uint)_items.Count, nameof(index));
        var context = BeginChange();
        CallOnAdding(item);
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
        var index = (int)_items.IndexOf(item);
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
        VerifyAccess();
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
            CallOnRemoving(_items[index + i]);
        }

        RemoveRange(ref _items, index, count);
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
        VerifyAccess();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)oldIndex, (uint)_items.Count, nameof(oldIndex));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)newIndex, (uint)_items.Count, nameof(newIndex));
        if (oldIndex == newIndex)
        {
            return;
        }

        var context = BeginChange();
        var items = _items.AsSpan();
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
    public int IndexOf(T item) => (int)Read().IndexOf(item);

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="array"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="arrayIndex"/> is negative.</exception>
    /// <exception cref="ArgumentException">The destination array is not large enough.</exception>
    /// <exception cref="InvalidOperationException">The list belongs to another thread.</exception>
    public void CopyTo(T[] array, int arrayIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentOutOfRangeException.ThrowIfNegative(arrayIndex);
        Read().CopyTo(array, arrayIndex);
    }

    /// <summary>
    /// Gets an enumerator for the items. It allocates nothing in a <c>foreach</c> over the list itself.
    /// </summary>
    /// <returns>The enumerator. A change of the list ends it with an exception.</returns>
    /// <exception cref="InvalidOperationException">The list belongs to another thread.</exception>
    public Enumerator GetEnumerator()
    {
        Read();
        return new Enumerator(this);
    }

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
        _hasHistory = true;
        var count = _position - position;
        position = _position;
        if (count < 0 || count > _changes.Count)
        {
            changes = default;
            return false;
        }

        changes = _changes.AsSpan()[^(int)count..];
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
    /// When <paramref name="create"/> throws, <paramref name="results"/> stays as it is, and the next call starts from there. The objects
    /// that this call has created are given to <paramref name="remove"/>. An exception of <paramref name="remove"/> comes out when all
    /// objects are removed.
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

        // Creating an object runs code of others, which can change this list. The items of now belong to the new position.
        var items = _items.AsSpan().ToArray();
        var old = results.ToArray();

        // For each item its index in the results, or -1 for a new one.
        var origins = isKnown ? GetOrigins(old.Length, changes) : [.. Enumerable.Repeat(-1, items.Length)];
        var updated = new TResult[items.Length];
        var isUsed = new bool[old.Length];
        var count = 0;
        try
        {
            for (; count < updated.Length; count++)
            {
                var origin = origins[count];
                if (origin < 0)
                {
                    updated[count] = create(items[count]);
                }
                else
                {
                    updated[count] = old[origin];
                    isUsed[origin] = true;
                }
            }
        }
        catch
        {
            RemoveAll(updated.Take(count).Where((_, index) => origins[index] < 0), remove);
            throw;
        }

        results.Clear();
        results.AddRange(updated);
        position = newPosition;
        RemoveAll(old.Where((_, index) => !isUsed[index]), remove)?.Throw();
    }

    /// <summary>
    /// Called before an item is added. By default nothing happens. An exception refuses the item, and the list stays as it is.
    /// </summary>
    /// <remarks>It must not change this list: the change that has called it would throw.</remarks>
    /// <param name="item">The item.</param>
    protected virtual void OnAdding(T item)
    {
    }

    /// <summary>
    /// Called before an item is removed. By default nothing happens.
    /// </summary>
    /// <remarks>
    /// It must not change this list: the change that has called it would throw. It should not throw either: the list stays as it is then,
    /// but this method was called for the items before in the same change, and <see cref="OnAdding"/> for the one that replaces the item.
    /// </remarks>
    /// <param name="item">The item.</param>
    protected virtual void OnRemoving(T item)
    {
    }

    internal override BindingAccessor GetAccessor() => ItemsAccessor.Instance;

    private static void RemoveRange<TItem>(ref UnsafeList<TItem> list, int index, int count)
    {
        var items = list.AsSpan();
        items[(index + count)..].CopyTo(items[index..]);
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TItem>())
        {
            items[^count..].Clear();
        }

        list.UnsafeSetCount(items.Length - count);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref UnsafeList<T> Read()
    {
        TrackRead(ReactiveContext.Current);
        return ref _items;
    }

    /// <summary>Gives objects to a function that removes them, and returns its first exception: one must not keep the others.</summary>
    private static ExceptionDispatchInfo? RemoveAll<TResult>(IEnumerable<TResult> results, Action<TResult> remove)
    {
        ExceptionDispatchInfo? exception = null;
        foreach (var result in results)
        {
            try
            {
                remove(result);
            }
            catch (Exception e)
            {
                exception ??= ExceptionDispatchInfo.Capture(e);
            }
        }

        return exception;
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

    private void CallOnAdding(T item)
    {
        var version = Entry.Version;
        OnAdding(item);
        VerifyUnchanged(version);
    }

    private void CallOnRemoving(T item)
    {
        var version = Entry.Version;
        OnRemoving(item);
        VerifyUnchanged(version);
    }

    /// <summary>
    /// Checks that a method of a derived class has not changed this list: the index of the change that has begun may be wrong then. This
    /// costs less than to refuse a change in such a method, for which each item would need a try block.
    /// </summary>
    private void VerifyUnchanged(int version)
    {
        if (version != Entry.Version)
        {
            throw new InvalidOperationException("OnAdding and OnRemoving cannot change the list that calls them.");
        }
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
        if (_hasHistory)
        {
            AddToHistory(change);
        }

        NotifyChanged(context);
    }

    private void AddToHistory(ListChange change)
    {
        _position++;

        // Reading all items costs less than so many changes. Whoever asks from an older position is told so.
        if (_changes.Count >= Math.Max(MaxChangesOfASmallList, _items.Count))
        {
            RemoveRange(ref _changes, 0, _changes.Count / 2);
        }

        _changes.Add(change);
    }

    /// <summary>
    /// Goes through the items of a <see cref="BindableList{T}"/>.
    /// </summary>
    public struct Enumerator : IEnumerator<T>
    {
        private readonly BindableList<T> _list;
        private readonly int _version;
        private int _index;
        private T _current;

        internal Enumerator(BindableList<T> list)
        {
            _list = list;
            _version = list.Entry.Version;
            _current = default!;
        }

        /// <summary>
        /// Gets the current item.
        /// </summary>
        public readonly T Current => _current;

        readonly object? IEnumerator.Current => _current;

        /// <summary>
        /// Goes to the next item.
        /// </summary>
        /// <returns><see langword="false"/> after the last one.</returns>
        /// <exception cref="InvalidOperationException">The list has changed.</exception>
        public bool MoveNext()
        {
            var list = _list;
            if (list is not null && _version == list.Entry.Version && (uint)_index < (uint)list._items.Count)
            {
                _current = list._items.UnsafeGetRefAt(_index++);
                return true;
            }

            return MoveNextRare();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool MoveNextRare()
        {
            var list = _list;
            if (list is not null && _version != list.Entry.Version)
            {
                ThrowChanged();
            }

            _current = default!;
            return false;
        }

        /// <summary>
        /// Does nothing.
        /// </summary>
        public readonly void Dispose()
        {
        }

        void IEnumerator.Reset() => _index = 0;

        [DoesNotReturn]
        private static void ThrowChanged() => throw new InvalidOperationException("The list has changed during a foreach. Go through a copy, such as list.ToArray(), or change it afterwards.");
    }

    private sealed class ItemsAccessor() : BindingAccessor("Items", isReadOnly: false, isCorrected: false)
    {
        public static readonly ItemsAccessor Instance = new();

        internal override bool TryLookAsObject(object owner, out object? value)
        {
            value = owner;
            return true;
        }
    }
}

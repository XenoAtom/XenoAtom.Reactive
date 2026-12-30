// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive;

/// <summary>
/// What an object with bindable properties needs for the properties that somebody reads in a run or binds: up to 64 of them.
/// </summary>
/// <remarks>
/// An object has none until then, so its other properties cost nothing. The objects that a run creates share an empty one without an
/// owner, which only says when they were created.
/// </remarks>
internal sealed class BindableTable : DispatcherObject
{
    private ulong _ids;
    private PropertyEntry[] _entries = [];
    private BoundProperty[] _bound = [];

    public BindableTable(object? owner, long createdAt) : base(createdAt) => Owner = owner;

    /// <summary>The object, or <see langword="null"/> for the table that new objects share.</summary>
    public object? Owner { get; }

    /// <summary>The object that says which thread can use the properties: the owner, or this table when the owner knows no dispatcher.</summary>
    public DispatcherObject ThreadOwner => Owner as DispatcherObject ?? this;

    /// <summary>Gets a value indicating whether a property follows another one.</summary>
    public bool HasBoundProperties
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _bound.Length != 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasEntry(int id) => (_ids & (1UL << id)) != 0;

    /// <summary>Gets the entry of a property that has one.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref SourceEntry GetEntry(int id)
    {
        Debug.Assert(HasEntry(id));
        return ref _entries[GetIndex(id)].Source;
    }

    public BindingAccessor GetAccessor(int id) => _entries[GetIndex(id)].Accessor;

    public BindingAccessor? TryGetAccessor(int id) => HasEntry(id) ? GetAccessor(id) : null;

    public void EnsureEntry(int id, BindingAccessor accessor)
    {
        if (HasEntry(id))
        {
            return;
        }

        var index = GetIndex(id);
        var count = BitOperations.PopCount(_ids);
        if (count == _entries.Length)
        {
            Array.Resize(ref _entries, count == 0 ? 2 : count + Math.Min(count, 8));
        }

        Array.Copy(_entries, index, _entries, index + 1, count - index);
        _entries[index] = new PropertyEntry { Accessor = accessor };
        _ids |= 1UL << id;
    }

    /// <summary>Gets the property that another one follows. It is empty when the property has a value of its own.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Binding GetBoundSource(int id)
    {
        foreach (ref readonly var bound in _bound.AsSpan())
        {
            if (bound.Id == id)
            {
                return bound.Source;
            }
        }

        return default;
    }

    /// <summary>Gets the value of the property that another one follows. Nothing happens when it follows none.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ReadSource(ReactiveContext context, int id, BindableSlot value)
    {
        if (HasBoundProperties && GetBoundSource(id) is { IsEmpty: false } source)
        {
            source.Accessor.ReadTo(context, source.Owner, value);
        }
    }

    /// <summary>
    /// Checks in a debug build that a property has a type. Generated code gives the number and the type of a property to its storage, and a source gets the value
    /// without any other check.
    /// </summary>
    [Conditional("DEBUG")]
    public void AssertType<T>(int id) => Debug.Assert(TryGetAccessor(id) is null or BindingAccessor<T>);

    /// <inheritdoc cref="AssertType{T}(int)"/>
    [Conditional("DEBUG")]
    public void AssertType<T>(BindableProperty<T>? property) => Debug.Assert(property is null || TryGetAccessor(property.Id) is null or BindingAccessor<T>);

    /// <summary>Sets the property that another one follows, or an empty one.</summary>
    public void SetBoundSource(int id, Binding source)
    {
        // The array has no free places: a property is bound once and then read often.
        var bound = Array.FindAll(_bound, item => item.Id != id);
        _bound = source.IsEmpty ? bound : [.. bound, new BoundProperty(id, source)];
    }

    /// <summary>Tells the listener of the thread, if there is one, that a property is about to change.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void TellBeforeChange(ReactiveContext context, int id)
    {
        if (ChangeListener.IsAnyStarted && HasEntry(id))
        {
            ChangeListener.Writing(context, this, id);
        }
    }

    public void NotifyChanged(ReactiveContext context, int id)
    {
        context.Changes++;
        ref var entry = ref GetEntry(id);
        entry.Version++;
        if (ChangeListener.IsAnyStarted)
        {
            SourceEntry.TellAndMarkReaders(context, this, id);
            return;
        }

        entry.MarkReaders(this, id, context.Running);
    }

    // The entries are in the order of the ids.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetIndex(int id) => BitOperations.PopCount(_ids & ((1UL << id) - 1));

    private struct PropertyEntry
    {
        public SourceEntry Source;
        public BindingAccessor Accessor;
    }

    private readonly record struct BoundProperty(int Id, Binding Source);
}

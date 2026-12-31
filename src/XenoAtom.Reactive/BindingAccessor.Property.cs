// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive;

// What a BindableProperty<T> does, and what does not depend on the type of the property. It is here and not there, because NativeAOT compiles the code of a
// generic type again for each value type.
public abstract partial class BindingAccessor
{
    private readonly BindableStorageGetter? _storage;
    private readonly BindableAccess? _access;

    private protected BindingAccessor(string name, int id, BindableStorageGetter storage, BindableAccess access, bool isReadOnly, bool isCorrected)
        : this(name, isReadOnly, isCorrected)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(access);
        ArgumentOutOfRangeException.ThrowIfNegative(id);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(id, 63);
        Id = id;
        _storage = storage;
        _access = access;
    }

    /// <summary>Gets a value indicating whether this is a <see cref="BindableProperty{T}"/>. The members below are only for one.</summary>
    [MemberNotNullWhen(true, nameof(_storage), nameof(_access))]
    internal bool IsProperty => _storage is not null;

    /// <inheritdoc cref="BindableProperty{T}.Id"/>
    internal int Id { get; }

    /// <inheritdoc cref="BindableProperty{T}.IsInRecord"/>
    internal bool IsInRecord { get; private protected init; }

    /// <inheritdoc cref="BindableProperty{T}.Kind"/>
    internal int Kind { get; private protected init; }

    /// <summary>Gets a value indicating whether an object has more than its values. Tests use it.</summary>
    internal bool HasTable(object owner) => _storage!(owner).HasTable(owner);

    /// <summary>Gets a value indicating whether an object has something for the readers of this property. Tests use it.</summary>
    internal bool HasEntry(object owner) => _storage!(owner).HasEntry(owner, Id);

    /// <summary>Gets a value indicating whether a property follows another one. Anything else follows nothing.</summary>
    internal bool IsBound(object owner)
    {
        (owner as DispatcherObject)?.VerifyAccess();
        return !GetBoundSource(owner).IsEmpty;
    }

    /// <summary>Gets a value indicating whether a write through this binding is allowed by the binding and its source chain.</summary>
    internal bool CanWrite(object owner)
    {
        var current = Binding.Create(owner, this);
        while (true)
        {
            (current.Owner as DispatcherObject)?.VerifyAccess();
            var next = current.Accessor.GetBoundSource(current.Owner);
            if (current.Accessor.IsReadOnly)
            {
                return false;
            }

            if (next.IsEmpty)
            {
                return true;
            }

            current = next;
        }
    }

    /// <summary>Gets what a property follows. It is empty when it follows nothing.</summary>
    internal Binding GetBoundSource(object owner)
    {
        if (!IsProperty)
        {
            return default;
        }

        ref var storage = ref _storage(owner);
        storage.VerifyAccess(owner);
        return storage.GetBoundSource(owner, Id);
    }

    /// <summary>Makes the property follow a source, or gives it a value when the source is empty.</summary>
    /// <param name="owner">The object.</param>
    /// <param name="source">What to follow. It has the type of the property.</param>
    /// <param name="value">The value. It has the type of the property.</param>
    internal void Bind(object owner, Binding source, BindableSlot value)
    {
        _storage!(owner).VerifyAccess(owner);
        if (source.IsEmpty)
        {
            SetOwnValue(owner, value);
            return;
        }

        // Following the sources ends at a property with a value of its own, or comes back here.
        var target = new Binding(owner, this);
        for (var next = source; !next.IsEmpty; next = next.Accessor.GetBoundSource(next.Owner))
        {
            if (next == target)
            {
                throw new InvalidOperationException($"{target} cannot follow {source}, which follows {target} itself.");
            }
        }

        if (GetBoundSource(owner) != source)
        {
            ref var storage = ref _storage(owner);
            TellBeforeChange(owner);
            storage.SetBoundSource(owner, this, Id, source);
            NotifyChanged(owner);
        }
    }

    /// <summary>Gives the property a value of its own in the place of its source, if it has one.</summary>
    /// <param name="owner">The object.</param>
    /// <param name="value">The value. It has the type of the property.</param>
    internal void SetOwnValue(object owner, BindableSlot value)
    {
        ref var storage = ref _storage!(owner);
        var source = storage.GetBoundSource(owner, Id);
        if (source.IsEmpty)
        {
            WriteProperty(owner, value);
            return;
        }

        TellBeforeChange(owner);
        storage.SetBoundSource(owner, this, Id, default);
        var version = storage.GetVersion(owner, Id);
        var context = ReactiveContext.Current;
        (context.LeavingOwner, context.LeavingId) = (owner, Id);
        try
        {
            // Before anybody is told: a run that is marked can throw.
            WriteProperty(owner, value);
        }
        catch when (storage.GetVersion(owner, Id) == version)
        {
            // The property has not got the value, because it cannot be compared with the one of before.
            storage.SetBoundSource(owner, this, Id, source);
            throw;
        }
        finally
        {
            context.LeavingOwner = null;
        }

        // An equal value was not told, but the property has another source.
        if (storage.GetVersion(owner, Id) == version)
        {
            NotifyChanged(owner);
        }
    }

    /// <summary>Sets the source without any check for a loop. With an empty one the property has the value of its own that it had before.</summary>
    internal void SetSource(object owner, Binding source)
    {
        ref var storage = ref _storage!(owner);
        storage.VerifyAccess(owner);
        TellBeforeChange(owner);
        storage.SetBoundSource(owner, this, Id, source);
        NotifyChanged(owner);
    }

    /// <summary>
    /// Tells the listener of the thread that the property is about to change. One that nobody has read has no entry, and is told only when it has a
    /// <see cref="Kind"/>: its object can have notified runs that read it.
    /// </summary>
    internal void TellBeforeChange(object owner)
    {
        if (!ChangeListener.IsAnyStarted)
        {
            return;
        }

        ref var storage = ref _storage!(owner);
        if (Kind != 0 && !storage.HasEntry(owner, Id))
        {
            ChangeListener.Writing(ReactiveContext.Current, new Binding(owner, this), Id);
        }
        else
        {
            storage.TellBeforeChange(owner, Id);
        }
    }

    /// <summary>Lets the object notify the runs that it knows, for a property with a <see cref="Kind"/>.</summary>
    internal void NotifyRuns(ReactiveContext context, object owner)
    {
        var property = Binding.Create(owner, this);
        var outer = context.StartToNotify();
        try
        {
            ((IRunNotifier)owner).NotifyRuns(property, Kind);
        }
        finally
        {
            context.EndToNotify(outer);
        }

        if (NotificationCheck.IsEnabled)
        {
            NotificationCheck.Verify(property);
        }
    }

    /// <summary>Reads the property into a slot of its type, like anybody who reads it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected void ReadProperty(object owner, BindableSlot value) => _access!(owner, value, isWrite: false);

    /// <summary>Writes the property from a slot of its type, like anybody who writes it.</summary>
    /// <exception cref="InvalidOperationException">The property is read-only.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected void WriteProperty(object owner, BindableSlot value)
    {
        if (IsReadOnly)
        {
            ThrowReadOnly(owner);
        }

        _access!(owner, value, isWrite: true);
    }

    [DoesNotReturn]
    private void ThrowReadOnly(object owner) => throw CreateReadOnlyException(owner);

    /// <summary>Marks what has read the property, when it has another source.</summary>
    private void NotifyChanged(object owner)
    {
        try
        {
            _storage!(owner).NotifyChanged(owner, Id);
        }
        finally
        {
            // Also when a listener or a run that was marked throws: no run must miss a change.
            if (Kind != 0)
            {
                NotifyRuns(ReactiveContext.Current, owner);
            }
        }
    }
}

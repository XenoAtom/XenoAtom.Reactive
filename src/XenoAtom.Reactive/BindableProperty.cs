// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.ComponentModel;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive;

/// <summary>
/// For generated code: gets the storage of an object.
/// </summary>
/// <param name="owner">The object.</param>
/// <returns>The storage.</returns>
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate ref BindableStorage BindableStorageGetter(object owner);

/// <summary>
/// The accessor of a <see cref="BindableAttribute"/> property. The generator creates it.
/// </summary>
/// <typeparam name="T">The type of the property.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class BindableProperty<T> : BindingAccessor<T>
{
    private readonly Func<object, T> _getter;
    private readonly Action<object, T>? _setter;
    private readonly BindableStorageGetter _storage;

    /// <summary>
    /// Initializes a new instance of the <see cref="BindableProperty{T}"/> class.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <param name="id">The number of the property in its storage.</param>
    /// <param name="storage">Gets the storage of an object.</param>
    /// <param name="getter">Gets the value of the property.</param>
    /// <param name="setter">Sets the value of the property, or <see langword="null"/> when it is read-only.</param>
    /// <param name="isCorrected">Whether a run can write the property after it has read it.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is not from 0 to 63.</exception>
    public BindableProperty(string name, int id, BindableStorageGetter storage, Func<object, T> getter, Action<object, T>? setter, bool isCorrected)
        : base(name, isReadOnly: setter is null, isCorrected)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(getter);
        ArgumentOutOfRangeException.ThrowIfNegative(id);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(id, 63);
        Id = id;
        _storage = storage;
        _getter = getter;
        _setter = setter;
    }

    /// <summary>
    /// Gets the number of the property in its storage.
    /// </summary>
    public int Id { get; }

    /// <summary>
    /// Gets a value indicating whether this is a property of a record, which cannot follow another value. The compiler copies and compares
    /// the fields of a record, and a property that follows another value does not use its field.
    /// </summary>
    public bool IsInRecord { get; init; }

    /// <summary>
    /// Gets the <see cref="BindableAttribute.Kind"/> of the property. When it is not 0, the object is an <see cref="IRunNotifier"/>.
    /// </summary>
    public int Kind { get; init; }

    internal override BindableProperty<T> Property => this;

    /// <inheritdoc/>
    public override T GetValue(object owner) => _getter(owner);

    /// <inheritdoc/>
    public override void SetValue(object owner, T value)
    {
        if (_setter is null)
        {
            throw CreateReadOnlyException(owner);
        }

        _setter(owner, value);
    }

    internal override bool TryLook(object owner, out T value)
    {
        var source = GetSource(owner);
        if (!source.IsEmpty)
        {
            return source.Accessor.TryLook(source.Owner, out value);
        }

        value = _getter(owner);
        return true;
    }

    /// <summary>Gets a value indicating whether an object has more than its values. Tests use it.</summary>
    internal bool HasTable(object owner) => _storage(owner).HasTable(owner);

    /// <summary>Gets a value indicating whether an object has something for the readers of this property. Tests use it.</summary>
    internal bool HasEntry(object owner) => _storage(owner).HasEntry(owner, Id);

    internal bool IsBound(object owner)
    {
        ref var storage = ref _storage(owner);
        storage.VerifyAccess(owner);
        return storage.IsBound(owner, Id);
    }

    internal void Bind(object owner, Source<T> source)
    {
        _storage(owner).VerifyAccess(owner);
        if (source.IsConstant)
        {
            SetOwnValue(owner, source.GetValue());
            return;
        }

        // Following the sources ends at a property with a value of its own, or comes back here.
        var target = new Binding<T>(owner, this);
        for (var next = source.Binding; !next.IsEmpty; next = next.Accessor.Property?.GetSource(next.Owner) ?? default)
        {
            if (next == target)
            {
                throw new InvalidOperationException($"{target} cannot follow {source.Binding}, which follows {target} itself.");
            }
        }

        if (GetSource(owner) != source.Binding)
        {
            ref var storage = ref _storage(owner);
            TellBeforeChange(owner);
            storage.SetBoundSource(owner, this, Id, source.Binding);
            NotifyChanged(owner);
        }
    }

    internal void Unbind(object owner)
    {
        if (IsBound(owner))
        {
            SetOwnValue(owner, new Binding<T>(owner, this).Peek());
        }
    }

    /// <summary>Gives the property a value of its own in the place of its source, if it has one.</summary>
    private void SetOwnValue(object owner, T value)
    {
        ref var storage = ref _storage(owner);
        var source = storage.GetBoundSource(owner, Id);
        if (source.IsEmpty)
        {
            SetValue(owner, value);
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
            SetValue(owner, value);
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

        ref var storage = ref _storage(owner);
        if (Kind != 0 && !storage.HasEntry(owner, Id))
        {
            ChangeListener.Writing(ReactiveContext.Current, new Binding(owner, this), Id);
        }
        else
        {
            storage.TellBeforeChange(owner, Id);
        }
    }

    /// <summary>Marks what has read the property, when it has another source.</summary>
    private void NotifyChanged(object owner)
    {
        try
        {
            _storage(owner).NotifyChanged(owner, Id);
        }
        finally
        {
            // Also when a listener or a run that was marked throws: no run must miss a change.
            if (Kind != 0)
            {
                NotifyRuns(owner);
            }
        }
    }

    /// <summary>Lets the object notify the runs that it knows, for a property with a <see cref="Kind"/>.</summary>
    internal void NotifyRuns(object owner)
    {
        var property = new Binding(owner, this);
        var context = ReactiveContext.Current;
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

    /// <summary>Sets the source without any check for a loop. With an empty one the property has the value of its own that it had before.</summary>
    internal void SetSource(object owner, Binding<T> source)
    {
        ref var storage = ref _storage(owner);
        storage.VerifyAccess(owner);
        TellBeforeChange(owner);
        storage.SetBoundSource(owner, this, Id, source);
        NotifyChanged(owner);
    }

    internal override Binding GetBoundSource(object owner)
    {
        ref var storage = ref _storage(owner);
        storage.VerifyAccess(owner);
        return storage.GetBoundSource(owner, Id);
    }

    internal Binding<T> GetSource(object owner)
    {
        var source = GetBoundSource(owner);
        return source.IsEmpty ? default : new Binding<T>(source.Owner, (BindingAccessor<T>)source.Accessor);
    }
}

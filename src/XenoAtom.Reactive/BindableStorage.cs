// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive;

/// <summary>
/// For generated code: the field that a class with <see cref="BindableAttribute"/> properties has for the readers of up to 64 of them.
/// </summary>
/// <remarks>
/// It is the size of a reference. Each class of a hierarchy that declares bindable properties has one of its own, so that a base class of
/// another assembly can get new properties. All values of this type are equal, so that a record compares its properties only.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct BindableStorage : IEquatable<BindableStorage>
{
    private BindableTable? _table;

    /// <summary>
    /// Creates the storage of a new object. A run that creates an object does not depend on it.
    /// </summary>
    /// <returns>The storage.</returns>
    public static BindableStorage Create() => new() { _table = ReactiveContext.Current.GetTableOfNewObject() };

    /// <summary>
    /// Checks the thread and records the read of a property.
    /// </summary>
    /// <param name="owner">The object that has this storage.</param>
    /// <param name="id">The number of the property in this storage.</param>
    /// <returns><see langword="false"/> when <see cref="Read"/> has to do it, which also says which value the property has.</returns>
    /// <exception cref="InvalidOperationException">The object belongs to another thread.</exception>
    public readonly bool TryRead(object owner, int id)
    {
        var context = ReactiveContext.Current;
        var table = _table;
        if (table is null)
        {
            return context.Tracker is null;
        }

        return table.BelongsTo(context) || (context.Tracker is null && table.HasAccess(context))
            ? TryRead(context, owner, table, id)
            : false;
    }

    /// <summary>
    /// Checks the thread and records the read of a property of an object that knows its dispatcher.
    /// </summary>
    /// <param name="owner">The object that has this storage.</param>
    /// <param name="id">The number of the property in this storage.</param>
    /// <returns><see langword="false"/> when <see cref="Read"/> has to do it, which also says which value the property has.</returns>
    /// <exception cref="InvalidOperationException">The object belongs to another thread.</exception>
    public readonly bool TryRead(DispatcherObject owner, int id)
    {
        var context = ReactiveContext.Current;
        var table = _table;
        if (!(owner.BelongsTo(context) || (context.Tracker is null && owner.HasAccess(context))))
        {
            return false;
        }

        return table is null ? context.Tracker is null : TryRead(context, owner, table, id);
    }

    /// <summary>
    /// Checks the thread and records the read of a property.
    /// </summary>
    /// <typeparam name="T">The type of the property.</typeparam>
    /// <param name="owner">The object that has this storage.</param>
    /// <param name="value">The value that the object has for the property.</param>
    /// <param name="property">The property.</param>
    /// <returns>The value of the property, which is another one when the property follows a source.</returns>
    /// <exception cref="InvalidOperationException">The object belongs to another thread.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public T Read<T>(object owner, T value, BindableProperty<T> property)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(property);
        var context = ReactiveContext.Current;

        // Before anything changes for a thread that cannot use the object.
        (owner as DispatcherObject)?.VerifyAccess(context);
        var run = context.Tracker;
        if (run is null && GetTable(owner) is null)
        {
            return value;
        }

        if (run is not null && _table is { Owner: null } shared && run.HasCreated(shared, context))
        {
            // The run does not depend on what it has created, so it needs no table for it.
            (owner as DispatcherObject)?.Acquire(context);
            return value;
        }

        var table = GetOrCreateTable(owner);
        if (run is null)
        {
            table.ThreadOwner.VerifyAccess(context);
        }
        else
        {
            // A property that follows another one is a dependency too: it can get another source.
            table.ThreadOwner.Acquire(context);
            table.EnsureEntry(property.Id, property);
            run.Read(context, table.ThreadOwner, table, property.Id);
        }

        var source = table.HasBoundProperties ? table.GetBoundSource(property.Id) : default;
        return source.IsEmpty ? value : ((BindingAccessor<T>)source.Accessor).GetValue(source.Owner);
    }

    /// <summary>
    /// Checks the thread and records the read of a property with a <see cref="BindableAttribute.Kind"/>.
    /// </summary>
    /// <typeparam name="T">The type of the property.</typeparam>
    /// <param name="owner">The object that has this storage.</param>
    /// <param name="value">The value that the object has for the property.</param>
    /// <param name="property">The property.</param>
    /// <returns>The value of the property, which is another one when the property follows a source.</returns>
    /// <exception cref="InvalidOperationException">The object belongs to another thread.</exception>
    public T ReadOfKind<T>(object owner, T value, BindableProperty<T> property)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(property);
        var context = ReactiveContext.Current;
        var run = context.Tracker;
        if (run is null or ComputedRun)
        {
            // Also the function of a computed value is recorded, whatever the object says: whoever reads the value depends on what the function has read.
            return ReadRecorded(owner, value, property);
        }

        // Before code of others: another thread must not come further.
        Acquire(context, owner);
        if (run.IsDisposed || !((IRunNotifier)owner).Notifies(run, property.Kind))
        {
            return ReadRecorded(owner, value, property);
        }

        run.AddUnrecordedRead();
        if (NotificationCheck.IsEnabled)
        {
            NotificationCheck.Read(run, new Binding(owner, property));
        }

        // Nobody has to remember this read. But the run depends on the source, which knows nothing about the object.
        var source = GetTable(owner) is { HasBoundProperties: true } table ? table.GetBoundSource(property.Id) : default;
        return source.IsEmpty ? value : ((BindingAccessor<T>)source.Accessor).GetValue(source.Owner);
    }

    /// <summary>
    /// Sets the value of a property and marks the runs that have read it.
    /// </summary>
    /// <typeparam name="T">The type of the property.</typeparam>
    /// <param name="owner">The object that has this storage.</param>
    /// <param name="id">The number of the property in this storage.</param>
    /// <param name="field">The field of the property.</param>
    /// <param name="value">The new value.</param>
    /// <param name="name">The name of the property. The compiler sets it.</param>
    /// <exception cref="InvalidOperationException">
    /// The object belongs to another thread, the current run cannot write the property, or the property follows a source that is read-only.
    /// </exception>
    public readonly void Write<T>(object owner, int id, ref T field, T value, [CallerMemberName] string? name = null)
    {
        var context = ReactiveContext.Current;
        var table = _table;
        if (table is not null && !table.HasAccess(context) && ReferenceEquals(table.Owner, owner))
        {
            table.VerifyAccess(context);
        }

        Write(context, table, owner, id, ref field, value, name);
    }

    /// <summary>
    /// Sets the value of a property of an object that knows its dispatcher, and marks the runs that have read it.
    /// </summary>
    /// <inheritdoc cref="Write{T}(object, int, ref T, T, string)"/>
    public readonly void Write<T>(DispatcherObject owner, int id, ref T field, T value, [CallerMemberName] string? name = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var context = ReactiveContext.Current;
        owner.VerifyAccess(context);
        Write(context, _table, owner, id, ref field, value, name);
    }

    /// <summary>
    /// Sets the value of a property of a record, and marks the runs that have read it. The compiler makes copies of a record without
    /// telling anybody. So a run that only reads can write to one that nobody has read yet: it may be a copy that the run has just made.
    /// </summary>
    /// <inheritdoc cref="Write{T}(object, int, ref T, T, string)"/>
    public void WriteInRecord<T>(object owner, int id, ref T field, T value, [CallerMemberName] string? name = null)
    {
        var table = _table;
        if (table is not null && ReferenceEquals(table.Owner, owner))
        {
            Write(owner, id, ref field, value, name);
            return;
        }

        if (table is { Owner: not null })
        {
            // The table of the original, which must not stay in memory with its copy.
            _table = null;
        }

        field = value;
    }

    /// <summary>
    /// Sets the value of a property with a <see cref="BindableAttribute.Kind"/>, marks the runs that have read it, and lets the object notify its own.
    /// </summary>
    /// <typeparam name="T">The type of the property.</typeparam>
    /// <param name="owner">The object that has this storage.</param>
    /// <param name="field">The field of the property.</param>
    /// <param name="value">The new value.</param>
    /// <param name="property">The property.</param>
    /// <exception cref="InvalidOperationException">
    /// The object belongs to another thread, the current run cannot write the property, or the property follows a source that is read-only.
    /// </exception>
    public readonly void WriteOfKind<T>(object owner, ref T field, T value, BindableProperty<T> property)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(property);
        VerifyAccess(owner);
        var table = GetTable(owner);
        if (table is { HasBoundProperties: true } && !table.GetBoundSource(property.Id).IsEmpty)
        {
            // The source notifies those who depend on it.
            Write(owner, property.Id, ref field, value, property.Name);
            return;
        }

        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        var context = ReactiveContext.Current;
        context.Running?.VerifyWrite(context, _table, property.Id, property.IsCorrected, owner, property.Name);
        property.TellBeforeChange(owner);
        field = value;

        // The listener can have been the first one that reads the property.
        table = GetTable(owner);
        try
        {
            if (table is not null && table.HasEntry(property.Id))
            {
                table.NotifyChanged(context, property.Id);
            }
            else if (ChangeListener.IsAnyStarted)
            {
                ChangeListener.Written(context, new Binding(owner, property));
            }
        }
        finally
        {
            // Also when a listener or a run that was marked throws: no run must miss a change.
            property.NotifyRuns(owner);
        }
    }

    /// <summary>
    /// All values of this type are equal, because they are no part of the value of an object.
    /// </summary>
    /// <param name="other">Another value.</param>
    /// <returns><see langword="true"/>.</returns>
    public readonly bool Equals(BindableStorage other) => true;

    /// <inheritdoc/>
    public override readonly bool Equals(object? obj) => obj is BindableStorage;

    /// <inheritdoc/>
    public override readonly int GetHashCode() => 0;

    /// <summary>Compares two values, which are always equal.</summary>
    /// <param name="left">The first one.</param>
    /// <param name="right">The second one.</param>
    /// <returns><see langword="true"/>.</returns>
    public static bool operator ==(BindableStorage left, BindableStorage right) => true;

    /// <summary>Compares two values, which are always equal.</summary>
    /// <param name="left">The first one.</param>
    /// <param name="right">The second one.</param>
    /// <returns><see langword="false"/>.</returns>
    public static bool operator !=(BindableStorage left, BindableStorage right) => false;

    /// <summary>Checks that the calling thread can use the properties of an object.</summary>
    internal readonly void VerifyAccess(object owner) => (owner as DispatcherObject ?? GetTable(owner))?.VerifyAccess(ReactiveContext.Current);

    /// <summary>Gets a value indicating whether an object has a table, which it needs for readers and bound properties.</summary>
    internal readonly bool HasTable(object owner) => GetTable(owner) is not null;

    /// <summary>Gets a value indicating whether an object has something for the readers of a property.</summary>
    internal readonly bool HasEntry(object owner, int id) => GetTable(owner)?.HasEntry(id) == true;

    /// <summary>Gets a value indicating whether a property follows another one.</summary>
    internal readonly bool IsBound(object owner, int id) => GetTable(owner) is { } table && !table.GetBoundSource(id).IsEmpty;

    /// <summary>Gets the property that another one follows. It is empty when the property has a value of its own.</summary>
    internal readonly Binding GetBoundSource(object owner, int id) => GetTable(owner)?.GetBoundSource(id) ?? default;

    /// <summary>Gets the number of changes of a property that has an entry.</summary>
    internal readonly int GetVersion(object owner, int id) => GetTable(owner)!.GetEntry(id).Version;

    /// <summary>
    /// Makes a property follow another one, or none when the source is empty. Call <see cref="VerifyAccess"/> before, and
    /// <see cref="NotifyChanged"/> when the object is ready for whoever is told about it.
    /// </summary>
    internal void SetBoundSource(object owner, BindingAccessor property, int id, Binding source)
    {
        var context = ReactiveContext.Current;
        var table = GetOrCreateTable(owner);
        table.EnsureEntry(id, property);
        context.Running?.VerifyWrite(context, table, id, property.IsCorrected, owner, property.Name);
        table.SetBoundSource(id, source);
    }

    /// <summary>Tells the listener of the thread that a property is about to change, unless it has no entry.</summary>
    internal readonly void TellBeforeChange(object owner, int id) => GetTable(owner)?.TellBeforeChange(ReactiveContext.Current, id);

    /// <summary>Marks what has read a property that has an entry.</summary>
    internal readonly void NotifyChanged(object owner, int id) => GetTable(owner)!.NotifyChanged(ReactiveContext.Current, id);

    /// <summary>Reads a property like one without a <see cref="BindableAttribute.Kind"/>.</summary>
    private T ReadRecorded<T>(object owner, T value, BindableProperty<T> property)
    {
        var isRead = owner is DispatcherObject known ? TryRead(known, property.Id) : TryRead(owner, property.Id);
        return isRead ? value : Read(owner, value, property);
    }

    /// <summary>Checks the thread, and gives an object to the dispatcher that runs on it. One that knows no dispatcher has a table for this.</summary>
    /// <exception cref="InvalidOperationException">The object belongs to another thread.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Acquire(ReactiveContext context, object owner) => (owner as DispatcherObject ?? GetOrCreateTable(owner).ThreadOwner).Acquire(context);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryRead(ReactiveContext context, object owner, BindableTable table, int id)
    {
        if (table.HasBoundProperties)
        {
            return false;
        }

        return context.Tracker is not { } run || (ReferenceEquals(table.Owner, owner) && run.TryReadAgain(table, id));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Write<T>(ReactiveContext context, BindableTable? table, object owner, int id, ref T field, T value, string? name)
    {
        if (table is not null && (context.Running is not null || table.HasBoundProperties || !ReferenceEquals(table.Owner, owner)))
        {
            WriteSlow(context, table, owner, id, ref field, value, name);
            return;
        }

        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        context.Running?.VerifyWrite(context, source: null, id, isCorrected: false, owner, name);
        if (table is not null && table.HasEntry(id))
        {
            table.TellBeforeChange(context, id);
            field = value;
            table.NotifyChanged(context, id);
            return;
        }

        field = value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteSlow<T>(ReactiveContext context, BindableTable table, object owner, int id, ref T field, T value, string? name)
    {
        // The table of another object: the owner was copied, and nobody has read the copy yet.
        var isCopy = table.Owner is not null && !ReferenceEquals(table.Owner, owner);
        if (!isCopy && table.HasBoundProperties && table.GetBoundSource(id) is { IsEmpty: false } source)
        {
            if (source.Accessor.IsReadOnly)
            {
                throw new InvalidOperationException(
                    $"{Diagnostics.Describe(owner, name)} follows {source}, which is read-only. Call Unbind on its binding before setting a value.");
            }

            ((BindingAccessor<T>)source.Accessor).SetValue(source.Owner, value);
            return;
        }

        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        var hasEntry = !isCopy && table.HasEntry(id);
        if (!isCopy)
        {
            // Nobody has read a copy, and most often it is the run that has made it.
            context.Running?.VerifyWrite(context, table, id, hasEntry && table.GetAccessor(id).IsCorrected, owner, name);
        }

        if (hasEntry)
        {
            table.TellBeforeChange(context, id);
        }

        field = value;
        if (hasEntry)
        {
            table.NotifyChanged(context, id);
        }
    }

    private readonly BindableTable? GetTable(object owner) => _table is { } table && ReferenceEquals(table.Owner, owner) ? table : null;

    private BindableTable GetOrCreateTable(object owner)
    {
        var table = _table;
        if (table is not null && ReferenceEquals(table.Owner, owner))
        {
            return table;
        }

        // A new object keeps the number of the run that has created it. A copy of an object has been given the table of the other one.
        var created = new BindableTable(owner, table is { Owner: null } ? table.CreatedAt : 0);
        var previous = Interlocked.CompareExchange(ref _table, created, table);
        return ReferenceEquals(previous, table) ? created : previous!;
    }
}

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
    /// <returns><see langword="false"/> when <see cref="Read{T}(object, T, BindableProperty{T})"/> has to do it, which also says which value the property has.</returns>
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
    /// <returns><see langword="false"/> when <see cref="Read{T}(object, T, BindableProperty{T})"/> has to do it, which also says which value the property has.</returns>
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
        _table?.AssertType(property);
        Read(owner, BindableSlot.Of(ref value), property);
        return value;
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
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T ReadOfKind<T>(object owner, T value, BindableProperty<T> property) => RecordOfKind(owner, property) ? ReadSource(owner, value, property) : value;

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
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void Write<T>(object owner, int id, ref T field, T value, [CallerMemberName] string? name = null)
    {
        var context = ReactiveContext.Current;
        var table = _table;
        if (table is null && context.Running is null)
        {
            // Nobody knows the object. This is the only part that is in the code of each property.
            if (!EqualityComparer<T>.Default.Equals(field, value))
            {
                field = value;
            }

            return;
        }

        if (!TryWrite(context, table, owner, id, ref field, value))
        {
            WriteSlow(context, table, owner, id, ref field, value, name);
        }
    }

    /// <summary>
    /// Sets the value of a property of an object that knows its dispatcher, and marks the runs that have read it.
    /// </summary>
    /// <inheritdoc cref="Write{T}(object, int, ref T, T, string)"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void Write<T>(DispatcherObject owner, int id, ref T field, T value, [CallerMemberName] string? name = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var context = ReactiveContext.Current;
        owner.VerifyAccess(context);
        var table = _table;
        if (table is null && context.Running is null)
        {
            if (!EqualityComparer<T>.Default.Equals(field, value))
            {
                field = value;
            }

            return;
        }

        if (!TryWrite(context, table, owner, id, ref field, value))
        {
            WriteSlow(context, table, owner, id, ref field, value, name);
        }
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
    [MethodImpl(MethodImplOptions.NoInlining)]
    public readonly void WriteOfKind<T>(object owner, ref T field, T value, BindableProperty<T> property)
    {
        var context = ReactiveContext.Current;
        if (VerifyAccessOfKind(context, owner, property))
        {
            // The source notifies those who depend on it. The copy lets the value stay in a register.
            var copy = value;
            if (TryWriteToSource(context, _table, owner, property.Id, property.Name, BindableSlot.Of(ref copy)))
            {
                return;
            }
        }

        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        if (context.Running is not null || ChangeListener.IsAnyStarted)
        {
            StartToWrite(context, owner, property);
        }

        field = value;
        EndToWrite(context, owner, property);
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

    /// <summary>Does what <see cref="Read"/> does for any type.</summary>
    /// <param name="owner">The object that has this storage.</param>
    /// <param name="value">The value that the object has for the property. It gets the one of the source when the property follows one.</param>
    /// <param name="property">The property.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Read(object owner, BindableSlot value, BindingAccessor property)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(property);
        var context = ReactiveContext.Current;
        if (Record(context, owner, property))
        {
            GetTable(owner)?.ReadSource(context, property.Id, value);
        }
    }

    /// <summary>Checks the thread and records the read of a property.</summary>
    /// <returns>Whether the property may follow a source, which has the value then.</returns>
    private bool Record(ReactiveContext context, object owner, BindingAccessor property)
    {
        // Before anything changes for a thread that cannot use the object.
        (owner as DispatcherObject)?.VerifyAccess(context);
        var run = context.Tracker;
        if (run is null && GetTable(owner) is null)
        {
            return false;
        }

        if (run is not null && _table is { Owner: null } shared && run.HasCreated(shared, context))
        {
            // The run does not depend on what it has created, so it needs no table for it.
            (owner as DispatcherObject)?.Acquire(context);
            return false;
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

        return table.HasBoundProperties;
    }

    /// <summary>Gets the value of the source of a property.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private readonly T ReadSource<T>(object owner, T value, BindableProperty<T> property)
    {
        GetTable(owner)?.ReadSource(ReactiveContext.Current, property.Id, BindableSlot.Of(ref value));
        return value;
    }

    /// <summary>The part of <see cref="ReadOfKind"/> for any type: checks the thread and records the read.</summary>
    /// <returns>Whether the property may follow a source, which has the value then.</returns>
    private bool RecordOfKind(object owner, BindingAccessor property)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(property);
        var context = ReactiveContext.Current;
        var run = context.Tracker;
        if (run is null && owner is DispatcherObject reader && reader.HasAccess(context) && _table is null or { HasBoundProperties: false })
        {
            return false;
        }

        if (run is not (null or ComputedRun))
        {
            // Before code of others: another thread must not come further.
            Acquire(context, owner);
            if (!run.IsDisposed && ((IRunNotifier)owner).Notifies(run, property.Kind))
            {
                run.AddUnrecordedRead();
                if (NotificationCheck.IsEnabled)
                {
                    NotificationCheck.Read(run, new Binding(owner, property));
                }

                // Nobody has to remember this read. But the run depends on the source, which knows nothing about the object.
                return GetTable(owner) is { HasBoundProperties: true };
            }
        }

        // Like a property without a kind. Also the function of a computed value is recorded, whatever the object says: whoever reads the value depends on what
        // the function has read.
        var isRead = owner is DispatcherObject known ? TryRead(known, property.Id) : TryRead(owner, property.Id);
        return !isRead && Record(context, owner, property);
    }

    /// <summary>The first part of <see cref="WriteOfKind"/>: checks the thread.</summary>
    /// <returns>Whether the property may follow a source, which gets the value then.</returns>
    /// <exception cref="InvalidOperationException">The object belongs to another thread.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private readonly bool VerifyAccessOfKind(ReactiveContext context, object owner, BindingAccessor property)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(property);
        var table = GetTable(owner);
        (owner as DispatcherObject ?? table)?.VerifyAccess(context);
        return table is { HasBoundProperties: true };
    }

    /// <summary>The part of <see cref="WriteOfKind"/> before the field gets another value: in a run, or with a listener.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private readonly void StartToWrite(ReactiveContext context, object owner, BindingAccessor property)
    {
        context.Running?.VerifyWrite(context, _table, property.Id, property.IsCorrected, owner, property.Name);
        property.TellBeforeChange(owner);
    }

    /// <summary>The part of <see cref="WriteOfKind"/> after the field has got another value.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private readonly void EndToWrite(ReactiveContext context, object owner, BindingAccessor property)
    {
        // The listener can have been the first one that reads the property.
        var table = GetTable(owner);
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
            property.NotifyRuns(context, owner);
        }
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

    /// <summary>Writes in the most frequent case: outside of runs, to an object that somebody has read, and without anything special.</summary>
    /// <returns><see langword="false"/> when <see cref="WriteSlow"/> has to do it.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryWrite<T>(ReactiveContext context, BindableTable? table, object owner, int id, ref T field, T value)
    {
        if (table is null
            || context.Running is not null
            || table.HasBoundProperties
            || !ReferenceEquals(table.Owner, owner)
            || !table.HasAccess(context)
            || ChangeListener.IsAnyStarted)
        {
            return false;
        }

        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            // The comparison is code of an app, and can have started a listener.
            table.TellBeforeChange(context, id);
            field = value;
            if (table.HasEntry(id))
            {
                table.NotifyChanged(context, id);
            }
        }

        return true;
    }

    /// <summary>Writes in any case. Only few lines depend on the type, because NativeAOT compiles this method again for each value type.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteSlow<T>(ReactiveContext context, BindableTable? table, object owner, int id, ref T field, T value, string? name)
    {
        table?.AssertType<T>(id);

        // The copy lets the value stay in a register.
        var copy = value;
        if (TryWriteToSource(context, table, owner, id, name, BindableSlot.Of(ref copy)) || EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        var hasEntry = VerifyWrite(context, table, owner, id, name);
        if (hasEntry)
        {
            table!.TellBeforeChange(context, id);
        }

        field = value;
        if (hasEntry)
        {
            table!.NotifyChanged(context, id);
        }
    }

    /// <summary>Checks the thread, and writes to the source of a property when it follows one.</summary>
    /// <returns><see langword="false"/> when the property has a value of its own.</returns>
    /// <exception cref="InvalidOperationException">The object belongs to another thread, or the source is read-only.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryWriteToSource(ReactiveContext context, BindableTable? table, object owner, int id, string? name, BindableSlot value)
    {
        if (table is null || !ReferenceEquals(table.Owner, owner))
        {
            return false;
        }

        table.VerifyAccess(context);
        if (table.GetBoundSource(id) is not { IsEmpty: false } source)
        {
            return false;
        }

        if (source.Accessor.IsReadOnly)
        {
            throw new InvalidOperationException(
                $"{Diagnostics.Describe(owner, name)} follows {source}, which is read-only. Call Unbind on its binding before setting a value.");
        }

        source.Accessor.WriteFrom(context, source.Owner, value);
        return true;
    }

    /// <summary>Checks that the running run, if any, can write a property.</summary>
    /// <returns>Whether the property has an entry, so that somebody has to be told about the write.</returns>
    /// <exception cref="InvalidOperationException">The run only reads, or has read the property before.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool VerifyWrite(ReactiveContext context, BindableTable? table, object owner, int id, string? name)
    {
        if (table is not null && IsOfOriginal(table, owner))
        {
            // Nobody has read a copy, and most often it is the run that has made it.
            return false;
        }

        var hasEntry = table is not null && table.HasEntry(id);
        context.Running?.VerifyWrite(context, table, id, hasEntry && table!.GetAccessor(id).IsCorrected, owner, name);
        return hasEntry;
    }

    /// <summary>Gets a value indicating whether a table is the one of another object: the owner was copied, and nobody has read the copy yet.</summary>
    private static bool IsOfOriginal(BindableTable table, object owner) => table.Owner is not null && !ReferenceEquals(table.Owner, owner);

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

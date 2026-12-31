// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace XenoAtom.Reactive;

/// <summary>
/// Reads and writes one property of any object that has it.
/// </summary>
public abstract partial class BindingAccessor
{
    private readonly string? _name;

    /// <summary>
    /// Creates the accessor of a value, whose name is <c>Value</c>. It has no field with a reference: NativeAOT then creates the object when it compiles, and
    /// the type of the accessor, which is generic, needs no static constructor.
    /// </summary>
    private protected BindingAccessor(bool isReadOnly, bool isCorrected)
    {
        IsReadOnly = isReadOnly;
        IsCorrected = isCorrected;
    }

    private protected BindingAccessor(string name, bool isReadOnly, bool isCorrected)
    {
        ArgumentNullException.ThrowIfNull(name);
        _name = name;
        IsReadOnly = isReadOnly;
        IsCorrected = isCorrected;
    }

    /// <summary>
    /// Gets the name of the property.
    /// </summary>
    public string Name => _name ?? "Value";

    /// <summary>
    /// Gets a value indicating whether the property itself can only be read through a binding. To ask whether a write succeeds, also when
    /// the property follows another value, see <see cref="Binding.CanWrite"/>.
    /// </summary>
    public bool IsReadOnly { get; }

    /// <summary>
    /// Gets a value indicating whether a run can write the property after it has read it. See <see cref="BindableAttribute.IsCorrected"/>.
    /// </summary>
    public bool IsCorrected { get; }

    /// <summary>Gets the value of any type as it is now. Nothing is computed, received or loaded for it.</summary>
    /// <returns><see langword="false"/> when there is no value yet.</returns>
    internal abstract bool TryLookAsObject(object owner, out object? value);

    /// <summary>Reads the property into a slot of its type, as <see cref="BindingAccessor{T}.GetValue"/> does.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ReadTo(ReactiveContext context, object owner, BindableSlot value)
    {
        if (IsProperty)
        {
            _access(owner, value, isWrite: false);
        }
        else
        {
            AccessOther(context, owner, value, isWrite: false);
        }
    }

    /// <summary>Reads the property into a slot of its type, without making the current run depend on it.</summary>
    internal void Peek(object owner, BindableSlot value)
    {
        using (Run.Untracked())
        {
            ReadTo(ReactiveContext.Current, owner, value);
        }
    }

    /// <summary>Writes the property from a slot of its type, as <see cref="BindingAccessor{T}.SetValue"/> does.</summary>
    /// <exception cref="InvalidOperationException">The property is read-only.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void WriteFrom(ReactiveContext context, object owner, BindableSlot value)
    {
        if (IsProperty)
        {
            WriteProperty(owner, value);
        }
        else
        {
            AccessOther(context, owner, value, isWrite: true);
        }
    }

    /// <summary>Reads or writes what is no <see cref="BindableProperty{T}"/>. Nothing can follow the items of a list, which have no type here.</summary>
    /// <param name="context">The context of the calling thread.</param>
    /// <param name="owner">The object.</param>
    /// <param name="value">Gets the value, or has the one to write.</param>
    /// <param name="isWrite">Whether to write.</param>
    private protected virtual void AccessOther(ReactiveContext context, object owner, BindableSlot value, bool isWrite) => ThrowNoOther();

    [DoesNotReturn]
    private protected static void ThrowNoOther() => throw new UnreachableException();

    /// <summary>
    /// Returns the name of the property.
    /// </summary>
    /// <returns>The name.</returns>
    public override string ToString() => Name;

    private protected InvalidOperationException CreateReadOnlyException(object owner)
        => new($"{Diagnostics.Describe(owner, Name)} is read-only.");

    /// <summary>The boxed values of the most frequent write of a user interface, such as the one when the pointer comes over a button.</summary>
    private protected static class Boxed
    {
        public static readonly object True = true;
        public static readonly object False = false;
    }
}

/// <summary>
/// Reads and writes one property of any object that has it.
/// </summary>
/// <typeparam name="T">The type of the property.</typeparam>
/// <remarks>
/// The generator writes one for each <see cref="BindableAttribute"/> property. Derive from this class for a binding that converts a
/// value, or that reads something else than a property.
/// </remarks>
public abstract class BindingAccessor<T> : BindingAccessor
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BindingAccessor{T}"/> class.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <param name="isReadOnly">Whether the property can only be read.</param>
    /// <param name="isCorrected">Whether a run can write the property after it has read it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    protected BindingAccessor(string name, bool isReadOnly, bool isCorrected) : base(name, isReadOnly, isCorrected)
    {
    }

    /// <inheritdoc cref="BindingAccessor(bool, bool)"/>
    private protected BindingAccessor(bool isReadOnly, bool isCorrected) : base(isReadOnly, isCorrected)
    {
    }

    private protected BindingAccessor(string name, int id, BindableStorageGetter storage, BindableAccess access, bool isReadOnly, bool isCorrected)
        : base(name, id, storage, access, isReadOnly, isCorrected)
    {
    }

    /// <summary>
    /// Gets the value of the property. The current run depends on it.
    /// </summary>
    /// <param name="owner">The object that has the property.</param>
    /// <returns>The value.</returns>
    public abstract T GetValue(object owner);

    /// <summary>
    /// Sets the value of the property.
    /// </summary>
    /// <param name="owner">The object that has the property.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The property is read-only.</exception>
    public abstract void SetValue(object owner, T value);

    /// <summary>Gets the value as it is now. Nothing is computed, received or loaded for it.</summary>
    /// <returns><see langword="false"/> when there is no value yet.</returns>
    internal virtual bool TryLook(object owner, out T value)
    {
        value = GetValue(owner);
        return true;
    }

    // For a class of an app, and for what is rarely a source. The frequent ones override it: for a virtual call to the ones above the compiler guesses the
    // class, and the code is another one for each type.
    private protected override void AccessOther(ReactiveContext context, object owner, BindableSlot value, bool isWrite)
    {
        if (isWrite)
        {
            SetValue(owner, value.UnsafeGet<T>());
        }
        else
        {
            value.UnsafeSet<T>(GetValue(owner));
        }
    }

    internal sealed override bool TryLookAsObject(object owner, out object? value)
    {
        if (!TryLook(owner, out var typed))
        {
            value = null;
            return false;
        }

        value = typed is bool isTrue ? isTrue ? Boxed.True : Boxed.False : typed;
        return true;
    }
}

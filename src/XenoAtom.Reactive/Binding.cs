// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace XenoAtom.Reactive;

/// <summary>
/// One property of one object.
/// </summary>
public readonly struct Binding : IEquatable<Binding>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Binding"/> struct.
    /// </summary>
    /// <param name="owner">The object that has the property.</param>
    /// <param name="accessor">What reads and writes the property.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>. The empty binding is the default of this type.</exception>
    public Binding(object owner, BindingAccessor accessor)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(accessor);
        Owner = owner;
        Accessor = accessor;
    }

    /// <summary>
    /// Gets the object that has the property. It is <see langword="null"/> in an empty binding.
    /// </summary>
    public object Owner { get; private init; }

    /// <summary>
    /// Gets what reads and writes the property. It is <see langword="null"/> in an empty binding.
    /// </summary>
    public BindingAccessor Accessor { get; private init; }

    /// <summary>
    /// Gets a value indicating whether this is no property of any object.
    /// </summary>
    public bool IsEmpty => Accessor is null;

    /// <summary>
    /// Gets a value indicating whether the property itself can only be read through this binding. To ask whether this binding and the
    /// value it follows are writable, see <see cref="CanWrite"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The binding is empty.</exception>
    public bool IsReadOnly => GetAccessor().IsReadOnly;

    /// <summary>
    /// Gets a value indicating whether the property follows another one, see <see cref="Binding{T}.BindTo"/>. Asking this does not make the
    /// current run depend on the property.
    /// </summary>
    /// <exception cref="InvalidOperationException">The binding is empty, or the object belongs to another thread.</exception>
    public bool IsBound => GetAccessor().IsBound(Owner);

    /// <summary>
    /// Gets a value indicating whether this binding and the value that it follows, if any, are writable (not read-only).
    /// </summary>
    /// <remarks>
    /// This checks the binding chain only, not the write rules of the current run or exceptions thrown by a custom accessor. Asking this
    /// does not make the current run depend on the property, so a run can check it before writing and does not run again when the property
    /// is bound to something else unless it also reads the property.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty, or the object of the property, or of one that it follows, belongs to another thread.
    /// </exception>
    public bool CanWrite => GetAccessor().CanWrite(Owner);

    /// <summary>
    /// Compares two bindings: they are equal for the same property of the same object.
    /// </summary>
    /// <param name="other">The other binding.</param>
    /// <returns><see langword="true"/> when both are equal.</returns>
    public bool Equals(Binding other) => ReferenceEquals(Owner, other.Owner) && ReferenceEquals(Accessor, other.Accessor);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Binding other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
        => HashCode.Combine(RuntimeHelpers.GetHashCode(Owner), RuntimeHelpers.GetHashCode(Accessor));

    /// <summary>
    /// Describes the property, such as <c>Service.Memory</c>.
    /// </summary>
    /// <returns>The description.</returns>
    public override string ToString() => IsEmpty ? "" : Owner is ReactiveValue ? Diagnostics.Describe(Owner) : Diagnostics.Describe(Owner, Accessor.Name);

    /// <summary>Compares two bindings.</summary>
    /// <param name="left">The first one.</param>
    /// <param name="right">The second one.</param>
    /// <returns><see langword="true"/> when both are equal.</returns>
    public static bool operator ==(Binding left, Binding right) => left.Equals(right);

    /// <summary>Compares two bindings.</summary>
    /// <param name="left">The first one.</param>
    /// <param name="right">The second one.</param>
    /// <returns><see langword="true"/> when they are not equal.</returns>
    public static bool operator !=(Binding left, Binding right) => !left.Equals(right);

    /// <summary>Creates a binding of two values that were checked before. Both are <see langword="null"/> for an empty one.</summary>
    internal static Binding Create(object owner, BindingAccessor accessor) => new() { Owner = owner, Accessor = accessor };

    private BindingAccessor GetAccessor()
    {
        if (Accessor is null)
        {
            ThrowEmpty();
        }

        return Accessor;
    }

    /// <summary>Gets the accessor with the type of the property, which the caller knows. Without a cast, which has code for each type.</summary>
    internal BindingAccessor<T> GetAccessor<T>()
    {
        Debug.Assert(Accessor is BindingAccessor<T>);
        return Unsafe.As<BindingAccessor<T>>(Accessor);
    }

    /// <summary>Checks that this is a property that can follow another value.</summary>
    /// <exception cref="InvalidOperationException">The binding is empty, or the property cannot follow another value.</exception>
    internal void VerifyCanFollow()
    {
        if (IsEmpty)
        {
            ThrowEmpty();
        }

        if (Accessor.IsReadOnly || !Accessor.IsProperty)
        {
            throw new InvalidOperationException($"{this} cannot follow another value. Only a [Bindable] property with a setter can.");
        }

        if (Accessor.IsInRecord)
        {
            throw new InvalidOperationException(
                $"{this} cannot follow another value, because it is a property of a record. A copy of the record and == would not see this value.");
        }
    }

    /// <summary>Tells that an argument is an empty binding.</summary>
    [DoesNotReturn]
    internal static void ThrowEmpty(string argument) => throw new ArgumentException("The binding is empty.", argument);

    /// <summary>Tells that there is nothing to read or to write.</summary>
    [DoesNotReturn]
    internal static void ThrowEmpty() => throw new InvalidOperationException("The binding is empty.");
}

/// <summary>
/// One property of one object: something to read, to write, and to bind a control to.
/// </summary>
/// <typeparam name="T">The type of the property.</typeparam>
/// <param name="owner">The object that has the property.</param>
/// <param name="accessor">What reads and writes the property.</param>
/// <exception cref="ArgumentNullException">An argument is <see langword="null"/>. The empty binding is the default of this type.</exception>
/// <remarks>
/// <code>
/// Binding&lt;double&gt; limit = service.Bind.Limit;   // a [Bindable] property
/// Binding&lt;int&gt; count = new State&lt;int&gt;(0);
/// </code>
/// </remarks>
public readonly struct Binding<T>(object owner, BindingAccessor<T> accessor) : IEquatable<Binding<T>>
{
    /// <inheritdoc cref="Binding.Owner"/>
    public object Owner { get; } = owner ?? throw new ArgumentNullException(nameof(owner));

    /// <inheritdoc cref="Binding.Accessor"/>
    public BindingAccessor<T> Accessor { get; } = accessor ?? throw new ArgumentNullException(nameof(accessor));

    /// <inheritdoc cref="Binding.IsEmpty"/>
    public bool IsEmpty => Accessor is null;

    /// <summary>
    /// Gets a value indicating whether the property itself can only be read through this binding. To ask whether this binding and the
    /// value it follows are writable, see <see cref="CanWrite"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The binding is empty.</exception>
    public bool IsReadOnly => GetAccessor().IsReadOnly;

    /// <summary>
    /// Gets a value indicating whether the property follows another one, see <see cref="BindTo"/>. Asking this does not make the current
    /// run depend on the property.
    /// </summary>
    /// <exception cref="InvalidOperationException">The binding is empty, or the object belongs to another thread.</exception>
    public bool IsBound => GetAccessor().IsBound(Owner);

    /// <summary>
    /// Gets a value indicating whether this binding and the value that it follows, if any, are writable (not read-only).
    /// </summary>
    /// <remarks>
    /// This checks the binding chain only, not the write rules of the current run or exceptions thrown by a custom accessor. Asking this
    /// does not make the current run depend on the property, so a run can check it before writing and does not run again when the property
    /// is bound to something else unless it also reads the property.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty, or the object of the property, or of one that it follows, belongs to another thread.
    /// </exception>
    public bool CanWrite => GetAccessor().CanWrite(Owner);

    /// <summary>
    /// Gets the value of the property. The current run depends on it.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty, the object belongs to another thread, or a computed value reads itself.
    /// </exception>
    public T GetValue() => GetAccessor().GetValue(Owner);

    /// <summary>
    /// Gets the value of the property without making the current run depend on it.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty, the object belongs to another thread, or a computed value reads itself.
    /// </exception>
    public T Peek()
    {
        T value = default!;
        GetAccessor().Peek(Owner, BindableSlot.Of(ref value));
        return value;
    }

    /// <summary>
    /// Sets the value of the property.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty or read-only, the property follows a read-only source, the object belongs to another thread, or the current
    /// run cannot write the property.
    /// </exception>
    public void SetValue(T value) => GetAccessor().SetValue(Owner, value);

    /// <summary>
    /// Sets the value of the property when <see cref="CanWrite"/> is <see langword="true"/>. Otherwise nothing happens.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> when the value could be written, <see langword="false"/> when the property or what it follows is read-only.</returns>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty, the object (or one that it follows) belongs to another thread, or the current run cannot write the property.
    /// </exception>
    public bool TrySetValue(T value)
    {
        var accessor = GetAccessor();
        if (!accessor.CanWrite(Owner))
        {
            return false;
        }

        accessor.SetValue(Owner, value);
        return true;
    }

    /// <summary>
    /// Makes the property follow a source, in the place of its own value.
    /// </summary>
    /// <param name="source">
    /// A value, which the property gets once, or something to follow: another property, a <see cref="State{T}"/> or a
    /// <see cref="Computed{T}"/>.
    /// </param>
    /// <remarks>
    /// The property has no value of its own then. Reading it reads the source, and writing it writes the source, so both are the same at
    /// any time. A write throws when the source is read-only, such as a <see cref="Computed{T}"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty, the property cannot be bound, because it is read-only, in a record, or not a <see cref="BindableAttribute"/>
    /// property, the source follows this property itself, the object belongs to another thread, or the current run cannot write the property.
    /// </exception>
    public void BindTo(Source<T> source)
    {
        Binding property = this;
        property.VerifyCanFollow();
        var value = source.Constant;
        property.Accessor.Bind(property.Owner, source.Binding, BindableSlot.Of(ref value));
    }

    /// <summary>
    /// Ends the following of a source. The property keeps the last value. Nothing happens when it follows none.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty, the property cannot be bound, the object belongs to another thread, or the current run cannot write the property.
    /// </exception>
    public void Unbind()
    {
        // A copy: the function of the source can change the variable that this method was called on.
        Binding property = this;
        property.VerifyCanFollow();
        if (property.Accessor.IsBound(property.Owner))
        {
            T value = default!;
            property.Accessor.Peek(property.Owner, BindableSlot.Of(ref value));
            property.Accessor.SetOwnValue(property.Owner, BindableSlot.Of(ref value));
        }
    }

    /// <inheritdoc cref="Binding.Equals(Binding)"/>
    public bool Equals(Binding<T> other) => ((Binding)this).Equals(other);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is Binding<T> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => ((Binding)this).GetHashCode();

    /// <inheritdoc cref="Binding.ToString"/>
    public override string ToString() => ((Binding)this).ToString();

    /// <summary>
    /// Converts to a binding without the type of the property.
    /// </summary>
    /// <param name="binding">The binding.</param>
    public static implicit operator Binding(Binding<T> binding) => Binding.Create(binding.Owner, binding.Accessor);

    /// <inheritdoc cref="Binding.op_Equality"/>
    public static bool operator ==(Binding<T> left, Binding<T> right) => left.Equals(right);

    /// <inheritdoc cref="Binding.op_Inequality"/>
    public static bool operator !=(Binding<T> left, Binding<T> right) => !left.Equals(right);

    private BindingAccessor<T> GetAccessor()
    {
        if (Accessor is null)
        {
            Binding.ThrowEmpty();
        }

        return Accessor;
    }
}

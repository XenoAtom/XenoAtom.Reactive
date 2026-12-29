// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// One property of one object.
/// </summary>
/// <param name="owner">The object that has the property.</param>
/// <param name="accessor">What reads and writes the property.</param>
/// <exception cref="ArgumentNullException">An argument is <see langword="null"/>. The empty binding is the default of this type.</exception>
public readonly struct Binding(object owner, BindingAccessor accessor) : IEquatable<Binding>
{
    /// <summary>
    /// Gets the object that has the property. It is <see langword="null"/> in an empty binding.
    /// </summary>
    public object Owner { get; } = owner ?? throw new ArgumentNullException(nameof(owner));

    /// <summary>
    /// Gets what reads and writes the property. It is <see langword="null"/> in an empty binding.
    /// </summary>
    public BindingAccessor Accessor { get; } = accessor ?? throw new ArgumentNullException(nameof(accessor));

    /// <summary>
    /// Gets a value indicating whether this is no property of any object.
    /// </summary>
    public bool IsEmpty => Accessor is null;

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
        => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Owner), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Accessor));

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
    /// Gets a value indicating whether the property can only be read through this binding.
    /// </summary>
    /// <exception cref="InvalidOperationException">The binding is empty.</exception>
    public bool IsReadOnly => GetAccessor().IsReadOnly;

    /// <summary>
    /// Gets a value indicating whether the property follows another one, see <see cref="BindTo"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The binding is empty, or the object belongs to another thread.</exception>
    public bool IsBound => GetAccessor().Property?.IsBound(Owner) ?? false;

    /// <summary>
    /// Gets the value of the property. The current run depends on it.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The binding is empty, or the object belongs to another thread.</exception>
    public T GetValue() => GetAccessor().GetValue(Owner);

    /// <summary>
    /// Gets the value of the property without making the current run depend on it.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The binding is empty, or the object belongs to another thread.</exception>
    public T Peek()
    {
        using (Run.Untracked())
        {
            return GetValue();
        }
    }

    /// <summary>
    /// Sets the value of the property.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty or read-only, the object belongs to another thread, or the current run cannot write the property.
    /// </exception>
    public void SetValue(T value) => GetAccessor().SetValue(Owner, value);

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
    /// The property cannot be bound, because it is read-only, in a record, or not a <see cref="BindableAttribute"/> property, the source
    /// follows this property itself, the object belongs to another thread, or the current run cannot write the property.
    /// </exception>
    public void BindTo(Source<T> source) => GetProperty().Bind(Owner, source);

    /// <summary>
    /// Ends the following of a source. The property keeps the last value. Nothing happens when it follows none.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The property cannot be bound, the object belongs to another thread, or the current run cannot write the property.
    /// </exception>
    public void Unbind() => GetProperty().Unbind(Owner);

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
    public static implicit operator Binding(Binding<T> binding) => binding.IsEmpty ? default : new(binding.Owner, binding.Accessor);

    /// <inheritdoc cref="Binding.op_Equality"/>
    public static bool operator ==(Binding<T> left, Binding<T> right) => left.Equals(right);

    /// <inheritdoc cref="Binding.op_Inequality"/>
    public static bool operator !=(Binding<T> left, Binding<T> right) => !left.Equals(right);

    private BindingAccessor<T> GetAccessor() => Accessor ?? throw new InvalidOperationException("The binding is empty.");

    /// <summary>Gets the accessor of a property that can follow another value.</summary>
    /// <exception cref="InvalidOperationException">The binding is empty, or the property cannot follow another value.</exception>
    internal BindableProperty<T> GetProperty()
    {
        var accessor = GetAccessor();
        if (accessor.IsReadOnly || accessor.Property is not { } property)
        {
            throw new InvalidOperationException($"{this} cannot follow another value. Only a [Bindable] property with a setter can.");
        }

        if (property.IsInRecord)
        {
            throw new InvalidOperationException(
                $"{this} cannot follow another value, because it is a property of a record. A copy of the record and == would not see this value.");
        }

        return property;
    }
}

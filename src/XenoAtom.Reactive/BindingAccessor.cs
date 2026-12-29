// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// Reads and writes one property of any object that has it.
/// </summary>
public abstract class BindingAccessor
{
    private protected BindingAccessor(string name, bool isReadOnly, bool isCorrected)
    {
        ArgumentNullException.ThrowIfNull(name);
        Name = name;
        IsReadOnly = isReadOnly;
        IsCorrected = isCorrected;
    }

    /// <summary>
    /// Gets the name of the property.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets a value indicating whether the property can only be read through a binding.
    /// </summary>
    public bool IsReadOnly { get; }

    /// <summary>
    /// Gets a value indicating whether a run can write the property after it has read it. See <see cref="BindableAttribute.IsCorrected"/>.
    /// </summary>
    public bool IsCorrected { get; }

    /// <summary>Gets what a property follows. It is empty when it follows nothing.</summary>
    internal virtual Binding GetBoundSource(object owner) => default;

    /// <summary>
    /// Returns the name of the property.
    /// </summary>
    /// <returns>The name.</returns>
    public override string ToString() => Name;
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

    /// <summary>Gets the table that holds the binding of a property, or <see langword="null"/> when it cannot be bound.</summary>
    internal virtual BindableProperty<T>? Property => null;

    private protected InvalidOperationException CreateReadOnlyException(object owner)
        => new($"{Diagnostics.Describe(owner, Name)} is read-only.");
}

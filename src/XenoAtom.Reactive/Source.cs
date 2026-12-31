// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;

namespace XenoAtom.Reactive;

/// <summary>
/// Where a property gets its value from: a value that stays, or something to follow.
/// </summary>
/// <typeparam name="T">The type of the value.</typeparam>
/// <remarks>
/// It is the type of a parameter that takes a <typeparamref name="T"/>, a <see cref="State{T}"/>, a <see cref="Computed{T}"/> or a
/// <see cref="Binding{T}"/>, so one method is enough for all of them. <see cref="Binding{T}.BindTo"/> gives it to a property.
/// </remarks>
public readonly struct Source<T>
{
    private readonly T _value;

    /// <summary>
    /// Initializes a new instance of the <see cref="Source{T}"/> struct with a value that stays.
    /// </summary>
    /// <param name="value">The value.</param>
    public Source(T value) => _value = value;

    /// <summary>
    /// Initializes a new instance of the <see cref="Source{T}"/> struct with a property to follow.
    /// </summary>
    /// <param name="binding">The property.</param>
    /// <exception cref="ArgumentException"><paramref name="binding"/> is empty.</exception>
    public Source(Binding<T> binding)
    {
        if (binding.IsEmpty)
        {
            Reactive.Binding.ThrowEmpty(nameof(binding));
        }

        _value = default!;
        Binding = binding;
    }

    /// <summary>
    /// Gets the property to follow. It is empty for a value that stays.
    /// </summary>
    public Binding<T> Binding { get; }

    /// <summary>Gets the value that stays. It is the default of the type when there is a property to follow.</summary>
    internal T Constant => _value;

    /// <summary>
    /// Gets a value indicating whether the value stays.
    /// </summary>
    public bool IsConstant => Binding.IsEmpty;

    /// <summary>
    /// Gets the value now. The current run depends on it when it can change.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The source belongs to another thread, or a computed value reads itself.</exception>
    public T GetValue() => IsConstant ? _value : Binding.GetValue();

    /// <summary>
    /// Creates a source with a value that stays.
    /// </summary>
    /// <param name="value">The value.</param>
    public static implicit operator Source<T>(T value) => new(value);

    /// <summary>
    /// Creates a source that follows a property.
    /// </summary>
    /// <param name="binding">The property.</param>
    /// <exception cref="ArgumentException"><paramref name="binding"/> is empty.</exception>
    public static implicit operator Source<T>(Binding<T> binding) => new(binding);

    /// <summary>
    /// Describes the source: the value, or the property to follow.
    /// </summary>
    /// <returns>The description.</returns>
    public override string? ToString() => IsConstant ? _value?.ToString() : Binding.ToString();
}

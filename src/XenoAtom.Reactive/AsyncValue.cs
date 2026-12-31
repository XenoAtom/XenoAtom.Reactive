// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace XenoAtom.Reactive;

/// <summary>
/// The value of an <see cref="AsyncState{T}"/>: not there yet, there, or an exception.
/// </summary>
/// <typeparam name="T">The type of the value.</typeparam>
/// <remarks>
/// In C# 15 this is a union:
/// <code>
/// log.Value switch
/// {
///     Loading => "...",
///     Exception error => error.Message,
///     string text => text,
/// }
/// </code>
/// In C# 14 use <c>log.Value.Value switch</c> with one more case for the compiler, or <see cref="TryGetValue"/>, <see cref="IsLoading"/>
/// and <see cref="Error"/>.
/// <para>
/// A <c>switch</c> looks at the type of the object. So it cannot tell an exception of the loader from one that is the value, as in an
/// <c>AsyncValue&lt;object&gt;</c>. The members can.
/// </para>
/// </remarks>
[Union]
public readonly struct AsyncValue<T> : IUnion, IEquatable<AsyncValue<T>>
{
    // A "union" declaration has no place for the case, which the type of the object does not always tell.
    // Loading is 0 so that default(AsyncValue<T>) is Loading and not an invalid fourth case.
    private readonly object? _value;
    private readonly Cases _case;

    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncValue{T}"/> struct for a value that is not there yet.
    /// </summary>
    /// <param name="value">What stands for the value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public AsyncValue(Loading value)
    {
        ArgumentNullException.ThrowIfNull(value);
        (_value, _case) = (value, Cases.Loading);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncValue{T}"/> struct for a value that is there.
    /// </summary>
    /// <param name="value">The value.</param>
    public AsyncValue(T value) => (_value, _case) = (value, Cases.Result);

    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncValue{T}"/> struct for a load that has failed.
    /// </summary>
    /// <param name="value">The exception of the loader.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public AsyncValue(Exception value)
    {
        ArgumentNullException.ThrowIfNull(value);
        (_value, _case) = (value, Cases.Error);
    }

    private enum Cases : byte
    {
        Loading,
        Result,
        Error,
    }

    /// <summary>
    /// Gets the object of the case: <see cref="Loading"/>, the value, or the exception.
    /// </summary>
    public object? Value => _case == Cases.Loading ? Loading.Instance : _value;

    /// <summary>
    /// Gets a value indicating whether the value is not there yet. <see cref="AsyncState{T}.IsLoading"/> tells whether a load is running.
    /// </summary>
    public bool IsLoading => _case == Cases.Loading;

    /// <summary>
    /// Gets the exception of the loader, or <see langword="null"/>.
    /// </summary>
    public Exception? Error => _case == Cases.Error ? (Exception?)_value : null;

    /// <summary>
    /// Gets the value when it is there. It can be <see langword="null"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> when the value is there.</returns>
    public bool TryGetValue([MaybeNullWhen(false)] out T value)
    {
        if (_case == Cases.Result)
        {
            value = (T)_value!;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="other">The other value.</param>
    /// <returns><see langword="true"/> when both are the same case with an equal value.</returns>
    public bool Equals(AsyncValue<T> other) => _case == other._case && (_case == Cases.Loading || Equals(_value, other._value));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is AsyncValue<T> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(_case, Value);

    /// <summary>Compares two values.</summary>
    /// <param name="left">The first one.</param>
    /// <param name="right">The second one.</param>
    /// <returns><see langword="true"/> when both are equal.</returns>
    public static bool operator ==(AsyncValue<T> left, AsyncValue<T> right) => left.Equals(right);

    /// <summary>Compares two values.</summary>
    /// <param name="left">The first one.</param>
    /// <param name="right">The second one.</param>
    /// <returns><see langword="true"/> when they are not equal.</returns>
    public static bool operator !=(AsyncValue<T> left, AsyncValue<T> right) => !left.Equals(right);
}

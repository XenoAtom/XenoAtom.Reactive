// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;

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
/// </remarks>
public union AsyncValue<T>(Loading, T, Exception) : IEquatable<AsyncValue<T>>
{
    /// <summary>
    /// Gets a value indicating whether the value is not there yet. <see cref="AsyncState{T}.IsLoading"/> tells whether a load is running.
    /// </summary>
    public bool IsLoading => Value is Loading;

    /// <summary>
    /// Gets the exception of the loader, or <see langword="null"/>.
    /// </summary>
    public Exception? Error => Value is T ? null : Value as Exception;

    /// <summary>
    /// Gets the value when it is there.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> when the value is there.</returns>
    public bool TryGetValue([MaybeNullWhen(false)] out T value)
    {
        if (Value is T result)
        {
            value = result;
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
    public bool Equals(AsyncValue<T> other) => Equals(Value, other.Value);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is AsyncValue<T> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => Value?.GetHashCode() ?? 0;
}

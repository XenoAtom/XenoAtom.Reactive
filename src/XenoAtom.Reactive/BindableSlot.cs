// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace XenoAtom.Reactive;

/// <summary>
/// For generated code: where the value of a property is read from or written to. It does not know the type of the value, so that the code of the library
/// is not compiled again for each type.
/// </summary>
/// <remarks>
/// Nothing checks the type, as in <see cref="Unsafe.As{TFrom, TTo}(ref TFrom)"/>. Another one than the type of the property gives wrong values, or damages
/// the memory. A check would need code for each type again.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly ref struct BindableSlot
{
    private readonly ref byte _value;

    private BindableSlot(ref byte value) => _value = ref value;

    /// <summary>
    /// Gets the value.
    /// </summary>
    /// <typeparam name="T">The type of the property. Nothing checks it, so write it down also where the compiler finds one.</typeparam>
    /// <returns>The value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T UnsafeGet<T>() => Unsafe.As<byte, T>(ref _value);

    /// <summary>
    /// Sets the value.
    /// </summary>
    /// <typeparam name="T">The type of the property. Nothing checks it, so write it down also where the compiler finds one.</typeparam>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void UnsafeSet<T>(T value) => Unsafe.As<byte, T>(ref _value) = value;

    /// <summary>Gets the slot of a variable.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static BindableSlot Of<T>(ref T value) => new(ref Unsafe.As<T, byte>(ref value));
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Inspection;

/// <summary>
/// Where the value of a property comes from, see <see cref="ReactiveInspector.GetOrigin"/>.
/// </summary>
/// <param name="Kind">What is at the end of all steps.</param>
/// <param name="Source">The next step: what the property follows. It is empty when the property follows nothing.</param>
/// <param name="Function">
/// The <see cref="Computed{T}"/> at the end of all steps, or <see langword="null"/>. <see cref="ReactiveInspector.GetReads(ReactiveValue)"/>
/// tells what it has read.
/// </param>
public readonly record struct ValueOrigin(ValueOriginKind Kind, Binding Source, ReactiveValue? Function);

/// <summary>
/// What gives a property its value.
/// </summary>
public enum ValueOriginKind
{
    /// <summary>The property follows nothing: somebody has set its value, or it is the first one.</summary>
    Own,

    /// <summary>It follows a value that a write to the property changes.</summary>
    Writable,

    /// <summary>It follows a value that can only be read, such as a <see cref="LiveState{T}"/>. A write throws.</summary>
    ReadOnly,

    /// <summary>It follows the function of a <see cref="Computed{T}"/>. A write throws.</summary>
    Function,

    /// <summary>It has the value of a <see cref="PropertyOverride"/>, which is the owner of the last source. A write changes this value.</summary>
    Override,
}

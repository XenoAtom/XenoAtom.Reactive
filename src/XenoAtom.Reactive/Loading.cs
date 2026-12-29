// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// The case of an <see cref="AsyncValue{T}"/> that is not there yet.
/// </summary>
public sealed class Loading
{
    private Loading()
    {
    }

    /// <summary>
    /// Gets the only instance.
    /// </summary>
    public static Loading Instance { get; } = new();

    /// <summary>
    /// Returns the name of this case.
    /// </summary>
    /// <returns>The name.</returns>
    public override string ToString() => nameof(Loading);
}

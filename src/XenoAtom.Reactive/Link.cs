// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;

namespace XenoAtom.Reactive;

/// <summary>A value that a run has read, with the version that it saw. 16 bytes.</summary>
internal struct Link
{
    /// <summary>The <see cref="ReaderIndex"/> of a link whose run is not among the readers of the value.</summary>
    public const int NotConnected = (1 << (32 - IdBits)) - 1;

    private const int IdBits = 6;

    private uint _place;

    public Link(DispatcherObject source, int id, int seen)
    {
        Debug.Assert(id is >= 0 and < 1 << IdBits);
        Source = source;
        Seen = seen;
        _place = ((uint)NotConnected << IdBits) | (uint)id;
    }

    /// <summary>A <see cref="ReactiveValue"/>, or the <see cref="BindableTable"/> of an object.</summary>
    public DispatcherObject? Source;

    /// <summary>The version of the value when the run read it first.</summary>
    public int Seen;

    /// <summary>Gets the number of the property in a <see cref="BindableTable"/>.</summary>
    public readonly int Id => (int)(_place & ((1 << IdBits) - 1));

    /// <summary>Gets or sets where the run is among the readers of the value, or <see cref="NotConnected"/>.</summary>
    public int ReaderIndex
    {
        readonly get => (int)(_place >> IdBits);
        set => _place = ((uint)value << IdBits) | (uint)Id;
    }
}

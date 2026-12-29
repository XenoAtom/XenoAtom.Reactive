// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// What happened to the items of a <see cref="BindableList{T}"/>.
/// </summary>
public enum ListChangeKind
{
    /// <summary><see cref="ListChange.Count"/> items were added at <see cref="ListChange.Index"/>.</summary>
    Insert,

    /// <summary><see cref="ListChange.Count"/> items were removed at <see cref="ListChange.Index"/>.</summary>
    Remove,

    /// <summary><see cref="ListChange.Count"/> items at <see cref="ListChange.Index"/> were replaced by others.</summary>
    Replace,

    /// <summary>One item has moved from <see cref="ListChange.OldIndex"/> to <see cref="ListChange.Index"/>.</summary>
    Move,
}

/// <summary>
/// One change of a <see cref="BindableList{T}"/>.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="Index">The index of the first item. The changes before this one are done already.</param>
/// <param name="Count">The number of items.</param>
/// <param name="OldIndex">The index that an item had before a <see cref="ListChangeKind.Move"/>. Otherwise the same as <paramref name="Index"/>.</param>
public readonly record struct ListChange(ListChangeKind Kind, int Index, int Count, int OldIndex);

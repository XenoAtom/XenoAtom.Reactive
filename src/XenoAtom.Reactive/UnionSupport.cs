// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

#if !NET11_0_OR_GREATER
namespace System.Runtime.CompilerServices;

// .NET 11 has these types, which the compiler needs for a union. An app sees a union by the name of the attribute, so they can be internal.

/// <summary>Says that a type is a union.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
internal sealed class UnionAttribute : Attribute;

/// <summary>What all unions have.</summary>
internal interface IUnion
{
    /// <summary>Gets the value of the case.</summary>
    object? Value { get; }
}
#endif

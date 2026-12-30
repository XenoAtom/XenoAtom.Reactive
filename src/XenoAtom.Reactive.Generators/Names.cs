// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Microsoft.CodeAnalysis;

namespace XenoAtom.Reactive.Generators;

/// <summary>The names of the library that the generator and the analyzers know, and small questions about symbols.</summary>
internal static class Names
{
    public const string Namespace = "XenoAtom.Reactive";
    public const string BindableAttribute = Namespace + ".BindableAttribute";
    public const string IsCorrected = "IsCorrected";
    public const string Kind = "Kind";

    /// <summary>The members that the generator adds to a class.</summary>
    public const string Bind = "Bind";
    public const string Bindings = "Bindings";

    /// <summary>
    /// The private ones. A class with many properties has several storages, with a number behind the name. The owner is a field of the
    /// bindings, next to the properties.
    /// </summary>
    public const string Storage = "__bindables";
    public const string BindableProperties = "__BindableProperties";
    public const string Owner = "__owner";

    /// <summary>Gets a value indicating whether a class with bindable properties cannot use a name for its own members.</summary>
    public static bool IsReserved(string name)
        => name is Bind or Bindings or BindableProperties or Owner || name.StartsWith(Storage, StringComparison.Ordinal);

    public static AttributeData? GetBindableAttribute(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (IsFromLibrary(attribute.AttributeClass, "BindableAttribute"))
            {
                return attribute;
            }
        }

        return null;
    }

    public static bool IsBindable(IPropertySymbol property) => GetBindableAttribute(property) is not null;

    /// <summary>Gets a value indicating whether a type is one of the library, such as <c>State</c>, whatever its type arguments are.</summary>
    public static bool IsFromLibrary(ITypeSymbol? type, string name)
        => type is not null && type.Name == name && type.ContainingNamespace is { Name: "Reactive", ContainingNamespace: { Name: "XenoAtom", ContainingNamespace.IsGlobalNamespace: true } };

    /// <summary>Gets a value indicating whether a type is a class of the library or derives from it.</summary>
    public static bool IsOrDerivesFrom(ITypeSymbol? type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (IsFromLibrary(current, name))
            {
                return true;
            }
        }

        return false;
    }
}

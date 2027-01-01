// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace XenoAtom.Reactive.Generators;

/// <summary>What the generator needs to know about a property. It holds no symbol and no syntax, so two equal ones give the same code.</summary>
/// <param name="Type">The class that has the property.</param>
/// <param name="Name">The name.</param>
/// <param name="PropertyType">The type with its full name.</param>
/// <param name="Modifiers">The modifiers of the declaration, with <c>partial</c>.</param>
/// <param name="GetModifier">The accessibility of the getter when it is another one than that of the property.</param>
/// <param name="SetModifier">The accessibility of the setter when it is another one than that of the property.</param>
/// <param name="IsInit">Whether the setter is <c>init</c>.</param>
/// <param name="IsReadOnly">Whether a binding can only read the property.</param>
/// <param name="IsCorrected">Whether a run can write the property after it has read it.</param>
/// <param name="OverridesBindable">Whether it overrides a bindable property, which has the value and the binding.</param>
/// <param name="BindingModifier">The accessibility of the binding, or <see langword="null"/> when there can be none.</param>
/// <param name="HasNullableWarnings">Whether the compiler warns about <see langword="null"/> at the declaration.</param>
/// <param name="Inherited">The properties of the base classes. Only the first property of a class that has no error has them.</param>
internal sealed record BindablePropertyModel(
    BindableTypeModel Type,
    string Name,
    string PropertyType,
    string Modifiers,
    string GetModifier,
    string SetModifier,
    bool IsInit,
    bool IsReadOnly,
    bool IsCorrected,
    int Kind,
    bool OverridesBindable,
    string? BindingModifier,
    bool HasNullableWarnings,
    EquatableArray<InheritedPropertyModel> Inherited)
{
    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
        SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>Creates the model of a property that has no <see cref="BindableError"/>.</summary>
    public static BindablePropertyModel Create(GeneratorAttributeSyntaxContext context, IPropertySymbol property, PropertyDeclarationSyntax syntax, CancellationToken cancellationToken)
    {
        var (type, setter) = (property.ContainingType, property.SetMethod!);
        var attribute = context.Attributes[0];
        var isCorrected = attribute.NamedArguments.Any(static argument => argument is { Key: Names.IsCorrected, Value.Value: true });
        var kind = attribute.NamedArguments.FirstOrDefault(static argument => argument.Key == Names.Kind).Value.Value is int number ? number : 0;
        return new BindablePropertyModel(
            BindableTypeModel.Create(type),
            property.Name,
            property.Type.ToDisplayString(TypeFormat),
            string.Join(" ", syntax.Modifiers.Select(static modifier => modifier.Text)),
            GetAccessorModifier(property, property.GetMethod!),
            GetAccessorModifier(property, setter),
            setter.IsInitOnly,
            IsReadOnly: setter.IsInitOnly || setter.DeclaredAccessibility != property.DeclaredAccessibility,
            isCorrected,
            kind,
            OverridesBindableProperty(property),
            GetBindingModifier(property, context.SemanticModel.Compilation),
            context.SemanticModel.GetNullableContext(syntax.SpanStart).WarningsEnabled(),
            IsFirstOfType(property, context.SemanticModel.Compilation, cancellationToken) ? GetInherited(type, context.SemanticModel.Compilation, cancellationToken) : default);
    }

    internal static bool OverridesBindableProperty(IPropertySymbol property)
    {
        for (var current = property.OverriddenProperty; current is not null; current = current.OverriddenProperty)
        {
            if (Names.IsBindable(current))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetAccessorModifier(IPropertySymbol property, IMethodSymbol accessor)
        => accessor.DeclaredAccessibility == property.DeclaredAccessibility ? "" : SyntaxFacts.GetText(accessor.DeclaredAccessibility) + " ";

    /// <summary>
    /// Gets the accessibility of a binding in the generated struct. C# has no way to say "only for the class around the struct", so all
    /// properties that are not public are internal there.
    /// </summary>
    private static string? GetBindingModifier(IPropertySymbol property, Compilation compilation)
    {
        if (property.DeclaredAccessibility == Accessibility.Public && property.GetMethod!.DeclaredAccessibility == Accessibility.Public)
        {
            return "public";
        }

        // A private class as the type of a private property.
        return compilation.IsSymbolAccessibleWithin(property.Type, compilation.Assembly) ? "internal" : null;
    }

    private static bool IsFirstOfType(IPropertySymbol property, Compilation compilation, CancellationToken cancellationToken)
    {
        foreach (var member in property.ContainingType.GetMembers())
        {
            if (member is IPropertySymbol other && BindableError.IsWritten(other, compilation, cancellationToken))
            {
                return SymbolEqualityComparer.Default.Equals(other, property);
            }
        }

        return true;
    }

    private static EquatableArray<InheritedPropertyModel> GetInherited(INamedTypeSymbol type, Compilation compilation, CancellationToken cancellationToken)
    {
        List<InheritedPropertyModel>? inherited = null;
        HashSet<string>? names = null;
        for (var current = type.BaseType; current is { SpecialType: not SpecialType.System_Object }; current = current.BaseType)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var member in current.GetMembers())
            {
                if (member is not IPropertySymbol property || !BindableError.IsWritten(property, compilation, cancellationToken))
                {
                    continue;
                }

                names ??= new HashSet<string>(type.GetMembers()
                    .OfType<IPropertySymbol>()
                    .Where(static own => !(Names.IsBindable(own) && OverridesBindableProperty(own)))
                    .Select(static own => own.Name));
                if (property.DeclaredAccessibility != Accessibility.Private
                    && GetBindingModifier(property, compilation) is { } modifier
                    && (modifier == "public" || SymbolEqualityComparer.Default.Equals(property.ContainingAssembly, compilation.Assembly))
                    && names.Add(property.Name))
                {
                    (inherited ??= []).Add(new InheritedPropertyModel(property.Name, property.Type.ToDisplayString(TypeFormat), current.ToDisplayString(TypeFormat), modifier));
                }
            }
        }

        return inherited is null ? default : new EquatableArray<InheritedPropertyModel>([.. inherited]);
    }
}

/// <summary>A property of a base class, which has its binding already.</summary>
internal sealed record InheritedPropertyModel(string Name, string PropertyType, string DeclaringType, string BindingModifier);

/// <summary>The class that has a property.</summary>
/// <param name="Namespace">The namespace, or an empty string.</param>
/// <param name="Declarations">The declarations to repeat, from the outermost type to the class.</param>
/// <param name="FullName">The name in code.</param>
/// <param name="FileName">The name of the generated file, without its extension.</param>
/// <param name="IsRecord">Whether the compiler can make copies of an object.</param>
/// <param name="Self">The object as the argument of the storage.</param>
/// <param name="HidesBind">Whether a base class has a member with the name of a generated one.</param>
internal sealed record BindableTypeModel(string Namespace, EquatableArray<string> Declarations, string FullName, string FileName, bool IsRecord, string Self, bool HidesBind)
{
    private static readonly SymbolDisplayFormat DeclarationFormat = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    public static BindableTypeModel Create(INamedTypeSymbol type)
    {
        var declarations = new List<string>();
        var fileName = "";
        for (var current = type; current is not null; current = current.ContainingType)
        {
            declarations.Insert(0, $"partial {GetKeyword(current)} {current.ToDisplayString(DeclarationFormat)}");
            fileName = fileName.Length == 0 ? current.MetadataName : $"{current.MetadataName}.{fileName}";
        }

        var containingNamespace = type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString();
        return new BindableTypeModel(
            containingNamespace,
            new EquatableArray<string>([.. declarations]),
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            (containingNamespace.Length == 0 ? fileName : $"{containingNamespace}.{fileName}").Replace("@", ""),
            type.IsRecord,
            !Names.IsOrDerivesFrom(type, "DispatcherObject") && HasConversion(type) ? "(object)this" : "this",
            HidesMember(type));
    }

    /// <summary>
    /// Gets a value indicating whether a class has an implicit conversion. One to a DispatcherObject would give the storage another object than this one.
    /// </summary>
    private static bool HasConversion(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (!current.GetMembers(WellKnownMemberNames.ImplicitConversionName).IsEmpty)
            {
                return true;
            }
        }

        return false;
    }

    private static string GetKeyword(INamedTypeSymbol type) => type switch
    {
        { IsRecord: true, TypeKind: TypeKind.Struct } => "record struct",
        { IsRecord: true } => "record",
        { TypeKind: TypeKind.Struct } => "struct",
        { TypeKind: TypeKind.Interface } => "interface",
        _ => "class",
    };

    private static bool HidesMember(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                // The members that this generator writes for a base class are not there yet when it is in the same project.
                if (member is IPropertySymbol property && Names.IsBindable(property))
                {
                    return true;
                }

                if (member.Name is Names.Bind or Names.Bindings && member.DeclaredAccessibility != Accessibility.Private)
                {
                    return true;
                }
            }
        }

        return false;
    }
}

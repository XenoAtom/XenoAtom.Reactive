// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace XenoAtom.Reactive.Generators;

/// <summary>
/// Why the generator cannot write a property. It holds no syntax, so two equal ones need no new report.
/// </summary>
/// <remarks>
/// The generator reports it, and not an analyzer: without the generated code the declaration is an error for the compiler, which then
/// leaves out the messages of the analyzers.
/// </remarks>
internal sealed record BindableError(DiagnosticDescriptor Descriptor, string FilePath, TextSpan Span, LinePositionSpan LineSpan, string Argument0, string Argument1)
{
    private static readonly DiagnosticDescriptor TypeMustBePartial = Create(
        "XAR001",
        "The type of a bindable property must be partial",
        "The type '{0}' must be partial and not local to its file, because the generator writes the bindable property '{1}' in another file");

    /// <summary>The generator reports it for a property, and the analyzer for what the generator does not see.</summary>
    public static readonly DiagnosticDescriptor PropertyMustBePartial = Create(
        "XAR002",
        "A bindable property must be partial, with a getter and a setter",
        "The bindable property '{0}' must be 'partial', not static, and have '{{ get; set; }}' or '{{ get; init; }}' without code");

    private static readonly DiagnosticDescriptor NameIsReserved = Create(
        "XAR003",
        "The name of a member is reserved for the generator",
        "The type '{0}' has bindable properties, so it cannot have a member '{1}' of its own: the generator writes it");

    private static readonly DiagnosticDescriptor TypeCannotBeBound = Create(
        "XAR004",
        "The type of a property cannot be bindable",
        "The bindable property '{0}' cannot have the type '{1}', which cannot be the type argument of a binding");

    private static readonly DiagnosticDescriptor MustBeInClass = Create(
        "XAR005",
        "A bindable property must be in a class",
        "The bindable property '{0}' must be in a class or a record class, because a copy of the type '{1}' would not know its readers");

    private static readonly DiagnosticDescriptor KindNeedsNotifier = Create(
        "XAR007",
        "The object of a property with a Kind must notify the runs",
        "The bindable property '{0}' has a Kind, so its class '{1}' must implement IRunNotifier and cannot be a record, and the property cannot override a bindable one");

    /// <summary>Gets a value indicating whether a property is bindable, and the generator writes it or has written it.</summary>
    public static bool IsWritten(IPropertySymbol property, Compilation compilation, CancellationToken cancellationToken)
    {
        if (!Names.IsBindable(property))
        {
            return false;
        }

        // Another project has its generated members already. In an editor its sources are here too, and the names would look reserved.
        return !SymbolEqualityComparer.Default.Equals(property.ContainingAssembly, compilation.Assembly)
               || (property.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) is PropertyDeclarationSyntax syntax
                   && Find(property, syntax, cancellationToken) is null);
    }

    /// <summary>Gets the reason why the generator cannot write a property, or <see langword="null"/>.</summary>
    public static BindableError? Find(IPropertySymbol property, PropertyDeclarationSyntax syntax, CancellationToken cancellationToken)
    {
        var type = property.ContainingType;
        if (type.TypeKind != TypeKind.Class)
        {
            return Error(MustBeInClass, property.Name, type.Name);
        }

        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.IsFileLocal || !IsPartial(current, cancellationToken))
            {
                return Error(TypeMustBePartial, current.Name, property.Name);
            }
        }

        if (!IsWithoutCode(syntax) || property is not { IsStatic: false, GetMethod: not null, SetMethod: not null, ReturnsByRef: false, ReturnsByRefReadonly: false })
        {
            return Error(PropertyMustBePartial, property.Name);
        }

        if (property.Type is { IsRefLikeType: true } or ITypeParameterSymbol { AllowsRefLikeType: true }
            || property.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer)
        {
            return Error(TypeCannotBeBound, property.Name, property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
        }

        if (Names.GetBindableAttribute(property)!.NamedArguments.Any(static argument => argument is { Key: Names.Kind, Value.Value: not (null or 0) })
            && (type.IsRecord || BindablePropertyModel.OverridesBindableProperty(property) || !type.AllInterfaces.Any(static type => Names.IsFromLibrary(type, "IRunNotifier"))))
        {
            return Error(KindNeedsNotifier, property.Name, type.Name);
        }

        if (Names.IsReserved(type.Name))
        {
            return Error(NameIsReserved, type.Name, type.Name);
        }

        foreach (var member in type.GetMembers())
        {
            if (Names.IsReserved(member.Name))
            {
                return Error(NameIsReserved, type.Name, member.Name);
            }
        }

        return null;

        BindableError Error(DiagnosticDescriptor descriptor, string argument0, string argument1 = "")
        {
            var location = syntax.Identifier.GetLocation();
            return new BindableError(descriptor, syntax.SyntaxTree.FilePath, location.SourceSpan, location.GetLineSpan().Span, argument0, argument1);
        }
    }

    public Diagnostic ToDiagnostic() => Diagnostic.Create(Descriptor, Location.Create(FilePath, Span, LineSpan), Argument0, Argument1);

    private static bool IsPartial(INamedTypeSymbol type, CancellationToken cancellationToken)
        => type.DeclaringSyntaxReferences.All(reference
            => reference.GetSyntax(cancellationToken) is TypeDeclarationSyntax declaration && declaration.Modifiers.Any(SyntaxKind.PartialKeyword));

    private static bool IsWithoutCode(PropertyDeclarationSyntax syntax)
        => syntax.Modifiers.Any(SyntaxKind.PartialKeyword)
           && syntax.ExpressionBody is null
           && syntax.AccessorList is { } accessors
           && accessors.Accessors.All(static accessor => accessor is { Body: null, ExpressionBody: null });

    private static DiagnosticDescriptor Create(string id, string title, string message)
        => new(id, title, message, "XenoAtom.Reactive", DiagnosticSeverity.Error, isEnabledByDefault: true);
}

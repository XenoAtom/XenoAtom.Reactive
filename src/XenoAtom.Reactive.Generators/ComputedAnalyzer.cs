// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace XenoAtom.Reactive.Generators;

/// <summary>
/// Reports usual mistakes with values: the function of a <c>Computed</c> that writes, or that reads nothing that can change, and a
/// property that creates a new value each time.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ComputedAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor ReadsNothing = CreateWarning(
        "XAR101",
        "A computed value reads nothing that can change",
        "The function reads no State, no [Bindable] property and nothing else that can tell about a change, so its value stays the same");

    private static readonly DiagnosticDescriptor Writes = CreateWarning(
        "XAR102",
        "A computed value writes",
        "The function of a computed value must only read: writing '{0}' in it throws");

    private static readonly DiagnosticDescriptor CreatesValue = CreateWarning(
        "XAR103",
        "A property creates a new value each time",
        "The property '{0}' creates another '{1}' each time it is read, so nobody sees its changes: use '{{ get; }} = new(...)'");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [ReadsNothing, Writes, CreatesValue];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeCreation, OperationKind.ObjectCreation);
    }

    private static void AnalyzeCreation(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (!IsValue(creation.Type))
        {
            return;
        }

        if (context.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.PropertyGet, AssociatedSymbol: IPropertySymbol property } && IsReturned(creation))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                CreatesValue,
                creation.Syntax.GetLocation(),
                property.Name,
                creation.Type!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }

        if (Names.IsFromLibrary(creation.Type, "Computed")
            && creation.Arguments.Length == 1
            && creation.Arguments[0].Value is IDelegateCreationOperation { Target: IAnonymousFunctionOperation function })
        {
            AnalyzeFunction(context, function);
        }
    }

    private static void AnalyzeFunction(OperationAnalysisContext context, IAnonymousFunctionOperation function)
    {
        var canRead = false;
        var pending = new Stack<IOperation>();
        pending.Push(function.Body);
        while (pending.Count > 0)
        {
            var operation = pending.Pop();

            // A function inside runs at another time, such as the handler of a button.
            if (operation is IAnonymousFunctionOperation or ILocalFunctionOperation)
            {
                canRead = true;
                continue;
            }

            if (GetWritten(operation) is { } written && !IsCreatedInside(written, function))
            {
                context.ReportDiagnostic(Diagnostic.Create(Writes, operation.Syntax.GetLocation(), written.Syntax.ToString()));
                canRead = true;
            }

            canRead |= CanRead(operation, context.CancellationToken);
            foreach (var child in operation.ChildOperations)
            {
                pending.Push(child);
            }
        }

        if (!canRead)
        {
            context.ReportDiagnostic(Diagnostic.Create(ReadsNothing, function.Syntax.GetLocation()));
        }
    }

    /// <summary>Gets the value, property or list that an operation changes, or <see langword="null"/>.</summary>
    private static IOperation? GetWritten(IOperation operation)
    {
        switch (operation)
        {
            case IAssignmentOperation { Target: IPropertyReferenceOperation target } when IsWritable(target.Property):
                return target;

            case IIncrementOrDecrementOperation { Target: IPropertyReferenceOperation target } when IsWritable(target.Property):
                return target;

            case IInvocationOperation { Instance: { } instance, TargetMethod.Name: "Add" or "AddRange" or "Insert" or "Remove" or "RemoveAt" or "RemoveRange" or "Clear" or "Move" }
                when Names.IsOrDerivesFrom(instance.Type, "BindableList"):
                return instance;

            default:
                return null;
        }

        static bool IsWritable(IPropertySymbol property)
            => Names.IsBindable(property)
               || (property.Name == "Value" && Names.IsFromLibrary(property.ContainingType, "State"))
               || (property.IsIndexer && Names.IsOrDerivesFrom(property.ContainingType, "BindableList"));
    }

    /// <summary>A function can write to what it creates. This only follows a variable of the function, and an initializer.</summary>
    private static bool IsCreatedInside(IOperation written, IAnonymousFunctionOperation function)
    {
        var current = written;
        while (current is IPropertyReferenceOperation or IFieldReferenceOperation or IConversionOperation)
        {
            current = current switch
            {
                IPropertyReferenceOperation property => property.Instance,
                IFieldReferenceOperation field => field.Instance,
                _ => ((IConversionOperation)current).Operand,
            };
        }

        return current switch
        {
            IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ImplicitReceiver } => true,
            IObjectCreationOperation => true,
            ILocalReferenceOperation local => local.Local.DeclaringSyntaxReferences.Any(reference => function.Syntax.Span.Contains(reference.Span)),
            _ => false,
        };
    }

    /// <summary>
    /// Gets a value indicating whether an operation may read something that can tell about a change. Only what surely cannot counts as no:
    /// the mistake to find is a function that uses fields and simple properties.
    /// </summary>
    private static bool CanRead(IOperation operation, CancellationToken cancellationToken) => operation switch
    {
        IPropertyReferenceOperation property => Names.IsBindable(property.Property) || !IsSimple(property.Property, cancellationToken),
        IInvocationOperation or IObjectCreationOperation or IDynamicInvocationOperation or IDynamicMemberReferenceOperation or IAwaitOperation => true,
        IForEachLoopOperation or IInvalidOperation or IDelegateCreationOperation => true,

        // The operator of a type is a method, and a value of the library in a string gives its text.
        IBinaryOperation { OperatorMethod: { } method } => method.ContainingType.SpecialType == SpecialType.None,
        IUnaryOperation { OperatorMethod: { } method } => method.ContainingType.SpecialType == SpecialType.None,
        IConversionOperation { OperatorMethod: not null } => true,
        IFieldReferenceOperation or ILocalReferenceOperation or IParameterReferenceOperation => IsValue(operation.Type) || operation.Type is { TypeKind: TypeKind.TypeParameter },
        _ => false,
    };

    /// <summary>
    /// Gets a value indicating whether a property is <c>{ get; }</c> with or without a setter and not overridden, or one of a type such as
    /// <see cref="string"/>.
    /// </summary>
    private static bool IsSimple(IPropertySymbol property, CancellationToken cancellationToken)
        => property.ContainingType.SpecialType != SpecialType.None
           || (!property.IsVirtual && !property.IsAbstract && !property.IsOverride
           && property.DeclaringSyntaxReferences.Length == 1
           && property.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken) is PropertyDeclarationSyntax { ExpressionBody: null, AccessorList: { } accessors }
           && accessors.Accessors.All(static accessor => accessor is { Body: null, ExpressionBody: null }));

    private static bool IsValue(ITypeSymbol? type) => Names.IsOrDerivesFrom(type, "ReactiveValue") || Names.IsFromLibrary(type, "AsyncState");

    private static bool IsReturned(IOperation operation)
    {
        var parent = operation.Parent;
        while (parent is IConversionOperation)
        {
            parent = parent.Parent;
        }

        return parent is IReturnOperation;
    }

    private static DiagnosticDescriptor CreateWarning(string id, string title, string message)
        => new(id, title, message, "XenoAtom.Reactive", DiagnosticSeverity.Warning, isEnabledByDefault: true);
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace XenoAtom.Reactive.Generators;

/// <summary>
/// Reports a property of a record that follows another value. It does not know where the binding in a variable comes from, so
/// <c>BindTo</c> throws too.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BindingAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor RecordCannotFollow = new(
        "XAR006",
        "A property of a record cannot follow another value",
        "'{0}' is a property of the record '{1}' and cannot follow another value: a copy of the record and '==' would not see this value",
        "XenoAtom.Reactive",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [RecordCannotFollow];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(Analyze, OperationKind.Invocation, OperationKind.MethodReference);
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        var (method, instance) = context.Operation switch
        {
            IInvocationOperation invocation => (invocation.TargetMethod, invocation.Instance),
            IMethodReferenceOperation reference => (reference.Method, reference.Instance),
            _ => default,
        };

        // The binding comes from the generated Bindings in the record.
        if (method is { Name: "BindTo" }
            && Names.IsFromLibrary(method.ContainingType, "Binding")
            && instance is IPropertyReferenceOperation { Property: { ContainingType: { Name: Names.Bindings, ContainingType: { IsRecord: true } type } } property })
        {
            context.ReportDiagnostic(Diagnostic.Create(
                RecordCannotFollow,
                context.Operation.Syntax.GetLocation(),
                property.Name,
                type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace XenoAtom.Reactive.Generators;

/// <summary>
/// Writes the properties with the attribute <c>[Bindable]</c>, and the property <c>Bind</c> of their class.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class BindableGenerator : IIncrementalGenerator
{
    /// <summary>The steps that the tests look at.</summary>
    internal const string PropertiesStep = "Properties";
    internal const string TypesStep = "Types";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var properties = context.SyntaxProvider
            .ForAttributeWithMetadataName(Names.BindableAttribute, static (node, _) => node is PropertyDeclarationSyntax, CreateModel)
            .WithTrackingName(PropertiesStep);
        context.RegisterSourceOutput(
            properties.Where(static property => property.Error is not null),
            static (context, property) => context.ReportDiagnostic(property.Error!.ToDiagnostic()));

        // One file for each class: a change writes the file of its class again, and no other one.
        var types = properties
            .Where(static property => property.Model is not null)
            .Select(static (property, _) => property.Model!)
            .Collect()
            .SelectMany(static (properties, _) => GroupByType(properties))
            .WithTrackingName(TypesStep);

        context.RegisterSourceOutput(types, static (context, type) => context.AddSource(
            $"{type.FileName}.Bindable.g.cs",
            SourceText.From(BindableWriter.Write(type.Properties), Encoding.UTF8)));
    }

    private static (BindablePropertyModel? Model, BindableError? Error) CreateModel(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
    {
        var (property, syntax) = ((IPropertySymbol)context.TargetSymbol, (PropertyDeclarationSyntax)context.TargetNode);
        return BindableError.Find(property, syntax, cancellationToken) is { } error
            ? (null, error)
            : (BindablePropertyModel.Create(context, property, syntax, cancellationToken), null);
    }

    private static IEnumerable<(string FileName, EquatableArray<BindablePropertyModel> Properties)> GroupByType(ImmutableArray<BindablePropertyModel> properties)
    {
        // For the compiler two files are the same when their names differ only in the case, and it would refuse all of them.
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in properties.GroupBy(static property => property.Type))
        {
            var fileName = type.Key.FileName;
            counts.TryGetValue(fileName, out var count);
            counts[fileName] = ++count;
            yield return (count == 1 ? fileName : $"{fileName}.{count}", new EquatableArray<BindablePropertyModel>([.. type]));
        }
    }
}

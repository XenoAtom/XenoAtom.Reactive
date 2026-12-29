// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace XenoAtom.Reactive.Generators.Tests;

/// <summary>A small project in memory, compiled with the generator and the analyzers.</summary>
internal sealed class TestProject
{
    private const string SourcePath = "Source.cs";

    // The generated members need a documentation, and the sources of the tests do not.
    private const string MissingDocumentation = "CS1591";

    private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.CSharp14, DocumentationMode.Diagnose);
    private static readonly ImmutableArray<MetadataReference> s_references = GetReferences();

    private readonly Compilation _output;
    private readonly ImmutableArray<Diagnostic> _generatorDiagnostics;

    /// <param name="source">The source.</param>
    /// <param name="reference">A project that this one uses.</param>
    /// <param name="name">The name of the assembly.</param>
    /// <param name="usesFile">Whether the compiler reads the assembly file of the other project, or knows its sources as in an editor.</param>
    public TestProject(string source, TestProject? reference = null, string name = "Test", bool usesFile = true)
    {
        Compilation = CSharpCompilation.Create(
            name,
            [Parse(source)],
            reference is null ? s_references : s_references.Add(usesFile ? MetadataReference.CreateFromImage(reference.Emit()) : reference._output.ToMetadataReference()),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Driver = CSharpGeneratorDriver
            .Create([new BindableGenerator().AsSourceGenerator()], parseOptions: s_parseOptions, driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true))
            .RunGeneratorsAndUpdateCompilation(Compilation, out _output, out _generatorDiagnostics);
    }

    public CSharpCompilation Compilation { get; }

    public GeneratorDriver Driver { get; }

    /// <summary>Gets the generated files.</summary>
    public string[] Generated => [.. Driver.GetRunResult().GeneratedTrees.Select(static tree => tree.ToString())];

    public static SyntaxTree Parse(string source)
        => CSharpSyntaxTree.ParseText($"using System; using System.Collections.Generic; using System.Linq; using XenoAtom.Reactive;\n{source}", s_parseOptions, path: SourcePath);

    /// <summary>Gets the errors and warnings of the compiler, the generator and the analyzers, such as <c>XAR001: text</c>.</summary>
    public string[] GetProblems()
    {
        var analyzed = _output
            .WithAnalyzers([new ComputedAnalyzer(), new BindingAnalyzer()])
            .GetAllDiagnosticsAsync()
            .GetAwaiter()
            .GetResult();
        return [.. _generatorDiagnostics.Concat(analyzed)
            .Where(static diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
            .Where(static diagnostic => diagnostic.Id != MissingDocumentation || diagnostic.Location.SourceTree?.FilePath != SourcePath)
            .OrderBy(static diagnostic => diagnostic.Location.SourceSpan.Start)
            .Select(static diagnostic => $"{diagnostic.Id}: {diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}")];
    }

    /// <summary>Compiles the project without any warning, and gets its assembly file.</summary>
    public byte[] Emit()
    {
        Assert.AreEqual("", string.Join("\n", GetProblems()), string.Join("\n", Generated));
        using var stream = new MemoryStream();
        var result = _output.Emit(stream);
        Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
        return stream.ToArray();
    }

    /// <summary>Compiles the project, and calls the method <c>static string Run()</c> of its class <c>Program</c>.</summary>
    public string Run(params TestProject[] references)
    {
        var context = new AssemblyLoadContext(name: null, isCollectible: true);
        try
        {
            var loaded = references.Select(reference => context.LoadFromStream(new MemoryStream(reference.Emit()))).ToArray();
            context.Resolving += (_, name) => loaded.FirstOrDefault(assembly => assembly.GetName().Name == name.Name);
            var program = context.LoadFromStream(new MemoryStream(Emit())).GetType("Program", throwOnError: true)!;
            return (string)program.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, null, null)!;
        }
        finally
        {
            context.Unload();
        }
    }

    private static ImmutableArray<MetadataReference> GetReferences()
    {
        // The library is one of the assemblies of this process.
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        return [.. paths
            .Where(static path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "Microsoft.CSharp.dll" or "XenoAtom.Reactive.dll"))
            .Select(static path => MetadataReference.CreateFromFile(path))];
    }
}

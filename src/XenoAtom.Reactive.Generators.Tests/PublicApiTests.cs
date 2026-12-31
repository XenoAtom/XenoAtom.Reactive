// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace XenoAtom.Reactive.Generators.Tests;

/// <summary>The files in <c>api/</c> have what others can use of the library on each target framework, so no change goes unnoticed.</summary>
[TestClass]
public sealed class PublicApiTests
{
    private const string Command = "XAR_API=write dotnet test XenoAtom.Reactive.Generators.Tests -c Release --filter PublicApi";

#if NET11_0_OR_GREATER
    private const string TargetFramework = "net11.0";
#else
    private const string TargetFramework = "net10.0";
#endif

    private static readonly MetadataReference[] s_references =
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(static path => MetadataReference.CreateFromFile(path))];

    [TestMethod]
    public void Library_HasTheApiOfItsFile()
    {
        var root = FindRepositoryRoot();
        var relativePath = $"api/XenoAtom.Reactive.{TargetFramework}.txt";
        var fullPath = Path.Combine(root, relativePath);
        var actual = ApiWriter.Write(CSharpCompilation.Create("Api", references: s_references), "XenoAtom.Reactive");
        if (Environment.GetEnvironmentVariable("XAR_API") == "write")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, actual);
            return;
        }

        var expected = File.Exists(fullPath) ? File.ReadAllText(fullPath).ReplaceLineEndings("\n") : "";
        if (expected != actual)
        {
            Assert.Fail($"""
                The public API of XenoAtom.Reactive ({TargetFramework}) is not the one in {relativePath}:

                {GetDifference(expected, actual)}

                When you want this change, write the files again in the folder src, and commit them with the code:

                    {Command}
                """);
        }
    }

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "XenoAtom.Reactive.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root.");
    }

    private static string GetDifference(string expected, string actual)
    {
        const int Limit = 60;
        var (before, after) = (GetLines(expected), GetLines(actual));
        var lines = before.Except(after).Select(static line => (line.Type, Text: $"- {line.Text}")).Concat(after.Except(before).Select(static line => (line.Type, Text: $"+ {line.Text}")))
            .GroupBy(static line => line.Type).SelectMany(static group => group.Select(static line => line.Text).Prepend($"  {group.Key}")).ToArray();
        return string.Join('\n', lines.Take(Limit)) + (lines.Length > Limit ? $"\n  … and {lines.Length - Limit} more lines" : "");

        static List<(string Type, string Text)> GetLines(string text)
        {
            var type = "";
            var lines = new List<(string, string)>();
            foreach (var line in text.Split('\n').Where(static line => line.Length > 0))
            {
                if (line[0] != ' ')
                {
                    type = line.Split(" : ")[0];
                }

                lines.Add((type, line));
            }

            return lines;
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Reflection;

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class AssemblyTests
{
    [TestMethod]
    public void Library_DependsOnlyOnDotNetAndCollections()
    {
        // A terminal, a desktop application and a service without any window use the library, so it must never depend on one of them.
        // XenoAtom.Collections has the list that is used inside, and depends on nothing itself.
        var assembly = Assembly.Load("XenoAtom.Reactive");
        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            var name = reference.Name!;
            // The CI measures the coverage with coverlet, and the code it adds to the library refers to .NET as netstandard.
            Assert.IsTrue(name is "netstandard" or "XenoAtom.Collections" || name.StartsWith("System.", StringComparison.Ordinal), $"The library must not depend on {name}.");
        }
    }
}

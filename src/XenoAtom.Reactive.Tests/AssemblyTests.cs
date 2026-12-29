using System.Reflection;

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class AssemblyTests
{
    [TestMethod]
    public void Library_DependsOnlyOnDotNet()
    {
        // A terminal, a desktop application and a service without any window use the library, so it must never depend on one of them.
        var assembly = Assembly.Load("XenoAtom.Reactive");
        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            var name = reference.Name!;
            Assert.IsTrue(name.StartsWith("System.", StringComparison.Ordinal), $"The library must not depend on {name}.");
        }
    }
}

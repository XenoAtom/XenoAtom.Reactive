// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

namespace XenoAtom.Reactive.Generators.Tests;

[TestClass]
public sealed class BindableGeneratorTests
{
    /// <summary>Classes whose code must compile without a warning.</summary>
    public static IEnumerable<object[]> ClassesThatCompile =>
    [
        ["simple", "public sealed partial class C { [Bindable] public partial int X { get; set; } }"],
        ["namespaces with keywords", "namespace A.@event { public sealed partial class @class { [Bindable] public partial int @int { get; set; } } }"],
        ["initializer", "public partial class C { [Bindable] public partial string Text { get; set; } = \"\"; [Bindable] public partial List<int?>? List { get; set; } }"],
        ["set in constructor", "public partial class C { public C(string text) => Text = text; [Bindable] public partial string Text { get; set; } }"],
        ["required", "public partial class C { [Bindable] public required partial string Text { get; set; } }"],
        ["tuple, dynamic and arrays", "public partial class C { [Bindable] public partial (int A, string? B)[] X { get; set; } = []; [Bindable] public partial dynamic? Y { get; set; } }"],
        ["dynamic that is not null", "public partial class C { [Bindable] public partial dynamic X { get; set; } = 1; [Bindable] public partial dynamic Y { get; private set; } = 1; }"],
        ["generic", "public partial class C<T, U> where T : class, new() where U : struct { [Bindable] public partial T? X { get; set; } [Bindable] public partial U Y { get; set; } }"],
        ["nested in a generic type", "public partial class Outer<T> { public partial class Child { [Bindable] public partial T Item { get; set; } = default!; } }"],
        ["generic, nested in a generic type", "public partial class Outer<T> where T : class { public partial class Child<U> where U : IComparable<U> { [Bindable] public partial U Item { get; set; } = default!; [Bindable] public partial T? Other { get; set; } } }"],
        ["nested in other kinds of types", "public partial interface I<T> { public partial struct S { internal partial record struct R { public partial record class D { public static partial class E { public partial class C { [Bindable] public partial int X { get; set; } } } } } } }"],
        ["private nested type", "public partial class C { private enum Kind { A } [Bindable] private partial Kind Value { get; set; } public int M() => (int)Value; }"],
        ["protected nested type", "public partial class C { protected class Part; [Bindable] protected partial Part? Value { get; set; } }"],
        ["internal type", "internal enum Kind { A } public partial class C { [Bindable] internal partial Kind Value { get; set; } }"],
        ["type of a private class", "public partial class Outer { private enum Kind { A } private partial class C { [Bindable] public partial Kind Value { get; set; } } }"],
        ["all accessibilities", "public partial class C { [Bindable] private partial int A { get; set; } [Bindable] protected partial int B { get; set; } [Bindable] internal partial int C1 { get; set; } [Bindable] protected internal partial int D { get; set; } [Bindable] private protected partial int E { get; set; } }"],
        ["accessibilities of accessors", "public partial class C { [Bindable] public partial int A { get; private set; } [Bindable] public partial int B { get; protected set; } [Bindable] public partial int C1 { private get; set; } [Bindable] protected internal partial int D { get; private protected set; } }"],
        ["init", "public partial class C { [Bindable] public partial int A { get; init; } [Bindable] public partial int B { get; private init; } }"],
        ["virtual and override", "public partial class A { [Bindable] public virtual partial int X { get; set; } } public partial class B : A { [Bindable] public sealed override partial int X { get; set; } }"],
        ["override of a protected or init property", "public partial class A { [Bindable] protected virtual partial int X { get; set; } [Bindable] public virtual partial string? Y { get; init; } } public partial class B : A { [Bindable] protected override partial int X { get; set; } [Bindable] public override partial string? Y { get; init; } [Bindable] public partial int Z { get; set; } }"],
        ["override of an abstract property", "public abstract class A { public abstract int X { get; set; } } public partial class B : A { [Bindable] public override partial int X { get; set; } }"],
        ["hides", "public partial class A { [Bindable] public partial int X { get; set; } } public partial class B : A { [Bindable] public new partial string? X { get; set; } }"],
        ["base classes", "public abstract partial class A<T> { [Bindable] public partial T? X { get; set; } [Bindable] protected partial int P { get; set; } } public class B : A<int[]>; public partial class C : B { [Bindable] public partial int Y { get; set; } }"],
        ["derived class inside its base class", "public partial class A { [Bindable] public partial int X { get; set; } public sealed partial class B : A { [Bindable] public partial int Y { get; set; } } }"],
        ["base class with a property Bind", "public class A { public int Bind => 1; } public partial class B : A { [Bindable] public partial int X { get; set; } }"],
        ["record", "public partial record R(string Name) { [Bindable] public partial int X { get; set; } } public sealed partial record S(string Name, int Y) : R(Name) { [Bindable] public partial int Z { get; set; } }"],
        ["dispatcher object", "public partial class C : DispatcherObject { [Bindable] public partial int X { get; set; } }"],
        ["object that notifies its runs", "public partial class C : IRunNotifier { [Bindable(Kind = 2)] public partial string? X { get; set; } [Bindable(Kind = 3)] public partial dynamic? Y { get; private set; } bool IRunNotifier.Notifies(Run run, int kind) => false; void IRunNotifier.NotifyRuns(Binding property, int kind) { } } public partial class D : C { [Bindable(Kind = 1, IsCorrected = true)] internal partial int Z { get; init; } }"],
        ["obsolete", "public partial class C { [Bindable, Obsolete] public partial int X { get; set; } }"],
        ["names that the generator uses", "public partial class C { [Bindable] public partial int Owner { get; set; } [Bindable] public partial int owner { get; set; } [Bindable] public partial int _owner { get; set; } [Bindable] public partial int value { get; set; } [Bindable] public partial int Binding { get; set; } }"],
        ["names of an attribute in the generated code", "public partial class C { [Bindable] public partial int JsonIgnore { get; set; } [Bindable] public partial int System { get; set; } public class JsonIgnoreAttribute; }"],
        ["without nullable types", "#nullable disable\npublic partial class C { [Bindable] public partial string X { get; set; } }"],
        ["documented", "/// <summary>A class.</summary>\npublic partial class C { /// <summary>A property.</summary>\n[Bindable] public partial int X { get; set; } }"],
        ["primary constructor", "public partial class C(int x) { [Bindable] public partial int X { get; set; } = x; }"],
        ["attribute with its full name", "public partial class C { [XenoAtom.Reactive.BindableAttribute(IsCorrected = true)] public partial int X { get; set; } }"],
    ];

    [TestMethod]
    [DynamicData(nameof(ClassesThatCompile))]
    public void Class_Compiles(string _, string source) => new TestProject(source).Emit();

    [TestMethod]
    public void DynamicPropertyWithAKind_NeedsNoBinder()
    {
        var project = new TestProject("""
            public partial class C : IRunNotifier
            {
                [Bindable(Kind = 1)] public partial dynamic? X { get; set; }
                public bool Notifies(Run run, int kind) => false;
                public void NotifyRuns(Binding property, int kind) { }
            }
            """);
        using var reader = new PEReader(new MemoryStream(project.Emit()));
        var metadata = reader.GetMetadataReader();
        Assert.DoesNotContain("Microsoft.CSharp", metadata.AssemblyReferences.Select(h => metadata.GetString(metadata.GetAssemblyReference(h).Name)));
    }

    [TestMethod]
    public void Class_HasNoOtherMembersThanBind()
    {
        var project = new TestProject("public sealed partial class C { [Bindable] public partial int X { get; set; } }");
        const string expected = """
            // <auto-generated/>
            #nullable enable
            #pragma warning disable CS0108, CS0109, CS0612, CS0618 // hides or does not hide an inherited member, is obsolete

            partial class C
            {
                [global::System.Diagnostics.DebuggerBrowsable(global::System.Diagnostics.DebuggerBrowsableState.Never)]
                private global::XenoAtom.Reactive.BindableStorage __bindables = global::XenoAtom.Reactive.BindableStorage.Create();

                public partial int @X
                {
                    get => this.__bindables.TryRead(this, 0) ? field : this.__bindables.Read(this, field, __BindableProperties.@X);
                    set => this.__bindables.Write(this, 0, ref field, value);
                }

                /// <summary>Gets the bindable properties of this object as bindings, to tie one to another or pass it where a <see cref="global::XenoAtom.Reactive.Binding{T}"/> or <see cref="global::XenoAtom.Reactive.Source{T}"/> is expected.</summary>
                [global::System.Text.Json.Serialization.JsonIgnoreAttribute]
                public Bindings Bind => new(this);

                /// <summary>The bindable properties of an object as bindings: read, write, tie one to another with <see cref="global::XenoAtom.Reactive.Binding{T}.BindTo"/>, or pass one to a control that shows and changes the value.</summary>
                /// <remarks>Get it from the <c>Bind</c> property of the object, such as <c>model.Bind.Property</c>.</remarks>
                public readonly struct Bindings
                {
                    private readonly global::C __owner;

                    internal Bindings(global::C owner) => __owner = owner;

                    /// <summary>Gets the binding of the property <c>X</c>.</summary>
                    public global::XenoAtom.Reactive.Binding<int> @X => new(__owner, __BindableProperties.@X);
                }

                private static class __BindableProperties
                {
                    private static readonly global::XenoAtom.Reactive.BindableStorageGetter __bindables = static owner => ref ((global::C)owner).__bindables;

                    public static readonly global::XenoAtom.Reactive.BindableProperty<int> @X = new("X", 0, __bindables, static (owner, value, isWrite) => { if (isWrite) ((global::C)owner).@X = value.UnsafeGet<int>(); else value.UnsafeSet<int>(((global::C)owner).@X); }, isReadOnly: false, isCorrected: false);
                }
            }

            """;
        Assert.AreEqual(expected.ReplaceLineEndings("\n"), project.Generated.Single());
    }

    [TestMethod]
    public void Property_ThatStaysNull_IsAWarningOfTheCompiler()
    {
        // As for any property that is not null and gets no value.
        const string source = "public partial class C { [Bindable] public partial string X { get; set; } }";
        Assert.StartsWith("CS9264", new TestProject(source).GetProblems().Single());
        Assert.IsEmpty(new TestProject($"#nullable enable annotations\n#nullable disable warnings\n{source}").GetProblems());
    }

    [TestMethod]
    public void ClassOfAnotherAssembly_CanBeWrittenAndReadAsJson()
    {
        var models = new TestProject("""
            public partial class Shape { [Bindable] public partial int Width { get; set; } }
            public class WithBind { public int Bind => 7; }
            public sealed partial class Named : WithBind { [Bindable] public partial int X { get; set; } }
            public sealed partial record Point(string Name) { [Bindable] public partial int X { get; set; } }
            """, name: "Models");
        var app = new TestProject("""
            public sealed partial class Circle : Shape { [Bindable] public partial int Radius { get; set; } }

            public static class Program
            {
                public static string Run()
                {
                    var circle = System.Text.Json.JsonSerializer.Serialize(new Circle { Width = 1, Radius = 2 });
                    var named = System.Text.Json.JsonSerializer.Serialize(new Named { X = 3 });
                    var point = System.Text.Json.JsonSerializer.Serialize(new Point("A") { X = 4 });
                    var copy = System.Text.Json.JsonSerializer.Deserialize<Circle>(circle)!;
                    return $"{circle} {named} {point} {copy.Width} {copy.Radius}";
                }
            }
            """, models);

        // Only the generated Bind is left out, and not a value that a base class has under this name.
        Assert.AreEqual("""{"Radius":2,"Width":1} {"X":3,"Bind":7} {"Name":"A","X":4} 1 2""", app.Run(models));
    }

    [TestMethod]
    public void ClassThatConvertsToADispatcherObject_KeepsItsOwnValues()
    {
        // The object is no DispatcherObject. The conversion would give the storage another object.
        var project = new TestProject("""
            public partial class C
            {
                private readonly State<int> _other = new(0);
                [Bindable] public partial int X { get; set; }
                public static implicit operator DispatcherObject(C c) => c._other;
            }

            public static class Program
            {
                public static string Run()
                {
                    var c = new C();
                    var seen = new List<int>();
                    var queue = new RunQueue();
                    queue.Add(() => seen.Add(c.X));
                    queue.Flush();
                    c.X = 1;
                    queue.Flush();
                    c.Bind.X.BindTo(new State<int>(65));
                    c.X = 99;
                    return $"{string.Join(" ", seen)} {c.X}";
                }
            }
            """);
        Assert.AreEqual("0 1 99", project.Run());
    }

    [TestMethod]
    public void Binding_IsReadOnly_WhenTheSetterIsNotForEverybody()
    {
        var project = new TestProject("""
            public partial class C
            {
                [Bindable] public partial int A { get; set; }
                [Bindable] public partial int B { get; private set; } = 2;
                [Bindable] public partial int D { get; init; }
            }

            public static class Program
            {
                public static string Run()
                {
                    var c = new C { D = 3 };
                    c.Bind.A.SetValue(1);
                    return $"{c.Bind.A.IsReadOnly} {c.Bind.B.IsReadOnly} {c.Bind.D.IsReadOnly} {c.A + c.Bind.B.GetValue() + c.Bind.D.GetValue()}";
                }
            }
            """);
        Assert.AreEqual("False True True 6", project.Run());
    }

    [TestMethod]
    public void BaseClass_CanGetPropertiesInAnotherAssembly()
    {
        // The derived class was compiled with the first version of its base class, and runs with the second one.
        const string first = "public partial class Shape { [Bindable] public partial int Width { get; set; } [Bindable] internal partial int Hidden { get; set; } }";
        const string second = "public partial class Shape { [Bindable] public partial string? Name { get; set; } [Bindable] public partial int Width { get; set; } [Bindable] public partial int Height { get; set; } [Bindable] internal partial int Hidden { get; set; } }";
        var oldBase = new TestProject(first, name: "Shapes");
        var newBase = new TestProject(second, name: "Shapes");
        var app = new TestProject("""
            public sealed partial class Circle : Shape { [Bindable] public partial int Radius { get; set; } }

            public static class Program
            {
                public static string Run()
                {
                    var circle = new Circle { Width = 1, Radius = 2 };
                    var (width, radius) = (0, 0);
                    var queue = new RunQueue();
                    queue.Add(() => { _ = circle.Width; width++; });
                    queue.Add(() => { _ = circle.Bind.Radius.GetValue(); radius++; });
                    queue.Flush();
                    circle.Bind.Width.SetValue(5);
                    queue.Flush();
                    circle.Radius = 6;
                    circle.Radius = 7;
                    queue.Flush();
                    return $"{circle.Width} {circle.Radius} {width} {radius}";
                }
            }
            """, oldBase);
        Assert.AreEqual("5 7 2 2", app.Run(oldBase));
        Assert.AreEqual("5 7 2 2", app.Run(newBase));
    }

    [TestMethod]
    public void Override_HasTheValueAndTheBindingOfItsBaseClass()
    {
        // Each class has a storage of its own, so with a second value the binding of the base class would not be the one of the property.
        var project = new TestProject("""
            public partial class A { [Bindable] public virtual partial int X { get; set; } [Bindable] public partial int Y { get; set; } }
            public class B : A { public override int X { get => base.X; set => base.X = Math.Max(0, value); } }
            public sealed partial class C : B { [Bindable] public partial int Z { get; set; } [Bindable] public override partial int X { get; set; } }

            public static class Program
            {
                public static string Run()
                {
                    var c = new C { X = -1, Y = 2, Z = 3 };
                    var a = (A)c;
                    var result = $"{c.X} {a.Bind.X == c.Bind.X} ";
                    var source = new State<int>(42);
                    a.Bind.X.BindTo(source);
                    var sum = 0;
                    var queue = new RunQueue();
                    queue.Add(() => sum = a.X + c.Bind.X.GetValue());
                    queue.Flush();
                    result += $"{c.Bind.X.IsBound} {a.X} {a.Bind.X.GetValue()} {sum} ";
                    source.Value = 1;
                    queue.Flush();
                    result += $"{sum} ";
                    c.Bind.X.Unbind();
                    c.X = 5;
                    queue.Flush();
                    return $"{result}{sum} {source.Value} {c.Y} {c.Z}";
                }
            }
            """);
        Assert.AreEqual("0 True True 42 42 84 2 10 1 2 3", project.Run());
    }

    [TestMethod]
    public void Property_OfTypeDynamic_NeedsNoRuntimeBinder()
    {
        // NativeAOT has none.
        var project = new TestProject("""
            public partial class C { [Bindable] public partial dynamic? X { get; set; } [Bindable] public partial List<dynamic>? Y { get; set; } }

            public static class Program
            {
                public static string Run()
                {
                    var c = new C { X = 1 };
                    object? last = null;
                    var queue = new RunQueue();
                    queue.Add(() => last = c.X);
                    queue.Flush();
                    c.X = "text";
                    queue.Flush();
                    c.Bind.X.SetValue((object?)c.Bind.X.GetValue() is "text" ? 2 : 3);
                    return $"{last} {c.X as object}";
                }
            }
            """);
        Assert.AreEqual("text 2", project.Run());
        using var reader = new PEReader(new MemoryStream(project.Emit()));
        var metadata = reader.GetMetadataReader();
        Assert.DoesNotContain("Microsoft.CSharp", metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name)));
    }

    [TestMethod]
    [DataRow("public partial class A { [Bindable] public partial int X { get; set; } } public partial class B : A { [Bindable] public int Bad { get; set; } [Bindable] public partial int Y { get; set; } }")]
    [DataRow("public partial class A { [Bindable] public int Bad { get; set; } [Bindable] public partial int X { get; set; } } public partial class B : A { [Bindable] public partial int Y { get; set; } }")]
    public void Property_WithAnError_LeavesTheBindingsOfTheOthers(string source)
    {
        // Whoever writes a class sees one error, and not one for each use of its other properties.
        var problems = new TestProject($"{source} public static class Use {{ public static bool Of(B b) => b.Bind.X.IsBound || b.Bind.Y.IsBound; }}").GetProblems();
        Assert.HasCount(1, problems, string.Join("\n", problems));
        Assert.StartsWith("XAR002", problems[0]);
    }

    [TestMethod]
    public void BaseClass_InAnotherProject_IsTheSameForAnEditor()
    {
        // The editor knows the sources of the other project, with what the generator has written there.
        var library = new TestProject("public partial class A { [Bindable] public partial int X { get; set; } }", name: "Library");
        const string source = "public partial class B : A { [Bindable] public partial int Y { get; set; } } public static class Use { public static bool Of(B b) => b.Bind.X.IsBound; }";
        var (build, editor) = (new TestProject(source, library), new TestProject(source, library, usesFile: false));
        build.Emit();
        editor.Emit();
        Assert.AreSequenceEqual(build.Generated, editor.Generated);
    }

    [TestMethod]
    public void Classes_WhoseNamesDifferOnlyInTheCase_HaveTwoFiles()
    {
        // The compiler takes the names of generated files for equal then, and leaves out all that the generator writes.
        var project = new TestProject("public partial class Io { [Bindable] public partial int X { get; set; } } public partial class IO { [Bindable] public partial int X { get; set; } }");
        project.Emit();
        Assert.HasCount(2, project.Generated);
    }

    [TestMethod]
    public void Class_CanHaveMoreThan64Properties()
    {
        var properties = string.Join("\n", Enumerable.Range(0, 130).Select(static i => $"[Bindable] public partial int P{i} {{ get; set; }}"));
        var reads = string.Join("\n", Enumerable.Range(0, 130).Select(static i => $"queue.Add(() => sum += c.P{i});"));
        var project = new TestProject($$"""
            public sealed partial class C { {{properties}} }

            public static class Program
            {
                public static string Run()
                {
                    var c = new C();
                    var sum = 0;
                    var queue = new RunQueue();
                    {{reads}}
                    queue.Flush();
                    c.P0 = 1;
                    c.P63 = 10;
                    c.P64 = 100;
                    c.P129 = 1000;
                    queue.Flush();
                    return sum.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            """);
        Assert.AreEqual("1111", project.Run());
    }

    [TestMethod]
    public void Change_WritesOnlyTheFileOfItsClass()
    {
        const string source = "public partial class A { [Bindable] public partial int X { get; set; } } public partial class B { [Bindable] public partial int Y { get; set; } public void M() { } }";
        var project = new TestProject(source);

        // Another method, and more text before the classes: all is the same for the generator.
        var results = RunAgain(project, "// A comment.\n" + source.Replace("M() { }", "M() { Y++; }"));
        Assert.IsTrue(results.TrackedSteps[BindableGenerator.PropertiesStep].All(IsUnchanged));
        Assert.IsTrue(results.TrackedSteps[BindableGenerator.TypesStep].All(IsUnchanged));
        Assert.IsTrue(results.TrackedOutputSteps.SelectMany(static step => step.Value).All(IsUnchanged));

        // A property of one class.
        results = RunAgain(project, source.Replace("int Y", "string? Y"));
        Assert.HasCount(1, results.TrackedOutputSteps.SelectMany(static step => step.Value).Where(static step => !IsUnchanged(step)).ToArray());

        static bool IsUnchanged(IncrementalGeneratorRunStep step)
            => step.Outputs.All(static output => output.Reason is IncrementalStepRunReason.Unchanged or IncrementalStepRunReason.Cached);

        static GeneratorRunResult RunAgain(TestProject project, string source)
            => project.Driver
                .RunGenerators(project.Compilation.ReplaceSyntaxTree(project.Compilation.SyntaxTrees[0], TestProject.Parse(source)))
                .GetRunResult()
                .Results[0];
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Generators.Tests;

[TestClass]
public sealed class AnalyzerTests
{
    [TestMethod]
    [DataRow("public class C { [Bindable] public partial int X { get; set; } }", "XAR001", "'C' must be partial")]
    [DataRow("public class Outer { public partial class C { [Bindable] public partial int X { get; set; } } }", "XAR001", "'Outer' must be partial")]
    [DataRow("public partial class C { [Bindable(Kind = 1)] public partial int X { get; set; } }", "XAR007", "'C' must implement IRunNotifier")]
    [DataRow("public partial record C : IRunNotifier { [Bindable(Kind = 1)] public partial int X { get; set; } public bool Notifies(Run run, int kind) => false; public void NotifyRuns(Binding property, int kind) { } }", "XAR007", "cannot be a record")]
    [DataRow("public partial class A { [Bindable] public virtual partial int X { get; set; } } public partial class B : A, IRunNotifier { [Bindable(Kind = 1)] public override partial int X { get; set; } public bool Notifies(Run run, int kind) => false; public void NotifyRuns(Binding property, int kind) { } }", "XAR007", "cannot override a bindable one")]
    [DataRow("public partial struct C { [Bindable] public partial int X { get; set; } }", "XAR005", "'X' must be in a class")]
    [DataRow("public partial interface C { [Bindable] public partial int X { get; set; } }", "XAR005", "'X' must be in a class")]
    [DataRow("file partial class C { [Bindable] public partial int X { get; set; } }", "XAR001", "not local to its file")]
    [DataRow("public partial class C { [Bindable] public int X { get; set; } }", "XAR002", "'X' must be 'partial'")]
    [DataRow("public partial class C { [Bindable] public static partial int X { get; set; } }", "XAR002", "not static")]
    [DataRow("public partial class C { [Bindable] public partial int X { get; } }", "XAR002", "'{ get; set; }'")]
    [DataRow("public partial class C { [Bindable] public partial int this[int i] { get; set; } }", null, null)]
    [DataRow("public class C { [Bindable] public int this[int i] { get => i; set { } } }", "XAR002", "'this[]' must be 'partial'")]
    [DataRow("public partial class C { [Bindable] public partial int this[int i] { get; set; } public partial int this[int i] { get => i; set { } } }", "XAR002", "'this[]' must be 'partial', not static, and have '{ get; set; }' or '{ get; init; }' without code")]
    [DataRow("public partial record C([property: Bindable] int X);", "XAR002", "'X' must be 'partial'")]
    [DataRow("public partial class C { [Bindable] public partial int X { get; set; } public int Bind; }", "XAR003", "a member 'Bind' of its own")]
    [DataRow("public partial class C { [Bindable] public partial int Bind { get; set; } }", "XAR003", "a member 'Bind' of its own")]
    [DataRow("public partial class C { [Bindable] public partial int X { get; set; } public class Bindings; }", "XAR003", "a member 'Bindings' of its own")]
    [DataRow("public partial class C { [Bindable] public partial int __owner { get; set; } }", "XAR003", "a member '__owner' of its own")]
    [DataRow("public partial class C { [Bindable] public partial int __bindables { get; set; } }", "XAR003", "a member '__bindables' of its own")]
    [DataRow("public partial class C { [Bindable] public partial int X { get; set; } private int __BindableProperties; }", "XAR003", "a member '__BindableProperties' of its own")]
    [DataRow("public partial class C { [Bindable] public partial int X { get; set; } private int __bindables2; }", "XAR003", "a member '__bindables2' of its own")]
    [DataRow("public ref partial struct R { } public partial class C { [Bindable] public partial Span<int> X { get; set; } }", "XAR004", "the type 'Span<int>'")]
    [DataRow("public partial class C<T> where T : allows ref struct { [Bindable] public partial T X { get; set; } }", "XAR004", "the type 'T'")]
    public void Property_ThatCannotBeWritten(string source, string? id, string? message)
    {
        var problems = new TestProject(source).GetProblems().Where(static problem => problem.StartsWith("XAR", StringComparison.Ordinal)).ToArray();
        if (id is null)
        {
            // The compiler does not accept it, so it needs no message of the library.
            Assert.IsEmpty(problems);
            return;
        }

        Assert.HasCount(1, problems);
        Assert.StartsWith(id, problems[0]);
        Assert.Contains(message!, problems[0]);
    }

    [TestMethod]
    [DataRow("() => _field", "XAR101")]
    [DataRow("() => 1", "XAR101")]
    [DataRow("() => Simple + 1", "XAR101")]
    [DataRow("() => Name.Length", "XAR101")]
    [DataRow("() => { var x = _field; return x * 2; }", "XAR101")]
    [DataRow("() => X", null)]
    [DataRow("() => _state.Value", null)]
    [DataRow("() => _state.Peek()", null)]
    [DataRow("() => $\"{_state}\".Length", null)]
    [DataRow("() => _list.Count", null)]
    [DataRow("() => Calculated", null)]
    [DataRow("() => Overridden", null)]
    [DataRow("() => Get()", null)]
    [DataRow("() => _list.Sum(x => x)", null)]
    [DataRow("Get", null)]
    [DataRow("() => X = 5", "XAR102")]
    [DataRow("() => X++", "XAR102")]
    [DataRow("() => this.X += 5", "XAR102")]
    [DataRow("() => _state.Value = 5", "XAR102")]
    [DataRow("() => { _list.Add(1); return _list.Count; }", "XAR102")]
    [DataRow("() => _list[0] = 1", "XAR102")]
    [DataRow("() => { var c = new C(); c.X = X; return c.X; }", null)]
    [DataRow("() => new C { X = X }.X", null)]
    [DataRow("() => { var list = new BindableList<int>(); list.Add(X); return list.Count; }", null)]
    public void Computed_ThatReadsNothingOrWrites(string function, string? id)
    {
        var problems = new TestProject($$"""
            public partial class C
            {
                private int _field = 1;
                private readonly State<int> _state = new(1);
                private readonly BindableList<int> _list = [];
                [Bindable] public partial int X { get; set; }
                public int Simple { get; set; }
                public string Name { get; } = "";
                public int Calculated => X + 1;
                public virtual int Overridden { get; } = 1;
                public int Get() => _field++;
                public Computed<int> Create() => new({{function}});
            }
            """).GetProblems();
        Assert.AreEqual(id ?? "", string.Join(", ", problems.Select(static problem => problem.Split(':')[0])), string.Join("\n", problems));
    }

    [TestMethod]
    [DataRow("r.Bind.X.BindTo(c.Bind.Y)", true)]
    [DataRow("r.Bind.X.BindTo(1)", true)]
    [DataRow("(r.Bind).X.BindTo(state)", true)]
    [DataRow("r?.Bind.X.BindTo(state)", true)]
    [DataRow("new List<Source<int>>().ForEach(r.Bind.X.BindTo)", true)]
    [DataRow("derived.Bind.X.BindTo(state)", true)]
    [DataRow("other.Bind.Z.BindTo(state)", true)]
    [DataRow("c.Bind.Y.BindTo(r.Bind.X)", false)]
    [DataRow("r.Bind.X.SetValue(1)", false)]
    [DataRow("c.Bind.Y.BindTo(state)", false)]
    public void Property_OfARecordThatFollowsAnotherValue(string call, bool isReported)
    {
        // Records of the same project, and one of another assembly.
        var library = new TestProject("public partial record Other { [Bindable] public partial int Z { get; set; } }", name: "Library");
        var problems = new TestProject(
            $$"""
            public partial record R(string Name) { [Bindable] public partial int X { get; set; } }
            public sealed partial record Derived(string Name) : R(Name) { [Bindable] public partial int Y { get; set; } }
            public partial class C { [Bindable] public partial int Y { get; set; } }
            public static class Program { public static void Run(R r, Derived derived, Other other, C c, State<int> state) => {{call}}; }
            """,
            library).GetProblems();
        if (!isReported)
        {
            Assert.IsEmpty(problems);
            return;
        }

        Assert.HasCount(1, problems);
        Assert.StartsWith("XAR006: ", problems[0]);
        Assert.Contains("a property of the record", problems[0]);
    }

    [TestMethod]
    [DataRow("public State<int> P => new(1);", true)]
    [DataRow("public ReactiveValue P => new State<int>(1);", true)]
    [DataRow("public BindableList<int> P { get { return new(); } }", true)]
    [DataRow("public State<int> P { get; } = new(1);", false)]
    [DataRow("private State<int>? _p; public State<int> P => _p ??= new(1);", false)]
    [DataRow("public State<int> P() => new(1);", false)]
    public void Property_ThatCreatesAValueEachTime(string member, bool isReported)
    {
        var problems = new TestProject($"public class C {{ {member} }}").GetProblems();
        Assert.AreEqual(isReported ? "XAR103" : "", string.Join(", ", problems.Select(static problem => problem.Split(':')[0])));
    }
}

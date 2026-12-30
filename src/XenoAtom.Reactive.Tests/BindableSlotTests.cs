// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive.Tests;

/// <summary>A value goes to a source and back without its type. This has to work for each size, and for references in it.</summary>
[TestClass]
public sealed partial class BindableSlotTests
{
    private enum Small : byte
    {
        A,
        B = 200,
    }

    private enum Large : long
    {
        A,
        B = long.MinValue,
    }

    private readonly record struct Mixed(byte Number, string? Text, object? Item, double Size);

    [TestMethod]
    public void Value_OfEachType_GoesToTheSourceAndBack()
    {
        Verify(new Model(), static model => model.Bind.Bool, false, true);
        Verify(new Model(), static model => model.Bind.Small, Small.A, Small.B);
        Verify(new Model(), static model => model.Bind.Large, Large.A, Large.B);
        Verify(new Model(), static model => model.Bind.Decimal, 1m, decimal.MinValue);
        Verify(new Model(), static model => model.Bind.Nullable, null, 5);
        Verify(new Model(), static model => model.Bind.Text, "a", null);
        Verify(new Model(), static model => model.Bind.Mixed, new Mixed(1, "a", "b", 2), new Mixed(3, null, new object(), 4));
        Verify(new Model(), static model => model.Bind.Anything, "a", new object());
    }

    [TestMethod]
    public void Value_OfEachType_GoesToTheSourceAndBack_WithAKind()
    {
        Verify(new KindModel(), static model => model.Bind.Small, Small.A, Small.B);
        Verify(new KindModel(), static model => model.Bind.Mixed, new Mixed(1, "a", "b", 2), new Mixed(3, null, new object(), 4));
        Verify(new KindModel(), static model => model.Bind.Text, "a", null);
    }

    [TestMethod]
    public void AccessorOfAnApp_CanBeTheSource()
    {
        var model = new Model { Text = "own" };
        var store = new Store { Text = "stored" };
        model.Bind.Text.BindTo(new Binding<string?>(store, StoreAccessor.Instance));
        Assert.AreEqual("stored", model.Text);
        model.Text = "written";
        Assert.AreEqual("written", store.Text);
        Assert.AreEqual("written", model.Bind.Text.Peek());
        Assert.AreEqual("Text", model.Bind.Text.Accessor.Name);
        Assert.IsFalse(new Binding<string?>(store, StoreAccessor.Instance).IsBound);
        Assert.ThrowsExactly<InvalidOperationException>(() => new Binding<string?>(store, StoreAccessor.Instance).BindTo("a"));
        model.Bind.Text.Unbind();
        store.Text = "later";
        Assert.AreEqual("written", model.Text);
    }

    [TestMethod]
    public void BindingOfAnObjectWithoutTheProperty_Throws()
    {
        // The value would have another type, and nothing else checks it.
        var binding = new Binding<int>(new Box<string>(), new Box<int>().Bind.Value.Accessor);
        Assert.ThrowsExactly<InvalidCastException>(() => binding.GetValue());
        Assert.ThrowsExactly<InvalidCastException>(() => binding.Peek());
        Assert.ThrowsExactly<InvalidCastException>(() => binding.SetValue(1));
        Assert.ThrowsExactly<InvalidCastException>(() => binding.BindTo(new State<int>(1)));
        Assert.ThrowsExactly<InvalidCastException>(() => ReactiveInspector.Override(binding, 1));
    }

    [TestMethod]
    public void ValueWithoutAName_IsCalledValue()
    {
        // Their accessors have no field for the name, so that NativeAOT creates them when it compiles.
        var state = new State<int>(1);
        Assert.AreEqual("Value", ((Binding<int>)state).Accessor.Name);
        Assert.AreEqual("Value", ((Binding<int>)new State<int>(1) { IsCorrected = true }).Accessor.ToString());
        Assert.AreEqual("Value", ((Binding<int>)new Computed<int>(() => state.Value)).Accessor.Name);
        Assert.AreEqual("Value", ((Source<int>)new LiveState<int>(1)).Binding.Accessor.Name);
    }

    private static void Verify<TModel, T>(TModel model, Func<TModel, Binding<T>> getBinding, T first, T second)
        where TModel : class
    {
        var property = getBinding(model);
        var values = new List<T>();
        using var run = new TestRun(() => values.Add(property.GetValue()));
        property.SetValue(first);
        run.Update();

        // A value to follow, which a collection of the garbage must not move away.
        var state = new State<T>(second);
        property.BindTo(state);
        GC.Collect();
        run.Update();
        property.SetValue(first);
        Assert.AreEqual(first, state.Value);
        run.Update();
        state.Value = second;
        Assert.AreEqual(second, property.Peek());
        run.Update();
        CollectionAssert.AreEqual(new[] { first, second, first, second }, values);

        // An override, and back.
        var change = ReactiveInspector.Override(property, first);
        Assert.AreEqual(first, property.GetValue());
        Assert.IsTrue(ReactiveInspector.TryGetValue(property, out var boxed));
        Assert.AreEqual(first, (T?)boxed);
        Assert.IsTrue(change.Restore());
        Assert.AreEqual(second, property.GetValue());

        // The property keeps the last value.
        property.Unbind();
        state.Value = first;
        Assert.AreEqual(second, property.GetValue());

        // A function is read-only, and a constant ends it.
        property.BindTo(new Computed<T>(() => state.Value));
        Assert.AreEqual(first, property.GetValue());
        Assert.ThrowsExactly<InvalidOperationException>(() => property.SetValue(second));
        property.BindTo(second);
        Assert.IsFalse(property.IsBound);
        Assert.AreEqual(second, property.GetValue());
    }

    private sealed partial class Model
    {
        [Bindable] public partial bool Bool { get; set; }

        [Bindable] public partial Small Small { get; set; }

        [Bindable] public partial Large Large { get; set; }

        [Bindable] public partial decimal Decimal { get; set; }

        [Bindable] public partial int? Nullable { get; set; }

        [Bindable] public partial string? Text { get; set; }

        [Bindable] public partial Mixed Mixed { get; set; }

        [Bindable] public partial dynamic? Anything { get; set; }
    }

    private sealed partial class Box<T>
    {
        [Bindable] public partial T? Value { get; set; }
    }

    private sealed partial class KindModel : DispatcherObject, IRunNotifier
    {
        [Bindable(Kind = 1)] public partial Small Small { get; set; }

        [Bindable(Kind = 1)] public partial Mixed Mixed { get; set; }

        [Bindable(Kind = 1)] public partial string? Text { get; set; }

        private readonly HashSet<Run> _runs = [];

        bool IRunNotifier.Notifies(Run run, int kind)
        {
            _runs.Add(run);
            return true;
        }

        void IRunNotifier.NotifyRuns(Binding property, int kind)
        {
            foreach (var run in _runs)
            {
                run.Invalidate(property);
            }
        }
    }

    private sealed class Store
    {
        public string? Text { get; set; }
    }

    private sealed class StoreAccessor() : BindingAccessor<string?>("Stored", isReadOnly: false, isCorrected: false)
    {
        public static readonly StoreAccessor Instance = new();

        public override string? GetValue(object owner) => ((Store)owner).Text;

        public override void SetValue(object owner, string? value) => ((Store)owner).Text = value;
    }
}

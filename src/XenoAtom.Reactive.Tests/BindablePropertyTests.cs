// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class BindablePropertyTests
{
    [TestMethod]
    public void Property_WakesOnlyWhatHasReadIt()
    {
        var service = new Service { Memory = 10 };
        var (memory, limit) = (new TestRun(() => _ = service.Memory), new TestRun(() => _ = service.Bind.Limit.GetValue()));
        memory.Update();
        limit.Update();
        service.Memory = 20;
        Assert.IsTrue(memory.IsInvalid);
        Assert.IsFalse(limit.IsInvalid);
        Assert.AreEqual("Service.Memory", memory.Invalidations.Single());
        service.Bind.Limit.SetValue(300);
        Assert.IsTrue(limit.Update());
        Assert.AreEqual(300, service.Limit);
        service.Limit = 300;
        Assert.IsFalse(limit.IsInvalid);
    }

    [TestMethod]
    public void Object_HasNoTable_UntilARunReadsIt()
    {
        var service = new Service { Memory = 1 };
        service.Memory += service.Limit;
        Assert.IsFalse(HasTable(service));
        _ = service.Bind.Memory.Peek();
        Assert.IsFalse(HasTable(service));
        new TestRun(() => _ = service.Memory).Update();
        Assert.IsTrue(HasTable(service));

        // Not for what the run itself has created.
        Service? created = null;
        new TestRun(() =>
        {
            created = new Service();
            created.Memory = created.Limit;
            created.Limit++;
        }).Update();
        Assert.IsFalse(HasTable(created!));

        static bool HasTable(Service service) => ((BindableProperty<double>)service.Bind.Memory.Accessor).HasTable(service);
    }

    [TestMethod]
    public void BindTo_ReadsAndWritesTheSource()
    {
        var service = new Service { Limit = 100 };
        var slider = new Slider { Value = 5 };
        var run = new TestRun(() => _ = slider.Value);
        run.Update();

        slider.Bind.Value.BindTo(service.Bind.Limit);
        Assert.IsTrue(slider.Bind.Value.IsBound);
        Assert.AreEqual(100, slider.Value);
        Assert.IsTrue(run.Update());

        // Each direction, and nobody copies a value.
        service.Limit = 200;
        Assert.IsTrue(run.IsInvalid);
        Assert.AreEqual(200, slider.Value);
        slider.Value = 300;
        Assert.AreEqual(300, service.Limit);
        run.Update();

        slider.Bind.Value.Unbind();
        Assert.IsFalse(slider.Bind.Value.IsBound);
        Assert.AreEqual(300, slider.Value);
        service.Limit = 400;
        Assert.AreEqual(300, slider.Value);
        run.Update();
        service.Limit = 500;
        Assert.IsFalse(run.IsInvalid);
        slider.Value = 1;
        Assert.IsTrue(run.IsInvalid);
    }

    [TestMethod]
    public void BindTo_TakesAValue_AStateOrAComputedValue()
    {
        var slider = new Slider();
        slider.Bind.Value.BindTo(7);
        Assert.IsFalse(slider.Bind.Value.IsBound);
        Assert.AreEqual(7, slider.Value);

        var state = new State<double>(1);
        slider.Bind.Value.BindTo(state);
        slider.Value = 2;
        Assert.AreEqual(2, state.Value);

        var twice = new Computed<double>(() => state.Value * 2);
        var run = new TestRun(() => _ = slider.Value);
        run.Update();
        slider.Bind.Value.BindTo(twice);
        Assert.IsTrue(run.Update());
        state.Value = 3;
        Assert.IsTrue(run.Update());
        Assert.AreEqual(6, slider.Value);
        Assert.Contains("Slider.Value follows Computed<Double>, which is read-only", Assert.ThrowsExactly<InvalidOperationException>(() => slider.Value = 1).Message);

        // A value ends the binding.
        slider.Bind.Value.BindTo(8);
        Assert.AreEqual((8, false), (slider.Value, slider.Bind.Value.IsBound));
    }

    [TestMethod]
    public void BindTo_FollowsAChain_ButNoLoop()
    {
        var (first, second, third) = (new Slider(), new Slider(), new Slider { Value = 9 });
        first.Bind.Value.BindTo(second.Bind.Value);
        second.Bind.Value.BindTo(third.Bind.Value);
        Assert.AreEqual(9, first.Value);
        first.Value = 10;
        Assert.AreEqual(10, third.Value);
        Assert.Contains("follows Slider.Value itself", Assert.ThrowsExactly<InvalidOperationException>(() => third.Bind.Value.BindTo(first.Bind.Value)).Message);
        Assert.ThrowsExactly<InvalidOperationException>(() => third.Bind.Value.BindTo(third.Bind.Value));
        Assert.IsFalse(third.Bind.Value.IsBound);
        first.Bind.Value.BindTo(third.Bind.Value);
        second.Bind.Value.Unbind();
        third.Value = 11;
        Assert.AreEqual((11, 10), (first.Value, second.Value));
    }

    [TestMethod]
    public void BindTo_InARun_FollowsTheWriteRules()
    {
        var (slider, service) = (new Slider(), new Service());
        Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() =>
        {
            _ = slider.Value;
            slider.Bind.Value.BindTo(service.Bind.Limit);
        }).Update());
        Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => slider.Bind.Value.BindTo(service.Bind.Limit)) { IsPureRun = true }.Update());
        Assert.IsFalse(slider.Bind.Value.IsBound);

        // A control that the run builds.
        Slider? created = null;
        new TestRun(() =>
        {
            created = new Slider();
            created.Bind.Value.BindTo(service.Bind.Limit);
            _ = created.Value;
        }).Update();
        service.Limit = 77;
        Assert.AreEqual(77, created!.Value);
    }

    [TestMethod]
    public void EmptyBinding_SaysSo()
    {
        Assert.IsTrue(default(Binding<int>).IsEmpty);
        Assert.IsTrue(default(Binding).IsEmpty);
        Assert.IsTrue(((Binding)default(Binding<int>)).IsEmpty);
        Assert.AreEqual("", default(Binding).ToString());
        Assert.ThrowsExactly<InvalidOperationException>(static () => default(Binding<int>).GetValue());
        Assert.ThrowsExactly<InvalidOperationException>(static () => default(Binding<int>).BindTo(1));
        Assert.ThrowsExactly<ArgumentException>(static () => new Source<int>(default(Binding<int>)));
        Assert.ThrowsExactly<InvalidOperationException>(static () => ((Binding<int>)new State<int>(1)).BindTo(1));
        Assert.IsTrue(default(Source<int>).IsConstant);
    }

    [TestMethod]
    public void Bindings_AreEqual_ForTheSamePropertyOfTheSameObject()
    {
        var (first, second) = (new Service(), new Service());
        Assert.AreEqual(first.Bind.Limit, first.Bind.Limit);
        Assert.AreEqual(first.Bind.Limit.GetHashCode(), first.Bind.Limit.GetHashCode());
        Assert.IsTrue(first.Bind.Limit != second.Bind.Limit);
        Assert.IsTrue((Binding)first.Bind.Limit != first.Bind.Memory);
        Assert.IsTrue((Binding)first.Bind.Limit == first.Bind.Limit);
        Assert.IsTrue(first.Bind.Limit.Equals((object)first.Bind.Limit));
        Assert.IsFalse(((Binding)first.Bind.Limit).Equals((object)first.Bind.Memory));
        Assert.AreEqual("Service.Limit", first.Bind.Limit.ToString());
    }

    [TestMethod]
    public void Objects_ThatAreEqual_HaveTheirOwnReaders()
    {
        var (first, second) = (new AlwaysEqual { Value = 1 }, new AlwaysEqual { Value = 2 });
        Assert.AreEqual(first, second);
        var sum = 0;
        var both = new TestRun(() => sum = first.Value + second.Value);
        var last = new TestRun(() => _ = second.Value);
        both.Update();
        last.Update();
        first.Value = 10;
        Assert.IsTrue(both.Update());
        Assert.IsFalse(last.IsInvalid);
        second.Value = 20;
        Assert.IsTrue(both.Update());
        Assert.AreEqual(30, sum);

        // One of them goes, and the other one still wakes its readers.
        both.Dispose();
        Assert.IsTrue(last.Update());
        second.Value = 21;
        Assert.IsTrue(last.IsInvalid);
        Assert.AreNotEqual(first.Bind.Value, second.Bind.Value);
    }

    [TestMethod]
    public void Record_ComparesItsProperties_AndACopyHasItsOwnReaders()
    {
        var first = new Point("A") { X = 1 };
        var second = new Point("A") { X = 1 };
        var run = new TestRun(() => _ = first.X);
        run.Update();
        Assert.AreEqual(first, second);
        Assert.AreEqual(first.GetHashCode(), second.GetHashCode());

        var copy = first with { X = 5 };
        Assert.IsFalse(run.IsInvalid);
        Assert.AreEqual((1, 5), (first.X, copy.X));
        var copyRun = new TestRun(() => _ = copy.X);
        copyRun.Update();
        first.X = 2;
        Assert.IsTrue(run.IsInvalid);
        Assert.IsFalse(copyRun.IsInvalid);
        copy.X = 6;
        Assert.IsTrue(copyRun.IsInvalid);

        // Nobody has read the copy, so a function that only reads can make one, whether somebody has read the original or not.
        Assert.AreEqual(9, new Computed<int>(() => (first with { X = 9 }).X).Value);
        Assert.AreEqual(9, new Computed<int>(() => (second with { X = 9 }).X).Value);
        Point? third = null;
        new TestRun(() => third = new Point("B")).Update();
        Assert.AreEqual(9, new Computed<int>(() => (third! with { X = 9 }).X).Value);

        // Whoever has a copy and reads it later depends on it.
        var kept = first with { };
        var keptRun = new TestRun(() =>
        {
            kept.X = 7;
            _ = kept.X;
        });
        keptRun.Update();
        kept.X = 8;
        Assert.IsTrue(keptRun.IsInvalid);
        TestLoop.Run(_ =>
        {
            Assert.IsTrue(run.Update());
            var other = first with { };
            TestLoop.OnOtherThread(() => other.X = 3);
            Assert.AreEqual(3, other.X);
        });
    }

    [TestMethod]
    public void Record_CannotFollowAnotherValue_ButCanBeFollowed()
    {
        // The analyzer finds the direct call. It does not see where a variable comes from.
        var (point, circle) = (new Point("A") { X = 1 }, new Circle { Radius = 2 });
        var x = point.Bind.X;
        foreach (var source in (Source<int>[])[circle.Bind.Radius, new State<int>(3), 4])
        {
            Assert.StartsWith("Point.X cannot follow another value", Assert.ThrowsExactly<InvalidOperationException>(() => x.BindTo(source)).Message);
        }

        Assert.IsFalse(x.IsBound);
        Assert.AreEqual(1, point.X);

        // The value stays in the record, so a copy and a comparison see it.
        circle.Bind.Radius.BindTo(x);
        circle.Radius = 5;
        Assert.AreEqual(new Point("A") { X = 5 }, point);
        Assert.AreEqual(5, (point with { }).X);
        point.X = 6;
        Assert.AreEqual(6, circle.Radius);
        x.SetValue(7);
        Assert.AreEqual(7, circle.Radius);
    }

    [TestMethod]
    public void Object_BelongsToTheDispatcher_WithAndWithoutABaseClass()
    {
        var (model, control) = (new Service(), new Slider());
        TestLoop.Run(loop =>
        {
            TestLoop.OnOtherThread(() =>
            {
                model.Limit = 1;
                control.Value = 1;
            });
            var run = new TestRun(() => _ = model.Limit + control.Value);
            run.Update();
            model.Limit++;
            control.Value++;
            TestLoop.OnOtherThread(() =>
            {
                Assert.Contains("cannot use Service", Assert.ThrowsExactly<InvalidOperationException>(() => _ = model.Limit).Message);
                Assert.ThrowsExactly<InvalidOperationException>(() => model.Limit = 3);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = control.Value);
                Assert.ThrowsExactly<InvalidOperationException>(() => control.Value = 3);
                Assert.ThrowsExactly<InvalidOperationException>(() => control.Bind.Value.BindTo(3));
            });
            Assert.AreSame(loop.Dispatcher, control.Dispatcher);
        });
        TestLoop.OnOtherThread(() =>
        {
            model.Limit = 4;
            control.Value = 4;
        });
        Assert.AreEqual((4, 4), (model.Limit, control.Value));
    }

    [TestMethod]
    public void Read_FromAnotherThread_ChangesNothing() => TestLoop.Run(static loop =>
    {
        var model = new Service();
        var run = new TestRun(() => _ = model.Limit);
        run.Update();
        TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => _ = model.Memory).Update()));
        Assert.IsFalse(((BindableProperty<double>)model.Bind.Memory.Accessor).HasEntry(model));
        model.Limit++;
        Assert.IsTrue(run.Update());

        // Nobody has read this one, but it knows its dispatcher.
        var slider = new Slider();
        slider.TryAcquire(loop.Dispatcher!);
        TestLoop.OnOtherThread(() =>
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => _ = slider.Value).Update());
            Assert.ThrowsExactly<InvalidOperationException>(() => slider.Bind.Value.BindTo(new State<double>(1)));
        });
        Assert.IsFalse(((BindableProperty<double>)slider.Bind.Value.Accessor).HasTable(slider));
    });

    [TestMethod]
    public void Binding_NeedsAnObjectAndAProperty()
    {
        var accessor = new Slider().Bind.Value.Accessor;
        Assert.ThrowsExactly<ArgumentNullException>(() => new Binding<double>(null!, accessor));
        Assert.ThrowsExactly<ArgumentNullException>(() => new Binding<double>(new Slider(), null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => new Binding(null!, accessor));
        Assert.ThrowsExactly<ArgumentNullException>(() => new Binding(new Slider(), null!));
    }

    [TestMethod]
    public void Binding_FromAnotherThread_Throws_AlsoWhenNothingChanges() => TestLoop.Run(static loop =>
    {
        // One object knows its dispatcher itself, the other one through what the library keeps for it.
        var source = new State<double>(1);
        var (slider, model) = (new Slider(), new Service());
        slider.Bind.Value.BindTo(source);
        model.Bind.Limit.BindTo(source);
        new TestRun(() => _ = slider.Value + model.Limit).Update();
        foreach (var binding in new[] { slider.Bind.Value, model.Bind.Limit, model.Bind.Memory })
        {
            TestLoop.OnOtherThread(() =>
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = binding.IsBound);
                Assert.ThrowsExactly<InvalidOperationException>(binding.Unbind);
                Assert.ThrowsExactly<InvalidOperationException>(() => binding.BindTo(source));
                Assert.ThrowsExactly<InvalidOperationException>(() => binding.BindTo(2));
            });
        }

        Assert.AreEqual((true, true, false), (slider.Bind.Value.IsBound, model.Bind.Limit.IsBound, model.Bind.Memory.IsBound));
    });

    [TestMethod]
    public void Unbind_StaysWithItsObject_WhenTheSourceChangesTheVariable()
    {
        var (first, second) = (new Slider(), new Slider { Value = 42 });
        var binding = first.Bind.Value;
        binding.BindTo(new Computed<double>(() =>
        {
            binding = second.Bind.Value;
            return 7;
        }));
        binding.Unbind();
        Assert.IsFalse(first.Bind.Value.IsBound);
        Assert.AreEqual(7.0, first.Value);
        Assert.AreEqual(42.0, second.Value);
    }

    [TestMethod]
    public void Unbind_LeavesThePropertyBound_WhenItsValuesCannotBeCompared()
    {
        var source = new State<Picky>(new Picky(Picky.Bad));
        var box = new PickyBox { Item = new Picky(1) };
        box.Bind.Item.BindTo(source);
        var run = new TestRun(() => _ = box.Item);
        run.Update();

        Assert.ThrowsExactly<FormatException>(() => box.Bind.Item.Unbind());
        Assert.IsTrue(box.Bind.Item.IsBound);
        Assert.AreSame(source.Peek(), box.Item);
        Assert.ThrowsExactly<FormatException>(() => box.Bind.Item.BindTo(new Picky(Picky.Bad)));
        Assert.IsTrue(box.Bind.Item.IsBound);
        Assert.IsFalse(run.IsInvalid);

        source.Value = new Picky(2);
        Assert.IsTrue(run.IsInvalid);
        box.Bind.Item.Unbind();
        Assert.IsFalse(box.Bind.Item.IsBound);
        Assert.AreEqual(2, box.Item.Number);
    }

    [TestMethod]
    public void Unbind_KeepsTheValue_WhenAHookThrows()
    {
        var slider = new Slider { Value = 1 };
        var source = new State<double>(42);
        slider.Bind.Value.BindTo(source);
        var isThrowing = true;
        var run = new TestRun(() => _ = slider.Value)
        {
            WhenInvalidated = () =>
            {
                if (isThrowing)
                {
                    throw new FormatException();
                }
            },
        };
        run.Update();
        Assert.ThrowsExactly<FormatException>(() => slider.Bind.Value.Unbind());
        Assert.AreEqual((false, 42d, true), (slider.Bind.Value.IsBound, slider.Value, run.IsInvalid));

        // The same for a value in the place of a source.
        slider.Bind.Value.BindTo(source);
        run.Update();
        Assert.ThrowsExactly<FormatException>(() => slider.Bind.Value.BindTo(5));
        Assert.AreEqual((false, 5d, true), (slider.Bind.Value.IsBound, slider.Value, run.IsInvalid));

        isThrowing = false;
        run.Update();
        source.Value = 7;
        Assert.IsFalse(run.IsInvalid);
        slider.Value = 6;
        Assert.IsTrue(run.IsInvalid);
    }

    [TestMethod]
    public void IsCorrected_LetsARunWriteWhatItHasRead()
    {
        var scroll = new Scroll { Offset = 50, Extent = 100 };
        var run = new TestRun(() => scroll.Offset = Math.Clamp(scroll.Offset, 0, scroll.Extent));
        run.Update();
        scroll.Extent = 20;
        run.Update();
        Assert.AreEqual(20, scroll.Offset);
        Assert.IsTrue(run.IsInvalid);
        run.Update();
        Assert.IsFalse(run.IsInvalid);
        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => scroll.Extent = scroll.Extent + 1).Update());
        Assert.StartsWith("Scroll.Extent is written in TestRun, which has read it before.", exception.Message);
    }

    [TestMethod]
    public void DerivedClass_AndBaseClass_DoNotMixTheirProperties()
    {
        var circle = new Circle { Width = 1, Radius = 2 };
        var (width, radius) = (new TestRun(() => _ = circle.Width), new TestRun(() => _ = circle.Radius));
        width.Update();
        radius.Update();
        circle.Bind.Width.SetValue(5);
        Assert.IsTrue(width.IsInvalid);
        Assert.IsFalse(radius.IsInvalid);
        Assert.AreEqual(((Shape)circle).Bind.Width, circle.Bind.Width);
        circle.Radius = 3;
        Assert.IsTrue(radius.IsInvalid);
    }

    [TestMethod]
    public void CanWrite_AndTrySetValue_CoverChainsComputedOverrideReadOnlyEmptyAndThreads()
    {
        var (first, second, third, state) = (new Slider { Value = 1 }, new Slider { Value = 2 }, new Slider { Value = 3 }, new State<double>(4));
        var computed = new Computed<double>(() => state.Value * 2);
        var live = new LiveState<double>(5);
        var readOnly = new ReadOnlyModel(10);

        // Own writable property: does not allocate a BindableTable.
        Assert.IsTrue(first.Bind.Value.CanWrite);
        Assert.IsTrue(((Binding)first.Bind.Value).CanWrite);
        Assert.IsFalse(((Binding)first.Bind.Value).IsReadOnly);
        Assert.IsFalse(((Binding)first.Bind.Value).IsBound);
        Assert.IsFalse(((BindableProperty<double>)first.Bind.Value.Accessor).HasTable(first));
        Assert.IsTrue(first.Bind.Value.TrySetValue(11));
        Assert.AreEqual(11, first.Value);

        // Chain of several writable bindings ending in own value, then in State<T>.
        first.Bind.Value.BindTo(second.Bind.Value);
        second.Bind.Value.BindTo(third.Bind.Value);
        Assert.IsTrue(first.Bind.Value.CanWrite);
        Assert.IsTrue(((Binding)first.Bind.Value).CanWrite);
        Assert.IsTrue(((Binding)first.Bind.Value).IsBound);
        Assert.IsTrue(first.Bind.Value.TrySetValue(12));
        Assert.AreEqual(12, third.Value);

        third.Bind.Value.BindTo(state);
        Assert.IsTrue(first.Bind.Value.CanWrite);
        Assert.IsTrue(first.Bind.Value.TrySetValue(13));
        Assert.AreEqual(13, state.Value);

        // Computed value directly and through a chain.
        third.Bind.Value.BindTo(computed);
        Assert.IsFalse(first.Bind.Value.CanWrite);
        Assert.IsFalse(((Binding)first.Bind.Value).CanWrite);
        Assert.IsFalse(first.Bind.Value.IsReadOnly);
        Assert.IsFalse(((Binding<double>)computed).CanWrite);
        Assert.IsFalse(first.Bind.Value.TrySetValue(99));
        Assert.AreEqual(26, first.Value);

        // LiveState<T> directly and through a chain.
        third.Bind.Value.BindTo(live);
        Assert.IsFalse(first.Bind.Value.CanWrite);
        Assert.IsFalse(((Binding<double>)live).CanWrite);
        Assert.IsTrue(((Binding<double>)live).IsReadOnly);
        Assert.IsFalse(first.Bind.Value.TrySetValue(99));
        Assert.AreEqual(5, first.Value);

        // Override on a bound read-only chain makes it writable again, and Restore returns it to false.
        third.Bind.Value.BindTo(computed);
        Assert.IsFalse(first.Bind.Value.CanWrite);
        var propertyOverride = Inspection.ReactiveInspector.Override(second.Bind.Value, 50);
        Assert.IsTrue(first.Bind.Value.CanWrite);
        Assert.IsTrue(((Binding)first.Bind.Value).CanWrite);
        Assert.IsTrue(first.Bind.Value.TrySetValue(55));
        Assert.AreEqual(55, first.Value);
        propertyOverride.Restore();
        Assert.IsFalse(first.Bind.Value.CanWrite);

        // Property without a public setter (private set and init), directly and at the end of a chain.
        Assert.IsTrue(readOnly.Bind.Secret.IsReadOnly);
        Assert.IsTrue(((Binding)readOnly.Bind.Secret).IsReadOnly);
        Assert.IsFalse(readOnly.Bind.Secret.CanWrite);
        Assert.IsFalse(((Binding)readOnly.Bind.Secret).CanWrite);
        Assert.IsFalse(readOnly.Bind.Secret.TrySetValue(99));
        Assert.AreEqual(10, readOnly.Secret);

        Assert.IsTrue(readOnly.Bind.Fixed.IsReadOnly);
        Assert.IsFalse(readOnly.Bind.Fixed.CanWrite);
        Assert.IsFalse(readOnly.Bind.Fixed.TrySetValue(99));

        third.Bind.Value.BindTo(readOnly.Bind.Secret);
        Assert.IsFalse(first.Bind.Value.CanWrite);
        Assert.IsFalse(first.Bind.Value.TrySetValue(99));

        // Empty binding throws InvalidOperationException.
        Assert.ThrowsExactly<InvalidOperationException>(static () => _ = default(Binding).CanWrite);
        Assert.ThrowsExactly<InvalidOperationException>(static () => _ = default(Binding).IsReadOnly);
        Assert.ThrowsExactly<InvalidOperationException>(static () => _ = default(Binding).IsBound);
        Assert.ThrowsExactly<InvalidOperationException>(static () => _ = default(Binding<double>).CanWrite);
        Assert.ThrowsExactly<InvalidOperationException>(static () => default(Binding<double>).TrySetValue(1));

        // Wrong thread throws on the owner and on any object in the bound chain, including non-property DispatcherObject bindings.
        TestLoop.Run(static loop =>
        {
            var owned = new Slider { Value = 1 };
            var free = new Slider { Value = 2 };
            var ownedState = new State<int>(1);
            var ownedComputed = new Computed<int>(() => ownedState.Value * 2);
            var ownedLive = new LiveState<int>(3);
            free.Bind.Value.BindTo(owned.Bind.Value);
            new TestRun(() => _ = owned.Value + ownedComputed.Value + ownedLive.Value).Update();
            TestLoop.OnOtherThread(() =>
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = owned.Bind.Value.CanWrite);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = ((Binding)owned.Bind.Value).CanWrite);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = ((Binding)owned.Bind.Value).IsBound);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = ((Binding<int>)ownedState).IsBound);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = ((Binding)(Binding<int>)ownedState).IsBound);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = ((Binding<int>)ownedComputed).IsBound);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = ((Binding<int>)ownedLive).IsBound);
                Assert.ThrowsExactly<InvalidOperationException>(() => _ = free.Bind.Value.CanWrite);
                Assert.ThrowsExactly<InvalidOperationException>(() => owned.Bind.Value.TrySetValue(3));
                Assert.ThrowsExactly<InvalidOperationException>(() => free.Bind.Value.TrySetValue(3));
            });
        });
    }

    [TestMethod]
    public void CanWrite_DoesNotTrackDependencies_AndAllowsImmediateWriteInARun()
    {
        var slider = new Slider { Value = 1 };
        var state = new State<double>(2);
        var computed = new Computed<double>(() => state.Value * 2);

        // Asking CanWrite in a run does not make the run depend on the property, and allows writing right after.
        var canWrite = false;
        var run = new TestRun(() =>
        {
            canWrite = slider.Bind.Value.CanWrite;
            if (canWrite)
            {
                slider.Bind.Value.TrySetValue(5);
            }
        });
        run.Update();
        Assert.IsTrue(canWrite);
        Assert.AreEqual(5, slider.Value);
        Assert.IsEmpty(Inspection.ReactiveInspector.GetReads(run));

        // Binding the property to something else does not wake a run that only asked CanWrite.
        slider.Bind.Value.BindTo(computed);
        Assert.IsFalse(run.IsInvalid);

        // TrySetValue still respects write rules (e.g., pure run throws when writable).
        var pure = new TestRun(() => slider.Bind.Value.TrySetValue(1)) { IsPureRun = true };
        pure.Update(); // false because bound to computed: does not write, does not throw.
        slider.Bind.Value.Unbind();
        pure.Invalidate();
        Assert.ThrowsExactly<InvalidOperationException>(() => pure.Update());
    }
}

public sealed partial class Service
{
    [Bindable] public partial double Memory { get; set; }

    [Bindable] public partial double Limit { get; set; } = 256;
}

public sealed partial class Slider : DispatcherObject
{
    [Bindable] public partial double Value { get; set; }
}

public sealed partial class Scroll
{
    [Bindable(IsCorrected = true)] public partial int Offset { get; set; }

    [Bindable] public partial int Extent { get; set; }
}

public partial class Shape
{
    [Bindable] public partial int Width { get; set; }
}

public sealed partial class Circle : Shape
{
    [Bindable] public partial int Radius { get; set; }
}

public sealed partial record Point(string Name)
{
    [Bindable] public partial int X { get; set; }
}

internal sealed partial class PickyBox
{
    [Bindable] public partial Picky Item { get; set; } = new(0);
}

public sealed partial class AlwaysEqual : DispatcherObject
{
    [Bindable] public partial int Value { get; set; }

    public override bool Equals(object? obj) => obj is AlwaysEqual;

    public override int GetHashCode() => 1;
}

public sealed partial class ReadOnlyModel
{
    public ReadOnlyModel(double value)
    {
        Secret = value;
        Fixed = value;
    }

    [Bindable] public partial double Secret { get; private set; }

    [Bindable] public partial double Fixed { get; init; }
}

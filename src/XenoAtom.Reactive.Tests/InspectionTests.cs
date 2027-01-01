// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class InspectionTests
{
    [TestMethod]
    public void TryGetValue_ChecksTheThreadOfWhatAPropertyFollows() => TestLoop.Run(static loop =>
    {
        var state = new State<int>(1);
        new TestRun(() => { _ = state.Value; }).Update();
        var circle = new Circle();
        circle.Bind.Radius.BindTo(state);
        Binding radius = circle.Bind.Radius;
        Assert.IsTrue(ReactiveInspector.TryGetValue(radius, out var value));
        Assert.AreEqual(1, value);
        Assert.ThrowsExactly<InvalidOperationException>(() => TestLoop.OnOtherThread(() => ReactiveInspector.TryGetValue(radius, out _)));
    });

    [TestMethod]
    public void GetReads_NamesEachSourceOfARun()
    {
        var (service, state, list) = (new Service(), new State<int>(1) { Name = "count" }, new BindableList<int> { 1 });
        var twice = new Computed<double>(() => service.Limit * 2) { Name = "twice" };
        var run = new TestRun(() => _ = service.Memory + state.Value + list.Count + twice.Value + state.Value);
        Assert.IsEmpty(ReactiveInspector.GetReads(run));
        run.Update();

        var reads = ReactiveInspector.GetReads(run);
        Assert.AreSequenceEqual(["Service.Memory", "State<Int32> \"count\"", "BindableList<Int32>", "Computed<Double> \"twice\""], reads.Select(static read => read.ToString()));
        Assert.AreSame(service, reads[0].Owner);
        Assert.AreEqual("Memory", reads[0].Accessor.Name);
        Assert.AreEqual((Binding)service.Bind.Memory, reads[0]);
        Assert.AreEqual((Binding)(Binding<int>)state, reads[1]);
        Assert.AreSequenceEqual([(Binding)service.Bind.Limit], ReactiveInspector.GetReads(twice));
        Assert.IsEmpty(ReactiveInspector.GetReads(state));

        run.Dispose();
        Assert.IsEmpty(ReactiveInspector.GetReads(run));
    }

    [TestMethod]
    public void GetReads_ChangesNothing()
    {
        var (state, count) = (new State<int>(1), 0);
        var twice = new Computed<int>(() =>
        {
            count++;
            return state.Value * 2;
        });
        Assert.IsEmpty(ReactiveInspector.GetReads(twice));
        Assert.AreEqual(0, count);

        // Not connected: it stays so. After a change it says what the last run of the function has read.
        Assert.AreEqual(2, twice.Value);
        state.Value = 2;
        Assert.HasCount(1, ReactiveInspector.GetReads(twice));
        Assert.AreEqual(1, count);
        Assert.IsNull(state.Entry.Readers);
        Assert.IsNull(twice.Entry.Readers);

        // In another run: no dependency.
        var looking = new TestRun(() => _ = ReactiveInspector.GetReads(twice).Length + ReactiveInspector.GetOrigin((Binding<int>)twice).Kind.GetHashCode());
        looking.Update();
        Assert.IsEmpty(ReactiveInspector.GetReads(looking));
        state.Value = 3;
        Assert.IsFalse(looking.IsInvalid);
        Assert.AreEqual(1, count);
    }

    [TestMethod]
    public void GetReads_WhileTheRunRuns_HasOnlyTheReadsOfThisRun()
    {
        var (first, second, flag) = (new State<int>(1), new State<int>(2), new State<bool>(true));
        var counts = new List<int>();
        TestRun? run = null;
        run = new TestRun(() =>
        {
            _ = flag.Value ? first.Value + second.Value : 0;
            counts.Add(ReactiveInspector.GetReads(run!).Length);
        });
        run.Update();
        flag.Value = false;
        run.Update();
        Assert.AreSequenceEqual([3, 1], counts);

        // It ends after it was disposed.
        run = new TestRun(() =>
        {
            _ = first.Value;
            run!.Dispose();
            counts.Add(ReactiveInspector.GetReads(run).Length);
        });
        run.Update();
        Assert.AreEqual(0, counts[^1]);
    }

    [TestMethod]
    public void GetReads_KeepsNothingAlive()
    {
        var state = new State<int>(1);
        var weak = Create(state);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.IsFalse(weak.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Create(State<int> state)
        {
            var twice = new Computed<int>(() => state.Value * 2);
            _ = twice.Value;
            Assert.HasCount(1, ReactiveInspector.GetReads(twice));
            return new WeakReference(twice);
        }
    }

    [TestMethod]
    public void Inspection_FromAnotherThread_Throws() => TestLoop.Run(static loop =>
    {
        var service = new Service();
        var twice = new Computed<double>(() => service.Limit * 2);
        var run = new TestRun(() => _ = twice.Value);
        run.Update();
        TestLoop.OnOtherThread(() =>
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => ReactiveInspector.GetReads(run));
            Assert.ThrowsExactly<InvalidOperationException>(() => ReactiveInspector.GetReads(twice));
            Assert.ThrowsExactly<InvalidOperationException>(() => ReactiveInspector.GetOrigin(service.Bind.Limit));
            Assert.ThrowsExactly<InvalidOperationException>(() => ReactiveInspector.GetOrigin((Binding<double>)twice));
            var slider = new Slider();
            slider.Bind.Value.BindTo(twice);
            Assert.ThrowsExactly<InvalidOperationException>(() => ReactiveInspector.GetOrigin(slider.Bind.Value));
            Assert.ThrowsExactly<InvalidOperationException>(() => ReactiveInspector.Override(service.Bind.Limit, 1));
        });
    });

    [TestMethod]
    public void GetOrigin_SaysWhereAValueComesFrom()
    {
        var (service, slider, state) = (new Service(), new Slider(), new State<double>(3));
        var twice = new Computed<double>(() => state.Value * 2);

        Check(slider.Bind.Value, ValueOriginKind.Own, default, null);
        Assert.IsFalse(((BindableProperty<double>)slider.Bind.Value.Accessor).HasTable(slider));

        slider.Bind.Value.BindTo(service.Bind.Limit);
        Check(slider.Bind.Value, ValueOriginKind.Writable, service.Bind.Limit, null);
        Check(service.Bind.Limit, ValueOriginKind.Own, default, null);

        // The next step can be written by itself, but what it follows cannot.
        service.Bind.Limit.BindTo(twice);
        Check(slider.Bind.Value, ValueOriginKind.Function, service.Bind.Limit, twice);
        Check(service.Bind.Limit, ValueOriginKind.Function, (Binding<double>)twice, twice);
        Check((Binding<double>)twice, ValueOriginKind.Function, default, twice);
        Check((Binding<double>)state, ValueOriginKind.Own, default, null);

        service.Bind.Limit.BindTo(new LiveState<double>(1));
        Assert.AreEqual(ValueOriginKind.ReadOnly, ReactiveInspector.GetOrigin(slider.Bind.Value).Kind);
        Assert.ThrowsExactly<ArgumentException>(static () => ReactiveInspector.GetOrigin(default));

        static void Check(Binding property, ValueOriginKind kind, Binding source, ReactiveValue? function)
            => Assert.AreEqual(new ValueOrigin(kind, source, function), ReactiveInspector.GetOrigin(property));
    }

    [TestMethod]
    public void Values_CanBeFollowedUpToWhatSomebodyHasWritten()
    {
        // The example of doc/inspection.md.
        var (service, slider, state) = (new Service(), new Slider(), new State<double>(3) { Name = "state" });
        var sum = new Computed<double>(() => state.Value + service.Memory) { Name = "sum" };
        service.Bind.Limit.BindTo(sum);
        slider.Bind.Value.BindTo(service.Bind.Limit);
        _ = slider.Value;
        var (lines, seen) = (new List<string>(), new HashSet<Binding>());
        Explain(slider.Bind.Value);
        Assert.AreSequenceEqual(["Slider.Value", "  Service.Limit", "    Computed<Double> \"sum\"", "      State<Double> \"state\"", "      Service.Memory"], lines);

        // The function has read the state before this one has followed the function.
        var (loop, state2) = (new Slider(), new State<double>(1) { Name = "other" });
        var function = new Computed<double>(() => loop.Value + state2.Value) { Name = "function" };
        _ = function.Value;
        loop.Bind.Value.BindTo(function);
        lines.Clear();
        seen.Clear();
        Explain(loop.Bind.Value);
        Assert.AreSequenceEqual(["Slider.Value", "  Computed<Double> \"function\"", "    State<Double> \"other\""], lines);

        void Explain(Binding value, int depth = 0)
        {
            if (!seen.Add(value))
            {
                return;
            }

            lines.Add($"{new string(' ', depth * 2)}{value}");
            var origin = ReactiveInspector.GetOrigin(value);
            Binding[] next = !origin.Source.IsEmpty ? [origin.Source]
                : origin.Function is { } function ? ReactiveInspector.GetReads(function)
                : [];
            foreach (var source in next)
            {
                Explain(source, depth + 1);
            }
        }
    }

    [TestMethod]
    public void Override_GivesTheSourceBack()
    {
        var (slider, state) = (new Slider(), new State<double>(3));
        var twice = new Computed<double>(() => state.Value * 2);
        slider.Bind.Value.BindTo(twice);
        var seen = 0.0;
        var run = new TestRun(() => seen = slider.Value);
        run.Update();

        var changed = ReactiveInspector.Override(slider.Bind.Value, 50);
        Assert.IsTrue(run.Update());
        Assert.AreEqual(50, seen);
        Assert.IsTrue(changed.IsActive);
        Assert.AreEqual((Binding)(Binding<double>)twice, changed.Source);
        Assert.AreEqual((Binding)slider.Bind.Value, changed.Property);
        var origin = ReactiveInspector.GetOrigin(slider.Bind.Value);
        Assert.AreEqual(ValueOriginKind.Override, origin.Kind);
        Assert.AreSame(changed, origin.Source.Owner);
        var follower = new Slider();
        follower.Bind.Value.BindTo(slider.Bind.Value);
        Assert.AreEqual(new ValueOrigin(ValueOriginKind.Override, slider.Bind.Value, Function: null), ReactiveInspector.GetOrigin(follower.Bind.Value));

        // It can be written now, and does not follow the function.
        slider.Value = 60;
        Assert.IsTrue(run.Update());
        state.Value = 4;
        Assert.IsFalse(run.Update());
        Assert.AreEqual(60, seen);

        Assert.IsTrue(changed.Restore());
        Assert.IsTrue(run.Update());
        Assert.AreEqual(8, seen);
        Assert.IsFalse(changed.IsActive);
        Assert.IsFalse(changed.Restore());
        state.Value = 5;
        Assert.IsTrue(run.Update());
        Assert.AreEqual(10, seen);
    }

    [TestMethod]
    public void Override_OfAnOwnValue_GivesTheValueBack()
    {
        var slider = new Slider { Value = 7 };
        var run = new TestRun(() => _ = slider.Value);
        run.Update();
        var changed = ReactiveInspector.Override(slider.Bind.Value, 50);
        Assert.IsTrue(changed.Source.IsEmpty);
        Assert.AreEqual(50, slider.Value);
        run.Update();
        Assert.IsTrue(changed.Restore());
        Assert.IsTrue(run.Update());
        Assert.AreEqual(7, slider.Value);
        Assert.IsFalse(slider.Bind.Value.IsBound);
    }

    [TestMethod]
    [DataRow(0, 9.0)]
    [DataRow(1, 1.0)]
    [DataRow(2, 50.0)]
    [DataRow(3, 6.0)]
    public void Override_Ends_WhenTheAppBindsAgain(int way, double expected)
    {
        var slider = new Slider();
        var (other, state) = (new State<double>(9), new State<double>(3));
        var twice = new Computed<double>(() => state.Value * 2);
        slider.Bind.Value.BindTo(twice);
        var changed = ReactiveInspector.Override(slider.Bind.Value, 50);
        switch (way)
        {
            case 0:
                slider.Bind.Value.BindTo(other);
                break;
            case 1:
                slider.Bind.Value.BindTo(1);
                break;
            case 2:
                slider.Bind.Value.Unbind();
                break;
            default:
                slider.Bind.Value.BindTo(twice);
                break;
        }

        Assert.IsFalse(changed.IsActive);
        Assert.IsFalse(changed.Restore());
        Assert.AreEqual(expected, slider.Value);
    }

    [TestMethod]
    public void Override_OfAnOverride_TakesItsPlace()
    {
        var slider = new Slider();
        var state = new State<double>(3);
        var twice = new Computed<double>(() => state.Value * 2);
        slider.Bind.Value.BindTo(twice);
        var first = ReactiveInspector.Override(slider.Bind.Value, 1);
        var second = ReactiveInspector.Override(slider.Bind.Value, 2);
        Assert.IsFalse(first.IsActive);
        Assert.IsFalse(first.Restore());
        Assert.AreEqual(2, slider.Value);
        Assert.IsTrue(second.Restore());
        Assert.AreEqual(6, slider.Value);
    }

    [TestMethod]
    public void Override_InARun_IsReadLikeAnyValue()
    {
        var (slider, seen) = (new Slider(), 0.0);
        PropertyOverride? changed = null;
        var run = new TestRun(() =>
        {
            changed ??= ReactiveInspector.Override(slider.Bind.Value, 5);
            seen = slider.Value;
        });
        run.Update();
        slider.Value = 10;
        Assert.IsTrue(run.Update());
        Assert.AreEqual(10, seen);
    }

    [TestMethod]
    public void Override_ThatFails_ChangesNothing()
    {
        var (slider, isBad) = (new Slider { Value = 1 }, false);
        var run = new TestRun(() => _ = slider.Value) { WhenInvalidated = () => throw (isBad ? new FormatException() : new InvalidCastException()) };
        var first = default(PropertyOverride);
        Assert.ThrowsExactly<InvalidCastException>(() =>
        {
            run.Update();
            ReactiveInspector.Override(slider.Bind.Value, 2);
        });
        Assert.AreEqual((1.0, false), (slider.Value, slider.Bind.Value.IsBound));

        run.Dispose();
        first = ReactiveInspector.Override(slider.Bind.Value, 2);
        isBad = true;
        var second = new TestRun(() => _ = slider.Value) { WhenInvalidated = static () => throw new FormatException() };
        second.Update();
        Assert.ThrowsExactly<FormatException>(() => ReactiveInspector.Override(slider.Bind.Value, 3));
        Assert.IsTrue(first.IsActive);
        Assert.AreEqual(2, slider.Value);
        Assert.IsTrue(second.Update());
        second.Dispose();
        Assert.IsTrue(first.Restore());
        Assert.AreEqual(1, slider.Value);
    }

    [TestMethod]
    public void Override_OfAPropertyThatFollowsAnOverride_GivesItBack()
    {
        // A tool gets the source of an override from its origin.
        var (first, second) = (new Slider(), new Slider { Value = 2 });
        ReactiveInspector.Override(first.Bind.Value, 8);
        var source = ReactiveInspector.GetOrigin(first.Bind.Value).Source;
        second.Bind.Value.BindTo(new Binding<double>(source.Owner, (BindingAccessor<double>)source.Accessor));
        var changed = ReactiveInspector.Override(second.Bind.Value, 4);
        Assert.IsTrue(changed.Restore());
        Assert.AreEqual(8, second.Value);
    }

    [TestMethod]
    public void Restore_ThatWouldMakeALoop_Throws()
    {
        var (slider, service) = (new Slider(), new Service());
        slider.Bind.Value.BindTo(service.Bind.Limit);
        var changed = ReactiveInspector.Override(slider.Bind.Value, 50);
        service.Bind.Limit.BindTo(slider.Bind.Value);
        Assert.ThrowsExactly<InvalidOperationException>(() => changed.Restore());
        Assert.IsTrue(changed.IsActive);
        Assert.AreEqual(50, service.Limit);
    }

    [TestMethod]
    public void Override_OfACorrectedProperty_IsCorrectedToo()
    {
        var scroll = new Scroll { Extent = 10 };
        var run = new TestRun(() => scroll.Offset = Math.Min(scroll.Offset, scroll.Extent));
        ReactiveInspector.Override(scroll.Bind.Offset, 50);
        run.Update();
        run.Update();
        Assert.AreEqual(10, scroll.Offset);
    }

    [TestMethod]
    public void Listener_KnowsWhoHasWritten_AndWhatWoke()
    {
        var (service, state) = (new Service(), new State<double>(1) { Name = "count" });
        var twice = new Computed<double>(() => state.Value * 2);
        using var text = new TestRun(() => _ = twice.Value) { Name = "text" };
        using var layout = new TestRun(() => _ = service.Limit) { Name = "layout" };
        using var writer = new TestRun(() => service.Limit = state.Value) { Name = "writer" };
        text.Update();
        layout.Update();
        writer.Update();
        layout.Update();
        var log = new LogListener();
        log.Start();
        try
        {
            state.Value = 1;
            Assert.IsEmpty(log.Lines);
            state.Value = 5;
            writer.Update();
            layout.Invalidate();
            layout.Update();
            layout.Invalidate();
        }
        finally
        {
            log.Stop();
        }

        state.Value = 6;
        Assert.AreSequenceEqual(
            [
                "State<Double> \"count\" by nobody",
                "  writer: State<Double> \"count\"",
                "  text: State<Double> \"count\"",
                "Service.Limit by writer",
                "  layout: Service.Limit, written by writer",
                "  layout: Invalidate",
            ],
            log.Lines);
    }

    [TestMethod]
    public void Listener_KnowsARunThatHasChangedWhatItRead()
    {
        var state = new State<int>(5) { IsCorrected = true };
        var run = new TestRun(() => state.Value = Math.Min(state.Value, 3)) { Name = "clamp" };
        var log = new LogListener();
        log.Start();
        run.Update();
        log.Stop();
        Assert.AreSequenceEqual(["State<Int32> by clamp", "  clamp: State<Int32>, written by clamp"], log.Lines);
    }

    [TestMethod]
    public void Listener_ThatReadsWritesOrThrows_LosesNothing()
    {
        var (state, other) = (new State<int>(1), new State<int>(1));
        var reader = new TestRun(() => _ = state.Value);
        var writer = new TestRun(() => state.Value = 2) { Name = "writer" };
        reader.Update();
        var log = new LogListener { Hook = () => other.Value += other.Value };
        log.Start();
        try
        {
            writer.Update();
            Assert.AreEqual(4, other.Value);
            Assert.HasCount(2, log.Lines);
            Assert.IsEmpty(ReactiveInspector.GetReads(writer));

            reader.Update();
            log.Hook = static () => throw new FormatException();
            Assert.ThrowsExactly<FormatException>(() => state.Value = 3);
            Assert.IsTrue(reader.IsInvalid);
            Assert.HasCount(1, reader.Invalidations.Skip(1));
        }
        finally
        {
            log.Stop();
        }
    }

    [TestMethod]
    public void Listener_ThatReadsAComputedValue_LeavesNoOldOne() => TestLoop.Run(static loop =>
    {
        // No run reads the second one, so it compares its inputs only after a change.
        var state = new State<int>(1);
        var twice = new Computed<int>(() => state.Value * 2);
        var next = new Computed<int>(() => twice.Value + 1);
        var run = new TestRun(() => _ = twice.Value);
        run.Update();
        var log = new LogListener { Hook = () => _ = next.Value };
        log.Start();
        try
        {
            state.Value = 2;
        }
        finally
        {
            log.Stop();
        }

        Assert.AreEqual(5, next.Value);
        run.Update();
        Assert.AreEqual((4, 5), (twice.Value, next.Value));
    });

    [TestMethod]
    public void Listener_ThatDisposesTheRun_EndsItsNotifications()
    {
        var state = new State<int>(1);
        var run = new TestRun(() => _ = state.Value);
        run.Update();
        var log = new LogListener { WhenWoken = static run => run.Dispose() };
        log.Start();
        state.Value = 2;
        log.Stop();
        Assert.IsEmpty(run.Invalidations);
    }

    [TestMethod]
    public void Listener_ThatUpdatesTheRun_LeavesItValid()
    {
        var state = new State<int>(1);
        var run = new TestRun(() => _ = state.Value);
        run.Update();
        var log = new LogListener { WhenWoken = static run => run.Update() };
        log.Start();
        state.Value = 2;
        log.Stop();
        Assert.IsFalse(run.IsInvalid);
        Assert.IsEmpty(run.Invalidations);
    }

    [TestMethod]
    public void Override_IsTheSameValue_ForEachQuestion()
    {
        var slider = new Slider();
        var changed = ReactiveInspector.Override(slider.Bind.Value, 5);
        var source = ReactiveInspector.GetOrigin(slider.Bind.Value).Source;
        var run = new TestRun(() => _ = slider.Value);
        run.Update();
        Assert.AreSequenceEqual([slider.Bind.Value, source], ReactiveInspector.GetReads(run));
        Assert.AreSame(changed, source.Owner);
        var log = new LogListener();
        log.Start();
        slider.Value = 6;
        log.Stop();
        Assert.AreSequenceEqual(["Override of Slider.Value by nobody", "  TestRun: Override of Slider.Value"], log.Lines);
        Assert.AreEqual("6", changed.ToString());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Listener_ThatAComparisonStarts_IsToldBeforeAndAfterTheWrite(bool isInRun)
    {
        var log = new ValueListener();
        var box = new StartingBox { Item = new Starting("a", log.Start) };
        using var reader = new TestRun(() => _ = box.Item);
        reader.Update();
        void Write() => box.Item = new Starting("b", static () => { });
        using var writer = new TestRun(Write);
        try
        {
            if (isInRun)
            {
                writer.Update();
            }
            else
            {
                Write();
            }
        }
        finally
        {
            log.Stop();
        }

        Assert.AreSequenceEqual(["StartingBox.Item: a -> b"], log.Lines);
    }

    [TestMethod]
    public void Listener_ThatMovesToAnotherThread_HearsItsWrites()
    {
        var (state, other) = (new State<int>(1), new State<int>(1));
        var log = new LogListener();
        log.Hook = () =>
        {
            log.Hook = null;
            log.Stop();
            TestLoop.OnOtherThread(() =>
            {
                log.Start();
                other.Value = 2;
                log.Stop();
            });
        };
        log.Start();
        state.Value = 2;
        Assert.HasCount(2, log.Lines);
    }

    [TestMethod]
    public void Listener_HearsOneWrite_WhenAPropertyGetsAValueOfItsOwn()
    {
        var slider = new Slider { Value = 2 };
        var log = new LogListener();
        foreach (var end in new Action[] { () => slider.Bind.Value.Unbind(), () => slider.Bind.Value.BindTo(7), () => slider.Bind.Value.BindTo(7) })
        {
            slider.Bind.Value.BindTo(new State<double>(3));
            var run = new TestRun(() => _ = slider.Value);
            run.Update();
            log.Start();
            end();
            log.Stop();
            Assert.IsTrue(run.IsInvalid);
        }

        Assert.AreSequenceEqual(["Slider.Value by nobody", "  TestRun: Slider.Value"], log.Lines.Take(2));
        Assert.HasCount(3, log.Lines.Where(static line => line == "Slider.Value by nobody"));
    }

    [TestMethod]
    public void Listener_SeesTheValueBeforeAndAfterAWrite()
    {
        var state = new State<int>(1);
        var other = new State<double>(7);
        var live = new LiveState<string>("a");
        var slider = new Slider { Value = 2 };
        var run = new TestRun(() => _ = (state.Value, live.Value, slider.Value));
        run.Update();
        var log = new ValueListener();
        log.Start();
        try
        {
            state.Value = 2;
            state.Value = 2;
            live.Set("b");
            _ = live.Value;
            slider.Value = 3;
            slider.Bind.Value.BindTo(other);
            slider.Value = 8;
            slider.Bind.Value.Unbind();
            slider.Bind.Value.BindTo(other);
            slider.Bind.Value.BindTo(9.0);
            var change = ReactiveInspector.Override(slider.Bind.Value, 10);
            slider.Value = 11;
            change.Restore();
        }
        finally
        {
            log.Stop();
        }

        Assert.AreSequenceEqual(
            [
                "State<Int32>.Value: 1 -> 2",
                "LiveState<String>.Value: a -> b",
                "Slider.Value: 2 -> 3",
                "Slider.Value: 3 -> 7",
                "State<Double>.Value: 7 -> 8",
                "Slider.Value: 8 -> 8",
                "Slider.Value: 8 -> 8",
                "Slider.Value: 8 -> 9",
                "Slider.Value: 9 -> 10",
                "Override of Slider.Value.Value: 10 -> 11",
                "Slider.Value: 11 -> 9",
            ],
            log.Lines);
    }

    [TestMethod]
    public void Listener_IsNotToldBeforeAWriteThatFails()
    {
        var state = new State<int>(1);
        var run = new TestRun(() =>
        {
            _ = state.Value;
            state.Value++;
        });
        var log = new ValueListener();
        log.Start();
        try
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => run.Update());
        }
        finally
        {
            log.Stop();
        }

        Assert.IsEmpty(log.Lines);
    }

    [TestMethod]
    public void TryGetValue_ChangesNothing()
    {
        var calls = 0;
        var state = new State<int>(1);
        var computed = new Computed<int>(() =>
        {
            calls++;
            return state.Value < 0 ? throw new NotSupportedException() : state.Value * 2;
        });
        Assert.IsFalse(ReactiveInspector.TryGetValue((Binding<int>)computed, out var value));
        Assert.IsNull(value);
        Assert.AreEqual(0, calls);
        _ = computed.Value;
        state.Value = 5;
        Assert.IsTrue(ReactiveInspector.TryGetValue((Binding<int>)computed, out value));
        Assert.AreEqual(2, value, "It is the value of the last time.");
        Assert.AreEqual(1, calls);
        state.Value = -1;
        Assert.ThrowsExactly<NotSupportedException>(() => computed.Value);
        Assert.IsFalse(ReactiveInspector.TryGetValue((Binding<int>)computed, out _));

        var slider = new Slider { Value = 3 };
        slider.Bind.Value.BindTo(new State<double>(4));
        var list = new BindableList<int> { 1 };
        var live = new LiveState<int>(1);
        live.Set(2);
        var run = new TestRun(() =>
        {
            Assert.IsTrue(ReactiveInspector.TryGetValue(slider.Bind.Value, out var number));
            Assert.AreEqual(4.0, number);
            Assert.IsTrue(ReactiveInspector.TryGetValue((Binding<int>)state, out number));
            Assert.AreEqual(-1, number);
        });
        run.Update();
        Assert.IsEmpty(ReactiveInspector.GetReads(run));
        Assert.IsTrue(ReactiveInspector.TryGetValue(((Source<int>)live).Binding, out value));
        Assert.AreEqual(1, value, "It has not taken the new one.");
        Assert.ThrowsExactly<ArgumentException>(() => ReactiveInspector.TryGetValue(default, out _));
        var isOn = new State<bool>(true);
        ReactiveInspector.TryGetValue((Binding<bool>)isOn, out var first);
        ReactiveInspector.TryGetValue((Binding<bool>)isOn, out var second);
        Assert.AreSame(first, second);
        Assert.IsNotNull(list);
    }

    [TestMethod]
    public void GetFunction_GivesTheOneOfAComputedValue()
    {
        Func<int> function = static () => 1;
        Assert.AreSame(function, ReactiveInspector.GetFunction(new Computed<int>(function)));
        Assert.IsNull(ReactiveInspector.GetFunction(new State<int>(1)));
        Assert.ThrowsExactly<ArgumentNullException>(() => ReactiveInspector.GetFunction(null!));
    }

    [TestMethod]
    public void Listener_IsOneForEachThread()
    {
        var (first, second) = (new LogListener(), new LogListener());
        var state = new State<int>(1);
        first.Stop();
        first.Start();
        try
        {
            Assert.ThrowsExactly<InvalidOperationException>(first.Start);
            Assert.ThrowsExactly<InvalidOperationException>(second.Start);
            second.Stop();
            TestLoop.OnOtherThread(() =>
            {
                Assert.ThrowsExactly<InvalidOperationException>(first.Stop);
                state.Value = 2;
                second.Start();
                state.Value = 3;
                second.Stop();
            });
            state.Value = 4;
        }
        finally
        {
            first.Stop();
        }

        Assert.HasCount(1, first.Lines);
        Assert.HasCount(1, second.Lines);
        second.Start();
        second.Stop();
    }

    /// <summary>Writes each change with the old and the new value.</summary>
    private sealed class ValueListener : ChangeListener
    {
        private object? _old;

        public List<string> Lines { get; } = [];

        protected override void OnWriting(Binding value, Run? writer) => ReactiveInspector.TryGetValue(value, out _old);

        protected override void OnWritten(Binding value, Run? writer)
        {
            ReactiveInspector.TryGetValue(value, out var now);
            var name = value.Owner is ReactiveValue ? $"{value}.{value.Accessor.Name}" : $"{value}";
            Lines.Add(FormattableString.Invariant($"{name}: {_old} -> {now}"));
            _old = "?";
        }

        protected override void OnWoken(Run run, in RunInvalidation reason)
        {
        }
    }

    private sealed class LogListener : ChangeListener
    {
        public List<string> Lines { get; } = [];

        public Action? Hook { get; set; }

        public Action<Run>? WhenWoken { get; init; }

        protected override void OnWritten(Binding value, Run? writer)
        {
            Lines.Add($"{value} by {writer?.ToString() ?? "nobody"}");
            Hook?.Invoke();
        }

        protected override void OnWoken(Run run, in RunInvalidation reason)
        {
            Lines.Add($"  {run}: {reason}");
            WhenWoken?.Invoke(run);
            Hook?.Invoke();
        }
    }
}

/// <summary>Calls a function when it is compared.</summary>
internal sealed class Starting(string name, Action whenCompared) : IEquatable<Starting>
{
    public bool Equals(Starting? other)
    {
        whenCompared();
        return ReferenceEquals(this, other);
    }

    public override bool Equals(object? obj) => Equals(obj as Starting);

    public override int GetHashCode() => 0;

    public override string ToString() => name;
}

internal sealed partial class StartingBox
{
    [Bindable] public partial Starting? Item { get; set; }
}

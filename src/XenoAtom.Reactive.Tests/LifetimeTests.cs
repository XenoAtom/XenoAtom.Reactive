// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class LifetimeTests
{
    [TestMethod]
    public void DisposedRun_IsCollected_WhileItsModelLives()
    {
        var (service, state) = (new Service(), new State<int>(1));
        var runs = Create(service, state);
        Collect(runs);
        Assert.IsNull(state.Entry.Readers);
        service.Limit++;
        GC.KeepAlive(state);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference[] Create(Service service, State<int> state) => [.. Enumerable.Range(0, 20).Select(index =>
        {
            var run = new TestRun(() => _ = service.Limit + state.Value);
            run.Update();
            run.Dispose();
            return new WeakReference(run);
        })];
    }

    [TestMethod]
    public void Model_IsCollected_WhenARunReadsAnotherOne()
    {
        var current = Create();
        var run = new TestRun(() => _ = current.Value.Limit);
        run.Update();
        var old = Replace(current);
        run.Update();
        Collect([old]);
        GC.KeepAlive(run);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static State<Service> Create() => new(new Service());

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Replace(State<Service> current)
        {
            var old = new WeakReference(current.Value);
            current.Value = new Service();
            return old;
        }
    }

    [TestMethod]
    public void ComputedValue_NeedsNoDispose() => TestLoop.Run(static loop =>
    {
        // An app writes "new Computed" anywhere, and nobody ends it. Its input lives as long as the app.
        var input = new State<int>(1);
        Collect(Create(input));
        Assert.IsNull(input.Entry.Readers);
        GC.KeepAlive(input);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference[] Create(State<int> input)
        {
            var (first, second) = (new Computed<int>(() => input.Value * 2), new Computed<int>(() => input.Value * 3));
            var third = new Computed<int>(() => first.Value + second.Value);
            Assert.AreEqual(5, third.Value);
            var run = new TestRun(() => _ = third.Value);
            run.Update();
            Assert.IsNotNull(input.Entry.Readers);
            run.Dispose();
            return [new WeakReference(first), new WeakReference(second), new WeakReference(third)];
        }
    });

    [TestMethod]
    public void BoundObject_IsCollected_WhileItsSourceLives()
    {
        var service = new Service();
        Collect([Create(service)]);
        GC.KeepAlive(service);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Create(Service service)
        {
            var slider = new Slider();
            slider.Bind.Value.BindTo(service.Bind.Limit);
            slider.Value++;
            return new WeakReference(slider);
        }
    }

    [TestMethod]
    public void Record_IsCollected_WhileACopyLives()
    {
        var original = Create(out var copy);
        Collect([original]);
        Assert.AreEqual(2, copy.X);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Create(out Point copy)
        {
            var point = new Point("A") { X = 1 };
            using (var run = new TestRun(() => _ = point.X))
            {
                run.Update();
            }

            copy = point with { X = 2 };
            return new WeakReference(point);
        }
    }

    [TestMethod]
    public void RunAndModels_AreCollectedTogether()
    {
        Collect(Create());

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference[] Create()
        {
            var (service, state, list) = (new Service(), new State<int>(1), new BindableList<int>([1]));
            var sum = new Computed<double>(() => service.Limit + state.Value + list.Count);
            var run = new TestRun(() => _ = sum.Value);
            run.Update();
            return [new WeakReference(service), new WeakReference(state), new WeakReference(list), new WeakReference(sum), new WeakReference(run)];
        }
    }

    [TestMethod]
    public void Object_IsCollected_WhenTheRunThatHasCreatedItIsOver()
    {
        WeakReference? created = null;
        var run = new TestRun(() => created = new WeakReference(new Service { Limit = 1 }));
        run.Update();
        Collect([created!]);
        GC.KeepAlive(run);
    }

    [TestMethod]
    public void Model_KeepsNoRoomForReadersThatHaveGone()
    {
        var state = new State<int>(1);
        var runs = Enumerable.Range(0, 5_000).Select(_ => new TestRun(() => _ = state.Value)).ToArray();
        Array.ForEach(runs, static run => run.Update());

        // In any order.
        new Random(1).Shuffle(runs);
        Array.ForEach(runs[1..], static run => run.Dispose());
        Assert.IsLessThanOrEqualTo(2 + 16, ((ReaderList)state.Entry.Readers!).Capacity);
        state.Value++;
        Assert.IsTrue(runs[0].IsInvalid);
        runs[0].Dispose();
        Assert.IsNull(state.Entry.Readers);
    }

    [TestMethod]
    public void Queue_KeepsNoActionThatHasRun() => TestLoop.Run(static loop =>
    {
        var target = Post(loop);
        loop.Turn();
        Collect([target]);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Post(TestLoop loop)
        {
            var target = new object();
            loop.Post(static state => GC.KeepAlive(state), target);
            return new WeakReference(target);
        }
    });

    private static void Collect(WeakReference[] references)
    {
        for (var i = 0; i < 5 && references.Any(static reference => reference.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.IsTrue(references.All(static reference => !reference.IsAlive), "Something keeps an object that nobody needs.");
    }
}

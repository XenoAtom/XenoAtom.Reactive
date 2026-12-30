// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive.Tests;

/// <summary>Rare cases of <see cref="IRunNotifier"/>, which a review has found.</summary>
[TestClass]
public sealed partial class RunNotifierEdgeTests
{
    private sealed partial class Box : DispatcherObject, IRunNotifier
    {
        public Run? First, Second;
        public bool Forget;
        public int Calls;
        public bool Capture;
        [Bindable(Kind = 1)] public partial int X { get; set; }
        public bool Notifies(Run run, int kind)
        {
            Calls++;
            if (Capture) First = run;
            return run == First || run == Second;
        }
        public void NotifyRuns(Binding property, int kind)
        {
            if (Forget) return;
            First?.Invalidate(property);
            Second?.Invalidate(property);
        }
    }

    private sealed partial class Plain : IRunNotifier
    {
        public Run? Reader;
        [Bindable(Kind = 1)] public partial int X { get; set; }
        public bool Notifies(Run run, int kind) => run == Reader;
        public void NotifyRuns(Binding property, int kind) => Reader?.Invalidate(property);
    }

    private sealed class Listener(Action before, Action after) : ChangeListener
    {
        protected override void OnWriting(Binding value, Run? writer) => before();
        protected override void OnWritten(Binding value, Run? writer) => after();
        protected override void OnWoken(Run run, in RunInvalidation reason) { }
    }

    [TestMethod]
    public void ListenerThatReadsBeforeAWrite_KeepsNoOldValue()
    {
        var b = new Box { X = 1 };
        b.First = new TestRun(() => _ = b.X);
        b.First.Update();
        var c = new Computed<int>(() => b.X);
        var l = new Listener(() => Assert.AreEqual(1, c.Value), () => { });
        l.Start();
        try { b.X = 2; } finally { l.Stop(); }
        Assert.AreEqual(2, c.Value);
    }

    [TestMethod]
    public void HookThatThrows_DoesNotHideAnotherSource()
    {
        var b = new Box { X = 1 };
        int seen = 0;
        b.First = new TestRun(() => seen = b.X);
        b.First.Update();
        new TestRun(() => _ = b.X) { WhenInvalidated = () => throw new FormatException() }.Update();
        var s = new State<int>(2);
        Assert.ThrowsExactly<FormatException>(() => b.Bind.X.BindTo(s));
        s.Value = 3;
        b.First.Update();
        Assert.AreEqual(b.X, seen);
    }

    [TestMethod]
    public void ListenerThatThrows_DoesNotHideTheEndOfAnOverride()
    {
        var b = new Box { X = 1 };
        var change = ReactiveInspector.Override(b.Bind.X, 2);
        int seen = 0;
        b.First = new TestRun(() => seen = b.X);
        b.First.Update();
        var l = new Listener(() => { }, () => throw new FormatException());
        l.Start();
        try { Assert.ThrowsExactly<FormatException>(() => change.Restore()); } finally { l.Stop(); }
        b.First.Update();
        Assert.AreEqual(b.X, seen);
    }

    [TestMethod]
    public void HookThatThrows_DoesNotKeepTheObjectFromNotifyingTheNextRun()
    {
        var b = new Box { X = 1 };
        b.First = new TestRun(() => _ = b.X) { WhenInvalidated = () => throw new FormatException() };
        b.Second = new TestRun(() => _ = b.X);
        b.First.Update();
        b.Second.Update();
        Assert.ThrowsExactly<FormatException>(() => b.X = 2);
        Assert.IsTrue(b.Second.Update());
    }

    [TestMethod]
    public void RunFromBeforeTheHost_GivesItsObjectsToTheDispatcher()
    {
        var b = new Box { X = 1 };
        b.First = new TestRun(() => _ = b.X);
        b.First.Update();
        TestLoop.Run(loop =>
        {
            b.First.Update();
            TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(() => b.X = 2));
            Assert.AreEqual(1, b.X);
        });
    }

    [TestMethod]
    public void ReadFromAnotherThread_AsksNobody() => TestLoop.Run(loop =>
    {
        var b = new Box();
        b.First = new TestRun(() => _ = b.X);
        b.First.Update();
        TestLoop.OnOtherThread(() =>
            Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => _ = b.X).Update()));
        Assert.AreEqual(1, b.Calls);
    });

    [TestMethod]
    public void ObjectWithoutADispatcher_IsNotRecordedEither()
    {
        var b = new Plain();
        b.Reader = new TestRun(() => b.X++);
        b.Reader.Update();
        Assert.IsTrue(b.Reader.IsInvalid);
    }

    [TestMethod]
    public void RunThatDisposesItself_IsNotForgotten()
    {
        var b = new Box();
        b.First = new TestRun(() => { Run.Current!.Dispose(); _ = b.X; });
        b.First.Update();
        b.First = null;
        b.X = 1;
    }

    [TestMethod]
    public void Check_FindsAForgottenRunThatIsOnlyMarked()
    {
        var b = new Box();
        var s = new State<int>(0);
        var c = new Computed<int>(() => s.Value % 2);
        int seen = 0;
        b.First = new TestRun(() => seen = c.Value + b.X);
        b.First.Update();
        s.Value = 2;
        b.Forget = true;
        Assert.IsTrue(b.First.IsInvalid, "But it will compare the computed value, and not run.");
        Assert.ThrowsExactly<InvalidOperationException>(() => b.X = 1);
        Assert.AreEqual(0, seen);
    }

    [TestMethod]
    public void ComputedValue_IsRecordedWhateverTheObjectSays() => TestLoop.Run(loop =>
    {
        var b = new Box { X = 1, Capture = true };
        var c = new Computed<int>(() => b.X);
        Assert.AreEqual(1, c.Value);
        b.X = 2;
        Assert.AreEqual(2, c.Value);
    });

    [TestMethod]
    public void BoundProperty_FollowsTheWriteRulesOfItsSource()
    {
        var b = new Box();
        b.Bind.X.BindTo(new State<int>(1));
        b.First = new TestRun(() => b.X++);
        Assert.ThrowsExactly<InvalidOperationException>(() => b.First.Update());
        b.Bind.X.BindTo(new State<int>(1) { IsCorrected = true });
        b.First.Update();
        Assert.IsTrue(b.First.IsInvalid);
    }

    private sealed partial class Dyn : DispatcherObject, IRunNotifier
    {
        [Bindable(Kind = 1)] public partial dynamic? X { get; set; }
        public bool Notifies(Run run, int kind) => false;
        public void NotifyRuns(Binding property, int kind) { }
    }

    [TestMethod]
    public void DynamicProperty_Works()
    {
        var b = new Dyn { X = 1 };
        object? seen = null;
        var r = new TestRun(() => seen = b.X);
        r.Update();
        Assert.AreEqual(1, seen);
        b.X = 2;
        r.Update();
        Assert.AreEqual(2, seen);
    }

    [TestMethod]
    public void EndlessRun_NamesThePropertyAndNotAnotherValue()
    {
        var b = new Box();
        var s = new State<int>(0) { Name = "unrelated" };
        var q = new RunQueue();
        string? report = null;
        q.LoopDetected += loop => report = loop.ToString();
        b.First = q.Add(() =>
        {
            s.Value = s.Peek() + 1;
            _ = s.Value;
            b.X++;
        });
        Assert.IsFalse(q.Flush());
        Assert.IsNotNull(report);
        Assert.Contains("Box.X", report, report);
    }

    [TestMethod]
    public void DisposedRun_IsNotInvalidated()
    {
        var b = new Box();
        b.First = new TestRun(() => _ = b.X);
        b.First.Update();
        b.First.Dispose();
        Assert.IsFalse(b.First.IsInvalid);
        b.X = 1;
        Assert.IsFalse(b.First.IsInvalid);
    }

    private sealed class Same(Action read) : Run
    {
        public override bool Equals(object? obj) => obj is Same;
        public override int GetHashCode() => 5;
        protected override void Execute() => read();
    }

    [TestMethod]
    public void Check_KnowsRunsThatAreEqual()
    {
        var b = new Box();
        b.First = new Same(() => _ = b.X);
        b.Second = new Same(() => _ = b.X);
        b.First.Update();
        b.Second.Update();
        b.Second = null;
        Assert.ThrowsExactly<InvalidOperationException>(() => b.X = 1);
    }

    [TestMethod]
    public void ReadThatWasRecorded_FollowsTheWriteRules()
    {
        var b = new Box();
        var run = new TestRun(() =>
        {
            _ = b.X;
            b.First = Run.Current;
            b.X++;
        });
        Assert.ThrowsExactly<InvalidOperationException>(() => run.Update());
    }

    [TestMethod]
    public void RunThatIsDisposedByAnotherOneInside_LeavesNothing()
    {
        var b = new Box();
        var inner = new TestRun(() => { b.X = 5; b.First!.Dispose(); throw new FormatException(); });
        b.First = new TestRun(() => { _ = b.X; inner.Update(); });
        Assert.ThrowsExactly<FormatException>(() => b.First.Update());
        Assert.IsTrue(b.First.IsDisposed);
        Assert.IsTrue(ReactiveContext.Current.TakeReasonDuringRun(b.First).Source.IsEmpty);
        Assert.IsEmpty(((TestRun)b.First).Invalidations);
    }

    [TestMethod]
    public void Readers_CanLeaveWhileTheyAreMarked()
    {
        var rng = new Random(630);
        var s = new State<int>(0);
        var runs = new List<TestRun>();
        for (int step = 0; step < 500; step++)
        {
            var n = rng.Next(0, 100);
            while (runs.Count > n)
            {
                var j = rng.Next(runs.Count);
                runs[j].Dispose();
                runs.RemoveAt(j);
            }
            while (runs.Count < n)
            {
                var r = new TestRun(() => _ = s.Value)
                {
                    WhenInvalidated = () =>
                    {
                        if (rng.Next(3) == 0) runs[rng.Next(runs.Count)].Dispose();
                    }
                };
                runs.Add(r);
                r.Update();
            }
            s.Value++;
            foreach (var r in runs)
            {
                if (!r.IsDisposed) Assert.IsTrue(r.Update(), $"step {step}");
            }
            runs.RemoveAll(r => r.IsDisposed);
        }
        foreach (var r in runs) r.Dispose();
        Assert.IsNull(s.Entry.Readers);
    }

    [TestMethod]
    public void ComputedValueWithAReader_IsRecorded() => TestLoop.Run(loop =>
    {
        var b = new Box { X = 1, Capture = true };
        var c = new Computed<int>(() => b.X);
        var seen = 0;
        var r = new TestRun(() => seen = c.Value);
        r.Update();
        Assert.AreEqual(1, seen);
        b.X = 2;
        r.Update();
        Assert.AreEqual(2, seen);
    });

    [TestMethod]
    public void ComputedValueOfARun_IsRecorded()
    {
        var b = new Box { X = 1, Capture = true };
        var seen = 0;
        var r = new TestRun(() => seen = new Computed<int>(() => b.X).Value);
        r.Update();
        Assert.AreEqual(1, seen);
        b.X = 2;
        r.Update();
        Assert.AreEqual(2, seen);
    }

    [TestMethod]
    public void ListenerThatReadsBeforeABinding_KeepsNoOldValue()
    {
        var b = new Box { X = 1 };
        var s = new State<int>(2);
        var c = new Computed<int>(() => b.X);
        var l = new Listener(() => Assert.AreEqual(1, c.Value), () => { });
        l.Start();
        try { b.Bind.X.BindTo(s); } finally { l.Stop(); }
        s.Value = 3;
        Assert.AreEqual(3, c.Value);
    }

    [TestMethod]
    public void WriteOfARunInside_MakesTheOuterOneRunAgain()
    {
        var b = new Box { X = 1 };
        var inner = new TestRun(() => b.X = 5);
        var seen = 0;
        b.First = new TestRun(() => { seen = b.X; inner.Update(); });
        b.First.Update();
        Assert.IsTrue(b.First.IsInvalid);
        Assert.IsTrue(b.First.Update());
        Assert.AreEqual(5, seen);
        Assert.IsTrue(ReactiveContext.Current.TakeReasonDuringRun(b.First).Source.IsEmpty);
    }

    [TestMethod]
    public void OverriddenProperty_CanBeCorrected()
    {
        var b = new Box { X = 1 };
        ReactiveInspector.Override(b.Bind.X, 2);
        b.First = new TestRun(() => b.X++);
        b.First.Update();
        Assert.IsTrue(b.First.IsInvalid, "The app can do this, and a tool must not make it fail.");
        Assert.AreEqual(3, b.X);
    }

    private sealed class WakeListener(Action<Run> wake) : ChangeListener
    {
        protected override void OnWritten(Binding value, Run? writer) { }
        protected override void OnWoken(Run run, in RunInvalidation reason) => wake(run);
    }

    [TestMethod]
    public void Readers_CanComeAndLeaveWhileTheyAreMarked()
    {
        var random = new Random(1948);
        var s = new State<int>(0);
        var readers = new List<TestRun>();
        var seen = new List<int>();
        void Add()
        {
            int id = seen.Count;
            seen.Add(-1);
            var run = new TestRun(() => seen[id] = s.Value);
            readers.Add(run);
            run.Update();
        }
        var listener = new WakeListener(run =>
        {
            for (int j = 0; j < 3; j++)
            {
                if (random.Next(2) == 1) readers[random.Next(readers.Count)].Dispose();
                if (random.Next(5) == 1) Add();
            }
        });
        listener.Start();
        try
        {
            for (int step = 0; step < 100; step++)
            {
                var count = random.Next(2, 70);
                for (int i = 0; i < count; i++) Add();
                s.Value++;
                for (int i = 0; i < readers.Count; i++)
                {
                    if (readers[i].IsDisposed) continue;
                    readers[i].Update();
                    Assert.AreEqual(s.Value, seen[i], $"step {step}, reader {i}");
                }
                foreach (var reader in readers) reader.Dispose();
                seen.Clear();
                readers.Clear();
                Assert.IsNull(s.Entry.Readers);
            }
        }
        finally { listener.Stop(); }
    }

    [TestMethod]
    public void RunThatStartsInAHost_ComesBackToTheNextOne()
    {
        var b = new Box { X = 1 };
        b.First = new TestRun(() => _ = b.X);
        TestLoop.Run(loop => b.First.Update());
        TestLoop.Run(loop =>
        {
            b.First.Update();
            TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(() => _ = b.X));
        });
    }

    [TestMethod]
    public void RunThatIsNotifiedNowAndThen_SeesEachValue()
    {
        var b = new Box { X = 1 };
        var seen = 0;
        var r = new TestRun(() => seen = b.X);
        for (int round = 0; round < 50; round++)
        {
            b.First = round % 2 == 0 ? r : null;
            r.Invalidate();
            r.Update();
            b.X++;
            Assert.IsTrue(r.Update());
            Assert.AreEqual(b.X, seen);
        }
    }

    [TestMethod]
    public void SourceThatAListenerChanges_IsSeen()
    {
        var b = new Box { X = 1 };
        var s = new State<int>(2);
        var c = new Computed<int>(() => s.Value);
        var seen = 0;
        b.First = new TestRun(() => seen = b.X);
        b.First.Update();
        var l = new Listener(() => { }, () => s.Value++);
        l.Start();
        try { b.Bind.X.BindTo(c); } finally { l.Stop(); }
        b.First.Update();
        Assert.AreEqual(3, seen);
        s.Value++;
        b.First.Update();
        Assert.AreEqual(4, seen);
    }

    /// <summary>A dispatcher ends, and another one starts. The object has to belong to it before another thread can change it.</summary>
    [TestMethod]
    public void RunThatMovesToAnotherDispatcher_TakesItsObjectsWithIt()
    {
        var b = new Box { X = 1 };
        var plain = new Plain { X = 1 };
        b.First = new TestRun(() => _ = b.X);
        plain.Reader = new TestRun(() => _ = plain.X);
        for (var i = 0; i < 2; i++)
        {
            TestLoop.Run(loop =>
            {
                b.First.Update();
                plain.Reader.Update();
                Assert.IsFalse(b.First.Update(), "Once is enough.");
                TestLoop.OnOtherThread(() =>
                {
                    Assert.ThrowsExactly<InvalidOperationException>(() => _ = b.X);
                    Assert.ThrowsExactly<InvalidOperationException>(() => b.X = 99);
                    Assert.ThrowsExactly<InvalidOperationException>(() => plain.X = 99);
                });
                Assert.AreEqual((1, 1), (b.X, plain.X));
            });
        }
    }

    /// <summary>Plays the same actions on a property whose object notifies its runs and on one without this. The runs have to see the same.</summary>
    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void RandomActions_AreSeenAsWithoutAKind(int seed)
    {
        var random = new Random(seed);
        for (var life = 0; life < 200; life++)
        {
            var (box, simple) = (new Box(), new Simple());
            State<int>[] sources = [new(100), new(200)];
            var follows = new Computed<int>(() => sources[0].Value + sources[1].Value);
            var (sums, others) = (new Computed<int>(() => box.X * 2), new Computed<int>(() => simple.X * 2));
            PropertyOverride? change = null, otherChange = null;

            // The first two are notified, the third one is recorded.
            var seen = new int[3];
            var expected = new int[3];
            var (runs, otherRuns) = (new TestRun[3], new TestRun[3]);
            for (var i = 0; i < 3; i++)
            {
                Create(i);
            }

            for (var step = 0; step < 60; step++)
            {
                var (value, index) = (random.Next(5), random.Next(3));
                switch (random.Next(9))
                {
                    case 0 or 1 when !box.Bind.X.IsBound || change?.IsActive == true:
                        (box.X, simple.X) = (value, value);
                        break;
                    case 2:
                        sources[index % 2].Value = value;
                        break;
                    case 3:
                        box.Bind.X.BindTo(follows);
                        simple.Bind.X.BindTo(follows);
                        break;
                    case 4:
                        box.Bind.X.Unbind();
                        simple.Bind.X.Unbind();
                        break;
                    case 5:
                        change = ReactiveInspector.Override(box.Bind.X, value);
                        otherChange = ReactiveInspector.Override(simple.Bind.X, value);
                        break;
                    case 6:
                        Assert.AreEqual(otherChange?.Restore(), change?.Restore());
                        break;
                    case 7:
                        runs[index].Dispose();
                        otherRuns[index].Dispose();
                        Create(index);
                        break;
                    default:
                        Assert.AreEqual(others.Value, sums.Value);
                        break;
                }

                // Not each time: a run can have missed several changes.
                if (random.Next(3) == 0)
                {
                    for (var i = 0; i < 3; i++)
                    {
                        runs[i].Update();
                        otherRuns[i].Update();
                    }

                    Assert.AreSequenceEqual(expected, seen);
                    Assert.AreEqual(simple.X + (simple.X * 2), seen[0]);
                }
            }

            void Create(int index)
            {
                runs[index] = new TestRun(() => seen[index] = box.X + sums.Value);
                otherRuns[index] = new TestRun(() => expected[index] = simple.X + others.Value);
                (box.First, box.Second) = (runs[0], runs[1]);
            }
        }
    }

    private sealed partial class Simple : DispatcherObject
    {
        [Bindable] public partial int X { get; set; }
    }
}

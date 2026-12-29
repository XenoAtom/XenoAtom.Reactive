// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class RunTests
{
    [TestMethod]
    public void Write_MarksOnly_AndUpdateRunsOnce()
    {
        var (first, second, other) = (new State<int>(1), new State<int>(2), new State<int>(3));
        var sum = 0;
        var run = new TestRun(() => sum = first.Value + second.Value);
        Assert.IsTrue(run.IsInvalid);
        Assert.IsTrue(run.Update());
        Assert.IsFalse(run.IsInvalid);
        Assert.IsFalse(run.Update());

        first.Value = 10;
        second.Value = 20;
        other.Value = 30;
        Assert.AreEqual(3, sum);
        Assert.IsTrue(run.IsInvalid);
        Assert.HasCount(1, run.Invalidations);

        Assert.IsTrue(run.Update());
        Assert.AreEqual((30, 2), (sum, run.Count));

        // The same value is no change.
        first.Value = 10;
        Assert.IsFalse(run.IsInvalid);
    }

    [TestMethod]
    public void Run_DependsOnlyOnItsLastReads()
    {
        var (condition, first, second) = (new State<bool>(true), new State<int>(1), new State<int>(2));
        var run = new TestRun(() => _ = condition.Value ? first.Value : second.Value);
        run.Update();
        second.Value++;
        Assert.IsFalse(run.IsInvalid);

        condition.Value = false;
        run.Update();
        first.Value++;
        Assert.IsFalse(run.IsInvalid);
        second.Value++;
        Assert.IsTrue(run.IsInvalid);
    }

    [TestMethod]
    public void Peek_AndUntracked_LeaveNoLink()
    {
        var (first, second, third) = (new State<int>(1), new State<int>(2), new State<int>(3));
        var inner = new TestRun(() => _ = third.Value);
        var run = new TestRun(() =>
        {
            _ = first.Peek();
            using (Run.Untracked())
            {
                _ = second.Value;
                using (Run.Untracked())
                {
                }

                _ = second.Value;
                inner.Update();
            }

            _ = third.Value;
        });
        run.Update();
        first.Value++;
        second.Value++;
        Assert.IsFalse(run.IsInvalid);
        third.Value++;
        Assert.IsTrue(run.IsInvalid);
        Assert.IsTrue(inner.IsInvalid);
    }

    [TestMethod]
    public void Run_DoesNotDependOnWhatItHasCreated()
    {
        State<int>? created = null;
        var outside = new State<int>(1);
        var run = new TestRun(() =>
        {
            created = new State<int>(outside.Value);
            created.Value++;
            _ = created.Value;
            created.Value++;
        });
        run.Update();
        created!.Value++;
        Assert.IsFalse(run.IsInvalid);

        // Another run does, and also the same one the next time.
        var reader = new TestRun(() => _ = created.Value);
        reader.Update();
        created.Value++;
        Assert.IsTrue(reader.IsInvalid);
        outside.Value++;
        Assert.IsTrue(run.IsInvalid);
    }

    [TestMethod]
    public void Run_DoesNotDependOnWhatARunInsideItHasCreated()
    {
        State<int>? inner = null;
        var outer = new State<int>(1);
        var child = new TestRun(() =>
        {
            inner = new State<int>(1);
            _ = outer.Value;
        });
        var run = new TestRun(() =>
        {
            var own = new State<int>(1);
            child.Update();
            _ = inner!.Value + own.Value;
            own.Value++;
            inner.Value++;
        });
        run.Update();
        inner!.Value++;
        Assert.IsFalse(run.IsInvalid);
        outer.Value++;
        Assert.IsTrue(child.IsInvalid);
        Assert.IsFalse(run.IsInvalid);
    }

    [TestMethod]
    public void Run_DependsOnTheInputsOfAComputedValueThatItHasCreated()
    {
        var outside = new State<int>(1);
        State<int>? inside = null;
        var result = 0;
        var run = new TestRun(() =>
        {
            inside = new State<int>(10);
            var half = new Computed<int>(() => outside.Value + inside.Value);
            var computed = new Computed<int>(() => half.Value * 2);
            result = computed.Value;
        });
        run.Update();
        inside!.Value++;
        Assert.IsFalse(run.IsInvalid);
        outside.Value = 2;
        Assert.IsTrue(run.Update());
        Assert.AreEqual(24, result);
    }

    [TestMethod]
    public void Value_ReadAgain_AfterARunInside_HasOneLink()
    {
        // The run inside is the last one that has read the value, so the value does not know where the link of the outer run is.
        var (first, second) = (new State<int>(1), new State<int>(2));
        var inner = new TestRun(() => _ = second.Value + first.Value);
        var outer = new TestRun(() =>
        {
            for (var i = 0; i < 10; i++)
            {
                _ = first.Value;
                inner.Invalidate();
                inner.Update();
            }

            _ = first.Value;
        });
        outer.Update();
        Assert.AreEqual(2, ((ReaderList)first.Entry.Readers!).Count);
        first.Value++;
        Assert.IsTrue(outer.Update());
        Assert.AreEqual(2, ((ReaderList)first.Entry.Readers!).Count);
        outer.Dispose();
        inner.Dispose();
        Assert.IsNull(first.Entry.Readers);
    }

    [TestMethod]
    public void Write_AfterARead_ThrowsAndNamesBoth()
    {
        var state = new State<int>(1) { Name = "width" };
        var run = new TestRun(() => state.Value = state.Value + 1) { Name = "Layout" };
        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => run.Update());
        Assert.StartsWith("State<Int32> \"width\" is written in Layout, which has read it before.", exception.Message);
        Assert.AreEqual(1, state.Value);

        // Without a read before, or with Peek.
        new TestRun(() => state.Value = state.Peek() + 1).Update();
        new TestRun(() =>
        {
            state.Value = 3;
            _ = state.Value;
        }).Update();

        // This is a read and a write: the run would never end.
        Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => state.Value++).Update());
    }

    [TestMethod]
    public void Write_AfterARead_OnlyOneRunBefore_Works()
    {
        // The run has read the value the last time, and not yet this time.
        var (state, other) = (new State<int>(1), new State<int>(1));
        var isFirst = true;
        var run = new TestRun(() =>
        {
            _ = other.Value;
            if (!isFirst)
            {
                state.Value = 5;
            }

            isFirst = false;
            _ = state.Value;
        });
        run.Update();
        other.Value++;
        Assert.IsTrue(run.Update());

        // It has read the new value, so it is up to date.
        Assert.IsFalse(run.IsInvalid);
        Assert.HasCount(1, run.Invalidations);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(20)]
    public void Write_AfterARead_IsFoundAmongManyReaders(int others)
    {
        // The write looks for the read in the readers of the value or in the reads of the run, whatever are fewer.
        foreach (var isRead in (bool[])[true, false])
        {
            var state = new State<int>(1);
            var values = Enumerable.Range(0, 5).Select(static i => new State<int>(i)).ToArray();
            var readers = Enumerable.Range(0, others).Select(i => new TestRun(() => _ = values[i % 5].Value + state.Value)).ToArray();
            var run = new TestRun(() =>
            {
                _ = isRead ? state.Value : 0;
                _ = values.Sum(static value => value.Value);

                // The value remembers its last read, which is one of another run now.
                Array.ForEach(readers, static reader => reader.Update());
                state.Value = 2;
            });
            if (isRead)
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => run.Update());
            }
            else
            {
                run.Update();
            }

            Assert.AreEqual(isRead ? 1 : 2, state.Value);
            Assert.AreEqual(!isRead, Array.TrueForAll(readers, static reader => reader.IsInvalid));
        }
    }

    [TestMethod]
    public void Write_InARunInside_AfterAReadAround_Throws()
    {
        var state = new State<int>(1);
        var inner = new TestRun(() => state.Value = 2) { Name = "Inner" };
        var outer = new TestRun(() =>
        {
            _ = state.Value;
            inner.Update();
        }) { Name = "Outer" };
        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => outer.Update());
        Assert.Contains("is written in Inner, but Outer, which is running around it, has read it before", exception.Message);
        Assert.IsFalse(inner.IsRunning);
        Assert.IsFalse(outer.IsRunning);
        Assert.IsNull(Run.Current);
    }

    [TestMethod]
    public void Write_InAPureRun_Throws_ExceptToWhatItHasCreated()
    {
        var state = new State<int>(1);
        var run = new TestRun(() => state.Value = 2) { Name = "Render", IsPureRun = true };
        Assert.Contains("is written in Render, which must only read", Assert.ThrowsExactly<InvalidOperationException>(() => run.Update()).Message);

        var inner = new TestRun(() => state.Value = 2);
        Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => inner.Update()) { IsPureRun = true }.Update());
        new TestRun(static () => new State<int>(1).Value = 2) { IsPureRun = true }.Update();
        Assert.AreEqual(1, state.Value);
    }

    [TestMethod]
    public void Write_ToACorrectedValue_RunsAgain()
    {
        var (offset, maximum) = (new State<int>(50) { IsCorrected = true }, new State<int>(100));
        var shown = 0;
        var run = new TestRun(() =>
        {
            shown = offset.Value;
            offset.Value = Math.Min(shown, maximum.Value);
        }) { Name = "Scroll" };
        run.Update();
        Assert.IsFalse(run.IsInvalid);

        maximum.Value = 10;
        run.Update();
        Assert.IsTrue(run.IsInvalid);
        Assert.AreEqual("State<Int32>, written by Scroll", run.Invalidations[^1]);
        run.Update();
        Assert.AreEqual((10, 3), (shown, run.Count));
        Assert.IsFalse(run.IsInvalid);
    }

    [TestMethod]
    public void Invalidation_NamesTheWriter_OfAChangeDuringTheRun()
    {
        // A loader writes outside of all runs, also when a run starts it.
        var state = new State<int>(1);
        var loader = new AsyncState<int>(_ =>
        {
            state.Value = 2;
            return Task.FromResult(0);
        });
        var run = new TestRun(() => _ = state.Value + (loader.IsLoading ? 1 : 0));
        run.Update();
        Assert.AreEqual("State<Int32>", run.Invalidations.Single());

        // A run inside writes, and is invalid at its end too.
        var corrected = new State<int>(1) { IsCorrected = true };
        TestRun? inner = null;
        inner = new TestRun(() =>
        {
            corrected.Value = 2;
            inner!.Invalidate();
        }) { Name = "Inner" };
        var outer = new TestRun(() =>
        {
            _ = corrected.Value;
            inner.Update();
        }) { Name = "Outer" };
        outer.Update();
        Assert.AreEqual("Invalidate, written by Inner", inner.Invalidations.Single());
        Assert.AreEqual("State<Int32>, written by Inner", outer.Invalidations.Single());
    }

    [TestMethod]
    public void Invalidate_RunsWithoutAChange()
    {
        var run = new TestRun(static () => { });
        run.Update();
        run.Invalidate();
        run.Invalidate();
        Assert.AreEqual("Invalidate", run.Invalidations.Single());
        Assert.IsTrue(run.Update());
        Assert.IsFalse(run.Update());

        // In the run itself it asks for another one.
        var count = 0;
        TestRun? self = null;
        self = new TestRun(() =>
        {
            if (count++ == 0)
            {
                self!.Invalidate();
            }
        });
        self.Update();
        Assert.IsTrue(self.IsInvalid);
        Assert.IsTrue(self.Update());
        Assert.IsFalse(self.IsInvalid);
    }

    [TestMethod]
    public void Exception_ComesOut_AndTheRunIsTriedAgainAfterAChange()
    {
        var state = new State<int>(0);
        var after = new State<int>(0);
        var result = 0;
        var run = new TestRun(() =>
        {
            result = 10 / state.Value;
            _ = after.Value;
        });
        Assert.ThrowsExactly<DivideByZeroException>(() => run.Update());
        Assert.IsNull(Run.Current);
        Assert.IsFalse(run.IsInvalid);
        Assert.IsFalse(run.Update());

        state.Value = 5;
        Assert.IsTrue(run.Update());
        Assert.AreEqual(2, result);
        after.Value = 1;
        Assert.IsTrue(run.IsInvalid);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Change_WhileTheRunLooksAtItsValues_IsNotLost(bool isComputed)
    {
        // The run has compared the first value already when the second one is computed, which starts the loader.
        var first = new State<int>(1);
        var twice = new Computed<int>(() => first.Value * 2);
        var isOn = new State<bool>(false);
        var loader = new AsyncState<int>(_ =>
        {
            first.Value = 2;
            return Task.FromResult(0);
        });
        var second = new Computed<int>(() => isOn.Value && loader.IsLoading ? 1 : 0);
        var shown = 0;
        var queue = new RunQueue();
        var run = queue.Add(() => shown = (isComputed ? twice.Value : first.Value) + second.Value);
        queue.Flush();
        isOn.Value = true;
        queue.Flush();
        Assert.AreEqual((isComputed ? 4 : 2, false), (shown, run.IsInvalid));
    }

    [TestMethod]
    public void Invalidate_WhileTheRunLooksAtItsValues_IsNotLost()
    {
        var state = new State<int>(1);
        TestRun? run = null;
        var isPositive = new Computed<bool>(() =>
        {
            if (state.Value > 1)
            {
                run!.Invalidate();
            }

            return state.Value > 0;
        });
        run = new TestRun(() => _ = isPositive.Value);
        run.Update();
        state.Value = 2;
        Assert.IsTrue(run.Update());
        Assert.AreEqual((2, false), (run.Count, run.IsInvalid));
    }

    [TestMethod]
    public void Exception_WhileTheRunLooksAtItsValues_IsTriedAgainAfterAChange()
    {
        var (shared, own) = (new State<int>(1), new State<int>(1));
        var queue = new RunQueue();
        var shown = 0;
        var run = queue.Add(() => shown = shared.Value + own.Value);
        queue.Flush();
        TestLoop.Run(loop =>
        {
            // Now the first value belongs to another thread.
            new TestRun(() => _ = shared.Value).Update();
            TestLoop.OnOtherThread(() =>
            {
                own.Value = 2;
                Assert.ThrowsExactly<InvalidOperationException>(() => queue.Flush());
            });
        });
        Assert.IsTrue(run.IsInvalid);
        Assert.IsTrue(queue.IsEmpty);
        own.Value = 3;
        queue.Flush();
        Assert.AreEqual((4, false), (shown, run.IsInvalid));
    }

    [TestMethod]
    public void Dispose_EndsAllDependencies()
    {
        var state = new State<int>(1);
        var run = new TestRun(() => _ = state.Value);
        run.Update();
        run.Dispose();
        run.Dispose();
        Assert.IsNull(state.Entry.Readers);
        state.Value++;
        Assert.IsEmpty(run.Invalidations);
        Assert.IsTrue(run.IsDisposed);
        Assert.ThrowsExactly<ObjectDisposedException>(() => run.Update());
    }

    [TestMethod]
    public void Dispose_InTheRunItself_LetsItEnd()
    {
        var (first, second) = (new State<int>(1), new State<int>(1));
        var isAtEnd = false;
        TestRun? run = null;
        run = new TestRun(() =>
        {
            _ = first.Value;
            run!.Dispose();
            _ = second.Value;
            second.Value++;
            isAtEnd = true;
        });
        Assert.IsTrue(run.Update());
        Assert.IsTrue(isAtEnd);
        Assert.IsNull(first.Entry.Readers);
        Assert.IsNull(second.Entry.Readers);
    }

    [TestMethod]
    public void Dispose_WhileTheRunLooksAtItsValues_EndsIt()
    {
        var state = new State<int>(1);
        TestRun? run = null;
        var computed = new Computed<int>(() =>
        {
            if (state.Value == 2)
            {
                run!.Dispose();
            }

            return state.Value;
        });
        run = new TestRun(() => _ = computed.Value);
        run.Update();
        state.Value = 2;
        Assert.IsFalse(run.Update());
        Assert.IsTrue(run.IsDisposed);
        Assert.AreEqual(1, run.Count);

        // Nothing is connected any more.
        Assert.IsNull(state.Entry.Readers);
        Assert.IsNull(computed.Entry.Readers);
        Assert.ThrowsExactly<ObjectDisposedException>(() => run.Update());
    }

    [TestMethod]
    public void Dispose_OfAnotherRun_WhileItRuns_OrWhileItIsMarked()
    {
        var state = new State<int>(1);
        TestRun? outer = null;
        var inner = new TestRun(() => outer!.Dispose());
        outer = new TestRun(() =>
        {
            _ = state.Value;
            inner.Update();
        });
        outer.Update();
        Assert.IsNull(state.Entry.Readers);

        // The hook of one run disposes others which wait for the same change.
        var runs = new List<TestRun>();
        for (var i = 0; i < 10; i++)
        {
            var index = i;
            runs.Add(new TestRun(() => _ = state.Value)
            {
                WhenInvalidated = () =>
                {
                    runs[(index + 5) % 10].Dispose();
                    runs[index].Dispose();
                },
            });
            runs[i].Update();
        }

        state.Value++;
        Assert.IsNull(state.Entry.Readers);
        Assert.AreEqual(5, runs.Sum(static run => run.Invalidations.Count));
    }

    [TestMethod]
    public void Exception_OfAHook_DoesNotHideTheChangeFromOthers()
    {
        var state = new State<int>(1);
        var runs = Enumerable.Range(0, 3).Select(i => new TestRun(() => _ = state.Value) { WhenInvalidated = () => throw new FormatException($"{i}") }).ToArray();
        Array.ForEach(runs, static run => run.Update());
        Assert.ThrowsExactly<FormatException>(() => state.Value = 2);
        Assert.IsTrue(runs.All(static run => run.IsInvalid));
        Assert.AreEqual(2, state.Value);
        Assert.IsTrue(runs.All(static run => run.Update()));
    }

    [TestMethod]
    public void Update_InTheRunItself_Throws()
    {
        TestRun? run = null;
        run = new TestRun(() => run!.Update());
        Assert.ThrowsExactly<InvalidOperationException>(() => run.Update());
        Assert.IsFalse(run.IsRunning);
    }

    [TestMethod]
    public void Current_IsTheInnermostRun()
    {
        TestRun? outer = null, inner = null;
        inner = new TestRun(() => Assert.AreSame(inner, Run.Current));
        outer = new TestRun(() =>
        {
            Assert.AreSame(outer, Run.Current);
            inner.Update();
            Assert.AreSame(outer, Run.Current);
            Assert.IsTrue(outer!.IsRunning);
        });
        Assert.IsNull(Run.Current);
        Assert.IsTrue(outer.Update());
        Assert.IsNull(Run.Current);
    }

    [TestMethod]
    public void RunInside_DoesNotGiveItsReadsToTheOneAround()
    {
        var (inner, outer) = (new State<int>(1), new State<int>(1));
        var child = new TestRun(() => _ = inner.Value);
        var parent = new TestRun(() =>
        {
            _ = outer.Value;
            child.Update();
            _ = outer.Value;
        });
        parent.Update();
        inner.Value++;
        Assert.IsTrue(child.IsInvalid);
        Assert.IsFalse(parent.IsInvalid);
    }
}

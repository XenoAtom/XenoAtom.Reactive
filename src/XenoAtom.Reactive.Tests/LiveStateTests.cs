// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class LiveStateTests
{
    [TestMethod]
    public void Set_WakesTheLoopOnce_UntilTheValueIsReadAgain() => TestLoop.Run(static loop =>
    {
        var level = new LiveState<int>(0);
        var shown = -1;
        var run = new TestRun(() => shown = level.Value);
        run.Update();
        TestLoop.OnOtherThread(() =>
        {
            for (var i = 1; i <= 1_000; i++)
            {
                level.Set(i);
            }
        });
        Assert.AreEqual(1, loop.Wakes);

        // Nothing changes in the middle of a turn.
        Assert.AreEqual(0, level.Value);
        Assert.IsFalse(run.IsInvalid);
        loop.Turn();
        Assert.IsTrue(run.IsInvalid);

        // The run gets what is there when it runs, and nobody was woken for it again.
        TestLoop.OnOtherThread(() => level.Set(2_000));
        Assert.AreEqual(1, loop.Wakes);
        run.Update();
        Assert.AreEqual(2_000, shown);

        TestLoop.OnOtherThread(() => level.Set(3));
        Assert.AreEqual(2, loop.Wakes);
        loop.Turn();
        run.Update();
        Assert.AreEqual(3, shown);

        // An equal value wakes the loop, and then nothing runs.
        level.Set(3);
        loop.Turn();
        Assert.IsFalse(run.IsInvalid);
    });

    [TestMethod]
    public void AHost_CanKeepTheUpdate_AndTheLastValueCounts()
    {
        var loop = new PatientLoop();
        loop.Start();
        var level = new LiveState<int>(0);
        var run = new TestRun(() => _ = level.Value);
        run.Update();
        for (var i = 1; i <= 10; i++)
        {
            level.Set(i);
            loop.Turn();
            Assert.AreEqual(0, level.Value);
            Assert.IsFalse(run.IsInvalid);
        }

        // It has posted once, and it posts again only when somebody has read the new value.
        Assert.AreEqual(1, loop.Kept.Count);
        Assert.AreEqual(1, loop.Wakes);
        loop.Kept[0].Invoke();
        Assert.IsTrue(run.IsInvalid);
        Assert.AreEqual(10, level.Value);
        level.Set(11);
        loop.Turn();
        Assert.AreEqual(2, loop.Kept.Count);

        // One that has run already does nothing more, and one of a host that has ended neither.
        loop.Stop();
        loop.Kept[1].Invoke();
        Assert.AreEqual(11, level.Value);
        TestLoop.Run(next =>
        {
            level.Set(12);
            run.Update();
            level.Set(13);
            next.Turn();
            Assert.AreEqual(13, level.Value);
            loop.Kept[1].Invoke();
            Assert.AreEqual(13, level.Value);
        });
    }

    [TestMethod]
    public void OnlyTheUpdateOfALiveState_IsOne()
    {
        var loop = new PatientLoop();
        loop.Start();
        var level = new LiveState<int>(0);
        var count = 0;
        loop.Post(() => count++);
        loop.Post(static state => state.Set(1), level);
        loop.Dispatcher!.InvokeAsync(() => count++);
        loop.Dispatcher!.Post(() => count++);
        loop.Turn();
        Assert.AreEqual(3, count);
        Assert.AreEqual(0, loop.Kept.Count);
        Assert.IsFalse(default(PostedAction).IsLiveUpdate);
        loop.Stop();
    }

    /// <summary>A host that keeps the updates of live values.</summary>
    private sealed class PatientLoop : TestLoop
    {
        public List<PostedAction> Kept { get; } = [];

        protected override void Run(PostedAction action)
        {
            if (action.IsLiveUpdate)
            {
                Kept.Add(action);
            }
            else
            {
                base.Run(action);
            }
        }
    }

    [TestMethod]
    public void Set_WithoutADispatcher_IsThereAtTheNextRead()
    {
        var level = new LiveState<int>(1);
        Assert.AreEqual(1, level.Value);
        TestLoop.OnOtherThread(() => level.Set(2));
        Assert.AreEqual(2, level.Peek());
        var run = new TestRun(() => _ = level.Value);
        run.Update();
        level.Set(3);
        Assert.AreEqual(3, level.Value);
        Assert.IsTrue(run.IsInvalid);
        Assert.AreEqual("3", level.ToString());
    }

    [TestMethod]
    public void Set_BeforeTheFirstRead_AndAfterTheStop()
    {
        var level = new LiveState<int>(1);
        level.Set(2);
        TestLoop.Run(loop =>
        {
            var run = new TestRun(() => _ = level.Value);
            run.Update();
            Assert.AreEqual(2, level.Value);
            Assert.AreEqual(0, loop.Wakes);
            level.Set(3);
            Assert.AreEqual(1, loop.Wakes);
        });

        // The post has never run. The next app is not told about it, and gets the value.
        level.Set(4);
        TestLoop.OnOtherThread(() => TestLoop.Run(loop =>
        {
            var shown = 0;
            var run = new TestRun(() => shown = level.Value);
            run.Update();
            Assert.AreEqual(4, shown);
            level.Set(5);
            Assert.AreEqual(1, loop.Wakes);
            loop.Turn();
            run.Update();
            Assert.AreEqual(5, shown);
        }));
    }

    [TestMethod]
    public void Set_IsSeen_ThroughAComputedValue()
    {
        var level = new LiveState<int>(1);
        var twice = new Computed<int>(() => level.Value * 2);
        Assert.AreEqual(2, twice.Value);
        level.Set(2);
        Assert.AreEqual(4, twice.Value);

        // The computed value compares its inputs, and does not read them. It must not forget what was set before the start.
        var before = new TestRun(() => _ = twice.Value);
        level.Set(3);
        before.Update();
        before.Dispose();
        level.Set(2);
        before = new TestRun(() => _ = twice.Value);
        before.Update();
        level.Set(3);
        TestLoop.Run(loop =>
        {
            var shown = 0;
            var run = new TestRun(() => shown = twice.Value);
            run.Update();
            Assert.AreEqual((6, 3), (shown, level.Value));
            Assert.IsTrue(before.IsInvalid);
            TestLoop.OnOtherThread(() => level.Set(4));
            Assert.AreEqual(1, loop.Wakes);
            loop.Turn();
            Assert.IsTrue(run.Update());
            Assert.AreEqual(8, shown);
        });
    }

    [TestMethod]
    public void Set_AfterTheStart_WakesARunOfBefore()
    {
        var (level, other) = (new LiveState<int>(1), new LiveState<int>(1));
        var twice = new Computed<int>(() => level.Value * 2);
        var shown = 0;
        var run = new TestRun(() => shown = twice.Value + other.Value);
        run.Update();
        TestLoop.Run(loop =>
        {
            // The run is valid, and what it has read belongs to the dispatcher from here on.
            Assert.IsFalse(run.Update());
            TestLoop.OnOtherThread(() => level.Set(2));
            Assert.AreEqual(1, loop.Wakes);
            loop.Turn();
            Assert.IsTrue(run.Update());
            Assert.AreEqual(5, shown);
            TestLoop.OnOtherThread(() => other.Set(2));
            loop.Turn();
            Assert.IsTrue(run.Update());
            Assert.AreEqual(6, shown);
        });
    }

    [TestMethod]
    public void Set_WakesTheLoop_AfterAWakeThatHasFailed() => TestLoop.Run(static loop =>
    {
        var level = new LiveState<int>(1);
        var shown = 0;
        var run = new TestRun(() => shown = level.Value);
        run.Update();
        loop.FailsToWake = true;
        Assert.ThrowsExactly<FormatException>(() => level.Set(2));
        loop.FailsToWake = false;
        level.Set(3);
        level.Set(4);
        Assert.AreEqual(2, loop.Wakes);
        loop.Turn();
        run.Update();
        Assert.AreEqual(4, shown);

        // The value also comes when the loop turns for another reason.
        loop.FailsToWake = true;
        Assert.ThrowsExactly<FormatException>(() => level.Set(5));
        loop.Turn();
        run.Update();
        Assert.AreEqual(5, shown);
    });

    [TestMethod]
    public void Value_StaysTheSameUntilTheNextTurn_AfterAWakeThatHasFailed() => TestLoop.Run(static loop =>
    {
        // A computed value and a direct read must not differ.
        var live = new LiveState<int>(1);
        var twice = new Computed<int>(() => live.Value * 2);
        Assert.AreEqual(2, twice.Value);
        loop.FailsToWake = true;
        Assert.ThrowsExactly<FormatException>(() => live.Set(5));
        Assert.AreEqual((1, 2), (live.Value, twice.Value));
        Assert.AreEqual((1, 2), (live.Value, twice.Value));
        loop.Turn();
        Assert.AreEqual((5, 10), (live.Value, twice.Value));
    });

    [TestMethod]
    public void Set_IsShown_AfterAPostContextThatHasFailed() => TestLoop.Run(static loop =>
    {
        var level = new LiveState<int>(1);
        var shown = 0;
        var run = new TestRun(() => shown = level.Value);
        run.Update();
        loop.FailsContext = true;
        Assert.ThrowsExactly<FormatException>(() => level.Set(2));
        loop.FailsContext = false;
        Assert.AreEqual(1, loop.Wakes);
        loop.Turn();
        run.Update();
        Assert.AreEqual(2, shown);

        level.Set(3);
        Assert.AreEqual(2, loop.Wakes);
        loop.Turn();
        run.Update();
        Assert.AreEqual(3, shown);
    });

    [TestMethod]
    public void Set_OfAValueThatCannotBeCompared_IsAChange()
    {
        var picky = new LiveState<Picky>(new Picky(1));
        picky.Set(new Picky(Picky.Bad));
        Assert.AreEqual(Picky.Bad, picky.Value.Number);
        TestLoop.Run(loop =>
        {
            var shown = 0;
            var run = new TestRun(() => shown = picky.Value.Number);
            run.Update();
            picky.Set(new Picky(2));
            loop.Turn();
            run.Update();
            picky.Set(new Picky(Picky.Bad));
            loop.Turn();
            run.Update();
            Assert.AreEqual(Picky.Bad, shown);
        });
    }

    [TestMethod]
    public void Source_FollowsTheValue() => TestLoop.Run(static loop =>
    {
        var level = new LiveState<double>(1);
        var slider = new Slider();
        slider.Bind.Value.BindTo(level);
        var run = new TestRun(() => _ = slider.Value);
        run.Update();
        TestLoop.OnOtherThread(() => level.Set(2));
        loop.Turn();
        Assert.IsTrue(run.Update());
        Assert.AreEqual(2, slider.Value);
        Assert.ThrowsExactly<InvalidOperationException>(() => slider.Value = 3);
    });

    [TestMethod]
    public void LastValue_IsAlwaysShown_WithManyWriters()
    {
        const int writers = 3, writes = 20_000;
        var loop = new TestLoop();
        var value = new LiveState<int>(0);
        var written = 0;
        var shown = 0;
        var queue = new RunQueue(static () => { });
        loop.Start();
        queue.Add(() => shown = value.Value);
        queue.Flush();
        var threads = Enumerable.Range(0, writers).Select(_ => new Thread(() =>
        {
            for (var i = 0; i < writes; i++)
            {
                value.Set(Interlocked.Increment(ref written));
            }
        })).ToArray();
        Array.ForEach(threads, static thread => thread.Start());
        loop.TurnUntil(() =>
        {
            queue.Flush();
            return threads.All(static thread => !thread.IsAlive);
        });

        // The last write of all: when it is not shown, the loop was not woken for it.
        loop.Turn();
        queue.Flush();
        TestLoop.OnOtherThread(() => value.Set(-1));
        loop.TurnUntil(() =>
        {
            queue.Flush();
            return shown == -1;
        });
        loop.Stop();
        Assert.AreEqual(writers * writes, written);
    }
}

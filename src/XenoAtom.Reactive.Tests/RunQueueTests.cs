// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class RunQueueTests
{
    [TestMethod]
    public void Flush_RunsWhatHasToRun_InItsOrder()
    {
        var requests = 0;
        var queue = new RunQueue(() => requests++);
        var state = new State<int>(0);
        var log = new List<string>();
        queue.Add(() => log.Add($"b{state.Value}"), order: 2);
        queue.Add(() => log.Add($"a{state.Value}"), order: -1);
        queue.Add(() => log.Add($"c{state.Value}"), order: 2);
        Assert.AreEqual(1, requests);
        Assert.IsTrue(queue.Flush());
        Assert.IsTrue(queue.IsEmpty);
        Assert.IsTrue(queue.Flush());
        state.Value++;
        state.Value++;
        Assert.AreEqual(2, requests);
        queue.Flush();
        Assert.AreEqual("a0 b0 c0 a2 b2 c2", string.Join(' ', log));
    }

    [TestMethod]
    public void Run_CanCauseAnother_InTheSameFlush()
    {
        var requests = 0;
        var queue = new RunQueue(() => requests++);
        var (input, middle) = (new State<int>(1), new State<int>(0));
        var log = new List<string>();
        queue.Add(() => log.Add($"early{middle.Value}"), order: 0);
        queue.Add(() => middle.Value = input.Value * 10, order: 1);
        queue.Add(() => log.Add($"late{middle.Value}"), order: 2);
        queue.Flush();
        Assert.AreEqual("early0 early10 late10", string.Join(' ', log));
        Assert.AreEqual(1, requests);
    }

    [TestMethod]
    public void DisposedRun_DoesNotRun()
    {
        var queue = new RunQueue();
        var count = 0;
        var second = queue.Add(() => count++, order: 1);
        queue.Add(second.Dispose);
        queue.Flush();
        Assert.AreEqual(0, count);
    }

    [TestMethod]
    public void Exception_KeepsTheOtherRuns_AndAsksForAnotherFlush()
    {
        var requests = 0;
        var queue = new RunQueue(() => requests++);
        var state = new State<int>(0);
        var count = 0;
        queue.Add(() => _ = 1 / state.Value);
        queue.Add(() => count++);
        Assert.ThrowsExactly<DivideByZeroException>(() => queue.Flush());
        Assert.AreEqual((0, 2), (count, requests));
        queue.Flush();
        Assert.AreEqual((1, 2), (count, requests));
        state.Value = 1;
        Assert.AreEqual(3, requests);
        Assert.IsTrue(queue.Flush());
    }

    [TestMethod]
    public void Queue_AsksAgainForAFlush_AfterARequestThatHasFailed()
    {
        var requests = 0;
        var isFailing = true;
        var queue = new RunQueue(() =>
        {
            requests++;
            if (isFailing)
            {
                throw new FormatException();
            }
        });
        Assert.ThrowsExactly<FormatException>(() => queue.Add(static () => { }));
        isFailing = false;
        queue.Add(static () => { });
        queue.Add(static () => { });
        Assert.AreEqual(2, requests);
        queue.Flush();
        Assert.IsTrue(queue.IsEmpty);
    }

    [TestMethod]
    public void Add_WhoseRequestHasFailed_LeavesNothing()
    {
        var fails = true;
        var queue = new RunQueue(() =>
        {
            if (fails)
            {
                throw new FormatException();
            }
        });
        var runs = 0;
        Assert.ThrowsExactly<FormatException>(() => queue.Add(() => runs++));

        // Nobody has got the run, so nobody could dispose it.
        fails = false;
        queue.Add(static () => { });
        queue.Flush();
        Assert.AreEqual(0, runs);
    }

    [TestMethod]
    public void Rounds_StartAgain_InAnotherQueue()
    {
        // As a control that moves to another window.
        var count = new State<int>(0);
        var (first, second) = (new RunQueue { MaxRounds = 1 }, new RunQueue { MaxRounds = 1 });
        var current = first;
        TestRun run = null!;
        run = new TestRun(() => _ = count.Value) { WhenInvalidated = () => current.Enqueue(run) };
        first.Enqueue(run);
        Assert.IsTrue(first.Flush());

        current = second;
        count.Value++;
        Assert.IsTrue(second.Flush());
        Assert.AreEqual(2, run.Count);
    }

    [TestMethod]
    public void Loop_IsReported_AndTheFlushEnds()
    {
        var queue = new RunQueue { MaxRounds = 5 };
        var (width, height) = (new State<int>(0) { Name = "width" }, new State<int>(0) { Name = "height" });
        var unrelated = 0;
        var reports = new List<string>();
        queue.LoopDetected += loop => reports.Add(loop.ToString());
        var first = new QueuedRun(queue, "First", () => height.Value = width.Value + 1);
        var second = new QueuedRun(queue, "Second", () => width.Value = height.Value + 1);
        queue.Add(() => unrelated++, order: 1);
        Assert.IsFalse(queue.Flush());
        Assert.AreEqual(1, unrelated);
        Assert.AreEqual("""
            First does not settle:
              State<Int32> "height", written by First, read by Second
              State<Int32> "width", written by Second, read by First
            """.ReplaceLineEndings("\n"), reports.Single());
        Assert.IsTrue(first.IsInvalid);
        Assert.IsFalse(second.IsInvalid);

        // The next flush tries again. When the loop is gone, it ends.
        first.Dispose();
        Assert.IsTrue(queue.Flush());
        Assert.HasCount(1, reports);
    }

    [TestMethod]
    public void Rounds_AreTheRunsOfARun_NotTheLooksAtItsValues()
    {
        // The computed value is equal for 1, 2 and 3, so the reader runs three times: for 0, 1 and -1.
        var queue = new RunQueue { MaxRounds = 3 };
        var state = new State<int>(0);
        var isPositive = new Computed<bool>(() => state.Value > 0);
        var shown = new List<bool>();
        queue.Add(() => shown.Add(isPositive.Value));
        foreach (var value in (int[])[1, 2, 3, -1])
        {
            queue.Add(() => state.Value = value, order: 1);
        }

        Assert.IsTrue(queue.Flush());
        CollectionAssert.AreEqual(new[] { false, true, false }, shown);
    }

    [TestMethod]
    public void PostponedRun_DoesNotAskForAFlush()
    {
        // A loop would keep the app busy for ever. Whoever calls Flush can decide.
        var requests = 0;
        var queue = new RunQueue(() => requests++) { MaxRounds = 2 };
        var (first, second) = (new State<int>(0), new State<int>(0));
        queue.Add(() => second.Value = first.Value + 1);
        queue.Add(() => first.Value = second.Value + 1);
        Assert.IsFalse(queue.Flush());
        Assert.IsFalse(queue.IsEmpty);
        Assert.AreEqual(1, requests);

        // It comes with the next change of anything.
        var other = 0;
        queue.Add(() => other++);
        Assert.AreEqual(2, requests);
        Assert.IsFalse(queue.Flush());
        Assert.AreEqual(1, other);
    }

    [TestMethod]
    public void Flush_InARun_Throws()
    {
        var queue = new RunQueue();
        queue.Add(() => queue.Flush());
        Assert.ThrowsExactly<InvalidOperationException>(() => queue.Flush());
        Assert.IsTrue(queue.Flush());
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(static () => new RunQueue { MaxRounds = 0 });
        Assert.ThrowsExactly<ArgumentNullException>(static () => new RunQueue(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => queue.Add(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => queue.Enqueue(null!));
    }

    [TestMethod]
    public void Add_InARun_RunsInTheSameFlush()
    {
        var queue = new RunQueue();
        var log = new List<int>();
        var state = new State<int>(1);
        queue.Add(() =>
        {
            log.Add(1);
            queue.Add(() => log.Add(state.Value + 1));
        });
        queue.Flush();
        state.Value = 5;
        queue.Flush();
        Assert.AreEqual("1 2 6", string.Join(' ', log));
    }

    private sealed class QueuedRun : Run
    {
        private readonly RunQueue _queue;
        private readonly string _name;
        private readonly Action _action;

        public QueuedRun(RunQueue queue, string name, Action action)
        {
            (_queue, _name, _action) = (queue, name, action);
            queue.Enqueue(this);
        }

        public override string ToString() => _name;

        protected override void Execute() => _action();

        protected override void OnInvalidated(in RunInvalidation invalidation) => _queue.Enqueue(this, invalidation);
    }
}

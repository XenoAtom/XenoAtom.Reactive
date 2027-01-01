// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Globalization;

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class FollowerTests
{
    [TestMethod]
    public void Follow_CallsWithFirstValue_AndEachNewOne() => TestLoop.Run(static loop =>
    {
        var count = new State<int>(1);
        var seen = new List<int>();
        using var follower = loop.Dispatcher!.Follow(() => count.Value, seen.Add);

        // Nothing runs synchronously; the first value arrives in the next turn.
        Assert.IsEmpty(seen);
        Assert.IsTrue(loop.Turn());
        Assert.AreSequenceEqual([1], seen);

        // Equal value or no change gives no call.
        count.Value = 1;
        Assert.IsFalse(loop.Turn());
        Assert.AreSequenceEqual([1], seen);

        // Several changes in one turn give one call with the last value.
        count.Value = 2;
        count.Value = 3;
        count.Value = 4;
        Assert.IsTrue(loop.Turn());
        Assert.AreSequenceEqual([1, 4], seen);

        // Changing and reverting in one turn gives no call.
        count.Value = 5;
        count.Value = 4;
        Assert.IsTrue(loop.Turn());
        Assert.AreSequenceEqual([1, 4], seen);
    });

    [TestMethod]
    public void Follow_UsesComparer_WhenGiven() => TestLoop.Run(static loop =>
    {
        var text = new State<string>("abc");
        var seen = new List<string>();
        using var follower = loop.Dispatcher!.Follow(() => text.Value, seen.Add, StringComparer.OrdinalIgnoreCase);

        loop.Turn();
        text.Value = "ABC";
        loop.Turn();
        text.Value = "def";
        loop.Turn();
        Assert.AreSequenceEqual(["abc", "def"], seen);

        // Null comparer falls back to EqualityComparer<T>.Default.
        var exact = new List<string>();
        using var defaultFollower = loop.Dispatcher.Follow(() => text.Value, exact.Add, comparer: null);
        loop.Turn();
        text.Value = "DEF";
        loop.Turn();
        Assert.AreSequenceEqual(["def", "DEF"], exact);
    });

    [TestMethod]
    public void Follow_DoesNotTrackWhatCallbackReads_AndAllowsWrites() => TestLoop.Run(static loop =>
    {
        var input = new State<int>(1);
        var side = new State<int>(10);
        var seen = new List<(int Input, int Side)>();
        using var follower = loop.Dispatcher!.Follow(() => input.Value, value =>
        {
            Assert.IsNull(Run.Current);
            seen.Add((value, side.Value));
            if (value < 3)
            {
                input.Value = value + 1;
            }
        });

        // Settles in three turns: 1 -> 2 -> 3.
        loop.Turn();
        loop.Turn();
        loop.Turn();
        Assert.IsFalse(loop.Turn());
        Assert.AreSequenceEqual([(1, 10), (2, 10), (3, 10)], seen);

        // Changing what the callback read does not wake the follower.
        side.Value = 20;
        Assert.IsFalse(loop.Turn());
        Assert.HasCount(3, seen);

        // Writing back to the old value inside the callback gives another call.
        var target = new State<int>(0);
        var log = new List<int>();
        using var bounce = loop.Dispatcher.Follow(() => target.Value, value =>
        {
            log.Add(value);
            if (value == 1)
            {
                target.Value = 0;
            }
        });
        loop.Turn();
        target.Value = 1;
        loop.Turn();
        loop.Turn();
        Assert.AreSequenceEqual([0, 1, 0], log);
    });

    [TestMethod]
    public void Follow_HearsEachChange_WithoutALimit() => TestLoop.Run(static loop =>
    {
        var (dispatcher, count, told, loops) = (loop.Dispatcher!, new State<int>(0), 0, 0);
        dispatcher.LoopDetected += _ => loops++;
        using var follower = dispatcher.Follow(() => count.Value, value =>
        {
            Assert.AreEqual(told, value);
            told++;
        });
        loop.Turn();

        // Each change comes from outside. Only what followers do to each other counts as a round.
        for (var i = 1; i <= 100; i++)
        {
            count.Value = i;
            loop.Turn();
        }

        Assert.AreEqual(101, told);
        Assert.AreEqual(0, loops);
    });

    [TestMethod]
    public void Follow_StopsLoop_RaisesLoopDetected_AndResumesLater() => TestLoop.Run(static loop =>
    {
        var dispatcher = loop.Dispatcher!;
        Assert.AreEqual(8, dispatcher.MaxRounds);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => dispatcher.MaxRounds = 0);
        dispatcher.MaxRounds = 4;

        var count = new State<int>(0) { Name = "count" };
        var seen = new List<int>();
        var reports = new List<RunLoop>();
        dispatcher.LoopDetected += reports.Add;
        using var follower = dispatcher.Follow(() => count.Value, value =>
        {
            seen.Add(value);
            count.Value = value + 1;
        });

        // 4 calls (0, 1, 2, 3), then round 4 detects the loop and stops posting.
        for (var i = 0; i < 10 && loop.Turn(); i++)
        {
        }

        Assert.IsFalse(loop.Turn());
        Assert.AreSequenceEqual([0, 1, 2, 3], seen);
        Assert.HasCount(1, reports);
        Assert.Contains("does not settle", reports[0].ToString());
        Assert.Contains("State<Int32> \"count\"", reports[0].ToString());
        Assert.IsNotEmpty(reports[0].Steps);

        // An external change wakes the follower again.
        count.Value = 100;
        loop.Turn();
        Assert.AreEqual(100, seen[^1]);
    });

    [TestMethod]
    public void Follow_StopsMutualLoop_BetweenTwoFollowers() => TestLoop.Run(static loop =>
    {
        var dispatcher = loop.Dispatcher!;
        dispatcher.MaxRounds = 4;
        var a = new State<int>(0) { Name = "a" };
        var b = new State<int>(0) { Name = "b" };
        var reports = new List<RunLoop>();
        dispatcher.LoopDetected += reports.Add;

        using var first = dispatcher.Follow(() => a.Value, value => b.Value = value + 1);
        using var second = dispatcher.Follow(() => b.Value, value => a.Value = value + 1);

        var turns = 0;
        while (turns < 20 && loop.Turn())
        {
            turns++;
        }

        Assert.IsLessThan(20, turns);
        Assert.IsNotEmpty(reports);
        var text = reports[0].ToString();
        Assert.Contains("State<Int32> \"a\"", text);
        Assert.Contains("State<Int32> \"b\"", text);
    });

    [TestMethod]
    public void Follow_PropagatesExceptions_AndContinuesOnNextChange() => TestLoop.Run(static loop =>
    {
        var input = new State<int>(0);
        var seen = new List<int>();
        using var readFails = loop.Dispatcher!.Follow(
            () => input.Value == 0 ? throw new FormatException("bad read") : input.Value,
            seen.Add);

        var error = Assert.ThrowsExactly<FormatException>(() => loop.Turn());
        Assert.AreEqual("bad read", error.Message);
        Assert.IsEmpty(seen);

        input.Value = 2;
        loop.Turn();
        Assert.AreSequenceEqual([2], seen);

        // Exception in the callback also comes out of RunPosted, and the follower goes on.
        var output = new State<int>(1);
        var handled = new List<int>();
        using var callbackFails = loop.Dispatcher.Follow(() => output.Value, value =>
        {
            if (value == 2)
            {
                throw new InvalidOperationException("bad callback");
            }

            handled.Add(value);
        });
        loop.Turn();
        output.Value = 2;
        Assert.AreEqual("bad callback", Assert.ThrowsExactly<InvalidOperationException>(() => loop.Turn()).Message);
        output.Value = 3;
        loop.Turn();
        Assert.AreSequenceEqual([1, 3], handled);

        // Exception in a custom comparer also goes out of RunPosted and does not break future changes.
        var number = new State<int>(1);
        var pickySeen = new List<int>();
        using var comparerFails = loop.Dispatcher.Follow(() => new Picky(number.Value), value => pickySeen.Add(value.Number));
        loop.Turn();
        number.Value = Picky.Bad;
        Assert.ThrowsExactly<FormatException>(() => loop.Turn());
        number.Value = 2;
        loop.Turn();
        Assert.AreSequenceEqual([1, 2], pickySeen);
    });

    [TestMethod]
    public void Follow_CanBeDisposedAtAnyTime() => TestLoop.Run(static loop =>
    {
        // Disposed before the first turn: neither read nor changed runs.
        var reads = 0;
        var calls = 0;
        var beforeStart = loop.Dispatcher!.Follow(() => ++reads, _ => calls++);
        beforeStart.Dispose();
        beforeStart.Dispose();
        loop.Turn();
        Assert.AreEqual((0, 0), (reads, calls));

        // Disposed with a change already posted.
        var state = new State<int>(1);
        var seen = new List<int>();
        var posted = loop.Dispatcher.Follow(() => state.Value, seen.Add);
        loop.Turn();
        state.Value = 2;
        posted.Dispose();
        loop.Turn();
        Assert.AreSequenceEqual([1], seen);

        // Disposed inside the callback (even after writing to the followed value).
        var self = new State<int>(1);
        var selfSeen = new List<int>();
        IDisposable? handle = null;
        handle = loop.Dispatcher.Follow(() => self.Value, value =>
        {
            selfSeen.Add(value);
            self.Value = value + 1;
            handle!.Dispose();
        });
        loop.Turn();
        loop.Turn();
        self.Value = 99;
        loop.Turn();
        Assert.AreSequenceEqual([1], selfSeen);

        // Disposed inside read: changed is not called.
        var readDisposeCalls = 0;
        IDisposable? readHandle = null;
        readHandle = loop.Dispatcher.Follow(() =>
        {
            readHandle!.Dispose();
            return 42;
        }, _ => readDisposeCalls++);
        loop.Turn();
        Assert.AreEqual(0, readDisposeCalls);
    });

    [TestMethod]
    public void Follow_HandlesDispatcherLifecycle()
    {
        // Before any host starts.
        Assert.ThrowsExactly<InvalidOperationException>(() => Dispatcher.Current.Follow(static () => 1, static _ => { }));

        var state = new State<int>(1);
        var seen = new List<int>();
        var host = new TestLoop();
        host.Start();
        var dispatcher = host.Dispatcher!;
        using var follower = dispatcher.Follow(() => state.Value, seen.Add);
        host.Turn();
        Assert.AreSequenceEqual([1], seen);

        // Queue a change, then stop the host before the turn runs: the pending call is abandoned.
        state.Value = 2;
        host.Stop();

        // After stop, creating a new follower on the stopped dispatcher throws.
        Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Follow(static () => 1, static _ => { }));

        // Changing a followed value after the host stops does not throw in the writer.
        state.Value = 3;

        // Starting the host again does not run the abandoned follower from the previous run.
        host.Start();
        Assert.IsFalse(host.Turn());
        Assert.AreSequenceEqual([1], seen);
        host.Stop();
    }

    [TestMethod]
    public void Follow_EnforcesThreadRules() => TestLoop.Run(static loop =>
    {
        var dispatcher = loop.Dispatcher!;
        var state = new State<int>(1);

        // Follow from another thread throws.
        TestLoop.OnOtherThread(() =>
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Follow(() => state.Value, static _ => { }));
            Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Follow((Binding<int>)state, static _ => { }));
            Assert.ThrowsExactly<InvalidOperationException>(() => dispatcher.Follow((Source<int>)state, static _ => { }));
        });

        // Dispose from another thread throws even before the first turn.
        var beforeFirstTurn = dispatcher.Follow(() => state.Value, static _ => { });
        TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(beforeFirstTurn.Dispose));
        beforeFirstTurn.Dispose();

        // And after the first turn.
        var afterFirstTurn = dispatcher.Follow(() => state.Value, static _ => { });
        loop.Turn();
        TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(afterFirstTurn.Dispose));
        afterFirstTurn.Dispose();
    });

    [TestMethod]
    public void Follow_SupportsBindingAndSource() => TestLoop.Run(static loop =>
    {
        var dispatcher = loop.Dispatcher!;
        var service = new Service { Limit = 10 };
        var state = new State<int>(1);
        var computed = new Computed<int>(() => state.Value * 2);
        var live = new LiveState<int>(5);

        var limits = new List<double>();
        var states = new List<int>();
        var computeds = new List<int>();
        var lives = new List<int>();
        var constant = new List<string>();

        using var f1 = dispatcher.Follow(service.Bind.Limit, limits.Add);
        using var f2 = dispatcher.Follow((Binding<int>)state, states.Add);
        using var f3 = dispatcher.Follow((Binding<int>)computed, computeds.Add);
        using var f4 = dispatcher.Follow((Source<int>)live, lives.Add);
        using var f5 = dispatcher.Follow((Source<string>)"fixed", constant.Add);

        loop.Turn();
        Assert.AreSequenceEqual([10.0], limits);
        Assert.AreSequenceEqual([1], states);
        Assert.AreSequenceEqual([2], computeds);
        Assert.AreSequenceEqual([5], lives);
        Assert.AreSequenceEqual(["fixed"], constant);

        service.Limit = 20;
        state.Value = 3;
        live.Set(9);
        loop.Turn();
        // LiveState posts its publish action in this turn, which marks f4 for the next turn.
        loop.Turn();
        Assert.AreSequenceEqual([10.0, 20.0], limits);
        Assert.AreSequenceEqual([1, 3], states);
        Assert.AreSequenceEqual([2, 6], computeds);
        Assert.AreSequenceEqual([5, 9], lives);
        Assert.AreSequenceEqual(["fixed"], constant);

        // Validation of arguments.
        Assert.ThrowsExactly<ArgumentNullException>(() => dispatcher.Follow((Func<int>)null!, static _ => { }));
        Assert.ThrowsExactly<ArgumentNullException>(() => dispatcher.Follow(static () => 1, null!));
        Assert.ThrowsExactly<ArgumentException>(() => dispatcher.Follow(default(Binding<int>), static _ => { }));
        Assert.ThrowsExactly<ArgumentNullException>(() => dispatcher.Follow(service.Bind.Limit, null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => dispatcher.Follow((Source<int>)1, null!));
    });

    [TestMethod]
    public void RunQueue_Follow_WorksWithFlushOrderComparerAndLoops()
    {
        var requests = 0;
        var queue = new RunQueue(() => requests++) { MaxRounds = 3 };
        var text = new State<string>("a") { Name = "text" };
        var side = new State<int>(10);
        var log = new List<string>();

        using var early = queue.Add(() => log.Add($"early:{text.Value}"), order: 1);
        using var follower = queue.Follow(() => text.Value, value =>
        {
            Assert.IsNull(Run.Current);
            log.Add($"follow:{value}:{side.Value}");
        }, order: 2, StringComparer.OrdinalIgnoreCase);
        using var late = queue.Add(() => log.Add($"late:{text.Value}"), order: 3);

        Assert.AreEqual(1, requests);
        Assert.IsTrue(queue.Flush());
        Assert.AreSequenceEqual(["early:a", "follow:a:10", "late:a"], log);

        // Case-only change does not trigger the follower with OrdinalIgnoreCase.
        log.Clear();
        text.Value = "A";
        Assert.IsTrue(queue.Flush());
        Assert.AreSequenceEqual(["early:A", "late:A"], log);

        // Reading side inside changed does not subscribe to side.
        log.Clear();
        side.Value = 20;
        Assert.IsTrue(queue.IsEmpty);
        Assert.IsTrue(queue.Flush());
        Assert.IsEmpty(log);

        // Real change triggers follower in order.
        text.Value = "b";
        Assert.IsTrue(queue.Flush());
        Assert.AreSequenceEqual(["early:b", "follow:b:20", "late:b"], log);

        // Constant source and Binding<T> work on RunQueue too.
        var fixedSeen = new List<int>();
        var service = new Service { Limit = 7 };
        var limits = new List<double>();
        using var c = queue.Follow((Source<int>)42, fixedSeen.Add);
        using var b = queue.Follow(service.Bind.Limit, limits.Add);
        queue.Flush();
        Assert.AreSequenceEqual([42], fixedSeen);
        Assert.AreSequenceEqual([7.0], limits);
        service.Limit = 8;
        queue.Flush();
        Assert.AreSequenceEqual([7.0, 8.0], limits);

        // Loop detection in RunQueue reports the follower and value.
        var counter = new State<int>(0) { Name = "counter" };
        var reports = new List<RunLoop>();
        queue.LoopDetected += reports.Add;
        var seen = new List<int>();
        using var looping = queue.Follow(() => counter.Value, value =>
        {
            seen.Add(value);
            counter.Value = value + 1;
        });
        Assert.IsFalse(queue.Flush());
        Assert.AreSequenceEqual([0, 1, 2], seen);
        Assert.HasCount(1, reports);
        Assert.Contains("State<Int32> \"counter\"", reports[0].ToString());
        Assert.IsNotEmpty(reports[0].Steps);

        // Validation on RunQueue.Follow.
        Assert.ThrowsExactly<ArgumentNullException>(() => queue.Follow((Func<int>)null!, static _ => { }));
        Assert.ThrowsExactly<ArgumentNullException>(() => queue.Follow(static () => 1, null!));
        Assert.ThrowsExactly<ArgumentException>(() => queue.Follow(default(Binding<int>), static _ => { }));
        Assert.ThrowsExactly<ArgumentNullException>(() => queue.Follow(service.Bind.Limit, null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => queue.Follow((Source<int>)1, null!));
    }

    [TestMethod]
    public void RunQueue_Follow_PropagatesExceptions_AndSupportsDispose()
    {
        var queue = new RunQueue();
        var count = new State<int>(0);
        var seen = new List<int>();
        using var follower = queue.Follow(
            () => count.Value == 0 ? throw new FormatException("read") : count.Value,
            value =>
            {
                if (value == 1)
                {
                    throw new InvalidOperationException("write");
                }

                seen.Add(value);
            });

        Assert.ThrowsExactly<FormatException>(() => queue.Flush());
        count.Value = 1;
        Assert.ThrowsExactly<InvalidOperationException>(() => queue.Flush());
        count.Value = 2;
        Assert.IsTrue(queue.Flush());
        Assert.AreSequenceEqual([2], seen);

        // Dispose inside callback prevents further calls even after writing.
        var step = new State<int>(1);
        var steps = new List<int>();
        IDisposable? handle = null;
        handle = queue.Follow(() => step.Value, value =>
        {
            steps.Add(value);
            step.Value = value + 1;
            handle!.Dispose();
        });
        Assert.IsTrue(queue.Flush());
        Assert.AreSequenceEqual([1], steps);
        Assert.AreEqual("2", step.Value.ToString(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public void Follow_AllowsAcyclicChainsLongerThanMaxRounds() => TestLoop.Run(static loop =>
    {
        var dispatcher = loop.Dispatcher!;
        dispatcher.MaxRounds = 2;
        var reports = new List<RunLoop>();
        dispatcher.LoopDetected += reports.Add;

        var states = Enumerable.Range(0, 11).Select(static _ => new State<int>(0)).ToArray();
        var followers = new IDisposable[10];
        for (var i = 0; i < 10; i++)
        {
            var index = i;
            followers[i] = dispatcher.Follow(() => states[index].Value, value => states[index + 1].Value = value);
        }

        try
        {
            while (loop.Turn())
            {
            }

            states[0].Value = 1;
            var turns = 0;
            while (turns < 30 && loop.Turn())
            {
                turns++;
            }

            Assert.IsEmpty(reports);
            Assert.AreSequenceEqual(Enumerable.Repeat(1, 11), states.Select(static state => state.Value));
        }
        finally
        {
            foreach (var follower in followers)
            {
                follower.Dispose();
            }
        }
    });

    [TestMethod]
    public void Follow_ReadIsPure_AndRejectsWrites() => TestLoop.Run(static loop =>
    {
        var corrected = new State<int>(0) { IsCorrected = true };
        var calls = 0;
        using var follower = loop.Dispatcher!.Follow(() => corrected.Value++, _ => calls++);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => loop.Turn());
        Assert.Contains("must only read", error.Message);
        Assert.Contains("second one", error.Message);
        Assert.AreEqual(0, calls);
    });

    [TestMethod]
    public void Follow_DisposesWhenInitialSchedulingThrows()
    {
        var state = new State<int>(1);
        var reads = 0;
        var calls = 0;

        // Dispatcher host whose Wake throws on initial Follow.
        TestLoop.Run(loop =>
        {
            loop.FailsToWake = true;
            Assert.ThrowsExactly<FormatException>(() => loop.Dispatcher!.Follow(() => { reads++; return state.Value; }, _ => calls++));
            loop.FailsToWake = false;
            loop.Turn();
            state.Value = 2;
            loop.Turn();
        });
        Assert.AreEqual((0, 0), (reads, calls));

        // RunQueue whose requestFlush throws on initial Follow.
        var shouldFail = true;
        var queue = new RunQueue(() =>
        {
            if (shouldFail)
            {
                throw new FormatException();
            }
        });
        Assert.ThrowsExactly<FormatException>(() => queue.Follow(() => { reads++; return state.Value; }, _ => calls++));
        shouldFail = false;
        queue.Flush();
        state.Value = 3;
        queue.Flush();
        Assert.AreEqual((0, 0), (reads, calls));
    }

    [TestMethod]
    public void Follow_RecoversWhenGetPostContextThrows()
    {
        var host = new FailingContextLoop();
        host.Start();
        try
        {
            var state = new State<int>(1);
            var seen = new List<int>();
            using var follower = host.Dispatcher!.Follow(() => state.Value, seen.Add);
            host.Turn();
            Assert.AreSequenceEqual([1], seen);

            // Fail before enqueueing: follower must not be stranded.
            host.FailsContext = true;
            Assert.ThrowsExactly<FormatException>(() => state.Value = 2);
            host.FailsContext = false;

            state.Value = 3;
            host.Turn();
            Assert.AreSequenceEqual([1, 3], seen);
        }
        finally
        {
            host.Stop();
        }
    }

    [TestMethod]
    public void Follow_DeliversCoalescedExternalWrite_AtMaxRounds() => TestLoop.Run(static loop =>
    {
        var dispatcher = loop.Dispatcher!;
        dispatcher.MaxRounds = 1;
        var reports = new List<RunLoop>();
        dispatcher.LoopDetected += reports.Add;
        var state = new State<int>(0);
        var seen = new List<int>();

        using var follower = dispatcher.Follow(() => state.Value, value =>
        {
            seen.Add(value);
            if (value == 0)
            {
                state.Value = 1;
            }
        });

        // Initial callback sees 0 and self-writes 1.
        loop.Turn();
        // External code writes 999 before the next turn.
        state.Value = 999;
        loop.Turn();

        Assert.IsEmpty(reports);
        Assert.AreSequenceEqual([0, 999], seen);
    });

    [TestMethod]
    public void Follow_DeliversExternalWrite_AlsoWhenAnotherFollowerRunsAfterIt() => TestLoop.Run(static loop =>
    {
        var dispatcher = loop.Dispatcher!;
        var count = new State<int>(0);
        var seen = new List<int>();
        using var follower = dispatcher.Follow(() => count.Value, value =>
        {
            seen.Add(value);
            if (value < 100)
            {
                count.Value = value + 1;
            }
        });
        for (var i = 1; i < dispatcher.MaxRounds; i++)
        {
            loop.Turn();
        }

        // In the turn of the last round, a write from outside and then another follower come after the follower.
        loop.Post(() => count.Value = 999);
        using var other = dispatcher.Follow(static () => 1, static _ => { });
        loop.Turn();
        loop.Turn();
        Assert.AreEqual(999, seen[^1]);
    });

    [TestMethod]
    public void Follow_NestedFlushRunsOutsideRuns_AndPreservesDispatcherLoopDetection() => TestLoop.Run(static loop =>
    {
        // Nested RunQueue.Flush inside an outer Run must not leak reads from changed into the outer run.
        var outerQueue = new RunQueue();
        var innerQueue = new RunQueue();
        var tracked = new State<int>(1);
        var side = new State<int>(10);
        var innerSeen = new List<int>();

        using var innerFollower = innerQueue.Follow(() => tracked.Value, value =>
        {
            Assert.IsNull(Run.Current);
            innerSeen.Add(value + side.Value);
        });
        var outerRuns = 0;
        using var outerRun = outerQueue.Add(() =>
        {
            outerRuns++;
            innerQueue.Flush();
        });

        outerQueue.Flush();
        Assert.AreEqual(1, outerRuns);
        Assert.AreSequenceEqual([11], innerSeen);

        side.Value = 20;
        Assert.IsFalse(outerRun.IsInvalid);

        // Flushing a RunQueue follower from a Dispatcher follower callback does not shadow dispatcher loop detection.
        var dispatcher = loop.Dispatcher!;
        dispatcher.MaxRounds = 2;
        var reports = new List<RunLoop>();
        dispatcher.LoopDetected += reports.Add;
        var a = new State<int>(0) { Name = "a" };
        var b = new State<int>(0) { Name = "b" };
        var bridgeQueue = new RunQueue();
        using var qf = bridgeQueue.Follow(() => b.Value, value => a.Value = value + 1);
        using var df = dispatcher.Follow(() => a.Value, value =>
        {
            b.Value = value + 1;
            bridgeQueue.Flush();
        });

        var turns = 0;
        while (turns < 15 && loop.Turn())
        {
            turns++;
        }

        Assert.IsLessThan(15, turns);
        Assert.IsNotEmpty(reports);
    });

    private sealed class FailingContextLoop : TestLoop
    {
        public bool FailsContext { get; set; }

        protected override object? GetPostContext() => FailsContext ? throw new FormatException() : null;
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class DispatcherTests
{
    [TestMethod]
    public void Current_IsTheOneOfTheThread()
    {
        var current = Dispatcher.Current;
        Assert.AreSame(current, Dispatcher.Current);
        Assert.IsTrue(current.CheckAccess());
        Assert.IsFalse(current.IsRunning);
        TestLoop.OnOtherThread(() =>
        {
            Assert.AreNotSame(current, Dispatcher.Current);
            Assert.IsFalse(current.CheckAccess());
            Assert.ThrowsExactly<InvalidOperationException>(current.VerifyAccess);
        });
    }

    [TestMethod]
    public void Post_RunsInOrder_AndANewOneInTheNextTurn() => TestLoop.Run(loop =>
    {
        var log = new List<string>();
        var dispatcher = loop.Dispatcher!;
        Assert.AreSame(dispatcher, Dispatcher.Current);
        dispatcher.Post(() =>
        {
            log.Add("1");
            loop.Post(() => log.Add("3"));
        });
        dispatcher.Post(static state => state.Add("2"), log);
        Assert.IsEmpty(log);
        Assert.AreEqual(1, loop.Wakes);

        Assert.IsTrue(loop.Turn());
        Assert.AreEqual("1 2", string.Join(' ', log));
        Assert.AreEqual(2, loop.Wakes);

        Assert.IsTrue(loop.Turn());
        Assert.AreEqual("1 2 3", string.Join(' ', log));
        Assert.IsFalse(loop.Turn());
    });

    [TestMethod]
    public void Post_FromManyThreads_KeepsTheOrderOfEach()
    {
        const int threads = 4, posts = 5_000;
        var loop = new TestLoop();
        var last = new int[threads];
        var (count, wrong) = (0, 0);
        var workers = Enumerable.Range(0, threads).Select(thread => new Thread(() =>
        {
            for (var i = 1; i <= posts; i++)
            {
                loop.Post(state =>
                {
                    wrong += last[state.Thread] == state.Number - 1 ? 0 : 1;
                    last[state.Thread] = state.Number;
                    if (++count == threads * posts)
                    {
                        loop.Quit();
                    }
                }, (Thread: thread, Number: i));
            }
        })).ToArray();
        Array.ForEach(workers, static worker => worker.Start());
        loop.RunLoop();
        Array.ForEach(workers, static worker => worker.Join());
        Assert.AreEqual((threads * posts, 0), (count, wrong));
    }

    [TestMethod]
    public void Post_ToTheHost_WaitsForTheStart()
    {
        var loop = new TestLoop();
        var log = new List<int>();
        loop.Post(() => log.Add(1));
        Assert.IsNull(loop.Dispatcher);
        loop.Quit();
        loop.RunLoop();
        Assert.HasCount(1, log);
    }

    [TestMethod]
    public void Post_ToADispatcherWithoutHost_Throws()
    {
        Assert.ThrowsExactly<InvalidOperationException>(static () => Dispatcher.Current.Post(static () => { }));
        Assert.ThrowsExactly<InvalidOperationException>(static () => Dispatcher.CreateUnbound().Post(static () => { }));
        Assert.ThrowsExactly<InvalidOperationException>(static () => { _ = Dispatcher.Current.InvokeAsync(static () => { }); });

        // One that has ended never reaches the next run, even of the same host.
        var loop = new TestLoop();
        loop.Start();
        var first = loop.Dispatcher!;
        loop.Stop();
        loop.Start();
        try
        {
            Assert.AreNotSame(first, loop.Dispatcher);
            Assert.IsFalse(first.IsRunning);
            Assert.ThrowsExactly<InvalidOperationException>(() => first.Post(static () => { }));
        }
        finally
        {
            loop.Stop();
        }
    }

    [TestMethod]
    public void Exception_OfAnAction_LeavesTheOthersInTheQueue() => TestLoop.Run(loop =>
    {
        var log = new List<int>();
        loop.Post(static () => throw new FormatException());
        loop.Post(() => log.Add(1));
        Assert.ThrowsExactly<FormatException>(() => loop.Turn());
        Assert.IsEmpty(log);
        Assert.AreEqual(2, loop.Wakes);
        Assert.IsTrue(loop.Turn());
        Assert.HasCount(1, log);
    });

    [TestMethod]
    public void Post_AfterAnException_RunsInTheTurnThatItWakes() => TestLoop.Run(static loop =>
    {
        var log = new List<int>();
        loop.Post(static () => throw new FormatException());
        Assert.ThrowsExactly<FormatException>(() => loop.Turn());
        loop.Post(() => log.Add(1));
        Assert.AreEqual(2, loop.Wakes);
        Assert.IsTrue(loop.Turn());
        Assert.HasCount(1, log);

        // The loop is awake once for both: the one that the exception has left, and the new one.
        loop.Post(static () => throw new FormatException());
        loop.Post(() => log.Add(2));
        Assert.ThrowsExactly<FormatException>(() => loop.Turn());
        loop.Post(() => log.Add(3));
        Assert.IsTrue(loop.Turn());
        Assert.AreEqual("1 2 3", string.Join(' ', log));
        Assert.IsFalse(loop.Turn());
    });

    [TestMethod]
    public void Post_WakesTheLoop_AfterAWakeThatHasFailed() => TestLoop.Run(static loop =>
    {
        var log = new List<int>();
        loop.FailsToWake = true;
        Assert.ThrowsExactly<FormatException>(() => loop.Post(() => log.Add(1)));
        Assert.ThrowsExactly<FormatException>(() => loop.Post(() => log.Add(2)));
        loop.FailsToWake = false;
        loop.Post(() => log.Add(3));
        loop.Post(() => log.Add(4));
        Assert.AreEqual(3, loop.Wakes);
        loop.Turn();
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, log);

        loop.Post(() => log.Add(5));
        Assert.AreEqual(4, loop.Wakes);
    });

    [TestMethod]
    public void Turn_InsideAnAction_RunsWhatWasPostedMeanwhile() => TestLoop.Run(static loop =>
    {
        var log = new List<int>();
        loop.Post(() =>
        {
            Assert.IsFalse(loop.Turn());
            loop.Post(() => log.Add(1));
            Assert.IsTrue(loop.Turn());
            log.Add(2);
        });
        loop.Turn();
        Assert.AreEqual("1 2", string.Join(' ', log));
        Assert.IsFalse(loop.Turn());
    });

    [TestMethod]
    public void Turn_InsideAnAction_GoesOnWithTheSameQueue() => TestLoop.Run(loop =>
    {
        var log = new List<int>();
        loop.Post(() =>
        {
            log.Add(1);
            loop.Turn();
            log.Add(3);
        });
        loop.Post(() => log.Add(2));
        loop.Turn();
        Assert.AreEqual("1 2 3", string.Join(' ', log));
        Assert.IsFalse(loop.Turn());
    });

    [TestMethod]
    public async Task InvokeAsync_FromAnotherThread_ReturnsTheResult()
    {
        var loop = new TestLoop();
        var thread = new Thread(loop.RunLoop);
        thread.Start();
        SpinWait.SpinUntil(() => loop.Dispatcher is not null);
        var dispatcher = loop.Dispatcher!;
        var id = thread.ManagedThreadId;

        Assert.AreEqual(id, await dispatcher.InvokeAsync(static () => Environment.CurrentManagedThreadId));
        Assert.AreEqual((id, id), await dispatcher.InvokeAsync(static async () =>
        {
            var before = Environment.CurrentManagedThreadId;
            await Task.Delay(1);
            return (before, Environment.CurrentManagedThreadId);
        }));
        await dispatcher.InvokeAsync(static async () => await Task.Yield());
        await Assert.ThrowsExactlyAsync<FormatException>(() => dispatcher.InvokeAsync(static () => throw new FormatException()));
        await Assert.ThrowsExactlyAsync<FormatException>(() => dispatcher.InvokeAsync(static async () =>
        {
            await Task.Yield();
            throw new FormatException();
        }));
        await Assert.ThrowsExactlyAsync<TaskCanceledException>(() => dispatcher.InvokeAsync(static () => throw new OperationCanceledException()));

        loop.Quit();
        thread.Join();
    }

    [TestMethod]
    public void InvokeAsync_OnItsOwnThread_RunsAtOnce() => TestLoop.Run(loop =>
    {
        Assert.AreEqual(5, loop.Dispatcher!.InvokeAsync(static () => 5).Result);
        var task = loop.Dispatcher.InvokeAsync(static () => throw new FormatException());
        Assert.IsTrue(task.IsFaulted);
        Assert.IsInstanceOfType<FormatException>(task.Exception!.InnerException);
    });

    [TestMethod]
    public void Stop_CancelsWhatSomebodyWaitsFor_AndKeepsTheOtherPosts()
    {
        var loop = new TestLoop();
        var log = new List<int>();
        Task? invocation = null;
        loop.Start();
        TestLoop.OnOtherThread(() =>
        {
            loop.Post(() => log.Add(1));
            invocation = loop.Dispatcher!.InvokeAsync(() => log.Add(2));
            loop.Post(() => log.Add(3));
        });
        loop.Stop();
        Assert.IsTrue(invocation!.IsCanceled);
        Assert.IsEmpty(log);

        loop.Start();
        loop.Turn();
        loop.Stop();
        Assert.AreEqual("1 3", string.Join(' ', log));
    }

    [TestMethod]
    public void Await_ComesBackToTheThread_AsLongAsTheHostRuns()
    {
        var loop = new TestLoop();
        var thread = Environment.CurrentManagedThreadId;
        var source = new TaskCompletionSource();
        var (before, isDone) = (0, new ManualResetEventSlim());
        loop.Start();
        var task = WaitAsync();
        loop.TurnUntil(() => before != 0);
        Assert.AreEqual(thread, before);

        // The rest of a method still runs when the app has ended, because it may have resources to free.
        TestLoop.OnOtherThread(source.SetResult);
        Assert.IsFalse(isDone.IsSet);
        loop.Stop();
        Assert.IsTrue(isDone.Wait(30_000));
        Assert.AreNotEqual(thread, task.Result);

        async Task<int> WaitAsync()
        {
            await Task.Delay(1);
            before = Environment.CurrentManagedThreadId;
            await source.Task;
            isDone.Set();
            return Environment.CurrentManagedThreadId;
        }
    }

    [TestMethod]
    public void Await_ThatEndsAfterTheStop_GoesOnOnAnotherThread()
    {
        var (loop, source) = (new TestLoop(), new TaskCompletionSource());
        Task<bool>? task = null;
        loop.Start();
        loop.Post(() => task = WaitAsync());
        loop.Turn();
        loop.Stop();

        // Neither the host nor another one on the same thread gets the rest of the method.
        var next = new TestLoop();
        next.Start();
        TestLoop.OnOtherThread(source.SetResult);
        Assert.IsTrue(task!.Wait(30_000));
        Assert.IsTrue(task.Result);
        Assert.IsFalse(next.Turn());
        next.Stop();

        async Task<bool> WaitAsync()
        {
            var thread = Environment.CurrentManagedThreadId;
            await source.Task;
            return thread != Environment.CurrentManagedThreadId && !Dispatcher.Current.IsRunning;
        }
    }

    [TestMethod]
    public void InvokeAsync_WithAnAction_TellsWhenItIsDone()
    {
        var loop = new TestLoop();
        loop.Start();
        var dispatcher = loop.Dispatcher!;
        var log = new List<int>();
        Assert.IsTrue(dispatcher.InvokeAsync(() => log.Add(1)).IsCompletedSuccessfully);
        var (done, failed, canceled, late) = (Task.CompletedTask, Task.CompletedTask, Task.CompletedTask, Task.CompletedTask);
        TestLoop.OnOtherThread(() =>
        {
            done = dispatcher.InvokeAsync(() => log.Add(2));
            failed = dispatcher.InvokeAsync(ThrowFormat);
            canceled = dispatcher.InvokeAsync(ThrowCanceled);
        });
        Assert.IsFalse(done.IsCompleted);
        loop.Turn();
        Assert.IsTrue(done.IsCompletedSuccessfully);
        Assert.IsInstanceOfType<FormatException>(failed.Exception?.InnerException);
        Assert.IsTrue(canceled.IsCanceled);
        TestLoop.OnOtherThread(() => late = dispatcher.InvokeAsync(() => log.Add(3)));
        loop.Stop();
        Assert.IsTrue(late.IsCanceled);
        Assert.AreEqual("1 2", string.Join(' ', log));

        static void ThrowFormat() => throw new FormatException();
        static void ThrowCanceled() => throw new OperationCanceledException();
    }

    [TestMethod]
    public void SynchronizationContext_IsTheOneOfBefore_AfterTheStop()
    {
        var before = new SynchronizationContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(before);
        try
        {
            TestLoop.Run(loop =>
            {
                var context = SynchronizationContext.Current!;
                Assert.AreNotSame(before, context);
                var log = new List<int>();
                context.Send(state => log.Add((int)state!), 1);
                var worker = new Thread(() =>
                {
                    context.Send(state => log.Add((int)state!), 2);
                    Assert.ThrowsExactly<FormatException>(() => context.Send(static _ => throw new FormatException(), null));
                    context.Post(state => log.Add((int)state!), 3);
                });
                worker.Start();
                loop.TurnUntil(() => log.Count == 3);
                Assert.AreEqual("1 2 3", string.Join(' ', log));
            });
            Assert.AreSame(before, SynchronizationContext.Current);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [TestMethod]
    public void Start_RefusesASecondHost_AndASecondThread() => TestLoop.Run(static loop =>
    {
        Assert.ThrowsExactly<InvalidOperationException>(loop.Start);
        Assert.ThrowsExactly<InvalidOperationException>(new TestLoop().Start);
        TestLoop.OnOtherThread(() =>
        {
            Assert.ThrowsExactly<InvalidOperationException>(loop.Start);
            Assert.ThrowsExactly<InvalidOperationException>(loop.Stop);
            Assert.ThrowsExactly<InvalidOperationException>(() => loop.Turn());

            // Another app can run on another thread.
            TestLoop.Run(other => Assert.AreNotSame(loop.Dispatcher, other.Dispatcher));
        });
        Assert.IsTrue(loop.Dispatcher!.IsRunning);
    });

    [TestMethod]
    public void Start_ShowsTheDispatcher_WhenItRuns()
    {
        var loop = new TestLoop();
        var isDone = false;
        var early = 0;
        var other = new Thread(() =>
        {
            while (!Volatile.Read(ref isDone))
            {
                // Each run has another dispatcher, and a stop hides it before it ends. So one that is still there has to run.
                if (loop.Dispatcher is { IsRunning: false } dispatcher && ReferenceEquals(loop.Dispatcher, dispatcher))
                {
                    early++;
                }
            }
        });
        other.Start();
        for (var i = 0; i < 100_000; i++)
        {
            loop.Start();
            loop.Stop();
        }

        Volatile.Write(ref isDone, true);
        other.Join();
        Assert.AreEqual(0, early);
    }

    [TestMethod]
    public void Stop_WithoutAStart_DoesNothing()
    {
        var loop = new TestLoop();
        loop.Stop();
        Assert.ThrowsExactly<InvalidOperationException>(() => loop.Turn());
    }

    [TestMethod]
    public void PostContext_ComesWithTheAction()
    {
        var loop = new LoopWithContext();
        loop.Caller = "A";
        loop.Post(static () => { });
        loop.Caller = "B";
        loop.Post(static _ => { }, 1);
        loop.Caller = null;
        loop.Post(static () => { });
        loop.Start();
        loop.Turn();
        loop.Stop();
        Assert.AreEqual("A,B,", string.Join(',', loop.Contexts));
    }

    private sealed class LoopWithContext : TestLoop
    {
        public string? Caller { get; set; }

        public List<object?> Contexts { get; } = [];

        protected override object? GetPostContext() => Caller;

        protected override void Run(PostedAction action)
        {
            Contexts.Add(action.Context);
            base.Run(action);
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class AllocationTests
{
    [TestMethod]
    public void ReadsWritesAndRuns_AllocateNothing()
    {
        var (service, state, flag) = (new Service(), new State<int>(1), new State<bool>(false));
        var list = new BindableList<int>(Enumerable.Range(0, 20));
        var twice = new Computed<double>(() => service.Limit * 2);
        var total = new Computed<double>(() => twice.Value + state.Value);
        var position = 0L;
        var sum = 0.0;
        var run = new TestRunWithoutLog(() =>
        {
            // The order of the reads changes too.
            sum = flag.Value ? state.Value + service.Memory + total.Value : total.Value + service.Memory + state.Value;
            foreach (var item in list)
            {
                sum += item;
            }

            if (list.TryGetChanges(ref position, out var changes))
            {
                sum += changes.Length;
            }
        });
        AssertAllocatesNothing(i =>
        {
            service.Limit = i;
            service.Memory = i;
            state.Value = i;
            flag.Value = i % 3 == 0;
            list[i % 20] = i;
            list.Move(0, 5);
            list.RemoveAt(3);
            list.Add(i);
            run.Update();
            _ = total.Peek() + service.Bind.Limit.GetValue();
            service.Bind.Limit.SetValue(i + 1);
        });
        Assert.IsGreaterThan(0, sum);
    }

    [TestMethod]
    public void BoundAndCorrectedValues_AllocateNothing()
    {
        var (service, slider) = (new Service(), new Slider());
        slider.Bind.Value.BindTo(service.Bind.Limit);
        var run = new TestRunWithoutLog(() => _ = slider.Value);

        // Invalid at its end, because it has written what it has read.
        var corrected = new State<int>(0) { IsCorrected = true };
        var correcting = new TestRunWithoutLog(() => corrected.Value = corrected.Value / 2 * 2);
        AssertAllocatesNothing(i =>
        {
            corrected.Value = i;
            correcting.Update();
            correcting.Update();
            service.Limit = i;
            run.Update();
            slider.Value = i + 0.5;
            run.Update();
        });
    }

    [TestMethod]
    public void WritesWithAListener_AllocateNothing()
    {
        var (service, state) = (new Service(), new State<int>(1));
        var twice = new Computed<double>(() => service.Limit * 2);
        var run = new TestRunWithoutLog(() => _ = twice.Value + state.Value);
        var listener = new CountingListener();
        listener.Start();
        try
        {
            AssertAllocatesNothing(i =>
            {
                service.Limit = i;
                state.Value = i;
                run.Update();
            });
        }
        finally
        {
            listener.Stop();
        }

        Assert.IsGreaterThan(0, listener.Writes);
        Assert.IsGreaterThan(0, listener.Wakes);
    }

    [TestMethod]
    public void RunsThatComeAndGo_LeaveNothing()
    {
        // Two runs that read the same value need a list, which stays as long as one of them does.
        var state = new State<int>(0);
        var (first, second) = (new TestRunWithoutLog(() => _ = state.Value), new TestRunWithoutLog(() => _ = state.Value % 2 == 0 ? state.Value : 0));
        AssertAllocatesNothing(i =>
        {
            state.Value = i;
            first.Update();
            second.Update();
        });
    }

    [TestMethod]
    public void QueueAndDispatcher_AllocateNothing() => TestLoop.Run(static loop =>
    {
        var requests = 0;
        var queue = new RunQueue(() => requests++);
        var (state, live) = (new State<int>(0), new LiveState<int>(0));
        var shown = 0;
        queue.Add(() => shown = state.Value, order: 1);
        queue.Add(() => shown += live.Value, order: 2);
        AssertAllocatesNothing(i =>
        {
            loop.Post(static state => state.Value++, state);
            loop.Dispatcher!.Post(static state => state.Value++, state);
            live.Set(i);
            loop.Turn();
            queue.Flush();
        });
        Assert.IsGreaterThan(0, requests);
        Assert.IsGreaterThan(0, shown);
    });

    [TestMethod]
    public void ReportedLoop_IsTheOnlyOneThatAllocates()
    {
        var queue = new RunQueue();
        var (input, output) = (new State<int>(0), new State<int>(0));
        queue.Add(() => _ = output.Value);
        queue.Add(() => output.Value = input.Value, order: 1);
        AssertAllocatesNothing(i =>
        {
            input.Value = i;
            queue.Flush();
        });
    }

    [TestMethod]
    public void Follower_AndCanWrite_AllocateNothing() => TestLoop.Run(static loop =>
    {
        var dispatcher = loop.Dispatcher!;
        var (state, service, slider) = (new State<int>(0), new Service { Limit = 1 }, new Slider { Value = 1 });
        slider.Bind.Value.BindTo(service.Bind.Limit);
        var (sum, calls) = (0.0, 0);

        using var fromFunc = dispatcher.Follow(() => state.Value, value =>
        {
            sum += value;
            calls++;
        });
        using var fromBinding = dispatcher.Follow(service.Bind.Limit, value => sum += value);
        using var fromSource = dispatcher.Follow((Source<double>)slider.Bind.Value, value => sum += value);

        var queue = new RunQueue();
        using var queued = queue.Follow(() => state.Value, value => sum += value);

        loop.Turn();
        queue.Flush();

        AssertAllocatesNothing(i =>
        {
            state.Value = i;
            service.Limit = i;
            loop.Turn();
            queue.Flush();
            if (slider.Bind.Value.CanWrite && ((Binding)slider.Bind.Value).CanWrite)
            {
                slider.Bind.Value.TrySetValue(i + 0.5);
            }
        });

        // The first value, and each change after it. A follower that has stopped would allocate nothing either.
        Assert.AreEqual(state.Peek() + 1, calls);
        Assert.IsGreaterThan(0, sum);
    });

    private static void AssertAllocatesNothing(Action<int> action)
    {
        for (var i = 1; i < 200; i++)
        {
            action(i);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 200; i < 1_200; i++)
        {
            action(i);
        }

        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private sealed class TestRunWithoutLog(Action action) : Run
    {
        protected override void Execute() => action();
    }

    private sealed class CountingListener : ChangeListener
    {
        public int Writes { get; private set; }

        public int Wakes { get; private set; }

        protected override void OnWritten(Binding value, Run? writer) => Writes += value.IsEmpty ? 0 : 1;

        protected override void OnWoken(Run run, in RunInvalidation reason) => Wakes += reason.Source.IsEmpty ? 0 : 1;
    }
}

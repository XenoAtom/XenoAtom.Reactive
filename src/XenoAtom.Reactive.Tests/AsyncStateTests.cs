// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class AsyncStateTests
{
    [TestMethod]
    public void Value_LoadsAtTheFirstRead_AndWakesTheRun() => TestLoop.Run(static loop =>
    {
        var source = new TaskCompletionSource<string>();
        var loads = 0;
        var other = new State<int>(1);
        var log = new AsyncState<string>(token =>
        {
            loads++;
            Assert.IsNull(Run.Current);
            _ = other.Value;
            return source.Task;
        });
        var shown = new List<string>();
        var run = new TestRun(() => shown.Add(Describe(log.Value)));
        Assert.AreEqual(0, loads);
        run.Update();
        Assert.AreEqual(1, loads);
        TestLoop.OnOtherThread(() => source.SetResult("text"));
        loop.TurnUntil(() => run.IsInvalid);
        run.Update();
        Assert.AreEqual("loading, text", string.Join(", ", shown));

        // The run does not depend on what the loader has read, and another read loads nothing.
        other.Value++;
        Assert.IsFalse(run.IsInvalid);
        _ = log.Peek();
        Assert.AreEqual(1, loads);
        Assert.AreEqual("text", log.ToString());
    });

    [TestMethod]
    public void Value_ThatIsThereAtOnce_IsNeverLoading()
    {
        var count = 0;
        var log = new AsyncState<string>(_ => Task.FromResult($"{++count}"));
        var shown = new List<string>();
        var run = new TestRun(() => shown.Add(Describe(log.Value)));
        run.Update();
        Assert.IsFalse(run.IsInvalid);
        log.Reload();
        run.Update();
        Assert.AreEqual("1, 2", string.Join(", ", shown));
    }

    [TestMethod]
    public void Reload_LeavesTheTokenOfTheLastLoadUsable()
    {
        // Reload cancels the last load. When this one ended at the same time on another thread and disposed its source, Reload would throw.
        var log = Create(out var loads);
        _ = log.Value;
        log.Reload();
        loads[0].Source.SetResult("old");
        Assert.IsTrue(loads[0].Token.IsCancellationRequested);
        Assert.IsNotNull(loads[0].Token.WaitHandle);
        loads[1].Source.SetResult("new");
        Assert.AreEqual("new", Describe(log.Value));
    }

    [TestMethod]
    public void Exception_IsAValue() => TestLoop.Run(static loop =>
    {
        var thrown = new AsyncState<string>(static _ => throw new FormatException("a"));
        Assert.AreEqual("error a", Describe(thrown.Value));
        Assert.IsNotNull(thrown.Value.Error);
        var nothing = new AsyncState<string>(static _ => null!);
        Assert.AreEqual("error The loader has returned no task.", Describe(nothing.Value));
        var canceled = new AsyncState<string>(static _ => Task.FromCanceled<string>(new CancellationToken(true)));
        Assert.IsInstanceOfType<TaskCanceledException>(canceled.Value.Error);
        var later = new AsyncState<string>(static async _ =>
        {
            await Task.Yield();
            throw new FormatException("b");
        });
        var run = new TestRun(() => _ = later.Value);
        run.Update();
        loop.TurnUntil(() => run.IsInvalid);
        Assert.AreEqual("error b", Describe(later.Value));
    });

    [TestMethod]
    public void Reload_CancelsTheLastLoad_AndIgnoresItsResult() => TestLoop.Run(static loop =>
    {
        var log = Create(out var loads);
        var run = new TestRun(() => _ = log.Value);
        run.Update();
        log.Reload();
        Assert.IsTrue(loads[0].Token.IsCancellationRequested);
        Assert.IsFalse(loads[1].Token.IsCancellationRequested);
        TestLoop.OnOtherThread(() => loads[1].Source.SetResult("second"));
        TestLoop.OnOtherThread(() => loads[0].Source.SetResult("first"));
        loop.TurnUntil(() => run.IsInvalid);
        loop.Turn();
        Assert.AreEqual("second", Describe(log.Value));
        Assert.IsFalse(log.IsLoading);
    });

    [TestMethod]
    public void Reload_KeepsTheValue_UntilTheNextOneIsThere() => TestLoop.Run(static loop =>
    {
        var log = Create(out var loads);
        var values = new List<string>();
        var value = new TestRun(() => values.Add(Describe(log.Value)));
        var states = new List<bool>();
        var isLoading = new TestRun(() => states.Add(log.IsLoading));
        Update();
        End(0, static source => source.SetResult("first"));

        // Only what shows that it loads runs again when a load starts.
        log.Reload();
        Assert.IsFalse(value.IsInvalid);
        Assert.IsTrue(isLoading.IsInvalid);
        Update();
        End(1, static source => source.SetException(new FormatException("a")));

        // An exception stays too, also when a load replaces another one.
        log.Reload();
        Update();
        log.Reload();
        Assert.IsFalse(value.IsInvalid);
        Assert.IsFalse(isLoading.IsInvalid);
        End(3, static source => source.SetResult("last"));

        Assert.AreEqual("loading, first, error a, last", string.Join(", ", values));
        CollectionAssert.AreEqual(new[] { true, false, true, false, true, false }, states);

        void Update()
        {
            value.Update();
            isLoading.Update();
        }

        void End(int load, Action<TaskCompletionSource<string>> end)
        {
            TestLoop.OnOtherThread(() => end(loads[load].Source));
            loop.Turn();
            Assert.IsTrue(value.IsInvalid);
            Assert.IsTrue(isLoading.IsInvalid);
            Update();
        }
    });

    [TestMethod]
    public void Reload_WithAnEqualResult_WakesOnlyWhatShowsTheLoad() => TestLoop.Run(static loop =>
    {
        var log = Create(out var loads);
        _ = log.Value;
        TestLoop.OnOtherThread(() => loads[0].Source.SetResult("same"));
        loop.Turn();
        var value = new TestRun(() => _ = log.Value);
        value.Update();
        log.Reload();
        TestLoop.OnOtherThread(() => loads[1].Source.SetResult("same"));
        loop.Turn();
        Assert.IsFalse(value.IsInvalid);
        Assert.IsFalse(log.IsLoading);

        // The same when the result is there at once.
        var text = new AsyncState<string>(static _ => Task.FromResult("same"));
        var run = new TestRun(() => _ = $"{text.Value} {text.IsLoading}");
        run.Update();
        text.Reload();
        Assert.IsFalse(run.IsInvalid);
    });

    [TestMethod]
    public void Reload_BeforeTheLastResultIsShown_IsLoading()
    {
        // Without a loop, a result waits for the next read.
        var log = Create(out var loads);
        Assert.IsTrue(log.IsLoading);
        loads[0].Source.SetResult("first");
        log.Reload();
        Assert.IsTrue(log.IsLoading);
        Assert.AreEqual("first", Describe(log.Value));

        // With a loop, it waits for the next turn.
        TestLoop.Run(static loop =>
        {
            var log = Create(out var loads);
            var run = new TestRun(() => _ = $"{log.Value} {log.IsLoading}");
            run.Update();
            TestLoop.OnOtherThread(() => loads[0].Source.SetResult("first"));
            log.Reload();
            loop.Turn();
            Assert.IsTrue(log.IsLoading);
            Assert.AreEqual("first", Describe(log.Value));
            run.Update();
            TestLoop.OnOtherThread(() => loads[1].Source.SetResult("second"));
            loop.Turn();
            Assert.IsTrue(run.IsInvalid);
            Assert.IsFalse(log.IsLoading);
            Assert.AreEqual("second", Describe(log.Value));
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Value_AndIsLoading_ChangeTogether(bool readsIsLoading) => TestLoop.Run(loop =>
    {
        // A run reads one of them only. The other one must not be ahead of it.
        var log = Create(out var loads);
        var run = new TestRun(() => _ = readsIsLoading ? log.IsLoading : log.Value.IsLoading);
        run.Update();
        TestLoop.OnOtherThread(() => loads[0].Source.SetResult("first"));
        Assert.AreEqual(("loading", true), (Describe(log.Value), log.IsLoading));
        loop.Turn();
        Assert.AreEqual(("first", false), (Describe(log.Value), log.IsLoading));

        loop.Turn();
        log.Reload();
        run.Update();
        TestLoop.OnOtherThread(() => loads[1].Source.SetResult("second"));
        Assert.IsTrue(log.IsLoading);
        loop.Turn();
        Assert.AreEqual(("second", false), (Describe(log.Value), log.IsLoading));

        // Both belong to the thread of the run.
        TestLoop.OnOtherThread(() =>
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = log.Value);
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = log.IsLoading);
            Assert.ThrowsExactly<InvalidOperationException>(log.Reload);
            Assert.ThrowsExactly<InvalidOperationException>(log.Dispose);
        });
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Value_AndIsLoading_BelongToTheDispatcher_ForARunOfBefore(bool readsIsLoading)
    {
        // The run does not read again after the start. It only compares the one value that it has read.
        var log = Create(out var loads);
        var run = new TestRun(() => _ = readsIsLoading ? log.IsLoading : log.Value.IsLoading);
        run.Update();
        TestLoop.Run(loop =>
        {
            Assert.IsFalse(run.Update());
            TestLoop.OnOtherThread(() => loads[0].Source.SetResult("first"));
            Assert.AreEqual(("loading", true), (Describe(log.Value), log.IsLoading));
            TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(log.Dispose));
            loop.Turn();
            Assert.IsTrue(run.IsInvalid);
            Assert.AreEqual(("first", false), (Describe(log.Value), log.IsLoading));
        });
    }

    [TestMethod]
    public void Value_AndIsLoading_ChangeInTheSameTurn() => TestLoop.Run(static loop =>
    {
        // The loop turns as soon as it is woken, while the thread of the loader has not come back yet.
        var log = Create(out var loads);
        var run = new TestRun(() => _ = $"{log.Value} {log.IsLoading}");
        run.Update();
        using var woken = new AutoResetEvent(false);
        using var turned = new AutoResetEvent(false);
        loop.WhenWoken = () =>
        {
            woken.Set();
            turned.WaitOne(30_000);
        };
        var worker = new Thread(() => loads[0].Source.SetResult("first"));
        worker.Start();
        Assert.IsTrue(woken.WaitOne(30_000));
        loop.WhenWoken = null;
        loop.Turn();
        var shown = (Describe(log.Value), log.IsLoading);
        turned.Set();
        worker.Join();
        Assert.AreEqual(("first", false), shown);
    });

    [TestMethod]
    public void Value_AndIsLoading_ChangeTogether_AfterAWakeThatHasFailed() => TestLoop.Run(static loop =>
    {
        var log = Create(out var loads);
        var run = new TestRun(() => _ = $"{log.Value} {log.IsLoading}");
        run.Update();
        loop.FailsToWake = true;
        TestLoop.OnOtherThread(() => loads[0].Source.SetResult("first"));
        loop.FailsToWake = false;
        loop.Turn();
        Assert.IsTrue(run.IsInvalid);
        Assert.AreEqual(("first", false), (Describe(log.Value), log.IsLoading));
    });

    [TestMethod]
    public void Value_AndIsLoading_ChangeTogether_AfterAPostContextThatHasFailed() => TestLoop.Run(static loop =>
    {
        var log = Create(out var loads);
        var run = new TestRun(() => _ = $"{log.Value} {log.IsLoading}");
        run.Update();
        loop.FailsContext = true;
        TestLoop.OnOtherThread(() => loads[0].Source.SetResult("first"));
        loop.FailsContext = false;

        // Nobody posts the result again, so the loop has to be awake for it.
        Assert.AreEqual(1, loop.Wakes);
        loop.Turn();
        Assert.IsTrue(run.IsInvalid);
        Assert.AreEqual(("first", false), (Describe(log.Value), log.IsLoading));
    });

    [TestMethod]
    public void Reload_GoesOn_WhenAHookThrows()
    {
        var log = Create(out var loads);
        var isThrowing = false;
        var run = new TestRun(() => _ = $"{log.Value} {log.IsLoading}")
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
        loads[0].Source.SetResult("first");
        Assert.AreEqual("first", Describe(log.Value));
        run.Update();
        isThrowing = true;
        Assert.ThrowsExactly<FormatException>(log.Reload);
        loads[1].Source.SetResult("second");
        Assert.AreEqual(("second", false), (Describe(log.Value), log.IsLoading));

        // The same when the result is there at once.
        var number = 0;
        var numbers = new AsyncState<int>(_ => Task.FromResult(++number));
        var other = new TestRun(() => _ = numbers.Value) { WhenInvalidated = static () => throw new FormatException() };
        other.Update();
        Assert.ThrowsExactly<FormatException>(numbers.Reload);
        Assert.AreEqual((true, 2, false), (numbers.Value.TryGetValue(out var value), value, numbers.IsLoading));
    }

    [TestMethod]
    public void Cancel_CanDisposeOrReload_OrThrow()
    {
        // The code that is told about the end of a load runs in the middle of Reload and of Dispose.
        var loads = 0;
        AsyncState<int>? state = null;
        Create(() => state!.Dispose(), canceled: 1).Reload();
        Assert.AreEqual((1, false), (loads, state!.IsLoading));

        Create(() => state.Reload(), canceled: 1).Reload();
        Assert.AreEqual((2, true), (loads, state.IsLoading));

        Create(static () => throw new FormatException(), canceled: 2);
        Assert.ThrowsExactly<AggregateException>(state.Reload);
        Assert.AreEqual((2, true), (loads, state.IsLoading));
        Assert.ThrowsExactly<AggregateException>(state.Dispose);
        Assert.IsFalse(state.IsLoading);

        AsyncState<int> Create(Action whenCanceled, int canceled)
        {
            loads = 0;
            state = new AsyncState<int>(token =>
            {
                if (++loads <= canceled)
                {
                    token.Register(whenCanceled);
                }

                return new TaskCompletionSource<int>().Task;
            });
            _ = state.Value;
            return state;
        }
    }

    [TestMethod]
    public void IsLoading_StartsTheLoad()
    {
        var log = Create(out var loads);
        Assert.IsEmpty(loads);
        Assert.IsTrue(log.IsLoading);
        Assert.HasCount(1, loads);
        _ = log.Value;
        Assert.HasCount(1, loads);

        // A result that is there at once.
        Assert.IsFalse(new AsyncState<int>(static _ => Task.FromResult(1)).IsLoading);
        Assert.IsFalse(new AsyncState<int>(static _ => throw new FormatException()).IsLoading);
    }

    [TestMethod]
    public void Dispose_EndsTheLoad_AndKeepsTheValue() => TestLoop.Run(static loop =>
    {
        var log = Create(out var loads);
        var isLoading = new TestRun(() => _ = log.IsLoading);
        isLoading.Update();
        TestLoop.OnOtherThread(() => loads[0].Source.SetResult("first"));
        loop.Turn();
        log.Reload();
        isLoading.Update();
        Assert.IsTrue(log.IsLoading);
        log.Dispose();
        Assert.IsTrue(loads[1].Token.IsCancellationRequested);
        loop.Turn();
        Assert.IsTrue(isLoading.IsInvalid);
        Assert.IsFalse(log.IsLoading);
        TestLoop.OnOtherThread(() => loads[1].Source.SetResult("second"));
        loop.Turn();
        Assert.AreEqual("first", Describe(log.Value));
        Assert.ThrowsExactly<ObjectDisposedException>(log.Reload);

        // Nothing loads after it, so nothing is loading.
        var unused = Create(out var none);
        unused.Dispose();
        Assert.IsFalse(unused.IsLoading);
        Assert.AreEqual("loading", Describe(unused.Value));
        Assert.IsEmpty(none);
    });

    [TestMethod]
    public void Loader_CanStopItself()
    {
        AsyncState<int>? value = null;
        value = new AsyncState<int>(_ =>
        {
            value!.Dispose();
            return Task.FromResult(1);
        });
        Assert.IsTrue(value.Value.IsLoading);
        Assert.IsFalse(value.IsLoading);

        var count = 0;
        AsyncState<int>? again = null;
        again = new AsyncState<int>(_ =>
        {
            var load = ++count;
            if (load == 1)
            {
                again!.Reload();
            }

            return Task.FromResult(load);
        });
        Assert.IsTrue(again.Value.TryGetValue(out var result));
        Assert.AreEqual(2, result);
        Assert.IsFalse(again.IsLoading);
    }

    [TestMethod]
    public void Reload_FollowsTheWriteRules()
    {
        var value = new AsyncState<int>(static _ => Task.FromResult(1));
        Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() =>
        {
            _ = value.Value;
            value.Reload();
        }).Update());
        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() =>
        {
            _ = value.IsLoading;
            value.Reload();
        }).Update());
        Assert.StartsWith("AsyncState<Int32>.IsLoading is written in TestRun", exception.Message);
        Assert.ThrowsExactly<InvalidOperationException>(() => new Computed<int>(() =>
        {
            value.Reload();
            return 1;
        }).Value);

        // The first read of a computed value can start the load.
        var fresh = new AsyncState<int>(static _ => Task.FromResult(5));
        Assert.AreEqual(5, new Computed<int>(() => fresh.Value.TryGetValue(out var number) ? number : 0).Value);
    }

    [TestMethod]
    public void AsyncValue_NeedsTheObjectOfItsCase()
    {
        Assert.ThrowsExactly<ArgumentNullException>(static () => new AsyncValue<int>((Loading)null!));
        Assert.ThrowsExactly<ArgumentNullException>(static () => new AsyncValue<int>((Exception)null!));
    }

    [TestMethod]
    public void AsyncValue_KnowsItsCases()
    {
        AsyncValue<int> loading = Loading.Instance;
        AsyncValue<int> number = 5;
        AsyncValue<int> error = new FormatException();
        Assert.IsTrue(loading.IsLoading);
        Assert.IsFalse(loading.TryGetValue(out _));
        Assert.IsTrue(number.TryGetValue(out var value));
        Assert.AreEqual(5, value);
        Assert.IsNull(number.Error);
        Assert.IsNotNull(error.Error);
        Assert.IsTrue(number.Equals((AsyncValue<int>)5));
        Assert.AreNotEqual(number, loading);
        Assert.AreEqual(number.GetHashCode(), ((AsyncValue<int>)5).GetHashCode());

        // An exception can be the value itself.
        AsyncValue<FormatException> exception = new FormatException();
        Assert.IsNull(exception.Error);
        Assert.IsTrue(exception.TryGetValue(out _));

        // A type that an exception or Loading has too.
        Assert.IsTrue(new AsyncState<object>(static _ => throw new FormatException()).Value.Error is FormatException);
        Assert.IsFalse(new AsyncState<object>(static _ => throw new FormatException()).Value.TryGetValue(out _));
        var wait = new AsyncState<object>(static _ => new TaskCompletionSource<object>().Task).Value;
        Assert.IsTrue(wait.IsLoading);
        Assert.IsFalse(wait.TryGetValue(out _));
        var returned = new AsyncState<object>(static _ => Task.FromResult<object>(new FormatException())).Value;
        Assert.IsNull(returned.Error);
        Assert.IsTrue(returned.TryGetValue(out _));
        Assert.AreNotEqual(new AsyncValue<object>(Loading.Instance), new AsyncValue<object>((object)Loading.Instance));

        // Nothing is a result too.
        var nothing = new AsyncState<string?>(static _ => Task.FromResult<string?>(null)).Value;
        Assert.IsTrue(nothing.TryGetValue(out var text));
        Assert.IsNull(text);
        Assert.AreEqual("Loading", Loading.Instance.ToString());

        // default(AsyncValue<T>) is Loading, never an invalid fourth state.
        AsyncValue<string> defaultString = default;
        Assert.IsTrue(defaultString.IsLoading);
        Assert.AreSame(Loading.Instance, defaultString.Value);
        Assert.IsNull(defaultString.Error);
        Assert.IsFalse(defaultString.TryGetValue(out _));
        Assert.AreEqual("loading", Describe(defaultString));
        Assert.IsTrue(defaultString == new AsyncValue<string>(Loading.Instance));
        Assert.IsFalse(defaultString != new AsyncValue<string>(Loading.Instance));
        Assert.AreEqual(defaultString.GetHashCode(), new AsyncValue<string>(Loading.Instance).GetHashCode());
        Assert.IsTrue(number == (AsyncValue<int>)5);
        Assert.IsTrue(number != loading);
    }

    /// <summary>Creates a value whose loads the test ends itself.</summary>
    private static AsyncState<string> Create(out List<(TaskCompletionSource<string> Source, CancellationToken Token)> loads)
    {
        var list = loads = [];
        return new AsyncState<string>(token =>
        {
            list.Add((new TaskCompletionSource<string>(), token));
            return list[^1].Source.Task;
        });
    }

    private static string Describe(AsyncValue<string> value) => value switch
    {
        Loading => "loading",
        Exception error => $"error {error.Message}",
        string text => text,
    };
}

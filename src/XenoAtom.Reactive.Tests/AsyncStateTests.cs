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
        var loads = new List<(TaskCompletionSource<string> Source, CancellationToken Token)>();
        var log = new AsyncState<string>(token =>
        {
            loads.Add((new TaskCompletionSource<string>(), token));
            return loads[^1].Source.Task;
        });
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
        var loads = new List<(TaskCompletionSource<string> Source, CancellationToken Token)>();
        var log = new AsyncState<string>(token =>
        {
            loads.Add((new TaskCompletionSource<string>(), token));
            return loads[^1].Source.Task;
        });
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

        // It is loading again.
        run.Update();
        log.Reload();
        Assert.IsTrue(run.IsInvalid);
        Assert.IsTrue(log.Value.IsLoading);
        log.Dispose();
        Assert.IsTrue(loads[2].Token.IsCancellationRequested);
        TestLoop.OnOtherThread(() => loads[2].Source.SetResult("third"));
        loop.Turn();
        Assert.IsTrue(log.Value.IsLoading);
        Assert.ThrowsExactly<ObjectDisposedException>(log.Reload);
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
        Assert.AreEqual("Loading", Loading.Instance.ToString());
    }

    private static string Describe(AsyncValue<string> value) => value switch
    {
        Loading => "loading",
        Exception error => $"error {error.Message}",
        string text => text,
    };
}

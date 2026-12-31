// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using BenchmarkDotNet.Attributes;
using XenoAtom.Reactive;

/// <summary>The way of an action through the queue of a loop. Each number is for one action.</summary>
public class DispatcherBenchmarks
{
    private const int Count = 1_000;

    private readonly Loop _loop = new();
    private readonly Loop _followLoop = new();
    private readonly LiveState<int> _live = new(0);
    private readonly State<int> _followed = new(0);
    private IDisposable? _follower;
    private int _value;
    private int _seen;

    [GlobalSetup(Target = nameof(FollowChange))]
    public void SetupFollow()
    {
        _followLoop.StartLoop();
        _follower = _followLoop.Dispatcher!.Follow(() => _followed.Value, value => _seen = value);
        _followLoop.RunTurn();
    }

    [GlobalCleanup(Target = nameof(FollowChange))]
    public void CleanupFollow()
    {
        _follower?.Dispose();
        _follower = null;
        _followLoop.StopLoop();
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void PostAndRun()
    {
        for (var i = 0; i < Count; i++)
        {
            _loop.Post(static benchmark => benchmark._value++, this);
        }

        _loop.Turn();
    }

    [Benchmark]
    public void SetLiveState() => _live.Set(++_value);

    [Benchmark(OperationsPerInvoke = Count)]
    public int FollowChange()
    {
        for (var i = 0; i < Count; i++)
        {
            _followed.Value = ++_value;
            _followLoop.RunTurn();
        }

        return _seen;
    }

    private sealed class Loop : DispatcherHost
    {
        public void StartLoop() => Start();

        public void StopLoop() => Stop();

        public void RunTurn() => RunPosted();

        public void Turn()
        {
            Start();
            RunPosted();
            Stop();
        }

        protected override void Wake()
        {
        }
    }
}

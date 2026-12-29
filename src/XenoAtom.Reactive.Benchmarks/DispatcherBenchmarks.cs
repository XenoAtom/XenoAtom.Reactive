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
    private readonly LiveState<int> _live = new(0);
    private int _value;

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

    private sealed class Loop : DispatcherHost
    {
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

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using BenchmarkDotNet.Attributes;
using XenoAtom.Reactive;

/// <summary>Computed values between a state and a run.</summary>
public class ComputedBenchmarks
{
    private readonly State<int> _input = new(0);
    private readonly FunctionRun _sameResult;
    private readonly FunctionRun _otherResult;
    private readonly Computed<int> _notRead;
    private int _value;

    public ComputedBenchmarks()
    {
        var isPositive = new Computed<bool>(() => _input.Value > 0);
        _sameResult = new FunctionRun(() => isPositive.Value ? 1 : 0);

        var sum = new Computed<int>(() => _input.Value);
        for (var i = 0; i < 9; i++)
        {
            var before = sum;
            sum = new Computed<int>(() => before.Value + 1);
        }

        _otherResult = new FunctionRun(() => sum.Value);
        _notRead = new Computed<int>(() => _input.Value * 2);
        _input.Value = ++_value;
        _sameResult.Update();
        _otherResult.Update();
    }

    /// <summary>The result is equal, so the run does not run.</summary>
    [Benchmark]
    public bool EqualResult()
    {
        _input.Value = ++_value;
        return _sameResult.Update();
    }

    /// <summary>A change goes through ten computed values.</summary>
    [Benchmark]
    public bool ChainOfTen()
    {
        _input.Value = ++_value;
        return _otherResult.Update();
    }

    /// <summary>A computed value that no run reads looks at its input each time.</summary>
    [Benchmark]
    public int ReadOutsideOfRuns() => _notRead.Value;
}

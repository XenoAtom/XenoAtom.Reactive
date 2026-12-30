// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using BenchmarkDotNet.Attributes;
using XenoAtom.Reactive;

/// <summary>Single reads and writes. Each number is for one of them.</summary>
public class ValueBenchmarks
{
    private const int Count = 1_000;

    private readonly State<int>[] _states = [.. Enumerable.Range(0, Count).Select(static i => new State<int>(i))];
    private readonly State<int>[] _readStates = [.. Enumerable.Range(0, Count).Select(static i => new State<int>(i))];
    private readonly Element[] _elements = [.. Enumerable.Range(0, Count).Select(static _ => new Element(new Theme(), null))];
    private readonly Element[] _readElements = [.. Enumerable.Range(0, Count).Select(static _ => new Element(new Theme(), null))];
    private readonly Element[] _writtenElements = [.. Enumerable.Range(0, Count).Select(static _ => new Element(new Theme(), null))];
    private readonly FunctionRun[] _stateRuns;
    private readonly FunctionRun[] _elementRuns;
    private readonly FunctionRun _readsStates;
    private readonly FunctionRun _readsProperties;
    private readonly FunctionRun _readsNothing;
    private int _value;

    public ValueBenchmarks()
    {
        _stateRuns = [.. _readStates.Select(static state => new FunctionRun(() => state.Value))];
        _elementRuns = [.. _writtenElements.Select(static element => new FunctionRun(() => element.Width))];
        _readsStates = new FunctionRun(() => ReadStates(_states));
        _readsProperties = new FunctionRun(() => ReadProperties(_readElements));
        _readsNothing = new FunctionRun(static () => 0);
        Array.ForEach(_stateRuns, static run => run.Update());
        Array.ForEach(_elementRuns, static run => run.Update());
        _readsProperties.Update();
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int ReadState() => ReadStates(_states);

    [Benchmark(OperationsPerInvoke = Count)]
    public int ReadProperty() => ReadProperties(_elements);

    [Benchmark(OperationsPerInvoke = Count)]
    public int ReadStateInARun() => RunAgain(_readsStates);

    [Benchmark(OperationsPerInvoke = Count)]
    public int ReadPropertyInARun() => RunAgain(_readsProperties);

    [Benchmark]
    public int RunWithoutReads() => RunAgain(_readsNothing);

    [Benchmark(OperationsPerInvoke = Count)]
    public void WriteStateThatNobodyReads()
    {
        var value = ++_value;
        foreach (var state in _states)
        {
            state.Value = value;
        }
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void WritePropertyThatNobodyReads()
    {
        var value = ++_value;
        foreach (var element in _elements)
        {
            element.Width = value;
        }
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void WriteStateWithAReader_AndUpdateIt()
    {
        var value = ++_value;
        for (var i = 0; i < Count; i++)
        {
            _readStates[i].Value = value;
            _stateRuns[i].Update();
        }
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void WritePropertyWithAReader_AndUpdateIt()
    {
        var value = ++_value;
        for (var i = 0; i < Count; i++)
        {
            _writtenElements[i].Width = value;
            _elementRuns[i].Update();
        }
    }

    private static int ReadStates(State<int>[] states)
    {
        var sum = 0;
        foreach (var state in states)
        {
            sum += state.Value;
        }

        return sum;
    }

    private static int ReadProperties(Element[] elements)
    {
        var sum = 0;
        foreach (var element in elements)
        {
            sum += element.Width;
        }

        return sum;
    }

    private static int RunAgain(FunctionRun run)
    {
        run.Invalidate();
        run.Update();
        return run.Result;
    }
}

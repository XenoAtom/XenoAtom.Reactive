// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using BenchmarkDotNet.Attributes;
using XenoAtom.Reactive;

/// <summary>A bindable list, and the same work with a <see cref="List{T}"/>.</summary>
public class ListBenchmarks
{
    private const int Count = 1_000;

    private readonly List<string> _list = [.. Enumerable.Range(0, Count).Select(static i => $"{i}")];
    private readonly BindableList<string> _bindable;
    private readonly BindableList<string> _filled = [];
    private readonly List<string> _filledList = [];
    private readonly FunctionRun _run;

    public ListBenchmarks()
    {
        _bindable = new BindableList<string>(_list);
        _run = new FunctionRun(() =>
        {
            var length = 0;
            foreach (var item in _bindable)
            {
                length += item.Length;
            }

            return length;
        });
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int Index_List()
    {
        var length = 0;
        for (var i = 0; i < _list.Count; i++)
        {
            length += _list[i].Length;
        }

        return length;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int Index_Bindable()
    {
        var length = 0;
        for (var i = 0; i < _bindable.Count; i++)
        {
            length += _bindable[i].Length;
        }

        return length;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int Foreach_List()
    {
        var length = 0;
        foreach (var item in _list)
        {
            length += item.Length;
        }

        return length;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int Foreach_Bindable()
    {
        var length = 0;
        foreach (var item in _bindable)
        {
            length += item.Length;
        }

        return length;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int Foreach_BindableInARun()
    {
        _run.Invalidate();
        _run.Update();
        return _run.Result;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void Add_List()
    {
        _filledList.Clear();
        for (var i = 0; i < Count; i++)
        {
            _filledList.Add("");
        }
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void Add_Bindable()
    {
        _filled.Clear();
        for (var i = 0; i < Count; i++)
        {
            _filled.Add("");
        }
    }

    [Benchmark]
    public void InsertAndRemoveFirst_List()
    {
        _list.Insert(0, "");
        _list.RemoveAt(0);
    }

    [Benchmark]
    public void InsertAndRemoveFirst_Bindable()
    {
        _bindable.Insert(0, "");
        _bindable.RemoveAt(0);
    }

    [Benchmark]
    public object Create_Bindable() => new BindableList<string>();
}

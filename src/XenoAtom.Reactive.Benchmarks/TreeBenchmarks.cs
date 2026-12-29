// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using BenchmarkDotNet.Attributes;
using XenoAtom.Reactive;

/// <summary>A tree of controls, each with a run that reads six properties.</summary>
public class TreeBenchmarks
{
    private Theme _theme = null!;
    private Element[] _elements = null!;
    private RunQueue _queue = null!;
    private int _value;

    [Params(100, 10_000)]
    public int Elements { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        (_theme, _elements, _queue) = Build(Elements);
        _queue.Flush();
    }

    /// <summary>One control changes: the usual frame.</summary>
    [Benchmark]
    public void ChangeOne()
    {
        _elements[Elements / 2].Width = ++_value;
        _queue.Flush();
    }

    /// <summary>All controls run, because all read the theme.</summary>
    [Benchmark]
    public void ChangeTheme()
    {
        _theme.Scale = ++_value;
        _queue.Flush();
    }

    /// <summary>Creates all controls, their runs and their links.</summary>
    [Benchmark]
    public object Create()
    {
        var tree = Build(Elements);
        tree.Queue.Flush();
        return tree;
    }

    private static (Theme Theme, Element[] Elements, RunQueue Queue) Build(int count)
    {
        var (theme, elements, queue) = (new Theme(), new Element[count], new RunQueue());
        for (var i = 0; i < count; i++)
        {
            var element = elements[i] = new Element(theme, i == 0 ? null : elements[(i - 1) / 8]) { Width = i };
            queue.Add(() => _ = element.Read());
        }

        return (theme, elements, queue);
    }
}

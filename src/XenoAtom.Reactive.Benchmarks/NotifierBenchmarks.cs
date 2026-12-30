// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using BenchmarkDotNet.Attributes;
using XenoAtom.Reactive;

/// <summary>Objects that notify their runs themselves. <see cref="ValueBenchmarks"/> has the same for runs that are recorded.</summary>
public class NotifierBenchmarks
{
    private const int Count = 1_000;

    private readonly Box[] _boxes = [.. Enumerable.Range(0, Count).Select(static _ => new Box())];
    private int _value;

    public NotifierBenchmarks()
    {
        foreach (var box in _boxes)
        {
            box.Reader = new FunctionRun(() => box.Width);
            box.Reader.Update();
        }
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int ReadProperty()
    {
        var sum = 0;
        foreach (var box in _boxes)
        {
            sum += box.Width;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = Count * 8)]
    public int ReadPropertyInARun()
    {
        var run = new FunctionRun(() =>
        {
            var sum = 0;
            foreach (var box in _boxes)
            {
                sum += box.Width + box.Width + box.Width + box.Width + box.Width + box.Width + box.Width + box.Width;
            }

            return sum;
        });
        foreach (var box in _boxes)
        {
            box.Other = run;
        }

        run.Update();
        return run.Result;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public void WritePropertyWithAReader_AndUpdateIt()
    {
        var value = ++_value;
        foreach (var box in _boxes)
        {
            box.Other = null;
            box.Width = value;
            box.Reader!.Update();
        }
    }
}

internal sealed partial class Box : DispatcherObject, IRunNotifier
{
    public Run? Reader { get; set; }

    public Run? Other { get; set; }

    [Bindable(Kind = 1)] public partial int Width { get; set; }

    bool IRunNotifier.Notifies(Run run, int kind) => run == Reader || run == Other;

    void IRunNotifier.NotifyRuns(Binding property, int kind)
    {
        Reader?.Invalidate(property);
        Other?.Invalidate(property);
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using BenchmarkDotNet.Attributes;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive.Benchmarks;

/// <summary>What a listener costs. Compare it with the same writes in <see cref="ValueBenchmarks"/>.</summary>
public class InspectionBenchmarks
{
    private readonly State<int> _notRead = new(0);
    private readonly State<int> _state = new(0);
    private readonly FunctionRun _reader;
    private readonly CountingListener _listener = new();
    private int _value;

    public InspectionBenchmarks()
    {
        _reader = new FunctionRun(() => _state.Value);
        _reader.Update();
    }

    [GlobalSetup]
    public void Start() => _listener.Start();

    [GlobalCleanup]
    public void Stop() => _listener.Stop();

    [Benchmark]
    public void WriteStateThatNobodyReads_WithAListener() => _notRead.Value = ++_value;

    [Benchmark]
    public bool WriteStateWithAReader_AndUpdateIt_WithAListener()
    {
        _state.Value = ++_value;
        return _reader.Update();
    }

    private sealed class CountingListener : ChangeListener
    {
        private int _count;

        protected override void OnWritten(Binding value, Run? writer) => _count++;

        protected override void OnWoken(Run run, in RunInvalidation reason) => _count++;
    }
}

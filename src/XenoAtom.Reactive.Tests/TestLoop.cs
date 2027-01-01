// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.ExceptionServices;

namespace XenoAtom.Reactive.Tests;

/// <summary>The smallest loop: it waits for a signal, and runs what was posted.</summary>
internal class TestLoop : DispatcherHost
{
    private readonly AutoResetEvent _signal = new(false);
    private bool _isDone;
    private int _wakes;

    /// <summary>Gets how often the loop was woken.</summary>
    public int Wakes => Volatile.Read(ref _wakes);

    /// <summary>Gets or sets a value indicating whether the loop cannot be woken.</summary>
    public bool FailsToWake { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="GetPostContext"/> throws.</summary>
    public bool FailsContext { get; set; }

    /// <summary>Gets or sets what is called on the thread that wakes the loop.</summary>
    public Action? WhenWoken { get; set; }

    /// <summary>Runs code while a loop runs on this thread. The test makes its turns itself with <see cref="Turn"/>.</summary>
    public static void Run(Action<TestLoop> test)
    {
        var loop = new TestLoop();
        loop.Start();
        try
        {
            test(loop);
        }
        finally
        {
            loop.Stop();
        }
    }

    /// <summary>Runs code on a thread of its own and waits for its end. An exception comes out here.</summary>
    public static void OnOtherThread(Action action)
    {
        ExceptionDispatchInfo? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                exception = ExceptionDispatchInfo.Capture(e);
            }
        });
        thread.Start();
        thread.Join();
        exception?.Throw();
    }

    public new void Start() => base.Start();

    public new void Stop() => base.Stop();

    public bool Turn() => RunPosted();

    /// <summary>Runs until <see cref="Quit"/>.</summary>
    public void RunLoop()
    {
        Start();
        try
        {
            while (true)
            {
                RunPosted();
                if (_isDone)
                {
                    break;
                }

                _signal.WaitOne();
            }
        }
        finally
        {
            Stop();
        }
    }

    /// <summary>Makes turns on this thread until something is true.</summary>
    public void TurnUntil(Func<bool> condition)
    {
        var end = Environment.TickCount64 + 30_000;
        while (!condition())
        {
            Assert.IsLessThan(end, Environment.TickCount64, "The loop has waited too long.");
            _signal.WaitOne(10);
            RunPosted();
        }
    }

    public void Quit() => Post(() => _isDone = true);

    protected override object? GetPostContext() => FailsContext ? throw new FormatException() : null;

    protected override void Wake()
    {
        Interlocked.Increment(ref _wakes);
        if (FailsToWake)
        {
            throw new FormatException();
        }

        _signal.Set();
        WhenWoken?.Invoke();
    }
}

/// <summary>A number that cannot be compared with <see cref="Bad"/>.</summary>
internal sealed class Picky(int number) : IEquatable<Picky>
{
    public const int Bad = -1;

    public int Number => number;

    public bool Equals(Picky? other) => other?.Number == Bad ? throw new FormatException() : other?.Number == number;

    public override bool Equals(object? obj) => Equals(obj as Picky);

    public override int GetHashCode() => number;
}

/// <summary>A run made from a function that counts, and remembers why it became invalid.</summary>
internal sealed class TestRun(Action execute) : Run
{
    public int Count { get; private set; }

    public List<string> Invalidations { get; } = [];

    public string? Name { get; init; }

    public bool IsPureRun { get; init; }

    public Action? WhenInvalidated { get; init; }

    public override bool IsPure => IsPureRun;

    public override string ToString() => Name ?? base.ToString();

    protected override void Execute()
    {
        Count++;
        execute();
    }

    protected override void OnInvalidated(in RunInvalidation invalidation)
    {
        Invalidations.Add(invalidation.ToString());
        WhenInvalidated?.Invoke();
    }
}

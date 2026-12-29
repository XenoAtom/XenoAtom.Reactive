// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;

namespace XenoAtom.Reactive;

/// <summary>
/// Runs invalid runs in their order, until none is left. A user interface empties it once for each frame.
/// </summary>
/// <remarks>
/// <code>
/// var queue = new RunQueue(() => app.RequestFrame());
/// queue.Add(() => title.Text = $"{total.Value} files");   // runs at the next Flush, then at each Flush after a change
/// queue.Flush();
/// </code>
/// <para>
/// Several changes before a <see cref="Flush"/> cause one run. A run can change a value for a run with a higher
/// <see cref="Run.Order"/>, which comes later anyway. When it changes one that a run with a lower order has read, this one runs again
/// in the same flush. So two runs that keep changing what the other one reads would never end: see <see cref="MaxRounds"/>.
/// </para>
/// <para>
/// A class that derives from <see cref="Run"/> calls <see cref="Enqueue(Run, in RunInvalidation)"/> in its
/// <see cref="Run.OnInvalidated"/>. All runs of a queue belong to one thread.
/// </para>
/// </remarks>
public sealed class RunQueue
{
    private const int MaxCauses = 64;

    // The order of a run, then its number: runs with the same order run as they were created.
    private readonly PriorityQueue<Run, long> _queue = new();
    private readonly List<Run> _postponed = [];
    private readonly Action? _requestFlush;

    // Why runs had to run again in this flush, for the report about a loop.
    private readonly Queue<(Run Reader, RunInvalidation Invalidation)> _causes = new();
    private int _flushes;
    private bool _isFlushing;
    private bool _isRequested;

    /// <summary>
    /// Initializes a new instance of the <see cref="RunQueue"/> class.
    /// </summary>
    public RunQueue()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RunQueue"/> class.
    /// </summary>
    /// <param name="requestFlush">
    /// Asks for a call of <see cref="Flush"/>. It is called when a run gets into the queue, once until the next flush. It must not call
    /// <see cref="Flush"/> itself, because it is called in the middle of a write.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="requestFlush"/> is <see langword="null"/>.</exception>
    public RunQueue(Action requestFlush)
    {
        ArgumentNullException.ThrowIfNull(requestFlush);
        _requestFlush = requestFlush;
    }

    /// <summary>
    /// Called when a run has run <see cref="MaxRounds"/> times in one flush and is invalid again. The report names the values and the
    /// runs of the loop.
    /// </summary>
    public event Action<RunLoop>? LoopDetected;

    /// <summary>
    /// Gets how often a run can run in one <see cref="Flush"/>. By default 8.
    /// </summary>
    /// <remarks>
    /// Then the run stays as it is until the next flush, so that a frame can go on. It is raised as <see cref="LoopDetected"/>. The queue
    /// does not ask for the next flush because of it: a loop would keep the app busy. <see cref="Flush"/> returns <see langword="false"/>
    /// for whoever wants to call it again.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public int MaxRounds
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = 8;

    /// <summary>
    /// Gets a value indicating whether no run waits.
    /// </summary>
    public bool IsEmpty => _queue.Count == 0;

    /// <summary>
    /// Adds a function that runs at the next <see cref="Flush"/>, and then at each flush after something that it has read has changed.
    /// </summary>
    /// <param name="action">The function.</param>
    /// <returns>The run. Dispose it when the function does not have to run any more.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    public Run Add(Action action) => Add(action, order: 0);

    /// <summary>
    /// Adds a function that runs at the next <see cref="Flush"/>, and then at each flush after something that it has read has changed.
    /// </summary>
    /// <param name="action">The function.</param>
    /// <param name="order">The place among the other runs, see <see cref="Run.Order"/>.</param>
    /// <returns>The run. Dispose it when the function does not have to run any more.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    public Run Add(Action action, int order)
    {
        ArgumentNullException.ThrowIfNull(action);
        var run = new ActionRun(this, action, order);
        Enqueue(run);
        return run;
    }

    /// <summary>
    /// Adds a run that has to run. For a run that is not new, use the other overload in <see cref="Run.OnInvalidated"/>.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <exception cref="ArgumentNullException"><paramref name="run"/> is <see langword="null"/>.</exception>
    public void Enqueue(Run run) => Enqueue(run, default);

    /// <summary>
    /// Adds a run that has become invalid. Call it in <see cref="Run.OnInvalidated"/>.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="invalidation">Why the run has to run.</param>
    /// <exception cref="ArgumentNullException"><paramref name="run"/> is <see langword="null"/>.</exception>
    public void Enqueue(Run run, in RunInvalidation invalidation)
    {
        ArgumentNullException.ThrowIfNull(run);
        _queue.Enqueue(run, ((long)run.Order << 32) | (uint)run.Number);
        if (_isFlushing)
        {
            if (invalidation.Writer is not null)
            {
                if (_causes.Count == MaxCauses)
                {
                    _causes.Dequeue();
                }

                _causes.Enqueue((run, invalidation));
            }
        }
        else if (!_isRequested)
        {
            RequestFlush();
        }
    }

    /// <summary>
    /// Runs all runs of the queue, and those that get into it meanwhile.
    /// </summary>
    /// <returns><see langword="false"/> when a run was postponed to the next flush, see <see cref="MaxRounds"/>.</returns>
    /// <remarks>
    /// An exception of a run comes out of this method. The other runs stay in the queue for the next flush, and the one that has thrown
    /// is tried again when something that it has read has changed.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A run calls this method.</exception>
    public bool Flush()
    {
        if (_isFlushing)
        {
            throw new InvalidOperationException("A run cannot flush the queue that it runs in.");
        }

        var isDone = false;
        _isFlushing = true;
        _isRequested = false;
        _flushes++;
        try
        {
            while (_queue.TryDequeue(out var run, out _))
            {
                if (run.IsDisposed || !run.IsInvalid)
                {
                    continue;
                }

                var rounds = run.Flush.Number == _flushes ? run.Flush.Rounds : 0;
                if (rounds == MaxRounds)
                {
                    _postponed.Add(run);
                    LoopDetected?.Invoke(CreateReport(run));
                    continue;
                }

                // When nothing that it has read is another value, the run does not run, and this is no round.
                if (run.Update())
                {
                    run.Flush = (_flushes, rounds + 1);
                }
            }

            isDone = true;
            return _postponed.Count == 0;
        }
        finally
        {
            _causes.Clear();
            foreach (var run in _postponed)
            {
                Enqueue(run);
            }

            _postponed.Clear();
            _isFlushing = false;
            if (!isDone && !IsEmpty)
            {
                RequestFlush();
            }
        }
    }

    private void RequestFlush()
    {
        _isRequested = true;
        try
        {
            _requestFlush?.Invoke();
        }
        catch
        {
            // Nobody will call Flush, so the next run has to ask again.
            _isRequested = false;
            throw;
        }
    }

    /// <summary>Follows the changes backwards from a run, until a run comes a second time.</summary>
    private RunLoop CreateReport(Run last)
    {
        var steps = new List<RunLoopStep>();
        var causes = _causes.ToArray();
        var reader = last;
        for (var i = causes.Length - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(causes[i].Reader, reader))
            {
                continue;
            }

            var writer = causes[i].Invalidation.Writer!;
            steps.Add(new RunLoopStep(causes[i].Invalidation.Source, writer, reader));
            if (ReferenceEquals(writer, last) || steps.Exists(step => ReferenceEquals(step.Reader, writer)))
            {
                break;
            }

            reader = writer;
        }

        steps.Reverse();
        return new RunLoop(last, steps);
    }

    private sealed class ActionRun(RunQueue queue, Action action, int order) : Run
    {
        public override int Order => order;

        public override string ToString() => Diagnostics.Describe(action);

        protected override void Execute() => action();

        protected override void OnInvalidated(in RunInvalidation invalidation) => queue.Enqueue(this, invalidation);
    }
}

/// <summary>
/// Runs that keep changing what the others have read. See <see cref="RunQueue.LoopDetected"/>.
/// </summary>
public sealed class RunLoop
{
    internal RunLoop(Run run, IReadOnlyList<RunLoopStep> steps)
    {
        Run = run;
        Steps = steps;
    }

    /// <summary>
    /// Gets the run that was postponed.
    /// </summary>
    public Run Run { get; }

    /// <summary>
    /// Gets the changes that lead to the last run of <see cref="Run"/>, in their order.
    /// </summary>
    public IReadOnlyList<RunLoopStep> Steps { get; }

    /// <summary>
    /// Describes the loop, with one line for each step.
    /// </summary>
    /// <returns>The description.</returns>
    public override string ToString()
    {
        var text = new StringBuilder().Append(Run).Append(" does not settle:");
        foreach (var step in Steps)
        {
            text.Append("\n  ").Append(step);
        }

        return text.ToString();
    }
}

/// <summary>
/// A change in a <see cref="RunLoop"/>.
/// </summary>
/// <param name="Source">The value that has changed.</param>
/// <param name="Writer">The run that has written it.</param>
/// <param name="Reader">The run that has read it, and had to run again.</param>
public readonly record struct RunLoopStep(Binding Source, Run Writer, Run Reader)
{
    /// <summary>
    /// Describes the change, such as <c>Panel.Width, written by A, read by B</c>.
    /// </summary>
    /// <returns>The description.</returns>
    public override string ToString() => $"{Source}, written by {Writer}, read by {Reader}";
}

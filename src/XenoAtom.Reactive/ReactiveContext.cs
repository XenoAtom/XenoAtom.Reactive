// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive;

/// <summary>What the library knows about a thread. All of it is behind one thread-static field, because every read and every write needs it.</summary>
internal sealed class ReactiveContext
{
    // Each thread counts in a range of its own, so that a number says on which thread it was taken.
    private const int ClockBits = 44;

    private static long s_lastContext;

    [ThreadStatic]
    private static ReactiveContext? t_current;

    private BindableTable? _createdInRun;

    private ReactiveContext()
    {
        Clock = Interlocked.Increment(ref s_lastContext) << ClockBits;
        Changes = Clock;
    }

    /// <summary>Gets the context of the calling thread.</summary>
    public static ReactiveContext Current
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => t_current ?? Create();
    }

    /// <summary>The run that records what is read now, or <see langword="null"/>: outside of runs, and while reads are not tracked.</summary>
    public Run? Tracker;

    /// <summary>The innermost run that is running, also while its reads are not tracked.</summary>
    public Run? Running;

    /// <summary>The dispatcher of this thread, as long as a host runs on it.</summary>
    public Dispatcher? Dispatcher;

    /// <summary>The dispatcher that <see cref="Reactive.Dispatcher.Current"/> returns. A host may not run on it yet.</summary>
    public Dispatcher? CurrentDispatcher;

    /// <summary>Who is told about the writes on this thread.</summary>
    public ChangeListener? Listener;

    /// <summary>Whether the listener is being told about something. It is not told about what happens meanwhile.</summary>
    public bool IsTelling;

    /// <summary>The object with a property that gets a value of its own in the place of its source. The listener was told about it before.</summary>
    public object? LeavingOwner;

    /// <summary>The number of the property.</summary>
    public int LeavingId;

    /// <summary>The dispatcher follower whose callback is running on this thread, or <see langword="null"/>.</summary>
    public FollowerRun? ActiveDispatcherFollower;

    /// <summary>The queue follower whose callback is running on this thread, or <see langword="null"/>.</summary>
    public FollowerRun? ActiveQueueFollower;

    /// <summary>Counts the runs of this thread. It tells what a run has created: everything with a number between its start and now.</summary>
    public long Clock;

    /// <summary>Counts the changes of values on this thread, and its dispatchers.</summary>
    public long Changes;

    /// <summary>How many of the <see cref="Changes"/> were made in the callbacks of dispatcher followers. The others came from outside of them.</summary>
    public long FollowerChanges;

    // Whether an object notifies its runs, and the first exception of one of them.
    private (bool IsNotifying, ExceptionDispatchInfo? Exception) _notification;

    // The runs that became invalid while they were running, and who has written the value. They are told at their end.
    private readonly List<(Run Run, RunInvalidation Reason)> _markedDuringRun = [];

    /// <summary>The number of runs created on this thread.</summary>
    public int RunCount;

    /// <summary>Gets the number to keep in an object that is created now: 0 outside of runs.</summary>
    public long CreationStamp => Running is null ? 0 : Clock;

    /// <summary>Gets the table that all bindable objects created by the current run share until somebody reads them.</summary>
    public BindableTable? GetTableOfNewObject()
    {
        if (Running is null)
        {
            return null;
        }

        var table = _createdInRun;
        if (table is null || table.CreatedAt != Clock)
        {
            _createdInRun = table = new BindableTable(owner: null, Clock);
        }

        return table;
    }

    /// <summary>
    /// Lets an <see cref="IRunNotifier"/> notify all of its runs, also when the hook of one throws: <see cref="Run.Invalidate(Binding)"/> gives the exception
    /// to <see cref="TryKeep"/> meanwhile.
    /// </summary>
    /// <returns>What <see cref="EndToNotify"/> needs.</returns>
    public (bool IsNotifying, ExceptionDispatchInfo? Exception) StartToNotify()
    {
        var outer = _notification;
        _notification = (true, null);
        return outer;
    }

    /// <summary>Throws the first exception that was kept.</summary>
    public void EndToNotify((bool IsNotifying, ExceptionDispatchInfo? Exception) outer)
    {
        var exception = _notification.Exception;
        _notification = outer;
        exception?.Throw();
    }

    /// <summary>Keeps an exception until all runs are notified.</summary>
    /// <returns><see langword="false"/> when nobody notifies.</returns>
    public bool TryKeep(Exception exception)
    {
        if (!_notification.IsNotifying)
        {
            return false;
        }

        _notification.Exception ??= ExceptionDispatchInfo.Capture(exception);
        return true;
    }

    /// <summary>Remembers why a running run has become invalid, until <see cref="TakeReasonDuringRun"/>.</summary>
    public void AddReasonDuringRun(Run run, in RunInvalidation reason) => _markedDuringRun.Add((run, reason));

    /// <summary>
    /// A running run that is invalid already has to run because of a property whose object has notified it. This is the better reason: whether the first one
    /// makes it run again is not known before its end.
    /// </summary>
    public void ReplaceReasonDuringRun(Run run, in RunInvalidation reason)
    {
        for (var i = _markedDuringRun.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_markedDuringRun[i].Run, run))
            {
                _markedDuringRun[i] = (run, reason);
                return;
            }
        }
    }

    /// <summary>Gets why a run has become invalid that has just ended.</summary>
    public RunInvalidation TakeReasonDuringRun(Run run)
    {
        for (var i = _markedDuringRun.Count - 1; i >= 0; i--)
        {
            var (marked, reason) = _markedDuringRun[i];
            if (ReferenceEquals(marked, run))
            {
                _markedDuringRun.RemoveAt(i);
                return reason;
            }
        }

        return default;
    }

    /// <summary>Runs code outside of all runs until the result is disposed: it can write, and nothing depends on what it reads.</summary>
    public OutsideScope LeaveRuns() => new(this);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ReactiveContext Create() => t_current = new ReactiveContext();

    public readonly ref struct OutsideScope
    {
        private readonly ReactiveContext _context;
        private readonly Run? _running;
        private readonly Run? _tracker;

        public OutsideScope(ReactiveContext context)
        {
            (_context, _running, _tracker) = (context, context.Running, context.Tracker);
            (context.Running, context.Tracker) = (null, null);
        }

        public void Dispose() => (_context.Running, _context.Tracker) = (_running, _tracker);
    }
}

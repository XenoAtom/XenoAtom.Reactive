// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace XenoAtom.Reactive.Inspection;

/// <summary>
/// Is told about each write on its thread, and about each run that the write wakes, for example to keep a log.
/// </summary>
/// <remarks>
/// <para>
/// A write is told first, then the runs that it wakes. A write of an equal value is none. A property is told once a run has read it or
/// it has followed a source: before, nobody can be woken.
/// </para>
/// <para>
/// The methods are called in the middle of a write. They must not throw, and must not write any value: neither such a write nor the runs
/// that it wakes are told for sure. What they read is no dependency of the run that writes. A <see cref="Computed{T}"/> can still have
/// the value from before the write.
/// </para>
/// </remarks>
public abstract class ChangeListener
{
    // The listeners of all threads. A write looks here first, because nearly always there is none.
    private static int s_count;

    private ReactiveContext? _context;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChangeListener"/> class.
    /// </summary>
    protected ChangeListener()
    {
    }

    /// <summary>Gets a value indicating whether a thread has a listener.</summary>
    internal static bool IsAnyStarted
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => s_count != 0;
    }

    /// <summary>
    /// Starts to listen to the writes on the calling thread.
    /// </summary>
    /// <exception cref="InvalidOperationException">The thread has a listener already, or this one listens to another thread.</exception>
    public void Start()
    {
        var context = ReactiveContext.Current;
        if (context.Listener is not null)
        {
            throw new InvalidOperationException("This thread has a listener already. Stop it first.");
        }

        if (Interlocked.CompareExchange(ref _context, context, null) is not null)
        {
            throw new InvalidOperationException("This listener listens to another thread.");
        }

        context.Listener = this;
        Interlocked.Increment(ref s_count);
    }

    /// <summary>
    /// Ends to listen. Nothing happens when this listener has not started.
    /// </summary>
    /// <exception cref="InvalidOperationException">This listener listens to another thread.</exception>
    public void Stop()
    {
        var context = _context;
        if (context is null)
        {
            return;
        }

        if (!ReferenceEquals(context, ReactiveContext.Current))
        {
            throw new InvalidOperationException("This listener listens to another thread. Stop it there.");
        }

        context.Listener = null;
        _context = null;
        Interlocked.Decrement(ref s_count);
    }

    /// <summary>
    /// Called before a value changes, so <see cref="ReactiveInspector.TryGetValue"/> still gives the old one. By default nothing happens.
    /// </summary>
    /// <param name="value">The value, as in <see cref="OnWritten"/>.</param>
    /// <param name="writer">The run that writes it, or <see langword="null"/> outside of runs.</param>
    /// <remarks>
    /// <see cref="OnWritten"/> comes next, unless the write fails. A <see cref="BindableList{T}"/> has only <see cref="OnWritten"/>: it stays the same list.
    /// </remarks>
    protected virtual void OnWriting(Binding value, Run? writer)
    {
    }

    /// <summary>
    /// Called after a value has changed, before the runs that have read it are told.
    /// </summary>
    /// <param name="value">The value: its owner is an object with bindable properties, or a value such as a <see cref="State{T}"/>.</param>
    /// <param name="writer">The run that has written it, or <see langword="null"/> outside of runs, such as in an event handler.</param>
    protected abstract void OnWritten(Binding value, Run? writer);

    /// <summary>
    /// Called when a valid run becomes invalid. Computed values between the write and the run are not told.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="reason">
    /// The value that was written, and the run that has written it. The value is empty after <see cref="Run.Invalidate()"/>, which is no write.
    /// </param>
    protected abstract void OnWoken(Run run, in RunInvalidation reason);

    /// <summary>Tells the listener of a thread that a value is about to change, if there is one.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Writing(ReactiveContext context, DispatcherObject source, int id) => Writing(context, Diagnostics.GetBinding(source, id), id);

    /// <inheritdoc cref="Writing(ReactiveContext, DispatcherObject, int)"/>
    internal static void Writing(ReactiveContext context, Binding value, int id)
    {
        if (context is { Listener: { } listener, IsTelling: false })
        {
            if (ReferenceEquals(value.Owner, context.LeavingOwner) && id == context.LeavingId)
            {
                // The property leaves its source, and the listener knows the old value already.
                return;
            }

            var writer = context.Running;
            using (context.LeaveRuns())
            {
                context.IsTelling = true;
                try
                {
                    listener.OnWriting(value, writer);
                }
                finally
                {
                    context.IsTelling = false;
                }
            }
        }
    }

    /// <summary>Tells the listener of a thread about a write, if there is one.</summary>
    internal static void Written(ReactiveContext context, DispatcherObject source, int id) => Written(context, Diagnostics.GetBinding(source, id));

    /// <inheritdoc cref="Written(ReactiveContext, DispatcherObject, int)"/>
    internal static void Written(ReactiveContext context, Binding value)
    {
        if (context is { Listener: { } listener, IsTelling: false })
        {
            var writer = context.Running;
            using (context.LeaveRuns())
            {
                context.IsTelling = true;
                try
                {
                    listener.OnWritten(value, writer);
                }
                finally
                {
                    context.IsTelling = false;
                }
            }
        }
    }

    /// <summary>Tells the listener of this thread about a run that has become invalid, if there is one.</summary>
    internal static void Woken(Run run, in RunInvalidation reason)
    {
        var context = ReactiveContext.Current;
        if (context is { Listener: { } listener, IsTelling: false })
        {
            using (context.LeaveRuns())
            {
                context.IsTelling = true;
                try
                {
                    listener.OnWoken(run, reason);
                }
                finally
                {
                    context.IsTelling = false;
                }
            }
        }
    }
}

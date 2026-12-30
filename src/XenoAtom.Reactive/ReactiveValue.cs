// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive;

/// <summary>
/// A value that knows which runs have read it.
/// </summary>
public abstract class ReactiveValue : DispatcherObject
{
    /// <summary>What the library keeps about the readers.</summary>
    internal SourceEntry Entry;

    private protected ReactiveValue()
    {
    }

    /// <summary>
    /// Gets the name of the value in messages, such as the one of a run that must not write it. By default <see langword="null"/>.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>What this value is called in messages, such as <c>State&lt;Int32&gt; "count"</c>.</summary>
    internal virtual string Description => Name is null ? Diagnostics.Describe(GetType()) : $"{Diagnostics.Describe(GetType())} \"{Name}\"";

    /// <summary>Gets the accessor for a <see cref="Binding"/> to this value.</summary>
    internal abstract BindingAccessor GetAccessor();

    /// <summary>
    /// Does what a read does, for a run that only compares the version: gives the value to the dispatcher that runs on this thread,
    /// and gets the last value of one that comes from somewhere else.
    /// </summary>
    /// <param name="context">The context of the calling thread.</param>
    /// <param name="outer">The run that needs the value.</param>
    /// <returns><see langword="false"/> when the value is being computed right now, so that nobody can read it.</returns>
    internal virtual bool BringUpToDate(ReactiveContext context, Run? outer)
    {
        Acquire(context);
        return true;
    }

    /// <summary>Gets the run that computes this value, or <see langword="null"/> when it is no computed value.</summary>
    internal virtual ComputedRun? Computation => null;

    /// <summary>Called when a run reads the value and none did before.</summary>
    internal virtual void OnFirstReader()
    {
    }

    /// <summary>Called when no run reads the value any more.</summary>
    internal virtual void OnLastReaderGone()
    {
    }

    /// <summary>
    /// Compares two values that come from another thread. Those that cannot be compared are different: an exception would come out in a
    /// turn of the loop or in a run that has not set the value, and the value would be lost.
    /// </summary>
    private protected static bool AreEqual<T>(T left, T right)
    {
        try
        {
            return EqualityComparer<T>.Default.Equals(left, right);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Checks the thread, and makes the run that is running depend on this value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected void TrackRead(ReactiveContext context)
    {
        var run = context.Tracker;
        if (run is null)
        {
            VerifyAccess(context);
        }
        else if (!BelongsTo(context) || !run.TryReadAgain(this, ref Entry))
        {
            run.Read(context, this, this, id: 0);
        }
    }

    /// <summary>Does the same for a read that does not need to be fast. It is not inlined into the generic types.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private protected void TrackRead() => TrackRead(ReactiveContext.Current);

    /// <summary>Checks that the running run, if any, can write this value.</summary>
    /// <exception cref="InvalidOperationException">The run only reads, or has read the value before.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected void VerifyWrite(ReactiveContext context, bool isCorrected)
        => context.Running?.VerifyWrite(context, this, id: 0, isCorrected, this, property: null);

    /// <summary>Tells the listener of the thread, if there is one, that the value is about to change.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected void TellBeforeChange(ReactiveContext context)
    {
        if (ChangeListener.IsAnyStarted)
        {
            ChangeListener.Writing(context, this, id: 0);
        }
    }

    /// <summary>Marks what has read this value, after it was changed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected void NotifyChanged(ReactiveContext context)
    {
        context.Changes++;
        Entry.Version++;
        if (ChangeListener.IsAnyStarted)
        {
            SourceEntry.TellAndMarkReaders(context, this, id: 0);
            return;
        }

        Entry.MarkReaders(this, id: 0, context.Running);
    }
}

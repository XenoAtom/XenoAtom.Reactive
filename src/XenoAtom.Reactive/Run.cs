// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive;

/// <summary>
/// Something that reads values and can run again: a binding, the layout of a control, or any function.
/// </summary>
/// <remarks>
/// <para>
/// While a run runs, each value that it reads is recorded. A change of one of them makes the run invalid and calls
/// <see cref="OnInvalidated"/>. Nothing runs at that time: whoever has the run calls <see cref="Update"/> when it is time, such as the
/// next frame.
/// </para>
/// <para>
/// <see cref="Update"/> first brings the computed values up to date that the run has read. When none of its values is another one, the
/// run does not run.
/// </para>
/// <para>
/// A run does not depend on what it has created itself, because a run that builds something would build it again after the first change.
/// When it reads a computed value that it has created, it depends on what this one has read.
/// </para>
/// <para>
/// A run stays in memory as long as a value that it has read, unless it is disposed.
/// </para>
/// </remarks>
public abstract class Run : DispatcherObject, IDisposable
{
    [Flags]
    private enum States : byte
    {
        None,

        /// <summary>Something that the run has read may be another value. Whoever has the run was told, and is not told again.</summary>
        Invalid = 1,

        /// <summary>The run has to run even if it has read the same values.</summary>
        Forced = 2,
        Running = 4,
        Disposed = 8,

        /// <summary>The links are among the readers of their values. Only a computed value that nobody reads has none there.</summary>
        Connected = 16,

        /// <summary>The run looks whether its computed values are other ones.</summary>
        Checking = 32,

        /// <summary>
        /// The run has read something that is not recorded, because the object notifies it. The links do not have all objects then, which must belong to the
        /// dispatcher of this run.
        /// </summary>
        HasUnrecordedReads = 64,
    }

    private Link[] _links = [];
    private int _count;

    // The next link. Those before were read in this run, and those behind in the last one. While the run looks at its links, those before
    // have the same values as in the last run.
    private int _cursor;
    private States _states;
    private long _start;

    // While this run is busy: the run that needs it, which is running or looks at its links.
    private Run? _outer;

    /// <summary>
    /// Initializes a new instance of the <see cref="Run"/> class. It has not run yet, so it is invalid.
    /// </summary>
    protected Run() : this(isConnected: true)
    {
    }

    private protected Run(bool isConnected)
    {
        _states = States.Invalid | States.Forced | (isConnected ? States.Connected : States.None);
        Number = ReactiveContext.Current.RunCount++;
    }

    /// <summary>
    /// Gets the run that runs on the calling thread, or <see langword="null"/>. In the function of a computed value this is the run of
    /// this value.
    /// </summary>
    public static Run? Current => ReactiveContext.Current.Running;

    /// <summary>
    /// Gets a value indicating whether the run has to run: it never did, or something that it has read may be another value.
    /// </summary>
    public bool IsInvalid => (_states & (States.Invalid | States.Forced)) != 0;

    /// <summary>
    /// Gets a value indicating whether the run runs.
    /// </summary>
    public bool IsRunning => (_states & States.Running) != 0;

    /// <summary>
    /// Gets a value indicating whether the run is disposed.
    /// </summary>
    public bool IsDisposed => (_states & States.Disposed) != 0;

    /// <summary>
    /// Gets the place of this run among others: a <see cref="RunQueue"/> starts with the lowest. By default 0.
    /// </summary>
    /// <remarks>A user interface makes it from the phase and from the depth in the tree. It must not change while the run waits in a queue.</remarks>
    public virtual int Order => 0;

    /// <summary>
    /// Gets a value indicating whether this run only reads. Then a write in it is an error, except to what it has created itself.
    /// By default <see langword="false"/>.
    /// </summary>
    public virtual bool IsPure => false;

    /// <summary>The number of the run among those of its thread.</summary>
    internal int Number { get; }

    /// <summary>The last <see cref="RunQueue.Flush"/> that this run took part in, and how often it ran in it.</summary>
    internal (int Number, int Rounds) Flush;

    /// <summary>Gets a value indicating whether the run has to run, whatever it has read.</summary>
    internal bool IsForced => (_states & States.Forced) != 0;

    internal bool IsConnected => (_states & States.Connected) != 0;

    /// <summary>Gets a value indicating whether the run runs, or looks whether it has to.</summary>
    private protected bool IsBusy => (_states & (States.Running | States.Checking)) != 0;

    /// <summary>
    /// Reads values without making the current run depend on them, until the result is disposed.
    /// </summary>
    /// <returns>A scope for a <c>using</c> statement.</returns>
    /// <remarks>
    /// A run that starts meanwhile records its own reads. For one value use its <c>Peek</c> method.
    /// </remarks>
    public static UntrackedScope Untracked() => new(ReactiveContext.Current);

    /// <summary>
    /// Runs when this is necessary: when the run never ran, after <see cref="Invalidate()"/>, or when something that it has read is another
    /// value now.
    /// </summary>
    /// <returns><see langword="true"/> when the run ran.</returns>
    /// <remarks>
    /// An exception of <see cref="Execute"/> comes out of this method. The run depends on what it has read until then, so it is tried
    /// again after the next change.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The run is disposed.</exception>
    /// <exception cref="InvalidOperationException">The run runs already, or belongs to another thread.</exception>
    public bool Update()
    {
        var context = ReactiveContext.Current;
        VerifyAccess(context);
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (IsBusy)
        {
            throw new InvalidOperationException($"{this} updates itself while it runs.");
        }

        // The function of a computed value could dispose the run.
        var outer = context.Running;
        if (!NeedsToRun(context, outer, out _) || IsDisposed)
        {
            return false;
        }

        Start(context, outer);
        return true;
    }

    /// <summary>
    /// Gets whether a run that matches needs this one. The run of a computed value is needed by the runs that depend on the value, directly or through
    /// other computed values, see <see cref="Current"/>. All others are only there for themselves.
    /// </summary>
    /// <param name="match">Says whether a run is one that counts. It gets no run of a computed value, and one with several ways to it can come more than once. It must not change a value.</param>
    /// <returns>Whether there is one.</returns>
    /// <remarks>
    /// With it, something that wakes a function again and again, such as a clock, finds out whether somebody still needs the answer. Nobody needs a
    /// computed value that no run has read, also when other code has asked for it.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="match"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The run belongs to another thread.</exception>
    public bool IsNeededBy(Predicate<Run> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        VerifyAccess();
        return !IsDisposed && Matches(match);
    }

    /// <summary>See <see cref="IsNeededBy"/>.</summary>
    internal virtual bool Matches(Predicate<Run> match) => match(this);

    /// <summary>
    /// Makes this run run at the next <see cref="Update"/>, whatever it has read.
    /// </summary>
    /// <remarks>In the run itself it causes another run after this one.</remarks>
    /// <exception cref="InvalidOperationException">The run belongs to another thread.</exception>
    public void Invalidate()
    {
        var context = ReactiveContext.Current;
        VerifyAccess(context);
        if (IsDisposed)
        {
            return;
        }

        _states |= States.Forced;
        Mark(new RunInvalidation(source: null, id: 0, context.Running));
    }

    /// <summary>
    /// Makes this run run at the next <see cref="Update"/>, because of a property that has changed. An <see cref="IRunNotifier"/> calls it.
    /// </summary>
    /// <param name="property">The property. It becomes the <see cref="RunInvalidation.Source"/>.</param>
    /// <remarks>In the run itself it causes another run after this one.</remarks>
    /// <exception cref="InvalidOperationException">The run belongs to another thread.</exception>
    public void Invalidate(Binding property)
    {
        var context = ReactiveContext.Current;
        VerifyAccess(context);
        if (IsDisposed)
        {
            return;
        }

        var reason = new RunInvalidation(property, context.Running);
        if (IsRunning && IsInvalid && !IsForced)
        {
            context.ReplaceReasonDuringRun(this, reason);
        }

        _states |= States.Forced;
        try
        {
            Mark(reason);
        }
        catch (Exception exception) when (context.TryKeep(exception))
        {
            // The object can have more runs to notify.
        }
    }

    /// <summary>Clears the invalid bit when posting to a host failed before the run was enqueued.</summary>
    internal void ClearInvalid() => _states &= ~States.Invalid;

    /// <summary>Remembers that the run has read something for which it has no link.</summary>
    internal void AddUnrecordedRead() => _states |= States.HasUnrecordedReads;

    /// <summary>
    /// Ends this run: it depends on nothing any more, and cannot run again. A run that runs goes on to its end.
    /// </summary>
    /// <exception cref="InvalidOperationException">The run belongs to another thread.</exception>
    public void Dispose()
    {
        VerifyAccess();
        if (!IsDisposed)
        {
            _states |= States.Disposed;
            if (NotificationCheck.IsEnabled)
            {
                NotificationCheck.Forget(this);
            }

            // While it runs or looks at its links, they are in use.
            if (!IsBusy)
            {
                RemoveLinks(0);
            }

            OnDisposed();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Describes this run in messages. By default the name of the type.
    /// </summary>
    /// <returns>The description.</returns>
    public override string ToString() => Diagnostics.Describe(GetType());

    /// <summary>
    /// Does the work. What it reads is recorded.
    /// </summary>
    protected abstract void Execute();

    /// <summary>
    /// Called once when a valid run becomes invalid, in the middle of a write. Remember here that the run has to run, or ask for a frame.
    /// </summary>
    /// <param name="invalidation">What has changed.</param>
    /// <remarks>
    /// This method must not run anything and must not write any value. A run that has changed a value which it had read is invalid at its
    /// end, and this method is called then.
    /// </remarks>
    protected virtual void OnInvalidated(in RunInvalidation invalidation)
    {
    }

    /// <summary>
    /// Called once when the run is disposed.
    /// </summary>
    protected virtual void OnDisposed()
    {
    }

    /// <summary>Marks this run after the change of a value that it has read, directly or through a computed value.</summary>
    internal void Mark(DispatcherObject? source, int id, Run? writer) => Mark(new RunInvalidation(source, id, writer));

    private void Mark(in RunInvalidation invalidation)
    {
        if ((_states & (States.Invalid | States.Disposed)) != 0)
        {
            return;
        }

        _states |= States.Invalid;
        if (IsBusy)
        {
            // It may read the value only now, or look at it now. The versions decide at the end.
            if (IsRunning)
            {
                ReactiveContext.Current.AddReasonDuringRun(this, invalidation);
            }

            return;
        }

        Tell(invalidation);
    }

    /// <summary>Tells whoever has the run that it has become invalid, and the listener of the thread.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Tell(in RunInvalidation invalidation)
    {
        if (ChangeListener.IsAnyStarted)
        {
            TellListener(invalidation);
            return;
        }

        OnInvalidated(invalidation);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TellListener(in RunInvalidation invalidation)
    {
        try
        {
            if (this is not ComputedRun)
            {
                ChangeListener.Woken(this, invalidation);
            }
        }
        finally
        {
            // Also when the listener throws: a run must not miss a change. The listener can have disposed or updated the run.
            if (IsInvalid && !IsDisposed)
            {
                OnInvalidated(invalidation);
            }
        }
    }

    /// <summary>Gets what this run has read, each value once: until now while it runs, otherwise in the last run.</summary>
    internal Binding[] GetReads()
        => IsDisposed ? [] : [.. _links.Take(IsRunning ? _cursor : _count).Select(static link => Diagnostics.GetBinding(link.Source, link.Id)).Distinct()];

    /// <summary>
    /// Gets a value indicating whether the run does not even have to look at its links. It has to when it is marked, when it is not
    /// connected, because then nobody marks it, and when a dispatcher has started or stopped since: what the run has read must belong
    /// to the one that runs.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private protected bool IsUpToDate(ReactiveContext context)
        => (_states & (States.Connected | States.Invalid | States.Forced)) == States.Connected && BelongsTo(context);

    /// <summary>Gets a value indicating whether the run has to run, and makes it valid otherwise.</summary>
    /// <param name="context">The context of the calling thread.</param>
    /// <param name="outer">The run that needs this one: it is running or looks at its links.</param>
    /// <param name="link">The first link whose value is another one.</param>
    private protected bool NeedsToRun(ReactiveContext context, Run? outer, out Link link)
    {
        link = default;
        return !IsUpToDate(context) && ((_states & States.Forced) != 0 || HasNewValue(context, outer, out link));
    }

    /// <summary>
    /// Looks for a link whose value is another one than the run has seen, in the order of the reads: what the run has read later may only
    /// make sense with the values before.
    /// </summary>
    private bool HasNewValue(ReactiveContext context, Run? outer, out Link newer)
    {
        // Before anything changes: another thread must not get to the state of a run that is in use.
        var isOther = !BelongsTo(context);
        Acquire(context);
        if (isOther && (_states & States.HasUnrecordedReads) != 0)
        {
            // It reads everything again, and what it reads belongs to the dispatcher then.
            newer = default;
            _states |= States.Invalid | States.Forced;
            return true;
        }

        // A change from here on marks the run again: the function of a computed value can start a loader, which writes something that this
        // run has looked at already.
        _states = (_states & ~States.Invalid) | States.Checking;
        var changes = context.Changes;
        _outer = outer;
        newer = default;
        try
        {
            for (_cursor = 0; _cursor < _count; _cursor++)
            {
                var link = _links[_cursor];
                var isReadable = true;
                int version;
                if (link.Source!.GetType() == typeof(BindableTable))
                {
                    var table = Unsafe.As<BindableTable>(link.Source);
                    table.ThreadOwner.Acquire(context);
                    version = table.GetEntry(link.Id).Version;
                }
                else
                {
                    var value = Unsafe.As<ReactiveValue>(link.Source);
                    isReadable = value.BringUpToDate(context, this);
                    version = value.Entry.Version;
                }

                // The function of a value that cannot be read has led here. This run has to run, and to find out that it reads itself.
                if (!isReadable || version != link.Seen)
                {
                    newer = link;
                    _states |= States.Invalid;
                    return true;
                }
            }

            // Nobody marks a run that is not connected, so any change can be one of its values.
            return IsInvalid || (!IsConnected && context.Changes != changes);
        }
        catch
        {
            // The run still has to run. It is not marked, so that the next change tells whoever has it to try again.
            _states = (_states & ~States.Invalid) | States.Forced;
            throw;
        }
        finally
        {
            _outer = null;
            _states &= ~States.Checking;
            if (IsDisposed)
            {
                RemoveLinks(0);
            }
        }
    }

    /// <summary>Runs, and records what is read.</summary>
    private protected void Start(ReactiveContext context, Run? outer)
    {
        Acquire(context);
        var (outerRunning, outerTracker) = (context.Running, context.Tracker);
        _outer = outer;
        _cursor = 0;
        _start = ++context.Clock;
        _states = (_states & ~(States.Invalid | States.Forced | States.HasUnrecordedReads)) | States.Running;
        if (NotificationCheck.IsEnabled)
        {
            NotificationCheck.Forget(this);
        }

        context.Running = this;
        context.Tracker = this;
        try
        {
            Execute();
        }
        finally
        {
            context.Running = outerRunning;
            context.Tracker = outerTracker;
            _outer = null;
            _states &= ~States.Running;
            End(context, outer);
        }
    }

    private void End(ReactiveContext context, Run? outer)
    {
        // What the last run has read and this one has not.
        RemoveLinks(IsDisposed ? 0 : _cursor);

        // A value was written meanwhile that this run has read, now or the last time.
        if (IsInvalid)
        {
            var reason = context.TakeReasonDuringRun(this);
            if (!IsDisposed && NeedsToRun(context, outer, out var link) && !IsDisposed)
            {
                // Without a link it has to run whatever it has read, such as after a write to a property whose object notifies it.
                Tell(link.Source is null ? reason : new RunInvalidation(link.Source, link.Id, reason.Writer));
            }
        }
    }

    /// <summary>
    /// Records a read that is the same as in the last run: nothing is written, except the version when it is another one.
    /// </summary>
    /// <returns><see langword="false"/> when the last run has read something else at this place.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadAgain(DispatcherObject source, ref SourceEntry entry)
    {
        var (links, cursor) = (_links, _cursor);
        if ((uint)cursor >= (uint)links.Length || !ReferenceEquals(links[cursor].Source, source))
        {
            return false;
        }

        ReadAgain(ref links[cursor], ref entry, cursor);
        return true;
    }

    /// <inheritdoc cref="TryReadAgain(DispatcherObject, ref SourceEntry)"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryReadAgain(BindableTable source, int id)
    {
        var (links, cursor) = (_links, _cursor);
        if ((uint)cursor >= (uint)links.Length || !ReferenceEquals(links[cursor].Source, source) || links[cursor].Id != id)
        {
            return false;
        }

        ReadAgain(ref links[cursor], ref source.GetEntry(id), cursor);
        return true;
    }

    /// <summary>Records a read that is another one than in the last run at this place.</summary>
    /// <param name="context">The context of the calling thread.</param>
    /// <param name="threadOwner">The object that says which thread can read the value.</param>
    /// <param name="source">The value.</param>
    /// <param name="id">The number of the property in a <see cref="BindableTable"/>.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void Read(ReactiveContext context, DispatcherObject threadOwner, DispatcherObject source, int id)
    {
        threadOwner.Acquire(context);
        if (IsDisposed)
        {
            return;
        }

        if (HasCreated(source, context))
        {
            // A new computed value can depend on something that was there before.
            if (source is ReactiveValue { Computation: { } function })
            {
                for (var i = 0; i < function._count; i++)
                {
                    var link = function._links[i];
                    Read(context, GetThreadOwner(link.Source!), link.Source!, link.Id);
                }
            }

            return;
        }

        ref var entry = ref SourceEntry.Get(source, id);
        var hint = entry.LastLink;
        if (IsLinkOf(hint, source, id))
        {
            if (hint < _cursor)
            {
                // Read before in this run. The version that it has seen first stays: what it has made from it is out of date after a write.
                return;
            }

            // The last run has read it later.
            SwapLinks(hint, _cursor);
            ReadAgain(ref _links[_cursor], ref entry, _cursor);
            return;
        }

        // The last run that has read the value is another one. When it has run inside of this one, this one may have a link all the same.
        // Two cases are left out, because they need a search for each value, and a second link changes no result: a link of the last run
        // further behind, and a computed value that no run reads, which is not among the readers of its inputs.
        if (context.Clock == _start || !HasReadInThisRun(source, id))
        {
            AddLink(source, id, ref entry, hint);
        }
    }

    /// <summary>
    /// Makes this run depend on what has led to it, when it reads a computed value whose function is busy around it. It cannot depend on
    /// this value, and has to run again when one of the functions between takes another way.
    /// </summary>
    internal void ReadInputsOfLoop(ReactiveContext context, ComputedRun function)
    {
        var visited = new HashSet<Run>();
        for (var run = this; !ReferenceEquals(run, function);)
        {
            run = run._outer ?? function;
            ReadStatesOf(run, run._cursor);
        }

        // What the functions have read before can depend on this run too. So the run gets no link to a computed value, which would make
        // both keep each other among the readers of their inputs, but one to each value that a computed value is made from.
        void ReadStatesOf(Run other, int count)
        {
            for (var i = 0; i < count; i++)
            {
                var link = other._links[i];
                if (link.Source is not ReactiveValue { Computation: { } input })
                {
                    Read(context, GetThreadOwner(link.Source!), link.Source!, link.Id);
                }
                else if (!input.IsBusy && visited.Add(input))
                {
                    ReadStatesOf(input, input._count);
                }
            }
        }
    }

    /// <summary>Gets the index of the link to a value that has this run as its only reader.</summary>
    /// <param name="source">The value.</param>
    /// <param name="id">The number of the property in a <see cref="BindableTable"/>.</param>
    /// <param name="hint">An index to try first.</param>
    internal int FindOnlyConnectedLink(DispatcherObject source, int id, int hint)
    {
        // The run can have other links to the value that are about to be connected.
        if (IsLinkOf(hint, source, id) && _links[hint].ReaderIndex == 0)
        {
            return hint;
        }

        for (var i = 0; i < _count; i++)
        {
            if (IsLinkOf(i, source, id) && _links[i].ReaderIndex == 0)
            {
                return i;
            }
        }

        throw new UnreachableException();
    }

    internal void SetReaderIndex(int linkIndex, int readerIndex) => _links[linkIndex].ReaderIndex = readerIndex;

    /// <summary>Adds this run to the readers of all that it has read, or removes it there.</summary>
    private protected void SetConnected(bool isConnected)
    {
        _states = isConnected ? _states | States.Connected : _states & ~States.Connected;
        Link changed = default;
        for (var i = 0; i < _count; i++)
        {
            ref var link = ref _links[i];
            if (isConnected)
            {
                ref var entry = ref SourceEntry.Get(link.Source!, link.Id);
                if (entry.Version != link.Seen)
                {
                    changed = link;
                }

                link.ReaderIndex = SourceEntry.AddReader(link.Source!, link.Id, this, i, entry.LastLink);
            }
            else
            {
                var readerIndex = link.ReaderIndex;
                link.ReaderIndex = Link.NotConnected;
                SourceEntry.RemoveReader(link.Source!, link.Id, readerIndex);
            }
        }

        // Nobody could mark the run when the value changed after it was read.
        if (changed.Source is not null)
        {
            Mark(changed.Source, changed.Id, writer: null);
        }
    }

    /// <summary>
    /// Checks that this run, and all runs around it, allow the write of a value.
    /// </summary>
    /// <param name="context">The context of the calling thread.</param>
    /// <param name="source">The value, or <see langword="null"/> when nobody has read it.</param>
    /// <param name="id">The number of the property in a <see cref="BindableTable"/>.</param>
    /// <param name="isCorrected">Whether a run may write the value after it has read it.</param>
    /// <param name="owner">The object that has the property.</param>
    /// <param name="property">The name of the property.</param>
    /// <exception cref="InvalidOperationException">One of the runs only reads, or has read the value before.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void VerifyWrite(ReactiveContext context, DispatcherObject? source, int id, bool isCorrected, object owner, string? property)
    {
        for (var run = this; run is not null; run = run._outer)
        {
            if (source is not null && run.HasCreated(source, context))
            {
                // The runs further out have created it too, in this sense.
                return;
            }

            if (run.IsPure)
            {
                throw new InvalidOperationException(
                    $"{Written()} is written in {run}, which must only read. {(run is ComputedRun ? "Compute the value from others, and write in an event handler or in a run." : run is FollowerRun ? "Read the value in the first function, and write in the second one." : "Write it in an earlier run.")}");
            }

            if (!isCorrected && source is not null && run.HasReadInThisRun(source, id))
            {
                throw new InvalidOperationException(ReferenceEquals(run, this)
                    ? $"{Written()} is written in {this}, which has read it before. What the run has made from the old value would be out of date. Read it with Peek(), write it before the read, or set IsCorrected to run again after the write."
                    : $"{Written()} is written in {this}, but {run}, which is running around it, has read it before. Read it with Peek() there, or set IsCorrected to run again after the write.");
            }
        }

        string Written() => property is null ? Diagnostics.Describe(owner) : Diagnostics.Describe(owner, property);
    }

    private static DispatcherObject GetThreadOwner(DispatcherObject source) => (source as BindableTable)?.ThreadOwner ?? source;

    /// <summary>Gets a value indicating whether an object was created since this run has started, by it or by a run inside it.</summary>
    internal bool HasCreated(DispatcherObject source, ReactiveContext context)
        => source.CreatedAt != 0 && (ulong)(source.CreatedAt - _start) <= (ulong)(context.Clock - _start);

    private bool HasReadInThisRun(DispatcherObject source, int id)
    {
        if (source is BindableTable table && !table.HasEntry(id))
        {
            return false;
        }

        ref var entry = ref SourceEntry.Get(source, id);
        if (entry.LastLink < _cursor && IsLinkOf(entry.LastLink, source, id))
        {
            return true;
        }

        switch (entry.Readers)
        {
            case null:
            case Run reader when !ReferenceEquals(reader, this):
                return false;

            case ReaderList list when list.Count < _cursor:
                return list.HasLinkBefore(this, _cursor);
        }

        for (var i = 0; i < _cursor; i++)
        {
            if (IsLinkOf(i, source, id))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsLinkOf(int index, DispatcherObject source, int id)
        => (uint)index < (uint)_count && ReferenceEquals(_links[index].Source, source) && _links[index].Id == id;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ReadAgain(ref Link link, ref SourceEntry entry, int index)
    {
        // Most runs read the same values as before: comparing is cheaper than writing.
        if (link.Seen != entry.Version)
        {
            link.Seen = entry.Version;
        }

        if (entry.LastLink != index)
        {
            entry.LastLink = index;
        }

        _cursor = index + 1;
    }

    private void AddLink(DispatcherObject source, int id, ref SourceEntry entry, int hint)
    {
        if (_count == _links.Length)
        {
            Array.Resize(ref _links, Math.Max(4, _count * 2));
        }

        var index = _cursor++;
        if (index < _count)
        {
            // The link of the last run that was here may still be read. It goes to the end.
            MoveLink(index, _count);
        }

        _count++;
        ref var link = ref _links[index];
        link = new Link(source, id, entry.Version);
        entry.LastLink = index;
        if (IsConnected)
        {
            link.ReaderIndex = SourceEntry.AddReader(source, id, this, index, hint);
        }
    }

    private void SwapLinks(int first, int second)
    {
        if (first == second)
        {
            return;
        }

        var link = _links[first];
        MoveLink(second, first);
        PlaceLink(link, second);
    }

    private void MoveLink(int from, int to) => PlaceLink(_links[from], to);

    private void PlaceLink(Link link, int index)
    {
        _links[index] = link;
        if (IsConnected)
        {
            SourceEntry.MoveLink(link.Source!, link.Id, link.ReaderIndex, index);
        }
        else
        {
            SourceEntry.Get(link.Source!, link.Id).LastLink = index;
        }
    }

    /// <summary>Removes the links from an index to the end.</summary>
    private void RemoveLinks(int start)
    {
        // From the end, so that the array is in order for the links that remain while one is removed.
        while (_count > start)
        {
            var link = _links[--_count];
            _links[_count] = default;
            if (IsConnected)
            {
                SourceEntry.RemoveReader(link.Source!, link.Id, link.ReaderIndex);
            }
        }

        if (start == 0 && IsDisposed)
        {
            _links = [];
        }
    }
}

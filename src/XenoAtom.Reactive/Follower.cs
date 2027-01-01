// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace XenoAtom.Reactive;

/// <summary>
/// Reads a value and tells a function each time when it is another one. All scheduling, loop detection and disposal live in this
/// non-generic base so that NativeAOT compiles only a few lines for each value type.
/// </summary>
internal abstract class FollowerRun : Run
{
    private Dispatcher? _dispatcher;
    private RunQueue? _queue;
    private readonly int _order;
    private protected Delegate? ReadDelegate;
    private protected Delegate? ChangedDelegate;
    private protected object? ComparerObject;
    private object? _sourceOwner;
    private BindingAccessor? _sourceAccessor;
    private bool _isPosted;
    private bool _isChained;
    private bool _suppressNext;
    private int _wave;
    private int _rounds;
    private long _externalChanges;
    private bool _hasPendingNotification;

    protected FollowerRun(
        Dispatcher? dispatcher,
        RunQueue? queue,
        int order,
        Delegate? read,
        Delegate changed,
        object? comparer,
        object? sourceOwner,
        BindingAccessor? sourceAccessor)
    {
        _dispatcher = dispatcher;
        _queue = queue;
        _order = order;
        ReadDelegate = read;
        ChangedDelegate = changed;
        ComparerObject = comparer;
        _sourceOwner = sourceOwner;
        _sourceAccessor = sourceAccessor;
        if (dispatcher is not null)
        {
            TryAcquire(dispatcher);
        }
    }

    public sealed override int Order => _order;

    public sealed override bool IsPure => true;

    private protected bool HasValue { get; set; }

    private protected bool HasSource => _sourceAccessor is not null;

    private protected bool ShouldStoreNext => !_suppressNext;

    public sealed override string ToString() => ChangedDelegate is { } changed ? Diagnostics.Describe(changed) : base.ToString();

    /// <summary>Posts the first turn to a host that runs <see cref="_dispatcher"/>.</summary>
    internal bool TryPostInitial(DispatcherHost host)
    {
        var enqueued = false;
        _isPosted = true;
        try
        {
            return host.TryPost(PostedAction.CreateFollower(this), _dispatcher, out enqueued);
        }
        finally
        {
            if (!enqueued)
            {
                _isPosted = false;
            }
        }
    }

    /// <summary>Runs one turn of a follower on a <see cref="Dispatcher"/>.</summary>
    internal void RunInTurn()
    {
        _isPosted = false;
        var dispatcher = _dispatcher;
        var wasChained = _isChained;
        _isChained = false;

        try
        {
            var context = ReactiveContext.Current;
            if (IsDisposed || dispatcher is null || !ReferenceEquals(context.Dispatcher, dispatcher))
            {
                return;
            }

            var wave = dispatcher.CurrentFollowerWave;
            var externalChanges = context.Changes - context.FollowerChanges;
            if (!wasChained || _wave != wave || _externalChanges != externalChanges)
            {
                // A change from outside since the last turn of this follower is no round of a loop.
                _wave = wave;
                _externalChanges = externalChanges;
                _rounds = 0;
            }

            var atLimit = _rounds >= dispatcher.MaxRounds;
            _suppressNext = atLimit;
            bool updated;
            try
            {
                updated = Update();
            }
            finally
            {
                _suppressNext = false;
            }

            if (!updated || IsDisposed || !_hasPendingNotification)
            {
                return;
            }

            _hasPendingNotification = false;
            if (atLimit)
            {
                dispatcher.ReportLoop(this);
                return;
            }

            _rounds++;
            var previousFollower = context.ActiveDispatcherFollower;
            externalChanges = context.Changes - context.FollowerChanges;
            context.ActiveDispatcherFollower = this;
            using (context.LeaveRuns())
            {
                try
                {
                    Notify();
                }
                finally
                {
                    context.FollowerChanges = context.Changes - externalChanges;
                    context.ActiveDispatcherFollower = previousFollower;
                }
            }
        }
        finally
        {
            if (wasChained && dispatcher is not null)
            {
                dispatcher.RemoveChainedFollower();
            }
        }
    }

    /// <summary>Calls the function of a follower that ran in a <see cref="RunQueue"/>, outside of the reading run.</summary>
    internal void NotifyIfPending()
    {
        if (IsDisposed || !_hasPendingNotification)
        {
            return;
        }

        _hasPendingNotification = false;
        var context = ReactiveContext.Current;
        var previousFollower = context.ActiveQueueFollower;
        context.ActiveQueueFollower = this;
        using (context.LeaveRuns())
        {
            try
            {
                Notify();
            }
            finally
            {
                context.ActiveQueueFollower = previousFollower;
            }
        }
    }

    /// <summary>Called when the host stops while a turn of this follower is still in its queue.</summary>
    internal void Abandon()
    {
        _isPosted = false;
        _isChained = false;
        _rounds = 0;
        Dispose();
    }

    protected sealed override void Execute()
    {
        if (ReadNext())
        {
            _hasPendingNotification = true;
        }
    }

    protected sealed override void OnInvalidated(in RunInvalidation invalidation)
    {
        if (_queue is { } queue)
        {
            queue.Enqueue(this, invalidation);
            return;
        }

        var dispatcher = _dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        if (!dispatcher.IsRunning)
        {
            // A stopped dispatcher never runs again, so detach this follower from its sources.
            Dispose();
            return;
        }

        var context = ReactiveContext.Current;
        var isChainedHere = false;
        if (context.ActiveDispatcherFollower is { } active && ReferenceEquals(active._dispatcher, dispatcher))
        {
            var writer = invalidation.Writer ?? active;
            dispatcher.RecordFollowerCause(this, invalidation.Writer is not null ? invalidation : new RunInvalidation(invalidation.Source, writer));
            if (!_isChained)
            {
                _isChained = true;
                isChainedHere = true;
                dispatcher.AddChainedFollower();
            }
        }

        TryPost(isChainedHere);
    }

    protected sealed override void OnDisposed()
    {
        ReleaseChained();
        _dispatcher = null;
        _queue = null;
        ReadDelegate = null;
        ChangedDelegate = null;
        ComparerObject = null;
        _sourceOwner = null;
        _sourceAccessor = null;
        _hasPendingNotification = false;
        Clear();
    }

    /// <summary>Releases all references after a constant source has delivered its one call.</summary>
    private protected void ReleaseConstant()
    {
        ChangedDelegate = null;
        ComparerObject = null;
        _dispatcher = null;
        _queue = null;
    }

    /// <summary>Reads the binding source into a slot when the follower follows a binding or source.</summary>
    private protected bool TryReadSource(BindableSlot slot)
    {
        if (_sourceAccessor is null)
        {
            return false;
        }

        _sourceAccessor.ReadTo(ReactiveContext.Current, _sourceOwner!, slot);
        return true;
    }

    /// <summary>Reads the next value and returns whether it differs from the last notified one.</summary>
    protected abstract bool ReadNext();

    /// <summary>Commits the pending value and calls the user's function.</summary>
    protected abstract void Notify();

    /// <summary>Releases value references held by the typed follower after disposal.</summary>
    protected abstract void Clear();

    private void TryPost(bool undoChainedOnFailure)
    {
        if (_isPosted || _dispatcher is not { Host: { } host })
        {
            if (undoChainedOnFailure)
            {
                ReleaseChained();
            }

            return;
        }

        var enqueued = false;
        _isPosted = true;
        try
        {
            host.TryPost(PostedAction.CreateFollower(this), _dispatcher, out enqueued);
        }
        catch when (!enqueued)
        {
            // GetPostContext threw before enqueueing: leave the run valid so a later change can retry.
            ClearInvalid();
            throw;
        }
        finally
        {
            if (!enqueued)
            {
                _isPosted = false;
                if (undoChainedOnFailure)
                {
                    ReleaseChained();
                }
            }
        }
    }

    private void ReleaseChained()
    {
        if (_isChained && _dispatcher is { } dispatcher)
        {
            _isChained = false;
            dispatcher.RemoveChainedFollower();
        }
    }
}

/// <inheritdoc/>
internal sealed class ValueFollower<T> : FollowerRun
{
    private T _value = default!;
    private T _next;

    public ValueFollower(
        Dispatcher? dispatcher,
        RunQueue? queue,
        int order,
        Func<T>? read,
        Action<T> changed,
        IEqualityComparer<T>? comparer,
        object? sourceOwner,
        BindingAccessor? sourceAccessor,
        T initial)
        : base(dispatcher, queue, order, read, changed, comparer, sourceOwner, sourceAccessor)
    {
        _next = initial;
    }

    protected override bool ReadNext()
    {
        T next = default!;
        if (ReadDelegate is { } read)
        {
            next = Unsafe.As<Func<T>>(read)();
        }
        else if (!TryReadSource(BindableSlot.Of(ref next)))
        {
            return !HasValue;
        }

        if (IsDisposed)
        {
            return false;
        }

        if (HasValue && (ComparerObject is { } comparer ? Unsafe.As<IEqualityComparer<T>>(comparer).Equals(_value, next) : EqualityComparer<T>.Default.Equals(_value, next)))
        {
            return false;
        }

        if (IsDisposed)
        {
            return false;
        }

        if (ShouldStoreNext)
        {
            _next = next;
        }

        return true;
    }

    protected override void Notify()
    {
        var changed = ChangedDelegate;
        if (changed is null)
        {
            return;
        }

        var value = _next;
        _next = default!;
        HasValue = true;
        if (ReadDelegate is null && !HasSource)
        {
            // A constant source never changes again, so keep nothing alive after its one call.
            ReleaseConstant();
        }
        else
        {
            _value = value;
        }

        Unsafe.As<Action<T>>(changed)(value);
    }

    protected override void Clear()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            _value = default!;
            _next = default!;
        }
    }
}

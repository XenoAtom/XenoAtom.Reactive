// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// An action that waits in the queue of a <see cref="DispatcherHost"/>.
/// </summary>
public readonly unsafe struct PostedAction
{
    private readonly delegate*<object, object?, void> _invoke;
    private readonly object _action;
    private readonly object? _state;

    internal PostedAction(Action action)
    {
        _invoke = &InvokeAction;
        _action = action;

        static void InvokeAction(object action, object? state) => ((Action)action)();
    }

    internal PostedAction(SendOrPostCallback callback, object? state)
    {
        _invoke = &InvokeCallback;
        _action = callback;
        _state = state;

        static void InvokeCallback(object action, object? state) => ((SendOrPostCallback)action)(state);
    }

    internal PostedAction(PostedInvocation invocation)
    {
        _invoke = &InvokeInvocation;
        _action = invocation;

        static void InvokeInvocation(object action, object? state) => ((PostedInvocation)action).Run();
    }

    private PostedAction(delegate*<object, object?, void> invoke, object action, object? state, object? context)
    {
        _invoke = invoke;
        _action = action;
        _state = state;
        Context = context;
    }

    /// <summary>
    /// Gets what <see cref="DispatcherHost.GetPostContext"/> returned when the action was posted.
    /// </summary>
    public object? Context { get; }

    /// <summary>
    /// Gets a value indicating whether the action only brings the last value of a <see cref="LiveState{T}"/>. A host can keep such an action for a short time
    /// and run it later in one of its turns, for example with the next frame of a display.
    /// </summary>
    /// <remarks>
    /// The state posts nothing more until the action has run, however often another thread writes the value, and the action brings the last one. A read gets the
    /// value from before until then. So a host that runs actions which were posted later should run this one first: they may expect the new value.
    /// </remarks>
    public bool IsLiveUpdate => ReferenceEquals(_action, LiveUpdate.Marker);

    /// <summary>
    /// Runs the action.
    /// </summary>
    public void Invoke()
    {
        if (_invoke is not null)
        {
            _invoke(_action, _state);
        }
    }

    internal static PostedAction Create<TState>(Action<TState> action, TState state)
    {
        return new PostedAction(&InvokeWithState, action, state, context: null);

        static void InvokeWithState(object action, object? state) => ((Action<TState>)action)((TState)state!);
    }

    internal static PostedAction CreateLiveUpdate(ILiveValue value)
    {
        return new PostedAction(&Publish, LiveUpdate.Marker, value, context: null);

        static void Publish(object action, object? value) => ((ILiveValue)value!).Publish();
    }

    internal static PostedAction CreateFollower(FollowerRun follower)
    {
        return new PostedAction(&RunFollower, FollowerUpdate.Marker, follower, context: null);

        static void RunFollower(object action, object? follower) => ((FollowerRun)follower!).RunInTurn();
    }

    internal PostedAction WithContext(object? context) => new(_invoke, _action, _state, context);

    /// <summary>Ends an action that somebody waits for on this run of the host, which is over.</summary>
    /// <returns><see langword="false"/> for any other action, which stays in the queue of the host.</returns>
    internal bool TryAbandon()
    {
        switch (_action)
        {
            case PostedInvocation invocation:
                invocation.Cancel();
                return true;

            case SendOrPostCallback callback:
                // The rest of a method after an await. It goes on on another thread, because it may have resources to free.
                ThreadPool.QueueUserWorkItem(static posted => posted.Callback(posted.State), (Callback: callback, State: _state), preferLocal: false);
                return true;

            case var action when ReferenceEquals(action, FollowerUpdate.Marker):
                ((FollowerRun)_state!).Abandon();
                return true;

            default:
                return false;
        }
    }
}

/// <summary>A value that other threads write.</summary>
internal interface ILiveValue
{
    /// <summary>In a turn of the loop: takes the last value and marks what has read the one before.</summary>
    void Publish();
}

/// <summary>Stands in a <see cref="PostedAction"/> for the action that publishes an <see cref="ILiveValue"/>.</summary>
internal static class LiveUpdate
{
    public static readonly object Marker = new();
}

/// <summary>Stands in a <see cref="PostedAction"/> for one turn of a <see cref="FollowerRun"/>.</summary>
internal static class FollowerUpdate
{
    public static readonly object Marker = new();
}

/// <summary>A function that a caller waits for.</summary>
internal abstract class PostedInvocation
{
    public abstract void Run();

    public abstract void Cancel();
}

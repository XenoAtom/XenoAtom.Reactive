// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;

namespace XenoAtom.Reactive;

/// <summary>
/// The loop of an app, as the dispatcher sees it: a queue of actions, and a way to wake the loop.
/// </summary>
/// <remarks>
/// <para>
/// The library has no loop. How it waits, for the input of a terminal, for the events of a window or for a signal, is the matter of
/// the app. It calls <see cref="Start"/>, then <see cref="RunPosted"/> in each turn, then <see cref="Stop"/>, all on one thread:
/// </para>
/// <code>
/// sealed class SignalLoop : DispatcherHost
/// {
///     private readonly AutoResetEvent _signal = new(false);
///     private bool _isDone;
///
///     public void Run()
///     {
///         Start();
///         try
///         {
///             while (true)
///             {
///                 RunPosted();
///                 if (_isDone) break;
///                 _signal.WaitOne();
///             }
///         }
///         finally
///         {
///             Stop();
///         }
///     }
///
///     public void Quit() => Post(() => _isDone = true);
///
///     protected override void Wake() => _signal.Set();
/// }
/// </code>
/// <para>
/// The queue belongs to the host: an action can be posted before the host starts, and one that it did not get to waits for the next
/// start. The dispatcher belongs to one run of the host.
/// </para>
/// </remarks>
public abstract class DispatcherHost
{
    private readonly Lock _lock = new();

    // Posts go into one list while the loop runs the other one, so the loop takes the lock once for each turn.
    private List<PostedAction> _posted = [];
    private List<PostedAction> _running = [];
    private int _next;

    // Something is posted, but the last Wake has thrown.
    private bool _hasFailedToWake;
    private volatile Dispatcher? _dispatcher;

    /// <summary>
    /// Gets the dispatcher of the thread that this host runs on, or <see langword="null"/> when it does not run. Any thread can read it.
    /// </summary>
    public Dispatcher? Dispatcher => _dispatcher;

    /// <summary>
    /// Runs an action in the loop. Any thread can call it, also before the host starts.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        TryPost(new PostedAction(action), dispatcher: null);
    }

    /// <summary>
    /// Runs an action in the loop. Any thread can call it, also before the host starts.
    /// </summary>
    /// <typeparam name="TState">The type of the state.</typeparam>
    /// <param name="action">The action. It needs no closure when it gets all it needs from <paramref name="state"/>.</param>
    /// <param name="state">What the action gets.</param>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    /// <remarks>It allocates nothing when the state is a reference and the action is static. A state that is a value is boxed.</remarks>
    public void Post<TState>(Action<TState> action, TState state)
    {
        ArgumentNullException.ThrowIfNull(action);
        TryPost(PostedAction.Create(action, state), dispatcher: null);
    }

    /// <summary>
    /// Starts to run on the calling thread. Its dispatcher works from now on, and an <see langword="await"/> comes back to it.
    /// </summary>
    /// <exception cref="InvalidOperationException">This host runs already, or another one runs on this thread.</exception>
    protected void Start()
    {
        var dispatcher = Dispatcher.Current;
        if (dispatcher.IsRunning)
        {
            throw new InvalidOperationException("Another host runs on this thread. A thread can run one at a time.");
        }

        lock (_lock)
        {
            if (_dispatcher is not null)
            {
                throw new InvalidOperationException("This host runs already.");
            }

            // Other threads post to it as soon as they see it.
            dispatcher.Start(this);
            _dispatcher = dispatcher;
        }
    }

    /// <summary>
    /// Ends the run on the calling thread. Nothing happens when this host does not run.
    /// </summary>
    /// <remarks>
    /// All objects that belonged to the dispatcher are free. A task of <see cref="Dispatcher.InvokeAsync(Action)"/> that is still
    /// waiting is canceled, and a method that is still waiting to go on after an <see langword="await"/> goes on on another thread.
    /// Other actions stay in the queue for the next <see cref="Start"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">This host runs on another thread.</exception>
    protected void Stop()
    {
        var dispatcher = _dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        dispatcher.VerifyAccess();
        List<PostedAction> remaining;
        lock (_lock)
        {
            // From here on nobody can post to the dispatcher.
            _dispatcher = null;
            remaining = [.. _running[_next..], .. _posted];
            _running.Clear();
            _next = 0;
            _posted.Clear();
        }

        dispatcher.Stop();
        remaining.RemoveAll(static posted => posted.TryAbandon());
        if (remaining.Count > 0)
        {
            lock (_lock)
            {
                _posted.InsertRange(0, remaining);
            }
        }
    }

    /// <summary>
    /// Runs what was posted before this call. What an action posts itself runs in the next turn, for which the loop is awake already.
    /// </summary>
    /// <returns><see langword="true"/> when something ran.</returns>
    /// <remarks>
    /// An exception of an action comes out of this method. The actions behind it stay in the queue, and the loop is awake for them, so
    /// a host can report the exception and go on.
    /// </remarks>
    /// <exception cref="InvalidOperationException">This host does not run, or runs on another thread.</exception>
    protected bool RunPosted()
    {
        var dispatcher = _dispatcher;
        if (dispatcher is null)
        {
            Reactive.Dispatcher.ThrowNotRunning();
        }

        dispatcher.VerifyAccess();
        lock (_lock)
        {
            if (_running.Count == 0)
            {
                (_running, _posted) = (_posted, _running);
            }
            else
            {
                // An exception has left the rest of a turn, or an action calls this method. The loop is not woken again for what was
                // posted since, so it has to run now too.
                _running.AddRange(_posted);
                _posted.Clear();
            }
        }

        if (_next == _running.Count)
        {
            return false;
        }

        try
        {
            while (_next < _running.Count)
            {
                Run(_running[_next++]);
            }
        }
        finally
        {
            if (_next < _running.Count)
            {
                Wake();
            }
            else
            {
                // Also after an exception of the last one. What has run must not stay in memory while the loop waits.
                _running.Clear();
                _next = 0;
            }
        }

        return true;
    }

    /// <summary>
    /// Runs an action that was posted.
    /// </summary>
    /// <param name="action">The action. An override has to call <see cref="PostedAction.Invoke"/>.</param>
    protected virtual void Run(PostedAction action) => action.Invoke();

    /// <summary>
    /// Makes the loop call <see cref="RunPosted"/> soon, also when it is waiting. Any thread can call it.
    /// </summary>
    /// <remarks>
    /// It is called once for all actions that are posted before the next <see cref="RunPosted"/>. So a loop that was awake must not wait
    /// again before it has called <see cref="RunPosted"/>.
    /// </remarks>
    protected abstract void Wake();

    /// <summary>
    /// Gets something about the caller that <see cref="Run"/> needs, on the thread that posts an action. By default nothing.
    /// </summary>
    /// <returns>The value for <see cref="PostedAction.Context"/>.</returns>
    /// <remarks>
    /// An exception comes out of the post, and the action is not in the queue. Only the new value of a <see cref="LiveState{T}"/> or an
    /// <see cref="AsyncState{T}"/> is in the queue all the same, without a context, because nobody may post it again.
    /// </remarks>
    protected virtual object? GetPostContext() => null;

    /// <summary>Adds an action to the queue.</summary>
    /// <param name="action">The action.</param>
    /// <param name="dispatcher">The dispatcher that has to run for this action, or <see langword="null"/> when it can wait for the next start.</param>
    /// <returns><see langword="false"/> when the dispatcher does not run.</returns>
    internal bool TryPost(PostedAction action, Dispatcher? dispatcher) => TryPost(action, dispatcher, out _);

    /// <summary>Adds an action to the queue, and reports whether it was added before waking the loop.</summary>
    internal bool TryPost(PostedAction action, Dispatcher? dispatcher, out bool enqueued)
        => TryEnqueue(AddContext(action), dispatcher, out enqueued);

    /// <summary>
    /// Adds an action that brings a new value to the queue, also when <see cref="GetPostContext"/> throws: nobody may post it again. The exception comes out
    /// afterwards, like one of <see cref="Wake"/>. Nothing happens when the dispatcher does not run.
    /// </summary>
    internal void PostValue(PostedAction action, Dispatcher dispatcher)
    {
        PostedAction actionWithContext;
        try
        {
            actionWithContext = AddContext(action);
        }
        catch
        {
            TryEnqueue(action, dispatcher, out _);
            throw;
        }

        TryEnqueue(actionWithContext, dispatcher, out _);
    }

    private PostedAction AddContext(PostedAction action) => GetPostContext() is { } context ? action.WithContext(context) : action;

    private bool TryEnqueue(PostedAction action, Dispatcher? dispatcher, out bool enqueued)
    {
        enqueued = false;
        bool needsWake;
        lock (_lock)
        {
            if (dispatcher is not null && !ReferenceEquals(_dispatcher, dispatcher))
            {
                return false;
            }

            needsWake = _posted.Count == 0 || _hasFailedToWake;
            _hasFailedToWake = false;
            _posted.Add(action);
            enqueued = true;
        }

        if (needsWake)
        {
            WakeForPost();
        }

        return true;
    }

    private void WakeForPost()
    {
        try
        {
            Wake();
        }
        catch
        {
            lock (_lock)
            {
                _hasFailedToWake = true;
            }

            throw;
        }
    }
}

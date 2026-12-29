// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace XenoAtom.Reactive;

/// <summary>
/// The way to the thread of an app: it runs actions there, and brings an <see langword="await"/> back to it.
/// </summary>
/// <remarks>
/// <para>
/// Each thread has a dispatcher, see <see cref="Current"/>. It is of use while a <see cref="DispatcherHost"/> runs on the thread, for
/// one run of it: a dispatcher kept from an app that has ended never reaches the next one.
/// </para>
/// <para>
/// Every member except <see cref="Current"/> can be used from any thread.
/// </para>
/// </remarks>
public sealed class Dispatcher
{
    private const string NotRunningMessage = "Nothing runs on this dispatcher: its host has not started or has stopped. Another thread reaches a host through DispatcherHost.Dispatcher, not through Dispatcher.Current, which is the dispatcher of the calling thread.";

    private readonly int _threadId;
    private volatile DispatcherHost? _host;
    private DispatcherSynchronizationContext? _synchronizationContext;
    private SynchronizationContext? _previousSynchronizationContext;

    private Dispatcher(int threadId) => _threadId = threadId;

    /// <summary>
    /// Gets the dispatcher of the calling thread.
    /// </summary>
    /// <remarks>On a worker thread this is the dispatcher of the worker, on which nothing runs, and not the one of the app.</remarks>
    public static Dispatcher Current
    {
        get
        {
            var context = ReactiveContext.Current;
            return context.CurrentDispatcher ??= new Dispatcher(Environment.CurrentManagedThreadId);
        }
    }

    /// <summary>
    /// Gets a value indicating whether a host runs on this dispatcher.
    /// </summary>
    public bool IsRunning => _host is not null;

    /// <summary>
    /// Gets the host that runs on this dispatcher, or <see langword="null"/>.
    /// </summary>
    public DispatcherHost? Host => _host;

    /// <summary>
    /// Creates a dispatcher that belongs to no thread, and on which nothing can run.
    /// </summary>
    /// <returns>The dispatcher.</returns>
    /// <remarks>It is a marker for <see cref="DispatcherObject.Unowned"/>.</remarks>
    public static Dispatcher CreateUnbound() => new(threadId: 0);   // managed thread ids start at 1

    /// <summary>
    /// Gets a value indicating whether the calling thread is the one of this dispatcher.
    /// </summary>
    /// <returns><see langword="true"/> on the thread of this dispatcher.</returns>
    public bool CheckAccess() => Environment.CurrentManagedThreadId == _threadId;

    /// <summary>
    /// Throws when the calling thread is not the one of this dispatcher.
    /// </summary>
    /// <exception cref="InvalidOperationException">The calling thread is another one.</exception>
    public void VerifyAccess()
    {
        if (!CheckAccess())
        {
            throw new InvalidOperationException("This thread is not the one of the dispatcher. Use Post or InvokeAsync to get there.");
        }
    }

    /// <summary>
    /// Runs an action on the thread of this dispatcher, after what was posted before.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Nothing runs on this dispatcher.</exception>
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Post(new PostedAction(action));
    }

    /// <summary>
    /// Runs an action on the thread of this dispatcher, after what was posted before.
    /// </summary>
    /// <typeparam name="TState">The type of the state.</typeparam>
    /// <param name="action">The action. It needs no closure when it gets all it needs from <paramref name="state"/>.</param>
    /// <param name="state">What the action gets.</param>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Nothing runs on this dispatcher.</exception>
    /// <remarks>It allocates nothing when the state is a reference and the action is static. A state that is a value is boxed.</remarks>
    public void Post<TState>(Action<TState> action, TState state)
    {
        ArgumentNullException.ThrowIfNull(action);
        Post(PostedAction.Create(action, state));
    }

    /// <summary>
    /// Runs an action on the thread of this dispatcher and tells when it is done.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <returns>A task that ends with the action, and with its exception.</returns>
    /// <remarks>
    /// On the thread of this dispatcher the action runs at once. The task is canceled when the host stops before the action could run.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Nothing runs on this dispatcher.</exception>
    public Task InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return Invoke(new Invocation<object?>(() =>
        {
            action();
            return null;
        }));
    }

    /// <summary>
    /// Runs a function on the thread of this dispatcher and returns its result.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="function">The function.</param>
    /// <returns>A task with the result of the function, or with its exception.</returns>
    /// <inheritdoc cref="InvokeAsync(Action)" path="/remarks"/>
    /// <exception cref="ArgumentNullException"><paramref name="function"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Nothing runs on this dispatcher.</exception>
    public Task<T> InvokeAsync<T>(Func<T> function)
    {
        ArgumentNullException.ThrowIfNull(function);
        return Invoke(new Invocation<T>(function));
    }

    /// <summary>
    /// Starts an asynchronous function on the thread of this dispatcher and tells when it is done.
    /// </summary>
    /// <param name="function">The function. After each <see langword="await"/> it goes on on the thread of this dispatcher.</param>
    /// <returns>A task that ends with the one of the function.</returns>
    /// <inheritdoc cref="InvokeAsync(Action)" path="/remarks"/>
    /// <exception cref="ArgumentNullException"><paramref name="function"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Nothing runs on this dispatcher.</exception>
    public Task InvokeAsync(Func<Task> function)
    {
        ArgumentNullException.ThrowIfNull(function);
        return Invoke(new Invocation<Task>(function)).Unwrap();
    }

    /// <summary>
    /// Starts an asynchronous function on the thread of this dispatcher and returns its result.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="function">The function. After each <see langword="await"/> it goes on on the thread of this dispatcher.</param>
    /// <returns>A task with the result of the function, or with its exception.</returns>
    /// <inheritdoc cref="InvokeAsync(Action)" path="/remarks"/>
    /// <exception cref="ArgumentNullException"><paramref name="function"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Nothing runs on this dispatcher.</exception>
    public Task<T> InvokeAsync<T>(Func<Task<T>> function)
    {
        ArgumentNullException.ThrowIfNull(function);
        return Invoke(new Invocation<Task<T>>(function)).Unwrap();
    }

    /// <summary>Makes a host run on this dispatcher.</summary>
    internal void Start(DispatcherHost host)
    {
        var context = ReactiveContext.Current;
        Debug.Assert(ReferenceEquals(context.CurrentDispatcher, this) && _host is null);
        _host = host;
        context.Dispatcher = this;
        context.Changes++;
        _previousSynchronizationContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_synchronizationContext = new DispatcherSynchronizationContext(this));
    }

    /// <summary>Ends the run of the host. The next one on this thread gets another dispatcher.</summary>
    internal void Stop()
    {
        var context = ReactiveContext.Current;
        Debug.Assert(ReferenceEquals(context.Dispatcher, this));
        _host = null;
        context.Dispatcher = null;
        context.CurrentDispatcher = null;

        // From here on other threads can change the values, so nobody can rely on what was compared before.
        context.Changes++;

        // An app that has set another one meanwhile keeps it.
        if (ReferenceEquals(SynchronizationContext.Current, _synchronizationContext))
        {
            SynchronizationContext.SetSynchronizationContext(_previousSynchronizationContext);
        }

        _previousSynchronizationContext = null;
    }

    [DoesNotReturn]
    internal static void ThrowNotRunning() => throw new InvalidOperationException(NotRunningMessage);

    private void Post(PostedAction action)
    {
        if (_host is not { } host || !host.TryPost(action, this))
        {
            ThrowNotRunning();
        }
    }

    private Task<T> Invoke<T>(Invocation<T> invocation)
    {
        if (IsRunning && CheckAccess())
        {
            invocation.Run();
        }
        else
        {
            Post(new PostedAction(invocation));
        }

        return invocation.Task;
    }

    /// <summary>A function that a caller waits for. The host cancels it when it stops before.</summary>
    private sealed class Invocation<T>(Func<T> function) : PostedInvocation
    {
        private readonly TaskCompletionSource<T> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<T> Task => _completion.Task;

        public override void Run()
        {
            T result;
            try
            {
                result = function();
            }
            catch (OperationCanceledException exception)
            {
                _completion.SetCanceled(exception.CancellationToken);
                return;
            }
            catch (Exception exception)
            {
                _completion.SetException(exception);
                return;
            }

            _completion.SetResult(result);
        }

        public override void Cancel() => _completion.TrySetCanceled();
    }
}

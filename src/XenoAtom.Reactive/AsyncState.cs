// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// A value that takes time to load.
/// </summary>
/// <typeparam name="T">The type of the value.</typeparam>
/// <remarks>
/// <code>
/// var log = new AsyncState&lt;string&gt;(cancel => client.ReadLogAsync(cancel));
/// </code>
/// <para>
/// The load starts with the first read of <see cref="Value"/>, which is <see cref="Loading"/> until the first result is there. Then what
/// has read it runs again. An exception of the loader is a value too.
/// </para>
/// <para>
/// The loader runs outside of the run that reads the value, so the run does not depend on what the loader reads. Call
/// <see cref="Reload"/> to load again: the value stays until the next result is there, and <see cref="IsLoading"/> tells about the load.
/// </para>
/// </remarks>
public sealed class AsyncState<T> : IDisposable
{
    private readonly Func<CancellationToken, Task<T>> _load;

    // What runs read. The two belong to the same thread, and change together.
    private readonly Part<AsyncValue<T>> _value;
    private readonly Part<bool> _isLoading;
    private readonly Lock _lock = new();

    // The next three are used under the lock: the load that counts, and what the two values do not say yet.
    private CancellationTokenSource? _current;
    private AsyncValue<T>? _result;
    private bool _hasNews;
    private bool _isStarted;
    private bool _isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="AsyncState{T}"/> class.
    /// </summary>
    /// <param name="load">Loads the value. Its token is canceled when the result is not needed any more.</param>
    /// <exception cref="ArgumentNullException"><paramref name="load"/> is <see langword="null"/>.</exception>
    public AsyncState(Func<CancellationToken, Task<T>> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        _load = load;
        _value = new Part<AsyncValue<T>>(this, nameof(Value), Loading.Instance);
        _isLoading = new Part<bool>(this, nameof(IsLoading), true);
    }

    /// <summary>
    /// Gets the value: <see cref="Loading"/> before the first result, then the last result or the last exception of the loader. The first
    /// read starts the load.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value belongs to another thread.</exception>
    public AsyncValue<T> Value
    {
        get
        {
            var context = ReactiveContext.Current;
            Start(context);
            return _value.Read(context);
        }
    }

    /// <summary>
    /// Gets a value indicating whether a load is running, the first one or one of <see cref="Reload"/>. The first read starts the load.
    /// </summary>
    /// <remarks>
    /// <see cref="AsyncValue{T}.IsLoading"/> of the value is only <see langword="true"/> before the first result.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The value belongs to another thread.</exception>
    public bool IsLoading
    {
        get
        {
            var context = ReactiveContext.Current;
            Start(context);
            return _isLoading.Read(context);
        }
    }

    /// <summary>
    /// Gets the value without making the current run depend on it. The first read starts the load.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The value belongs to another thread.</exception>
    public AsyncValue<T> Peek()
    {
        using (Run.Untracked())
        {
            return Value;
        }
    }

    /// <summary>
    /// Loads the value again, and cancels a load that is running. The value stays as it is until the result is there, and
    /// <see cref="IsLoading"/> is <see langword="true"/> meanwhile.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The object is disposed.</exception>
    /// <exception cref="InvalidOperationException">
    /// The value belongs to another thread, or the current run cannot write it: it only reads, or has read the value or
    /// <see cref="IsLoading"/> before.
    /// </exception>
    /// <exception cref="AggregateException">A callback of the token of the canceled load has thrown.</exception>
    public void Reload()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        var context = ReactiveContext.Current;
        _value.VerifyWrite(context);
        _isLoading.VerifyWrite(context);
        _isStarted = true;
        Load(context);
    }

    /// <summary>
    /// Cancels a load that is running. The value stays as it is, and <see cref="IsLoading"/> becomes <see langword="false"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value belongs to another thread.</exception>
    /// <exception cref="AggregateException">A callback of the token of the canceled load has thrown.</exception>
    public void Dispose()
    {
        _value.VerifyAccess();
        _isDisposed = true;
        CancellationTokenSource? previous;
        lock (_lock)
        {
            (previous, _current) = (_current, null);

            // The two values do not change now: a run can dispose what it has read.
            _hasNews = true;
        }

        try
        {
            previous?.Cancel();
        }
        finally
        {
            PostNews();
        }
    }

    /// <summary>
    /// Gets the text of the value. A run that calls it depends on the value.
    /// </summary>
    /// <returns>The text.</returns>
    /// <exception cref="InvalidOperationException">The value belongs to another thread.</exception>
    public override string? ToString() => Value.Value?.ToString();

    private void Start(ReactiveContext context)
    {
        _value.VerifyAccess(context);
        if (!_isStarted && !_isDisposed)
        {
            _isStarted = true;
            Load(context);
        }

        BringUpToDate(context, acquires: context.Tracker is not null);
    }

    private void Load(ReactiveContext context)
    {
        var cancellation = new CancellationTokenSource();
        try
        {
            CancellationTokenSource? previous;
            lock (_lock)
            {
                (previous, _current) = (_current, cancellation);
            }

            previous?.Cancel();
        }
        finally
        {
            // Whoever waits for the end of the last load can have started another one, disposed this object, or thrown.
            if (IsCurrent(cancellation))
            {
                Load(context, cancellation);
            }
        }
    }

    private void Load(ReactiveContext context, CancellationTokenSource cancellation)
    {
        Task<T> task;
        using (context.LeaveRuns())
        {
            try
            {
                task = _load(cancellation.Token) ?? throw new InvalidOperationException("The loader has returned no task.");
            }
            catch (Exception exception)
            {
                task = Task.FromException<T>(exception);
            }
        }

        // The loader can have started another load, or disposed this object.
        if (task.IsCompleted && IsCurrent(cancellation))
        {
            lock (_lock)
            {
                // A result that nobody has got yet is out of date.
                (_current, _result, _hasNews) = (null, null, false);
            }

            Set(context, GetResult(task), isLoading: false);
            return;
        }

        try
        {
            if (IsCurrent(cancellation))
            {
                _isLoading.Set(context, true);
            }
        }
        finally
        {
            // Also when a run that is marked has thrown, and for a load that does not count: its exception is not to be reported.
            _ = CompleteAsync(task, cancellation);
        }
    }

    private async Task CompleteAsync(Task<T> task, CancellationTokenSource cancellation)
    {
        await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var result = GetResult(task);
        lock (_lock)
        {
            // Under the lock: a load that starts now must not be followed by the result of the last one.
            if (!ReferenceEquals(_current, cancellation))
            {
                // Whoever has replaced this load cancels it, maybe only now. So its source must not be disposed here.
                return;
            }

            (_current, _result, _hasNews) = (null, result, true);
        }

        cancellation.Dispose();
        PostNews();
    }

    /// <summary>Gives the news to the dispatcher that the two values belong to. Without one, the next read gets them.</summary>
    private void PostNews()
    {
        if (_value.OwnerDispatcher is { } dispatcher)
        {
            dispatcher.Host?.PostValue(PostedAction.Create(static state => state.ReceiveInTurn(), this), dispatcher);
        }
    }

    private void ReceiveInTurn()
    {
        // The host can have been started again, on another thread.
        var context = ReactiveContext.Current;
        if (_value.BelongsTo(context))
        {
            Receive(context);
        }
    }

    /// <summary>
    /// Before a read: gets the news, unless they come in a turn of the loop, and gives the two values to the dispatcher of a run.
    /// </summary>
    private void BringUpToDate(ReactiveContext context, bool acquires)
    {
        if (_value.OwnerDispatcher is not null)
        {
            return;
        }

        Receive(context);
        if (acquires && context.Dispatcher is not null)
        {
            _value.Acquire(context);
            _isLoading.Acquire(context);

            // A load can have ended just before, when there was nobody to tell.
            bool hasNews;
            lock (_lock)
            {
                hasNews = _hasNews;
            }

            if (hasNews)
            {
                PostNews();
            }
        }
    }

    private void Receive(ReactiveContext context)
    {
        AsyncValue<T>? result;
        bool isLoading;
        lock (_lock)
        {
            if (!_hasNews)
            {
                return;
            }

            result = _result;
            isLoading = _current is not null;
            (_result, _hasNews) = (null, false);
        }

        Set(context, result, isLoading);
    }

    private void Set(ReactiveContext context, AsyncValue<T>? result, bool isLoading)
    {
        try
        {
            if (result is { } value)
            {
                _value.Set(context, value);
            }
        }
        finally
        {
            // A run that is marked can throw. The load is over all the same.
            _isLoading.Set(context, isLoading);
        }
    }

    private static AsyncValue<T> GetResult(Task<T> task)
    {
        if (task.IsCompletedSuccessfully)
        {
            return task.Result;
        }

        return task.Exception is { } exception
            ? exception.InnerExceptions.Count == 1 ? exception.InnerException! : exception
            : new TaskCanceledException(task);
    }

    private bool IsCurrent(CancellationTokenSource cancellation)
    {
        lock (_lock)
        {
            return ReferenceEquals(_current, cancellation);
        }
    }

    /// <summary>One of the two values.</summary>
    private sealed class Part<TValue>(AsyncState<T> state, string property, TValue value) : ReactiveValue
    {
        private TValue _value = value;

        internal override string Description => $"{Diagnostics.Describe(typeof(AsyncState<T>))}.{property}";

        public TValue Read(ReactiveContext context)
        {
            TrackRead(context);
            return _value;
        }

        public void Set(ReactiveContext context, TValue value)
        {
            if (!AreEqual(_value, value))
            {
                TellBeforeChange(context);
                _value = value;
                NotifyChanged(context);
            }
        }

        public void VerifyWrite(ReactiveContext context)
        {
            VerifyAccess(context);
            VerifyWrite(context, isCorrected: false);
        }

        internal override bool BringUpToDate(ReactiveContext context, Run? outer)
        {
            // A run has read one of the two before a dispatcher has started. Both go to the dispatcher.
            state.BringUpToDate(context, acquires: true);
            return base.BringUpToDate(context, outer);
        }

        internal override BindingAccessor GetAccessor() => Accessor.Instance;

        private sealed class Accessor() : BindingAccessor<TValue>(isReadOnly: true, isCorrected: false)
        {
            public static readonly Accessor Instance = new();

            public override TValue GetValue(object owner) => ((Part<TValue>)owner).Read(ReactiveContext.Current);

            internal override bool TryLook(object owner, out TValue value)
            {
                value = ((Part<TValue>)owner)._value;
                return true;
            }

            public override void SetValue(object owner, TValue value) => throw CreateReadOnlyException(owner);
        }
    }
}

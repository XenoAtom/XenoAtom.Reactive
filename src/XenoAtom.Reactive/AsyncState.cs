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
    private readonly LiveState<AsyncValue<T>> _value = new(Loading.Instance);
    private readonly LiveState<bool> _isLoading = new(true);
    private readonly Lock _lock = new();
    private CancellationTokenSource? _current;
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
            Start();
            return _value.Value;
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
            Start();
            return _isLoading.Value;
        }
    }

    /// <summary>
    /// Gets the value without making the current run depend on it. The first read starts the load.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The value belongs to another thread.</exception>
    public AsyncValue<T> Peek()
    {
        Start();
        return _value.Peek();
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
    public void Reload()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        _value.VerifySetNow();
        _isLoading.VerifySetNow();
        _isStarted = true;
        Load();
    }

    /// <summary>
    /// Cancels a load that is running. The value stays as it is, and <see cref="IsLoading"/> becomes <see langword="false"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value belongs to another thread.</exception>
    public void Dispose()
    {
        _value.VerifyAccess();
        _isDisposed = true;
        try
        {
            SetCurrent(null)?.Cancel();
        }
        finally
        {
            // Not SetNow: a run can dispose what it has read.
            _isLoading.Set(false);
        }
    }

    /// <summary>
    /// Gets the text of the value. A run that calls it depends on the value.
    /// </summary>
    /// <returns>The text.</returns>
    public override string? ToString() => Value.Value?.ToString();

    private void Start()
    {
        var context = ReactiveContext.Current;
        _value.VerifyAccess(context);
        if (!_isStarted && !_isDisposed)
        {
            _isStarted = true;
            Load();
        }

        if (context.Tracker is not null && !_value.BelongsTo(context))
        {
            // A run reads one of the two, and both belong to its dispatcher: they change together, in a turn of the loop.
            lock (_lock)
            {
                _value.BringUpToDate(context);
                _isLoading.BringUpToDate(context);
            }
        }
    }

    private void Load()
    {
        var cancellation = new CancellationTokenSource();
        try
        {
            SetCurrent(cancellation)?.Cancel();
        }
        finally
        {
            // Whoever waits for the end of the last load can have started another one, disposed this object, or thrown.
            if (IsCurrent(cancellation))
            {
                Load(cancellation);
            }
        }
    }

    private void Load(CancellationTokenSource cancellation)
    {
        Task<T> task;
        using (ReactiveContext.Current.LeaveRuns())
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
        if (!IsCurrent(cancellation))
        {
            _ = CompleteAsync(task, cancellation);
        }
        else if (task.IsCompleted)
        {
            SetCurrent(null);
            try
            {
                _value.SetNow(GetResult(task));
            }
            finally
            {
                // A run that is marked can throw. The load is over all the same.
                _isLoading.SetNow(false);
            }
        }
        else
        {
            try
            {
                _isLoading.SetNow(true);
            }
            finally
            {
                _ = CompleteAsync(task, cancellation);
            }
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

            _current = null;
            _value.Set(result);
            _isLoading.Set(false);
        }

        cancellation.Dispose();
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

    private CancellationTokenSource? SetCurrent(CancellationTokenSource? cancellation)
    {
        lock (_lock)
        {
            var previous = _current;
            _current = cancellation;
            return previous;
        }
    }
}

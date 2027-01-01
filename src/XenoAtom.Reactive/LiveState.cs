// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// A value that any thread writes and an app shows, such as the level of a sound or the progress of a copy.
/// </summary>
/// <typeparam name="T">The type of the value.</typeparam>
/// <remarks>
/// <para>
/// <see cref="Set"/> keeps the value, and wakes the app only when somebody has read the one before. So many writes cause one update for each turn of
/// the loop, and the last write before it counts. The host can wait with the update until the next frame of the display, see
/// <see cref="PostedAction.IsLiveUpdate"/>.
/// </para>
/// <para>
/// The reads belong to the dispatcher that runs on the thread of the first run that reads the value. Until the loop of its host turns,
/// all reads get the same value. Without a dispatcher nobody can wake the reader: a read gets the last value then.
/// </para>
/// </remarks>
public sealed class LiveState<T> : ReactiveValue, ILiveValue
{
    private enum States : byte
    {
        /// <summary>Somebody may have read <see cref="_value"/>, so the next write has to tell the app.</summary>
        Read,

        /// <summary>The app gets the last value in the next turn of its loop.</summary>
        Posted,

        /// <summary>The same, but the post has thrown and the loop may not be awake, so the next write has to try it again.</summary>
        PostedWithoutWake,

        /// <summary>The app has got a value that nobody has read yet: a write has nothing to tell, and the first read gets the last value.</summary>
        Published,
    }

    private readonly Lock _lock = new();

    // The next four are used under the lock.
    private T _next;
    private bool _hasNext;
    private States _state;
    private Dispatcher? _posted;

    // Only used on the thread of the reads.
    private T _value;

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveState{T}"/> class.
    /// </summary>
    /// <param name="value">The first value.</param>
    public LiveState(T value) => _value = _next = value;

    /// <summary>
    /// Gets the value.
    /// </summary>
    /// <exception cref="InvalidOperationException">The reads belong to another thread.</exception>
    public T Value
    {
        get
        {
            var context = ReactiveContext.Current;
            VerifyAccess(context);
            if (context.Tracker is not null)
            {
                BringUpToDate(context, context.Running);
            }
            else if (_state != States.Read || OwnerDispatcher is null)
            {
                Receive(context);
            }

            TrackRead(context);
            return _value;
        }
    }

    /// <summary>
    /// Gets the value without making the current run depend on it.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The reads belong to another thread.</exception>
    public T Peek()
    {
        using (Run.Untracked())
        {
            return Value;
        }
    }

    /// <summary>
    /// Writes the value. Any thread can call it.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <remarks>It allocates nothing.</remarks>
    public void Set(T value)
    {
        Dispatcher? dispatcher;
        lock (_lock)
        {
            _next = value;
            _hasNext = true;
            dispatcher = StartPost();
        }

        Post(dispatcher);
    }

    /// <summary>
    /// Gets a binding that reads the value. It is read-only.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public static implicit operator Binding<T>(LiveState<T> state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new Binding<T>(state, Accessor.Instance);
    }

    /// <summary>
    /// Gets a source that follows the value.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public static implicit operator Source<T>(LiveState<T> state) => (Binding<T>)state;

    /// <summary>
    /// Gets the text of the value. A run that calls it depends on the value.
    /// </summary>
    /// <returns>The text.</returns>
    /// <exception cref="InvalidOperationException">The reads belong to another thread.</exception>
    public override string? ToString() => Value?.ToString();

    internal override BindingAccessor GetAccessor() => Accessor.Instance;

    internal override bool BringUpToDate(ReactiveContext context, Run? outer)
    {
        if (_state != States.Read || OwnerDispatcher is null)
        {
            Receive(context);
        }

        if (!BelongsTo(context))
        {
            Acquire(context);
            PostAfterAcquisition();
        }

        return true;
    }

    /// <summary>Under the lock: gets the dispatcher that has to be told about the next value, or <see langword="null"/>.</summary>
    private Dispatcher? StartPost()
    {
        // Any thread can ask for the owner. One that has stopped is nobody.
        var dispatcher = OwnerDispatcher;
        if (dispatcher is null || !_hasNext || _state == States.Published || (_state == States.Posted && IsPostedTo(dispatcher)))
        {
            return null;
        }

        _state = States.Posted;
        _posted = dispatcher;
        return dispatcher;
    }

    private void Post(Dispatcher? dispatcher)
    {
        if (dispatcher is null)
        {
            return;
        }

        try
        {
            dispatcher.Host?.PostValue(PostedAction.CreateLiveUpdate(this), dispatcher);
        }
        catch
        {
            lock (_lock)
            {
                if (_state == States.Posted && IsPostedTo(dispatcher))
                {
                    _state = States.PostedWithoutWake;
                }
            }

            throw;
        }
    }

    /// <summary>Under the lock: gets a value indicating whether the last value comes in a turn of a dispatcher. One that has stopped has none.</summary>
    private bool IsPostedTo(Dispatcher? dispatcher)
        => _state is States.Posted or States.PostedWithoutWake && ReferenceEquals(_posted, dispatcher);

    /// <summary>Another thread may have written the value just before the first run has read it, when there was nobody to tell.</summary>
    private void PostAfterAcquisition()
    {
        Dispatcher? dispatcher;
        lock (_lock)
        {
            dispatcher = StartPost();
        }

        Post(dispatcher);
    }

    void ILiveValue.Publish()
    {
        var context = ReactiveContext.Current;
        T next;
        lock (_lock)
        {
            // The host can have been started again, on another thread.
            if (!IsPostedTo(context.Dispatcher))
            {
                return;
            }

            _state = States.Read;
            if (!_hasNext || AreEqual(_value, _next))
            {
                _hasNext = false;
                return;
            }

            _state = States.Published;
            _hasNext = false;
            next = _next;
        }

        Change(context, next);
    }

    /// <summary>Before a read: takes the last value, unless the app is about to get it.</summary>
    private void Receive(ReactiveContext context)
    {
        T next;
        lock (_lock)
        {
            if (IsPostedTo(OwnerDispatcher))
            {
                return;
            }

            _state = States.Read;
            if (!_hasNext)
            {
                return;
            }

            _hasNext = false;
            next = _next;
        }

        if (!AreEqual(_value, next))
        {
            Change(context, next);
        }
    }

    private void Change(ReactiveContext context, T value)
    {
        TellBeforeChange(context);
        _value = value;
        NotifyChanged(context);
    }

    private sealed class Accessor() : BindingAccessor<T>(isReadOnly: true, isCorrected: false)
    {
        public static readonly Accessor Instance = new();

        public override T GetValue(object owner) => ((LiveState<T>)owner).Value;

        internal override bool TryLook(object owner, out T value)
        {
            value = ((LiveState<T>)owner)._value;
            return true;
        }

        public override void SetValue(object owner, T value) => throw CreateReadOnlyException(owner);
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace XenoAtom.Reactive;

/// <summary>
/// An object that belongs to a thread as soon as a dispatcher uses it.
/// </summary>
/// <remarks>
/// <para>
/// An object is free when it is created, and any thread can use it, one at a time: a worker can prepare a large list. It belongs to
/// a dispatcher from the first read that a run on this dispatcher tracks. Then every access from another thread throws, until the
/// host of the dispatcher stops. After that the object is free again.
/// </para>
/// <para>
/// Without a dispatcher that runs, nothing checks the threads.
/// </para>
/// </remarks>
public abstract class DispatcherObject
{
    private Dispatcher? _owner;

    /// <summary>
    /// Initializes a new instance of the <see cref="DispatcherObject"/> class.
    /// </summary>
    protected DispatcherObject() : this(ReactiveContext.Current.CreationStamp)
    {
    }

    internal DispatcherObject(long createdAt) => CreatedAt = createdAt;

    /// <summary>
    /// Gets the dispatcher that this object belongs to, or the one of the calling thread when it is free.
    /// </summary>
    public virtual Dispatcher Dispatcher => OwnerDispatcher ?? Dispatcher.Current;

    /// <summary>The number of the run that has created this object, see <see cref="ReactiveContext.Clock"/>.</summary>
    internal long CreatedAt { get; }

    /// <summary>
    /// Gets the dispatcher that this object belongs to, or <see cref="Unowned"/> when it is free.
    /// </summary>
    protected internal Dispatcher? OwnerDispatcher
    {
        get
        {
            var owner = _owner;
            if (owner is not null && !ReferenceEquals(owner, Unowned) && !owner.IsRunning)
            {
                Release(owner);
                return Unowned;
            }

            return owner;
        }
    }

    /// <summary>
    /// Gets what stands for the owner of a free object: <see langword="null"/>, or a dispatcher that belongs to no thread
    /// (see <see cref="Reactive.Dispatcher.CreateUnbound"/>). With such a dispatcher <see cref="CheckAccessFromOtherThread"/>
    /// decides about each access, for an object that follows the thread of another one.
    /// </summary>
    /// <remarks>
    /// Such an object belongs to a dispatcher too, from the first read that a run tracks. When the other object moves to another
    /// thread, <see cref="CheckAccessFromOtherThread"/> has to release this one from the dispatcher that it still belongs to.
    /// </remarks>
    protected virtual Dispatcher? Unowned => null;

    /// <summary>
    /// Gets a value indicating whether the calling thread can use this object.
    /// </summary>
    /// <returns><see langword="true"/> when the object is free or belongs to the calling thread.</returns>
    public bool CheckAccess() => HasAccess(ReactiveContext.Current) || CheckAccessSlow();

    /// <summary>
    /// Throws when the calling thread cannot use this object.
    /// </summary>
    /// <exception cref="InvalidOperationException">The object belongs to the dispatcher of another thread.</exception>
    public void VerifyAccess() => VerifyAccess(ReactiveContext.Current);

    /// <summary>
    /// Decides about an access from another thread than the one of the owner. By default an object stays with a dispatcher that runs.
    /// </summary>
    /// <param name="owner">The dispatcher that the object belongs to, or <see cref="Unowned"/>.</param>
    /// <returns><see langword="true"/> to allow the access.</returns>
    /// <remarks>
    /// Override it when an object can move from a dispatcher that runs to another one: release the object from its owner when nothing
    /// there needs it any more, and return <see langword="true"/>.
    /// </remarks>
    protected virtual bool CheckAccessFromOtherThread(Dispatcher owner) => false;

    /// <summary>
    /// Gives this object to a dispatcher, unless it belongs to another one.
    /// </summary>
    /// <param name="dispatcher">The dispatcher.</param>
    /// <returns><see langword="true"/> when the object belongs to the dispatcher now.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dispatcher"/> is <see langword="null"/>.</exception>
    /// <remarks>A user interface calls it for what its windows show, which no run may have read yet.</remarks>
    protected internal bool TryAcquire(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (ReferenceEquals(OwnerDispatcher, dispatcher))
        {
            return true;
        }

        // Two threads can ask for a free object at the same time.
        var free = Unowned;
        var previous = Interlocked.CompareExchange(ref _owner, dispatcher, free);
        return ReferenceEquals(previous, free) || ReferenceEquals(previous, dispatcher);
    }

    /// <summary>
    /// Frees this object from a dispatcher. Nothing happens when it belongs to another one.
    /// </summary>
    /// <param name="dispatcher">The dispatcher.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dispatcher"/> is <see langword="null"/>.</exception>
    protected internal void Release(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        Interlocked.CompareExchange(ref _owner, Unowned, dispatcher);
    }

    /// <summary>
    /// Sets the owner of this object without any check, such as <see cref="Unowned"/> in a constructor.
    /// </summary>
    /// <param name="dispatcher">The owner.</param>
    protected void SetOwner(Dispatcher? dispatcher) => _owner = dispatcher;

    /// <summary>Gets a value indicating whether the object is free or belongs to the thread of a context, without looking further.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool HasAccess(ReactiveContext context) => _owner is null || ReferenceEquals(_owner, context.Dispatcher);

    /// <summary>Gets a value indicating whether the object belongs to what runs on the thread of a context: its dispatcher, or nobody.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool BelongsTo(ReactiveContext context) => ReferenceEquals(_owner, context.Dispatcher);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void VerifyAccess(ReactiveContext context)
    {
        if (!HasAccess(context))
        {
            VerifyAccessSlow();
        }
    }

    /// <summary>Checks the thread, and gives the object to the dispatcher that runs on it.</summary>
    internal void Acquire(ReactiveContext context)
    {
        if (BelongsTo(context))
        {
            return;
        }

        VerifyAccess(context);
        if (context.Dispatcher is { } dispatcher && !TryAcquire(dispatcher))
        {
            // Another thread was faster.
            VerifyAccess(context);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void VerifyAccessSlow()
    {
        if (!CheckAccessSlow())
        {
            throw new InvalidOperationException(
                $"This thread cannot use {Diagnostics.Describe(this)}: it belongs to the dispatcher of another thread. Use Post or InvokeAsync of its Dispatcher to get there, or a LiveState<T> for a value that another thread produces.");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool CheckAccessSlow()
    {
        var owner = OwnerDispatcher;
        return owner is null || owner.CheckAccess() || CheckAccessFromOtherThread(owner);
    }
}

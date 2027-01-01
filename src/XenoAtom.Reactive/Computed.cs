// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace XenoAtom.Reactive;

/// <summary>
/// A value made from others.
/// </summary>
/// <typeparam name="T">The type of the value.</typeparam>
/// <remarks>
/// <para>
/// The function runs when somebody reads <see cref="Value"/>, and then only when something that it has read is another value. When its
/// result equals the last one, nothing that depends on it runs again.
/// </para>
/// <para>
/// The function must only read: a write in it throws, except to what it has created itself. An exception of the function is kept like a
/// value, and thrown to whoever reads it.
/// </para>
/// <para>
/// A computed value needs no <c>Dispose</c>. The values that it has read only know it as long as a run reads it.
/// </para>
/// </remarks>
public sealed class Computed<T> : ReactiveValue
{
    private readonly Function _function;
    private T _value = default!;
    private ExceptionDispatchInfo? _exception;

    /// <summary>
    /// Initializes a new instance of the <see cref="Computed{T}"/> class.
    /// </summary>
    /// <param name="compute">The function. It runs for the first time when somebody reads the value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="compute"/> is <see langword="null"/>.</exception>
    public Computed(Func<T> compute)
    {
        ArgumentNullException.ThrowIfNull(compute);
        _function = new Function(this, compute);
    }

    /// <summary>
    /// Gets the value, computed again when this is necessary.
    /// </summary>
    /// <remarks>It throws the exception of the function when there was one.</remarks>
    /// <exception cref="InvalidOperationException">
    /// The value belongs to another thread, or its function reads the value itself, directly or through another computed value.
    /// </exception>
    public T Value
    {
        get
        {
            var context = ReactiveContext.Current;
            VerifyAccess(context);
            if (!_function.BringUpToDate(context, context.Running))
            {
                context.Tracker?.ReadInputsOfLoop(context, _function);
                _function.ThrowReadsItself();
            }

            TrackRead(context);

            // These lines are twice in this class on purpose: NativeAOT shares a method between types only when it calls no other generic one.
            _exception?.Throw();
            return _value;
        }
    }

    /// <summary>
    /// Gets the value without making the current run depend on it.
    /// </summary>
    /// <returns>The value.</returns>
    /// <inheritdoc cref="Value" path="/remarks"/>
    /// <inheritdoc cref="Value" path="/exception"/>
    public T Peek()
    {
        var context = ReactiveContext.Current;
        VerifyAccess(context);
        if (!_function.BringUpToDate(context, context.Running))
        {
            _function.ThrowReadsItself();
        }

        _exception?.Throw();
        return _value;
    }

    /// <summary>
    /// Gets a binding that reads the value. It is read-only.
    /// </summary>
    /// <param name="computed">The computed value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="computed"/> is <see langword="null"/>.</exception>
    public static implicit operator Binding<T>(Computed<T> computed)
    {
        ArgumentNullException.ThrowIfNull(computed);
        return new Binding<T>(computed, Accessor.Instance);
    }

    /// <summary>
    /// Gets a source that follows the value.
    /// </summary>
    /// <param name="computed">The computed value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="computed"/> is <see langword="null"/>.</exception>
    public static implicit operator Source<T>(Computed<T> computed) => (Binding<T>)computed;

    /// <summary>
    /// Gets the text of the value. A run that calls it depends on the value.
    /// </summary>
    /// <returns>The text.</returns>
    /// <inheritdoc cref="Value" path="/remarks"/>
    /// <inheritdoc cref="Value" path="/exception"/>
    public override string? ToString() => Value?.ToString();

    internal override BindingAccessor GetAccessor() => Accessor.Instance;

    internal override bool BringUpToDate(ReactiveContext context, Run? outer)
        => base.BringUpToDate(context, outer) && _function.BringUpToDate(context, outer);

    internal override ComputedRun Computation => _function;

    internal override void OnFirstReader() => _function.Connect(isConnected: true);

    internal override void OnLastReaderGone() => _function.Connect(isConnected: false);

    private sealed class Function(Computed<T> owner, Func<T> compute) : ComputedRun
    {
        private bool _hasRun;

        public bool HasValue => _hasRun && !IsBusy && owner._exception is null;

        public override Delegate Compute => compute;

        protected override ReactiveValue Value => owner;

        public override string ToString()
            => owner.Name is null ? $"{Diagnostics.Describe(owner)} of {Diagnostics.Describe(compute)}" : Diagnostics.Describe(owner);

        protected override void Execute()
        {
            var isFirst = !_hasRun;
            _hasRun = true;
            T value = default!;
            ExceptionDispatchInfo? thrown = null;
            try
            {
                value = compute();

                // Also the comparison runs code of others. When it throws, there is no result either.
                if (!isFirst && owner._exception is null && EqualityComparer<T>.Default.Equals(owner._value, value))
                {
                    return;
                }
            }
            catch (Exception exception)
            {
                value = default!;
                thrown = ExceptionDispatchInfo.Capture(exception);
            }

            owner._value = value;
            owner._exception = thrown;

            // Whoever depends on this value was marked when the input changed, and compares the version now.
            owner.Entry.Version++;
        }

        protected override void OnInvalidated(in RunInvalidation invalidation) => invalidation.MarkReadersOf(owner);
    }

    private sealed class Accessor() : BindingAccessor<T>(isReadOnly: true, isCorrected: false)
    {
        public static readonly Accessor Instance = new();

        public override T GetValue(object owner) => ((Computed<T>)owner).Value;

        private protected override void AccessOther(ReactiveContext context, object owner, BindableSlot value, bool isWrite)
        {
            if (isWrite)
            {
                throw CreateReadOnlyException(owner);
            }

            value.UnsafeSet<T>(((Computed<T>)owner).Value);
        }

        internal override bool TryLook(object owner, out T value)
        {
            var computed = (Computed<T>)owner;
            value = computed._value;
            return computed._function.HasValue;
        }

        public override void SetValue(object owner, T value) => throw CreateReadOnlyException(owner);
    }
}

/// <summary>The run of a computed value. It is among the readers of its inputs only while a run reads the value.</summary>
internal abstract class ComputedRun : Run
{
    // The number of changes on the thread when the inputs were compared last.
    private long _checkedAt = -1;

    // Not inlined into the constructor of each Computed<T>.
    [MethodImpl(MethodImplOptions.NoInlining)]
    protected ComputedRun() : base(isConnected: false)
    {
    }

    public sealed override bool IsPure => true;

    /// <summary>Gets the function that computes the value.</summary>
    public abstract Delegate Compute { get; }

    protected abstract ReactiveValue Value { get; }

    public void Connect(bool isConnected) => SetConnected(isConnected);

    internal sealed override bool Matches(Predicate<Run> match) => Value.Entry.HasReader(match);

    /// <summary>Tells that the function reads the value that it computes.</summary>
    [DoesNotReturn]
    public void ThrowReadsItself()
        => throw new InvalidOperationException($"{Diagnostics.Describe(Value)} reads itself, directly or through another computed value.");

    /// <summary>Computes the value again when one of its inputs is another one.</summary>
    /// <param name="context">The context of the calling thread.</param>
    /// <param name="outer">The run that needs the value: it is running or looks at its links.</param>
    /// <returns><see langword="false"/> when the function is running: it reads its own value.</returns>
    public bool BringUpToDate(ReactiveContext context, Run? outer)
    {
        if (IsBusy)
        {
            // Maybe on another thread.
            VerifyAccess(context);
            return false;
        }

        if (IsUpToDate(context))
        {
            return true;
        }

        // The inputs belong to the dispatcher that runs on this thread, so without a change here they are the same. Without a dispatcher
        // any thread can change them. Invalidate() needs no change.
        var changes = context.Changes;
        if (_checkedAt == changes && !IsForced)
        {
            return true;
        }

        // From here on the function belongs to the dispatcher with its inputs, and so does the value, also when no run reads it.
        if (!BelongsTo(context))
        {
            Value.Acquire(context);
        }

        // After the start of a dispatcher a value that was valid can turn out not to be: its other readers do not know it yet.
        var wasValid = IsConnected && !IsInvalid;
        if (NeedsToRun(context, outer, out var link))
        {
            if (wasValid)
            {
                OnInvalidated(new RunInvalidation(link.Source, link.Id, writer: null));
            }

            Start(context, outer);
        }

        _checkedAt = context.Dispatcher is null ? -1 : changes;
        return true;
    }
}

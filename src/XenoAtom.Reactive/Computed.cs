// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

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
            _function.BringUpToDate(context);
            TrackRead(context);
            return GetResult();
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
        _function.BringUpToDate(context);
        return GetResult();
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
    public override string? ToString() => Value?.ToString();

    internal override BindingAccessor GetAccessor() => Accessor.Instance;

    internal override void BringUpToDate() => _function.BringUpToDate(ReactiveContext.Current);

    internal override void ReadInputs(ReactiveContext context, Run run) => run.ReadLinksOf(context, _function);

    internal override void OnFirstReader() => _function.Connect(isConnected: true);

    internal override void OnLastReaderGone() => _function.Connect(isConnected: false);

    private T GetResult()
    {
        if (_function.IsBusyComputing)
        {
            ThrowReadsItself();
        }

        _exception?.Throw();
        return _value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ThrowReadsItself()
        => throw new InvalidOperationException($"{Diagnostics.Describe(this)} reads itself, directly or through another computed value.");

    private void SetResult(T value, ExceptionDispatchInfo? exception, bool isFirst)
    {
        if (!isFirst && exception is null && _exception is null && EqualityComparer<T>.Default.Equals(_value, value))
        {
            return;
        }

        _value = value;
        _exception = exception;

        // Whoever depends on this value was marked when the input changed, and compares the version now.
        Entry.Version++;
    }

    private sealed class Function(Computed<T> owner, Func<T> compute) : ComputedRun
    {
        private bool _hasRun;

        public override string ToString()
            => owner.Name is null ? $"{Diagnostics.Describe(owner)} of {Diagnostics.Describe(compute)}" : Diagnostics.Describe(owner);

        protected override void Execute()
        {
            var isFirst = !_hasRun;
            _hasRun = true;
            T value;
            try
            {
                value = compute();
            }
            catch (Exception exception)
            {
                owner.SetResult(default!, ExceptionDispatchInfo.Capture(exception), isFirst);
                return;
            }

            owner.SetResult(value, exception: null, isFirst);
        }

        protected override void OnInvalidated(in RunInvalidation invalidation) => invalidation.MarkReadersOf(owner);
    }

    private sealed class Accessor() : BindingAccessor<T>(nameof(Value), isReadOnly: true, isCorrected: false)
    {
        public static readonly Accessor Instance = new();

        public override T GetValue(object owner) => ((Computed<T>)owner).Value;

        public override void SetValue(object owner, T value) => throw CreateReadOnlyException(owner);
    }
}

/// <summary>The run of a computed value. It is among the readers of its inputs only while a run reads the value.</summary>
internal abstract class ComputedRun() : Run(isConnected: false)
{
    // The number of changes on the thread when the inputs were compared last.
    private long _checkedAt = -1;

    public sealed override bool IsPure => true;

    /// <summary>Gets a value indicating whether the value is being computed, so that nobody can read it.</summary>
    public bool IsBusyComputing => IsBusy;

    public void Connect(bool isConnected) => SetConnected(isConnected);

    public void BringUpToDate(ReactiveContext context)
    {
        // Busy: the function reads its own value. The reader finds out.
        if (IsBusy || (IsConnected && !IsInvalid))
        {
            return;
        }

        // The inputs belong to the dispatcher that runs on this thread, so without a change here they are the same. Without a dispatcher
        // any thread can change them.
        var changes = context.Changes;
        if (_checkedAt == changes)
        {
            return;
        }

        if (NeedsToRun(out _))
        {
            Start(context);
        }

        _checkedAt = context.Dispatcher is null ? -1 : changes;
    }
}

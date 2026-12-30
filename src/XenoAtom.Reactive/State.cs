// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// One value that can change.
/// </summary>
/// <typeparam name="T">The type of the value.</typeparam>
/// <remarks>
/// <code>
/// var count = new State&lt;int&gt;(0);
/// var text = new Computed&lt;string&gt;(() => $"Clicked {count.Value} times");
/// count.Value++;
/// </code>
/// A run that reads <see cref="Value"/> runs again after a change. Writing an equal value changes nothing. Two values are equal when
/// <see cref="EqualityComparer{T}.Default"/> says so: a list that has got another item is still the same list, so use a
/// <see cref="BindableList{T}"/> for it.
/// </remarks>
public sealed class State<T> : ReactiveValue
{
    private T _value;

    /// <summary>
    /// Initializes a new instance of the <see cref="State{T}"/> class.
    /// </summary>
    /// <param name="value">The first value.</param>
    public State(T value) => _value = value;

    /// <summary>
    /// Gets a value indicating whether a run can write the value after it has read it, for example to keep it in a range. The run then
    /// runs again. By default such a write throws.
    /// </summary>
    public bool IsCorrected { get; init; }

    /// <summary>
    /// Gets or sets the value.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The state belongs to another thread, or the current run cannot write it: it only reads, or has read the value before.
    /// </exception>
    public T Value
    {
        get
        {
            TrackRead(ReactiveContext.Current);
            return _value;
        }
        set
        {
            var context = ReactiveContext.Current;
            VerifyAccess(context);
            if (EqualityComparer<T>.Default.Equals(_value, value))
            {
                return;
            }

            VerifyWrite(context, IsCorrected);
            TellBeforeChange(context);
            _value = value;
            NotifyChanged(context);
        }
    }

    /// <summary>
    /// Gets the value without making the current run depend on it.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">The state belongs to another thread.</exception>
    public T Peek()
    {
        VerifyAccess();
        return _value;
    }

    /// <summary>
    /// Gets a binding that reads and writes the value.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public static implicit operator Binding<T>(State<T> state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new Binding<T>(state, state.IsCorrected ? Accessor.Corrected : Accessor.Default);
    }

    /// <summary>
    /// Gets a source that follows the value.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public static implicit operator Source<T>(State<T> state) => (Binding<T>)state;

    /// <summary>
    /// Gets the text of the value. A run that calls it depends on the value.
    /// </summary>
    /// <returns>The text.</returns>
    public override string? ToString() => Value?.ToString();

    internal override BindingAccessor GetAccessor() => ((Binding<T>)this).Accessor;

    private sealed class Accessor(bool isCorrected) : BindingAccessor<T>(nameof(Value), isReadOnly: false, isCorrected)
    {
        public static readonly Accessor Default = new(isCorrected: false);
        public static readonly Accessor Corrected = new(isCorrected: true);

        public override T GetValue(object owner) => ((State<T>)owner).Value;

        public override void SetValue(object owner, T value) => ((State<T>)owner).Value = value;

        internal override bool TryLook(object owner, out T value)
        {
            value = ((State<T>)owner)._value;
            return true;
        }
    }
}

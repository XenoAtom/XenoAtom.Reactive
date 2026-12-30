// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Inspection;

/// <summary>
/// Another value for a property, which knows what the property has followed before. <see cref="ReactiveInspector.Override"/> creates it.
/// </summary>
/// <remarks>
/// It is the value that the property follows meanwhile, so it is also what a run has read and what a write changes. It keeps the object of
/// the property and the source in memory.
/// </remarks>
public abstract class PropertyOverride : ReactiveValue
{
    private protected PropertyOverride()
    {
    }

    /// <summary>
    /// Gets the property.
    /// </summary>
    public abstract Binding Property { get; }

    /// <summary>
    /// Gets what the property has followed before. It is empty for a property that had a value of its own.
    /// </summary>
    public abstract Binding Source { get; }

    /// <summary>
    /// Gets a value indicating whether the property has the value of this override: it was not restored, bound or unbound since, and
    /// has no newer override.
    /// </summary>
    /// <exception cref="InvalidOperationException">The object belongs to another thread.</exception>
    public abstract bool IsActive { get; }

    /// <summary>
    /// Ends the override: the property follows its source again, or has the value of its own again.
    /// </summary>
    /// <returns><see langword="false"/> when the override has ended before. Then nothing happens.</returns>
    /// <exception cref="InvalidOperationException">
    /// The source follows this property meanwhile, the object belongs to another thread, or the current run cannot write the property.
    /// </exception>
    public abstract bool Restore();
}

/// <inheritdoc/>
internal sealed class PropertyOverride<T> : PropertyOverride
{
    private readonly Binding<T> _property;
    private readonly Binding _source;
    private T _value;

    private PropertyOverride(Binding<T> property, Binding source, T value)
    {
        _property = property;
        _source = source;
        _value = value;
    }

    public override Binding Property => _property;

    public override Binding Source => _source;

    public override bool IsActive => ReferenceEquals(_property.Accessor.GetBoundSource(_property.Owner).Owner, this);

    internal override string Description => $"Override of {_property}";

    // The object of a property with a Kind notifies its runs, which can write the property after they have read it. A tool must not turn this into an error.
    private bool IsCorrected => _property.Accessor.IsCorrected || _property.Accessor.Kind != 0;

    public static PropertyOverride<T> Create(Binding<T> property, T value)
    {
        ((Binding)property).VerifyCanFollow();
        BindingAccessor target = property.Accessor;
        var previous = target.GetBoundSource(property.Owner);
        var source = previous.Owner is PropertyOverride<T> other && other._property == property ? other._source : previous;
        PropertyOverride<T> created;
        using (ReactiveContext.Current.LeaveRuns())
        {
            // A run does not depend on what it has created itself. But the property was there before, and so is its value for the run.
            created = new PropertyOverride<T>(property, source, value);
        }

        try
        {
            target.Bind(property.Owner, new Binding(created, created.GetAccessor()), value: default);
        }
        catch when (created.IsActive)
        {
            // A run that was told has thrown. The caller gets no override that could give the source back.
            target.SetSource(property.Owner, previous);
            throw;
        }

        return created;
    }

    public override bool Restore()
    {
        if (!IsActive)
        {
            return false;
        }

        BindingAccessor target = _property.Accessor;
        if (_source.IsEmpty)
        {
            target.SetSource(_property.Owner, default);
        }
        else
        {
            target.Bind(_property.Owner, _source, value: default);
        }

        return true;
    }

    public override string? ToString() => GetValue()?.ToString();

    internal override BindingAccessor GetAccessor() => IsCorrected ? Accessor.Corrected : Accessor.Default;

    private T GetValue()
    {
        TrackRead(ReactiveContext.Current);
        return _value;
    }

    private void SetValue(T value)
    {
        var context = ReactiveContext.Current;
        VerifyAccess(context);
        if (!EqualityComparer<T>.Default.Equals(_value, value))
        {
            VerifyWrite(context, IsCorrected);
            TellBeforeChange(context);
            _value = value;
            NotifyChanged(context);
        }
    }

    private sealed class Accessor(bool isCorrected) : BindingAccessor<T>(isReadOnly: false, isCorrected)
    {
        public static readonly Accessor Default = new(isCorrected: false);
        public static readonly Accessor Corrected = new(isCorrected: true);

        public override T GetValue(object owner) => ((PropertyOverride<T>)owner).GetValue();

        public override void SetValue(object owner, T value) => ((PropertyOverride<T>)owner).SetValue(value);

        internal override bool TryLook(object owner, out T value)
        {
            value = ((PropertyOverride<T>)owner)._value;
            return true;
        }
    }
}

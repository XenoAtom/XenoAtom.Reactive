// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Inspection;

/// <summary>
/// Another value for a property, which knows what the property has followed before. <see cref="ReactiveInspector.Override"/> creates it.
/// </summary>
/// <remarks>It keeps the object of the property and the source in memory.</remarks>
public abstract class PropertyOverride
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
    private readonly Binding<T> _source;
    private readonly State<T> _value;

    public PropertyOverride(Binding<T> property, T value)
    {
        var target = property.GetProperty();
        var source = target.GetSource(property.Owner);
        _property = property;
        _source = source.Owner is PropertyOverride<T> previous && previous._property == property ? previous._source : source;
        using (ReactiveContext.Current.LeaveRuns())
        {
            // A run does not depend on what it has created itself. But the property was there before, and so is its value for the run.
            _value = new State<T>(value) { Name = "override", IsCorrected = target.IsCorrected };
        }

        try
        {
            target.Bind(property.Owner, new Binding<T>(this, target.IsCorrected ? Accessor.Corrected : Accessor.Default));
        }
        catch when (IsActive)
        {
            // A run that was told has thrown. The caller gets no override that could give the source back.
            target.SetSource(property.Owner, source);
            throw;
        }
    }

    public override Binding Property => _property;

    public override Binding Source => _source;

    public override bool IsActive => ReferenceEquals(_property.GetProperty().GetSource(_property.Owner).Owner, this);

    public override bool Restore()
    {
        if (!IsActive)
        {
            return false;
        }

        var target = _property.GetProperty();
        if (_source.IsEmpty)
        {
            target.SetSource(_property.Owner, default);
        }
        else
        {
            target.Bind(_property.Owner, _source);
        }

        return true;
    }

    private sealed class Accessor(bool isCorrected) : BindingAccessor<T>("Value", isReadOnly: false, isCorrected)
    {
        public static readonly Accessor Default = new(isCorrected: false);
        public static readonly Accessor Corrected = new(isCorrected: true);

        public override T GetValue(object owner) => ((PropertyOverride<T>)owner)._value.Value;

        public override void SetValue(object owner, T value) => ((PropertyOverride<T>)owner)._value.Value = value;
    }
}

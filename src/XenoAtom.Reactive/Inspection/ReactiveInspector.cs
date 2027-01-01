// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Inspection;

/// <summary>
/// Looks at values and runs from outside, for tools that show how an app works. Looking changes nothing: nothing is computed, and no run
/// depends on what it has looked at.
/// </summary>
public static class ReactiveInspector
{
    /// <summary>
    /// Gets what a run has read, in the order of the reads: in the last run, or until now when it is running.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <returns>
    /// The properties and values, each one once. It is empty before the first run and for a disposed run. The result keeps the objects in
    /// memory.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="run"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The run belongs to another thread.</exception>
    public static Binding[] GetReads(Run run)
    {
        ArgumentNullException.ThrowIfNull(run);
        run.VerifyAccess();
        return run.GetReads();
    }

    /// <summary>
    /// Gets what the function of a <see cref="Computed{T}"/> has read when it ran last.
    /// </summary>
    /// <param name="value">The computed value. Any other value has read nothing.</param>
    /// <returns>The properties and values, each one once. It is empty when nobody has read the computed value yet.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The value belongs to another thread.</exception>
    public static Binding[] GetReads(ReactiveValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.VerifyAccess();
        return value.Computation is { } function ? GetReads(function) : [];
    }

    /// <summary>
    /// Gets where the value of a property comes from.
    /// </summary>
    /// <param name="property">The property.</param>
    /// <returns>The origin. Ask again with its <see cref="ValueOrigin.Source"/> for the next step.</returns>
    /// <exception cref="ArgumentException"><paramref name="property"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">The object of the property, or of one that it follows, belongs to another thread.</exception>
    public static ValueOrigin GetOrigin(Binding property)
    {
        if (property.IsEmpty)
        {
            throw new ArgumentException("The binding is empty.", nameof(property));
        }

        var source = GetSource(property);

        // The last step says whether the value can be written: a write goes there.
        var last = property;
        for (var next = source; !next.IsEmpty; next = GetSource(next))
        {
            last = next;
        }

        return last.Owner switch
        {
            ReactiveValue { Computation: not null } function => new ValueOrigin(ValueOriginKind.Function, source, function),
            PropertyOverride => new ValueOrigin(ValueOriginKind.Override, source, Function: null),
            _ when source.IsEmpty => new ValueOrigin(ValueOriginKind.Own, source, Function: null),
            _ => new ValueOrigin(last.Accessor.IsReadOnly ? ValueOriginKind.ReadOnly : ValueOriginKind.Writable, source, Function: null),
        };

        static Binding GetSource(Binding property)
        {
            (property.Owner as DispatcherObject)?.VerifyAccess();
            return property.Accessor.GetBoundSource(property.Owner);
        }
    }

    /// <summary>
    /// Gets a value of any type as it is now. Nothing is computed, loaded or received for it, and no run depends on it.
    /// </summary>
    /// <param name="property">The property or the value.</param>
    /// <param name="value">
    /// The value. A property has the one of its source, and a <see cref="BindableList{T}"/> is its own value. The one of a <see cref="Computed{T}"/> is from
    /// the last time when its function ran, and can be out of date.
    /// </param>
    /// <returns><see langword="false"/> for a <see cref="Computed{T}"/> without a value: nobody has read it yet, or its function has thrown.</returns>
    /// <remarks>
    /// A value type is boxed. Only for a <see cref="bool"/> this allocates nothing. For a <see cref="BindingAccessor{T}"/> of an app this calls its
    /// <see cref="BindingAccessor{T}.GetValue"/>, which can compute something.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="property"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">The object belongs to another thread.</exception>
    public static bool TryGetValue(Binding property, out object? value)
    {
        if (property.IsEmpty)
        {
            throw new ArgumentException("The binding is empty.", nameof(property));
        }

        (property.Owner as DispatcherObject)?.VerifyAccess();
        using (ReactiveContext.Current.LeaveRuns())
        {
            return property.Accessor.TryLookAsObject(property.Owner, out value);
        }
    }

    /// <summary>
    /// Gets the function of a <see cref="Computed{T}"/>, for example to show where it is in the code.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The function, or <see langword="null"/> for a value that has none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public static Delegate? GetFunction(ReactiveValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Computation?.Compute;
    }

    /// <summary>
    /// Gives a property another value for a while, whatever it follows. <see cref="PropertyOverride.Restore"/> gives the source back.
    /// </summary>
    /// <typeparam name="T">The type of the property.</typeparam>
    /// <param name="property">The property. An override that it has already ends, and the new one gives back what was there before both.</param>
    /// <param name="value">The value. A write to the property changes it.</param>
    /// <returns>The override. It ends by itself when the app binds or unbinds the property.</returns>
    /// <exception cref="InvalidOperationException">
    /// The binding is empty, the property cannot be bound, see <see cref="Binding{T}.BindTo"/>, or its object belongs to another thread.
    /// </exception>
    public static PropertyOverride Override<T>(Binding<T> property, T value) => PropertyOverride<T>.Create(property, value);
}

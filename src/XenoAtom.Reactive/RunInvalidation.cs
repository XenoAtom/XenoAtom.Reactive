// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// Why a run has to run again.
/// </summary>
public readonly struct RunInvalidation
{
    private readonly DispatcherObject? _source;
    private readonly int _id;
    private readonly Binding _property;

    /// <summary>Creates the reason for a run that was notified by the object of a property.</summary>
    internal RunInvalidation(Binding property, Run? writer)
    {
        _property = property;
        Writer = writer;
    }

    internal RunInvalidation(DispatcherObject? source, int id, Run? writer)
    {
        _source = source;
        _id = id;
        Writer = writer;
    }

    /// <summary>
    /// Gets the value that has changed. The run has read it, or a computed value that depends on it. It is empty after
    /// <see cref="Run.Invalidate()"/>.
    /// </summary>
    public Binding Source => _property.IsEmpty ? Diagnostics.GetBinding(_source, _id) : _property;

    /// <summary>
    /// Gets the run that has changed the value, or <see langword="null"/> for a change outside of runs, such as one of an event handler.
    /// </summary>
    public Run? Writer { get; }

    /// <summary>Marks the runs that read a computed value which depends on the changed one.</summary>
    internal void MarkReadersOf(ReactiveValue value) => value.Entry.MarkReaders(_source!, _id, Writer);

    /// <summary>
    /// Describes the change, such as <c>Panel.Width, written by MeasureRun</c>.
    /// </summary>
    /// <returns>The description.</returns>
    public override string ToString()
    {
        var source = !_property.IsEmpty ? _property.ToString() : _source is null ? "Invalidate" : Diagnostics.Describe(_source, _id);
        return Writer is null ? source : $"{source}, written by {Writer}";
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// Makes a partial property bindable: runs that read it run again after a change.
/// </summary>
/// <remarks>
/// <code>
/// public sealed partial class Service
/// {
///     [Bindable] public partial double Memory { get; set; }
///     [Bindable] public partial double Limit { get; set; } = 256;
/// }
/// </code>
/// The generator writes the property, and a property <c>Bind</c> of the class with a <see cref="Binding{T}"/> for each of them, such as
/// <c>service.Bind.Limit</c>. The class needs no base class. A property costs its value only, until somebody reads it in a run.
/// </remarks>
[AttributeUsage(AttributeTargets.Property, Inherited = false)]
public sealed class BindableAttribute : Attribute
{
    /// <summary>
    /// Gets or sets a value indicating whether a run can write the property after it has read it. The run then runs again. By default such
    /// a write throws, because what the run has made from the old value would be out of date.
    /// </summary>
    /// <remarks>Use it for a value that a run corrects, such as an offset that has to stay in the size of a content.</remarks>
    public bool IsCorrected { get; set; }

    /// <summary>
    /// For frameworks: gets or sets a number that you choose, for a property whose object notifies the runs itself. The class then implements
    /// <see cref="IRunNotifier"/>. By default 0: the library knows who has read the property.
    /// </summary>
    /// <remarks>Properties that are read by the same runs have the same number.</remarks>
    public int Kind { get; set; }
}

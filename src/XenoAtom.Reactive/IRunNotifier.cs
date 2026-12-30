// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive;

/// <summary>
/// For frameworks: an object that knows itself which runs depend on its properties, and notifies them. The library then remembers nothing about them.
/// </summary>
/// <remarks>
/// <para>
/// Use it for an object of which there are thousands, whose properties are always read by the same runs, such as the width of a control by the layout
/// around it. These properties have a <see cref="BindableAttribute.Kind"/>. All other runs are recorded as always, and so is a source that such a property
/// follows.
/// </para>
/// <para>
/// Both methods must say the same: a run for which <see cref="Notifies"/> is <see langword="true"/>, and which <see cref="NotifyRuns"/> forgets, keeps the
/// old value, and nobody hears of it. Run the tests with the switch <c>XenoAtom.Reactive.CheckNotifications</c>, which finds this.
/// </para>
/// </remarks>
public interface IRunNotifier
{
    /// <summary>
    /// Gets whether <see cref="NotifyRuns"/> invalidates a run for a kind. Then the read of such a property in this run is not recorded.
    /// </summary>
    /// <param name="run">The run that reads a property of this object.</param>
    /// <param name="kind">The <see cref="BindableAttribute.Kind"/> of the property.</param>
    /// <returns>Whether the run is notified.</returns>
    /// <remarks>
    /// It is called for each read of such a property in a run, so it has to be fast. It is not called for the function of a <see cref="Computed{T}"/>, which is
    /// always recorded. When the run writes the property after it has read it, the write does not throw, and the run runs again.
    /// </remarks>
    bool Notifies(Run run, int kind);

    /// <summary>
    /// Called after a property with a <see cref="BindableAttribute.Kind"/> has changed, or follows another source. Call
    /// <see cref="Run.Invalidate(Binding)"/> of each run for which <see cref="Notifies"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="property">The property of this object.</param>
    /// <param name="kind">Its kind.</param>
    /// <remarks>
    /// It is called in the middle of a write, so it must not run anything and must not write any value. When the hook of a run throws, the others are notified
    /// nevertheless, and the exception comes out of the write.
    /// </remarks>
    void NotifyRuns(Binding property, int kind);
}

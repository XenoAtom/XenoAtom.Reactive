namespace XenoAtom.Reactive;

/// <summary>
/// The case of an <see cref="AsyncValue{T}"/> that is not there yet.
/// </summary>
public sealed class Loading
{
    private Loading()
    {
    }

    /// <summary>
    /// Gets the only instance.
    /// </summary>
    public static Loading Instance { get; } = new();

    /// <summary>
    /// Returns the name of this case.
    /// </summary>
    /// <returns>The name.</returns>
    public override string ToString() => nameof(Loading);
}

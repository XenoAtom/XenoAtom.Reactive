namespace XenoAtom.Reactive;

/// <summary>
/// The time in which a run reads without depending on what it reads. See <see cref="Run.Untracked"/>.
/// </summary>
public readonly ref struct UntrackedScope
{
    private readonly ReactiveContext? _context;
    private readonly Run? _tracker;

    internal UntrackedScope(ReactiveContext context)
    {
        _context = context;
        _tracker = context.Tracker;
        context.Tracker = null;
    }

    /// <summary>
    /// Ends the scope: the run depends again on what it reads.
    /// </summary>
    public void Dispose()
    {
        // Only for the run that has opened the scope, when it still runs.
        if (_tracker is not null && ReferenceEquals(_context!.Running, _tracker))
        {
            _context.Tracker = _tracker;
        }
    }
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

/// <summary>
/// The smallest user interface that has phases. The library knows none of this: a phase is an order of runs, and rendering is a run
/// that only reads.
/// </summary>
internal sealed class FakeApp : TestLoop
{
    private readonly RunQueue _queue;

    public FakeApp(Control root)
    {
        Root = root;
        _queue = new RunQueue(() => IsFrameRequested = true) { MaxRounds = 5 };
        _queue.LoopDetected += loop => Loops.Add(loop.ToString());
    }

    public Control Root { get; }

    public bool IsFrameRequested { get; private set; }

    /// <summary>What ran in the last frame, such as <c>Measure Label</c>.</summary>
    public List<string> Log { get; } = [];

    public List<string> Loops { get; } = [];

    /// <summary>Runs code in an app that shows a control.</summary>
    public static void Show(Control root, Action<FakeApp> test)
    {
        var app = new FakeApp(root);
        app.Start();
        try
        {
            root.Attach(app, depth: 0);
            try
            {
                test(app);
            }
            finally
            {
                root.Detach();
            }
        }
        finally
        {
            app.Stop();
        }
    }

    public string Frame()
    {
        Log.Clear();
        Turn();
        IsFrameRequested = false;
        _queue.Flush();
        return string.Join(", ", Log);
    }

    public Run AddBinding(Action action) => _queue.Add(action, order: 0);

    public PhaseRun AddPhase(Control control, Phase phase, Action action) => new(this, control, phase, action);

    public enum Phase
    {
        Bind,
        Measure,
        Render,
    }

    public sealed class PhaseRun : Run
    {
        private readonly FakeApp _app;
        private readonly Control _control;
        private readonly Phase _phase;
        private readonly Action _action;

        public PhaseRun(FakeApp app, Control control, Phase phase, Action action)
        {
            (_app, _control, _phase, _action) = (app, control, phase, action);
            app._queue.Enqueue(this);
        }

        // Children measure themselves before their parents, and draw after them.
        public override int Order => ((int)_phase << 16) + (_phase == Phase.Measure ? 0xFFFF - _control.Depth : _control.Depth);

        public override bool IsPure => _phase == Phase.Render;

        public override string ToString() => $"{_phase} {_control.GetType().Name}";

        protected override void Execute()
        {
            _app.Log.Add(ToString());
            _action();
        }

        protected override void OnInvalidated(in RunInvalidation invalidation) => _app._queue.Enqueue(this, invalidation);
    }
}

internal abstract partial class Control : DispatcherObject
{
    private readonly List<Run> _runs = [];

    [Bindable] public partial int Width { get; protected set; }

    public int Depth { get; private set; }

    public string Picture { get; private set; } = "";

    protected virtual IEnumerable<Control> Children => [];

    protected FakeApp? App { get; private set; }

    public virtual void Attach(FakeApp app, int depth)
    {
        (App, Depth) = (app, depth);
        if (!TryAcquire(app.Dispatcher!))
        {
            throw new InvalidOperationException("The control belongs to another app.");
        }

        _runs.Add(app.AddPhase(this, FakeApp.Phase.Measure, () => Width = Measure()));
        _runs.Add(app.AddPhase(this, FakeApp.Phase.Render, () => Picture = Render()));
        foreach (var child in Children)
        {
            child.Attach(app, depth + 1);
        }
    }

    public virtual void Detach()
    {
        foreach (var child in Children)
        {
            child.Detach();
        }

        _runs.ForEach(static run => run.Dispose());
        _runs.Clear();
        App = null;
    }

    public void AddBinding(Action action) => _runs.Add(App!.AddBinding(action));

    protected abstract int Measure();

    protected abstract string Render();
}

internal sealed partial class Label : Control
{
    [Bindable] public partial string Text { get; set; } = "";

    [Bindable] public partial string Color { get; set; } = "white";

    protected override int Measure() => Text.Length;

    protected override string Render() => $"<{Color}>{Text}";
}

internal sealed class Stack(params Control[] children) : Control
{
    protected override IEnumerable<Control> Children => children;

    protected override int Measure() => children.Sum(static child => child.Width);

    protected override string Render() => $"stack of {Width}";
}

/// <summary>Shows a control for each item, and creates and removes only what has changed.</summary>
internal sealed class ItemsView(BindableList<string> items) : Control
{
    private readonly List<Label> _labels = [];
    private long _position;

    public int Created { get; private set; }

    public string Texts => string.Join(' ', _labels.Select(static label => label.Text));

    protected override IEnumerable<Control> Children => _labels;

    public override void Attach(FakeApp app, int depth)
    {
        base.Attach(app, depth);
        AddBinding(Update);
    }

    protected override int Measure()
    {
        // The children are known only after the bindings. A child wakes this run when it gets its width.
        _ = items.Count;
        return _labels.Sum(static label => label.Width);
    }

    protected override string Render() => $"list of {Width}";

    private void Update() => items.SynchronizeTo(_labels, ref _position, Create, static label => label.Detach());

    private Label Create(string text)
    {
        Created++;
        var label = new Label { Text = text };
        label.Attach(App!, Depth + 1);
        return label;
    }
}

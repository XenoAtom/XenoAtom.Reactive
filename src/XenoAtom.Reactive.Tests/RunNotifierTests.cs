// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive.Tests;

/// <summary>Objects that notify their runs themselves.</summary>
[TestClass]
public sealed partial class RunNotifierTests
{
    [TestMethod]
    public void NotifiedRun_RunsAgain_AndCostsNoMemory()
    {
        var box = new Box { Width = 1 };
        var layout = box.Layout = new LayoutRun(box);
        layout.Update();
        Assert.IsFalse(box.Bind.Width.GetProperty().HasTable(box), "Nobody has to remember the read.");
        Assert.IsEmpty(ReactiveInspector.GetReads(layout));

        box.Width = 2;
        Assert.IsTrue(layout.IsInvalid);
        layout.Update();
        Assert.AreEqual(2, layout.Seen);
        box.Width = 2;
        Assert.IsFalse(layout.IsInvalid, "The value is the same.");
        box.Color = 5;
        Assert.IsFalse(layout.IsInvalid, "It is not notified of this kind, and has not read it.");
    }

    [TestMethod]
    public void OtherRuns_AreRecorded()
    {
        var box = new Box { Width = 1 };
        box.Layout = new LayoutRun(box);
        box.Layout.Update();
        var twice = new Computed<int>(() => box.Width * 2);
        var other = new TestRun(() => _ = twice.Value + box.Color);
        other.Update();
        Assert.HasCount(2, ReactiveInspector.GetReads(other));
        box.Width = 3;
        Assert.IsTrue(other.IsInvalid);
        Assert.IsTrue(box.Layout.IsInvalid);
        Assert.AreEqual(6, twice.Value);
        other.Update();
        box.Color = 1;
        Assert.IsTrue(other.IsInvalid);

        // A run that is notified of one kind reads the property of another one: this is recorded.
        box.Layout.ReadsColor = true;
        box.Layout.Update();
        box.Color = 2;
        Assert.IsTrue(box.Layout.IsInvalid);
    }

    [TestMethod]
    public void NotifiedRun_DependsOnTheSourceOfTheProperty()
    {
        var (box, width) = (new Box { Width = 1 }, new State<int>(10));
        var layout = box.Layout = new LayoutRun(box);
        layout.Update();
        box.Bind.Width.BindTo(width);
        Assert.IsTrue(layout.IsInvalid, "It has another source.");
        layout.Update();
        Assert.AreEqual(10, layout.Seen);
        Assert.AreSequenceEqual([(Binding)(Binding<int>)width], ReactiveInspector.GetReads(layout));

        width.Value = 20;
        Assert.IsTrue(layout.IsInvalid);
        layout.Update();
        Assert.AreEqual(20, layout.Seen);
        box.Width = 30;
        Assert.AreEqual(30, width.Value);
        layout.Update();
        Assert.AreEqual(30, layout.Seen);

        box.Bind.Width.Unbind();
        Assert.IsTrue(layout.IsInvalid);
        layout.Update();
        Assert.AreEqual(30, layout.Seen);
        width.Value = 40;
        Assert.IsFalse(layout.IsInvalid);

        var change = ReactiveInspector.Override(box.Bind.Width, 7);
        Assert.IsTrue(layout.IsInvalid);
        layout.Update();
        Assert.AreEqual(7, layout.Seen);
        Assert.IsTrue(change.Restore());
        layout.Update();
        Assert.AreEqual(30, layout.Seen);
    }

    [TestMethod]
    public void Listener_HearsTheWriteAndTheReason()
    {
        var box = new Box { Width = 1 };
        box.Layout = new LayoutRun(box);
        box.Layout.Update();
        var log = new Log();
        log.Start();
        try
        {
            box.Width = 2;
            box.Layout.Update();
            var writer = new TestRun(() => box.Width = 3);
            writer.Update();
        }
        finally
        {
            log.Stop();
        }

        Assert.AreSequenceEqual(
            ["Box.Width", "LayoutRun: Box.Width", "Box.Width, by TestRun", "LayoutRun: Box.Width, written by TestRun"],
            log.Lines);
    }

    [TestMethod]
    public void WriteAfterTheRead_RunsAgain_AndAPureRunCannotWrite()
    {
        var box = new Box { Width = 1 };
        var layout = box.Layout = new LayoutRun(box) { Limit = 5 };
        box.Width = 9;
        layout.Update();
        Assert.IsTrue(layout.IsInvalid);
        layout.Update();
        Assert.AreEqual(5, layout.Seen);
        Assert.IsFalse(layout.IsInvalid);

        var pure = new PureRun(() => box.Width = 4);
        Assert.ThrowsExactly<InvalidOperationException>(() => pure.Update());
        Assert.AreEqual(5, box.Width);

        // What a run has created itself it can write.
        var created = new PureRun(static () => new Box { Width = 4 }.Width = 5);
        Assert.IsTrue(created.Update());
    }

    [TestMethod]
    public void Object_BelongsToTheDispatcher() => TestLoop.Run(static loop =>
    {
        var box = new Box { Width = 1 };
        box.Layout = new LayoutRun(box);
        box.Layout.Update();
        Assert.AreEqual(1, box.Layout.Seen);
        Assert.AreSame(loop.Dispatcher, box.Dispatcher);
        Assert.IsFalse(box.Bind.Width.GetProperty().HasTable(box));
        TestLoop.OnOtherThread(() =>
        {
            Assert.Contains("another thread", Assert.ThrowsExactly<InvalidOperationException>(() => box.Width = 2).Message);
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = box.Width);
        });
        Assert.AreEqual(1, box.Width);
    });

    [TestMethod]
    public void ObjectWithoutADispatcher_WorksToo() => TestLoop.Run(static _ =>
    {
        var (model, seen) = (new Model { Width = 1 }, 0);
        var run = new TestRun(() => seen = model.Width);
        model.Reader = run;
        run.Update();
        model.Width = 2;
        Assert.IsTrue(run.Update());
        Assert.IsFalse(run.Update());
        model.Width = 3;
        Assert.IsTrue(run.Update());
        Assert.AreEqual(3, seen);
        TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(() => model.Width = 4));
    });

    [TestMethod]
    public void ReadsAndWrites_AllocateNothing()
    {
        var box = new Box();
        box.Layout = new LayoutRun(box);
        box.Layout.Update();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 1; i < 100; i++)
        {
            box.Width = i;
            box.Layout.Update();
        }

        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [TestMethod]
    public void ForgottenRun_IsAnErrorWithTheCheck()
    {
        var box = new Box { Width = 1 };
        var layout = box.Layout = new LayoutRun(box);
        layout.Update();
        box.Forgets = true;
        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => box.Width = 2);
        Assert.Contains("Box.Width has changed", exception.Message);
        Assert.Contains("\"LayoutRun\"", exception.Message);
        Assert.ThrowsExactly<InvalidOperationException>(() => box.Bind.Width.BindTo(new State<int>(3)));

        // It has to run anyway, or not at all any more: then nothing is forgotten.
        layout.Invalidate();
        box.Width = 4;
        layout.Update();
        layout.Dispose();
        box.Width = 5;
    }

    [TestMethod]
    public void RunThatIsNotifiedNoMore_IsRecorded()
    {
        var box = new Box { Width = 1 };
        var layout = box.Layout = new LayoutRun(box);
        layout.Update();
        box.Layout = null;

        // The one who changes this has to say so: the run has read the property before.
        Assert.ThrowsExactly<InvalidOperationException>(() => box.Width = 2);
        layout.Invalidate();
        layout.Update();
        Assert.HasCount(1, ReactiveInspector.GetReads(layout));
        box.Width = 3;
        Assert.IsTrue(layout.IsInvalid);

        // And back.
        box.Layout = layout;
        layout.Update();
        Assert.IsEmpty(ReactiveInspector.GetReads(layout));
        box.Width = 4;
        Assert.IsTrue(layout.IsInvalid);
    }

    /// <summary>The same as in <see cref="InspectionTests.Listener_SeesTheValueBeforeAndAfterAWrite"/>, for a property that no run is recorded for.</summary>
    [TestMethod]
    public void Listener_SeesTheValueBeforeAndAfterAWrite()
    {
        var other = new State<int>(7);
        var box = new Box { Width = 2 };
        box.Layout = new LayoutRun(box);
        box.Layout.Update();
        _ = new Computed<int>(() => other.Value).Value;
        var reader = new TestRun(() => _ = other.Value);
        reader.Update();
        var log = new Log { HasValues = true };
        log.Start();
        try
        {
            box.Width = 3;
            box.Width = 3;
            box.Bind.Width.BindTo(other);
            box.Width = 8;
            box.Bind.Width.Unbind();
            box.Bind.Width.BindTo(other);
            box.Bind.Width.BindTo(9);
            var change = ReactiveInspector.Override(box.Bind.Width, 10);
            box.Layout.Update();
            box.Width = 11;
            change.Restore();
        }
        finally
        {
            log.Stop();
        }

        Assert.AreSequenceEqual(
            [
                "Box.Width: 2 -> 3",
                "Box.Width: 3 -> 7",
                "State<Int32>: 7 -> 8",
                "Box.Width: 8 -> 8",
                "Box.Width: 8 -> 8",
                "Box.Width: 8 -> 9",
                "Box.Width: 9 -> 10",
                "Override of Box.Width: 10 -> 11",
                "Box.Width: 11 -> 9",
            ],
            log.Lines);
    }

    [TestMethod]
    public void EndlessWrites_EndWithAReportThatNamesTheProperty()
    {
        var (queue, reports, count) = (new RunQueue(), new List<string>(), 0);
        queue.LoopDetected += loop => reports.Add(loop.ToString());
        var box = new Box { Width = 1 };
        Run? run = null;
        run = queue.Add(() =>
        {
            count++;
            box.Width++;
        });
        box.Reader = run;
        Assert.IsFalse(queue.Flush());
        Assert.AreEqual(queue.MaxRounds, count);
        Assert.HasCount(1, reports);
        Assert.Contains("Box.Width, written by", reports[0]);
        run.Dispose();
    }

    [TestMethod]
    public void HookThatThrows_HidesNothing()
    {
        var box = new Box { Width = 1 };
        var layout = box.Layout = new LayoutRun(box);
        layout.Update();
        var other = new TestRun(() => _ = box.Width) { WhenInvalidated = static () => throw new FormatException() };
        other.Update();
        Assert.ThrowsExactly<FormatException>(() => box.Width = 2);
        Assert.IsTrue(layout.IsInvalid);
        Assert.IsTrue(other.IsInvalid);
    }

    [TestMethod]
    public void ObjectsAndRuns_CanBeCollected()
    {
        var box = new Box { Width = 1 };
        var (run, other) = Create(box);
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.IsFalse(run.IsAlive, "The run is disposed, and the object that it has read is still there.");
        Assert.IsFalse(other.IsAlive);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static (WeakReference Run, WeakReference Other) Create(Box box)
        {
            var layout = box.Layout = new LayoutRun(box);
            layout.Update();
            layout.Dispose();
            box.Layout = null;
            var other = new Box();
            other.Layout = new LayoutRun(other);
            other.Layout.Update();
            return (new WeakReference(layout), new WeakReference(other));
        }
    }

    private const int LayoutKind = 1;
    private const int PictureKind = 2;

    private sealed partial class Box : DispatcherObject, IRunNotifier
    {
        public LayoutRun? Layout { get; set; }

        public bool Forgets { get; set; }

        public Run? Reader { get; set; }

        [Bindable(Kind = LayoutKind)]
        public partial int Width { get; set; }

        [Bindable(Kind = PictureKind)]
        public partial int Color { get; set; }

        bool IRunNotifier.Notifies(Run run, int kind) => kind == LayoutKind && (ReferenceEquals(run, Layout) || ReferenceEquals(run, Reader));

        void IRunNotifier.NotifyRuns(Binding property, int kind)
        {
            if (kind == LayoutKind && !Forgets)
            {
                Layout?.Invalidate(property);
                Reader?.Invalidate(property);
            }
        }
    }

    /// <summary>One that knows no dispatcher.</summary>
    private sealed partial class Model : IRunNotifier
    {
        public Run? Reader { get; set; }

        [Bindable(Kind = LayoutKind)]
        public partial int Width { get; set; }

        bool IRunNotifier.Notifies(Run run, int kind) => ReferenceEquals(run, Reader);

        void IRunNotifier.NotifyRuns(Binding property, int kind) => Reader?.Invalidate(property);
    }

    private sealed class LayoutRun(Box box) : Run
    {
        public int Seen { get; private set; }

        public int Limit { get; init; } = int.MaxValue;

        public bool ReadsColor { get; set; }

        protected override void Execute()
        {
            Seen = box.Width;
            if (Seen > Limit)
            {
                box.Width = Limit;
            }

            if (ReadsColor)
            {
                _ = box.Color;
            }
        }
    }

    private sealed class PureRun(Action action) : Run
    {
        public override bool IsPure => true;

        protected override void Execute() => action();
    }

    private sealed class Log : ChangeListener
    {
        private object? _old;

        /// <summary>Gets whether it writes values instead of runs.</summary>
        public bool HasValues { get; init; }

        public List<string> Lines { get; } = [];

        protected override void OnWriting(Binding value, Run? writer) => ReactiveInspector.TryGetValue(value, out _old);

        protected override void OnWritten(Binding value, Run? writer)
        {
            ReactiveInspector.TryGetValue(value, out var now);
            Lines.Add(HasValues ? $"{value}: {_old} -> {now}" : writer is null ? $"{value}" : $"{value}, by {writer}");
            _old = "?";
        }

        protected override void OnWoken(Run run, in RunInvalidation reason)
        {
            if (!HasValues)
            {
                Lines.Add($"{run}: {reason}");
            }
        }
    }
}

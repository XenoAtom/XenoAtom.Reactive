// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed partial class OwnershipTests
{
    [TestMethod]
    public void Object_IsFree_UntilARunReadsIt()
    {
        var state = new State<int>(1);
        var app = new TestLoop();
        app.Start();

        // A worker prepares it, and an event handler reads it.
        TestLoop.OnOtherThread(() => state.Value = 2);
        Assert.AreEqual(2, state.Value);
        TestLoop.OnOtherThread(() => state.Value = 3);
        Assert.AreSame(app.Dispatcher, state.Dispatcher);

        var run = new TestRun(() => _ = state.Value);
        run.Update();
        TestLoop.OnOtherThread(() =>
        {
            Assert.IsFalse(state.CheckAccess());
            Assert.AreSame(app.Dispatcher, state.Dispatcher);
            Assert.ThrowsExactly<InvalidOperationException>(state.VerifyAccess);
            Assert.ThrowsExactly<InvalidOperationException>(() => state.Value = 4);
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = state.Value);
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = state.Peek());
            Assert.ThrowsExactly<InvalidOperationException>(() => run.Update());
            Assert.ThrowsExactly<InvalidOperationException>(run.Invalidate);
            Assert.ThrowsExactly<InvalidOperationException>(run.Dispose);
            var exception = Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => _ = state.Value).Update());
            Assert.Contains("State<Int32>", exception.Message);
        });
        Assert.AreEqual(3, state.Value);

        // Free again.
        app.Stop();
        TestLoop.OnOtherThread(() => state.Value = 4);
        TestLoop.OnOtherThread(() => TestLoop.Run(_ =>
        {
            Assert.IsTrue(run.Update());
            Assert.IsTrue(state.CheckAccess());
        }));
        Assert.AreEqual(4, state.Value);
    }

    [TestMethod]
    public void Run_ReadBeforeTheStart_BelongsToTheDispatcherAfterIt()
    {
        var state = new State<int>(1);
        var length = new Computed<int>(() => state.Value * 2);
        var run = new TestRun(() => _ = length.Value);
        run.Update();
        TestLoop.Run(_ =>
        {
            Assert.IsFalse(run.Update());
            state.Value = 2;
            Assert.IsTrue(run.Update());
            TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(() => state.Value = 3));
        });
    }

    [TestMethod]
    public void ComputedValue_ReadBeforeTheStart_GivesItsInputsToTheDispatcher()
    {
        // A run that stays keeps the computed value among the readers of its input, so that it need not compare it.
        var state = new State<int>(1);
        var twice = new Computed<int>(() => state.Value * 2);
        var before = new TestRun(() => _ = twice.Value);
        before.Update();
        TestLoop.Run(loop =>
        {
            new TestRun(() => _ = twice.Value).Update();
            TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(() => state.Value = 3));
            state.Value = 2;
            Assert.IsTrue(before.Update());
        });
        TestLoop.OnOtherThread(() => state.Value = 3);
        Assert.AreEqual(6, twice.Value);
    }

    [TestMethod]
    public void ComputedValue_ReadOutsideOfRuns_CannotBeUsedByAnotherThread() => TestLoop.Run(static loop =>
    {
        // No run has read the value itself, but its function has read something that belongs to the dispatcher.
        var (state, other, count) = (new State<int>(1), new State<int>(1), 0);
        Computed<int>? twice = null;
        var isAsked = false;
        twice = new Computed<int>(() =>
        {
            count++;
            if (isAsked)
            {
                Ask();
            }

            return state.Value * 2;
        });
        Assert.AreEqual(2, twice.Value);

        // The other thread leaves the function as it is, so that it does not run without a reason.
        Ask();
        other.Value++;
        Assert.AreEqual((2, 1), (twice.Value, count));

        // The same while the function runs. It does not read itself.
        isAsked = true;
        state.Value = 2;
        Assert.AreEqual(4, twice.Value);

        void Ask() => TestLoop.OnOtherThread(() =>
        {
            Assert.IsFalse(twice!.CheckAccess());
            Assert.AreSame(loop.Dispatcher, twice.Dispatcher);
            var exception = Assert.ThrowsExactly<InvalidOperationException>(() => _ = twice!.Peek());
            Assert.Contains("belongs to the dispatcher of another thread", exception.Message);
            exception = Assert.ThrowsExactly<InvalidOperationException>(() => _ = twice!.Value);
            Assert.Contains("belongs to the dispatcher of another thread", exception.Message);
        });
    });

    [TestMethod]
    public void TryAcquire_GivesAFreeObjectToOneOfTwoThreads()
    {
        var first = new TestLoop();
        first.Start();
        TestLoop.OnOtherThread(() => TestLoop.Run(second =>
        {
            var control = new Control();
            Assert.IsTrue(control.TryAcquire(first.Dispatcher!));
            Assert.IsTrue(control.TryAcquire(first.Dispatcher!));
            Assert.IsFalse(control.TryAcquire(second.Dispatcher!));
            Assert.AreSame(first.Dispatcher, control.Dispatcher);
            Assert.IsFalse(control.CheckAccess());
            control.Release(second.Dispatcher!);
            Assert.IsFalse(control.CheckAccess());
            control.Release(first.Dispatcher!);
            Assert.IsTrue(control.CheckAccess());
            Assert.IsTrue(control.TryAcquire(second.Dispatcher!));
            Assert.ThrowsExactly<ArgumentNullException>(() => control.Release(null!));
        }));
        first.Stop();
    }

    [TestMethod]
    public void Object_CanDecideAboutOtherThreads()
    {
        // XenoAtom.Terminal.UI needs both: a part follows the thread of its parent, and a control that no window shows can move.
        var parent = new Control();
        var part = new Part(parent);
        TestLoop.Run(first =>
        {
            Assert.IsTrue(parent.TryAcquire(first.Dispatcher!));
            Assert.IsTrue(part.CheckAccess());
            TestLoop.OnOtherThread(() => TestLoop.Run(second =>
            {
                Assert.IsFalse(part.CheckAccess());
                Assert.ThrowsExactly<InvalidOperationException>(part.VerifyAccess);
                Assert.ThrowsExactly<InvalidOperationException>(parent.VerifyAccess);

                parent.CanMove = true;
                parent.VerifyAccess();
                Assert.IsTrue(parent.TryAcquire(second.Dispatcher!));
                part.VerifyAccess();
            }));
        });
    }

    [TestMethod]
    public void Object_ThatFollowsAnother_BelongsToTheDispatcherThatReadsIt_UntilItIsReleased()
    {
        var parent = new Control();
        var part = new Part(parent);
        TestLoop.Run(first =>
        {
            Assert.IsTrue(parent.TryAcquire(first.Dispatcher!));
            using (var run = new TestRun(() => _ = part.Value))
            {
                run.Update();
            }

            Assert.AreSame(first.Dispatcher, part.OwnerDispatcher);
            TestLoop.OnOtherThread(() => TestLoop.Run(second =>
            {
                Assert.IsFalse(part.CheckAccess());
                Assert.AreSame(first.Dispatcher, part.OwnerDispatcher);

                parent.CanMove = true;
                parent.VerifyAccess();
                Assert.IsTrue(parent.TryAcquire(second.Dispatcher!));
                part.VerifyAccess();
                Assert.AreNotSame(first.Dispatcher, part.OwnerDispatcher);
                new TestRun(() => _ = part.Value).Update();
                Assert.AreSame(second.Dispatcher, part.OwnerDispatcher);
            }));
        });
    }

    private class Control : DispatcherObject
    {
        public bool CanMove { get; set; }

        protected override bool CheckAccessFromOtherThread(Dispatcher owner)
        {
            if (CanMove)
            {
                Release(owner);
            }

            return CanMove;
        }
    }

    private sealed partial class Part : DispatcherObject
    {
        private static readonly Dispatcher s_follows = Dispatcher.CreateUnbound();
        private readonly Control _parent;

        public Part(Control parent)
        {
            _parent = parent;
            SetOwner(s_follows);
        }

        [Bindable]
        public partial int Value { get; set; }

        protected override Dispatcher Unowned => s_follows;

        protected override bool CheckAccessFromOtherThread(Dispatcher owner)
        {
            if (!_parent.CheckAccess())
            {
                return false;
            }

            // It may belong to the dispatcher that its parent has left.
            Release(owner);
            return true;
        }
    }
}

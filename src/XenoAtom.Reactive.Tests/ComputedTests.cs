// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class ComputedTests
{
    [TestMethod]
    public void Invalidate_OfItsRun_ComputesItAgain() => TestLoop.Run(static _ =>
    {
        var (factor, count) = (2, new State<int>(1));
        Run function = null!;
        var total = new Computed<int>(() =>
        {
            function = Run.Current!;
            return count.Value * factor;
        });
        var seen = new List<int>();
        var queue = new RunQueue();
        queue.Add(() => seen.Add(total.Value));
        queue.Flush();

        factor = 3;
        function.Invalidate();
        queue.Flush();
        count.Value = 2;
        queue.Flush();
        Assert.AreSequenceEqual([2, 3, 6], seen);
    });

    [TestMethod]
    public void Text_IsTheOneOfACopy()
    {
        // The method of a struct can change it, which nobody would be told about.
        var state = new State<Counter>(default);
        var computed = new Computed<Counter>(() => state.Value);
        var live = new LiveState<Counter>(default);
        Assert.AreEqual("1 1 1", $"{state} {computed} {live}");
        Assert.AreEqual("1 1 1", $"{state} {computed} {live}");
        Assert.AreEqual(0, state.Value.Count + computed.Value.Count + live.Value.Count);
    }

    [TestMethod]
    public void Function_RunsWhenItIsReadAndAnInputHasChanged() => WithAndWithoutLoop(static () =>
    {
        var state = new State<int>(1);
        var count = 0;
        var twice = new Computed<int>(() =>
        {
            count++;
            return state.Value * 2;
        });
        Assert.AreEqual(0, count);
        Assert.AreEqual(2, twice.Value);
        Assert.AreEqual(2, twice.Peek());
        Assert.AreEqual("2", twice.ToString());
        Assert.AreEqual(1, count);
        state.Value = 2;
        state.Value = 3;
        Assert.AreEqual(1, count);
        Assert.AreEqual(6, twice.Value);
        Assert.AreEqual(2, count);
    });

    [TestMethod]
    public void IsNeededBy_FindsTheRunsBehindComputedValues()
    {
        var state = new State<int>(1);
        Run? function = null;
        var first = new Computed<int>(() =>
        {
            function = Run.Current;
            return state.Value;
        });
        var second = new Computed<int>(() => first.Value + 1);
        var third = new Computed<int>(() => first.Value + second.Value);
        Assert.AreEqual(3, third.Value);
        Assert.IsFalse(function!.IsNeededBy(static _ => true));

        using var one = new TestRun(() => _ = third.Value);
        using var two = new TestRun(() => _ = first.Value);
        one.Update();
        Assert.IsTrue(function.IsNeededBy(run => run == one));
        Assert.IsFalse(function.IsNeededBy(run => run == two));
        two.Update();
        Assert.IsTrue(function.IsNeededBy(run => run == two));
        Assert.IsFalse(function.IsNeededBy(run => run != one && run != two));

        // A run that computes nothing is there for itself, until it has ended.
        Assert.IsTrue(one.IsNeededBy(run => run == one));
        Assert.IsFalse(one.IsNeededBy(run => run == two));
        one.Dispose();
        Assert.IsFalse(one.IsNeededBy(static _ => true));
        Assert.IsFalse(function.IsNeededBy(run => run == one));
        two.Dispose();
        Assert.IsFalse(function.IsNeededBy(static _ => true));
        Assert.ThrowsExactly<ArgumentNullException>(() => function.IsNeededBy(null!));
    }

    [TestMethod]
    public void EqualResult_StopsThere() => WithAndWithoutLoop(static () =>
    {
        var number = new State<int>(1);
        var isEven = new Computed<bool>(() => number.Value % 2 == 0);
        var text = new Computed<string>(() => isEven.Value ? "even" : "odd");
        var shown = "";
        var run = new TestRun(() => shown = text.Value);
        run.Update();

        // The run is marked, because nobody knows the result yet. Then it finds out that it has nothing to do.
        number.Value = 3;
        Assert.IsTrue(run.IsInvalid);
        Assert.IsFalse(run.Update());
        Assert.IsFalse(run.IsInvalid);
        number.Value = 4;
        Assert.IsTrue(run.Update());
        Assert.AreEqual("even", shown);
    });

    [TestMethod]
    public void Diamond_ComputesOnce()
    {
        var state = new State<int>(1);
        var (left, right) = (new Computed<int>(() => state.Value + 1), new Computed<int>(() => state.Value * 10));
        var (count, result) = (0, 0);
        var sum = new Computed<int>(() =>
        {
            count++;
            return left.Value + right.Value;
        });
        var run = new TestRun(() => result = sum.Value);
        run.Update();
        state.Value = 2;
        run.Update();
        Assert.AreEqual((23, 2, 2), (result, count, run.Count));
        Assert.HasCount(1, run.Invalidations);
        Assert.AreEqual("State<Int32>", run.Invalidations[0]);
    }

    [TestMethod]
    public void Inputs_AreComparedInTheOrderOfTheReads()
    {
        // The second computed value only makes sense as long as the first one is true.
        var items = new BindableList<int>([1]);
        var hasItems = new Computed<bool>(() => items.Count > 0);
        var last = new Computed<int>(() => items[^1]);
        var shown = -1;
        var run = new TestRun(() => shown = hasItems.Value ? last.Value : 0);
        run.Update();
        items.Clear();
        Assert.IsTrue(run.Update());
        Assert.AreEqual(0, shown);
    }

    [TestMethod]
    public void Exception_IsKeptLikeAValue() => WithAndWithoutLoop(static () =>
    {
        var state = new State<int>(0);
        var count = 0;
        var quotient = new Computed<int>(() =>
        {
            count++;
            return 10 / state.Value;
        });
        Assert.ThrowsExactly<DivideByZeroException>(() => quotient.Value);
        Assert.ThrowsExactly<DivideByZeroException>(() => quotient.Peek());
        Assert.AreEqual(1, count);

        var run = new TestRun(() => _ = quotient.Value);
        Assert.ThrowsExactly<DivideByZeroException>(() => run.Update());
        state.Value = 5;
        Assert.IsTrue(run.Update());
        Assert.AreEqual(2, quotient.Value);
    });

    [TestMethod]
    public void Exception_OfTheComparison_IsKeptLikeAValue() => WithAndWithoutLoop(static () =>
    {
        var state = new State<int>(1);
        var picky = new Computed<Picky>(() => new Picky(state.Value));
        var queue = new RunQueue();
        var shown = 0;
        var run = queue.Add(() => shown = picky.Value.Number);
        queue.Flush();
        state.Value = Picky.Bad;
        Assert.ThrowsExactly<FormatException>(() => queue.Flush());
        Assert.ThrowsExactly<FormatException>(() => picky.Value);
        state.Value = 3;
        queue.Flush();
        Assert.AreEqual((3, false), (shown, run.IsInvalid));
    });

    [TestMethod]
    public void Function_ThatReadsItself_Throws() => WithAndWithoutLoop(static () =>
    {
        Computed<int>? first = null, second = null;
        first = new Computed<int>(() => second!.Value) { Name = "first" };
        second = new Computed<int>(() => first.Value);
        Assert.Contains("\"first\" reads itself", Assert.ThrowsExactly<InvalidOperationException>(() => first.Value).Message);

        // A loop that is there only sometimes.
        var isLoop = new State<bool>(false);
        Computed<int>? self = null;
        self = new Computed<int>(() => isLoop.Value ? self!.Value : 1);
        var run = new TestRun(() => _ = self.Value);
        run.Update();
        isLoop.Value = true;
        Assert.ThrowsExactly<InvalidOperationException>(() => run.Update());
        isLoop.Value = false;
        Assert.IsTrue(run.Update());
        Assert.AreEqual(1, self.Value);
    });

    [TestMethod]
    public void Function_ThatReadsItself_LeavesNothing() => WithAndWithoutLoop(static () =>
    {
        var state = new State<int>(1);
        Computed<int>? self = null;
        self = new Computed<int>(() => state.Value + (state.Value > 0 ? self!.Value : 0));
        var run = new TestRun(() => _ = self.Value);
        Assert.Contains("reads itself", Assert.ThrowsExactly<InvalidOperationException>(() => run.Update()).Message);
        state.Value = 0;
        Assert.IsTrue(run.Update());
        state.Value = 2;
        Assert.ThrowsExactly<InvalidOperationException>(() => run.Update());
        run.Dispose();
        Assert.IsNull(state.Entry.Readers);

        // One that the run has created: the run depends on what it has read, without looking there for ever.
        var creator = new TestRun(() =>
        {
            Computed<int>? created = null;
            created = new Computed<int>(() => state.Value + created!.Value);
            _ = created.Value;
        });
        Assert.ThrowsExactly<InvalidOperationException>(() => creator.Update());
        state.Value = 3;
        Assert.IsTrue(creator.IsInvalid);
    });

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Functions_ThatReadEachOther_WorkAgain_WhenOneStops(bool firstIsReadFirst) => WithAndWithoutLoop(() =>
    {
        // The second one fails while the first one is computed, so it has no result of the first one to depend on.
        var isLoop = new State<bool>(true);
        Computed<int>? second = null;
        var first = new Computed<int>(() => isLoop.Value ? second!.Value : 1);
        second = new Computed<int>(() => first.Value + 1);
        var third = new Computed<int>(() => second.Value + 1);
        var (a, b) = firstIsReadFirst ? (first, third) : (third, first);
        Assert.ThrowsExactly<InvalidOperationException>(() => a.Value);
        Assert.ThrowsExactly<InvalidOperationException>(() => b.Value);
        var (runA, runB) = (new TestRun(() => _ = a.Value), new TestRun(() => _ = b.Value));
        Assert.ThrowsExactly<InvalidOperationException>(() => runA.Update());
        Assert.ThrowsExactly<InvalidOperationException>(() => runB.Update());

        isLoop.Value = false;
        Assert.IsTrue(runB.Update());
        Assert.IsTrue(runA.Update());
        Assert.AreEqual((1, 2, 3), (first.Value, second.Value, third.Value));

        isLoop.Value = true;
        Assert.ThrowsExactly<InvalidOperationException>(() => runA.Update());
        Assert.ThrowsExactly<InvalidOperationException>(() => runB.Update());
        runA.Dispose();
        runB.Dispose();
        Assert.IsNull(isLoop.Entry.Readers);
        isLoop.Value = false;
        Assert.AreEqual((3, 2, 1), (third.Value, second.Value, first.Value));
    });

    [TestMethod]
    public void Function_ThatWrites_Throws()
    {
        var state = new State<int>(1);
#pragma warning disable XAR102 // The analyzer finds the mistake that this test is about.
        var computed = new Computed<int>(() => state.Value = 5) { Name = "total" };
#pragma warning restore XAR102
        Assert.StartsWith("State<Int32> is written in Computed<Int32> \"total\", which must only read.", Assert.ThrowsExactly<InvalidOperationException>(() => computed.Value).Message);
        Assert.AreEqual(1, state.Value);
        Assert.AreEqual(3, new Computed<int>(static () =>
        {
            var list = new BindableList<int> { 1, 2 };
            return list.Sum();
        }).Value);
    }

    [TestMethod]
    public void Input_ReadInTheSameRun_ThenWritten_BringsTheComputedValueUpToDate()
    {
        var state = new State<int>(1);
        var twice = new Computed<int>(() => state.Value * 2);
        var seen = (0, 0);
        new TestRun(() =>
        {
            var before = twice.Peek();
            state.Value = 5;
            seen = (before, twice.Value);
        }).Update();
        Assert.AreEqual((2, 10), seen);
    }

    [TestMethod]
    public void Write_ToAnInputOfAComputedValueThatWasRead_RunsAgain()
    {
        // The state itself was not read by the run, so there is no error, but what the run has made is out of date.
        var state = new State<int>(1);
        var twice = new Computed<int>(() => state.Value * 2);
        var shown = 0;
        var run = new TestRun(() =>
        {
            shown = twice.Value;
            state.Value = 5;
        });
        run.Update();
        Assert.IsTrue(run.IsInvalid);
        run.Update();
        Assert.AreEqual(10, shown);
        Assert.IsFalse(run.IsInvalid);
    }

    [TestMethod]
    public void Function_IsConnected_OnlyWhileARunReadsIt()
    {
        var state = new State<int>(1);
        var first = new Computed<int>(() => state.Value * 2);
        var second = new Computed<int>(() => first.Value + 1);
        Assert.AreEqual(3, second.Value);
        Assert.IsNull(state.Entry.Readers);

        var (a, b) = (new TestRun(() => _ = second.Value), new TestRun(() => _ = second.Value));
        a.Update();
        Assert.IsNotNull(state.Entry.Readers);
        b.Update();
        a.Dispose();
        state.Value++;
        Assert.IsTrue(b.Update());
        b.Dispose();
        Assert.IsNull(state.Entry.Readers);
        Assert.IsNull(first.Entry.Readers);

        state.Value = 10;
        Assert.AreEqual(21, second.Value);
    }

    [TestMethod]
    public void Function_WithoutReaders_SeesChangesOfOtherThreads()
    {
        // Without a loop the values belong to nobody.
        var state = new State<int>(1);
        var twice = new Computed<int>(() => state.Value * 2);
        Assert.AreEqual(2, twice.Value);
        TestLoop.OnOtherThread(() => state.Value = 2);
        Assert.AreEqual(4, twice.Value);
        TestLoop.OnOtherThread(() => state.Value = 3);
        TestLoop.Run(_ =>
        {
            Assert.AreEqual(6, twice.Value);
            Assert.AreEqual(6, twice.Value);
        });
        TestLoop.OnOtherThread(() => state.Value = 5);
        Assert.AreEqual(10, twice.Value);
        TestLoop.OnOtherThread(() => state.Value = 4);
        TestLoop.Run(_ => Assert.AreEqual(8, twice.Value));
    }

    [TestMethod]
    public void Binding_IsReadOnly()
    {
        var state = new State<int>(1);
        Binding<int> binding = new Computed<int>(() => state.Value * 2);
        Assert.IsTrue(binding.IsReadOnly);
        Assert.AreEqual(2, binding.GetValue());
        Assert.ThrowsExactly<InvalidOperationException>(() => binding.SetValue(1));
        Source<int> source = new Computed<int>(() => state.Value * 3);
        Assert.IsFalse(source.IsConstant);
        Assert.AreEqual(3, source.GetValue());
    }

    [TestMethod]
    public void Input_ThatChangesAfterItWasRead_IsNotLost() => WithAndWithoutLoop(static () =>
    {
        // The loader of an AsyncState runs outside of runs, so it can write what the function has just read.
        var state = new State<int>(1);
        var loader = new AsyncState<int>(_ =>
        {
            state.Value = 2;
            return Task.FromResult(0);
        });
        var computed = new Computed<int>(() => state.Value + (loader.IsLoading ? 10 : 0));
        var shown = 0;
        var run = new TestRun(() => shown = computed.Value);
        run.Update();
        Assert.IsTrue(run.IsInvalid);
        run.Update();
        Assert.AreEqual((2, 2, false), (shown, computed.Value, run.IsInvalid));
    });

    /// <summary>A loop allows a shortcut for values without readers, so both ways need the same results.</summary>
    [TestMethod]
    public void Input_ThatChangesWhileTheOthersAreCompared_IsNotLost() => WithAndWithoutLoop(static () =>
    {
        // Nobody marks a computed value that no run reads. It has compared the first input when the second one starts a loader.
        var (first, isOn) = (new State<int>(1), new State<bool>(false));
        var loader = new AsyncState<int>(_ =>
        {
            first.Value = 2;
            return Task.FromResult(0);
        });
        var second = new Computed<int>(() => isOn.Value && loader.IsLoading ? 1 : 0);
        var sum = new Computed<int>(() => first.Value + second.Value);
        Assert.AreEqual(1, sum.Value);
        isOn.Value = true;
        Assert.AreEqual(2, sum.Value);
    });

    [TestMethod]
    public void Function_ThatReadsItself_DependsOnAllThatHasLedToIt() => WithAndWithoutLoop(static () =>
    {
        // The first and the second one only compare their inputs when the third one runs and reads the first one.
        var (isUsed, isLoop) = (new State<bool>(true), new State<bool>(false));
        Computed<int>? first = null;
        var third = new Computed<int>(() => isLoop.Value ? first!.Value : 1);
        var second = new Computed<int>(() => isUsed.Value ? third.Value + 1 : 0);
        first = new Computed<int>(() => second.Value + 1);
        Assert.AreEqual(3, first.Value);
        var run = new TestRun(() => _ = third.Value);
        run.Update();
        isLoop.Value = true;
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = first.Value);
        Assert.ThrowsExactly<InvalidOperationException>(() => run.Update());

        // Now the second one does not lead to the third one any more.
        isUsed.Value = false;
        Assert.IsTrue(run.IsInvalid);
        Assert.AreEqual((1, 1), (first.Value, third.Value));
        run.Update();
    });

    [TestMethod]
    public void Function_ThatReadsItself_DoesNotDependOnItself() => WithAndWithoutLoop(static () =>
    {
        // The outer function has read the inner one before the loop is there: directly, or through a third value.
        foreach (var isDirect in (bool[])[true, false])
        {
            var isLoop = new State<bool>(false);
            var loader = new AsyncState<int>(_ =>
            {
                isLoop.Value = true;
                return Task.FromResult(0);
            });
            Computed<int>? outer = null;
            var inner = new Computed<int>(() => isLoop.Value ? outer!.Value : 1);
            var between = new Computed<int>(() => inner.Value);
            outer = new Computed<int>(() =>
            {
                var value = isDirect ? inner.Value : between.Value;
                _ = loader.IsLoading;
                return value + inner.Value;
            });
            var run = new TestRun(() => _ = inner.Value);
            run.Update();
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = outer.Value);
            run.Dispose();
            Assert.IsNull(inner.Entry.Readers);
            Assert.IsNull(between.Entry.Readers);
            Assert.IsNull(isLoop.Entry.Readers);
        }
    });

    private static void WithAndWithoutLoop(Action test)
    {
        test();
        TestLoop.Run(_ => test());
    }

    private struct Counter
    {
        public int Count;

        public override string ToString() => $"{++Count}";
    }
}

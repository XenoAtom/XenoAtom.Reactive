// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Collections;
using System.Globalization;

namespace XenoAtom.Reactive.Tests;

[TestClass]
public sealed class BindableListTests
{
    [TestMethod]
    public void List_WorksLikeAList()
    {
        var random = new Random(1);
        var expected = new List<string>();
        var list = new BindableList<string>();
        for (var step = 0; step < 3_000; step++)
        {
            var (index, item) = (random.Next(expected.Count + 1), random.Next(50).ToString(CultureInfo.InvariantCulture));
            var isItem = index < expected.Count;
            switch (random.Next(10))
            {
                case 0 or 1:
                    expected.Add(item);
                    list.Add(item);
                    break;
                case 2 or 3:
                    expected.Insert(index, item);
                    list.Insert(index, item);
                    break;
                case 4:
                    expected.AddRange([item, "x", item]);
                    list.AddRange(item, "x", item);
                    break;
                case 5 when isItem:
                    expected.RemoveAt(index);
                    list.RemoveAt(index);
                    break;
                case 6 when isItem:
                    var count = random.Next(expected.Count - index + 1);
                    expected.RemoveRange(index, count);
                    list.RemoveRange(index, count);
                    break;
                case 7:
                    Assert.AreEqual(expected.Remove(item), list.Remove(item));
                    break;
                case 8 when isItem:
                    expected[index] = item;
                    list[index] = item;
                    break;
                case 9 when isItem:
                    var target = random.Next(expected.Count);
                    var moved = expected[index];
                    expected.RemoveAt(index);
                    expected.Insert(target, moved);
                    list.Move(index, target);
                    break;
            }

            if (step % 500 == 499)
            {
                expected.Clear();
                list.Clear();
            }

            Assert.AreEqual(expected.Count, list.Count);
            CollectionAssert.AreEqual(expected, list.ToArray());
            Assert.AreEqual(expected.IndexOf(item), list.IndexOf(item));
            Assert.AreEqual(expected.Contains(item), list.Contains(item));
        }

        list.AddRange((IEnumerable<string>)["a", "b"]);
        list.AddRange((IEnumerable<string>)list);
        Assert.AreEqual("a b a b", string.Join(' ', list));
        var copy = new string[5];
        list.CopyTo(copy, 1);
        Assert.AreEqual(" a b a b", string.Join(' ', copy));
        var enumerated = new List<string>();
        foreach (var item in list)
        {
            enumerated.Add(item);
        }

        foreach (string item in (IEnumerable)list)
        {
            enumerated.Add(item);
        }

        Assert.AreEqual("a b a b a b a b", string.Join(' ', enumerated));
        Assert.IsFalse(((ICollection<string>)list).IsReadOnly);
    }

    [TestMethod]
    public void WrongArguments_ThrowAndChangeNothing()
    {
        var list = new BindableList<int>([1, 2]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = list[2]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = list[-1]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list[2] = 1);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list[-1] = 1);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.Insert(3, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.Insert(-1, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.RemoveAt(2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.RemoveAt(-1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.RemoveRange(1, 2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.RemoveRange(1, -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.RemoveRange(int.MaxValue, int.MaxValue));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.Move(0, 2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.Move(-1, 0));
        Assert.ThrowsExactly<ArgumentNullException>(() => list.AddRange((IEnumerable<int>)null!));
        Assert.ThrowsExactly<ArgumentNullException>(static () => new BindableList<int>(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => list.CopyTo(null!, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => list.CopyTo(new int[2], -1));
        Assert.ThrowsExactly<ArgumentException>(() => list.CopyTo(new int[2], 1));
        Assert.AreEqual("1 2", string.Join(' ', list));
    }

    [TestMethod]
    public void Run_DependsOnTheList()
    {
        var list = new BindableList<int>([1, 2, 3]);
        Action<BindableList<int>>[] reads =
        [
            static list => _ = list.Count,
            static list => _ = list[0],
            static list => _ = list.Contains(9),
            static list => _ = list.IndexOf(9),
            static list => list.CopyTo(new int[100], 0),
            static list => _ = list.Sum(),
            static list => { foreach (var _ in list) { } },
            static list => { var position = 0L; list.TryGetChanges(ref position, out _); },
        ];
        Action<BindableList<int>>[] writes =
        [
            static list => list.Add(1),
            static list => list.AddRange(1, 2),
            static list => list.Insert(0, 7),
            static list => list[0] = 8,
            static list => list.Move(0, 1),
            static list => list.Remove(8),
            static list => list.RemoveAt(0),
            static list => list.RemoveRange(0, 2),
            static list => list.Clear(),
        ];
        foreach (var read in reads)
        {
            foreach (var write in writes)
            {
                var run = new TestRun(() => read(list));
                run.Update();
                write(list);
                Assert.IsTrue(run.IsInvalid);
                run.Dispose();
                list.AddRange(8, 2, 3);
            }
        }
    }

    [TestMethod]
    public void Change_ToTheSame_IsNone()
    {
        var list = new BindableList<int>([1, 2]);
        var run = new TestRun(() => _ = list.Count);
        run.Update();
        list[0] = 1;
        list.Move(1, 1);
        list.AddRange();
        list.RemoveRange(1, 0);
        list.Remove(9);
        Assert.IsFalse(run.IsInvalid);
        list.Clear();
        run.Update();
        list.Clear();
        Assert.IsFalse(run.IsInvalid);
    }

    [TestMethod]
    public void Change_FromAnotherThread_Throws_AlsoWhenItIsNone() => TestLoop.Run(static loop =>
    {
        var (list, empty) = (new BindableList<int> { 1, 2 }, new BindableList<int>());
        new TestRun(() => _ = list.Count + empty.Count).Update();
        TestLoop.OnOtherThread(() =>
        {
            Action[] changes =
            [
                () => list.Add(3), () => list.Insert(0, 3), () => list[0] = 3, () => list[0] = 1, () => list.AddRange(3), () => list.AddRange(),
                () => list.AddRange(Array.Empty<int>().AsEnumerable()), () => list.Remove(5), () => list.RemoveAt(0), () => list.RemoveRange(0, 0),
                () => list.Move(0, 1), () => list.Move(0, 0), list.Clear, empty.Clear,
            ];
            foreach (var change in changes)
            {
                Assert.ThrowsExactly<InvalidOperationException>(change);
            }
        });
        Assert.AreSequenceEqual([1, 2], list);
    });

    [TestMethod]
    public void Change_InARun_FollowsTheWriteRules()
    {
        var list = new BindableList<int>([1, 2]);
        Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => list.RemoveAt(list.Count - 1)).Update());
        Assert.ThrowsExactly<InvalidOperationException>(() => new TestRun(() => list.Add(1)) { IsPureRun = true }.Update());
        Assert.AreEqual(2, list.Count);
        var corrected = new BindableList<int>([1, 2]) { IsCorrected = true };
        var run = new TestRun(() =>
        {
            if (corrected.Count > 1)
            {
                corrected.RemoveAt(1);
            }
        });
        run.Update();
        Assert.IsTrue(run.Update());
        Assert.IsFalse(run.IsInvalid);
    }

    [TestMethod]
    public void TryGetChanges_SaysWhatHasChanged()
    {
        var list = new BindableList<int>();
        var mirror = new List<int>();
        var (position, rebuilds) = (0L, 0);
        var random = new Random(2);
        for (var step = 0; step < 2_000; step++)
        {
            var index = random.Next(list.Count + 1);
            var isItem = index < list.Count;
            switch (random.Next(7))
            {
                case 0 or 1:
                    list.Insert(index, step);
                    break;
                case 2:
                    list.AddRange(step, step);
                    break;
                case 3 when isItem:
                    list.RemoveRange(index, random.Next(3) % (list.Count - index + 1));
                    break;
                case 4 when isItem:
                    list[index] = step;
                    break;
                case 5 when isItem:
                    list.Move(index, random.Next(list.Count));
                    break;
                case 6 when step % 100 == 0:
                    list.Clear();
                    break;
            }

            // Never more changes than a list keeps in any case.
            if (random.Next(8) == 0 || step % 16 == 0)
            {
                Synchronize();
            }
        }

        // The first call, and never again as long as somebody asks often.
        Synchronize();
        Assert.AreEqual(1, rebuilds);

        // It does not keep what nobody asks for.
        for (var i = 0; i < 100_000; i++)
        {
            list[0] = i;
        }

        Synchronize();
        Assert.AreEqual(2, rebuilds);
        list.Add(1);
        Synchronize();
        Synchronize();
        Assert.AreEqual(2, rebuilds);

        // Another reader starts at the beginning.
        var other = 0L;
        Assert.IsFalse(list.TryGetChanges(ref other, out _));
        Assert.IsTrue(list.TryGetChanges(ref other, out var none));
        Assert.AreEqual(0, none.Length);

        void Synchronize()
        {
            if (!list.TryGetChanges(ref position, out var changes))
            {
                rebuilds++;
                mirror = [.. list];
                return;
            }

            // Like a view: only the last state of the list is there, so the new items come at the end.
            var isNew = mirror.ConvertAll(static _ => false);
            foreach (var change in changes)
            {
                switch (change.Kind)
                {
                    case ListChangeKind.Insert:
                        mirror.InsertRange(change.Index, new int[change.Count]);
                        isNew.InsertRange(change.Index, Enumerable.Repeat(true, change.Count));
                        break;
                    case ListChangeKind.Remove:
                        mirror.RemoveRange(change.Index, change.Count);
                        isNew.RemoveRange(change.Index, change.Count);
                        break;
                    case ListChangeKind.Replace:
                        isNew[change.Index] = true;
                        break;
                    case ListChangeKind.Move:
                        Move(mirror, change);
                        Move(isNew, change);
                        break;
                }
            }

            for (var i = 0; i < isNew.Count; i++)
            {
                mirror[i] = isNew[i] ? list[i] : mirror[i];
            }

            CollectionAssert.AreEqual(list.ToArray(), mirror);
        }

        static void Move<T>(List<T> items, ListChange change)
        {
            var item = items[change.OldIndex];
            items.RemoveAt(change.OldIndex);
            items.Insert(change.Index, item);
        }
    }

    [TestMethod]
    public void SynchronizeTo_CreatesAndRemovesOnlyWhatHasChanged()
    {
        var list = new BindableList<int>(Enumerable.Range(0, 5));
        var results = new List<(int Item, int Number)>();
        var alive = new HashSet<(int Item, int Number)>();
        var (position, created) = (0L, 0);
        var random = new Random(3);
        for (var step = 5; step < 3_000; step++)
        {
            var index = random.Next(list.Count + 1);
            var isItem = index < list.Count;
            switch (random.Next(7))
            {
                case 0 or 1:
                    list.Insert(index, step);
                    break;
                case 2:
                    list.AddRange(step, -step);
                    break;
                case 3 or 4 when isItem:
                    list.RemoveRange(index, random.Next(1, Math.Min(4, list.Count - index + 1)));
                    break;
                case 5 when isItem:
                    list[index] = step;
                    break;
                case 6 when isItem:
                    list.Move(index, random.Next(list.Count));
                    break;
            }

            if (random.Next(5) == 0)
            {
                Synchronize();
            }
        }

        // One that stays keeps its object, so there are as many as there were items.
        Synchronize();
        Assert.IsLessThan(4_000, created);
        var before = results.ToArray();
        list.Move(0, list.Count - 1);
        Synchronize();
        Assert.AreEqual(before[0], results[^1]);
        Assert.AreEqual(before[1], results[0]);

        // An exception changes nothing, and the next call starts from there.
        before = [.. results];
        list.Insert(0, 1);
        list.RemoveAt(1);
        Assert.ThrowsExactly<FormatException>(() => list.SynchronizeTo(results, ref position, static _ => throw new FormatException(), static _ => { }));
        CollectionAssert.AreEqual(before, results);
        Synchronize();

        void Synchronize()
        {
            list.SynchronizeTo(results, ref position, Create, result => Assert.IsTrue(alive.Remove(result)));
            CollectionAssert.AreEqual(list.ToArray(), results.ConvertAll(static result => result.Item));
            Assert.IsTrue(alive.SetEquals(results));
        }

        (int Item, int Number) Create(int item)
        {
            var result = (item, created++);
            alive.Add(result);
            return result;
        }
    }

    [TestMethod]
    public void SynchronizeTo_WhileTheListChanges_LosesNothing()
    {
        // In the middle of AddRange, before the change is over.
        var hooks = new Hooks();
        var (results, position, calls) = (new List<string>(), 0L, 0);
        Synchronize(static item => item);
        hooks.Hook = () =>
        {
            Synchronize(static item => item);
            Assert.AreEqual(0, results.Count);
            calls++;
        };
        hooks.AddRange("a", "b", "c");
        Assert.AreEqual(3, calls);
        hooks.Hook = null;
        Synchronize(static item => item);
        Assert.AreEqual("a b c", string.Join(' ', results));

        // In the function that creates an object.
        hooks.Add("d");
        hooks.Add("e");
        Synchronize(item =>
        {
            if (item == "d")
            {
                hooks.RemoveAt(4);
                hooks.Insert(0, "x");
            }

            return item;
        });
        Synchronize(static item => item);
        Assert.AreEqual("x a b c d", string.Join(' ', results));

        void Synchronize(Func<string, string> create) => hooks.SynchronizeTo(results, ref position, create, static _ => { });
    }

    [TestMethod]
    public void SynchronizeTo_KeepsNoObject_WhenAFunctionThrows()
    {
        var list = new BindableList<int> { 1, 2, 3 };
        var (results, position) = (new List<int>(), 0L);
        var alive = new List<int>();
        var bad = 3;
        Assert.ThrowsExactly<FormatException>(Synchronize);
        Assert.IsEmpty(alive);
        Assert.IsEmpty(results);
        bad = 0;
        Synchronize();
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, alive);

        // Only the new ones go when a function throws, and all that have to go when one of them throws.
        bad = 5;
        list.AddRange(4, 5);
        Assert.ThrowsExactly<FormatException>(Synchronize);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, alive);
        bad = 1;
        list.RemoveRange(0, 2);
        Assert.ThrowsExactly<FormatException>(Synchronize);
        CollectionAssert.AreEqual(new[] { 3, 4, 5 }, alive);
        CollectionAssert.AreEqual(alive, results);
        Synchronize();

        void Synchronize() => list.SynchronizeTo(results, ref position, Create, Remove);

        int Create(int item)
        {
            ThrowIfBad(item);
            alive.Add(item);
            return item;
        }

        void Remove(int item)
        {
            Assert.IsTrue(alive.Remove(item));
            ThrowIfBad(item);
        }

        void ThrowIfBad(int item)
        {
            if (item == bad)
            {
                throw new FormatException();
            }
        }
    }

    [TestMethod]
    public void DerivedClass_KnowsItsItems()
    {
        var list = new Children { "a", "b" };
        list.AddRange("c", "d");
        list[0] = "e";
        list.Move(0, 1);
        list.RemoveAt(0);
        list.Clear();
        Assert.AreEqual("+a +b +c +d +e -a -b -e -c -d", string.Join(' ', list.Log));

        // One that is refused is not in the list, and those before it are.
        list.Add("a");
        var run = new TestRun(() => _ = list.Count);
        run.Update();
        Assert.ThrowsExactly<ArgumentException>(() => list.Add(""));
        Assert.ThrowsExactly<ArgumentException>(() => list[0] = "");
        Assert.IsFalse(run.IsInvalid);
        Assert.ThrowsExactly<ArgumentException>(() => list.AddRange("b", "", "c"));
        Assert.IsTrue(run.IsInvalid);
        Assert.AreEqual("a b", string.Join(' ', list));
    }

    [TestMethod]
    public void DerivedClass_ThatChangesTheListInItsMethods_IsReported()
    {
        Action<Hooks>[] writes =
        [
            static list => list.Add("d"),
            static list => list.AddRange("d", "e", "f"),
            static list => list.Insert(0, "d"),
            static list => list[1] = "d",
            static list => list.RemoveAt(1),
            static list => list.RemoveRange(0, 3),
            static list => list.Clear(),
        ];
        Action<Hooks>[] changes = [static list => list.RemoveAt(0), static list => list.Insert(1, "x"), static list => list.Clear()];
        foreach (var write in writes)
        {
            foreach (var change in changes)
            {
                foreach (var calls in (int[])[1, 2])
                {
                    var list = new Hooks();
                    list.AddRange("a", "b", "c");
                    var (results, position) = (new List<string>(), 0L);
                    Synchronize();
                    var remaining = calls;
                    list.Hook = () =>
                    {
                        if (--remaining == 0)
                        {
                            change(list);
                        }
                    };
                    try
                    {
                        write(list);
                        Assert.IsGreaterThan(0, remaining);
                    }
                    catch (InvalidOperationException exception)
                    {
                        StringAssert.Contains(exception.Message, "OnAdding");
                        Assert.IsLessThanOrEqualTo(0, remaining);
                    }

                    // Whoever follows the list still sees what is in it.
                    Synchronize();
                    list.Hook = null;
                    list.Add("y");
                    Synchronize();

                    void Synchronize()
                    {
                        list.SynchronizeTo(results, ref position, static item => item, static _ => { });
                        CollectionAssert.AreEqual(list.ToArray(), results);
                    }
                }
            }
        }

        // Another list is no problem.
        var other = new Hooks { "x" };
        new Hooks { Hook = other.Clear }.Add("a");
        Assert.AreEqual(0, other.Count);
    }

    [TestMethod]
    public void Change_DuringAForeach_Throws()
    {
        var list = new BindableList<int>([1, 2, 3]);
        Assert.ThrowsExactly<InvalidOperationException>(() =>
        {
            foreach (var item in list)
            {
                list.Add(item);
            }
        });
        Assert.ThrowsExactly<InvalidOperationException>(() =>
        {
            foreach (var item in (IEnumerable<int>)list)
            {
                list[0] = item + 10;
            }
        });

        // At the last item too, as in a List<T>.
        Assert.ThrowsExactly<InvalidOperationException>(() =>
        {
            foreach (var _ in list)
            {
                list.Clear();
            }
        });
        Assert.AreEqual(0, list.Count);

        // default(Enumerator) is safely empty.
        var empty = default(BindableList<int>.Enumerator);
        Assert.IsFalse(empty.MoveNext());

        // Insert checks the thread before checking the index.
        TestLoop.Run(static loop =>
        {
            var owned = new BindableList<int> { 1 };
            new TestRun(() => _ = owned.Count).Update();
            TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(() => owned.Insert(-1, 2)));
        });
    }

    private sealed class Hooks : BindableList<string>
    {
        public Action? Hook { get; set; }

        protected override void OnAdding(string item) => Hook?.Invoke();

        protected override void OnRemoving(string item) => Hook?.Invoke();
    }

    private sealed class Children : BindableList<string>
    {
        public List<string> Log { get; } = [];

        protected override void OnAdding(string item)
        {
            ArgumentException.ThrowIfNullOrEmpty(item);
            Log.Add($"+{item}");
        }

        protected override void OnRemoving(string item) => Log.Add($"-{item}");
    }
}

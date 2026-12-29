// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

/// <summary>Compares the library with the simplest thing that is right: running everything after each change.</summary>
[TestClass]
public sealed class RandomTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Runs_SeeTheSameAsWithoutTheLibrary(bool withLoop)
    {
        for (var seed = 0; seed < 300; seed++)
        {
            if (withLoop)
            {
                TestLoop.Run(_ => Check(seed));
            }
            else
            {
                Check(seed);
            }
        }
    }

    private static void Check(int seed)
    {
        var random = new Random(seed);
        var states = Enumerable.Range(0, 8).Select(i => new State<int>(i)).ToArray();
        var model = new Model();
        var formulas = new List<Formula>();
        for (var i = 0; i < 10; i++)
        {
            formulas.Add(new Formula(random, states, model, [.. formulas]));
        }

        var readers = new List<Reader>();
        var isReadOutside = false;
        for (var step = 0; step < 150; step++)
        {
            switch (random.Next(8))
            {
                case 0:
                    readers.Add(new Reader(random, formulas));
                    break;

                case 1 when readers.Count > 0:
                    var index = random.Next(readers.Count);
                    readers[index].Run.Dispose();
                    readers.RemoveAt(index);
                    break;

                case 2:
                    // A read outside of runs computes a value that may have no reader.
                    isReadOutside = true;
                    var formula = formulas[random.Next(formulas.Count)];
                    Assert.AreEqual(formula.GetExpected(), formula.Computed.Value, $"seed {seed}, step {step}");
                    break;

                case 3:
                    model.Values[random.Next(4)] = random.Next(4);
                    break;

                default:
                    states[random.Next(states.Length)].Value = random.Next(4);
                    break;
            }

            if (random.Next(3) != 0)
            {
                continue;
            }

            foreach (var reader in readers)
            {
                var expected = reader.GetExpected();
                var last = reader.Seen;
                var hasRun = reader.Run.Update();
                Assert.AreEqual(expected, reader.Seen, $"seed {seed}, step {step}");
                Assert.IsFalse(reader.Run.IsInvalid);

                // A run that reads the same again was not necessary, unless a value was computed meanwhile and came back.
                Assert.IsTrue(!hasRun || last != expected || isReadOutside, $"seed {seed}, step {step}");
            }

            isReadOutside = false;
        }

        // At the end nobody knows the runs any more.
        readers.ForEach(static reader => reader.Run.Dispose());
        Assert.IsTrue(states.All(static state => state.Entry.Readers is null));
        Assert.IsTrue(formulas.All(static formula => formula.Computed.Entry.Readers is null));
    }

    /// <summary>A list whose items the formulas read too.</summary>
    private sealed class Model
    {
        public BindableList<int> Values { get; } = [0, 1, 2, 3];
    }

    /// <summary>Reads other values in an order that depends on what it reads.</summary>
    private sealed class Formula
    {
        private readonly State<int>[] _states;
        private readonly Formula[] _others;
        private readonly BindableList<int>? _list;
        private readonly bool _isDescending;

        public Formula(Random random, State<int>[] states, Model model, Formula[] others)
        {
            _states = [.. states.OrderBy(_ => random.Next()).Take(random.Next(1, 6))];
            _others = [.. others.OrderBy(_ => random.Next()).Take(random.Next(0, 3))];
            _list = random.Next(3) == 0 ? model.Values : null;
            _isDescending = random.Next(2) == 0;
            Computed = new Computed<int>(() => Compute(static state => state.Value, static other => other.Computed.Value));
        }

        public Computed<int> Computed { get; }

        public int GetExpected() => Compute(static state => state.Peek(), static other => other.GetExpected());

        private int Compute(Func<State<int>, int> read, Func<Formula, int> compute)
        {
            var first = read(_states[0]);
            var result = first;
            for (var i = 1; i < _states.Length; i++)
            {
                // The first value decides about the order and the number of the others, so the links move.
                var index = first % 2 == 0 && _isDescending ? _states.Length - i : i;
                if (index != first)
                {
                    result += read(_states[index]) * read(_states[(index + first) % _states.Length]);
                }
            }

            foreach (var other in _others)
            {
                result += result % 3 == 0 ? 1 : compute(other);
            }

            return (result + (_list is not null && first != 1 ? _list[first % 4] : 0)) % 5;
        }
    }

    private sealed class Reader
    {
        private readonly Formula[] _formulas;

        public Reader(Random random, List<Formula> formulas)
        {
            _formulas = [.. formulas.OrderBy(_ => random.Next()).Take(random.Next(1, 5))];
            Run = new TestRun(() => Seen = Read(static formula => formula.Computed.Value));
        }

        public TestRun Run { get; }

        public string Seen { get; private set; } = "nothing";

        public string GetExpected() => Read(static formula => formula.GetExpected());

        private string Read(Func<Formula, int> compute)
        {
            var first = compute(_formulas[0]);
            return string.Join(' ', (first % 2 == 0 ? _formulas : _formulas.Reverse().Skip(first % 3)).Select(formula => $"{Array.IndexOf(_formulas, formula)}={compute(formula)}"));
        }
    }
}

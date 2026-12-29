// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Reactive.Tests;

/// <summary>Shows that a user interface with phases needs nothing more from the library than an order of runs and a hook.</summary>
[TestClass]
public sealed class FakeUserInterfaceTests
{
    [TestMethod]
    public void Change_RunsOnlyThePhasesThatHaveReadIt()
    {
        var (first, second) = (new Label { Text = "abc" }, new Label { Text = "de" });
        var stack = new Stack(first, second);
        FakeApp.Show(stack, app =>
        {
            Assert.IsTrue(app.IsFrameRequested);
            Assert.AreEqual("Measure Label, Measure Label, Measure Stack, Render Stack, Render Label, Render Label", app.Frame());
            Assert.AreEqual("stack of 5", stack.Picture);
            Assert.IsFalse(app.IsFrameRequested);
            Assert.AreEqual("", app.Frame());

            // A color needs no layout.
            first.Color = "red";
            Assert.IsTrue(app.IsFrameRequested);
            Assert.AreEqual("Render Label", app.Frame());
            Assert.AreEqual("<red>abc", first.Picture);

            // A text of the same width stops at the label.
            first.Text = "xyz";
            Assert.AreEqual("Measure Label, Render Label", app.Frame());
            first.Text = "wxyz";
            Assert.AreEqual("Measure Label, Measure Stack, Render Stack, Render Label", app.Frame());
            Assert.AreEqual("stack of 6", stack.Picture);
        });
    }

    [TestMethod]
    public void Binding_ToAModel_RunsBeforeTheLayout()
    {
        var service = new Service { Memory = 7 };
        var label = new Label();
        FakeApp.Show(label, app =>
        {
            label.AddBinding(() => label.Text = service.Memory > 9 ? "many" : "few");
            Assert.AreEqual("Measure Label, Render Label", app.Frame());
            Assert.AreEqual("<white>few", label.Picture);

            // The binding runs, and its result is the same: no layout.
            service.Memory = 8;
            Assert.AreEqual("", app.Frame());

            // From a worker, in the next turn of the loop.
            TestLoop.OnOtherThread(() => app.Dispatcher!.Post(static service => service.Memory = 10, service));
            Assert.AreEqual("Measure Label, Render Label", app.Frame());
            Assert.AreEqual("<white>many", label.Picture);
            TestLoop.OnOtherThread(() => Assert.ThrowsExactly<InvalidOperationException>(() => service.Memory = 1));
        });

        // The app has ended: nothing waits for the model any more, and another thread can use it.
        TestLoop.OnOtherThread(() => service.Memory = 1);
        Assert.AreEqual("many", label.Text);
        FakeApp.Show(label, app => Assert.AreEqual("Measure Label, Render Label", app.Frame()));
    }

    [TestMethod]
    public void List_CreatesOnlyTheControlsOfNewItems()
    {
        var items = new BindableList<string> { "a", "b", "c" };
        var view = new ItemsView(items);
        FakeApp.Show(new Stack(view), app =>
        {
            app.Frame();
            Assert.AreEqual((3, "list of 3"), (view.Created, view.Picture));
            items.Add("dd");
            items.Move(3, 0);
            items.RemoveAt(1);
            app.Frame();
            Assert.AreEqual((4, "dd b c", "list of 4"), (view.Created, view.Texts, view.Picture));
            Assert.IsEmpty(app.Loops);

            // Many changes that end with no items at all.
            items.AddRange("x", "y");
            items.Clear();
            items.Add("z");
            app.Frame();
            Assert.AreEqual(("z", "list of 1"), (view.Texts, view.Picture));
        });
    }

    [TestMethod]
    public void Render_CannotWrite()
    {
        var label = new Label();
        FakeApp.Show(new Painter(label), app => Assert.Contains("Label.Text is written in Render Painter, which must only read", Assert.ThrowsExactly<InvalidOperationException>(() => app.Frame()).Message));
    }

    [TestMethod]
    public void Layout_ThatNeverSettles_IsReportedWithItsNames()
    {
        var (first, second) = (new Label { Text = "a" }, new Label { Text = "a" });
        FakeApp.Show(new Stack(first, second), app =>
        {
            first.AddBinding(() => first.Text = new string('a', second.Width + 1));
            second.AddBinding(() => second.Text = new string('b', first.Width + 1));
            app.Frame();
            Assert.HasCount(1, app.Loops);
            Assert.Contains("Label.Text, written by", app.Loops[0]);
            Assert.Contains("Label.Width, written by Measure Label", app.Loops[0]);

            // The frame has ended, and the rest was drawn.
            Assert.StartsWith("<white>", first.Picture);
        });
    }

    [TestMethod]
    public void TwoApps_ShowTheirOwnControls()
    {
        var label = new Label { Text = "a" };
        FakeApp.Show(label, app =>
        {
            app.Frame();
            TestLoop.OnOtherThread(() =>
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => FakeApp.Show(label, static _ => { }));
                FakeApp.Show(new Label { Text = "b" }, static other => Assert.AreEqual("Measure Label, Render Label", other.Frame()));
            });
            label.Text = "c";
            Assert.AreEqual("Measure Label, Render Label", app.Frame());
        });
    }

    private sealed class Painter(Label label) : Control
    {
        protected override int Measure() => 1;

        protected override string Render() => label.Text = "x";
    }
}

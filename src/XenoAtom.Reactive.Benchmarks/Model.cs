// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using XenoAtom.Reactive;

/// <summary>A control in a tree: a run of it reads three properties of its own, one of its parent, and two that all controls read.</summary>
internal sealed partial class Element(Theme theme, Element? parent)
{
    [Bindable] public partial int Width { get; set; }

    [Bindable] public partial int Height { get; set; }

    [Bindable] public partial int Color { get; set; }

    public int Read() => Width + Height + Color + (parent?.Color ?? 0) + theme.Scale + theme.Accent;
}

internal sealed partial class Theme
{
    [Bindable] public partial int Scale { get; set; } = 1;

    [Bindable] public partial int Accent { get; set; } = 2;
}

/// <summary>A run made from a function.</summary>
internal sealed class FunctionRun(Func<int> function) : Run
{
    public int Result { get; private set; }

    protected override void Execute() => Result = function();
}

# XenoAtom.Reactive [![ci](https://github.com/XenoAtom/XenoAtom.Reactive/actions/workflows/ci.yml/badge.svg)](https://github.com/XenoAtom/XenoAtom.Reactive/actions/workflows/ci.yml) [![NuGet](https://img.shields.io/nuget/v/XenoAtom.Reactive.svg)](https://www.nuget.org/packages/XenoAtom.Reactive/)

<img align="right" width="160px" height="160px" src="https://raw.githubusercontent.com/XenoAtom/XenoAtom.Reactive/main/img/XenoAtom.Reactive.png">

XenoAtom.Reactive has the reactive values, the bindable properties and the dispatcher of a user interface in .NET, without the user interface. A change wakes only what has read it.

[XenoAtom.UI](https://github.com/XenoAtom/XenoAtom.UI) uses it on the desktop. It knows no window and no terminal, so it also fits other user interfaces, and models that must not depend on any.

## ✨ Features

- **No subscriptions.** A value knows who has read it. Read it, and your code runs again when it changes. There is nothing to unsubscribe.
- **[Values](https://github.com/XenoAtom/XenoAtom.Reactive/blob/main/doc/values.md)** for one value, for a value made from others, for a list, for what another thread produces and for what takes time to load.
- **[Bindable properties](https://github.com/XenoAtom/XenoAtom.Reactive/blob/main/doc/bindable-properties.md)** in any partial class, without a base class. A source generator in the same package writes them.
- **Two-way binding** without copies: `slider.Bind.Value.BindTo(service.Bind.Limit)`.
- **[Runs](https://github.com/XenoAtom/XenoAtom.Reactive/blob/main/doc/runs.md)** in a fixed order, only those that are necessary, and a message with names when two of them never settle.
- **[A dispatcher](https://github.com/XenoAtom/XenoAtom.Reactive/blob/main/doc/dispatcher.md)** with `Post`, `InvokeAsync`, `Follow` and `await`. Your app brings the loop.
- **[Inspection](https://github.com/XenoAtom/XenoAtom.Reactive/blob/main/doc/inspection.md)** for tools: what a run has read, where a value comes from, and who has written it.
- **[Fast](https://github.com/XenoAtom/XenoAtom.Reactive/blob/main/doc/performance.md)**: no allocation for reads, writes and runs, no reflection, ready for trimming and NativeAOT.

## 🚀 Quick start

```csharp
using XenoAtom.Reactive;

var cart = new Cart { Price = 10 };
var total = new Computed<double>(() => cart.Price * cart.Amount);

var queue = new RunQueue();
queue.Add(() => Console.WriteLine($"Total: {total.Value}"));
queue.Flush();      // Total: 10

cart.Price = 20;
cart.Amount = 3;
queue.Flush();      // Total: 60

cart.Price = 30;
cart.Amount = 2;
queue.Flush();      // nothing: the total is still 60

public sealed partial class Cart
{
    [Bindable] public partial double Price { get; set; }
    [Bindable] public partial int Amount { get; set; } = 1;
}
```

A user interface has the queue, and calls `Flush` once for each frame.

## 📐 Requirements

XenoAtom.Reactive targets `net10.0` and `net11.0`. `[Bindable]` needs C# 14, which comes with the SDK of .NET 10. There is no generator for other languages.

The library has no code for a single operating system. Its tests run on Linux for each change. Nobody has tested it in a browser or on a phone.

Versions follow [Semantic Versioning](https://semver.org): the public API only grows until the next major version. Types that an editor does not suggest, such as `BindableStorage`, are only for the code of the generator.

## 📦 Package

```sh
dotnet add package XenoAtom.Reactive
```

This is the only package. The source generator is inside.

## 📖 Documentation

See the [documentation](https://github.com/XenoAtom/XenoAtom.Reactive/blob/main/doc/readme.md).

## 🏗️ Build

```sh
cd src
dotnet test -c Release
```

## 🪪 License

This software is released under the [BSD-2-Clause license](https://opensource.org/licenses/BSD-2-Clause).

## 🤗 Author

Alexandre Mutel aka [xoofx](https://xoofx.github.io).

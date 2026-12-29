# XenoAtom.Reactive [![ci](https://github.com/XenoAtom/XenoAtom.Reactive/actions/workflows/ci.yml/badge.svg)](https://github.com/XenoAtom/XenoAtom.Reactive/actions/workflows/ci.yml)

<img align="right" width="160px" height="160px" src="https://raw.githubusercontent.com/XenoAtom/XenoAtom.Reactive/main/img/XenoAtom.Reactive.png">

XenoAtom.Reactive has the reactive values, the bindable properties and the dispatcher of a user interface in .NET, without the user interface. A change wakes only what has read it.

It is made for [XenoAtom.UI](https://github.com/XenoAtom/XenoAtom.UI) on the desktop and [XenoAtom.Terminal.UI](https://github.com/XenoAtom/XenoAtom.Terminal.UI) in the terminal, and for models that must not depend on either.

> [!NOTE]
> This project is in development. There is no package yet.

## 📐 Requirements

XenoAtom.Reactive targets `net10.0` and `net11.0`.

## 📖 Documentation

See the [documentation](doc/readme.md).

## 🏗️ Build

```sh
cd src
dotnet test -c Release
```

## 🪪 License

This software is released under the [BSD-2-Clause license](https://opensource.org/licenses/BSD-2-Clause).

## 🤗 Author

Alexandre Mutel aka [xoofx](https://xoofx.github.io).

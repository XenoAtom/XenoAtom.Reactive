# XenoAtom.Reactive

Reactive values, bindable properties and the dispatcher of a user interface in .NET, without the user interface.

Paths/commands below are relative to this directory.

## Orientation

- Library: `src/XenoAtom.Reactive/` (`net10.0` and `net11.0`)
- Generator and analyzer: `src/XenoAtom.Reactive.Generators/` (`netstandard2.0`, Roslyn of the first SDK of .NET 10). Its DLL is in the package of the library.
- `src/XenoAtom.Reactive.PackageDocs/`: takes the internal members out of the XML docs in the package (see "XML docs in the package")
- Tests: `src/XenoAtom.Reactive.Tests/` and `src/XenoAtom.Reactive.Generators.Tests/` (MSTest, on both frameworks)
- Benchmarks: `src/XenoAtom.Reactive.Benchmarks/`. Run them with `dotnet run -c Release -f net11.0 -- --filter '*List*'`
- `src/Library.props`: what the projects of all packages have in common
- Docs to keep in sync with behavior: `readme.md` and the docs under `doc/` (e.g., `doc/**/*.md`)

## Build & Test

```sh
# from the project root (this folder)
cd src
dotnet build -c Release
dotnet test -c Release
```

All tests must pass and docs must be updated before submitting.

## Contribution Rules (Do/Don't)

- Keep diffs focused; avoid drive-by refactors/formatting and unnecessary dependencies.
- Follow existing patterns and naming; prefer clarity over cleverness.
- New/changed behavior requires tests; bug fix = regression test first, then fix.
- All public APIs require XML docs (avoid CS1591) and should document thrown exceptions.

## What the library must keep

- **It knows no user interface.** No visual, no phase of a layout, no terminal and no window. XenoAtom.UI, XenoAtom.Terminal.UI and a service without any window use the same library. It depends on .NET and on XenoAtom.Collections, and a test checks that there is nothing else.
- **A host brings its loop.** The dispatcher has the thread, the queue and `await`. How a loop waits, its input and its frames belong to the user interface.
- **A model needs no base class.** The generator writes the property of any partial class. What a control needs more, such as fluent methods, comes from the generator of its user interface.
- **Pay for what is used.** A value that nobody reads costs no memory for its readers. No registry, no reflection.

## C# Conventions (Project Defaults)

- License: each C# file, also of tests and benchmarks, starts with these lines and an empty line:

  ```csharp
  // Copyright (c) Alexandre Mutel. All rights reserved.
  // Licensed under the BSD-Clause 2 license.
  // See license.txt file in the project root for full license information.
  ```

- Naming: `PascalCase` public/types/namespaces, `camelCase` locals/params, `_camelCase` private fields, `s_camelCase` private static fields, `I*` interfaces.
- Style: file-scoped namespaces; `using` outside namespace (`System` first); `var` when the type is obvious.
- Nullability: enabled — respect annotations; use `ArgumentNullException.ThrowIfNull()`; prefer `is null`/`is not null`; don't suppress warnings without a justification comment.
- Exceptions: validate inputs early; throw specific exceptions (e.g., `ArgumentException`/`ArgumentNullException`) with meaningful messages.
- Culture: the code and the tests run on computers with different cultures, such as one that writes `4,5`. Format and parse text that a test compares or a program reads with `CultureInfo.InvariantCulture`.
- Async: `Async` suffix; no `async void` (except event handlers); use `ConfigureAwait(false)` in library code.

## Performance / AOT / Trimming

- **No managed allocation in the steady state** of reads, writes and runs. Tests check it with `GC.GetAllocatedBytesForCurrentThread()`.
- **Nothing runs while nothing changes:** no timer and no polling.
- **Measure.** A change for speed comes with a benchmark before and after, on a hot path that somebody uses. Leave out what does not help.
- No reflection, and no warning about trimming or NativeAOT.
- Use `sealed` for non-inheritable classes; prefer `ReadOnlySpan<T>` for inputs.

## API Design

- Follow .NET guidelines; keep APIs small and hard to misuse.
- Prefer overloads over optional parameters (binary compatibility), except for a `CancellationToken`: it is the last parameter, with `= default`, as in .NET. Consider `Try*` methods alongside throwing versions.
- The public API only grows within a major version. Mark an API `[Obsolete("message", error: false)]` before its removal in the next major version.
- Generated code is compiled into the assemblies of users. What it calls (`BindableStorage`, `BindableProperty<T>`, `BindableSlot` and their delegates) keeps its members and their meaning within a major version.

## XML docs in the package

The compiler writes the comment of each member into the XML docs, also of an internal one. An agent that searches in the file finds it and writes code that does not compile. So `dotnet pack` takes out what others cannot use, for each target framework, with the same rule as the files in `api/`, and then checks the file in the package. The file in `bin/` stays as the compiler writes it.

The pack stops, and `PackageDocsTests` fails before that, when a comment of a public member needs a hidden one:

- **`<see cref="…"/>`** of something internal: write what it does in words. A name without parameters can mean an internal overload, so write them: `cref="Read{T}(object, T, BindableProperty{T})"`.
- **`<inheritdoc/>`** of a member that implements an internal interface: give it a text of its own.

## Git / Pre-Submit

- Commits: commit after each self-contained logical step; imperative subject, < 72 chars; one logical change per commit; reference issues when relevant; don't delete unrelated local files.
- Commit subjects must start with a dotnet-releaser autolabel prefix: `Breaking Change`, `Add`, `Fix`/`Bugfix`, `Enhance`/`Refactor`, `Improve Perf`, `Add`/`Improve`/`Fix`/`Update` followed by `ci`/`doc`/`test`/`example`/`translation`/`accessibility`, or `Update Depend...`/`Bump <dependency>` for dependencies. Put any GitHub issue reference at the end in parentheses, e.g. `Fix parser error (#18)`.
- A push to `main` builds and tests, except when it changes only `readme.md`, `doc/`, `img/` or `.alta/`.
- Checklist: each self-contained step is committed; build+tests pass; docs updated if behavior changed; public APIs have XML docs; changes covered by unit tests.

## Local References

- `../XenoAtom.UI/`: the UI framework for the desktop that this library comes from. The page `artifacts/ui-framework/` has the reasons for the design.
- `../XenoAtom.Terminal.UI/`: the UI framework for terminals whose ideas this library continues. It moves to this library later, and its tests say which behavior it needs.

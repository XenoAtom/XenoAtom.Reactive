# Performance

Reads, writes and runs allocate nothing once a run has run for the first time. The tests check this. A run allocates when it reads something new: a link, and a small list for a value with a second reader. The list goes with the last reader, so that a value without readers keeps nothing.

## Reads and writes

| | Time |
| :--- | ---: |
| Read a `State<T>` | 0.7 ns |
| Read a `State<T>` in a run | 1.4 ns |
| Read a property | 1.5 ns |
| Read a property in a run | 3.1 ns |
| Write a `State<T>` that no run reads | 1.0 ns |
| Write a property that no run reads | 0.6 ns |
| Write a `State<T>`, and run the run that reads it | 18 ns |
| Read a `Computed<T>` that no run reads | 6.4 ns |

A property whose object [notifies its runs itself](bindable-properties.md#for-frameworks-objects-that-notify-their-runs) saves memory, not time. A read in a run takes 5.3 ns, because it asks the object. A write, and the run that reads the property, take 23 ns.

## Changes

| | Time |
| :--- | ---: |
| A computed value changes, its result is equal, and the run does not run | 27 ns |
| A change goes through ten computed values to a run | 232 ns |
| One of 10,000 controls changes, and its run in the queue runs | 43 ns |
| All 10,000 controls run, each with six reads | 0.9 ms |
| Create 10,000 controls, their runs and their links | 9.3 ms, 9.4 MB |
| Post an action and run it | 9.4 ns |
| `Set` of a `LiveState<T>` | 3.7 ns |

A change costs the same with 100 and with 10,000 controls.

A [listener](inspection.md#who-has-written-a-value-and-what-did-it-wake) adds about 8 ns to a write and 4 ns to each run that it wakes, and allocates nothing. Without one, a write only looks whether there is one.

## Lists

| | `BindableList<T>` | `List<T>` |
| :--- | ---: | ---: |
| An item in a `foreach` | 0.5 ns | 0.5 ns |
| An item by its index | 1.4 ns | 0.4 ns |
| Add an item | 2.7 ns | 1.8 ns |
| Insert and remove the first of 1,000 items | 178 ns | 178 ns |

Each access by index looks which run reads. A `foreach` does this once, so prefer it for a whole list.

## Memory

| | Bytes |
| :--- | ---: |
| `[Bindable]` properties, for each object | 8 more than simple ones |
| The same, once a run has read one or two of them | 136 more |
| `State<int>` | 64 |
| `Computed<int>` | 192 |
| `BindableList<T>` without items | 104 |
| `LiveState<int>` | 128 |
| A run | 80, and 16 for each value that it reads |

The 8 bytes are for up to 64 properties of one class. Each class of a hierarchy that declares bindable properties has its own. A value with two readers has a list of them with 64 bytes. With more, it is an array with 16 bytes for each.

### What was tried

A link could be in the list of its run and in the list of its value at once, so that no value needs a list object. This was calculated for a control of XenoAtom.UI in a window, with 31 links and 16 values, 10 of them with several readers. Each link would need 16 bytes more, also with a pool: 500 to 710 bytes. The lists that this removes have about 770 bytes. A value with one reader, which most values are, would cost more than today. For thousands of objects with known readers, [`IRunNotifier`](bindable-properties.md#for-frameworks-objects-that-notify-their-runs) removes the links instead.

## How it was measured

BenchmarkDotNet on an Apple M4 Pro with .NET 11, in December 2026. Repeat it on your computer:

```sh
cd src/XenoAtom.Reactive.Benchmarks
dotnet run -c Release -f net11.0 -- --filter '*'
```

The first reads of a program are slower, until the JIT has compiled its loops for the last time. NativeAOT was not measured.

# Inspection

The namespace `XenoAtom.Reactive.Inspection` is for tools that show how an app works: an inspector, a log, or a test. Looking changes nothing: nothing is computed, and no run depends on what it has looked at. An app that does not use it does not pay for it.

Everything here follows the [rules for threads](dispatcher.md#threads): look on the thread that the objects belong to.

## What has a run read?

```csharp
using XenoAtom.Reactive.Inspection;

foreach (Binding read in ReactiveInspector.GetReads(run))
{
    Console.WriteLine(read);    // Service.Memory, State<Int32> "count", Computed<Double> "total"
}
```

- A `Binding` has the object as `Owner`, and the property as `Accessor.Name`. The owner of a value such as a `State<T>` or a `BindableList<T>` is the value itself.
- `GetReads` has the reads of the last run. While the run runs, it has the reads until now.
- It does not have the properties whose object [notifies the run itself](bindable-properties.md#for-frameworks-objects-that-notify-their-runs), because nobody remembers these reads. A `ChangeListener` hears them as the reason when the run is woken.
- For a `Computed<T>` it has what the function has read when it ran last. It is empty when nobody has read the value yet.

## Which value is it?

A `Binding` has no type, and still its value can be shown:

```csharp
foreach (Binding read in ReactiveInspector.GetReads(run))
{
    if (ReactiveInspector.TryGetValue(read, out object? value))
    {
        Console.WriteLine($"{read} = {value}");
    }
}
```

- Nothing is computed for it. A `Computed<T>` has the value from the last time when its function ran, and none before the first time or after an exception. A `LiveState<T>` has the last value that the app has taken. Only a `BindingAccessor<T>` of your own computes what its `GetValue` computes.
- `ReactiveInspector.GetFunction(computed)` gives the function, for example to show where it is in the code.

## Where does a value come from?

```csharp
ValueOrigin origin = ReactiveInspector.GetOrigin(slider.Bind.Value);
```

| `origin.Kind` | The property |
| :--- | :--- |
| `Own` | follows nothing |
| `Writable` | follows a value that a write to the property changes |
| `ReadOnly` | follows a value that can only be read |
| `Function` | follows a `Computed<T>`, which is `origin.Function` |
| `Override` | has the value of an [override](#override-a-property) |

A property can follow another one that follows a third one. `Kind` is about the end of these steps, and `origin.Source` is the next step. This method goes on through all of them, up to the values that somebody has written:

```csharp
static void Explain(Binding value, HashSet<Binding> seen, int depth = 0)
{
    if (!seen.Add(value))
    {
        return;     // a function can have read a property that follows it now
    }

    Console.WriteLine($"{new string(' ', depth * 2)}{value}");
    var origin = ReactiveInspector.GetOrigin(value);
    Binding[] next = !origin.Source.IsEmpty ? [origin.Source]
        : origin.Function is { } function ? ReactiveInspector.GetReads(function)
        : [];
    foreach (var source in next)
    {
        Explain(source, seen, depth + 1);
    }
}
```

## Override a property

A property that follows a function cannot be written, and `Unbind` forgets the function. An override gives the property another value for a while:

```csharp
PropertyOverride change = ReactiveInspector.Override(slider.Bind.Value, 50);
slider.Value = 60;      // the app and the user can write it now
change.Restore();       // the property follows its function again
```

- A property that followed nothing gets the value back that it had before the override.
- The override ends when the app binds or unbinds the property. Then `IsActive` is `false`, and `Restore()` does nothing and returns `false`.
- A second override of the same property ends the first one. Its `Restore()` gives back what was there before both.
- A `PropertyOverride` keeps the object of the property in memory. The property does not know the source that it has lost, so keep the override as long as you want to give the source back.

## Who has written a value, and what did it wake?

Derive from `ChangeListener`. It hears the writes on the thread that has started it, and the runs that they wake:

```csharp
var log = new ChangeLog();
log.Start();
service.Memory = 12;    // Service.Memory: 8 → 12
                        //   MeasureRun
log.Stop();

public sealed class ChangeLog : ChangeListener
{
    private object? _old;

    protected override void OnWriting(Binding value, Run? writer) => ReactiveInspector.TryGetValue(value, out _old);

    protected override void OnWritten(Binding value, Run? writer)
    {
        ReactiveInspector.TryGetValue(value, out object? now);
        Console.WriteLine($"{value}: {_old} → {now}{(writer is null ? "" : $", written by {writer}")}");
    }

    protected override void OnWoken(Run run, in RunInvalidation reason) => Console.WriteLine($"  {run}");
}
```

- `OnWriting` comes before the change, so `TryGetValue` still gives the old value there. Override it only when you need this. A list has no old value: it stays the same list.
- `OnWritten` comes after the change, then `OnWoken` for each run that was valid. `writer` is `null` outside of runs, for example in an event handler.
- `run.Invalidate()` is no write. It is told with `OnWoken` only, and `reason.Source` is empty.
- A run that waits already is not woken again, so a second write before the next `Update()` has no `OnWoken` for it.
- Computed values between the write and the run are not told. `GetReads` shows them.
- A write of an equal value is none. A write to a `[Bindable]` property is told once a run has read the property or it has followed a source.
- The methods run in the middle of a write. Keep them short, do not throw, and do not write any value: the log would miss what such a write wakes.
- What they read is no dependency. A `Computed<T>` can still have the value from before the write.
- A thread has one listener. The library allocates nothing for it.

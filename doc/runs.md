# Runs

A run is something that reads values and can run again: the function behind a text, the layout of a control, or a rule of a model. While it runs, each value that it reads is recorded. When one of them changes, the run has to run again.

```csharp
var count = new State<int>(0);
var queue = new RunQueue();

queue.Add(() => Console.WriteLine($"Clicked {count.Value} times"));
queue.Flush();      // Clicked 0 times

count.Value++;
count.Value++;
queue.Flush();      // Clicked 2 times
```

```mermaid
flowchart LR
    write["count.Value++"] -->|marks| run["runs that have read count"]
    run -->|wait in| queue["RunQueue"]
    queue -->|Flush| again["run again"]
```

A write only marks. So several writes cause one run, and no run sees half of a change that an event handler makes.

At its turn a run first brings the computed values up to date that it has read. When none of its values is another one, it does not run.

A run depends on what it has read the last time. A value in a branch that was not taken wakes nobody.

## RunQueue

A `RunQueue` runs what has to run, in the order of `Run.Order` and then of creation. A user interface calls `Flush` once for each frame, and gives the queue a function that asks for a frame:

```csharp
var queue = new RunQueue(() => RequestFrame());
```

It is called once until the next `Flush`, in the middle of a write. It must not call `Flush` itself.

A run can write a value for a later one, which then runs in the same flush. When two runs keep changing what the other one reads, they would never end. After 8 rounds (`MaxRounds`) the queue leaves the run for the next flush, and `Flush` returns `false`. The queue does not ask for that flush, because a loop would keep the app busy for ever: ask for it yourself when you want to go on. `LoopDetected` says how it came to this:

```
Measure Label does not settle:
  Label.Text, written by Binding, read by Measure Label
  Label.Width, written by Measure Label, read by Binding
```

An exception of a run comes out of `Flush`. The other runs stay in the queue, and the run is tried again when something that it has read has changed.

`queue.Follow(read, changed)` follows a value in the queue instead of on a [`Dispatcher`](dispatcher.md#following-a-value): `read` runs at its `order` during `Flush`, and `changed` runs outside of runs whenever the value is another one, with the same `MaxRounds` and `LoopDetected`.

## Runs of your own

Derive from `Run` for a run that knows its control:

```csharp
sealed class MeasureRun(Control control, RunQueue queue) : Run
{
    public override int Order => control.Depth;

    public override string ToString() => $"Measure {control.Name}";

    protected override void Execute() => control.Size = control.Measure();

    protected override void OnInvalidated(in RunInvalidation invalidation) => queue.Enqueue(this, invalidation);
}
```

- `Update()` runs it when this is necessary, and says whether it ran. `Invalidate()` makes it run in any case.
- `OnInvalidated` is called once, in the middle of the write. It must only remember the run.
- `Order` has the phase of a user interface and the depth in its tree. The library knows no phases.
- `IsPure` is `true` for a run that only reads, such as rendering. A write in it throws.
- `Dispose()` ends it: no value knows it any more. A run can dispose itself or another one at any time.
- `Run.Current` is the run that reads now. In the function of a computed value it is the one of this value, and its `IsNeededBy` tells whether a run needs the value, also behind other computed values. So a clock can leave out what nobody sees. It asks along each way from the value to a run: a computed value that is reached in many ways is asked once for each of them.

## What a run has created

A run does not depend on what it has created itself. A function that builds a list of controls writes and reads their properties, and must not build them again when one of them changes later. When it reads a computed value that it has created, it depends on what this one has read.

`Peek()` reads one value without depending on it, and `Run.Untracked()` does this for a block:

```csharp
using (Run.Untracked())
{
    logger.Log(service.Memory);
}
```

## Write rules

| Write | Allowed |
| :--- | :--- |
| Outside of runs, such as in an event handler | Always |
| In a run, before it reads the value | Yes |
| In a run, after it has read the value | No: what it has made from the old value is out of date |
| The same, with `IsCorrected` | Yes. The run runs again. |
| In a run that only reads, or in a computed value | No |
| To what the run has created itself | Always |

`IsCorrected` is for a value that a run keeps in a range, such as the offset of a scrolled view:

```csharp
[Bindable(IsCorrected = true)] public partial int Offset { get; set; }

// In a run:
Offset = Math.Clamp(Offset, 0, Extent);
```

The exception names the value and the run. It also comes when another run has read the value, inside of which this one runs. Note that `count.Value++` in a run is a read and a write.

## Lifetime

- A value knows the runs that read it. So a run lives as long as one of its values, unless it is disposed. Dispose the runs of a control when it goes.
- A disposed run leaves nothing in the values, and a list of readers gets smaller again.
- A run knows its values only until its next run. A model that a run does not read any more can go.
- Computed values and bindings need no `Dispose`.

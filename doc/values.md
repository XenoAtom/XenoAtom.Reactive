# Values

A value knows which [runs](runs.md) have read it. Reading and writing it is all you do: there is no subscription to add or to remove.

| Type | Use it for |
| :--- | :--- |
| `State<T>` | One value that can change |
| `Computed<T>` | A value made from others |
| `BindableList<T>` | Items that come and go |
| `LiveState<T>` | A value that another thread writes, many times in a second |
| `AsyncState<T>` | A value that takes time to load |
| `[Bindable]` | A property of a class, see [bindable properties](bindable-properties.md) |

## State

```csharp
var count = new State<int>(0);
count.Value++;
```

Writing an equal value changes nothing. `EqualityComparer<T>.Default` decides what is equal, so a `List<T>` with another item is still the same value: use a `BindableList<T>`.

`Peek()` reads the value without making the current run depend on it.

Give a value a name when you want to find it in messages: `new State<int>(0) { Name = "count" }`.

## Computed

```csharp
var price = new State<double>(10);
var amount = new State<int>(3);
var total = new Computed<double>(() => price.Value * amount.Value);
```

- The function runs when somebody reads `Value`, and then only when something that it has read is another value.
- When the result equals the last one, nothing that depends on it runs again.
- The function must only read. A write in it throws, except to what it has created itself.
- An exception of the function is kept like a value: each read throws it, until an input changes.
- A computed value that reads itself, directly or through another one, throws an exception that says so.

A computed value needs no `Dispose`. Its inputs know it only as long as a run reads it, so it goes when nobody uses it any more. The price for this: a computed value that no run reads compares its inputs at each read.

## BindableList

```csharp
var names = new BindableList<string> { "Ada", "Grace" };
names.AddRange("Edsger", "Barbara");
names.Move(0, 2);
```

It is an `IList<T>`. A run depends on the whole list, whatever it has read of it, and not on the properties of the items that it did not read. A change during a `foreach` throws, as in a `List<T>`.

A view often has one object for each item, such as a control. `SynchronizeTo` creates and removes only what has changed, and an item that has moved keeps its object:

```csharp
private readonly List<Row> _rows = [];
private long _position;

void Update() => names.SynchronizeTo(_rows, ref _position, name => new Row(name), row => row.Dispose());
```

A view that has objects only for the visible items asks what has happened since its last time:

```csharp
if (names.TryGetChanges(ref _position, out var changes))
{
    foreach (var change in changes)
    {
        heights.Apply(change);   // Insert, Remove, Replace or Move, with an index and a count
    }
}
else
{
    heights.Reset(names.Count);  // the first time, and after very many changes
}
```

> [!WARNING]
> The indexes of a change belong to the time of this change, and the list has only its last items. Use the changes to move what you have, and read new items from the list when all changes are applied.

A class can derive from `BindableList<T>` and override `OnAdding` and `OnRemoving`, for example to give each item a parent. An exception in `OnAdding` refuses the item. `OnRemoving` should not throw: the list stays as it is then, but other items of the same change may know already that they go. The two methods must not change the list itself.

## LiveState

A worker cannot write a `State<T>` that an app shows, see [threads](dispatcher.md#threads). It can write a `LiveState<T>`:

```csharp
var level = new LiveState<double>(0);

// On the thread of the sound, 1,000 times in a second.
level.Set(peak);
```

`Set` never waits for the app, and wakes it only when somebody has read the value before. So many writes cause one update for each turn of the loop, and the last one counts. The value does not change in the middle of a turn.

A fast worker can still wake the loop for each write. A host of a user interface [keeps the update until the next frame](dispatcher.md#live-values).

Without a dispatcher nobody can wake the reader. Then the next read of `Value` gets the last value, and marks the runs that have read the one before.

## AsyncState

```csharp
var log = new AsyncState<string>(cancel => client.ReadLogAsync(cancel));

var text = log.Value switch
{
    Loading => "...",
    Exception error => error.Message,
    string value => value,
};
```

- The load starts with the first read. What has read the value runs again when the result is there.
- An exception of the loader is a value too.
- `Reload()` loads again, and cancels a load that is running. The value stays until the next result is there, so a list does not vanish while it is refreshed.
- `IsLoading` tells whether a load is running, the first one or a later one. Only what has read it runs again when a load starts.
- `Dispose()` cancels a load that is running.
- The loader runs outside of the run that reads the value. The run does not depend on what the loader reads, so call `Reload()` when that changes.

`AsyncValue<T>` is a union of C# 15, and the compiler knows that the three cases are all of them. A project for `net10.0` uses C# 14, where such a `switch` does not compile. With the SDK of .NET 11 it can set `<LangVersion>15.0</LangVersion>`. In C# 14 use the object of the case, or the members of the value:

```csharp
var text = log.Value.Value switch
{
    Loading => "...",
    Exception error => error.Message,
    var value => (string)value!,
};

if (log.Value.TryGetValue(out var result)) { /* ... */ }
```

A `switch` looks at the type of the object. When the value itself can be an exception, as in an `AsyncState<object>`, use `Error` and `TryGetValue`, which know the case. `TryGetValue` also returns `true` when the result is `null`. The default value of `AsyncValue<T>` is `Loading`.

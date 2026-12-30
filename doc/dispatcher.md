# Dispatcher

A user interface has one thread. A dispatcher is the way to this thread: it runs actions there, and brings an `await` back to it.

The library has no loop, because a terminal waits for other things than a window. It has all the rest, and a host brings the loop.

## Post and invoke

```csharp
dispatcher.Post(() => status.Text = "Done");
dispatcher.Post(static label => label.Text = "Done", status);    // no closure, no allocation

var name = await dispatcher.InvokeAsync(() => box.Text);
await dispatcher.InvokeAsync(async () => await LoadAsync());
```

- Actions run in the order of their posts. What an action posts itself runs in the next turn of the loop.
- `InvokeAsync` returns the result or the exception. On the thread of the dispatcher it runs the function at once.
- After an `await` in the code of the app, the method goes on on the thread of the app.
- There are no priorities.

`Dispatcher.Current` is the dispatcher of the calling thread, and not the one of the app. On another thread, take the dispatcher of an object or of the host.

## A host

A class with a loop derives from `DispatcherHost`:

```csharp
sealed class SignalLoop : DispatcherHost
{
    private readonly AutoResetEvent _signal = new(false);
    private bool _isDone;

    public void Run()
    {
        Start();
        try
        {
            while (true)
            {
                RunPosted();
                if (_isDone) break;
                _signal.WaitOne();
            }
        }
        finally
        {
            Stop();
        }
    }

    public void Quit() => Post(() => _isDone = true);

    protected override void Wake() => _signal.Set();
}
```

- `Wake()` makes a loop that is waiting call `RunPosted()`. Any thread can call it. It is called once for all posts until the next turn.
- `RunPosted()` runs what was posted before the call, so a method that always posts again cannot stop the loop.
- An exception of an action comes out of `RunPosted()`. The other actions stay in the queue, so the host can report it and go on.
- `Post` of the host works before it starts, and waits for the start. `Dispatcher` is `null` until then.

A dispatcher is there for one run of a host. When the host stops:

| What waits | What happens |
| :--- | :--- |
| `InvokeAsync` | The task is canceled |
| A method after an `await` | It goes on on another thread, because it may have files to close |
| Other posts | They stay for the next start of the host |
| The old dispatcher | `Post` throws. It never reaches the next app |

## Live values

A [`LiveState<T>`](values.md#livestate) posts an update when another thread has written it. The loop of a user interface turns much faster than the display shows a frame, so an app can work for pictures that nobody sees. `IsLiveUpdate` tells the host which action is such an update. The host can keep it, and run it with the next frame:

```csharp
protected override void Run(PostedAction action)
{
    if (action.IsLiveUpdate && !_isTimeForAFrame)
    {
        _kept.Add(action);
        return;
    }

    action.Invoke();
}
```

- The value posts nothing more until its update has run, however often it is written. Then the last value counts.
- Run what was kept before an action that was posted later. This action may expect the new value.
- An update that is kept when the host stops can be forgotten.

## Threads

An object is free when it is created. Any thread can use it, one at a time, so a worker can prepare a large list.

It belongs to a dispatcher as soon as a run on this dispatcher has read it. For a run that has read it before the host started, the next `Update()` is enough. The function of a `Computed<T>` is such a run, so the computed value and what it reads belong to the dispatcher also when an event handler reads it. Then an access from another thread throws:

```
This thread cannot use Service: it belongs to the dispatcher of another thread. Use Post or InvokeAsync of its
Dispatcher to get there, or a LiveState<T> for a value that another thread produces.
```

When the host stops, its objects are free again. Without a host nothing checks the threads.

This holds for all values, for runs, and for each object with bindable properties, also without a base class. Without one, each class of a hierarchy is checked on its own, and each group of 64 properties: a run that reads `circle.Radius` does not give the `Width` of its base class `Shape` to the dispatcher. An object that derives from `DispatcherObject` has `CheckAccess()`, `VerifyAccess()` and its `Dispatcher` too, and a framework can give it to a dispatcher itself with `TryAcquire`.

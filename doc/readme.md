# XenoAtom.Reactive documentation

| Page | What it is about |
| :--- | :--- |
| [Values](values.md) | `State<T>`, `Computed<T>`, `BindableList<T>`, `LiveState<T>`, `AsyncState<T>` |
| [Bindable properties](bindable-properties.md) | `[Bindable]`, bindings, `Source<T>`, the messages of the generator |
| [Runs](runs.md) | What runs again after a change, in which order, and what a run can write |
| [Dispatcher](dispatcher.md) | The thread of an app, `await`, and a loop of your own |
| [Inspection](inspection.md) | For tools: what a run has read, where a value comes from, who has written it, and another value for a while |
| [Performance](performance.md) | What a read, a write and an object cost |

## How it fits together

```mermaid
flowchart LR
    subgraph values
        state["State, [Bindable], BindableList"]
        computed[Computed]
    end
    state -->|read by| computed
    state -->|read by| run[Run]
    computed -->|read by| run
    run -->|waits in| queue[RunQueue]
    host[DispatcherHost] -->|"each turn: RunPosted, then Flush"| queue
```

An app has a loop, for example the one of a window. In each turn it runs what other threads have posted, then the runs whose values have changed. The library has all of this except the loop itself.

| Word | Meaning |
| :--- | :--- |
| Value | Something that can change and knows who has read it |
| Run | A function that reads values, and runs again when they have changed |
| Binding | One property of one object, to read, to write or to follow |
| Host | What has the loop of an app |
| Dispatcher | The way to the thread of a host, as long as this one runs |

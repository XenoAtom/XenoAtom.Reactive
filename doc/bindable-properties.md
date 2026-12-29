# Bindable properties

```csharp
public sealed partial class Service
{
    [Bindable] public partial double Memory { get; set; }
    [Bindable] public partial double Limit { get; set; } = 256;
}
```

The source generator writes the two properties, and one property `Bind`. The class needs no base class and no interface, so a model can have bindable properties without knowing a user interface.

Use a property as always. A run that reads `service.Memory` runs again after `service.Memory = 12`.

An object that no run reads costs one reference more than one with simple properties. The rest is created for a property when a run reads it.

## Bindings

`service.Bind.Limit` is a `Binding<double>`: this property of this object. It is what you give to a control that shows and changes the value.

```csharp
Binding<double> limit = service.Bind.Limit;
limit.SetValue(300);
var value = limit.GetValue();
```

A `State<T>` and a `Computed<T>` convert to a binding too. The one of a computed value is read-only.

`BindTo` makes a property follow another one:

```csharp
slider.Bind.Value.BindTo(service.Bind.Limit);
slider.Value = 200;              // writes service.Limit
service.Limit = 100;             // slider.Value is 100
slider.Bind.Value.Unbind();      // the slider keeps 100
```

There is no copy: a property that follows another one has no value of its own. Both are the same at any time, and nothing has to be brought from one to the other. The source does not know the target, so a control that is gone needs no `Unbind`.

A write throws when the source is read-only. A property cannot follow itself, not through others either.

## Source

A method that takes a `Source<T>` accepts a value, a `State<T>`, a `Computed<T>`, a `LiveState<T>` and a `Binding<T>`:

```csharp
public Slider Value(Source<double> source)
{
    Bind.Value.BindTo(source);
    return this;
}

slider.Value(5);
slider.Value(service.Bind.Limit);
```

## Which properties

- A property needs `partial`, `get` and `set` or `init`, and its class and all types around it need `partial`.
- A class can be generic, nested, a `record` or derived from another class with bindable properties, also one of another assembly. It can have more than 64 of them.
- When the setter is `init` or less accessible than the property, the binding is read-only.
- A property that is not public has a binding for its own assembly. It has none when its type is private or protected.
- An `override` of a bindable property has the value, the binding and the `IsCorrected` of the property in the base class.

`[Bindable(IsCorrected = true)]` lets a run write the property after it has read it, see [write rules](runs.md#write-rules).

Two objects are never mixed up, also when their class overrides `Equals`.

## Records

- A copy of a record, as in `service with { Limit = 1 }`, has its own readers. The copy reads the values of the original without recording it in a run.
- A copy of a record that a run has read keeps the original in memory, until a bindable property of the copy is written or a run reads one.
- A computed value can make such a copy. The compiler does not tell when it makes one, so a write in a run that only reads throws only for a record that a run has read before.
- A property of a record can be the source of a binding, but it cannot follow another value: `BindTo` on it is an error of the compiler, and throws when the binding comes from a variable. The compiler copies and compares fields, and a property that follows another one does not use its field.

## Messages

| Id | Severity | Message |
| :--- | :--- | :--- |
| `XAR001` | Error | The type of a bindable property must be partial |
| `XAR002` | Error | A bindable property must be partial, with a getter and a setter |
| `XAR003` | Error | The names `Bind`, `Bindings`, `__BindableProperties`, `__owner` and all that start with `__bindables` are reserved for the generator |
| `XAR004` | Error | The type of the property cannot be the type argument of a binding, such as `Span<T>`, or a type parameter that allows it |
| `XAR005` | Error | A bindable property must be in a class, and not in a struct |
| `XAR006` | Error | A property of a record cannot follow another value |
| `XAR101` | Warning | A computed value reads nothing that can change |
| `XAR102` | Warning | A computed value writes |
| `XAR103` | Warning | A property such as `State<int> Count => new(0)` creates a new value each time |

## In a package of your own

An app that gets XenoAtom.Reactive through your package can write `[Bindable]` too. This needs no setting with the SDK of .NET 10 or 11.

The `.nuspec` of your package says `exclude="Build,Analyzers"` for the dependency, which the SDK does not apply to generators. To say what you mean, and not to depend on this, set `PrivateAssets` in your project:

```xml
<PackageReference Include="XenoAtom.Reactive" Version="..." PrivateAssets="none" />
```

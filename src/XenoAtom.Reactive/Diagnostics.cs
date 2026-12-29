// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;

namespace XenoAtom.Reactive;

/// <summary>The names of things in messages.</summary>
internal static class Diagnostics
{
    /// <summary>Describes a value, such as <c>Service.Memory</c> or <c>State&lt;Int32&gt; "count"</c>.</summary>
    public static string Describe(object? source, int id = 0) => source switch
    {
        null => "nothing",
        BindableTable table => Describe(table.Owner, table.TryGetAccessor(id)?.Name),
        ReactiveValue value => value.Description,
        Run run => run.ToString(),
        _ => Describe(source.GetType()),
    };

    /// <summary>Gets the binding for the source of a link, or an empty one.</summary>
    public static Binding GetBinding(DispatcherObject? source, int id) => source switch
    {
        BindableTable table => new Binding(table.Owner!, table.GetAccessor(id)),
        ReactiveValue value => new Binding(value, value.GetAccessor()),
        _ => default,
    };

    /// <summary>Describes a property of an object.</summary>
    public static string Describe(object? owner, string? property)
    {
        var name = owner is null ? "a new object" : Describe(owner.GetType());
        return property is null ? name : $"{name}.{property}";
    }

    /// <summary>Describes a type, such as <c>State&lt;Int32&gt;</c>.</summary>
    public static string Describe(Type type)
    {
        var name = type.Name;
        if (!type.IsGenericType)
        {
            return name;
        }

        var end = name.IndexOf('`');
        return $"{(end < 0 ? name : name[..end])}<{string.Join(", ", type.GetGenericArguments().Select(static argument => Describe(argument)))}>";
    }

    /// <summary>Describes a function by the method that contains it.</summary>
    public static string Describe(Delegate function)
        => DiagnosticMethodInfo.Create(function) is { } method ? $"{method.DeclaringTypeName}.{method.Name}" : "a function";
}

// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace XenoAtom.Reactive.Tests;

/// <summary>A model with bindable properties is written and read like any other class, with reflection and with the generator of .NET.</summary>
[TestClass]
public sealed partial class JsonTests
{
    public static IEnumerable<JsonSerializerOptions> Options => [new(JsonSerializerOptions.Default), ModelContext.Default.Options];

    [TestMethod]
    [DynamicData(nameof(Options))]
    public void Model_IsWrittenAndReadBack(JsonSerializerOptions options)
    {
        var text = JsonSerializer.Serialize(new Lens { Name = "A", Width = 1.5, Zoom = 2, JsonIgnore = 3 }, options);
        Assert.DoesNotContain("Bind", text);
        var copy = JsonSerializer.Deserialize<Lens>(text, options)!;
        Assert.AreEqual(("A", 1.5, 2, 3), (copy.Name, copy.Width, copy.Zoom, copy.JsonIgnore));
    }

    [TestMethod]
    [DynamicData(nameof(Options))]
    public void Serializer_WritesThroughTheProperty(JsonSerializerOptions options)
    {
        var lens = new Lens();
        var seen = new List<int>();
        var queue = new RunQueue();
        queue.Add(() => seen.Add(lens.Zoom));
        queue.Flush();

        // What the serializer calls for a value that it has read.
        var type = (JsonTypeInfo<Lens>)options.GetTypeInfo(typeof(Lens));
        type.Properties.Single(static property => property.Name == nameof(Lens.Zoom)).Set!(lens, 4);
        queue.Flush();
        Assert.AreSequenceEqual([0, 4], seen);
    }

    [TestMethod]
    [DynamicData(nameof(Options))]
    public void PropertyThatFollows_IsWrittenWithItsValue(JsonSerializerOptions options)
    {
        var lens = new Lens();
        lens.Bind.Zoom.BindTo(new State<int>(5));
        Assert.Contains("\"Zoom\":5", JsonSerializer.Serialize(lens, options));
    }

    public partial class Glass
    {
        [Bindable] public partial double Width { get; set; }
    }

    public sealed partial class Lens : Glass
    {
        [Bindable] public partial string? Name { get; set; }

        [Bindable] public partial int Zoom { get; set; }

        // A name that the generated code must not mix up with the attribute.
        [Bindable] public partial int JsonIgnore { get; set; }
    }

    [JsonSerializable(typeof(Lens))]
    private sealed partial class ModelContext : JsonSerializerContext;
}

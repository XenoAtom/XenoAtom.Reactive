// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace XenoAtom.Reactive;

/// <summary>
/// Finds an <see cref="IRunNotifier"/> that forgets a run. With the switch it remembers the reads that are not recorded, and looks after each write whether
/// all of their runs were notified. It is for tests, and needs memory and time.
/// </summary>
internal static class NotificationCheck
{
    private const string Switch = "XenoAtom.Reactive.CheckNotifications";

    // Nobody else keeps these objects because of it.
    private static readonly ConditionalWeakTable<object, Dictionary<BindingAccessor, HashSet<Run>>> s_readers = [];
    private static readonly ConditionalWeakTable<Run, List<Binding>> s_reads = [];
    private static readonly Lock s_lock = new();

    /// <summary>Gets a value indicating whether the check runs. A program that is trimmed contains it only with the switch on: see ILLink.Substitutions.xml.</summary>
    [FeatureSwitchDefinition(Switch)]
    public static bool IsEnabled { get; } = AppContext.TryGetSwitch(Switch, out var isEnabled) && isEnabled;

    /// <summary>What a run has read does not count any more: it starts again, or is disposed.</summary>
    public static void Forget(Run run)
    {
        lock (s_lock)
        {
            if (!s_reads.TryGetValue(run, out var reads))
            {
                return;
            }

            foreach (var read in reads)
            {
                if (s_readers.TryGetValue(read.Owner, out var readers) && readers.TryGetValue(read.Accessor, out var runs))
                {
                    runs.Remove(run);
                }
            }

            reads.Clear();
        }
    }

    /// <summary>A run reads a property and is not recorded, because the object notifies it.</summary>
    public static void Read(Run run, Binding property)
    {
        lock (s_lock)
        {
            var readers = s_readers.GetOrCreateValue(property.Owner);
            if (!readers.TryGetValue(property.Accessor, out var runs))
            {
                readers.Add(property.Accessor, runs = new HashSet<Run>(ReferenceEqualityComparer.Instance));
            }

            if (runs.Add(run))
            {
                s_reads.GetOrCreateValue(run).Add(property);
            }
        }
    }

    /// <summary>A property has changed, and its object has notified its runs.</summary>
    /// <exception cref="InvalidOperationException">It has forgotten one.</exception>
    public static void Verify(Binding property)
    {
        Run? forgotten = null;
        lock (s_lock)
        {
            if (s_readers.TryGetValue(property.Owner, out var readers) && readers.TryGetValue(property.Accessor, out var runs))
            {
                // No LINQ: tests that count allocations run with the check too.
                foreach (var run in runs)
                {
                    // One that is only marked compares what it has read, and may not run.
                    if (!run.IsForced)
                    {
                        forgotten = run;
                        break;
                    }
                }
            }
        }

        if (forgotten is not null)
        {
            throw new InvalidOperationException(
                $"{property} has changed, and {Diagnostics.Describe(property.Owner.GetType())} has not notified the run \"{forgotten}\", which has read it. {nameof(IRunNotifier.Notifies)} has said that it does.");
        }
    }
}

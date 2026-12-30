// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using XenoAtom.Reactive.Inspection;

namespace XenoAtom.Reactive;

/// <summary>What the library keeps for a value that somebody reads. 16 bytes.</summary>
internal struct SourceEntry
{
    /// <summary>
    /// Another number after each change. It starts again after 2^32 of them: a run would miss the changes only when it does not run for
    /// exactly this number of changes, or a multiple. A larger number would cost 8 bytes for each link and for each value.
    /// </summary>
    public int Version;

    /// <summary>
    /// Where the run that has read the value last keeps its link. It is only a hint, because several runs can read a value: whoever uses
    /// it looks whether the link is there.
    /// </summary>
    public int LastLink;

    /// <summary>The runs to mark after a change: <see langword="null"/>, one <see cref="Run"/>, or a <see cref="ReaderList"/>.</summary>
    public object? Readers;

    /// <summary>Gets the entry of the source of a link.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref SourceEntry Get(DispatcherObject source, int id)
    {
        if (source.GetType() == typeof(BindableTable))
        {
            return ref Unsafe.As<BindableTable>(source).GetEntry(id);
        }

        Debug.Assert(source is ReactiveValue);
        return ref Unsafe.As<ReactiveValue>(source).Entry;
    }

    /// <summary>Tells the listener of the thread about a write, and marks all runs that read the value.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void TellAndMarkReaders(ReactiveContext context, DispatcherObject source, int id)
    {
        try
        {
            ChangeListener.Written(context, source, id);
        }
        finally
        {
            // Also when the listener throws: a run must not miss a change.
            try
            {
                Get(source, id).MarkReaders(source, id, context.Running);
            }
            finally
            {
                // The listener can have read a computed value before its inputs were marked. It has to compare them again.
                context.Changes++;
            }
        }
    }

    /// <summary>Marks all runs that read the value.</summary>
    /// <param name="source">The value that was written. A run can depend on it through computed values.</param>
    /// <param name="id">The number of the property that was written.</param>
    /// <param name="writer">The run that has written it.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void MarkReaders(DispatcherObject source, int id, Run? writer)
    {
        var readers = Readers;
        if (readers is null)
        {
            return;
        }

        if (readers.GetType() == typeof(ReaderList))
        {
            Unsafe.As<ReaderList>(readers).Mark(source, id, writer);
        }
        else
        {
            Unsafe.As<Run>(readers).Mark(source, id, writer);
        }
    }

    /// <summary>Gets whether one of the runs that read the value matches, or one behind a computed value.</summary>
    public readonly bool HasReader(Predicate<Run> match) => Readers switch
    {
        null => false,
        ReaderList list => list.Has(match),
        _ => Unsafe.As<Run>(Readers).Matches(match),
    };

    /// <summary>Adds a run to the readers of a value.</summary>
    /// <param name="source">The value.</param>
    /// <param name="id">The number of the property in a <see cref="BindableTable"/>.</param>
    /// <param name="run">The run.</param>
    /// <param name="linkIndex">The index of the link in the run, which exists already.</param>
    /// <param name="hint">The <see cref="LastLink"/> before this read.</param>
    /// <returns>The index for <see cref="Link.ReaderIndex"/>.</returns>
    public static int AddReader(DispatcherObject source, int id, Run run, int linkIndex, int hint)
    {
        ref var entry = ref Get(source, id);
        switch (entry.Readers)
        {
            case null:
                entry.Readers = run;
                (source as ReactiveValue)?.OnFirstReader();
                return 0;

            case Run first:
                var readers = new ReaderList();
                readers.Add(first, first.FindOnlyConnectedLink(source, id, hint));
                entry.Readers = readers;
                return readers.Add(run, linkIndex);

            default:
                return Unsafe.As<ReaderList>(entry.Readers).Add(run, linkIndex);
        }
    }

    /// <summary>Removes a run from the readers of a value.</summary>
    public static void RemoveReader(DispatcherObject source, int id, int readerIndex)
    {
        ref var entry = ref Get(source, id);
        Debug.Assert(readerIndex != Link.NotConnected);
        if (entry.Readers is ReaderList list)
        {
            list.RemoveAt(readerIndex);
            if (list.Count > 0)
            {
                return;
            }
        }

        entry.Readers = null;
        (source as ReactiveValue)?.OnLastReaderGone();
    }

    /// <summary>Tells the readers of a value that a run keeps its link at another place.</summary>
    public static void MoveLink(DispatcherObject source, int id, int readerIndex, int linkIndex)
    {
        ref var entry = ref Get(source, id);
        entry.LastLink = linkIndex;
        if (entry.Readers is ReaderList list)
        {
            list.SetLinkIndex(readerIndex, linkIndex);
        }
    }
}

/// <summary>The runs that read a value which has several of them. Two are in the list itself, because most lists have no more.</summary>
internal sealed class ReaderList
{
    private const int MinCapacity = 4;

    private TwoReaders _first;
    private Reader[] _others = [];

    public int Count { get; private set; }

    /// <summary>Gets the number of readers for which there is room.</summary>
    public int Capacity => TwoReaders.Length + _others.Length;

    public int Add(Run run, int linkIndex)
    {
        var index = Count;
        if (index == Capacity)
        {
            Array.Resize(ref _others, Math.Max(MinCapacity, _others.Length * 2));
        }

        Get(index) = new Reader(run, linkIndex);
        Count = index + 1;
        return index;
    }

    public void SetLinkIndex(int index, int linkIndex) => Get(index).LinkIndex = linkIndex;

    /// <summary>Gets a value indicating whether a run has a link before an index.</summary>
    public bool HasLinkBefore(Run run, int linkIndex)
    {
        for (var i = 0; i < Count; i++)
        {
            ref readonly var item = ref Get(i);
            if (ReferenceEquals(item.Run, run) && item.LinkIndex < linkIndex)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets whether one of the runs matches, see <see cref="SourceEntry.HasReader"/>.</summary>
    public bool Has(Predicate<Run> match)
    {
        for (var i = 0; i < Count; i++)
        {
            if (Get(i).Run.Matches(match))
            {
                return true;
            }
        }

        return false;
    }

    public void RemoveAt(int index)
    {
        // The last one takes the place, and its link has to know.
        var last = --Count;
        ref var end = ref Get(last);
        if (index != last)
        {
            end.Run.SetReaderIndex(end.LinkIndex, index);
            Get(index) = end;
        }

        end = default;

        // A model that lives long must not keep the room for all runs that have come and gone.
        if (_others.Length > MinCapacity * 4 && last < _others.Length / 4)
        {
            Array.Resize(ref _others, _others.Length / 2);
        }
    }

    public void Mark(DispatcherObject source, int id, Run? writer)
    {
        // Downwards: a run that is disposed meanwhile is replaced by one that is marked already.
        ExceptionDispatchInfo? exception = null;
        for (var i = Count - 1; i >= 0; i--)
        {
            if (i >= Count)
            {
                continue;
            }

            try
            {
                Get(i).Run.Mark(source, id, writer);
            }
            catch (Exception e)
            {
                // The hook of one run must not hide the change from the others.
                exception ??= ExceptionDispatchInfo.Capture(e);
            }
        }

        exception?.Throw();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref Reader Get(int index)
    {
        if (index < TwoReaders.Length)
        {
            return ref _first[index];
        }

        return ref _others[index - TwoReaders.Length];
    }

    [InlineArray(Length)]
    private struct TwoReaders
    {
        public const int Length = 2;

        private Reader _item;
    }

    private struct Reader(Run run, int linkIndex)
    {
        public readonly Run Run = run;
        public int LinkIndex = linkIndex;
    }
}

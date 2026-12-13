using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace KingdomEnhancedMod;

internal static class MonoListVersion<T>
{
    private static readonly FieldInfo Version = AccessTools.Field(typeof(List<T>), "_version")
        ?? throw new MissingFieldException(typeof(List<T>).FullName, "_version");

    internal static int Read(List<T> list) => (int)Version.GetValue(list);
}

// netstandard2.1 doesn't provide PriorityQueue. Tool assignment supplies a fixed
// upper bound and uses this heap to retain the lowest eligible scores.
internal sealed class PriorityQueue<TElement, TPriority>
{
    private readonly (TElement Element, TPriority Priority)[] _items;
    private static readonly Comparer<TPriority> Comparer = Comparer<TPriority>.Default;
    internal int Count { get; private set; }

    internal PriorityQueue(int capacity) => _items = new (TElement, TPriority)[capacity];

    internal TElement Peek() => _items[0].Element;

    internal void Clear()
    {
        Array.Clear(_items, 0, Count);
        Count = 0;
    }

    internal void Enqueue(TElement element, TPriority priority)
    {
        int index = Count++;
        while (index > 0)
        {
            int parent = (index - 1) / 2;
            if (Comparer.Compare(priority, _items[parent].Priority) >= 0) break;
            _items[index] = _items[parent];
            index = parent;
        }
        _items[index] = (element, priority);
    }

    internal void Dequeue()
    {
        var last = _items[--Count];
        _items[Count] = default;
        if (Count == 0) return;

        int index = 0;
        while (index < Count / 2)
        {
            int child = index * 2 + 1;
            if (child + 1 < Count && Comparer.Compare(_items[child + 1].Priority, _items[child].Priority) < 0)
                child++;
            if (Comparer.Compare(last.Priority, _items[child].Priority) <= 0) break;
            _items[index] = _items[child];
            index = child;
        }
        _items[index] = last;
    }
}

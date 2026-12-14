using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;

namespace KingdomEnhancedMod;

internal static class MonoListVersion<T>
{
    private static readonly Func<List<T>, int> ReadVersion = CompileVersion();

    internal static int Read(List<T> list) => ReadVersion(list);

    private static Func<List<T>, int> CompileVersion()
    {
        var type = typeof(List<T>);
        var field = type.GetField("_version", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(type.FullName, "_version");
        var list = Expression.Parameter(type);
        return Expression.Lambda<Func<List<T>, int>>(Expression.Field(list, field), list).Compile();
    }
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

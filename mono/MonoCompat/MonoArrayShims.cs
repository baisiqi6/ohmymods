using System;
using System.Collections;
using System.Collections.Generic;

namespace Il2CppInterop.Runtime.InteropTypes.Arrays;

internal interface IMonoArrayView
{
    Array BackingArray { get; }
}

internal class Il2CppArrayBase<T> : IReadOnlyList<T>, IMonoArrayView
{
    private readonly T[] _backing;
    Array IMonoArrayView.BackingArray => _backing;

    internal Il2CppArrayBase(int length) : this(new T[length]) { }
    internal Il2CppArrayBase(long length) : this(new T[length]) { }
    internal Il2CppArrayBase(T[] backing) => _backing = backing ?? throw new ArgumentNullException(nameof(backing));

    public int Length => _backing.Length;
    public int Count => Length;
    public T this[int index]
    {
        get => _backing[index];
        set => _backing[index] = value;
    }

    public T this[long index]
    {
        get => _backing[index];
        set => _backing[index] = value;
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_backing).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void CopyTo(T[] destination, int index) => _backing.CopyTo(destination, index);
    public void CopyTo(T[] destination, long index) => _backing.CopyTo(destination, index);
    public T[] ToArray() => _backing;

    public static implicit operator Il2CppArrayBase<T>(T[] array) => array == null ? null : new(array);
    public static implicit operator T[](Il2CppArrayBase<T> array) => array?.ToArray();
}

internal sealed class Il2CppReferenceArray<T> : Il2CppArrayBase<T> where T : class
{
    internal Il2CppReferenceArray(int length) : base(length) { }
    internal Il2CppReferenceArray(long length) : base(length) { }
    internal Il2CppReferenceArray(T[] backing) : base(backing) { }

    public static implicit operator Il2CppReferenceArray<T>(T[] array) => array == null ? null : new(array);
}

internal sealed class Il2CppStructArray<T> : Il2CppArrayBase<T> where T : struct
{
    internal Il2CppStructArray(int length) : base(length) { }
    internal Il2CppStructArray(long length) : base(length) { }
    internal Il2CppStructArray(T[] backing) : base(backing) { }

    public static implicit operator Il2CppStructArray<T>(T[] array) => array == null ? null : new(array);
}

internal sealed class Il2CppStringArray : Il2CppArrayBase<string>
{
    internal Il2CppStringArray(int length) : base(length) { }
    internal Il2CppStringArray(long length) : base(length) { }
    internal Il2CppStringArray(string[] backing) : base(backing) { }

    public static implicit operator Il2CppStringArray(string[] array) => array == null ? null : new(array);
}

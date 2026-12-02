using System.Reflection;

namespace PerfHotpath;

internal static class Check
{
    internal const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    internal const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    internal static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
    }

    internal static void Reads(string boundary, int expected, int actual)
    {
        Console.WriteLine($"  {boundary}: {actual} calls (budget {expected})");
        Equal(expected, actual, boundary);
    }

    internal static object Call(Type type, string name, params object[] args) =>
        type.GetMethod(name, Static)!.Invoke(null, args);

    internal static Type Nested(Type type, string name) => type.GetNestedType(name, BindingFlags.NonPublic)!;

    internal static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, Instance)!.SetValue(target, value);
}

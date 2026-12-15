using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;
#if ANDROID
using HagletBehaviourTime = Il2CppCoatsink.Common.HagletBehaviourTime;
#else
using HagletBehaviourTime = Coatsink.Common.HagletBehaviourTime;
#endif

namespace KingdomEnhancedMod;

internal static class Spatial1DIndex
{

    internal readonly struct Entry<T>
    {
        internal readonly float X;
        internal readonly int OriginalIndex;
        internal readonly T Item;

        internal Entry(float x, int originalIndex, T item) => (X, OriginalIndex, Item) = (x, originalIndex, item);
    }

    internal sealed class Sorted<T>
    {
        private Entry<T>[] _entries = Array.Empty<Entry<T>>();
        internal int Count { get; private set; }
        internal Entry<T> this[int i] => _entries[i];

        private static int Compare(Entry<T> a, Entry<T> b)
        {
            int byX = a.X.CompareTo(b.X);
            return byX != 0 ? byX : a.OriginalIndex.CompareTo(b.OriginalIndex);
        }

        internal void Reserve(int count)
        {
            if (_entries.Length < count)
                Array.Resize(ref _entries, Math.Max(count, _entries.Length * 2));
        }

        internal void Add(Entry<T> entry) => _entries[Count++] = entry;
        internal void Sort()
        {
            int depth = 0;
            for (int n = Count; n > 1; n >>= 1) depth += 2;
            SortRange(0, Count - 1, depth);
        }

        private void SortRange(int lo, int hi, int depth)
        {
            const int InsertionLimit = 16;
            while (hi - lo >= InsertionLimit)
            {
                if (depth == 0)
                {
                    HeapSort(lo, hi - lo + 1);
                    return;
                }
                depth--;

                int mid = lo + (hi - lo) / 2;
                if (Compare(_entries[lo], _entries[mid]) > 0) Swap(lo, mid);
                if (Compare(_entries[lo], _entries[hi]) > 0) Swap(lo, hi);
                if (Compare(_entries[mid], _entries[hi]) > 0) Swap(mid, hi);
                Entry<T> pivot = _entries[mid];
                int left = lo, right = hi;
                while (left <= right)
                {
                    while (Compare(_entries[left], pivot) < 0) left++;
                    while (Compare(_entries[right], pivot) > 0) right--;
                    if (left > right) break;
                    if (left < right) Swap(left, right);
                    left++;
                    right--;
                }

                // Recurse into the smaller partition to bound stack use.
                if (right - lo < hi - left)
                {
                    SortRange(lo, right, depth);
                    lo = left;
                }
                else
                {
                    SortRange(left, hi, depth);
                    hi = right;
                }
            }

            for (int i = lo + 1; i <= hi; i++)
            {
                Entry<T> entry = _entries[i];
                int j = i;
                while (j > lo && Compare(_entries[j - 1], entry) > 0)
                {
                    _entries[j] = _entries[j - 1];
                    j--;
                }
                if (j != i) _entries[j] = entry;
            }
        }

        private void HeapSort(int start, int length)
        {
            for (int i = length / 2 - 1; i >= 0; i--) SiftDown(start, i, length);
            for (int end = length - 1; end > 0; end--)
            {
                Swap(start, start + end);
                SiftDown(start, 0, end);
            }
        }

        private void SiftDown(int start, int root, int length)
        {
            while (root < length / 2)
            {
                int child = 2 * root + 1;
                if (child + 1 < length && Compare(_entries[start + child], _entries[start + child + 1]) < 0)
                    child++;
                if (Compare(_entries[start + root], _entries[start + child]) >= 0) return;
                Swap(start + root, start + child);
                root = child;
            }
        }

        private void Swap(int a, int b) => (_entries[a], _entries[b]) = (_entries[b], _entries[a]);

        internal void Clear()
        {
            Array.Clear(_entries, 0, Count);
            Count = 0;
        }

        internal int Bound(float x, bool upper = false)
        {
            int lo = 0, hi = Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                float value = _entries[mid].X;
                if (value < x || (upper && value == x)) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
    }

    internal static Damageable Closest(Sorted<Damageable> index, List<Entry<Damageable>> overlay,
        float pos, float range, TargetCacher.SearchConditionDelegate condition, TargetCacher.SearchConditionDelegate ignore)
    {
        // With an infinite origin all distances are either infinite or NaN, so none is strictly in range.
        if (range <= 0 || float.IsNaN(range) || !float.IsFinite(pos)) return null;

        float bestDist = range;
        int bestOrigIdx = int.MaxValue;
        Damageable best = null;
        int right = index.Bound(pos), left = right - 1;
        while (left >= 0 || right < index.Count)
        {
            float ld = left >= 0 ? MathF.Abs(index[left].X - pos) : float.PositiveInfinity;
            float rd = right < index.Count ? MathF.Abs(index[right].X - pos) : float.PositiveInfinity;
            float dist = MathF.Min(ld, rd);
            if (dist >= range || dist > bestDist) break;
            Consider(ld <= rd ? index[left--] : index[right++], dist);
        }

        for (int i = 0; i < overlay.Count; i++)
        {
            var entry = overlay[i];
            Consider(entry, MathF.Abs(entry.X - pos));
        }

        return best;

        void Consider(Entry<Damageable> entry, float dist)
        {
            if (!(dist < range && (dist < bestDist || (dist == bestDist && entry.OriginalIndex < bestOrigIdx)))) return;
            Damageable item = entry.Item;
            if (IsDestroyed(item)
                || (!ReferenceEquals(ignore, null) && ignore.Invoke(item))
                || (!ReferenceEquals(condition, null) && !condition.Invoke(item))) return;
            best = item;
            bestDist = dist;
            bestOrigIdx = entry.OriginalIndex;
        }
    }

    private static bool IsDestroyed(Damageable item)
    {
        if (ReferenceEquals(item, null)) return true;
#if IL2CPP || MONO
        if (item.m_CachedPtr != IntPtr.Zero) return false;
#endif
        return item == null;
    }
}

internal static class PatchPerformance_SpatialTargeting
{
    private static int ReadListVersion<T>(Il2CppSystem.Collections.Generic.List<T> list)
    {
#if MONO
        return MonoListVersion<T>.Read(list);
#else
        return list._version;
#endif
    }

    private static int _activePassDepth;
    private static bool _usedChannel;
    private static bool _logged;
    internal static readonly Channel<Damageable> PriorityTargetChannel = new(true);
    internal static readonly Channel<Damageable> LowPriorityTargetChannel = new(true);
    internal static readonly Channel<Droppable> DroppableChannel = new(false);

    private static bool Active => _activePassDepth > 0 && ModConfig.Enabled?.Value == true;

    [HarmonyPatch(typeof(HagletBehaviourTime), nameof(HagletBehaviourTime.Update))]
    internal static class UpdatePass
    {
        [HarmonyPrefix]
        internal static void Prefix(out bool __state)
        {
            // State pairs this invocation with its Finalizer.
            _activePassDepth++;
            __state = true;
        }

        [HarmonyFinalizer]
        internal static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state && --_activePassDepth == 0 && _usedChannel)
            {
                _usedChannel = false;
                // Positions can change without a list mutation. Keep the buffers, clear the snapshot.
                PriorityTargetChannel.EndPass();
                LowPriorityTargetChannel.EndPass();
                DroppableChannel.EndPass();
            }
            return __exception;
        }
    }

    internal readonly struct ListState
    {
#if MONO
        internal readonly object ListRef;
#else
        internal readonly IntPtr Pointer;
#endif
        internal readonly int Version;
        internal readonly int Count;

#if MONO
        internal ListState(object listRef, int version, int count) =>
            (ListRef, Version, Count) = (listRef, version, count);
#else
        internal ListState(IntPtr pointer, int version, int count) =>
            (Pointer, Version, Count) = (pointer, version, count);
#endif
    }

    internal sealed class Channel<T> where T : Component
    {
        internal const int MinIndexedCount = 16;
        internal const int WarmupQueriesBeforeBuild = 1;
        internal const int MaxMidPassRebuilds = 2;

        internal readonly Spatial1DIndex.Sorted<T> Index = new();
        internal readonly List<Spatial1DIndex.Entry<T>> Overlay = new();
        private readonly bool _trackMutations;
#if MONO
        private readonly HashSet<object> _baseObjects = new(MonoRefEqualityComparer<object>.Instance);
        private object _ownerRef, _listRef;
#else
        private readonly HashSet<IntPtr> _basePointers = new();
        private IntPtr _ownerPointer, _listPointer;
#endif
        private int _trackedVersion, _trackedCount, _nextOrderTag;
        private int _passQueries, _rebuilds;
        private bool _valid, _disabledForPass, _querying;

        internal Channel(bool trackMutations) => _trackMutations = trackMutations;

        private static int ListCount(Il2CppSystem.Collections.Generic.List<T> list) =>
#if IL2CPP
            list._size;
#else
            list.Count;
#endif

        private static ListState Read(Il2CppSystem.Collections.Generic.List<T> list, int count) =>
#if MONO
            new(list, ReadListVersion(list), count);
#else
            new(list.Pointer, ReadListVersion(list), count);
#endif

        private bool IsValidFor(Il2CppObjectBase owner, ListState list) =>
#if MONO
            _valid && ReferenceEquals(_ownerRef, owner) && ReferenceEquals(_listRef, list.ListRef)
#else
            _valid && _ownerPointer == owner.Pointer && _listPointer == list.Pointer
#endif
            && _trackedVersion == list.Version && _trackedCount == list.Count;

        internal bool WantsQuery()
        {
            if (_disabledForPass || _querying) return false;
            _usedChannel = true; // Warmup itself changes per-pass state.
            return _passQueries++ >= WarmupQueriesBeforeBuild;
        }

        internal bool TryOpen(Il2CppObjectBase owner, Il2CppSystem.Collections.Generic.List<T> list,
            int baseCountLimit = int.MaxValue)
        {
            if (ReferenceEquals(list, null)) return false;
            int count = ListCount(list);
            if (count < MinIndexedCount) return false;
            ListState snapshot = Read(list, count);
            if (!IsValidFor(owner, snapshot))
            {
#if MONO
                if (_listRef != null)
#else
                if (_listPointer != IntPtr.Zero)
#endif
                {
                    if (_rebuilds >= MaxMidPassRebuilds)
                    {
                        _disabledForPass = true;
                        ClearEntries();
                        return false;
                    }
                    _rebuilds++;
                }

                ClearEntries();
#if MONO
                _ownerRef = owner;
                _listRef = snapshot.ListRef;
#else
                _ownerPointer = owner.Pointer;
                _listPointer = snapshot.Pointer;
#endif
                int baseEnd = _trackMutations && baseCountLimit >= 0 && baseCountLimit < snapshot.Count
                    ? baseCountLimit : snapshot.Count;
                _querying = true;
                try
                {
                    Index.Reserve(baseEnd);
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        T item = list[i];
#if IL2CPP
                        if (!Il2CppFastRead.IsLive(item)) continue;
                        float x = Il2CppFastRead.ComponentPosition(item).x;
#else
                        if (item == null) continue;
                        float x = item.transform.position.x;
#endif
                        if (i < baseEnd)
                        {
                            // Include even skipped NaN entries to distinguish base removals from overlay removals.
#if MONO
                            if (_trackMutations) _baseObjects.Add(item);
#else
                            if (_trackMutations) _basePointers.Add(item.Pointer);
#endif
                            if (!float.IsNaN(x)) Index.Add(new(x, i, item));
                        }
                        else if (!float.IsNaN(x)) Overlay.Add(new(x, i, item));
                    }
                    var after = Read(list, ListCount(list));
#if MONO
                    if (!ReferenceEquals(after.ListRef, snapshot.ListRef)
#else
                    if (after.Pointer != snapshot.Pointer
#endif
                        || after.Version != snapshot.Version || after.Count != snapshot.Count)
                    {
                        ClearEntries();
                        return false;
                    }
                    Index.Sort();
                }
                finally { _querying = false; }
                _trackedVersion = snapshot.Version;
                _trackedCount = _nextOrderTag = snapshot.Count;
                _valid = true;
            }
            _querying = true;
            return true;
        }

        internal bool HasIndex => _valid;
        internal int Version => _trackedVersion;
        internal bool IsCurrent(int version) => _valid && _trackedVersion == version;
        internal void Close() => _querying = false;

        internal ListState BeforeMutation(Il2CppObjectBase owner, Il2CppSystem.Collections.Generic.List<T> list)
        {
            if (!_valid || ReferenceEquals(list, null)) return default;
            ListState state = Read(list, ListCount(list));
            return IsValidFor(owner, state) ? state : default;
        }

        internal void AfterMutation(Il2CppObjectBase owner, Il2CppSystem.Collections.Generic.List<T> list,
            T obj, ListState before, bool add)
        {
            // Compare the active index to PRE-mutation metadata, then validate the native delta.
            if (!IsValidFor(owner, before)) return;
#if MONO
            if (!ReferenceEquals(list, before.ListRef))
#else
            if (ReferenceEquals(list, null) || list.Pointer != before.Pointer)
#endif
            {
                Invalidate();
                return;
            }

            int version = ReadListVersion(list), count = ListCount(list);
            if (!add && version == before.Version && count == before.Count) return;
            if (version != unchecked(before.Version + 1) || count != before.Count + (add ? 1 : -1))
            {
                Invalidate();
                return;
            }

            if (add)
            {
                int order = _nextOrderTag++;
#if IL2CPP
                if (Il2CppFastRead.IsLive(obj))
#else
                if (obj != null)
#endif
                {
#if IL2CPP
                    float x = Il2CppFastRead.ComponentPosition(obj).x;
#else
                    float x = obj.transform.position.x;
#endif
                    if (!float.IsNaN(x)) Overlay.Add(new(x, order, obj));
                }
            }
            else
            {
#if IL2CPP
                if (!Il2CppFastRead.IsLive(obj) || _basePointers.Contains(obj.Pointer))
#elif MONO
                if (obj == null || _baseObjects.Contains(obj))
#else
                if (obj == null || _basePointers.Contains(obj.Pointer))
#endif
                {
                    Invalidate();
                    return;
                }

                int i = 0;
#if MONO
                while (i < Overlay.Count && !ReferenceEquals(Overlay[i].Item, obj)) i++;
#else
                IntPtr pointer = obj.Pointer;
                while (i < Overlay.Count && Overlay[i].Item.Pointer != pointer) i++;
#endif
                if (i == Overlay.Count)
                {
                    Invalidate();
                    return;
                }
                Overlay.RemoveAt(i);
            }

            _trackedVersion = version;
            _trackedCount = count;
        }

        internal void Invalidate() => _valid = false;

        private void ClearEntries()
        {
            Invalidate();
            Index.Clear();
            Overlay.Clear();
#if MONO
            _baseObjects.Clear();
#else
            _basePointers.Clear();
#endif
        }

        internal void EndPass()
        {
            ClearEntries();
#if MONO
            _ownerRef = _listRef = null;
#else
            _ownerPointer = _listPointer = IntPtr.Zero;
#endif
            _trackedVersion = _trackedCount = _nextOrderTag = _passQueries = _rebuilds = 0;
            _disabledForPass = _querying = false;
        }
    }

    [HarmonyPatch(typeof(TargetCacher), nameof(TargetCacher.GetClosestPriorityTargetWithinRange))]
    internal static class PriorityQueryPreInject
    {
        private static int _baseCountBeforeInject = int.MaxValue;
        private static int _versionBeforeInject;
#if MONO
        private static object _preInjectListRef;
#else
        private static IntPtr _preInjectListPointer;
#endif

        private static int DamageableListCount(Il2CppSystem.Collections.Generic.List<Damageable> list) =>
#if IL2CPP
            list._size;
#else
            list.Count;
#endif

        internal static int ConsumeBaseCountLimit(Il2CppSystem.Collections.Generic.List<Damageable> list)
        {
            int limit = int.MaxValue;
#if MONO
            if (list is not null && ReferenceEquals(_preInjectListRef, list))
#else
            if (!ReferenceEquals(list, null) && _preInjectListPointer == list.Pointer)
#endif
            {
                int added = DamageableListCount(list) - _baseCountBeforeInject;
                if (added > 0 && ReadListVersion(list) == unchecked(_versionBeforeInject + added))
                    limit = _baseCountBeforeInject;
            }
            Reset();
            return limit;
        }

        private static void Reset()
        {
            _baseCountBeforeInject = int.MaxValue;
            _versionBeforeInject = 0;
#if MONO
            _preInjectListRef = null;
#else
            _preInjectListPointer = IntPtr.Zero;
#endif
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        internal static void Prefix(TargetCacher __instance)
        {
            Reset();
            if (!Active || PriorityTargetChannel.HasIndex || ReferenceEquals(__instance, null)) return;
            try
            {
                var list = __instance._trollPriorityTargets;
                if (!ReferenceEquals(list, null))
                {
                    _baseCountBeforeInject = DamageableListCount(list);
                    _versionBeforeInject = ReadListVersion(list);
#if MONO
                    _preInjectListRef = list;
#else
                    _preInjectListPointer = list.Pointer;
#endif
                }
            }
            catch { /* Ignore pre-injection capture errors and let normal path decide. */ }
        }

        [HarmonyFinalizer]
        internal static Exception Finalizer(Exception __exception)
        {
            Reset();
            return __exception;
        }
    }

    [HarmonyPatch(typeof(TargetCacher), nameof(TargetCacher.GetClosestPriorityTargetWithinRange))]
    internal static class PriorityQuery
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Low)]
        internal static bool Prefix(TargetCacher __instance, float pos, float range,
            TargetCacher.SearchConditionDelegate conditionDelegate, TargetCacher.SearchConditionDelegate ignoreDelegate,
            ref Damageable __result) => FindTarget(__instance, pos, range, conditionDelegate, ignoreDelegate, false, ref __result);
    }

    [HarmonyPatch(typeof(TargetCacher), nameof(TargetCacher.GetClosestLowPriorityTargetWithinRange))]
    internal static class LowPriorityQuery
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Low)]
        internal static bool Prefix(TargetCacher __instance, float pos, float range,
            TargetCacher.SearchConditionDelegate conditionDelegate, ref Damageable __result) =>
            FindTarget(__instance, pos, range, conditionDelegate, null, true, ref __result);
    }

    private static bool FindTarget(TargetCacher cache, float pos, float range,
        TargetCacher.SearchConditionDelegate condition, TargetCacher.SearchConditionDelegate ignore,
        bool low, ref Damageable result)
    {
        if (!Active) return true;
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Spatial);
#endif
        var channel = low ? LowPriorityTargetChannel : PriorityTargetChannel;
        try
        {
            var list = !ReferenceEquals(cache, null) ? TargetList(cache, low) : null;
            int baseCountLimit = low ? int.MaxValue : PriorityQueryPreInject.ConsumeBaseCountLimit(list);
            if (range <= 0f || float.IsNaN(pos) || float.IsNaN(range))
            {
                result = null;
                return false;
            }
            if (!channel.WantsQuery() || !channel.TryOpen(cache, list, baseCountLimit)) return true;
            try
            {
                int version = channel.Version;
                var best = Spatial1DIndex.Closest(channel.Index, channel.Overlay, pos, range, condition, ignore);
                // A callback may have changed the overlay or invalidated this snapshot.
                if (!channel.IsCurrent(version)) return true;
                result = best;
                return false;
            }
            finally { channel.Close(); }
        }
        catch (Exception e) { return Fallback(channel, e); }
    }

    private static Il2CppSystem.Collections.Generic.List<Damageable> TargetList(TargetCacher cache, bool low) =>
        low ? cache._trollLowPriorityTargets : cache._trollPriorityTargets;

    private static bool BeforeMutation(TargetCacher cache, bool low, out ListState state)
    {
        var channel = low ? LowPriorityTargetChannel : PriorityTargetChannel;
        state = default;
        try
        {
            if (Active && channel.HasIndex) state = channel.BeforeMutation(cache, TargetList(cache, low));
            return true;
        }
        catch (Exception e) { return Fallback(channel, e); }
    }

    private static void AfterMutation(TargetCacher cache, Damageable obj, ListState state, bool low, bool add)
    {
        var channel = low ? LowPriorityTargetChannel : PriorityTargetChannel;
        try
        {
#if MONO
            if (state.ListRef != null && Active)
#else
            if (state.Pointer != IntPtr.Zero && Active)
#endif
                channel.AfterMutation(cache, TargetList(cache, low), obj, state, add);
        }
        catch (Exception e) { Fallback(channel, e); }
    }

    [HarmonyPatch(typeof(TargetCacher), nameof(TargetCacher.RegisterPriorityTarget))]
    internal static class RegisterPriority
    {
        [HarmonyPrefix]
        internal static bool Prefix(TargetCacher __instance, out ListState __state) =>
            BeforeMutation(__instance, false, out __state);

        [HarmonyPostfix]
        internal static void Postfix(TargetCacher __instance, Damageable obj, ListState __state) =>
            AfterMutation(__instance, obj, __state, false, true);
    }

    [HarmonyPatch(typeof(TargetCacher), nameof(TargetCacher.DeregisterPriorityTarget))]
    internal static class DeregisterPriority
    {
        [HarmonyPrefix]
        internal static bool Prefix(TargetCacher __instance, out ListState __state) =>
            BeforeMutation(__instance, false, out __state);

        [HarmonyPostfix]
        internal static void Postfix(TargetCacher __instance, Damageable obj, ListState __state) =>
            AfterMutation(__instance, obj, __state, false, false);
    }

    [HarmonyPatch(typeof(TargetCacher), nameof(TargetCacher.RegisterLowPriorityTarget))]
    internal static class RegisterLowPriority
    {
        [HarmonyPrefix]
        internal static bool Prefix(TargetCacher __instance, out ListState __state) =>
            BeforeMutation(__instance, true, out __state);

        [HarmonyPostfix]
        internal static void Postfix(TargetCacher __instance, Damageable obj, ListState __state) =>
            AfterMutation(__instance, obj, __state, true, true);
    }

    [HarmonyPatch(typeof(TargetCacher), nameof(TargetCacher.DeregisterLowPriorityTarget))]
    internal static class DeregisterLowPriority
    {
        [HarmonyPrefix]
        internal static bool Prefix(TargetCacher __instance, out ListState __state) =>
            BeforeMutation(__instance, true, out __state);

        [HarmonyPostfix]
        internal static void Postfix(TargetCacher __instance, Damageable obj, ListState __state) =>
            AfterMutation(__instance, obj, __state, true, false);
    }

    [HarmonyPatch(typeof(Troll), "ShouldGrabLoot")]
    internal static class LootQuery
    {
        [HarmonyPrefix]
        internal static bool Prefix(Troll __instance, ref bool __result)
        {
            if (!Active) return true;
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Spatial);
#endif
            var channel = DroppableChannel;
            try
            {
                var behaviour = __instance._behaviour;
#if IL2CPP
                var managers = Il2CppFastRead.ManagersInst();
                if (ReferenceEquals(behaviour, null) || !Il2CppFastRead.IsLive(managers)) return true;
#else
                var managers = Managers.Inst;
                if (behaviour == null || managers == null) return true;
#endif
                var registrar = managers.dropManager;
                var buffer = Troll.sharedTargetToolBuffer;
#if IL2CPP
                if (!Il2CppFastRead.IsLive(registrar) || ReferenceEquals(buffer, null)) return true;
#else
                if (registrar == null || buffer == null) return true;
#endif
                if (behaviour.arg0 == Troll.Birthing)
                {
                    __result = false;
                    return false;
                }

                if (!TryFindLoot(__instance, registrar, __instance.lootRange, buffer.Length, SearchCondition, out var best))
                    return true;
                if (LootIsLive(best))
                {
                    __instance._targetLoot = best;
                    __result = true;
                }
                else __result = false;
                return false;
            }
            catch (Exception e) { return Fallback(channel, e); }
        }

        private static readonly Func<Troll, Droppable, bool> SearchCondition =
            static (troll, item) => troll.DroppableSearchCondition(item);
    }

#if !ANDROID && (KTC_GAME_248 || KTC_GAME_250)
    [HarmonyPatch(typeof(Lurker), "ShouldGrabLoot")]
    internal static class LurkerLootQuery
    {
        [HarmonyPrefix]
        internal static bool Prefix(Lurker __instance, ref bool __result)
        {
            if (!Active) return true;
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Spatial);
#endif
            try
            {
                var behaviour = __instance._behaviour;
                if (ReferenceEquals(behaviour, null)) return true;
#if IL2CPP
                var haglet = behaviour.TryCast<Coatsink.Common.Haglet>();
                if (ReferenceEquals(haglet, null)) return true;
                int state = haglet.latestGoto;
#else
                int state = behaviour.latestGoto;
#endif
                if (state == 32 || state == 2048 || state == 4096 || __instance.isInTree)
                {
                    __result = false;
                    return false;
                }

#if IL2CPP
                var managers = Il2CppFastRead.ManagersInst();
                if (!Il2CppFastRead.IsLive(managers)) return true;
#else
                var managers = Managers.Inst;
                if (managers == null) return true;
#endif
                var registrar = managers.dropManager;
                var buffer = Lurker.sharedTargetToolBuffer;
#if IL2CPP
                if (!Il2CppFastRead.IsLive(registrar) || ReferenceEquals(buffer, null)) return true;
#else
                if (registrar == null || buffer == null) return true;
#endif
                if (!TryFindLoot(__instance, registrar, __instance.lootRange, buffer.Length, SearchCondition, out var best))
                    return true;
                if (LootIsLive(best))
                {
                    __instance._targetLoot = best;
                    __result = true;
                }
                else __result = false;
                return false;
            }
            catch (Exception e) { return Fallback(DroppableChannel, e); }
        }

        private static readonly Func<Lurker, Droppable, bool> SearchCondition =
            static (lurker, item) => lurker.DroppableSearchCondition(item);
    }
#endif

    private static bool LootIsLive(Droppable item) =>
#if IL2CPP
        Il2CppFastRead.IsLive(item);
#else
        item != null;
#endif

    private static bool TryFindLoot<T>(T enemy, DroppableRegistrar registrar, float range, int bufferLength,
        Func<T, Droppable, bool> searchCondition, out Droppable best) where T : Component
    {
        best = null;
#if IL2CPP
        float pos = Il2CppFastRead.ComponentPosition(enemy).x;
#else
        float pos = enemy.transform.position.x;
#endif
        if (float.IsNaN(pos) || float.IsNaN(range) || range < 0f) return true;

        float eps = MathF.Max(1e-4f, MathF.Abs(pos) * 1e-5f);
        float left = pos - range, right = pos + range;
        float min = left - eps, max = right + eps;
        // An infinite origin can produce NaN endpoints. Let native handle such a window.
        if (float.IsNaN(min) || float.IsNaN(max)) return false;
        // For an unusually large range, rounding can erase the padding and omit a boundary hit.
        if ((float.IsFinite(min) && min == left) || (float.IsFinite(max) && max == right)) return false;

        var channel = DroppableChannel;
        if (!channel.WantsQuery() || !channel.TryOpen(registrar, registrar._droppedItemList)) return false;
        try
        {
            int lo = channel.Index.Bound(min), hi = channel.Index.Bound(max, upper: true);
            // Native collects into a bounded buffer before checking pickup eligibility.
            if (hi - lo > bufferLength) return false;

            int bestOrigIdx = int.MaxValue;
#if IL2CPP
            IntPtr enemyGameObject = IntPtr.Zero;
#else
            GameObject enemyGameObject = null;
#endif
            bool readGameObject = false;
            for (int i = lo; i < hi; i++)
            {
                var entry = channel.Index[i];
                if (entry.OriginalIndex >= bestOrigIdx || !(MathF.Abs(entry.X - pos) <= range)) continue;
                Droppable item = entry.Item;
                if (!LootIsLive(item) || item._fake || !item.CanBePickedUpByEnemy()) continue;
                var claimer = item.enemyClaimer;
#if IL2CPP
                if (Il2CppFastRead.IsLive(claimer))
                {
                    if (!readGameObject)
                    {
                        enemyGameObject = Il2CppFastRead.ComponentGameObjectPtr(enemy);
                        readGameObject = true;
                    }
                    IntPtr claimerPtr = claimer.m_CachedPtr;
                    if (claimerPtr != IntPtr.Zero && enemyGameObject != IntPtr.Zero
                        ? claimerPtr != enemyGameObject : claimer != enemy.gameObject) continue;
                }
#else
                if (claimer != null)
                {
                    if (!readGameObject)
                    {
                        enemyGameObject = enemy.gameObject;
                        readGameObject = true;
                    }
                    if (claimer != enemyGameObject) continue;
                }
#endif
                if (!searchCondition(enemy, item)) continue;
                best = item;
                bestOrigIdx = entry.OriginalIndex;
            }
            return true;
        }
        finally { channel.Close(); }
    }

    private static bool Fallback<T>(Channel<T> channel, Exception exception) where T : Component
    {
        channel.Invalidate();
        if (!_logged)
        {
            _logged = true;
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[SpatialTargeting] Falling back to native: " + exception); }
            catch { /* Logging must not prevent native fallback. */ }
        }
        return true;
    }
}

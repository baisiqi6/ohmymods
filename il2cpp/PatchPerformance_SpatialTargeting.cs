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

        private static readonly IComparer<Entry<T>> Order = Comparer<Entry<T>>.Create((a, b) =>
        {
            int byX = a.X.CompareTo(b.X);
            return byX != 0 ? byX : a.OriginalIndex.CompareTo(b.OriginalIndex);
        });

        internal void Reserve(int count)
        {
            if (_entries.Length < count)
                Array.Resize(ref _entries, Math.Max(count, _entries.Length * 2));
        }

        internal void Add(Entry<T> entry) => _entries[Count++] = entry;
        internal void Sort() => Array.Sort(_entries, 0, Count, Order);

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
#if IL2CPP
        if (item.m_CachedPtr != IntPtr.Zero) return false;
#endif
        return item == null;
    }
}

internal static class PatchPerformance_SpatialTargeting
{
    private static int _activePassDepth;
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
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Spatial);
#endif
            // State pairs this invocation with its Finalizer.
            _activePassDepth++;
            __state = true;
        }

        [HarmonyFinalizer]
        internal static Exception Finalizer(Exception __exception, bool __state)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Spatial);
#endif
            if (__state && --_activePassDepth == 0)
            {
                PriorityTargetChannel.EndPass();
                LowPriorityTargetChannel.EndPass();
                DroppableChannel.EndPass();
            }
            return __exception;
        }
    }

    internal readonly struct ListState
    {
        internal readonly IntPtr Pointer;
        internal readonly int Version;
        internal readonly int Count;

        internal ListState(IntPtr pointer, int version, int count) =>
            (Pointer, Version, Count) = (pointer, version, count);
    }

    internal sealed class Channel<T> where T : Component
    {
        internal const int MinIndexedCount = 16;
        internal const int WarmupQueriesBeforeBuild = 1;
        internal const int MaxMidPassRebuilds = 2;

        internal readonly Spatial1DIndex.Sorted<T> Index = new();
        internal readonly List<Spatial1DIndex.Entry<T>> Overlay = new();
        private readonly HashSet<IntPtr> _basePointers = new();
        private readonly bool _trackMutations;
        private IntPtr _ownerPointer, _listPointer;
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

        private static ListState Read(Il2CppSystem.Collections.Generic.List<T> list) =>
            new(list.Pointer, list._version, ListCount(list));

        private bool IsValidFor(Il2CppObjectBase owner, ListState list) =>
            _valid && _ownerPointer == owner.Pointer && _listPointer == list.Pointer
            && _trackedVersion == list.Version && _trackedCount == list.Count;

        internal bool WantsQuery() =>
            !_disabledForPass && !_querying && _passQueries++ >= WarmupQueriesBeforeBuild;

        internal bool TryOpen(Il2CppObjectBase owner, Il2CppSystem.Collections.Generic.List<T> list,
            int baseCountLimit = int.MaxValue)
        {
            if (ReferenceEquals(list, null)) return false;
            int count = ListCount(list);
            if (count < MinIndexedCount) return false;
            ListState snapshot = new(list.Pointer, list._version, count);
            if (!IsValidFor(owner, snapshot))
            {
                if (_listPointer != IntPtr.Zero)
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
                _ownerPointer = owner.Pointer;
                _listPointer = snapshot.Pointer;
                int baseEnd = _trackMutations && baseCountLimit >= 0 && baseCountLimit < snapshot.Count
                    ? baseCountLimit : snapshot.Count;
#if IL2CPP
                // For reference types the interop array indexer dereferences the
                // slot and wraps the object. Unlike List<T>.get_Item, it doesn't invoke IL2CPP.
                var items = list._items;
                if (ReferenceEquals(items, null) || items.Length < snapshot.Count) return false;
#endif
                _querying = true;
                try
                {
                    Index.Reserve(baseEnd);
                    for (int i = 0; i < snapshot.Count; i++)
                    {
#if IL2CPP
                        T item = items[i];
                        if (!Il2CppFastRead.IsLive(item)) continue;
                        float x = Il2CppFastRead.ComponentPosition(item).x;
#else
                        T item = list[i];
                        if (item == null) continue;
                        float x = item.transform.position.x;
#endif
                        if (i < baseEnd)
                        {
                            // Include even skipped NaN entries to distinguish base removals from overlay removals.
                            if (_trackMutations) _basePointers.Add(item.Pointer);
                            if (!float.IsNaN(x)) Index.Add(new(x, i, item));
                        }
                        else if (!float.IsNaN(x)) Overlay.Add(new(x, i, item));
                    }
                    var after = Read(list);
                    if (after.Pointer != snapshot.Pointer || after.Version != snapshot.Version || after.Count != snapshot.Count)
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
            ListState state = Read(list);
            return IsValidFor(owner, state) ? state : default;
        }

        internal void AfterMutation(Il2CppObjectBase owner, Il2CppSystem.Collections.Generic.List<T> list,
            T obj, ListState before, bool add)
        {
            // Compare the active index to PRE-mutation metadata, then validate the native delta.
            if (!IsValidFor(owner, before)) return;
            if (ReferenceEquals(list, null) || list.Pointer != before.Pointer)
            {
                Invalidate();
                return;
            }

            int version = list._version, count = ListCount(list);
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
#else
                if (obj == null || _basePointers.Contains(obj.Pointer))
#endif
                {
                    Invalidate();
                    return;
                }

                IntPtr pointer = obj.Pointer;
                int i = 0;
                while (i < Overlay.Count && Overlay[i].Item.Pointer != pointer) i++;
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
            _basePointers.Clear();
        }

        internal void EndPass()
        {
            ClearEntries();
            _ownerPointer = _listPointer = IntPtr.Zero;
            _trackedVersion = _trackedCount = _nextOrderTag = _passQueries = _rebuilds = 0;
            _disabledForPass = _querying = false;
        }
    }

    [HarmonyPatch(typeof(TargetCacher), nameof(TargetCacher.GetClosestPriorityTargetWithinRange))]
    internal static class PriorityQueryPreInject
    {
        private static int _baseCountBeforeInject = int.MaxValue;
        private static int _versionBeforeInject;
        private static IntPtr _preInjectListPointer;

        private static int DamageableListCount(Il2CppSystem.Collections.Generic.List<Damageable> list) =>
#if IL2CPP
            list._size;
#else
            list.Count;
#endif

        internal static int ConsumeBaseCountLimit(Il2CppSystem.Collections.Generic.List<Damageable> list)
        {
            int limit = int.MaxValue;
            if (!ReferenceEquals(list, null) && _preInjectListPointer == list.Pointer)
            {
                int added = DamageableListCount(list) - _baseCountBeforeInject;
                if (added > 0 && list._version == unchecked(_versionBeforeInject + added))
                    limit = _baseCountBeforeInject;
            }
            _baseCountBeforeInject = int.MaxValue;
            _versionBeforeInject = 0;
            _preInjectListPointer = IntPtr.Zero;
            return limit;
        }

        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        internal static void Prefix(TargetCacher __instance)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Spatial);
#endif
            _baseCountBeforeInject = int.MaxValue;
            _versionBeforeInject = 0;
            _preInjectListPointer = IntPtr.Zero;
            if (!Active || PriorityTargetChannel.HasIndex || ReferenceEquals(__instance, null)) return;
            try
            {
                var list = __instance._trollPriorityTargets;
                if (!ReferenceEquals(list, null))
                {
                    _baseCountBeforeInject = DamageableListCount(list);
                    _versionBeforeInject = list._version;
                    _preInjectListPointer = list.Pointer;
                }
            }
            catch { /* Ignore pre-injection capture errors and let normal path decide. */ }
        }

        [HarmonyFinalizer]
        internal static Exception Finalizer(Exception __exception)
        {
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Spatial);
#endif
            _baseCountBeforeInject = int.MaxValue;
            _versionBeforeInject = 0;
            _preInjectListPointer = IntPtr.Zero;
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
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Spatial);
#endif
        var channel = low ? LowPriorityTargetChannel : PriorityTargetChannel;
        try
        {
            var list = Active && !ReferenceEquals(cache, null) ? TargetList(cache, low) : null;
            int baseCountLimit = low ? int.MaxValue : PriorityQueryPreInject.ConsumeBaseCountLimit(list);
            if (!Active) return true;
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
            if (state.Pointer != IntPtr.Zero && Active)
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
#if !ANDROID && BIE
            using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Spatial);
#endif
            var channel = DroppableChannel;
            try
            {
                if (!Active) return true;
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

#if IL2CPP
                float pos = Il2CppFastRead.ComponentPosition(__instance).x, range = __instance.lootRange;
#else
                float pos = __instance.transform.position.x, range = __instance.lootRange;
#endif
                if (float.IsNaN(pos) || float.IsNaN(range) || range < 0f)
                {
                    __result = false;
                    return false;
                }

                float eps = MathF.Max(1e-4f, MathF.Abs(pos) * 1e-5f);
                float left = pos - range, right = pos + range;
                float min = left - eps, max = right + eps;
                // An infinite origin can produce NaN endpoints. Let native handle such a window.
                if (float.IsNaN(min) || float.IsNaN(max)) return true;
                // For an unusually large range, rounding can erase the padding and omit a boundary hit.
                if ((float.IsFinite(min) && min == left) || (float.IsFinite(max) && max == right)) return true;
                if (!channel.WantsQuery() || !channel.TryOpen(registrar, registrar._droppedItemList)) return true;
                try
                {
                    int lo = channel.Index.Bound(min), hi = channel.Index.Bound(max, upper: true);
                    if (hi - lo > buffer.Length) return true;

                    Droppable best = null;
                    int bestOrigIdx = int.MaxValue;
#if IL2CPP
                    IntPtr trollGameObject = IntPtr.Zero;
#else
                    GameObject trollGameObject = null;
#endif
                    bool readGameObject = false;
                    for (int i = lo; i < hi; i++)
                    {
                        var entry = channel.Index[i];
                        if (entry.OriginalIndex >= bestOrigIdx || !(MathF.Abs(entry.X - pos) <= range)) continue;
                        Droppable item = entry.Item;
#if IL2CPP
                        if (!Il2CppFastRead.IsLive(item) || item._fake || !item.CanBePickedUpByEnemy()) continue;
                        var claimer = item.enemyClaimer;
                        if (Il2CppFastRead.IsLive(claimer))
                        {
                            if (!readGameObject)
                            {
                                trollGameObject = Il2CppFastRead.ComponentGameObjectPtr(__instance);
                                readGameObject = true;
                            }
                            IntPtr claimerPtr = claimer.m_CachedPtr;
                            if (claimerPtr != IntPtr.Zero && trollGameObject != IntPtr.Zero
                                ? claimerPtr != trollGameObject : claimer != __instance.gameObject) continue;
                        }
#else
                        if (item == null || item._fake || !item.CanBePickedUpByEnemy()) continue;
                        var claimer = item.enemyClaimer;
                        if (claimer != null)
                        {
                            if (!readGameObject)
                            {
                                trollGameObject = __instance.gameObject;
                                readGameObject = true;
                            }
                            if (claimer != trollGameObject) continue;
                        }
#endif

                        if (!__instance.DroppableSearchCondition(item)) continue;
                        best = item;
                        bestOrigIdx = entry.OriginalIndex;
                    }

#if IL2CPP
                    if (Il2CppFastRead.IsLive(best))
#else
                    if (best != null)
#endif
                    {
                        __instance._targetLoot = best;
                        __result = true;
                    }
                    else __result = false;
                    return false;
                }
                finally { channel.Close(); }
            }
            catch (Exception e) { return Fallback(channel, e); }
        }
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

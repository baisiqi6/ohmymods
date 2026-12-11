using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

// Only purchased, enabled heroes are excluded. IsHero cannot be used here: native tower
// assignment itself temporarily disables the visual/combat hero eligibility.
internal static class HeroArcherTowerPolicy
{
    private const int MaxTrackedReleases = 8;
    private const int MaxAttempts = 3;
    private sealed class Release
    {
        internal Archer Owner;
        internal IntPtr Actor, Root, Slot;
#if IL2CPP
        internal IntPtr Knight;
#endif
        internal int Attempts;
        internal float RetryAt;
        internal bool Busy;
    }
    private static readonly Dictionary<int, Release> Releases = new();
    private static readonly List<int> Expired = new(MaxTrackedReleases);
    private static bool _failureLogged;

    internal static bool IsProtected(Archer archer)
    {
        try
        {
#if IL2CPP
            return HeroArcherRuntime.Enabled && Il2CppFastRead.IsLive(archer) && HeroRecruitment.IsPurchased(archer);
#else
            return HeroArcherRuntime.Enabled && archer != null && HeroRecruitment.IsPurchased(archer);
#endif
        }
        catch { return false; }
    }

    internal static bool AllowJob(Archer archer, GameObject job)
    {
        try
        {
            if (job != null && archer != null && HeavyShieldIdentity.IsKnownCareerRoot(archer.gameObject)) return false;
            if (!IsProtected(archer) || job == null) return true;
            // A knight follower is ineligible for the player's banner and can inherit the
            // knight's boat target. Reject that job before either native system owns the archer.
            return job.GetComponent<Knight>() == null && job.GetComponent<GuardSlot>() == null;
        }
        catch { return true; } // Unknown jobs remain the native caller's responsibility.
    }

    internal static bool AllowSlot(Archer archer, GuardSlot slot)
    {
        try { return slot == null || archer == null || (!HeavyShieldIdentity.IsKnownCareerRoot(archer.gameObject) && !IsProtected(archer)); }
        catch { return true; }
    }

    // Called at the beginning of the existing Archer observation bridge. No scene search,
    // field clearing, teleport or global distribution suppression. Native ExitGuardSlot owns
    // renderer, collision, movement, scanner, slot and wallet restoration.
    internal static void Observe(Archer archer)
    {
        try
        {
            bool hasReleases = Releases.Count != 0;
            if (hasReleases && !HeroArcherRuntime.Enabled) { Releases.Clear(); return; }
            if (ReferenceEquals(archer, null)) return;
            bool purchased = HeroRecruitment.IsPurchased(archer);
            if (!hasReleases && !purchased) return;
            if (!purchased)
            {
                // Only a previously released actor can own a retry receipt.
                foreach (var pair in Releases)
                {
                    if (pair.Value.Actor != archer.Pointer) continue;
                    Releases.Remove(pair.Key);
                    break;
                }
                return;
            }
            if (!HeroArcherRuntime.Enabled) return;
#if IL2CPP
            int id = Il2CppFastRead.ComponentGameObjectInstanceId(archer);
            if (id == 0) return;
            GuardSlot slot = archer._guardSlot;
            bool slotLive = Il2CppFastRead.IsLive(slot);
            bool towerAssigned = slotLive || Il2CppFastRead.ArcherInGuardSlot(archer);
            // Old saves (or native setup before a paid binding becomes known) can still
            // carry a knight link. Repair it once through the archer's native unlink path.
            Knight knight = towerAssigned ? null : archer._knight;
            if (!towerAssigned && ReferenceEquals(knight, null)) { Releases.Remove(id); return; }
            if (!ReferenceEquals(knight, null))
            {
                var embarkee = archer._embarkee;
                if (Il2CppFastRead.IsLive(embarkee) && Il2CppFastRead.EmbarkeeIsEmbarked(embarkee)) return;
            }
            IntPtr knightKey = ReferenceEquals(knight, null) ? IntPtr.Zero : knight.Pointer;
            var occupant = slotLive ? slot.archer : null;
            if (Il2CppFastRead.IsLive(occupant) && occupant.Pointer != archer.Pointer) return;
            IntPtr slotKey = slotLive ? slot.Pointer : IntPtr.Zero;
            IntPtr rootPointer = Il2CppFastRead.ComponentGameObjectObjectPtr(archer);
            if (rootPointer == IntPtr.Zero) return;
#else
            var root = archer.gameObject;
            if (root == null) return;
            int id = root.GetInstanceID();
            if (id == 0) return;
            GuardSlot slot = archer._guardSlot;
            if (slot == null && !archer.inGuardSlot) { Releases.Remove(id); return; }
            // A stale actor-side pointer is not authority to evict somebody else's occupant.
            if (slot != null && slot.archer != null && slot.archer.Pointer != archer.Pointer) return;
            IntPtr slotKey = slot != null ? slot.Pointer : IntPtr.Zero;
            IntPtr rootPointer = root.Pointer;
#endif
            if (!Releases.TryGetValue(id, out var release)
                || release.Actor != archer.Pointer || release.Root != rootPointer || release.Slot != slotKey
#if IL2CPP
                || release.Knight != knightKey
#endif
                )
            {
                if (Releases.Count >= MaxTrackedReleases)
                {
                    Expired.Clear();
                    foreach (var pair in Releases)
                        if (!pair.Value.Busy && !IsProtected(pair.Value.Owner)) Expired.Add(pair.Key);
                    foreach (int expired in Expired) Releases.Remove(expired);
                }
                if (!Releases.ContainsKey(id) && Releases.Count >= MaxTrackedReleases) return;
                release = new() { Owner = archer, Actor = archer.Pointer, Root = rootPointer, Slot = slotKey };
#if IL2CPP
                release.Knight = knightKey;
#endif
                Releases[id] = release;
            }
            if (release.Busy || release.Attempts >= MaxAttempts) return;
#if IL2CPP
            float now = Il2CppFastRead.UnscaledTimeNow();
#else
            float now = Time.unscaledTime;
#endif
            if (now < release.RetryAt) return;
            release.Busy = true; release.Attempts++; release.RetryAt = now + 1f;
            try
            {
#if IL2CPP
                if (!ReferenceEquals(knight, null))
                {
                    archer.RemoveFromKnight(false);
                    if (ReferenceEquals(archer._knight, null)) Releases.Remove(id);
                    return;
                }
#endif
                // ExitArcher can synchronously ask Kingdom to distribute again. The job and
                // assignment gates below exclude the hero throughout that nested operation;
                // normal archers may refill the slot, and existing cleanup suppression remains.
                archer.ExitGuardSlot();
#if IL2CPP
                if (!Il2CppFastRead.IsLive(archer._guardSlot) && !Il2CppFastRead.ArcherInGuardSlot(archer))
                {
                    var currentOccupant = Il2CppFastRead.IsLive(slot) ? slot.archer : null;
                    if (!Il2CppFastRead.IsLive(currentOccupant) || currentOccupant.Pointer != archer.Pointer) Releases.Remove(id);
                }
#else
                if (archer._guardSlot == null && !archer.inGuardSlot
                    && (slot == null || slot.archer == null || slot.archer.Pointer != archer.Pointer))
                    Releases.Remove(id);
#endif
            }
            finally { release.Busy = false; }
        }
        catch (Exception error)
        {
            if (_failureLogged) return;
            _failureLogged = true;
            try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[HeroTower] native release deferred: " + error.GetType().Name); }
            catch { }
        }
    }

    // Actual 2.4 non-getter bodies were checked before use. AssignJob contains inlined slot
    // assignment, so the standalone SetGuardSlot gate alone cannot cover normal distribution.
    [HarmonyPatch(typeof(Archer), nameof(Archer.IsAvailableForJob), new[] { typeof(GameObject) })]
    internal static class AvailabilityPatch
    {
        [HarmonyPostfix] private static void After(Archer __instance, GameObject __0, ref bool __result)
        { if (__result && !AllowJob(__instance, __0)) __result = false; }
    }

    [HarmonyPatch(typeof(Archer), nameof(Archer.AssignJob), new[] { typeof(GameObject) })]
    internal static class AssignmentPatch
    {
        // Run before prefixes that can convert a knight follower and attach its replacement.
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool Before(Archer __instance, GameObject __0) => AllowJob(__instance, __0);
    }

    [HarmonyPatch(typeof(Archer), nameof(Archer.SetGuardSlot), new[] { typeof(GuardSlot) })]
    internal static class SetSlotPatch
    {
        [HarmonyPrefix] private static bool Before(Archer __instance, GuardSlot __0) => AllowSlot(__instance, __0);
    }

    [HarmonyPatch(typeof(Archer), "EnterGuardSlot", new[] { typeof(GuardSlot) })]
    internal static class EnterSlotPatch
    {
        [HarmonyPrefix] private static bool Before(Archer __instance, GuardSlot __0) => AllowSlot(__instance, __0);
    }
}

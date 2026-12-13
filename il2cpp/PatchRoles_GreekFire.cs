using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Greek squad fire: native timed buff and RPCs, 8 seconds per 15-second cast.</summary>
internal static class PatchRoles_GreekFire
{
    private const float Duration = 8f, Cooldown = 15f, PollInterval = .25f;
    private sealed class OwnerState
    {
        internal Knight Knight;
#if IL2CPP
        internal IntPtr Pointer, EnginePointer;
#endif
        internal int Id;
        internal float NextTryAt, NextCheck;
        internal bool Casting;
    }
    private static readonly Dictionary<int, OwnerState> States = new();
#if IL2CPP
    private static readonly Dictionary<IntPtr, OwnerState> StatesByPtr = new();

    private static void RemovePointer(OwnerState state)
    {
        if (StatesByPtr.TryGetValue(state.Pointer, out var owner) && ReferenceEquals(owner, state))
            StatesByPtr.Remove(state.Pointer);
    }
#endif
    private static readonly HashSet<string> Logged = new();
    private static BuffData Original, Clone;
    private static float NextAssetTry;
    private static int EnemyLayer = -1, CastLogs;

    private static void Info(string message) => KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[GreekFire] " + message);
    private static void Once(string key, string message)
    {
        if (Logged.Add(key)) KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[GreekFire] " + message);
    }
#if IL2CPP
    private static bool Same(UnityEngine.Object a, UnityEngine.Object b) => Il2CppFastRead.IsLive(a) && Il2CppFastRead.IsLive(b) && a.Pointer == b.Pointer;
#else
    private static bool Same(UnityEngine.Object a, UnityEngine.Object b) => a != null && b != null && a.Pointer == b.Pointer;
#endif
    private static bool Live(Component c)
    {
#if IL2CPP
        return Il2CppFastRead.ComponentActiveInHierarchy(c);
#else
        return c != null && c.gameObject != null && c.gameObject.activeInHierarchy;
#endif
    }
    private static bool Enabled()
    {
#if IL2CPP
        return ModConfig.Enabled.Value && Il2CppFastRead.HasWorldAuth() && Il2CppFastRead.TimeScale() > 0;
#else
        return ModConfig.Enabled.Value && NetworkBigBoss.HasWorldAuth && Time.timeScale > 0;
#endif
    }
    private static bool Eligible(Knight k) => Enabled() && Live(k) &&
#if IL2CPP
        Il2CppFastRead.BehaviourEnabled(k) &&
#else
        k.enabled &&
#endif
        PatchRoles_KnightStyle.TryGetResolvedStyleIndex(k, out int style) && style == 3 &&
#if IL2CPP
        Il2CppFastRead.IsLive(k._character) && !Il2CppFastRead.CharacterInert(k._character) && !Il2CppFastRead.CharacterGrabbed(k._character) && !k._harmless &&
        Il2CppFastRead.IsLive(k._damageable) && !Il2CppFastRead.DamageableIsDead(k._damageable) &&
        Il2CppFastRead.IsLive(k._embarkee) && !Il2CppFastRead.EmbarkeeIsEmbarked(k._embarkee);
#else
        k._character != null && !k._character.inert && !k._character.grabbed && !k._harmless &&
        k._damageable != null && !k._damageable.isDead &&
        k._embarkee != null && !k._embarkee.IsEmbarked;
#endif
    private static bool Follower(Knight k, Archer a) => Live(a) && Same(a._knight, k) &&
#if IL2CPP
        Il2CppFastRead.IsLive(a._damageable) && !Il2CppFastRead.DamageableIsDead(a._damageable) && Il2CppFastRead.IsLive(a._character) &&
        !Il2CppFastRead.CharacterInert(a._character) && !Il2CppFastRead.CharacterGrabbed(a._character) && Il2CppFastRead.IsLive(a._embarkee) && !Il2CppFastRead.EmbarkeeIsEmbarked(a._embarkee);
#else
        a._damageable != null && !a._damageable.isDead && a._character != null &&
        !a._character.inert && !a._character.grabbed && a._embarkee != null && !a._embarkee.IsEmbarked;
#endif
    private static bool Current(OwnerState s) => States.TryGetValue(s.Id, out var current) && ReferenceEquals(current, s);
    private static bool CastingValid(OwnerState s) => Current(s) && s.Casting && Eligible(s.Knight);
    private static bool BuffReady(Buffable b) => Live(b) && b.enabled && b._owner != null &&
        b._applicableBuffs != null && b._applicableBuffs.Contains(BuffType.FireAttacks) && b._activeBuffsExpirations != null;
    // Native receivers send their RPC under HasWorldAuth even offline: require registration in both modes.
    private static bool KnightReady(Knight k) => k.parentHeaderRef != null && k._knightBuffIndex >= 0 &&
        k._knightBuffEndIndex >= 0 && BuffReady(k.Buffable);
    private static bool ArcherReady(Archer a)
    {
        if (a.parentHeaderRef == null || a._archerBuffIndex < 0 || a._archerBuffEndIndex < 0 || !BuffReady(a.Buffable)) return false;
        return PatchRoles_GreekFireAssets.Ensure(a);
    }

    private static bool Target(GameObject target, float x, float range, DamageSource source)
    {
#if IL2CPP
        if (!Il2CppFastRead.IsLive(target) || !Il2CppFastRead.ActiveInHierarchy(target) || range <= 0
#else
        if (target == null || !target.activeInHierarchy || range <= 0
#endif
            || !float.IsFinite(range) || !float.IsFinite(x) || target.transform == null
#if IL2CPP
            || !float.IsFinite(Il2CppFastRead.Position(target.transform).x)) return false;
#else
            || !float.IsFinite(target.transform.position.x)) return false;
#endif
        if (EnemyLayer < 0) EnemyLayer = LayerMask.NameToLayer("Enemies");
#if IL2CPP
        if (EnemyLayer < 0 || target.layer != EnemyLayer || MathF.Abs(Il2CppFastRead.Position(target.transform).x - x) > range) return false;
#else
        if (EnemyLayer < 0 || target.layer != EnemyLayer || Mathf.Abs(target.transform.position.x - x) > range) return false;
#endif
        var d = target.GetComponent<Damageable>();
#if IL2CPP
        return Il2CppFastRead.IsLive(d) && d.enabled && !Il2CppFastRead.DamageableIsDead(d) && !(d.invulnerable && d.ignoredWhenInvulnerable) && d.IsDamagedBy(source);
#else
        return d != null && d.enabled && !d.isDead && !(d.invulnerable && d.ignoredWhenInvulnerable) && d.IsDamagedBy(source);
#endif
    }
    private static bool HasEnemy(Knight k, Archer[] archers)
    {
        var scanner = k._enemyScanner;
#if IL2CPP
        if (scanner != null && Target(scanner.GetClosest(), Il2CppFastRead.Position(k.transform).x,
            Il2CppFastRead.MaxF(scanner.range, scanner.rangeBehind), DamageSource.Knight)) return true;
#else
        if (scanner != null && Target(scanner.GetClosest(), k.transform.position.x,
            Mathf.Max(scanner.range, scanner.rangeBehind), DamageSource.Knight)) return true;
#endif
        foreach (var a in archers)
        {
            if (!Follower(k, a) || a.ActiveArrowAttack == null) continue;
            float range = a.ActiveArrowAttack.Range;
#if IL2CPP
            if (Target(a._shootingTarget, Il2CppFastRead.Position(a.transform).x, range, DamageSource.Arrow)) return true;
#else
            if (Target(a._shootingTarget, a.transform.position.x, range, DamageSource.Arrow)) return true;
#endif
            // Cached target can be stale/dead while the same follower's native scanner buffer
            // holds another shootable enemy: bounded GetAll fallback, never only GetClosest.
            // The array is not retained past this call; Target re-measures from the Archer.
            Scanner followerScanner = a._enemyScanner;
            if (followerScanner == null) continue;
#if MONO
            int count = followerScanner.GetAll(out GameObject[] results);
#else
            int count = followerScanner.GetAll(out Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<GameObject> results);
#endif
            // Native calls can change membership or the active attack; only current
            // owned followers and their current scanner/range supply trigger evidence.
            if (!Eligible(k) || !Follower(k, a) || a._enemyScanner == null
                || a._enemyScanner.Pointer != followerScanner.Pointer
                || a.ActiveArrowAttack == null) continue;
            range = a.ActiveArrowAttack.Range;
            if (results == null || count <= 0) continue;
            int limit = Math.Min(64, Math.Min(count, results.Length));
            for (int i = 0; i < limit; i++)
#if IL2CPP
                if (Target(results[i], Il2CppFastRead.Position(a.transform).x, range, DamageSource.Arrow)) return true;
#else
                if (Target(results[i], a.transform.position.x, range, DamageSource.Arrow)) return true;
#endif
        }
        return false;
    }

    private static bool TryGetClone()
    {
        if (Clone != null) return true;
        if (Time.time < NextAssetTry) return false;
        NextAssetTry = Time.time + 5f;
        try
        {
            BuffDataStorage.Init();
            var assets = Resources.LoadAll<BuffData>("Data/BuffData");
            BuffData chosen = null;
            int candidates = 0;
            foreach (var asset in assets)
            {
                if (asset == null || asset.BuffType != BuffType.FireAttacks) continue;
                var registered = BuffDataStorage.GetBuffData(asset.ID);
                if (!Same(registered, asset)) continue;
                candidates++;
                if (chosen == null || asset.ID < chosen.ID) chosen = asset;
            }
            if (chosen == null) { Once("asset-missing", "registered FireAttacks data unavailable; retry in 5s"); return false; }
            // Keep the original RPC ID and all visual data. Never mutate the shared asset/storage.
            var clone = UnityEngine.Object.Instantiate((UnityEngine.Object)chosen).Cast<BuffData>();
            clone.EffectDuration = Duration;
            Original = chosen;
            Clone = clone;
            Info("asset=" + Original.name + " id=" + Original.ID + " originalDuration=" + Original.EffectDuration +
                " cloneDuration=" + Clone.EffectDuration + " candidates=" + candidates);
            return true;
        }
        catch (Exception e) { Once("asset-error", "asset preparation failed; retry in 5s: " + e); return false; }
    }

    // consumed is set before the native call: a partial native failure must not cause repeated RPCs.
    private static bool Apply(Buffable b, ref bool consumed)
    {
        if (!BuffReady(b)) return false;
        float end = Time.time + Duration;
        if (b._activeBuffsExpirations.TryGetValue(BuffType.FireAttacks, out float oldEnd) && oldEnd >= end)
        {
            consumed = true;
            return true;
        }
        consumed = true;
        b.ActivateBuff(Clone); // First activation receives 8s; native coroutine and end RPC own expiration.
        return b._activeBuffsExpirations.ContainsKey(BuffType.FireAttacks);
    }

    internal static void OnKnightUpdate(Knight knight)
    {
        try
        {
            OwnerState state = null;
            bool knownOwner = false;
#if IL2CPP
            if (ReferenceEquals(knight, null)) return;
            IntPtr pointer = knight.Pointer;
            knownOwner = StatesByPtr.TryGetValue(pointer, out state) &&
                state.EnginePointer != IntPtr.Zero && state.EnginePointer == knight.m_CachedPtr;
            if (knownOwner)
            {
                if (state.Casting) return;
                float time = Il2CppFastRead.TimeNow();
                // No boxed Unity liveness, authority or instance-ID checks between polls.
                if (time < state.NextCheck || time < state.NextTryAt) return;
            }
            if (!Il2CppFastRead.IsLive(knight)) return;
            // Existing owners must still honor their poll/cooldown when restyled.
            if (!ModConfig.Enabled.Value) return;
            if (state == null && Il2CppFastRead.KnightStyle(knight) != 3) return;
#endif
            if (!Enabled() || !Live(knight)) return;
            int id;
            if (knownOwner) id = state.Id;
            else
            {
#if IL2CPP
                id = Il2CppFastRead.ComponentGameObjectInstanceId(knight);
                if (id == 0) return;
#else
                id = knight.gameObject.GetInstanceID();
#endif
                if (!States.TryGetValue(id, out state) || !Same(state.Knight, knight)
#if IL2CPP
                    || (state.EnginePointer != IntPtr.Zero && state.EnginePointer != knight.m_CachedPtr)
#endif
                    )
                {
                    if (!Eligible(knight)) return;
#if IL2CPP
                    if (state != null) RemovePointer(state);
                    state = new OwnerState { Knight = knight, Id = id, Pointer = pointer };
                    StatesByPtr[pointer] = state;
#else
                    state = new OwnerState { Knight = knight, Id = id };
#endif
                    States[id] = state;
                }
#if IL2CPP
                state.EnginePointer = knight.m_CachedPtr;
#endif
            }
#if IL2CPP
            float now = Il2CppFastRead.TimeNow();
#else
            float now = Time.time;
#endif
            if (state.Casting || now < state.NextTryAt || now < state.NextCheck) return;
            state.NextCheck = now + PollInterval;
            if (!Eligible(knight) || !KnightReady(knight)) return;
            // Default 3-second shared scene cache; no poll-time allocation until a cast is possible.
            var archers = UnitScanCache.GetArchers();
            if (!HasEnemy(knight, archers) || !TryGetClone()) return;
            var followers = new List<Archer>();
            foreach (var a in archers) if (Follower(knight, a)) followers.Add(a);
            float previousCooldown = state.NextTryAt;
            state.Casting = true;
            state.NextTryAt = now + Cooldown;
            bool consumed = false;
            int recipients = 0;
            try
            {
                if (CastingValid(state) && KnightReady(knight) && Apply(knight.Buffable, ref consumed)) recipients++;
                foreach (var a in followers)
                {
                    if (!CastingValid(state)) break;
                    // Membership snapshot is fixed, but departures/death/native callback replacements are rechecked.
                    if (!Follower(knight, a) || !ArcherReady(a)) continue;
                    PatchRoles_Crossbowman.RestoreSquadCrossbowPackage(a);
                    if (!CastingValid(state)) break;
                    if (Follower(knight, a) && ArcherReady(a) && Apply(a.Buffable, ref consumed)) recipients++;
                }
                if (consumed && CastLogs < 3)
                {
                    CastLogs++;
                    Info("cast owner#" + id + " duration=8s cooldown=15s recipients=" + recipients + " buffID=" + Clone.ID);
                }
            }
            finally
            {
                if (Current(state))
                {
                    state.Casting = false;
                    if (!consumed) state.NextTryAt = previousCooldown;
                }
            }
        }
        catch (Exception e) { Once("update", "cast check failed: " + e); }
    }

    internal static void OnKnightDisabled(Knight knight)
    {
#if IL2CPP
        // OnDisable precedes native pool callbacks, including teardown of a dying Unity object.
        if (ReferenceEquals(knight, null) || !StatesByPtr.TryGetValue(knight.Pointer, out var state)) return;
        IntPtr engine = knight.m_CachedPtr;
        if (engine != IntPtr.Zero && state.EnginePointer != IntPtr.Zero && engine != state.EnginePointer) return;
        if (Current(state)) States.Remove(state.Id);
        RemovePointer(state);
#else
        if (knight == null || knight.gameObject == null) return;
        int id = knight.gameObject.GetInstanceID();
        if (States.TryGetValue(id, out var state) && Same(state.Knight, knight))
            States.Remove(id);
#endif
        // Leave shared FireAttacks to native Buffable cleanup; it may belong to the original artifact.
    }
}

#if !BIE && !ANDROID
[HarmonyPatch(typeof(Knight), "Update")]
internal static class Knight_Update_GreekFire_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Knight __instance)
    {
        PatchRoles_GreekFire.OnKnightUpdate(__instance);
    }
}
#endif

[HarmonyPatch(typeof(Knight), "OnDisable")]
internal static class Knight_OnDisable_GreekFire_Patch
{
    // Release our state before native lifecycle callbacks can reuse the pooled actor.
    [HarmonyPrefix]
    private static void Prefix(Knight __instance)
    {
        try { PatchRoles_GreekFire.OnKnightDisabled(__instance); }
        catch (Exception) { }
    }
}

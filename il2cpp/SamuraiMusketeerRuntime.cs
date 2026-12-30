using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
#if !ANDROID
using ModDataPaths = BepInEx.Paths;
#endif
using HarmonyLib;
using UnityEngine;
#if ANDROID
using Il2CppCoatsink.Common;
#else
using Coatsink.Common;
#endif

namespace KingdomEnhancedMod;

internal static class SamuraiMusketeerRuntime
{
    private sealed class Squad
    {
        internal readonly Knight Knight;
        internal readonly List<Archer> Members = new(SamuraiMusketeerPolicy.MaxPerKnight);
        internal readonly Dictionary<IntPtr, FollowDistance> Distances = new();
        internal readonly List<Archer> Ordinary = new(4);
        internal int BaseMax, LastMax;
        internal bool OwnsMax;

        internal Squad(Knight knight)
        {
            Knight = knight;
            BaseMax = knight._maxArchers;
        }
    }

    private readonly record struct FollowDistance(Archer Archer, float Before, float Written);
    private static readonly Dictionary<IntPtr, Squad> Squads = new();
    private static readonly Dictionary<IntPtr, Squad> Bindings = new();
    private static readonly List<Archer> Units = new();
    private static readonly List<Archer> Dropped = new();
    private static readonly HashSet<Squad> Changed = new();
    private static readonly List<SamuraiMusketeerPolicy.Recruit<Archer>> Candidates = new();
    private static readonly HashSet<IntPtr> _departedUnits = new();
    private static long _departedWorld;
    private static long _world;
    private static string _contextKey;
    private static float _nextScan;
    private static bool _wired;

    internal static void EnsureWired()
    {
        if (_wired) return;
        _wired = true;
        MusketeerRuntime.SamuraiTickHook = Tick;
        MusketeerRuntime.IsSamuraiMusketeerHook = IsBound;
        MusketeerRuntime.CanSelectSamuraiStructureHook = CanSelectStructure;
        MusketeerRuntime.SamuraiClearHook = Clear;
        MusketeerRuntime.SamuraiRangeMultiplier = SamuraiMusketeerPolicy.RangeMultiplier;
        MusketeerRuntime.SamuraiCadenceHook = reduction => new MusketeerCadencePlan(
            SamuraiMusketeerPolicy.PrepSeconds, new Vector2(SamuraiMusketeerPolicy.IntervalSeconds, SamuraiMusketeerPolicy.IntervalSeconds),
            SamuraiMusketeerPolicy.CooldownBaseSeconds + reduction, SamuraiMusketeerPolicy.ShotCycleSeconds, 0f);
        MusketeerCombat.IsSamuraiShooterHook = MusketeerRuntime.HasSamuraiPackage;
        MusketeerCombat.TryComputeSamuraiMuzzleHook = MusketeerVisuals.TryComputeSamuraiMuzzle;
        MusketeerCombat.ComputeBirdshotDamageHook = SamuraiMusketeerPolicy.ComputeBandDamage;
        MusketeerCombat.BirdshotAngles = SamuraiMusketeerPolicy.PelletAngles.ToArray();
        MusketeerCombat.BirdshotRanges = SamuraiMusketeerPolicy.PelletRangeFactors.ToArray();
        MusketeerCombat.BirdshotFxResource = SamuraiMusketeerAtlas.BlastFxResourceName;
        MusketeerVisuals.IsSamuraiVisualUnitHook = IsBound;
        MusketeerVisuals.LoadSamuraiAtlasHook = LoadAtlas;
        MusketeerNetwork.CopyHostSamuraiUnitsHook = CopyHostUnits;
        MusketeerBoardingPolicy.AllowSamuraiEmbarkHook = CanEmbark;
        MusketeerBoardingPolicy.SamuraiCurrentTargetHook = embarkee => embarkee.IsStowaway ? embarkee.EmbarkableTarget : null;
        MusketeerBoardingPolicy.IsEmbarkedSamuraiHook = KeepEmbarkedCareer;
        MusketeerIdentity.IsEmbarkedSamuraiHook = IsEmbarked;
        MusketeerPersistence.OmitEmbarkedSamuraiOnSaveHook = archer =>
            _departedWorld == MusketeerIdentity.WorldKey() && _departedUnits.Contains(archer.Pointer);
        MusketeerPersistence.SavedIslandHook = OnIslandSaved;
        SquadFollowGuard.TrySamuraiSquadOffsetHook = TryNightWallOffset;
        PatchRoles_KnightStyle.KnightStyleChangedHook = StyleChanged;
    }

    private static bool IsBound(Archer archer)
        => archer != null && Bindings.TryGetValue(archer.Pointer, out var squad)
            && archer._knight != null && archer._knight.Pointer == squad.Knight.Pointer;

    private static bool IsEmbarked(Archer archer)
        => IsBound(archer) && archer._embarkee?.IsEmbarked == true;

    private static bool KeepEmbarkedCareer(Archer archer)
    {
        if (IsEmbarked(archer)) return true;
        // The save prefix can check for demotion before the first recruitment scan after load.
        if (!TryGetParkedKnight(archer, out var knight)) return false;
        if (PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int style))
            return style == SamuraiMusketeerPolicy.SamuraiStyleIndex;
        return KnightIdentityRuntime.TryGetReceipt(knight, out var receipt) && receipt.IsValid
            && receipt.Style == SamuraiMusketeerPolicy.SamuraiStyleIndex;
    }

    private static bool TryNightWallOffset(Knight knight, float knightX, float facing, float wallSign,
        float wallX, float pullback, float ceiling, float originalOffset, out float adjustedOffset)
    {
        adjustedOffset = originalOffset;
        return knight != null && Squads.TryGetValue(knight.Pointer, out var squad) && squad.Members.Count > 0
            && SamuraiMusketeerPolicy.TryComputeNightWallOffset(knightX, facing, wallSign, wallX, pullback, ceiling,
                originalOffset, out adjustedOffset);
    }

    private static bool CanEmbark(Archer archer, Embarkable target)
    {
        if (target == null || !LiveArcher(archer) || !IsBound(archer) || !Retain(archer._knight, archer)) return false;
        Embarkee owner = archer._knight._embarkee;
        return owner?.EmbarkableTarget != null && owner.EmbarkableTarget.Pointer == target.Pointer;
    }

    private static bool CanSelectStructure(Archer archer)
    {
        if (!IsBound(archer) || !MusketeerFoeFilter.IsUsableSource(archer) || !MusketeerRuntime.GateOpen(archer))
            return false;
        Knight knight = archer._knight;
        if (knight.isRetreating || knight.GetFormation() == null || archer._currentFormation != null
            || Boarding(archer._embarkee) || !(archer._cooldown <= 0f)
            || archer._attackMode != Archer.AttackMode.Ranged || archer._desiredAttackMode != archer._attackMode)
            return false;
        // Native FollowKnight state. A negative decision in another state may be caused by
        // formation placement, hunting or retreat, so only this following path can add structures.
        const int followKnight = 2;
#if IL2CPP
        var behaviour = archer.behaviour?.TryCast<Coatsink.Common.Haglet>();
#else
        var behaviour = archer.behaviour as Coatsink.Common.Haglet;
#endif
        return behaviour != null && behaviour.started && behaviour.latestGoto == followKnight;
    }

    private static void CopyHostUnits(List<Archer> destination)
    {
        foreach (var squad in Squads.Values)
            foreach (var archer in squad.Members)
                if (IsBound(archer)) destination.Add(archer);
    }

    private static bool SamuraiKnight(Knight knight)
        => knight != null && knight.isActiveAndEnabled && knight.CompareTag("Knight")
            && knight._damageable != null && !knight._damageable.isDead
            && knight._character != null && !knight._character.inert
            && HasSamuraiStyle(knight);

    private static bool HasSamuraiStyle(Knight knight)
        => PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int style)
            && style == SamuraiMusketeerPolicy.SamuraiStyleIndex;

    private static bool Retain(Knight knight, Archer archer)
    {
        // The native boat owns the parent transform while embarking. Identity can still prove the
        // same career in that state, even when the actor is outside the game layer.
        if (archer == null || archer._damageable == null || archer._damageable.isDead
            || !MusketeerIdentity.IsUnit(archer)) return false;
        if (knight == null || knight._damageable == null || knight._damageable.isDead
            || !knight.CompareTag("Knight")
            || !PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int style)) return false;
        if (IsEmbarked(archer)) return MusketeerAccess.Enabled && style == SamuraiMusketeerPolicy.SamuraiStyleIndex;
        if (knight._character == null) return false;
        return SamuraiMusketeerPolicy.ShouldRetainBinding(MusketeerAccess.Enabled, true,
            knight.isActiveAndEnabled, knightIsKnightTag: true, knightDead: false,
            knight._character.inert, style, true, true, false);
    }

    private static bool Boarding(Embarkee embarkee)
        => embarkee != null && (embarkee.IsEmbarked || embarkee.EmbarkableTarget != null);

    private static void Tick(bool enabled, bool playing)
    {
        long world = MusketeerIdentity.WorldKey();
        var identity = MusketeerIdentity.Current;
        string contextKey = identity?.Ready == true && identity.World == world ? identity.ContextKey : null;
        bool worldChanged = _world != world;
        bool contextChanged = contextKey != null && _contextKey != null && contextKey != _contextKey;
        if (worldChanged || contextChanged)
        {
            ClearSquads(liveRelease: false);
            ClearDeparted();
            ClearPendingConsume();
            _world = world;
            _contextKey = null;
        }
        else if (!enabled && Squads.Count != 0)
            ClearSquads(liveRelease: true);
        if (contextKey != null) _contextKey = contextKey;
        if (_landing != null && (_landing.World != world || !enabled)) _landing = null;
        TryConsumeSavedVoyage();
        if (!enabled || !playing || world == 0) return;

        Dropped.Clear();
        foreach (var squad in Squads.Values)
            foreach (var archer in squad.Members)
                if (!IsBound(archer) || !Retain(squad.Knight, archer)) Dropped.Add(archer);

        Changed.Clear();
        foreach (var archer in Dropped)
        {
            if (!Bindings.TryGetValue(archer.Pointer, out var squad)) continue;
            ForgetMember(squad, archer, detach: true, disembark: true);
            Changed.Add(squad);
        }
        foreach (var squad in Changed) SettleSquad(squad);

        float now = Time.time;
        if (now < _nextScan) return;
        _nextScan = now + 1f;
        if (_landing != null)
        {
            if (_landing.Deadline == 0f) _landing.Deadline = now + 30f;
            if (now < _landing.Deadline) RestoreLanding(_landing);
            else
            {
                MusketeerIdentity.Log("samurai-voyage-arrive-expired", null);
                _landing = null;
            }
        }
        if (_landing == null) Recruit();
    }

    private static void Recruit()
    {
        MusketeerIdentity.CopyEmbarkedUnits(Units);
        foreach (var archer in Units)
            if (!IsBound(archer) && LiveArcher(archer) && TryGetParkedKnight(archer, out var knight) && HasSamuraiStyle(knight))
                TryBind(knight, archer);
        MusketeerIdentity.CopyUnits(Units);
        Candidates.Clear();
        foreach (var archer in Units)
        {
            if (archer == null || IsBound(archer)) continue;
            Knight knight = archer._knight;
            if (knight != null && !Boarding(archer._embarkee))
            {
                // Style may still be loading. Its eventual resolution decides the native load binding.
                if (!PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out _) && knight.CompareTag("Knight"))
                    continue;
                if (SamuraiKnight(knight) && LiveArcher(archer) && TryBind(knight, archer)) continue;
                if (LiveArcher(archer)) archer.RemoveFromKnight(false);
            }

            if (PatchMusketeerFormation.IsFreeForRearRow(archer) && !PatchRoles_Crossbowman.IsCrossbowman(archer))
                Candidates.Add(new(archer, archer.transform.position.x, archer.GetInstanceID(), true));
        }

        if (Candidates.Count == 0) return;
        foreach (var knight in UnitScanCache.GetKnights(1f))
        {
            if (!SamuraiKnight(knight) || !MusketeerAccess.InWorld(knight) || Boarding(knight._embarkee))
                continue;
            int count = Squads.TryGetValue(knight.Pointer, out var squad) ? squad.Members.Count : 0;
            int needed = SamuraiMusketeerPolicy.MaxPerKnight - count;
            if (needed == 0) continue;
            foreach (var archer in SamuraiMusketeerPolicy.SelectNearestFreeMusketeers(
                Candidates, knight.transform.position.x, needed))
            {
                if (!TryBind(knight, archer)) continue;
                Candidates.RemoveAll(candidate => candidate.StableId == archer.GetInstanceID());
            }
            if (Candidates.Count == 0) return;
        }
    }

    private static bool TryGetParkedKnight(Archer archer, out Knight knight)
    {
        knight = archer?._knight;
        if (knight == null || !knight.CompareTag("Knight") || archer._embarkee?.IsEmbarked != true) return false;
        var target = archer._embarkee.EmbarkableTarget;
        var ownerTarget = knight._embarkee?.EmbarkableTarget;
        // The native loader restores these two links before the first recruitment scan.
        return target != null && ownerTarget != null && target.Pointer == ownerTarget.Pointer;
    }

    private static bool LiveArcher(Archer archer)
        => archer != null && archer.isActiveAndEnabled && archer._damageable != null && !archer._damageable.isDead;

    private static bool TryBind(Knight knight, Archer archer)
    {
        if (IsBound(archer)) return archer._knight.Pointer == knight.Pointer;
        if (archer._knight != null && archer._knight.Pointer != knight.Pointer) return false;
        if (!Squads.TryGetValue(knight.Pointer, out var squad))
        {
            squad = new Squad(knight);
            Squads.Add(knight.Pointer, squad);
        }
        if (squad.Members.Count >= SamuraiMusketeerPolicy.MaxPerKnight) return false;

        squad.Members.Add(archer);
        Bindings.Add(archer.Pointer, squad);
        bool stayed = false;
        try
        {
            WriteCapacity(squad);
            if (archer._knight == null) archer.SetKnight(knight);
            stayed = IsBound(archer);
        }
        finally
        {
            if (!stayed) ForgetMember(squad, archer, detach: false);
            SettleSquad(squad);
        }
        if (stayed) MusketeerNetwork.NotifyHostDirty();
        return stayed;
    }

    private static void WriteCapacity(Squad squad)
    {
        if (squad.Knight == null) return;
        int current = squad.Knight._maxArchers;
        if (squad.Members.Count == 0)
        {
            if (squad.OwnsMax && current == squad.LastMax) squad.Knight._maxArchers = squad.BaseMax;
            squad.OwnsMax = false;
            return;
        }
        if (squad.OwnsMax && current != squad.LastMax)
        {
            // Another owner changed the capacity. Leave that value intact until this squad retires.
            return;
        }
        int desired = SamuraiMusketeerPolicy.ComputeEffectiveMaxArchers(squad.BaseMax, squad.Members.Count);
        squad.LastMax = desired;
        squad.OwnsMax = true;
        if (current != desired) squad.Knight._maxArchers = desired;
    }

    private static void ForgetMember(Squad squad, Archer archer, bool detach, bool disembark = false)
    {
        Bindings.Remove(archer.Pointer);
        squad.Members.Remove(archer);
        if (NetworkBigBoss.HasWorldAuth) RestoreDistance(squad, archer.Pointer);
        if (detach && NetworkBigBoss.HasWorldAuth && LiveArcher(archer))
        {
            if (disembark && Boarding(archer._embarkee)) archer._embarkee.Disembark(false);
            // RemoveArcher runs before Archer clears its back-reference.
            if (archer._knight != null && archer._knight.Pointer == squad.Knight.Pointer)
                archer.RemoveFromKnight(false);
        }
        MusketeerNetwork.NotifyHostDirty();
    }

    private static void SettleSquad(Squad squad, Archer removed = null)
    {
        WriteCapacity(squad);
        if (squad.Members.Count > 0)
        {
            Reflow(squad, removed: removed);
            return;
        }
        foreach (var key in squad.Distances.Keys.ToArray()) RestoreDistance(squad, key);
        Squads.Remove(squad.Knight.Pointer);
    }

    private static void Reflow(Squad squad, Archer joined = null, Archer removed = null)
    {
        Knight knight = squad.Knight;
        if (knight == null || !MusketeerAccess.TrackAllowed || squad.Members.Count == 0) return;
        for (int i = 0; i < squad.Members.Count; i++)
            WriteDistance(squad, squad.Members[i], true, i);

        CollectOrdinary(squad, joined, removed);
        for (int i = 0; i < squad.Ordinary.Count; i++)
            WriteDistance(squad, squad.Ordinary[i], false, i);
    }

    private static void CollectOrdinary(Squad squad, Archer joined = null, Archer removed = null)
    {
        squad.Ordinary.Clear();
        foreach (var archer in UnitScanCache.GetArchers(0f))
            Append(archer, joining: false);
        // The cache may predate a same-frame spawn or AddArcher. Previously assigned followers
        // still belong in the ordering even when they were absent from that scan.
        foreach (var receipt in squad.Distances.Values)
            Append(receipt.Archer, joining: false);
        Append(joined, joining: true);
        squad.Ordinary.Sort((a, b) => a.GetInstanceID().CompareTo(b.GetInstanceID()));

        void Append(Archer archer, bool joining)
        {
            if (archer == null || archer.Pointer == removed?.Pointer || Bindings.ContainsKey(archer.Pointer)) return;
            if (!joining && (archer._knight == null || archer._knight.Pointer != squad.Knight.Pointer)) return;
            foreach (var existing in squad.Ordinary)
                if (existing.Pointer == archer.Pointer) return;
            squad.Ordinary.Add(archer);
        }
    }

    private static void WriteDistance(Squad squad, Archer archer, bool samurai, int slot)
    {
        if (archer == null) return;
        float current = archer.knightFollowDistance;
        float desired = SamuraiMusketeerPolicy.ComputeDesiredFollowDistance(samurai, slot, true, current);
        float before = squad.Distances.TryGetValue(archer.Pointer, out var change) && current == change.Written
            ? change.Before : current;
        squad.Distances[archer.Pointer] = new(archer, before, desired);
        if (current == desired) return;
        archer.knightFollowDistance = desired;
        UpdateFollowGoal(archer, squad.Knight);
    }

    private static void RestoreDistance(Squad squad, IntPtr pointer)
    {
        if (!squad.Distances.Remove(pointer, out var change)) return;
        Archer archer = change.Archer;
        if (archer == null || archer.knightFollowDistance != change.Written) return;
        archer.knightFollowDistance = change.Before;
        UpdateFollowGoal(archer, squad.Knight);
    }

    private static void UpdateFollowGoal(Archer archer, Knight knight)
    {
        Mover mover = archer._mover;
        if (knight == null || Boarding(archer._embarkee) || mover == null
            || mover.goalMode != Mover.GoalMode.Object
            || mover._goalObject == null || mover._goalObject.Pointer != knight.gameObject.Pointer
            || mover._goalOffsetMode != Mover.OffsetMode.Formation) return;
        mover.SetGoal(knight.gameObject, archer.runSpeed, -archer.knightFollowDistance, Mover.OffsetMode.Formation);
    }

    private static void RetireSquad(Squad squad, bool liveRelease = false)
    {
        Squads.Remove(squad.Knight.Pointer);
        bool hasWorldAuth = NetworkBigBoss.HasWorldAuth;
        foreach (var archer in squad.Members.ToArray())
            ForgetMember(squad, archer, detach: liveRelease, disembark: liveRelease);
        if (hasWorldAuth)
        {
            WriteCapacity(squad);
            foreach (var key in squad.Distances.Keys.ToArray()) RestoreDistance(squad, key);
        }
    }

    private static void ClearSquads(bool liveRelease)
    {
        foreach (var squad in Squads.Values.ToArray()) RetireSquad(squad, liveRelease);
        Bindings.Clear();
        Dropped.Clear();
        Changed.Clear();
        _nextScan = 0f;
    }

    private static void Clear()
    {
        ClearSquads(liveRelease: false);
        ClearDeparted();
        ClearPendingConsume();
        _landing = null;
        _world = 0;
        _contextKey = null;
    }

    private static void StyleChanged(Knight knight)
    {
        if (knight != null && Squads.TryGetValue(knight.Pointer, out var squad) && !HasSamuraiStyle(knight))
        {
            long world = MusketeerIdentity.WorldKey();
            var identity = MusketeerIdentity.Current;
            bool sameContext = _contextKey == null || identity?.ContextKey == _contextKey;
            RetireSquad(squad, liveRelease: world != 0 && world == _world && sameContext);
        }
        _nextScan = 0f;
    }

    [HarmonyPatch(typeof(Knight), nameof(Knight.AddArcher))]
    private static class AddArcherPatch
    {
        [HarmonyPrepare]
        private static bool Prepare()
        {
            EnsureWired();
            return true;
        }

        [HarmonyPostfix]
        private static void After(Knight __instance, Archer __0)
        {
            if (Squads.TryGetValue(__instance.Pointer, out var squad)) Reflow(squad, joined: __0);
        }
    }

    [HarmonyPatch(typeof(Knight), nameof(Knight.RemoveArcher))]
    private static class RemoveArcherPatch
    {
        [HarmonyPostfix]
        private static void After(Knight __instance, Archer __0)
        {
            if (__0 == null || !Squads.TryGetValue(__instance.Pointer, out var squad)) return;
            // Shrink capacity here, before another native AddArcher can use the vacated slot.
            if (Bindings.TryGetValue(__0.Pointer, out var bound) && ReferenceEquals(bound, squad))
            {
                ForgetMember(squad, __0, detach: false);
                SettleSquad(squad, removed: __0);
                return;
            }
            RestoreDistance(squad, __0.Pointer);
            Reflow(squad, removed: __0);
        }
    }

    [HarmonyPatch(typeof(Knight), "OnEnable")]
    private static class KnightReusePatch
    {
        [HarmonyPrefix]
        private static void Before(Knight __instance)
        {
            if (Squads.TryGetValue(__instance.Pointer, out var squad)) RetireSquad(squad);
        }

        [HarmonyPostfix]
        private static void After(Knight __instance)
        {
            if (_carrySpawn != null && __instance.CompareTag("Knight")) _carrySpawn.Knights.Add(__instance);
        }
    }

    [HarmonyPatch(typeof(Archer), "OnEnable")]
    private static class ArcherReusePatch
    {
        [HarmonyPrefix]
        private static void Before(Archer __instance)
        {
            if (!Bindings.TryGetValue(__instance.Pointer, out var squad)) return;
            ForgetMember(squad, __instance, detach: false);
            WriteCapacity(squad);
            if (squad.Members.Count == 0) SettleSquad(squad);
            else Reflow(squad, removed: __instance);
        }

        [HarmonyPostfix]
        private static void After(Archer __instance) => _carrySpawn?.Archers.Add(__instance);
    }

    private const int EgyptBiomeIndex = 6;
    private static IntPtr _egyptRecruitingKnight;

    [HarmonyPatch(typeof(Knight), nameof(Knight.TryRecruit), new[] { typeof(Formation) })]
    private static class EgyptianRecruitPatch
    {
        [HarmonyPrefix]
        private static void Before(Knight __instance, Formation __0, out IntPtr __state)
        {
            __state = _egyptRecruitingKnight;
            _egyptRecruitingKnight = IntPtr.Zero;
            if (Squads.ContainsKey(__instance.Pointer) && __0 != null
                && __0.GetFormationType == Formation.FormationType.PlayerFormation
                && CampaignSaveData.current?.BiomeIndex == EgyptBiomeIndex)
                _egyptRecruitingKnight = __instance.Pointer;
        }

        [HarmonyFinalizer]
        private static void Finally(IntPtr __state) => _egyptRecruitingKnight = __state;
    }

    [HarmonyPatch(typeof(Knight), "DisbandArchers")]
    private static class DisbandPatch
    {
        [HarmonyPrefix]
        private static bool Before(Knight __instance)
        {
            if (_egyptRecruitingKnight != __instance.Pointer || !MusketeerAccess.TrackAllowed
                || !Squads.TryGetValue(__instance.Pointer, out var squad) || squad.Members.Count == 0) return true;
            CollectOrdinary(squad);
            foreach (var archer in squad.Ordinary.ToArray()) archer.RemoveFromKnight(false);
            return false;
        }
    }

    private sealed class Animation : MusketeerVisuals.ISamuraiAnimation
    {
        private readonly SamuraiMusketeerAnimationState _state;
        internal Animation(SamuraiMusketeerAtlasLayout layout) => _state = new(layout);
        public void SetMotion(MusketeerMotion motion, double now, double normalizedTime, double clipLength, float delta)
            => _state.SetMotion(motion, now, normalizedTime, clipLength, delta);
        public void SetAiming(bool aiming, double now) => _state.SetAiming(aiming, now);
        public void NotifyShot(double now, double nextEligibleShotTime) => _state.NotifyShot(now, nextEligibleShotTime);
        public int FrameAt(double now) => _state.FrameAt(now);
    }

    private static MusketeerVisuals.SamuraiAtlasView LoadAtlas()
    {
        Texture2D texture = null;
        Sprite[] sprites = null;
        bool ready = false;
        try
        {
            var assembly = typeof(SamuraiMusketeerRuntime).Assembly;
            using Stream png = assembly.GetManifestResourceStream(SamuraiMusketeerAtlas.AtlasResourceName);
            if (png == null) return null;
            var layout = SamuraiMusketeerAtlas.DefaultLayout;

            using var bytes = new MemoryStream();
            png.CopyTo(bytes);
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes.ToArray(), false)
                || texture.width != layout.Columns * layout.CellWidth || texture.height != layout.Rows * layout.CellHeight)
                return null;
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.anisoLevel = 0;
            texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
#if ANDROID
            Color32[] pixels = AndroidTexturePixels.ReadOwnedPng(texture, texture.width, texture.height);
#else
            Color32[] pixels = texture.GetPixels32();
#endif
            if (pixels == null || pixels.Length != texture.width * texture.height) return null;
            sprites = new Sprite[layout.FrameCount];
            var (pivotX, pivotY) = layout.NormalizedPivot;
            Vector2 pivot = new(pivotX, pivotY);
            for (int i = 0; i < sprites.Length; i++)
            {
                if (!layout.TryMapFrameToCell(i, out int col, out int row)) return null;
                int x = col * layout.CellWidth;
                int y = (layout.Rows - 1 - row) * layout.CellHeight;
                bool visible = false;
                for (int line = 0; line < layout.CellHeight && !visible; line++)
                    for (int column = 0; column < layout.CellWidth && !visible; column++)
                        visible = pixels[(y + line) * texture.width + x + column].a != 0;
                if (!visible) return null;
                sprites[i] = Sprite.Create(texture, new Rect(x, y, layout.CellWidth, layout.CellHeight),
                    pivot, layout.PixelsPerUnit, 0u, SpriteMeshType.FullRect);
                if (sprites[i] == null) return null;
                sprites[i].hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            texture.Apply(false, true);
            var (muzzleX, muzzleY) = layout.AnchorToLocal(layout.MuzzlePixelX, layout.MuzzlePixelY);
            Vector2 muzzle = new(layout.DefaultFacingRight ? muzzleX : -muzzleX, muzzleY);
            ready = true;
            return new(sprites, layout.AppearanceScale, layout.DefaultFacingRight, muzzle, () => new Animation(layout));
        }
        catch (Exception) { return null; }
        finally
        {
            if (!ready)
            {
                if (sprites != null)
                    foreach (var sprite in sprites)
                        if (sprite != null) UnityEngine.Object.Destroy(sprite);
                if (texture != null) UnityEngine.Object.Destroy(texture);
            }
        }
    }

    private static string VoyagePath => Path.Combine(ModDataPaths.ConfigPath, "KingdomEnhancedMod", "ModSave",
        "samurai-musketeer-voyage.json");
    private const int MaxVoyages = 32;

    private sealed class CarrySpawn
    {
        internal SamuraiMusketeerVoyageRecord Record;
        internal readonly List<Knight> Knights = new();
        internal readonly List<Archer> Archers = new();
    }

    private sealed record LandingSquad(Knight Knight, Guid KnightIdentity, Archer[] Archers);

    private sealed class Arrival
    {
        internal SamuraiMusketeerVoyageRecord Record;
        internal LandingSquad[] Squads;
        internal long World;
        internal float Deadline;
        internal int RestoredSquads, RestoredMembers;
        internal bool Restyled;
    }

    [ThreadStatic] private static CarrySpawn _carrySpawn;
    private static Arrival _landing;
    private static (SamuraiMusketeerVoyageRecord Record, int DestinationLand, long World)? _pendingConsume;
    private static MusketeerNativeSave.RightsSnapshot _landingCheckpoint;
    private static float _nextConsumeCheck;
    private static (string Path, long Length, DateTime Modified)? _checkedSave;

    private static void ClearDeparted()
    {
        _departedWorld = 0;
        _departedUnits.Clear();
    }

    private static void ClearPendingConsume()
    {
        _pendingConsume = null;
        _landingCheckpoint = null;
        _checkedSave = null;
        _nextConsumeCheck = 0f;
    }

    private static bool CurrentFile(CampaignSaveData campaign, out string file, out int slot, out int challenge)
    {
        file = null;
        slot = challenge = -1;
        GlobalSaveData global = GlobalSaveData.loaded;
        if (!MusketeerIdentity.IsExactCurrentOwner(global, campaign)) return false;
        file = GlobalSaveData.filename;
        slot = global.currentCampaign;
        challenge = global.currentChallenge;
        return !string.IsNullOrWhiteSpace(file) && slot >= 0 && challenge >= 0;
    }

    private static List<SamuraiMusketeerVoyageRecord> ReadVoyages()
    {
        var info = new FileInfo(VoyagePath);
        if (!info.Exists) return new();
        if (info.Length > MaxVoyages * SamuraiMusketeerVoyageCodec.MaxJsonLength)
            throw new InvalidDataException("Voyage journal is too large.");
        using var document = JsonDocument.Parse(File.ReadAllText(info.FullName));
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > MaxVoyages)
            throw new InvalidDataException("Invalid voyage journal.");
        var records = new List<SamuraiMusketeerVoyageRecord>(document.RootElement.GetArrayLength());
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (SamuraiMusketeerVoyageCodec.TryDecode(item.GetRawText(), out var record))
                records.Add(record);
            // Pre-ordinal journals cannot identify a squad on a mixed boat.
            else if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("MusketeersPerKnight", out _)
                || item.TryGetProperty(nameof(SamuraiMusketeerVoyageRecord.Squads), out _))
                throw new InvalidDataException("Invalid voyage record.");
        }
        return records;
    }

    private static void WriteVoyages(List<SamuraiMusketeerVoyageRecord> records)
    {
        string path = VoyagePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(records));
            if (!File.Exists(path)) File.Move(temporary, path);
            else File.Replace(temporary, path, path + ".bak", true);
            temporary = null;
        }
        finally
        {
            if (temporary != null) { try { File.Delete(temporary); } catch { } }
        }
    }

    private static bool CarriesByBoat(Embarkee embarkee)
    {
        var target = embarkee?.EmbarkableTarget;
        return embarkee?.IsEmbarked == true && target != null && target.SpawnOnDisembark
            && target.GetSailAwayGroup == SailAwayGroup.Boats;
    }

    private static IEnumerable<T> BoatCarryOrder<T>() where T : Component
    {
        var registrar = Managers.Inst?.embarkableManager;
#if MONO
        var type = typeof(T);
#else
        var type = Il2CppInterop.Runtime.Il2CppType.Of<T>();
#endif
        if (registrar == null || !registrar._embarkees.TryGetValue(type, out var embarked)) yield break;
#if MONO
        var order = new Embarkee[embarked.Count];
#else
        var order = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Embarkee>(embarked.Count);
#endif
        embarked.CopyTo(order);
        for (int i = 0; i < order.Length; i++)
        {
            var embarkee = order[i];
            if (!CarriesByBoat(embarkee)) continue;
            var actor = embarkee.GetGO.GetComponent<T>();
            if (actor != null) yield return actor;
        }
    }

    private static bool RecordMatchesSlot(SamuraiMusketeerVoyageRecord record, string file, int slot, int challenge)
        => record.File == file && record.Campaign == slot && record.Challenge == challenge;

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.PopulateCarryForward))]
    private static class DepartPatch
    {
        [HarmonyPostfix]
        private static void After(CampaignSaveData __instance, SailAwayGroup __0)
        {
#if BIE6 && !ANDROID
            if (UndergroundTravelRuntime.SuppressCarryForwardVoyage) return;
#endif
            try
            {
                if (__0 != SailAwayGroup.Boats || !NetworkBigBoss.HasWorldAuth
                    || !CurrentFile(__instance, out string file, out int slot, out int challenge)) return;
                ClearDeparted();
                var records = ReadVoyages();
                int removed = records.RemoveAll(record => RecordMatchesSlot(record, file, slot, challenge));
                var carry = __instance.carryForward;
                if (MusketeerAccess.Enabled && carry.present && Squads.Count > 0)
                {
                    // CopyTo follows native HashSet order. Egypt's escorts carry the Squire tag.
                    var knights = BoatCarryOrder<Knight>().Where(k => !k._needsArmor && k.CompareTag("Knight")).ToArray();
                    var coins = knights.Select(k => k._wallet.Coins).ToArray();
                    var archers = BoatCarryOrder<Archer>().ToArray();
                    var nativeCoins = carry.knightCoinCounts;
                    bool matched = nativeCoins?.Count == coins.Length && carry.numArchers?.Count == archers.Length;
                    for (int i = 0; matched && i < coins.Length; i++)
                        matched = coins[i] == nativeCoins[i];
                    if (matched)
                    {
                        var squads = new List<SamuraiMusketeerCarriedSquad>();
                        for (int i = 0; i < knights.Length; i++)
                        {
                            Knight knight = knights[i];
                            if (!HasSamuraiStyle(knight) || !Squads.TryGetValue(knight.Pointer, out var squad)) continue;
                            var ordinals = new List<int>(SamuraiMusketeerPolicy.MaxPerKnight);
                            foreach (var member in squad.Members)
                            {
                                if (!IsBound(member)) continue;
                                int ordinal = Array.FindIndex(archers, archer => archer.Pointer == member.Pointer);
                                if (ordinal >= 0) ordinals.Add(ordinal);
                            }
                            if (ordinals.Count == 0) continue;
                            Guid identity = KnightIdentityRuntime.TryGetReceipt(knight, out var receipt) && receipt.IsValid
                                ? receipt.Id : Guid.NewGuid();
                            squads.Add(new(i, identity, ordinals.ToArray()));
                        }
                        var voyage = new SamuraiMusketeerVoyageRecord(file, slot, challenge, __instance.CurrentLand,
                            coins, archers.Length, squads.ToArray());
                        if (SamuraiMusketeerVoyageCodec.IsValid(voyage))
                        {
                            if (records.Count >= MaxVoyages) throw new InvalidDataException("Voyage journal is full.");
                            records.Add(voyage);
                            WriteVoyages(records);
                            _departedWorld = MusketeerIdentity.WorldKey();
                            foreach (var squad in voyage.Squads)
                                foreach (int ordinal in squad.ArcherOrdinals)
                                    _departedUnits.Add(archers[ordinal].Pointer);
                            return;
                        }
                    }
                    else MusketeerIdentity.Log("samurai-voyage-depart-mismatch", null);
                }
                if (removed != 0) WriteVoyages(records);
            }
            catch (Exception e) { MusketeerIdentity.Log("samurai-voyage-depart", e); }
        }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.SpawnCarryForwardUnits))]
    private static class ArrivePatch
    {
        [HarmonyPrefix]
        private static void Before(CampaignSaveData __instance, CampaignSaveData.CarryForward __1, out CarrySpawn __state)
        {
            __state = _carrySpawn;
            _carrySpawn = null;
            try
            {
                if (!__1.present || __1.sailAwayGroup != SailAwayGroup.Boats || !MusketeerAccess.Enabled
                    || !CurrentFile(__instance, out string file, out int slot, out int challenge)) return;
                var record = ReadVoyages().Find(row => RecordMatchesSlot(row, file, slot, challenge)
                    && row.OriginLand != __instance.CurrentLand);
                if (record != null) _carrySpawn = new CarrySpawn { Record = record };
            }
            catch (Exception e) { MusketeerIdentity.Log("samurai-voyage-arrive-prepare", e); }
        }

        [HarmonyPostfix, HarmonyPriority(Priority.First)]
        private static void After(CampaignSaveData __instance)
        {
            var spawn = _carrySpawn;
            _carrySpawn = null;
            if (spawn == null) return;
            try
            {
                var actualCoins = spawn.Knights.Select(knight => knight._wallet.Coins).ToArray();
                if (!SamuraiMusketeerVoyageCodec.TryMatchCarryForward(spawn.Record, __instance.CurrentLand,
                    actualCoins, spawn.Archers.Count))
                {
                    MusketeerIdentity.Log("samurai-voyage-arrive-mismatch", null);
                    return;
                }

                _landing = new Arrival
                {
                    Record = spawn.Record,
                    World = MusketeerIdentity.WorldKey(),
                    Squads = spawn.Record.Squads.Select(squad => new LandingSquad(spawn.Knights[squad.KnightOrdinal],
                        squad.KnightIdentity, squad.ArcherOrdinals.Select(ordinal => spawn.Archers[ordinal]).ToArray())).ToArray()
                };
            }
            catch (Exception e) { MusketeerIdentity.Log("samurai-voyage-arrive-capture", e); }
        }

        [HarmonyFinalizer]
        private static void Finally(CarrySpawn __state) => _carrySpawn = __state;
    }

    private static void RestoreLanding(Arrival landing)
    {
        var state = MusketeerIdentity.Current;
        if (state?.Ready != true || state.World != landing.World || !PatchRoles_KnightStyle.HasStylePool()) return;
        while (landing.RestoredSquads < landing.Squads.Length)
        {
            var squad = landing.Squads[landing.RestoredSquads];
            var knight = squad.Knight;
            if (knight == null || !MusketeerAccess.InWorld(knight)
                || squad.Archers.Any(archer => !LiveArcher(archer) || !MusketeerAccess.InWorld(archer)))
            {
                _landing = null;
                MusketeerIdentity.Log("samurai-voyage-arrive-lost-unit", null);
                return;
            }

            if (!landing.Restyled)
            {
                const int style = SamuraiMusketeerPolicy.SamuraiStyleIndex;
                if (!KnightIdentityRuntime.BindLoadedReceipt(knight, new KnightIdentityReceipt(squad.KnightIdentity, style))
                    && (!KnightIdentityRuntime.TryGetReceipt(knight, out _)
                        || !KnightIdentityRuntime.TryPanelAssignAll(new[] { knight }, new[] { style }, out int assigned)
                        || assigned != 1)) return;
                PatchRoles_KnightStyle.ApplyPanelRestyle(knight);
                landing.Restyled = true;
            }
            if (!SamuraiKnight(knight)) return;
            while (landing.RestoredMembers < squad.Archers.Length)
            {
                var archer = squad.Archers[landing.RestoredMembers];
                if (!MusketeerIdentity.IsUnit(archer) && !MusketeerIdentity.TryRegisterVoyageUnit(archer)) return;
                if (archer._knight != null && archer._knight.Pointer != knight.Pointer) archer.RemoveFromKnight(false);
                if (!TryBind(knight, archer)) return;
                landing.RestoredMembers++;
            }
            landing.RestoredSquads++;
            landing.RestoredMembers = 0;
            landing.Restyled = false;
        }

        ClearPendingConsume();
        _pendingConsume = (landing.Record, CampaignSaveData.current?.CurrentLand ?? -1, landing.World);
        _landing = null;
    }

    private static void OnIslandSaved(int campaign, int land, int challenge)
    {
        if (_pendingConsume is not { } pending || pending.World != MusketeerIdentity.WorldKey()
            || !RecordMatchesSlot(pending.Record, GlobalSaveData.filename, campaign, challenge)) return;
        var capture = MusketeerPersistence.CurrentSaveCapture;
        if (land == -1 && capture != null) land = capture.Slot;
        if (land != pending.DestinationLand || capture?.Applied != true
            || !MusketeerIdentity.Islands.TryGetValue(capture.ContextKey, out var state)) return;

        // Commit stages Prefs. Verify the same island checkpoint against the physical game save.
        var proof = new MusketeerNativeSave.FrozenProof
        {
            Campaign = campaign, Challenge = challenge, Land = land, Owner = capture.OwnerPointer,
            Context = capture.ContextKey, Epoch = state.Epoch, Hash = capture.AppliedHash
        };
        var campaigns = challenge == 0 ? new IntPtr[campaign + 1] : Array.Empty<IntPtr>();
        if (challenge == 0) campaigns[campaign] = proof.Owner;
        _landingCheckpoint = new MusketeerNativeSave.RightsSnapshot
        {
            Protected = true, CatalogReadable = true, Campaigns = campaigns,
            Challenges = challenge == 0 ? Array.Empty<IntPtr>() : new[] { proof.Owner },
            Proofs = new[] { proof }
        };
        _checkedSave = null;
        _nextConsumeCheck = 0f;
    }

    private static void TryConsumeSavedVoyage()
    {
        if (_pendingConsume is not { } pending || _landingCheckpoint == null || Time.unscaledTime < _nextConsumeCheck)
            return;
        _nextConsumeCheck = Time.unscaledTime + 1f;
        try
        {
            var save = new FileInfo(MusketeerNativeSave.CanonicalPath(Filer.folder, pending.Record.File));
            if (!save.Exists || save.Length <= 0 || save.Length > MusketeerNativeArchive.MaxNativeCompressedBytes) return;
            var stamp = (save.FullName, save.Length, save.LastWriteTimeUtc);
            if (_checkedSave == stamp) return;
            var bytes = File.ReadAllBytes(save.FullName);
            bool saved = MusketeerNativeSave.TryExtractAndValidate(bytes, pending.Record.File, _landingCheckpoint,
                out _, out _, out _, out _, out _, out string failure) && failure == null;
            _checkedSave = stamp;
            if (!saved) return;

            string receipt = SamuraiMusketeerVoyageCodec.Encode(pending.Record);
            var records = ReadVoyages();
            if (records.RemoveAll(row => SamuraiMusketeerVoyageCodec.Encode(row) == receipt) > 0)
                WriteVoyages(records);
            ClearPendingConsume();
        }
        catch (Exception e) { MusketeerIdentity.Log("samurai-voyage-consume", e); }
    }
}

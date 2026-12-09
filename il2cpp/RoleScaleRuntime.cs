#if !ANDROID
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using BepInEx.Configuration;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class RoleScaleRuntime
{
    internal const string HeroKey = "mod.hero_archer";
    internal const string MusketeerKey = "mod.musketeer";
    internal const string CourierKey = "mod.coin_courier";
    internal const string HeavyShieldKey = "mod.heavy_shield";

    private sealed class Unit
    {
        internal Transform Target;
        internal int Id;
        internal Behaviour Actor;
        internal GameObject Root;
        internal Mover Mover;
        internal RoleScaleEntry Entry;
        internal bool OverrideApplied;
        internal string Variant;
    }

    private static readonly Dictionary<IntPtr, Unit> Units = new();
    private static readonly List<IntPtr> Retired = new();
    private static readonly Dictionary<string, int> Counts = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, float> LiveDefaults = new(StringComparer.Ordinal);
    private static readonly string[] KnightStyles = { "medieval", "deadlands", "shogun", "greece", "norse", "egypt" };
    private static RoleScaleStore _store;
    private static Func<bool> _courierViewAlive;
    private static int _nextCountFrame, _nextPruneFrame, _nextSaveFrame;
    private static bool _loggedNativeFailure, _loggedSaveFailure;

    internal static void Initialize(ConfigFile config)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(config.ConfigFilePath));
        _store = new RoleScaleStore(Path.Combine(directory, RoleScaleStore.FileName));
        if (_store.LoadError != null)
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[RoleScales] Load failed: " + _store.LoadError.Message);

        PatchRoles_KnightStyle.KnightScaleApplied = TrackKnightStyle;
        PatchRoles_KnightStyle.FollowerScaleApplied = TrackFollower;
        PatchEconomy_BankAssistants.AssistantScaleApplied = TrackAssistant;
        HeroArcherMotion.ScaleMultiplierProvider = static () => Multiplier(HeroKey);
        MusketeerAtlas.ScaleMultiplierProvider = static () => Multiplier(MusketeerKey);
        CoinCourierVisuals.ScaleMultiplierProvider = static () => Multiplier(CourierKey);
        _courierViewAlive = AccessTools.DeclaredMethod(typeof(CoinCourierRuntime), "ViewAlive")
            ?.CreateDelegate<Func<bool>>();
    }

    internal static int CurrentBiome() => Il2CppFastRead.BiomeIndex();
    internal static bool HasOverrides => _store?.HasOverrides == true;
    internal static bool SavePending => _store?.Dirty == true;

    internal static bool TryGet(string key, out float y)
    {
        if (_store != null) return _store.TryGet(key, out y);
        y = 1f;
        return false;
    }

    internal static float Multiplier(string key) =>
        ModConfig.Enabled?.Value == true && TryGet(key, out float y) ? y : 1f;

    internal static void Set(string key, float y)
    {
        if (_store?.Set(key, y) != true) return;
        _nextCountFrame = 0;
        VisitTracked(key, reconcile: true);
        Save();
    }

    internal static void Reset(string key)
    {
        if (_store?.Reset(key) != true) return;
        _nextCountFrame = 0;
        VisitTracked(key, reconcile: true);
        Save();
    }

    internal static void ResetAll()
    {
        if (_store?.ResetAll() != true) return;
        _nextCountFrame = 0;
        VisitTracked(null, reconcile: true);
        Save();
    }

    private static void Save()
    {
        try
        {
            _store.Save();
            _loggedSaveFailure = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _nextSaveFrame = Il2CppFastRead.FrameCount() + 60;
            if (_loggedSaveFailure) return;
            _loggedSaveFailure = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[RoleScales] Save failed; retrying: " + e.Message);
        }
    }

    internal static void Tick()
    {
        int frame = Il2CppFastRead.FrameCount();
        if (SavePending && frame >= _nextSaveFrame) Save();
        if (Units.Count == 0 || frame < _nextPruneFrame) return;
        _nextPruneFrame = frame + 600;
        VisitTracked(null, reconcile: false);
    }

    internal static void RefreshWorld()
    {
        VisitTracked(null, reconcile: true);
        _nextCountFrame = 0;
    }

    internal static void RefreshCounts()
    {
        int frame = Il2CppFastRead.FrameCount();
        if (frame < _nextCountFrame) return;
        _nextCountFrame = frame + 24;
        VisitTracked(null, reconcile: false, count: true);
    }

    internal static int Count(string key)
    {
        if (key == CourierKey) return _courierViewAlive?.Invoke() == true ? 1 : 0;
        return Counts.TryGetValue(key, out int count) ? count : 0;
    }

    internal static bool TryGetSampleSprite(string key, out Sprite sprite, out bool confirmedStanding)
    {
        const int poseCandidates = 8;
        int sampled = 0;
        sprite = null;
        confirmedStanding = false;
        foreach (Unit unit in Units.Values)
        {
            if (unit.Entry?.Key != key) continue;
            try
            {
                if (unit.Root == null || !unit.Root.activeInHierarchy || unit.Target == null
                    || unit.Target.GetInstanceID() != unit.Id
                    || (!ReferenceEquals(unit.Actor, null) && unit.Actor == null)) continue;
                Damageable damageable = unit.Root.GetComponent<Damageable>();
                if (damageable != null && damageable.isDead) continue;
                Sprite candidate = RolePortraitCache.FindSprite(unit.Root, live: true);
                if (candidate == null) continue;
                string pose = candidate.name;
                if (IsTransientPose(pose)) continue;
                if (!string.IsNullOrEmpty(pose) && (pose.Contains("idle", StringComparison.OrdinalIgnoreCase)
                    || pose.Contains("stand", StringComparison.OrdinalIgnoreCase)))
                {
                    sprite = candidate;
                    confirmedStanding = true;
                    return true;
                }
                sprite ??= candidate;
                if (++sampled >= poseCandidates) break;
            }
            catch (Exception e) { ReportNativeFailure(e); }
        }
        return sprite != null;
    }

    private static bool IsTransientPose(string pose) =>
        !string.IsNullOrEmpty(pose) && (
            pose.Contains("slash", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("attack", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("die", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("death", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("dead", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("hurt", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("hit", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("jump", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("fall", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("swim", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("sleep", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("smoke", StringComparison.OrdinalIgnoreCase)
            || pose.Contains("vanish", StringComparison.OrdinalIgnoreCase));

    internal static float DefaultY(RoleScaleEntry entry, int biome) =>
        LiveDefaults.TryGetValue(entry.Key, out float y) ? y : entry.DefaultForWorld(biome);

    internal static void Track(Behaviour actor, string variant = null)
    {
        if (actor == null) return;
        try { Track(actor.gameObject, actor, variant); }
        catch (Exception e) { ReportNativeFailure(e); }
    }

    internal static void BeforeEnable(Behaviour actor)
    {
        if (!HasOverrides || actor == null) return;
        try
        {
            Transform target = actor.transform;
            if (target == null || !Units.TryGetValue(target.Pointer, out var unit)
                || !unit.OverrideApplied || unit.Id != target.GetInstanceID()) return;
            // Drop the previous activation's override before native and legacy
            // OnEnable writers establish the new default on a reused root.
            GreekScaleScope.ClearCustomRoleY(target);
            unit.OverrideApplied = false;
            unit.Mover = null;
        }
        catch (Exception e) { ReportNativeFailure(e); }
    }

    private static void TrackKnightStyle(Knight knight, int style) =>
        Track(knight, (uint)style < KnightStyles.Length ? KnightStyles[style] : null);

    private static void TrackFollower(Archer archer) => Track(archer);

    private static void TrackAssistant(GameObject root, string actorName)
    {
        try
        {
            int appearanceStart = actorName.IndexOf('_', PatchEconomy_BankAssistants.ASSISTANT_PREFIX.Length) + 1;
            if (appearanceStart <= 0 || appearanceStart >= actorName.Length) return;
            string appearance = actorName.Substring(appearanceStart);
            int suffixStart = appearance.IndexOfAny(new[] { '(', ' ' });
            if (suffixStart >= 0) appearance = appearance.Substring(0, suffixStart);
            string variant = appearance switch
            {
                "banker_egypt" or "banker_desert" => "assistant.egypt",
                "banker_norselands" or "banker_dwarf" => "assistant.norse",
                "banker_greece" => "assistant.greece",
                "banker" or "banker_royal" => "assistant.medieval",
                "banker_deadlands" => "assistant.deadlands",
                "banker_bamboo" or "banker_eastern" => "assistant.shogun",
                _ => null
            };
            if (variant != null) Track(root, null, variant);
        }
        catch (Exception e) { ReportNativeFailure(e); }
    }

    private static void Track(GameObject root, Behaviour actor, string variant)
    {
        if (_store == null || root == null || !root.activeInHierarchy || !root.scene.IsValid()) return;
        Transform target = root.transform;
        if (target == null || target.Pointer == IntPtr.Zero) return;
        IntPtr pointer = target.Pointer;
        int id = target.GetInstanceID();
        if (!Units.TryGetValue(pointer, out var unit) || unit.Id != id)
        {
            unit = new Unit { Target = target, Root = root, Id = id };
            Units[pointer] = unit;
        }

        unit.Actor = actor;
        unit.Variant = actor is Knight ? null : variant;
        Reconcile(unit, Classify(unit, CurrentBiome(), knightStyle: actor is Knight ? variant : null), force: true);
        _nextCountFrame = 0;
    }

    private static void VisitTracked(string changedKey, bool reconcile, bool count = false)
    {
        int biome;
        try { biome = CurrentBiome(); }
        catch (Exception e) { ReportNativeFailure(e); return; }

        if (count)
        {
            Counts.Clear();
            LiveDefaults.Clear();
        }
        foreach (var pair in Units)
        {
            Unit unit = pair.Value;
            try
            {
                if (unit.Target == null || unit.Root == null || unit.Target.GetInstanceID() != unit.Id)
                {
                    Retired.Add(pair.Key);
                    continue;
                }
                // Some remote actors and mod-controlled carriers disable the
                // native controller while the rendered root remains active.
                if (!unit.Root.activeInHierarchy
                    || (!ReferenceEquals(unit.Actor, null) && unit.Actor == null))
                {
                    if (unit.OverrideApplied) GreekScaleScope.ClearCustomRoleY(unit.Target);
                    Retired.Add(pair.Key);
                    continue;
                }
                RoleScaleEntry entry = Classify(unit, biome);
                Reconcile(unit, entry, reconcile && (changedKey == null || changedKey == entry?.Key));
                if (count && entry != null)
                {
                    Counts.TryGetValue(entry.Key, out int total);
                    Counts[entry.Key] = total + 1;
                    if (!unit.OverrideApplied && entry.Group != RoleScaleGroup.ModArt && entry.Key != HeavyShieldKey
                        && !LiveDefaults.ContainsKey(entry.Key))
                    {
                        float y = unit.Target.localScale.y;
                        if (float.IsFinite(y) && y > 0f) LiveDefaults.Add(entry.Key, y);
                    }
                }
            }
            catch (Exception e) { ReportNativeFailure(e); }
        }
        foreach (IntPtr pointer in Retired) Units.Remove(pointer);
        Retired.Clear();
    }

    private static void Reconcile(Unit unit, RoleScaleEntry entry, bool force)
    {
        if (!force && unit.Entry == entry) return;
        unit.Entry = entry;
        if (entry != null && entry.Group != RoleScaleGroup.ModArt && _store.TryGet(entry.Key, out float y))
        {
            if (unit.Mover == null) unit.Mover = unit.Root.GetComponent<Mover>();
            GreekScaleScope.ApplyCustomRoleY(unit.Target, unit.Mover, y);
            unit.OverrideApplied = true;
        }
        else if (unit.OverrideApplied)
        {
            GreekScaleScope.ClearCustomRoleY(unit.Target);
            unit.OverrideApplied = false;
        }
    }

    private static RoleScaleEntry Classify(Unit unit, int biome, string knightStyle = null)
    {
        if (unit.Actor is Archer archer) return ClassifyArcher(archer, biome, unit.Entry);
        if (unit.Actor is Knight && !unit.Root.CompareTag("Knight")) return null;
        string world = RoleScaleCatalog.WorldKey(biome);
        string key = unit.Actor switch
        {
#if KTC_GAME_248 || KTC_GAME_250
            ShadufWorker => "shaduf.egypt",
            JavelinThrower => "javelin.egypt",
#endif
            Worker => HasName(unit.Root, "norselands") ? "worker.norse" : VariantKey("worker", world),
            WarriorPeasant => "peasant.norse",
            Peasant => HasName(unit.Root, "norselands") || unit.Root.GetComponent<WarriorPeasant>() != null
                ? "peasant.norse" : VariantKey("peasant", world),
            Farmer => VariantKey("farmer", world),
            Pikeman => VariantKey("pikeman", world),
            Ninja ninja => (unit.Variant == "ninja.fisher" || (unit.Variant == null && ninja._isFisher))
                ? "ninja.fisher" : "ninja.attack",
            Berserker => unit.Root.CompareTag("BerserkerLeader") || HasName(unit.Root, "Leader")
                ? "berserker.leader" : "berserker.normal",
            Knight knight => VariantKey("knight", knightStyle ?? ResolvedStyle(knight) ?? NativeStyle(world)),
            WarriorGhostLeader or WarriorGhost => GhostRole(unit.Root),
            Banker => VariantKey("banker", world),
            Hermit hermit => HermitRole(hermit.Type),
            Dog => "pet.dog",
            Cat => HasName(unit.Root, "Cat_egypt") ? "pet.cat_egypt" : "pet.cat_norse",
            Deer => "animal.deer",
            _ => unit.Variant
        };
        // Activation can precede the native biome getter becoming readable.
        return biome < 0 && key == null ? unit.Entry : RoleScaleCatalog.Find(key);
    }

    private static RoleScaleEntry ClassifyArcher(Archer archer, int biome, RoleScaleEntry previous)
    {
        if (HeroArcherRuntime.IsHero(archer)) return RoleScaleCatalog.Find(HeroKey);
        if (MusketeerRuntime.IsMusketeer(archer)) return RoleScaleCatalog.Find(MusketeerKey);
        if (IsHeavyShield(archer)) return RoleScaleCatalog.Find(HeavyShieldKey);
        if (PatchRoles_Crossbowman.IsCrossbowman(archer)) return RoleScaleCatalog.Find("crossbowman");
        string style = ResolvedStyle(archer._knight);
        if (style != null)
        {
            if (PatchRoles_NorseSquad.IsNorseArcherInstance(archer)) style = "norse";
            return RoleScaleCatalog.Find(VariantKey("follower", style));
        }
        if (biome < 0 && previous?.Key.StartsWith("archer.", StringComparison.Ordinal) == true) return previous;
        return RoleScaleCatalog.Find(VariantKey("archer", RoleScaleCatalog.WorldKey(biome)));
    }

    private static bool IsHeavyShield(Archer archer) => !archer.enabled && HeavyShieldRuntime.IsControlled(archer);

    private static string VariantKey(string role, string variant) => variant == null ? null : role + "." + variant;
    private static string NativeStyle(string world) => world == "europe" ? "medieval" : world;
    private static string ResolvedStyle(Knight knight) =>
        knight != null && PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int index)
            ? KnightStyles[index] : null;

    private static bool HasName(GameObject root, string text) =>
        root.name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

    private static string GhostRole(GameObject root)
    {
        if (HasName(root, "Anubis_Warrior_egypt")) return "summon.anubis_egypt";
        if (HasName(root, "Greece")) return "summon.ghost_greece";
        return HasName(root, "Norse") ? "summon.ghost_norse" : null;
    }

    private static string HermitRole(Hermit.HermitType type) => type switch
    {
        Hermit.HermitType.Baker => "hermit.baker",
        Hermit.HermitType.Horn => "hermit.horn",
        Hermit.HermitType.Horse => "hermit.horse",
        Hermit.HermitType.Ballista => "hermit.ballista",
        Hermit.HermitType.Knight => "hermit.knight",
        Hermit.HermitType.Fire => "hermit.fire",
        _ => null
    };

    private static void ReportNativeFailure(Exception e)
    {
        if (_loggedNativeFailure) return;
        _loggedNativeFailure = true;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[RoleScales] Actor unavailable: " + e.GetType().Name);
    }
}

[HarmonyPatch]
internal static class RoleScaleHooks
{
    [HarmonyPatch(typeof(Worker), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseWorker(Worker __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Worker), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableWorker(Worker __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Peasant), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReusePeasant(Peasant __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Peasant), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnablePeasant(Peasant __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(WarriorPeasant), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseWarriorPeasant(WarriorPeasant __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(WarriorPeasant), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableWarriorPeasant(WarriorPeasant __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Farmer), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseFarmer(Farmer __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Farmer), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableFarmer(Farmer __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Archer), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseArcher(Archer __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Archer), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableArcher(Archer __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Pikeman), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReusePikeman(Pikeman __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Pikeman), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnablePikeman(Pikeman __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Ninja), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseNinja(Ninja __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Ninja), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableNinja(Ninja __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Berserker), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseBerserker(Berserker __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Berserker), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableBerserker(Berserker __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Knight), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseKnight(Knight __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Knight), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableKnight(Knight __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(WarriorGhostLeader), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseWarriorGhostLeader(WarriorGhostLeader __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(WarriorGhostLeader), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableWarriorGhostLeader(WarriorGhostLeader __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(WarriorGhost), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseWarriorGhost(WarriorGhost __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(WarriorGhost), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableWarriorGhost(WarriorGhost __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Banker), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseBanker(Banker __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Banker), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableBanker(Banker __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Hermit), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseHermit(Hermit __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Hermit), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableHermit(Hermit __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Dog), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseDog(Dog __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Dog), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableDog(Dog __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Cat), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseCat(Cat __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Cat), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableCat(Cat __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Deer), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseDeer(Deer __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(Deer), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableDeer(Deer __instance) => RoleScaleRuntime.Track(__instance);

#if KTC_GAME_248 || KTC_GAME_250
    [HarmonyPatch(typeof(ShadufWorker), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseShadufWorker(ShadufWorker __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(ShadufWorker), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableShadufWorker(ShadufWorker __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(JavelinThrower), "OnEnable")]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void ReuseJavelinThrower(JavelinThrower __instance) => RoleScaleRuntime.BeforeEnable(__instance);

    [HarmonyPatch(typeof(JavelinThrower), "OnEnable")]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void EnableJavelinThrower(JavelinThrower __instance) => RoleScaleRuntime.Track(__instance);
#endif

    [HarmonyPatch(typeof(Ninja), nameof(Ninja.OnStyleSwap))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void NinjaStyle(Ninja __instance, int isFisher) => TrackNinja(__instance, isFisher == 1);

    [HarmonyPatch(typeof(Ninja), nameof(Ninja.SetAnimation))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void NinjaAnimation(Ninja __instance, int animCode)
    {
        if (__instance != null && animCode == Ninja.APIsFisher && __instance._animator != null)
            TrackNinja(__instance, __instance._animator.GetBool(Ninja.APIsFisher));
    }

    [HarmonyPatch(typeof(Ninja), nameof(Ninja.Persistent_IBehaviour_ApplyData))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void NinjaApplyData(Ninja __instance)
    {
        if (__instance != null) TrackNinja(__instance, __instance._isFisher);
    }

    [HarmonyPatch(typeof(Ninja), nameof(Ninja.DeserializeFromData))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void NinjaDeserialize(Ninja __instance) => NinjaApplyData(__instance);

    private static void TrackNinja(Ninja ninja, bool fisher) =>
        RoleScaleRuntime.Track(ninja, fisher ? "ninja.fisher" : "ninja.attack");

    [HarmonyPatch(typeof(Archer), nameof(Archer.ConvertToSoldier))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void ArcherSoldier(Archer __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Archer), nameof(Archer.ConvertToHunter))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void ArcherHunter(Archer __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(CrossbowmanLifecycle), nameof(CrossbowmanLifecycle.Apply))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void CrossbowAssigned(Archer __0) => RoleScaleRuntime.Track(__0);

    [HarmonyPatch(typeof(CrossbowmanLifecycle), nameof(CrossbowmanLifecycle.Strip))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void CrossbowStripped(Archer __0) => RoleScaleRuntime.Track(__0);

    [HarmonyPatch(typeof(PatchRoles_Crossbowman), nameof(PatchRoles_Crossbowman.ApplySquadCrossbowPackage))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void DeadlandsFollowerAssigned(Archer __0) => RoleScaleRuntime.Track(__0);

    [HarmonyPatch(typeof(HeroArcherVisuals), nameof(HeroArcherVisuals.Apply))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void HeroAssigned(Archer __0) => RoleScaleRuntime.Track(__0);

    [HarmonyPatch(typeof(MusketeerVisuals), nameof(MusketeerVisuals.Apply))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void MusketeerAssigned(Archer __0) => RoleScaleRuntime.Track(__0);

    [HarmonyPatch(typeof(HeavyShieldRuntime), nameof(HeavyShieldRuntime.TryAttachCarrier))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void HeavyShieldAssigned(Archer __0) => RoleScaleRuntime.Track(__0);

    [HarmonyPatch(typeof(Managers), nameof(Managers.OnLevelLoaded))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void WorldLoaded() => RoleScaleRuntime.RefreshWorld();
}

[HarmonyPatch(typeof(HeavyShieldActorVisuals), "CopyLook")]
internal static class RoleScaleHeavyShieldVisualPatch
{
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> KeepCustomY(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo setter = AccessTools.PropertySetter(typeof(Transform), nameof(Transform.localScale));
        MethodInfo scale = AccessTools.DeclaredMethod(typeof(RoleScaleHeavyShieldVisualPatch), nameof(ApplyY));
        foreach (var code in instructions)
        {
            // CopyLook deliberately cancels inherited root scale on the shield's own
            // sprite. Carry the role Y through that existing absolute assignment.
            if (code.Calls(setter)) yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call, scale);
            yield return code;
        }
    }

    private static Vector3 ApplyY(Vector3 value)
    {
        value.y *= RoleScaleRuntime.Multiplier(RoleScaleRuntime.HeavyShieldKey);
        return value;
    }
}
#endif

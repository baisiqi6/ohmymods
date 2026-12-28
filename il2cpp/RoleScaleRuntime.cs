using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
#if BIE
using BepInEx.Configuration;
#endif
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class RoleScaleRuntime
{
    internal const string HeroKey = "mod.hero_archer";
    internal const string MusketeerKey = "mod.musketeer";
    internal const string MetroTrooperKey = "mod.metro_trooper";
    internal const string MetroEngineerKey = "mod.metro_engineer";
    internal const string CourierKey = "mod.coin_courier";
    internal const string FarmPigeonKey = "mod.farm_pigeon";
    internal const string FarmAlbatrossKey = "mod.farm_albatross";
    internal const string HeavyShieldKey = "mod.heavy_shield";

    internal const string MercSultanKey = "mod.merc_sultan";
    internal const string MercCrossbowKey = "mod.merc_crossbow";
    internal const string MercGeneralKey = "mod.merc_general";
    internal const string MercMusketeerKey = "mod.merc_musketeer";
    internal const string MercSamuraiKey = "mod.merc_samurai";

    internal static string MercKey(ForeignMercenaryKind kind) => kind switch
    {
        ForeignMercenaryKind.SultanCannoneer => MercSultanKey,
        ForeignMercenaryKind.HeavyCrossbow => MercCrossbowKey,
        ForeignMercenaryKind.EasternGeneral => MercGeneralKey,
        ForeignMercenaryKind.LineMusketeer => MercMusketeerKey,
        ForeignMercenaryKind.SengokuSamurai => MercSamuraiKey,
        _ => null
    };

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

#if BIE
    internal static void Initialize(ConfigFile config)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(config.ConfigFilePath));
        InitializeStore(directory);
    }
#endif

#if ANDROID
    internal static void Initialize() =>
        InitializeStore(Path.Combine(ModDataPaths.ConfigPath, "KingdomEnhancedMod"), "role-scales.v1.json");

    internal static void OnDeinitialize()
    {
        PatchRoles_KnightStyle.KnightScaleApplied -= TrackKnightStyle;
        PatchRoles_KnightStyle.FollowerScaleApplied = null;
        PatchEconomy_BankAssistants.AssistantScaleApplied = null;
        CrossbowmanLifecycle.RoleScaleChanged = null;
        PatchRoles_Crossbowman.SquadCrossbowChanged = null;
        HeroArcherVisuals.RoleScaleChanged = null;
        MusketeerVisuals.RoleScaleChanged = null;
        HeavyShieldRuntime.RoleScaleChanged = null;
        HeroArcherMotion.ScaleMultiplierProvider = null;
        MusketeerAtlas.ScaleMultiplierProvider = null;
        MetroOutpostVisuals.TrooperScaleProvider = null;
        MetroOutpostVisuals.EngineerScaleProvider = null;
        CoinCourierVisuals.ScaleMultiplierProvider = null;
        FarmMailboxRuntime.ScaleMultiplierProvider = null;
        HeavyShieldActorVisuals.ScaleMultiplierProvider = null;
        ForeignMercenaryVisuals.ScaleMultiplierProvider = null;
        _courierViewAlive = null;

        try
        {
            if (SavePending) Save();
        }
        finally
        {
            foreach (Unit unit in Units.Values)
            {
                if (!unit.OverrideApplied) continue;
                try
                {
                    if (Il2CppFastRead.IsLive(unit.Target) && Il2CppFastRead.InstanceId(unit.Target) == unit.Id)
                        GreekScaleScope.ClearCustomRoleY(unit.Target);
                }
                catch (Exception e) { ReportNativeFailure(e); }
            }
            Units.Clear();
            Retired.Clear();
            Counts.Clear();
            LiveDefaults.Clear();
            _store = null;
            _nextCountFrame = _nextPruneFrame = _nextSaveFrame = 0;
            _loggedNativeFailure = _loggedSaveFailure = false;
        }
    }
#endif

    private static void InitializeStore(string directory, string fileName = RoleScaleStore.FileName)
    {
        _store = new RoleScaleStore(Path.Combine(directory, fileName));
        if (_store.LoadError != null)
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[RoleScales] Load failed: " + _store.LoadError.Message);

        PatchRoles_KnightStyle.KnightScaleApplied -= TrackKnightStyle;
        PatchRoles_KnightStyle.KnightScaleApplied += TrackKnightStyle;
        PatchRoles_KnightStyle.FollowerScaleApplied = TrackArcher;
        PatchEconomy_BankAssistants.AssistantScaleApplied = TrackAssistant;
        CrossbowmanLifecycle.RoleScaleChanged = TrackArcher;
        PatchRoles_Crossbowman.SquadCrossbowChanged = TrackArcher;
        HeroArcherVisuals.RoleScaleChanged = TrackArcher;
        MusketeerVisuals.RoleScaleChanged = TrackArcher;
        HeavyShieldRuntime.RoleScaleChanged = TrackArcher;
        HeroArcherMotion.ScaleMultiplierProvider = static () => Multiplier(HeroKey);
        MusketeerAtlas.ScaleMultiplierProvider = static () => Multiplier(MusketeerKey);
        ForeignMercenaryVisuals.ScaleMultiplierProvider = static kind => Multiplier(MercKey(kind));
        MetroOutpostVisuals.TrooperScaleProvider = static () => Multiplier(MetroTrooperKey);
        MetroOutpostVisuals.EngineerScaleProvider = static () => Multiplier(MetroEngineerKey);
        CoinCourierVisuals.ScaleMultiplierProvider = static () => Multiplier(CourierKey);
        FarmMailboxRuntime.ScaleMultiplierProvider = static style =>
            Multiplier(FarmMailboxPolicy.IsAlbatrossStyle(style) ? FarmAlbatrossKey : FarmPigeonKey);
        HeavyShieldActorVisuals.ScaleMultiplierProvider = static () => Multiplier(HeavyShieldKey);
#if MONO
        _courierViewAlive = (Func<bool>)AccessTools.DeclaredMethod(typeof(CoinCourierRuntime), "ViewAlive")
            ?.CreateDelegate(typeof(Func<bool>));
#else
        _courierViewAlive = AccessTools.DeclaredMethod(typeof(CoinCourierRuntime), "ViewAlive")
            ?.CreateDelegate<Func<bool>>();
#endif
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
#if BIE && IL2CPP
        int frame = FrameWorldContext.FrameCount;
#else
        int frame = Il2CppFastRead.FrameCount();
#endif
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
        if (key == MetroTrooperKey) return PatchWorld_MetroOutpost.CountLive(MetroRole.Trooper);
        if (key == MetroEngineerKey) return PatchWorld_MetroOutpost.CountLive(MetroRole.Engineer);
        if (key == MercSultanKey) return PatchRoles_ForeignMercenaries.CountLive(ForeignMercenaryKind.SultanCannoneer);
        if (key == MercCrossbowKey) return PatchRoles_ForeignMercenaries.CountLive(ForeignMercenaryKind.HeavyCrossbow);
        if (key == MercGeneralKey) return PatchRoles_ForeignMercenaries.CountLive(ForeignMercenaryKind.EasternGeneral);
        if (key == MercMusketeerKey) return PatchRoles_ForeignMercenaries.CountLive(ForeignMercenaryKind.LineMusketeer);
        if (key == MercSamuraiKey) return PatchRoles_ForeignMercenaries.CountLive(ForeignMercenaryKind.SengokuSamurai);
        if (key == CourierKey) return _courierViewAlive?.Invoke() == true ? 1 : 0;
        if (key == FarmPigeonKey) return FarmMailboxRuntime.CountLiveSpecies(albatross: false);
        if (key == FarmAlbatrossKey) return FarmMailboxRuntime.CountLiveSpecies(albatross: true);
        return Counts.TryGetValue(key, out int count) ? count : 0;
    }

#if !ANDROID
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
                if (!Il2CppFastRead.IsLive(unit.Root) || !Il2CppFastRead.ActiveInHierarchy(unit.Root)
                    || !Il2CppFastRead.IsLive(unit.Target) || Il2CppFastRead.InstanceId(unit.Target) != unit.Id
                    || (!ReferenceEquals(unit.Actor, null) && !Il2CppFastRead.IsLive(unit.Actor))) continue;
                Damageable damageable = Il2CppFastRead.ComponentLookupOnRoot<Damageable>(unit.Target);
                if (Il2CppFastRead.IsLive(damageable) && Il2CppFastRead.DamageableIsDead(damageable)) continue;
                Sprite candidate = RolePortraitCache.FindSprite(unit.Root, live: true);
                if (candidate == null) continue;
                string pose = candidate.name;
                if (RolePortraitLayout.IsTransientPose(pose)) continue;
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
#endif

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

    private static void TrackArcher(Archer archer) => Track(archer);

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
                if (!Il2CppFastRead.IsLive(unit.Target) || !Il2CppFastRead.IsLive(unit.Root)
                    || Il2CppFastRead.InstanceId(unit.Target) != unit.Id)
                {
                    Retired.Add(pair.Key);
                    continue;
                }
                // Some remote actors and mod-controlled carriers disable the
                // native controller while the rendered root remains active.
                if (!Il2CppFastRead.ActiveInHierarchy(unit.Root)
                    || (!ReferenceEquals(unit.Actor, null) && !Il2CppFastRead.IsLive(unit.Actor)))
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
                        float y = Il2CppFastRead.LocalScale(unit.Target).y;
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
            if (!Il2CppFastRead.IsLive(unit.Mover)) unit.Mover = unit.Root.GetComponent<Mover>();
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
            WarriorGhostLeader => GhostLeaderRole(unit.Root),
            WarriorGhost => GhostArcherRole(unit.Root),
            Banker => VariantKey("banker", world),
            Hermit hermit => HermitRole(hermit.Type),
            Dog => "pet.dog",
            Cat cat => CatRole(cat, unit.Root, world, unit.Entry),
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
#if ANDROID
            if (PatchRoles_NorseSquad.TryGetNorseArcherIdentity(archer, out bool isNorse) && isNorse) style = "norse";
#else
            if (PatchRoles_NorseSquad.IsNorseArcherInstance(archer)) style = "norse";
#endif
            return RoleScaleCatalog.Find(VariantKey("follower", style));
        }
        if (biome < 0 && previous?.Key.StartsWith("archer.", StringComparison.Ordinal) == true) return previous;
        return RoleScaleCatalog.Find(VariantKey("archer", RoleScaleCatalog.WorldKey(biome)));
    }

    private static bool IsHeavyShield(Archer archer) => !Il2CppFastRead.BehaviourEnabled(archer) && HeavyShieldRuntime.IsControlled(archer);

    private static string VariantKey(string role, string variant) => variant == null ? null : role + "." + variant;
    private static string NativeStyle(string world) => world == "europe" ? "medieval" : world;
    private static string ResolvedStyle(Knight knight) =>
        Il2CppFastRead.IsLive(knight) && PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int index)
            ? KnightStyles[index] : null;

    private static bool HasName(GameObject root, string text) =>
        root.name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

    private static string GhostLeaderRole(GameObject root)
    {
        if (HasName(root, "Anubis_Warrior_egypt")) return "summon.anubis_egypt";
        if (HasName(root, "Greece")) return "summon.ghost_knight_greece";
        return HasName(root, "Norse") ? "summon.ghost_knight_norse" : null;
    }

    private static string GhostArcherRole(GameObject root) =>
        HasName(root, "Greece") ? "summon.ghost_archer_greece"
        : HasName(root, "Norse") ? "summon.ghost_archer_norse" : null;

    private static string CatRole(Cat cat, GameObject root, string world, RoleScaleEntry previous)
    {
        string breed = PatchWorld_FarmCats.BreedOf(root);
        if (breed == PatchWorld_FarmCats.EgyptCatName) return "pet.cat_egypt";
        if (breed == PatchWorld_FarmCats.NorseCatName) return "pet.cat_norse";

        // Farm spawning can rename the root after native OnEnable.
        Animator animator = cat.animator;
        RuntimeAnimatorController controller = Il2CppFastRead.IsLive(animator) ? animator.runtimeAnimatorController : null;
        string name = Il2CppFastRead.IsLive(controller) ? controller.name : null;
        if (HasMarker(name, "egypt")) return "pet.cat_egypt";
        if (HasMarker(name, "norse")) return "pet.cat_norse";

#if ANDROID
        SpriteRenderer sr = root.GetComponent<SpriteRenderer>() ?? root.GetComponentInChildren<SpriteRenderer>();
        Sprite sprite = Il2CppFastRead.IsLive(sr) ? sr.sprite : null;
#else
        Sprite sprite = RolePortraitCache.FindSprite(root, live: true);
#endif
        name = Il2CppFastRead.IsLive(sprite) ? sprite.name : null;
        if (HasMarker(name, "egypt")) return "pet.cat_egypt";
        if (HasMarker(name, "norse")) return "pet.cat_norse";

        if (previous?.Key is "pet.cat_egypt" or "pet.cat_norse") return previous.Key;
        return world == "egypt" ? "pet.cat_egypt" : "pet.cat_norse";
    }

    private static bool HasMarker(string name, string marker) =>
        name?.Contains(marker, StringComparison.OrdinalIgnoreCase) == true;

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

#if MONO
    [HarmonyPatch]
    private static class NinjaApplyDataPatch
    {
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveExplicitInterfaceMethod(typeof(Ninja), typeof(Persistent.IBehaviour), "ApplyData");

        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void NinjaApplyData(Ninja __instance)
        {
            if (__instance != null) TrackNinja(__instance, __instance._isFisher);
        }
    }
#else
    [HarmonyPatch(typeof(Ninja), nameof(Ninja.Persistent_IBehaviour_ApplyData))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void NinjaApplyData(Ninja __instance)
    {
        if (__instance != null) TrackNinja(__instance, __instance._isFisher);
    }
#endif

    [HarmonyPatch(typeof(Ninja), nameof(Ninja.DeserializeFromData))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
#if MONO
    private static void NinjaDeserialize(Ninja __instance) { if (__instance != null) TrackNinja(__instance, __instance._isFisher); }
#else
    private static void NinjaDeserialize(Ninja __instance) => NinjaApplyData(__instance);
#endif

    private static void TrackNinja(Ninja ninja, bool fisher) =>
        RoleScaleRuntime.Track(ninja, fisher ? "ninja.fisher" : "ninja.attack");

    [HarmonyPatch(typeof(Archer), nameof(Archer.ConvertToSoldier))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void ArcherSoldier(Archer __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Archer), nameof(Archer.ConvertToHunter))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void ArcherHunter(Archer __instance) => RoleScaleRuntime.Track(__instance);

    [HarmonyPatch(typeof(Managers), nameof(Managers.OnLevelLoaded))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void WorldLoaded() => RoleScaleRuntime.RefreshWorld();
}

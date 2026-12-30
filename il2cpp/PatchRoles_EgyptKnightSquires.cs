#if (!ANDROID && BIE) || (ANDROID && (KTC_GAME_248 || KTC_GAME_250))
using System;
using System.Collections.Generic;
using System.Text.Json;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
#if ANDROID
using DeleteCampaignRoutine = Il2Cpp.GlobalSaveData.__TryDeleteCampaign_d__94;
#elif !MONO
#if KTC_GAME_243 || KTC_GAME_248 || KTC_GAME_250
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__94;
#else
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__91;
#endif
#endif
using Policy = KingdomEnhancedMod.EgyptKnightSquiresPolicy;

namespace KingdomEnhancedMod;

internal static class PatchRoles_EgyptKnightSquires
{
    private const int EgyptBiome = 6;
    private const int GrabCoinState = 4;
    private const int MoveToEmbarkState = 7;
    private const int StandState = 9;

    private sealed class Legion
    {
        internal readonly Knight Master;
        internal readonly int ArcherBaseline;
        internal readonly Escort[] Escorts = new Escort[Policy.EscortLimit];
        internal float NextRecruitment;

        internal Legion(Knight master)
        {
            Master = master;
            ArcherBaseline = master._maxArchers;
        }
    }

    private sealed class Escort
    {
        internal readonly Knight Knight;
        internal Visual Visual;
        internal readonly int ArcherBaseline, CapacityBaseline;
        internal readonly bool CanGrabCoins, AllowCollect;
        internal Legion Legion;
        internal int Slot;
        internal bool Female, Retiring;

        internal Escort(Knight knight)
        {
            Knight = knight;
            ArcherBaseline = knight._maxArchers;
            var wallet = knight._wallet;
            CapacityBaseline = wallet.TotalCapacity;
            CanGrabCoins = wallet.CanGrabCoins;
            AllowCollect = wallet.AllowCollect;
        }

        internal void Restore()
        {
            Visual?.Restore();
            Knight._maxArchers = ArcherBaseline;
            var wallet = Knight._wallet;
            wallet.TotalCapacity = CapacityBaseline;
            wallet.CanGrabCoins = CanGrabCoins;
            wallet.AllowCollect = AllowCollect;
        }
    }

    // Both peers use the same controller lookup and restore the same set of visual fields.
    internal sealed class Visual
    {
        private readonly Knight _knight;
        private readonly Animator _animator;
        private readonly GenderAnimatorSelector _gender;
        private readonly RuntimeAnimatorController _controller, _original;
        private readonly Color _primary, _secondary;
#if !ANDROID
        private readonly Color _recolorA, _recolorB, _recolorC;
#endif

        internal Visual(Knight knight)
        {
            _knight = knight;
            _animator = knight._animator;
            _gender = knight.GetComponent<GenderAnimatorSelector>();
            _original = _gender != null ? _gender._originalAnimatorController : null;
            _controller = _animator != null ? _animator.runtimeAnimatorController : null;
            _primary = knight._character.outfitColor;
            _secondary = knight._character.outfitSecondaryColor;
#if !ANDROID
            var sprite = knight._spriteFX;
            _recolorA = sprite.recolorA;
            _recolorB = sprite.recolorB;
            _recolorC = sprite.recolorC;
#endif
        }

        internal void Apply(Knight master, bool female)
        {
            var controller = female ? _femaleController : _maleController;
            if (_animator != null && controller != null && _animator.runtimeAnimatorController != controller)
                _animator.runtimeAnimatorController = controller;

            var character = _knight._character;
            Color primary = master.primaryColor;
            Color secondary = master.secondaryColor;
            if (character.outfitColor != primary)
                character.PickOutfitColor("Squire", new Il2CppSystem.Nullable<Color>(primary));
            if (character.outfitSecondaryColor != secondary) character.outfitSecondaryColor = secondary;
            if (!female && _gender != null && controller != null && _gender._originalAnimatorController != controller)
                _gender._originalAnimatorController = controller;
#if !ANDROID
            var sprite = _knight._spriteFX;
            sprite.recolorA = primary;
            sprite.recolorB = _knight.useSkinColorForRecolorB ? character.skinColor : secondary;
            sprite.recolorC = secondary;
#endif
        }

        internal void Animate(bool blocking, bool retreating)
        {
            if (_animator == null) return;
            _animator.SetBool(Knight.APBlock, blocking);
            _animator.SetBool(Knight.APRetreat, retreating);
        }

        internal void Restore()
        {
            if (_knight == null) return;
            Animate(false, false);
            if (_animator != null) _animator.runtimeAnimatorController = _controller;
            if (_gender != null) _gender._originalAnimatorController = _original;
            var character = _knight._character;
            if (character != null)
            {
                character.outfitColor = _primary;
                character.outfitSecondaryColor = _secondary;
            }
#if !ANDROID
            var sprite = _knight._spriteFX;
            if (sprite != null)
            {
                sprite.recolorA = _recolorA;
                sprite.recolorB = _recolorB;
                sprite.recolorC = _recolorC;
            }
#endif
        }
    }

    private sealed class IslandLoad
    {
        internal readonly Dictionary<string, Policy.SavedEscort> Index = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Knight> Masters = new(StringComparer.Ordinal);
        internal readonly List<(Escort Escort, Policy.SavedEscort Binding)> Escorts = new();
    }

    private sealed class IslandSave
    {
        internal readonly Dictionary<IntPtr, string> Ids = new();
    }

    private sealed record Voyage(int Land, SailAwayGroup Group, int[] KnightCoins, Policy.CarriedMaster[] Masters);

    private sealed class CarrySpawn
    {
        internal Voyage Voyage;
        internal readonly List<Knight> Masters = new();
    }

    private static readonly Dictionary<IntPtr, Peasant> Peasants = new();
    private static readonly Dictionary<IntPtr, Legion> Legions = new();
    private static readonly Dictionary<IntPtr, Escort> Escorts = new();
    private static readonly Dictionary<IntPtr, Knight> PendingCarryMasters = new();
    private static readonly List<Escort> PendingDemotes = new();
    private static readonly List<Legion> PatrolScratch = new();
    private static IslandLoad _pendingIslandLoad;
    private static string _cachedVoyageKey;
    private static Voyage _cachedVoyage;
    private static RuntimeAnimatorController _maleController, _femaleController;
    private static bool _unloading, _registered;
    private static float _nextControllerProbe, _nextMaintenance;

    [ThreadStatic] private static bool _spawningEscort;
    [ThreadStatic] private static bool _scopedKnightStat;
    [ThreadStatic] private static bool _forwardingDamage;
    [ThreadStatic] private static bool _assigningStowaway;
    [ThreadStatic] private static IslandSave _saving;
    [ThreadStatic] private static IslandLoad _loading;
    [ThreadStatic] private static CarrySpawn _carrySpawn;

    internal static void EnsureRegistered()
    {
        if (_registered) return;
        EgyptKnightSquiresNetwork.EnsureRegistered();
        EntityUpdateDispatch.ExternalKnightUpdatePrefix += BeforeKnightUpdate;
        EntityUpdateDispatch.ExternalKnightUpdatePostfix += AfterKnightUpdate;
        WorldConfigProfiles.EgyptKnightSquiresTick += Tick;
        _registered = true;
    }

    internal static void OnKnightStyleApplied(Knight knight, int style)
    {
        EnsureRegistered();
        if (_unloading || !NetworkBigBoss.HasWorldAuth) return;
        if (Policy.EligibleMaster(ModConfig.Enabled.Value, knight.CompareTag("Knight"), style,
                PatchRoles_KnightStyle.EgyptStyleIndex))
            GetLegion(knight);
        else if (!PendingCarryMasters.ContainsKey(knight.Pointer))
            OnKnightStripped(knight);
    }

    internal static void OnKnightStripped(Knight knight)
    {
        if (knight != null)
        {
            PendingCarryMasters.Remove(knight.Pointer);
            if (Legions.TryGetValue(knight.Pointer, out var legion))
                RetireLegion(legion);
        }
    }

    internal static void PatrolPass(Knight[] knights)
    {
        if (!NetworkBigBoss.HasWorldAuth || _unloading) return;
        ResolvePendingCarryMasters();
        foreach (var knight in knights)
        {
            if (Active(knight) && PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int style))
                OnKnightStyleApplied(knight, style);
        }
        FinishIslandLoad(stylesReady: true);
        ResolvePendingDemotes();
        MaintainLegions();
        EnsureControllers();
        foreach (var escort in Escorts.Values)
            if (!escort.Retiring && Alive(escort.Legion?.Master) && Active(escort.Knight))
                escort.Visual.Apply(escort.Legion.Master, escort.Female);
    }

    private static bool Active(Knight knight) => knight != null && knight.gameObject.activeInHierarchy;
    private static bool Alive(Knight knight) => Active(knight) && !knight._damageable.isDead;

    private static Legion GetLegion(Knight master)
    {
        if (!Legions.TryGetValue(master.Pointer, out var legion))
        {
            legion = new Legion(master);
            Legions.Add(master.Pointer, legion);
            master._maxArchers = Policy.ArcherCapacity(legion.ArcherBaseline, eligible: true);
        }
        return legion;
    }

    private static bool IsEligible(Legion legion)
    {
        var master = legion.Master;
        return ModConfig.Enabled.Value && Alive(master) && master.CompareTag("Knight");
    }

    private static bool MayAct(Knight knight)
        => Alive(knight) && !knight._character.inert && !knight._embarkee.IsEmbarked;

    private static void Tick()
    {
        try
        {
            if (!_unloading && NetworkBigBoss.HasWorldAuth)
            {
                ResolvePendingDemotes();
                if (Time.unscaledTime >= _nextMaintenance)
                {
                    _nextMaintenance = Time.unscaledTime + Policy.RecruitmentInterval;
                    FinishIslandLoad();
                    MaintainLegions();
                }
            }
            EgyptKnightSquiresNetwork.Tick();
        }
        catch (Exception e) { LogFailure("tick", e); }
    }

    private static void MaintainLegions()
    {
        ResolvePendingCarryMasters();
        PatrolScratch.Clear();
        PatrolScratch.AddRange(Legions.Values);
        foreach (var legion in PatrolScratch)
        {
            if (!IsEligible(legion))
            {
                RetireLegion(legion);
                continue;
            }
            foreach (var escort in legion.Escorts)
            {
                if (escort == null || (Alive(escort.Knight) && escort.Knight.CompareTag("Squire"))) continue;
                if (Active(escort.Knight)) RetireEscort(escort);
                else ForgetEscort(escort);
            }
            if (_pendingIslandLoad == null && _loading == null)
                Recruit(legion);
        }
        PatrolScratch.Clear();
    }

    private static void Recruit(Legion legion)
    {
        int slot = Policy.FreeSlot(legion.Escorts[0] != null, legion.Escorts[1] != null);
        var master = legion.Master;
        if (slot < 0 || Time.time < legion.NextRecruitment || !MayAct(master)
            || master._embarkee.EmbarkableTarget != null) return;

        legion.NextRecruitment = Time.time + Policy.RecruitmentInterval;
        var kingdom = Managers.Inst?.kingdom;
        if (kingdom == null) return;
        float masterX = master.transform.position.x;
        Peasant nearest = null;
        float bestDistance = float.PositiveInfinity;
        foreach (var peasant in Peasants.Values)
        {
            if (peasant == null || !peasant.gameObject.activeInHierarchy || !peasant.CompareTag("Peasant")
                || peasant._character.grabbed || peasant._character.inert || peasant._petrifiable.IsPetrified
                || peasant._stunState != Peasant.StunState.None || peasant._target != null
                || peasant.behaviour == null || peasant.behaviour.Cast<Coatsink.Common.Haglet>().latestGoto != 1) continue;

            float x = peasant.transform.position.x;
            float distance = Math.Abs(x - masterX);
            if (distance >= bestDistance || !Policy.IsSafeTerritory(kingdom.IsWithinWalls(x), x - kingdom.campfirePosition))
                continue;
            bestDistance = distance;
            nearest = peasant;
        }
        if (nearest == null) return;

        bool female = nearest.GetComponent<GenderSelector>()?.IsFemale == true;
        bool previous = _spawningEscort;
        _spawningEscort = true;
        try
        {
            var knight = nearest._character.Promote("Squire")?.GetComponent<Knight>();
            if (Active(knight) && knight.CompareTag("Squire"))
                Bind(PrepareEscort(knight), legion, slot, female, Policy.InitialCoins);
        }
        finally { _spawningEscort = previous; }
    }

    private static Escort PrepareEscort(Knight knight)
    {
        if (Escorts.TryGetValue(knight.Pointer, out var escort)) return escort;
        escort = new Escort(knight);
        Escorts.Add(knight.Pointer, escort);
        knight.shieldShop = null;
        knight._needsArmor = true;
        knight._targetArmor = null;
        knight._maxArchers = 0;
        var wallet = knight._wallet;
        wallet.TotalCapacity = Policy.CoinCapacity;
        wallet.CanGrabCoins = true;
        wallet.AllowCollect = true;
        foreach (var archer in UnitScanCache.GetArchers())
        {
            if (archer != null && archer._knight == knight)
                archer.RemoveFromKnight();
        }
        return escort;
    }

    private static void Bind(Escort escort, Legion legion, int slot, bool female, int? coins = null)
    {
        escort.Legion = legion;
        escort.Slot = slot;
        escort.Female = female;
        legion.Escorts[slot] = escort;
        var knight = escort.Knight;
        escort.Visual ??= new Visual(knight);
        knight.shieldShop = null;
        knight.side = legion.Master.side;
        if (coins.HasValue) knight._wallet.FastSetCurrency(CurrencyType.Coins, Policy.ClampCoins(coins.Value));
        EnsureControllers();
        escort.Visual.Apply(legion.Master, female);
    }

    private static void RetireLegion(Legion legion)
    {
        var master = legion.Master;
        Legions.Remove(master.Pointer);
        if (master != null)
            master._maxArchers = Policy.ArcherCapacity(legion.ArcherBaseline, eligible: false);
        if (_unloading || _loading != null || !NetworkBigBoss.HasWorldAuth) return;

        foreach (var escort in legion.Escorts)
            if (escort != null) RetireEscort(escort);
    }

    private static void RetireEscort(Escort escort)
    {
        if (escort.Retiring) return;
        escort.Retiring = true;
        var knight = escort.Knight;
        if (!Active(knight))
        {
            ForgetEscort(escort);
            return;
        }

        if (escort.Legion != null && escort.Legion.Escorts[escort.Slot] == escort)
            escort.Legion.Escorts[escort.Slot] = null;
        if (knight._embarkee.IsEmbarked)
        {
            // Disembark finishes via an async DOTween before OnDisembarkComplete runs.
            // Demoting synchronously here would fire that callback onto a recycled pooled Knight.
            knight._embarkee.Disembark();
            if (!PendingDemotes.Contains(escort)) PendingDemotes.Add(escort);
            return;
        }
        if (knight._embarkee.EmbarkableTarget != null) knight._embarkee.ClearEmbarkableTarget();
        if (!knight._damageable.isDead && knight.CompareTag("Squire"))
            knight._character.Demote(); // OnDisable restores baselines after native bookkeeping.
    }

    private static void ResolvePendingDemotes()
    {
        for (int i = PendingDemotes.Count - 1; i >= 0; i--)
        {
            var escort = PendingDemotes[i];
            var knight = escort.Knight;
            if (!Active(knight))
            {
                PendingDemotes.RemoveAt(i);
                ForgetEscort(escort);
                continue;
            }
            if (knight._embarkee.IsEmbarked) continue;
            PendingDemotes.RemoveAt(i);
            if (!knight._damageable.isDead && knight.CompareTag("Squire"))
                knight._character.Demote();
            else
            {
                escort.Restore();
                ForgetEscort(escort);
            }
        }
    }

    private static void ForgetEscort(Escort escort)
    {
        PendingDemotes.Remove(escort);
        Escorts.Remove(escort.Knight.Pointer);
        var legion = escort.Legion;
        if (legion != null && legion.Escorts[escort.Slot] == escort) legion.Escorts[escort.Slot] = null;
    }

    private static void BeforeKnightUpdate(Knight knight)
    {
        if (!Legions.TryGetValue(knight.Pointer, out var legion)) return;
        if (!IsEligible(legion)) RetireLegion(legion);
    }

    private static void AfterKnightUpdate(Knight knight)
    {
        if (!Escorts.TryGetValue(knight.Pointer, out var escort) || escort.Retiring || escort.Legion == null
            || _unloading || !ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth) return;
        var master = escort.Legion.Master;
        if (!Alive(master) || !Alive(knight)) return;

        UpdateEmbarkTarget(knight, master);
        if (!MayAct(knight) || knight._embarkee.EmbarkableTarget != null) return;

        int state = knight._fsm.Current;
        var mover = knight._mover;
        float facing = master.transform.localScale.x;
        float masterX = master.transform.position.x;
        float x = knight.transform.position.x;
        var kingdom = Managers.Inst?.kingdom;
        Side wallSide = master.side;
        if (kingdom != null && (master.side == Side.Left || master.side == Side.Right))
        {
            try { wallSide = kingdom.GetGuardPosition(master.side).Key; }
            catch { }
        }
        float intactWallX = 0f;
        bool hasIntactWall = (wallSide == Side.Left || wallSide == Side.Right)
            && PatchWorld_BossWallOcclusion.TryGetIntactWallX(kingdom, wallSide, out intactWallX);
        float targetX = Policy.ComputeEscortTargetX(masterX, facing, escort.Slot, hasIntactWall,
            (float)wallSide, intactWallX, master.isCharging, master.isRetreating);
        bool sideChanged = knight.side != master.side;
        if (sideChanged) knight.side = master.side;
        if (knight.isRetreating != master.isRetreating || (sideChanged && master.isRetreating))
            knight.SetRetreating(master.isRetreating);
        if (state == MoveToEmbarkState) return;
        if (state == GrabCoinState)
        {
            if (CoinAllowed(knight, master)) return;
            ReleaseCoin(knight);
            knight._fsm.GoToState(0);
        }
        if (state == StandState && Math.Abs(x - targetX) > 0.12f) knight._fsm.GoToState(0);
        if (mover.IsPaused()) return; // Native Slash owns facing and movement until its wind-down ends.

        float dist = Math.Abs(x - targetX);
        bool close = dist <= 0.2f;
        bool block = close && (MasterBlocksNearby(knight, master)
            || (Math.Abs(x - masterX) <= 1.2f && !mover.movingToGoal && knight._enemyScanner.IsAny()));
        if (block)
        {
            if (!knight._animator.GetBool(Knight.APBlock)) knight.Block();
        }
        else if (knight._animator.GetBool(Knight.APBlock))
            knight.StopBlocking();

        if (close)
        {
            if (mover.movingToGoal) mover.Stop();
            mover.SetFacingMode(facing >= 0f ? Mover.FacingMode.Right : Mover.FacingMode.Left);
        }
        else
        {
            if (!master.isRetreating) mover.SetFacingMode(Mover.FacingMode.Ahead);
            mover.SetGoal(targetX, Policy.ComputeFollowSpeed(knight._runSpeed, master._mover.goalSpeed, dist));
        }
    }

    private static bool MasterBlocksNearby(Knight knight, Knight master)
        => master._animator.GetBool(Knight.APBlock)
            && Math.Abs(knight.transform.position.x - master.transform.position.x) <= 1.2f;

    private static void UpdateEmbarkTarget(Knight knight, Knight master)
    {
        var embarkee = knight._embarkee;
        var masterTarget = master._embarkee.EmbarkableTarget;
        var oldTarget = embarkee.EmbarkableTarget;
        if (masterTarget == oldTarget) return;
        if (oldTarget != null)
        {
            if (embarkee.IsEmbarked) embarkee.Disembark();
            else embarkee.ClearEmbarkableTarget();
        }
        if (masterTarget == null) return;
        if (!masterTarget._allowStowaways)
        {
            if (Policy.CanUseStowawayTarget(false, masterTarget.GetSailAwayGroup == SailAwayGroup.Boats))
                masterTarget._allowStowaways = true;
            else return;
        }
        bool previous = _assigningStowaway;
        _assigningStowaway = true;
        try { embarkee.SetEmbarkableTarget(masterTarget, Policy.StowawaySlot); }
        finally { _assigningStowaway = previous; }
    }

    private static bool CoinAllowed(Knight knight, Knight master)
    {
        var coin = knight._targetCoin;
        return coin != null && Policy.CanSeekCoin(Managers.Inst?.kingdom?.isSafe == true, master.isCharging,
            master.isRetreating, master._embarkee.EmbarkableTarget != null,
            Math.Abs(coin.transform.position.x - master.transform.position.x));
    }

    private static void ReleaseCoin(Knight knight)
    {
        var coin = knight._targetCoin;
        if (coin != null && coin.friendlyClaimer == knight.gameObject) coin.friendlyClaimer = null;
        knight._targetCoin = null;
    }

    private static bool IsEscort(Knight knight)
        => knight != null && Policy.IsIsolated(Escorts.ContainsKey(knight.Pointer),
            _spawningEscort && knight.CompareTag("Squire"));

    private static void EnsureControllers()
    {
        if ((_maleController != null && _femaleController != null) || Time.unscaledTime < _nextControllerProbe) return;
        _nextControllerProbe = Time.unscaledTime + 5f;
        var holder = BiomeHolder.Inst;
        var paths = holder?.biomePathStrings;
        if (paths == null || paths.Length <= EgyptBiome) return;

        ScanSwap(holder.GetBiomeSwapDataForIndex(EgyptBiome));
        var prefab = Managers.Inst?.holder?.GetCharacterByTag("Squire");
        var females = prefab != null ? prefab.GetComponent<GenderAnimatorSelector>()?._femaleAnimators : null;
        if (females != null && females.Length > EgyptBiome)
            CacheController(females[EgyptBiome]);

        if (_maleController == null || _femaleController == null)
        {
            string path = paths[EgyptBiome];
            if (!string.IsNullOrEmpty(path)) ScanSwap(Resources.Load<BiomeData>(path)?.swapData);
        }
        if (_maleController == null || _femaleController == null)
        {
            var controllers = Resources.FindObjectsOfTypeAll<RuntimeAnimatorController>();
            for (int i = 0; i < controllers.Length; i++) CacheController(controllers[i]);
        }
    }

    private static void ScanSwap(BiomeSwapData data)
    {
        var entries = data?.animatorSwapPool;
        for (int i = 0; entries != null && i < entries.Count; i++)
            CacheController(entries[i]?.swap);
    }

    private static void CacheController(RuntimeAnimatorController controller)
    {
        if (controller == null) return;
        if (controller.name == "Squire_egypt") _maleController = controller;
        else if (controller.name == "Squire_female_egypt") _femaleController = controller;
    }

    internal static void PrepareVisuals() => EnsureControllers();

    private static void LogFailure(string operation, Exception e)
        => KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[EgyptKnightSquires] " + operation + ": " + e);

    internal static void CopySnapshot(List<EgyptKnightSquiresSync.Entry> snapshot)
    {
        if (_unloading || !ModConfig.Enabled.Value) return;
        foreach (var escort in Escorts.Values)
        {
            if (snapshot.Count == EgyptKnightSquiresSync.MaxEntries) break;
            var master = escort.Legion?.Master;
            var knight = escort.Knight;
            if (escort.Retiring || !Alive(master) || !Alive(knight)) continue;
            if (!EgyptKnightSquiresNetwork.TryGetNetId(master, out uint masterId)
                || !EgyptKnightSquiresNetwork.TryGetNetId(knight, out uint escortId)) continue;
            byte flags = (byte)escort.Slot;
            if (escort.Female) flags |= EgyptKnightSquiresSync.Female;
            if (knight._animator.GetBool(Knight.APBlock)) flags |= EgyptKnightSquiresSync.Blocking;
            if (knight.isRetreating) flags |= EgyptKnightSquiresSync.Retreating;
            var entry = new EgyptKnightSquiresSync.Entry(masterId, escortId, flags);
            if (entry.Valid) snapshot.Add(entry);
        }
    }

    private static bool ForwardDamage(Damageable target, int damage, GameObject damager, DamageSource source, Vector2 force)
    {
        if (_forwardingDamage || damage <= 0 || !ModConfig.Enabled.Value || _unloading
            || Legions.Count == 0 || !NetworkBigBoss.HasWorldAuth) return true;

        if (!target.CompareTag("Knight")) return true;
        var master = target.GetComponent<Knight>();
        if (master == null || !Legions.TryGetValue(master.Pointer, out var legion)) return true;
        bool inspired = master._character != null && master._character.IsInspired();
        if (!Policy.CanForwardDamage(_forwardingDamage, IsEligible(legion) && MayAct(master), damage,
                target.invulnerable, inspired, target.IsDamagedBy(source))) return true;

        Damageable recipient = null;
        float best = float.PositiveInfinity;
        var origin = master.transform.position;
        foreach (var escort in legion.Escorts)
        {
            if (escort == null || escort.Retiring || !Active(escort.Knight)) continue;
            var knight = escort.Knight;
            var damageable = knight._damageable;
            float distance = Vector2.Distance(origin, knight.transform.position);
            if (distance >= best || !Policy.CanIntercept(true, knight._embarkee.IsEmbarked, knight._character.inert,
                    damageable.isDead, damageable.invulnerable, damageable.IsDamagedBy(source), distance,
                    PatchWorld_BossWallOcclusion.ShouldBlockActiveBash(damageable, damager, source))) continue;
            best = distance;
            recipient = damageable;
        }
        if (recipient == null) return true;

        _forwardingDamage = true;
        try { recipient.ReceiveDamage(damage, damager, source, force); }
        finally { _forwardingDamage = false; }
        return false;
    }

    private static string CampaignKey(int campaign, int challenge)
        => $"ohmymods.egyptKnightSquires.v1/{GlobalSaveData.filename}/{(challenge == 0 ? campaign : GlobalSaveData.InvalidCampaignIndex)}/{challenge}";

    private static string VoyageKey => CurrentCampaignKey + "/voyage";
    private static string CurrentCampaignKey
        => CampaignKey(GlobalSaveData.loaded.currentCampaign, GlobalSaveData.loaded.currentChallenge);

    private static T Read<T>(string key) where T : class
    {
        string json = PlayerPrefs.GetString(key, "");
        if (json.Length == 0) return null;
        try { return JsonSerializer.Deserialize<T>(json); }
        catch (JsonException e)
        {
            LogFailure("read " + key, e);
            return null;
        }
    }

    private static void WriteIsland(IslandSave capture, int campaign, int land, int challenge)
    {
        if (capture == null) return;
        var entries = new List<Policy.SavedEscort>();
        foreach (var escort in Escorts.Values)
        {
            var master = escort.Legion?.Master;
            if (escort.Retiring || master == null || !capture.Ids.TryGetValue(master.Pointer, out string masterId)
                || !capture.Ids.TryGetValue(escort.Knight.Pointer, out string escortId)) continue;
            entries.Add(new Policy.SavedEscort(escortId, masterId, escort.Slot));
        }

        if (land == -1 && GlobalSaveData.loaded.TryGetCampaign(campaign, challenge, out var save))
            land = save.CurrentLand;
        string key = CampaignKey(campaign, challenge);
        string island = key + "/" + land;
        if (entries.Count == 0) PlayerPrefs.DeleteKey(island);
        else
        {
            PlayerPrefs.SetString(island, JsonSerializer.Serialize(entries));
            var lands = Read<HashSet<int>>(key + "/lands") ?? new HashSet<int>();
            if (lands.Add(land)) PlayerPrefs.SetString(key + "/lands", JsonSerializer.Serialize(lands));
        }
        PlayerPrefs.Save();
    }

    private static void ClearCampaign(int campaign, int challenge)
    {
        string key = CampaignKey(campaign, challenge);
        var lands = Read<HashSet<int>>(key + "/lands");
        if (lands != null)
            foreach (int land in lands) PlayerPrefs.DeleteKey(key + "/" + land);
        PlayerPrefs.DeleteKey(key + "/lands");
        StoreVoyage(key + "/voyage", null);
    }

    private static void CampaignRemoving(int campaign)
    {
        var campaigns = GlobalSaveData.loaded?.campaigns;
        if (campaigns == null || (uint)campaign >= campaigns.Count) return;
        ClearCampaign(campaign, 0);

        // Native removal compacts campaign slots and may serialize the newly shifted active slot immediately.
        for (int oldIndex = campaign + 1; oldIndex < campaigns.Count; oldIndex++)
        {
            string source = CampaignKey(oldIndex, 0);
            string target = CampaignKey(oldIndex - 1, 0);
            var lands = Read<HashSet<int>>(source + "/lands");
            if (lands != null)
                foreach (int land in lands) MovePreference(source + "/" + land, target + "/" + land);
            MovePreference(source + "/lands", target + "/lands");
            MovePreference(source + "/voyage", target + "/voyage");
        }
        _cachedVoyageKey = null;
        _cachedVoyage = null;
        PlayerPrefs.Save();
    }

    private static void MovePreference(string source, string target)
    {
        if (!PlayerPrefs.HasKey(source)) return;
        PlayerPrefs.SetString(target, PlayerPrefs.GetString(source));
        PlayerPrefs.DeleteKey(source);
    }

    private static void StoreVoyage(string key, Voyage voyage)
    {
        _cachedVoyageKey = key;
        _cachedVoyage = voyage;
        if (voyage == null) PlayerPrefs.DeleteKey(key);
        else PlayerPrefs.SetString(key, JsonSerializer.Serialize(voyage));
        PlayerPrefs.Save();
    }

    private static IslandLoad ReadIsland(IslandSaveData island)
    {
        if (!NetworkBigBoss.HasWorldAuth || GlobalSaveData.loaded == null) return null;
        var entries = Read<Policy.SavedEscort[]>(CurrentCampaignKey + "/" + island.land);
        var load = new IslandLoad();
        if (entries != null) Policy.TryIndexSave(entries, load.Index);
        return load;
    }

    private static void FinishIslandLoad(bool stylesReady = false)
    {
        var load = _pendingIslandLoad;
        if (load == null) return;
        for (int i = load.Escorts.Count - 1; i >= 0; i--)
        {
            var (escort, binding) = load.Escorts[i];
            if (escort.Retiring || !Alive(escort.Knight))
            {
                load.Escorts.RemoveAt(i);
                continue;
            }

            if (ModConfig.Enabled.Value && load.Masters.TryGetValue(binding.MasterId, out var master)
                && Alive(master) && master.CompareTag("Knight"))
            {
                if (!PatchRoles_KnightStyle.TryGetResolvedStyleIndex(master, out int style))
                {
                    if (KnightIdentityRuntime.TryGetReceipt(master, out var receipt))
                        style = receipt.Style;
                    else if (!stylesReady)
                        continue;
                }
                if (style == PatchRoles_KnightStyle.EgyptStyleIndex)
                {
                    var legion = GetLegion(master);
                    if (legion.Escorts[binding.Slot] == null)
                        Bind(escort, legion, binding.Slot, escort.Knight.GetComponent<GenderSelector>()?.IsFemale == true);
                    else RetireEscort(escort);
                    load.Escorts.RemoveAt(i);
                    continue;
                }
            }
            RetireEscort(escort);
            load.Escorts.RemoveAt(i);
        }
        if (load.Escorts.Count == 0) _pendingIslandLoad = null;
    }

    private static bool SailingWith(Embarkee embarkee, SailAwayGroup group)
    {
        var target = embarkee?.EmbarkableTarget;
        return embarkee != null && embarkee.IsEmbarked && target != null
            && target.SpawnOnDisembark && target.GetSailAwayGroup == group;
    }

    private static void CaptureVoyage(CampaignSaveData campaign, SailAwayGroup group)
    {
        if (!NetworkBigBoss.HasWorldAuth || GlobalSaveData.loaded == null) return;
        var registrar = Managers.Inst?.embarkableManager;
        var next = campaign.carryForward;
        if (group != SailAwayGroup.Boats || !ModConfig.Enabled.Value || Legions.Count == 0 || !next.present || registrar == null
            || !registrar._embarkees.TryGetValue(Il2CppType.Of<Knight>(), out var embarked))
        {
            StoreVoyage(VoyageKey, null);
            return;
        }

        // Native HashSet.CopyTo uses the same slot order as GetKnightCoinCount's native iteration.
        var order = new Il2CppReferenceArray<Embarkee>(embarked.Count);
        embarked.CopyTo(order);
        var masters = new List<Policy.CarriedMaster>();
        var coins = new List<int>();
        for (int i = 0; i < order.Length; i++)
        {
            var embarkee = order[i];
            if (!SailingWith(embarkee, group)) continue;
            var master = embarkee.GetGO.GetComponent<Knight>();
            if (master == null || master._needsArmor || IsEscort(master)) continue;
            int ordinal = coins.Count;
            coins.Add(master._wallet.Coins);
            if (!Legions.TryGetValue(master.Pointer, out var legion) || !IsEligible(legion)) continue;
            Guid identity = KnightIdentityRuntime.TryGetReceipt(master, out var receipt) && receipt.IsValid
                ? receipt.Id
                : Guid.NewGuid();

            var guards = new List<Policy.CarriedEscort>(Policy.EscortLimit);
            foreach (var escort in legion.Escorts)
            {
                if (escort == null || escort.Retiring || !Alive(escort.Knight)) continue;
                var boarding = escort.Knight._embarkee;
                if (SailingWith(boarding, group) && boarding.EmbarkableTarget == embarkee.EmbarkableTarget)
                    guards.Add(new Policy.CarriedEscort(escort.Slot, escort.Knight._wallet.Coins, escort.Female));
            }
            masters.Add(new Policy.CarriedMaster(ordinal, identity, guards.ToArray()));
        }

        var voyage = masters.Count != 0 && Policy.MatchesCarryForward(coins, ReadKnightCoins(next))
            ? new Voyage(campaign.CurrentLand, group, coins.ToArray(), masters.ToArray())
            : null;
        StoreVoyage(VoyageKey, voyage);
    }

    private static int[] ReadKnightCoins(CampaignSaveData.CarryForward carry)
    {
        var coins = carry.knightCoinCounts;
        var result = new int[coins?.Count ?? 0];
        for (int i = 0; i < result.Length; i++) result[i] = coins[i];
        return result;
    }

    private static CarrySpawn BeginCarrySpawn(CampaignSaveData campaign, CampaignSaveData.CarryForward carry)
    {
        if (!NetworkBigBoss.HasWorldAuth || GlobalSaveData.loaded == null || !carry.present) return null;
        string key = VoyageKey;
        var voyage = _cachedVoyageKey == key ? _cachedVoyage : Read<Voyage>(key);
        if (!ModConfig.Enabled.Value || voyage?.KnightCoins == null || voyage.Masters == null
            || voyage.Land == campaign.CurrentLand || voyage.Group != carry.sailAwayGroup
            || !Policy.MatchesCarryForward(voyage.KnightCoins, ReadKnightCoins(carry))) return null;
        return new CarrySpawn { Voyage = voyage };
    }

    private static void FinishCarrySpawn(Holder holder, CarrySpawn spawn)
    {
        if (spawn == null || spawn.Masters.Count != spawn.Voyage.KnightCoins.Length) return;
        var prefab = holder.GetCharacterByTag("Squire")?.GetComponent<Knight>();
        if (prefab == null) return;
        var actualCoins = new List<int>(spawn.Masters.Count);
        foreach (var master in spawn.Masters) actualCoins.Add(master._wallet.Coins);
        if (!Policy.MatchesCarryForward(spawn.Voyage.KnightCoins, actualCoins)) return;

        // Consumption follows native SpawnCarryForwardUnits. Loading the destination island uses its own binding map.
        StoreVoyage(VoyageKey, null);
        foreach (var carried in spawn.Voyage.Masters)
        {
            if ((uint)carried.Ordinal >= spawn.Masters.Count || carried.Identity == Guid.Empty) continue;
            var master = spawn.Masters[carried.Ordinal];
            if (KnightIdentityRuntime.BindLoadedReceipt(master,
                    new KnightIdentityReceipt(carried.Identity, PatchRoles_KnightStyle.EgyptStyleIndex)))
                PatchRoles_KnightStyle.ApplyPanelRestyle(master);
            else
                PendingCarryMasters[master.Pointer] = master;
            var legion = GetLegion(master);

            if (carried.Escorts == null) continue;
            foreach (var item in carried.Escorts)
            {
                if (!Policy.IsSlot(item.Slot) || legion.Escorts[item.Slot] != null) continue;
                bool previous = _spawningEscort;
                _spawningEscort = true;
                try
                {
                    var knight = CampaignSaveData.SpawnNearP1<Knight>(prefab, 1, CampaignSaveData.CarryForwardToolType.None);
                    if (!Active(knight) || !knight.CompareTag("Squire")) continue;
                    knight.GetComponent<GenderSelector>()?.SetGender(item.Female);
                    Bind(PrepareEscort(knight), legion, item.Slot, item.Female, item.Coins);
                }
                finally { _spawningEscort = previous; }
            }
        }
    }

    private static void ResolvePendingCarryMasters()
    {
        if (PendingCarryMasters.Count == 0) return;
        var pending = new List<Knight>(PendingCarryMasters.Values);
        for (int i = 0; i < pending.Count; i++)
        {
            var master = pending[i];
            if (!Alive(master) || !master.CompareTag("Knight"))
            {
                if (master != null) PendingCarryMasters.Remove(master.Pointer);
                continue;
            }
            if (KnightIdentityRuntime.TryPanelAssignAll(new[] { master },
                    new[] { PatchRoles_KnightStyle.EgyptStyleIndex }, out int applied) && applied == 1)
            {
                PendingCarryMasters.Remove(master.Pointer);
                PatchRoles_KnightStyle.ApplyPanelRestyle(master);
                GetLegion(master);
            }
        }
    }

    private static void ResetAfterUnload()
    {
        foreach (var legion in Legions.Values)
            if (legion.Master != null) legion.Master._maxArchers = legion.ArcherBaseline;
        foreach (var escort in Escorts.Values)
            if (escort.Knight != null) escort.Restore();
        Legions.Clear();
        Escorts.Clear();
        PendingDemotes.Clear();
        PendingCarryMasters.Clear();
        Peasants.Clear();
        PatrolScratch.Clear();
        _pendingIslandLoad = null;
        _nextControllerProbe = 0f;
        EgyptKnightSquiresNetwork.Reset();
    }

    [HarmonyPatch]
    private static class Hooks
    {
        [HarmonyPatch(typeof(Peasant), nameof(Peasant.OnEnable))]
        [HarmonyPostfix]
        private static void EnabledPeasant(Peasant __instance) => Peasants[__instance.Pointer] = __instance;

        [HarmonyPatch(typeof(Peasant), nameof(Peasant.OnDisable))]
        [HarmonyPrefix]
        private static void DisabledPeasant(Peasant __instance) => Peasants.Remove(__instance.Pointer);

        [HarmonyPatch(typeof(Knight), nameof(Knight.OnEnable))]
        [HarmonyPrefix]
        private static void EnablingKnight(Knight __instance, out bool __state)
        {
            __state = _scopedKnightStat;
            _scopedKnightStat = IsEscort(__instance);
        }

        [HarmonyPatch(typeof(Knight), nameof(Knight.OnEnable))]
        [HarmonyPostfix]
        private static void EnabledKnight(Knight __instance)
        {
            if (_carrySpawn != null && __instance.CompareTag("Knight")) _carrySpawn.Masters.Add(__instance);
        }

        [HarmonyPatch(typeof(Knight), nameof(Knight.OnEnable))]
        [HarmonyFinalizer]
        private static void EndEnable(bool __state) => _scopedKnightStat = __state;

        [HarmonyPatch(typeof(Knight), nameof(Knight.OnDisable))]
        [HarmonyPrefix]
        private static void DisablingKnight(Knight __instance, out (bool Previous, Escort Escort) __state)
        {
            Escorts.TryGetValue(__instance.Pointer, out var escort);
            __state = (_scopedKnightStat, escort);
            _scopedKnightStat = escort != null || IsEscort(__instance);
            EgyptKnightSquiresNetwork.Forget(__instance);
            OnKnightStripped(__instance);
        }

        [HarmonyPatch(typeof(Knight), nameof(Knight.OnDisable))]
        [HarmonyFinalizer]
        private static void EndDisable((bool Previous, Escort Escort) __state)
        {
            _scopedKnightStat = __state.Previous;
            if (__state.Escort == null) return;
            __state.Escort.Restore();
            ForgetEscort(__state.Escort);
        }

        [HarmonyPatch(typeof(Character), nameof(Character.Demote))]
        [HarmonyPrefix]
        private static void Demoting(Character __instance)
        {
            if (Legions.Count == 0 || !__instance.CompareTag("Knight")) return;
            OnKnightStripped(__instance.GetComponent<Knight>());
        }

        [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.AddKnight))]
        [HarmonyPrefix]
        private static bool AddKnight(Knight __0) => !IsEscort(__0);

        [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.RemoveKnight))]
        [HarmonyPrefix]
        private static bool RemoveKnight(Knight __0) => !IsEscort(__0);

        [HarmonyPatch(typeof(Stats), nameof(Stats.SetStat), new[] { typeof(Stat), typeof(float), typeof(bool) })]
        [HarmonyPrefix]
        private static bool CountKnight(Stat __0) => !_scopedKnightStat || __0 != Stat.Knights;

        // The 2.4.0/2.4.3 Update inlines this check and reads the escort's zero capacity directly.
#if KTC_GAME_248 || KTC_GAME_250
        [HarmonyPatch(typeof(Knight), nameof(Knight.GetNumArchersNeeded))]
        [HarmonyPrefix]
        private static bool ArcherRecruitment(Knight __instance, ref int __result)
        {
            if (!IsEscort(__instance)) return true;
            __result = 0;
            return false;
        }

#endif

        private static bool SuppressOrder(Knight knight, ref bool result)
        {
            if (!IsEscort(knight)) return true;
            knight._targetArmor = null;
            result = false;
            return false;
        }

        [HarmonyPatch(typeof(Knight), nameof(Knight.CanJoinFormation))]
        [HarmonyPrefix]
        private static bool FormationEligibility(Knight __instance, ref bool __result)
            => SuppressOrder(__instance, ref __result);

        [HarmonyPatch(typeof(Knight), nameof(Knight.CanPickupDroppable))]
        [HarmonyPrefix]
        private static bool CanPickupArmor(Knight __instance, Droppable __0, ref bool __result)
            => __0 == null || !__0.CompareTag("Armor") || SuppressOrder(__instance, ref __result);

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldGrabArmor))]
        [HarmonyPrefix]
        private static bool SeekArmor(Knight __instance, ref bool __result) => SuppressOrder(__instance, ref __result);

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldGrabArmorCloseToBase))]
        [HarmonyPrefix]
        private static bool SeekArmorAtBase(Knight __instance, ref bool __result) => SuppressOrder(__instance, ref __result);

        [HarmonyPatch(typeof(Knight), nameof(Knight.OnTriggerEnter2D))]
        [HarmonyPrefix]
        private static bool TouchArmor(Knight __instance, Collider2D __0)
        {
            if (!IsEscort(__instance)) return true;
            __instance._targetArmor = null;
            return __0 == null || !__0.CompareTag("Armor");
        }

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldGoToWall))]
        [HarmonyPrefix]
        private static bool GuardWall(Knight __instance, ref bool __result) => SuppressOrder(__instance, ref __result);

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldAssemble))]
        [HarmonyPrefix]
        private static bool Assemble(Knight __instance, ref bool __result) => SuppressOrder(__instance, ref __result);

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldCharge))]
        [HarmonyPrefix]
        private static bool Charge(Knight __instance, ref bool __result) => SuppressOrder(__instance, ref __result);

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldGotoFormation))]
        [HarmonyPrefix]
        private static bool MoveToFormation(Knight __instance, ref bool __result) => SuppressOrder(__instance, ref __result);

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldGoToPillar))]
        [HarmonyPrefix]
        private static bool MoveToPillar(Knight __instance, ref bool __result) => SuppressOrder(__instance, ref __result);

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldBlock))]
        [HarmonyPostfix]
        private static void KeepMasterBlock(Knight __instance, ref bool __result)
        {
            if (__result || !Escorts.TryGetValue(__instance.Pointer, out var escort)) return;
            var master = escort.Legion?.Master;
            __result = Alive(master) && MasterBlocksNearby(__instance, master);
        }

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldGrabCoin))]
        [HarmonyPrefix]
        private static bool SeekCoin(Knight __instance, ref bool __result)
        {
            if (!Escorts.TryGetValue(__instance.Pointer, out var escort)) return true;
            var master = escort.Legion?.Master;
            if (Alive(master) && Policy.CanSeekCoin(Managers.Inst?.kingdom?.isSafe == true, master.isCharging,
                    master.isRetreating, master._embarkee.EmbarkableTarget != null, 0f))
                return true;
            __result = false;
            return false;
        }

        [HarmonyPatch(typeof(Knight), nameof(Knight.ShouldGrabCoin))]
        [HarmonyPostfix]
        private static void ValidateCoin(Knight __instance, ref bool __result)
        {
            if (!__result || !Escorts.TryGetValue(__instance.Pointer, out var escort)) return;
            var master = escort.Legion?.Master;
            if (Alive(master) && CoinAllowed(__instance, master)) return;
            ReleaseCoin(__instance);
            __result = false;
        }

        [HarmonyPatch(typeof(Damageable), nameof(Damageable.ReceiveDamage),
            new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) })]
        [HarmonyPrefix, HarmonyPriority(Priority.High)]
        private static bool InterceptDamage(Damageable __instance, int __0, GameObject __1, DamageSource __2, Vector2 __3,
            bool __runOriginal)
            // HarmonyX still invokes later prefixes after a damage guard vetoes the original.
            => __runOriginal && ForwardDamage(__instance, __0, __1, __2, __3);

        [HarmonyPatch(typeof(EmbarkableRegistrar), nameof(EmbarkableRegistrar.CalculateEmbarkeeScore))]
        [HarmonyPrefix]
        private static bool ScoreEmbarkee(EmbarkableRegistrar __instance, int __0, ref int __result)
        {
            if (Escorts.Count == 0 || !IsEscort(__instance._tempUnitCache[__0].GetGO.GetComponent<Knight>())) return true;
            __result = Policy.ExcludedEmbarkeeScore;
            return false;
        }

        [HarmonyPatch(typeof(Embarkee), nameof(Embarkee.SetEmbarkableTarget))]
        [HarmonyPrefix]
        private static bool AssignEmbarkee(Embarkee __instance, int __1)
            => Escorts.Count == 0 || Policy.AllowEmbarkTarget(IsEscort(__instance.GetGO.GetComponent<Knight>()),
                _assigningStowaway, __1);

        [HarmonyPatch(typeof(EmbarkableRegistrar), nameof(EmbarkableRegistrar.GetKnightCoinCount))]
        [HarmonyPrefix]
        private static void ExcludeEscortsFromCarry(SailAwayGroup __0, bool __1, out List<(Knight Knight, bool NeedsArmor)> __state)
        {
            __state = null;
            foreach (var escort in Escorts.Values)
            {
                var knight = escort.Knight;
                if (!Active(knight) || !SailingWith(knight._embarkee, __0) || knight._needsArmor != __1) continue;
                (__state ??= new()).Add((knight, knight._needsArmor));
                knight._needsArmor = !__1;
            }
        }

        [HarmonyPatch(typeof(EmbarkableRegistrar), nameof(EmbarkableRegistrar.GetKnightCoinCount))]
        [HarmonyFinalizer]
        private static void RestoreCarryRanks(List<(Knight Knight, bool NeedsArmor)> __state)
        {
            if (__state == null) return;
            foreach (var (knight, needsArmor) in __state)
                if (knight != null) knight._needsArmor = needsArmor;
        }

        [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.PopulateCarryForward))]
        [HarmonyPostfix]
        private static void SaveVoyage(CampaignSaveData __instance, SailAwayGroup __0)
        {
#if BIE6 && !ANDROID
            if (UndergroundTravelRuntime.SuppressCarryForwardVoyage) return;
#endif
            CaptureVoyage(__instance, __0);
        }

        [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.SpawnCarryForwardUnits))]
        [HarmonyPrefix]
        private static void SpawningCarry(CampaignSaveData __instance, CampaignSaveData.CarryForward __1, out CarrySpawn __state)
        {
            __state = _carrySpawn;
            _carrySpawn = BeginCarrySpawn(__instance, __1);
        }

        [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.SpawnCarryForwardUnits))]
        [HarmonyPostfix]
        private static void SpawnedCarry(Holder __0)
        {
            var spawn = _carrySpawn;
            _carrySpawn = null;
            FinishCarrySpawn(__0, spawn);
        }

        [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.SpawnCarryForwardUnits))]
        [HarmonyFinalizer]
        private static void EndCarry(CarrySpawn __state) => _carrySpawn = __state;

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
        [HarmonyPrefix]
        private static void SavingIsland(out IslandSave __state)
        {
            __state = _saving;
            _saving = NetworkBigBoss.HasWorldAuth ? new IslandSave() : null;
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
        [HarmonyPostfix]
        private static void SavedIsland(int __0, int __1, int __2) => WriteIsland(_saving, __0, __1, __2);

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
        [HarmonyFinalizer]
        private static void EndSave(IslandSave __state) => _saving = __state;

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.GetID))]
        [HarmonyPostfix]
        private static void CaptureId(Persistent __0, string __result)
        {
            if (_saving == null || __0 == null || string.IsNullOrEmpty(__result) || Escorts.Count == 0) return;
            var knight = __0.GetComponent<Knight>();
            if (knight != null && (Legions.ContainsKey(knight.Pointer) || Escorts.ContainsKey(knight.Pointer)))
                _saving.Ids[knight.Pointer] = __result;
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryPopObjectsToScene))]
        [HarmonyPrefix]
        private static void LoadingIsland(IslandSaveData __instance, out IslandLoad __state)
        {
            __state = _loading;
            _pendingIslandLoad = null;
            _loading = ReadIsland(__instance);
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryPopObjectsToScene))]
        [HarmonyFinalizer]
        private static void LoadedIsland(IslandLoad __state, Exception __exception, bool __result)
        {
            var load = _loading;
            _loading = __state;
            if (load == null) return;
            if (load.Escorts.Count != 0)
            {
                if (__exception != null || !__result) load.Masters.Clear();
                _pendingIslandLoad = load;
            }
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryCreateOrFind))]
        [HarmonyPrefix]
        private static void CreatingSavedKnight(IslandSaveData.ObjectData __0, out bool __state)
        {
            __state = _spawningEscort;
            _spawningEscort = _loading != null && __0 != null && !string.IsNullOrEmpty(__0.uniqueID)
                && _loading.Index.ContainsKey(__0.uniqueID);
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryCreateOrFind))]
        [HarmonyPostfix]
        private static void CreatedSavedKnight(IslandSaveData.ObjectData __0, Persistent __result)
        {
            if (_loading == null || __result == null || __0 == null || string.IsNullOrEmpty(__0.uniqueID)) return;
            var knight = __result.GetComponent<Knight>();
            if (knight == null) return;
            if (_spawningEscort && knight.CompareTag("Squire") && _loading.Index.TryGetValue(__0.uniqueID, out var binding))
                _loading.Escorts.Add((PrepareEscort(knight), binding));
            else if (knight.CompareTag("Knight"))
                _loading.Masters[__0.uniqueID] = knight;
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryCreateOrFind))]
        [HarmonyFinalizer]
        private static void EndCreate(bool __state) => _spawningEscort = __state;

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Delete), new[] { typeof(int), typeof(int), typeof(int) })]
        [HarmonyPostfix]
        private static void DeletedIsland(int __0, int __1, int __2)
        {
            string key = CampaignKey(__0, __2);
            PlayerPrefs.DeleteKey(key + "/" + __1);
            var lands = Read<HashSet<int>>(key + "/lands");
            if (lands != null && lands.Remove(__1))
            {
                if (lands.Count == 0) PlayerPrefs.DeleteKey(key + "/lands");
                else PlayerPrefs.SetString(key + "/lands", JsonSerializer.Serialize(lands));
            }
            string voyageKey = key + "/voyage";
            var voyage = _cachedVoyageKey == voyageKey ? _cachedVoyage : Read<Voyage>(voyageKey);
            if (voyage?.Land == __1) StoreVoyage(voyageKey, null);
            else PlayerPrefs.Save();
        }

        [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.CreateNewCampaign))]
        [HarmonyPostfix]
        private static void CreatedCampaign(int __0, int __1, CampaignSaveData __result)
        {
            if (__result != null) ClearCampaign(__0, __1);
        }

        [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.TryDeleteCampaignAsync))]
        [HarmonyPrefix]
        private static void DeletingCampaign(int __0) => CampaignRemoving(__0);

#if !MONO
        [HarmonyPatch(typeof(DeleteCampaignRoutine), nameof(DeleteCampaignRoutine.MoveNext))]
        [HarmonyPrefix]
        private static void CampaignDeleteRoutineStarted(DeleteCampaignRoutine __instance)
        {
            if (__instance.__1__state == 0) CampaignRemoving(__instance.campaignIndex);
        }
#endif

        [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.DeleteChallenge))]
        [HarmonyPostfix]
        private static void DeletedChallenge(int __0)
            => ClearCampaign(GlobalSaveData.InvalidCampaignIndex, __0);

        [HarmonyPatch(typeof(PrefsSaveData), nameof(PrefsSaveData.PrepareBeforeSave))]
        [HarmonyPostfix]
        private static void FlushPreferences()
        {
            if (NetworkBigBoss.HasWorldAuth) PlayerPrefs.Save();
        }

        [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void UnloadingWorld() => _unloading = true;

        [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
        [HarmonyFinalizer]
        private static void UnloadedWorld() => ResetAfterUnload();

        [HarmonyPatch(typeof(Managers), nameof(Managers.OnLevelLoaded))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void LoadedWorld()
        {
            _unloading = false;
            EnsureRegistered();
        }
    }
}
#endif

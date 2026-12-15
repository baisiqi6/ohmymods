#if (BIE && !ANDROID) || (ANDROID && (KTC_GAME_248 || KTC_GAME_250))
#define EGYPT_SQUAD_RUNTIME
#endif
#if !BIE && !ANDROID && !IL2CPP
#define EGYPT_SQUAD_POOL_TESTS
#endif
using System;
#if EGYPT_SQUAD_RUNTIME
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
#endif
#if EGYPT_SQUAD_RUNTIME || EGYPT_SQUAD_POOL_TESTS
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class EgyptKnightSquadPolicy
{
    internal const string EscortPrefabName = "Anubis_Warrior_egypt_KnightEscort";
    internal const int Capacity = 2;
    internal const int InitialPoolCapacity = 16;
    internal const float HardLeash = 16f;
    internal const int GameStatePlaying = 2;
    internal const int GameStateMenu = 4;

    internal enum RetireReason
    {
        KnightUnavailable, KnightDisabled, Demoted, Boarding, StyleChanged, ModDisabled,
        OutOfFormation, WorldUnload, EscortDisabled, CombatDeath
    }

    internal static bool IsEligible(bool enabled, bool worldReady, bool active, bool behaviourEnabled, bool isKnight, int style,
        bool despawnOnLoad, bool dead, bool inert, bool embarked)
        => enabled && worldReady && active && behaviourEnabled && isKnight && style == PatchRoles_KnightStyle.EgyptStyleIndex
            && !despawnOnLoad && !dead && !inert && !embarked;

    internal static bool ShouldDespawn(RetireReason reason, bool worldAuthority, bool unloading)
        => worldAuthority && !unloading
            && reason is not (RetireReason.WorldUnload or RetireReason.EscortDisabled or RetireReason.CombatDeath);

    internal static bool IsEscortName(string name)
        => name != null && name.StartsWith(EscortPrefabName, StringComparison.Ordinal);

    internal static bool ShouldUseSingleTargetSlash(bool singleTargetOnly)
    {
#if KTC_GAME_248 || KTC_GAME_250
        return singleTargetOnly;
#else
        return false;
#endif
    }

    internal static bool IsWorldLive(int gameState, bool isClientPresent)
        => gameState == GameStatePlaying || (gameState == GameStateMenu && isClientPresent);

    internal static bool IsWorldPaused(int gameState, bool isClientPresent)
        => gameState == GameStateMenu && !isClientPresent;

    internal static bool TryGetScaleY(bool enabled, bool scopeOwnsScale, bool retiring, float baselineY, out float y)
    {
        y = enabled && !retiring ? PatchRoles_EgyptSummonScale.AnubisWarriorScaleY : baselineY;
        return !scopeOwnsScale;
    }

    internal static float CombatLeash(bool charging) => charging ? 12f : 10f;

    internal static bool WithinCombatLeash(float knightX, float enemyX, bool charging)
        => MathF.Abs(enemyX - knightX) <= CombatLeash(charging);

    internal static bool WithinHardLeash(float knightX, float escortX, float enemyX)
        => MathF.Abs(escortX - knightX) <= HardLeash && MathF.Abs(enemyX - knightX) <= HardLeash;

    internal static bool ShouldRelocate(float knightX, float escortX)
        => MathF.Abs(escortX - knightX) > 45f;

    internal static int PoolCapacityForSpawn(int capacity, int total, bool hasCachedObject, int headroom = 0)
        => capacity > 0 && total >= capacity - headroom && !hasCachedObject
            ? total + InitialPoolCapacity : capacity;

    internal static float ComputeFormationSlotX(float knightX, int slot, int facing, bool charging, bool retreating)
    {
        // facing 指向战线外侧。退守优先，两名护卫都留在骑士的城内侧。
        float offset = retreating ? (slot == 0 ? -1.25f : -2.35f)
            : charging ? (slot == 0 ? 1.1f : -1.2f)
            : slot == 0 ? -0.85f : -1.85f;
        return knightX + offset * (facing < 0 ? -1 : 1);
    }

    internal sealed class Roster
    {
        private int _occupied;
        private int _killedMask;
        internal int ActiveCount { get; private set; }
        internal int RecordedDay { get; private set; } = -1;
        internal int KilledCountOnDay { get; private set; }

        internal int Reconcile(int day, bool eligible)
        {
            ObserveDay(day);
            return eligible ? Math.Max(0, Capacity - ActiveCount - KilledCountOnDay) : 0;
        }

        internal bool CanOccupy(int slot, int day)
        {
            ObserveDay(day);
            return (uint)slot < Capacity && ((_occupied | _killedMask) & (1 << slot)) == 0
                && Math.Max(0, Capacity - ActiveCount - KilledCountOnDay) > 0;
        }

        internal bool TryOccupy(int slot, int day)
        {
            if (!CanOccupy(slot, day)) return false;
            _occupied |= 1 << slot;
            ActiveCount++;
            return true;
        }

        internal bool Release(int slot, int day, RetireReason reason)
        {
            if ((uint)slot >= Capacity || (_occupied & (1 << slot)) == 0) return false;
            _occupied &= ~(1 << slot);
            ActiveCount--;
            if (reason == RetireReason.CombatDeath)
            {
                ObserveDay(day);
                int bit = 1 << slot;
                if ((_killedMask & bit) == 0)
                {
                    _killedMask |= bit;
                    KilledCountOnDay++;
                }
            }
            return true;
        }

        internal void Reset()
        {
            _occupied = _killedMask = 0;
            ActiveCount = KilledCountOnDay = 0;
            RecordedDay = -1;
        }

        private void ObserveDay(int day)
        {
            if (day == RecordedDay) return;
            RecordedDay = day;
            _killedMask = 0;
            KilledCountOnDay = 0;
        }
    }
}

#if EGYPT_SQUAD_RUNTIME
#if MONO
internal sealed class EgyptKnightEscortGhostHolder : MonoBehaviour, IGhostHolder
#else
internal sealed class EgyptKnightEscortGhostHolder : MonoBehaviour
#endif
{
#if IL2CPP
    public EgyptKnightEscortGhostHolder(IntPtr pointer) : base(pointer) { }
#endif

    public void DespawnUnits() { }

    public void RemoveActiveGhost(HelsGhost ghost) { }

    public int GetGhostFollowIndex(HelsGhost ghost) => 0;

    public void LateUpdate() => PatchRoles_EgyptKnightSquad.MaintainAllEscortScales();
}

internal sealed class EgyptEscortPoolRelay : MonoBehaviour
{
#if IL2CPP
    public EgyptEscortPoolRelay(IntPtr pointer) : base(pointer) { }
#endif

    public void OnEnable()
    {
        if (!NetworkBigBoss.HasWorldAuth) PatchRoles_EgyptKnightSquad.OnClientPoolSpawn(gameObject);
    }

    public void OnDisable()
    {
        if (!NetworkBigBoss.HasWorldAuth) PatchRoles_EgyptKnightSquad.OnClientPoolDespawn(gameObject);
    }
}
#endif

#if EGYPT_SQUAD_RUNTIME || EGYPT_SQUAD_POOL_TESTS
internal static partial class PatchRoles_EgyptKnightSquad
{
    private const string SourceName = "Anubis_Warrior_egypt";
    private const short EscortSyncId = 30140;
#if EGYPT_SQUAD_RUNTIME
    private const float GoalInterval = 0.2f;
    private const float GoalDrift = 0.6f;
    private const float SlotTolerance = 0.45f;
    private const float SlashTimeout = 2.5f;

    private sealed class KnightSquadState
    {
        internal readonly Knight Knight;
        internal readonly int InstanceId;
        internal readonly GameObject Root;
        internal readonly Transform Transform;
        internal readonly Character Character;
        internal readonly Damageable Damageable;
        internal readonly EgyptKnightSquadPolicy.Roster Roster = new();
        internal readonly Escort[] Slots = new Escort[EgyptKnightSquadPolicy.Capacity];
        internal bool HasKnightTag;

        internal KnightSquadState(Knight knight, int instanceId)
        {
            Knight = knight;
            InstanceId = instanceId;
            Root = knight.gameObject;
            Transform = knight.transform;
            Character = knight._character ?? knight.GetComponent<Character>();
            Damageable = knight._damageable ?? knight.GetComponent<Damageable>();
            HasKnightTag = Root.CompareTag("Knight");
        }
    }

    private sealed class Escort
    {
        internal readonly WarriorGhostLeader Ghost;
        internal readonly GameObject Root;
        internal readonly Transform Transform;
        internal readonly float BaselineY;
        internal Mover Mover;
        internal PositionSync PositionSync;
        internal KnightSquadState Squad;
        internal int Slot;
        internal bool Retiring;
        internal bool HasGoal;
        internal float GoalX;
        internal float GoalSpeed;
        internal float NextGoalAt;
        internal Coroutine Slash;
        internal float SlashStartedAt;
        internal bool CheckingSlash;
        internal Damageable CombatTarget;

        internal Escort(WarriorGhostLeader ghost, GameObject root)
        {
            Ghost = ghost;
            Root = root;
            Transform = root.transform;
            float y = Il2CppFastRead.LocalScale(Transform).y;
            BaselineY = float.IsFinite(y) && y > 0f ? y : 1f;
        }
    }

    private static readonly Dictionary<IntPtr, KnightSquadState> Squads = new();
    // 两端都在激活时识别一次，避免 Update/AI 热路径读名字和分配字符串。
    private static readonly Dictionary<IntPtr, Escort> Escorts = new();
    private static readonly List<Escort> UnloadScratch = new();
    private static readonly List<IntPtr> StaleKnights = new();
    private static GameObject _ghostHolderObj;
    private static IGhostHolder _ghostHolder;
    private static bool _loggedFailure;
    private static bool _unloading;
    private static Pool _pool;
#endif
    private static WarriorGhostLeader _source;
    private static GameObject _template;
    private static bool _searchedResources, _searchedEgyptBiome, _loggedMissing;

    internal static bool EnsurePools()
    {
        try
        {
            var pm = Managers.Inst?.pools;
            if (pm == null || pm.cachedSyncIdPoolPairs == null || pm.cachedNamePoolPairs == null
                || pm.cachedPools == null) return false;

#if KTC_GAME_248 || KTC_GAME_250 || EGYPT_SQUAD_POOL_TESTS
            if (_source == null)
            {
                // Unload can leave the persistent template intact while evicting its source.
                if (!ReferenceEquals(_source, null))
                    _searchedResources = _searchedEgyptBiome = false;
                _source = ResolveSourceAnubisPrefab();
            }
            if (_source == null) return false;
#endif
            if (_template == null)
            {
                if (_source == null) _source = ResolveSourceAnubisPrefab();
                if (_source == null) return false;
                _template = CreateInactiveTemplate(_source.gameObject);
            }

#if KTC_GAME_248 || KTC_GAME_250 || EGYPT_SQUAD_POOL_TESTS
            GameObject spawnFx = _source._spawnEffectPrefab;
            GameObject despawnFx = _source._deSpawnEffectPrefab;
            if (!EnsureEffectPool(pm, spawnFx, 30141)
                || (despawnFx != spawnFx && !EnsureEffectPool(pm, despawnFx, 30142))) return false;
#endif
            var pool = PatchRoles_Castle.EnsureEgyptKnightSquadPool(
                _template, EscortSyncId, EgyptKnightSquadPolicy.InitialPoolCapacity, expendable: false);
            bool registeredPool = pool != null && pool.sync && pool.syncID == EscortSyncId
                && pm.cachedSyncIdPoolPairs.TryGetValue(EscortSyncId, out var registered) && registered == pool;
#if EGYPT_SQUAD_RUNTIME
            _pool = registeredPool ? pool : null;
#endif
            return registeredPool;
        }
        catch (Exception e)
        {
            LogFailure("pool setup", e);
            return false;
        }
    }

    private static WarriorGhostLeader ResolveSourceAnubisPrefab()
    {
        if (_source != null) return _source;
        if (!_searchedResources)
        {
            var direct = FindSource(Resources.Load<GameObject>("Prefabs/Characters/Egypt/" + SourceName));
            if (direct != null) return direct;
        }

        // 首次 InitPools 可能早于 BiomeHolder。资源扫描只做一次，等 Holder 补齐 swap 表后再查一次。
        var holder = BiomeHolder.Inst;
        if (!_searchedEgyptBiome && holder != null)
        {
            const int egypt = WorldShopPlan.EgyptBiomeIndex;
            var data = holder.biomeData;
            var paths = holder.biomePathStrings;
            BiomeData biome = data != null && egypt < data.Length ? data[egypt] : null;
            if (biome == null && paths != null && egypt < paths.Length && !string.IsNullOrEmpty(paths[egypt]))
                biome = Resources.Load<BiomeData>(paths[egypt]);
            _searchedEgyptBiome = biome != null;
            var swapData = biome != null ? biome.swapData : null;
            var swaps = swapData != null ? swapData.prefabSwapPool : null;
            for (int i = 0; swaps != null && i < swaps.Count; i++)
            {
                var swap = swaps[i];
                if (swap == null) continue;
                var match = FindSource(swap.swap);
                if (match == null) match = FindSource(swap.original);
                if (match != null) return match;
            }
        }

        if (!_searchedResources)
        {
            _searchedResources = true;
            var leaders = Resources.LoadAll<WarriorGhostLeader>("Prefabs/Characters");
            for (int i = 0; leaders != null && i < leaders.Length; i++)
            {
                var leader = leaders[i];
                if (leader != null && leader.gameObject.name == SourceName) return leader;
            }
        }

        if (!_loggedMissing && (_searchedEgyptBiome || IsWorldPlaying()))
        {
            _loggedMissing = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[EgyptKnightSquad] Anubis prefab unavailable; escorts disabled.");
        }
        return null;
    }

    private static WarriorGhostLeader FindSource(GameObject prefab)
        => prefab != null && prefab.name == SourceName ? prefab.GetComponent<WarriorGhostLeader>() : null;

    private static GameObject CreateInactiveTemplate(GameObject source)
    {
        var container = new GameObject("EgyptKnightSquadTemplateRoot");
        container.SetActive(false);
        try
        {
            // 非激活父节点阻止模板触发生命周期，脱离前先关闭模板自身。
            var template = UnityEngine.Object.Instantiate(source, container.transform);
            template.SetActive(false);
            template.name = EgyptKnightSquadPolicy.EscortPrefabName;
#if EGYPT_SQUAD_RUNTIME
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(EgyptEscortPoolRelay)))
                ClassInjector.RegisterTypeInIl2Cpp(typeof(EgyptEscortPoolRelay));
            template.AddComponent<EgyptEscortPoolRelay>();
#endif
            var persistent = template.GetComponent<Persistent>();
            if (persistent != null)
            {
                persistent.persistObject = false;
                persistent.persistInactive = false;
            }
            template.transform.SetParent(null, false);
            UnityEngine.Object.DontDestroyOnLoad(template);
            return template;
        }
        finally { UnityEngine.Object.Destroy(container); }
    }

#if KTC_GAME_248 || KTC_GAME_250 || EGYPT_SQUAD_POOL_TESTS
    private static bool EnsureEffectPool(PoolManager pm, GameObject prefab, short syncId)
        => prefab == null || Pool.GetPoolFromPrefabAsset(prefab) != null || pm.GetPoolByPrefabName(prefab.name) != null
            || PatchRoles_Castle.EnsureEgyptKnightSquadPool(
                prefab, syncId, EgyptKnightSquadPolicy.InitialPoolCapacity, expendable: true) != null;
#endif

#if EGYPT_SQUAD_RUNTIME
    private static void BeforeEscortPoolSpawn(Pool pool)
    {
        int capacity = pool.capacity;
        int total = pool._total;
        if (total < capacity) return;
        // 非 expendable 池满无法继续克隆；主机在用尽时扩容，保住原槽位和 NetID。
        int nextCapacity = EgyptKnightSquadPolicy.PoolCapacityForSpawn(capacity, total, pool._cache?.Count > 0);
        if (nextCapacity != capacity) pool.capacity = nextCapacity;
    }

    private static void GrowClientPool(Pool pool)
    {
        if (pool == null) return;
        int capacity = pool.capacity;
        // OnEnable 发生在同步生成内部，提前预留空间给后续的连续生成。
        int nextCapacity = EgyptKnightSquadPolicy.PoolCapacityForSpawn(capacity, pool._total, hasCachedObject: false, headroom: 4);
        if (nextCapacity != capacity) pool.capacity = nextCapacity;
    }

    private static bool IsWorldPlaying()
    {
        if (_unloading) return false;
        var managers = Il2CppFastRead.ManagersInst();
        var game = managers?.game;
        return Il2CppFastRead.IsLive(managers?.world) && Il2CppFastRead.IsLive(game)
            && !Il2CppFastRead.PoppingObjectsToScene()
            && EgyptKnightSquadPolicy.IsWorldLive((int)Il2CppFastRead.GameState(game), Il2CppFastRead.IsClientPresent());
    }

    private static bool IsWorldPaused()
    {
        if (_unloading || ModConfig.Enabled?.Value != true) return false;
        var managers = Il2CppFastRead.ManagersInst();
        var game = managers?.game;
        return Il2CppFastRead.IsLive(managers?.world) && Il2CppFastRead.IsLive(game)
            && !Il2CppFastRead.PoppingObjectsToScene()
            && EgyptKnightSquadPolicy.IsWorldPaused((int)Il2CppFastRead.GameState(game), Il2CppFastRead.IsClientPresent());
    }

    private static bool IsKnightEmbarkedOrBoarding(Knight knight)
    {
        var embarkee = knight._embarkee;
        if (Il2CppFastRead.IsLive(embarkee)
            && (Il2CppFastRead.EmbarkeeIsEmbarked(embarkee) || Il2CppFastRead.EmbarkeeTargetingEmbarkable(embarkee)))
            return true;
        var fsm = knight._fsm;
        return fsm != null && Il2CppFastRead.KnightState(fsm) == (int)Knight.State.Embarking;
    }

    private static bool IsEligibleEgyptKnight(KnightSquadState squad)
    {
        bool enabled = ModConfig.Enabled?.Value == true;
        if (!enabled || !Il2CppFastRead.HasWorldAuth() || !IsWorldPlaying() || !Il2CppFastRead.IsLive(squad.Knight)
            || !Il2CppFastRead.IsLive(squad.Root) || Il2CppFastRead.InstanceId(squad.Knight) != squad.InstanceId
            || !Il2CppFastRead.ActiveInHierarchy(squad.Root) || !Il2CppFastRead.BehaviourEnabled(squad.Knight)
            || !squad.HasKnightTag || !PatchRoles_KnightStyle.TryGetResolvedStyleIndex(squad.Knight, out int style))
            return false;

        return EgyptKnightSquadPolicy.IsEligible(enabled, true, true, true, true, style,
#if MONO
            squad.Knight.DespawnOnLoad, IsDead(squad.Damageable),
#else
            squad.Knight._DespawnOnLoad_k__BackingField, IsDead(squad.Damageable),
#endif
            Il2CppFastRead.IsLive(squad.Character) && Il2CppFastRead.CharacterInert(squad.Character),
            IsKnightEmbarkedOrBoarding(squad.Knight));
    }

    private static bool IsDead(Damageable damageable)
        => Il2CppFastRead.IsLive(damageable) && Il2CppFastRead.DamageableIsDead(damageable);

    private static int Day => Il2CppFastRead.ManagersInst()?.director?.CurrentSchedulerDay ?? -1;

    internal static void OnKnightStyleApplied(Knight knight, int style)
    {
        if (_unloading || !NetworkBigBoss.HasWorldAuth || !Il2CppFastRead.IsLive(knight)) return;
        if (style != PatchRoles_KnightStyle.EgyptStyleIndex)
        {
            OnKnightStripped(knight);
            return;
        }

        int id = Il2CppFastRead.InstanceId(knight);
        if (!Squads.TryGetValue(knight.Pointer, out var squad) || squad.InstanceId != id)
        {
            if (squad != null) RetireSquad(squad, EgyptKnightSquadPolicy.RetireReason.KnightUnavailable);
            squad = new KnightSquadState(knight, id);
            Squads[knight.Pointer] = squad;
        }
        else
        {
            squad.HasKnightTag = squad.Root.CompareTag("Knight");
        }
        Reconcile(squad);
    }

    internal static void OnKnightStripped(Knight knight)
        => OnKnightRetiring(knight, EgyptKnightSquadPolicy.RetireReason.StyleChanged);

    private static void OnKnightRetiring(Knight knight, EgyptKnightSquadPolicy.RetireReason reason)
    {
        if (!ReferenceEquals(knight, null) && Squads.TryGetValue(knight.Pointer, out var squad))
            RetireSquad(squad, reason);
    }

    private static void OnKnightEnabled(Knight knight)
    {
        if (!HeavyShieldIntegration.InPoolSpawn) return; // 同一生命的临时停用不重置阵亡账本。
        if (!Squads.Remove(knight.Pointer, out var squad)) return;
        // 池复用才开启新生命。同一生命内的改风格或上船保留当天阵亡记录。
        RetireSquad(squad, EgyptKnightSquadPolicy.RetireReason.KnightDisabled);
        squad.Roster.Reset();
    }

    private static void OnKnightDisembarked(Knight knight)
    {
        if (PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int style))
            OnKnightStyleApplied(knight, style);
    }

    internal static void PatrolPass()
    {
        if (_unloading) return;
        if (!NetworkBigBoss.HasWorldAuth)
        {
            GrowClientPool(_pool);
            return;
        }
        StaleKnights.Clear();
        foreach (var entry in Squads)
        {
            var squad = entry.Value;
            if (!Il2CppFastRead.IsLive(squad.Knight) || !Il2CppFastRead.IsLive(squad.Root)
                || Il2CppFastRead.InstanceId(squad.Knight) != squad.InstanceId)
            {
                RetireSquad(squad, EgyptKnightSquadPolicy.RetireReason.KnightUnavailable);
                StaleKnights.Add(entry.Key);
                continue;
            }
            squad.HasKnightTag = squad.Root.CompareTag("Knight");
            Reconcile(squad);
        }
        foreach (IntPtr pointer in StaleKnights) Squads.Remove(pointer);
        StaleKnights.Clear();
    }

    private static void Reconcile(KnightSquadState squad)
    {
        if (!IsEligibleEgyptKnight(squad))
        {
            // 暂停菜单保留已在场护卫的血量与编制，可操作后才继续巡检。
            if (IsWorldPaused()) return;
            RetireSquad(squad, IneligibleReason());
            return;
        }

        int day = Day;
        for (int slot = 0; slot < squad.Slots.Length; slot++)
        {
            var escort = squad.Slots[slot];
            if (escort == null) continue;
            if (Il2CppFastRead.IsLive(escort.Ghost) && IsDead(escort.Ghost.damageable))
                ReleaseEscort(escort, EgyptKnightSquadPolicy.RetireReason.CombatDeath);
            else if (!Il2CppFastRead.IsLive(escort.Root) || !Il2CppFastRead.ActiveInHierarchy(escort.Root))
                ReleaseEscort(escort, EgyptKnightSquadPolicy.RetireReason.EscortDisabled);
        }

        int toSpawn = squad.Roster.Reconcile(day, eligible: true);
        if (toSpawn == 0 || !EnsurePools()) return;

        for (int slot = 0; slot < squad.Slots.Length && toSpawn > 0; slot++)
        {
            if (squad.Slots[slot] != null || !squad.Roster.CanOccupy(slot, day)) continue;
            if (!SpawnEscort(squad, slot, day)) break;
            toSpawn--;
        }
    }

    private static bool SpawnEscort(KnightSquadState squad, int slot, int day)
    {
        GameObject root = null;
        try
        {
            var position = Il2CppFastRead.Position(squad.Transform);
            position.x = FormationSlotX(squad.Knight, position.x, slot);
            var pool = _pool;
            BeforeEscortPoolSpawn(pool);
            root = pool.FastSpawn(position, Quaternion.identity);
            if (root != null) pool.LinkOriginIfNotLinked(root);
            var ghost = root != null ? root.GetComponent<WarriorGhostLeader>() : null;
            if (ghost == null || !Escorts.TryGetValue(ghost.Pointer, out var escort))
            {
                if (root != null) Pool.DespawnOrDestroy(root);
                return false;
            }
            if (escort.Squad != null) return false; // 已同步对象不能转移现有槽位的所有权。
            if (!squad.Roster.TryOccupy(slot, day))
            {
                RetireEscort(escort, EgyptKnightSquadPolicy.RetireReason.KnightUnavailable);
                return false;
            }

            if (ghost.GhostHolder == null) ghost.GhostHolder = EnsureGhostHolder();
            escort.Squad = squad;
            escort.Slot = slot;
            squad.Slots[slot] = escort;
            return true;
        }
        catch (Exception e)
        {
            LogFailure("spawn", e);
            if (root != null && root.activeInHierarchy) Pool.DespawnOrDestroy(root);
            return false;
        }
    }

    private static EgyptKnightSquadPolicy.RetireReason IneligibleReason()
        => ModConfig.Enabled?.Value == true ? EgyptKnightSquadPolicy.RetireReason.KnightUnavailable
            : EgyptKnightSquadPolicy.RetireReason.ModDisabled;

    private static void RetireSquad(KnightSquadState squad, EgyptKnightSquadPolicy.RetireReason reason)
    {
        for (int slot = 0; slot < squad.Slots.Length; slot++)
        {
            var escort = squad.Slots[slot];
            if (escort != null) RetireEscort(escort, reason);
        }
    }

    private static void ReleaseEscort(Escort escort, EgyptKnightSquadPolicy.RetireReason reason)
    {
        var squad = escort.Squad;
        escort.Squad = null;
        if (squad == null || squad.Slots[escort.Slot] != escort) return;
        squad.Slots[escort.Slot] = null;
        int day = reason == EgyptKnightSquadPolicy.RetireReason.CombatDeath ? Day : squad.Roster.RecordedDay;
        squad.Roster.Release(escort.Slot, day, reason);
    }

    private static void RetireEscort(Escort escort, EgyptKnightSquadPolicy.RetireReason reason)
    {
        // 先解绑，原生 Despawn 可同步触发 OnDisable。只有仍归属槽位的阵亡才记账。
        escort.Retiring = true;
        ReleaseEscort(escort, reason);
        if (!EgyptKnightSquadPolicy.ShouldDespawn(reason, NetworkBigBoss.HasWorldAuth, _unloading)
            || !Il2CppFastRead.IsLive(escort.Ghost) || !Il2CppFastRead.IsLive(escort.Root)
            || !Il2CppFastRead.ActiveInHierarchy(escort.Root)) return;

        try
        {
            StopEscortCombat(escort);
            ReleaseEscortScale(escort);
            if (Il2CppFastRead.HasWorldAuth() && escort.Ghost.GhostHolder == null)
                escort.Ghost.GhostHolder = EnsureGhostHolder();
            escort.Ghost.Despawn();
        }
        catch (Exception e) { LogFailure("despawn", e); }

        try
        {
            if (Il2CppFastRead.IsLive(escort.Root) && Il2CppFastRead.ActiveInHierarchy(escort.Root))
                Pool.DespawnOrDestroy(escort.Root);
        }
        catch (Exception e) { LogFailure("pool return", e); }
    }

    private static void OnPrepareUnload()
    {
        // 正在拆场景，无特效与无同步 RPC 回池，交由游戏统一释放层级。
        _unloading = true;
        var pool = _pool;
        UnloadScratch.Clear();
        foreach (var escort in Escorts.Values) UnloadScratch.Add(escort);
        for (int i = 0; i < UnloadScratch.Count; i++)
        {
            var escort = UnloadScratch[i];
            escort.Retiring = true;
            StopEscortSlash(escort);
            try
            {
                if (Il2CppFastRead.IsLive(escort.Root) && Il2CppFastRead.ActiveInHierarchy(escort.Root))
                {
                    if (Il2CppFastRead.IsLive(pool)) pool.FastDespawn(escort.Root, 0f, true);
                    else Pool.Despawn(escort.Root, false);
                }
            }
            catch { }
            try
            {
                if (Il2CppFastRead.IsLive(escort.Root) && escort.Root.activeSelf)
                    escort.Root.SetActive(false);
            }
            catch { }
        }
        UnloadScratch.Clear();
        Squads.Clear();
        Escorts.Clear();
        _pool = null;
    }

    private static void OnLevelLoaded()
    {
        foreach (var squad in Squads.Values)
            RetireSquad(squad, EgyptKnightSquadPolicy.RetireReason.WorldUnload);
        Squads.Clear();
        _unloading = false;
    }

    private static IGhostHolder EnsureGhostHolder()
    {
        if (Il2CppFastRead.IsLive(_ghostHolderObj) && _ghostHolder != null)
            return _ghostHolder;
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(EgyptKnightEscortGhostHolder)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(EgyptKnightEscortGhostHolder),
                new RegisterTypeOptions { Interfaces = new[] { typeof(IGhostHolder) } });
        var go = new GameObject("EgyptKnightSquadGhostHolder");
        UnityEngine.Object.DontDestroyOnLoad(go);
        var holder = go.AddComponent<EgyptKnightEscortGhostHolder>();
        _ghostHolderObj = go;
        _ghostHolder = holder.Cast<IGhostHolder>();
        return _ghostHolder;
    }

    private static void OnEscortEnabling(WarriorGhostLeader ghost)
    {
        var root = ghost.gameObject;
        if (!NetworkBigBoss.HasWorldAuth || root == null || !EgyptKnightSquadPolicy.IsEscortName(root.name)) return;
        if (Escorts.TryGetValue(ghost.Pointer, out var previous)) ForgetEscort(previous, killed: false);
        ghost._shouldCharge = false;
        ghost.GhostHolder = EnsureGhostHolder();
        Escorts[ghost.Pointer] = new Escort(ghost, root);
    }

    private static void OnEscortEnabled(WarriorGhostLeader ghost)
    {
        if (!Escorts.TryGetValue(ghost.Pointer, out var escort) || !NetworkBigBoss.HasWorldAuth) return;
        InitializeEscort(escort, applyEgyptScope: false);
    }

    private static void InitializeEscort(Escort escort, bool applyEgyptScope)
    {
        EnsureGhostHolder();
        var ghost = escort.Ghost;
        var mover = ghost._mover;
        escort.Mover = Il2CppFastRead.IsLive(mover) ? mover : ghost.GetComponent<Mover>();
        escort.PositionSync = escort.Root.GetComponent<PositionSync>();
        var persistent = escort.Root.GetComponent<Persistent>();
        if (persistent != null) persistent.SetPersistence(false);

        if (applyEgyptScope)
        {
            GreekScaleScope.ApplyYEgypt(escort.Transform, PatchRoles_EgyptSummonScale.AnubisWarriorScaleY);
            if (Il2CppFastRead.IsLive(escort.Mover))
                GreekScaleScope.RegisterEgypt(escort.Mover, PatchRoles_EgyptSummonScale.AnubisWarriorScaleY);
        }

        // 两个 OnEnable 后缀都是 Last，同属一个 Harmony owner。先显式交给缩放面板识别基线。
        RoleScaleRuntime.Track(ghost);
        MaintainEscortScale(escort);
    }

    internal static void OnClientPoolSpawn(GameObject root)
    {
        // 客户端原生 Awake 会停用护卫控制器，独立 relay 随根对象启用。
        if (_unloading || root == null) return;
        try
        {
            GrowClientPool(_pool);
            if (Il2CppFastRead.IsLive(_pool)) _pool.LinkOriginIfNotLinked(root);
            var ghost = root.GetComponent<WarriorGhostLeader>();
            if (ghost == null) return;
            if (Escorts.TryGetValue(ghost.Pointer, out var previous)) ForgetEscort(previous, killed: false);
            ghost._shouldCharge = false;
            var escort = new Escort(ghost, root);
            Escorts[ghost.Pointer] = escort;
            InitializeEscort(escort, applyEgyptScope: true);
        }
        catch (Exception e) { LogFailure("client spawn", e); }
    }

    internal static void OnClientPoolDespawn(GameObject root)
    {
        if (root == null || Il2CppFastRead.ActiveInHierarchy(root)) return;
        try
        {
            var ghost = root.GetComponent<WarriorGhostLeader>();
            if (ghost != null && Escorts.TryGetValue(ghost.Pointer, out var escort))
                ForgetEscort(escort, killed: false);
        }
        catch (Exception e) { LogFailure("client despawn", e); }
    }

    private static void OnEscortDisabled(WarriorGhostLeader ghost)
    {
        if (!NetworkBigBoss.HasWorldAuth) return; // 客户端由根对象 relay 负责。
        if (!Escorts.TryGetValue(ghost.Pointer, out var escort))
        {
            if (!_unloading && ghost.GhostHolder == null
                && Il2CppFastRead.IsLive(ghost.gameObject)
                && EgyptKnightSquadPolicy.IsEscortName(ghost.gameObject.name))
                ghost.GhostHolder = EnsureGhostHolder();
            return;
        }
        if (ghost.GhostHolder == null) ghost.GhostHolder = EnsureGhostHolder();
        ForgetEscort(escort, killed: !escort.Retiring && IsDead(ghost.damageable));
    }

    private static void ForgetEscort(Escort escort, bool killed)
    {
        Escorts.Remove(escort.Ghost.Pointer);
        StopEscortCombat(escort);
        ReleaseEscort(escort, killed ? EgyptKnightSquadPolicy.RetireReason.CombatDeath
            : EgyptKnightSquadPolicy.RetireReason.EscortDisabled);
        escort.Retiring = true;
        ReleaseEscortScale(escort);
    }

    private static void OnEscortDeath(WarriorGhostLeader ghost)
    {
        if (Escorts.TryGetValue(ghost.Pointer, out var escort) && !escort.Retiring)
            ReleaseEscort(escort, EgyptKnightSquadPolicy.RetireReason.CombatDeath);
    }

    internal static void MaintainAllEscortScales()
    {
        if (Escorts.Count == 0 || _unloading) return;
        foreach (var escort in Escorts.Values)
        {
            if (escort.Retiring || !Il2CppFastRead.IsLive(escort.Transform)) continue;
            MaintainEscortScale(escort);
        }
    }

    private static void MaintainEscortScale(Escort escort)
    {
        bool owned = Il2CppFastRead.IsLive(escort.Mover) && GreekScaleScope.HasActiveOwner(escort.Mover);
        if (!EgyptKnightSquadPolicy.TryGetScaleY(ModConfig.Enabled?.Value == true,
                owned, escort.Retiring, escort.BaselineY, out float y)) return;
        var scale = Il2CppFastRead.LocalScale(escort.Transform);
        if (MathF.Abs(scale.y - y) <= 0.001f) return;
        scale.y = y;
        Il2CppFastRead.TransformSetLocalScale(escort.Transform, scale);
    }

    private static void ReleaseEscortScale(Escort escort)
    {
        if (_unloading || !Il2CppFastRead.IsLive(escort.Transform)) return;
        GreekScaleScope.ClearCustomRoleY(escort.Transform);
        GreekScaleScope.Restore(escort.Transform);
        var scale = Il2CppFastRead.LocalScale(escort.Transform);
        if (MathF.Abs(scale.y - escort.BaselineY) <= 0.001f) return;
        scale.y = escort.BaselineY;
        Il2CppFastRead.TransformSetLocalScale(escort.Transform, scale);
    }

    private static void UpdateEscort(WarriorGhostLeader ghost)
    {
        if (Escorts.Count == 0 || !Escorts.TryGetValue(ghost.Pointer, out var escort)) return;
        if (!Il2CppFastRead.HasWorldAuth())
        {
            MaintainEscortScale(escort);
            return;
        }
        var squad = escort.Squad;
        if (squad == null || escort.Retiring) return;
        if (!IsEligibleEgyptKnight(squad))
        {
            if (IsWorldPaused()) return;
            RetireSquad(squad, IneligibleReason());
            return;
        }

        if (!Il2CppFastRead.IsLive(escort.Mover) || IsDead(ghost.damageable))
        {
            StopEscortCombat(escort);
            return;
        }

        MaintainEscortScale(escort);
        var knight = squad.Knight;
        float knightX = Il2CppFastRead.Position(squad.Transform).x;
        float escortX = Il2CppFastRead.Position(escort.Transform).x;
        int facing = FormationFacing(knight);
        bool charging = Il2CppFastRead.KnightIsCharging(knight);
        bool retreating = Il2CppFastRead.KnightIsRetreating(knight);
        float slotX = EgyptKnightSquadPolicy.ComputeFormationSlotX(knightX, escort.Slot, facing, charging, retreating);
        if (EgyptKnightSquadPolicy.ShouldRelocate(knightX, escortX))
        {
            RelocateEscortToFormation(escort, squad, slotX, facing);
            return;
        }

        if (!retreating && MathF.Abs(escortX - knightX) <= EgyptKnightSquadPolicy.HardLeash
            && UpdateEscortCombat(escort, squad, knightX, escortX))
            return;

        StopEscortCombat(escort);
        float distance = MathF.Abs(slotX - escortX);
        if (distance > SlotTolerance)
        {
            float speed = retreating ? Math.Max(ghost._runSpeed, knight._runSpeed)
                : !charging && distance <= 3f ? Math.Min(ghost._runSpeed, Math.Max(knight._walkSpeed, ghost._runSpeed * 0.6f))
                : ghost._runSpeed;
            SetGoal(escort, slotX, speed);
        }
        else
        {
            escort.Mover.Stop();
            escort.HasGoal = false;
            int currentFacing = Il2CppFastRead.LocalScale(escort.Transform).x > 0f ? 1 : -1;
            if (currentFacing != facing)
            {
                escort.Mover.SetDirection(facing);
                MaintainEscortScale(escort);
            }
        }
    }

    private static int FormationFacing(Knight knight) => Il2CppFastRead.KnightSide(knight) == Side.Left ? -1 : 1;

    private static float FormationSlotX(Knight knight, float knightX, int slot)
        => EgyptKnightSquadPolicy.ComputeFormationSlotX(knightX, slot, FormationFacing(knight),
            Il2CppFastRead.KnightIsCharging(knight), Il2CppFastRead.KnightIsRetreating(knight));

    private static void SetGoal(Escort escort, float goalX, float speed)
    {
        float now = Il2CppFastRead.TimeNow();
        if (escort.HasGoal && now < escort.NextGoalAt && MathF.Abs(escort.GoalX - goalX) <= GoalDrift
            && escort.GoalSpeed == speed) return;
        escort.Mover.SetGoal(goalX, speed);
        escort.GoalX = goalX;
        escort.GoalSpeed = speed;
        escort.NextGoalAt = now + GoalInterval;
        escort.HasGoal = true;
    }

    private static void RelocateEscortToFormation(Escort escort, KnightSquadState squad, float slotX, int facing)
    {
        // 原地同步重定位，保住槽位与当前受损血量，防止通过脱队回池刷新满血护卫。
        StopEscortCombat(escort);
        escort.Mover.Stop();
        escort.HasGoal = false;
        var pos = Il2CppFastRead.Position(escort.Transform);
        pos.x = slotX;
        pos.y = Il2CppFastRead.Position(squad.Transform).y;
        escort.Transform.position = pos;
        int currentFacing = Il2CppFastRead.LocalScale(escort.Transform).x > 0f ? 1 : -1;
        if (currentFacing != facing)
        {
            escort.Mover.SetDirection(facing);
            MaintainEscortScale(escort);
        }
        if (Il2CppFastRead.IsOnline() && Il2CppFastRead.IsLive(escort.PositionSync))
            escort.PositionSync.SendFullPos(false);
    }

    private static bool IsDamagedByKnight(Damageable enemy)
    {
        if ((enemy.damagedBy & DamageSource.Knight) == 0) return false;
        if (enemy.ignoredWhenInvulnerable) return true;
        if (enemy._isInvulnerable) return false;
        if (enemy.useHitPoints && enemy._hitPoints <= 0) return false;
        return ReferenceEquals(enemy._unitControllable, null) || enemy.IsDamagedBy(DamageSource.Knight);
    }

    private static bool TryEnemyX(Damageable enemy, out float x)
    {
        x = 0f;
        if (!Il2CppFastRead.IsLive(enemy) || Il2CppFastRead.DamageableIsDead(enemy)
            || !Il2CppFastRead.ComponentActiveInHierarchy(enemy)
            || !IsDamagedByKnight(enemy)) return false;
        x = Il2CppFastRead.ComponentPosition(enemy).x;
        return true;
    }

    private static bool TryAcquireEnemy(Escort escort, Knight knight, float knightX, float escortX, out float enemyX)
    {
        var ghost = escort.Ghost;
        bool charging = Il2CppFastRead.KnightIsCharging(knight);
        var enemy = ghost._enemy;
        if (TryEnemyX(enemy, out enemyX) && EgyptKnightSquadPolicy.WithinCombatLeash(knightX, enemyX, charging))
        {
            escort.CombatTarget = enemy;
            return true;
        }

        // 无 out 的重载在旧版和新版都有，返回原生对象，避免布尔装箱与重复构造包装器。
        var scanner = ghost._enemyScanner;
        var closest = scanner?.GetClosest();
        enemy = Il2CppFastRead.IsLive(closest) ? closest.GetComponent<Damageable>() : null;
        if (!TryEnemyX(enemy, out enemyX) || !EgyptKnightSquadPolicy.WithinCombatLeash(knightX, enemyX, charging))
        {
            enemy = null;
            // 最近对象可能在骑士圈外或免疫骑士伤害，使用这次扫描原有的结果缓存继续找可攻击目标。
            var candidates = scanner?._filtered;
            int count = candidates != null ? Math.Min(scanner._numFiltered, candidates.Length) : 0;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                var candidateRoot = candidates[i];
                var candidate = Il2CppFastRead.IsLive(candidateRoot) ? candidateRoot.GetComponent<Damageable>() : null;
                if (!TryEnemyX(candidate, out float x) || !EgyptKnightSquadPolicy.WithinCombatLeash(knightX, x, charging))
                    continue;
                float distance = MathF.Abs(x - escortX);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                enemyX = x;
                enemy = candidate;
            }
        }
        escort.CombatTarget = ghost._enemy = enemy;
        return !ReferenceEquals(enemy, null);
    }

    private static bool UpdateEscortCombat(Escort escort, KnightSquadState squad, float knightX, float escortX)
    {
        var ghost = escort.Ghost;
        if (!TryEnemyX(escort.CombatTarget, out float enemyX)
            || !EgyptKnightSquadPolicy.WithinHardLeash(knightX, escortX, enemyX))
        {
            StopEscortSlash(escort);
            escort.CombatTarget = null;
            if (!TryAcquireEnemy(escort, squad.Knight, knightX, escortX, out enemyX)) return false;
        }

        // 原生邻敌和格挡探针会写入 _enemy，挥击必须仍使用由拴绳判定的目标。
        if ((ghost._enemy?.Pointer ?? IntPtr.Zero) != (escort.CombatTarget?.Pointer ?? IntPtr.Zero))
            ghost._enemy = escort.CombatTarget;
#if MONO
        if (escort.Slash != null && ghost.IsSlashing)
#else
        if (escort.Slash != null && ghost._IsSlashing_k__BackingField)
#endif
        {
            if (Il2CppFastRead.TimeNow() - escort.SlashStartedAt < SlashTimeout) return true;
            StopEscortSlash(escort);
        }
        escort.Slash = null;

        float dx = enemyX - escortX;
        if (MathF.Abs(dx) <= ghost._slashRange * 0.9f)
        {
            escort.Mover.Stop();
            escort.HasGoal = false;
            int faceDir = dx >= 0f ? 1 : -1;
            int currentFacing = Il2CppFastRead.LocalScale(escort.Transform).x > 0f ? 1 : -1;
            if (currentFacing != faceDir)
            {
                escort.Mover.SetDirection(faceDir);
                MaintainEscortScale(escort);
            }
#if MONO
            if (!ghost.IsSlashing && ghost._cooldown <= 0f && CanEscortSlash(escort))
#else
            if (!ghost._IsSlashing_k__BackingField && ghost._cooldown <= 0f && CanEscortSlash(escort))
#endif
            {
                escort.SlashStartedAt = Il2CppFastRead.TimeNow();
#if KTC_GAME_248 || KTC_GAME_250
                escort.Slash = ghost.StartCoroutine(EgyptKnightSquadPolicy.ShouldUseSingleTargetSlash(ghost._slashSingleTargetOnly)
                    ? ghost.SlashSingleTarget() : ghost.Slash());
#else
                escort.Slash = ghost.StartCoroutine(ghost.Slash());
#endif
            }
        }
        else
        {
            SetGoal(escort, enemyX, ghost._runSpeed);
        }
        return true;
    }

    private static bool CanEscortSlash(Escort escort)
    {
        // 原生 Update 也会发起 Slash。只放行由有拴绳的护卫战斗驱动发起的判定。
        escort.CheckingSlash = true;
        try { return escort.Ghost.ShouldSlash(); }
        finally { escort.CheckingSlash = false; }
    }

    private static void StopEscortSlash(Escort escort)
    {
        if (escort.Slash != null)
        {
            try { escort.Ghost.StopCoroutine(escort.Slash); } catch { }
            escort.Slash = null;
        }
        escort.SlashStartedAt = 0f;
#if MONO
        if (Il2CppFastRead.IsLive(escort.Ghost) && escort.Ghost.IsSlashing)
#else
        if (Il2CppFastRead.IsLive(escort.Ghost) && escort.Ghost._IsSlashing_k__BackingField)
#endif
            escort.Ghost.StopSlashing();
    }

    private static void StopEscortCombat(Escort escort)
    {
        StopEscortSlash(escort);
        escort.CombatTarget = null;
        if (Il2CppFastRead.IsLive(escort.Ghost) && !ReferenceEquals(escort.Ghost._enemy, null))
            escort.Ghost._enemy = null;
    }

    private static void LogFailure(string stage, Exception e)
    {
        if (_loggedFailure) return;
        _loggedFailure = true;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[EgyptKnightSquad] " + stage + ": " + e);
    }

    [HarmonyPatch]
    private static class Hooks
    {
        [HarmonyPatch(typeof(PoolManager), nameof(PoolManager.InitPools))]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void PoolsInitialized(PoolManager __instance, bool __runOriginal)
        {
            if (__runOriginal && Managers.Inst?.pools == __instance) EnsurePools();
        }

        [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void PrepareUnload() => OnPrepareUnload();

        [HarmonyPatch(typeof(World), nameof(World.OnLevelLoaded))]
        [HarmonyPostfix, HarmonyPriority(Priority.First)]
        private static void LevelLoaded() => OnLevelLoaded();

        [HarmonyPatch(typeof(Knight), "OnEnable")]
        [HarmonyPrefix]
        private static void KnightEnabled(Knight __instance) => OnKnightEnabled(__instance);

        [HarmonyPatch(typeof(Knight), "OnDisable")]
        [HarmonyPrefix]
        private static void KnightDisabled(Knight __instance)
            => OnKnightRetiring(__instance, EgyptKnightSquadPolicy.RetireReason.KnightDisabled);

        [HarmonyPatch(typeof(Character), nameof(Character.Demote))]
        [HarmonyPrefix]
        private static void CharacterDemoting(Character __instance)
        {
            if (Squads.Count == 0 || !__instance.gameObject.CompareTag("Knight")) return;
            OnKnightRetiring(__instance.GetComponent<Knight>(), EgyptKnightSquadPolicy.RetireReason.Demoted);
        }

        [HarmonyPatch(typeof(Knight), nameof(Knight.OnEmbarkStart))]
        [HarmonyPrefix]
        private static void KnightBoarding(Knight __instance)
            => OnKnightRetiring(__instance, EgyptKnightSquadPolicy.RetireReason.Boarding);

        [HarmonyPatch(typeof(Knight), nameof(Knight.OnDisembarkComplete))]
        [HarmonyPostfix]
        private static void KnightDisembarked(Knight __instance) => OnKnightDisembarked(__instance);

        [HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.OnEnable))]
        [HarmonyPrefix]
        private static void EscortEnabling(WarriorGhostLeader __instance) => OnEscortEnabling(__instance);

        [HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.OnEnable))]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void EscortEnabled(WarriorGhostLeader __instance) => OnEscortEnabled(__instance);

        [HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.OnDisable))]
        [HarmonyPrefix]
        private static void EscortDisabled(WarriorGhostLeader __instance) => OnEscortDisabled(__instance);

        [HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.HandleOnDeath))]
        [HarmonyPrefix]
        private static void EscortDied(WarriorGhostLeader __instance) => OnEscortDeath(__instance);

        [HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.StartDeathCountdown))]
        [HarmonyPrefix]
        private static bool StartDeathCountdown(WarriorGhostLeader __instance)
        {
            if (ReferenceEquals(__instance, null)) return true;
            if (Escorts.ContainsKey(__instance.Pointer)) return false;
            var root = Il2CppFastRead.IsLive(__instance) ? __instance.gameObject : null;
            return !Il2CppFastRead.IsLive(root) || !EgyptKnightSquadPolicy.IsEscortName(root.name);
        }

        [HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.ShouldFollowPlayer))]
        [HarmonyPrefix]
        private static bool ShouldFollowPlayer(WarriorGhostLeader __instance, ref bool __result)
        {
            if (Escorts.Count == 0 || ReferenceEquals(__instance, null) || !Escorts.ContainsKey(__instance.Pointer))
                return true;
            __result = false;
            return false;
        }

        [HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.IsEnemyNearby))]
        [HarmonyPrefix]
        private static bool IsEnemyNearby(WarriorGhostLeader __instance, ref bool __result)
        {
            if (Escorts.Count == 0 || ReferenceEquals(__instance, null) || !Escorts.ContainsKey(__instance.Pointer))
                return true;
            __instance._shouldCharge = false;
            __result = false;
            return false;
        }

        [HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.ShouldSlash))]
        [HarmonyPrefix]
        private static bool ShouldSlash(WarriorGhostLeader __instance, ref bool __result)
        {
            if (Escorts.Count == 0 || ReferenceEquals(__instance, null)
                || !Escorts.TryGetValue(__instance.Pointer, out var escort))
                return true;
            if (escort.CheckingSlash) return true;
            __result = false;
            return false;
        }

        [HarmonyPatch(typeof(WarriorGhostLeader), nameof(WarriorGhostLeader.Update))]
        [HarmonyPostfix]
        private static void EscortUpdate(WarriorGhostLeader __instance) => UpdateEscort(__instance);
    }
#endif
}
#endif

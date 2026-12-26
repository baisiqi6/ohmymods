using System;
using System.Collections.Generic;
using HarmonyLib;
#if IL2CPP
using Il2CppInterop.Runtime.Attributes;
#endif
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;


namespace KingdomEnhancedMod;

/// <summary>
/// Bank assistants for the current world.
///
/// Security/integrity boundary:
/// - the only real Banker remains Kingdom.banker (and therefore the only NetID 903);
/// - assistant prefabs are constructed from rendering/animation data and contain only
///   SpriteRenderer, Animator, Rigidbody2D and PositionSync;
/// - only world-authority scans, claims, despawns coins and calls the atomic deposit entry;
/// - peers receive the deterministic synced-pool objects and PositionSync updates only.
///
/// World boundary: every entry point (creation, fixed-pool registration, Update,
/// claims, pickups and restock reservations) is gated by GreekBankScope — the current
/// world only. Disabling the mod freezes procurement and releases local
/// reservations and drops this mod's actor/claim references; native rollback is applied
/// only to objects still inside the current gameLayer, so nothing from an unloaded
/// scene can receive an RPC or a write while another world is active.
/// </summary>
public static class PatchEconomy_BankAssistants
{
    // 0.6s keeps the same deterministic round-robin semantics while halving
    // whole-island registrar scans on crowded islands.
    internal const float SCAN_INTERVAL = 0.6f;
    internal const float COIN_MATURITY_SECONDS = 3f;
    // 每趟收集目标（2026-09-15 用户反馈：连续投币时助手每趟只收几枚就回家。真实原因是
    // 成熟快照一断流就 TeleportHome，与容量无关——容量下限是 100）。容量 helper 语义与
    // 下限不动，TripTarget 只是“这一趟收够了”的阈值：20 恒低于容量下限，完成检查
    // （扫描收工 / 链式补位 / 选择收集者）全部以它为准。
    internal const int TRIP_TARGET = 20;
    // 断流等待：活跃且本趟已收 >0 但未满趟、又找不到下一枚合法成熟币时，原地静止等一个
    // 有界时长 = 首个成熟币观察期 + 2 个扫描周期（3 + 2×0.6 = 4.2s）：断流当帧新落的币
    // 3s 成熟，再给一个扫描周期找到它；到点仍无币才回家收工。deadline 只建立一次、不续期。
    internal const float WAIT_GAP_SECONDS = COIN_MATURITY_SECONDS + 2f * SCAN_INTERVAL;
    // 农田币独立成熟时长（2026-08-30 需求）：农田币在玩家脚边成串弹出
    // （Farmland.DropCoins 每 0.1s 一枚），且原生 pickUpPolicy=Nobody 只有玩家能捡。
    // 3s 会在玩家弯腰捡币半途就吸走；取 4×3s=12s，约一个完整收获-捡币周期，
    // 给玩家留出自己捡的明显窗口。Wildlife 类币不会自动消失，晚吸无经济损失。
    internal const float FARM_COIN_MATURITY_SECONDS = 3f;
    internal const float SWEEP_RADIUS = 0.35f;
    // Registrar already iterates its central dropped-item list. Using the full float
    // range preserves the promised whole-island scan on unusually long islands.
    internal const float WORLD_SCAN_RANGE = float.MaxValue;
    internal const float TELEPORT_APPROACH_DISTANCE = 2f;
    internal const float PICKUP_DISTANCE = 0.22f;
    internal const float ASSISTANT_RUN_SPEED = 3.2f;
    internal const float ASSISTANT_PATROL_SPEED = 0.8f;
    internal const float PATROL_HALF_WIDTH = 0.35f;
    internal const float WALL_MARGIN = 0.25f;
    internal const int SCAN_BUFFER_SIZE = 1024;
    internal const string ASSISTANT_PREFIX = "KEM_BankAssistant_";

    // Fixed IDs are deliberately outside the native pools and the existing 30000+
    // cross-biome role sequence. Both peers register these in the same fixed order.
    // 30120..30128: native slots 0..3 and 8, custom atlas slots 4..7.
    // Castle/Crossbowman allocator reservations follow this range.
    private static readonly short[] PoolSyncIds =
        { 30120, 30121, 30122, 30123, 30124, 30125, 30126, 30127, 30128 };

    private const int EgyptBiomeIndex = 6; // Not exposed by the 2.4.0/2.4.3 interop.
    private const int BaseControllerIndex = 0;
    private const int EgyptControllerIndex = 5;
    private static readonly (int Biome, string Name)[] NativeControllers =
    {
        (BiomeHolder.OakAndBirchBiomeIndex, "banker"),
        (BiomeHolder.BambooBiomeIndex, "banker_bamboo"),
        (BiomeHolder.DeadlandsBiomeIndex, "banker_deadlands"),
        (BiomeHolder.NorselandsBiomeIndex, "banker_norselands"),
        (BiomeHolder.GreeceBiomeIndex, "banker_greece"),
        (EgyptBiomeIndex, "banker_egypt")
    };
    private static readonly string[] AtlasNames =
        { "banker_eastern", "banker_desert", "banker_royal", "banker_dwarf" };

    internal static readonly float[] HomeOffsets =
        { -1.65f, -0.75f, 1.05f, 1.95f, -2.55f, -1.20f, 0.15f, 2.85f, 1.50f };
    internal const int AssistantSlotCount = 9;

    internal static bool IsAtlasSlot(int slot)
        => slot >= BankAssistantAtlasVisuals.FirstSlot && slot <= BankAssistantAtlasVisuals.LastSlot;

    internal static int ExpectedActiveSlotCount => _expectedActiveSlots;

    private static readonly GameObject[] Prefabs = new GameObject[AssistantSlotCount];
    private static readonly string[] SlotVisualNames = new string[AssistantSlotCount];
    internal static string SlotVisualName(int index) => SlotVisualNames[index];
    // Greek calibration follows the controller, independent of slot and source banker height.
    private static readonly float[] GreekVisualScaleY = new float[AssistantSlotCount];
    private static readonly Pool[] Pools = new Pool[AssistantSlotCount];
#if IL2CPP
    private static readonly (IntPtr ActorPtr, IntPtr PoolPtr, IntPtr PrefabPtr, IntPtr ListPtr, int Version, int Size)[]
        AtlasVisualProof = new (IntPtr, IntPtr, IntPtr, IntPtr, int, int)[AssistantSlotCount];
#endif
    private static readonly IntPtr[] OwnedPoolPointers = new IntPtr[AssistantSlotCount];
    private static readonly IntPtr[] RegisteredPoolManagers = new IntPtr[AssistantSlotCount];
    private static readonly IntPtr[] RegisteredSyncPairs = new IntPtr[AssistantSlotCount];
    private static readonly string[] OwnedPrefabNames = new string[AssistantSlotCount];
    private static Banker _bankerPrefab;
    private static bool _registeredCoordinatorType;
    private static int _prefabsBiomeIndex = -1;
    private static int _expectedActiveSlots;
    private static bool _loggedControllerSet;
    private static float _nextControllerResolveAt;
    private static string _lastControllerFailure;
#if IL2CPP && !ANDROID
    private static (IntPtr BankerPtr, int BankerId, IntPtr ManagerPtr, int ManagerId,
        IntPtr RegistryPtr, int Biome, int Paths) _readyPools;

    internal static bool PoolsReady(Banker banker, PoolManager manager)
    {
        var ready = _readyPools;
        if (ready.RegistryPtr == IntPtr.Zero || !BankAssistantHotRead.Live(banker) || !BankAssistantHotRead.Live(manager)
            || ready.BankerPtr != banker.Pointer || ready.BankerId != Il2CppFastRead.InstanceId(banker)
            || ready.ManagerPtr != manager.Pointer || ready.ManagerId != Il2CppFastRead.InstanceId(manager)
            || ready.RegistryPtr != (manager.cachedSyncIdPoolPairs?.Pointer ?? IntPtr.Zero)
            || ready.Biome != Il2CppFastRead.BiomeIndex()) return false;
        var holder = Il2CppFastRead.BiomeHolderInst();
        return BankAssistantHotRead.Live(holder) && ready.Paths == (holder.biomePathStrings?.Length ?? 0);
    }

    internal static void InvalidatePoolRegistrations()
    {
        _readyPools = default;
        Array.Clear(RegisteredPoolManagers, 0, RegisteredPoolManagers.Length);
        Array.Clear(RegisteredSyncPairs, 0, RegisteredSyncPairs.Length);
    }
#endif

    public static void EnsureForMainBanker(Banker banker)
    {
        // 唯一世界判定：当前世界明确就绪才创建/绑定助手与固定池。
        if (!GreekBankScope.IsCurrentBanker(banker)) return;

        EnsureInjectedTypes();

        BankAssistantCoordinator existing = banker.GetComponent<BankAssistantCoordinator>();
        if (existing == null)
            existing = banker.gameObject.AddComponent<BankAssistantCoordinator>();

        BankAssistantCoordinator.AttachTo(banker);
        var managers = Managers.Inst;
        if (managers != null && managers.pools != null)
            EnsurePools(banker, managers.pools);
    }

    /// <summary>
    /// 供 Banker.Update 低频重试：当前世界本体是否已经绑定协调器。Awake 可能早于
    /// 当前世界/层就绪，那时 EnsureForMainBanker 会被身份闸门挡下。
    /// 纯静态判定，不做 GetComponent（协调器类型注入前不能查组件）。
    /// </summary>
    internal static bool IsBound(Banker banker)
    {
        BankAssistantCoordinator coordinator = BankAssistantCoordinator.Instance;
        Banker main = BankAssistantCoordinator.MainBanker;
        return banker != null && coordinator != null && main != null
            && banker.Pointer == main.Pointer;
    }

    public static void HandlePoolManagerRebuilt(PoolManager poolManager)
    {
        // PoolManager 重建后所有缓存句柄都失效：无论当前世界，先无条件失效，
        // 否则旧世界的 Pool 句柄会被带回新世界继续使用。
        ClearPoolHandles();
        if (!GreekBankScope.IsActive || poolManager == null) return;

        EnsureInjectedTypes();
        BankAssistantCoordinator.HandlePoolRebuild(poolManager);
        if (BankAssistantCoordinator.HasMainBanker) return;

        // PoolManager commonly initializes before Castle creates the runtime Banker.
        // Register on both peers from the inert resource prefab so an early host spawn
        // can never arrive before the client knows these fixed pool IDs.
        Banker source = FindBankerPrefab();
        if (source != null) EnsurePools(source, poolManager);
    }

#if ANDROID
    /// <summary>
    /// InitPools 正常返回后的纯池登记入口：只注入类型、选取当前 main banker 或资源
    /// prefab，并调用原 EnsurePools；不执行 ClearPoolHandles/Flush/ResetAll 等业务收尾。
    /// </summary>
    internal static void EnsurePreparedPools(PoolManager poolManager)
    {
        if (poolManager == null || !GreekBankScope.IsActive) return;
        for (int i = 0; i < RegisteredPoolManagers.Length; i++)
        {
            RegisteredPoolManagers[i] = IntPtr.Zero;
            RegisteredSyncPairs[i] = IntPtr.Zero;
        }
        EnsureInjectedTypes();
        Banker source = BankAssistantCoordinator.HasMainBanker
            ? BankAssistantCoordinator.MainBanker
            : FindBankerPrefab();
        if (source != null) EnsurePools(source, poolManager);
    }
#endif
    private static void EnsureInjectedTypes()
    {
        if (_registeredCoordinatorType) return;
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(BankAssistantCoordinator)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(BankAssistantCoordinator));
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(BankAssistantVisualLifecycle)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(BankAssistantVisualLifecycle));
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(BankAssistantVisualDriver)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(BankAssistantVisualDriver));
        _registeredCoordinatorType = true;
    }

    internal static void EnsurePools(Banker banker, PoolManager poolManager)
    {
        // 仅在当前世界明确就绪时注册固定同步池。
        if (!GreekBankScope.IsActive || !BankAssistantHotRead.Live(banker) || !BankAssistantHotRead.Live(poolManager)) return;

#if ANDROID
        // A biome change may retire native registrations as well as create them.
        if (!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(poolManager)) return;
#endif
#if IL2CPP && !ANDROID
        _readyPools = default;
#endif
        EnsurePrefabs(banker, poolManager);
        IntPtr managerPtr = poolManager.Pointer;
        var bySyncId = poolManager.cachedSyncIdPoolPairs;
#if IL2CPP
        IntPtr syncPairsPtr = !ReferenceEquals(bySyncId, null) ? bySyncId.Pointer : IntPtr.Zero;
#else
        IntPtr syncPairsPtr = !ReferenceEquals(bySyncId, null)
            ? (IntPtr)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(bySyncId)
            : IntPtr.Zero;
#endif
#if IL2CPP && !ANDROID
        int registeredSlots = 0;
#endif
        for (int i = 0; i < Prefabs.Length; i++)
        {
            GameObject prefab = Prefabs[i];
            if (!BankAssistantHotRead.Live(prefab)) continue;

            short syncId = PoolSyncIds[i];
            Pool existingPool = Pools[i];
            if (RegisteredPoolManagers[i] == managerPtr
                && RegisteredSyncPairs[i] == syncPairsPtr
                && BankAssistantHotRead.Live(existingPool)
                && existingPool.Pointer == OwnedPoolPointers[i]
                && BankAssistantHotRead.Live(existingPool.prefab)
                && existingPool.prefab.Pointer == prefab.Pointer
                && existingPool.syncID == syncId)
            {
#if IL2CPP && !ANDROID
                if (i < _expectedActiveSlots) registeredSlots++;
#endif
                continue;
            }

            Pool byId = null;
#if IL2CPP
            if (!ReferenceEquals(bySyncId, null) && bySyncId.TryGetValue(syncId, out byId))
            {
#else
            if (bySyncId != null
                && bySyncId.ContainsKey(syncId))
            {
                byId = bySyncId[syncId];
#endif
                if (!BankAssistantHotRead.Live(byId) || !BankAssistantHotRead.Live(byId.prefab)
                    || byId.prefab.Pointer != prefab.Pointer)
                {
                    string conflict = BankAssistantHotRead.Live(byId) && BankAssistantHotRead.Live(byId.prefab)
                        ? byId.prefab.name : "<null>";
                    KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                        "[BankAssistants] Refusing syncID " + syncId
                        + ": already owned by " + conflict);
                    Pools[i] = null;
                    RegisteredPoolManagers[i] = IntPtr.Zero;
                    RegisteredSyncPairs[i] = IntPtr.Zero;
                    continue;
                }
            }

            Pool pool = byId ?? Pool.GetPoolFromPrefabAsset(prefab);
            if (!BankAssistantHotRead.Live(pool))
            {
                DestroyOrphanPools(poolManager, prefab);
                pool = poolManager.CreatePoolFor(prefab);
            }
            if (!BankAssistantHotRead.Live(pool))
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                    "[BankAssistants] CreatePoolFor failed: " + prefab.name);
                continue;
            }

            pool.preload = 0;
            pool.sync = true;
            pool.syncID = syncId;
            pool.capacity = 0;
            pool.expendable = false;

            if (poolManager.cachedPools != null && !poolManager.cachedPools.Contains(pool))
                poolManager.cachedPools.Add(pool);
            string prefabName = prefab.name;
            if (poolManager.cachedNamePoolPairs != null)
                poolManager.cachedNamePoolPairs[prefabName] = pool;
            if (!ReferenceEquals(bySyncId, null))
                bySyncId[syncId] = pool;

            Pools[i] = pool;
            OwnedPoolPointers[i] = pool.Pointer;
            RegisteredPoolManagers[i] = managerPtr;
            RegisteredSyncPairs[i] = syncPairsPtr;
            OwnedPrefabNames[i] = prefabName;
#if IL2CPP && !ANDROID
            if (i < _expectedActiveSlots) registeredSlots++;
#endif
        }
#if IL2CPP && !ANDROID
        // Partial loads and ID conflicts must keep retrying through the normal path.
        if (syncPairsPtr != IntPtr.Zero && registeredSlots > 0 && registeredSlots == _expectedActiveSlots)
        {
            var holder = Il2CppFastRead.BiomeHolderInst();
            if (BankAssistantHotRead.Live(holder) && Il2CppFastRead.BiomeIndex() == _prefabsBiomeIndex)
                _readyPools = (banker.Pointer, Il2CppFastRead.InstanceId(banker),
                    managerPtr, Il2CppFastRead.InstanceId(poolManager),
                    syncPairsPtr, _prefabsBiomeIndex, holder.biomePathStrings?.Length ?? 0);
        }
#endif
    }

    private static void EnsurePrefabs(Banker banker, PoolManager poolManager)
    {
#if IL2CPP
        BiomeHolder holder = Il2CppFastRead.BiomeHolderInst();
        int currentBiome = Il2CppFastRead.BiomeIndex();
#else
        BiomeHolder holder = BiomeHolder.Inst;
        int currentBiome = holder != null ? holder.BiomeIndex : -1;
#endif
        if (currentBiome < 0 || !BankAssistantHotRead.Live(holder)) return;
        if (_prefabsBiomeIndex != currentBiome)
        {
            for (int i = 0; i < Prefabs.Length; i++)
                RetirePrefabSlot(i, poolManager);
            ClearPoolHandles();
            _loggedControllerSet = false;
            _lastControllerFailure = null;
            _nextControllerResolveAt = 0f;
            _expectedActiveSlots = 0;
            _prefabsBiomeIndex = currentBiome;
        }

        var paths = holder.biomePathStrings;
        bool? hasEgypt = HasEgyptBiome(paths?.Length ?? 0, currentBiome);
        int expected = hasEgypt.HasValue
            ? SlotCountFor(hasEgypt.Value) : _expectedActiveSlots;
        if (expected > 0 && expected == _expectedActiveSlots)
        {
            bool allReady = true;
            for (int i = 0; i < expected; i++)
                allReady &= BankAssistantHotRead.Live(Prefabs[i]);
            if (allReady) return;
        }

        // EnsurePools is called from Update. Retry later if the biome asset graph is
        // still loading, but never rescan resources or repeat the same error per frame.
        if (BankAssistantHotRead.UnscaledTime() < _nextControllerResolveAt) return;
        _nextControllerResolveAt = BankAssistantHotRead.UnscaledTime() + 2f;

        Animator sourceAnimator = banker.GetComponent<Animator>();
        SpriteRenderer sourceRenderer = banker.GetComponent<SpriteRenderer>();
        if (!TryResolveControllers(sourceAnimator, holder, currentBiome, hasEgypt,
                out RuntimeAnimatorController[] controllers, out int excluded, out bool resolvedEgypt))
            return;

        _expectedActiveSlots = SlotCountFor(resolvedEgypt);
        if (!resolvedEgypt) RetirePrefabSlot(AssistantSlotCount - 1, poolManager);
        // 图集未全部就绪时只登记原生模板，不拿原生皮肤代替自绘槽。
        bool atlasReady = BankAssistantAtlasVisuals.EnsureAssets();
        int native = 0;
        for (int i = 0; i < _expectedActiveSlots; i++)
        {
            bool atlas = IsAtlasSlot(i);
            if (!atlas)
                while (!IsNativeAssistant(native, excluded, resolvedEgypt)) native++;
            int controllerIndex = atlas ? BaseControllerIndex : native++;
            if (Prefabs[i] != null || (atlas && !atlasReady)) continue;

            RuntimeAnimatorController controller = controllers[controllerIndex];
            string visualName = atlas ? AtlasNames[i - BankAssistantAtlasVisuals.FirstSlot]
                : NativeControllers[controllerIndex].Name;
            GameObject prefab = new GameObject(ASSISTANT_PREFIX + i + "_" + visualName);
            prefab.SetActive(false);
            prefab.hideFlags = HideFlags.HideAndDontSave;
            prefab.layer = banker.gameObject.layer;
            GreekVisualScaleY[i] = visualName switch
            {
                "banker" => 0.70f * 32f / 24f,
                "banker_deadlands" => 0.70f * 32f / 19f,
                "banker_norselands" => 1.2f,
                "banker_egypt" => 1.075f,
                _ => 1.0f
            };
            prefab.transform.localScale = GreekScaleScope.NativeScale(banker.transform);

            SpriteRenderer renderer = prefab.AddComponent<SpriteRenderer>();
            if (sourceRenderer != null)
            {
                renderer.sprite = sourceRenderer.sprite;
                renderer.sharedMaterial = sourceRenderer.sharedMaterial;
                renderer.color = sourceRenderer.color;
                renderer.flipX = sourceRenderer.flipX;
#if !ANDROID
                renderer.flipY = sourceRenderer.flipY;
#endif
                renderer.sortingLayerID = sourceRenderer.sortingLayerID;
                renderer.sortingOrder = sourceRenderer.sortingOrder;
            }

            Animator animator = prefab.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
#if ANDROID
            // Android 2.4 的 Animator avatar/applyRootMotion setter 与 updateMode getter
            // 同样缺失（MissingICall）。2D sprite 模板不依赖 avatar 或 root motion，
            // 显式写原生 Normal（0，scaled time）建立暂停契约，不读源未知 getter；
            // 坐标仍由 PositionSync 驱动。其余 culling 等复制保持不变。
            animator.updateMode = AnimatorUpdateMode.Normal;
            if (sourceAnimator != null)
                animator.cullingMode = sourceAnimator.cullingMode;
#else
            if (sourceAnimator != null)
            {
                animator.avatar = sourceAnimator.avatar;
                animator.applyRootMotion = false;
                animator.updateMode = sourceAnimator.updateMode;
                animator.cullingMode = sourceAnimator.cullingMode;
            }
#endif

            Rigidbody2D body = prefab.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Kinematic;
            body.gravityScale = 0f;
            body.constraints = RigidbodyConstraints2D.FreezeRotation;

            PositionSync positionSync = prefab.AddComponent<PositionSync>();
            positionSync.onConnectPosSync = true;
            positionSync.syncDeltaThreshold = 0.04f;
            positionSync.syncTimeMinInterval = 0.1f;
            positionSync.enforceHeadingSync = true;
            positionSync.fullAccuracyYSync = true;
            positionSync.disableAnimPassthrough = true;
            prefab.AddComponent<BankAssistantVisualLifecycle>();

            // Static invariant: the assistant is not a second bank account or persistence owner.
            if (prefab.GetComponent<Banker>() != null || prefab.GetComponent<Wallet>() != null
                || prefab.GetComponent<Persistent>() != null)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                    "[BankAssistants] Forbidden component found on " + prefab.name);
                UnityEngine.Object.Destroy(prefab);
                continue;
            }

            Prefabs[i] = prefab;
            SlotVisualNames[i] = visualName;
        }
    }

    private static void RetirePrefabSlot(int slot, PoolManager poolManager)
    {
#if IL2CPP && !ANDROID
        _readyPools = default;
#endif
        GameObject prefab = Prefabs[slot];
        IntPtr ownedPoolPtr = OwnedPoolPointers[slot];
        string ownedName = prefab != null ? prefab.name : OwnedPrefabNames[slot];
        short syncId = PoolSyncIds[slot];
        // The manager may survive the world switch (and the old prefab may already be Unity fake-null).
        // Unlink only the pool proven to belong to this slot's previous registration, never a foreign ID owner.
        bool canUnlinkManager = poolManager != null && poolManager.cachedSyncIdPoolPairs != null;
        if (canUnlinkManager && poolManager.cachedSyncIdPoolPairs.TryGetValue(syncId, out Pool pool))
        {
            bool ownedByPrefab = prefab != null && pool != null && pool.prefab != null
                && pool.prefab.Pointer == prefab.Pointer;
            bool ownedByPool = ownedPoolPtr != IntPtr.Zero && !ReferenceEquals(pool, null)
                && pool.Pointer == ownedPoolPtr;
            if (ownedByPrefab || ownedByPool)
            {
                poolManager.cachedSyncIdPoolPairs.Remove(syncId);
                if (poolManager.cachedNamePoolPairs != null && !string.IsNullOrEmpty(ownedName)
                    && poolManager.cachedNamePoolPairs.TryGetValue(ownedName, out Pool named)
                    && !ReferenceEquals(named, null)
                    && ((!ReferenceEquals(pool, null) && named.Pointer == pool.Pointer)
                        || (ownedPoolPtr != IntPtr.Zero && named.Pointer == ownedPoolPtr)))
                    poolManager.cachedNamePoolPairs.Remove(ownedName);
                if (!ReferenceEquals(pool, null))
                {
                    poolManager.cachedPools?.Remove(pool);
                    if (pool != null) UnityEngine.Object.Destroy(pool.gameObject);
                }
            }
        }
        if (prefab != null)
            UnityEngine.Object.Destroy(prefab);
        Prefabs[slot] = null;
        SlotVisualNames[slot] = null;
        Pools[slot] = null;
        RegisteredPoolManagers[slot] = IntPtr.Zero;
        RegisteredSyncPairs[slot] = IntPtr.Zero;
        if (canUnlinkManager || ownedPoolPtr == IntPtr.Zero)
        {
            OwnedPoolPointers[slot] = IntPtr.Zero;
            OwnedPrefabNames[slot] = null;
        }
        else
            OwnedPrefabNames[slot] = ownedName;
    }

    private static int SlotCountFor(bool hasEgypt) => hasEgypt ? AssistantSlotCount : AssistantSlotCount - 1;

    // Without path metadata, the current Egypt biome proves support. Otherwise
    // defer the answer until the loaded controller/swap graph has been scanned.
    private static bool? HasEgyptBiome(int biomePathCount, int currentBiome)
        => biomePathCount > 0 ? biomePathCount > EgyptBiomeIndex
            : currentBiome == EgyptBiomeIndex ? true : null;

    private static bool IsNativeAssistant(int index, int excluded, bool hasEgypt)
        => index != excluded && (hasEgypt || index != EgyptControllerIndex);

    private static bool NeedsController(int index, int excluded, bool hasEgypt)
        => index == BaseControllerIndex || IsNativeAssistant(index, excluded, hasEgypt);

    private static bool TryResolveControllers(Animator sourceAnimator, BiomeHolder holder,
        int currentBiome, bool? knownEgypt, out RuntimeAnimatorController[] resolved,
        out int excluded, out bool hasEgypt)
    {
        resolved = new RuntimeAnimatorController[NativeControllers.Length];
        excluded = BaseControllerIndex; // 80s and any other unmapped world use the base exclusion.
        hasEgypt = knownEgypt.GetValueOrDefault();
#if ANDROID
        // avatar getter 可用但 setter 缺失：源 bank 使用 avatar 时无法复制，必须在
        // 任何资源查询/成功日志之前 fail closed，且复用同一去重失败 owner。
        if (!AndroidSourceAvatarSupported(sourceAnimator)) return false;
#endif
        int ambiguousNames = 0;

        RuntimeAnimatorController liveController = sourceAnimator != null
            ? sourceAnimator.runtimeAnimatorController : null;
        ConsiderController(liveController, resolved, ref ambiguousNames);
#if ANDROID
        // 当前 Android 2.4 运行时无法解析
        // AnimatorOverrideController.runtimeAnimatorController 底层 getter（MissingICall）。
        // 这里裁掉 AOC 解包与下方 AOC 专用扫描；controller 集合仍由 live Animator
        // controller、BiomeHolder 的 original/swap 与唯一 RuntimeAnimatorController
        // 查询提供，缺名时继续 fail closed，不做 getter 替身或回退扫描。
#endif
#if !ANDROID
        AnimatorOverrideController liveOverride = liveController as AnimatorOverrideController;
        if (liveOverride != null)
            ConsiderController(liveOverride.runtimeAnimatorController, resolved, ref ambiguousNames);
#endif

        // These preload entries are the authoritative biome asset graph. Unlike
        // Resources.LoadAll(""), they retain direct references to animator overrides
        // that do not live in a Resources folder.
        if (holder.biomePreloadData != null)
        {
            for (int i = 0; i < holder.biomePreloadData.Length; i++)
                GatherSwapControllers(holder.biomePreloadData[i], resolved, ref ambiguousNames);
        }
        if (holder.biomeData != null)
        {
            for (int i = 0; i < holder.biomeData.Length; i++)
            {
                BiomeData data = holder.biomeData[i];
                if (data != null)
                    GatherSwapControllers(data.swapData, resolved, ref ambiguousNames);
            }
        }

        (excluded, hasEgypt) = ControllerScope(resolved, currentBiome, knownEgypt);
        if (MissingRequiredControllers(resolved, excluded, hasEgypt))
        {
            // Preload tables can omit animator overrides. Consider every full swap table for ambiguity.
            var paths = holder.biomePathStrings;
            for (int i = 0; i < (paths?.Length ?? 0); i++)
            {
                string path = paths[i];
                if (string.IsNullOrEmpty(path)) continue;
                BiomeData data = Resources.Load<BiomeData>(path);
                if (data != null)
                    GatherSwapControllers(data.swapData, resolved, ref ambiguousNames);
            }
            (excluded, hasEgypt) = ControllerScope(resolved, currentBiome, knownEgypt);
        }

        if (MissingRequiredControllers(resolved, excluded, hasEgypt))
        {
            // Runtime discovery catches loaded controllers outside the biome asset graph.
            var loadedControllers = Resources.FindObjectsOfTypeAll<RuntimeAnimatorController>();
            for (int i = 0; i < loadedControllers.Length; i++)
                ConsiderController(loadedControllers[i], resolved, ref ambiguousNames);
#if !ANDROID
            var loadedOverrides = Resources.FindObjectsOfTypeAll<AnimatorOverrideController>();
            for (int i = 0; i < loadedOverrides.Length; i++)
            {
                ConsiderController(loadedOverrides[i], resolved, ref ambiguousNames);
                ConsiderController(loadedOverrides[i]?.runtimeAnimatorController, resolved, ref ambiguousNames);
            }
#endif
            (excluded, hasEgypt) = ControllerScope(resolved, currentBiome, knownEgypt);
        }

        bool ambiguous = false;
        string missing = "";
        bool duplicateInstance = false;
        var ids = new HashSet<int>();
        for (int i = 0; i < resolved.Length; i++)
        {
            if (!NeedsController(i, excluded, hasEgypt)) continue;
            ambiguous |= (ambiguousNames & (1 << i)) != 0;
            RuntimeAnimatorController controller = resolved[i];
            if (controller == null)
            {
                missing += (missing.Length == 0 ? "" : ",") + NativeControllers[i].Name;
            }
            else if (!ids.Add(controller.GetInstanceID()))
            {
                duplicateInstance = true;
            }
        }

        if (ambiguous || duplicateInstance || missing.Length != 0)
        {
            string failure = "missing=" + (missing.Length == 0 ? "none" : missing)
                + "; ambiguousNames=" + ambiguous
                + "; duplicateInstances=" + duplicateInstance;
#if ANDROID
            LogAndroidControllerFailure(failure);
#else
            if (!string.Equals(_lastControllerFailure, failure, StringComparison.Ordinal))
            {
                _lastControllerFailure = failure;
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                    "[BankAssistants] Banker controller set unavailable; assistants fail closed ("
                    + failure + ")");
            }
#endif
            return false;
        }

        _lastControllerFailure = null;
        if (!_loggedControllerSet)
        {
            _loggedControllerSet = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                "[BankAssistants] Resolved unique banker controllers for biome " + currentBiome);
        }
        return true;
    }

    private static (int Excluded, bool HasEgypt) ControllerScope(RuntimeAnimatorController[] resolved,
        int currentBiome, bool? knownEgypt)
    {
        bool hasEgypt = knownEgypt ?? (resolved[EgyptControllerIndex] != null);
        for (int i = 0; i < NativeControllers.Length; i++)
            if (NativeControllers[i].Biome == currentBiome && (hasEgypt || i != EgyptControllerIndex))
                return (i, hasEgypt);
        return (BaseControllerIndex, hasEgypt);
    }

    private static bool MissingRequiredControllers(RuntimeAnimatorController[] resolved, int excluded, bool hasEgypt)
    {
        for (int i = 0; i < resolved.Length; i++)
            if (NeedsController(i, excluded, hasEgypt) && resolved[i] == null) return true;
        return false;
    }
#if ANDROID
    /// <summary>
    /// 源 banker 使用 avatar 时无法把 avatar 复制到 2D 模板（setter MissingICall）。
    /// getter 可用，因此只读验证；非 null 复用 _lastControllerFailure 同一 owner 去重，
    /// 在任何资源查询与成功日志之前 fail closed，恢复 null 后下一次正常解析。
    /// </summary>
    private static bool AndroidSourceAvatarSupported(Animator sourceAnimator)
    {
        if (sourceAnimator == null || sourceAnimator.avatar == null) return true;
        LogAndroidControllerFailure("unsupported-avatar");
        return false;
    }

    private static void LogAndroidControllerFailure(string failure)
    {
        if (string.Equals(_lastControllerFailure, failure, StringComparison.Ordinal)) return;
        _lastControllerFailure = failure;
        KingdomEnhancedPlugin.Instance?.LogSource.LogError(
            "[BankAssistants] Banker controller set unavailable; assistants fail closed ("
            + failure + ")");
    }
#endif

    private static void GatherSwapControllers(BiomeSwapData swapData,
        RuntimeAnimatorController[] resolved, ref int ambiguousNames)
    {
        if (swapData == null || swapData.animatorSwapPool == null) return;
        for (int i = 0; i < swapData.animatorSwapPool.Count; i++)
        {
            BiomeSwapData.AnimatorSwapData item = swapData.animatorSwapPool[i];
            if (item == null) continue;
            ConsiderController(item.original, resolved, ref ambiguousNames);
            ConsiderController(item.swap, resolved, ref ambiguousNames);
        }
    }

    private static void ConsiderController(RuntimeAnimatorController candidate,
        RuntimeAnimatorController[] resolved, ref int ambiguousNames)
    {
        if (candidate == null) return;
        for (int i = 0; i < NativeControllers.Length; i++)
        {
            if (!string.Equals(candidate.name, NativeControllers[i].Name,
                    StringComparison.OrdinalIgnoreCase)) continue;
            if (resolved[i] == null)
                resolved[i] = candidate;
            else if (resolved[i].GetInstanceID() != candidate.GetInstanceID())
            {
                ambiguousNames |= 1 << i;
            }
            return;
        }
    }

    private static Banker FindBankerPrefab()
    {
        if (_bankerPrefab != null) return _bankerPrefab;
        GameObject prefab = Resources.Load<GameObject>("Prefabs/Characters/Banker");
        Banker direct = prefab != null ? prefab.GetComponent<Banker>() : null;
        if (direct != null && string.Equals(direct.gameObject.name, "Banker", StringComparison.OrdinalIgnoreCase))
        {
            _bankerPrefab = direct;
            return _bankerPrefab;
        }

        var allBankerPrefabs = Resources.LoadAll<Banker>("Prefabs/Characters");
        Banker fallback = null;
        for (int i = 0; allBankerPrefabs != null && i < allBankerPrefabs.Length; i++)
        {
            Banker candidate = allBankerPrefabs[i];
            if (candidate == null) continue;
            fallback ??= candidate;
            if (string.Equals(candidate.gameObject.name, "Banker", StringComparison.OrdinalIgnoreCase))
                return _bankerPrefab = candidate;
        }
        return _bankerPrefab = fallback;
    }

    private static void DestroyOrphanPools(PoolManager poolManager, GameObject prefab)
    {
        Pool[] physical = poolManager.GetComponentsInChildren<Pool>();
        for (int i = 0; i < physical.Length; i++)
        {
            Pool item = physical[i];
            if (item != null && item.prefab == prefab
                && Pool.GetPoolFromPrefabAsset(prefab) == null)
                UnityEngine.Object.Destroy(item.gameObject);
        }
    }

    internal static GameObject GetPrefab(int index)
    {
        return index >= 0 && index < Prefabs.Length ? Prefabs[index] : null;
    }

    internal static Pool GetRegisteredPool(int index)
    {
        return index >= 0 && index < Pools.Length ? Pools[index] : null;
    }

    internal static short GetPoolSyncId(int index)
    {
        return index >= 0 && index < PoolSyncIds.Length ? PoolSyncIds[index] : (short)0;
    }

    internal static Action<GameObject, string> AssistantScaleApplied = null;
    internal static void ApplyAssistantScale(GameObject actor)
    {
        if (actor == null) return;
        string actorName = actor.name;
        for (int i = 0; i < Prefabs.Length; i++)
        {
            if (!actorName.StartsWith(ASSISTANT_PREFIX + i + "_", StringComparison.Ordinal)) continue;
            // Templates stay neutral. OnEnable runs locally on either peer, with
            // no network operation and no world-authority requirement.
            if (Prefabs[i] != null && actor.Pointer != Prefabs[i].Pointer)
            {
                GreekScaleScope.ApplyY(actor.transform, GreekVisualScaleY[i]);
                AssistantScaleApplied?.Invoke(actor, actorName);
            }
            return;
        }
    }

    /// <summary>槽位名（KEM_BankAssistant_&lt;slot&gt;_…）→ 槽下标；非本 mod 演员 -1。</summary>
    internal static int SlotOfAssistant(GameObject actor)
    {
        if (!BankAssistantHotRead.Live(actor)) return -1;
        string actorName;
        try { actorName = actor.name; } catch (Exception) { return -1; }
        if (actorName == null || !actorName.StartsWith(ASSISTANT_PREFIX, StringComparison.Ordinal))
            return -1;
        int prefixLength = ASSISTANT_PREFIX.Length;
        if (actorName.Length < prefixLength + 2 || actorName[prefixLength + 1] != '_') return -1;
        int slot = actorName[prefixLength] - '0';
        return (uint)slot < AssistantSlotCount ? slot : -1;
    }

    /// <summary>
    /// 统一 LateUpdate 的 atlas 桥：只有新四槽（4..7）且对象通过
    /// 只读视觉资格（有效世界/当前 layer/活动/非模板/名字精确指向该槽/被本槽
    /// 当前注册 pool 的 _activeCache 实际拥有）才驱动视觉 lane。该资格与协调器的
    /// authority 槽无关：客户端网络池 spawn 没有本地槽回填也能换上新皮肤。
    /// allowLeisure 仍由协调器按 authority 工作态计算，客户端恒 false（不碰经济）。
    /// </summary>
    internal static void TickAssistantAtlasVisuals(GameObject actor, Transform actorTransform, int slot)
    {
        if (!IsAtlasSlot(slot)) return;
        if (!GreekBankScope.IsActive) return;
        if (!GreekBankScope.IsInCurrentLayer(actor, actorTransform)) return;
        if (!IsAtlasVisualActor(slot, actor)) return;
#if IL2CPP
        BankAssistantAtlasVisuals.TickInCurrentLayer(
            actor, slot, BankAssistantCoordinator.AllowLeisure(slot, actor));
#else
        BankAssistantAtlasVisuals.Tick(
            actor, slot, BankAssistantCoordinator.AllowLeisure(slot, actor));
#endif
    }

    /// <summary>
    /// 只读视觉资格：不依赖 coordinator 槽、不新全场扫描、不建永久表——沿本槽已登记
    /// 的同步池（Pools[slot]，缺失时退回原生 prefab map）核对 _activeCache 是否实际
    /// 拥有该对象，并拒绝模板自身。读取异常按不合格处理（fail-closed，仅跳过视觉）。
    /// </summary>
    private static bool IsAtlasVisualActor(int slot, GameObject actor)
    {
        if ((uint)slot >= AssistantSlotCount) return false;
#if IL2CPP
        bool verified = false;
#endif
        try
        {
            if (!BankAssistantHotRead.Live(actor) || !BankAssistantHotRead.Active(actor)) return false;
            GameObject prefab = GetPrefab(slot);
            if (!BankAssistantHotRead.Live(prefab) || actor.Pointer == prefab.Pointer) return false;
            Pool pool = GetRegisteredPool(slot);
            if (!BankAssistantHotRead.Live(pool)) pool = Pool.GetPoolFromPrefabAsset(prefab);
            if (!BankAssistantHotRead.Live(pool)) return false;
            var poolPrefab = pool.prefab;
            if (!BankAssistantHotRead.Live(poolPrefab) || poolPrefab.Pointer != prefab.Pointer) return false;
            var members = pool._activeCache;
            if (members == null) return false;
#if IL2CPP
            int count = members._size;
            int version = members._version;
            var proof = (actor.Pointer, pool.Pointer, prefab.Pointer, members.Pointer, version, count);
            if (AtlasVisualProof[slot] == proof) return verified = true;

            var items = members._items;
            if (ReferenceEquals(items, null) || count <= 0 || items.Length < count) return false;
#else
            int count = members.Count;
#endif
            for (int i = 0; i < count; i++)
            {
#if IL2CPP
                GameObject member = items[i];
                if (BankAssistantHotRead.Live(member) && member.Pointer == proof.Item1)
                {
                    if (members._version != version || members._size != count) return false;
                    AtlasVisualProof[slot] = proof;
                    return verified = true;
                }
#else
                GameObject member = members[i];
                if (BankAssistantHotRead.Live(member) && member.Pointer == actor.Pointer) return true;
#endif
            }
            return false;
        }
        catch (Exception) { return false; }
#if IL2CPP
        finally
        {
            if (!verified) AtlasVisualProof[slot] = default;
        }
#endif
    }

    private static bool SafeInCurrentLayer(GameObject candidate)
    {
        if (!BankAssistantHotRead.Live(candidate)) return false;
        try { return GreekBankScope.IsInCurrentLayer(candidate); }
        catch (Exception) { return false; }
    }

    internal static void OnPrepareUnload()
    {
        _bankerPrefab = null;
        PoolManager poolManager = null;
        try { poolManager = Managers.Inst?.pools; } catch (Exception) { }
        for (int i = 0; i < Prefabs.Length; i++) RetirePrefabSlot(i, poolManager);
        ClearPoolHandles();
        _prefabsBiomeIndex = -1;
        _expectedActiveSlots = 0;
        _loggedControllerSet = false;
        _nextControllerResolveAt = 0f;
        _lastControllerFailure = null;
    }

    internal static void ClearPoolHandles()
    {
#if IL2CPP && !ANDROID
        _readyPools = default;
#endif
        ClearAtlasVisualProof();
        for (int i = 0; i < Pools.Length; i++)
        {
            Pools[i] = null;
            RegisteredPoolManagers[i] = IntPtr.Zero;
            RegisteredSyncPairs[i] = IntPtr.Zero;
        }
    }

    internal static void ClearAtlasVisualProof()
    {
#if IL2CPP
        Array.Clear(AtlasVisualProof, 0, AtlasVisualProof.Length);
#endif
    }
}

/// <summary>
/// One central authority-side scheduler. All managed state is static because injected
/// IL2CPP MonoBehaviours must not rely on managed generic instance-field layout.
/// </summary>
public class BankAssistantCoordinator : MonoBehaviour
{
    private const float SCAN_INTERVAL = PatchEconomy_BankAssistants.SCAN_INTERVAL;
    private const float COIN_MATURITY_SECONDS = PatchEconomy_BankAssistants.COIN_MATURITY_SECONDS;
    private const float FARM_COIN_MATURITY_SECONDS = PatchEconomy_BankAssistants.FARM_COIN_MATURITY_SECONDS;
    private const int TRIP_TARGET = PatchEconomy_BankAssistants.TRIP_TARGET;
    private const float WAIT_GAP_SECONDS = PatchEconomy_BankAssistants.WAIT_GAP_SECONDS;
    private const float WORLD_SCAN_RANGE = PatchEconomy_BankAssistants.WORLD_SCAN_RANGE;
    private const float TELEPORT_APPROACH_DISTANCE = PatchEconomy_BankAssistants.TELEPORT_APPROACH_DISTANCE;
    private const float PICKUP_DISTANCE = PatchEconomy_BankAssistants.PICKUP_DISTANCE;
    private const float SWEEP_RADIUS = PatchEconomy_BankAssistants.SWEEP_RADIUS;
    private const float ASSISTANT_RUN_SPEED = PatchEconomy_BankAssistants.ASSISTANT_RUN_SPEED;
    private const float ASSISTANT_PATROL_SPEED = PatchEconomy_BankAssistants.ASSISTANT_PATROL_SPEED;
    private const float PATROL_HALF_WIDTH = PatchEconomy_BankAssistants.PATROL_HALF_WIDTH;
    private const float WALL_MARGIN = PatchEconomy_BankAssistants.WALL_MARGIN;
    private const int SCAN_BUFFER_SIZE = PatchEconomy_BankAssistants.SCAN_BUFFER_SIZE;
    private const string ASSISTANT_PREFIX = PatchEconomy_BankAssistants.ASSISTANT_PREFIX;
    private static readonly float[] HomeOffsets = PatchEconomy_BankAssistants.HomeOffsets;

    private sealed class ObservedCoin
    {
        public DroppableCurrency Coin;
        public float FirstObservedAt;
        // 该币适用的成熟等待时长：玩家投掷币 COIN_MATURITY_SECONDS，农田币
        // FARM_COIN_MATURITY_SECONDS（首次观测时按来源定型，见 IsFarmOriginCoin）。
        public float MaturitySeconds;
        // 首次观测时的来源 life 代数：同 InstanceID 池复用后代数变化 → 视为新 life，
        // 不继承旧成熟时间（见 BankAssistantCoinOrigin.GenerationOf）。
        public long Generation;
    }

    private sealed class AssistantState
    {
        public readonly int Index;
        private GameObject _actor;
        private Transform _actorTransform;
        public GameObject Actor
        {
            get => _actor;
            set { _actor = value; _actorTransform = null; }
        }
        public Transform ActorTransform => _actorTransform ??= _actor?.transform;
        public Animator Animator;
        public PositionSync PositionSync;
        public DroppableCurrency Target;
        public PickUpPolicy OriginalPolicy;
        public int CarriedCoins;
        public int UncreditedCoins;
        public bool Moving;
        public bool PatrolRight;
        public float PatrolResumeAt;
        public bool RestockReserved;
        public bool TaxReserved;
        public bool IsLeased => RestockReserved || TaxReserved;
        // 断流等待 deadline（Time.time，>0 表示正在等下一枚成熟币）。首次断流建立，后续
        // 扫描不续期；新目标/新成功拾取/回家/借用/换世界/整表重置一律清零，防止残留。
        public float WaitDeadline;
        // 本轮工作种类与独占身份：KnownPlayer 记录实际 Player，Farm 记录农场键。
        // 只在真实认领成功后建立；单币 ReleaseTarget 不释放它，满趟回家/等待到期收工/
        // 生命周期退出/整表重置才释放。
        public BankAssistantCoinOriginKind RoundKind;
        public Player PlayerRoundOwner;
        public BankAssistantFarmKey FarmRoundKey;

        public AssistantState(int index) { Index = index; }
    }

    private static BankAssistantCoordinator _instance;
    private static Banker _mainBanker;
    private static readonly AssistantState[] Assistants =
    {
        new AssistantState(0), new AssistantState(1),
        new AssistantState(2), new AssistantState(3),
        new AssistantState(4), new AssistantState(5),
        new AssistantState(6), new AssistantState(7),
        new AssistantState(8)
    };
    private static readonly Dictionary<int, ObservedCoin> Observed = new();
    private static readonly Dictionary<int, int> Claims = new();
    private static readonly HashSet<int> LiveClaimIds = new();
    private static readonly HashSet<int> SeenThisScan = new();
    private static readonly List<int> RemovalBuffer = new();
    private static readonly List<ObservedCoin> MatureBuffer = new();
    // 币来源窄记录（issue-89，见 BankAssistantCoinOrigin）：农田币与本轮 Player 来源
    // 共用一张 per-life 记录，并由三个 Drop/生命周期 hook 换代；扫描/认领只在当前
    // world 内消费它，绝不放开 Wildlife 门槛或按距离猜玩家。
    private static readonly List<Player> PendingPlayerBuffer = new();
    private static readonly List<BankAssistantFarmKey> PendingFarmBuffer = new();
    private static BankAssistantFarmKey[] CandidateFarmBuffer = new BankAssistantFarmKey[SCAN_BUFFER_SIZE];
    private static readonly HashSet<string> LoggedDiagnosticStates = new();
    private static readonly Il2CppReferenceArray<DroppableCurrency> ScanBuffer =
        new Il2CppReferenceArray<DroppableCurrency>(SCAN_BUFFER_SIZE);
    private static float _nextScanAt;
    private static float _nextDiagnosticsAt;
    private static bool _hadAuthority;
    private static bool _loggedReady;
    private static bool _loggedFirstAssignment;
    private static bool _loggedFirstSubmission;
    private static readonly bool[] ActiveCollector = new bool[Assistants.Length];
    // issue-81 回认诊断签名（每槽同一状态只记一条；ResetAll 随世界清理复位）。
    private static readonly string[] PoolOwnershipDiagnostic = new string[Assistants.Length];
    // AssignNextTarget 单次尝试内已试过的候选币 id（认领失败退让次近候选用）。
    private static readonly HashSet<int> TriedThisChain = new();
    private static int _nextCollectorIndex;
    private static int _nextRestockAssistant;
    private static int _nextTaxAssistant;

    internal static Action<Banker, Managers, bool> TaxCollectionTickHook = null;
    internal static Action<bool> TaxCollectionResetHook = null;
    // 顺吸认领会同时占据多枚币，各自原始拾取策略必须按币记录，不能用单槽
    // OriginalPolicy 覆盖（否则回滚会把错误策略还原到别的币上）。
    private static readonly Dictionary<int, PickUpPolicy> SweepPolicies = new();
    private static readonly Dictionary<int, DroppableCurrency> SweepCoins = new();
    private static bool _cleanupPending, _cleanupDestroyActors, _cleanupSyncDespawn;
    private static int _lastLoggedActiveCount = -1;
    private static float _nextActiveCountLogAt;
    private static readonly int SpeedParameter = Animator.StringToHash("Speed");

    private GameObject _root;
    private Transform _rootTransform;

#if IL2CPP
    public BankAssistantCoordinator(IntPtr ptr) : base(ptr) { }
#endif

    private void Awake() => CacheRoot();
    private void OnEnable() => CacheRoot();

    private void CacheRoot()
    {
        _root = gameObject;
        _rootTransform = transform;
    }

    public static bool HasMainBanker => BankAssistantHotRead.Live(_instance)
        && GreekBankScope.IsCurrentBanker(_mainBanker, _instance._root, _instance._rootTransform);

    /// <summary>当前绑定的协调器与主银行家（同一程序集读取；避免外部 GetComponent）。</summary>
    internal static BankAssistantCoordinator Instance => _instance;
    internal static Banker MainBanker => _mainBanker;

    // ---- 币来源记录（Drop7 / Drop2 / OnEnable / OnDisable hook 调用）----

    /// <summary>
    /// 七参 Droppable.Drop 落币时按实参 dropper 记录精确来源（当前层 Player 或
    /// exactFarm）；两者都不是时清来源（含代数换代）。不按距离/旧字段猜君主。
    /// </summary>
    internal static void MarkCoinOriginFromDrop(Droppable droppable, GameObject dropper)
    {
        if (droppable == null || droppable.gameObject == null) return;
        DroppableCurrency coin;
        try { coin = droppable.TryCast<DroppableCurrency>(); } catch (Exception) { return; }
        if (coin == null || coin.gameObject == null) return;
        if (!GreekBankScope.IsActive)
        {
            BankAssistantCoinOrigin.Clear(coin);
            return;
        }
        if (dropper != null)
        {
            Player player = null;
            try
            {
                player = dropper.GetComponent<Player>();
                if (player == null) player = dropper.GetComponentInParent<Player>();
            }
            catch (Exception) { player = null; }
            if (player != null && player.gameObject != null
                && SafeInCurrentLayer(player.gameObject))
            {
                // 真 Drop7 是新的投掷事件：同 coin、同 Player、未经过 OnEnable 也必须
                // 换代（Drop 变体强制递增 life 代数），并重置成熟观察。
                BankAssistantCoinOrigin.MarkDropKnownPlayer(coin, player);
                ForgetObservation(coin);
                return;
            }
            Farmland farmland;
            try { farmland = dropper.GetComponentInParent<Farmland>(); }
            catch (Exception) { farmland = null; }
            if (BankAssistantHotRead.Live(farmland))
            {
                BankAssistantCoinOrigin.MarkDropFarm(coin, ResolveDropFarmKey(farmland));
                ForgetObservation(coin);
                return;
            }
        }
        BankAssistantCoinOrigin.Clear(coin);
        ForgetObservation(coin);
    }

    private static BankAssistantFarmKey ResolveDropFarmKey(Farmland farmland)
    {
        BankAssistantFarmKey houseKey = BankAssistantFarmKey.None;
        try
        {
            Farmhouse house = farmland.farmhouse;
            if (BankAssistantHotRead.Live(house))
                houseKey = BankAssistantFarmKey.FromGameObject(house.gameObject);
        }
        catch (Exception) { }

        BankAssistantFarmKey farmlandKey = BankAssistantFarmKey.None;
        if (!houseKey.IsValid)
        {
            try { farmlandKey = BankAssistantFarmKey.FromGameObject(farmland.gameObject); }
            catch (Exception) { }
        }
        return BankAssistantFarmLeasePolicy.ResolveFarmKey(
            houseKey.IsValid, houseKey.InstanceId, houseKey.Pointer,
            farmlandKey.IsValid, farmlandKey.InstanceId, farmlandKey.Pointer);
    }

    /// <summary>
    /// ApplyData（读档恢复）入口：只清自有旧来源与成熟观察——原生恢复期间绕过
    /// OnEnable 的活动币也不得保留旧 owner/成熟时钟；原生行为/参数、经济回执
    /// （Claims/Target/Sweep/OriginalPolicy）都不动，归还仍走既有责任流程。
    /// </summary>
    internal static void OnCoinDataApplied(Droppable droppable)
    {
        if (droppable == null || droppable.gameObject == null) return;
        DroppableCurrency coin;
        try { coin = droppable.TryCast<DroppableCurrency>(); } catch (Exception) { return; }
        if (coin == null || coin.gameObject == null) return;
        BankAssistantCoinOrigin.Clear(coin);
        ForgetObservation(coin);
    }

    /// <summary>两参 Drop（坐骑技能等无常量 dropper 的路径）与未知入口：只清来源。</summary>
    internal static void ClearCoinOrigin(Droppable droppable)
    {
        if (droppable == null || droppable.gameObject == null) return;
        DroppableCurrency coin;
        try { coin = droppable.TryCast<DroppableCurrency>(); } catch (Exception) { return; }
        if (coin == null || coin.gameObject == null) return;
        BankAssistantCoinOrigin.Clear(coin);
    }

    /// <summary>
    /// ReceivePolicyRPC：完整 header 且 native 已解析出 dropper → 只读核当前
    /// Player/layer/scene/header 双向登记，成功才登记 KnownPlayer；其余路径只把
    /// “曾经的具体君主”降为自有 UnknownPlayer，绝不清原生 dropper。
    ///
    /// world 边界与 Drop7/lifecycle 入口一致：只有作用域激活且币属于当前层才登记。
    /// 未激活时只清已有自有记录（Clear 的 RemoveExisting 分支），绝不 GetOrCreate。
    /// </summary>
    internal static void HandlePolicyRpcOrigin(Droppable droppable, bool hasHeader)
    {
        if (droppable == null || droppable.gameObject == null) return;
        DroppableCurrency coin;
        try { coin = droppable.TryCast<DroppableCurrency>(); } catch (Exception) { return; }
        if (coin == null || coin.gameObject == null) return;
        if (!GreekBankScope.IsActive)
        {
            BankAssistantCoinOrigin.Clear(coin);
            return;
        }
        if (hasHeader && TryResolvePolicyPlayer(coin, droppable.dropper, out Player player))
        {
            BankAssistantCoinOrigin.MarkKnownPlayer(coin, player);
            return;
        }
        BankAssistantCoinOrigin.DemoteKnownToUnknown(coin);
    }

    private static bool TryResolvePolicyPlayer(DroppableCurrency coin, GameObject dropper, out Player player)
    {
        player = null;
        if (dropper == null || coin == null || coin.gameObject == null) return false;
        try
        {
            Player resolved = dropper.GetComponent<Player>();
            if (resolved == null) resolved = dropper.GetComponentInParent<Player>();
            if (resolved == null || resolved.gameObject == null) return false;
            if (!GreekBankScope.IsInCurrentLayer(resolved.gameObject)) return false;
            // 双向登记：解析出的 Player 与其 header 必须互相指向；币本身也需在
            // 接收侧已登记 header。任一条不成立都只按 unknown 处理。
            if (resolved.parentHeaderRef == null || coin.parentHeaderRef == null) return false;
            CRPCHeader header = resolved.parentHeaderRef;
            if (header.referencedGO == null
                || header.referencedGO.Pointer != resolved.gameObject.Pointer) return false;
            player = resolved;
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// 币池 life 边界（OnEnable/OnDisable/Drop2）：先按现责任流程归还本币旧 claim
    /// （失败保留 cleanupPending 责任与 Claims 记录），再清来源与旧成熟观察——
    /// 同一 InstanceID 复用后绝不继承上一 life 的身份与成熟时间。
    /// </summary>
    internal static void OnCoinLifecycleReset(Droppable droppable)
    {
        if (droppable == null || droppable.gameObject == null) return;
        DroppableCurrency coin;
        try { coin = droppable.TryCast<DroppableCurrency>(); } catch (Exception) { return; }
        if (coin == null || coin.gameObject == null) return;
        try { ReleaseLocalClaimsForCoin(coin); }
        catch (Exception) { _cleanupPending = true; }
        BankAssistantCoinOrigin.Clear(coin);
        ForgetObservation(coin);
    }

    private static void ReleaseLocalClaimsForCoin(DroppableCurrency coin)
    {
        int id;
        try { id = coin.gameObject.GetInstanceID(); }
        catch (Exception) { return; }
        if (!Claims.TryGetValue(id, out int owner) || owner < 0 || owner >= Assistants.Length) return;
        AssistantState helper = Assistants[owner];
        if (helper.Target != null && helper.Target.gameObject != null
            && helper.Target.Pointer == coin.Pointer)
        {
            if (!ReleaseTarget(helper)) return; // 责任保留：cleanup 重试
        }
        if (SweepCoins.TryGetValue(id, out DroppableCurrency sweepCoin)
            && SweepPolicies.TryGetValue(id, out PickUpPolicy original))
        {
            if (!TryRestoreClaim(sweepCoin, helper.Actor, original))
            {
                _cleanupPending = true;
                return;
            }
            SweepPolicies.Remove(id);
            SweepCoins.Remove(id);
            Claims.Remove(id);
        }
    }

    /// <summary>丢弃该币的旧成熟观察（含当前帧快照里的同币条目），不触碰其他记录。</summary>
    private static void ForgetObservation(DroppableCurrency coin)
    {
        int id;
        try { id = coin.gameObject.GetInstanceID(); }
        catch (Exception) { return; }
        Observed.Remove(id);
        for (int i = MatureBuffer.Count - 1; i >= 0; i--)
        {
            ObservedCoin observation = MatureBuffer[i];
            DroppableCurrency candidate = observation != null ? observation.Coin : null;
            if (candidate == null || candidate.gameObject == null)
            {
                MatureBuffer.RemoveAt(i);
                continue;
            }
            int candidateId;
            try { candidateId = candidate.gameObject.GetInstanceID(); }
            catch (Exception) { MatureBuffer.RemoveAt(i); continue; }
            if (candidateId == id) MatureBuffer.RemoveAt(i);
        }
    }

    private static bool SafeInCurrentLayer(GameObject candidate)
    {
        if (candidate == null) return false;
        try { return GreekBankScope.IsInCurrentLayer(candidate); }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// 明确外部占用（原生 NPC / 其他 mod 的 friendlyClaimer，且不在自有 Claims 里）：
    /// 不是可分配任务，但不删除 Observation——成熟时钟保留，外部释放后可立即再参与。
    /// 读取不确定时按不可分配（fail-closed，只影响本轮候选）。
    /// </summary>
    private static bool IsExternallyClaimed(DroppableCurrency coin)
    {
        if (coin == null || coin.gameObject == null) return true;
        try
        {
            if (coin.friendlyClaimer == null) return false;
            int id = coin.gameObject.GetInstanceID();
            return !Claims.ContainsKey(id);
        }
        catch (Exception) { return true; }
    }

    /// <summary>
    /// 统一实际可分配谓词：活动、未被任何认领占用（含自有与外部）。派单/计数/换向/
    /// 顺吸共用它，避免外部占用币既挡最老任务又唤醒空槽。
    /// </summary>
    private static bool IsAssignableCandidate(DroppableCurrency coin)
    {
        if (coin == null || coin.gameObject == null || !coin.isActiveAndEnabled) return false;
        int id;
        try { id = coin.gameObject.GetInstanceID(); }
        catch (Exception) { return false; }
        if (Claims.ContainsKey(id)) return false;
        return !IsExternallyClaimed(coin);
    }

    private static bool IsFarmOriginCoin(DroppableCurrency coin)
        => BankAssistantCoinOrigin.KindOf(coin, out _) == BankAssistantCoinOriginKind.Farm;

    // ---- 同君主单轮（issue-89）：分类 / 统一兼容门 / 轮次生命周期 ----

    /// <summary>
    /// 币的可收集来源分类。KnownPlayer 的 Player 对象必须仍在当前层，否则降级
    /// UnknownPlayer（不猜最近玩家）；无记录但原生标 Player 的旧币/存档币走统一
    /// UnknownPlayer 通道；exactFarm 只认真实农田标记；其余不可收集。
    /// </summary>
    private static BankAssistantCoinOriginKind ClassifyCoin(DroppableCurrency coin, out Player player)
        => ClassifyCoin(coin, out player, out _);

    private static BankAssistantCoinOriginKind ClassifyCoin(DroppableCurrency coin, out Player player,
        out BankAssistantFarmKey farmKey)
    {
        player = null;
        farmKey = BankAssistantFarmKey.None;
        if (coin == null || coin.gameObject == null) return BankAssistantCoinOriginKind.None;
        BankAssistantCoinOriginKind kind = BankAssistantCoinOrigin.KindOf(coin, out player, out farmKey);
        if (kind == BankAssistantCoinOriginKind.KnownPlayer)
        {
            if (player != null && SafeInCurrentLayer(player.gameObject))
                return BankAssistantCoinOriginKind.KnownPlayer;
            BankAssistantCoinOrigin.DemoteKnownToUnknown(coin);
            player = null;
            return BankAssistantCoinOriginKind.UnknownPlayer;
        }
        if (kind == BankAssistantCoinOriginKind.UnknownPlayer) return kind;
        if (kind == BankAssistantCoinOriginKind.Farm) return kind;
        return coin.droppedBy == DropType.Player
            ? BankAssistantCoinOriginKind.UnknownPlayer
            : BankAssistantCoinOriginKind.None;
    }

    private static bool SamePlayer(Player left, Player right)
        => left != null && right != null && left.gameObject != null && right.gameObject != null
        && left.Pointer == right.Pointer;

    private static bool AnyKnownRoundActive(AssistantState except = null)
    {
        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
            if (helper == except) continue;
            if (helper.RoundKind == BankAssistantCoinOriginKind.KnownPlayer) return true;
        }
        return false;
    }

    private static bool AnyUnknownRoundActive(AssistantState except = null)
    {
        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
            if (helper == except) continue;
            if (helper.RoundKind == BankAssistantCoinOriginKind.UnknownPlayer) return true;
        }
        return false;
    }

    private static bool PlayerRoundOwned(Player player, AssistantState except = null)
    {
        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
            if (helper == except) continue;
            if (helper.RoundKind != BankAssistantCoinOriginKind.KnownPlayer) continue;
            if (SamePlayer(helper.PlayerRoundOwner, player)) return true;
        }
        return false;
    }

    private static void ReadFarmLeases(Span<BankAssistantCoinOriginKind> kinds, Span<BankAssistantFarmKey> farms)
    {
        for (int i = 0; i < Assistants.Length; i++)
        {
            kinds[i] = Assistants[i].RoundKind;
            farms[i] = Assistants[i].FarmRoundKey;
        }
    }

    private static bool FarmRoundOwned(BankAssistantFarmKey farmKey, AssistantState helper)
    {
        Span<BankAssistantCoinOriginKind> kinds = stackalloc BankAssistantCoinOriginKind[Assistants.Length];
        Span<BankAssistantFarmKey> farms = stackalloc BankAssistantFarmKey[Assistants.Length];
        ReadFarmLeases(kinds, farms);
        return BankAssistantFarmLeasePolicy.IsFarmOwnedByOther(farmKey, kinds, farms, helper.Index);
    }

    /// <summary>
    /// 统一兼容门（初派 / 续链 / 近币换向 / 沿路扫币四处共用）：
    /// * 已有轮次的槽只能认领本轮的币——KnownPlayer 只认同一 Player 对象，
    ///   UnknownPlayer 只认未知来源，Farm 只认当前农场；unknown 与 known 双向互斥；
    /// * 空槽可认领任意来源，但同 Player 至多一槽、unknown 至多一槽；
    /// * 农田不受玩家轮次互斥影响（可与玩家轮次/补货并行）。
    /// </summary>
    private static bool IsWorkCompatible(AssistantState helper,
        BankAssistantCoinOriginKind kind, Player player, BankAssistantFarmKey farmKey, bool allowFarmSwitch = false)
    {
        if (helper == null) return false;
        if (kind == BankAssistantCoinOriginKind.Farm)
        {
            // 持有农场键的普通续收只需比较身份。初派和切换才检查其他槽的租约。
            bool checkOtherSlots = helper.RoundKind == BankAssistantCoinOriginKind.None
                || (helper.RoundKind == BankAssistantCoinOriginKind.Farm
                    && (!helper.FarmRoundKey.IsValid || allowFarmSwitch));
            return BankAssistantFarmLeasePolicy.CanClaimFarmCoin(helper.RoundKind, helper.FarmRoundKey,
                farmKey, checkOtherSlots && FarmRoundOwned(farmKey, helper), allowFarmSwitch);
        }
        switch (helper.RoundKind)
        {
            case BankAssistantCoinOriginKind.Farm:
                return false;
            case BankAssistantCoinOriginKind.UnknownPlayer:
                if (kind != BankAssistantCoinOriginKind.UnknownPlayer) return false;
                return !AnyKnownRoundActive(helper);
            case BankAssistantCoinOriginKind.KnownPlayer:
                if (kind != BankAssistantCoinOriginKind.KnownPlayer) return false;
                if (!SamePlayer(helper.PlayerRoundOwner, player)) return false;
                return !AnyUnknownRoundActive(helper);
            default:
                break;
        }
        if (kind == BankAssistantCoinOriginKind.UnknownPlayer)
            return !AnyKnownRoundActive() && !AnyUnknownRoundActive();
        if (kind != BankAssistantCoinOriginKind.KnownPlayer || player == null) return false;
        if (AnyUnknownRoundActive()) return false;
        return !PlayerRoundOwned(player, helper);
    }

    private static bool IsWorkCompatible(AssistantState helper, DroppableCurrency coin, bool allowFarmSwitch = false)
    {
        if (helper == null || coin == null) return false;
        BankAssistantCoinOriginKind kind = ClassifyCoin(coin, out Player player, out BankAssistantFarmKey farmKey);
        return kind != BankAssistantCoinOriginKind.None && IsWorkCompatible(helper, kind, player, farmKey, allowFarmSwitch);
    }

    /// <summary>新派工作项的候选过滤：来源必须匹配任务本体，再走统一兼容门。</summary>
    private static bool MatchesWork(AssistantState helper, DroppableCurrency coin,
        BankAssistantCoinOriginKind workKind, Player workPlayer, BankAssistantFarmKey workFarmKey, bool allowFarmSwitch)
    {
        BankAssistantCoinOriginKind kind = ClassifyCoin(coin, out Player player, out BankAssistantFarmKey farmKey);
        if (kind != workKind) return false;
        if (workKind == BankAssistantCoinOriginKind.KnownPlayer && !SamePlayer(workPlayer, player))
            return false;
        if (workKind == BankAssistantCoinOriginKind.Farm && workFarmKey.IsValid && farmKey != workFarmKey)
            return false;
        return IsWorkCompatible(helper, kind, player, farmKey, allowFarmSwitch);
    }

    /// <summary>真实认领成功后才建立轮次或切换农场。</summary>
    private static void EstablishRound(AssistantState helper, DroppableCurrency coin)
    {
        BankAssistantCoinOriginKind kind = ClassifyCoin(coin, out Player player, out BankAssistantFarmKey farmKey);
        if (kind == BankAssistantCoinOriginKind.None) return;
        helper.RoundKind = kind;
        helper.PlayerRoundOwner = kind == BankAssistantCoinOriginKind.KnownPlayer ? player : null;
        helper.FarmRoundKey = kind == BankAssistantCoinOriginKind.Farm ? farmKey : BankAssistantFarmKey.None;
    }

    /// <summary>
    /// 释放本轮 owner：满趟回家、等待到期收工、明确生命周期退出、整表重置。
    /// 单币 ReleaseTarget 不调用它。
    /// </summary>
    private static void ReleaseRound(AssistantState helper)
    {
        if (helper == null) return;
        helper.RoundKind = BankAssistantCoinOriginKind.None;
        helper.PlayerRoundOwner = null;
        helper.FarmRoundKey = BankAssistantFarmKey.None;
    }

    /// <summary>
    /// 视觉桥前置：仅当 actor 就是本槽当前登记演员且不在清理中才允许驱动。
    /// </summary>
    internal static bool IsCurrentAtlasActor(int slot, GameObject actor)
    {
        if (!BankAssistantHotRead.Live(_instance) || _cleanupPending || !BankAssistantHotRead.Live(actor)) return false;
        if (slot < 0 || slot >= Assistants.Length) return false;
        AssistantState helper = Assistants[slot];
        return BankAssistantHotRead.Live(helper.Actor) && helper.Actor.Pointer == actor.Pointer;
    }

    /// <summary>
    /// 新四槽闲暇第四行的允许条件：明确无工作（无 Target/无等待/无补货/无玩家轮次
    /// owner/未在采集且非清理）才允许；客户端无法证明工作态，恒 false（普通 Idle）。
    /// </summary>
    internal static bool AllowLeisure(int slot, GameObject actor)
    {
        if (!IsCurrentAtlasActor(slot, actor)) return false;
        if (!BankAssistantHotRead.HasWorldAuth()) return false;
        AssistantState helper = Assistants[slot];
        return !BankAssistantHotRead.Live(helper.Target) && !helper.IsLeased && helper.WaitDeadline <= 0f
            && !ActiveCollector[slot] && helper.RoundKind == BankAssistantCoinOriginKind.None;
    }

    /// <summary>
    /// 面板只读直查主银行家存款（2026-08-30 需求2，ModPanel.OnGUI 每帧调用）。
    /// 零分配、直字段读（先例 PatchEconomy_Banker L261/293）；当前银行作用域未激活、
    /// _mainBanker 未就绪、或引用已属旧层/旧场景时一律返回 -1——绝不在 OnGUI 里触发
    /// 查找/解析，银行家解析交给现有 AttachTo 链。
    /// </summary>
    internal static int GetStashedCoinsForPanel()
    {
        try
        {
            if (!GreekBankScope.IsActive) return -1;
            Banker banker = _mainBanker;
            if (!GreekBankScope.IsCurrentBanker(banker)) return -1;
            return Math.Max(0, banker._stashedCoins);
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>
    /// 共享窄身份判定：传入的 banker 必须就是当前协调器绑定的主银行家本体。
    /// 原生 kingdom.banker 允许为 null（存档载入的 fixedID903 银行家不会被
    /// Castle 重新赋引用，canonical ledger 的 IsCanonicalAuthorityBanker 同样容忍）；
    /// null 只在精确控制器/已知主银行家/当前世界证据齐全时放行。非 null 且指向
    /// 他人、协调器缺失/换绑、银行家死亡、旧层、异场景、菜单/暂停/失权一律拒绝。
    /// 不调用 RestockContextReady，避免递归。
    /// </summary>
    internal static bool IsCurrentRestockBanker(Banker banker)
        => IsCurrentBoundBanker(banker, requirePlaying: true);

    internal static bool IsCurrentTaxBanker(Banker banker)
        => !BankAssistantHotRead.IsOnline() && IsCurrentBoundBanker(banker, requirePlaying: false);

    private static bool IsCurrentBoundBanker(Banker banker, bool requirePlaying)
    {
        try
        {
            // 有效世界 scope + world auth + 本体身份/当前 gameLayer/scene 一次验证；
            // 其他世界与其他世界的银行家一律不是采购主体。
#if IL2CPP
            if (!GreekBankScope.IsAuthorityBanker(banker) || (requirePlaying && Il2CppFastRead.TimeScale() <= 0f)) return false;
#else
            if (!GreekBankScope.IsAuthorityBanker(banker) || (requirePlaying && Time.timeScale <= 0f)) return false;
#endif
            BankAssistantCoordinator coordinator = _instance;
            Banker main = _mainBanker;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(coordinator) || !Il2CppFastRead.IsLive(main)) return false;
#else
            if (coordinator == null || main == null) return false;
#endif
            if (banker.Pointer != main.Pointer) return false;
            GameObject coordinatorGO = coordinator._root ?? coordinator.gameObject;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(coordinatorGO)
                || Il2CppFastRead.ComponentGameObjectObjectPtr(banker) != coordinatorGO.Pointer
                || !Il2CppFastRead.ActiveInHierarchy(coordinatorGO)) return false;
#else
            GameObject bankerGO = banker.gameObject;
            if (coordinatorGO == null || bankerGO == null
                || coordinatorGO.Pointer != bankerGO.Pointer || !bankerGO.activeInHierarchy) return false;
#endif
            var m = BankAssistantHotRead.Managers();
#if IL2CPP
            if (!Il2CppFastRead.IsLive(m) || !Il2CppFastRead.IsLive(m.world) || !Il2CppFastRead.IsLive(m.world.gameLayer)
                || !Il2CppFastRead.IsLive(m.kingdom) || !Il2CppFastRead.IsLive(m.game)
                || (requirePlaying && m.game.state != Game.State.Playing)) return false;
#else
            if (m == null || m.world == null || m.world.gameLayer == null
                || m.kingdom == null || m.game == null
                || (requirePlaying && m.game.state != Game.State.Playing)) return false;
#endif
            Transform layer = m.world.gameLayer;
#if IL2CPP
            if (!Il2CppFastRead.ComponentActiveInHierarchy(layer)
                || !Il2CppFastRead.GameObjectIsInLayer(coordinatorGO, layer)
                || Il2CppFastRead.SceneHandle(coordinatorGO) != Il2CppFastRead.ComponentSceneHandle(layer)) return false;
#else
            if (layer == null || layer.gameObject == null || !layer.gameObject.activeInHierarchy
                || !bankerGO.transform.IsChildOf(layer)
                || bankerGO.scene.handle != layer.gameObject.scene.handle) return false;
#endif
            Banker nativeKingdomBanker = m.kingdom.banker;
#if IL2CPP
            if (Il2CppFastRead.IsLive(nativeKingdomBanker)
#else
            if (nativeKingdomBanker != null
#endif
                && nativeKingdomBanker.Pointer != banker.Pointer) return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool RestockContextReady(out Transform layer)
    {
        layer = null;
        if (!IsCurrentRestockBanker(_mainBanker)) return false;
        // 谓词已验证 Managers/world/gameLayer 非空且 Playing。
        layer = Managers.Inst.world.gameLayer;
#if IL2CPP
        var root = GreekBankScope.LayerRoot(layer);
        return Il2CppFastRead.IsLive(root) && Il2CppFastRead.ActiveInHierarchy(root);
#else
        return layer != null && layer.gameObject != null && layer.gameObject.activeInHierarchy;
#endif
    }

    internal static bool RestockReservationValid(int index, GameObject actor)
    {
        if (index < 0 || index >= Assistants.Length || !RestockContextReady(out var layer)) return false;
        var helper = Assistants[index];
#if IL2CPP
        return helper.RestockReserved && !helper.TaxReserved && Il2CppFastRead.IsLive(actor) && Il2CppFastRead.IsLive(helper.Actor)
            && actor.Pointer == helper.Actor.Pointer && Il2CppFastRead.ActiveInHierarchy(actor)
            && Il2CppFastRead.SceneHandle(actor) == Il2CppFastRead.SceneHandle(GreekBankScope.LayerRoot(layer))
            && Il2CppFastRead.TransformIsChildOf(helper.ActorTransform, layer)
            && !Il2CppFastRead.IsLive(helper.Target) && !ActiveCollector[index]
#else
        return helper.RestockReserved && !helper.TaxReserved && actor != null && helper.Actor != null
            && actor.Pointer == helper.Actor.Pointer && actor.activeInHierarchy
            && actor.scene.handle == layer.gameObject.scene.handle && actor.transform.IsChildOf(layer)
            && helper.Target == null && !ActiveCollector[index]
#endif
            && helper.RoundKind == BankAssistantCoinOriginKind.None
#if IL2CPP
            && (!Il2CppFastRead.IsOnline() || (Il2CppFastRead.HasClientCaughtUp()
                && Il2CppFastRead.IsLive(helper.PositionSync) && helper.PositionSync.parentHeaderRef != null));
#else
            && (!NetworkBigBoss.IsOnline || (NetworkBigBoss.HasClientCaughtUp
                && helper.PositionSync != null && helper.PositionSync.parentHeaderRef != null));
#endif
    }

    internal static bool TryReserveForRestock(out int index, out GameObject actor)
        => TryReserveForRestock(out index, out actor, allowSecondBusyBorrow: true);

    internal static bool TryReserveForRestock(out int index, out GameObject actor, bool allowSecondBusyBorrow)
    {
        index = -1; actor = null;
        if (!RestockContextReady(out var layer)) return false;
        int reserved = 0;
        foreach (var helper in Assistants) if (helper.RestockReserved) reserved++;
        if (reserved >= 2) return false;
        // Without permission to borrow a second busy helper, only try the idle pass.
        int passes = reserved >= 1 && !allowSecondBusyBorrow ? 1 : 2;
        for (int pass = 0; pass < passes; pass++)
        for (int offset = 0; offset < Assistants.Length; offset++)
        {
            int i = (_nextRestockAssistant + offset) % Assistants.Length;
            var helper = Assistants[i];
            // issue-89：正在玩家轮次（含 Target=null 的 4.2 秒等待槽）的助手两遍都
            // 不可借走——否则同君主单轮独占会在等待窗口被补货第二遍打破。农田助手
            // 保留现可借行为，玩家轮次与补货因此不互相串行。
            if (helper.RoundKind == BankAssistantCoinOriginKind.KnownPlayer
                || helper.RoundKind == BankAssistantCoinOriginKind.UnknownPlayer) continue;
            var candidate = helper.Actor;
#if IL2CPP
            if (helper.IsLeased || !Il2CppFastRead.IsLive(candidate) || !Il2CppFastRead.ActiveInHierarchy(candidate)
                || Il2CppFastRead.SceneHandle(candidate) != Il2CppFastRead.SceneHandle(GreekBankScope.LayerRoot(layer)) || !Il2CppFastRead.TransformIsChildOf(candidate.transform, layer)
                || (Il2CppFastRead.IsOnline() && (!Il2CppFastRead.HasClientCaughtUp()
                    || !Il2CppFastRead.IsLive(helper.PositionSync) || helper.PositionSync.parentHeaderRef == null))) continue;
            if (pass == 0 && (ActiveCollector[i] || Il2CppFastRead.IsLive(helper.Target))) continue;
            if (Il2CppFastRead.IsLive(helper.Target)) ReleaseTarget(helper);
#else
            if (helper.IsLeased || candidate == null || !candidate.activeInHierarchy
                || candidate.scene.handle != layer.gameObject.scene.handle || !candidate.transform.IsChildOf(layer)
                || (NetworkBigBoss.IsOnline && (!NetworkBigBoss.HasClientCaughtUp
                    || helper.PositionSync == null || helper.PositionSync.parentHeaderRef == null))) continue;
            if (pass == 0 && (ActiveCollector[i] || helper.Target != null)) continue;
            if (helper.Target != null) ReleaseTarget(helper);
#endif
            if (helper.CarriedCoins > 0 || helper.UncreditedCoins > 0)
                TeleportHomeAndDepositCore(helper, allowHandoff: false);
#if IL2CPP
            if (helper.UncreditedCoins != 0 || helper.CarriedCoins != 0 || Il2CppFastRead.IsLive(helper.Target)) continue;
#else
            if (helper.UncreditedCoins != 0 || helper.CarriedCoins != 0 || helper.Target != null) continue;
#endif
            if (!RestockContextReady(out var currentLayer) || currentLayer.Pointer != layer.Pointer
#if IL2CPP
                || !Il2CppFastRead.IsLive(helper.Actor) || helper.Actor.Pointer != candidate.Pointer || !Il2CppFastRead.ActiveInHierarchy(candidate)) return false;
#else
                || helper.Actor == null || helper.Actor.Pointer != candidate.Pointer || !candidate.activeInHierarchy) return false;
#endif
            BankAssistantHandoffVisuals.CancelSlot(i);
            ActiveCollector[i] = false;
            helper.Moving = false;
            SetAnimationSpeed(helper, 0f);
            helper.WaitDeadline = 0f;
            // 借调即结束本趟（农田/空槽）：轮次随租约释放，归还后从新一轮开始。
            ReleaseRound(helper);
            helper.RestockReserved = true;
            // 借出当帧即接管可见性：pass-0 的回家瞬移可能刚开启一次显形等待（或已进入
            // 残影相），以同一中央 chokepoint 立即取消+归还，保证调用者马上拿到可见角色；
            // 不新增第二套计时路径。
            BankAssistantTeleportVisuals.ValidateSlot(
                i, candidate, true, _cleanupPending, GreekBankScope.IsInCurrentLayer(candidate));
            index = i; actor = candidate; _nextRestockAssistant = (i + 1) % Assistants.Length;
            return true;
        }
        return false;
    }

    internal static bool PlaceRestockAssistant(int index, GameObject actor, Vector3 position, float faceX)
    {
        return RestockReservationValid(index, actor) && PlaceLeasedAssistant(index, actor, position, faceX)
            && RestockReservationValid(index, actor);
    }

    internal static bool MoveRestockAssistant(int index, GameObject actor, float targetX,
        float speed, float deltaTime, out bool arrived)
    {
        arrived = false;
        return RestockReservationValid(index, actor)
            && MoveLeasedAssistant(index, actor, targetX, speed, deltaTime, out arrived)
            && RestockReservationValid(index, actor);
    }

    private static bool PlaceLeasedAssistant(int index, GameObject actor, Vector3 position, float faceX)
    {
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y)
            || !float.IsFinite(position.z) || !float.IsFinite(faceX)) return false;
        var helper = Assistants[index];
        actor.transform.position = position;
        FaceTowards(actor.transform, faceX);
        SetAnimationSpeed(helper, 0f);
        SendFullPosition(helper);
        return true;
    }

    // X-only motion keeps the actor's ground Y/Z, including raised scenery.
    private static bool MoveLeasedAssistant(int index, GameObject actor, float targetX,
        float speed, float deltaTime, out bool arrived)
    {
        arrived = false;
        if (!float.IsFinite(targetX) || !float.IsFinite(speed) || speed <= 0f
            || !float.IsFinite(deltaTime) || deltaTime < 0f || !float.IsFinite(speed * deltaTime)) return false;
        var helper = Assistants[index];
        Transform actorT = actor.transform;
        Vector3 position = actorT.position;
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y)
            || !float.IsFinite(position.z)) return false;
        if (Mathf.Abs(position.x - targetX) > 0.02f) FaceTowards(actorT, targetX);
        position.x = Mathf.MoveTowards(position.x, targetX, speed * deltaTime);
        actorT.position = position;
        arrived = Mathf.Abs(actorT.position.x - targetX) <= 0.02f;
        helper.Moving = !arrived;
        SetAnimationSpeed(helper, arrived ? 0f : speed);
        SendFullPosition(helper);
        return true;
    }

    internal static void ReleaseRestockAssistant(int index, GameObject actor, bool returnHome)
    {
        if (index < 0 || index >= Assistants.Length || actor == null) return;
        var helper = Assistants[index];
        if (helper.Actor == null || helper.Actor.Pointer != actor.Pointer || !helper.RestockReserved) return;
        bool canReturn = false;
        try { canReturn = returnHome && RestockReservationValid(index, actor); }
        catch { } // Invalid native context must still relinquish the local lease.
        finally { helper.RestockReserved = false; helper.Moving = false; helper.WaitDeadline = 0f; }
        if (canReturn) TeleportHomeAndDepositCore(helper, allowHandoff: false);
    }

    internal static bool TryGetWallInterior(Kingdom kingdom, out float left, out float right)
    {
        left = right = float.NaN;
        if (!BankAssistantHotRead.Live(kingdom)) return false;
        try
        {
            // Use intact walls so a breached outer wall never counts as safe night interior.
#if IL2CPP
            left = Il2CppFastRead.BorderSideIntact(kingdom, Side.Left) + WALL_MARGIN;
            right = Il2CppFastRead.BorderSideIntact(kingdom, Side.Right) - WALL_MARGIN;
#else
            left = kingdom.GetBorderSideIntact(Side.Left) + WALL_MARGIN;
            right = kingdom.GetBorderSideIntact(Side.Right) - WALL_MARGIN;
#endif
            if (!float.IsFinite(left) || !float.IsFinite(right) || left > right)
            {
                left = kingdom.campfirePosition;
                right = kingdom.campfirePosition;
            }
            return float.IsFinite(left) && float.IsFinite(right) && left <= right;
        }
        catch (Exception) { return false; }
    }

    internal static bool TryReserveForTax(int maxConcurrent, out int index, out GameObject actor)
    {
        index = -1; actor = null;
        if (_cleanupPending || NetworkBigBoss.IsOnline || !RestockContextReady(out var layer)) return false;
        int reserved = 0;
        foreach (var helper in Assistants) if (helper.TaxReserved) reserved++;
        if (reserved >= maxConcurrent) return false;

        for (int pass = 0; pass < 2; pass++)
        for (int offset = 0; offset < Assistants.Length; offset++)
        {
            int i = (_nextTaxAssistant + offset) % Assistants.Length;
            var helper = Assistants[i];
            if (helper.IsLeased) continue;
            if (pass == 0)
            {
                if (ActiveCollector[i] || helper.Target != null
                    || helper.RoundKind != BankAssistantCoinOriginKind.None) continue;
            }
            else if (helper.RoundKind != BankAssistantCoinOriginKind.Farm) continue;

            GameObject candidate = helper.Actor;
            if (candidate == null || !candidate.activeInHierarchy
                || candidate.scene.handle != layer.gameObject.scene.handle
                || !candidate.transform.IsChildOf(layer)) continue;

            if (helper.Target != null && !ReleaseTarget(helper)) return false;
            if (helper.CarriedCoins > 0 || helper.UncreditedCoins > 0)
                TeleportHomeAndDepositCore(helper, allowHandoff: false);
            if (helper.CarriedCoins != 0 || helper.UncreditedCoins != 0 || helper.Target != null) continue;
            if (NetworkBigBoss.IsOnline || !RestockContextReady(out var currentLayer)
                || currentLayer.Pointer != layer.Pointer || helper.Actor == null
                || helper.Actor.Pointer != candidate.Pointer || !candidate.activeInHierarchy) return false;

            SetAnimationSpeed(helper, 0f);
            BankAssistantHandoffVisuals.CancelSlot(i);
            // A native renderer restore can throw. Publish the lease only after
            // this fallible handoff so the caller never loses an unreturned slot.
            BankAssistantTeleportVisuals.ValidateSlot(
                i, candidate, true, _cleanupPending, GreekBankScope.IsInCurrentLayer(candidate));
            helper.TaxReserved = true;
            ActiveCollector[i] = false;
            helper.Moving = false;
            helper.WaitDeadline = 0f;
            ReleaseRound(helper);
            index = i; actor = candidate; _nextTaxAssistant = (i + 1) % Assistants.Length;
            return true;
        }
        return false;
    }

    internal static bool TaxReservationValid(int index, GameObject actor)
    {
        if (index < 0 || index >= Assistants.Length || _cleanupPending
            || !IsCurrentTaxBanker(_mainBanker)) return false;
        var helper = Assistants[index];
        return helper.TaxReserved && !helper.RestockReserved && BankAssistantHotRead.Live(actor)
            && BankAssistantHotRead.Live(helper.Actor)
            && actor.Pointer == helper.Actor.Pointer && BankAssistantHotRead.Active(actor)
            && GreekBankScope.IsInCurrentLayer(actor)
            && !ActiveCollector[index] && !BankAssistantHotRead.Live(helper.Target)
            && helper.RoundKind == BankAssistantCoinOriginKind.None;
    }

    internal static bool PlaceTaxAssistant(int index, GameObject actor, Vector3 position, float faceX)
        => TaxReservationValid(index, actor) && PlaceLeasedAssistant(index, actor, position, faceX)
            && TaxReservationValid(index, actor);

    internal static bool MoveTaxAssistant(int index, GameObject actor, float targetX,
        float speed, float deltaTime, out bool arrived)
    {
        arrived = false;
        return TaxReservationValid(index, actor)
            && MoveLeasedAssistant(index, actor, targetX, speed, deltaTime, out arrived)
            && TaxReservationValid(index, actor);
    }

    internal static bool FaceTaxAssistant(int index, GameObject actor, float faceX)
    {
        if (!TaxReservationValid(index, actor) || !float.IsFinite(faceX)) return false;
        FaceTowards(actor.transform, faceX);
        var helper = Assistants[index];
        helper.Moving = false;
        SetAnimationSpeed(helper, 0f);
        return true;
    }

    internal static void ReleaseTaxAssistant(int index, GameObject actor, bool returnHome)
    {
        if (index < 0 || index >= Assistants.Length || ReferenceEquals(actor, null)) return;
        var helper = Assistants[index];
        if (!helper.TaxReserved || ReferenceEquals(helper.Actor, null)
            || (!ReferenceEquals(helper.Actor, actor) && (helper.Actor == null || actor == null
                || helper.Actor.Pointer != actor.Pointer))) return;
        bool canReturn = false;
        try { canReturn = returnHome && TaxReservationValid(index, actor); }
        catch { } // Invalid native context must still relinquish the local lease.
        finally { helper.TaxReserved = false; helper.Moving = false; helper.WaitDeadline = 0f; }
        if (canReturn) TeleportHomeAndDepositCore(helper, allowHandoff: false);
    }

    public static void AttachTo(Banker banker)
    {
        // 直接入口也走同一个世界/身份闸门：换世界/加载中不在这里绑定，
        // 由 Banker.Update 的低频重试在世界就绪后再绑。
        if (!GreekBankScope.IsCurrentBanker(banker)) return;

        TickPendingCleanup();
        if (_cleanupPending) return;
        BankAssistantCoordinator component = banker.GetComponent<BankAssistantCoordinator>();
        if (component == null) return;

        // 换绑（新银行家/新层）：旧记账整表清空，原生回滚只作用于仍属当前 gameLayer
        // 的对象；旧场景残留只丢引用，绝不向新世界发旧 actor 的 RPC。
        if (_instance != null && _instance != component)
            ResetAll(releaseClaims: NetworkBigBoss.HasWorldAuth, destroyActors: false);

        if (_cleanupPending) return;
        component.CacheRoot();
        _instance = component;
        _mainBanker = banker;
        _nextScanAt = Time.time + SCAN_INTERVAL;
        _nextDiagnosticsAt = Time.time;
    }

    public static void HandlePoolRebuild(PoolManager poolManager)
    {
        // 直接入口的 scope 闸门：加载中或禁用时不 flush、不回收、不注册（池句柄已由
        // PatchEconomy_BankAssistants.HandlePoolManagerRebuilt 无条件失效）。
        if (!GreekBankScope.IsActive) return;

        PatchEconomy_BankAssistants.ClearPoolHandles();
        if (_instance == null || _mainBanker == null) return;

        FlushUncreditedCoins();
        ResetAll(releaseClaims: NetworkBigBoss.HasWorldAuth, destroyActors: true, syncDespawn: false);
        if (HasMainBanker)
            PatchEconomy_BankAssistants.EnsurePools(_mainBanker, poolManager);
    }

    private void Update()
    {
#if !ANDROID && BIE
        using var timing = new PatchDiag_FrameWatch.Timing(FrameWatchSection.Bank);
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.Bank);
#endif
#if IL2CPP
        if (!ReferenceEquals(_instance, this)
            && (!Il2CppFastRead.IsLive(_instance, out IntPtr current) || current != Pointer)) return;
        if (!BankAssistantHotRead.Live(_mainBanker)) return;
#else
        if (_instance != this || !BankAssistantHotRead.Live(_mainBanker)) return;
#endif
        TickPendingCleanup();
        if (_cleanupPending) return;

        // 唯一世界判定。Unknown（加载中/读取异常）冻结但保留一切 receipt：加载图可能
        // 还不完整，此时回收会丢认领、把旧对象当新对象。关闭总开关时
        // 才回收本 mod 的本地状态，且不再像旧实现那样直接 return 让助手/认领/采购单残留。
        GreekBankScope.Scope scope = GreekBankScope.Current();
        if (scope == GreekBankScope.Scope.Unknown)
        {
            ResetAll(true, false);
            return;
        }
        if (scope != GreekBankScope.Scope.Active)
        {
            SuspendForScopeExit();
            return;
        }

        Managers managers = BankAssistantHotRead.Managers();
        PoolManager poolManager = BankAssistantHotRead.Live(managers) ? managers.pools : null;
        // Both peers must keep retrying deterministic fixed-pool registration after
        // a late controller load. Clients stop immediately afterwards and never
        // spawn assistants, claim currency or touch the ledger.
        if (BankAssistantHotRead.Live(poolManager)
#if IL2CPP && !ANDROID
            && !PatchEconomy_BankAssistants.PoolsReady(_mainBanker, poolManager)
#endif
            && HasMainBanker)
            PatchEconomy_BankAssistants.EnsurePools(_mainBanker, poolManager);

        bool authority = BankAssistantHotRead.HasWorldAuth();
        if (!authority)
        {
            if (_hadAuthority)
            {
                FlushUncreditedCoins();
                ResetAll(releaseClaims: false, destroyActors: false);
            }
            _hadAuthority = false;
            return;
        }
        _hadAuthority = true;
        if (BankAssistantHandoffVisuals.HasActive && !BankAssistantHandoffVisuals.IsOfflineSinglePlayer)
            BankAssistantHandoffVisuals.Clear();
        float timeScale = BankAssistantHotRead.TimeScale();
        Game game = managers?.game;
#if IL2CPP
        if (timeScale <= 0f || Il2CppFastRead.ApproximatelyF(timeScale, 0f)
#else
        if (timeScale <= 0f || Mathf.Approximately(timeScale, 0f)
#endif
            || !BankAssistantHotRead.Live(game) || ReadGameState(game) != Game.State.Playing)
        {
            TaxCollectionTickHook?.Invoke(_mainBanker, managers, false);
            return;
        }

        // 经济动作前再验证“当前世界权威本体”（换岛加载中、本体身份失效时本帧不动，
        // 绝不对旧层对象发 RPC、绝不向旧银行家入账）。
        World world = managers.world;
        Transform gameLayer = BankAssistantHotRead.Live(world) ? world.gameLayer : null;
        Kingdom kingdom = managers.kingdom;
        if (!GreekBankScope.IsAuthorityBanker(_mainBanker, _root, _rootTransform) || !BankAssistantHotRead.Live(poolManager)
            || !BankAssistantHotRead.Live(gameLayer) || !BankAssistantHotRead.Live(kingdom))
        {
            if (BankAssistantHandoffVisuals.HasActive) BankAssistantHandoffVisuals.Clear();
            TaxCollectionResetHook?.Invoke(false);
            return;
        }

        // 换岛/场景卸载后旧 actor 引用必须在本帧工作前丢弃，避免向新世界发送旧对象 RPC。
        bool actorsValidated = DropStaleWorldState(gameLayer);
        if (_cleanupPending) return;
#if IL2CPP
        EnsureActorsCore(gameLayer, actorsValidated);
#else
        EnsureActors(gameLayer);
#endif
        // 传送表现 chokepoint：在全部生命周期门之后、任何消费者（借出/扫描/移动）之前，
        // 用统一谓词推进/失效所有槽（deadline 到点显形；清理中/已借出/离层/指针不符
        // → 取消本人的两端 FX 并归还捕获的 enabled）。
        UpdateTeleportPresentations();
        if (BankAssistantHandoffVisuals.HasActive)
            BankAssistantHandoffVisuals.Tick(_mainBanker, kingdom, gameLayer,
                BankAssistantHotRead.DeltaTime(), BankAssistantHotRead.TimeNow());
        bool isScanTick = BankAssistantHotRead.TimeNow() >= _nextScanAt;
        PatchEconomy_AutoRestock.Tick(_mainBanker, managers, isScanTick);
        TaxCollectionTickHook?.Invoke(_mainBanker, managers, isScanTick);

        if (isScanTick)
        {
            _nextScanAt = BankAssistantHotRead.TimeNow() + SCAN_INTERVAL;
            ScanAndDispatch(managers);
        }
        if (_cleanupPending) return;
        UpdateMovingAssistants();
        UpdateIdlePatrols(managers.kingdom);
    }

    /// <summary>
    /// 传送表现的中央 chokepoint（每权威帧一次，见 Update 中的唯一调用点）：
    /// deadline 到点显形；硬失效（actor null/指针不符/失活/离层/IsLeased/
    /// _cleanupPending）立即取消+归还，等待相与残影相都覆盖。无记录时不产生任何
    /// 额外原生读取；移动/巡逻循环只读 IsWaiting 谓词。
    /// </summary>
    private static void UpdateTeleportPresentations()
    {
        for (int i = 0; i < Assistants.Length; i++)
        {
            if (!BankAssistantTeleportVisuals.NeedsValidation(i)) continue;
            AssistantState helper = Assistants[i];
            bool layerValid = BankAssistantHotRead.Live(helper.Actor) && GreekBankScope.IsInCurrentLayer(helper.Actor, helper.ActorTransform);
            BankAssistantTeleportVisuals.ValidateSlot(
                i, helper.Actor, helper.IsLeased, _cleanupPending, layerValid);
        }
    }

    /// <summary>
    /// 关闭总开关：冻结并清理本 mod 的本地状态。
    /// - 停采购：PatchEconomy_AutoRestock.Reset(false) 只释放本地 reservation，
    ///   不回家瞬移、不向旧 actor 发位置 RPC；
    /// - 释放本地 reservation、清本 mod 助手与 claim 记账；
    /// - 原生回滚（恢复拾取策略、清友好认领、池回收）只在“仍持有 world auth 且对象仍属
    ///   当前 world/gameLayer”时执行：客机不能替主机发认领/回收 RPC；旧场景对象更不碰，
    ///   只丢引用，绝不把旧 actor 的状态带进新世界；
    /// - 不向任何银行家入账：入账口本身已按银行 scope + 权威身份闸门。
    /// CarriedCoins 只是“拾取时已入账”的视觉/容量计数，不当作待存真实币；
    /// UncreditedCoins 保留原语义（失败补记），此处不凭空增加也不当作已入账。
    /// </summary>
    private static void SuspendForScopeExit()
    {
        ResetAll(releaseClaims: true, destroyActors: true, syncDespawn: true);
        _hadAuthority = false;
    }

    private static Game.State ReadGameState(Game game)
    {
#if IL2CPP
        return Il2CppFastRead.GameState(game);
#else
        return game.state;
#endif
    }

    private static bool CleanupContextReady()
    {
        if (GreekBankScope.Current() == GreekBankScope.Scope.Unknown) return false;
        Managers m = BankAssistantHotRead.Managers();
#if IL2CPP
        return Il2CppFastRead.IsLive(m) && Il2CppFastRead.IsLive(m.world)
            && Il2CppFastRead.ComponentActiveInHierarchy(m.world.gameLayer)
            && Il2CppFastRead.IsLive(m.game) && ReadyState(ReadGameState(m.game));
#else
        return m != null && m.world != null && m.world.gameLayer != null
            && m.world.gameLayer.gameObject != null && m.world.gameLayer.gameObject.activeInHierarchy
            && m.game != null && ReadyState(ReadGameState(m.game));
#endif

        static bool ReadyState(Game.State state) => state == Game.State.Playing
            || state == Game.State.NetworkClientPlaying || state == Game.State.Menu;
    }

    // Also called by the existing panel update, so disabled/destroyed coordinators
    // cannot strand an owned coin policy. Unknown/loading/authority loss defer.
    internal static void TickPendingCleanup()
    {
        if (!_cleanupPending) return;
        GreekBankScope.Scope scope = GreekBankScope.Current();
        bool disabled = scope == GreekBankScope.Scope.Inactive;
        // A client in an active world can still animate actors during deferred cleanup.
        if (scope != GreekBankScope.Scope.Active) BankAssistantClientAnimation.Clear();
        RunCleanup(_cleanupDestroyActors || disabled, _cleanupSyncDespawn || disabled);
    }

    private static bool TryRestoreClaim(DroppableCurrency coin, GameObject actor, PickUpPolicy original)
    {
        try
        {
            if (coin == null || coin.gameObject == null || !coin.isActiveAndEnabled) return true;
            if (!CleanupContextReady()) return false;
            // Read directly inside this try: a failed native read is not proof that
            // the coin left the world. Keep its receipt and retry on read failure.
            Transform layer = Managers.Inst.world.gameLayer;
            if (!coin.transform.IsChildOf(layer)
                || coin.gameObject.scene.handle != layer.gameObject.scene.handle) return true;
            // The actor may have left the layer. We restore only the current coin;
            // ClearFriendlyClaimIfClaimer and SendPolicyRPC target the coin, never
            // the old actor's PositionSync or pool.
            if (coin.friendlyClaimer != null && coin.friendlyClaimer != actor) return true;
            if (coin.pickUpPolicy != PickUpPolicy.OnlyClaimer && coin.pickUpPolicy != original) return true;
            if (!NetworkBigBoss.HasWorldAuth || (NetworkBigBoss.IsOnline
                && (!NetworkBigBoss.HasClientCaughtUp || coin.parentHeaderRef == null))) return false;
            coin.ClearFriendlyClaimIfClaimer(actor);
            coin.pickUpPolicy = original;
            coin.SendPolicyRPC();
            return true;
        }
        catch { return false; } // retain receipt, including a failed final RPC
    }

    /// <summary>
    /// 归还本补丁仍持有的顺吸认领：按币恢复原始拾取策略并清友好认领。只处理“仍在当前
    /// world/gameLayer”的活币；旧场景/已销毁的币只丢本地记账，绝不触碰原生对象。
    /// </summary>
    private static bool RollbackOwnedClaimPolicies()
    {
        bool complete = true;
        RemovalBuffer.Clear();
        RemovalBuffer.AddRange(SweepPolicies.Keys);
        foreach (int id in RemovalBuffer)
        {
            if (!SweepPolicies.TryGetValue(id, out PickUpPolicy original)) continue;
            SweepCoins.TryGetValue(id, out DroppableCurrency coin);
            GameObject actor = null;
            if (Claims.TryGetValue(id, out int owner) && owner >= 0 && owner < Assistants.Length)
                actor = Assistants[owner].Actor;
            if (!TryRestoreClaim(coin, actor, original)) { complete = false; continue; }
            SweepPolicies.Remove(id);
            SweepCoins.Remove(id);
            Claims.Remove(id);
        }
        RemovalBuffer.Clear();
        return complete;
    }

    /// <summary>
    /// 换岛/重建后旧场景对象只做本地清理：清掉本 mod 的认领记账与引用，绝不触碰
    /// 可能已被卸载的原生对象，也绝不向新世界发送它们的 RPC。
    ///
    /// 目标币回池/离层与助手本体失效是两类生命周期：目标失效只沿 ReleaseTarget 安全
    /// 归还本槽目标与认领，保留本槽 Actor、携带/未入账责任以及其它助手、活跃采集与
    /// 补货租约；只有真实演员/世界失效才走既有整组世界清理。目标判定用窄读取直接读
    /// “仍可读且明确不在当前 gameLayer/scene？”：读取异常=未知，保留回执不算离层
    /// （TryRestoreClaim 失败同样保留回执并置 _cleanupPending，由延迟清理重试）。
    /// </summary>
    private static bool DropStaleWorldState(Transform gameLayer)
    {
        foreach (var helper in Assistants)
        {
            if (BankAssistantHotRead.Live(helper.Actor) && (!BankAssistantHotRead.Active(helper.Actor)
                    || !GreekBankScope.IsInCurrentLayer(helper.Actor, helper.ActorTransform)))
            {
                ResetAll(true, false);
                return false;
            }
        }
        // 目标失效局部处理同样是窄读取：只把“仍可读且明确不在当前 gameLayer/scene”
        // 当作已离层；任何读取异常保留回执（未知 ≠ 已离层），交扫描/延迟清理重试。
        bool actorsValidated = true;
        foreach (var helper in Assistants)
        {
            DroppableCurrency target = helper.Target;
            if (!BankAssistantHotRead.Live(target)) continue; // 已销毁/fake-null：交扫描路径释放
            bool departed;
            try
            {
#if IL2CPP
                if (Il2CppFastRead.ComponentGameObjectPtr(target) == IntPtr.Zero) continue;
#else
                var targetObject = target.gameObject;
                if (!BankAssistantHotRead.Live(targetObject)) continue;
#endif
                var layerObject = GreekBankScope.LayerRoot(gameLayer);
                if (!BankAssistantHotRead.Live(layerObject)) return false;
#if IL2CPP
                if (Il2CppFastRead.ComponentTransformPtr(target) == IntPtr.Zero) continue; // No proof of departure.
                departed = !Il2CppFastRead.ComponentIsInLayer(target, gameLayer)
                    || Il2CppFastRead.ComponentSceneHandle(target) != Il2CppFastRead.SceneHandle(layerObject);
#else
                departed = !target.transform.IsChildOf(gameLayer) || targetObject.scene.handle != layerObject.scene.handle;
#endif
            }
            catch { continue; }
            if (departed)
            {
                actorsValidated = false; // Native claim release may call back into actor/pool state.
                ReleaseTarget(helper);
            }
        }
        return actorsValidated;
    }

    /// <summary>
    /// 只清本地认领记账，不触碰目标对象：用于对象已属旧场景（可能已卸载）的场合。
    /// </summary>
    private static void ForgetTargetLocally(AssistantState helper)
    {
        DroppableCurrency coin = helper.Target;
        helper.Target = null;
        helper.Moving = false;
        if (coin == null) return;
        try
        {
            if (coin.gameObject == null) return;
            int id = coin.gameObject.GetInstanceID();
            Claims.Remove(id);
            SweepPolicies.Remove(id);
            Observed.Remove(id);
            BankAssistantCoinOrigin.RemoveSilently(id);
        }
        catch
        {
            // 已销毁对象取不到 id：这些记账随 SuspendForScopeExit/DropStaleWorldState
            // 的整表清空一起丢弃，不会指到活对象上。
        }
    }

    private void OnDestroy()
    {
        if (_instance != this) return;
        if (GreekBankScope.IsAuthorityBanker(_mainBanker, _root, _rootTransform))
        {
            FlushUncreditedCoins();
            ResetAll(releaseClaims: true, destroyActors: false);
        }
        else
        {
            // 失权/作用域未激活/旧层：只丢本地引用，不向其他世界的对象发 RPC、不入账。
            ResetAll(releaseClaims: false, destroyActors: false);
        }
        _instance = null;
        _mainBanker = null;
        _loggedReady = false;
    }

#if IL2CPP
    private static void EnsureActorsCore(Transform gameLayer, bool actorsValidated)
#else
    private static void EnsureActors(Transform gameLayer)
#endif
    {
        // issue-81：丢槽回认只从本槽已登记的自有同步池 _activeCache 取候选（全局
        // FindObjectsOfType 不保证返回 DontSave 对象，隐藏的旧演员因此丢槽后不可回认，
        // 每轮重绑都会再造一批）。回认/补建逐槽处理：恰好一个合法候选才接管；身份或
        // 读取不确定、出现多候选时该槽本帧既不接管也不补建（fail-closed，绝不“选第一只”）。
        int activeLimit = PatchEconomy_BankAssistants.ExpectedActiveSlotCount;
        if (activeLimit <= 0) return;
        if (activeLimit > Assistants.Length) activeLimit = Assistants.Length;
        for (int i = 0; i < activeLimit; i++)
        {
            AssistantState helper = Assistants[i];
#if IL2CPP
            if (BankAssistantHotRead.Live(helper.Actor)
                && (actorsValidated || GreekBankScope.IsInCurrentLayer(helper.Actor, helper.ActorTransform))) continue;
            // Spawning/adoption/claim release can call native code. Recheck later slots after any change.
            actorsValidated = false;
#else
            if (helper.Actor != null && GreekBankScope.IsInCurrentLayer(helper.Actor, helper.ActorTransform)) continue;
#endif

            BankAssistantHandoffVisuals.CancelSlot(i);
            // 旧场景/已销毁的 actor 引用：只丢本地记账，绝不触碰旧对象。
            if (BankAssistantHotRead.Live(helper.Actor))
            {
                ForgetTargetLocally(helper);
            }
            else if (BankAssistantHotRead.Live(helper.Target) && !ReleaseTarget(helper))
            {
                // 未结责任释放失败（含读取不确定）：停本轮 ensure，保留 target/receipt，
                // 不清 Actor/Uncredited，也不继续接管或补建；延迟清理会重试。
                return;
            }
            helper.Actor = null;
            helper.Animator = null;
            helper.PositionSync = null;
            helper.CarriedCoins = 0;
            helper.UncreditedCoins = 0;
            helper.RestockReserved = false;
            helper.TaxReserved = false;
            helper.WaitDeadline = 0f;
            ReleaseRound(helper);
            BankAssistantTeleportVisuals.EndSlot(i);
            ActiveCollector[i] = false;

            if (TryAdoptFromOwnedPool(i, out bool blocked)) continue;
            if (blocked) continue;

            GameObject prefab = PatchEconomy_BankAssistants.GetPrefab(i);
            if (prefab == null || Pool.GetPoolFromPrefabAsset(prefab) == null) continue;

            Vector3 home = GetHomePosition(i);
            GameObject actor = Pool.SpawnGO(
                prefab, home, Quaternion.identity, gameLayer,
                allowInstantiate: false, allowCreatePool: false, assertNonNullPrefab: true);
            if (actor == null) continue;

            helper.Actor = actor;
            PatchEconomy_BankAssistants.ApplyAssistantScale(actor);
            helper.Animator = actor.GetComponent<Animator>();
            helper.PositionSync = actor.GetComponent<PositionSync>();
            helper.Target = null;
            helper.CarriedCoins = 0;
            helper.UncreditedCoins = 0;
            helper.Moving = false;
            helper.WaitDeadline = 0f;
            BankAssistantTeleportVisuals.EndSlot(i);
            helper.PatrolRight = (i & 1) == 0;
            helper.PatrolResumeAt = Time.time + PatrolPauseSeconds(i);
            SetAnimationSpeed(helper, 0f);
            if (NetworkBigBoss.IsOnline && helper.PositionSync != null
                && helper.PositionSync.parentHeaderRef != null)
            {
                // Explicitly establish authority/client direction after the synced pool
                // has registered its dynamic header. Clients only receive transforms.
                helper.PositionSync.SetSyncAndRemote(true, true);
            }
        }

        if (!_loggedReady)
        {
            int ready = 0;
            for (int i = 0; i < activeLimit; i++)
                if (Assistants[i].Actor != null) ready++;
            if (ready == activeLimit)
            {
                _loggedReady = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                    "[BankAssistants] Authority spawned deterministic " + activeLimit + "-assistant pool");
            }
        }
    }

    /// <summary>
    /// 从本槽自有同步池 Pool._activeCache 回认丢槽演员。只认当前登记的本槽 pool：
    /// 登记缺失时 blocked（绝不改用其它 map 的来源）；登记 pool 必须与原生 prefab map
    /// 指向同一对象，否则 blocked（身份一致性校验，不是替代来源）。候选分类：
    /// 已销毁（fake-null）与明确异 world 成员可略过（零 RPC、不销毁）；当前 world 的
    /// 活动成员必须通过身份校验（槽名前缀、非模板、PositionSync 可用、未被别槽持有），
    /// 任一当前 world 成员身份不确定即 blocked，绝不按“零合法候选”补建。恰好一个
    /// 合法候选才接管；零合法且无不确定成员时才允许补建。所有原生读取（含当前
    /// layer/scene 与候选成员）都在 try 内直接进行，读失败按 blocked 处理——
    /// 不用会吞异常返回 false 的 IsInCurrentLayer，以区分“明确异 world”与“未知”。
    /// </summary>
    private static bool TryAdoptFromOwnedPool(int slot, out bool blocked)
    {
        blocked = false;
        GameObject prefab = PatchEconomy_BankAssistants.GetPrefab(slot);
        if (prefab == null) return false;

        int activeCount = 0;
        int legalCount = 0;
        GameObject adopted = null;
        bool uncertain = false;
        try
        {
            Pool pool = PatchEconomy_BankAssistants.GetRegisteredPool(slot);
            if (pool == null)
            {
                blocked = true;
                LogPoolOwnership(slot, "pool-missing", 0, 0);
                return false;
            }
            Pool mapped = Pool.GetPoolFromPrefabAsset(prefab);
            if (mapped == null || mapped.Pointer != pool.Pointer)
            {
                blocked = true;
                LogPoolOwnership(slot, "pool-unverified", 0, 0);
                return false;
            }
            if (pool.prefab == null || pool.prefab.Pointer != prefab.Pointer
                || pool.syncID != PatchEconomy_BankAssistants.GetPoolSyncId(slot))
            {
                blocked = true;
                LogPoolOwnership(slot, "pool-unverified",
                    pool._activeCache != null ? pool._activeCache.Count : 0, 0);
                return false;
            }

            Managers managers = Managers.Inst;
            World world = managers != null ? managers.world : null;
            Transform layer = world != null ? world.gameLayer : null;
            if (layer == null || layer.gameObject == null || !layer.gameObject.activeInHierarchy)
            {
                blocked = true;
                LogPoolOwnership(slot, "pool-unreadable", 0, 0);
                return false;
            }
            int layerScene = layer.gameObject.scene.handle;

            var members = pool._activeCache;
            if (members == null)
            {
                // 原生池集合读不到：不能当作空池补建。
                blocked = true;
                LogPoolOwnership(slot, "pool-unreadable", 0, 0);
                return false;
            }
            activeCount = members.Count;
            string marker = ASSISTANT_PREFIX + slot + "_";
            for (int j = 0; j < activeCount; j++)
            {
                GameObject candidate = members[j];
                if (candidate == null) continue; // 已销毁/fake-null：略过
                bool inLayer = candidate.transform.IsChildOf(layer)
                    && candidate.scene.handle == layerScene;
                if (!inLayer) continue; // 明确异 world：略过，零 RPC、不销毁
                if (!candidate.activeInHierarchy
                    || !candidate.name.StartsWith(marker, StringComparison.Ordinal)
                    || candidate.Pointer == prefab.Pointer
                    || candidate.GetComponent<PositionSync>() == null
                    || HeldByAnotherSlot(slot, candidate))
                {
                    // 当前 world 的同池成员但身份不可确认：不得按零合法候选补建。
                    uncertain = true;
                    continue;
                }
                legalCount++;
                adopted = candidate;
            }
        }
        catch
        {
            blocked = true;
            LogPoolOwnership(slot, "pool-unreadable", activeCount, 0);
            return false;
        }

        if (legalCount > 1)
        {
            blocked = true;
            LogPoolOwnership(slot, "pool-ambiguous", activeCount, legalCount);
            return false;
        }
        if (uncertain)
        {
            blocked = true;
            LogPoolOwnership(slot, "pool-uncertain", activeCount, legalCount);
            return false;
        }
        if (legalCount == 0)
        {
            if (activeCount > 0) LogPoolOwnership(slot, "pool-vacant", activeCount, 0);
            return false;
        }

        AssistantState helper = Assistants[slot];
        helper.Actor = adopted;
        PatchEconomy_BankAssistants.ApplyAssistantScale(helper.Actor);
        helper.Animator = helper.Actor.GetComponent<Animator>();
        helper.PositionSync = adopted.GetComponent<PositionSync>();
        helper.PatrolRight = (slot & 1) == 0;
        helper.PatrolResumeAt = Time.time + PatrolPauseSeconds(slot);
        if (NetworkBigBoss.IsOnline && helper.PositionSync != null
            && helper.PositionSync.parentHeaderRef != null)
        {
            helper.PositionSync.SetSyncAndRemote(true, true);
        }
        LogPoolOwnership(slot, "pool-adopted", activeCount, legalCount);
        return true;
    }

    private static bool HeldByAnotherSlot(int slot, GameObject candidate)
    {
        for (int j = 0; j < Assistants.Length; j++)
        {
            if (j == slot) continue;
            GameObject other = Assistants[j].Actor;
            if (other != null && other.Pointer == candidate.Pointer) return true;
        }
        return false;
    }

    /// <summary>
    /// 低频有界回认诊断：同一槽同一状态只记一次（状态变化才再记），不逐帧刷日志、
    /// 不记录存档内容。世界清理（ResetAll）会清空签名以便新世界重新诊断。
    /// </summary>
    private static void LogPoolOwnership(int slot, string reason, int poolActive, int candidates)
    {
        string signature = reason + "|" + poolActive + "|" + candidates;
        if (string.Equals(PoolOwnershipDiagnostic[slot], signature, StringComparison.Ordinal)) return;
        PoolOwnershipDiagnostic[slot] = signature;
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
            $"[BankAssistants] slot={slot} ownership={reason} poolActive={poolActive} candidates={candidates}");
    }

    private static void ScanAndDispatch(Managers managers)
    {
        DroppableRegistrar registrar = managers.dropManager;
        Kingdom kingdom = managers.kingdom;
#if IL2CPP
        if (!BankAssistantHotRead.Live(registrar) || !BankAssistantHotRead.Live(kingdom)
            || !BankAssistantHotRead.Live(_mainBanker)) return;
#else
        if (registrar == null || kingdom == null || _mainBanker == null) return;
#endif
        if (!PatchEconomy_Banker.TryGetMainBankerDomain(
                kingdom, out float domainLeft, out float domainRight))
        {
            for (int i = 0; i < Assistants.Length; i++)
            {
                AssistantState helper = Assistants[i];
                if (helper.Target != null) ReleaseTarget(helper);
                if (ActiveCollector[i])
                {
                    ClearWaitDeadline(helper);
                    TeleportHomeAndDeposit(helper);
                    ActiveCollector[i] = false;
                }
                ReleaseRound(helper);
            }
            Observed.Clear();
            Claims.Clear();
            MatureBuffer.Clear();
            SweepPolicies.Clear();
            BankAssistantCoinOrigin.ClearAll();
            return;
        }

        SeenThisScan.Clear();
        MatureBuffer.Clear();

        int count;
        registrar.GetDroppablesInRange<DroppableCurrency>(
            kingdom.campfirePosition, WORLD_SCAN_RANGE, ScanBuffer, out count, null);

        // No registered droppables means there is no candidate work to assign.
        // Still run the small ownership cleanup below: a pooled coin may have
        // disappeared between scans, and returning here would leave its claim
        // behind until an instance id was reused.  Skip sorting/arbitration once
        // stale targets and claims have been retired.
        if (count <= 0)
        {
            CleanupNoCandidates();
            return;
        }

#if IL2CPP
        float now = BankAssistantHotRead.TimeNow();
#else
        float now = Time.time;
#endif
        int ordinaryPlayerCoins = 0;
        int outsideCoins = 0;
        int externallyClaimed = 0;
        int farmCoins = 0;
        for (int i = 0; i < count; i++)
        {
            DroppableCurrency coin = ScanBuffer[i];
#if IL2CPP
            if (BankAssistantHotRead.Live(coin) && Il2CppFastRead.BehaviourActiveAndEnabled(coin)
                && Il2CppFastRead.ComponentGameObjectPtr(coin) != IntPtr.Zero
#else
            if (coin != null && coin.isActiveAndEnabled && coin.gameObject != null
#endif
                && coin.droppedBy == DropType.Player
                && coin.CurrencyType == CurrencyType.Coins && !coin.IsFake())
            {
                ordinaryPlayerCoins++;
                float coinX;
#if IL2CPP
                try { coinX = BankAssistantHotRead.Position(coin).x; } catch { coinX = float.NaN; }
#else
                try { coinX = coin.transform.position.x; } catch { coinX = float.NaN; }
#endif
                // Issue 100：非有限坐标拒绝（扫描/结算同源），仅诊断计数按域外归类。
#if MONO
                if (!float.IsFinite(coinX)
#else
                if (!MainBankerFixedDomain.IsFinite(coinX)
#endif
                    || !PatchEconomy_Banker.IsInMainBankerDomain(coinX, domainLeft, domainRight))
                {
                    outsideCoins++;
#if IL2CPP
                    int coinId = Il2CppFastRead.ComponentGameObjectInstanceId(coin);
                    if (BankAssistantHotRead.Live(coin.friendlyClaimer) && !Claims.ContainsKey(coinId))
#else
                    int coinId = coin.gameObject.GetInstanceID();
                    if (coin.friendlyClaimer != null && !Claims.ContainsKey(coinId))
#endif
                        externallyClaimed++;
                }
            }
            bool farmOrigin = IsFarmOriginCoin(coin);
            if (!IsTrackableCoin(coin, domainLeft, domainRight, farmOrigin)) continue;
            if (farmOrigin) farmCoins++;

#if IL2CPP
            int id = Il2CppFastRead.ComponentGameObjectInstanceId(coin);
#else
            int id = coin.gameObject.GetInstanceID();
#endif
            SeenThisScan.Add(id);
            long generation = BankAssistantCoinOrigin.GenerationOf(coin);
            if (!Observed.TryGetValue(id, out ObservedCoin observation))
            {
                observation = new ObservedCoin
                {
                    Coin = coin,
                    FirstObservedAt = now,
                    // 农田币走独立更长成熟期（给玩家留出自己捡的窗口，见常量注释）。
                    MaturitySeconds = farmOrigin
                        ? FARM_COIN_MATURITY_SECONDS
                        : COIN_MATURITY_SECONDS,
                    Generation = generation
                };
                Observed[id] = observation;
            }
            else
            {
                observation.Coin = coin;
                if (observation.Generation != generation)
                {
                    // 同一 InstanceID（最多同 native pointer）复用后的新 life：旧观察
                    // 成熟时间与来源定型都不继承（生命周期 hook 已换来源代数）。
                    observation.Generation = generation;
                    observation.FirstObservedAt = now;
                    observation.MaturitySeconds = farmOrigin
                        ? FARM_COIN_MATURITY_SECONDS
                        : COIN_MATURITY_SECONDS;
                }
            }

            if (!Claims.ContainsKey(id)
                && now - observation.FirstObservedAt >= observation.MaturitySeconds)
                MatureBuffer.Add(observation);
        }

        RemovalBuffer.Clear();
        foreach (var pair in Observed)
        {
            if (!SeenThisScan.Contains(pair.Key) && !Claims.ContainsKey(pair.Key))
                RemovalBuffer.Add(pair.Key);
        }
        for (int i = 0; i < RemovalBuffer.Count; i++)
        {
            Observed.Remove(RemovalBuffer[i]);
            BankAssistantCoinOrigin.RemoveSilently(RemovalBuffer[i]);
        }

        MatureBuffer.Sort(CompareObservedCoins);

        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
            if (helper.Target != null && !IsValidOwnedTarget(helper))
                ReleaseTarget(helper);
            // 只有活跃收集者可以持有目标；非活跃助手的认领一律释放。
            if (!ActiveCollector[i] && helper.Target != null)
                ReleaseTarget(helper);
        }

        // 满趟或演员消失的活跃收集者收工：回家清账并退出活跃集合。
        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
            if (!ActiveCollector[i]) continue;
            if (helper.Actor == null || !helper.Actor.activeInHierarchy)
            {
                if (helper.Target != null) ReleaseTarget(helper);
                ClearWaitDeadline(helper);
                // 演员生命周期退出：本轮结束，另一助手可接手同一君主。
                ReleaseRound(helper);
                ActiveCollector[i] = false;
            }
            else if (TripComplete(helper))
            {
                ClearWaitDeadline(helper);
                TeleportHomeAndDeposit(helper);
                ActiveCollector[i] = false;
            }
        }

        // 派发顺序（issue-89）：先续既有轮次，再按真实可分配任务选择空闲槽并完成
        // 真实 claim 才激活。同君主 64 枚成熟币不会叫醒全部槽——每个实际 Player
        // 对象至多一个轮次 owner，等待期（Target=null）同样保留 owner。
        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
            if (helper.IsLeased) continue;
            if (helper.RoundKind != BankAssistantCoinOriginKind.None) ActiveCollector[i] = true;
            if (helper.Target != null || !ActiveCollector[i]) continue;
            TryChainNextTarget(helper);
        }
        if (!_cleanupPending) DispatchNewRounds();

        LogActiveCollectorCountIfChanged(now);

        bool relevantDiagnostics = outsideCoins > 0 || Observed.Count > 0
            || MatureBuffer.Count > 0 || Claims.Count > 0 || externallyClaimed > 0;
        string diagnosticSignature = relevantDiagnostics
            ? (outsideCoins > 0 ? "O" : "-")
                + (Observed.Count > 0 ? "T" : "-")
                + (MatureBuffer.Count > 0 ? "M" : "-")
                + (Claims.Count > 0 ? "A" : "-")
                + (externallyClaimed > 0 ? "C" : "-")
            : null;
        if (relevantDiagnostics && now >= _nextDiagnosticsAt
            && LoggedDiagnosticStates.Add(diagnosticSignature))
        {
            _nextDiagnosticsAt = now + 5f;
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                $"[BankAssistants] scan observed={count}, playerCoins={ordinaryPlayerCoins}, farmCoins={farmCoins}, outside={outsideCoins}, tracked={Observed.Count}, mature={MatureBuffer.Count}, assigned={Claims.Count}, externallyClaimed={externallyClaimed}, collectors={CountActiveCollectors()}");
        }
    }

    private static bool IsTrackableCoin(DroppableCurrency coin,
        float domainLeft, float domainRight, bool farmOrigin = false)
    {
#if IL2CPP
        if (!BankAssistantHotRead.Live(coin) || !Il2CppFastRead.BehaviourActiveAndEnabled(coin)
            || Il2CppFastRead.ComponentGameObjectPtr(coin) == IntPtr.Zero) return false;
#else
        if (coin == null || !coin.isActiveAndEnabled || coin.gameObject == null) return false;
#endif
        // 玩家投掷币按 DropType；农田币没有独立枚举值（2.1.0 源码 DropType 只有
        // Player/Wildlife/Citizen，农田币落 Wildlife 桶，与狩猎/宝箱等混同），走
        // Droppable_CoinOrigin_Mark_Patch 的精确来源标记准入。
        if (coin.droppedBy != DropType.Player && !farmOrigin) return false;
        if (coin.CurrencyType != CurrencyType.Coins) return false;
        if (coin.IsFake()) return false;

        float x;
#if IL2CPP
        try { x = BankAssistantHotRead.Position(coin).x; } catch { return false; }
#else
        try { x = coin.transform.position.x; } catch { return false; }
#endif
        // Issue 100：NaN/Infinity 拒绝所有认领（不属于域内也不属于域外，不能交给助手）。
#if MONO
        if (!float.IsFinite(x)) return false;
#else
#if MONO
        if (!float.IsFinite(x)) return false;
#else
        if (!MainBankerFixedDomain.IsFinite(x)) return false;
#endif
#endif
        // 主银行家领域排除的目的是避免与原生银行家抢币——但原生银行家只认
        // DropType.Player（Banker.ClaimCoins），领域内的农田币没有任何原生收集者，
        // 不豁免就永远没人捡。故农田币豁免领域排除，玩家投掷币照旧。
        if (!farmOrigin
            && PatchEconomy_Banker.IsInMainBankerDomain(x, domainLeft, domainRight))
            return false;
        // A temporary native claim must not reset the three-second maturity clock.
        // TryFriendlyClaim remains the atomic assignment gate below.
        return true;
    }

    private static void CleanupNoCandidates()
    {
        if (!RollbackOwnedClaimPolicies()) { _cleanupPending = true; return; }
        LiveClaimIds.Clear();
        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
#if IL2CPP
            if (BankAssistantHotRead.Live(helper.Target) && !IsValidOwnedTarget(helper))
                ReleaseTarget(helper);
            if (!ActiveCollector[i] && BankAssistantHotRead.Live(helper.Target))
                ReleaseTarget(helper);

            if (ActiveCollector[i] && !BankAssistantHotRead.Live(helper.Target))
#else
            if (helper.Target != null && !IsValidOwnedTarget(helper))
                ReleaseTarget(helper);
            if (!ActiveCollector[i] && helper.Target != null)
                ReleaseTarget(helper);

            if (ActiveCollector[i] && helper.Target == null)
#endif
            {
                // count<=0 的短暂空快照与成熟断流同义：本趟已收>0 且未满趟时原地等待有界
                // gap（绝不从已清空的旧快照重新指派），到点仍无币才回家退出活跃集合。
                if (TryStartWaitForNextCoin(helper)) continue;
                ClearWaitDeadline(helper);
                if (helper.CarriedCoins > 0) TeleportHomeAndDeposit(helper);
                DeactivateCollector(i);
            }

#if IL2CPP
            if (ActiveCollector[i] && BankAssistantHotRead.Live(helper.Target))
                LiveClaimIds.Add(Il2CppFastRead.ComponentGameObjectInstanceId(helper.Target));
#else
            if (ActiveCollector[i] && helper.Target != null)
                LiveClaimIds.Add(helper.Target.gameObject.GetInstanceID());
#endif
        }

        RemovalBuffer.Clear();
        foreach (KeyValuePair<int, int> pair in Claims)
        {
            if (!LiveClaimIds.Contains(pair.Key)) RemovalBuffer.Add(pair.Key);
        }
        for (int i = 0; i < RemovalBuffer.Count; i++) Claims.Remove(RemovalBuffer[i]);

        Observed.Clear();
        MatureBuffer.Clear();
        SweepPolicies.Clear();
        SweepCoins.Clear();
        BankAssistantCoinOrigin.ClearAll();
    }

    private static int CompareCoinsDeterministically(DroppableCurrency left, DroppableCurrency right)
    {
        if (left == null) return right == null ? 0 : 1;
        if (right == null) return -1;
        int xCompare = left.transform.position.x.CompareTo(right.transform.position.x);
        if (xCompare != 0) return xCompare;
        return left.gameObject.GetInstanceID().CompareTo(right.gameObject.GetInstanceID());
    }

    private static int CompareObservedCoins(ObservedCoin left, ObservedCoin right)
    {
        if (left == null) return right == null ? 0 : 1;
        if (right == null) return -1;
        return CompareCoinsDeterministically(left.Coin, right.Coin);
    }

    private static int CountActiveCollectors()
    {
        int count = 0;
        for (int i = 0; i < ActiveCollector.Length; i++)
            if (ActiveCollector[i]) count++;
        return count;
    }

    private static void DeactivateCollector(int index)
    {
        if (index < 0 || index >= ActiveCollector.Length) return;
        ActiveCollector[index] = false;
        // 收工=本趟结束：同君主下一轮可被任意助手接手（等待/满趟/空手/演员消失
        // 都经此收口；单币 ReleaseTarget 不走这里，不会中途释放 owner）。
        ReleaseRound(Assistants[index]);
    }

    /// <summary>
    /// 新派（issue-89）：按“确有成熟可认领工作”的任务选择空闲槽，真实 claim 成功
    /// 才激活该槽。任务类别互相隔离：
    /// * KnownPlayer：每个不同 Player 对象至多一个轮次；不同君主可并行；
    /// * UnknownPlayer：至多一个轮次，且与全部 known 轮次双向互斥；最老待派 Player
    ///   任务为 unknown 时不新开 known 轮（既有 known 轮按原 20 币/4.2 秒规则续完），
    ///   待 known 轮全部结束后再派 unknown，防止持续 known 饿死旧未知币；
    /// * Farm：保留原每 8 枚未认领积压增员节奏，最多使用空闲槽，不与玩家轮次/补货串行。
    /// 认领失败按现单币清理处理，下一轮扫描重试；不因“有币”就盲开空槽。
    /// </summary>
    private static void DispatchNewRounds()
    {
        int freeSlots = CountFreeSlots();
        if (freeSlots <= 0) return;

        FindOldestPendingPlayerTask(out BankAssistantCoinOriginKind oldestKind, out _);
        bool anyUnknownRound = AnyUnknownRoundActive();

        // 1) known 轮：最老任务是 known 且没有 unknown 轮时才允许开新轮；不同
        //    Player 各一轮（同 Player 已有 owner 时不重复开）。
        if (!anyUnknownRound && oldestKind == BankAssistantCoinOriginKind.KnownPlayer)
        {
            PendingPlayerBuffer.Clear();
            for (int i = 0; i < MatureBuffer.Count; i++)
            {
                DroppableCurrency coin = MatureBuffer[i] != null ? MatureBuffer[i].Coin : null;
                if (coin == null || coin.gameObject == null || !coin.isActiveAndEnabled) continue;
                int id = coin.gameObject.GetInstanceID();
                if (Claims.ContainsKey(id)) continue;
                BankAssistantCoinOriginKind kind = ClassifyCoin(coin, out Player player);
                if (kind != BankAssistantCoinOriginKind.KnownPlayer || player == null) continue;
                if (PlayerRoundOwned(player)) continue;
                if (ContainsPendingPlayer(player)) continue;
                PendingPlayerBuffer.Add(player);
            }
            for (int i = 0; i < PendingPlayerBuffer.Count && freeSlots > 0; i++)
            {
                if (TryOpenRound(BankAssistantCoinOriginKind.KnownPlayer, PendingPlayerBuffer[i]))
                    freeSlots--;
            }
            PendingPlayerBuffer.Clear();
        }

        // 2) unknown 轮：至多一轮，且必须等全部 known 轮结束（双向互斥）。
        if (!anyUnknownRound && !AnyKnownRoundActive()
            && oldestKind == BankAssistantCoinOriginKind.UnknownPlayer && freeSlots > 0)
        {
            if (TryOpenRound(BankAssistantCoinOriginKind.UnknownPlayer, null)) freeSlots--;
        }

        // 3) 农田：按成熟快照的顺序为每座尚未独占的农场派一个空闲槽。
        if (freeSlots <= 0) return;
        int candidateCount = 0;
        for (int i = 0; i < MatureBuffer.Count; i++)
        {
            DroppableCurrency coin = MatureBuffer[i]?.Coin;
            if (!IsAssignableCandidate(coin)
                || !BankAssistantCoinOrigin.TryGetFarmKey(coin, out BankAssistantFarmKey farmKey))
                continue;
            if (candidateCount == CandidateFarmBuffer.Length)
                Array.Resize(ref CandidateFarmBuffer, CandidateFarmBuffer.Length * 2);
            CandidateFarmBuffer[candidateCount++] = farmKey;
        }
        Span<BankAssistantCoinOriginKind> kinds = stackalloc BankAssistantCoinOriginKind[Assistants.Length];
        Span<BankAssistantFarmKey> farms = stackalloc BankAssistantFarmKey[Assistants.Length];
        ReadFarmLeases(kinds, farms);
        BankAssistantFarmLeasePolicy.SelectDispatchFarms(
            CandidateFarmBuffer.AsSpan(0, candidateCount), kinds, farms, int.MaxValue, PendingFarmBuffer);
        for (int i = 0; i < PendingFarmBuffer.Count && freeSlots > 0; i++)
        {
            if (TryOpenRound(BankAssistantCoinOriginKind.Farm, null, PendingFarmBuffer[i]))
                freeSlots--;
        }
        PendingFarmBuffer.Clear();
    }

    private static bool TryOpenRound(BankAssistantCoinOriginKind kind, Player player, BankAssistantFarmKey farmKey = default)
    {
        int start = _nextCollectorIndex;
        for (int offset = 0; offset < Assistants.Length; offset++)
        {
            int index = (start + offset) % Assistants.Length;
            AssistantState helper = Assistants[index];
            if (!IsFreeSlot(helper)) continue;
            // 先完成真实认领再激活；失败保持空槽（下次扫描重试）。
            if (!AssignNextTarget(helper, kind, player, farmKey)) return false;
            ActiveCollector[index] = true;
            _nextCollectorIndex = (index + 1) % Assistants.Length;
            return true;
        }
        return false;
    }

    private static bool ContainsPendingPlayer(Player player)
    {
        for (int i = 0; i < PendingPlayerBuffer.Count; i++)
            if (SamePlayer(PendingPlayerBuffer[i], player)) return true;
        return false;
    }

    private static bool IsFreeSlot(AssistantState helper)
    {
        return helper != null && !helper.IsLeased
            && helper.RoundKind == BankAssistantCoinOriginKind.None
            && helper.Target == null && !ActiveCollector[helper.Index]
            && helper.Actor != null && helper.Actor.activeInHierarchy
            && SafeInCurrentLayer(helper.Actor)
            && !TripComplete(helper);
    }

    private static int CountFreeSlots()
    {
        int count = 0;
        for (int i = 0; i < Assistants.Length; i++)
            if (IsFreeSlot(Assistants[i])) count++;
        return count;
    }

    /// <summary>
    /// 最老可认领 Player 任务（首次观测时间；并列按 x 再按 InstanceID 决定性）。
    /// 只在 KnownPlayer/UnknownPlayer 之间竞争；unknown 的公平门不波及农田/补货。
    /// </summary>
    private static void FindOldestPendingPlayerTask(out BankAssistantCoinOriginKind kind, out Player player)
    {
        kind = BankAssistantCoinOriginKind.None;
        player = null;
        bool found = false;
        float oldest = 0f;
        float bestX = 0f;
        int bestId = 0;
        for (int i = 0; i < MatureBuffer.Count; i++)
        {
            ObservedCoin observation = MatureBuffer[i];
            DroppableCurrency coin = observation != null ? observation.Coin : null;
            if (!IsAssignableCandidate(coin)) continue;
            int id = coin.gameObject.GetInstanceID();
            BankAssistantCoinOriginKind candidateKind = ClassifyCoin(coin, out Player candidatePlayer);
            if (candidateKind != BankAssistantCoinOriginKind.KnownPlayer
                && candidateKind != BankAssistantCoinOriginKind.UnknownPlayer) continue;
            float observedAt = observation.FirstObservedAt;
            float x = coin.transform.position.x;
            bool better;
            if (!found) better = true;
            else if (observedAt != oldest) better = observedAt < oldest;
            else if (x != bestX) better = x < bestX;
            else better = id < bestId;
            if (!better) continue;
            found = true;
            oldest = observedAt;
            kind = candidateKind;
            player = candidatePlayer;
            bestX = x;
            bestId = id;
        }
    }

    private static void LogActiveCollectorCountIfChanged(float now)
    {
        int active = CountActiveCollectors();
        if (active == _lastLoggedActiveCount || now < _nextActiveCountLogAt) return;
        _lastLoggedActiveCount = active;
        _nextActiveCountLogAt = now + 30f;
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
            $"[BankAssistants] active collectors={active} (mature={MatureBuffer.Count})");
    }

    private static bool TryAssign(AssistantState helper, DroppableCurrency coin, bool allowFarmSwitch = false)
    {
        if (_cleanupPending || !GreekBankScope.IsAuthorityBanker(_mainBanker)
            || helper == null || !GreekBankScope.IsInCurrentLayer(helper.Actor, helper.ActorTransform)
            || !GreekBankScope.IsInCurrentLayer(coin) || helper.Target != null) return false;
        if (helper.IsLeased || helper.Actor == null || coin == null) return false;
        if (NetworkBigBoss.IsOnline
            && (!NetworkBigBoss.HasClientCaughtUp || helper.PositionSync == null
                || helper.PositionSync.parentHeaderRef == null
                || coin.parentHeaderRef == null)) return false;
        int id = coin.gameObject.GetInstanceID();
        if (Claims.ContainsKey(id)) return false;
        // 统一兼容门：已有轮次的槽只能认领本轮的币；空槽还需跨槽独占预检。
        if (!IsWorkCompatible(helper, coin, allowFarmSwitch)) return false;
        if (!coin.TryFriendlyClaim(helper.Actor, 20f)) return false;

        bool interruptedHandoff = BankAssistantHandoffVisuals.IsActive(helper.Index);
        if (interruptedHandoff) BankAssistantHandoffVisuals.CancelSlot(helper.Index);
        helper.OriginalPolicy = coin.pickUpPolicy;
        Claims[id] = helper.Index;
        helper.Target = coin;
        // 真实认领成功立即绑定本轮 owner；下面策略 RPC 失败也保留该槽责任。
        EstablishRound(helper, coin);
        try
        {
            coin.pickUpPolicy = PickUpPolicy.OnlyClaimer;
            coin.SendPolicyRPC();
        }
        catch { _cleanupPending = true; return false; }

        if (interruptedHandoff) BankAssistantTeleportVisuals.EndSlot(helper.Index);
        float coinX = coin.transform.position.x;
        bool needsApproachTeleport = helper.CarriedCoins == 0
            || Mathf.Abs(helper.ActorTransform.position.x - coinX) > 6f;
        if (needsApproachTeleport)
        {
            float castleDirection = Mathf.Sign(Managers.Inst.kingdom.campfirePosition - coinX);
            if (Mathf.Approximately(castleDirection, 0f)) castleDirection = 1f;
            Vector3 approach = coin.transform.position;
            approach.x += castleDirection * TELEPORT_APPROACH_DISTANCE;
            // Y 与 Z 同纪律：助手自带地面高度（扔出的币还在空中弧线时其 Y 是飞行高度，
            // 抄走会让助手悬空出生且后续 X-only 移动永不回地——玩家实测"空中平移"根因）。
            approach.y = helper.ActorTransform.position.y;
            approach.z = helper.ActorTransform.position.z;
            // 与回家同款位移守卫：CarriedCoins==0 分支下 approach 可能与当前位置几乎重合，
            // 零位移不发传送表现（位置写入/SendFullPosition 原样保留）。
            if (Vector3.Distance(helper.ActorTransform.position, approach) > 0.05f)
                BankAssistantTeleportVisuals.NotifyTeleport(
                    helper.Index, helper.Actor, helper.ActorTransform.position, approach,
                    PatchEconomy_BankAssistants.SlotVisualName(helper.Index));
            helper.ActorTransform.position = approach;
            SendFullPosition(helper);
        }
        FaceTowards(helper.ActorTransform, coinX);
        helper.Moving = true;
        SetAnimationSpeed(helper, ASSISTANT_RUN_SPEED);
        if (!_loggedFirstAssignment)
        {
            _loggedFirstAssignment = true;
            float age = Observed.TryGetValue(id, out ObservedCoin observation)
                ? Time.time - observation.FirstObservedAt : -1f;
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                $"[BankAssistants] first assignment helper={helper.Index}, coin={id}, x={coinX:F2}, age={age:F2}s");
        }
        return true;
    }

    // 从最新成熟快照里选未被认领且距离助手最近（|coin.x - actor.x| 最小，
    // 并列按 x 再按 instanceID 决定性）的合法金币；选中后走 TryAssign。
    // 最近候选认领失败（如被村民原生认领）时依次退让到次近候选，避免
    // "收工回家→下个扫描又选中同一枚"的瞬移抖动循环；全部失败才返回 false。
    // 初派和续链传目标轮次身份；只有清完本农场后才开放跨农场选币。
    private static bool AssignNextTarget(AssistantState helper,
        BankAssistantCoinOriginKind workKind = BankAssistantCoinOriginKind.None,
        Player workPlayer = null, BankAssistantFarmKey workFarmKey = default, bool allowFarmSwitch = false)
    {
        if (helper.Actor == null) return false;
        // 全局在线门禁与具体币无关，提前预检，避免 client 未追上时
        // 对整个快照做 O(N²) 的逐候选空转（帧尖峰）。
        if (NetworkBigBoss.IsOnline
            && (!NetworkBigBoss.HasClientCaughtUp || helper.PositionSync == null
                || helper.PositionSync.parentHeaderRef == null)) return false;
        bool restricted = workKind != BankAssistantCoinOriginKind.None;
        float actorX = helper.ActorTransform.position.x;
        TriedThisChain.Clear();
        while (true)
        {
            DroppableCurrency best = null;
            float bestDistance = float.MaxValue;
            float bestX = 0f;
            int bestId = 0;
            for (int i = 0; i < MatureBuffer.Count; i++)
            {
                DroppableCurrency candidate = MatureBuffer[i] != null ? MatureBuffer[i].Coin : null;
                if (!IsAssignableCandidate(candidate)) continue;
                int candidateId = candidate.gameObject.GetInstanceID();
                if (TriedThisChain.Contains(candidateId)) continue;
                if (restricted
                    ? !MatchesWork(helper, candidate, workKind, workPlayer, workFarmKey, allowFarmSwitch)
                    : !IsWorkCompatible(helper, candidate)) continue;

                float coinX = candidate.transform.position.x;
                float distance = Mathf.Abs(coinX - actorX);
                if (distance > bestDistance) continue;
                if (distance < bestDistance
                    || (distance == bestDistance && coinX < bestX)
                    || (distance == bestDistance && coinX == bestX && candidateId < bestId))
                {
                    best = candidate;
                    bestDistance = distance;
                    bestX = coinX;
                    bestId = candidateId;
                }
            }
            if (best == null) return false;
            if (TryAssign(helper, best, allowFarmSwitch: allowFarmSwitch)) return true;
            TriedThisChain.Add(best.gameObject.GetInstanceID());
        }
    }

    private static bool HasRemainingFarmCoin(BankAssistantFarmKey farmKey)
        => HasRemainingObservedFarmCoin(farmKey) || BankAssistantCoinOrigin.HasLiveCoinInFarm(farmKey);

    private static bool HasRemainingObservedFarmCoin(BankAssistantFarmKey farmKey)
    {
        if (!farmKey.IsValid) return false;
        foreach (ObservedCoin observation in Observed.Values)
        {
            DroppableCurrency coin = observation.Coin;
#if IL2CPP
            if (!BankAssistantHotRead.Live(coin)
                || Il2CppFastRead.ComponentGameObjectPtr(coin) == IntPtr.Zero
                || !Il2CppFastRead.BehaviourActiveAndEnabled(coin)) continue;
#else
            if (coin == null || coin.gameObject == null || !coin.isActiveAndEnabled) continue;
#endif
            if (!coin.pickedUp && !coin.IsFake()
                && BankAssistantCoinOrigin.TryGetFarmKey(coin, out BankAssistantFarmKey observedFarm)
                && observedFarm == farmKey) return true;
        }
        return false;
    }

    private static bool TrySwitchToUnclaimedFarm(AssistantState helper)
        => AssignNextTarget(helper, BankAssistantCoinOriginKind.Farm, allowFarmSwitch: true);

    // 快照里是否存在比当前目标更近的未认领成熟币（用于决定链式是否换向）。
    // 只比较与本槽轮次兼容的币，换向不会串到别的君主/农田。
    private static bool HasCloserUnclaimed(AssistantState helper)
    {
        DroppableCurrency target = helper.Target;
#if IL2CPP
        if (!Il2CppFastRead.IsLive(helper.Actor) || !Il2CppFastRead.IsLive(target)
            || Il2CppFastRead.ComponentGameObjectPtr(target) == IntPtr.Zero) return false;
        int targetId = Il2CppFastRead.ComponentGameObjectInstanceId(target);
#else
        if (helper.Actor == null || target == null || target.gameObject == null) return false;
        int targetId = target.gameObject.GetInstanceID();
#endif
        float actorX = BankAssistantHotRead.Position(helper.ActorTransform).x;
        float targetDistance = MathF.Abs(BankAssistantHotRead.Position(target).x - actorX);
        for (int i = 0; i < MatureBuffer.Count; i++)
        {
            DroppableCurrency candidate = MatureBuffer[i] != null ? MatureBuffer[i].Coin : null;
            if (!IsAssignableCandidate(candidate)) continue;
#if IL2CPP
            int candidateId = Il2CppFastRead.ComponentGameObjectInstanceId(candidate);
#else
            int candidateId = candidate.gameObject.GetInstanceID();
#endif
            if (candidateId == targetId) continue;
            if (!IsWorkCompatible(helper, candidate)) continue;
            if (MathF.Abs(BankAssistantHotRead.Position(candidate).x - actorX) < targetDistance) return true;
        }
        return false;
    }

    // 每枚结算成功后的链式补位：满趟→回家清账并退出活跃集合；当前目标仍有效且
    // 就是最近的未认领币→保持（避免释放-重认领的 RPC 抖动）；否则释放旧目标后就近补链；
    // 补链失败：本趟已收>0 且未到 20 时原地等待一个断流 gap（保持 active，下一轮扫描
    // 继续找币），空手或等待到期才回家清账并退出。成功路径 Moving/动画速度全程保持
    // 奔跑，无停顿帧。
    private static bool TryChainNextTarget(AssistantState helper)
    {
        if (helper.IsLeased) return false;
        if (TripComplete(helper))
        {
            ClearWaitDeadline(helper);
            TeleportHomeAndDeposit(helper);
            DeactivateCollector(helper.Index);
            return false;
        }

        if (helper.Target != null)
        {
            if (IsValidOwnedTarget(helper) && !HasCloserUnclaimed(helper))
                return true;
            ReleaseTarget(helper);
        }
        // 先在本轮续收。已观察或刚打标的存活农田币都保留本场租约，等待成熟。
        if (AssignNextTarget(helper, helper.RoundKind, helper.PlayerRoundOwner, helper.FarmRoundKey)
            || (helper.RoundKind == BankAssistantCoinOriginKind.Farm
                && !HasRemainingFarmCoin(helper.FarmRoundKey)
                && TrySwitchToUnclaimedFarm(helper)))
        {
            ClearWaitDeadline(helper);
            return true;
        }

        helper.Moving = false;
        SetAnimationSpeed(helper, 0f);
        if (TryStartWaitForNextCoin(helper)) return false;
        ClearWaitDeadline(helper);
        if (helper.CarriedCoins > 0) TeleportHomeAndDeposit(helper);
        DeactivateCollector(helper.Index);
        return false;
    }

    private static void UpdateMovingAssistants()
    {
        float step = ASSISTANT_RUN_SPEED * BankAssistantHotRead.DeltaTime();
        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
            if (helper.IsLeased || !BankAssistantHotRead.Live(helper.Actor) || !BankAssistantHotRead.Live(helper.Target)) continue;
            // 传送显形窗口内只读等待：不推进、不扫吸、不拾取；认领/目标/账目原样保留。
            if (BankAssistantTeleportVisuals.IsWaiting(i)) continue;
            if (!IsValidOwnedTarget(helper))
            {
                ReleaseTarget(helper);
                continue;
            }

            Vector3 current = BankAssistantHotRead.Position(helper.ActorTransform);
            Vector3 target = BankAssistantHotRead.Position(helper.Target);
            target.y = current.y;
            target.z = current.z;
            FaceTowards(helper.ActorTransform, target.x);
            BankAssistantHotRead.SetPosition(helper.ActorTransform, Vector3.MoveTowards(current, target, step));

            // 顺路扫吸：移动后先吸收 SWEEP_RADIUS 内未认领的成熟币（目标币已在
            // Claims 中，天然跳过）。结算路径与目标币完全一致，一路跑一路吸。
            SweepNearbyCoins(helper);
            if (_cleanupPending) return;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(helper.Actor) || !Il2CppFastRead.IsLive(helper.Target)) continue;
#else
            if (helper.Actor == null || helper.Target == null) continue;
#endif

            current = BankAssistantHotRead.Position(helper.ActorTransform);
            target = BankAssistantHotRead.Position(helper.Target);
            target.y = current.y;
            target.z = current.z;
#if IL2CPP
            if (MathF.Abs(current.x - target.x) > PICKUP_DISTANCE) continue;
#else
            if (Mathf.Abs(current.x - target.x) > PICKUP_DISTANCE) continue;
#endif

            DroppableCurrency collected = helper.Target;
            int id = collected.gameObject.GetInstanceID();
            if (!CanCommitPickup(helper, collected)
                || Pool.GetPoolByInstance(collected.gameObject) == null)
            {
                ReleaseTarget(helper);
                continue;
            }

            // Authority main thread transaction: freeze/mark the physical coin first and
            // sync that state, then credit exactly one coin. Only a successful credit is
            // followed by pool despawn, so the economic and physical totals cannot diverge.
            collected.SetFake(true);
            collected.pickedUp = true;
#if IL2CPP
            if (Il2CppFastRead.IsOnline()) collected.SyncPickedUpAndFake();
#else
            if (NetworkBigBoss.IsOnline) collected.SyncPickedUpAndFake();
#endif
            int accepted = PatchEconomy_Banker.DepositFromAssistant(_mainBanker, 1);
            if (accepted != 1)
            {
                collected.pickedUp = false;
                collected.SetFake(false);
#if IL2CPP
                if (Il2CppFastRead.IsOnline()) collected.SyncPickedUpAndFake();
#else
                if (NetworkBigBoss.IsOnline) collected.SyncPickedUpAndFake();
#endif
                ReleaseTarget(helper);
                continue;
            }

            if (!_loggedFirstSubmission)
            {
                _loggedFirstSubmission = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                    $"[BankAssistants] first submission helper={helper.Index}, coin={id}, accepted={accepted}");
            }

            // Do not start DroppableCurrency.MoveTo(..., destroyAfter:true): that creates
            // another asynchronous in-flight ownership window. The assistant already ran
            // the visible final segment; synced pool despawn is the deterministic network
            // equivalent after the pickup state and ledger commit have both completed.
            Pool.Despawn(collected.gameObject, true);
            Claims.Remove(id);
            Observed.Remove(id);
            BankAssistantCoinOrigin.RemoveSilently(id);
            helper.Target = null;
            helper.CarriedCoins++;
            // 新成功拾取=这一趟仍在继续：断流 deadline 清零，下一次断流重新计时。
            ClearWaitDeadline(helper);

            // 链式补位（当帧）：满趟→回家清账；断流→原地等待/收工；成功→保持奔跑无停顿。
            TryChainNextTarget(helper);
        }
    }

    // 顺路扫吸：仅 authority 侧（调用方已保证）。遍历最新成熟快照，对未被认领
    // 且 |coin.x - actor.x| <= SWEEP_RADIUS 的成熟金币，执行与目标币结算完全
    // 相同的认领（TryFriendlyClaim）→ 全部门禁（CanCommitPickup）→ SetFake/
    // pickedUp → DepositFromAssistant → 池回收 → Claims/Observed 清理 →
    // CarriedCoins++ 路径；结算后同样接链式补位。快照为空时直接跳过。
    private static void SweepNearbyCoins(AssistantState helper)
    {
        if (!BankAssistantHotRead.Live(helper.Actor) || MatureBuffer.Count == 0) return;
        float actorX = BankAssistantHotRead.Position(helper.ActorTransform).x;
        for (int i = 0; i < MatureBuffer.Count; i++)
        {
            DroppableCurrency coin = MatureBuffer[i] != null ? MatureBuffer[i].Coin : null;
            if (!BankAssistantHotRead.Live(coin)) continue;
#if IL2CPP
            if (Il2CppFastRead.ComponentGameObjectPtr(coin) == IntPtr.Zero || !Il2CppFastRead.BehaviourActiveAndEnabled(coin)
                || MathF.Abs(Il2CppFastRead.ComponentPosition(coin).x - actorX) > SWEEP_RADIUS) continue;
            int id = Il2CppFastRead.ComponentGameObjectInstanceId(coin);
#else
            if (!BankAssistantHotRead.Live(coin.gameObject) || !coin.isActiveAndEnabled
                || Mathf.Abs(coin.transform.position.x - actorX) > SWEEP_RADIUS) continue;
            int id = coin.gameObject.GetInstanceID();
#endif
            if (Claims.ContainsKey(id)) continue;

            if (!TryClaimSweepCoin(helper, coin)) continue;
            if (!CanCommitPickup(helper, coin)
                || Pool.GetPoolByInstance(coin.gameObject) == null)
            {
                RollbackSweepClaim(helper, coin);
                continue;
            }

            // 与目标币完全相同的 authority 主线程事务：先冻结/标记物理币并同步，
            // 再入账恰好一枚。只有入账成功才池回收，经济与物理总数不会分叉。
            coin.SetFake(true);
            coin.pickedUp = true;
            if (NetworkBigBoss.IsOnline) coin.SyncPickedUpAndFake();
            int accepted = PatchEconomy_Banker.DepositFromAssistant(_mainBanker, 1);
            if (accepted != 1)
            {
                coin.pickedUp = false;
                coin.SetFake(false);
                if (NetworkBigBoss.IsOnline) coin.SyncPickedUpAndFake();
                RollbackSweepClaim(helper, coin);
                continue;
            }

            Pool.Despawn(coin.gameObject, true);
            SweepPolicies.Remove(id);
            SweepCoins.Remove(id);
            Claims.Remove(id);
            Observed.Remove(id);
            BankAssistantCoinOrigin.RemoveSilently(id);
            helper.CarriedCoins++;
            // 新成功拾取=这一趟仍在继续：断流 deadline 清零，下一次断流重新计时。
            ClearWaitDeadline(helper);

            // 链式补位；失败（含满趟/断流等待）意味着本帧停止继续扫。
            if (!TryChainNextTarget(helper)) return;
            if (helper.Actor == null) return;
            actorX = helper.ActorTransform.position.x;
        }
    }

    private static bool TryClaimSweepCoin(AssistantState helper, DroppableCurrency coin)
    {
        if (_cleanupPending || !GreekBankScope.IsAuthorityBanker(_mainBanker)
            || helper == null || !GreekBankScope.IsInCurrentLayer(helper.Actor, helper.ActorTransform)
            || !GreekBankScope.IsInCurrentLayer(coin)) return false;
        if (helper.IsLeased || helper.Actor == null || coin == null) return false;
        if (NetworkBigBoss.IsOnline
            && (!NetworkBigBoss.HasClientCaughtUp || helper.PositionSync == null
                || helper.PositionSync.parentHeaderRef == null
                || coin.parentHeaderRef == null)) return false;
        int id = coin.gameObject.GetInstanceID();
        if (Claims.ContainsKey(id)) return false;
        // 统一兼容门：沿路扫币绝不串来源（不偷另一君主/农田工作）。
        if (!IsWorkCompatible(helper, coin)) return false;
        if (!coin.TryFriendlyClaim(helper.Actor, 20f)) return false;

        // 顺吸可能同时持有多个认领，原始策略按币记录，绝不覆盖单槽 OriginalPolicy。
        SweepPolicies[id] = coin.pickUpPolicy;
        SweepCoins[id] = coin;
        Claims[id] = helper.Index;
        EstablishRound(helper, coin);
        try
        {
            coin.pickUpPolicy = PickUpPolicy.OnlyClaimer;
            coin.SendPolicyRPC();
        }
        catch { _cleanupPending = true; return false; }
        return true;
    }

    // 认领回滚：恢复该币原始拾取策略、释放友好认领并清除 Claims 条目，
    // 与 ReleaseTarget 的回滚语义一致（回滚只作用于自己的认领）。
    private static void RollbackSweepClaim(AssistantState helper, DroppableCurrency coin)
    {
        if (coin == null || coin.gameObject == null) return;
        int id = coin.gameObject.GetInstanceID();
        if (SweepPolicies.TryGetValue(id, out PickUpPolicy original)
            && !TryRestoreClaim(coin, helper.Actor, original))
        { _cleanupPending = true; return; }
        SweepPolicies.Remove(id);
        SweepCoins.Remove(id);
        Claims.Remove(id);
    }

    private static void UpdateIdlePatrols(Kingdom kingdom)
    {
        if (!BankAssistantHotRead.HasWorldAuth() || !BankAssistantHotRead.Live(kingdom)) return;
        float wallLeft = 0f, wallRight = 0f;
        float now = 0f, step = 0f;
        bool boundsRead = false;

        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
            if (helper.IsLeased || ActiveCollector[i] || BankAssistantHotRead.Live(helper.Target) || !BankAssistantHotRead.Live(helper.Actor)
                || !BankAssistantHotRead.Active(helper.Actor)) continue;
            // 等待判断必须在墙内 clamp（写 position + SendFullPosition）之前：
            // 显形窗口内禁止任何位置写入/巡逻推进。
            if (BankAssistantTeleportVisuals.IsWaiting(i) || BankAssistantHandoffVisuals.IsActive(i)) continue;

            if (!boundsRead)
            {
                GetWallInterior(kingdom, out wallLeft, out wallRight);
                step = ASSISTANT_PATROL_SPEED * BankAssistantHotRead.DeltaTime();
                now = BankAssistantHotRead.TimeNow();
                boundsRead = true;
            }

            float center = ClampF(kingdom.campfirePosition + HomeOffsets[i],
                wallLeft, wallRight);
            float laneLeft = ClampF(center - PATROL_HALF_WIDTH, wallLeft, wallRight);
            float laneRight = ClampF(center + PATROL_HALF_WIDTH, wallLeft, wallRight);

            Vector3 position = BankAssistantHotRead.Position(helper.ActorTransform);
            float clampedX = ClampF(position.x, wallLeft, wallRight);
            if (!ApproxF(position.x, clampedX))
            {
                position.x = clampedX;
                BankAssistantHotRead.SetPosition(helper.ActorTransform, position);
                SendFullPosition(helper);
            }

            if (laneRight - laneLeft <= 0.02f)
            {
                helper.Moving = false;
                SetAnimationSpeed(helper, 0f);
                continue;
            }

            if (now < helper.PatrolResumeAt)
            {
                helper.Moving = false;
                SetAnimationSpeed(helper, 0f);
                continue;
            }

            float targetX = helper.PatrolRight ? laneRight : laneLeft;
            if (MathF.Abs(position.x - targetX) <= 0.02f)
            {
                helper.PatrolRight = !helper.PatrolRight;
                helper.PatrolResumeAt = now + PatrolPauseSeconds(i);
                helper.Moving = false;
                SetAnimationSpeed(helper, 0f);
                continue;
            }

            FaceTowards(helper.ActorTransform, targetX);
            position.x = ClampF(
                MoveTowardsF(position.x, targetX, step), wallLeft, wallRight);
            BankAssistantHotRead.SetPosition(helper.ActorTransform, position);
            helper.Moving = true;
            SetAnimationSpeed(helper, ASSISTANT_PATROL_SPEED);
        }
    }

    private static float ClampF(float value, float min, float max) =>
        value < min ? min : (value > max ? max : value);

    private static bool ApproxF(float a, float b) =>
        MathF.Abs(b - a) < MathF.Max(1e-6f * MathF.Max(MathF.Abs(a), MathF.Abs(b)), 8f * float.Epsilon);

    private static float MoveTowardsF(float current, float target, float maxDelta) =>
        MathF.Abs(target - current) <= maxDelta ? target : current + (target > current ? maxDelta : -maxDelta);

    private static float PatrolPauseSeconds(int index)
    {
#if IL2CPP
        return 2f + Math.Clamp(index, 0, Assistants.Length - 1);
#else
        return 2f + Mathf.Clamp(index, 0, Assistants.Length - 1);
#endif
    }

    private static void GetWallInterior(Kingdom kingdom, out float left, out float right)
    {
#if IL2CPP
        left = Il2CppFastRead.BankBorderSide(kingdom, Side.Left) + WALL_MARGIN;
        right = Il2CppFastRead.BankBorderSide(kingdom, Side.Right) - WALL_MARGIN;
#else
        left = kingdom.GetBorderSide(Side.Left) + WALL_MARGIN;
        right = kingdom.GetBorderSide(Side.Right) - WALL_MARGIN;
#endif
        if (float.IsNaN(left) || float.IsInfinity(left)
            || float.IsNaN(right) || float.IsInfinity(right) || left > right)
        {
            left = kingdom.campfirePosition;
            right = kingdom.campfirePosition;
        }
    }

    private static bool CanCommitPickup(AssistantState helper, DroppableCurrency coin)
    {
        // 结算（含 SetFake/入账）只在有效世界的权威侧发生。
        if (!GreekBankScope.IsActive || !NetworkBigBoss.HasWorldAuth
            || helper == null || helper.Actor == null
            || coin == null || coin.gameObject == null || !coin.isActiveAndEnabled
            || coin.pickedUp || coin.IsFake()) return false;
        if (!GreekBankScope.IsAuthorityBanker(_mainBanker)
            || !GreekBankScope.IsInCurrentLayer(helper.Actor, helper.ActorTransform)
            || !GreekBankScope.IsInCurrentLayer(coin)) return false;
        // 与 IsTrackableCoin 同步：农田币走来源标记准入（droppedBy 与扫描侧一致放宽）。
        if (coin.droppedBy != DropType.Player && !IsFarmOriginCoin(coin))
            return false;
        if (coin.CurrencyType != CurrencyType.Coins)
            return false;

        Managers managers = Managers.Inst;
        Kingdom kingdom = managers != null ? managers.kingdom : null;
        float coinX;
        try { coinX = coin.transform.position.x; } catch { return false; }
        // Issue 100：NaN/Infinity 拒绝结算（与扫描侧一致；域未知同样拒绝）。
#if MONO
        if (!float.IsFinite(coinX)) return false;
#else
#if MONO
        if (!float.IsFinite(coinX)) return false;
#else
        if (!MainBankerFixedDomain.IsFinite(coinX)) return false;
#endif
#endif
        // 农田币同样豁免领域排除（原生银行家不捡农田币，领域内无收集者），
        // 否则扫描侧放行、结算侧拒绝会造成认领/回滚 RPC 抖动。
        if (!IsFarmOriginCoin(coin)
            && (!PatchEconomy_Banker.TryGetMainBankerDomain(
                    kingdom, out float domainLeft, out float domainRight)
                || PatchEconomy_Banker.IsInMainBankerDomain(
                    coinX, domainLeft, domainRight))) return false;

        int id = coin.gameObject.GetInstanceID();
        if (!Claims.TryGetValue(id, out int owner) || owner != helper.Index
            || coin.friendlyClaimer != helper.Actor) return false;
        // 认领与结算之间来源换代/降级时不得跨 owner 结算（等生命周期路径释放）。
        if (!IsWorkCompatible(helper, coin)) return false;

        if (NetworkBigBoss.IsOnline
            && (!NetworkBigBoss.HasClientCaughtUp || coin.parentHeaderRef == null
                || helper.PositionSync == null || helper.PositionSync.parentHeaderRef == null))
            return false;
        return true;
    }

    private static bool IsValidOwnedTarget(AssistantState helper)
    {
        DroppableCurrency coin = helper.Target;
#if IL2CPP
        if (Il2CppFastRead.ComponentGameObjectPtr(coin) == IntPtr.Zero
            || !Il2CppFastRead.BehaviourActiveAndEnabled(coin)) return false;
        int id = Il2CppFastRead.ComponentGameObjectInstanceId(coin);
        if (id == 0) return false;
#else
        if (coin == null || coin.gameObject == null || !coin.isActiveAndEnabled) return false;
        int id = coin.gameObject.GetInstanceID();
#endif
        if (!Claims.TryGetValue(id, out int owner) || owner != helper.Index) return false;
#if IL2CPP
        GameObject claimer = coin.friendlyClaimer;
        if (!BankAssistantHotRead.Live(claimer) || !BankAssistantHotRead.Live(helper.Actor)
            || claimer.Pointer != helper.Actor.Pointer) return false;
#else
        if (coin.friendlyClaimer != helper.Actor) return false;
#endif
        // 同轮兼容门同样决定目标是否仍属本轮（来源换代/降级即释放，不跨 owner 拾取）。
        return IsWorkCompatible(helper, coin);
    }

    private static bool ReleaseTarget(AssistantState helper)
    {
        DroppableCurrency coin = helper.Target;
        if (!TryRestoreClaim(coin, helper.Actor, helper.OriginalPolicy))
        { _cleanupPending = true; return false; }
        if (coin != null && coin.gameObject != null) Claims.Remove(coin.gameObject.GetInstanceID());
        helper.Target = null;
        helper.Moving = false;
        if (BankAssistantHotRead.Live(helper.Actor) && GreekBankScope.IsInCurrentLayer(helper.Actor, helper.ActorTransform)) SetAnimationSpeed(helper, 0f);
        helper.PatrolResumeAt = BankAssistantHotRead.TimeNow() + PatrolPauseSeconds(helper.Index);
        return true;
    }

    private static void TeleportHomeAndDeposit(AssistantState helper)
        => TeleportHomeAndDepositCore(helper, allowHandoff: true);

    private static void TeleportHomeAndDepositCore(AssistantState helper, bool allowHandoff)
    {
        if (helper.Actor == null) return;
        // 回家=这一趟结束：断流 deadline 与本轮 owner 一律清零，绝不带进下一趟。
        ClearWaitDeadline(helper);
        BankAssistantHandoffVisuals.CancelSlot(helper.Index);
        if (helper.Target != null && !ReleaseTarget(helper)) return;
        ReleaseRound(helper);

        int carriedCoins = helper.CarriedCoins;
        Vector3 home = GetHomePosition(helper.Index);
        Vector3 from = BankAssistantHotRead.Position(helper.ActorTransform);
        Vector3 vault = default;
        float targetX = 0f;
        bool handoff = allowHandoff && carriedCoins > 0 && BankAssistantHandoffVisuals.IsOfflineSinglePlayer
            && !_cleanupPending && !helper.IsLeased && BankAssistantHotRead.Active(helper.Actor);
        if (handoff)
        {
            Kingdom kingdom = BankAssistantHotRead.Managers()?.kingdom;
            handoff = TryGetWallInterior(kingdom, out float wallLeft, out float wallRight);
            if (handoff)
            {
                vault = BankAssistantHandoffVisuals.VaultLanding(kingdom.campfirePosition, home);
                targetX = BankAssistantHandoffVisuals.TryGetOutdoorLanding(_mainBanker, kingdom, out Vector3 landing)
                    ? landing.x : vault.x;
                home.x = BankAssistantHandoffVisuals.ComputeStandX(helper.Index, from.x, targetX, wallLeft, wallRight);
            }
        }

        bool jumped = Vector3.Distance(from, home) > 0.05f;
        if (jumped)
        {
            BankAssistantTeleportVisuals.NotifyTeleport(
                helper.Index, helper.Actor, from, home, PatchEconomy_BankAssistants.SlotVisualName(helper.Index));
        }
        if (jumped || handoff)
        {
            BankAssistantHotRead.SetPosition(helper.ActorTransform, home);
            SendFullPosition(helper);
        }
        helper.Moving = false;
        SetAnimationSpeed(helper, 0f);
        helper.PatrolResumeAt = Time.time + PatrolPauseSeconds(helper.Index);

        // Economic ownership was committed at successful pickup. Home is visual/capacity
        // delivery only; the fallback below applies solely to a previously failed commit.
        if (helper.UncreditedCoins > 0)
        {
            int accepted = PatchEconomy_Banker.DepositFromAssistant(
                _mainBanker, helper.UncreditedCoins);
            if (accepted > 0) helper.UncreditedCoins -= accepted;
        }
        if (helper.UncreditedCoins == 0) helper.CarriedCoins = 0;

        if (handoff)
        {
            FaceTowards(helper.ActorTransform, targetX);
            BankAssistantHandoffVisuals.Begin(helper.Index, helper.Actor, helper.ActorTransform, vault, carriedCoins);
        }
    }

    // 用户拍板（2026-08-31）：原版容量=银行家钱包容量（资产个位数），投掷量上来后
    // 助手几个币就瞬移回家一趟，观感碎。保底 100 + 原生×10（回家是瞬移清账，
    // 大容量零额外成本；4 助手×100 ≈ 2000 币投掷量约 5 趟/人）。
    private const int AssistantCapacityFloor = 100;
    private const int AssistantCapacityMultiplier = 10;

    private static int GetAssistantCapacity()
    {
        Wallet wallet = _mainBanker != null ? _mainBanker._wallet : null;
        return wallet != null
            ? Math.Max(AssistantCapacityFloor, wallet.TotalCapacity * AssistantCapacityMultiplier)
            : AssistantCapacityFloor;
    }

    /// <summary>
    /// 本趟收集上限：每趟目标 TRIP_TARGET，但绝不超过真实容量（容量 helper 语义与下限
    /// 100 不动，20 恒成立）。扫描收工、链式补位、选择收集者共用同一个完成判定。
    /// </summary>
    private static int GetTripCapacity() => Math.Min(TRIP_TARGET, GetAssistantCapacity());

    private static bool TripComplete(AssistantState helper)
        => helper != null && helper.CarriedCoins >= GetTripCapacity();

    /// <summary>
    /// 断流等待：活跃收集者本趟已入账 &gt;0、未满趟，又找不到下一枚合法成熟币时，原地静止
    /// 等一个有界 gap。首个 deadline 一旦建立后续扫描不再续期；返回 true = 保持 active
    /// 让下一轮扫描继续找币。到点仍无币返回 false，调用方回家清 carried 并退出活跃集合。
    /// 空手（本趟未收过币）不等待，维持立即收工的原语义。
    /// </summary>
    private static bool TryStartWaitForNextCoin(AssistantState helper)
    {
        // 演员已消失/失活时没有可等待的收集者：保持原“立即收工”语义（扫描侧本就
        // 会把这类活跃收集者移出集合，这里覆盖 count<=0 的 CleanupNoCandidates 路径）。
#if IL2CPP
        if (helper == null || !Il2CppFastRead.IsLive(helper.Actor) || !Il2CppFastRead.ActiveInHierarchy(helper.Actor)
#else
        if (helper == null || helper.Actor == null || !helper.Actor.activeInHierarchy
#endif
            || helper.CarriedCoins <= 0 || TripComplete(helper)) return false;
        if (helper.WaitDeadline <= 0f)
#if IL2CPP
            helper.WaitDeadline = Il2CppFastRead.TimeNow() + WAIT_GAP_SECONDS;
        return Il2CppFastRead.TimeNow() < helper.WaitDeadline;
#else
            helper.WaitDeadline = Time.time + WAIT_GAP_SECONDS;
        return Time.time < helper.WaitDeadline;
#endif
    }

    private static void ClearWaitDeadline(AssistantState helper)
    {
        if (helper != null) helper.WaitDeadline = 0f;
    }

    private static Vector3 GetHomePosition(int index)
    {
        Vector3 home = _mainBanker != null ? _mainBanker.transform.position : Vector3.zero;
        Managers managers = Managers.Inst;
        if (managers != null && managers.kingdom != null)
        {
            Kingdom kingdom = managers.kingdom;
            GetWallInterior(kingdom, out float left, out float right);
            home.x = Mathf.Clamp(
                kingdom.campfirePosition + HomeOffsets[index], left, right);
        }
        return home;
    }

    internal static void FaceTowards(Transform actor, float targetX)
    {
#if IL2CPP
        Vector3 scale = Il2CppFastRead.LocalScale(actor);
        float sign = targetX >= Il2CppFastRead.Position(actor).x ? 1f : -1f;
#else
        Vector3 scale = actor.localScale;
        float sign = targetX >= actor.position.x ? 1f : -1f;
#endif
#if IL2CPP
        scale.x = MathF.Max(0.01f, MathF.Abs(scale.x)) * sign;
        Il2CppFastRead.TransformSetLocalScale(actor, scale);
#else
        scale.x = Mathf.Max(0.01f, Mathf.Abs(scale.x)) * sign;
        actor.localScale = scale;
#endif
    }

    private static void SetAnimationSpeed(AssistantState helper, float speed)
    {
        if (!BankAssistantHotRead.Live(helper.Animator)) return;
#if IL2CPP
        if (Il2CppFastRead.AnimatorGetFloat(helper.Animator, SpeedParameter) != speed)
            Il2CppFastRead.AnimatorSetFloat(helper.Animator, SpeedParameter, speed);
#else
        helper.Animator.SetFloat(SpeedParameter, speed);
#endif
    }

    private static void SendFullPosition(AssistantState helper)
    {
        if (NetworkBigBoss.IsOnline && helper.PositionSync != null)
            helper.PositionSync.SendFullPos(false);
    }

    private static void ResetAll(bool releaseClaims, bool destroyActors, bool syncDespawn = false)
    {
        BankAssistantClientAnimation.Clear();
        RunCleanup(destroyActors, syncDespawn);
    }

    private static void RunCleanup(bool destroyActors, bool syncDespawn)
    {
        BankAssistantHandoffVisuals.Clear();
        PendingFarmBuffer.Clear();
        PatchEconomy_BankAssistants.ClearAtlasVisualProof();
        TaxCollectionResetHook?.Invoke(false);
        PatchEconomy_AutoRestock.Reset(false);
        AutoRestockCounts.Reset();
        // 两类租约与断流 deadline 都必须在失权/上下文未知的提前 return 之前清掉：
        // 残留 deadline 会把下一次收集当成同一趟等待。传送表现同纪律：提前 return 前
        // 取消并归还，绝不把隐藏状态带进任何延迟清理。
        foreach (var helper in Assistants)
        {
            helper.RestockReserved = false;
            helper.TaxReserved = false;
            helper.WaitDeadline = 0f;
            ReleaseRound(helper);
            BankAssistantTeleportVisuals.EndSlot(helper.Index);
        }
        _cleanupPending = true;
        _cleanupDestroyActors |= destroyActors;
        _cleanupSyncDespawn |= syncDespawn;
        // Never discard live claim ownership merely because auth/biome is temporarily unknown.
        bool authority = BankAssistantHotRead.HasWorldAuth();
        bool ready = CleanupContextReady();
        bool ownsNative = false;
        foreach (var helper in Assistants) ownsNative |= BankAssistantHotRead.Live(helper.Target) || BankAssistantHotRead.Live(helper.Actor);
        foreach (var coin in SweepCoins.Values) ownsNative |= BankAssistantHotRead.Live(coin);
        // Idle actors still belong to this cleanup operation. Do not forget them
        // while loading or on a client; once every native object is gone, clearing
        // only these local records is safe even without authority.
        if (ownsNative && (!authority || !ready)) return;
        bool released = RollbackOwnedClaimPolicies();
        foreach (var helper in Assistants)
            if (BankAssistantHotRead.Live(helper.Target) && !ReleaseTarget(helper)) released = false;
        if (!released) return;
        foreach (var helper in Assistants)
        {
            bool current = BankAssistantHotRead.Live(helper.Actor) && GreekBankScope.IsInCurrentLayer(helper.Actor, helper.ActorTransform);
            if (_cleanupDestroyActors && current && authority && ready)
            {
                if (NetworkBigBoss.IsOnline && (!NetworkBigBoss.HasClientCaughtUp
                    || helper.PositionSync == null || helper.PositionSync.parentHeaderRef == null)) return;
                try
                {
                    if (_cleanupSyncDespawn && Pool.GetPoolByInstance(helper.Actor) != null)
                        Pool.Despawn(helper.Actor, true);
                    else UnityEngine.Object.Destroy(helper.Actor);
                }
                catch { return; }
            }
            helper.Actor = null;
            helper.Animator = null;
            helper.PositionSync = null;
            helper.CarriedCoins = 0; // already credited at pickup; never deposit twice
            helper.UncreditedCoins = 0;
            helper.Moving = false;
            helper.PatrolRight = (helper.Index & 1) == 0;
            helper.PatrolResumeAt = BankAssistantHotRead.TimeNow() + PatrolPauseSeconds(helper.Index);
            ReleaseRound(helper);
        }
        for (int i = 0; i < ActiveCollector.Length; i++) ActiveCollector[i] = false;
        _nextCollectorIndex = 0;
        _nextTaxAssistant = 0;
        PendingPlayerBuffer.Clear();
        Claims.Clear(); Observed.Clear(); SeenThisScan.Clear(); MatureBuffer.Clear();
        RemovalBuffer.Clear(); SweepPolicies.Clear(); SweepCoins.Clear();
        BankAssistantCoinOrigin.ClearAll();
        for (int i = 0; i < PoolOwnershipDiagnostic.Length; i++) PoolOwnershipDiagnostic[i] = null;
        _lastLoggedActiveCount = -1;
        _nextActiveCountLogAt = 0f;
        _nextScanAt = Time.time + SCAN_INTERVAL;
        _nextDiagnosticsAt = Time.time;
        _cleanupPending = _cleanupDestroyActors = _cleanupSyncDespawn = false;
    }

    /// <summary>
    /// 只处理“上次提交失败遗留的补记”。希腊入账在拾取时已完成，CarriedCoins 不是
    /// 待存金币，绝不能在这里当作真实币再入一次账（会复制钱）。非希腊/非权威一律不动。
    /// </summary>
    private static void FlushUncreditedCoins()
    {
        if (_mainBanker == null || !GreekBankScope.IsAuthorityBanker(_mainBanker)) return;
        for (int i = 0; i < Assistants.Length; i++)
        {
            AssistantState helper = Assistants[i];
            if (helper.UncreditedCoins <= 0) continue;
            int accepted = PatchEconomy_Banker.DepositFromAssistant(
                _mainBanker, helper.UncreditedCoins);
            if (accepted > 0) helper.UncreditedCoins -= accepted;
        }
    }
}

[HarmonyPatch(typeof(PoolManager), nameof(PoolManager.Init))]
public static class PoolManager_BankAssistants_Init_Patch
{
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    public static void Postfix(PoolManager __instance)
    {
        PatchEconomy_BankAssistants.HandlePoolManagerRebuilt(__instance);
    }
}

#if IL2CPP && !ANDROID
[HarmonyPatch(typeof(PoolManager), nameof(PoolManager.InitPools))]
internal static class PoolManager_BankAssistants_InitPools_Patch
{
    // Also covers direct rebuilds that do not go through PoolManager.Init.
    [HarmonyPrefix]
    private static void Prefix() => PatchEconomy_BankAssistants.InvalidatePoolRegistrations();
}
#endif

/// <summary>
/// 币来源标记（issue-89 在 2026-08-30 农田标基础上扩展）。Droppable.Drop 只按
/// dropper tag 分类（Player→Player；Archer/Worker/Farmer→Citizen；其余一律
/// Wildlife），农田币（Farmland.DropCoins 以 backgroundRenderer 为 dropper）因此
/// 落入 Wildlife 桶，与狩猎奖励/宝箱/灌木/树/罐子/骡子/银行家吐币/钓鱼竿共用同一
/// 枚举值——不存在"农田专属 DropType"。本 hook 复用同一次 Drop 的实参 dropper：
/// * 当前层 Player 精确对象 → KnownPlayer（同君主单轮 owner 的唯一证据，不按
///   droppedBy/距离/最近玩家猜）；
/// * dropper 属于 Farmland → 精确农田标；
/// * 其余或换世界 → 清来源（每次 Drop 重新评估，池化实例不携带过期来源）。
/// 打标不扣币、不认领、不产生经济账；扫描/认领只在 authority 侧消费。
/// </summary>
[HarmonyPatch(typeof(Droppable), nameof(Droppable.Drop),
    new[] { typeof(GameObject), typeof(Vector2), typeof(Vector2),
        typeof(PickUpPolicy), typeof(bool), typeof(bool), typeof(bool) })]
public static class Droppable_CoinOrigin_Mark_Patch
{
    [HarmonyPostfix]
    public static void Postfix(Droppable __instance, GameObject dropper)
    {
        if (__instance == null || __instance.gameObject == null) return;
        BankAssistantCoordinator.MarkCoinOriginFromDrop(__instance, dropper);
    }
}

/// <summary>
/// 两参 Drop(force, policy) 重载不传 dropper（坐骑技能掉币），必须清掉池化实例
/// 上一条 life 的来源（农田标与 Player 来源都清），否则会被当成旧来源延迟吸走。
/// </summary>
[HarmonyPatch(typeof(Droppable), nameof(Droppable.Drop),
    new[] { typeof(Vector2), typeof(PickUpPolicy) })]
public static class Droppable_CoinOrigin_Clear_Patch
{
    [HarmonyPostfix]
    public static void Postfix(Droppable __instance)
    {
        if (__instance == null || __instance.gameObject == null) return;
        BankAssistantCoordinator.ClearCoinOrigin(__instance);
    }
}

/// <summary>
/// 币池 life 边界（OnEnable=池复用/新生成，OnDisable=离场）：先按现责任流程归还旧
/// claim（失败保留 cleanupPending 责任与记录），再清来源与旧成熟观察，旧 life 的
/// 已知身份绝不带进复用实例。与既有 Hermit/PetGuard 同款长生命周期方法 hook
/// （不放大的新 native target，不 detour 短 getter）。
/// ApplyData 只恢复原生 droppedBy 枚举本身（DroppableData 不保存具体玩家），既
/// 无法重建也无法篡改具体君主来源；本对象任何 ApplyData 路径必然先经过 OnEnable，
/// 因此来源清理由 OnEnable 覆盖，不新增该 native target。
/// </summary>
[HarmonyPatch(typeof(Droppable), nameof(Droppable.OnEnable))]
public static class Droppable_OnEnable_CoinOrigin_Patch
{
    [HarmonyPostfix]
    public static void Postfix(Droppable __instance)
        => BankAssistantCoordinator.OnCoinLifecycleReset(__instance);
}

[HarmonyPatch(typeof(Droppable), nameof(Droppable.OnDisable))]
public static class Droppable_OnDisable_CoinOrigin_Patch
{
    [HarmonyPrefix]
    public static void Prefix(Droppable __instance)
        => BankAssistantCoordinator.OnCoinLifecycleReset(__instance);
}

/// <summary>
/// ReceivePolicyRPC 来源只读核证 hook（issue-89）。actual 2.4 证据见
/// work/eight-tax-assistants-20260928/rpc-proof/：入口先验 15≤n≤23，首字段
/// hasHeader=ReadBool；无 header 消费 15 字节且不写 dropper，有 header 消费 21。
/// Prefix 只读 PollDataAvailableLength/PollIndex/bufferAccess 得到 n/i/hasHeader，
/// 零消费、零缓冲写、不 PrepRead/PrepWrite、不发 RPC、不派发任务；正常 Postfix
/// 只在完整有 header 且 native 消费位置恰 i+21、余量 n-21 一致时，才取本次原生
/// 已解析 dropper 并核当前 Player/layer/scene/header 双向登记后登记 KnownPlayer；
/// 无 header/短包/异常/游标不符只降为自有 UnknownPlayer，绝不清原生 dropper。
/// 重复同来源包不视为新 Drop（登记不改成熟观察时间）。
/// </summary>
[HarmonyPatch(typeof(Droppable), nameof(Droppable.ReceivePolicyRPC))]
public static class Droppable_ReceivePolicyRPC_CoinOrigin_Patch
{
    internal struct PeekState
    {
        public bool Valid;
        public int Available;
        public int Index;
        public bool HasHeader;
    }

    [HarmonyPrefix]
    internal static void Prefix(out PeekState __state)
    {
        __state = default;
        try
        {
            int available = ByteBuffer.PollDataAvailableLength();
            if (available < 15 || available > 23) return;
            int index = ByteBuffer.PollIndex();
            if (index < 0) return;
            bool hasHeader = ByteBuffer.bufferAccess(index) != 0;
            // 有 header 的完整消息固定 21 字节（1+4+2+4+1+1+4+4）；不足不给来源许可。
            if (hasHeader && available < 21) return;
            __state.Valid = true;
            __state.Available = available;
            __state.Index = index;
            __state.HasHeader = hasHeader;
        }
        catch
        {
            __state = default;
        }
    }

    [HarmonyPostfix]
    internal static void Postfix(Droppable __instance, PeekState __state)
    {
        if (__instance == null || __instance.gameObject == null) return;
        bool proven = false;
        if (__state.Valid)
        {
            try
            {
                int consumed = __state.HasHeader ? 21 : 15;
                // 消费一致性是有界故障检测（buffer 被切换/异常即放弃），不冒充排除任意重入。
                proven = __state.HasHeader
                    && ByteBuffer.PollIndex() == __state.Index + consumed
                    && ByteBuffer.PollDataAvailableLength() == __state.Available - consumed;
            }
            catch { proven = false; }
        }
        // 无 header/短包/异常/游标不符：只按自有 unknown 策略降级（不改原生 dropper）。
        BankAssistantCoordinator.HandlePolicyRpcOrigin(__instance, proven);
    }

    /// <summary>
    /// 原生 ReceivePolicyRPC 抛异常时 Postfix 会被跳过：这里在正确的 Harmony 异常路径
    /// 把自有 Known 来源降级为 unknown（不碰原生状态），并原样返回异常不吞。
    /// </summary>
    [HarmonyFinalizer]
    internal static Exception Finalizer(Droppable __instance, Exception __exception)
    {
        if (__exception != null && __instance != null && __instance.gameObject != null)
        {
            try { BankAssistantCoordinator.HandlePolicyRpcOrigin(__instance, false); }
            catch (Exception) { }
        }
        return __exception;
    }
}

/// <summary>
/// 读档恢复（Persistent.IBehaviour.ApplyData，2.4 wrapper token 100668254 / RVA
/// 0x4f1a10 / 160 字节独占，见私有 applydata-wrapper.json、native-target-proof.json）：
/// 只清自有旧来源与成熟观察，不触碰原生参数/行为；真实恢复期间绕过 OnEnable 的
/// 活动币同样不得保留旧 owner/成熟时钟。
/// </summary>
#if MONO
[HarmonyPatch]
#else
[HarmonyPatch(typeof(Droppable), nameof(Droppable.Persistent_IBehaviour_ApplyData))]
#endif
public static class Droppable_ApplyData_CoinOrigin_Patch
{
#if MONO
    private static System.Reflection.MethodBase TargetMethod()
        => MonoStateMachineHelper.ResolveExplicitInterfaceMethod(typeof(Droppable), typeof(Persistent.IBehaviour), "ApplyData");
#endif
    [HarmonyPostfix]
    public static void Postfix(Droppable __instance)
        => BankAssistantCoordinator.OnCoinDataApplied(__instance);
}

/// <summary>Pool lifecycle bridge for scoped sizing and client-side interpolation caches.</summary>
public class BankAssistantVisualLifecycle : MonoBehaviour
{
    private GameObject _actor;
    private Transform _actorTransform;
    private int _actorId;
    private int _actorSlot = -1;

#if IL2CPP
    public BankAssistantVisualLifecycle(IntPtr ptr) : base(ptr) { }
#endif

    private void OnEnable()
    {
        _actor = gameObject;
        _actorTransform = transform;
        _actorId = BankAssistantHotRead.InstanceId(_actor);
        // The pool clones this mod's slot-named prefab, and no actor path renames it.
        // Re-read the slot after every activation and still prove live pool membership each frame.
        _actorSlot = PatchEconomy_BankAssistants.SlotOfAssistant(_actor);
        PatchEconomy_BankAssistants.ApplyAssistantScale(_actor);
        BankAssistantVisualDriver.Register(this);
    }

    private void OnDisable()
    {
        BankAssistantVisualDriver.Unregister(this);
        BankAssistantHandoffVisuals.Forget(_actorId);
        if (BankAssistantHotRead.Live(_actor))
        {
            GreekScaleScope.Restore(_actorTransform);
            BankAssistantClientAnimation.Forget(_actorId);
            // 传送表现按当前 instanceId 清槽并归还 enabled：旧 hidden 绝不带到新 life。
            BankAssistantTeleportVisuals.Forget(_actorId);
            // 新四槽的 atlas 显示状态同纪律：旧 life 的 sprite/相位不带进复用实例。
            BankAssistantAtlasVisuals.Forget(_actor);
        }
        _actor = null;
        _actorTransform = null;
        _actorId = 0;
        _actorSlot = -1;
    }

    private void OnDestroy() => OnDisable();

#if IL2CPP
    [HideFromIl2Cpp]
#endif
    internal void TickVisuals()
    {
        var actor = _actor;
        if (ReferenceEquals(actor, null) || !BankAssistantHotRead.Live(actor)) return;
        BankAssistantClientAnimation.Tick(actor, _actorTransform, _actorId);
        PatchEconomy_BankAssistants.TickAssistantAtlasVisuals(actor, _actorTransform, _actorSlot);
    }
}

/// <summary>One LateUpdate for pooled visuals, including client spawns before a banker binds.</summary>
public sealed class BankAssistantVisualDriver : MonoBehaviour
{
    private static readonly List<BankAssistantVisualLifecycle> Active = new(PatchEconomy_BankAssistants.AssistantSlotCount);
    private static readonly List<BankAssistantVisualLifecycle> Frame = new(PatchEconomy_BankAssistants.AssistantSlotCount);
    private static BankAssistantVisualDriver _driver;

#if IL2CPP
    public BankAssistantVisualDriver(IntPtr ptr) : base(ptr) { }
#endif

#if IL2CPP
    [HideFromIl2Cpp]
#endif
    internal static void Register(BankAssistantVisualLifecycle actor)
    {
        if (_driver == null)
        {
            var host = new GameObject("KEM_BankAssistantVisuals");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.hideFlags = HideFlags.HideAndDontSave;
            _driver = host.AddComponent<BankAssistantVisualDriver>();
        }
        if (!Active.Contains(actor)) Active.Add(actor);
        if (!_driver.enabled) _driver.enabled = true;
    }

#if IL2CPP
    [HideFromIl2Cpp]
#endif
    internal static void Unregister(BankAssistantVisualLifecycle actor)
    {
        if (Active.Remove(actor) && Active.Count == 0 && _driver != null)
            _driver.enabled = false;
    }

    private void OnDestroy()
    {
        if (ReferenceEquals(_driver, this)) _driver = null;
    }

    private void LateUpdate()
    {
        if (Active.Count == 0) return;
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.BankLate);
#endif
        // Lifecycle callbacks can remove actors while Unity updates their presentation.
        // A disabled actor clears its binding, so it is safe to visit the old list entry.
        Frame.AddRange(Active);
        try
        {
            foreach (var actor in Frame)
            {
                try { actor.TickVisuals(); }
                catch (Exception e) { KingdomEnhancedPlugin.Instance?.LogSource.LogError(e); }
            }
        }
        finally { Frame.Clear(); }
    }
}

/// <summary>Client visual speed for lightweight assistants without a Mover.</summary>
internal static class BankAssistantClientAnimation
{
    private struct Sample
    {
        public Vector3 Position;
        public float Time;
        public Animator Animator;
    }

    private static readonly Dictionary<int, Sample> Samples = new();
    private static readonly int SpeedParameter = Animator.StringToHash("Speed");

    internal static void Tick(GameObject actor, Transform transform, int id)
    {
#if IL2CPP
        if (Il2CppFastRead.HasWorldAuth() || !Il2CppFastRead.IsLive(actor) || !GreekBankScope.IsActive) return;
        Vector3 position = Il2CppFastRead.Position(transform);
        float now = Il2CppFastRead.UnscaledTimeNow();
#else
        if (!GreekBankScope.IsActive || NetworkBigBoss.HasWorldAuth || actor == null) return;
        Vector3 position = transform.position;
        float now = Time.unscaledTime;
#endif
        bool hasSample = Samples.TryGetValue(id, out Sample sample);
        float elapsed = now - sample.Time;
        float speed = hasSample && elapsed > 0.0001f ? MathF.Abs(position.x - sample.Position.x) / elapsed : 0f;
        Animator animator = BankAssistantHotRead.Live(sample.Animator) ? sample.Animator : actor.GetComponent<Animator>();
        Samples[id] = new Sample { Position = position, Time = now, Animator = animator };
        if (!BankAssistantHotRead.Live(animator)) return;
#if IL2CPP
        Il2CppFastRead.AnimatorSetFloat(animator, SpeedParameter, speed);
#else
        animator.SetFloat(SpeedParameter, speed);
#endif
    }

    internal static void Forget(int instanceId) => Samples.Remove(instanceId);
    internal static void Clear() => Samples.Clear();
}


internal static class BankAssistantHotRead
{
    internal static Managers Managers()
    {
#if IL2CPP
        return Il2CppFastRead.ManagersInst();
#else
        return global::Managers.Inst;
#endif
    }

    internal static int InstanceId(UnityEngine.Object obj)
    {
#if IL2CPP
        return Il2CppFastRead.InstanceId(obj);
#else
        return obj.GetInstanceID();
#endif
    }

    internal static bool Live(UnityEngine.Object obj)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(obj);
#else
        return obj != null;
#endif
    }

    internal static bool Active(GameObject obj)
    {
#if IL2CPP
        return Il2CppFastRead.ActiveInHierarchy(obj);
#else
        return obj.activeInHierarchy;
#endif
    }

    internal static Vector3 Position(Transform transform)
    {
#if IL2CPP
        return Il2CppFastRead.Position(transform);
#else
        return transform.position;
#endif
    }

    internal static Vector3 Position(Component component)
    {
#if IL2CPP
        return Il2CppFastRead.ComponentPosition(component);
#else
        return component.transform.position;
#endif
    }

    internal static void SetPosition(Transform transform, Vector3 position)
    {
#if IL2CPP
        Il2CppFastRead.TransformSetPosition(transform, position);
#else
        transform.position = position;
#endif
    }

    internal static float TimeNow()
    {
#if IL2CPP
        return Il2CppFastRead.TimeNow();
#else
        return Time.time;
#endif
    }

    internal static float UnscaledTime()
    {
#if IL2CPP
        return Il2CppFastRead.UnscaledTimeNow();
#else
        return Time.unscaledTime;
#endif
    }

    internal static float DeltaTime()
    {
#if IL2CPP
        return Il2CppFastRead.DeltaTime();
#else
        return Time.deltaTime;
#endif
    }

    internal static float TimeScale()
    {
#if IL2CPP
        return Il2CppFastRead.TimeScale();
#else
        return Time.timeScale;
#endif
    }

    internal static bool HasWorldAuth()
    {
#if IL2CPP
        return Il2CppFastRead.HasWorldAuth();
#else
        return NetworkBigBoss.HasWorldAuth;
#endif
    }

    internal static bool IsOnline()
    {
#if IL2CPP
        return Il2CppFastRead.IsOnline();
#else
        return NetworkBigBoss.IsOnline;
#endif
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;

namespace KingdomEnhancedMod;

/// <summary>
/// Existing registry API and shield queue. Scale ownership lives in GreekScaleScope;
/// LateUpdate repairs active mover scales; GreekScaleScope.Tick handles scope transitions.
/// </summary>
public class ScaleRegistryHolder : MonoBehaviour
{
    public static ScaleRegistryHolder Instance { get; private set; }

    private readonly struct PendingShieldEquip
    {
        public readonly int ReadyFrame;
        public readonly NpcShieldUser User;
        public PendingShieldEquip(int readyFrame, NpcShieldUser user) => (ReadyFrame, User) = (readyFrame, user);
    }

    private static readonly Dictionary<int, PendingShieldEquip> _pendingShieldEquip = new();
    private static readonly List<int> _readyShieldEquipIds = new();
    private static bool _creationPending, _loggedCreationFailure;
    private static int _nextCreationRetryFrame;

#if IL2CPP
    public ScaleRegistryHolder(IntPtr ptr) : base(ptr) { }
#endif

    public static void EnsureCreated()
    {
        if (Instance != null) return;

        // 三步之一/二：原生 ClassInjector 注册（无 SharedLib），再实例化
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(ScaleRegistryHolder)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(ScaleRegistryHolder));

        var go = new GameObject("KingdomEnhancedMod_ScaleRegistry");
        try
        {
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            Instance = go.AddComponent<ScaleRegistryHolder>();
            if (Instance == null) throw new InvalidOperationException("ScaleRegistryHolder was not created");
        }
        catch
        {
            UnityEngine.Object.Destroy(go);
            throw;
        }
    }

    public static void Register(Mover mover, float y)
    {
        GreekScaleScope.Register(mover, y); // Record first; driver failure cannot lose the request.
        if (mover == null || Instance != null) return;
        _creationPending = true;
        RetryPendingCreation();
    }

    internal static void RetryPendingCreation()
    {
        if (!_creationPending || Time.frameCount < _nextCreationRetryFrame) return;
        _nextCreationRetryFrame = Time.frameCount + 30;
        try
        {
            EnsureCreated();
            _creationPending = false;
            _loggedCreationFailure = false;
        }
        catch (Exception e)
        {
            if (_loggedCreationFailure) return;
            _loggedCreationFailure = true;
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                "[ScaleRegistry] Driver creation deferred; registered requests retained: " + e.GetType().Name);
        }
    }

    public static void Unregister(Mover mover) => GreekScaleScope.Unregister(mover);

    public static bool TryGet(Mover mover, out float y) => GreekScaleScope.TryGet(mover, out y);

    private void LateUpdate()
    {
#if !ANDROID && BIE
        using var _ = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ScaleLate);
#endif
        GreekScaleScope.MaintainRegisteredY();
#if PALACE_PAID_CAPTURE_DIAGNOSTICS && !ANDROID
        // Read-only diagnostic metadata after MaintainRegisteredY returns normally; no exception handler.
        PalaceAdultBodyMetrics.ObserveAfterRegisteredY();
#endif
    }

    public static void QueueShieldEquip(NpcShieldUser shieldUser)
    {
        if (shieldUser == null || shieldUser.gameObject == null) return;
        EnsureCreated();
        _pendingShieldEquip[shieldUser.gameObject.GetInstanceID()] = new PendingShieldEquip(Time.frameCount + 1, shieldUser);
    }

    private void Update()
    {
        if (_pendingShieldEquip.Count == 0) return;

        _readyShieldEquipIds.Clear();
        int frame = Time.frameCount;
        foreach (var item in _pendingShieldEquip)
            if (frame >= item.Value.ReadyFrame) _readyShieldEquipIds.Add(item.Key);
        if (_readyShieldEquipIds.Count == 0) return;

        try
        {
            for (int i = 0; i < _readyShieldEquipIds.Count; i++)
            {
                int instanceId = _readyShieldEquipIds[i];
                if (!_pendingShieldEquip.Remove(instanceId, out var entry)) continue;
                NpcShieldUser shieldUser = entry.User;
                if (shieldUser == null || shieldUser.gameObject == null
                    || shieldUser.gameObject.GetInstanceID() != instanceId) continue;

                if (!ModConfig.Enabled.Value || !shieldUser.isActiveAndEnabled
                    || !NetworkBigBoss.HasWorldAuth) continue;

                Worker worker = shieldUser.GetComponent<Worker>();
                if (worker != null)
                    Worker_OnEnable_Patch.TryEquipShieldAfterRegistration(worker);
            }
        }
        finally { _readyShieldEquipIds.Clear(); }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        _pendingShieldEquip.Clear();
        _readyShieldEquipIds.Clear();
    }
}

/// <summary>
/// 2.4.0 修复：NpcShieldUser.Awake 在希腊 Worker 裸加组件时抛 NRE
/// （GetComponent&lt;Damageable&gt;() 为 null → damageable.OnPreReceiveDamage 订阅 NRE
/// → Unity 回滚 AddComponent → EnsurePickupCapability 每次 OnEnable 死循环刷屏）。
/// 分流：无 Damageable（希腊裸加路径）→ 安全版 Awake（不订阅，仅 character+regenWait）；
/// 有 Damageable（北境 prefab 正常路径）→ 原版 Awake。
/// </summary>
[HarmonyPatch(typeof(NpcShieldUser))]
public static class NpcShieldUser_Awake_Patch
{
    [HarmonyPatch(nameof(NpcShieldUser.Awake))]
    [HarmonyPrefix]
    public static bool Awake_Prefix(NpcShieldUser __instance)
    {
        if (!ModConfig.Enabled.Value) return true;
        try
        {
            // 【SteamFixReviewer P1】真 prefab 路径（有 Damageable）放行原版 Awake——
            // 2.4.0 原版 Awake 的 OnPreReceiveDamage 订阅（盾牌减伤/破碎/再生）必须保留；
            // NRE 证据只在裸加路径（希腊拾取能力，GetComponent<Damageable>()==null）。
            if (__instance.GetComponent<Damageable>() != null) return true;

            // 裸加路径：安全版 Awake（跳过 damageable 订阅——无 Damageable 无从订阅）
            __instance.character = __instance.GetComponent<Character>();
            __instance.regenWait = new WaitForSeconds(1f);
            return false;  // 跳过原 Awake
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
            return true;
        }
    }
}


[HarmonyPatch(typeof(NpcShieldUser), nameof(NpcShieldUser.SetShieldEnabled))]
internal static class NpcShieldUser_SetShieldEnabled_Patch
{
    // SpawnNearP1 can restore a saved shield onto a worker with a pickup-only component.
    [HarmonyPrefix]
    private static bool Prefix(NpcShieldUser __instance)
        => !ModConfig.Enabled.Value || __instance == null || __instance.shield != null;
}

[HarmonyPatch(typeof(Character))]
public static class Worker_HammerPromotion_Toggle_Patch
{
    // 只有有效 Hammer 工具调用才参与交替；第一次北境，第二次希腊。
    // 映射只在本次 Promote(DroppableTool, ...) 的同步调用栈内替换，
    // Postfix/Finalizer 都会恢复，因此两次锤子之间的普通 Worker 生成不受污染。
    private static bool _nextPromotionUsesNorselands = true;
    private static int _holderInstanceId;
    private static int _prefabCacheHolderInstanceId;
    private static Character _greekWorkerPrefab;
    private static Character _norselandsWorkerPrefab;

    private sealed class PromotionState
    {
        public Holder Holder;
        public Character Original;
        public string TargetName;
        public bool Applied;
    }

    private static Character FindWorkerPrefab(Holder holder, string prefabName)
    {
        int holderInstanceId = holder.gameObject.GetInstanceID();
        if (_prefabCacheHolderInstanceId == holderInstanceId)
        {
            return prefabName == "Worker_norselands"
                ? _norselandsWorkerPrefab
                : _greekWorkerPrefab;
        }

        // Holder.InitializeTagCharacterPairs normally primes this cache before
        // any peasant can pick up a hammer.
        ResolveWorkerPrefabs(out Character greek, out Character norselands);
        PrimePrefabCache(holder, greek, norselands);
        return prefabName == "Worker_norselands" ? norselands : greek;
    }

    internal static void ResolveWorkerPrefabs(out Character greek, out Character norselands)
    {
        GameObject greekPrefab = Resources.Load<GameObject>("Prefabs/Characters/Worker");
        greek = greekPrefab != null ? greekPrefab.GetComponent<Character>() : null;
        if (greek != null && greek.gameObject.name != "Worker") greek = null;

        GameObject norsePrefab = Resources.Load<GameObject>("Prefabs/Characters/Norselands/Worker_norselands");
        norselands = norsePrefab != null ? norsePrefab.GetComponent<Character>() : null;
        if (norselands != null && norselands.gameObject.name != "Worker_norselands") norselands = null;

        if (greek != null && norselands != null) return;

        var allChars = Resources.LoadAll<Character>("Prefabs/Characters");
        for (int i = 0; allChars != null && i < allChars.Length; i++)
        {
            Character character = allChars[i];
            if (character == null || character.gameObject == null) continue;
            if (greek == null && character.gameObject.name == "Worker") greek = character;
            else if (norselands == null && character.gameObject.name == "Worker_norselands") norselands = character;

            if (greek != null && norselands != null) break;
        }
    }

    internal static void PrimePrefabCache(Holder holder, Character greek, Character norselands)
    {
        if (holder == null || holder.gameObject == null) return;
        _prefabCacheHolderInstanceId = holder.gameObject.GetInstanceID();
        _greekWorkerPrefab = greek;
        _norselandsWorkerPrefab = norselands;
    }

    [HarmonyPatch(nameof(Character.Promote), new[] { typeof(DroppableTool), typeof(IUnitController) })]
    [HarmonyPrefix]
    private static void Promote_Prefix(Character __instance, DroppableTool tool, out PromotionState __state)
    {
        __state = null;
        if (!ModConfig.Enabled.Value) return;
        if (!NetworkBigBoss.HasWorldAuth) return;
        // Peasant.HandleToolPickup 在调 Promote 前先把 pickedUp 设为 true；
        // 这些条件把任意直接调用/无效工具排除在交替序列之外。
        if (__instance == null
            || __instance.GetComponent<Peasant>() == null
            || tool == null
            || !tool.pickedUp
            || !tool.CompareTag("Hammer")
            || tool.gameObject == null
            || !tool.gameObject.activeInHierarchy) return;

        try
        {
            var holder = Managers.Inst != null ? Managers.Inst.holder : null;
            if (holder == null || holder.tagCharacterPairs == null) return;

            // 新 Holder 表示新的世界/读档运行时：从“第一次北境”重新开始。
            // 同一 Holder 下的分屏玩家共享一条成功转职序列。
            int holderInstanceId = holder.gameObject.GetInstanceID();
            if (_holderInstanceId != holderInstanceId)
            {
                _holderInstanceId = holderInstanceId;
                _nextPromotionUsesNorselands = true;
            }

            string prefabName = _nextPromotionUsesNorselands ? "Worker_norselands" : "Worker";
            Character target = FindWorkerPrefab(holder, prefabName);
            if (target == null)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[Roles] Alternate worker prefab not found: " + prefabName);
                return;
            }

            Character original = null;
            if (!holder.tagCharacterPairs.TryGetValue("Worker", out original) || original == null) return;

            __state = new PromotionState
            {
                Holder = holder,
                Original = original,
                TargetName = prefabName,
                Applied = true
            };
            holder.tagCharacterPairs["Worker"] = target;

        }
        catch (Exception e)
        {
            Restore(__state);
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }

    [HarmonyPatch(nameof(Character.Promote), new[] { typeof(DroppableTool), typeof(IUnitController) })]
    [HarmonyPostfix]
    private static void Promote_Postfix(Character __result, PromotionState __state)
    {
        if (__state == null || !__state.Applied) return;

        Restore(__state);
        if (__result == null || __result.gameObject == null) return;

        string resultName = __result.gameObject.name;
        if (resultName != __state.TargetName
            && !resultName.StartsWith(__state.TargetName + " P", StringComparison.Ordinal))
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                "[Roles] Alternate hammer promotion result mismatch: expected "
                + __state.TargetName + ", got " + resultName);
            return;
        }

        _nextPromotionUsesNorselands = !_nextPromotionUsesNorselands;
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
            "[Roles] Alternate hammer promotion -> " + __state.TargetName);
    }

    [HarmonyPatch(nameof(Character.Promote), new[] { typeof(DroppableTool), typeof(IUnitController) })]
    [HarmonyFinalizer]
    private static Exception Promote_Finalizer(Exception __exception, PromotionState __state)
    {
        Restore(__state);
        return __exception;
    }

    private static void Restore(PromotionState state)
    {
        if (state == null || !state.Applied) return;
        state.Applied = false;

        try
        {
            if (state.Holder != null && state.Holder.tagCharacterPairs != null)
                state.Holder.tagCharacterPairs["Worker"] = state.Original;
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }
}

[HarmonyPatch(typeof(Holder))]
public static class WorkerPrefabPoolWarmup_Patch
{
    [HarmonyPatch(nameof(Holder.InitializeTagCharacterPairs))]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    public static void Postfix(Holder __instance) => EnsureAlternateWorkerPools(__instance);

    internal static void EnsureAlternateWorkerPools(Holder holder)
    {
        if (!ModConfig.Enabled.Value || holder == null || holder.tagCharacterPairs == null) return;

        Character original = null;
        if (!holder.tagCharacterPairs.TryGetValue("Worker", out original) || original == null) return;

        try
        {
            Worker_HammerPromotion_Toggle_Patch.ResolveWorkerPrefabs(out Character greek, out Character norselands);
            if (greek != null)
            {
                holder.tagCharacterPairs["Worker"] = greek;
                PatchRoles_Castle.EnsurePoolForCharacter("Worker");
            }
            if (norselands != null)
            {
                holder.tagCharacterPairs["Worker"] = norselands;
                PatchRoles_Castle.EnsurePoolForCharacter("Worker");
            }

            Worker_HammerPromotion_Toggle_Patch.PrimePrefabCache(holder, greek, norselands);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
        finally
        {
            holder.tagCharacterPairs["Worker"] = original;
        }
    }
}

[HarmonyPatch(typeof(Worker))]
public static class Worker_OnEnable_Patch
{
    internal const float NorseFrontShieldLocalZ = -0.001f;

    [HarmonyPatch(nameof(Worker.OnEnable))]
    [HarmonyPostfix]
    public static void OnEnable_Postfix(Worker __instance)
    {
        try
        {
#if ANDROID
            if (ModConfig.RoleScaleEnabled.Value)
            {
                ApplyWorkerScale(__instance);
                ScaleRegistryHolder.Register(__instance.GetComponent<Mover>(),
                    IsNorselandsWorker(__instance) ? 1.2f : 1.075f);
            }
#else
            ApplyWorkerScale(__instance);
            ScaleRegistryHolder.Register(__instance.GetComponent<Mover>(),
                IsNorselandsWorker(__instance) ? 1.2f : 1.075f);
#endif
            if (!ModConfig.Enabled.Value) return;
            EnsureFrontShieldDepth(__instance);
            TryEquipShieldAfterRegistration(__instance);
            EnsurePickupCapability(__instance);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }



    private static void ApplyWorkerScale(Worker worker)
    {
        if (worker == null) return;
        float s = IsNorselandsWorker(worker) ? 1.175f : 1.075f;
        GreekScaleScope.ApplyY(worker.transform, s);
    }

    internal static void EnsureFrontShieldDepth(Worker worker)
    {
        if (!ModConfig.Enabled.Value || !IsNorselandsWorker(worker)) return;

        NpcShieldUser shieldUser = worker.GetComponent<NpcShieldUser>();
        if (shieldUser == null || shieldUser.shield == null) return;

        Transform shieldTransform = shieldUser.shield.transform;
        if (shieldTransform == null || !shieldTransform.IsChildOf(worker.transform)) return;

        Vector3 pos = shieldTransform.localPosition;
        if (pos.z < 0f) return;

        shieldTransform.localPosition = new Vector3(pos.x, pos.y, NorseFrontShieldLocalZ);
    }

    /// <summary>
    /// 北境工匠出生带盾。2.1.0 的 regenWait 未初始化 NRE 问题在 2.4.0 下用公开字段
    /// 直接回填（原反射 SetValue）。
    /// </summary>
    public static void TryEquipShieldAfterRegistration(Worker worker)
    {
        if (worker == null) return;
        try
        {
            // 交替转职后希腊形态不带盾（无 norselands 名）；北境形态（prefab 或名字含 norselands）带盾
            if (!IsNorselandsWorker(worker)) return;
            EnsureFrontShieldDepth(worker);

            NpcShieldUser shieldUser = worker.GetComponent<NpcShieldUser>();
            if (shieldUser == null || shieldUser.HasShield()) return;

            // shield 必须属于当前池实例。把 prefab 子对象引用直接赋给实例
            // 会操作 asset 而不是当前 Worker，因此缺引用时 fail closed。
            if (shieldUser.shield == null
                || shieldUser.shield.transform == null
                || !shieldUser.shield.transform.IsChildOf(worker.transform)) return;

            Damageable damageable = worker.GetComponent<Damageable>();
            Character character = worker.GetComponent<Character>();
            if (damageable == null || character == null) return;

            // Awake 可能在 HasWorldAuth 尚未就绪时提前退出。网络注册完成后
            // 重跑一次原版 Awake，恢复 character/damageable 与减伤事件订阅。
            if (shieldUser.character == null)
                shieldUser.character = character;

            if (shieldUser.damageable == null)
            {
                if (!NetworkBigBoss.HasWorldAuth || shieldUser.parentHeaderRef == null) return;
                shieldUser.enabled = true;
                shieldUser.Awake();
            }

            // SetShieldEnabled 末尾会 SendShieldEnabled；在 BeginRegisteringRPCs 之前调用
            // 会解引用空 parentHeaderRef。客户端等待主机同步，不本地装备。
            if (!NetworkBigBoss.HasWorldAuth
                || shieldUser.character == null
                || shieldUser.damageable == null
                || shieldUser.parentHeaderRef == null
                || shieldUser.shieldEnabledRpcIndex < 0) return;

            if (shieldUser.regenWait == null)
                shieldUser.regenWait = new WaitForSeconds(1f);

            shieldUser.SetShieldEnabled(true, 0);
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[Roles] Norselands worker equipped with shield");
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }

    private static bool IsNorselandsWorker(Worker worker)
    {
        // 名字判别：希腊 worker 被 EnsurePickupCapability 补组件后 GetComponent 会误判，
        // 避免给无 Damageable 的希腊 worker 装备盾牌 → SetShieldEnabled NRE。
        return worker != null
            && worker.GetComponent<NpcShieldUser>() != null
            && worker.gameObject.name.Contains("norselands");
    }

    /// <summary>
    /// 希腊原版 Worker prefab 无 NpcShieldUser → 无法拾取 BerserkerTool。OnEnable 补组件。
    /// 2.4.0：裸 AddComponent 触发 Awake 抛 NRE（由 NpcShieldUser_Awake_Patch 分流接管后
    /// 不再抛），组件正常挂上；GetComponent 幂等检查防重复添加。
    /// </summary>
    private static void EnsurePickupCapability(Worker worker)
    {
        if (worker == null) return;
        try
        {
            if (worker.GetComponent<NpcShieldUser>() != null) return;

            NpcShieldUser comp = worker.gameObject.AddComponent<NpcShieldUser>();
            worker.npcShieldUser = comp;
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[Roles] Added NpcShieldUser to Greek worker (pickup capability)");
        }
        catch (Exception e)
        {
            // Awake 异常回滚时组件未挂上——记录一次，不反复抛。
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }
}

[HarmonyPatch(typeof(NpcShieldUser))]
public static class NpcShieldUser_RPCRegistration_Patch
{
    [HarmonyPatch(nameof(NpcShieldUser.BeginRegisteringRPCs))]
    [HarmonyPostfix]
    public static void BeginRegisteringRPCs_Postfix(NpcShieldUser __instance, bool __result)
    {
        if (!ModConfig.Enabled.Value || !__result || __instance == null) return;

        try
        {
            if (__instance.GetComponent<Worker>() != null)
                ScaleRegistryHolder.QueueShieldEquip(__instance);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }
}

#if !BIE || ANDROID
[HarmonyPatch(typeof(Mover))]
public static class Mover_Update_Patch
{
    [HarmonyPatch(nameof(Mover.Update))]
    [HarmonyPostfix]
    public static void Mover_Update_Postfix(Mover __instance)
    {
        GreekScaleScope.Maintain(__instance);
    }
}
#endif

[HarmonyPatch(typeof(WarriorPeasant))]
public static class WarriorPeasant_OnEnable_Patch
{
    // 北境平民保留原站高 0.70：素材立姿 18px、PPU 32；希腊普通居民的 +5% 在 Peasant 入口处理。
    // → 0.70×32/18 ≈ 1.244444。转职 Promote（PatchRoles_Character）、WarriorPeasant.OnEnable、
    // Peasant_norselands.OnEnable 三个入口共用此常量，避免三份魔数各自漂移。
    internal const float NorseCivilianScaleY = 0.70f * 32f / 18f;
    internal const float EgyptWarriorPeasantScaleY = 1.10f;

    [HarmonyPatch(nameof(WarriorPeasant.OnEnable))]
    [HarmonyPostfix]
    public static void WarriorPeasant_OnEnable_Postfix(WarriorPeasant __instance)
    {
        try
        {
            if (GreekScaleScope.IsEgyptScaleBiome())
            {
                GreekScaleScope.ApplyYEgypt(__instance.transform, EgyptWarriorPeasantScaleY);
                GreekScaleScope.RegisterEgypt(__instance.GetComponent<Mover>(), EgyptWarriorPeasantScaleY);
                return;
            }
            GreekScaleScope.ApplyY(__instance.transform, NorseCivilianScaleY);
            ScaleRegistryHolder.Register(__instance.GetComponent<Mover>(), NorseCivilianScaleY);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }
}

[HarmonyPatch(typeof(Deer))]
public static class Deer_OnEnable_Patch
{
    [HarmonyPatch(nameof(Deer.OnEnable))]
    [HarmonyPostfix]
    public static void Deer_OnEnable_Postfix(Deer __instance)
    {
        try
        {
            GreekScaleScope.ApplyY(__instance.transform, 0.55f);
            ScaleRegistryHolder.Register(__instance.GetComponent<Mover>(), 0.55f);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }
}

[HarmonyPatch(typeof(Peasant))]
public static class Peasant_OnEnable_Patch
{
    [HarmonyPatch(nameof(Peasant.OnEnable))]
    [HarmonyPostfix]
    public static void Peasant_OnEnable_Postfix(Peasant __instance)
    {
        try
        {
            string name = __instance.gameObject.name;
            if (name.Contains("Peasant_norselands"))
            {
                if (GreekScaleScope.IsEgyptScaleBiome())
                {
                    float egyptY = WarriorPeasant_OnEnable_Patch.EgyptWarriorPeasantScaleY;
                    GreekScaleScope.ApplyYEgypt(__instance.transform, egyptY);
                    GreekScaleScope.RegisterEgypt(__instance.GetComponent<Mover>(), egyptY);
                    return;
                }
                float targetY = WarriorPeasant_OnEnable_Patch.NorseCivilianScaleY;
                GreekScaleScope.ApplyY(__instance.transform, targetY);
                ScaleRegistryHolder.Register(__instance.GetComponent<Mover>(), targetY);
            }
            else if (__instance.GetComponent<WarriorPeasant>() == null)
            {
                // Ordinary Peasant uses biome animation swaps. In the current Greek world,
                // raise its native Y by 5%; native ownership recovery prevents re-enable stacking.
                float targetY = GreekScaleScope.NativeScale(__instance.transform).y * 1.05f;
                GreekScaleScope.ApplyY(__instance.transform, targetY);
                ScaleRegistryHolder.Register(__instance.GetComponent<Mover>(), targetY);
            }
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }
}

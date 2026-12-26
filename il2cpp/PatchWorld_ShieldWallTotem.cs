using System;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// 北境盾墙图腾移植希腊（shieldwall-totem-028）与 PC 埃及（#383）。
///
/// 需求：在移植世界激活北境的盾墙玩法——城墙旗帜旁出现可交互图腾（1 币），
/// 付费后拉一支持盾武士队在墙外结阵并冲锋清怪（原生 Active Shield Wall）。
/// 兵源 = 北境随从（PatchRoles_NorseSquad 转化的带盾弓箭手）。
///
/// 侦查事实引用（任务书实锤 + interop Assembly-CSharp.dll 元数据复核）：
/// - PayableBorder.cs:86-96：Setup(Side) 内部级联
///   GetComponentInChildren&lt;PayableShieldWallActivator&gt;()?.Setup(side)——原生北境
///   把 totem 挂在 PayableBorder（城墙旗帜）子物体上；希腊 border_greece 预制体
///   无 totem 子物体 → 挂 PayableBorder.Setup postfix 补挂（本文件 B 节）。
/// - Kingdom.cs:1953-1975：TrySpawnShieldWall（private）硬门
///   BiomeIndex != 3 return null（仅北境）；方法体 = Instantiate(active/passive
///   ShieldWallPrefab, position, identity, world.gameLayer) → SetSide →
///   StartRecruiting → shieldWalls[side] = formation。绕法 = prefix：移植 biome
///   托管侧复刻方法体（去掉 biome 门）并 return false，其他 biome return true
///   放行原生（本文件 C 节）。这同时解锁三条原生路径：付费
///   （TrySpawnActiveShieldWall）、被动墙（CheckShouldSpawnShieldWall）、读档重建。
/// - Formation.cs:574：UpdateActiveShieldWall——集结到位 → DoInspire → RushStart
///   冲锋 → RushEnd 回墙解散，全程原生零接线。
/// - 网络注册常量：activator.Setup(side) 内部自动 RegisterObject(gameObject,
///   974/975, CRPCType.Dynamic)（原生常量）——直接调原生 Setup，不手工注册。
/// - 返修实锤（2026-08-30 实机日志）：LoadAll&lt;PayableShieldWallActivator&gt; 按
///   根组件类型找不到图腾（"totem prefab not resolved"）——图腾是
///   border_norselands（北境 PayableBorder 换皮变体）的子物体，非独立根
///   prefab。解析先加载北境旗帜 → 取其 GetComponentInChildren(true) 子组件
///   （见 ResolveTotemPrefab）；挂载时
///   Instantiate 该子物体的 gameObject（不克隆整个 border 再摘子物体）。
/// - 付费语义：付一次拉一队（非开关），墙存活期间 IsPayable 恒 false 不可再付，
///   墙自毁后恢复可付；价格/冷却/交互全部原生继承。
///
/// 与 NorseSquad 的联动：Archer 盾墙入队门 = _npcShieldUser != null &&
/// HasShield()（Archer.cs:748）——NorseSquad 转化的北境随从带 NpcShieldUser 且
/// 程序化装盾，合格兵源。原生 Knight.CanJoinFormation 对盾墙没有盾/风格门，
/// 会按高生命排序优先拉走普通骑士，而其普通无盾随从随后被 Archer 门拒绝，形成
/// “非北境骑士单独守家”。移植盾墙候选阶段只允许北境风格骑士、其持盾
/// 随从和持盾工匠。ActiveShieldWall 集结时团灭则结束编队并释放付款入口。
///
/// 已知风险（任务书 §9，验收观察项）：
/// - shieldWalls[side] 判活依赖 Unity fake-null 在 Il2CppInterop 下的行为待实测
///   （若 fake-null 失效表现为墙自毁后图腾仍不可付——不处理，观察）。
/// - 图腾/编队沿用北境美术。
/// - 联机语义待实测（图腾双端注册 974/975 / Formation 同步）；单机优先：
///   prefix/postfix 无 HasWorldAuth 门（Setup/Pay 原生自带权威端逻辑）。
/// </summary>
public static class PatchWorld_ShieldWallTotem
{
    // 名字匹配统一小写比较（资产名大小写惯例不作假设，日志仍打原始名）
    private const string BorderNameMatchLower = "border";
    private const string NorseNameMatchLower = "norselands";
    private const string ActiveFormationNamePart = "ActiveShieldWallFormation";
    private const string PassiveFormationNamePart = "PassiveShieldWallFormation";
    private const float PrefabRetryIntervalSeconds = 30f; // 资源查找兜底限频

    // ---- 惰性缓存（Resources 资产引用跨场景稳定，NorseSquad/FarmCats 先例）----
    private static PayableShieldWallActivator _totemPrefab;
    private static Formation _activeFormationPrefab;   // 仅 Kingdom 字段为 null 时的兜底
    private static Formation _passiveFormationPrefab;  // 仅 Kingdom 字段为 null 时的兜底

    // ---- 各自独立的资源重试窗口（互不阻塞：图腾解析失败不得静默吞掉一次付费）----
    private static float _nextTotemRetryAt;
    private static float _nextActiveFormationRetryAt;
    private static float _nextPassiveFormationRetryAt;

    // ---- 一次性日志（static 去重）----
    private static bool _loggedTotemLeft;
    private static bool _loggedTotemRight;
    private static bool _loggedTotemUnresolved;
    private static bool _loggedActiveFallback;
    private static bool _loggedPassiveFallback;
    private static bool _loggedNoFormationPrefab;
    private static void LogInfo(string message)
    {
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[ShieldWallTotem] " + message);
    }

    // ============================================================
    // B. PayableBorder.Setup postfix：移植世界补挂 totem（放置）
    // ============================================================

    /// <summary>
    /// 移植 biome 且该旗帜尚无 activator（幂等）→ 解析 totem prefab →
    /// Instantiate 为 border 子物体（worldPositionStays=false 继承 prefab 局部
    /// 坐标，与原生北境 border 预制体层级结构一致）→ activator.Setup(side)
    /// （原生网络注册 974/975 + payable 状态机）。
    /// </summary>
    internal static void HandleBorderSetup(PayableBorder border, Side side)
    {
        // 原生北境自带 totem，级联自处理；只有移植 biome 才补挂。
        BiomeHolder biomeHolder = BiomeHolder.Inst;
        if (biomeHolder == null) return;
        int biomeIndex = biomeHolder.BiomeIndex;
        if (!ShieldWallTotemPolicy.IsSupportedBiome(biomeIndex, BiomeHolder.GreeceBiomeIndex)) return;
        if (border == null || border.gameObject == null) return;

        // 幂等关键：已有 activator（本旗帜重复 Setup / 原生自带的情形）直接早退
        if (border.GetComponentInChildren<PayableShieldWallActivator>() != null) return;

        PayableShieldWallActivator totem = ResolveTotemPrefab();
        if (totem == null || totem.gameObject == null)
        {
            if (!_loggedTotemUnresolved)
            {
                _loggedTotemUnresolved = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                    "[ShieldWallTotem] totem prefab not resolved yet; will retry every "
                    + PrefabRetryIntervalSeconds + "s on next banner setup");
            }
            return;
        }

        // 原生层级复现：totem 为 PayableBorder 根的子物体（原生
        // GetComponentInChildren 级联语义依赖此结构）。totem 引用来自北境旗帜
        // prefab 的子物体（见 ResolveTotemPrefab）——直接 Instantiate 该子物体
        // 的 gameObject（Unity 允许克隆资产内子物体，克隆仅含该子树、组件与子
        // 引用完整；比"克隆整个 border 再摘子物体"少触发北境旗帜全套
        // Awake/OnEnable 副作用）。失败即销毁半成品（fail-closed，不留无
        // Setup 的死图腾）。
        GameObject totemGO = UnityEngine.Object.Instantiate(
            totem.gameObject, border.transform, false);
        // 防御性激活：图腾子物体若在北境旗帜 prefab 里被序列化为 inactive，
        // 克隆会保持 inactive → OnEnable 不跑 → WaitForIsPayable 协程不启动。
        // 正常资产应为 active（原生北境图腾依赖同一 OnEnable 路径工作），此行
        // 恒 no-op，纯保险。
        if (totemGO != null && !totemGO.activeSelf) totemGO.SetActive(true);
        PayableShieldWallActivator activator = totemGO != null
            ? totemGO.GetComponent<PayableShieldWallActivator>() : null;
        if (activator == null)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[ShieldWallTotem] totem clone missing PayableShieldWallActivator; destroyed");
            try { if (totemGO != null) UnityEngine.Object.Destroy(totemGO); } catch { }
            return;
        }

        // 原生 Setup：内部 RegisterObject(974/975, Dynamic) + 主机侧
        // UpdatePaystate 协程。时序与原生一致（OnEnable 先于 Setup，见类注释）。
        activator.Setup(side);

        bool logged = side == Side.Left ? _loggedTotemLeft : _loggedTotemRight;
        if (!logged)
        {
            if (side == Side.Left) _loggedTotemLeft = true; else _loggedTotemRight = true;
            LogInfo("totem attached to " + side + " border banner; biome=" + biomeIndex);
        }
    }

    // ============================================================
    // C. Kingdom.TrySpawnShieldWall prefix：biome 门绕过
    // ============================================================

    /// <summary>
    /// 移植 biome 在托管侧复刻原生方法体（Kingdom.cs:1953-1975 逐字，仅去掉
    /// biome 门）：Instantiate(prefab, position, identity, world.gameLayer) →
    /// SetSide → StartRecruiting → shieldWalls[side]=formation，return false。
    /// 其他 biome return true 放行原生（零影响）。prefab 双兜底：Kingdom 字段
    /// （activeShieldWallPrefab/passiveShieldWallPrefab，移植场景可能未序列化）
    /// → Resources 精确路径或窄目录；均未命中 → LogError 一次 + return true
    /// （放行原生 = 原生因 biome 门 return null，付费静默失败，降级可接受）。
    /// </summary>
    internal static bool HandleTrySpawnShieldWall(Kingdom kingdom, Vector3 position,
        Side side, Formation.FormationType type, ref Formation result)
    {
        // 只在移植 biome 改道；其他 biome（含原生北境）放行原生。
        if (BiomeHolder.Inst == null
            || !ShieldWallTotemPolicy.IsSupportedBiome(BiomeHolder.Inst.BiomeIndex, BiomeHolder.GreeceBiomeIndex)) return true;
        if (kingdom == null) return true;

        // ---- 原生方法体逐字复刻（去掉首项 biome 门）----
        // 原生：if (BiomeIndex != 3 || shieldWalls[side] != null || type == Bomb)
        //           return null;
        if (kingdom.shieldWalls[side] != null || type == Formation.FormationType.Bomb)
        {
            result = null;
            return false;
        }

        bool active = type == Formation.FormationType.ActiveShieldWall;
        Formation prefab = active
            ? kingdom.activeShieldWallPrefab : kingdom.passiveShieldWallPrefab;

        // ---- prefab 双兜底（任务书实锤 4：不改 Kingdom 字段，仅本次 Instantiate 用）----
        if (prefab == null || prefab.gameObject == null)
        {
            prefab = active ? ResolveFormationPrefab(true) : ResolveFormationPrefab(false);
        }
        if (prefab == null || prefab.gameObject == null)
        {
            if (!_loggedNoFormationPrefab)
            {
                _loggedNoFormationPrefab = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                    "[ShieldWallTotem] shield wall prefab unresolvable (Kingdom field + "
                    + "Resources fallback both null); falling through to native");
            }
            return true;
        }

        Managers managers = Managers.Inst;
        World world = managers != null ? managers.world : null;
        if (world == null || world.gameLayer == null)
        {
            // 环境未就绪：放行原生（原生 biome 门 return null），下次付费再试
            return true;
        }

        Formation formation = UnityEngine.Object.Instantiate<Formation>(
            prefab, position, Quaternion.identity, world.gameLayer);
        formation.SetSide(side);
        formation.StartRecruiting();
        kingdom.shieldWalls[side] = formation;
        result = formation;
        return false;
    }

    /// <summary>
    /// 移植盾墙只接受北境风格骑士。原生 Knight 对所有骑士都返回可加入，
    /// 但普通骑士的无盾随从随后会被 Archer.CanJoinFormation 拒绝；在候选入口
    /// 收紧骑士类型即可让原生 Formation 继续完整负责排序、招募和回收。
    /// </summary>
    internal static void FilterShieldWallKnight(
        Knight knight, Formation.FormationType type, ref bool result)
    {
        if (!result || ReferenceEquals(knight, null) || !IsTransplantedShieldWall(type)) return;
        if (!PatchRoles_KnightStyle.IsNorseStyleKnight(knight)) result = false;
    }

    // Expand the template before native recruitment allocates its unit array.
    internal static void ExpandShieldWallSlots(Formation formation)
    {
        if (formation == null) return;
        var type = formation.formationType;
        if (type != Formation.FormationType.ActiveShieldWall && type != Formation.FormationType.PassiveShieldWall)
            return;
        Side side = formation.side;
        if (side != Side.Left && side != Side.Right) return;
#if KTC_GAME_248 || KTC_GAME_250 || MONO
        var baseTypes = formation.originalUnitTypes ?? formation.unitTypes;
#else
        var baseTypes = formation.unitTypes;
#endif
        if (baseTypes == null || baseTypes.Length >= ShieldWallTotemPolicy.MaxShieldWallSlots) return;
        Kingdom kingdom = Managers.Inst?.kingdom;
        if (kingdom == null) return;
        float campfireX = kingdom.campfirePosition;
        float sign = (float)side;
        int eligible = 0;
        if (kingdom._knights != null)
        {
            foreach (var knight in kingdom._knights)
            {
                if (eligible >= ShieldWallTotemPolicy.MaxShieldWallSlots) break;
                if (knight != null && knight.gameObject != null && knight.gameObject.activeInHierarchy
                    && knight.CanJoinFormation(type, side))
                    eligible++;
            }
        }
        if (eligible < ShieldWallTotemPolicy.MaxShieldWallSlots && kingdom._archers != null)
        {
            foreach (var archer in kingdom._archers)
            {
                if (eligible >= ShieldWallTotemPolicy.MaxShieldWallSlots) break;
                if (archer == null || archer.gameObject == null || !archer.gameObject.activeInHierarchy
                    || !archer.CanJoinFormation(type, side)) continue;
                Knight knight = archer._knight;
                if (knight != null ? knight.side == side
                    : archer._guardSide == side || (archer._guardSide != Side.Left && archer._guardSide != Side.Right
                        && (archer.transform.position.x - campfireX) * sign >= 0f))
                    eligible++;
            }
        }
        if (eligible < ShieldWallTotemPolicy.MaxShieldWallSlots && kingdom._workers != null)
        {
            foreach (var worker in kingdom._workers)
            {
                if (eligible >= ShieldWallTotemPolicy.MaxShieldWallSlots) break;
                if (worker != null && worker.gameObject != null && worker.gameObject.activeInHierarchy
                    && worker.CanJoinFormation(type, side) && worker.npcShieldUser != null
                    && worker.npcShieldUser.HasShield() && (worker.transform.position.x - campfireX) * sign >= 0f)
                    eligible++;
            }
        }

        int targetSlots = ShieldWallTotemPolicy.ComputeShieldWallSlotCount(baseTypes.Length, eligible);
        if (targetSlots <= baseTypes.Length) return;
#if MONO
        var expanded = new Formation.UnitTypes[targetSlots];
#elif ANDROID
        var expanded = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Il2Cpp.Formation.UnitTypes>(targetSlots);
#else
        var expanded = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Formation.UnitTypes>(targetSlots);
#endif
        for (int i = 0; i < baseTypes.Length; i++) expanded[i] = baseTypes[i];
        for (int i = baseTypes.Length; i < targetSlots; i++) expanded[i] = Formation.UnitTypes.AnyShieldedUnit;
#if KTC_GAME_248 || KTC_GAME_250 || MONO
        formation.originalUnitTypes = expanded;
#else
        var oldUnits = formation.units;
#if ANDROID
        var expandedUnits = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2Cpp.Formation.IFormationUnit>(targetSlots);
#else
        var expandedUnits = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Formation.IFormationUnit>(targetSlots);
#endif
        if (oldUnits != null)
        {
            int copy = Math.Min(oldUnits.Length, targetSlots);
            for (int i = 0; i < copy; i++) expandedUnits[i] = oldUnits[i];
        }
        formation.unitTypes = expanded;
        formation.units = expandedUnits;
#endif
    }

    internal static bool IsTransplantedShieldWall(Formation.FormationType type)
    {
        if (type != Formation.FormationType.ActiveShieldWall
            && type != Formation.FormationType.PassiveShieldWall) return false;

#if IL2CPP
        int biomeIndex = Il2CppFastRead.BiomeIndex();
#else
        BiomeHolder biomeHolder = BiomeHolder.Inst;
        int biomeIndex = biomeHolder != null ? biomeHolder.BiomeIndex : -1;
#endif
        return ShieldWallTotemPolicy.IsSupportedBiome(biomeIndex, BiomeHolder.GreeceBiomeIndex);
    }

    // ============================================================
    // prefab 解析（精确路径 + 窄目录兜底，30s 限频）
    // ============================================================

    /// <summary>
    /// 解析北境 totem（2026-08-30 返修：图腾不是独立根 prefab）。
    /// 实机日志实锤 "[ShieldWallTotem] totem prefab not resolved yet"——
    /// LoadAll&lt;PayableShieldWallActivator&gt; 按根组件类型找不到图腾：图腾是
    /// border_norselands（北境 PayableBorder 换皮变体）的子物体，不是独立根
    /// 资产。改为从北境旗帜 prefab 取子组件：
    /// - 主路径：精确加载 Border_norselands，查找子物体上的 activator（含 inactive）。
    /// - 兜底：仅在北境建筑目录按原名称规则筛选 PayableBorder，再查找子物体。
    /// Instantiate 策略（最简可靠，见 HandleBorderSetup）：挂载时 Instantiate 该
    /// totem 子物体的 gameObject——不克隆整个 border prefab 再摘子物体（那会
    /// 触发北境旗帜全套 Awake/OnEnable 副作用再销毁，多风险零收益）。
    /// 缓存 static；未命中 30s 限频重试（NorseSquad 先例）。
    /// </summary>
    private static PayableShieldWallActivator ResolveTotemPrefab()
    {
        if (_totemPrefab != null) return _totemPrefab;
        if (Time.time < _nextTotemRetryAt) return null;
        _nextTotemRetryAt = Time.time + PrefabRetryIntervalSeconds;
        try
        {
            const string directory = "Prefabs/Buildings and Interactive/Norselands";
            GameObject prefab = Resources.Load<GameObject>(directory + "/Border_norselands");
            PayableShieldWallActivator direct =
                prefab != null ? prefab.GetComponentInChildren<PayableShieldWallActivator>(true) : null;
            if (direct != null && direct.gameObject != null)
            {
                _totemPrefab = direct;
                LogInfo("resolved totem prefab: border '" + prefab.name
                    + "' child '" + direct.gameObject.name + "'");
                return _totemPrefab;
            }

            var borders = Resources.LoadAll<PayableBorder>(directory);
            for (int i = 0; borders != null && i < borders.Length; i++)
            {
                PayableBorder candidate = borders[i];
                if (candidate == null || candidate.gameObject == null) continue;
                string borderName = candidate.gameObject.name;
                string lower = borderName.ToLowerInvariant();
                if (!lower.Contains(BorderNameMatchLower)
                    || !lower.Contains(NorseNameMatchLower)) continue;

                PayableShieldWallActivator activator =
                    candidate.GetComponentInChildren<PayableShieldWallActivator>(true);
                if (activator == null || activator.gameObject == null) continue; // 该候选无图腾，试下一个

                _totemPrefab = activator;
                LogInfo("resolved totem prefab: border '" + borderName
                    + "' child '" + activator.gameObject.name + "'");
                return _totemPrefab;
            }
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[ShieldWallTotem] totem prefab resolution failed: " + e);
        }
        return _totemPrefab;
    }

    /// <summary>
    /// 编队 prefab 兜底解析（任务书实锤 4）：希腊场景 Kingdom 的
    /// activeShieldWallPrefab/passiveShieldWallPrefab 可能为 null（场景序列化
    /// grep 不可验），null 时精确加载对应的 Formation prefab，未命中才扫 Objects 目录。
    /// 命中时一次性 LogWarning 提示走了兜底。
    /// </summary>
    private static Formation ResolveFormationPrefab(bool active)
    {
        if (active && _activeFormationPrefab != null) return _activeFormationPrefab;
        if (!active && _passiveFormationPrefab != null) return _passiveFormationPrefab;

        if (active && Time.time < _nextActiveFormationRetryAt) return null;
        if (!active && Time.time < _nextPassiveFormationRetryAt) return null;
        if (active) _nextActiveFormationRetryAt = Time.time + PrefabRetryIntervalSeconds;
        else _nextPassiveFormationRetryAt = Time.time + PrefabRetryIntervalSeconds;

        string namePart = active ? ActiveFormationNamePart : PassiveFormationNamePart;
        try
        {
            GameObject prefab = Resources.Load<GameObject>(active
                ? "Prefabs/Objects/ActiveShieldWallFormation"
                : "Prefabs/Objects/PassiveShieldWallFormation");
            Formation candidate = prefab != null ? prefab.GetComponent<Formation>() : null;
            if (candidate == null)
            {
                var all = Resources.LoadAll<Formation>("Prefabs/Objects");
                for (int i = 0; all != null && i < all.Length; i++)
                {
                    Formation item = all[i];
                    if (item == null || item.gameObject == null) continue;
                    if (!item.gameObject.name.Contains(namePart)) continue;
                    candidate = item;
                    break;
                }
            }
            if (candidate != null)
            {
                if (active) _activeFormationPrefab = candidate;
                else _passiveFormationPrefab = candidate;

                bool logged = active ? _loggedActiveFallback : _loggedPassiveFallback;
                if (!logged)
                {
                    if (active) _loggedActiveFallback = true;
                    else _loggedPassiveFallback = true;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                        "[ShieldWallTotem] kingdom." + (active ? "active" : "passive")
                        + "ShieldWallPrefab was null; resolved via "
                        + "Resources fallback: " + candidate.gameObject.name);
                }
            }
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[ShieldWallTotem] formation prefab resolution failed: " + e);
        }
        return active ? _activeFormationPrefab : _passiveFormationPrefab;
    }
}

/// <summary>
/// 放置宿主：PayableBorder.Setup(Side) postfix。原生级联
/// GetComponentInChildren&lt;PayableShieldWallActivator&gt;()?.Setup(side) 在旗帜无
/// totem 子物体时是 no-op——postfix 在移植 biome 补挂。Setup 为
/// public（nameof 可用）。逻辑与门控在 PatchWorld_ShieldWallTotem.HandleBorderSetup。
/// </summary>
[HarmonyPatch(typeof(PayableBorder), nameof(PayableBorder.Setup))]
public static class PayableBorder_Setup_ShieldWallTotem_Patch
{
    [HarmonyPostfix]
    private static void Postfix(PayableBorder __instance, Side side)
    {
        if (!ModConfig.Enabled.Value || __instance == null) return;
        try
        {
            PatchWorld_ShieldWallTotem.HandleBorderSetup(__instance, side);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[ShieldWallTotem/border-setup] " + e);
        }
    }
}

/// <summary>
/// biome 门绕过宿主：Kingdom.TrySpawnShieldWall prefix（原生 private，
/// 字符串名补丁——PatchWorld_Level.GenerateInternal 同款先例）。原生硬门
/// BiomeIndex != 3 return null；prefix 仅在移植 biome 托管侧复刻方法体并
/// return false，其他 biome return true 零影响。这同时解锁付费/被动墙/读档
/// 重建三条原生调用路径（都汇聚到本方法）。单机语义优先：无 HasWorldAuth 门
/// （原生 Setup/Pay 自带权威端逻辑）；联机待实测（类注释已知边界）。
/// </summary>
[HarmonyPatch(typeof(Kingdom), "TrySpawnShieldWall")]
public static class Kingdom_TrySpawnShieldWall_ShieldWallTotem_Patch
{
    [HarmonyPrefix]
    private static bool Prefix(Kingdom __instance, Vector3 position, Side side,
        Formation.FormationType type, ref Formation __result)
    {
        if (!ModConfig.Enabled.Value) return true;
        try
        {
            return PatchWorld_ShieldWallTotem.HandleTrySpawnShieldWall(
                __instance, position, side, type, ref __result);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[ShieldWallTotem/spawn] " + e);
            return true; // 异常放行原生（希腊下原生 biome 门 return null，降级不炸）
        }
    }
}

/// <summary>
/// 收紧移植盾墙的骑士候选：只改盾墙两种 FormationType，普通集结、冲锋、
/// 船队和原生北境完全不受影响。Postfix 只会把 true 收紧为 false。
/// </summary>
[HarmonyPatch(typeof(Knight), nameof(Knight.CanJoinFormation))]
public static class Knight_CanJoinFormation_ShieldWallTotem_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Knight __instance, Formation.FormationType formationType,
        ref bool __result)
    {
        if (ModConfig.Enabled?.Value != true) return;
        try
        {
            PatchWorld_ShieldWallTotem.FilterShieldWallKnight(
                __instance, formationType, ref __result);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[ShieldWallTotem/knight-filter] " + e);
        }
    }
}

[HarmonyPatch(typeof(Worker), nameof(Worker.CanJoinFormation), new[] { typeof(Formation.FormationType), typeof(Side) })]
public static class Worker_CanJoinFormation_ShieldWallTotem_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Worker __instance, Formation.FormationType __0, ref bool __result)
    {
        if (ModConfig.Enabled?.Value != true || !__result || __instance == null) return;
        try
        {
            if (!PatchWorld_ShieldWallTotem.IsTransplantedShieldWall(__0)) return;

            NpcShieldUser shieldUser = __instance.npcShieldUser;
            bool hasShield = shieldUser != null && shieldUser.HasShield();
            if (!ShieldWallTotemPolicy.AllowsTransplantedShieldWallWorker(true, true, hasShield))
                __result = false;
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[ShieldWallTotem/worker-filter] " + e);
        }
    }
}

[HarmonyPatch(typeof(Archer), nameof(Archer.CanJoinFormation), new[] { typeof(Formation.FormationType), typeof(Side) })]
public static class Archer_CanJoinFormation_ShieldWallTotem_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Archer __instance, Formation.FormationType __0, ref bool __result)
    {
        if (ModConfig.Enabled?.Value != true || !__result || __instance == null) return;
        try
        {
            if (!PatchWorld_ShieldWallTotem.IsTransplantedShieldWall(__0)) return;

            NpcShieldUser shieldUser = __instance._npcShieldUser;
            bool hasShield = shieldUser != null && shieldUser.HasShield();
            Knight knight = __instance._knight;
            bool belongsToNorse = knight != null && PatchRoles_KnightStyle.IsNorseStyleKnight(knight);
            if (!ShieldWallTotemPolicy.AllowsTransplantedShieldWallArcher(true, true, hasShield, belongsToNorse))
                __result = false;
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[ShieldWallTotem/archer-filter] " + e);
        }
    }
}

[HarmonyPatch(typeof(Formation), nameof(Formation.UnitsInFormation), new[] { typeof(float), typeof(bool) })]
public static class Formation_UnitsInFormation_ShieldWallTotem_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Formation __instance, bool __result)
    {
        if (ModConfig.Enabled?.Value != true || __result || __instance == null) return;
        try
        {
            if (__instance.gameObject == null
                || !ShieldWallTotemPolicy.ShouldAbortEmptyActiveShieldWall(
                    __instance.formationType == Formation.FormationType.ActiveShieldWall, __instance.HasUnits()))
                return;

            Managers managers = Managers.Inst;
            Kingdom kingdom = managers != null ? managers.kingdom : null;
            var shieldWalls = kingdom != null ? kingdom.shieldWalls : null;
            Side side = __instance.side;
            if (shieldWalls != null && (side == Side.Left || side == Side.Right) && shieldWalls[side] == __instance)
                shieldWalls[side] = null;

            ShieldWallTotemPolling.InvalidateAll();
            // Keep the result false so the rally coroutine yields until Unity destroys the formation.
            UnityEngine.Object.Destroy(__instance.gameObject);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                "[ShieldWallTotem/empty-abort] " + e);
        }
    }
}

[HarmonyPatch(typeof(Formation), nameof(Formation.StartRecruiting))]
public static class Formation_StartRecruiting_ShieldWallTotem_Patch
{
    [HarmonyPrefix]
    private static void Prefix(Formation __instance)
    {
        if (ModConfig.Enabled?.Value != true) return;
        try
        {
            PatchWorld_ShieldWallTotem.ExpandShieldWallSlots(__instance);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError("[ShieldWallTotem/expand] " + e);
        }
    }
}

internal static class ShieldWallTotemPolling
{
    private static readonly ShieldWallPollCache Cache = new();
    [ThreadStatic] private static int _canPayDepth;

    internal static void InvalidateAll() => Cache.Clear();

    private static float Now()
    {
#if IL2CPP
        return Il2CppFastRead.UnscaledTimeNow();
#else
        return Time.unscaledTime;
#endif
    }

    private static bool IsLive(UnityEngine.Object obj)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(obj);
#else
        return obj != null;
#endif
    }

    private static IntPtr CurrentWorld()
    {
        Managers managers = Managers.Inst;
        if (!IsLive(managers)) return IntPtr.Zero;
        World world = managers.world;
        return IsLive(world) ? world.Pointer : IntPtr.Zero;
    }

    [HarmonyPatch(typeof(PayableShieldWallActivator), "IsPayable")]
    private static class IsPayablePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(PayableShieldWallActivator __instance, ref bool __result)
        {
            if (ModConfig.Enabled?.Value != true || !IsLive(__instance) || _canPayDepth > 0)
                return true;
            if (!Cache.TryGet(__instance.Pointer, CurrentWorld(), Now(), out bool cached))
                return true;
            __result = cached;
            return false;
        }

        [HarmonyPostfix]
        private static void Postfix(PayableShieldWallActivator __instance, bool __result, bool __runOriginal)
        {
            // Cache hits also run postfixes. Only a real evaluation can renew the TTL.
            if (__runOriginal && ModConfig.Enabled?.Value == true && IsLive(__instance))
                Cache.Store(__instance.Pointer, CurrentWorld(), Now(), __result);
        }
    }

    [HarmonyPatch(typeof(PayableShieldWallActivator), nameof(PayableShieldWallActivator.CanPay))]
    private static class CanPayPatch
    {
        [HarmonyPrefix]
        private static void Prefix() => _canPayDepth++;

        [HarmonyFinalizer]
        private static void Finalizer()
        {
            if (_canPayDepth > 0)
                _canPayDepth--;
        }
    }

    [HarmonyPatch(typeof(PayableShieldWallActivator), nameof(PayableShieldWallActivator.Pay))]
    private static class PayPatch
    {
        [HarmonyPostfix]
        private static void Postfix(PayableShieldWallActivator __instance)
        {
            if (!ReferenceEquals(__instance, null))
                Cache.Invalidate(__instance.Pointer);
        }
    }

    [HarmonyPatch(typeof(PayableShieldWallActivator), "OnDisable")]
    private static class OnDisablePatch
    {
        [HarmonyPrefix]
        private static void Prefix(PayableShieldWallActivator __instance)
        {
            if (!ReferenceEquals(__instance, null))
                Cache.Invalidate(__instance.Pointer);
        }
    }
}

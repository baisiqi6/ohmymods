#if ANDROID
using System;
using UnityEngine;

#if MONO
using HermesRoutine = System.Object;
#elif ANDROID && IL2CPP
using HermesRoutine = Il2Cpp.HermesStaff._StartAbilityRoutine_d__17;
#else
using HermesRoutine = HermesStaff._StartAbilityRoutine_d__17;
#endif

namespace KingdomEnhancedMod;

/// <summary>Android call-boundary parameters; all other staff profiles stay native.</summary>
public static class PatchDivine_HermesStaff
{
    private const int EffectiveMaxConvertedTrolls = 32;

    internal sealed class Borrow
    {
        internal HermesStaff Staff;
        internal int Original;
        internal bool Written;

        internal void End()
        {
            if (!Written) return;
            Written = false;
            try
            {
                // Another writer owns a changed value; only return our still-applied loan.
                if (Staff._maximumConvertedTrolls == EffectiveMaxConvertedTrolls)
                    Staff._maximumConvertedTrolls = Original;
            }
            catch (Exception ex) { AndroidDivineParametersScope.LogError(ex); }
        }
    }

    internal static void RoutinePrefix(HermesRoutine __instance, out Borrow __state)
    {
        __state = null;
        // This pure configuration gate precedes every native or Unity access.
        if (!AndroidDivineParametersScope.IsEnabled()) return;
        try
        {
#if MONO
            if (__instance == null || MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") != 0) return;
#else
            if (__instance == null || __instance.__1__state != 0) return;
#endif
#if MONO
            var staff = MonoStateMachineHelper.GetField<HermesStaff>(__instance, "<>4__this");
#else
            var staff = __instance.__4__this;
#endif
            if (!AndroidDivineParametersScope.IsCurrentAuthority(staff)) return;
            int original = staff._maximumConvertedTrolls;
            if (original == EffectiveMaxConvertedTrolls) return;
            __state = new Borrow { Staff = staff, Original = original, Written = true };
            staff._maximumConvertedTrolls = EffectiveMaxConvertedTrolls;
        }
        catch (Exception ex) { AndroidDivineParametersScope.LogError(ex); }
    }

    internal static Exception Finalizer(Exception __exception, Borrow __state)
    {
        __state?.End();
        return __exception;
    }

    internal static bool FriendlyTroll_ShouldRevertToTroll_Prefix(FriendlyTroll __instance, ref bool __result)
    {
        if (!AndroidDivineParametersScope.IsEnabled()) return true;
        if (!AndroidDivineParametersScope.IsCurrentAuthority(__instance)) return true;
        __result = false;
        return false;
    }
}

/// <summary>Shared Android scope. Config unavailable means no native access.</summary>
internal static class AndroidDivineParametersScope
{
    internal static bool IsEnabled()
    {
        try
        {
            return ModConfig.Enabled != null && ModConfig.Enabled.Value
                && ModConfig.DivineParametersEnabled != null && ModConfig.DivineParametersEnabled.Value;
        }
        catch { return false; }
    }

    internal static bool IsCurrentAuthority(Component component)
    {
        try
        {
            return !NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth
                && OptionalQoLScope.IsActive && OptionalQoLScope.IsCurrent(component);
        }
        catch { return false; }
    }

    internal static void LogError(Exception ex)
    {
        // Boundary diagnostics cannot replace a native exception with a logging failure.
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogError(ex); }
        catch { }
    }
}
#else
using System;
using HarmonyLib;
#if IL2CPP
using Il2CppInterop.Runtime;
#endif
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// 神器权杖（HermesStaff）数值 patch：
///   1. 控制数量：Awake 后把 _maximumConvertedTrolls 写为 32（StartAbilityRoutine 以
///      Mathf.Min(命中数, _maximumConvertedTrolls) 硬截断，字段即有效上限）。
///   1b. 扫描范围：Awake postfix 把 _abilityRange 与 _trollScanner.range/rangeBehind
///      扩为序列化原始值的 2 倍，原始值按实例缓存，重复 Awake 幂等不叠加。
///   2. 控制永久：FriendlyTroll.ShouldRevertToTroll() prefix 强制返回 false 并跳过原方法
///      （revert 永不触发）；mod 关闭时返回 true 走原逻辑（可开关）。
///   3. 基础冷却 30 秒 → 30 秒 × 面板倍率（2026-08-24 由固定 11.25 改为倍率制，
///      StaffCooldownMultiplier 默认 0.375 → 11.25 秒，与旧常量行为一致；0.2 最短 = 1/5）；
///      关闭 mod 恢复原版 30 秒。
///
/// 2.4.0 签名验证（E:/QQ/.../BepInEx/interop/Assembly-CSharp.dll）：
///   - HermesStaff.Awake()                存在 ✓ public override void
///   - HermesStaff._maximumConvertedTrolls 存在 ✓ public int
///   - FriendlyTroll.ShouldRevertToTroll() 存在 ✓ public bool
///   结论：无漂移。_maximumConvertedTrolls 由 Mono 的私有字段（反射）变为 public 字段，可直接赋值。
///   ShouldRevertToTroll 为 public，nameof 可用（Mono 需 BindingFlags.NonPublic 反射）。
/// </summary>
[HarmonyPatch(typeof(HermesStaff))]
public static class PatchDivine_HermesStaff
{
    private const float OriginalCooldownSeconds = 30f;

    /// <summary>有效转化上限：StartAbilityRoutine 用 Mathf.Min(命中数, _maximumConvertedTrolls) 硬截断，
    /// 字段值即有效上限，直接写 32。</summary>
    private const int EffectiveMaxConvertedTrolls = 32;

    /// <summary>扫描范围倍率：_abilityRange 与 Scanner.range/rangeBehind 同为原生值 × 2。</summary>
    private const float AbilityRangeMultiplier = 2f;

    /// <summary>记录每个 staff 实例的序列化原始 _abilityRange（Awake 可能重复触发），
    /// 每次都从原始值重算 ×2，保证幂等，不会 4x/8x 叠加。实例销毁后由 GC 回收键值。</summary>
    private static readonly System.Collections.Generic.Dictionary<HermesStaff, float> OriginalAbilityRanges = new();

    private static void ApplyCooldownProfile(HermesStaff staff)
    {
        if (staff == null) return;
        // 倍率制（2026-08-24）：强化 CD = 原版 30s × StaffCooldownMultiplier（面板滑块，
        // 默认 0.375 → 11.25s，等价旧常量 EnhancedCooldownSeconds=11.25）；
        // mod 关闭时走原版 30s 分支保持不变。
        staff._itemCooldown = ModConfig.Enabled.Value
            ? OriginalCooldownSeconds * ModConfig.StaffCooldownMultiplier.Value
            : OriginalCooldownSeconds;
    }

    /// <summary>
    /// 倍率改动回调（ModConfig.Init 接线，InfiniteMoney 同款模式）：
    /// 对在场 HermesStaff 重跑 profile，运行中的权杖即时换算。事件低频，
    /// FindObjectsOfType 全量扫可接受。若 BepInEx 从文件监视线程触发 SettingChanged，
    /// Unity API 会抛异常 —— try/catch 兜住，主线程（面板滑块）路径不受影响；
    /// 且 Awake/CanActivate/TriggerItemAbility 三个读取点每次使用都会重算，
    /// 正确性本就不依赖本回调。
    /// </summary>
    internal static void OnStaffCooldownMultiplierChanged(object sender, EventArgs e)
    {
        try
        {
            var staffs = UnityEngine.Object.FindObjectsOfType<HermesStaff>();
            foreach (var staff in staffs)
            {
                ApplyCooldownProfile(staff);
            }
        }
        catch (Exception ex)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError($"[HermesStaff] staff cooldown reapply failed: {ex}");
        }
    }

    [HarmonyPatch(nameof(HermesStaff.Awake))]
    [HarmonyPostfix]
    public static void HermesStaff_Awake_Postfix(HermesStaff __instance)
    {
        try
        {
            ApplyCooldownProfile(__instance);
            if (!ModConfig.Enabled.Value) return;
            __instance._maximumConvertedTrolls = EffectiveMaxConvertedTrolls;

            // 幂等扩程：原生 Awake 已用原范围构造 _trollScanner，postfix 里同步把字段和
            // scanner 的 range/rangeBehind 一起扩到 原始值 × 2（Scanner 构造时两者同值）。
            // 重复 Awake 时原始 Awake 会用（已扩大的）_abilityRange 重建 scanner，这里再以
            // 保存的原始值重算，字段与 scanner 始终收敛到 原始 × 2，不会叠加。
            if (!OriginalAbilityRanges.TryGetValue(__instance, out float originalRange))
            {
                originalRange = __instance._abilityRange;
                OriginalAbilityRanges[__instance] = originalRange;
            }

            float doubledRange = originalRange * AbilityRangeMultiplier;
            __instance._abilityRange = doubledRange;
            Scanner trollScanner = __instance._trollScanner;
            if (trollScanner != null)
            {
                trollScanner.range = doubledRange;
                trollScanner.rangeBehind = doubledRange;
            }
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }

    [HarmonyPatch(nameof(HermesStaff.CanActivate))]
    [HarmonyPrefix]
    public static void HermesStaff_CanActivate_Prefix(HermesStaff __instance)
    {
        try
        {
#if IL2CPP
            // Check the wrapper without invoking Unity equality on an unverified native receiver.
            if (__instance is null) return;
            IntPtr pointer = __instance.Pointer;
            if (pointer == IntPtr.Zero) return;

            IntPtr expectedClass = Il2CppClassPointerStore<HermesStaff>.NativeClassPtr;
            if (expectedClass == IntPtr.Zero)
            {
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(HermesStaff).TypeHandle);
                expectedClass = Il2CppClassPointerStore<HermesStaff>.NativeClassPtr;
            }
            if (expectedClass == IntPtr.Zero) return;

            IntPtr actualClass = IL2CPP.il2cpp_object_get_class(pointer);
            if (actualClass == IntPtr.Zero || (actualClass != expectedClass
                && !IL2CPP.il2cpp_class_is_assignable_from(expectedClass, actualClass))) return;
#endif
            ApplyCooldownProfile(__instance);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }

    [HarmonyPatch(nameof(HermesStaff.TriggerItemAbility))]
    [HarmonyPrefix]
    public static void HermesStaff_TriggerItemAbility_Prefix(HermesStaff __instance)
    {
        try
        {
            ApplyCooldownProfile(__instance);
        }
        catch (Exception e)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(e);
        }
    }

    [HarmonyPatch(typeof(FriendlyTroll), nameof(FriendlyTroll.ShouldRevertToTroll))]
    [HarmonyPrefix]
    public static bool FriendlyTroll_ShouldRevertToTroll_Prefix(ref bool __result)
    {
        if (!ModConfig.Enabled.Value) return true; // 未启用：走原方法

        __result = false;                           // 永不 revert → 控制时间永久
        return false;                               // 跳过原方法
    }
}
#endif

using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>合资格火矢的原生命中表现。渲染预算独立于 PatchArcher_GreekImpact 的伤害事务。</summary>
internal static class PatchArcher_Impact
{
    internal const int MaxEffects = 16;
    internal const int MaxSpawnsPerSecond = 24;
    internal const int MaxSpawnsPerFrame = 4;

    private static readonly float[] SpawnTimes = new float[MaxSpawnsPerSecond];
    private static readonly HashSet<string> LoggedOnce = new();
    private static int SpawnHead, SpawnCount, FrameStamp = int.MinValue, FrameAttempts;

    private static IntPtr ContextWorld, ContextLayer;
    private static int ContextScene;
    private static bool ContextSet;

    /// <summary>前缀捕获（无分配、绝不抛异常；重复命中与越界世界在此就地短路）。</summary>
    internal struct HitCandidate
    {
        internal bool Valid;
        internal Vector3 Position;
        internal int GoLayer;
        internal int SortingLayerId;
        internal int SortingOrder;
        internal Archer Owner;
        internal IntPtr World, Layer;
        internal int Scene;
        internal IntPtr ArrowPtr;
        internal int ArrowGoId;
        internal bool HeroOrigin;      // 命中时由 PatchArcher_GreekImpact 只读来源查询给出（false=Greek、true=Hero）
    }

    internal static void LogOnce(string key, string message)
    {
        if (!LoggedOnce.Add(key)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[ArcherImpact] " + message); }
        catch { }
    }

    /// <summary>核对当前可信 world/layer/scene 并绑定到池；身份变化立即释放旧池。</summary>
    private static bool TryBindCurrentContext(bool observeFrame = false)
    {
#if BIE && IL2CPP && !ANDROID
        bool available = observeFrame
            ? FrameWorldContext.TryGetArcherContext(out IntPtr world, out IntPtr layer, out int scene)
            : ArcherOptionsScope.TryGetContext(out world, out layer, out scene);
        if (!available) return false;
#else
        if (!ArcherOptionsScope.TryGetContext(out IntPtr world, out IntPtr layer, out int scene)) return false;
#endif
        if (ContextSet && (world != ContextWorld || layer != ContextLayer || scene != ContextScene))
            ReleaseAll(); // scope 仍为 true 也照样释放：绝不让旧世界资源存活
        ContextWorld = world;
        ContextLayer = layer;
        ContextScene = scene;
        ContextSet = true;
        return true;
    }

    // ============================================================
    // 命中确认（Harmony Prefix/Postfix 调用的两个入口）
    // ============================================================

    internal static HitCandidate Capture(Arrow arrow, GameObject target, bool physicalHit)
    {
        HitCandidate candidate = default;
        try
        {
            // 先做便宜且与命中对象无关的关卡，再读取 arrow 属性。
            if (!ArcherOptionsScope.IsActive) return candidate;
            if (!ArcherOptionsScope.TryGetContext(out IntPtr world, out IntPtr layer, out int scene)) return candidate;
            if (arrow == null) return candidate;
            if (!ArcherOptionsScope.IsCurrent(arrow)) return candidate; // 旧世界/旧层残留箭矢
            if (arrow._hasHit) return candidate;                        // 原生随即早退，不可能产生接受命中
            // 只认「合资格箭」并带上其不可变来源：任何其它 actor/箭都不会因此拿到 FX（不做 OR 全局放行）。
            if (!PatchArcher_GreekImpact.TryGetEligibleOrigin(arrow, out bool heroOrigin)) return candidate;
            candidate.HeroOrigin = heroOrigin;

            GameObject ownerGo = arrow.archer;
            Archer owner = ownerGo != null ? ownerGo.GetComponent<Archer>() : null;
            if (owner == null || !owner.isActiveAndEnabled || !ArcherOptionsScope.IsCurrent(owner)) return candidate;

            SpriteRenderer sprite = arrow._spriteRenderer;
            if (sprite == null)
            {
                // 原生 Awake 用 Require.Component 保证存在；缺失即无可信层/排序，宁可不画。
                LogOnce("renderer-missing", "arrow sprite renderer unavailable; impact burst skipped for this hit");
                return candidate;
            }

            candidate.World = world;
            candidate.Layer = layer;
            candidate.Scene = scene;
            candidate.ArrowPtr = arrow.Pointer;
            candidate.ArrowGoId = arrow.gameObject.GetInstanceID();
            candidate.Position = arrow.transform.position;
            candidate.GoLayer = arrow.gameObject.layer;
            candidate.SortingLayerId = sprite.sortingLayerID;
            candidate.SortingOrder = sprite.sortingOrder;
            candidate.Owner = owner;
            candidate.Valid = true;
        }
        catch (Exception e)
        {
            candidate.Valid = false;
            LogOnce("capture:" + e.GetType().Name, "impact capture failed: " + e.Message);
        }
        return candidate;
    }

    /// <summary>原生确认命中后在快照位置播放火焰条带。</summary>
    internal static void OnNativeHit(Arrow arrow, HitCandidate candidate)
    {
        try
        {
            if (!candidate.Valid || arrow == null || !arrow._hasHit) return;
            if (!ArcherOptionsScope.IsActive || !PatchArcher_GreekImpact.IsOriginEnabledFor(candidate.HeroOrigin))
            {
                // 该来源已关（或没有世界）：只清该来源自己的特效，另一来源继续
                ReleaseOriginSlots(candidate.HeroOrigin ? 1 : 0);
                return;
            }
            if (!TryBindCurrentContext())
            {
                ReleaseAll(); // 无可信 world（断层/主菜单）：不保留旧池
                return;
            }
            // 命中与当前世界一致，且确实是同一个 arrow 实例（防失效 wrapper/池复用串位）。
            if (candidate.World != ContextWorld || candidate.Layer != ContextLayer || candidate.Scene != ContextScene) return;
            if (arrow.gameObject == null || arrow.Pointer != candidate.ArrowPtr
                || arrow.gameObject.GetInstanceID() != candidate.ArrowGoId) return;

            Archer owner = candidate.Owner;
            if (owner == null || owner.gameObject == null || !owner.isActiveAndEnabled
                || !ArcherOptionsScope.IsCurrent(owner)) return;

            float now = Time.time;
            int frame = Time.frameCount;
            if (frame != FrameStamp)
            {
                FrameStamp = frame;
                FrameAttempts = 0;
            }
            if (FrameAttempts >= MaxSpawnsPerFrame) return; // 压力下丢弃，绝不影响原生命中
            FrameAttempts++;                                // 失败尝试同样占本帧额度
            if (!AllowWindow(now)) return;
            if (PixelFxPlayer.ActiveCount(PixelFxChannel.ArcherImpact) >= MaxEffects) return;
            PixelFxHandle handle = PixelFxPlayer.Play(PixelFxKind.GreekFireBurst, PixelFxChannel.ArcherImpact,
                candidate.Position, false, candidate.SortingLayerId, AddOrder(candidate.SortingOrder, 1),
                candidate.GoLayer, subTag: candidate.HeroOrigin ? 1 : 0);
            if (handle.IsValid) RecordSpawn(now);
        }
        catch (Exception e)
        {
            LogOnce("hit:" + e.GetType().Name, "impact burst failed: " + e.Message);
        }
    }

    internal static void Tick()
    {
        try
        {
            if (!PatchArcher_GreekImpact.AnyOriginEnabled || !ArcherOptionsScope.IsActive)
            {
                ReleaseAll();
                return;
            }
            ReleaseOriginSlots(-1);
            if (!TryBindCurrentContext(observeFrame: true))
            {
                ReleaseAll();
                return;
            }
        }
        catch (Exception e)
        {
            ReleaseAll();
            LogOnce("tick:" + e.GetType().Name, "impact pool context check failed: " + e.Message);
            return;
        }

#if BIE && IL2CPP && !ANDROID
        float delta = FrameWorldContext.DeltaTime;
#elif IL2CPP && !ANDROID
        float delta = Il2CppFastRead.DeltaTime();
#else
        float delta = Time.deltaTime;
#endif
        PixelFxPlayer.TickChannel(PixelFxChannel.ArcherImpact, delta);
    }

    private static void ReleaseOriginSlots(int heroOrigin)
    {
        if (heroOrigin >= 0)
        {
            PixelFxPlayer.ClearChannel(PixelFxChannel.ArcherImpact, heroOrigin);
            return;
        }

        if (!PatchArcher_GreekImpact.IsOriginEnabledFor(false))
            PixelFxPlayer.ClearChannel(PixelFxChannel.ArcherImpact, 0);
        if (!PatchArcher_GreekImpact.IsOriginEnabledFor(true))
            PixelFxPlayer.ClearChannel(PixelFxChannel.ArcherImpact, 1);
    }

    private static void ReleaseAll()
    {
        PixelFxPlayer.ClearChannel(PixelFxChannel.ArcherImpact);
        ContextSet = false;
        SpawnHead = 0;
        SpawnCount = 0;
        FrameStamp = int.MinValue;
        FrameAttempts = 0;
    }

    private static bool AllowWindow(float now)
    {
        while (SpawnCount > 0)
        {
            if (now - SpawnTimes[SpawnHead] < 1f) break;
            SpawnHead = SpawnHead + 1 >= MaxSpawnsPerSecond ? 0 : SpawnHead + 1;
            SpawnCount--;
        }
        return SpawnCount < MaxSpawnsPerSecond;
    }

    private static void RecordSpawn(float now)
    {
        int tail = SpawnHead + SpawnCount;
        if (tail >= MaxSpawnsPerSecond) tail -= MaxSpawnsPerSecond;
        SpawnTimes[tail] = now;
        SpawnCount++;
    }

    private static int AddOrder(int order, int delta) => order > int.MaxValue - delta ? int.MaxValue : order + delta;
}

/// <summary>同一次原生命中的外观快照与伤害事务；异常只清理本次事务并保留原异常。</summary>
[HarmonyPatch(typeof(Arrow), "HitObject")]
public static class Arrow_HitObject_ArcherImpact_Patch
{
    internal struct HitState
    {
        internal PatchArcher_Impact.HitCandidate Visual;
        internal PatchArcher_GreekImpact.HitTicket Combat;
    }

    [HarmonyPrefix]
    private static void Prefix(Arrow __instance, GameObject target, bool physicalHit, out HitState __state)
    {
        __state = default;
        __state.Visual = PatchArcher_Impact.Capture(__instance, target, physicalHit);
        __state.Combat = PatchArcher_GreekImpact.BeginHit(__instance, target);
    }

    [HarmonyPostfix]
    private static void Postfix(Arrow __instance, HitState __state)
    {
        if (PatchArcher_GreekImpact.EndHit(__instance, __state.Combat))
            PatchArcher_Impact.OnNativeHit(__instance, __state.Visual);
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(Arrow __instance, HitState __state, Exception __exception)
    {
        PatchArcher_GreekImpact.AbortHit(__instance, __state.Combat);
        return __exception;
    }
}

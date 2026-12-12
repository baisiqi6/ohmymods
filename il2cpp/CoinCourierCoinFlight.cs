using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// 纯显示的金币飞行（国库→袋、袋→骑士）：固定条数池 + 当前世界金币动画，
/// 只做位置/帧表现，不生成 DroppableCurrency、不写 Wallet/银行/账本、不持有身份或任务。
/// 每次交接确认 Applied 后由运行时调用一次；同一次交接绝不会因此产生第二次账务。
///
/// 契约：
/// * 无自动 Update；位置/生命期全部由调用方 Tick(gameDelta) 推进（暂停传 0 即冻结）。
/// * 池满复用最旧一枚，条数上限 <see cref="CoinCourierTiming.CoinFlightCapacity"/>。
/// * Clear 用于世界卸载/功能关闭；失败路径一次性告警并静默，绝不抛给调用方。
/// </summary>
internal static class CoinCourierCoinFlight
{
    private sealed class Slot
    {
        internal GameObject Root;
        internal SpriteRenderer Renderer;
        internal Animator Animator;
        internal float Age;
        internal bool Active;
        internal Vector3 From;
        internal Vector3 To;
    }

    private static readonly List<Slot> Slots = new(CoinCourierTiming.CoinFlightCapacity);
    private static readonly HashSet<string> Warned = new();
    private static GameObject _root;

    internal static int ActiveCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < Slots.Count; i++)
            {
                if (Slots[i].Active) count++;
            }
            return count;
        }
    }

    /// <summary>从 from 飞到 to；排序跟随调用方给定的渲染层（默认 0/0）。</summary>
    internal static void Begin(Vector3 from, Vector3 to)
        => Begin(from, to, 0, 0);

    internal static void Begin(Vector3 from, Vector3 to, int sortingLayerID, int sortingOrder)
        => Begin(from, to, sortingLayerID, sortingOrder, null);

    internal static void Begin(Vector3 from, Vector3 to, int sortingLayerID, int sortingOrder, Material fallbackMaterial)
    {
        to.z = from.z;
        if (!NativeCoinFlightVisual.TrySampleArc(from, to, 0f, CoinCourierTiming.CoinFlightArc, out _)) return;
        Slot slot = null;
        try
        {
            slot = Acquire();
            if (slot == null) return;
            slot.From = from;
            slot.To = to;
            slot.Age = 0f;
            slot.Active = NativeCoinFlightVisual.BeginNode(slot.Root, slot.Renderer, slot.Animator,
                from, sortingLayerID, sortingOrder, fallbackMaterial);
        }
        catch (Exception e)
        {
            if (slot != null) Deactivate(slot);
            WarnOnce("begin failed: " + e.GetType().Name);
        }
    }

    /// <summary>由调用方每帧推进；非正/非有限值（暂停、卡帧）直接忽略，不改变任何状态。</summary>
    internal static void Tick(float gameDelta)
    {
        if (Slots.Count == 0) return;
        if (!float.IsFinite(gameDelta) || gameDelta <= 0f) return;
        for (int i = 0; i < Slots.Count; i++)
        {
            Slot slot = Slots[i];
            if (!slot.Active) continue;
            slot.Age += gameDelta;
            float progress = slot.Age / CoinCourierTiming.CoinFlightSeconds;
            if (!(progress < 1f) || slot.Root == null)
            {
                Deactivate(slot);
                continue;
            }
            Apply(slot, progress);
        }
    }

    /// <summary>销毁全部飞行金币（世界卸载/关闭功能）；之后可继续 Begin。</summary>
    internal static void Clear()
    {
        for (int i = 0; i < Slots.Count; i++)
        {
            Slot slot = Slots[i];
            Deactivate(slot);
            DestroyQuietly(slot.Root);
        }
        Slots.Clear();
        if (_root != null)
        {
            DestroyQuietly(_root);
            _root = null;
        }
        NativeCoinFlightVisual.ClearTemplateCache();
    }

    private static void Apply(Slot slot, float progress)
    {
        if (NativeCoinFlightVisual.TrySampleArc(slot.From, slot.To, progress, CoinCourierTiming.CoinFlightArc,
                out Vector3 position))
            NativeCoinFlightVisual.SetPosition(slot.Root.transform, position);
    }

    private static Slot Acquire()
    {
        for (int i = 0; i < Slots.Count; i++)
        {
            Slot slot = Slots[i];
            if (slot.Active && slot.Root != null) continue;
            Slots.RemoveAt(i);
            if (slot.Root == null) slot = CreateSlot();
            if (slot != null) Slots.Add(slot);
            return slot;
        }
        if (Slots.Count < CoinCourierTiming.CoinFlightCapacity)
        {
            Slot created = CreateSlot();
            if (created != null) Slots.Add(created);
            return created;
        }

        // Slots are in launch order, including multiple launches in the same frame.
        Slot oldest = Slots[0];
        Slots.RemoveAt(0);
        Slots.Add(oldest);
        return oldest;
    }

    private static Slot CreateSlot()
    {
        GameObject go = null;
        try
        {
            if (_root == null) _root = new GameObject("KEM_CoinCourierCoinFlight");
            go = new GameObject("KEM_CoinCourierCoin");
            go.SetActive(false);
            go.transform.SetParent(_root.transform, false);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            Animator animator = go.AddComponent<Animator>();
            if (renderer != null && animator != null)
                return new Slot { Root = go, Renderer = renderer, Animator = animator };
            DestroyQuietly(go);
            WarnOnce("visual component missing on a new coin");
        }
        catch (Exception e)
        {
            DestroyQuietly(go);
            WarnOnce("coin create failed: " + e.GetType().Name);
        }
        return null;
    }

    private static void Deactivate(Slot slot)
    {
        slot.Active = false;
        slot.Age = 0f;
        try { NativeCoinFlightVisual.DeactivateNode(slot.Root, slot.Renderer); }
        catch (Exception)
        {
            DestroyQuietly(slot.Root);
            slot.Root = null;
            slot.Renderer = null;
            slot.Animator = null;
        }
    }

    private static void DestroyQuietly(UnityEngine.Object target)
    {
        try { if (target != null) UnityEngine.Object.Destroy(target); }
        catch (Exception) { }
    }

    private static void WarnOnce(string reason)
    {
        if (!Warned.Add(reason)) return;
        try
        {
            KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[CoinCourierCoins] " + reason);
        }
        catch (Exception)
        {
            // 日志不可用时保持静默：表现层绝不因日志失败而中断。
        }
    }
}

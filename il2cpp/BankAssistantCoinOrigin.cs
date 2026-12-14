using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// 一枚金币当前 life 的 mod 本地来源（issue-89 八助手同君主单轮收币）。
///
/// 只保存证据本身，不做经济决策：
/// * <see cref="BankAssistantCoinOriginKind.KnownPlayer"/>：由七参 Droppable.Drop 的
///   实参 dropper（Wallet 所在 GO → Player）或 ReceivePolicyRPC 的完整 header
///   路径证明的具体君主对象；对象失效/换层由消费者降级，不猜最近玩家。
/// * <see cref="BankAssistantCoinOriginKind.UnknownPlayer"/>：原生已证 Player、具体
///   君主不可证的旧币/无 header 包；保留原 Player 收集资格但不冒充 owner。
/// * <see cref="BankAssistantCoinOriginKind.Farm"/>：Droppable.Drop 实参 dropper
///   属于 Farmland 的精确农田币标记。
///
/// 生命周期：仅以币对象实例（GameObject 引用 + InstanceID）为键；枚对象的
/// OnEnable/OnDisable/Drop2/Drop7 换代入口调用 <see cref="Clear"/> 递增 life 代数，
/// 消费者据此丢弃旧成熟观察，绝不把旧来源/旧观察带进复用后的新 life。
/// 打标不扣币、不认领、不产生经济账，也不改原生 reader 游标或 dropper 字段。
/// </summary>
internal enum BankAssistantCoinOriginKind : byte
{
    None = 0,
    UnknownPlayer = 1,
    KnownPlayer = 2,
    Farm = 3
}

internal readonly struct BankAssistantFarmKey : IEquatable<BankAssistantFarmKey>
{
    internal readonly int InstanceId;
    internal readonly IntPtr Pointer;
    internal static readonly BankAssistantFarmKey None = default;
    internal static readonly BankAssistantFarmKey UnknownFarm = new(int.MinValue, IntPtr.Zero);

    internal BankAssistantFarmKey(int instanceId, IntPtr pointer)
    {
        InstanceId = instanceId;
        Pointer = pointer;
    }

    internal bool IsValid => InstanceId != 0 || Pointer != IntPtr.Zero;

    internal static BankAssistantFarmKey FromGameObject(GameObject go)
    {
        try
        {
#if IL2CPP
            if (!Il2CppFastRead.IsLive(go)) return None;
#else
            if (go == null) return None;
#endif
            return new BankAssistantFarmKey(go.GetInstanceID(), go.Pointer);
        }
        catch (Exception) { return None; }
    }

    public bool Equals(BankAssistantFarmKey other)
        => InstanceId == other.InstanceId && Pointer == other.Pointer;

    public override bool Equals(object obj) => obj is BankAssistantFarmKey other && Equals(other);
    public override int GetHashCode() => unchecked((InstanceId * 397) ^ Pointer.GetHashCode());
    public static bool operator ==(BankAssistantFarmKey left, BankAssistantFarmKey right) => left.Equals(right);
    public static bool operator !=(BankAssistantFarmKey left, BankAssistantFarmKey right) => !left.Equals(right);
}

internal static class BankAssistantFarmLeasePolicy
{
    internal static BankAssistantFarmKey ResolveFarmKey(bool hasHouse, int houseInstanceId, IntPtr housePointer,
        bool hasFarmland, int farmlandInstanceId, IntPtr farmlandPointer)
    {
        var house = new BankAssistantFarmKey(houseInstanceId, housePointer);
        if (hasHouse && house.IsValid) return house;
        var farmland = new BankAssistantFarmKey(farmlandInstanceId, farmlandPointer);
        return hasFarmland && farmland.IsValid ? farmland : BankAssistantFarmKey.UnknownFarm;
    }

    internal static bool IsFarmOwnedByOther(BankAssistantFarmKey farmKey,
        ReadOnlySpan<BankAssistantCoinOriginKind> slotKinds, ReadOnlySpan<BankAssistantFarmKey> slotFarms, int selfSlot)
    {
        if (!farmKey.IsValid) return false;
        int slotCount = Math.Min(slotKinds.Length, slotFarms.Length);
        for (int i = 0; i < slotCount; i++)
        {
            if (i != selfSlot && slotKinds[i] == BankAssistantCoinOriginKind.Farm && slotFarms[i] == farmKey)
                return true;
        }
        return false;
    }

    internal static bool CanClaimFarmCoin(BankAssistantCoinOriginKind selfKind, BankAssistantFarmKey selfFarm,
        BankAssistantFarmKey coinFarm, bool ownedByOther, bool allowSwitch)
    {
        if (!coinFarm.IsValid) return false;
        if (selfKind == BankAssistantCoinOriginKind.None) return !ownedByOther;
        if (selfKind != BankAssistantCoinOriginKind.Farm) return false;
        if (!selfFarm.IsValid) return !ownedByOther;
        return allowSwitch ? coinFarm != selfFarm && !ownedByOther : coinFarm == selfFarm;
    }

    internal static void SelectDispatchFarms(ReadOnlySpan<BankAssistantFarmKey> candidateCoinFarms,
        ReadOnlySpan<BankAssistantCoinOriginKind> slotKinds, ReadOnlySpan<BankAssistantFarmKey> slotFarms,
        int freeSlots, List<BankAssistantFarmKey> output)
    {
        output.Clear();
        for (int i = 0; i < candidateCoinFarms.Length && output.Count < freeSlots; i++)
        {
            BankAssistantFarmKey farmKey = candidateCoinFarms[i];
            if (!farmKey.IsValid || output.Contains(farmKey) || IsFarmOwnedByOther(farmKey, slotKinds, slotFarms, -1))
                continue;
            output.Add(farmKey);
        }
    }
}

internal static class BankAssistantCoinOrigin
{
    private sealed class Entry
    {
        internal GameObject Coin;
        internal DroppableCurrency Currency;
        internal BankAssistantCoinOriginKind Kind;
        internal Player Player;
        internal BankAssistantFarmKey FarmKey;
        internal long Generation;
    }

    private static readonly Dictionary<int, Entry> Entries = new();
    private static long _nextGeneration;

    internal static void MarkKnownPlayer(DroppableCurrency coin, Player player)
    {
        if (coin == null || coin.gameObject == null
            || player == null || player.gameObject == null) return;
        try
        {
            Mark(coin, BankAssistantCoinOriginKind.KnownPlayer, player, newDrop: false);
        }
        catch (Exception) { }
    }

    /// <summary>真 Drop7 投掷事件（同 coin/同 Player/未经 OnEnable 也换代）。</summary>
    internal static void MarkDropKnownPlayer(DroppableCurrency coin, Player player)
    {
        if (coin == null || coin.gameObject == null
            || player == null || player.gameObject == null) return;
        try
        {
            Mark(coin, BankAssistantCoinOriginKind.KnownPlayer, player, newDrop: true);
        }
        catch (Exception) { }
    }

    /// <summary>真 Drop7 农田投掷事件。</summary>
    internal static void MarkDropFarm(DroppableCurrency coin)
        => MarkDropFarm(coin, BankAssistantFarmKey.UnknownFarm);

    internal static void MarkDropFarm(DroppableCurrency coin, GameObject farmOwner)
        => MarkDropFarm(coin, BankAssistantFarmKey.FromGameObject(farmOwner));

    internal static void MarkDropFarm(DroppableCurrency coin, BankAssistantFarmKey farmKey)
    {
        if (coin == null || coin.gameObject == null) return;
        try
        {
            if (!farmKey.IsValid) farmKey = BankAssistantFarmKey.UnknownFarm;
            Mark(coin, BankAssistantCoinOriginKind.Farm, null, newDrop: true, farmKey: farmKey);
        }
        catch (Exception) { }
    }

    /// <summary>
    /// 币离场/换 life/掉出旧身份：清来源并递增代数。墓碑即使原本无记录也会建立，
    /// 这样消费者能在同一 InstanceID + 同一 native pointer 复用后察觉新 life。
    /// </summary>
    internal static void Clear(DroppableCurrency coin)
    {
        if (coin == null || coin.gameObject == null) return;
        try
        {
            if (!GreekBankScope.IsActive)
            {
                // 非当前希腊世界：只删除已有自有记录，绝不新建墓碑——其他世界的币
                // 不进本协调器的表，也不会被扫描/清理。经济回执不在此处理。
                RemoveExisting(coin);
                return;
            }
            Entry entry = GetOrCreate(coin);
            if (entry == null) return;
            entry.Generation = ++_nextGeneration;
            entry.Kind = BankAssistantCoinOriginKind.None;
            entry.Player = null;
            entry.FarmKey = BankAssistantFarmKey.None;
            entry.Coin = coin.gameObject;
            entry.Currency = null;
        }
        catch (Exception) { }
    }

    private static void RemoveExisting(DroppableCurrency coin)
    {
        int id;
        try { id = coin.gameObject.GetInstanceID(); }
        catch (Exception) { return; }
        if (!Entries.TryGetValue(id, out Entry entry)) return;
        if (entry.Coin == null || entry.Coin.Pointer != coin.gameObject.Pointer) return;
        Entries.Remove(id);
    }

    /// <summary>
    /// policy 包只降级“曾经是具体君主”的记录：无 header / 短包 / 异常路径不能证明
    /// 来源，但也不能把 exactFarm 标记或原生 Player 资格一并抹掉。
    /// </summary>
    internal static void DemoteKnownToUnknown(DroppableCurrency coin)
    {
        if (coin == null || coin.gameObject == null) return;
        try
        {
            // 只降级已有 Known 记录：无记录时不建表（非 Greek 的 policy 包不产生墓碑）。
            Entry entry = Find(coin);
            if (entry == null || entry.Kind != BankAssistantCoinOriginKind.KnownPlayer) return;
            // 同一 life 的重新分类：不换代数（否则重复 policy 包会反复重置成熟时间）。
            entry.Kind = BankAssistantCoinOriginKind.UnknownPlayer;
            entry.Player = null;
            entry.FarmKey = BankAssistantFarmKey.None;
        }
        catch (Exception) { }
    }

    /// <summary>
    /// 该币当前 life 的来源与（KnownPlayer 时）实际君主对象。存储的 Player 引用
    /// 已销毁时返回 UnknownPlayer 并给出 null：具体身份不可证，资格边界不变。
    /// </summary>
    internal static BankAssistantCoinOriginKind KindOf(DroppableCurrency coin, out Player player)
        => KindOf(coin, out player, out _);

    internal static BankAssistantCoinOriginKind KindOf(DroppableCurrency coin, out Player player,
        out BankAssistantFarmKey farmKey)
    {
        player = null;
        farmKey = BankAssistantFarmKey.None;
        Entry entry = Find(coin);
        if (entry == null) return BankAssistantCoinOriginKind.None;
        if (entry.Kind == BankAssistantCoinOriginKind.KnownPlayer)
        {
            Player owner = entry.Player;
            if (owner == null || owner.gameObject == null) return BankAssistantCoinOriginKind.UnknownPlayer;
            player = owner;
            return BankAssistantCoinOriginKind.KnownPlayer;
        }
        farmKey = entry.FarmKey;
        return entry.Kind;
    }

    internal static bool TryGetFarmKey(DroppableCurrency coin, out BankAssistantFarmKey farmKey)
        => KindOf(coin, out _, out farmKey) == BankAssistantCoinOriginKind.Farm;

    internal static bool HasLiveCoinInFarm(BankAssistantFarmKey farmKey)
    {
        if (!farmKey.IsValid || Entries.Count == 0) return false;
        foreach (Entry entry in Entries.Values)
        {
            if (entry.Kind != BankAssistantCoinOriginKind.Farm || entry.FarmKey != farmKey) continue;
            DroppableCurrency coin = entry.Currency;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(coin) || Il2CppFastRead.ComponentGameObjectPtr(coin) == IntPtr.Zero
                || !Il2CppFastRead.BehaviourActiveAndEnabled(coin)) continue;
#else
            if (coin == null || coin.gameObject == null || !coin.isActiveAndEnabled) continue;
#endif
            if (coin.pickedUp || coin.IsFake() || coin.CurrencyType != CurrencyType.Coins) continue;

            try
            {
                if (!GreekBankScope.IsInCurrentLayer(coin)) continue;
#if IL2CPP
                float x = Il2CppFastRead.ComponentPosition(coin).x;
#else
                float x = coin.transform.position.x;
#endif
#if MONO
                if (float.IsFinite(x)) return true;
#else
                if (MainBankerFixedDomain.IsFinite(x)) return true;
#endif
            }
            catch (Exception) { }
        }
        return false;
    }

    /// <summary>当前 life 代数；无记录为 0。消费者用它检测同实例的新 life。</summary>
    internal static long GenerationOf(DroppableCurrency coin)
    {
        Entry entry = Find(coin);
        return entry != null ? entry.Generation : 0L;
    }

    /// <summary>无代递增的记账清理（币随扫描离场时调用）。</summary>
    internal static void RemoveSilently(int instanceId)
    {
        Entries.Remove(instanceId);
    }

    internal static void ClearAll()
    {
        Entries.Clear();
    }

    private static void Mark(DroppableCurrency coin, BankAssistantCoinOriginKind kind, Player player,
        bool newDrop, BankAssistantFarmKey farmKey = default)
    {
        Entry entry = GetOrCreate(coin);
        if (entry == null) return;
        if (newDrop || entry.Kind != kind || !SamePlayer(entry.Player, player) || entry.FarmKey != farmKey)
        {
            // 真投掷事件或来源变化才换代数；重复同来源 policy 包保持原代数，
            // 因此不会刷新已观察币的成熟时间。
            entry.Generation = ++_nextGeneration;
        }
        entry.Kind = kind;
        entry.Player = player;
        entry.FarmKey = kind == BankAssistantCoinOriginKind.Farm ? farmKey : BankAssistantFarmKey.None;
        entry.Coin = coin.gameObject;
        entry.Currency = coin;
    }

    private static Entry GetOrCreate(DroppableCurrency coin)
    {
        int id = coin.gameObject.GetInstanceID();
        if (!Entries.TryGetValue(id, out Entry entry))
        {
            entry = new Entry { Generation = ++_nextGeneration };
            Entries[id] = entry;
        }
        return entry;
    }

    private static Entry Find(DroppableCurrency coin)
    {
        if (coin == null || coin.gameObject == null) return null;
        int id;
        try { id = coin.gameObject.GetInstanceID(); }
        catch (Exception) { return null; }
        if (!Entries.TryGetValue(id, out Entry entry)) return null;
        // 实例 ID 复用但对象身份不同：不是本记录的 life。
        if (entry.Coin == null || entry.Coin.Pointer != coin.gameObject.Pointer) return null;
        return entry;
    }

    private static bool SamePlayer(Player left, Player right)
        => (left == null && right == null)
        || (left != null && right != null && left.gameObject != null && right.gameObject != null
            && left.Pointer == right.Pointer);
}

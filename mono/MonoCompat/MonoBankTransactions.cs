using System;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

internal enum TaxBankDepositOutcome { NotApplied = 0, Applied = 1, Indeterminate = 2 }

/// <summary>
/// 金币哥布林专用一币取款结果。三态语义：NotApplied=确定未扣（可结束/重选）、
/// Applied=已提交（之后的展示/落盘故障不改变经济结论，绝不重扣或回退成未扣）、
/// Indeterminate=无法确认（Before/After 为 -1 表示该值未知，调用方必须冻结钱包）。
/// 类型就放在本文件，离线测试工程只链接本文件即可，不额外耦合哥布林模块。
/// </summary>
internal enum CourierBankOutcome
{
    NotApplied = 0,
    Applied = 1,
    Indeterminate = 2,
}

internal enum CourierBankReason
{
    None = 0,
    ModDisabled,
    NoAuthority,
    Online,
    Paused,
    GateClosed,
    PrimeFailed,
    Empty,
    Unreadable,
    WriteUnknown,
    ReadbackUnknown,
    WriteFault,
    PresentationFailed,
}

internal readonly struct CourierBankDebit
{
    internal readonly CourierBankOutcome Outcome;
    internal readonly CourierBankReason Reason;
    internal readonly int Before;
    internal readonly int After;

    internal CourierBankDebit(CourierBankOutcome outcome, CourierBankReason reason, int before, int after)
    {
        Outcome = outcome;
        Reason = reason;
        Before = before;
        After = after;
    }
}

// The managed game's Banker owns the active island balance. A save with a
// shared-bank document requires the shared ledger's capture/prime lifecycle.
internal static class MonoBankTransactions
{
    private const string SharedBankKey = "MyMod_SharedBankNative_v1";
    private static Kingdom _domainKingdom;
    private static Transform _domainLayer;
    private static float _domainLeft, _domainRight;

    private static bool UsesIslandBalance()
        => GlobalSaveData._loaded?.prefs?.contents is { } prefs && !prefs.ContainsKey(SharedBankKey);

    private static bool CanUseGreekBank(Banker banker)
        => GreekBankScope.IsAuthorityBanker(banker) && UsesIslandBalance();

    // The game's payout coroutine computes its amount before yielding. Leave that
    // balance available until the payout finishes.
    private static bool CanDebit(Banker banker)
        => banker._fsm != null && banker._fsm.Current != Banker.State.Payout;

    internal static int DepositFromAssistant(Banker banker, int requestedCoins)
    {
        if (requestedCoins <= 0 || !CanUseGreekBank(banker)) return 0;
        int before = Math.Max(0, banker._stashedCoins);
        int accepted = Math.Min(requestedCoins, int.MaxValue - before);
        if (accepted == 0) return 0;
        banker._stashedCoins = before + accepted;
        Refresh(banker._stashedCoins, deposit: true);
        return accepted;
    }

    internal static TaxBankDepositOutcome TryDepositOneForTax(Banker banker)
        => DepositFromAssistant(banker, 1) == 1 ? TaxBankDepositOutcome.Applied : TaxBankDepositOutcome.NotApplied;

    internal static int DepositFromPlayerMailbox(Banker banker, int requestedCoins, out int updated,
        out bool indeterminate)
    {
        updated = 0;
        indeterminate = false;
        if (requestedCoins <= 0 || !CanUseGreekBank(banker)) return 0;
        int before = banker._stashedCoins;
        if (before < 0 || requestedCoins > int.MaxValue - before) return 0;
        updated = before + requestedCoins;
        banker._stashedCoins = updated;
        return requestedCoins;
    }

    internal static bool TryReversePlayerMailboxDeposit(Banker banker, int creditedBalance, int accepted)
    {
        if (accepted <= 0 || accepted > creditedBalance || !CanUseGreekBank(banker)
            || banker._stashedCoins != creditedBalance) return false;

        banker._stashedCoins = creditedBalance - accepted;
        return true;
    }

    internal static void ObservePlayerMailboxDeposit(Banker banker, int updated)
        => Refresh(updated, deposit: true);

    internal static bool TrySpendForAutoRestock(Banker banker, int amount)
    {
        if (Time.timeScale <= 0f || amount <= 0 || amount > 200 || !CanUseGreekBank(banker) || !CanDebit(banker)
            || Managers.Inst?.game?.state != Game.State.Playing
            || !BankAssistantCoordinator.IsCurrentRestockBanker(banker)
            || banker._stashedCoins < amount) return false;

        banker._stashedCoins -= amount;
        Refresh(banker._stashedCoins, deposit: false);
        return true;
    }

    internal static bool TryReadCourierStash(Banker banker, out int coins)
    {
        coins = 0;
        if (!CoinCourierBankScope.IsCurrentAuthorityBanker(banker)
            || GreekBankScope.Current() == GreekBankScope.Scope.Unknown || !UsesIslandBalance()) return false;
        coins = banker._stashedCoins;
        return true;
    }

    internal static CourierBankDebit TryWithdrawOneCoinForCourier(Banker banker)
    {
        if (Time.timeScale <= 0f) return Refuse(CourierBankReason.Paused);
        if (!NetworkBigBoss.HasWorldAuth) return Refuse(CourierBankReason.NoAuthority);
        if (NetworkBigBoss.IsOnline) return Refuse(CourierBankReason.Online);
        if (ModConfig.Enabled?.Value != true) return Refuse(CourierBankReason.ModDisabled);
        if (!CoinCourierBankScope.IsCurrentAuthorityBanker(banker)
            || GreekBankScope.Current() == GreekBankScope.Scope.Unknown) return Refuse(CourierBankReason.GateClosed);
        if (!UsesIslandBalance()) return Refuse(CourierBankReason.PrimeFailed);
        if (!CanDebit(banker)) return Refuse(CourierBankReason.GateClosed);

        int before = banker._stashedCoins;
        if (before <= 0) return new(CourierBankOutcome.NotApplied, CourierBankReason.Empty, before, before);
        int updated = before - 1;
        banker._stashedCoins = updated;
        var reason = Refresh(updated, deposit: false) ? CourierBankReason.None : CourierBankReason.PresentationFailed;
        return new(CourierBankOutcome.Applied, reason, before, updated);

        static CourierBankDebit Refuse(CourierBankReason reason)
            => new(CourierBankOutcome.NotApplied, reason, -1, -1);
    }

    private static bool Refresh(int updated, bool deposit)
    {
        try
        {
            var managers = Managers.Inst;
            managers?.kingdom?.castle?.SetStash(updated);
            var stats = managers?.stats;
            if (stats != null)
            {
                stats.SetStat(Stat.CoinsInBank, updated, false);
                if (deposit)
                {
                    stats.SetMax(Stat.BiggestStash, updated);
                    if (managers.director?.CurrentSeason == Season.Autumn)
                        stats.SetMax(Stat.BiggestWinterStash, updated);
                }
            }
            return true;
        }
        catch (Exception e)
        {
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[Economy] Bank balance committed, display refresh failed: " + e); }
            catch (Exception) { }
            return false;
        }
    }

    internal static bool TryGetMainBankerDomain(Kingdom kingdom, out float left, out float right)
    {
        left = _domainLeft;
        right = _domainRight;
        return kingdom != null && kingdom == _domainKingdom && _domainLayer != null
            && Managers.Inst?.world?.gameLayer == _domainLayer && UsesIslandBalance();
    }

    internal static bool IsInMainBankerDomain(float x, float left, float right)
        => x > left && x < right;

    [HarmonyPatch(typeof(Managers), nameof(Managers.OnLevelLoaded))]
    private static class BankDomainOnLevelLoaded
    {
        [HarmonyPostfix]
        private static void Postfix(Managers __instance)
        {
            _domainKingdom = null;
            _domainLayer = null;
            var kingdom = __instance.kingdom;
            var layer = __instance.world?.gameLayer;
            if (kingdom == null || layer == null || !float.IsFinite(kingdom.campfirePosition)) return;

            float campfire = kingdom.campfirePosition;
            float left = float.NegativeInfinity, right = float.PositiveInfinity;
            foreach (var wall in layer.GetComponentsInChildren<Wall>(true))
                if (!Consider(wall.transform.position.x)) return;
            foreach (var upgrade in layer.GetComponentsInChildren<PayableUpgrade>(true))
                if (upgrade.nextPrefab != null && upgrade.nextPrefab.GetComponent<Wall>() != null
                    && !Consider(upgrade.transform.position.x)) return;
            if (!float.IsFinite(left) || !float.IsFinite(right)) return;

            (_domainKingdom, _domainLayer, _domainLeft, _domainRight) = (kingdom, layer, left, right);

            bool Consider(float x)
            {
                if (!float.IsFinite(x)) return false;
                if (x < campfire) left = Math.Max(left, x);
                if (x > campfire) right = Math.Min(right, x);
                return true;
            }
        }
    }
}

#if ANDROID
using PayableShield = Il2Cpp.PayableShield;
using TowerKnight = Il2Cpp.TowerKnight;
#endif
using System;
using System.Collections.Generic;
#if !IL2CPP
using System.Reflection;
#endif
#if IL2CPP || MONO
using HarmonyLib;
#endif
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class HermitTowerRestock
{
    internal enum TowerKind { None = 0, BerserkerTower = 1, KnightTower = 2 }

    internal static TowerKind Classify(bool hasMediator, bool syncSelf, string shieldPrefabName, string shieldObjectName)
    {
        if (!hasMediator || syncSelf || string.IsNullOrEmpty(shieldPrefabName))
            return TowerKind.None;
        return string.Equals(shieldPrefabName, "ToolBerserkerLeader", StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(shieldObjectName) && shieldObjectName.StartsWith("BerzerkerTowerShop", StringComparison.Ordinal))
            ? TowerKind.BerserkerTower : TowerKind.KnightTower;
    }

    internal static bool IsDeficitStatus(PayableShield.Status status)
        => status == PayableShield.Status.Empty || status == PayableShield.Status.Broken;

    internal static bool IsConfirmedShippedStatus(PayableShield.Status status)
        => status == PayableShield.Status.Available || status == PayableShield.Status.Taken;

    private static TowerKind KindForRole(int role) => role switch
    {
        PatchEconomy_AutoRestock.RoleBerserkerTower => TowerKind.BerserkerTower,
        PatchEconomy_AutoRestock.RoleKnightTower => TowerKind.KnightTower,
        _ => TowerKind.None
    };

    private static readonly Dictionary<IntPtr, PayableShield> _trackedShields = new();
    private static (IntPtr World, IntPtr Layer, int Scene, IntPtr Kingdom) _context;
    private static Transform _layer;
    private static bool _seeded, _membersChanged;
    private static (int Total, int Taken, int Available, int Open) _berserker, _knight;

#if MONO
    private static readonly FieldInfo ShieldList = AccessTools.Field(typeof(Kingdom), "_payableShields");
#elif !IL2CPP
    private static readonly FieldInfo ShieldList = typeof(Kingdom).GetField("_payableShields",
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
#endif

    internal static bool IsReady { get; private set; }
    internal static long Version { get; private set; }

    private static (int Total, int Taken, int Available, int Open) Counts(int role)
        => !IsReady ? default : KindForRole(role) switch
        {
            TowerKind.BerserkerTower => _berserker,
            TowerKind.KnightTower => _knight,
            _ => default
        };

    internal static int TotalCount(int role) => Counts(role).Total;
    internal static int TakenCount(int role) => Counts(role).Taken;
    internal static int AvailableCount(int role) => Counts(role).Available;
    internal static int OpenCount(int role) => Counts(role).Open;

    internal static void Reset()
    {
        if (IsReady) Version++;
        IsReady = _seeded = _membersChanged = false;
        _context = default;
        _layer = null;
        _trackedShields.Clear();
        _berserker = _knight = default;
    }

    internal static void HookAddShield(Kingdom kingdom, PayableShield shield)
    {
        // OnEnable registers before TowerKnight attaches its mediator, including on save load.
        if (kingdom != null && kingdom.Pointer == _context.Kingdom && shield != null)
            _membersChanged |= _trackedShields.TryAdd(shield.Pointer, shield);
    }

    internal static void HookRemoveShield(Kingdom kingdom, PayableShield shield)
    {
        if (!ReferenceEquals(kingdom, null) && kingdom.Pointer == _context.Kingdom && !ReferenceEquals(shield, null))
            _membersChanged |= _trackedShields.Remove(shield.Pointer);
    }

    // Called on the tax cadence or explicitly before/after a commit. A forced read
    // uses the same registry and never reseeds a context that has already loaded.
    internal static bool Refresh(Managers managers, bool force)
    {
        try
        {
            var world = managers?.world;
            var kingdom = managers?.kingdom;
            var layer = world?.gameLayer;
            if (world == null || kingdom == null || layer == null)
            {
                Reset();
                return false;
            }
            var context = (world.Pointer, layer.Pointer, layer.gameObject.scene.handle, kingdom.Pointer);
            if (context != _context)
            {
                Reset();
                _context = context;
                _layer = layer;
            }
            if (!_seeded)
            {
#if IL2CPP
                var shields = kingdom._payableShields;
#else
                var shields = ShieldList?.GetValue(kingdom) as List<PayableShield>;
#endif
                if (shields == null) return false;
                for (int i = 0, count = shields.Count; i < count; i++)
                    HookAddShield(kingdom, shields[i]);
                _seeded = true;
            }

            (int Total, int Taken, int Available, int Open) berserker = default, knight = default;
            foreach (var shield in _trackedShields.Values)
            {
                TowerKind kind = LiveKind(shield);
                if (kind == TowerKind.None) continue;
                ref var counts = ref (kind == TowerKind.BerserkerTower ? ref berserker : ref knight);
                var status = shield.status;
                counts.Total++;
                if (status == PayableShield.Status.Taken) counts.Taken++;
                else if (status == PayableShield.Status.Available) counts.Available++;
                else if (IsDeficitStatus(status)) counts.Open++;
            }
            if (!IsReady || _membersChanged || _berserker != berserker || _knight != knight) Version++;
            _berserker = berserker;
            _knight = knight;
            _membersChanged = false;
            IsReady = true;
            return true;
        }
        catch (Exception)
        {
            InvalidateSnapshot();
            return false;
        }
    }

    private static void InvalidateSnapshot()
    {
        if (IsReady) Version++;
        IsReady = false;
    }

    private static bool InLayer(Component component)
    {
        var go = component.gameObject;
        return _layer != null && go != null && go.activeInHierarchy
            && go.scene.handle == _context.Scene && go.transform.IsChildOf(_layer);
    }

    private static TowerKind LiveKind(PayableShield shield)
    {
        if (shield == null || !shield.enabled || !InLayer(shield)) return TowerKind.None;
        TowerKnight mediator = shield.syncMediator;
        var prefab = shield.shieldPrefab;
        return Classify(mediator != null && mediator.enabled && InLayer(mediator), shield.syncSelf,
            prefab != null ? prefab.gameObject.name : null, shield.gameObject.name);
    }

    internal static void GetPayables(int role, List<Payable> output)
    {
        output.Clear();
        TowerKind expected = KindForRole(role);
        if (!IsReady || expected == TowerKind.None) return;
        try
        {
            foreach (var shield in _trackedShields.Values)
                if (MatchesRole(shield, expected)) output.Add(shield);
        }
        catch (Exception)
        {
            InvalidateSnapshot();
            output.Clear();
        }
    }

    private static bool MatchesRole(PayableShield shield, TowerKind expected) => LiveKind(shield) == expected;

    private static PayableShield AsShield(Payable target)
    {
#if IL2CPP
        return target == null ? null : target.TryCast<PayableShield>();
#else
        return target as PayableShield;
#endif
    }

    internal static bool CanPurchase(Payable target, int expectedRole, out string reason)
    {
        reason = "隐士塔未就绪";
        try
        {
            var shield = AsShield(target);
            TowerKind expected = KindForRole(expectedRole);
            if (!IsReady || expected == TowerKind.None || !MatchesRole(shield, expected)
                || !_trackedShields.ContainsKey(shield.Pointer)) return false;
            if (shield.castleConstructing) { reason = "店铺建造中"; return false; }
            if (!IsDeficitStatus(shield.status)) { reason = "隐士塔已就绪"; return false; }
            reason = "对象池未就绪";
            if (shield.shieldPosition == null || Pool.GetPoolFromPrefabAsset(shield.shieldPrefab.gameObject) == null)
                return false;
            reason = null;
            return true;
        }
        catch (Exception) { return false; }
    }

    internal static bool ConfirmShipped(Payable target, out string error)
    {
        error = "隐士塔出货未确认";
        try
        {
            var shield = AsShield(target);
            if (shield == null || !IsConfirmedShippedStatus(shield.status)) return false;
            error = null;
            return true;
        }
        catch (Exception) { return false; }
    }
}

#if IL2CPP || MONO
internal static class HermitTowerRestockHooks
{
    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.AddPayableShield), new[] { typeof(PayableShield) })]
    internal static class Kingdom_AddPayableShield
    {
        [HarmonyPostfix]
        private static void Postfix(Kingdom __instance, PayableShield __0) => HermitTowerRestock.HookAddShield(__instance, __0);
    }

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.RemovePayableShield), new[] { typeof(PayableShield) })]
    internal static class Kingdom_RemovePayableShield
    {
        [HarmonyPrefix]
        private static void Prefix(Kingdom __instance, PayableShield __0) => HermitTowerRestock.HookRemoveShield(__instance, __0);
    }
}
#endif

#if KTC_GAME_248 || KTC_GAME_250
#if ANDROID
using Il2CppCoatsink.Common;
#else
using Coatsink.Common;
#endif
using HarmonyLib;
using UnityEngine;
using Policy = KingdomEnhancedMod.EgyptBannerBoostPolicy;
#if MONO
using BuffList = System.Collections.Generic.List<BuffData>;
#elif ANDROID
using BuffList = Il2CppSystem.Collections.Generic.List<Il2Cpp.BuffData>;
using UnitArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Il2Cpp.Formation.UnitTypes>;
using UnitSlotArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2Cpp.Formation.IFormationUnit>;
#else
using BuffList = Il2CppSystem.Collections.Generic.List<BuffData>;
using UnitArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Formation.UnitTypes>;
using UnitSlotArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Formation.IFormationUnit>;
#endif

namespace KingdomEnhancedMod;

internal static class PatchWorld_EgyptBannerBoost
{
    private static BuffData _moveSpeed125, _extraHp3;

    private static bool IsEgyptEnabled
        => ModConfig.Enabled?.Value == true
            && CampaignSaveData.current?.BiomeIndex == WorldConfigProfiles.EgyptBiomeIndex;

    internal static bool IsBoostEnabled
        => IsEgyptEnabled && ModConfig.EgyptBannerBoostEnabled?.Value == true;

    private static bool MapForeignItems => IsEgyptEnabled && CrossWorldArtefactsRuntime.Enabled
        && ChallengeData.Current == null;

    [HarmonyPatch(typeof(Formation), nameof(Formation.GetItemType))]
    internal static class FormationItemTypePatch
    {
        private static void Postfix(ref ItemOfPower.ItemType __result)
        {
            if (MapForeignItems) __result = (ItemOfPower.ItemType)Policy.MapItem((int)__result, true);
        }
    }

    private static BuffData FindBuff(int id)
        => BuffDataStorage.buffStorage != null
            && BuffDataStorage.buffStorage.TryGetValue(id, out BuffData buff) && buff != null ? buff : null;

    private static void EnsureRuntimeBuffs()
    {
        if (!BuffDataStorage.initialized)
            BuffDataStorage.Init();
        RegisterRuntimeBuffs();
    }

    private static void RegisterRuntimeBuffs()
    {
        var storage = BuffDataStorage.buffStorage;
        if (storage == null) return;
        if (FindBuff(Policy.CustomMoveSpeed125BuffId) == null)
        {
            if (_moveSpeed125 == null)
            {
                _moveSpeed125 = CreateBuff(Policy.CustomMoveSpeed125BuffId, BuffType.MovementSpeed,
                    Policy.NativeMoveSpeed150BuffId, new Color(0.75f, 0.74f, 0f, 0.16f));
                _moveSpeed125.SpeedModifer = Policy.ExpansionMoveSpeedMultiplier;
            }
            storage[Policy.CustomMoveSpeed125BuffId] = _moveSpeed125;
        }
        if (FindBuff(Policy.CustomHpIncrease3BuffId) == null)
        {
            if (_extraHp3 == null)
            {
                _extraHp3 = CreateBuff(Policy.CustomHpIncrease3BuffId, BuffType.HpIncrease,
                    Policy.NativeExtraHpBuffId, new Color(0.29f, 0.68f, 0f, 0.12f));
                _extraHp3.HpIncrease = Policy.HeavyArmorHpIncrease;
            }
            storage[Policy.CustomHpIncrease3BuffId] = _extraHp3;
        }
    }

    private static BuffData CreateBuff(int id, BuffType type, int overlaySourceId, Color fallbackColor)
    {
        var buff = ScriptableObject.CreateInstance<BuffData>();
        buff.hideFlags = HideFlags.HideAndDontSave;
        buff.ID = id;
        buff.BuffType = type;
        buff.EffectDuration = 1e9f;
        var source = FindBuff(overlaySourceId);
        buff.OverlayColor = source != null ? source.OverlayColor : fallbackColor;
        return buff;
    }

    private static int GetBuffId(EgyptBuffKind buff)
        => buff switch
        {
            EgyptBuffKind.AttackCooldownReduction => Policy.NativeAttackSpeedBuffId,
            EgyptBuffKind.MovementSpeed125 => Policy.CustomMoveSpeed125BuffId,
            EgyptBuffKind.MovementSpeed150 => Policy.NativeMoveSpeed150BuffId,
            EgyptBuffKind.WorkersWorkFaster => Policy.NativeWorkSpeedBuffId,
            EgyptBuffKind.HpIncrease3 => Policy.CustomHpIncrease3BuffId,
            _ => -1
        };

    private static void PopulateBuffs(BuffList target, int steedType)
    {
        EnsureRuntimeBuffs();
        target.Clear();
        foreach (var kind in Policy.GetBuffs(steedType))
        {
            var buff = FindBuff(GetBuffId(kind));
            if (buff != null) target.Add(buff);
        }
    }

    internal static void ClearForDeinitialize()
    {
        ReleaseBuff(ref _moveSpeed125);
        ReleaseBuff(ref _extraHp3);
    }

    private static void ReleaseBuff(ref BuffData buff)
    {
        if (buff != null)
        {
            if (FindBuff(buff.ID) == buff) BuffDataStorage.buffStorage.Remove(buff.ID);
            Object.Destroy(buff);
        }
        buff = null;
    }

#if MONO
    private static Formation.UnitTypes[] AllocateUnits(int count) => new Formation.UnitTypes[count];
    private static Formation.IFormationUnit[] AllocateUnitSlots(int count) => new Formation.IFormationUnit[count];
#else
    private static UnitArray AllocateUnits(int count) => new UnitArray(count);
    private static UnitSlotArray AllocateUnitSlots(int count) => new UnitSlotArray(count);
#endif

    [HarmonyPatch(typeof(BuffDataStorage), nameof(BuffDataStorage.Init))]
    internal static class BuffDataStorageInitPatch
    {
        private static void Postfix() => RegisterRuntimeBuffs();
    }

    // Patch void StartRecruiting (not 16-byte ValueTuple GetUnitTypesAndBuff) to avoid the
    // ARM64 Il2CppInterop 16-byte struct return ABI mismatch. Runs before FleetBoatFormation's
    // normal-priority StartRecruiting postfix and mutates the active currentFormationBuffs list
    // in place so the just-started recruitRoutine sees the updated buffs on its first tick.
    [HarmonyPatch(typeof(Formation), nameof(Formation.StartRecruiting))]
    internal static class StartRecruitingPatch
    {
        [HarmonyPriority(Priority.High)]
        private static void Postfix(Formation __instance)
        {
            if (!IsEgyptEnabled || __instance == null || __instance.formationData == null
                || __instance.GetFormationType != Formation.FormationType.PlayerFormation) return;

            bool injectBoat = PatchWorld_EgyptFleetBoats.ShouldInjectFleetBoatSlot();
            if (IsBoostEnabled)
            {
                var player = __instance.GetComponent<Player>();
                if (player == null) return;
                int steed = (int)player.SteedType;
                var units = Policy.BuildFormationUnits((int)player.equippedItemOfPower, steed, injectBoat, MapForeignItems);
                var types = AllocateUnits(units.Length);
                for (int i = 0; i < units.Length; i++) types[i] = (Formation.UnitTypes)units[i];

                __instance.unitTypes = types;
                __instance.units = AllocateUnitSlots(types.Length);

                var buffs = __instance.currentFormationBuffs;
                if (buffs != null)
                {
                    PopulateBuffs(buffs, steed);
                }
                else
                {
                    buffs = new BuffList();
                    PopulateBuffs(buffs, steed);
                    __instance.currentFormationBuffs = buffs;
                    __instance.recruitRoutine?.SetArg0(buffs);
                }
            }
            else
            {
                var player = __instance.GetComponent<Player>();
                if (MapForeignItems && player != null) ApplyMappedNativeUnits(__instance, player);
                if (!injectBoat) return;
                var types = __instance.unitTypes;
                if (types == null || types.Length == 0) return;
                for (int i = 0; i < types.Length; i++)
                    if (types[i] == Formation.UnitTypes.FleetBoat) return;

                var withBoat = AllocateUnits(types.Length + 1);
                withBoat[0] = Formation.UnitTypes.FleetBoat;
                for (int i = 0; i < types.Length; i++) withBoat[i + 1] = types[i];
                __instance.unitTypes = withBoat;
                __instance.units = AllocateUnitSlots(withBoat.Length);
            }
        }
    }

    // Native recruitment reads equippedItemOfPower directly. Rebuild only the unit slots
    // here and keep the vanilla steed buffs. Both native tuple-returning methods remain untouched.
    private static void ApplyMappedNativeUnits(Formation formation, Player player)
    {
        int equipped = (int)player.equippedItemOfPower;
        var mapped = (ItemOfPower.ItemType)Policy.MapItem(equipped, true);
        if ((int)mapped == equipped) return;
        var data = formation.formationData;
        var weapons = data.formations;
        for (int i = 0; weapons != null && i < weapons.Count; i++)
        {
            var weapon = weapons[i];
            if (weapon == null || weapon.ItemType != mapped || weapon.UnitTypes == null
                || weapon.UnitTypes.Length == 0) continue;
            var steed = data.GetSteed(player.SteedType);
            int extra = steed != null ? steed.IncreaseUnitAmount : 0;
            var nativeUnits = weapon.UnitTypes;
            var units = AllocateUnits(nativeUnits.Length + extra);
            for (int j = 0; j < units.Length; j++)
                units[j] = j < nativeUnits.Length ? nativeUnits[j] : nativeUnits[0];
            formation.unitTypes = units;
            formation.units = AllocateUnitSlots(units.Length);
            return;
        }
    }

    [HarmonyPatch(typeof(FlagUnitFormationShower), nameof(FlagUnitFormationShower.RenderFormationIcons))]
    internal static class RenderFormationIconsPatch
    {
        private static void Prefix(FlagUnitFormationShower __instance, ref BuffList __0, ref bool __1, ref ItemOfPower.ItemType __2)
        {
            if (MapForeignItems) __2 = (ItemOfPower.ItemType)Policy.MapItem((int)__2, true);
            if (!IsBoostEnabled || __instance == null) return;
            var player = __instance.currentPlayer;
            if (player == null) return;
            int steed = (int)player.SteedType;
            var buffs = new BuffList();
            PopulateBuffs(buffs, steed);
            __0 = buffs;
            __1 = Policy.HasSteedUnitIncrease(steed);
        }
    }

    [HarmonyPatch(typeof(Formation), nameof(Formation.HasSteedUnitIncrease))]
    internal static class HasSteedUnitIncreasePatch
    {
        private static void Postfix(Formation __instance, ref bool __result)
        {
            if (!IsBoostEnabled || __instance == null || __instance.formationData == null) return;
            var player = __instance.GetComponent<Player>();
            if (player != null) __result = Policy.HasSteedUnitIncrease((int)player.SteedType);
        }
    }

    // Native Formation.UnregisterUnit clears the slot without removing formation buffs when a unit
    // leaves early (e.g. a shielded Norse worker breaks its shield). During normal furl/reload,
    // RemoveFormationBuffs clears currentFormationBuffs first so this patch is a no-op.
    [HarmonyPatch(typeof(Formation), nameof(Formation.UnregisterUnit))]
    internal static class UnregisterUnitPatch
    {
        private static void Prefix(Formation __instance, Formation.IFormationUnit __0, out bool __state)
        {
            __state = IsEgyptEnabled && __instance != null && __0 != null
                && __instance.GetFormationType == Formation.FormationType.PlayerFormation
                && __instance.currentFormationBuffs != null
                && __instance.currentFormationBuffs.Count > 0
                && __instance.IsInFormation(__0);
        }

        private static void Postfix(Formation __instance, Formation.IFormationUnit __0, bool __state)
        {
            if (!__state || __instance == null || __0 == null) return;
            var buffs = __instance.currentFormationBuffs;
            if (buffs == null || buffs.Count == 0) return;
            var go = __0.GetGO;
            if (go == null || !go.TryGetComponent<Buffable>(out var buffable) || buffable == null) return;
            for (int i = 0; i < buffs.Count; i++)
            {
                var buff = buffs[i];
                if (buff != null && buffable.IsBuffActive(buff.BuffType))
                    buffable.DeactivateBuff(buff.BuffType);
            }
        }
    }

    // Worker_norselands predates Egypt and omits WorkersWorkFaster/HpIncrease from its serialized
    // _applicableBuffs list, even though Worker.ActivateBuff handles both. Patch the live scene
    // instance only (never shared prefabs) so Khonsu workers receive full Egypt formation buffs.
    [HarmonyPatch(typeof(Buffable), nameof(Buffable.ActivateBuff))]
    internal static class WorkerApplicableBuffsPatch
    {
        private static void Prefix(Buffable __instance, BuffData __0)
        {
            if (!IsEgyptEnabled || __instance == null || __0 == null) return;
            var type = __0.BuffType;
            if (type != BuffType.WorkersWorkFaster && type != BuffType.HpIncrease) return;
            var go = __instance.gameObject;
            if (go == null || !go.activeInHierarchy) return;
            var applicable = __instance._applicableBuffs;
            if (applicable == null || applicable.Contains(type)) return;
            if (go.GetComponent<Worker>() != null) applicable.Add(type);
        }
    }
}
#endif

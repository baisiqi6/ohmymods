#if !GIANTIFICATION_CORE_ONLY
using System;
using System.Collections.Generic;
using HarmonyLib;
#if IL2CPP
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif
using UnityEngine;
using Save = KingdomEnhancedMod.GiantificationSaveDocument;
#if !MONO
#if ANDROID
#if KTC_GAME_248 || KTC_GAME_250
using DeleteCampaignRoutine = Il2Cpp.GlobalSaveData.__TryDeleteCampaign_d__94;
#else
using DeleteCampaignRoutine = Il2Cpp.GlobalSaveData.__TryDeleteCampaign_d__91;
#endif
#elif KTC_GAME_243 || KTC_GAME_248 || KTC_GAME_250
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__94;
#else
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__91;
#endif
#endif

namespace KingdomEnhancedMod;

internal static class GiantificationPersistence
{
    private sealed class IslandWrite
    {
        internal Save.Campaign Campaign;
        internal int Land;
        internal bool Captured;
        internal readonly Dictionary<string, GiantKind> Units = new();
    }

    private sealed class IslandRead
    {
        internal Dictionary<string, GiantKind> Units;
        internal readonly List<(GameObject Root, GiantKind Kind)> Matches = new();
    }

    private sealed class VoyageSpawn
    {
        internal Save.Campaign Campaign;
        internal Save.Voyage Voyage;
        internal readonly List<Knight> Knights = new();
#if KTC_GAME_248 || KTC_GAME_250
        internal readonly List<JavelinThrower> Javelins = new();
#endif
    }

    private static IntPtr _prefs;
    private static bool _readable, _dirty, _logged;
    private static List<Save.Campaign> _slots;
    private static Dictionary<IntPtr, Save.Campaign> _campaigns;
    private static readonly Dictionary<int, (GameObject Root, GiantKind Kind)> Pending = new();
    private static readonly List<int> Resolved = new();
    [ThreadStatic] private static IslandWrite _write;
    [ThreadStatic] private static IslandRead _read;
    [ThreadStatic] private static VoyageSpawn _voyage;

    internal static byte UnlockedMask => Current()?.UnlockedMask ?? 0;

    internal static bool Unlock(GiantKind kind)
    {
        var campaign = Current();
        byte bit = GiantificationPolicy.SlotBit(kind);
        if (campaign == null || bit == 0 || (campaign.UnlockedMask & bit) != 0) return false;
        campaign.UnlockedMask |= bit;
        _dirty = true;
        return true;
    }

    internal static bool Ready => Current() != null;

    private static Save.Campaign Current()
    {
        var global = GlobalSaveData.loaded;
        var campaign = CampaignSaveData.current;
        if (!GiantificationRuntime.HasWorldAuth || global == null || global.currentChallenge != 0 || campaign == null
            || !Bind(global)) return null;
        if (_campaigns.TryGetValue(campaign.Pointer, out var binding)) return binding;
        SyncSlots(global);
        return _campaigns.TryGetValue(campaign.Pointer, out binding) ? binding : null;
    }

    private static bool Bind(GlobalSaveData global)
    {
        var prefs = global?.prefs;
        var campaigns = global?.campaigns;
        if (prefs == null || campaigns == null || prefs.contents == null) return false;
        if (prefs.Pointer == _prefs) return _readable;

        _prefs = prefs.Pointer;
        _dirty = false;
        _campaigns = new Dictionary<IntPtr, Save.Campaign>();
        _readable = Save.TryRead(prefs.GetString(Save.PrefsKey, ""), out _slots);
        if (!_readable)
        {
            Warn(new InvalidOperationException("Invalid " + Save.PrefsKey));
            return false;
        }
        for (int i = 0; i < campaigns.Count; i++)
        {
            var campaign = campaigns[i];
            if (campaign != null) _campaigns[campaign.Pointer] = i < _slots.Count && _slots[i] != null
                ? _slots[i] : new Save.Campaign();
        }
        return true;
    }

    private static void SyncSlots(GlobalSaveData global)
    {
        var native = global.campaigns;
        var slots = new List<Save.Campaign>(native.Count);
        var live = new Dictionary<IntPtr, Save.Campaign>();
        bool changed = native.Count != _slots.Count;
        for (int i = 0; i < native.Count; i++)
        {
            var campaign = native[i];
            Save.Campaign slot = null;
            if (campaign != null)
            {
                if (!_campaigns.TryGetValue(campaign.Pointer, out slot)) slot = new Save.Campaign();
                live[campaign.Pointer] = slot;
            }
            slots.Add(slot);
            changed |= i >= _slots.Count || !ReferenceEquals(slot, _slots[i]);
        }
        _slots = slots;
        _campaigns = live;
        _dirty |= changed;
    }

    internal static void ClearPending() => Pending.Clear();
    internal static void ForgetPending(int id) => Pending.Remove(id);

    internal static void RestoreLoaded()
    {
        if (Pending.Count == 0) return;
        Resolved.Clear();
        foreach (var pair in Pending)
        {
            var (root, kind) = pair.Value;
            if (GiantificationRuntime.Alive(root) && GiantificationRuntime.IsUnitKind(root, kind, false)
                && !GiantificationRuntime.HasIdentity(root, out _))
            {
                bool eligible = true;
                if (kind == GiantKind.Knight)
                {
                    if (!PatchRoles_KnightStyle.TryGetResolvedStyleIndex(root.GetComponent<Knight>(), out int style)) continue;
                    eligible = style == 0;
                }
                if (eligible && !GiantificationRuntime.Enroll(root, kind, promote: false)) continue;
            }
            Resolved.Add(pair.Key);
        }
        foreach (int id in Resolved) Pending.Remove(id);
        Resolved.Clear();
    }

    internal static void QueuePromotedBerserker(GameObject root)
    {
        if (GiantificationRuntime.IsUnitKind(root, GiantKind.Berserker, false)) Queue(root, GiantKind.Berserker);
    }

    private static void Queue(GameObject root, GiantKind kind)
    {
        if (root != null) Pending[root.GetInstanceID()] = (root, kind);
    }

    internal static void Warn(Exception error)
    {
        if (_logged) return;
        _logged = true;
        KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[Giantification] " + error);
    }

    private static bool Sailing(Embarkee passenger, SailAwayGroup group)
        => passenger != null && passenger.IsEmbarked && passenger.EmbarkableTarget != null
            && passenger.EmbarkableTarget.SpawnOnDisembark && passenger.EmbarkableTarget.GetSailAwayGroup == group;

    private static void CaptureVoyage(CampaignSaveData campaign, SailAwayGroup group)
    {
        var binding = Current();
        if (binding == null) return;
        if (binding.Carry != null)
        {
            binding.Carry = null;
            _dirty = true;
        }
        var carry = campaign.carryForward;
        var registrar = Managers.Inst?.embarkableManager;
        if (!carry.present || group != SailAwayGroup.Boats || registrar == null) return;

        var coins = new List<int>();
        var ordinals = new List<int>();
        var identities = new List<string>();
#if MONO
        var knightType = typeof(Knight);
#else
        var knightType = Il2CppType.Of<Knight>();
#endif
        if (registrar._embarkees.TryGetValue(knightType, out var knights))
        {
#if MONO
            var order = new Embarkee[knights.Count];
#else
            var order = new Il2CppReferenceArray<Embarkee>(knights.Count);
#endif
            knights.CopyTo(order);
            foreach (var passenger in order)
            {
                if (!Sailing(passenger, group)) continue;
                var knight = passenger.GetGO.GetComponent<Knight>();
                if (knight == null || knight._needsArmor || !knight.CompareTag("Knight")) continue;
                if (GiantificationRuntime.HasIdentity(knight.gameObject, out var kind) && kind == GiantKind.Knight)
                {
                    ordinals.Add(coins.Count);
                    identities.Add(KnightIdentityRuntime.TryGetReceipt(knight, out var receipt) && receipt.IsValid && receipt.Style == 0
                        ? receipt.Id.ToString("N") : "");
                }
                coins.Add(knight._wallet.Coins);
            }
        }

        int giantJavelins = 0;
#if KTC_GAME_248 || KTC_GAME_250
#if MONO
        var javelinType = typeof(JavelinThrower);
#else
        var javelinType = Il2CppType.Of<JavelinThrower>();
#endif
        if (registrar._embarkees.TryGetValue(javelinType, out var javelins))
        {
#if MONO
            var order = new Embarkee[javelins.Count];
#else
            var order = new Il2CppReferenceArray<Embarkee>(javelins.Count);
#endif
            javelins.CopyTo(order);
            foreach (var passenger in order)
                if (Sailing(passenger, group) && GiantificationRuntime.HasIdentity(passenger.GetGO, out var kind)
                    && kind == GiantKind.Javelin) giantJavelins++;
        }
#endif
        if (ordinals.Count == 0 && giantJavelins == 0) return;
        var nativeCoins = ReadCoins(carry);
        var voyage = new Save.Voyage
        {
            Land = campaign.CurrentLand,
            Group = (int)group,
            KnightCoins = nativeCoins,
            KnightOrdinals = ordinals.ToArray(),
            KnightIdentities = identities.ToArray(),
            Javelins = giantJavelins,
            TotalJavelins = carry.numJavelinThrowers
        };
        // A changed native embark order must never transfer a rank to the wrong unit.
        if (!voyage.Matches(voyage.Land + 1, (int)group, coins, carry.numJavelinThrowers)) return;
        binding.Carry = voyage;
        _dirty = true;
    }

    private static int[] ReadCoins(CampaignSaveData.CarryForward carry)
    {
        var list = carry.knightCoinCounts;
        var result = new int[list?.Count ?? 0];
        for (int i = 0; i < result.Length; i++) result[i] = list[i];
        return result;
    }

    [HarmonyPatch]
    internal static class IslandHooks
    {
        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
        [HarmonyPrefix]
        private static void BeginSave(int __0, int __1, int __2, out IslandWrite __state)
        {
            __state = _write;
            _write = null;
            if (__2 != 0 || GlobalSaveData.loaded?.currentCampaign != __0) return;
            var campaign = Current();
            int land = __1 >= 0 ? __1 : CampaignSaveData.current?.CurrentLand ?? -1;
            if (campaign != null && land >= 0 && Managers.Inst?.game?.currentLand == land)
            {
                RestoreLoaded();
                _write = new IslandWrite { Campaign = campaign, Land = land };
            }
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.GetID), new[] { typeof(Persistent) })]
        [HarmonyPostfix]
        private static void CaptureId(Persistent __0, string __result)
        {
            if (_write == null || __0 == null || string.IsNullOrEmpty(__result)) return;
            var root = __0.gameObject;
            if (GiantificationRuntime.Alive(root))
            {
                if (GiantificationRuntime.HasIdentity(root, out var kind)) _write.Units[__result] = kind;
                else if (Pending.TryGetValue(root.GetInstanceID(), out var waiting)) _write.Units[__result] = waiting.Kind;
            }
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.UpdateSavedWithRevisions))]
        [HarmonyPostfix]
        private static void MarkCapture(IslandSaveData __instance)
        {
            if (_write != null && IslandSaveData.CurrentlySavingIsland?.Pointer == __instance.Pointer
                && __instance.land == _write.Land) _write.Captured = true;
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
        [HarmonyFinalizer]
        private static Exception EndSave(IslandWrite __state, Exception __exception)
        {
            var captured = _write;
            _write = __state;
            if (__exception == null && captured?.Captured == true)
            {
                // Only capture rows actually serialized by this island save. GetID also handles linked objects.
                var island = CampaignSaveData.current?.GetIsland(captured.Land);
                var rows = island?.objects;
                if (rows != null)
                {
                    var saved = new Dictionary<string, GiantKind>();
                    for (int i = 0; i < rows.Count; i++)
                    {
                        string id = rows[i]?.uniqueID;
                        if (id != null && captured.Units.TryGetValue(id, out var kind)) saved[id] = kind;
                    }
                    _dirty |= captured.Campaign.Islands.Remove(captured.Land);
                    if (saved.Count > 0)
                    {
                        captured.Campaign.Islands.Add(captured.Land, saved);
                        _dirty = true;
                    }
                }
            }
            return __exception;
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryPopObjectsToScene))]
        [HarmonyPrefix]
        private static void BeginLoad(IslandSaveData __instance, out IslandRead __state)
        {
            __state = _read;
            _read = null;
            var binding = Current();
            if (binding != null && binding.Islands.TryGetValue(__instance.land, out var units))
                _read = new IslandRead { Units = units };
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryCreateOrFind))]
        [HarmonyPostfix]
        private static void CaptureLoaded(IslandSaveData.ObjectData __0, Persistent __result)
        {
            if (_read != null && __0 != null && __result != null && !string.IsNullOrEmpty(__0.uniqueID)
                && _read.Units.TryGetValue(__0.uniqueID, out var kind)) _read.Matches.Add((__result.gameObject, kind));
        }

        [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryPopObjectsToScene))]
        [HarmonyFinalizer]
        private static Exception EndLoad(IslandRead __state, Exception __exception, bool __result)
        {
            var read = _read;
            _read = __state;
            if (__exception == null && __result && read != null)
                foreach (var match in read.Matches) Queue(match.Root, match.Kind);
            return __exception;
        }
    }

    [HarmonyPatch]
    internal static class PrefsHooks
    {
        [HarmonyPatch(typeof(PrefsSaveData), nameof(PrefsSaveData.PrepareBeforeSave))]
        [HarmonyPrefix]
        private static void WritePrefs(PrefsSaveData __instance)
        {
            try
            {
                var global = GlobalSaveData.loaded;
                if (GiantificationRuntime.IsClient || global?.prefs == null || global.prefs.Pointer != __instance.Pointer
                    || !Bind(global)) return;
                SyncSlots(global);
                if (!_dirty) return;
                __instance.SetString(Save.PrefsKey, Save.Write(_slots));
                _dirty = false;
            }
            catch (Exception error) { Warn(error); }
        }

        [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.CreateNewCampaign))]
        [HarmonyPrefix]
        private static void BeforeCreate(GlobalSaveData __instance, int __1)
        {
            if (__1 == 0 && !GiantificationRuntime.IsClient && __instance.Pointer == GlobalSaveData._loaded?.Pointer) Bind(__instance);
        }

        [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.CreateNewCampaign))]
        [HarmonyPostfix]
        private static void AfterCreate(GlobalSaveData __instance, int __1, CampaignSaveData __result)
        {
            if (__1 == 0 && __result != null && __instance.prefs?.Pointer == _prefs && _readable)
                _campaigns[__result.Pointer] = new Save.Campaign();
        }

        [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.TryDeleteCampaignAsync))]
        [HarmonyPrefix]
        private static void BeforeDelete()
        {
            if (!GiantificationRuntime.IsClient) Bind(GlobalSaveData._loaded);
        }
    }

#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(DeleteCampaignRoutine), nameof(DeleteCampaignRoutine.MoveNext))]
#endif
    internal static class CampaignDeleteRoutineHook
    {
#if MONO
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(GlobalSaveData), "_TryDeleteCampaign");

        [HarmonyPrefix]
        private static void BeforeDelete(object __instance)
        {
            if (!GiantificationRuntime.IsClient && __instance != null
                && MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") == 0) Bind(GlobalSaveData._loaded);
        }
#else
        [HarmonyPrefix]
        private static void BeforeDelete(DeleteCampaignRoutine __instance)
        {
            if (!GiantificationRuntime.IsClient && __instance != null && __instance.__1__state == 0)
                Bind(GlobalSaveData._loaded);
        }
#endif
    }

    [HarmonyPatch]
    internal static class VoyageHooks
    {
        [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.PopulateCarryForward))]
        [HarmonyPostfix]
        private static void Depart(CampaignSaveData __instance, SailAwayGroup __0)
        {
#if BIE6 && !ANDROID
            if (UndergroundTravelRuntime.SuppressCarryForwardVoyage) return;
#endif
            CaptureVoyage(__instance, __0);
        }

        [HarmonyPatch(typeof(CampaignSaveData), "SpawnCarryForwardUnits")]
        [HarmonyPrefix]
        private static void BeginSpawn(CampaignSaveData __instance, CampaignSaveData.CarryForward __1, out VoyageSpawn __state)
        {
            __state = _voyage;
            _voyage = null;
            var binding = Current();
            var voyage = binding?.Carry;
            if (__1.present && voyage != null && voyage.Matches(__instance.CurrentLand, (int)__1.sailAwayGroup,
                    ReadCoins(__1), __1.numJavelinThrowers))
                _voyage = new VoyageSpawn { Campaign = binding, Voyage = voyage };
        }

        [HarmonyPatch(typeof(Knight), "OnEnable")]
        [HarmonyPostfix]
        private static void SpawnedKnight(Knight __instance)
        {
            if (_voyage != null && __instance.CompareTag("Knight")) _voyage.Knights.Add(__instance);
        }

#if KTC_GAME_248 || KTC_GAME_250
        [HarmonyPatch(typeof(JavelinThrower), "OnEnable")]
        [HarmonyPostfix]
        private static void SpawnedJavelin(JavelinThrower __instance) => _voyage?.Javelins.Add(__instance);
#endif

        [HarmonyPatch(typeof(CampaignSaveData), "SpawnCarryForwardUnits")]
        [HarmonyFinalizer]
        private static Exception EndSpawn(VoyageSpawn __state, Exception __exception)
        {
            var spawn = _voyage;
            _voyage = __state;
            if (__exception != null || spawn == null) return __exception;
            var voyage = spawn.Voyage;
            if (spawn.Knights.Count != voyage.KnightCoins.Length) return __exception;
            for (int i = 0; i < spawn.Knights.Count; i++)
                if (spawn.Knights[i]._wallet.Coins != voyage.KnightCoins[i]) return __exception;
#if KTC_GAME_248 || KTC_GAME_250
            if (spawn.Javelins.Count != voyage.TotalJavelins) return __exception;
            for (int i = 0; i < voyage.Javelins; i++) Queue(spawn.Javelins[i].gameObject, GiantKind.Javelin);
#endif
            for (int i = 0; i < voyage.KnightOrdinals.Length; i++)
            {
                var knight = spawn.Knights[voyage.KnightOrdinals[i]];
                if (KnightIdentityRuntime.BindLoadedReceipt(knight, new KnightIdentityReceipt(voyage.ResolveIdentityAt(i), 0)))
                    PatchRoles_KnightStyle.ApplyPanelRestyle(knight);
                Queue(knight.gameObject, GiantKind.Knight);
            }
            spawn.Campaign.Carry = null;
            _dirty = true;
            return __exception;
        }
    }
}
#endif

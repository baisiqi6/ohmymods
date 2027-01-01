#if !ZHUGE_CORE_ONLY
using System;
using System.Collections.Generic;
using HarmonyLib;

#if MONO
using DeleteCampaignRoutine = System.Object;
#elif ANDROID
#if KTC_GAME_248 || KTC_GAME_250
using DeleteCampaignRoutine = Il2Cpp.GlobalSaveData.__TryDeleteCampaign_d__94;
#else
using DeleteCampaignRoutine = Il2Cpp.GlobalSaveData.__TryDeleteCampaign_d__91;
#endif
#else
#if KTC_GAME_243 || KTC_GAME_248 || KTC_GAME_250
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__94;
#else
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__91;
#endif
#endif

namespace KingdomEnhancedMod;

internal static class ZhugePersistence
{
    internal const string PrefsKey = ZhugePersistenceState.PrefsKey;
    internal static Action OnBeforeIslandSave;

    private sealed class SaveScope
    {
        internal SaveScope Previous;
        internal ZhugeCampaignState Binding;
        internal ZhugeSaveScene Scene;
        internal IntPtr Global, CampaignData;
        internal int Campaign, Land, Challenge, EffectiveLand;
    }

    [ThreadStatic] private static SaveScope _scope;
    private static IntPtr _globalPtr, _prefsPtr;
    private static ZhugePersistenceState _state;
    private static Dictionary<IntPtr, ZhugeCampaignState> _campaigns = new();
    private static readonly ZhugeFaultGate Faults = new();

    internal static bool IsOnlineClient()
    {
        try { return NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth; }
        catch { return false; }
    }

    internal static bool HasWorldAuthSafe()
    {
        try { return NetworkBigBoss.HasWorldAuth; }
        catch { return false; }
    }

    internal static bool TryGetCurrentLiveRecord(out ZhugeCampaignRecord record, out int land, out int biome)
        => TryGetCurrentLiveRecord(out record, out land, out biome, out _);

    internal static bool TryGetCurrentLiveRecord(out ZhugeCampaignRecord record, out int land, out int biome, out int reign)
    {
        record = null;
        land = biome = reign = -1;
        try
        {
            if (!HasWorldAuthSafe()) return false;
            GlobalSaveData global = GlobalSaveData.loaded;
            if (global == null || global.currentChallenge != 0 || !TryBind(global)) return false;
            CampaignSaveData campaign = CampaignSaveData.current;
            if (campaign == null || !TryFindCampaign(global, campaign, out var binding)) return false;
            land = campaign.CurrentLand;
            biome = campaign.BiomeIndex;
            reign = campaign.reign;
            record = binding.Live;
            record.BiomeIndex = biome;
            return true;
        }
        catch (Exception error)
        {
            Warn("TryGetCurrentLiveRecord", error);
            return false;
        }
    }

    private static bool TryFindCampaign(GlobalSaveData global, CampaignSaveData campaign, out ZhugeCampaignState binding)
    {
        if (_campaigns.TryGetValue(campaign.Pointer, out binding)) return true;
        SyncCatalog(global);
        return _campaigns.TryGetValue(campaign.Pointer, out binding);
    }

    private static bool TryBind(GlobalSaveData global)
    {
        var prefs = global.prefs;
        if (prefs == null || global.campaigns == null) return false;
        if (global.Pointer == _globalPtr && prefs.Pointer == _prefsPtr) return !_state.IsCorrupt;
        if (prefs.contents == null) return false;

        var state = new ZhugePersistenceState(prefs.contents.ContainsKey(PrefsKey), prefs.GetString(PrefsKey, ""));
        var map = new Dictionary<IntPtr, ZhugeCampaignState>();
        if (state.IsCorrupt)
        {
            Warn("TryBind", new InvalidOperationException("Invalid document in " + PrefsKey));
        }
        else
        {
            var campaigns = global.campaigns;
            for (int i = 0; i < campaigns.Count; i++)
            {
                CampaignSaveData campaign = campaigns[i];
                if (campaign != null) map.Add(campaign.Pointer, state.BindInitialCampaign(i, campaign.BiomeIndex));
            }
        }
        _globalPtr = global.Pointer;
        _prefsPtr = prefs.Pointer;
        _campaigns = map;
        _state = state;
        return !state.IsCorrupt;
    }

    private static List<ZhugeCampaignState> SyncCatalog(GlobalSaveData global)
    {
        var campaigns = global.campaigns;
        int count = campaigns.Count;
        var slots = new List<ZhugeCampaignState>(count);
        var surviving = new Dictionary<IntPtr, ZhugeCampaignState>(count);
        for (int i = 0; i < count; i++)
        {
            CampaignSaveData campaign = campaigns[i];
            ZhugeCampaignState binding = null;
            if (campaign != null)
            {
                if (!_campaigns.TryGetValue(campaign.Pointer, out binding))
                    binding = new ZhugeCampaignState(i, campaign.BiomeIndex);
                binding.Live.Slot = i;
                surviving.Add(campaign.Pointer, binding);
            }
            slots.Add(binding);
        }
        _campaigns = surviving;
        return slots;
    }

    private static ZhugeSaveScene ReadScene()
    {
        var managers = Managers.Inst;
        var game = managers != null ? managers.game : null;
        var world = managers != null ? managers.world : null;
        var layer = world != null ? world.gameLayer : null;
        return game == null || world == null || layer == null ? default
            : new ZhugeSaveScene(game.Pointer, world.Pointer, layer.Pointer, game.currentLand);
    }

    private static void BeginCapture(SaveScope scope)
    {
        if (scope.Challenge != 0 || !HasWorldAuthSafe()) return;

        // Refresh the live operator/tool snapshot and settle native cargo and currency before enumeration.
        // Capture stages that record only for the matching native island save.
        try { OnBeforeIslandSave?.Invoke(); }
        catch (Exception error) { Warn("BeforeIslandSave", error); }

        GlobalSaveData global = GlobalSaveData.loaded;
        if (global == null || global.currentCampaign != scope.Campaign || global.currentChallenge != scope.Challenge
            || !TryBind(global)) return;
        CampaignSaveData campaign = CampaignSaveData.current;
        if (campaign == null || !TryFindCampaign(global, campaign, out var binding)) return;

        scope.Global = global.Pointer;
        scope.CampaignData = campaign.Pointer;
        scope.EffectiveLand = scope.Land >= 0 ? scope.Land : campaign.CurrentLand;
        scope.Scene = ReadScene();
        scope.Binding = binding;
    }

    private static void Capture(IslandSaveData island)
    {
        SaveScope scope = _scope;
        if (scope?.Binding == null || island == null || !HasWorldAuthSafe()) return;
        var activeSave = IslandSaveData.CurrentlySavingIsland;
        if (activeSave == null || island.Pointer != activeSave.Pointer) return;

        GlobalSaveData global = GlobalSaveData.loaded;
        CampaignSaveData campaign = CampaignSaveData.current;
        if (global == null || global.Pointer != scope.Global || global.currentCampaign != scope.Campaign
            || global.currentChallenge != scope.Challenge || campaign == null || campaign.Pointer != scope.CampaignData
            || !TryBind(global) || !_campaigns.TryGetValue(scope.CampaignData, out var binding)
            || !ReferenceEquals(binding, scope.Binding)) return;

        var scene = ReadScene();
        if (!scope.Scene.Matches(scene, scope.EffectiveLand)) return;
        // The native Save has already selected this island and entered its capture marker.
        var target = campaign.GetIsland(scope.EffectiveLand);
        if (target == null || target.Pointer != island.Pointer) return;
        binding.Live.BiomeIndex = campaign.BiomeIndex;
        binding.TryStage(scope.Scene, scene, scope.EffectiveLand, island.Pointer, activeSave.Pointer);
    }

    private static void BeforeCatalogMutation(GlobalSaveData global)
    {
        if (IsOnlineClient()) return;
        try { if (global != null) TryBind(global); }
        catch (Exception error) { Warn("BeforeCatalogMutation", error); }
    }

    private static void Warn(string stage, Exception error)
    {
        if (!Faults.TryBeginLog(stage, error)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[ZhugePersistence] " + ZhugeDiagnostics.FormatException(stage, error)); }
        catch (Exception) { }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
    internal static class IslandSaveScopePatch
    {
        [HarmonyPrefix]
        private static void Prefix(int __0, int __1, int __2, out SaveScope __state)
        {
            __state = new SaveScope { Previous = _scope, Campaign = __0, Land = __1, Challenge = __2 };
            _scope = __state;
            try { BeginCapture(__state); }
            catch (Exception error) { Warn("IslandSaveScope", error); }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, SaveScope __state)
        {
            if (__state != null && ReferenceEquals(_scope, __state)) _scope = __state.Previous;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.UpdateSavedWithRevisions))]
    internal static class IslandCaptureMarkerPatch
    {
        [HarmonyPostfix]
#if ANDROID
        private static void Postfix(IslandSaveData __instance)
#else
        private static void Postfix(IslandSaveData __instance, bool __runOriginal)
#endif
        {
#if !ANDROID
            if (!__runOriginal) return;
#endif
            try { Capture(__instance); }
            catch (Exception error) { Warn("IslandCaptureMarker", error); }
        }
    }

    [HarmonyPatch(typeof(PrefsSaveData), nameof(PrefsSaveData.PrepareBeforeSave))]
    internal static class PrefsPreparePatch
    {
        [HarmonyPrefix]
        private static void Prefix(PrefsSaveData __instance)
        {
            if (IsOnlineClient()) return;
            try
            {
                GlobalSaveData global = GlobalSaveData.loaded;
                if (global == null || global.prefs == null || __instance.Pointer != global.prefs.Pointer
                    || !TryBind(global)) return;
                if (_state.TrySerializeStaged(SyncCatalog(global), out var json))
                {
                    __instance.SetString(PrefsKey, json);
                    _state.MarkWritten();
                }
            }
            catch (Exception error) { Warn("PrefsPrepare", error); }
        }
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.CreateNewCampaign))]
    internal static class CampaignCreatePatch
    {
        [HarmonyPrefix]
        private static void Prefix(GlobalSaveData __instance, int __1)
        {
            if (__1 == 0 && GlobalSaveData._loaded != null && __instance.Pointer == GlobalSaveData._loaded.Pointer)
                BeforeCatalogMutation(__instance);
        }

        [HarmonyPostfix]
        private static void Postfix(GlobalSaveData __instance, int __1, CampaignSaveData __result)
        {
            if (IsOnlineClient()) return;
            if (__1 != 0 || __result == null || __instance.Pointer != _globalPtr) return;
            // New campaigns use a fresh native instance. Discard a stale map entry if its address was recycled.
            _campaigns.Remove(__result.Pointer);
        }
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.TryDeleteCampaignAsync))]
    internal static class CampaignDeleteAsyncPatch
    {
        [HarmonyPrefix]
        private static void Prefix() => BeforeCatalogMutation(GlobalSaveData._loaded);
    }

#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(DeleteCampaignRoutine), nameof(DeleteCampaignRoutine.MoveNext))]
#endif
    internal static class CampaignDeleteRoutinePatch
    {
#if MONO
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(GlobalSaveData), "_TryDeleteCampaign");
#endif

        [HarmonyPrefix]
        private static void Prefix(DeleteCampaignRoutine __instance)
        {
            try
            {
#if MONO
                if (__instance != null && MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") == 0)
#else
                if (__instance != null && __instance.__1__state == 0)
#endif
                    BeforeCatalogMutation(GlobalSaveData._loaded);
            }
            catch (Exception error) { Warn("CampaignDeleteRoutine", error); }
        }
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.DeleteChallenge))]
    internal static class ChallengeDeletePatch
    {
        [HarmonyPrefix]
        private static void Prefix() => BeforeCatalogMutation(GlobalSaveData._loaded);
    }
}
#endif

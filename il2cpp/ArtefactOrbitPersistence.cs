#if !ARTEFACT_ORBIT_CORE_ONLY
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

#endif
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace KingdomEnhancedMod;

#if !ARTEFACT_ORBIT_CORE_ONLY

internal static class ArtefactOrbitPersistence
{
    internal const string PrefsKey = ArtefactOrbitSaveDocument.PrefsKey;
    private static bool CanMaintainCatalog(GlobalSaveData global)
        => global != null && (!NetworkBigBoss.IsOnline || NetworkBigBoss.HasWorldAuth);

    internal static bool CanRunOrbit(GlobalSaveData global)
        => global != null && global.currentChallenge == 0 && (NetworkBigBoss.HasWorldAuth || NetworkBigBoss.IsOnline);

    internal static bool IsLocalCampaign(GlobalSaveData global)
        => global != null && global.currentChallenge == 0 && NetworkBigBoss.HasWorldAuth;

    private sealed class SaveScope
    {
        internal SaveScope Previous;
        internal ArtefactOrbitCampaign Binding;
        internal ZhugeSaveScene Scene;
        internal IntPtr Global, CampaignData;
        internal int Campaign, Land, Challenge, EffectiveLand;
    }

    [ThreadStatic] private static SaveScope _scope;
    private static IntPtr _globalPtr, _prefsPtr;
    private static ArtefactOrbitSaveDocument _state;
    private static Dictionary<IntPtr, ArtefactOrbitCampaign> _campaigns = new();
    private static bool _loggedFault;

    internal static bool TryGetCurrent(out ArtefactOrbitCampaign binding)
    {
        binding = null;
        try
        {
            var global = GlobalSaveData.loaded;
            if (!IsLocalCampaign(global) || !TryBind(global)) return false;
            var campaign = CampaignSaveData.current;
            return campaign != null && TryFindCampaign(global, campaign, out binding);
        }
        catch (Exception error)
        {
            Warn(error);
            return false;
        }
    }

    private static bool TryFindCampaign(GlobalSaveData global, CampaignSaveData campaign, out ArtefactOrbitCampaign binding)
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

        var state = new ArtefactOrbitSaveDocument(prefs.contents.ContainsKey(PrefsKey), prefs.GetString(PrefsKey, ""));
        var map = new Dictionary<IntPtr, ArtefactOrbitCampaign>();
        if (state.IsCorrupt)
        {
            Warn(new InvalidOperationException("Invalid document in " + PrefsKey));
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

    private static List<ArtefactOrbitCampaign> SyncCatalog(GlobalSaveData global)
    {
        var campaigns = global.campaigns;
        int count = campaigns.Count;
        var slots = new List<ArtefactOrbitCampaign>(count);
        var surviving = new Dictionary<IntPtr, ArtefactOrbitCampaign>(count);
        for (int i = 0; i < count; i++)
        {
            CampaignSaveData campaign = campaigns[i];
            ArtefactOrbitCampaign binding = null;
            if (campaign != null)
            {
                if (!_campaigns.TryGetValue(campaign.Pointer, out binding))
                    binding = new ArtefactOrbitCampaign(campaign.BiomeIndex);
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
        if (scope.Challenge != 0) return;
        GlobalSaveData global = GlobalSaveData.loaded;
        if (!IsLocalCampaign(global) || global.currentCampaign != scope.Campaign || !TryBind(global)) return;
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
        if (scope?.Binding == null || island == null || !NetworkBigBoss.HasWorldAuth) return;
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
        ArtefactOrbitRuntime.OnBeforeIslandSave(binding);
        binding.Stage(campaign.BiomeIndex);
    }

    private static void BeforeCatalogMutation(GlobalSaveData global)
    {
        try { if (CanMaintainCatalog(global)) TryBind(global); }
        catch (Exception error) { Warn(error); }
    }

    internal static void Warn(Exception error)
    {
        if (_loggedFault) return;
        _loggedFault = true;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[ArtefactOrbitPersistence] " + error.Message); }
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
            try { if (NetworkBigBoss.HasWorldAuth) BeginCapture(__state); }
            catch (Exception error) { Warn(error); }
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
            try { if (NetworkBigBoss.HasWorldAuth) Capture(__instance); }
            catch (Exception error) { Warn(error); }
        }
    }

    [HarmonyPatch(typeof(PrefsSaveData), nameof(PrefsSaveData.PrepareBeforeSave))]
    internal static class PrefsPreparePatch
    {
        [HarmonyPrefix]
        private static void Prefix(PrefsSaveData __instance)
        {
            try
            {
                GlobalSaveData global = GlobalSaveData.loaded;
                if (!CanMaintainCatalog(global) || global.prefs == null || __instance.Pointer != global.prefs.Pointer
                    || !TryBind(global)) return;
                if (_state.TrySerializeStaged(SyncCatalog(global), out var json))
                {
                    __instance.SetString(PrefsKey, json);
                    _state.MarkWritten();
                }
            }
            catch (Exception error) { Warn(error); }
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
            catch (Exception error) { Warn(error); }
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

internal sealed class ArtefactOrbitCampaign
{
    internal readonly ArtefactOrbitPlayerState[] Players = { new(), new() };
    private int _biome;
    private ArtefactOrbitSaveDocument.PlayerRecord[] _staged;

    internal ArtefactOrbitCampaign(int biome, ArtefactOrbitSaveDocument.CampaignRecord saved = null)
    {
        _biome = biome;
        if (saved == null) return;
        _staged = saved.Players;
        for (int i = 0; i < Players.Length; i++) Players[i] = _staged[i].Restore();
    }

    internal void Stage(int biome)
    {
        _biome = biome;
        _staged = new ArtefactOrbitSaveDocument.PlayerRecord[Players.Length];
        for (int i = 0; i < Players.Length; i++)
            _staged[i] = ArtefactOrbitSaveDocument.PlayerRecord.Capture(Players[i]);
    }

    internal ArtefactOrbitSaveDocument.CampaignRecord AtSlot(int slot)
        => _staged == null ? null : new() { Slot = slot, Biome = _biome, Players = _staged };
}

internal sealed class ArtefactOrbitSaveDocument
{
    internal const string PrefsKey = "KEM_ArtefactOrbit_v1";
    private sealed class Document
    {
        public int Version { get; set; }
        public List<CampaignRecord> Campaigns { get; set; }
    }

    internal sealed class CampaignRecord
    {
        public int Slot { get; set; }
        public int Biome { get; set; }
        public PlayerRecord[] Players { get; set; }
        internal bool IsValid() => Slot >= 0 && Players?.Length == 2
            && Players[0]?.IsValid() == true && Players[1]?.IsValid() == true;
    }

    internal sealed class ItemRecord
    {
        public int ItemType { get; set; }
        public float RemainingCd { get; set; }
    }

    internal sealed class PlayerRecord
    {
        public int UnlockedSlots { get; set; }
        public int EnabledSlots { get; set; }
        public int HandItem { get; set; }
        public float HandRemainingCd { get; set; }
        public List<ItemRecord> OrbitItems { get; set; }

        internal static PlayerRecord Capture(ArtefactOrbitPlayerState player)
        {
            var record = new PlayerRecord
            {
                UnlockedSlots = player.UnlockedSlots, EnabledSlots = player.EnabledSlots,
                HandItem = player.HandItem, HandRemainingCd = player.HandRemainingCd,
                OrbitItems = new List<ItemRecord>(player.Orbit.Count)
            };
            foreach (var item in player.Orbit)
                record.OrbitItems.Add(new ItemRecord { ItemType = item.ItemType, RemainingCd = item.RemainingCooldown });
            return record;
        }

        internal ArtefactOrbitPlayerState Restore()
        {
            var player = new ArtefactOrbitPlayerState(UnlockedSlots, EnabledSlots)
                { HandItem = HandItem, HandRemainingCd = HandRemainingCd };
            foreach (var item in OrbitItems) player.Orbit.Add(new ArtefactOrbitEntry(item.ItemType, item.RemainingCd));
            return player;
        }

        internal bool IsValid()
        {
            if (UnlockedSlots < 0 || UnlockedSlots > ArtefactOrbitPolicy.MaxExtensionSlots
                || EnabledSlots < 0 || EnabledSlots > UnlockedSlots || OrbitItems == null
                || OrbitItems.Count > EnabledSlots || HandItem < 0
                || HandItem > CrossWorldArtefactsPolicy.MaximumItemType || !IsCooldown(HandRemainingCd)) return false;
            int seen = 0;
            foreach (var item in OrbitItems)
            {
                if (item == null || !ArtefactOrbitPolicy.IsItem(item.ItemType) || !IsCooldown(item.RemainingCd)
                    || (seen & (1 << item.ItemType)) != 0) return false;
                seen |= 1 << item.ItemType;
            }
            return true;
        }

        private static bool IsCooldown(float value) => float.IsFinite(value) && value >= 0f;
    }

    private readonly Dictionary<int, CampaignRecord> _saved = new();
    private bool _keyPresent;
    internal bool IsCorrupt { get; }

    internal ArtefactOrbitSaveDocument(bool keyPresent, string raw)
    {
        _keyPresent = keyPresent;
        if (!keyPresent) return;
        try
        {
            var document = JsonSerializer.Deserialize<Document>(raw);
            if (document?.Version == 1 && document.Campaigns != null)
            {
                foreach (var record in document.Campaigns)
                {
                    if (record?.IsValid() == true && _saved.TryAdd(record.Slot, record)) continue;
                    IsCorrupt = true;
                    break;
                }
                if (!IsCorrupt) return;
            }
        }
        catch (JsonException) { }
        IsCorrupt = true;
        _saved.Clear();
    }

    internal ArtefactOrbitCampaign BindInitialCampaign(int slot, int biome)
        => new(biome, _saved.TryGetValue(slot, out var saved) && saved.Biome == biome ? saved : null);

    internal bool TrySerializeStaged(IReadOnlyList<ArtefactOrbitCampaign> slots, out string json)
    {
        json = null;
        if (IsCorrupt) return false;
        var records = new List<CampaignRecord>();
        for (int i = 0; i < slots.Count; i++)
        {
            var record = slots[i]?.AtSlot(i);
            if (record != null) records.Add(record);
        }
        if (records.Count == 0 && !_keyPresent) return false;
        json = JsonSerializer.Serialize(new Document { Version = 1, Campaigns = records });
        return true;
    }

    internal void MarkWritten() => _keyPresent = true;
}

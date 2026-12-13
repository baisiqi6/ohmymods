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

internal static class NorseBerserkerHermitPersistence
{
    internal const string PrefsKey = "KEM_NorseBerserkerHermit_v1";
    internal static Action OnBeforeIslandSave;

    private sealed class CampaignSlotBinding
    {
        internal NorseBerserkerCampaignRecord Live;
        internal NorseBerserkerCampaignRecord Staged;
    }

    private sealed class SaveScope
    {
        internal SaveScope Previous;
        internal CampaignSlotBinding Binding;
        internal IntPtr GlobalPtr, CampaignPtr, GamePtr, LayerPtr;
        internal int Land, Campaign;
        internal bool MarkerSeen, Returned;
    }

    private static Dictionary<IntPtr, CampaignSlotBinding> _bindings = new();
    private static IntPtr _boundGlobalPtr, _boundPrefsPtr;
    private static bool _corrupt, _keyPresent, _loggedFault;
    [ThreadStatic] private static SaveScope _scope;

    internal static bool TryGetCurrentLiveRecord(out NorseBerserkerCampaignRecord record,
        out int currentLand, out int biomeIndex)
    {
        record = null;
        currentLand = biomeIndex = -1;
        try
        {
            GlobalSaveData loaded = GlobalSaveData._loaded;
            if (loaded == null || loaded.currentChallenge != 0 || !TryBind(loaded)) return false;
            CampaignSaveData current = CampaignSaveData.current;
            if (current == null) return false;
            if (!_bindings.TryGetValue(current.Pointer, out var binding))
            {
                SyncOrder(loaded);
                if (!_bindings.TryGetValue(current.Pointer, out binding)) return false;
            }

            currentLand = current.CurrentLand;
            biomeIndex = current.biomeIndex;
            binding.Live.BiomeIndex = biomeIndex;
            record = binding.Live;
            return true;
        }
        catch (Exception error)
        {
            LogFailure(error.Message);
            return false;
        }
    }

    internal static bool TryReadCurrentCampaignPosition(out NorseBerserkerHermitPosition position)
    {
        position = NorseBerserkerHermitPosition.GemLocked;
        try
        {
            GlobalSaveData loaded = GlobalSaveData._loaded;
            if (loaded == null || loaded.currentChallenge != 0 || NetworkBigBoss.IsOnline
                || !NetworkBigBoss.HasWorldAuth || !TryBind(loaded)) return false;
            CampaignSaveData current = CampaignSaveData.current;
            if (current == null) return false;
            if (!_bindings.TryGetValue(current.Pointer, out var binding))
            {
                SyncOrder(loaded, refreshRecordMetadata: false);
                if (!_bindings.TryGetValue(current.Pointer, out binding)) return false;
            }

            position = binding.Live.Position;
            return true;
        }
        catch (Exception error)
        {
            LogFailure(error.Message);
            return false;
        }
    }

    private static bool TryBind(GlobalSaveData loaded)
    {
        if (loaded == null) return false;
        PrefsSaveData prefs = loaded.prefs;
        if (prefs == null || prefs.contents == null || loaded.campaigns == null) return false;
        if (_boundGlobalPtr == loaded.Pointer && _boundPrefsPtr == prefs.Pointer) return !_corrupt;

        bool keyPresent = prefs.contents.ContainsKey(PrefsKey);
        string raw = prefs.GetString(PrefsKey, "");
        var saved = new Dictionary<int, NorseBerserkerCampaignRecord>();
        int loadedVersion = NorseBerserkerSaveDocument.CurrentVersion;
        bool corrupt = false;
        if (keyPresent || !string.IsNullOrEmpty(raw))
        {
            if (NorseBerserkerSaveCodec.TryParse(raw, out var document))
            {
                loadedVersion = document.Version;
                foreach (var record in document.Campaigns) saved.Add(record.Slot, record);
            }
            else
            {
                corrupt = true;
            }
        }

        var bindings = new Dictionary<IntPtr, CampaignSlotBinding>();
        if (!corrupt)
        {
            var campaigns = loaded.campaigns;
            for (int slot = 0; slot < campaigns.Count; slot++)
            {
                CampaignSaveData campaign = campaigns[slot];
                if (campaign == null) continue;
                saved.TryGetValue(slot, out var record);
                bindings.Add(campaign.Pointer, CreateBinding(campaign, slot, record, loadedVersion));
            }
        }

        _bindings = bindings;
        _boundGlobalPtr = loaded.Pointer;
        _boundPrefsPtr = prefs.Pointer;
        _keyPresent = keyPresent || !string.IsNullOrEmpty(raw);
        _corrupt = corrupt;
        if (corrupt) LogWarning("invalid saved data in " + PrefsKey);
        return !corrupt;
    }

    private static CampaignSlotBinding CreateBinding(CampaignSaveData campaign, int slot,
        NorseBerserkerCampaignRecord saved, int loadedVersion = NorseBerserkerSaveDocument.CurrentVersion)
    {
        int biome = campaign.biomeIndex;
        var record = saved != null && (saved.BiomeIndex < 0 || saved.BiomeIndex == biome)
            ? saved.Clone()
            : new NorseBerserkerCampaignRecord { Guid = Guid.NewGuid().ToString("N") };
        record.Slot = slot;
        record.BiomeIndex = biome;
        NorseBerserkerHermitLogic.ApplyLegacyV1Migration(record, loadedVersion, BiomeHolder.GreeceBiomeIndex);
        return new CampaignSlotBinding { Live = record, Staged = record.Clone() };
    }

    private static void SyncOrder(GlobalSaveData loaded, bool refreshRecordMetadata = true)
    {
        var campaigns = loaded.campaigns;
        if (campaigns == null) return;
        var current = new Dictionary<IntPtr, CampaignSlotBinding>();
        for (int slot = 0; slot < campaigns.Count; slot++)
        {
            CampaignSaveData campaign = campaigns[slot];
            if (campaign == null) continue;
            if (!_bindings.TryGetValue(campaign.Pointer, out var binding))
                binding = CreateBinding(campaign, slot, null);
            if (refreshRecordMetadata)
            {
                binding.Live.Slot = binding.Staged.Slot = slot;
                int biome = campaign.biomeIndex;
                binding.Live.BiomeIndex = biome;
                binding.Staged.BiomeIndex = biome;
            }
            current.Add(campaign.Pointer, binding);
        }
        _bindings = current;
    }

    internal static void ResetOnNewCampaign(CampaignSaveData created)
    {
        if (created == null || !_bindings.TryGetValue(created.Pointer, out var prior)) return;
        _bindings[created.Pointer] = CreateBinding(created, prior.Live.Slot, null);
    }

    private static void WriteStagedToPrefs(PrefsSaveData prefs)
    {
        if (_corrupt || prefs == null || prefs.Pointer != _boundPrefsPtr) return;
        var document = new NorseBerserkerSaveDocument();
        foreach (var binding in _bindings.Values)
        {
            var record = binding.Staged;
            if (record.CabinLand >= 0 || record.LastReign >= 0 || record.Position != NorseBerserkerHermitPosition.GemLocked
                || record.HasCabinX || record.HasHermitX || record.HermitLand >= 0 || record.PreferredPlayer != 0)
                document.Campaigns.Add(record);
        }
        if (!_keyPresent && document.Campaigns.Count == 0) return;
        document.Campaigns.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        prefs.SetString(PrefsKey, NorseBerserkerSaveCodec.Serialize(document));
        _keyPresent = true;
    }

    private static bool TryReadScene(out Game game, out IntPtr layerPtr)
    {
        var managers = Managers.Inst;
        game = managers != null ? managers.game : null;
        var world = managers != null ? managers.world : null;
        var layer = world != null ? world.gameLayer : null;
        layerPtr = layer != null ? layer.Pointer : IntPtr.Zero;
        return game != null && layerPtr != IntPtr.Zero;
    }

    private static void BeginIslandSave(SaveScope scope, int campaign, int land, int challenge)
    {
        GlobalSaveData loaded = GlobalSaveData._loaded;
        if (challenge != 0 || loaded == null || loaded.currentChallenge != 0 || loaded.currentCampaign != campaign
            || NetworkBigBoss.IsOnline || !NetworkBigBoss.HasWorldAuth || !TryBind(loaded)) return;

        CampaignSaveData current = CampaignSaveData.current;
        if (current == null || !TryReadScene(out Game game, out IntPtr layerPtr)) return;
        // CurrentLand may already be set to the destination while Game still owns the departure scene.
        int effectiveLand = land >= 0 ? land : current.CurrentLand;
        if (effectiveLand < 0 || effectiveLand != game.currentLand
            || !_bindings.TryGetValue(current.Pointer, out var binding)) return;

        OnBeforeIslandSave?.Invoke();
        scope.GlobalPtr = loaded.Pointer;
        scope.CampaignPtr = current.Pointer;
        scope.GamePtr = game.Pointer;
        scope.LayerPtr = layerPtr;
        scope.Land = effectiveLand;
        scope.Campaign = campaign;
        scope.Binding = binding;
    }

    private static void FinishIslandSave(SaveScope scope)
    {
        if (scope.Binding == null || !scope.MarkerSeen || !scope.Returned) return;

        GlobalSaveData loaded = GlobalSaveData._loaded;
        CampaignSaveData current = CampaignSaveData.current;
        if (loaded == null || loaded.Pointer != scope.GlobalPtr || !TryBind(loaded)
            || loaded.currentChallenge != 0 || loaded.currentCampaign != scope.Campaign
            || current == null || current.Pointer != scope.CampaignPtr
            || !TryReadScene(out Game game, out IntPtr layer) || game.Pointer != scope.GamePtr
            || layer != scope.LayerPtr || game.currentLand != scope.Land) return;
        SyncOrder(loaded);
        if (!_bindings.TryGetValue(scope.CampaignPtr, out var binding) || binding != scope.Binding) return;

        var previous = binding.Staged;
        binding.Staged = binding.Live.Clone();
        try { WriteStagedToPrefs(loaded.prefs); }
        catch (Exception)
        {
            binding.Staged = previous;
            throw;
        }
    }

    private static void BeforeCampaignMutation(GlobalSaveData instance)
    {
        GlobalSaveData loaded = GlobalSaveData._loaded;
        if (instance != null && loaded != null && instance.Pointer == loaded.Pointer && TryBind(loaded))
            SyncOrder(loaded);
    }

    private static void LogFailure(string reason)
    {
        if (_loggedFault) return;
        _loggedFault = true;
        LogWarning(reason);
    }

    private static void LogWarning(string reason)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[Norse Berserker Hermit] Save data: " + reason); }
        catch (Exception) { }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
    private static class IslandSavePatch
    {
        private static void Prefix(int __0, int __1, int __2, out SaveScope __state)
        {
            __state = new SaveScope { Previous = _scope };
            _scope = __state;
            try { BeginIslandSave(__state, __0, __1, __2); }
            catch (Exception error) { LogFailure(error.Message); }
        }

        private static void Postfix(SaveScope __state, bool __runOriginal)
        {
            if (__state != null) __state.Returned = __runOriginal;
        }

        private static void Finalizer(SaveScope __state, Exception __exception)
        {
            if (__state == null) return;
            _scope = __state.Previous;
            if (__exception != null) return;
            try { FinishIslandSave(__state); }
            catch (Exception error) { LogFailure(error.Message); }
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.UpdateSavedWithRevisions))]
    private static class IslandMarkerPatch
    {
        private static void Postfix(IslandSaveData __instance, bool __runOriginal)
        {
            try
            {
                if (!__runOriginal || _scope == null || _scope.Binding == null || __instance == null) return;
                var saving = IslandSaveData.CurrentlySavingIsland;
                if (saving != null && saving.Pointer == __instance.Pointer) _scope.MarkerSeen = true;
            }
            catch (Exception error) { LogFailure(error.Message); }
        }
    }

    [HarmonyPatch(typeof(PrefsSaveData), nameof(PrefsSaveData.PrepareBeforeSave))]
    private static class PrefsPreparePatch
    {
        private static void Prefix(PrefsSaveData __instance)
        {
            try
            {
                GlobalSaveData loaded = GlobalSaveData._loaded;
                if (loaded == null || __instance == null) return;
                var prefs = loaded.prefs;
                if (prefs == null || prefs.Pointer != __instance.Pointer || !TryBind(loaded)) return;
                SyncOrder(loaded);
                WriteStagedToPrefs(prefs);
            }
            catch (Exception error) { LogFailure(error.Message); }
        }
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.CreateNewCampaign))]
    private static class CampaignCreatePatch
    {
        private static void Prefix(GlobalSaveData __instance)
        {
            try { BeforeCampaignMutation(__instance); }
            catch (Exception error) { LogFailure(error.Message); }
        }

        private static void Postfix(GlobalSaveData __instance, CampaignSaveData __result, int __1)
        {
            try
            {
                GlobalSaveData loaded = GlobalSaveData._loaded;
                if (__1 != 0 || loaded == null || __instance == null || __instance.Pointer != loaded.Pointer
                    || !TryBind(loaded)) return;
                SyncOrder(loaded);
                ResetOnNewCampaign(__result);
            }
            catch (Exception error) { LogFailure(error.Message); }
        }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.SetCurrentBiome))]
    private static class CampaignSetBiomePatch
    {
        private static void Postfix(CampaignSaveData __instance)
        {
            try
            {
                GlobalSaveData loaded = GlobalSaveData._loaded;
                if (loaded == null || __instance == null || !TryBind(loaded)) return;
                SyncOrder(loaded);
                if (_bindings.TryGetValue(__instance.Pointer, out var binding))
                    binding.Live.BiomeIndex = binding.Staged.BiomeIndex = __instance.biomeIndex;
            }
            catch (Exception error) { LogFailure(error.Message); }
        }
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.TryDeleteCampaignAsync))]
    private static class CampaignDeleteAsyncPatch
    {
        private static void Prefix()
        {
            try { BeforeCampaignMutation(GlobalSaveData._loaded); }
            catch (Exception error) { LogFailure(error.Message); }
        }
    }

#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(DeleteCampaignRoutine), nameof(DeleteCampaignRoutine.MoveNext))]
#endif
    private static class CampaignDeleteRoutinePatch
    {
#if MONO
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(GlobalSaveData), "_TryDeleteCampaign");
#endif
        private static void Prefix(DeleteCampaignRoutine __instance)
        {
            try
            {
#if MONO
                if (__instance != null && MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") == 0)
#else
                if (__instance != null && __instance.__1__state == 0)
#endif
                    BeforeCampaignMutation(GlobalSaveData._loaded);
            }
            catch (Exception error) { LogFailure(error.Message); }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

#if MONO
using DeleteCampaignRoutine = System.Object;
using DeleteChallengeRoutine = System.Object;
#elif ANDROID
#if KTC_GAME_243 || KTC_GAME_248 || KTC_GAME_250
using DeleteCampaignRoutine = Il2Cpp.GlobalSaveData.__TryDeleteCampaign_d__94;
using DeleteChallengeRoutine = Il2Cpp.GlobalSaveData.__TryDeleteChallenge_d__97;
#else
using DeleteCampaignRoutine = Il2Cpp.GlobalSaveData.__TryDeleteCampaign_d__91;
using DeleteChallengeRoutine = Il2Cpp.GlobalSaveData.__TryDeleteChallenge_d__94;
#endif
#else
#if KTC_GAME_243 || KTC_GAME_248 || KTC_GAME_250
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__94;
using DeleteChallengeRoutine = GlobalSaveData.__TryDeleteChallenge_d__97;
#else
using DeleteCampaignRoutine = GlobalSaveData.__TryDeleteCampaign_d__91;
using DeleteChallengeRoutine = GlobalSaveData.__TryDeleteChallenge_d__94;
#endif
#endif

namespace KingdomEnhancedMod;

internal static class FarmPasturePersistence
{
    private const string Key = "KEM_FarmPasture_v1";
    private static GlobalSaveData _global;
    private static PrefsSaveData _prefs;
    private static FarmPastureDocument _document;
    private static List<CampaignSaveData> _campaigns;
    private static Dictionary<int, (string Key, CampaignSaveData Campaign)> _challenges;
    private static bool _hasSavedDocument;

    internal static bool HasWorldAuthSafe()
    {
        try { return !NetworkBigBoss.IsOnline || NetworkBigBoss.HasWorldAuth; }
        catch { return false; }
    }

    internal static bool IsOnlineClient()
    {
        try { return NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth; }
        catch { return false; }
    }

    internal static void Clear()
    {
        _global = null;
        _prefs = null;
        _document = null;
        _campaigns = null;
        _challenges = null;
        _hasSavedDocument = false;
    }

    private static string ChallengeKey(int id) => "challenge:" + id.ToString(CultureInfo.InvariantCulture);
    private static IntPtr CampaignPointer(CampaignSaveData campaign) => campaign?.Pointer ?? IntPtr.Zero;

    internal static string CurrentCampaignKey(GlobalSaveData global, CampaignSaveData campaign)
    {
        if (!HasWorldAuthSafe() || campaign == null || !Synchronize(global)) return null;
        int index = global.currentCampaign == -1 ? 0 : global.currentCampaign;
        return CampaignKey(campaign, index, global.currentChallenge);
    }

    private static string CampaignKey(CampaignSaveData campaign, int index, int challenge)
    {
        if (campaign == null) return null;
        if (challenge != 0)
            return _challenges.TryGetValue(challenge, out var native)
                && CampaignPointer(native.Campaign) == campaign.Pointer ? native.Key : null;

        return index >= 0 && index < _campaigns.Count && CampaignPointer(_campaigns[index]) == campaign.Pointer
            ? _document.Campaigns[index] : null;
    }

    internal static FarmPastureRecord Find(string campaign, int land, int farmKeyMilli)
        => HasWorldAuthSafe() ? _document?.Find(campaign, land, farmKeyMilli) : null;

    internal static IReadOnlyList<FarmPastureRecord> Enumerate(string campaign, int land)
        => (HasWorldAuthSafe() ? _document?.Enumerate(campaign, land) : null) ?? Array.Empty<FarmPastureRecord>();

    internal static FarmPastureRecord TryBuild(GlobalSaveData global, CampaignSaveData campaign, string key,
        int land, int farmKeyMilli, FarmPastureSite site)
    {
        if (!HasWorldAuthSafe() || key == null || CurrentCampaignKey(global, campaign) != key) return null;
        var record = new FarmPastureRecord
        {
            Campaign = key,
            Land = land,
            FarmKeyMilli = farmKeyMilli,
            NearEdge = site.NearEdge,
            Side = site.Side
        };
        if (!_document.TryAdd(record)) return null;
        try
        {
            _prefs.SetString(Key, _document.Encode());
        }
        catch
        {
            _document.Remove(record);
            throw;
        }
        _hasSavedDocument = true;
        return record;
    }

    internal static void WriteSnapshot()
    {
        if (!HasWorldAuthSafe() || _prefs == null || _document == null) return;
        _prefs.SetString(Key, _document.Encode());
        _hasSavedDocument = true;
    }

    // No native campaign GUID is serialized by the supported game builds. Associate our GUIDs
    // with the actual campaign objects while loaded, then serialize them in native catalog order.
    private static bool Synchronize(GlobalSaveData global)
    {
        if (!HasWorldAuthSafe() || global == null) return false;
        PrefsSaveData prefs = global.prefs;
        var nativeCampaigns = global.campaigns;
        var nativeChallenges = global.challenges;
        if (prefs == null || nativeCampaigns == null || nativeChallenges == null) return false;
        bool same = _global != null && _global.Pointer == global.Pointer && _prefs.Pointer == prefs.Pointer;
        int campaignCount = nativeCampaigns.Count, challengeCount = nativeChallenges.Count;
        if (same && campaignCount == _campaigns.Count && challengeCount == _challenges.Count)
        {
            bool unchanged = true;
            for (int i = 0; i < campaignCount && unchanged; i++)
                unchanged = CampaignPointer(nativeCampaigns[i]) == CampaignPointer(_campaigns[i]);
            for (int i = 0; i < challengeCount && unchanged; i++)
            {
                var challenge = nativeChallenges[i];
                unchanged = challenge != null && _challenges.TryGetValue(challenge.challengeId, out var before)
                    && CampaignPointer(before.Campaign) == challenge.Pointer;
            }
            if (unchanged) return true;
        }

        var campaigns = new List<CampaignSaveData>(campaignCount);
        var challenges = new Dictionary<int, (string Key, CampaignSaveData Campaign)>(challengeCount);
        for (int i = 0; i < campaignCount; i++) campaigns.Add(nativeCampaigns[i]);
        for (int i = 0; i < challengeCount; i++)
        {
            var challenge = nativeChallenges[i];
            if (challenge == null) continue;
            int id = challenge.challengeId;
            challenges[id] = (ChallengeKey(id), challenge);
        }

        if (!same)
        {
            string raw = prefs.GetString(Key, "");
            var document = FarmPastureDocument.Decode(raw);
            if (document.Campaigns.Count > campaigns.Count)
                return false; // Without the old catalog, a shifted slot is ambiguous.
            bool hasSavedDocument = !string.IsNullOrEmpty(raw);
            bool expanded = document.Campaigns.Count < campaigns.Count;
            while (document.Campaigns.Count < campaigns.Count)
                document.Campaigns.Add(Guid.NewGuid().ToString("N"));
            if (expanded && hasSavedDocument) prefs.SetString(Key, document.Encode());
            _global = global;
            _prefs = prefs;
            _document = document;
            _campaigns = campaigns;
            _challenges = challenges;
            _hasSavedDocument = hasSavedDocument;
            return true;
        }

        var next = new FarmPastureDocument();
        bool changed = campaigns.Count != _campaigns.Count;
        for (int i = 0; i < campaigns.Count; i++)
        {
            IntPtr ptr = CampaignPointer(campaigns[i]);
            int old = i < _campaigns.Count && CampaignPointer(_campaigns[i]) == ptr ? i : -1;
            if (old < 0 && ptr != IntPtr.Zero)
                old = _campaigns.FindIndex(item => CampaignPointer(item) == ptr);
            next.Campaigns.Add(old >= 0 ? _document.Campaigns[old] : Guid.NewGuid().ToString("N"));
            changed |= old != i;
        }
        foreach (FarmPastureRecord record in _document.Farms)
        {
            if (next.Campaigns.Contains(record.Campaign)
                || (record.Campaign.StartsWith("challenge:", StringComparison.Ordinal)
                    && int.TryParse(record.Campaign.AsSpan("challenge:".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
                    && challenges.TryGetValue(id, out var now) && now.Key == record.Campaign
                    && _challenges.TryGetValue(id, out var before)
                    && CampaignPointer(now.Campaign) == CampaignPointer(before.Campaign)))
                next.TryAdd(record);
        }
        changed |= next.Farms.Count != _document.Farms.Count;
        if (changed && _hasSavedDocument) prefs.SetString(Key, next.Encode());
        if (changed) _document = next;
        _campaigns = campaigns;
        _challenges = challenges;
        return true;
    }

    private static void Observe(GlobalSaveData global)
    {
        try
        {
            if (!HasWorldAuthSafe() || global == null) return;
            Synchronize(global);
        }
        catch (Exception e) { FarmPastureRuntime.Warn("save catalog", e); }
    }

    private static void ForgetIsland(int campaignIndex, int land, int challenge)
    {
        try
        {
            var global = GlobalSaveData._loaded;
            if (!HasWorldAuthSafe() || global == null) return;
            if (!Synchronize(global)) return;
            string key = CampaignKey(global.GetCampaign(campaignIndex, challenge), campaignIndex, challenge);
            if (key == null || _document.Enumerate(key, land).Count == 0) return;
            var next = new FarmPastureDocument { Campaigns = _document.Campaigns };
            foreach (FarmPastureRecord record in _document.Farms)
                if (record.Campaign != key || record.Land != land) next.TryAdd(record);
            _prefs.SetString(Key, next.Encode());
            _document = next;
        }
        catch (Exception e) { FarmPastureRuntime.Warn("delete island", e); }
    }

    [HarmonyPatch(typeof(Farmland), nameof(Farmland.CreateOrFindExisting), new[] { typeof(Vector2) })]
    internal static class FarmlandCreateBlockPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Vector2 __0, ref Farmland __result)
        {
            if (!HasWorldAuthSafe() || !FarmPastureRuntime.ShouldBlockNewFarmland(__0.x)) return true;
            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
    internal static class IslandSavePatch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void Prefix(int __0, int __1, int __2)
        {
            if (!HasWorldAuthSafe()) return;
            try { FarmPastureRuntime.PrepareBeforeIslandSave(__0, __1, __2); }
            catch (Exception e) { FarmPastureRuntime.Warn("save pasture citizens", e); }
            FarmPastureRuntime.CancelPendingTransactions();
            Observe(GlobalSaveData._loaded);
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Delete), new[] { typeof(int), typeof(int), typeof(int) })]
    internal static class IslandDeletePatch
    {
        [HarmonyPostfix]
        private static void Postfix(int __0, int __1, int __2) => ForgetIsland(__0, __1, __2);
    }

    [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
    internal static class WorldUnloadPatch
    {
        [HarmonyPrefix]
        private static void Prefix() => FarmPastureRuntime.Clear("world-unload");
    }

    // Native delete paths mutate the catalog before calling PrepareBeforeSave. The mutation
    // prefixes bind the old ordering even when the feature is currently disabled.
    [HarmonyPatch(typeof(PrefsSaveData), nameof(PrefsSaveData.PrepareBeforeSave))]
    internal static class PrefsPreparePatch
    {
        [HarmonyPrefix]
        private static void Prefix(PrefsSaveData __instance)
        {
            if (!HasWorldAuthSafe()) return;
            var global = GlobalSaveData._loaded;
            if (global?.prefs?.Pointer == __instance.Pointer) Observe(global);
        }
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.CreateNewCampaign))]
    internal static class CampaignCreatePatch
    {
        [HarmonyPrefix] private static void Prefix(GlobalSaveData __instance) => Observe(__instance);
        [HarmonyPostfix] private static void Postfix(GlobalSaveData __instance) => Observe(__instance);
    }

    // Loading a previously empty slot uses the setter to expand the catalog. Its old
    // ordering must be bound before expansion, including when switching from the menu.
    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.currentCampaign), MethodType.Setter)]
    internal static class CampaignSlotPatch
    {
        [HarmonyPrefix] private static void Prefix(GlobalSaveData __instance) => Observe(__instance);
        [HarmonyPostfix] private static void Postfix(GlobalSaveData __instance) => Observe(__instance);
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.TryDeleteCampaignAsync))]
    internal static class CampaignDeleteAsyncPatch
    {
        [HarmonyPrefix] private static void Prefix() => Observe(GlobalSaveData._loaded);
    }

    // The IEnumerator factories take Return<T> by value. Patch their parameterless MoveNext
    // entry instead, as the factories' interop ABI cannot safely be detoured on 2.4.0.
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
#if MONO
            if (MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") == 0)
#else
            if (__instance.__1__state == 0)
#endif
                Observe(GlobalSaveData._loaded);
        }
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.DeleteChallenge))]
    internal static class ChallengeDeletePatch
    {
        [HarmonyPrefix] private static void Prefix() => Observe(GlobalSaveData._loaded);
        [HarmonyPostfix] private static void Postfix() => Observe(GlobalSaveData._loaded);
    }

#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(DeleteChallengeRoutine), nameof(DeleteChallengeRoutine.MoveNext))]
#endif
    internal static class ChallengeDeleteRoutinePatch
    {
#if MONO
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(GlobalSaveData), "_TryDeleteChallenge");
#endif
        [HarmonyPrefix]
        private static void Prefix(DeleteChallengeRoutine __instance)
        {
#if MONO
            if (MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") == 0)
#else
            if (__instance.__1__state == 0)
#endif
                Observe(GlobalSaveData._loaded);
        }
    }
}

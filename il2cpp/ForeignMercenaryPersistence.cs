using System;
using System.Collections.Generic;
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

internal static class ForeignMercenaryPersistence
{
    private const string Key = ForeignMercenarySaveDocument.Key;
    private static GlobalSaveData _global;
    private static PrefsSaveData _prefs;
    private static ForeignMercenarySaveDocument _document;
    private static List<CampaignSaveData> _campaigns;
    private static Dictionary<int, CampaignSaveData> _challenges;

    internal static bool Host
    {
        get
        {
            try
            {
#if IL2CPP
                return !Il2CppFastRead.IsOnline() || Il2CppFastRead.HasWorldAuth();
#else
                return !NetworkBigBoss.IsOnline || NetworkBigBoss.HasWorldAuth;
#endif
            }
            catch { return false; }
        }
    }

    private static IntPtr Pointer(CampaignSaveData campaign) => campaign?.Pointer ?? IntPtr.Zero;

    private static string CurrentKey()
    {
        var global = GlobalSaveData._loaded;
        if (!Synchronize(global)) return null;
        int slot = Math.Max(0, global.currentCampaign);
        return CampaignKey(slot, global.currentChallenge);
    }

    private static string CampaignKey(int slot, int challenge)
    {
        if (challenge != 0) return _document.Challenges.TryGetValue(challenge, out var guid) ? guid : null;
        return slot >= 0 && slot < _document.Campaigns.Count ? _document.Campaigns[slot] : null;
    }

    internal static string ResolveCampaign() => CurrentKey();
    internal static ForeignMercenarySaveDocument Document => _document;

    internal static List<MercRecord> Roster(string campaign, int land)
        => _document?.Mercenaries.FindAll(r => r.Campaign == campaign && r.Land == land) ?? new();

    internal static bool Recruit(MercRecord row)
    {
        if (!Host || _document == null || !_document.Add(row)) return false;
        try { WriteSnapshot(); }
        catch { _document.Mercenaries.Remove(row); throw; }
        return true;
    }

    internal static void Update(MercRecord row)
    {
        if (!Host || _document == null) return;
        int index = _document.Mercenaries.FindIndex(r => r.Campaign == row.Campaign && r.Id == row.Id && r.Land == row.Land);
        if (index < 0) return; // Voyage has already taken ownership of boarded IDs.
        if (row.HP <= 0) _document.Mercenaries.RemoveAt(index);
        else _document.Mercenaries[index] = row;
        WriteSnapshot();
    }

    internal static bool Arrive(string campaign, int land)
    {
        if (!Host || _document == null || !_document.ApplyVoyageIfDifferentLand(campaign, land)) return false;
        WriteSnapshot();
        return true;
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.PopulateCarryForward))]
    internal static class VoyageDepartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CampaignSaveData __instance, SailAwayGroup __0)
        {
#if BIE6 && !ANDROID
        if (UndergroundTravelRuntime.SuppressCarryForwardVoyage) return;
#endif
            if (!Host || __0 != SailAwayGroup.Boats || !PatchRoles_ForeignMercenaries.Enabled) return;
            try
            {
                string campaign = CurrentKey();
                if (campaign == null) return;
                var carried = _document.DeductVoyage(campaign, __instance.CurrentLand);
                if (carried.Length == 0) return;
                WriteSnapshot();
                PatchRoles_ForeignMercenaries.Board(carried);
            }
            catch (Exception error) { PatchRoles_ForeignMercenaries.Warn(error); }
        }
    }

    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.ApplyCarryForward))]
    internal static class VoyageArrivePatch
    {
        [HarmonyPostfix]
        private static void Postfix() => PatchRoles_ForeignMercenaries.NotifyArrival();
    }

    internal static void WriteSnapshot()
    {
        if (Host && _prefs != null && _document != null)
            _prefs.SetString(Key, _document.Encode());
    }

    private static bool Synchronize(GlobalSaveData global)
    {
        if (!Host || global == null || global.prefs == null || global.campaigns == null || global.challenges == null) return false;
        var prefs = global.prefs;
        bool same = _global != null && _global.Pointer == global.Pointer && _prefs.Pointer == prefs.Pointer;
        var campaigns = new List<CampaignSaveData>();
        foreach (var campaign in global.campaigns) campaigns.Add(campaign);
        var challenges = new Dictionary<int, CampaignSaveData>();
        foreach (var challenge in global.challenges)
            if (challenge != null) challenges[challenge.challengeId] = challenge;

        if (!same)
        {
            var document = ForeignMercenarySaveDocument.Decode(prefs.GetString(Key, ""));
            if (document.Campaigns.Count > campaigns.Count) return false;
            for (int i = 0; i < document.Campaigns.Count; i++)
                if (!ForeignMercenarySaveDocument.ValidGuid(document.Campaigns[i]))
                    document.Campaigns[i] = Guid.NewGuid().ToString("N");
            while (document.Campaigns.Count < campaigns.Count) document.Campaigns.Add(Guid.NewGuid().ToString("N"));
            foreach (int id in challenges.Keys)
                if (!document.Challenges.ContainsKey(id)) document.Challenges.Add(id, Guid.NewGuid().ToString("N"));
            foreach (int id in new List<int>(document.Challenges.Keys))
                if (!challenges.ContainsKey(id)) document.Challenges.Remove(id);
            document.Prune();
            _document = document;
        }
        else
        {
            var next = new ForeignMercenarySaveDocument();
            bool changed = campaigns.Count != _campaigns.Count || challenges.Count != _challenges.Count;
            for (int i = 0; i < campaigns.Count; i++)
            {
                IntPtr ptr = Pointer(campaigns[i]);
                int old = i < _campaigns.Count && Pointer(_campaigns[i]) == ptr ? i : -1;
                if (old < 0 && ptr != IntPtr.Zero) old = _campaigns.FindIndex(item => Pointer(item) == ptr);
                next.Campaigns.Add(old >= 0 && ForeignMercenarySaveDocument.ValidGuid(_document.Campaigns[old])
                    ? _document.Campaigns[old] : Guid.NewGuid().ToString("N"));
                changed |= old != i;
            }
            foreach (var pair in challenges)
            {
                bool retained = _challenges.TryGetValue(pair.Key, out var old) && Pointer(old) == Pointer(pair.Value)
                    && _document.Challenges.ContainsKey(pair.Key);
                next.Challenges.Add(pair.Key, retained ? _document.Challenges[pair.Key] : Guid.NewGuid().ToString("N"));
                changed |= !retained;
            }
            if (changed)
            {
                next.Mercenaries.AddRange(_document.Mercenaries);
                next.Voyage.AddRange(_document.Voyage);
                next.Prune();
                prefs.SetString(Key, next.Encode());
                _document = next;
            }
        }
        _global = global;
        _prefs = prefs;
        _campaigns = campaigns;
        _challenges = challenges;
        return true;
    }

    private static void Observe(GlobalSaveData global)
    {
        try { if (Synchronize(global)) WriteSnapshot(); }
        catch (Exception error) { PatchRoles_ForeignMercenaries.Warn(error); }
    }

    private static void ForgetIsland(int campaignIndex, int land, int challenge)
    {
        try
        {
            if (!Synchronize(GlobalSaveData._loaded)) return;
            string key = CampaignKey(campaignIndex, challenge);
            if (key == null) return;
            _document.DeleteIsland(key, land);
            WriteSnapshot();
        }
        catch (Exception error) { PatchRoles_ForeignMercenaries.Warn(error); }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
    internal static class IslandSavePatch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void Prefix(int __0, int __1, int __2)
        {
            if (!Host) return;
            Observe(GlobalSaveData._loaded);
        }
        [HarmonyPostfix]
        private static void Postfix() { if (Host) Observe(GlobalSaveData._loaded); }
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
        private static void Prefix() => PatchRoles_ForeignMercenaries.ClearAll();
    }

    // Native delete paths mutate the catalog before calling PrepareBeforeSave. The mutation
    // prefixes bind the old ordering even when the feature is currently disabled.
    [HarmonyPatch(typeof(PrefsSaveData), nameof(PrefsSaveData.PrepareBeforeSave))]
    internal static class PrefsPreparePatch
    {
        [HarmonyPrefix]
        private static void Prefix(PrefsSaveData __instance)
        {
            if (!Host) return;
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

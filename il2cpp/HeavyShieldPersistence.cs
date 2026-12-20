using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UnityEngine;

namespace KingdomEnhancedMod;

// Native callback receiver only. Existing save/GetID/load/generation owners call
// these methods in their own isolated try/catch; this class installs no duplicate
// Harmony patches and never blocks the native save on a HeavyShield failure.
// Staged state has exactly two write protocols: (1) exact save capture stages one
// island in EndNativeIslandSave; (2) first-connect enrollment stages the frozen
// baseline of a provably unpaid campaign through one shared commit gate entered
// from EndNativeIslandLoad or EndNativeGeneration. Both protocols publish only
// through the native PrefsPrepare copy/readback finalizer.
internal static class HeavyShieldPersistence
{
    internal sealed class SaveCapture
    {
        internal SaveCapture Previous;
        internal int Slot, Land, Challenge;
        internal IntPtr Global, Campaign, Game, World, Layer, Island;
        internal IslandSaveData IslandObject;
        internal HeavyShieldIdentity.Session Session;
        internal bool MarkerSeen, Closed, Conflict, SceneExact;
        internal readonly Dictionary<Guid, string> Ids = new();
        internal readonly HashSet<string> UniqueIds = new(StringComparer.Ordinal);
    }

    internal sealed class LoadCapture
    {
        internal LoadCapture Previous;
        internal IntPtr Island;
        internal HeavyShieldIdentity.Session Session;
        internal HeavyShieldSavedIsland Saved;
        internal readonly Dictionary<string, IntPtr> FrozenRows = new(StringComparer.Ordinal);
        internal readonly HashSet<Guid> Restored = new();
        internal readonly List<HeavyShieldCareerHandle> Attached = new();
        internal bool Exact, Fresh, Conflict, Closed;
        internal HeavyShieldIdentityPhase SourcePhase;
        internal EnrollmentCapture Enrollment;
        internal bool EnrollmentRequired;
    }

    // Frozen first-connect baseline for one native pop. Captured in the load
    // prefix (the native pop consumes its objects table), committed in the load
    // finalizer only when that same pop really succeeded and identity stayed exact.
    internal sealed class EnrollmentCapture
    {
        internal IntPtr Global, Prefs, Campaign, Island;
        internal long World, OwnerGeneration;
        internal int Land, Challenge, Slot;
        internal string Guid;
        internal HeavyShieldNativeKeyRead KeyRead;
        internal string KeyRaw;
        internal bool KeyPreflighted;
        internal bool CurrentMissing;
        internal bool IncludesCurrent;
        internal bool KeepBlocked;
        internal bool RequireCurrentSlot;
        internal bool AllowUnpaidLegacyUpgrade;
        internal string CampaignCopiesDigest;
        internal readonly List<HeavyShieldEnrollment.Row> Rows = new();
    }

    internal sealed class GenerationCapture
    {
        internal IntPtr Global, Prefs, Campaign, Island;
        internal long World, OwnerGeneration;
        internal int Slot = -1, CampaignSlot = -1, Land, Challenge;
        internal bool WasNew, Closed, KeyPresent, OwnerKeyPreflighted;
        internal string KeyRaw, OwnerExpectedRaw;
        internal long Epoch;
        internal HeavyShieldIdentity.Session Origin;
    }

    internal sealed class CreateCapture
    {
        internal CreateCapture Previous;
        internal LoadCapture Load;
        internal IntPtr Row;
        internal bool Owned;
        internal bool Closed;
        internal HeavyShieldLoadRowMask.Scope MaskScope;
    }

    internal sealed class PrepareCapture
    {
        internal PrepareCapture Previous;
        internal IntPtr Global, Prefs;
        internal long OwnerGeneration;
        internal HeavyShieldSaveDocument Document;
        internal string Raw;
        internal bool Written, Closed;
        internal readonly Dictionary<(string Guid, int Challenge, int Land), long> Versions = new();
    }

    private sealed class GlobalBinding
    {
        internal IntPtr Global, Prefs;
        internal long Generation;
        internal bool Closed, KeyPresent, KeyPreflighted;
        internal string OriginalRaw;
        internal HeavyShieldNativeKeyRead KeyRead;
        internal HeavyShieldSaveDocument Loaded;
        internal HeavyShieldSaveDocument Staged;
        internal HeavyShieldSaveDocument Prepared;
        internal string ExpectedRaw;
        internal long NextStage;
        internal readonly Dictionary<(string Guid, int Challenge, int Land), long> StagedVersions = new();
        internal readonly Dictionary<(string Guid, int Challenge, int Land), long> PreparedVersions = new();
        internal readonly HashSet<string> PaidEvidence = new(StringComparer.Ordinal);
        internal readonly Dictionary<IntPtr, HeavyShieldIdentity.Session> Sessions = new();
        internal readonly Dictionary<IntPtr, HeavyShieldSavedCampaign> LoadedByNative = new();
    }

    private static GlobalBinding _global;
    private static long _nextGeneration, _nextGenerationEpoch;
    private static SaveCapture _save;
    private static LoadCapture _load;
    private static CreateCapture _create;
    private static PrepareCapture _prepare;
    private static readonly HeavyShieldLoadRowMask CreateMask = new();
#if ANDROID

    internal static string GetAndroidDiagnosticSummary()
    {
        GlobalBinding binding = _global;
        if (binding == null) return "HeavyShieldPersistence state=Unknown (unbound)";
        int unknown = 0, faults = 0;
        foreach (var session in binding.Sessions.Values)
        {
            if (session.Unknown) unknown++;
            if (session.StageFault || session.CaptureFaultRecoverable) faults++;
        }
        return $"HeavyShieldPersistence closed={binding.Closed} keyRead={binding.KeyRead} keyPreflighted={binding.KeyPreflighted}"
            + $" sessions={binding.Sessions.Count} unknown={unknown} faults={faults} serialization={SerializationInProgress}";
    }
#endif
    internal static bool ShieldLoadInProgress => CreateMask.Active;
    internal static bool SerializationInProgress
        => _save != null || _load != null || _create != null || _prepare != null;
#if BIE && !ANDROID && !KEM_HEAVY_SHIELD_SNAPSHOT_PURE_TESTS
    private static readonly HashSet<string> DiagOnce = new(StringComparer.Ordinal);
    internal static void NoteDiag(string key, string detail)
    {
        if (DiagOnce.Count >= 32 || !DiagOnce.Add(key)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[HeavyShieldPersist] " + detail); }
        catch { }
    }
#else
    internal static void NoteDiag(string key, string detail) { }
#endif

#if BIE && (IL2CPP || MONO) && !ANDROID
    private static FrameWorldContext.SaveStamp _bindingStamp;
    private static HeavyShieldIdentity.Session _bindingSession;
#endif

    internal static void TickBinding()
    {
        if (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) return;
        try
        {
#if BIE && (IL2CPP || MONO) && !ANDROID
            bool captured = FrameWorldContext.TryGetSave(out var save);
            var loaded = captured ? save.Global : GlobalSaveData._loaded;
#else
            var loaded = GlobalSaveData._loaded;
#endif
            if (loaded == null) { HeavyShieldIdentity.Install(null); return; }
            if (_global == null || _global.Global != loaded.Pointer) BindGlobal(loaded);
            HeavyShieldIdentity.Session session;
            long world;
#if BIE && (IL2CPP || MONO) && !ANDROID
            if (captured) world = save.Stamp.Layer.ToInt64();
            else
#endif
                world = WorldKey();
#if BIE && (IL2CPP || MONO) && !ANDROID
            if (captured && !SerializationInProgress && _global != null && !_global.Closed
                && _bindingSession != null && ReferenceEquals(HeavyShieldIdentity.Current, _bindingSession)
                && _bindingStamp == save.Stamp && _bindingSession.Slot == save.Stamp.Slot
                && _bindingSession.Challenge == save.Stamp.Challenge
                && (_bindingSession.Land < 0 || _bindingSession.World == world)
                && _bindingSession.Pending.Count == 0)
            {
                session = _bindingSession;
            }
            else
#endif
            {
#if BIE && (IL2CPP || MONO) && !ANDROID
                _bindingSession = null;
#endif
                SyncCampaigns(loaded);
#if BIE && (IL2CPP || MONO) && !ANDROID
                var current = captured ? save.Campaign : CampaignSaveData.current;
                int slot = captured ? save.Stamp.Slot : loaded.currentCampaign;
                int challenge = captured ? save.Stamp.Challenge : loaded.currentChallenge;
#else
                var current = CampaignSaveData.current;
                int slot = loaded.currentCampaign, challenge = loaded.currentChallenge;
#endif
                if (_global == null || _global.Closed || current == null
                    || !_global.Sessions.TryGetValue(current.Pointer, out session)
                    || session.Slot != slot || session.Challenge != challenge)
                { HeavyShieldIdentity.Install(null); return; }
                if (session.Land >= 0 && world != 0)
                {
                    if (session.World != world && !CustomShopStocks.Shield.ReleaseAll()) return;
                    session.World = world;
                }
                HeavyShieldIdentity.Install(session);
#if BIE && (IL2CPP || MONO) && !ANDROID
                if (captured) { _bindingStamp = save.Stamp; _bindingSession = session; }
#endif
            }
            // Key ownership and activation retries are live work, including on a binding hit.
            if (session.KeyReady && !IsNativeKeyCurrent(session)) Freeze(session, reason: "tick-key-drift");
            if (_load == null && session.Claims.Count != 0) ActivateBoundSoldiers(session);
            HeavyShieldIdentity.PrimeNativeKeyBeforePayment();
        }
        catch
        {
#if BIE && (IL2CPP || MONO) && !ANDROID
            _bindingSession = null;
#endif
            HeavyShieldIdentity.Install(null);
        }
    }

    internal static void BeforeCampaignMutation(GlobalSaveData exactGlobal)
    {
        if (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) return;
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _bindingSession = null;
#endif
        try
        {
            if (exactGlobal != null && GlobalSaveData._loaded != null
                && exactGlobal.Pointer == GlobalSaveData._loaded.Pointer) TickBinding();
        }
        catch { }
    }

    internal static void AfterCampaignCreated(GlobalSaveData exactGlobal, CampaignSaveData exactCreated)
    {
        if (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) return;
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _bindingSession = null;
#endif
        try
        {
            if (exactGlobal == null || exactCreated == null || GlobalSaveData._loaded == null
                || exactGlobal.Pointer != GlobalSaveData._loaded.Pointer) return;
            TickBinding();
            if (_global != null && _global.Sessions.TryGetValue(exactCreated.Pointer, out var session))
            {
                session.Phase = HeavyShieldIdentityPhase.Allocated;
                session.Unknown = true; // generation proof, then first exact island, opens it
            }
        }
        catch { }
    }

    internal static void PrepareNativePrefs(PrefsSaveData exactPrefs)
    {
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _bindingSession = null;
#endif
        try
        {
            var owner = _global;
            if (owner == null || owner.Closed || exactPrefs == null || owner.Prefs != exactPrefs.Pointer
                || GlobalSaveData._loaded == null || GlobalSaveData._loaded.Pointer != owner.Global) return;
            SyncCampaigns(GlobalSaveData._loaded);
            if (!RewriteStaged(owner, out string rewriteReason, out _)) FreezeAll(owner, "prepare-compat:" + rewriteReason);
        }
        catch (Exception ex) { if (_global != null) FreezeAll(_global, "prepare-compat-ex:" + ex.GetType().Name); }
    }

    internal static PrepareCapture BeginNativePrefsPrepare(PrefsSaveData exactPrefs)
    {
        if (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) return null;
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _bindingSession = null;
#endif
        var scope = new PrepareCapture { Previous = _prepare };
        _prepare = scope;
        try
        {
            var owner = _global;
            if (owner == null || owner.Closed || exactPrefs == null || owner.Prefs != exactPrefs.Pointer
                || GlobalSaveData._loaded == null || GlobalSaveData._loaded.Pointer != owner.Global) return scope;
            SyncCampaigns(GlobalSaveData._loaded);
            scope.Global = owner.Global; scope.Prefs = owner.Prefs; scope.OwnerGeneration = owner.Generation;
            if (!RewriteStaged(owner, out string rewriteReason, out var draft)) { FreezeAll(owner, "prepare-begin:" + rewriteReason); return scope; }
            scope.Document = draft; scope.Raw = owner.ExpectedRaw; scope.Written = draft != null;
            foreach (var version in owner.StagedVersions)
                if (FindCampaign(draft, version.Key.Guid) != null) scope.Versions[version.Key] = version.Value;
        }
        catch (Exception ex) { if (_global != null) FreezeAll(_global, "prepare-begin-ex:" + ex.GetType().Name); }
        return scope;
    }

    // Native Prepare copies srzEntries after the prefix. Only its normal exact
    // finalizer publishes a restoration source; compatibility writes cannot.
    internal static void EndNativePrefsPrepare(PrepareCapture scope, bool normalReturn)
    {
        if (scope == null || scope.Closed) return;
        bool top = ReferenceEquals(_prepare, scope);
        scope.Closed = true;
        if (top) _prepare = scope.Previous;
        var owner = _global;
        if (scope.Global == IntPtr.Zero) return;
        if (normalReturn && top && !scope.Written && scope.Raw == null && scope.Document == null
            && owner != null && owner.ExpectedRaw == null && owner.Staged.Campaigns.Count == 0) return;
        try
        {
            var loaded = GlobalSaveData._loaded;
            if (!normalReturn || !top || !scope.Written || owner == null || owner.Closed
                || scope.Global != owner.Global || scope.OwnerGeneration != owner.Generation
                || scope.Prefs != owner.Prefs || loaded == null || loaded.Pointer != owner.Global
                || loaded.prefs == null || loaded.prefs.Pointer != owner.Prefs
                || scope.Raw == null || owner.ExpectedRaw != scope.Raw
                || loaded.prefs.contents == null || !loaded.prefs.contents.ContainsKey(HeavyShieldSaveSchema.Key)
                || loaded.prefs.contents[HeavyShieldSaveSchema.Key] != scope.Raw
                || !NativeCopyContainsExactKey(loaded.prefs, scope.Raw))
            { if (owner != null && owner.Generation == scope.OwnerGeneration) FreezeAll(owner, $"prepare-end:ok={normalReturn},top={top},wr={scope.Written}"); return; }
            SyncCampaigns(loaded);
            foreach (var saved in scope.Document.Campaigns)
            {
                bool survived = false;
                foreach (var session in owner.Sessions.Values)
                    if (session.Guid == saved.Guid && session.Slot == saved.Slot) { survived = true; break; }
                if (!survived) { FreezeAll(owner, "prepare-end:campaign-missing"); return; }
            }
            owner.Prepared = scope.Document;
            owner.PreparedVersions.Clear();
            foreach (var version in scope.Versions) owner.PreparedVersions[version.Key] = version.Value;
        }
        catch (Exception ex) { if (owner != null && owner.Generation == scope.OwnerGeneration) FreezeAll(owner, "prepare-end-ex:" + ex.GetType().Name); }
    }

    internal static SaveCapture BeginNativeIslandSave(int campaignSlot, int land, int challenge)
    {
        if (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) return null;
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _bindingSession = null;
#endif
        var scope = new SaveCapture { Previous = _save, Slot = campaignSlot, Land = land, Challenge = challenge };
        _save = scope;
        try
        {
            TickBinding();
            var owner = _global;
            var session = HeavyShieldIdentity.Current;
            var loaded = GlobalSaveData._loaded;
            var campaign = CampaignSaveData.current;
            var managers = Managers.Inst;
            var game = managers?.game;
            var world = managers?.world;
            var layer = world?.gameLayer;
            int effectiveLand = land >= 0 ? land : (campaign == null ? -1 : campaign.CurrentLand);
            scope.SceneExact = owner != null && !owner.Closed && session != null
                && loaded != null && loaded.Pointer == owner.Global
                && campaign != null && campaign.Pointer == session.Campaign
                && loaded.currentCampaign == campaignSlot && loaded.currentChallenge == challenge
                && game != null && world != null && layer != null
                && game.currentLand == effectiveLand && effectiveLand == session.Land
                && layer.Pointer.ToInt64() == session.World;
            if (!scope.SceneExact) return scope;
            scope.Global = owner.Global; scope.Campaign = session.Campaign;
            scope.Game = game.Pointer; scope.World = world.Pointer; scope.Layer = layer.Pointer;
            scope.Land = effectiveLand; scope.Session = session;
        }
        catch { scope.Conflict = true; }
        return scope;
    }

    private static bool MatchesSaveIslandLand(SaveCapture scope, IslandSaveData island)
    {
        int land = island.land;
        if (land == scope.Land) return true;
        // Native can leave the generated object's land at 0 until cold load.
        // Only the original pointer in its verified campaign slot gets this exception.
        var session = scope.Session;
        if (scope.Land <= 0 || land != 0 || session == null
            || session.GenerationIsland == IntPtr.Zero || island.Pointer != session.GenerationIsland)
            return false;
        var campaign = CampaignSaveData.current;
        return campaign != null && campaign.Pointer == scope.Campaign
            && HeavyShieldEnrollment.TryUniqueSlot(campaign, island, out int uniqueSlot)
            && uniqueSlot == scope.Land;
    }

    internal static void ObserveNativeId(SaveCapture scope, Persistent exactRoot, string nativeId)
    {
        if (scope == null || scope.Closed || !ReferenceEquals(_save, scope)
            || !scope.SceneExact || exactRoot == null || exactRoot.gameObject == null) return;
        try
        {
            var island = IslandSaveData.CurrentlySavingIsland;
            if (island == null || !IslandSaveData.isSavingGame || !MatchesSaveIslandLand(scope, island)
                || string.IsNullOrEmpty(nativeId)
                || nativeId.Length > HeavyShieldSaveSchema.MaxNativeIdLength) return;
            if (scope.Island == IntPtr.Zero) scope.Island = island.Pointer;
            else if (scope.Island != island.Pointer) { scope.Conflict = true; return; }
            if (!HeavyShieldIdentity.IsKnownCareerRoot(exactRoot.gameObject)) return;
            HeavyShieldCareerHandle handle;
            var tool = exactRoot.GetComponent<DroppableTool>();
            if (tool != null && HeavyShieldIdentity.TryGetPaidBow(tool, out handle)) { }
            else
            {
                var archer = exactRoot.GetComponent<Archer>();
                if (archer == null || !HeavyShieldIdentity.TryGetSoldier(archer, out handle))
                { scope.Conflict = true; return; }
            }
            if (scope.Ids.TryGetValue(handle.Receipt, out string previous)
                && previous != nativeId) { scope.Conflict = true; return; }
            if (!scope.UniqueIds.Add(nativeId) && !scope.Ids.ContainsKey(handle.Receipt))
            { scope.Conflict = true; return; }
            scope.Ids[handle.Receipt] = nativeId;
        }
        catch { scope.Conflict = true; }
    }

    internal static void ObserveNativeIslandCaptured(SaveCapture scope, IslandSaveData exactIsland)
    {
        if (scope == null || scope.Closed || !ReferenceEquals(_save, scope)
            || exactIsland == null || !scope.SceneExact) return;
        try
        {
            var saving = IslandSaveData.CurrentlySavingIsland;
            if (saving == null || saving.Pointer != exactIsland.Pointer
                || scope.Island != IntPtr.Zero && scope.Island != exactIsland.Pointer
                || !MatchesSaveIslandLand(scope, exactIsland)) { scope.Conflict = true; return; }
            scope.Island = exactIsland.Pointer;
            scope.IslandObject = exactIsland;
            scope.MarkerSeen = true;
        }
        catch { scope.Conflict = true; }
    }

    internal static void EndNativeIslandSave(SaveCapture scope, bool normalReturn)
    {
        if (scope == null || scope.Closed) return;
        scope.Closed = true;
        if (ReferenceEquals(_save, scope)) _save = scope.Previous;
        var s = scope.Session;
        if (s == null) return;
        try
        {
            // A known-key snapshot mismatch or ambiguous payment is never
            // normalized by a later save. Only this session's earlier exact
            // capture failure may recover from a later full capture.
            if (s.Unknown && !s.CaptureFaultRecoverable) return;
            bool exactIsland = scope.IslandObject != null
                && scope.IslandObject.Pointer == scope.Island;
            bool sameScene = SameScene(scope);
            if (!HeavyShieldSaveCaptureGate.CanStage(normalReturn, scope.SceneExact,
                    scope.MarkerSeen, scope.Conflict, sameScene, exactIsland)
                || _global == null || _global.Closed
                || !ReferenceEquals(HeavyShieldIdentity.Current, s))
            { Freeze(s, recoverableCapture: true, $"save-gate:ok={normalReturn},scene={scope.SceneExact},mk={scope.MarkerSeen},conf={scope.Conflict},same={sameScene},isl={exactIsland}"); return; }
            var island = scope.IslandObject;
            // Re-check the same land/slot proof at finalization. A field drift
            // after the marker cannot stage a snapshot under another land.
            if (island == null || island.Pointer != scope.Island
                || scope.Land != s.Land || !MatchesSaveIslandLand(scope, island)
                || island.objects == null) { Freeze(s, recoverableCapture: true, "save-island-mismatch"); return; }
            var currentlySaving = IslandSaveData.CurrentlySavingIsland;
            if (currentlySaving != null && currentlySaving.Pointer != scope.Island)
            { Freeze(s, recoverableCapture: true, "save-currently-saving"); return; }
            foreach (var claim in s.Claims.Values)
            {
                if (!scope.Ids.TryGetValue(claim.Receipt, out string id))
                { Freeze(s, recoverableCapture: true, $"save-missing-claim-id:phase={claim.Phase},ids={scope.Ids.Count}/{s.Claims.Count}"); return; } // missing paid row: preserve old record and quota
                int count = 0;
                foreach (var row in island.objects)
#if MONO
                    if (row.uniqueID == id) count++;
#else
                    if (row != null && row.uniqueID == id) count++;
#endif
                if (count != 1) { Freeze(s, recoverableCapture: true, $"save-claim-row-count:{count}"); return; }
            }
            string raw = IslandSaveJsonScope.GetOrSerialize(island.Pointer, () => JsonUtility.ToJson(island, false));
            string hash = HeavyShieldSnapshotFingerprint.Hash(s.Guid, s.Challenge, s.Land, raw);
            if (hash == null || !StageExactIsland(_global, s, scope, hash))
            { Freeze(s, recoverableCapture: true, "save-stage-failed"); return; }
            s.Phase = HeavyShieldIdentityPhase.Staged;
            s.StageFault = false;
            if (s.CaptureFaultRecoverable) s.Unknown = false;
            s.CaptureFaultRecoverable = false;
        }
        catch (Exception ex) { Freeze(s, recoverableCapture: true, "save-ex:" + ex.GetType().Name); }
    }

    internal static LoadCapture BeginNativeIslandLoad(IslandSaveData exactIsland)
    {
        if (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) return null;
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _bindingSession = null;
#endif
        var scope = new LoadCapture { Previous = _load };

        _load = scope;
        try
        {
            TickBinding();
            var s = HeavyShieldIdentity.Current;
            var owner = _global;
            if (s == null || owner == null || owner.Closed || exactIsland == null
                || exactIsland.land < 0) return scope;
            if (HasLivePaidEvidence(s))
                owner.PaidEvidence.Add(s.Guid);
            if (s.Pending.Count != 0)
            { scope.Session = s; scope.Conflict = true; Freeze(s, reason: "load-pending-nonzero"); return scope; }
            bool hasRecord = FindIsland(FindCampaign(owner.Staged, s.Guid), s.Challenge, exactIsland.land) != null;
            if (s.Land >= 0 && (s.Land != exactIsland.land || hasRecord || s.Claims.Count == 0))
                s = ReplaceIslandSession(owner, s, exactIsland.land);
            s.GenerationIsland = IntPtr.Zero;
            s.Land = exactIsland.land;
            s.World = WorldKey();
            scope.Island = exactIsland.Pointer; scope.Session = s;
            string raw = JsonUtility.ToJson(exactIsland, false);
            string hash = HeavyShieldSaveCodec.SnapshotHash(s.Guid, s.Challenge, s.Land, raw);
            string canonicalHash = HeavyShieldSnapshotFingerprint.Hash(s.Guid, s.Challenge, s.Land, raw);
            var result = ResolveBoundIsland(owner, s, hash, canonicalHash, exactIsland, raw,
                out var saved, out var sourcePhase);
            scope.SourcePhase = sourcePhase;

            scope.Saved = saved;
            scope.Fresh = result == HeavyShieldSnapshotResolution.ConfirmedFresh;
            scope.Exact = result == HeavyShieldSnapshotResolution.Exact;
            TryCaptureEnrollment(owner, s, exactIsland, scope, result);
            if (result == HeavyShieldSnapshotResolution.Unknown)
            {
                scope.Conflict = true; s.Unknown = true;
                // Keep the newest proven paid occupancy even when this load
                // cannot bind it. Mismatch must never become an empty shop.
                if (saved != null)
                {
                    s.MoldReceipt = saved.MoldReceipt;
                    s.LeftExtraReceipt = saved.LeftExtraReceipt;
                    s.RightExtraReceipt = saved.RightExtraReceipt;
                }
                if (s.Claims.Count == 0 && saved != null)
                {
                    s.Quota.BeginVerifiedRestore(saved.MoldReceipt != null,
                        saved.LeftExtraReceipt != null, saved.RightExtraReceipt != null);
                    foreach (var claim in saved.Claims) HeavyShieldIdentity.RestoreUnboundClaim(claim);
                    s.Quota.FinishVerifiedRestore(false);
                }
                return scope;
            }
            if (saved != null)
                foreach (var claim in saved.Claims)
                    if (claim.Phase is HeavyShieldSavedClaimPhase.PaidToolUnresolved
                        or HeavyShieldSavedClaimPhase.SoldierUnresolved)
                        scope.Conflict = true;
            s.MoldReceipt = saved?.MoldReceipt;
            s.LeftExtraReceipt = saved?.LeftExtraReceipt;
            s.RightExtraReceipt = saved?.RightExtraReceipt;
            if (!s.Quota.BeginVerifiedRestore(s.MoldReceipt != null,
                    s.LeftExtraReceipt != null, s.RightExtraReceipt != null))
            { scope.Conflict = true; return scope; }
            if (saved != null)
            {
                foreach (var receipt in new[] { saved.MoldReceipt, saved.LeftExtraReceipt,
                             saved.RightExtraReceipt })
                    if (receipt != null && (!Guid.TryParseExact(receipt, "D", out var id)
                        || !s.Quota.TryRestoreSpentReceipt(id))) scope.Conflict = true;
            }
            if (saved != null && exactIsland.objects != null)
            {
                var wanted = new HashSet<string>(StringComparer.Ordinal);
                foreach (var claim in saved.Claims)
                    if (!string.IsNullOrEmpty(claim.NativeId)) wanted.Add(claim.NativeId);
                foreach (var row in exactIsland.objects)
#if MONO
                    if (wanted.Contains(row.uniqueID))
#else
                    if (row != null && wanted.Contains(row.uniqueID))
#endif
                    {
                        if (!scope.FrozenRows.TryAdd(row.uniqueID, row.Pointer)) scope.Conflict = true;
                    }
            }
        }
        catch { scope.Conflict = true; }
        return scope;
    }

    // Root's existing TryCreateOrFind owner enters this tiny scope only for a
    // frozen paid row. Crossbow/Hero recruitment exclusions can read the flag.
    internal static CreateCapture BeginNativeLoadRow(LoadCapture load,
        IslandSaveData.ObjectData exactRow)
    {
        var scope = new CreateCapture { Previous = _create, Load = load,
            MaskScope = CreateMask.Begin() };
        _create = scope;
        try
        {
            if (load == null || exactRow == null || !ReferenceEquals(load, _load)
                || !load.Exact || load.Conflict || load.Saved == null) return scope;
            scope.Row = exactRow.Pointer;
            string id = exactRow.uniqueID;
            foreach (var claim in load.Saved.Claims)
                if (claim.NativeId == id
                    && load.FrozenRows.TryGetValue(claim.NativeId, out var pointer)
                    && pointer == scope.Row)
                { scope.Owned = CreateMask.MarkOwned(scope.MaskScope); break; }
        }
        catch { scope.Owned = false; if (load != null) load.Conflict = true; }
        return scope;
    }

    internal static void EndNativeLoadRow(CreateCapture scope)
    {
        if (scope == null || scope.Closed) return;
        scope.Closed = true;
        if (ReferenceEquals(_create, scope)) _create = scope.Previous;
        CreateMask.End(scope.MaskScope);
    }

    internal static void ObserveNativeLoadRow(LoadCapture scope,
        IslandSaveData.ObjectData exactRow, Persistent exactRoot)
    {
        if (scope == null || scope.Closed || !ReferenceEquals(_load, scope)
            || !scope.Exact || scope.Conflict || exactRow == null || exactRoot == null
            || exactRoot.gameObject == null || scope.Saved == null) return;
        try
        {
            if (!scope.FrozenRows.TryGetValue(exactRow.uniqueID, out var frozen)
                || frozen != exactRow.Pointer) return;
            HeavyShieldSavedClaim claim = null;
            foreach (var row in scope.Saved.Claims)
                if (row.NativeId == exactRow.uniqueID) { claim = row; break; }
            if (claim == null || !Guid.TryParseExact(claim.Receipt, "D", out var receipt)
                || !scope.Restored.Add(receipt)) { scope.Conflict = true; return; }
            GameObject root = exactRoot.gameObject;
            bool paid = claim.Phase is HeavyShieldSavedClaimPhase.PaidTool
                or HeavyShieldSavedClaimPhase.PaidToolUnresolved;
            if (MusketeerIdentity.IsMarked(root)
                || HeroRecruitment.HasPurchasedCareer(root.GetComponent<Character>()))
            { scope.Conflict = true; return; }
            if (paid ? root.GetComponent<DroppableTool>() == null
                : root.GetComponent<Archer>() == null) { scope.Conflict = true; return; }
            if (!HeavyShieldIdentity.RestoreClaim(claim, root)) { scope.Conflict = true; return; }
            // Binding happens during native Loading; carrier activation waits
            // until the outer load completed and all native readiness gates pass.
        }
        catch { scope.Conflict = true; }
    }

    internal static void EndNativeIslandLoad(LoadCapture scope, bool success)
    {

        if (scope == null || scope.Closed) return;
        scope.Closed = true;
        bool top = ReferenceEquals(_load, scope);
        if (top) _load = scope.Previous;
        var s = scope.Session;
        if (s == null) return;
        bool required = scope.EnrollmentRequired || scope.Enrollment != null;
        bool keepBlocked = scope.Enrollment != null && scope.Enrollment.KeepBlocked;
        bool enrolled = scope.Enrollment != null && success && top && TryCommitEnrollment(scope);
        if (enrolled && !scope.Exact && !scope.Fresh && !keepBlocked)
        {
            // The quarantine raised when this exact island had no record is
            // released by the committed first-connect baseline. The committed
            // rows carry no claims; the campaign stays barred from payment by
            // CampaignRestorePending until a real native PrefsPrepare publishes.
            s.Unknown = false;
            s.StageFault = false;
            s.CaptureFaultRecoverable = false;
            s.Phase = HeavyShieldIdentityPhase.Allocated;
            if (!s.Quota.BeginVerifiedRestore(false, false, false) || !s.Quota.FinishVerifiedRestore(true))
                s.Unknown = true;
            return;
        }
        bool allProven = scope.Saved == null || scope.Restored.Count == scope.Saved.Claims.Count;
        if (scope.Saved != null && success)
            foreach (var saved in scope.Saved.Claims)
                if (Guid.TryParseExact(saved.Receipt, "D", out var id)
                    && !scope.Restored.Contains(id))
                    if (!HeavyShieldIdentity.RestoreUnboundClaim(saved)) scope.Conflict = true;
        bool quotaRestored = s.Quota.FinishVerifiedRestore(allProven && !scope.Conflict);
        if ((required && !enrolled) || keepBlocked
            || !success || scope.Conflict || (!scope.Exact && !scope.Fresh)
            || !allProven || !quotaRestored)
        {
            s.Unknown = true;
            NoteDiag($"load-unknown:{s.Land}",
                $"load-unknown land={s.Land} ok={success} exact={scope.Exact} fresh={scope.Fresh} conflict={scope.Conflict} req={required} enrolled={enrolled} keepBlocked={keepBlocked} restored={scope.Restored.Count}/{scope.Saved?.Claims.Count ?? 0} quota={quotaRestored}");
            if (!CustomShopStocks.Shield.ReleaseAll())
                throw new InvalidOperationException("rejected shield stock release failed");
            // An active-but-undischarged first-connect responsibility keeps the
            // first purchase closed until a correct lifecycle completes it; the
            // normal Exact/paid paths never take this branch.
            foreach (var handle in scope.Attached)
                try { HeavyShieldRuntime.DetachCarrier(handle); } catch { }
            return;
        }
        s.Unknown = false;
        s.Phase = scope.Exact ? scope.SourcePhase : HeavyShieldIdentityPhase.Allocated;

    }

    internal static GenerationCapture BeginNativeGeneration(CampaignSaveData exactCampaign)
    {
        if (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) return null;
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _bindingSession = null;
#endif
        var scope = new GenerationCapture();
        // Every Begin invalidates any older live scope for closure ordering.
        scope.Epoch = ++_nextGenerationEpoch;
        try
        {
            if (exactCampaign == null || exactCampaign.Pointer == IntPtr.Zero
                || exactCampaign.CurrentIsland == null) return scope;
            var loaded = GlobalSaveData._loaded;
            var prefs = loaded?.prefs;
            if (loaded == null || loaded.Pointer == IntPtr.Zero || prefs == null
                || prefs.Pointer == IntPtr.Zero || prefs.contents == null
                || loaded.currentCampaign < 0 || loaded.currentCampaign >= loaded.campaigns.Count) return scope;
            // Native identity is the non-zero pointer, never managed reference
            // identity: IL2CPP may hand out distinct wrappers for one object.
            var member = loaded.campaigns[loaded.currentCampaign];
            if (member == null || member.Pointer == IntPtr.Zero
                || member.Pointer != exactCampaign.Pointer) return scope;
            var island = exactCampaign.CurrentIsland;
            if (island.Pointer == IntPtr.Zero) return scope;
            if (!HeavyShieldEnrollment.TryUniqueSlot(exactCampaign, island, out int slot)) return scope;
            if (island.land != 0 && island.land != slot) return scope;
            bool keyPresent = prefs.contents.TryGetValue(HeavyShieldSaveSchema.Key, out string keyRaw);
            if (keyPresent && keyRaw == null) return scope;
            var owner = _global;
            if (owner != null && owner.Global == loaded.Pointer)
            {
                if (owner.Closed || owner.Prefs != prefs.Pointer
                    || owner.ExpectedRaw != (keyPresent ? keyRaw : null)) return scope;
                scope.OwnerGeneration = owner.Generation;
                scope.OwnerExpectedRaw = owner.ExpectedRaw;
                scope.OwnerKeyPreflighted = owner.KeyPreflighted;
                if (owner.Sessions.TryGetValue(exactCampaign.Pointer, out var bound))
                    scope.Origin = bound;
            }
            else if (owner != null && owner.Prefs == prefs.Pointer) return scope;
            scope.Global = loaded.Pointer; scope.Prefs = prefs.Pointer;
            scope.Campaign = exactCampaign.Pointer; scope.Island = island.Pointer;
            scope.CampaignSlot = loaded.currentCampaign; scope.Slot = slot;
            scope.Land = island.land;
            scope.WasNew = island.isNew && island.playTimeDays == 0.0;
            scope.World = WorldKey(); scope.Challenge = loaded.currentChallenge;
            scope.KeyPresent = keyPresent; scope.KeyRaw = keyRaw;
        }
        catch { }
        return scope;
    }

    // Pure native read used by both the prefix and the post-Tick second gate.
    // It never installs, syncs, writes or marks any session.
    private static bool GenerationScopeExact(GenerationCapture scope, CampaignSaveData exactCampaign,
        GlobalSaveData loaded, PrefsSaveData prefs, Game game, out IslandSaveData island)
    {
        island = null;
        if (loaded == null || prefs == null || game == null) return false;
        if (loaded.Pointer != scope.Global || prefs.Pointer != scope.Prefs
            || prefs.contents == null) return false;
        if (loaded.currentCampaign != scope.CampaignSlot || loaded.currentCampaign < 0
            || loaded.currentCampaign >= loaded.campaigns.Count) return false;
        var member = loaded.campaigns[loaded.currentCampaign];
        if (member == null || member.Pointer == IntPtr.Zero
            || member.Pointer != scope.Campaign) return false;
        if (exactCampaign == null || exactCampaign.Pointer != scope.Campaign) return false;
        island = exactCampaign.CurrentIsland;
        if (island == null || island.Pointer != scope.Island) return false;
        if (!HeavyShieldEnrollment.TryUniqueSlot(exactCampaign, island, out int slot)
            || slot != scope.Slot) return false;
        if (island.land != 0 && island.land != scope.Slot) return false;
        if (loaded.currentChallenge != scope.Challenge) return false;
        if (scope.World == 0 || WorldKey() != scope.World || game.currentLand != scope.Slot) return false;
        return true;
    }

    private static bool GenerationKeyExact(PrefsSaveData prefs, GenerationCapture scope)
    {
        if (prefs == null || prefs.contents == null) return false;
        bool present = prefs.contents.TryGetValue(HeavyShieldSaveSchema.Key, out string raw);
        return present == scope.KeyPresent && (!present || raw == scope.KeyRaw);
    }

    internal static void EndNativeGeneration(GenerationCapture scope,
        CampaignSaveData exactCampaign, bool normalReturn)
    {
        if (scope == null || scope.Closed) return;
        scope.Closed = true;
        // Nested/reverse closure: only the newest live generation may commit.
        if (scope.Epoch != _nextGenerationEpoch) return;
        if (!normalReturn || !scope.WasNew || scope.Slot < 0 || scope.CampaignSlot < 0
            || exactCampaign == null || exactCampaign.Pointer == IntPtr.Zero
            || exactCampaign.Pointer != scope.Campaign) return;
        HeavyShieldIdentity.Session s = null;
        try
        {
            // ---- Pure native read phase: no TickBinding / Install / mutation ----
            var loaded = GlobalSaveData._loaded;
            var prefs = loaded?.prefs;
            var game = Managers.Inst?.game;
            if (!GenerationScopeExact(scope, exactCampaign, loaded, prefs, game,
                    out var island)) return;
            var owner = _global;
            if (scope.Origin != null
                && (!ReferenceEquals(HeavyShieldIdentity.Current, scope.Origin)
                    || owner == null || owner.Closed || owner.Global != scope.Global
                    || owner.Prefs != scope.Prefs
                    || !GenerationOriginExact(owner, scope.Origin, scope.Origin)))
                return; // Current or owner.Sessions member replaced before Tick
            bool firstPreflight = false;
            if (scope.OwnerGeneration != 0)
            {
                if (owner == null || owner.Closed || owner.Global != scope.Global
                    || owner.Prefs != scope.Prefs || owner.Generation != scope.OwnerGeneration)
                    return;
                bool sameKey = owner.ExpectedRaw == scope.OwnerExpectedRaw
                    && owner.KeyPreflighted == scope.OwnerKeyPreflighted;
                // The only accepted key transition is this same owner's first
                // ConfirmedMissing -> owned PreflightKeyWrite (0 -> 1).
                firstPreflight = !sameKey && !scope.OwnerKeyPreflighted && !scope.KeyPresent
                    && scope.OwnerExpectedRaw == null && owner.KeyPreflighted
                    && prefs.contents.TryGetValue(HeavyShieldSaveSchema.Key, out string transitionRaw)
                    && transitionRaw != null && owner.ExpectedRaw == transitionRaw
                    && owner.KeyRead == HeavyShieldNativeKeyRead.ConfirmedMissing;
                if (!sameKey && !firstPreflight) return;
            }
            else if (owner != null && owner.Global == scope.Global)
            {
                // Prefix had no owner for this Global: only the same Global/Prefs
                // first binding is acceptable, with a coherent preimage.
                if (owner.Closed || owner.Prefs != scope.Prefs
                    || owner.ExpectedRaw != (scope.KeyPresent ? scope.KeyRaw : null)) return;
            }
            if (!GenerationKeyExact(prefs, scope) && !firstPreflight) return;

            // ---- Existing binding, then a second full identity/key gate ----
            TickBinding();
            s = HeavyShieldIdentity.Current;
            owner = _global;
            if (s == null || owner == null || owner.Closed) return;
            bool scoped = s.Campaign == scope.Campaign && s.Slot == scope.CampaignSlot;
            if (!scoped) return; // never touch an unrelated/new session
            var origin = scope.Origin ?? s;
            if (!ReferenceEquals(s, origin)) return; // never mutate a foreign replacement
            loaded = GlobalSaveData._loaded;
            prefs = loaded?.prefs;
            game = Managers.Inst?.game;
            if (s.Global != scope.Global || s.Challenge != scope.Challenge
                || owner.Global != scope.Global || owner.Prefs != scope.Prefs)
            { s.Unknown = true; return; }
            if (scope.OwnerGeneration != 0 && owner.Generation != scope.OwnerGeneration)
                return; // new owner lifecycle: no foreign Unknown, no mutation
            if (!GenerationScopeExact(scope, exactCampaign, loaded, prefs, game, out island))
            { s.Unknown = true; return; }
            bool nowPresent = prefs.contents.TryGetValue(HeavyShieldSaveSchema.Key, out string nowRaw);
            if (nowPresent)
            {
                // Own preflight may have inserted the first key from a
                // ConfirmedMissing binding; that is not an external edit.
                bool keyOwnerCoherent = owner.ExpectedRaw != null && nowRaw == owner.ExpectedRaw
                    && (owner.KeyRead == HeavyShieldNativeKeyRead.Present
                        || (owner.KeyRead == HeavyShieldNativeKeyRead.ConfirmedMissing
                            && owner.KeyPreflighted));
                if (!keyOwnerCoherent) { s.Unknown = true; return; }
                if (nowRaw != scope.KeyRaw)
                {
                    // Only a real preflight write authorized by this owner may
                    // change the raw preimage; external edits never qualify.
                    bool authorized = !scope.OwnerKeyPreflighted && owner.KeyPreflighted
                        && nowRaw == owner.ExpectedRaw;
                    if (!authorized) { s.Unknown = true; return; }
                }
            }
            else if (scope.KeyPresent || owner.KeyRead != HeavyShieldNativeKeyRead.ConfirmedMissing
                || owner.ExpectedRaw != null || owner.KeyPreflighted)
            { s.Unknown = true; return; }
            // Same-target re-generation is only a fresh candidate. An armed
            // responsibility must be checked before any known-row quarantine:
            // a pure return preserves Unknown, every valid lease and the row.
            bool sameTarget = s.Land == scope.Slot;
            if (sameTarget && (s.Claims.Count != 0 || s.Pending.Count != 0
                || s.Completed.Count != 0 || s.Quota.OccupiedTotal != 0
                || s.Quota.ShopOccupied || s.Quota.MoldPending || s.Quota.UpgradePending))
            { return; }
            // A previously staged known island never becomes fresh through isNew.
            var record = FindCampaign(owner.Staged, s.Guid);
            if (record != null && record.Islands.Exists(x => x.Land == scope.Slot && x.Challenge == scope.Challenge))
            { s.Unknown = true; return; }
            // Prepare the prospective session off to the side. Enrollment and
            // quota work cannot touch the installed session on failure.
            HeavyShieldIdentity.Session next = BuildIslandSession(s, scope.Slot);
            next.World = scope.World;
            if (scope.Slot > 0 && island.land == 0) next.GenerationIsland = scope.Island;
            if (!next.Quota.BeginVerifiedRestore(false, false, false)
                || !next.Quota.FinishVerifiedRestore(true)) { s.Unknown = true; return; }
            // Verified generation success point: a provably unpaid campaign now
            // registers its other already-visited baselines before the first Gem.
            // The new island itself stays owned by this generation boundary.
            if (!TryEnrollGenerationBaseline(next, island, exactCampaign, scope.Slot, origin))
            { s.Unknown = true; return; }
            try { owner.Sessions[s.Campaign] = next; HeavyShieldIdentity.Install(next); }
            catch { owner.Closed = true; FreezeAll(owner); return; }
            if (HasLivePaidEvidence(s)) owner.PaidEvidence.Add(s.Guid);
            next.Unknown = false;
            next.Phase = HeavyShieldIdentityPhase.Allocated;
        }
        catch
        {
            if (s != null && s.Campaign == scope.Campaign && s.Slot == scope.CampaignSlot)
                s.Unknown = true;
        }
    }

    // Before the first payment, prove this native Prefs dictionary can hold and
    // return our key. Never classify a failed read/write as ConfirmedMissing.
    internal static bool IsNativeKeyCurrent(HeavyShieldIdentity.Session s)
    {
        var owner = _global;
        try
        {
            var loaded = GlobalSaveData._loaded;
            var prefs = loaded?.prefs;
            var contents = prefs?.contents;
            return s != null && owner != null && !owner.Closed
                && owner.KeyRead != HeavyShieldNativeKeyRead.Failed
                && s.Global == owner.Global && s.OwnerGeneration == owner.Generation
                && loaded != null && loaded.Pointer == owner.Global
                && prefs != null && prefs.Pointer == owner.Prefs && contents != null
                && owner.ExpectedRaw != null
                && HeavyShieldNativeKeyReader.EqualsCurrent(contents, owner.ExpectedRaw);
        }
        catch { return false; }
    }

    internal static bool PreflightKeyWrite(HeavyShieldIdentity.Session s)
    {
        var owner = _global;
        if (owner == null || owner.Closed || s == null || s.Unknown || s.StageFault
            || owner.Global != s.Global || GlobalSaveData._loaded == null
            || GlobalSaveData._loaded.Pointer != owner.Global) return false;
        try
        {
            var prefs = GlobalSaveData._loaded.prefs;
            var contents = prefs?.contents;
            if (prefs == null || prefs.Pointer != owner.Prefs || contents == null) return false;
            bool found = contents.ContainsKey(HeavyShieldSaveSchema.Key);
            string old = found ? contents[HeavyShieldSaveSchema.Key] : null;
            if (found && old == null) return false;
            if (owner.ExpectedRaw != null && (!found || old != owner.ExpectedRaw))
            { Freeze(s, reason: "preflight-key-drift"); return false; }
            // A key inserted after a confirmed-missing load is not a parsed saved source.
            if (found && owner.ExpectedRaw == null) { Freeze(s, reason: "preflight-unexpected-key"); return false; }
            if (owner.KeyRead == HeavyShieldNativeKeyRead.Present && old != owner.OriginalRaw
                && !owner.KeyPreflighted) return false;
            string json;
            if (found && owner.KeyRead == HeavyShieldNativeKeyRead.Present && owner.StagedVersions.Count == 0)
            {
                // Parsing v1 produces a v2 in-memory document; a payment
                // preflight must retain the saved raw bytes until normal Stage/Prepare.
                if (!HeavyShieldSaveCodec.TryValidate(owner.Staged, out _)) return false;
                json = old;
            }
            else if (!HeavyShieldSaveCodec.TrySerialize(owner.Staged, out json, out _)) return false;
            // Existing exact key gets an idempotent write. New key contains only
            // previously staged state, never the current live transaction.
            prefs.SetString(HeavyShieldSaveSchema.Key, json);
            if (!contents.ContainsKey(HeavyShieldSaveSchema.Key)
                || contents[HeavyShieldSaveSchema.Key] != json)
            {
                if (found) TryRestoreOld(prefs, old);
                Freeze(s, reason: "preflight-readback-failed"); return false;
            }
            owner.KeyPreflighted = true;
            owner.ExpectedRaw = json;
            s.KeyReady = true;
            return true;
        }
        catch (Exception ex) { Freeze(s, reason: "preflight-ex:" + ex.GetType().Name); return false; }
    }

    private static void BindGlobal(GlobalSaveData loaded)
    {
        var owner = new GlobalBinding { Global = loaded.Pointer, Generation = ++_nextGeneration };
        _global = owner;
#if IL2CPP
        _campaignStamp = default;
#endif
        try
        {
            var prefs = loaded.prefs;
            var contents = prefs?.contents;
            if (prefs == null || contents == null) { owner.Closed = true; return; }
            owner.Prefs = prefs.Pointer;
            bool exists = contents.ContainsKey(HeavyShieldSaveSchema.Key);
            owner.KeyPresent = exists;
            owner.KeyRead = exists ? HeavyShieldNativeKeyRead.Present
                : HeavyShieldNativeKeyRead.ConfirmedMissing;
            if (exists)
            {
                string raw = contents[HeavyShieldSaveSchema.Key];
                if (raw == null || !HeavyShieldSaveCodec.TryParse(raw, out owner.Loaded, out _))
                { owner.Closed = true; owner.KeyRead = HeavyShieldNativeKeyRead.Failed; return; }
                owner.OriginalRaw = raw;
                owner.ExpectedRaw = raw;
                owner.Staged = Clone(owner.Loaded);
                if (owner.Staged == null)
                { owner.Closed = true; owner.KeyRead = HeavyShieldNativeKeyRead.Failed; return; }
            }
            else owner.Staged = new HeavyShieldSaveDocument();
            SyncCampaigns(loaded, initial: true);
        }
        catch { owner.Closed = true; owner.KeyRead = HeavyShieldNativeKeyRead.Failed; }
    }

    private static readonly HashSet<IntPtr> PresentCampaigns = new();
    private static readonly List<IntPtr> RemovedCampaigns = new();
#if IL2CPP
    private static (IntPtr Global, IntPtr List, int Version, int Size) _campaignStamp;
#endif

    private static void SyncCampaigns(GlobalSaveData loaded, bool initial = false)
    {
        var owner = _global;
        if (owner == null || owner.Closed || loaded == null || loaded.Pointer != owner.Global) return;
        var campaigns = loaded.campaigns;
        if (campaigns == null) { owner.Closed = true; return; }
#if IL2CPP
        var stamp = (owner.Global, List: campaigns.Pointer, Version: campaigns._version, Size: campaigns._size);
        if (!initial && _campaignStamp == stamp) return;
        _campaignStamp = default;
        int count = stamp.Size;
#else
        int count = campaigns.Count;
#endif
        PresentCampaigns.Clear();
        for (int i = 0; i < count; i++)
        {
            var native = campaigns[i];
            if (native == null || native.Pointer == IntPtr.Zero) continue;
            PresentCampaigns.Add(native.Pointer);
            if (owner.Sessions.TryGetValue(native.Pointer, out var existing))
            { existing.Slot = i; continue; }
            HeavyShieldSavedCampaign saved = null;
            if (initial && owner.Loaded != null)
                foreach (var row in owner.Loaded.Campaigns)
                    if (row.Slot == i) { saved = row; break; }
            var session = new HeavyShieldIdentity.Session
            {
                Global = owner.Global, Campaign = native.Pointer,
                OwnerGeneration = owner.Generation, Slot = i,
                Guid = saved?.Guid ?? HeavyShieldSaveCodec.NewGuid(),
                Challenge = loaded.currentChallenge,
                Phase = saved == null ? HeavyShieldIdentityPhase.Allocated
                    : HeavyShieldIdentityPhase.Staged,
            };
            owner.Sessions[native.Pointer] = session;

            if (saved != null) owner.LoadedByNative[native.Pointer] = saved;
        }
        RemovedCampaigns.Clear();
        foreach (var pointer in owner.Sessions.Keys)
            if (!PresentCampaigns.Contains(pointer)) RemovedCampaigns.Add(pointer);
        foreach (var pointer in RemovedCampaigns)
        { owner.Sessions.Remove(pointer); owner.LoadedByNative.Remove(pointer); }
#if IL2CPP
        _campaignStamp = stamp;
#endif
    }

    private static HeavyShieldIdentity.Session BuildIslandSession(HeavyShieldIdentity.Session old,
        int land)
        => new HeavyShieldIdentity.Session
        {
            Global = old.Global, Campaign = old.Campaign,
            OwnerGeneration = old.OwnerGeneration, Slot = old.Slot,
            Guid = old.Guid, Challenge = old.Challenge, Land = land,
            World = WorldKey(), Phase = old.Phase,
        };

    private static HeavyShieldIdentity.Session ReplaceIslandSession(GlobalBinding owner,
        HeavyShieldIdentity.Session old, int land)
    {
        var next = BuildIslandSession(old, land);
        owner.Sessions[old.Campaign] = next;
        HeavyShieldIdentity.Install(next);
        return next;
    }

    private static bool StageExactIsland(GlobalBinding owner, HeavyShieldIdentity.Session s,
        SaveCapture capture, string hash)
    {
        // A deleted campaign's staged row must be removed before a newly
        // created native campaign can occupy that same slot. Only exact native
        // object survivors carry their existing GUID and entitlements.
        var surviving = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var live in owner.Sessions.Values) surviving[live.Guid] = live.Slot;
        if (!HeavyShieldSaveCodec.TryReconcileStaged(owner.Staged, surviving,
                out var draft)) return false;
        HeavyShieldSavedCampaign campaign = null;
        foreach (var row in draft.Campaigns)
            if (row.Guid == s.Guid) { campaign = row; break; }
        if (campaign == null)
        {
            campaign = new HeavyShieldSavedCampaign { Guid = s.Guid, Slot = s.Slot };
            draft.Campaigns.Add(campaign);
        }
        campaign.Slot = s.Slot;
        campaign.MoldReceipt = campaign.LeftExtraReceipt = campaign.RightExtraReceipt = null;
        HeavyShieldSavedIsland island = null;
        foreach (var row in campaign.Islands)
            if (row.Challenge == s.Challenge && row.Land == s.Land) { island = row; break; }
        if (island == null)
        {
            island = new HeavyShieldSavedIsland { Challenge = s.Challenge, Land = s.Land };
            campaign.Islands.Add(island);
        }
        island.MoldReceipt = s.MoldReceipt;
        island.LeftExtraReceipt = s.LeftExtraReceipt;
        island.RightExtraReceipt = s.RightExtraReceipt;
        island.SnapshotHash = hash;
        island.HashKind = HeavyShieldSnapshotFingerprint.CanonicalKind;
        island.Claims.Clear();
        foreach (var claim in s.Claims.Values)
        {
            if (!capture.Ids.TryGetValue(claim.Receipt, out string id)) return false;
            island.Claims.Add(new HeavyShieldSavedClaim
            {
                Receipt = claim.Receipt.ToString("D"), Side = claim.Side,
                Phase = claim.Phase, NativeId = id,
                Durability = claim.Combat.Durability,
                PendingBreak = claim.Combat.PendingBreak,
                RetirementUnknown = claim.Combat.RetirementUnknown,
            });
        }
        if (!HeavyShieldSaveCodec.TryValidate(draft, out _)) return false;
        owner.Staged = draft; // Staging protocol 1 of 2 (exact save capture); enrollment is protocol 2.
        owner.StagedVersions[(s.Guid, s.Challenge, s.Land)] = ++owner.NextStage;
        return true;
    }

    private static bool RewriteStaged(GlobalBinding owner, out string reason, out HeavyShieldSaveDocument prepared)
    {
        reason = null;
        prepared = null;
        var loaded = GlobalSaveData._loaded;
        if (loaded == null || loaded.Pointer != owner.Global || loaded.prefs == null
            || loaded.prefs.Pointer != owner.Prefs) { reason = "owner"; return false; }
        var surviving = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var session in owner.Sessions.Values) surviving[session.Guid] = session.Slot;
        if (!HeavyShieldSaveCodec.TryReconcileStaged(owner.Staged, surviving, out var draft))
        { reason = "reconcile"; return false; }
        if (draft.Campaigns.Count == 0 && !owner.KeyPresent && !owner.KeyPreflighted)
            return true;
        if (!HeavyShieldSaveCodec.TrySerialize(draft, out string json, out reason)) return false;
        var prefs = loaded.prefs;
        var contents = prefs.contents;
        bool found = contents.ContainsKey(HeavyShieldSaveSchema.Key);
        string old = found ? contents[HeavyShieldSaveSchema.Key] : null;
        // A first Prepare may create a missing key, but may not adopt or
        // overwrite a key that appeared outside this owner's write boundary.
        if (found != (owner.ExpectedRaw != null) || old != owner.ExpectedRaw)
        { reason = "key-changed"; return false; }
        try
        {
            prefs.SetString(HeavyShieldSaveSchema.Key, json);
            if (!contents.ContainsKey(HeavyShieldSaveSchema.Key)
                || contents[HeavyShieldSaveSchema.Key] != json)
            { if (found) TryRestoreOld(prefs, old); reason = "readback"; return false; }
            owner.KeyPreflighted = true;
            owner.ExpectedRaw = json;
            // The draft is an isolated codec clone. The whole native Prepare
            // finalizer, after srzEntries copying, decides whether to publish it.
            prepared = draft;
            return true;
        }
        catch { if (found) TryRestoreOld(prefs, old); reason = "set"; return false; }
    }

    private static void ActivateBoundSoldiers(HeavyShieldIdentity.Session s)
    {
        if (s == null || s.Unknown || s.StageFault || !HeavyShieldRuntime.CarrierPreflightReady) return;
        int count = 0;
        foreach (var claim in s.Claims.Values)
        {
            if (claim.Phase != HeavyShieldSavedClaimPhase.Soldier || ++count > HeavyShieldSaveSchema.MaxClaimsPerIsland) continue;
            if (claim.NativeDeathProven || claim.NativeDemotionProven
                || ((claim.Combat.RetirementUnknown || claim.Combat.PendingBreak) && !claim.InitialActivationPending)
                || HeavyShieldRuntime.IsCarrierActive(claim.Handle)) continue;
            if (HeavyShieldRuntime.Clock < claim.NextActivationAt) continue;
            try
            {
                var root = claim.RootObject;
                if (root == null || !root.activeInHierarchy) { Freeze(s, reason: "activate-root-inactive"); return; }
                var archer = root.GetComponent<Archer>();
                if (archer == null || !HeavyShieldIdentity.ValidateCareer(claim.Handle))
                { Freeze(s, reason: "activate-invalid-career"); return; }
                var result = HeavyShieldRuntime.TryAttachCarrier(archer, claim.Handle, claim.Combat);
                if (result == HeavyShieldRuntime.AttachResult.Deferred)
                { claim.NextActivationAt = HeavyShieldRuntime.Clock + 0.2f; continue; }
                claim.InitialActivationPending = false;
                claim.NextActivationAt = 0f;
                if (result != HeavyShieldRuntime.AttachResult.Attached) { Freeze(s, reason: "activate-attach-failed"); return; }
            }
            catch (Exception ex) { Freeze(s, reason: "activate-ex:" + ex.GetType().Name); return; }
        }
    }

    private static bool NativeCopyContainsExactKey(PrefsSaveData prefs, string raw)
    {
        var entries = prefs.srzEntries;
        if (entries == null) return false;
        int count = 0;
        foreach (var entry in entries)
#if MONO
            if (entry.key == HeavyShieldSaveSchema.Key)
#else
            if (entry != null && entry.key == HeavyShieldSaveSchema.Key)
#endif
            {
                if (++count != 1 || entry.val != raw) return false;
            }
        return count == 1;
    }

    private static void TryRestoreOld(PrefsSaveData prefs, string old)
    { try { if (old != null) prefs.SetString(HeavyShieldSaveSchema.Key, old); } catch { } }

    private static HeavyShieldSavedCampaign FindCampaign(HeavyShieldSaveDocument document, string guid)
    {
        if (document?.Campaigns == null) return null;
        foreach (var campaign in document.Campaigns) if (campaign.Guid == guid) return campaign;
        return null;
    }

    private static HeavyShieldSavedIsland FindIsland(HeavyShieldSavedCampaign campaign, int challenge, int land)
    {
        if (campaign?.Islands == null) return null;
        foreach (var island in campaign.Islands)
            if (island.Challenge == challenge && island.Land == land) return island;
        return null;
    }

    // A whole immutable Prepared campaign must dominate every stage of its
    // own GUID. Different islands may retain different monotonic revisions;
    // they do not need to share the event number of the most recent capture.
    internal static bool CampaignRestorePending(HeavyShieldIdentity.Session s)
    {
        var owner = _global;
        if (s == null || owner == null || owner.Closed || owner.Global != s.Global
            || owner.Generation != s.OwnerGeneration) return false;
        foreach (var stage in owner.StagedVersions)
            if (stage.Key.Guid == s.Guid && (!owner.PreparedVersions.TryGetValue(stage.Key, out long prepared)
                || prepared < stage.Value)) return true;
        return false;
    }

    // Same GUID + native instance is the lineage. Slots only serialize order.
    // A newer staged island masks startup even when unprepared/mismatched;
    // only a matching successfully prepared version can restore as Staged.
    private static HeavyShieldSnapshotResolution ResolveBoundIsland(GlobalBinding owner,
        HeavyShieldIdentity.Session s, string hash, string canonicalHash, IslandSaveData exactIsland,
        string raw, out HeavyShieldSavedIsland island,
        out HeavyShieldIdentityPhase sourcePhase)
    {
        var campaign = FindCampaign(owner.Prepared, s.Guid);
        island = null;
        sourcePhase = HeavyShieldIdentityPhase.Unavailable;
        bool pending = CampaignRestorePending(s);
        bool stagedCampaign = false;
        foreach (var stage in owner.StagedVersions)
            if (stage.Key.Guid == s.Guid) { stagedCampaign = true; break; }
        if (pending)
        {
            // Quarantine retains the newest paid responsibility, but cannot
            // authorize a role or quote another charge from this draft.
            campaign = FindCampaign(owner.Staged, s.Guid);
            island = FindIsland(campaign, s.Challenge, s.Land);
        }
        else if (campaign != null)
            island = FindIsland(campaign, s.Challenge, s.Land);
        else if (owner.LoadedByNative.TryGetValue(s.Campaign, out var native)
            && native.Guid == s.Guid)
            island = FindIsland(native, s.Challenge, s.Land);
        try
        {
            var prefs = GlobalSaveData._loaded?.prefs;
            if (owner.KeyRead == HeavyShieldNativeKeyRead.Failed || prefs == null
                || prefs.Pointer != owner.Prefs || prefs.contents == null)
                return HeavyShieldSnapshotResolution.Unknown;
            bool found = prefs.contents.ContainsKey(HeavyShieldSaveSchema.Key);
            if (owner.ExpectedRaw != null && (!found || prefs.contents[HeavyShieldSaveSchema.Key] != owner.ExpectedRaw))
            {
                return HeavyShieldSnapshotResolution.Unknown;
            }
            if (pending) return HeavyShieldSnapshotResolution.Unknown;
            if (stagedCampaign)
            {
                sourcePhase = HeavyShieldIdentityPhase.Staged;
            }
            else if (island != null) sourcePhase = HeavyShieldIdentityPhase.Loaded;
            else
            {
                bool evidence = FindCampaign(owner.Staged, s.Guid) != null || owner.PaidEvidence.Contains(s.Guid) || s.Claims.Count != 0
                    || s.Pending.Count != 0 || s.Completed.Count != 0;

                return owner.KeyRead == HeavyShieldNativeKeyRead.ConfirmedMissing && !evidence
                    ? HeavyShieldSnapshotResolution.ConfirmedFresh : HeavyShieldSnapshotResolution.Unknown;
            }

            if (island == null) return HeavyShieldSnapshotResolution.Unknown;
            bool exact = island.HashKind == HeavyShieldSnapshotFingerprint.CanonicalKind
                ? island.SnapshotHash == canonicalHash
                : island.HashKind == HeavyShieldSnapshotFingerprint.LegacyKind
                    && (island.SnapshotHash == hash
                        || HeavyShieldNativeLoadProof.TryMatch(GlobalSaveData._loaded, owner.OriginalRaw,
                            s.Slot, s.Guid, s.Challenge, s.Land, island.SnapshotHash, canonicalHash));
            if (!exact && island.HashKind == HeavyShieldSnapshotFingerprint.CanonicalKind
                && s.Land > 0 && exactIsland.land == s.Land)
            {
                // A raw0 first save is hashed under the real slot's domain.
                // Cold-load normalization changes only the JSON land field.
                string projected = HeavyShieldSnapshotFingerprint.HashProjectedLandZero(
                    s.Guid, s.Challenge, s.Land, raw);
                exact = projected != null && island.SnapshotHash == projected;
            }
            if (!exact)
            {
                string st = island.SnapshotHash?.Length >= 8 ? island.SnapshotHash.Substring(0, 8) : (island.SnapshotHash ?? "null");
                string ca = canonicalHash?.Length >= 8 ? canonicalHash.Substring(0, 8) : (canonicalHash ?? "null");
                NoteDiag($"resolve-mismatch:{s.Land}", $"resolve-mismatch land={s.Land} hk={island.HashKind} stored={st} calc={ca} claims={island.Claims.Count}");
            }
            return exact ? HeavyShieldSnapshotResolution.Exact : HeavyShieldSnapshotResolution.Unknown;
        }
        catch { return HeavyShieldSnapshotResolution.Unknown; }
    }

    // ---------- first-connect baseline enrollment (issue 167) ----------
    // The authoritative no-purchase proof: every campaign copy and the live
    // session must carry no mold/extra receipt and no claim anywhere. TryValidate
    // already forces every claim/extra to depend on MoldReceipt, so this is exact
    // inside the mod-owned durable document; it deliberately does not claim any
    // proof about unrecorded history.

    private static bool CanProveNeverPaid(GlobalBinding owner, HeavyShieldIdentity.Session s)
    {
        if (owner == null || s == null || HasLivePaidEvidence(s)) return false;
        if (PurchaseRecorded(FindCampaign(owner.Loaded, s.Guid))) return false;
        if (PurchaseRecorded(FindCampaign(owner.Prepared, s.Guid))) return false;
        if (PurchaseRecorded(FindCampaign(owner.Staged, s.Guid))) return false;
        return !PurchaseRecorded(LoadedCopy(owner, s));
    }

    private static bool HasLivePaidEvidence(HeavyShieldIdentity.Session s)
        => s.Claims.Count != 0 || s.Pending.Count != 0 || s.Completed.Count != 0
           || s.MoldReceipt != null || s.LeftExtraReceipt != null || s.RightExtraReceipt != null;

    private static bool PurchaseRecorded(HeavyShieldSavedCampaign campaign)
    {
        if (campaign == null) return false;
        if (campaign.MoldReceipt != null || campaign.LeftExtraReceipt != null
            || campaign.RightExtraReceipt != null) return true;
        if (campaign.Islands != null)
            foreach (var island in campaign.Islands)
                if (island != null && (island.MoldReceipt != null || island.LeftExtraReceipt != null
                    || island.RightExtraReceipt != null || island.Claims?.Count > 0)) return true;
        return false;
    }

    private static HeavyShieldSavedCampaign LoadedCopy(GlobalBinding owner, HeavyShieldIdentity.Session s)
    {
        if (owner == null || s == null) return null;
        return owner.LoadedByNative.TryGetValue(s.Campaign, out var native) && native.Guid == s.Guid
            ? native : null;
    }

    private static bool HasKnownIslandRow(GlobalBinding owner, HeavyShieldIdentity.Session s, int land)
        => FindIsland(FindCampaign(owner.Loaded, s.Guid), s.Challenge, land) != null
            || FindIsland(FindCampaign(owner.Prepared, s.Guid), s.Challenge, land) != null
            || FindIsland(FindCampaign(owner.Staged, s.Guid), s.Challenge, land) != null
            || FindIsland(LoadedCopy(owner, s), s.Challenge, land) != null;

    private static HeavyShieldSavedCampaign[] CampaignCopies(GlobalBinding owner,
        HeavyShieldIdentity.Session s) => new[]
    {
        FindCampaign(owner.Loaded, s.Guid), FindCampaign(owner.Prepared, s.Guid),
        FindCampaign(owner.Staged, s.Guid), LoadedCopy(owner, s),
    };

    private static bool HasLegacyRows(HeavyShieldSavedCampaign[] copies)
    {
        foreach (var campaign in copies)
            if (campaign?.Islands != null)
                foreach (var row in campaign.Islands)
                    if (row.HashKind == HeavyShieldSnapshotFingerprint.LegacyKind) return true;
        return false;
    }

    // Captures row existence, every row field and campaign-level entitlements.
    // Commit compares a fresh digest before cloning; no raw document is retained.
    private static string CopiesDigest(HeavyShieldSavedCampaign[] copies)
#if NETSTANDARD2_1
        => MonoBclCompat.ToHexString(MonoBclCompat.HashSha256(Encoding.UTF8.GetBytes(
#else
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
#endif
            JsonSerializer.Serialize(copies)))).ToLowerInvariant();

    // Load prefix: freeze the candidate; write nothing here. Once the unpaid proof
    // holds, the first-connect responsibility is established immediately; every
    // later early return keeps it until an explicit NoEnrollmentNeeded or a
    // successful commit releases it.
    private static void TryCaptureEnrollment(GlobalBinding owner, HeavyShieldIdentity.Session s,
        IslandSaveData island, LoadCapture scope, HeavyShieldSnapshotResolution result)
    {
        try
        {
            if (owner == null || owner.Closed || s == null || island == null || scope == null) return;
            // Already paid or already barred states keep their original rules.
            if (s.StageFault || s.CaptureFaultRecoverable
                || s.Claims.Count != 0 || s.Pending.Count != 0 || s.Completed.Count != 0) return;
            if (owner.PaidEvidence.Contains(s.Guid) || CampaignRestorePending(s)) return;
            if (!CanProveNeverPaid(owner, s)) return;
            scope.EnrollmentRequired = true;
            var game = Managers.Inst?.game;
            var campaign = CampaignSaveData.current;
            bool contextOk = game != null && campaign != null && campaign.Pointer == s.Campaign
                && campaign.CurrentIsland != null && campaign.CurrentIsland.Pointer == island.Pointer
                && game.currentLand == island.land && island.land >= 0 && island.land == s.Land;
            bool currentMissing = contextOk && !HasKnownIslandRow(owner, s, island.land);
            var copies = CampaignCopies(owner, s);
            bool currentLegacy = contextOk
                && HeavyShieldEnrollment.OnlyUnpaidLegacyRows(copies, s.Challenge, island.land);
            bool allowLegacyUpgrade = contextOk && owner.KeyRead == HeavyShieldNativeKeyRead.Present
                && HasLegacyRows(copies)
                && (result != HeavyShieldSnapshotResolution.Unknown || currentMissing || currentLegacy);
            string copiesDigest = allowLegacyUpgrade ? CopiesDigest(copies) : null;
            if (contextOk)
            {
                if (result == HeavyShieldSnapshotResolution.Unknown)
                { if (!currentMissing && !allowLegacyUpgrade) return; }
                else if (result != HeavyShieldSnapshotResolution.Exact
                    && result != HeavyShieldSnapshotResolution.ConfirmedFresh) return;
            }
            var outcome = HeavyShieldEnrollment.TryFreezeRows(campaign, island, s.Guid, s.Challenge,
                copies, out var candidate, out _, allowLegacyUpgrade);
            if (outcome == HeavyShieldEnrollment.Outcome.NoEnrollmentNeeded)
            {
                // The bounded read proved there is nothing to register.
                scope.EnrollmentRequired = false;
                return;
            }
            if (outcome != HeavyShieldEnrollment.Outcome.Frozen
                || candidate == null || candidate.Rows.Count == 0) return;
            // Commit-token preconditions: key phase and the frozen context must be
            // exact; any divergence leaves the established responsibility standing.
            var loaded = GlobalSaveData._loaded;
            var prefs = loaded?.prefs;
            if (!contextOk || loaded == null || loaded.Pointer != owner.Global || prefs == null
                || prefs.Pointer != owner.Prefs || prefs.contents == null
                || loaded.currentCampaign != s.Slot || loaded.currentChallenge != s.Challenge) return;
            bool found = prefs.contents.ContainsKey(HeavyShieldSaveSchema.Key);
            string raw = found ? prefs.contents[HeavyShieldSaveSchema.Key] : null;
            if (owner.KeyRead == HeavyShieldNativeKeyRead.Present)
            {
                if (owner.ExpectedRaw == null || !found || raw != owner.ExpectedRaw) return;
            }
            else if (owner.KeyRead == HeavyShieldNativeKeyRead.ConfirmedMissing)
            {
                // A key inserted after a confirmed-missing bind is not this path.
                if (found || owner.ExpectedRaw != null || owner.KeyPreflighted) return;
            }
            else return;
            // The current member cannot be enrolled at this boundary (e.g. a
            // generation target or a never-played slot): the other frozen rows
            // still register, but the session stays barred until a correct
            // lifecycle registers the current island too.
            bool keepBlocked = (currentMissing || currentLegacy) && !candidate.IncludesCurrent;
            if (!TryValidateEnrollmentDraft(owner, s, candidate.Rows, allowLegacyUpgrade)) return;
            var capture = new EnrollmentCapture
            {
                Global = owner.Global, Prefs = owner.Prefs, Campaign = s.Campaign,
                Island = island.Pointer, OwnerGeneration = owner.Generation,
                World = s.World, Land = s.Land, Challenge = s.Challenge, Slot = s.Slot,
                Guid = s.Guid, KeyRead = owner.KeyRead, KeyRaw = raw,
                KeyPreflighted = owner.KeyPreflighted, CurrentMissing = currentMissing,
                IncludesCurrent = candidate.IncludesCurrent, KeepBlocked = keepBlocked,
                RequireCurrentSlot = true, AllowUnpaidLegacyUpgrade = allowLegacyUpgrade,
                CampaignCopiesDigest = copiesDigest,
            };
            capture.Rows.AddRange(candidate.Rows);
            scope.Enrollment = capture;
        }
        catch { }
    }

    private static bool TryCommitEnrollment(LoadCapture scope)
        => scope != null && CommitEnrollmentToken(_global, scope.Session, scope.Enrollment);

    private static bool MatchesConfirmedMissingEnrollmentKey(GlobalBinding owner, bool found, string raw)
        => owner.KeyRead == HeavyShieldNativeKeyRead.ConfirmedMissing
            && (owner.KeyPreflighted
                ? found && owner.ExpectedRaw != null && raw == owner.ExpectedRaw
                : !found && owner.ExpectedRaw == null);

    // Shared commit gate for both first-connect boundaries (native island pop and
    // verified new generation). The frozen rows are applied to a clone; the staged
    // state is assigned once, only if every condition still holds.
    private static bool GenerationOriginExact(GlobalBinding owner,
        HeavyShieldIdentity.Session draft, HeavyShieldIdentity.Session origin)
    {
        if (owner == null || draft == null || origin == null) return false;
        if (!ReferenceEquals(HeavyShieldIdentity.Current, origin)) return false;
        if (!owner.Sessions.TryGetValue(origin.Campaign, out var installed)
            || !ReferenceEquals(installed, origin)) return false;
        if (origin.Global != owner.Global || origin.OwnerGeneration != owner.Generation)
            return false;
        return draft.Global == origin.Global && draft.Campaign == origin.Campaign
            && draft.OwnerGeneration == origin.OwnerGeneration && draft.Guid == origin.Guid
            && draft.Slot == origin.Slot && draft.Challenge == origin.Challenge;
    }

    private static bool CommitEnrollmentToken(GlobalBinding owner, HeavyShieldIdentity.Session s,
        EnrollmentCapture token, HeavyShieldIdentity.Session originSession = null)
    {
        try
        {
            if (token == null || owner == null || s == null || owner.Closed) return false;
            if (owner.Generation != token.OwnerGeneration || owner.Global != token.Global
                || owner.Prefs != token.Prefs) return false;
            var loaded = GlobalSaveData._loaded;
            if (loaded == null || loaded.Pointer != token.Global) return false;
            if (originSession == null)
            {
                if (!ReferenceEquals(HeavyShieldIdentity.Current, s)) return false;
            }
            else if (!GenerationOriginExact(owner, s, originSession)) return false;
            var prefs = loaded.prefs;
            if (prefs == null || prefs.Pointer != token.Prefs || prefs.contents == null) return false;
            bool found = prefs.contents.ContainsKey(HeavyShieldSaveSchema.Key);
            if (token.KeyRead == HeavyShieldNativeKeyRead.Present)
            { if (!found || prefs.contents[HeavyShieldSaveSchema.Key] != token.KeyRaw) return false; }
            else if (token.KeyRead == HeavyShieldNativeKeyRead.ConfirmedMissing)
            {
                string raw = found ? prefs.contents[HeavyShieldSaveSchema.Key] : null;
                if (owner.KeyPreflighted != token.KeyPreflighted || owner.ExpectedRaw != token.KeyRaw
                    || raw != token.KeyRaw || !MatchesConfirmedMissingEnrollmentKey(owner, found, raw))
                    return false;
            }
            else return false;
            if (s.Campaign != token.Campaign || s.Guid != token.Guid || s.Slot != token.Slot
                || s.Challenge != token.Challenge || s.Land != token.Land) return false;
            // Prefix-frozen world identity: a same-owner refresh by TickBinding must
            // not launder a world replacement.
            if (token.World == 0 || s.World != token.World || WorldKey() != token.World) return false;
            if (s.StageFault || s.CaptureFaultRecoverable
                || s.Claims.Count != 0 || s.Pending.Count != 0 || s.Completed.Count != 0) return false;
            if (owner.PaidEvidence.Contains(s.Guid) || CampaignRestorePending(s)) return false;
            if (loaded.currentCampaign != s.Slot || loaded.currentChallenge != s.Challenge) return false;
            if (!CanProveNeverPaid(owner, s)) return false;
            if (token.AllowUnpaidLegacyUpgrade && (token.CampaignCopiesDigest == null
                || token.CampaignCopiesDigest != CopiesDigest(CampaignCopies(owner, s)))) return false;
            var campaign = CampaignSaveData.current;
            var game = Managers.Inst?.game;
            if (campaign == null || game == null || campaign.Pointer != token.Campaign
                || campaign.CurrentIsland == null || campaign.CurrentIsland.Pointer != token.Island
                || game.currentLand != token.Land) return false;
            if (token.RequireCurrentSlot)
            {
                if (!HeavyShieldEnrollment.TryCurrentSlot(campaign, campaign.CurrentIsland, out int currentSlot)
                    || currentSlot != token.Land) return false;
            }
            else
            {
                // Generation token: the unique member position is the authority;
                // raw land0 and the normalized own slot are both acceptable.
                if (!HeavyShieldEnrollment.TryUniqueSlot(campaign, campaign.CurrentIsland, out int currentSlot)
                    || currentSlot != token.Land) return false;
                int currentLand = campaign.CurrentIsland.land;
                if (currentLand != 0 && currentLand != token.Land) return false;
            }
            if (!HeavyShieldEnrollment.TryVerifyRows(campaign, campaign.CurrentIsland, s.Guid,
                    s.Challenge, token.Rows, out _)) return false;
            if (!HeavyShieldSaveCodec.TrySerialize(owner.Staged, out string json, out _)
                || !HeavyShieldSaveCodec.TryParse(json, out var draft, out _)) return false;
            if (!ApplyEnrollmentRows(draft, s, token.Rows, out bool changed,
                    token.AllowUnpaidLegacyUpgrade) || !changed) return false;
            if (!HeavyShieldSaveCodec.TrySerialize(draft, out _, out _)) return false;
            owner.Staged = draft;
            long version = ++owner.NextStage;
            foreach (var row in token.Rows)
                owner.StagedVersions[(s.Guid, s.Challenge, row.Land)] = version;
            return true;
        }
        catch { return false; }
    }

    // Verified new-generation boundary variant: capture and commit in one call at
    // the already-verified lifecycle point. Returns true only for an explicit paid
    // record (original rules), a bounded read that proves nothing to register, or
    // a successful commit; every context/read/key failure returns false so the
    // caller keeps the first purchase closed until a correct lifecycle completes
    // the responsibility. The outer catch never reports success.
    private static bool TryEnrollGenerationBaseline(HeavyShieldIdentity.Session s,
        IslandSaveData island, CampaignSaveData campaign, int generationSlot,
        HeavyShieldIdentity.Session origin)
    {
        try
        {
            var owner = _global;
            if (owner == null || owner.Closed || s == null || island == null || campaign == null
                || generationSlot < 0 || s.Land != generationSlot
                || !GenerationOriginExact(owner, s, origin)) return false;
            // The generation token is the only caller allowed to treat the
            // unique member position as authority while the land field is raw.
            if (!HeavyShieldEnrollment.TryUniqueSlot(campaign, island, out int slot)
                || slot != generationSlot
                || (island.land != 0 && island.land != generationSlot)) return false;
            if (s.StageFault || s.CaptureFaultRecoverable
                || s.Pending.Count != 0 || s.Completed.Count != 0) return false;
            // An explicit legitimate paid record belongs to the original rules.
            if (!CanProveNeverPaid(owner, s) || !CanProveNeverPaid(owner, origin)
                || owner.PaidEvidence.Contains(s.Guid)) return true;
            if (s.Claims.Count != 0 || CampaignRestorePending(s)) return false;
            var copies = CampaignCopies(owner, s);
            bool allowLegacyUpgrade = owner.KeyRead == HeavyShieldNativeKeyRead.Present
                && HasLegacyRows(copies);
            string copiesDigest = allowLegacyUpgrade ? CopiesDigest(copies) : null;
            var outcome = HeavyShieldEnrollment.TryFreezeRows(campaign, island, s.Guid, s.Challenge,
                copies, out var candidate, out _, allowLegacyUpgrade, generationSlot);
            if (outcome == HeavyShieldEnrollment.Outcome.NoEnrollmentNeeded) return true;
            if (outcome != HeavyShieldEnrollment.Outcome.Frozen
                || candidate == null || candidate.Rows.Count == 0) return false;
            if (candidate.IncludesCurrent) return false;
            var loaded = GlobalSaveData._loaded;
            var prefs = loaded?.prefs;
            if (loaded == null || loaded.Pointer != owner.Global || prefs == null
                || prefs.Pointer != owner.Prefs || prefs.contents == null
                || loaded.currentCampaign != s.Slot || loaded.currentChallenge != s.Challenge) return false;
            bool found = prefs.contents.ContainsKey(HeavyShieldSaveSchema.Key);
            string raw = found ? prefs.contents[HeavyShieldSaveSchema.Key] : null;
            if (owner.KeyRead == HeavyShieldNativeKeyRead.Present)
            { if (owner.ExpectedRaw == null || !found || raw != owner.ExpectedRaw) return false; }
            else if (!MatchesConfirmedMissingEnrollmentKey(owner, found, raw)) return false;
            var token = new EnrollmentCapture
            {
                Global = owner.Global, Prefs = owner.Prefs, Campaign = s.Campaign,
                Island = island.Pointer, OwnerGeneration = owner.Generation,
                World = s.World, Land = s.Land, Challenge = s.Challenge, Slot = s.Slot,
                Guid = s.Guid, KeyRead = owner.KeyRead, KeyRaw = raw,
                KeyPreflighted = owner.KeyPreflighted, CurrentMissing = true,
                RequireCurrentSlot = false, AllowUnpaidLegacyUpgrade = allowLegacyUpgrade,
                CampaignCopiesDigest = copiesDigest,
            };
            token.Rows.AddRange(candidate.Rows);
            return CommitEnrollmentToken(owner, s, token, origin);
        }
        catch { return false; }
    }

    // Adds missing rows to a cloned draft. Explicit upgrades may replace a
    // legacy row only after every campaign copy proves no paid rights and its
    // frozen preimage still matches. Other existing rows must match unchanged;
    // every other campaign stays untouched.
    private static bool ApplyEnrollmentRows(HeavyShieldSaveDocument draft,
        HeavyShieldIdentity.Session s, List<HeavyShieldEnrollment.Row> rows, out bool changed,
        bool allowUnpaidLegacyUpgrade = false)
    {
        changed = false;
        if (draft == null || s == null || rows == null || rows.Count == 0) return false;
        var campaign = FindCampaign(draft, s.Guid);
        if (campaign == null)
        {
            campaign = new HeavyShieldSavedCampaign { Guid = s.Guid, Slot = s.Slot };
            draft.Campaigns.Add(campaign);
        }
        foreach (var row in rows)
        {
            HeavyShieldSavedIsland existing = null;
            foreach (var island in campaign.Islands)
                if (island.Challenge == s.Challenge && island.Land == row.Land)
                { existing = island; break; }
            if (existing != null)
            {
                if (row.ReplacingLegacy)
                {
                    if (!allowUnpaidLegacyUpgrade
                        || existing.HashKind != HeavyShieldSnapshotFingerprint.LegacyKind
                        || existing.Claims == null || existing.Claims.Count != 0
                        || existing.MoldReceipt != null || existing.LeftExtraReceipt != null
                        || existing.RightExtraReceipt != null
                        || existing.SnapshotHash != row.PreviousHash) return false;
                    existing.SnapshotHash = row.SnapshotHash;
                    existing.HashKind = HeavyShieldSnapshotFingerprint.CanonicalKind;
                    changed = true;
                    continue;
                }
                if (existing.HashKind != HeavyShieldSnapshotFingerprint.CanonicalKind
                    || existing.SnapshotHash != row.SnapshotHash) return false;
                continue;
            }
            campaign.Islands.Add(new HeavyShieldSavedIsland
            { Challenge = s.Challenge, Land = row.Land, SnapshotHash = row.SnapshotHash,
                HashKind = HeavyShieldSnapshotFingerprint.CanonicalKind });
            changed = true;
        }
        return true;
    }

    private static bool TryValidateEnrollmentDraft(GlobalBinding owner, HeavyShieldIdentity.Session s,
        List<HeavyShieldEnrollment.Row> rows, bool allowUnpaidLegacyUpgrade = false)
    {
        if (owner?.Staged == null) return false;
        if (!HeavyShieldSaveCodec.TrySerialize(owner.Staged, out string json, out _)
            || !HeavyShieldSaveCodec.TryParse(json, out var draft, out _)) return false;
        if (!ApplyEnrollmentRows(draft, s, rows, out _, allowUnpaidLegacyUpgrade)) return false;
        return HeavyShieldSaveCodec.TrySerialize(draft, out _, out _);
    }

    private static HeavyShieldSaveDocument Clone(HeavyShieldSaveDocument source)
    {
        if (!HeavyShieldSaveCodec.TrySerialize(source, out string json, out _)
            || !HeavyShieldSaveCodec.TryParse(json, out var clone, out _)) return null;
        return clone;
    }

    private static bool SameScene(SaveCapture scope)
    {
        try
        {
            var loaded = GlobalSaveData._loaded;
            var campaign = CampaignSaveData.current;
            var managers = Managers.Inst;
            return loaded != null && loaded.Pointer == scope.Global
                && campaign != null && campaign.Pointer == scope.Campaign
                && loaded.currentCampaign == scope.Slot && loaded.currentChallenge == scope.Challenge
                && managers?.game != null && managers.game.Pointer == scope.Game
                && managers.game.currentLand == scope.Land
                && managers.world != null && managers.world.Pointer == scope.World
                && managers.world.gameLayer != null
                && managers.world.gameLayer.Pointer == scope.Layer;
        }
        catch { return false; }
    }

    private static long WorldKey()
    {
        try { return Managers.Inst?.world?.gameLayer?.Pointer.ToInt64() ?? 0; }
        catch { return 0; }
    }

    private static void Freeze(HeavyShieldIdentity.Session s, bool recoverableCapture = false, string reason = null)
    {
        if (s == null) return;
        bool prevUnknown = s.Unknown;
        s.CaptureFaultRecoverable = recoverableCapture
            && (!prevUnknown || s.CaptureFaultRecoverable);
        s.StageFault = true;
        s.Unknown = true;
        if (reason != null)
            NoteDiag("freeze:" + reason + ":" + s.Land,
                $"freeze reason={reason} land={s.Land} rec={recoverableCapture} prevUnknown={prevUnknown} claims={s.Claims.Count}");
    }

    private static void FreezeAll(GlobalBinding owner, string reason = null)
    { foreach (var s in owner.Sessions.Values) Freeze(s, reason: reason); }

}

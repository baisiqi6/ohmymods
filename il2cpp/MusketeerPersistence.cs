using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
#if !ANDROID
using ModDataPaths = BepInEx.Paths;
#endif
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

// Island sidecar bridge for paid musketeer careers. Four native boundaries are reused (all long
// methods already targeted elsewhere in this mod): IslandSaveData.Save/GetID,
// IslandSaveData.TryPopObjectsToScene/TryCreateOrFind and CampaignSaveData.ApplyToScene for a
// confirmed new generation. Career snapshots now stage in a native Prefs key so the game and
// identity travel in the same compressed payload. The legacy sidecar is a migration source;
// only a verified accepted native file may produce its mirror and paired backup.
//
// A record's persisted NativeId is only ever written from a capture witnessed during that same
// native save (GetID on the exact root that career is bound to). Unproven holders are persisted
// as reservations without an id: a stale id can never bind a paid career to a recycled pool
// instance (native ids are name + Unity instance id, which pool reuse recycles).
internal static class MusketeerPersistence
{
    private static SaveCapture _save;
    private static LoadCapture _load;

    internal static Func<Archer, bool> OmitEmbarkedSamuraiOnSaveHook;
    internal static Action<int, int, int> SavedIslandHook;
    internal static SaveCapture CurrentSaveCapture => _save;

    internal static string ArchivePath => Path.Combine(ModDataPaths.ConfigPath, "KingdomEnhancedMod", "ModSave", "musketeer-identities.v2.json");

    internal static MusketeerArchiveStore.ReadResult ReadArchive() => MusketeerNativeSave.ReadArchive();

    internal sealed class Resolution
    {
        internal string Epoch;
        internal string Kind = "none";
        internal string MatchHash;
        internal bool Unresolved;
        internal bool NewEpoch;
        internal bool HasBaseline;
        internal bool GenerationPending;
        internal List<MusketeerCareer> Records = new();
    }

    // Fail-closed context/epoch resolution. Exact snapshot matches come only from this context's
    // own epochs; an unknown native snapshot with paid history is preserved as reservations and
    // blocks new charges instead of guessing an owner or writing a fabricated baseline.
    // trustedSlot is only supplied by a caller that already proved the exact owner + unique
    // positional slot (LoadCapture / indexed physical proof). Every other caller stays exact-only:
    // no raw value or arbitrary integer can buy the land 0 compatibility projection.
    internal static Resolution Resolve(MusketeerArchive archive, string contextKey, string rawJson, bool generationPending, int trustedSlot = -1)
    {
        var result = new Resolution();
        if (archive == null || !MusketeerArchive.HashValid(contextKey)) return result;
        if (generationPending) { result.Kind = "generation-pending"; result.GenerationPending = true; return result; }
        bool known = archive.TryGetContext(contextKey, out var context);
        if (rawJson == null)
        {
            if (!known) { result.Kind = "await-context"; return result; }
            result.Epoch = context.Active; result.Kind = "await-baseline";
            result.Records = archive.LatestReservations(context.Active);
            result.HasBaseline = archive.Baselines.ContainsKey(context.Active);
            result.Unresolved = result.Records.Count > 0;
            return result;
        }
        var matches = Collect(archive, contextKey, context, rawJson, trustedSlot);
        if (matches.Count > 0)
        {
            if (!Agree(matches)) return Quarantine(archive, matches, "conflict");
            var match = Pick(archive, matches);
            string exactHash;
            try { exactHash = MusketeerArchive.IslandHash(rawJson, match.Scope); }
            catch (Exception) { exactHash = null; }
            // "preimage" is the bounded compatibility match; both preserve the stored old hash.
            result.Kind = string.Equals(exactHash, match.Snapshot.Hash, StringComparison.Ordinal) ? "exact" : "preimage";
            result.Epoch = match.Scope;
            result.MatchHash = match.Snapshot.Hash;
            result.Records = match.Snapshot.Records.Select(x => x.Copy()).ToList();
            result.HasBaseline = archive.Baselines.TryGetValue(match.Scope, out string baseline) && baseline == match.Snapshot.Hash;
            result.NewEpoch = context == null || !context.Epochs.Contains(match.Scope);
            return result;
        }
        if (known)
        {
            var reserved = archive.LatestReservations(context.Active);
            if (reserved.Count > 0)
            {
                // Native advanced without a witnessed snapshot: preserve the paid history and
                // block charges; never assign it to a live object by position or by stale id.
                result.Kind = "unknown-paid"; result.Unresolved = true;
                result.Epoch = null; result.Records = reserved;
                return result;
            }
            // Nothing to protect: the active epoch may confirm this (empty) native snapshot.
            result.Kind = "unknown-empty"; result.Epoch = context.Active;
            result.HasBaseline = archive.Baselines.ContainsKey(context.Active);
            return result;
        }
        result.Kind = "fresh"; result.Epoch = MusketeerArchive.NewScope();
        result.NewEpoch = true;
        return result;
    }

    private sealed class Match
    {
        internal string Scope;
        internal MusketeerSnapshot Snapshot;
    }

    // Collects the complete exact + preimage history of every eligible epoch before anything is
    // selected: an exact hit never short-circuits a conflicting preimage (and vice versa).
    // HistoricalOnly / compensation exclusions stay exactly as they were.
    private static List<Match> Collect(MusketeerArchive archive, string contextKey, MusketeerContext context, string rawJson, int trustedSlot)
    {
        var result = new List<Match>();
        if (context == null) return result;
        foreach (string epoch in context.Epochs)
        {
            // A manually compensated source is retained for audit/rollback, not a second
            // claim on the live world when an old hash happens to return.
            if (archive.HistoricalOnly(contextKey, epoch) || MusketeerLegacyCompensationRuntime.ExcludesSourceEpoch(contextKey, epoch)) continue;
            string hash;
            try { hash = MusketeerArchive.IslandHash(rawJson, epoch); }
            catch (Exception) { continue; }   // unusable native JSON cannot match any stored snapshot
            AddMatch(result, archive, epoch, hash);
            if (trustedSlot <= 0) continue;
            string preimage = MusketeerArchive.IslandHashPreimage(rawJson, epoch, trustedSlot);
            if (preimage != null && !string.Equals(preimage, hash, StringComparison.Ordinal))
                AddMatch(result, archive, epoch, preimage);
        }
        return result;
    }

    private static void AddMatch(List<Match> matches, MusketeerArchive archive, string epoch, string hash)
    {
        if (!archive.TryGet(epoch, hash, out var snapshot)) return;
        if (matches.Exists(x => x.Scope == epoch && x.Snapshot.Hash == snapshot.Hash)) return;
        matches.Add(new Match { Scope = epoch, Snapshot = snapshot });
    }

    private static bool Agree(List<Match> matches) => matches.All(x => MusketeerArchive.Same(matches[0].Snapshot.Records, x.Snapshot.Records));

    private static Resolution Quarantine(MusketeerArchive archive, List<Match> matches, string kind)
    {
        var result = new Resolution { Kind = kind, Unresolved = true };
        foreach (var match in matches)
            foreach (var record in archive.LatestReservations(match.Scope))
                if (!result.Records.Exists(x => x.Id == record.Id)) result.Records.Add(record);
        return result;
    }

    // Baseline-pinned scope first (a rollback keeps pointing at the native snapshot it confirmed),
    // then ordinal order; never "newest wins" on a conflicting history.
    private static Match Pick(MusketeerArchive archive, List<Match> matches)
    {
        var ordered = matches.OrderBy(x => x.Scope, StringComparer.Ordinal).ToList();
        foreach (var match in ordered)
            if (archive.Baselines.TryGetValue(match.Scope, out string baseline) && baseline == match.Snapshot.Hash) return match;
        return ordered[0];
    }

    internal static MusketeerIdentity.IslandState CreateState(string contextKey, long world, string rawJson, bool generationPending, int trustedSlot = -1)
    {
        var disk = ReadArchive();
        var state = new MusketeerIdentity.IslandState { ContextKey = contextKey, World = world, Ready = true, ReadOnly = !disk.Writable };
        if (disk.Archive == null) return state;
        var resolution = Resolve(disk.Archive, contextKey, rawJson, generationPending, trustedSlot);
        state.Epoch = resolution.Epoch;
        state.MatchKind = resolution.Kind;
        state.MatchHash = resolution.MatchHash;
        state.NewEpoch = resolution.NewEpoch;
        state.Unresolved = resolution.Unresolved;
        state.HasBaseline = resolution.HasBaseline;
        state.GenerationPending = resolution.GenerationPending;
        foreach (var record in resolution.Records) MusketeerIdentity.AddCareer(state, record);
        if (!resolution.Unresolved && resolution.MatchHash != null
            && (resolution.Kind == "exact" || resolution.Kind == "preimage"))
            MusketeerNativeSave.SeedProof(contextKey, resolution.Epoch, resolution.MatchHash);
        return state;
    }

    // Stage the exact captured checkpoint in native Prefs. This does not commit a separate file:
    // a physical writer must validate this checkpoint against its actual outgoing game payload.
    internal static bool Commit(MusketeerIdentity.IslandState state, Func<MusketeerArchiveStore.ReadResult, bool> mutate, string hash)
    {
        if (state == null || state.ContextKey == null || state.Epoch == null) return false;
        var disk = ReadArchive();
        if (!disk.Writable || disk.Archive == null) return false;
        if (!mutate(disk)) return false;
        if (!disk.Archive.EnsureContext(state.ContextKey, state.Epoch, state.NewEpoch)) return false;
        if (!MusketeerNativeSave.Stage(state.ContextKey, state.Epoch, hash, disk, disk.Archive)) return false;
        state.NewEpoch = false;
        return true;
    }

    internal static bool PrepareLegacyCompensation(MusketeerIdentity.IslandState old, string rawJson,
        MusketeerLegacyCompensationPlan plan, IReadOnlyList<Guid> grants,
        out MusketeerIdentity.IslandState prepared, out MusketeerLegacyCompensationReceipt pending, out string reason)
    {
        prepared = null; pending = null; reason = "legacy-source-state";
        if (plan == null || plan.Units != 8) { reason = "legacy-current-authorization-is-eight"; return false; }
        if (old == null || !old.Ready || old.ReadOnly || !old.Unresolved || old.MatchKind != "unknown-paid"
            || old.Epoch != null || old.GenerationPending || !ReferenceEquals(old, MusketeerIdentity.Current)
            || !MusketeerAccess.TrackAllowed || IslandSaveData.isSavingGame || string.IsNullOrEmpty(rawJson)) return false;
        var disk = ReadArchive();
        if (!disk.Writable || disk.Status != MusketeerArchiveStore.State.Valid || disk.Original == null || disk.Archive == null
            || !disk.Archive.TryGetContext(old.ContextKey, out var context)) return false;
#if NETSTANDARD2_1
        string sourceSha = MonoBclCompat.ToHexString(MonoBclCompat.HashSha256(disk.Original)).ToLowerInvariant();
#else
        string sourceSha = Convert.ToHexString(SHA256.HashData(disk.Original)).ToLowerInvariant();
#endif
        if (!MusketeerLegacyCompensationPolicy.MatchesSource(plan, old.ContextKey, context.Active, sourceSha,
            disk.Archive.LatestReservations(context.Active).Count)) return false;
        foreach (var receipt in disk.Archive.Compensations.Values)
            if (receipt.Plan.Context == old.ContextKey && receipt.Plan.SourceEpoch == context.Active)
            { reason = "legacy-already-compensated"; return false; }
        if (grants == null || grants.Any(id => disk.Archive.Scopes.Values.Any(list => list.Any(s => s.Records.Any(r => r.Id == id)))))
        { reason = "legacy-grant-already-existed"; return false; }
        string epoch = MusketeerArchive.NewScope();
        if (!MusketeerLegacyCompensationPolicy.TryCreatePending(plan, epoch, grants, out pending, out reason)) return false;
        string hash = MusketeerArchive.IslandHash(rawJson, epoch);
        if (!MusketeerNativeSave.BeginLegacyCompensation(plan.RequestId, old.ContextKey, epoch, grants, out reason)) return false;
        var next = new MusketeerIdentity.IslandState { ContextKey = old.ContextKey, Epoch = epoch, MatchKind = "legacy-compensation",
            World = old.World, Ready = true, NewEpoch = true, HasBaseline = true, CompensationPending = true,
            CompensationRequest = plan.RequestId };
        // No pending receipt is serialized. The live owner barrier makes this schema-2 bootstrap
        // unwriteable; schema 3 is introduced only by the successful real scene capture below.
        if (!Commit(next, read => read.Archive.ConfirmBaseline(epoch, hash, Array.Empty<MusketeerCareer>()), hash))
        {
            MusketeerNativeSave.CancelLegacyBeforeCapture(plan.RequestId, old.ContextKey, epoch, out _);
            reason = "legacy-bootstrap-stage"; return false;
        }
        MusketeerIdentity.InstallState(old.ContextKey, next);
        prepared = next; reason = null;
        return true;
    }

    private static bool CompleteLegacyRows(MusketeerIdentity.IslandState state, string json,
        IReadOnlyList<MusketeerCareer> rows, out MusketeerLegacyCompensationReceipt complete, out string reason)
    {
        complete = null; reason = null;
        if (!state.CompensationPending) return true;
        if (!MusketeerLegacyCompensationRuntime.TryGetPendingReceipt(state, out var pending))
        { reason = "legacy-pending-budget"; return false; }
        // Completion was already staged, but not yet accepted: subsequent normal captures may
        // update the scene hash; the immutable grant ledger is retained, not recomputed/re-issued.
        if (pending.Complete) { complete = pending; return true; }
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("objects", out var objects) || objects.ValueKind != JsonValueKind.Array)
        { reason = "legacy-scene-objects"; return false; }
        var captures = new List<MusketeerLegacyGrantCapture>(pending.GrantIds.Count);
        foreach (Guid id in pending.GrantIds)
        {
            var matches = rows.Where(r => r.Id == id).ToArray();
            if (matches.Length != 1) { reason = "legacy-capture-budget"; return false; }
            var row = matches[0]; int count = 0; string path = null;
            foreach (var obj in objects.EnumerateArray())
                if (obj.TryGetProperty("uniqueID", out var native) && native.ValueKind == JsonValueKind.String
                    && native.GetString() == row.NativeId)
                {
                    count++;
                    if (obj.TryGetProperty("prefabPath", out var prefab) && prefab.ValueKind == JsonValueKind.String) path = prefab.GetString();
                }
            captures.Add(new MusketeerLegacyGrantCapture(id, row.NativeId, row.Kind, path, count));
        }
        return MusketeerLegacyCompensationPolicy.TryComplete(pending, captures, out complete, out reason);
    }

    private static bool IsVirgin(IslandSaveData island)
    {
        try { return island != null && island.isNew && island.playTimeDays == 0.0; }
        catch { return false; }
    }

    private static bool IsActive(MusketeerIdentity.Career career)
    {
        try
        {
            var go = career.Kind == MusketeerCareer.KindUnit
                ? (career.Character != null ? career.Character.gameObject : null)
                : (career.Tool != null ? career.Tool.gameObject : null);
            return go != null && go.activeInHierarchy;
        }
        catch { return false; }
    }

    private static string Short(string value) => string.IsNullOrEmpty(value) || value.Length < 8 ? "" : value.Substring(0, 8);

    // The native save freezes the island object rows; GetID is called once per persisted root.
    // We capture which career each exact root belongs to, then refuse the whole sidecar write if
    // any expected marked row is missing, duplicated or ambiguous.
    internal sealed class SaveCapture
    {
        internal SaveCapture Previous;
        internal int Campaign, Land, Challenge;
        internal IslandSaveData Island;
        internal string ContextKey;
        internal bool Protected;
        internal bool Applied;
        internal string AppliedHash;
        internal IntPtr GlobalPointer, OwnerPointer;
        internal string File;
        internal int Slot = -1;
        internal bool WitnessRequired;
        internal long SourceWorld;   // world of the first successfully verified witness obligation
        private readonly Dictionary<string, MusketeerIdentity.Career> Owners = new(StringComparer.Ordinal);
        private readonly Dictionary<MusketeerIdentity.Career, string> Ids = new();
        internal bool Conflict;
#if VOYAGE_SAVE_DIAGNOSTICS && !ANDROID
        internal MusketeerVoyageSaveDiagnostics.Capture Diag;
        internal int DiagIdCount => Ids.Count;
#endif

        internal void Begin()
        {
            // Every legal Save entry freezes the exact global/file/event owner before any native
            // object row arrives; a later drift closes this capture instead of attaching the rows
            // to whatever happens to be current. -1 defers its island to the first GetID, an
            // explicit land keeps the original args source (including old/background islands).
            if (Land < -1) return;   // -2 and below keep the original rejection semantics
#if VOYAGE_SAVE_DIAGNOSTICS && !ANDROID
            Diag = MusketeerVoyageSaveDiagnostics.TryOpen(this);
#endif
            var global = GlobalSaveData.loaded;
            if (global == null) return;
            GlobalPointer = global.Pointer;
            File = GlobalSaveData.filename;
            var owner = MusketeerIdentity.CatalogOwner(global, Campaign, Challenge);
            OwnerPointer = owner != null ? owner.Pointer : IntPtr.Zero;
            if (owner == null) return;
            if (Land < 0) return;    // -1: the slot/key are proven by the first GetID
            if (!MusketeerIdentity.TryContextKey(Campaign, Challenge, Land, out string key)) return;
            Slot = Land;
            SetSource(key);
#if VOYAGE_SAVE_DIAGNOSTICS && !ANDROID
            MusketeerVoyageSaveDiagnostics.BeginSnapshot(Diag, "begin");
#endif
        }

        private void SetSource(string key)
        {
            ContextKey = key;
            Protected = MusketeerIdentity.Islands.TryGetValue(key, out var state) && state != null
                && state.Ready && state.Epoch != null && !state.GenerationPending;
            MusketeerNativeSave.NoteLegacySceneCapture(key);
        }

        // Read-only re-proof of the frozen source for every save shape. It never reads
        // CurrentlySavingIsland or isSavingGame (the native body may have cleared those before
        // Apply): only the captured exact island, the frozen global/file/event owner and the same
        // table slot/key are consulted. A non-home raw0 at any checkpoint latches the exact
        // generation witness obligation for the rest of this save; a later raw==slot never
        // releases it, and the reverse order (slot first, raw0 later) needs the same receipt.
        private bool TryFrozenSource(IslandSaveData island, out string contextKey)
        {
            contextKey = null;
            if (Land < -1 || island == null || OwnerPointer == IntPtr.Zero) return false;
            var global = GlobalSaveData.loaded;
            if (global == null || global.Pointer != GlobalPointer
                || !string.Equals(GlobalSaveData.filename, File, StringComparison.Ordinal)) return false;
            var owner = MusketeerIdentity.CatalogOwner(global, Campaign, Challenge);
            if (owner == null || owner.Pointer != OwnerPointer) return false;
            if (MusketeerIdentity.IslandSlot(owner, island, out int slot) != MusketeerIdentity.IslandSlotLookup.Ok) return false;
            if (Land >= 0 && slot != Land) return false;
            if (Slot >= 0 && slot != Slot) return false;
            if (slot != 0 && island.land == 0) WitnessRequired = true;
            if (WitnessRequired)
            {
                if (slot == 0) return false;
                long world = MusketeerIdentity.WorldKey();
                // The obligation belongs to the world where it was first proven. A new generation
                // receipt in another world (the once guard allows a different world) must not
                // continue this capture even though every current pointer/slot/context matches.
                if (SourceWorld != 0 && world != SourceWorld) return false;
                if (!MusketeerIdentity.TryGenerationWitness(global, owner, island, slot, world, out string witnessKey)) return false;
                if (!MusketeerIdentity.TryContextKey(Campaign, Challenge, slot, out contextKey)
                    || !string.Equals(contextKey, witnessKey, StringComparison.Ordinal)) return false;
                if (SourceWorld == 0) SourceWorld = world;
                Slot = slot;
                return true;
            }
            if (!MusketeerIdentity.TryContextKey(Campaign, Challenge, slot, out contextKey)) return false;
            Slot = slot;
            return true;
        }

        // Sticky: after any observed source mismatch the capture stays closed even if the
        // environment later happens to return to the old values.
        private bool LoseFrozenSource()
        {
            if (!Conflict) MusketeerIdentity.Log("save-source-lost", null);
            Conflict = true;
            return false;
        }

        internal void Capture(Persistent persistent, string id)
        {
#if VOYAGE_SAVE_DIAGNOSTICS && !ANDROID
            var diagObservation = MusketeerVoyageSaveDiagnostics.ObserveGetId(Diag, persistent, id);
#endif
            if (persistent == null || string.IsNullOrEmpty(id) || id.Length > MusketeerArchive.MaxNativeIdLength) return;
            // -1 is the only deferred sentinel; every other negative land is rejected outright.
            if (Land < -1) return;
            if (Conflict) return;
            // Every later GetID after the first capture re-proves the frozen source. A mismatch
            // observed here closes this capture permanently and never stages the captured rows.
            if (Island != null)
            {
                if (!TryFrozenSource(Island, out string frozenKey)
                    || !string.Equals(frozenKey, ContextKey, StringComparison.Ordinal))
                { LoseFrozenSource(); return; }
            }
            else
            {
                // The first GetID must observe exactly the frozen save source: the unique member of
                // the event owner's table at the explicit arg slot (or at its positional slot for
                // -1). Raw land may be 0 or that slot; any other island/owner is a source loss.
                var island = IslandSaveData.CurrentlySavingIsland;
                if (island == null || !IslandSaveData.isSavingGame) return;
                if (!TryFrozenSource(island, out string contextKey)) { LoseFrozenSource(); return; }
                Island = island; SetSource(contextKey);
#if VOYAGE_SAVE_DIAGNOSTICS && !ANDROID
                // land=-1 can only resolve its source here. This is a first-GetID baseline, never
                // presented as an earlier Begin sample.
                MusketeerVoyageSaveDiagnostics.BeginSnapshot(Diag, "first-getid");
#endif
            }
            if (!MusketeerIdentity.Islands.TryGetValue(ContextKey, out var state) || state == null || !state.Ready) return;
            var career = MusketeerIdentity.BoundAt(state, persistent.gameObject);
#if VOYAGE_SAVE_DIAGNOSTICS && !ANDROID
            MusketeerVoyageSaveDiagnostics.ObserveBind(Diag, diagObservation, career);
#endif
            if (career == null) return;
            if (Owners.TryGetValue(id, out var other) && !ReferenceEquals(other, career)) { Conflict = true; return; }
            if (Ids.TryGetValue(career, out string seen) && seen != id) { Conflict = true; return; }
            Owners[id] = career; Ids[career] = id;
#if VOYAGE_SAVE_DIAGNOSTICS && !ANDROID
            MusketeerVoyageSaveDiagnostics.ObserveMapped(Diag, diagObservation, career);
#endif
        }

        internal void Apply()
        {
            if (Applied || Conflict || Island == null || !MusketeerAccess.TrackAllowed) return;
            // The frozen source is re-proven once more before any Stage for every save shape.
            // Native may already have cleared CurrentlySavingIsland/isSavingGame; only the
            // captured island and the frozen global/file/owner/slot/key/witness are consulted.
            if (!TryFrozenSource(Island, out string frozenKey)
                || !string.Equals(frozenKey, ContextKey, StringComparison.Ordinal))
            { LoseFrozenSource(); return; }
            if (!MusketeerIdentity.Islands.TryGetValue(ContextKey, out var state) || state == null || !state.Ready) return;
            // An unknown native snapshot may never generate a fresh snapshot: the previous provable
            // origin is preserved untouched. A resolved epoch may still be written while unresolved
            // (that is how a load anomaly is normalized into honest reservations and self-heals).
            if (state.Epoch == null || state.GenerationPending) { MusketeerIdentity.Log("save-preserve-unresolved", null); return; }
            try
            {
                var rows = new List<MusketeerCareer>(state.Careers.Count);
                var liveIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var career in state.Careers)
                {
                    if (!MusketeerIdentity.ValidBinding(career)) { rows.Add(Reserved(career)); continue; }
                    if (!Ids.TryGetValue(career, out string id))
                    {
                        if (career.Archer != null && OmitEmbarkedSamuraiOnSaveHook?.Invoke(career.Archer) == true) continue;
                        // A temporarily hidden object is not persisted by the native save and is
                        // therefore not an expected row; an active one that missed the capture is.
                        if (IsActive(career))
                        {
#if VOYAGE_SAVE_DIAGNOSTICS && !ANDROID
                            // Evidence only: the original refusal, return and fault accounting below
                            // remain authoritative.
                            MusketeerVoyageSaveDiagnostics.Missing(Diag, career);
#endif
                            MusketeerIdentity.Log("save-missed-row", null); return;
                        }
                        rows.Add(Reserved(career)); continue;
                    }
                    if (!liveIds.Add(id)) { MusketeerIdentity.Log("save-duplicate-id", null); return; }
                    // The authoritative save re-proves the rack claim: a collected or enemy-carried
                    // gun loses the claim before it can be written; the claim travels only with the
                    // witnessed row of a still-proven live gun.
                    if (career.StockSlot != MusketeerCareer.NoStockSlot && !MusketeerIdentity.StockClaimProven(career))
                        MusketeerIdentity.RevokeStock(career, "stock-unproven");
                    rows.Add(new MusketeerCareer { Id = career.Id, Kind = career.Kind, NativeId = id, StockSlot = career.StockSlot });
                }
                if (rows.Count > MusketeerArchive.MaxRecords || !MusketeerArchive.ValidRecords(rows)) { MusketeerIdentity.Log("save-invalid-rows", null); return; }
                foreach (string id in liveIds)
                {
                    int count = 0;
                    if (Island.objects != null)
                        foreach (var record in Island.objects)
                            if (record != null && record.uniqueID == id) count++;
                    if (count != 1) { MusketeerIdentity.Log("save-row-missing", null); return; }
                }
                string json = IslandSaveJsonScope.GetOrSerialize(Island.Pointer, () => JsonUtility.ToJson(Island, false));
                if (string.IsNullOrEmpty(json)) { MusketeerIdentity.Log("save-json", null); return; }
                string hash = MusketeerArchive.IslandHash(json, state.Epoch);
                if (!CompleteLegacyRows(state, json, rows, out var complete, out string legacyFailure))
                { MusketeerIdentity.Log("legacy-save-blocked:" + legacyFailure, null); return; }
                if (!Commit(state, disk =>
                {
                    if (!disk.Archive.Record(state.Epoch, hash, rows)) return false;
                    if (complete != null) disk.Archive.Compensations[complete.Plan.RequestId] = complete;
                    return true;
                }, hash)) { state.ReadOnly = true; MusketeerIdentity.Log("save-readonly", null); return; }
                if (complete != null) MusketeerLegacyCompensationRuntime.CapturePrepared(complete);
                AppliedHash = hash;
                Applied = true;
                state.ReadOnly = false;
                SavedIslandHook?.Invoke(Campaign, Land, Challenge);
                MusketeerIdentity.Log("staged:records=" + rows.Count + ":bound=" + liveIds.Count, null);
            }
            catch (Exception e) { MusketeerIdentity.Log("save", e); }
        }

        private static MusketeerCareer Reserved(MusketeerIdentity.Career career)
            => new() { Id = career.Id, Kind = career.Kind, NativeId = "", StockSlot = MusketeerCareer.NoStockSlot };
    }

    // Load window: freeze the native rows of the island being popped, then bind each matched
    // snapshot record to the exact object that its witnessed native id created. Restoration
    // happens here, before the game is Playing, and never by ordinal position.
    internal sealed class LoadCapture
    {
        internal LoadCapture Previous;
        internal HeavyShieldIntegration.LoadScope Heavy;
        private MusketeerIdentity.IslandState State;
        private MusketeerIdentity.IslandState Old;
        private MusketeerIdentity.IslandState OldCurrent;
        private string Hash;
        private string RawJson;
        private bool Confirmable;
        private bool GenerationPending;
        private readonly Dictionary<string, IntPtr> Frozen = new(StringComparer.Ordinal);
        private readonly List<MusketeerIdentity.Career> StockGuns = new();
        internal bool Conflict;
        private int Bound;
        private int Unbound;

        internal void Begin(IslandSaveData island)
        {
            // An exact generated island starts a new scene lifecycle: revoke its placeholder
            // receipt before any read can fail. Loads of other islands must not touch it.
            MusketeerIdentity.RevokeGenerationWitnessForLoad(island);
            MusketeerIdentity.InvalidateContextCache();
            if (!MusketeerAccess.TrackAllowed || island == null || GlobalSaveData.loaded == null) return;
            var global = GlobalSaveData.loaded;
            var owner = MusketeerIdentity.CatalogOwner(global, global.currentCampaign, global.currentChallenge);
            if (!MusketeerIdentity.IsExactCurrentOwner(global, owner)) return;
            if (MusketeerIdentity.IslandSlot(owner, island, out int slot) != MusketeerIdentity.IslandSlotLookup.Ok) return;
            bool virgin = IsVirgin(island);
            // A populated land0 member can only be the home slot. Without the generation receipt
            // (already revoked above), a non-virgin placeholder has no provable identity.
            if (island.land == 0 && slot != 0 && !virgin) return;
            if (!MusketeerIdentity.TryContextKey(global.currentCampaign, global.currentChallenge, slot, out string contextKey)) return;
            string json = JsonUtility.ToJson(island, false);
            if (string.IsNullOrEmpty(json)) return;
            RawJson = json;
            // A virgin island is recorded by the generation bridge after ApplyToScene succeeds;
            // this load must not pre-create its epoch or baseline.
            GenerationPending = virgin;
            // The exact owner + unique positional slot above is the only proof this load has;
            // it authorizes the land 0 compatibility projection for this exact slot.
            var state = CreateState(contextKey, MusketeerIdentity.WorldKey(), json, GenerationPending, slot);
            if (state == null) return;
            // Keep the exact matched snapshot's stored hash instead of recomputing; a state
            // without an exact match writes its own kind-2 baseline.
            Hash = state.MatchHash;
            if (Hash == null && state.Epoch != null && !state.Unresolved && !GenerationPending)
            {
                try { Hash = MusketeerArchive.IslandHash(json, state.Epoch); }
                catch (Exception e) { Hash = null; MusketeerIdentity.Log("load-json", e); }
            }
            Confirmable = Hash != null && state.Epoch != null && !state.Unresolved && !GenerationPending;
            state.Ready = false;
            MusketeerIdentity.Islands.TryGetValue(contextKey, out Old);
            OldCurrent = MusketeerIdentity.Current;
            if (Old == null && MusketeerIdentity.Islands.Count >= MusketeerArchive.MaxContexts) { State = null; return; }
            MusketeerIdentity.InstallState(contextKey, state);
            State = state;
            var wanted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var career in state.Careers)
                if (career.NativeId.Length > 0) wanted.Add(career.NativeId);
            if (island.objects == null) return;
            foreach (var record in island.objects)
            {
                if (record == null) continue;
                string id = record.uniqueID;
                if (string.IsNullOrEmpty(id) || !wanted.Contains(id)) continue;
                if (Frozen.ContainsKey(id)) { Conflict = true; continue; }   // duplicate row id for one record
                Frozen.Add(id, record.Pointer);
            }
        }

        internal void Capture(IslandSaveData.ObjectData data, Persistent root)
        {
            if (State == null || data == null || root == null || Conflict) return;
            string id = data.uniqueID;
            if (string.IsNullOrEmpty(id)) return;
            var career = MusketeerIdentity.FindByNativeId(State, id);
            if (career == null) return;   // not a tracked row: ignore
            if (!Frozen.TryGetValue(id, out var pointer) || pointer != data.Pointer) { Conflict = true; return; }
            if (!MusketeerIdentity.CaptureLoadRow(State, id, root, out string failure))
            {
                // A witnessed row that cannot be identified as its recorded kind is a real
                // mismatch: never bind, and never confirm a baseline from it.
                if (failure != null) Conflict = true;
                Unbound++;
                return;
            }
            Bound++;
            if (career.Kind == MusketeerCareer.KindGun && career.StockSlot != MusketeerCareer.NoStockSlot)
            {
                StockGuns.Add(career);
                if (MusketeerAccess.Enabled && !CustomShopStocks.Musket.Capture(career, Managers.Inst?.world?.gameLayer)) Conflict = true;
            }
        }

        internal void End(bool success)
        {
            MusketeerIdentity.InvalidateContextCache();
            if (State == null) return;
            if (!success)
            {
                State.Unresolved = true; State.HasBaseline = false;
                if (!CustomShopStocks.Musket.ReleaseAll())
                    throw new InvalidOperationException("loaded stock release failed");
                // A failed load restores the previous state and its bindings unmodified and never
                // writes an archive association.
                MusketeerIdentity.ReleaseAll(State);
                if (Old != null) MusketeerIdentity.InstallState(State.ContextKey, Old);
                else MusketeerIdentity.RemoveState(State.ContextKey);
                MusketeerIdentity.SetCurrent(OldCurrent);
                return;
            }
            if (Old != null) MusketeerIdentity.ReleaseAll(Old);
            if (Conflict) MusketeerIdentity.ReleaseAll(State);
            State.Ready = true;
            State.World = MusketeerIdentity.WorldKey();
            // A witnessed row of the loaded island that never produced its exact object (or any
            // conflict/kind mismatch/duplicate) leaves the picture partial: keep every paid career,
            // never inherit a baseline from it, and block new charges until a clean load.
            int pending = 0;
            foreach (var career in State.Careers)
                if (career.Slot == null && career.NativeId.Length > 0 && Frozen.ContainsKey(career.NativeId)) pending++;
            bool resolved = !Conflict && pending == 0;
            if (!resolved)
            {
                State.Unresolved = true;
                State.HasBaseline = false;
                if (!CustomShopStocks.Musket.ReleaseAll())
                    throw new InvalidOperationException("rejected stock release failed");
            }
            else if (Confirmable)
            {
                var rows = new List<MusketeerCareer>(State.Careers.Count);
                foreach (var career in State.Careers)
                    rows.Add(new MusketeerCareer { Id = career.Id, Kind = career.Kind, NativeId = career.NativeId, StockSlot = career.StockSlot });
                if (Commit(State, disk => disk.Archive.ConfirmBaseline(State.Epoch, Hash, rows), Hash)) State.HasBaseline = true;
                else { State.ReadOnly = true; State.HasBaseline = false; MusketeerIdentity.Log("baseline-unconfirmed", null); }
            }
            // Rack guns: only an exactly proven stock gun of a fully resolved load is restored, and
            // only its physics flags. A restore that cannot be applied right now stays owned as a
            // pending retry that blocks new charges (never silently dropped, never a lock once the
            // same proven stock freezes successfully at the next Tick).
            if (resolved && MusketeerAccess.TrackAllowed)
                foreach (var career in StockGuns)
                    if (!MusketeerIdentity.TryRestoreStockPhysics(career)
                        && career.StockSlot != MusketeerCareer.NoStockSlot && career.Slot != null)
                        MusketeerIdentity.MarkStockRestorePending(State, career);
            MusketeerIdentity.Log("loaded:" + State.MatchKind + ":records=" + State.Careers.Count
                + ":bound=" + Bound + ":unbound=" + Unbound + ":pending=" + pending + ":stock=" + StockGuns.Count
                + ":conflict=" + Conflict, null);
            MusketeerLegacyCompensationRuntime.OnLoaded(State, RawJson);
        }
    }

    // Brand-new islands do not necessarily run TryPopObjectsToScene. Freeze the native isNew
    // fact before ApplyToScene, then create a fresh epoch + empty baseline only after the same
    // island generated in the same runtime world.
    internal sealed class VirginCapture
    {
        internal HeavyShieldPersistence.GenerationCapture Heavy;
        private IntPtr CampaignPointer, IslandPointer, GlobalPointer;
        private string ContextKey, File;
        private long SourceWorld;
        private int Slot, CampaignIndex, Challenge;
        private bool Done;

        internal void Begin(CampaignSaveData campaign)
        {
            if (Done || campaign == null || !MusketeerAccess.TrackAllowed || GlobalSaveData.loaded == null) return;
            var global = GlobalSaveData.loaded;
            if (!MusketeerIdentity.IsExactCurrentOwner(global, campaign)) return;
            var island = campaign.CurrentIsland;
            if (!IsVirgin(island)) return;
            if (MusketeerIdentity.IslandSlot(campaign, island, out int slot) != MusketeerIdentity.IslandSlotLookup.Ok) return;
            if (!MusketeerIdentity.TryContextKey(global.currentCampaign, global.currentChallenge, slot, out string contextKey)) return;
            long world = MusketeerIdentity.WorldKey();
            if (world == 0) return;
            // Once-guard: this virgin generation already owns an epoch in this world.
            if (MusketeerIdentity.Islands.TryGetValue(contextKey, out var runtime) && runtime != null
                && runtime.VirginIsland == island.Pointer && runtime.VirginWorld == world) return;
            CampaignPointer = campaign.Pointer; IslandPointer = island.Pointer;
            ContextKey = contextKey; SourceWorld = world;
            Slot = slot; GlobalPointer = global.Pointer; File = GlobalSaveData.filename;
            CampaignIndex = global.currentCampaign; Challenge = global.currentChallenge;
        }

        internal void Complete(CampaignSaveData campaign)
        {
            if (ContextKey == null || Done || campaign == null || campaign.Pointer != CampaignPointer
                || CampaignSaveData.current == null || CampaignSaveData.current.Pointer != CampaignPointer
                || !MusketeerAccess.TrackAllowed || GlobalSaveData.loaded == null) return;
            var global = GlobalSaveData.loaded;
            if (global.Pointer != GlobalPointer || !string.Equals(GlobalSaveData.filename, File, StringComparison.Ordinal)
                || global.currentCampaign != CampaignIndex || global.currentChallenge != Challenge) return;
            if (!MusketeerIdentity.IsExactCurrentOwner(global, campaign)) return;
            var island = campaign.CurrentIsland;
            // Failed generation, or a different island/campaign/world: alter no context and no data.
            if (island == null || island.Pointer != IslandPointer || !IsVirgin(island)) return;
            if (MusketeerIdentity.IslandSlot(campaign, island, out int slot) != MusketeerIdentity.IslandSlotLookup.Ok
                || slot != Slot) return;
            if (!MusketeerIdentity.TryContextKey(CampaignIndex, Challenge, Slot, out string contextKey)
                || !string.Equals(contextKey, ContextKey, StringComparison.Ordinal)) return;
            long world = MusketeerIdentity.WorldKey();
            if (world == 0 || world != SourceWorld) return;
            if (!MusketeerIdentity.Islands.ContainsKey(contextKey) && MusketeerIdentity.Islands.Count >= MusketeerArchive.MaxContexts) return;
            string json = JsonUtility.ToJson(island, false);
            if (string.IsNullOrEmpty(json)) return;
            // New generation: a fresh opaque epoch and an empty baseline, committed atomically
            // with the context mapping. Old epochs stay untouched for rollback; nothing is inherited.
            string scope = MusketeerArchive.NewScope();
            string hash;
            try { hash = MusketeerArchive.IslandHash(json, scope); }
            catch (Exception e) { MusketeerIdentity.Log("virgin-json", e); return; }
            var pending = new MusketeerIdentity.IslandState { ContextKey = contextKey, Epoch = scope, MatchKind = "new-generation", NewEpoch = true, World = world, Ready = true };
            if (!Commit(pending, disk => disk.Archive.ConfirmBaseline(scope, hash, Array.Empty<MusketeerCareer>()), hash))
            { MusketeerIdentity.Log("virgin-baseline-unconfirmed", null); return; }
            Done = true;
            // A confirmed new generation is not a historical raw0 load: only LoadCapture and the
            // indexed physical proof may use the compatibility projection. Exact-only here.
            var state = CreateState(contextKey, world, json, false);
            state.VirginIsland = island.Pointer; state.VirginWorld = world;
            MusketeerIdentity.InstallState(contextKey, state);
            // The receipt exists only after the staged baseline and installed state are real.
            // It authorizes exactly this file/owner/island/world/slot, never another land0 island.
            MusketeerIdentity.EstablishGenerationWitness(global, campaign, island, Slot, world, ContextKey);
            MusketeerIdentity.InvalidateContextCache();
            MusketeerIdentity.Log("virgin-epoch:" + Short(ContextKey) + ":" + Short(scope)
                + ":slot=" + Slot + ":dataLand=" + island.land
                + ":campaign=" + CampaignIndex + ":challenge=" + Challenge, null);
        }
    }

    // Existing island save/load boundaries capture the identity checkpoint. The physical
    // writer gate lives in Patch_MusketeerNativeSave and never rewrites its outgoing bytes.
    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.Save), new[] { typeof(int), typeof(int), typeof(int) })]
    internal static class SavePatch
    {
        [HarmonyPrefix]
        private static void Before(int __0, int __1, int __2, out SaveCapture __state)
        {
            __state = new() { Previous = _save, Campaign = __0, Land = __1, Challenge = __2 }; _save = __state;
            __state.Begin();
        }

        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void After(SaveCapture __state) { try { __state?.Apply(); } catch (Exception e) { MusketeerIdentity.Log("save-after", e); } }

        [HarmonyFinalizer]
        private static Exception Finally(Exception __exception, SaveCapture __state)
        {
#if VOYAGE_SAVE_DIAGNOSTICS && !ANDROID
            // The finalizer is the one path that also runs when the native Save throws. The
            // diagnostic sink isolates its own failures.
            MusketeerVoyageSaveDiagnostics.End(__state?.Diag, __exception);
#endif
            if (__state != null && __state.Protected && (!__state.Applied || __exception != null))
                MusketeerNativeSave.NoteCaptureFailure(__state.ContextKey);
            if (ReferenceEquals(_save, __state)) _save = __state?.Previous;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.GetID), new[] { typeof(Persistent) })]
    internal static class GetIdPatch
    {
        [HarmonyPostfix]
        private static void After(Persistent __0, string __result)
        {
            HeavyShieldIntegration.ObserveId(__0, __result);
            try { _save?.Capture(__0, __result); }
            catch (Exception e) { if (_save != null) _save.Conflict = true; MusketeerIdentity.Log("get-id", e); }
            SharedBankNative.ObserveId(__0, __result);
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryPopObjectsToScene))]
    internal static class PopPatch
    {
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Before(IslandSaveData __instance, out LoadCapture __state)
        {
            SharedBankNative.BeginPop(__instance);
            var heavy = HeavyShieldIntegration.BeginLoad(__instance);
            __state = new() { Previous = _load, Heavy = heavy }; _load = __state;
            try { __state.Begin(__instance); }
            catch (Exception e) { __state.Conflict = true; MusketeerIdentity.Log("load", e); }
        }

        [HarmonyFinalizer]
        private static Exception Finally(Exception __exception, bool __result, LoadCapture __state)
        {
            bool complete = __exception == null && __result;
            try
            {
                HeavyShieldIntegration.EndLoad(__state?.Heavy, __exception == null && __result);
                try { __state?.End(__exception == null && __result); }
                catch (Exception e) { MusketeerIdentity.Log("load-end", e); }
                finally { if (ReferenceEquals(_load, __state)) _load = __state?.Previous; }
            }
            catch (Exception) { complete = false; throw; }
            finally { SharedBankNative.EndPop(SharedBankNative.CurrentPop, complete); }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(IslandSaveData), nameof(IslandSaveData.TryCreateOrFind))]
    internal static class CreatePatch
    {
        [HarmonyPrefix]
        private static void Before(IslandSaveData.ObjectData __0, out HeavyShieldPersistence.CreateCapture __state)
        { __state = HeavyShieldIntegration.BeginLoadRow(__0); }

        [HarmonyPostfix]
        private static void After(IslandSaveData.ObjectData __0, Persistent __result)
        {
            HeavyShieldIntegration.ObserveLoadRow(__0, __result);
            SharedBankNative.Created(__0, __result);
            try { _load?.Capture(__0, __result); }
            catch (Exception e) { if (_load != null) _load.Conflict = true; MusketeerIdentity.Log("load-bind", e); }
        }

        [HarmonyFinalizer]
        private static Exception Finally(Exception __exception, HeavyShieldPersistence.CreateCapture __state)
        { HeavyShieldIntegration.EndLoadRow(__state); return __exception; }
    }

    // CampaignSaveData.ApplyToScene mirrors the hero module's virgin generation bridge.
    [HarmonyPatch(typeof(CampaignSaveData), nameof(CampaignSaveData.ApplyToScene))]
    internal static class VirginPatch
    {
        [HarmonyPrefix]
        private static void Before(CampaignSaveData __instance, out VirginCapture __state)
        {
            __state = new() { Heavy = HeavyShieldIntegration.BeginGeneration(__instance) };
            try { __state.Begin(__instance); }
            catch (Exception e) { MusketeerIdentity.Log("virgin-begin", e); }
        }

        [HarmonyPostfix]
        private static void After(CampaignSaveData __instance, VirginCapture __state)
        {
            try { __state?.Complete(__instance); }
            catch (Exception e) { MusketeerIdentity.Log("virgin-end", e); }
            // 金币哥布林存档接线：复用本 patch owner 的确认入口。self-wrapped，绝不影响
            // 火枪的判定/顺序；本模块内部自留诊断（条目成功/失败不抛）。
            try { CoinCourierPersistence.EnsureBoundFromApplyToScene(__instance); }
            catch (Exception) { /* CoinCourierPersistence 自带隔离与有界诊断 */ }
            SharedBankNative.SceneApplied();
        }

        [HarmonyFinalizer]
        private static Exception Finally(Exception __exception, CampaignSaveData __instance, VirginCapture __state)
        { HeavyShieldIntegration.EndGeneration(__state?.Heavy, __instance, __exception == null); return __exception; }
    }
}

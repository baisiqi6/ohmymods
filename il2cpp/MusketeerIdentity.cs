using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

// Paid musketeer career identity. Ordinary units/guns have no seat quota: one career GUID owns
// exactly one exchangeable artifact at a time (native ToolBow row -> native Archer row -> the
// next dropped ToolBow) and never appears on two owners at once. Career.Kind is updated by every
// successful bind, so the live record always describes the object that currently carries it.
//
// The native world already knows the objects (a ToolBow is a ToolBow); only this sidecar knows
// which of them were paid for. So the runtime model is:
//  * a career is *bound* to one live root instance (validated by pointer + Unity instance id +
//    our own life counter + runtime world) or *reserved* (paid, current holder unproven);
//  * a bound career is released only when the native lifecycle proves it ended: a confirmed
//    immediate Pool.FastDespawn, a destroyed/replaced root, or an explicit transfer;
//  * plain native OnDisable / visual fallback is never a deletion;
//  * pool instances are reused, so every root carries a life; Pool.FastSpawn starts a new life
//    and Pool.FastDespawn (delay <= 0, confirmed inactive) ends one. Records bound to an older
//    life can never validate against the reused instance.
//
// A promotion owns a per-call PromotionState (Harmony __state): the career GUID and root life
// are snapshotted before the native Character.Promote call, other postfixes see
// GunPromotionInProgress until this call's finalizer, and a gun consumed by a confirmed pool
// despawn inside the call still transfers to the exact returned Archer. Nothing is ever
// fabricated for a failed native call, and a root reused mid-call never receives the career.
//
// StockSlot (0..StockSlots-1) is rack metadata for guns that still sit on the paid shop rack;
// it is cleared by every transfer and revoked by ReleaseStock / a Droppable.Drop of that gun,
// so a stolen or dropped gun is never rescued back onto the rack. It never touches identity.
internal static class MusketeerIdentity
{
    internal const int MaxRecords = MusketeerArchive.MaxRecords;
    internal const int StockSlots = MusketeerArchive.MaxStockSlots;
    private const int MaxLoggedKeys = 64;
    private const float SweepInterval = 2f;
    private const int MaxLogText = 200;
    // Failed rack restores are retried by the 2s sweep; at this many attempts (~60s) the claim
    // is given up (revoked, never the paid career) instead of blocking purchases forever.
    internal const int StockRestoreAbandonAttempts = 30;

    // Captured per native Pool.FastDespawn call; the postfix decides whether the recycling
    // actually completed (immediate, object gone/inactive) before ownership is released.
    internal struct PoolDespawnState
    {
        internal GameObject Root;
        internal IntPtr Pointer;
        internal bool Tracked;
        internal Career RestockCareer;
        internal long RestockLife, RestockWorld;
    }

    // Captured per native Character.Promote(DroppableTool, IUnitController) call. Harmony threads
    // one instance through prefix -> postfix -> finalizer, so nested promotions cannot overwrite
    // each other and the scope flag only clears in the matching finalizer.
    internal struct PromotionState
    {
        internal Career Career;
        internal IntPtr ToolPointer;
        internal long ToolLife;
        internal bool Engaged;
    }

    // One tracked root instance (pool entry). Life advances whenever the same address hosts a
    // new life: a confirmed despawn followed by Pool.FastSpawn, or a different GameObject
    // instance id at the same address. World is the gameLayer pointer observed when the life
    // was created; a binding from another runtime world can never validate.
    internal sealed class RootSlot
    {
        internal IntPtr Pointer;
        internal int GoId;
        internal long Life;
        internal bool Alive;
        internal long World;
    }

    internal sealed class Career
    {
        internal Guid Id;
        internal int Kind;
        internal string NativeId = "";     // witnessed native row id; only ever written by a live capture
        internal int StockSlot = MusketeerCareer.NoStockSlot;
        internal IslandState State;
        internal RootSlot Slot;            // null = reserved (no proven holder)
        internal long Life;
        internal int GoId;
        internal Character Character;      // kind unit
        internal Archer Archer;            // kind unit
        internal DroppableTool Tool;       // kind gun
    }

    // One pending rack-physics restoration: a proven stock gun whose freeze could not be applied
    // yet (missing body, guard blocked). It keeps its claim, blocks new charges and is retried by
    // the bounded reconciliation until it succeeds or the claim is disproven.
    internal sealed class StockRestore
    {
        internal Career Career;
        internal int Attempts;
    }

    // One stable island lineage (file + campaign/challenge + land) resolved to one epoch scope.
    internal sealed class IslandState
    {
        internal string ContextKey;
        internal string Epoch;
        internal string MatchKind = "none";
        internal string MatchHash;
        internal long World;
        internal bool Ready;
        // Session-only, coalesced defense event. Load binds wait for Ready; promotion binds wait
        // for a later frame and the promotion finalizer. No scene scan and no archive fields.
        internal int DefenseAttempts;
        internal int DefenseBindFrame;
        internal long DefenseWorld;
        internal bool ReadOnly;
        internal bool Unresolved;          // unproven native snapshot / load anomaly: preserve + block
        internal bool NewEpoch;
        internal bool HasBaseline;
        internal bool CompensationPending;
        internal Guid CompensationRequest;
        internal bool GenerationPending;
        internal IntPtr VirginIsland;      // once-guard for repeated ApplyToScene of one generation
        internal long VirginWorld;
        internal readonly List<Career> Careers = new();
        internal readonly List<StockRestore> StockRestores = new();
    }

    // One completed virgin generation receipt. A newly generated island may keep a native land
    // field of 0 for a while (modeled: even after its first save), so its identity is the exact
    // positional slot proven by this receipt. The receipt is created only after the generation
    // bridge actually staged and installed its epoch, and is never a general "land 0 is fine".
    private sealed class GenerationWitness
    {
        internal IntPtr Global;
        internal IntPtr Owner;
        internal IntPtr Island;
        internal string File;
        internal string ContextKey;
        internal long World;
        internal int Slot;
        internal int Campaign;
        internal int Challenge;
    }

    private static GenerationWitness _generation;

    internal static readonly Dictionary<string, IslandState> Islands = new(StringComparer.Ordinal);
    private static readonly Dictionary<IntPtr, RootSlot> Roots = new();
    private static readonly Dictionary<IntPtr, Career> Bound = new();
    private static readonly HashSet<string> Logged = new(StringComparer.Ordinal);
    private static IslandState _current;
    private static long _nextLife;
    private static float _nextSweep;
    private static int _lastTickFrame = -1;
    private static int _contextFrame = -1;
    private static string _contextKey;
    private static long _contextWorld;
#if BIE && (IL2CPP || MONO) && !ANDROID
    private static (FrameWorldContext.SaveStamp Stamp, string Key, long World) _observedContext;
#endif
    private static int _promotionDepth;
    private static bool _bindCanary;

    internal static IslandState Current => _current;
    // Session-only accounting evidence. Never serialized and never inferred from missing rows.
    private static readonly Dictionary<Career, long> RestockEnded = new();
    private static IslandState _restockEvidenceState;
    private static long _restockEvidenceWorld;
    private static void RestockEvidenceContext(IslandState state, long world)
    {
        if (ReferenceEquals(state, _restockEvidenceState) && world == _restockEvidenceWorld) return;
        RestockEnded.Clear(); _restockEvidenceState = state; _restockEvidenceWorld = world;
    }
    internal static event Action<Character> CareerChanged;
    internal static Func<Archer, bool> IsEmbarkedSamuraiHook;
    internal static event Action<DroppableTool> GunChanged;
    private static void NotifyGunChanged(DroppableTool tool)
    {
        if (tool == null || GunChanged == null) return;
        foreach (Action<DroppableTool> listener in GunChanged.GetInvocationList())
            try { listener(tool); } catch { }
    }
    private static void NotifyCareerChanged(Character character)
    {
        if (character == null || CareerChanged == null) return;
        foreach (Action<Character> listener in CareerChanged.GetInvocationList())
            try { listener(character); } catch { }
    }

    // True from the prefix of a paid-gun Character.Promote call until that same call's finalizer:
    // every other prefix/postfix on the call sees it (their execution order does not matter) and
    // the native tool lifecycle may already be erased. Nested promotions keep it true until the
    // outermost one finishes.
    internal static bool GunPromotionInProgress => _promotionDepth > 0;

#if BIE && (IL2CPP || MONO) && !ANDROID
    internal static bool TrackAllowedForTick
    {
        get
        {
            try
            {
                if (FrameWorldContext.Frame < 0) return MusketeerAccess.TrackAllowed;
                return FrameWorldContext.HasWorldAuth
                    && Il2CppFastRead.IsLive(FrameWorldContext.Layer) && FrameWorldContext.Biome >= 0;
            }
            catch { return false; }
        }
    }
#endif

#if BIE && (IL2CPP || MONO) && !ANDROID
    internal static bool PlayingForTick => TrackAllowedForTick && ModConfig.Enabled?.Value == true
        && ModConfig.MusketeerEnabled?.Value == true && FrameWorldContext.TimeScale > 0f
        && (FrameWorldContext.State == Game.State.Playing
            || (FrameWorldContext.State == Game.State.Menu && FrameWorldContext.IsOnline
                && FrameWorldContext.Game?.playingOrInMenuWithClient == true));
#endif

    internal static void Tick()
    {
        try
        {
#if BIE && (IL2CPP || MONO) && !ANDROID
            int frame = FrameWorldContext.FrameCount;
#elif IL2CPP
            int frame = Il2CppFastRead.FrameCount();
#else
            int frame = Time.frameCount;
#endif
            if (_lastTickFrame == frame) return;
            _lastTickFrame = frame;
            // Lost authority (online / no world / no biome) leaves the selected state untouched.
#if BIE && (IL2CPP || MONO) && !ANDROID
            if (!TrackAllowedForTick) return;
#else
            if (!MusketeerAccess.TrackAllowed) return;
#endif
            if (!TryContext(out string contextKey, out long world, observeFrame: true)) return;
            var state = EnsureState(contextKey, world);
            if (state == null) return;
            // A stable save context can retain its state across runtime world replacement.
            // Pending work belongs to the bound root's world, not the mutable state.World.
            if (state.DefenseAttempts > 0 && state.DefenseWorld != world)
                state.DefenseAttempts = 0;
            if (state.World != world && !CustomShopStocks.Musket.ReleaseAll()) return;
            state.World = world;
            _current = state;
            MusketeerLegacyCompensationRuntime.Tick(state);
            if (state.Ready && state.DefenseAttempts > 0 && !GunPromotionInProgress
                && !state.CompensationPending
                && (!MusketeerAccess.Enabled || MusketeerAccess.Playing)
                && frame > state.DefenseBindFrame)
            {
                state.DefenseAttempts--;
                if (MusketeerDefense.RedistributeAfterBindings()) state.DefenseAttempts = 0;
            }
#if BIE && (IL2CPP || MONO) && !ANDROID
            float now = FrameWorldContext.UnscaledTime;
#elif IL2CPP
            float now = Il2CppFastRead.UnscaledTimeNow();
#else
            float now = Time.unscaledTime;
#endif
            if (now < _nextSweep) return;
            _nextSweep = now + SweepInterval;
            Sweep();
        }
        catch (Exception e) { Log("tick", e); }
    }

    // Registry-only queries. They expose a binding only while the identity is authorized
    // (offline world authority) and the owner still lives in the current world layer; an online
    // session or a foreign layer never leaks another world's bindings. No scene scan, no hashing,
    // no disk access.
    internal static bool IsMarked(GameObject root)
    {
        try
        {
            if (root == null) return false;
            var state = _current;
            if (state == null || !state.Ready) return false;
            if (!Bound.TryGetValue(root.Pointer, out var career) || career == null) return false;
            if (!ReferenceEquals(career.State, state)) return false;
            return Exposed(career);
        }
        catch { return false; }
    }

    internal static bool IsUnit(Archer actor)
    {
        try
        {
            var state = _current;
            if (state == null || !state.Ready) return false;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(actor)) return false;
            IntPtr root = Il2CppFastRead.ComponentGameObjectObjectPtr(actor);
            if (root == IntPtr.Zero || !Bound.TryGetValue(root, out var career) || career == null) return false;
#else
            if (actor == null || actor.gameObject == null) return false;
            if (!Bound.TryGetValue(actor.gameObject.Pointer, out var career) || career == null) return false;
#endif
            if (!ReferenceEquals(career.State, state) || career.Kind != MusketeerCareer.KindUnit) return false;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(career.Archer) || career.Archer.Pointer != actor.Pointer) return false;
#else
            if (career.Archer == null || career.Archer.Pointer != actor.Pointer) return false;
#endif
            return Exposed(career) || (MusketeerAccess.TrackAllowed && ValidBinding(career)
                && IsEmbarkedSamuraiHook?.Invoke(actor) == true);
        }
        catch { return false; }
    }

    internal static bool IsGun(DroppableTool tool)
    {
        try
        {
            if (tool == null || tool.gameObject == null) return false;
            var state = _current;
            if (state == null || !state.Ready) return false;
            if (!Bound.TryGetValue(tool.gameObject.Pointer, out var career) || career == null) return false;
            if (!ReferenceEquals(career.State, state) || career.Kind != MusketeerCareer.KindGun) return false;
            if (career.Tool == null || career.Tool.Pointer != tool.Pointer) return false;
            return Exposed(career);
        }
        catch { return false; }
    }

    // Procurement reads only this bounded identity registry. Unknown archive/binding state
    // is never published as zero stock, and a dropped paid gun still covers one career.
    internal static bool TryGetRestockCounts(out int live, out int guns)
    {
        live = guns = 0;
        try
        {
            var state = _current;
            if (MusketeerNativeSave.AnyLegacyCompensationPending || !MusketeerAccess.TrackAllowed || state == null || !state.Ready || state.ReadOnly
                || state.Unresolved || state.CompensationPending || !state.HasBaseline || state.Epoch == null
                || state.StockRestores.Count != 0 || state.Careers.Count > MaxRecords
                || !TryContext(out var context, out var world, true)
                || context != state.ContextKey || world != state.World) return false;
            RestockEvidenceContext(state, world);
            var layer = Managers.Inst?.world?.gameLayer;
            if (layer == null || layer.gameObject == null || !layer.gameObject.activeInHierarchy) return false;
            int units = 0, stock = 0;
            foreach (var career in state.Careers)
            {
                // Unbound historical careers are reserved identity, not proof of death.
                if (career == null || !ReferenceEquals(career.State, state)) return false;
                if (!ValidBinding(career))
                {
                    if (career.Slot == null && RestockEnded.TryGetValue(career, out long endedWorld)
                        && endedWorld == world) continue;
                    return false;
                }
                // Unlike UI identity queries, procurement must distinguish a readable foreign/
                // inactive object from a failed native read. Do not call the swallowing Exposed
                // or InWorld helpers here: any access failure invalidates the entire snapshot.
                var root = GameObjectOf(career);
                if (root == null) return false;
                if (!root.activeInHierarchy) continue;
                if (root.scene.handle != layer.gameObject.scene.handle) continue;
                if (root.transform == null) return false;
                if (!root.transform.IsChildOf(layer)) continue;
                if (career.Kind == MusketeerCareer.KindUnit)
                {
                    var damageable = career.Character?._damageable;
                    if (damageable == null || career.Archer == null) return false;
                    if (!damageable.isDead) units++;
                }
                else if (career.Kind == MusketeerCareer.KindGun)
                {
                    var tool = career.Tool;
                    if (tool == null) return false;
                    if (!tool.pickedUp && tool.enemyClaimer == null) stock++;
                }
                else return false;
            }
            live = units; guns = stock;
            return true;
        }
        catch { live = guns = 0; return false; }
    }

    internal static void CopyUnits(List<Archer> destination)
    {
        try
        {
            if (destination == null) return;
            destination.Clear();
            var state = _current;
            if (state == null || !state.Ready || !MusketeerAccess.TrackAllowed) return;
            int added = 0;
            foreach (var career in state.Careers)
            {
#if IL2CPP
                if (career.Kind != MusketeerCareer.KindUnit || !Il2CppFastRead.IsLive(career.Archer)) continue;
#else
                if (career.Kind != MusketeerCareer.KindUnit || career.Archer == null) continue;
#endif
                if (!ReferenceEquals(career.State, state) || !Exposed(career)) continue;
                destination.Add(career.Archer);
                if (++added >= MaxRecords) break;
            }
        }
        catch (Exception e) { Log("copy-units", e); }
    }

    internal static void CopyEmbarkedUnits(List<Archer> destination)
    {
        try
        {
            if (destination == null) return;
            destination.Clear();
            var state = _current;
            if (state == null || !state.Ready || !MusketeerAccess.TrackAllowed) return;
            foreach (var career in state.Careers)
            {
                if (career.Kind != MusketeerCareer.KindUnit || !ReferenceEquals(career.State, state)
                    || !ValidBinding(career) || career.Archer?._embarkee?.IsEmbarked != true) continue;
                destination.Add(career.Archer);
                if (destination.Count >= MaxRecords) break;
            }
        }
        catch (Exception e) { Log("copy-embarked-units", e); }
    }

    internal static void CopyGuns(List<DroppableTool> destination)
    {
        try
        {
            if (destination == null) return;
            destination.Clear();
            var state = _current;
            if (state == null || !state.Ready || !MusketeerAccess.TrackAllowed) return;
            int added = 0;
            foreach (var career in state.Careers)
            {
#if IL2CPP
                if (career.Kind != MusketeerCareer.KindGun || !Il2CppFastRead.IsLive(career.Tool)) continue;
#else
                if (career.Kind != MusketeerCareer.KindGun || career.Tool == null) continue;
#endif
                if (!ReferenceEquals(career.State, state) || !Exposed(career)) continue;
                destination.Add(career.Tool);
                if (++added >= MaxRecords) break;
            }
        }
        catch (Exception e) { Log("copy-guns", e); }
    }

    // Shop gate: a proven context, a writable archive and a running game. The authoritative
    // disk check happens in TryRegisterPaidGun; ReadOnly/Unresolved mirror load/write failures.
    internal static bool CanPurchase => CanPurchaseObserved(false);

    internal static bool CanPurchaseObserved(bool observeFrame, bool remoteMenu = false)
    {
        try
        {
#if BIE && (IL2CPP || MONO) && !ANDROID
            bool playing = observeFrame && FrameWorldContext.Frame >= 0 ? PlayingForTick : MusketeerAccess.Playing;
#else
            bool playing = MusketeerAccess.Playing;
#endif
            if ((!playing && !(remoteMenu && MusketeerAccess.Enabled)) || MusketeerNativeSave.RejectEndpointUnavailable) return false;
            var state = _current;
            if (MusketeerNativeSave.AnyLegacyCompensationPending || state == null || !state.Ready || state.ReadOnly
                || state.Unresolved || state.CompensationPending || !state.HasBaseline || state.Epoch == null) return false;
            if (state.StockRestores.Count > 0) return false; // failed rack restore: retry before selling
            if (state.Careers.Count >= MaxRecords) return false;
            return _contextKey != null && _contextKey == state.ContextKey;
        }
        catch { return false; }
    }

    internal static bool HasUnresolved
    {
        get
        {
            try
            {
                var state = _current;
                return state != null && state.Ready && (state.Unresolved || state.CompensationPending || state.StockRestores.Count > 0);
            }
            catch { return false; }
        }
    }

    private static int _statusCount;
    private static string _statusReady;
    internal static string StatusText => GetStatusText();

    internal static string GetStatusText(bool observeFrame = false)
    {
        try
        {
#if BIE && (IL2CPP || MONO) && !ANDROID
            bool allowed = observeFrame ? TrackAllowedForTick : MusketeerAccess.TrackAllowed;
#else
            bool allowed = MusketeerAccess.TrackAllowed;
#endif
            if (!allowed) return "火铳手身份：非权威世界，暂停识别";
            if (MusketeerNativeSave.RejectEndpointUnavailable) return "火铳手同步保存接口不可用，暂停购买";
            if (MusketeerNativeSave.AnyLegacyCompensationPending) return MusketeerLegacyCompensationRuntime.StatusText;
            var state = _current;
            if (state == null || !state.Ready) return "火铳手身份：等待岛屿存档上下文";
            if (state.CompensationPending) return MusketeerLegacyCompensationRuntime.StatusText;
            if (state.Unresolved) return "火铳手附加档历史待确认，暂停购买";
            if (state.StockRestores.Count > 0) return "火铳手货架枪物理待恢复，暂停购买";
            if (state.ReadOnly) return "火铳手附加档只读，暂停购买";
            if (!state.HasBaseline || state.Epoch == null) return "火铳手身份：等待原生存档加载确认";
            int count = state.Careers.Count;
            if (count != _statusCount || _statusReady == null)
            {
                _statusReady = "火铳手身份跟踪正常（已购 " + count + " 名/把）";
                _statusCount = count;
            }
            return _statusReady;
        }
        catch { return "火铳手身份暂不可用"; }
    }

    // The shop calls this once per native ToolBow it spawned, before the gun can be picked up.
    // stockSlot is the paid rack slot the shop is placing (0..StockSlots-1) or -1 for a plain
    // career registration. False means "despawn it and refund the normal transaction".
    internal static bool TryRegisterPaidGun(DroppableTool tool, int stockSlot = MusketeerCareer.NoStockSlot)
    {
        try
        {
            if (!MusketeerAccess.TrackAllowed || MusketeerNativeSave.RejectEndpointUnavailable) return false;
            if (tool == null || tool.gameObject == null) return false;
            if (stockSlot < MusketeerCareer.NoStockSlot || stockSlot >= StockSlots) return false;
            var state = _current;
            if (MusketeerNativeSave.AnyLegacyCompensationPending || state == null || !state.Ready || state.ReadOnly || state.Unresolved || state.CompensationPending || !state.HasBaseline || state.Epoch == null) return false;
            // The selected state is only sellable while the live owner/island/slot still resolves
            // to its exact key. A revoked generation receipt or a stale scene must not charge.
            if (_contextKey == null || _contextKey != state.ContextKey) return false;
            if (!MusketeerAccess.InWorld(tool)) return false;
            if (tool.gameObject.tag != "Bow") return false;
            // A registerable rack gun is one that is still uncollected and unclaimed; otherwise the
            // shop keeps it refundable instead of creating a claim it cannot prove.
            if (stockSlot != MusketeerCareer.NoStockSlot && CollectedOrClaimed(tool)) return false;
            if (Bound.TryGetValue(tool.gameObject.Pointer, out var existing) && existing != null && ReferenceEquals(existing.State, state))
                return existing.Kind == MusketeerCareer.KindGun && existing.Tool != null && existing.Tool.Pointer == tool.Pointer;
            if (state.Careers.Count >= MaxRecords) return false;
            // A rack slot can only hold one live paid gun; a released career keeps no claim.
            if (stockSlot != MusketeerCareer.NoStockSlot)
                foreach (var other in state.Careers)
                    if (other.Kind == MusketeerCareer.KindGun && other.Slot != null && other.StockSlot == stockSlot) return false;
            var disk = MusketeerPersistence.ReadArchive();
            if (!disk.Writable) { state.ReadOnly = true; Log("archive-readonly", null); return false; }
            if (disk.Archive != null)
            {
                if (!disk.Archive.Scopes.ContainsKey(state.Epoch) && disk.Archive.Scopes.Count >= MusketeerArchive.MaxScopes)
                { state.ReadOnly = true; Log("archive-scope-capacity", null); return false; }
                if (!disk.Archive.TryGetContext(state.ContextKey, out _) && disk.Archive.Contexts.Count >= MusketeerArchive.MaxContexts)
                { state.ReadOnly = true; Log("archive-context-capacity", null); return false; }
            }
            // Re-validate after the disk pass; the shop hands the gun on right after this call.
            if (!MusketeerAccess.InWorld(tool) || tool.gameObject.tag != "Bow") return false;
            var slot = RootOf(tool.gameObject, true);
            if (slot == null) return false;
            var career = new Career { Id = Guid.NewGuid(), State = state };
            if (!Bind(career, slot, null, null, tool, stockSlot)) return false;
            state.Careers.Add(career);
            Log(stockSlot == MusketeerCareer.NoStockSlot ? "gun-registered" : "stock-gun-registered", null);
            return true;
        }
        catch (Exception e) { Log("register", e); return false; }
    }

    // Rack slot of a live paid gun; -1 for anything else (unit career, reservation, untracked).
    internal static int StockSlot(DroppableTool tool)
    {
        try
        {
#if IL2CPP
            if (!Il2CppFastRead.IsLive(tool)) return MusketeerCareer.NoStockSlot;
            IntPtr root = Il2CppFastRead.ComponentGameObjectObjectPtr(tool);
            if (root == IntPtr.Zero || !TryGetBoundRoot(root, out var career)
                || career.Kind != MusketeerCareer.KindGun) return MusketeerCareer.NoStockSlot;
#else
            if (tool == null || tool.gameObject == null) return MusketeerCareer.NoStockSlot;
            if (!TryGetBound(tool.gameObject, out var career) || career.Kind != MusketeerCareer.KindGun) return MusketeerCareer.NoStockSlot;
#endif
            return career.StockSlot;
        }
        catch { return MusketeerCareer.NoStockSlot; }
    }

    // Revokes the rack claim: a picked up / stolen / enemy-claimed / dropped gun must never be
    // rescued back onto the paid rack. Identity (career GUID) is untouched, and nothing about the
    // item itself is changed.
    internal static void ReleaseStock(DroppableTool tool)
    {
        try
        {
            if (tool == null || tool.gameObject == null) return;
            if (!TryGetBound(tool.gameObject, out var career) || career.Kind != MusketeerCareer.KindGun) return;
            if (career.StockSlot == MusketeerCareer.NoStockSlot) { DropPendingRestore(career); return; }
            if (!CustomShopStocks.Musket.ReleaseRoot(tool.gameObject)) return;
            career.StockSlot = MusketeerCareer.NoStockSlot;
            DropPendingRestore(career);
            Log("stock-released", null);
        }
        catch (Exception e) { Log("stock-release", e); }
    }

    // The exact rack proof shared by reconciliation, the authoritative save and the load restore:
    // the gun must still be the live bound owner inside the current world, uncollected and not
    // enemy-claimed. Only metadata decisions are derived from it.
    internal static bool StockClaimProven(Career career)
    {
        try
        {
            if (!InOwnWorld(career)) return false;
            return !CollectedOrClaimed(career.Tool);
        }
        catch { return false; }
    }

    // A gun claimed by a resident/enemy or already collected: never rack stock again. The native
    // pickup state is only read, never undone.
    private static bool CollectedOrClaimed(DroppableTool tool)
    {
        try
        {
#if IL2CPP
            if (!Il2CppFastRead.IsLive(tool) || Il2CppFastRead.ComponentGameObjectPtr(tool) == IntPtr.Zero) return true;
            if (Il2CppFastRead.DroppablePickedUp(tool)) return true;
            if (Il2CppFastRead.IsLive(tool.enemyClaimer)) return true;
#else
            if (tool == null || tool.gameObject == null) return true;
            if (tool.pickedUp || tool.enemyClaimer != null) return true;
#endif
            return false;
        }
        catch { return true; }
    }

    // Authorized, current-world, live-bound gun: the only situation in which rack metadata may be
    // decided. Online sessions and foreign layers are left completely untouched.
    private static bool InOwnWorld(Career career)
    {
        try
        {
            if (career == null || career.Kind != MusketeerCareer.KindGun) return false;
            if (career.Slot == null || !ValidBinding(career)) return false;
            if (!MusketeerAccess.TrackAllowed) return false;
            var tool = career.Tool;
            return MusketeerAccess.InWorld(tool);
        }
        catch { return false; }
    }

    internal static void RevokeStock(Career career, string logKey)
    {
        if (career == null || career.StockSlot == MusketeerCareer.NoStockSlot) return;
        if (career.Tool != null && !CustomShopStocks.Musket.ReleaseRoot(career.Tool.gameObject)) return;
        career.StockSlot = MusketeerCareer.NoStockSlot;
        Log(logKey, null);
    }

    // Restores only the physics flags of one exactly proven rack gun: kinematic at rest. The
    // frozen native position is never touched and no other object is inspected. False means the
    // caller keeps responsibility (pending retry) - never a silent success. The single-argument
    // view keeps the load path's existing contract; the reconciliation uses the bucketed form.
    internal static bool TryRestoreStockPhysics(Career career) => TryRestoreStockPhysics(career, out _);

    /// <summary>Bucketed retry: failure names why the restore did not happen (not-in-world /
    /// body-missing / write-exception) so the bounded give-up log can say which surface to look
    /// at. An unprovable claim revokes itself here (stock-unproven) and is not a retry candidate.</summary>
    internal static bool TryRestoreStockPhysics(Career career, out string failure)
    {
        failure = null;
        try
        {
            if (career == null || career.StockSlot == MusketeerCareer.NoStockSlot) { failure = "not-in-world"; return false; }
            if (!InOwnWorld(career)) { failure = "not-in-world"; return false; }
            var tool = career.Tool;   // defensive depth only: InOwnWorld already proved the live binding
            if (tool == null || tool.gameObject == null) { failure = "not-in-world"; return false; }
            if (CollectedOrClaimed(tool)) { RevokeStock(career, "stock-unproven"); failure = "unproven"; return false; }
            var body = tool.GetComponent<Rigidbody2D>();
            if (body == null) { Log("stock-physics-missing-body", null); failure = "body-missing"; return false; }
            body.isKinematic = true;
            body.velocity = Vector2.zero;
            return true;
        }
        catch (Exception e) { Log("stock-physics", e); failure = "write-exception"; return false; }
    }

    // Reserved careers that still carry a rack claim while no live binding proves them (the H3'
    // signature): a release must clear StockSlot, and a load must bind the row, because every
    // rack read fails closed while such a claim exists. Shop diagnostics and tests read this
    // probe; it is pure registry state, never a scene read.
    internal static int ResidualStockClaims(IslandState state)
    {
        if (state == null) return 0;
        int count = 0;
        foreach (var career in state.Careers)
            if (career != null && career.Kind == MusketeerCareer.KindGun
                && career.StockSlot != MusketeerCareer.NoStockSlot && career.Slot == null) count++;
        return count;
    }

    // Failed rack restores stay owned: the claim is kept, charges are blocked and the bounded
    // reconciliation retries the same proven stock at the next Tick. After
    // StockRestoreAbandonAttempts failed retries the claim is given up instead of blocking
    // purchases forever (the paid career itself is never touched).
    internal static void MarkStockRestorePending(IslandState state, Career career)
    {
        if (state == null || career == null) return;
        foreach (var existing in state.StockRestores)
            if (ReferenceEquals(existing.Career, career)) return;
        if (state.StockRestores.Count >= MusketeerArchive.MaxStockSlots) return;
        state.StockRestores.Add(new StockRestore { Career = career });
        Log("stock-physics-pending", null);
    }

    private static void DropPendingRestore(Career career)
    {
        if (career == null || career.State == null) return;
        for (int i = career.State.StockRestores.Count - 1; i >= 0; i--)
            if (ReferenceEquals(career.State.StockRestores[i].Career, career)) career.State.StockRestores.RemoveAt(i);
    }

    // Failed-creation cleanup only: the shop despawns an unclaimed gun it just had registered.
    // A career with a witnessed native id, or one already transferred, is never forgotten.
    internal static void ForgetUnpaidGun(DroppableTool tool)
    {
        try
        {
            if (tool == null || tool.gameObject == null) return;
            if (!Bound.TryGetValue(tool.gameObject.Pointer, out var career) || career == null) return;
            if (career.Kind != MusketeerCareer.KindGun || career.Tool == null || career.Tool.Pointer != tool.Pointer) return;
            if (career.NativeId.Length > 0) return;
            career.State?.Careers.Remove(career);
            Release(career);
            Log("gun-forgotten", null);
        }
        catch (Exception e) { Log("forget", e); }
    }

    // ---- native lifecycle bridges (patched in this file, directly drivable in tests) ----

    // Prefix of Character.Promote(DroppableTool, IUnitController): snapshot the career GUID, the
    // exact gun root and its life before the native body runs its nested despawns. Unmarked tools
    // (plain bows, other mods' items) engage nothing and never touch the shared scope flag.
    internal static void OnGunPickupBegin(DroppableTool tool, out PromotionState state)
    {
        state = default;
        try
        {
            if (!MusketeerAccess.TrackAllowed) return;
            if (tool == null || tool.gameObject == null) return;
            if (!TryGetBound(tool.gameObject, out var career)) return;
            if (career.Kind != MusketeerCareer.KindGun) return;
            state = new PromotionState
            {
                Career = career,
                ToolPointer = tool.gameObject.Pointer,
                ToolLife = career.Life,
                Engaged = true
            };
            _promotionDepth++;
        }
        catch (Exception e) { state = default; Log("promote-begin", e); }
    }

    // Postfix: transfer the captured career onto the returned successor unit, never onto a
    // Peasant and never by guessing. A career still bound to the exact captured gun (or already
    // consumed by that gun's confirmed despawn inside the call) is eligible; a career that moved
    // to another owner is left alone, and a reused pool root is never re-marked.
    internal static void OnGunPickupEnd(Character result, PromotionState state)
    {
        if (!state.Engaged || state.Career == null) return;
        var career = state.Career;
        try
        {
            if (career.State == null || !career.State.Careers.Contains(career)) { Log("promote-detached", null); return; }
            if (career.Slot != null && (career.Slot.Pointer != state.ToolPointer || career.Life != state.ToolLife)) { Log("promote-owner-changed", null); return; }
            if (result == null || result.gameObject == null) { Release(career); Log("promote-lost", null); return; }
            var archer = result.GetComponent<Archer>();
            if (archer == null) { Release(career); Log("promote-not-archer", null); return; }
            var slot = RootOf(result.gameObject, true);
            if (!Bind(career, slot, result, archer, null, MusketeerCareer.NoStockSlot)) { Release(career); Log("promote-bind-failed", null); return; }
            Log("gun->unit", null);
        }
        catch (Exception e) { Release(career); Log("promote-end", e); }
    }

    // Finalizer: closes exactly the scope this call opened. The prefix/postfix never clear it.
    internal static void OnGunPickupAbort(PromotionState state)
    {
        if (!state.Engaged) return;
        if (_promotionDepth > 0) _promotionDepth--;
    }

    // Droppable.Drop long hook (the 7-parameter native overload, the one Character.DropItem calls
    // for the tool it spawned). Two exact decisions happen here, in this order:
    //  * a real drop of a tracked rack gun revokes its rack claim, so a gun knocked off / dropped
    //    outside creation is never restored as paid stock;
    //  * a drop whose native dropper is still a bound paid unit hands the career to the exact
    //    dropped tool (an ordinary gun, no rack claim) and ends the old unit identity.
    // Character.DropItem itself is deliberately not detoured (see the note where its patch used
    // to live): the HarmonyX IL2CPP trampoline cannot marshal its null Nullable<Vector2>.
    internal static void OnDroppableDrop(Droppable droppable, GameObject source = null)
    {
        try
        {
            if (droppable == null || droppable.gameObject == null) return;
            var tool = droppable.GetComponent<DroppableTool>();
            if (tool == null) return;
            ReleaseStock(tool);
            TryTransferUnitDrop(droppable, tool, source);
        }
        catch (Exception e) { Log("drop-stock", e); }
    }

    // Unit -> gun transfer, driven by the exact native drop call: dropper is the unit object the
    // native code passed to Droppable.Drop and droppable is the exact object that call drops.
    // Only a paid, still-bound unit career and a native Bow move; every other drop (no dropper,
    // foreign/plain unit, non-bow tool, object already carrying a career) is left untouched.
    private static void TryTransferUnitDrop(Droppable droppable, DroppableTool tool, GameObject dropper)
    {
        if (!MusketeerAccess.TrackAllowed) return;
        if (dropper == null) return;
        // The argument belongs to THIS call. Droppable.dropper can retain an older
        // owner when a subsequent native Drop passes null, so never infer from it.
        if (!MusketeerAccess.InWorld(tool)) return;
        if (Bound.ContainsKey(droppable.gameObject.Pointer)) return;
        if (!TryGetBound(dropper, out var career)) return;
        if (career.Kind != MusketeerCareer.KindUnit) return;
        if (droppable.gameObject.tag != "Bow") return;
        var slot = RootOf(droppable.gameObject, true);
        if (!Bind(career, slot, null, null, tool, MusketeerCareer.NoStockSlot)) { Release(career); Log("drop-bind-failed", null); return; }
        Log("unit->gun", null);
    }

    // Pool.FastSpawn postfix: a tracked root that was confirmed despawned starts a new life.
    // An already-active object (sync receipt path) is not a new life and is left untouched.
    internal static void OnPoolSpawn(GameObject root)
    {
        try
        {
            if (root == null) return;
            if (!Roots.TryGetValue(root.Pointer, out var slot) || slot == null || slot.Alive) return;
            int goId = SafeInstanceId(root);
            if (goId != 0) slot.GoId = goId;
            slot.Alive = true;
            slot.Life = ++_nextLife;
            slot.World = WorldKey();
        }
        catch (Exception e) { Log("pool-spawn", e); }
    }

    internal static void OnPoolDespawnBegin(GameObject root, float delay, out PoolDespawnState state)
    {
        state = default;
        try
        {
            if (delay > 0f) return;   // a delayed request only schedules; the immediate call is the boundary
            if (root == null) return;
            if (!Roots.TryGetValue(root.Pointer, out var slot) || slot == null || !slot.Alive) return;
            if (!CustomShopStocks.Musket.ReleaseRoot(root)) Log("stock-transit-release-before-despawn-failed", null);
            state = new() { Root = root, Pointer = root.Pointer, Tracked = true };
            if (!IslandSaveData.isSavingGame && MusketeerAccess.Playing
                && Bound.TryGetValue(root.Pointer, out var career) && career != null
                && ReferenceEquals(career.State, _current) && Exposed(career)
                && career.State.World == WorldKey())
            {
                RestockEvidenceContext(career.State, career.State.World);
                state.RestockCareer = career; state.RestockLife = career.Life;
                state.RestockWorld = career.State.World;
            }
        }
        catch (Exception e) { Log("pool-despawn-begin", e); }
    }

    internal static void OnPoolDespawnEnd(PoolDespawnState state)
    {
        try
        {
            if (!state.Tracked) return;
            bool gone;
            bool endObserved = false;
            try { gone = state.Root == null || !state.Root.activeInHierarchy; endObserved = true; }
            catch { gone = true; }
            if (!gone) return;   // native refused/aborted the recycling: ownership stays
            if (!Roots.TryGetValue(state.Pointer, out var slot) || slot == null) return;
            slot.Alive = false;
            if (Bound.TryGetValue(state.Pointer, out var career) && career != null)
            {
                if (endObserved && ReferenceEquals(state.RestockCareer, career) && career.Life == state.RestockLife
                    && ReferenceEquals(career.State, _current) && state.RestockWorld == WorldKey()
                    && !IslandSaveData.isSavingGame && MusketeerAccess.Playing)
                    RestockEnded[career] = state.RestockWorld;
                Release(career);
            }
        }
        catch (Exception e) { Log("pool-despawn-end", e); }
    }

    // ---- persistence-facing model (MusketeerPersistence owns the sidecar and captures) ----

    internal static IslandState EnsureState(string contextKey, long world)
    {
        if (contextKey == null) return null;
        if (Islands.TryGetValue(contextKey, out var state) && state != null) return state;
        if (Islands.Count >= MusketeerArchive.MaxContexts) return null;
        state = MusketeerPersistence.CreateState(contextKey, world, null, false);
        if (state == null) return null;
        Islands.Add(contextKey, state);
        return state;
    }

    internal static void InstallState(string contextKey, IslandState state)
    {
        if (contextKey == null || state == null) return;
        Islands[contextKey] = state;
        _current = state;
    }

    internal static void RemoveState(string contextKey)
    {
        if (contextKey != null) Islands.Remove(contextKey);
    }

    internal static void SetCurrent(IslandState state) => _current = state;

    internal static void InvalidateContextCache()
    {
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _observedContext = default;
#endif
        _contextFrame = -1; _lastTickFrame = -1;
    }

    // State-scoped binding lookup used by the save capture (which may run for a non-current
    // island); the current-state query paths keep their own readiness gate.
    internal static Career BoundAt(IslandState state, GameObject root)
    {
        try
        {
            if (state == null || root == null) return null;
            if (!Bound.TryGetValue(root.Pointer, out var career) || career == null) return null;
            if (!ReferenceEquals(career.State, state)) return null;
            return ValidBinding(career) ? career : null;
        }
        catch { return null; }
    }

    internal static long LegacyBirthLife(Character character)
    {
        if (character == null || character.gameObject == null) return 0;
        return RootOf(character.gameObject, true)?.Life ?? 0;
    }

    internal static bool TryRegisterVoyageUnit(Archer archer)
    {
        var state = _current;
        if (state == null || !state.Ready || state.ReadOnly || state.Unresolved || state.GenerationPending
            || state.CompensationPending || !state.HasBaseline || state.Epoch == null
            || !MusketeerAccess.TrackAllowed || state.World != WorldKey()
            || state.Careers.Count >= MaxRecords || archer == null || !MusketeerAccess.InWorld(archer)) return false;
        Character character = archer.GetComponent<Character>();
        if (character == null || character._damageable == null || character._damageable.isDead
            || HeroRecruitment.HasPurchasedCareer(character)) return false;
        var slot = RootOf(archer.gameObject, true);
        if (slot == null || !slot.Alive || Bound.ContainsKey(slot.Pointer)) return false;
        var career = new Career { Id = Guid.NewGuid(), State = state };
        if (!Bind(career, slot, character, archer, null, MusketeerCareer.NoStockSlot)) return false;
        state.Careers.Add(career);
        return true;
    }

    internal static bool RegisterLegacyArcher(IslandState state, Character character, Guid id, Guid request, out string reason)
    {
        reason = "legacy-birth-not-owned";
        if (!ReferenceEquals(state, _current) || !state.Ready || state.ReadOnly || !state.CompensationPending
            || state.CompensationRequest != request || !MusketeerAccess.TrackAllowed || character == null
            || !MusketeerLegacyCompensationRuntime.OwnsBirth(character, id, request)
            || state.Careers.Exists(c => c.Id == id) || !MusketeerAccess.InWorld(character)) return false;
        var archer = character.GetComponent<Archer>();
        var persistent = character.GetComponent<Persistent>();
        if (archer == null || character._damageable == null || character._damageable.isDead
            || persistent == null || persistent.path != MusketeerLegacyGrantCapture.MusketeerPrefabPath
            || !persistent.ShouldPersist() || HeroRecruitment.HasPurchasedCareer(character))
        { reason = "legacy-birth-not-native-archer"; return false; }
        var slot = RootOf(character.gameObject, true);
        if (slot == null || !slot.Alive || Bound.ContainsKey(slot.Pointer)) return false;
        var career = new Career { Id = id, State = state };
        if (!Bind(career, slot, character, archer, null, MusketeerCareer.NoStockSlot)) return false;
        state.Careers.Add(career);
        reason = null;
        Log("legacy-new-unit:" + id.ToString("N"), null);
        return true;
    }

    internal static bool ForgetLegacyBirth(IslandState state, Character character, Guid id, Guid request)
    {
        if (state == null || state.CompensationRequest != request || !state.CompensationPending
            || !MusketeerLegacyCompensationRuntime.OwnsBirth(character, id, request)) return false;
        var career = state.Careers.Find(c => c.Id == id);
        if (career == null) return true; // Spawned but registration failed: no career to release.
        if (career.Character == null || career.Character.Pointer != character.Pointer || !ValidBinding(career)) return false;
        Release(career); state.Careers.Remove(career);
        return true;
    }

    internal static Career AddCareer(IslandState state, MusketeerCareer record)
    {
        var career = new Career
        {
            Id = record.Id,
            Kind = record.Kind,
            NativeId = record.NativeId ?? "",
            StockSlot = record.StockSlot,
            State = state
        };
        state.Careers.Add(career);
        return career;
    }

    internal static Career FindByNativeId(IslandState state, string nativeId)
    {
        if (state == null || string.IsNullOrEmpty(nativeId)) return null;
        foreach (var career in state.Careers)
            if (career.NativeId == nativeId) return career;
        return null;
    }

    // Exact native id restore during the load; null/zero-id rows are never guessed an owner and
    // mismatching kinds are refused instead of re-labelled.
    internal static bool CaptureLoadRow(IslandState state, string nativeId, Persistent root, out string failure)
    {
        failure = null;
        if (state == null || root == null || string.IsNullOrEmpty(nativeId)) return false;
        var career = FindByNativeId(state, nativeId);
        if (career == null) return false;
        if (career.Slot != null) { failure = "row-bound-twice"; return false; }
        var character = root.GetComponent<Character>();
        if (character != null)
        {
            if (career.Kind != MusketeerCareer.KindUnit) { failure = "row-kind-unit"; return false; }
            var archer = root.GetComponent<Archer>();
            if (archer == null) { failure = "row-no-archer"; return false; }
            var slot = RootOf(root.gameObject, true);
            if (!Bind(career, slot, character, archer, null, MusketeerCareer.NoStockSlot)) { failure = "row-bind-unit"; return false; }
            LogBindCanary();
            return true;
        }
        var tool = root.GetComponent<DroppableTool>();
        if (tool != null)
        {
            if (career.Kind != MusketeerCareer.KindGun) { failure = "row-kind-gun"; return false; }
            var slot = RootOf(root.gameObject, true);
            if (!Bind(career, slot, null, null, tool, career.StockSlot)) { failure = "row-bind-gun"; return false; }
            LogBindCanary();
            return true;
        }
        failure = "row-no-identity";
        return false;
    }

    internal static bool TryGetBound(GameObject root, out Career career)
    {
        career = null;
        try
        {
#if IL2CPP
            if (!Il2CppFastRead.IsLive(root)) return false;
#else
            if (root == null) return false;
#endif
            return TryGetBoundRoot(root.Pointer, out career);
        }
        catch { career = null; return false; }
    }

    private static bool TryGetBoundRoot(IntPtr root, out Career career)
    {
        career = null;
        try
        {
            if (!MusketeerAccess.TrackAllowed) return false;
            var state = _current;
            if (state == null || !state.Ready) return false;
            if (!Bound.TryGetValue(root, out career) || career == null) return false;
            if (!ReferenceEquals(career.State, state)) { career = null; return false; }
            if (!ActiveBinding(career)) { career = null; return false; }
            return true;
        }
        catch { career = null; return false; }
    }

    // The single binding point: one career, one root, one live identity. Kind is derived from the
    // bound components so a gun->unit->gun round trip always reports the truth, and a unit can
    // never carry rack metadata.
    internal static bool Bind(Career career, RootSlot slot, Character character, Archer archer, DroppableTool tool, int stockSlot)
    {
        if (career == null || slot == null || !slot.Alive) return false;
        if (Bound.TryGetValue(slot.Pointer, out var existing) && existing != null && !ReferenceEquals(existing, career)) return false;
        if (career.Slot != null) Release(career);
        career.Kind = character != null ? MusketeerCareer.KindUnit : MusketeerCareer.KindGun;
        career.StockSlot = career.Kind == MusketeerCareer.KindUnit ? MusketeerCareer.NoStockSlot : stockSlot;
        career.Slot = slot;
        career.Life = slot.Life;
        career.GoId = slot.GoId;
        career.Character = character;
        career.Archer = archer;
        career.Tool = tool;
        Bound[slot.Pointer] = career;
        RestockEnded.Remove(career);
        if (archer != null && career.State != null)
        {
            career.State.DefenseAttempts = 3;
            career.State.DefenseBindFrame = Time.frameCount;
            career.State.DefenseWorld = slot.World;
        }
        NotifyCareerChanged(character);
        NotifyGunChanged(tool);
        return true;
    }

    internal static void Release(Career career)
    {
        if (career == null) return;
        if (career.Tool != null && !CustomShopStocks.Musket.ReleaseRoot(career.Tool.gameObject))
            throw new InvalidOperationException("paid stock temporary fields not restored");
        Character previous = career.Character;
        DroppableTool previousTool = career.Tool;
        // A released gun keeps no rack claim (H3'): the claim describes one live rack position, and
        // a reservation that still carried a slot made every later rack read fail closed for the
        // rest of the session (empty shelf, silent lock). Its pending physics restore goes with
        // it; the sweep's unproven-claim pass stays as the backstop for anything missed.
        if (career.Kind == MusketeerCareer.KindGun)
        {
            career.StockSlot = MusketeerCareer.NoStockSlot;
            DropPendingRestore(career);
        }
        if (career.Slot != null)
        {
            if (Bound.TryGetValue(career.Slot.Pointer, out var live) && ReferenceEquals(live, career)) Bound.Remove(career.Slot.Pointer);
            career.Slot = null;
        }
        career.Character = null; career.Archer = null; career.Tool = null;
        NotifyCareerChanged(previous);
        NotifyGunChanged(previousTool);
    }

    internal static void ReleaseAll(IslandState state)
    {
        if (state == null) return;
        foreach (var career in state.Careers) Release(career);
    }

    // Live binding validation without any active-state requirement: a temporarily hidden unit
    // keeps its career (native disable is not a deletion); only proven ends release it.
    internal static bool ValidBinding(Career career)
    {
        try
        {
            if (career == null || career.Slot == null || !career.Slot.Alive) return false;
            if (career.Slot.Life != career.Life || career.Slot.GoId != career.GoId) return false;
            if (career.Slot.World != 0 && career.State != null && career.State.World != 0 && career.Slot.World != career.State.World) return false;
            if (!Bound.TryGetValue(career.Slot.Pointer, out var live) || !ReferenceEquals(live, career)) return false;
#if IL2CPP
            Component owner = BindingComponent(career);
            return Il2CppFastRead.TryComponentGameObjectIdentity(owner, out IntPtr root, out int id)
                && root == career.Slot.Pointer && id == career.GoId;
#else
            var go = GameObjectOf(career);
            if (go == null || go.Pointer != career.Slot.Pointer) return false;
            return go.GetInstanceID() == career.GoId;
#endif
        }
        catch { return false; }
    }
    // Managed ownership proof for temporary stock leases. Native reads remain at the
    // caller so an unreadable object is not mistaken for a confirmed end of life.
    internal static bool HasExactStockBinding(Career career)
        => career?.Slot != null && career.Slot.Alive && career.Slot.Life == career.Life
            && career.Slot.GoId == career.GoId && career.State != null
            && career.Slot.World == career.State.World
            && Bound.TryGetValue(career.Slot.Pointer, out var live) && ReferenceEquals(live, career);

    internal static RootSlot RootOf(GameObject root, bool create)
    {
        if (root == null) return null;
        IntPtr pointer = root.Pointer;
        int goId = SafeInstanceId(root);
        if (Roots.TryGetValue(pointer, out var slot) && slot != null)
        {
            if (goId != 0 && slot.GoId != goId)
            {
                // The address now hosts a different GameObject instance: the old life is over.
                if (Bound.TryGetValue(pointer, out var bound) && bound != null) Release(bound);
                slot.GoId = goId; slot.Alive = true; slot.Life = ++_nextLife; slot.World = WorldKey();
            }
            else if (!slot.Alive && create)
            {
                slot.Alive = true; slot.Life = ++_nextLife; slot.World = WorldKey();
            }
            return slot;
        }
        if (!create || Roots.Count >= MaxRecords) return null;
        slot = new RootSlot { Pointer = pointer, GoId = goId, Alive = true, Life = ++_nextLife, World = WorldKey() };
        Roots[pointer] = slot;
        return slot;
    }

    // The game identifies islands positionally: GetIsland/SetIsland/TryExpandIslandsArray and
    // every real save table are index-based, while a never-visited placeholder keeps land 0. The
    // slot is therefore the only identity. NotFound also covers a null owner/table/island, a
    // duplicate pointer and any read failure; Divergent is a populated member whose non-zero
    // land disagrees with its slot (unknown shape: no key, no migration, no purchase).
    internal enum IslandSlotLookup { Ok, NotFound, Divergent }

    internal static IslandSlotLookup IslandSlot(CampaignSaveData campaign, IslandSaveData island, out int slot)
    {
        slot = -1;
        if (campaign == null || island == null) return IslandSlotLookup.NotFound;
        try
        {
            // A zero native pointer is not an identity and must not be read as one. Check before
            // touching the table or the island's fields so an invalid wrapper fails closed without
            // native field access.
            if (campaign.Pointer == IntPtr.Zero || island.Pointer == IntPtr.Zero) return IslandSlotLookup.NotFound;
            var islands = campaign._islands;
            if (islands == null) return IslandSlotLookup.NotFound;
            int index = 0, matches = 0, found = -1;
            foreach (var entry in islands)
            {
                if (entry != null && entry.Pointer == island.Pointer) { matches++; found = index; }
                index++;
            }
            if (matches != 1) return IslandSlotLookup.NotFound;
            int land = island.land;
            if (land < 0 || (land != 0 && land != found)) return IslandSlotLookup.Divergent;
            slot = found;
            return IslandSlotLookup.Ok;
        }
        catch { return IslandSlotLookup.NotFound; }
    }

    // The same catalog rule the native save gate already uses: a normal campaign is addressed by
    // campaigns[campaign]; a challenge is matched by its unique challengeId across both catalogs.
    // Never derived from the current scene and never guessed from a land value.
    internal static CampaignSaveData CatalogOwner(GlobalSaveData global, int campaign, int challenge)
    {
        try
        {
            if (global == null || challenge < 0) return null;
            if (challenge == 0)
            {
                // A normal campaign is addressed by its catalog index; a negative index is never
                // a valid normal owner.
                if (campaign < 0) return null;
                var campaigns = global.campaigns;
                if (campaigns == null || campaign >= campaigns.Count) return null;
                return campaigns[campaign];
            }
            // Challenge contexts are selected by the unique challengeId. The campaign index can be
            // -1 in the native arguments (NativeSave's proof validator also ignores it for
            // challenges), so it must not disable an otherwise unique challenge owner.
            CampaignSaveData found = null;
            int count = 0;
            for (int group = 0; group < 2; group++)
            {
                var list = group == 0 ? global.campaigns : global.challenges;
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    var entry = list[i];
                    if (entry == null || entry.challengeId != challenge) continue;
                    count++;
                    found = entry;
                }
            }
            return count == 1 ? found : null;
        }
        catch { return null; }
    }

    // The loaded global must name exactly the same campaign instance through the native getter
    // and the static the game keeps for the scene. A catalog entry alone is not enough.
    internal static bool IsCurrentOwner(GlobalSaveData global, CampaignSaveData owner)
    {
        try
        {
            if (global == null || owner == null || owner.Pointer == IntPtr.Zero) return false;
            var current = global.GetCurrentCampaign();
            if (current == null || current.Pointer != owner.Pointer) return false;
            var scene = CampaignSaveData.current;
            return scene != null && scene.Pointer == owner.Pointer;
        }
        catch { return false; }
    }

    internal static bool IsExactCurrentOwner(GlobalSaveData global, CampaignSaveData owner)
    {
        try
        {
            if (!IsCurrentOwner(global, owner)) return false;
            var catalog = CatalogOwner(global, global.currentCampaign, global.currentChallenge);
            return catalog != null && catalog.Pointer == owner.Pointer;
        }
        catch { return false; }
    }

    internal static bool TryGenerationWitness(GlobalSaveData global, CampaignSaveData owner, IslandSaveData island,
        int slot, long world, out string contextKey)
    {
        contextKey = null;
        var witness = _generation;
        if (witness == null || global == null || owner == null || island == null) return false;
        if (world == 0 || global.Pointer != witness.Global || owner.Pointer != witness.Owner
            || island.Pointer != witness.Island) return false;
        if (global.currentCampaign != witness.Campaign || global.currentChallenge != witness.Challenge) return false;
        if (!string.Equals(GlobalSaveData.filename, witness.File, StringComparison.Ordinal)) return false;
        if (slot != witness.Slot || world != witness.World) return false;
        contextKey = witness.ContextKey;
        return true;
    }

    // Called only after the generation bridge's Commit/Stage and InstallState succeeded. The
    // receipt never authorizes a different owner/island/world/slot or another save file.
    internal static void EstablishGenerationWitness(GlobalSaveData global, CampaignSaveData owner, IslandSaveData island,
        int slot, long world, string contextKey)
    {
        if (global == null || owner == null || island == null || string.IsNullOrEmpty(contextKey)) return;
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _observedContext = default;
#endif
        _generation = new GenerationWitness
        {
            Global = global.Pointer,
            Owner = owner.Pointer,
            Island = island.Pointer,
            File = GlobalSaveData.filename,
            ContextKey = contextKey,
            World = world,
            Slot = slot,
            Campaign = global.currentCampaign,
            Challenge = global.currentChallenge
        };
    }

    // A load of the exact generated island starts a new scene lifecycle: the placeholder receipt
    // must not survive it, even when that load later fails. Loads of other islands leave it alone.
    internal static void RevokeGenerationWitnessForLoad(IslandSaveData island)
    {
#if BIE && (IL2CPP || MONO) && !ANDROID
        FrameWorldContext.InvalidateSave();
        _observedContext = default;
#endif
        var witness = _generation;
        if (witness == null || island == null) return;
        if (island.Pointer == witness.Island
            && string.Equals(GlobalSaveData.filename, witness.File, StringComparison.Ordinal))
            _generation = null;
    }

    private static void ReconcileGenerationWitness(GlobalSaveData global, CampaignSaveData owner, IslandSaveData island,
        IslandSlotLookup lookup, int slot, long world)
    {
        var witness = _generation;
        if (witness == null) return;
        bool boundary = global == null || global.Pointer != witness.Global
            || !string.Equals(GlobalSaveData.filename, witness.File, StringComparison.Ordinal)
            || global.currentCampaign != witness.Campaign || global.currentChallenge != witness.Challenge
            || owner == null || owner.Pointer != witness.Owner || world == 0 || world != witness.World;
        if (boundary) { _generation = null; return; }
        // Any live island observation that is not the exact witness island is a lifecycle change:
        // another member, a null current island, or an owner proof failure (the caller passes null
        // there) must revoke rather than merely pause authorization. Explicit old-island saves do
        // not run this live reconciliation; their read-only witness lookup never revokes.
        if (island == null || island.Pointer != witness.Island) { _generation = null; return; }
        // The witness island itself must still be the unique member at the recorded slot.
        if (lookup != IslandSlotLookup.Ok || slot != witness.Slot)
            _generation = null;
    }

    private static void DropCachedContext()
    {
#if BIE && (IL2CPP || MONO) && !ANDROID
        _observedContext = default;
#endif
        _contextKey = null; _contextWorld = 0; _contextFrame = -1;
    }

    internal static bool TryContext(out string contextKey, out long world, bool fresh = false, bool observeFrame = false)
    {
        contextKey = null; world = 0;
        try
        {
#if BIE && (IL2CPP || MONO) && !ANDROID
            if (!(observeFrame ? TrackAllowedForTick : MusketeerAccess.TrackAllowed)) return false;
            int frame = FrameWorldContext.FrameCount;
            bool hasSave = FrameWorldContext.TryGetSave(out var save);
            bool captured = !fresh && observeFrame && hasSave;
            // A challenge proof depends on uniqueness across mutable challengeId fields,
            // and a generated placeholder depends on a live witness. Keep both on the full path.
            bool steady = captured && save.Stamp.Prefs != IntPtr.Zero
                && save.Stamp.Challenge == 0 && save.Stamp.LayerActive
                && save.Stamp.NativeCampaign == save.Stamp.Campaign && _generation == null
                && _current != null && _current.Ready && !_current.GenerationPending
                && _current.DefenseAttempts == 0 && !_current.CompensationPending
                && _current.StockRestores.Count == 0;
            if (steady && _observedContext.Stamp == save.Stamp && _observedContext.Key != null)
            {
                contextKey = _observedContext.Key; world = _observedContext.World;
                _contextKey = contextKey; _contextWorld = world; _contextFrame = frame;
                return true;
            }
#else
            if (!MusketeerAccess.TrackAllowed) return false;
#if IL2CPP
            int frame = Il2CppFastRead.FrameCount();
#else
            int frame = Time.frameCount;
#endif
            if (!fresh && _contextFrame == frame) { contextKey = _contextKey; world = _contextWorld; return contextKey != null && world != 0; }
#endif
            var global = GlobalSaveData.loaded;
            long currentWorld = WorldKey();
            var owner = CatalogOwner(global, global != null ? global.currentCampaign : -1, global != null ? global.currentChallenge : -1);
            if (global == null || !IsCurrentOwner(global, owner))
            {
                ReconcileGenerationWitness(global, owner, null, IslandSlotLookup.NotFound, -1, currentWorld);
                DropCachedContext();
                return false;
            }
            var island = owner.CurrentIsland;
            if (island == null || currentWorld == 0)
            {
                ReconcileGenerationWitness(global, owner, island, IslandSlotLookup.NotFound, -1, currentWorld);
                DropCachedContext();
                return false;
            }
            var lookup = IslandSlot(owner, island, out int slot);
            ReconcileGenerationWitness(global, owner, island, lookup, slot, currentWorld);
            if (lookup != IslandSlotLookup.Ok
                || !TryContextKey(global.currentCampaign, global.currentChallenge, slot, out string key))
            {
                DropCachedContext();
                return false;
            }
            // A non-home member whose native land is still 0 is only a generated placeholder:
            // without the receipt for this exact identity there is no slot key at all.
            if (island.land == 0 && slot != 0
                && (!TryGenerationWitness(global, owner, island, slot, currentWorld, out string witnessKey)
                    || !string.Equals(witnessKey, key, StringComparison.Ordinal)))
            {
                DropCachedContext();
                return false;
            }
            contextKey = key;
            world = currentWorld;
            _contextKey = contextKey; _contextWorld = world; _contextFrame = frame;
#if BIE && (IL2CPP || MONO) && !ANDROID
            if (captured && save.Stamp.Global == global.Pointer && save.Stamp.Campaign == owner.Pointer
                && save.Stamp.Island == island.Pointer && save.Stamp.Layer.ToInt64() == world
                && save.Stamp.Slot == global.currentCampaign && save.Stamp.Challenge == global.currentChallenge)
                _observedContext = (save.Stamp, contextKey, world);
#endif
            return true;
        }
        catch { DropCachedContext(); return false; }
    }

    // Stable context identity for one island lineage; runtime DateTime ticks and instance ids
    // are deliberately absent (the game recreates them on every load).
    private static (string File, int Campaign, int Challenge, int Slot, string Key) _lastContextKey;

    internal static bool TryContextKey(int campaign, int challenge, int land, out string contextKey)
    {
        contextKey = null;
        try
        {
            if (land < 0) return false;
#if IL2CPP
            string file = Il2CppFastRead.GlobalSaveFilename(_lastContextKey.File);
#else
            string file = GlobalSaveData.filename;
#endif
            if (string.IsNullOrEmpty(file) || file.Length > 256) return false;
            var cached = _lastContextKey;
            if (cached.Campaign == campaign && cached.Challenge == challenge && cached.Slot == land
                && string.Equals(cached.File, file, StringComparison.Ordinal))
                contextKey = cached.Key;
            else
            {
                contextKey = MusketeerArchive.ContextKey(file, campaign, challenge, land);
                _lastContextKey = (file, campaign, challenge, land, contextKey);
            }
            try { MusketeerNativeSave.ObserveContext(contextKey, campaign, challenge, land); }
            catch (Exception e) { Log("native-context", e); }
            return true;
        }
        catch { return false; }
    }

    internal static long WorldKey()
    {
        try
        {
#if IL2CPP
            var layer = MusketeerAccess.World;
            return Il2CppFastRead.IsLive(layer) && Il2CppFastRead.ComponentActiveInHierarchy(layer) ? layer.Pointer.ToInt64() : 0;
#else
            var layer = Managers.Inst?.world?.gameLayer;
            return layer != null && layer.gameObject.activeInHierarchy ? layer.Pointer.ToInt64() : 0;
#endif
        }
        catch { return 0; }
    }

    internal static string DescribeForTests()
    {
        var state = _current;
        if (state == null) return "none";
        int bound = 0, reserved = 0, stock = 0;
        foreach (var career in state.Careers)
        {
            if (career.Slot != null)
            {
                bound++;
                if (career.Kind == MusketeerCareer.KindGun && career.StockSlot != MusketeerCareer.NoStockSlot) stock++;
            }
            else reserved++;
        }
        return "ctx=" + Short(state.ContextKey) + " epoch=" + Short(state.Epoch) + " kind=" + state.MatchKind
            + " records=" + state.Careers.Count + " bound=" + bound + " reserved=" + reserved + " stock=" + stock
            + " stockPending=" + state.StockRestores.Count
            + " baseline=" + state.HasBaseline + " unresolved=" + state.Unresolved + " readonly=" + state.ReadOnly;
    }

    // Bounded reconciliation, run from Tick every 2 seconds: release dead bindings, revoke rack
    // claims that a native pickup/enemy claim has invalidated, and retry failed rack physics
    // restores. It iterates only our own registry, never the scene.
    private static void Sweep()
    {
        foreach (var state in Islands.Values)
        {
            for (int i = state.Careers.Count - 1; i >= 0; i--)
            {
                var career = state.Careers[i];
                if (career.Slot != null && !ValidBinding(career)) Release(career);
            }
            for (int i = state.Careers.Count - 1; i >= 0; i--)
            {
                var career = state.Careers[i];
                if (career.StockSlot == MusketeerCareer.NoStockSlot) continue;
                if (!InOwnWorld(career)) continue;                       // never touch online/foreign state
                if (CollectedOrClaimed(career.Tool)) RevokeStock(career, "stock-unproven");
            }
            for (int i = state.StockRestores.Count - 1; i >= 0; i--)
            {
                var restore = state.StockRestores[i];
                var career = restore.Career;
                if (career == null || career.Slot == null || !ValidBinding(career) || career.StockSlot == MusketeerCareer.NoStockSlot)
                { state.StockRestores.RemoveAt(i); continue; }
                restore.Attempts++;
                if (TryRestoreStockPhysics(career, out string failure))
                { state.StockRestores.RemoveAt(i); Log("stock-physics-recovered", null); }
                else if (career.StockSlot == MusketeerCareer.NoStockSlot)
                { state.StockRestores.RemoveAt(i); }   // claim disproven inside the retry: nothing left to restore
                else if (restore.Attempts >= StockRestoreAbandonAttempts)
                {
                    // Bounded give-up: revoke only the rack claim so the shop sells again. The paid
                    // career, its gun and the binding stay untouched; the bucket names the cause.
                    state.StockRestores.RemoveAt(i);
                    RevokeStock(career, "stock-restore-abandoned-" + failure);
                }
                else if (restore.Attempts == 8) Log("stock-physics-retry", null);
            }
        }
        List<IntPtr> stale = null;
        foreach (var pair in Roots)
        {
            if (pair.Value.Alive || Bound.ContainsKey(pair.Key)) continue;
            (stale ??= new List<IntPtr>()).Add(pair.Key);
        }
        if (stale == null) return;
        foreach (var key in stale) Roots.Remove(key);
    }

    // Current-world, authorized exposure: the query APIs never leak a binding that belongs to an
    // online session, a foreign scene/layer, or an inactive (pooled) object.
    private static bool Exposed(Career career)
    {
        if (!MusketeerAccess.TrackAllowed) return false;
#if IL2CPP
        return ValidBinding(career) && MusketeerAccess.InWorld(BindingComponent(career));
#else
        if (!ActiveBinding(career)) return false;
        var go = GameObjectOf(career);
        return go != null && MusketeerAccess.InWorld(go);
#endif
    }

    private static bool ActiveBinding(Career career)
    {
        if (!ValidBinding(career)) return false;
        try
        {
#if IL2CPP
            return Il2CppFastRead.ComponentActiveInHierarchy(BindingComponent(career));
#else
            var go = GameObjectOf(career);
            return go != null && go.activeInHierarchy;
#endif
        }
        catch { return false; }
    }

    private static GameObject GameObjectOf(Career career)
    {
        if (career == null) return null;
        if (career.Kind == MusketeerCareer.KindUnit) return career.Character != null ? career.Character.gameObject : null;
        return career.Tool != null ? career.Tool.gameObject : null;
    }

#if IL2CPP
    private static Component BindingComponent(Career career) =>
        career.Kind == MusketeerCareer.KindUnit ? (Component)career.Character : career.Tool;
#endif

    private static int SafeInstanceId(GameObject root)
    {
#if IL2CPP
        try { return Il2CppFastRead.InstanceId(root); } catch { return 0; }
#else
        try { return root.GetInstanceID(); } catch { return 0; }
#endif
    }

    private static void LogBindCanary()
    {
        if (_bindCanary) return;
        _bindCanary = true;
        Log("load-bind-first", null);
    }

    private static string Short(string value) => string.IsNullOrEmpty(value) || value.Length < 8 ? "" : value.Substring(0, 8);

    internal static void Log(string key, Exception error)
    {
        if (key == null || Logged.Count >= MaxLoggedKeys || !Logged.Add(key)) return;
        try
        {
            string text = key;
            if (error != null)
            {
                text += ": " + error.GetType().Name + ": " + error.Message;
                if (text.Length > MaxLogText) text = text.Substring(0, MaxLogText);
            }
            KingdomEnhancedPlugin.Instance?.LogSource?.LogInfo("[Musketeer] " + text);
        }
        catch { }
    }
}

// Character.Promote(DroppableTool, IUnitController): the native boundary where a resident
// converts by picking up a tool. The prefix runs before any nested despawn, so the career GUID
// and root life are snapshotted by the exact gun instance; Harmony threads that per-call state
// into the postfix (transfer to the exact returned unit) and the finalizer (close this call's
// GunPromotionInProgress scope). Other patches on the same call see the flag until then,
// whatever their execution order.
[HarmonyPatch(typeof(Character), nameof(Character.Promote), new[] { typeof(DroppableTool), typeof(IUnitController) })]
internal static class Musketeer_GunPromotion_Patch
{
    internal struct Capture
    {
        internal MusketeerIdentity.PromotionState Gun;
        internal HeavyShieldPromotionBridge.PromotionState Heavy;
    }
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void Before(Character __instance, DroppableTool tool, out Capture __state)
    {
        __state = default;
        try { HeavyShieldPromotionBridge.Before(__instance, tool, out __state.Heavy); }
        catch (Exception e) { HeavyShieldIntegration.Fault("promotion-begin", e); }
        MusketeerIdentity.OnGunPickupBegin(tool, out __state.Gun);
    }

    [HarmonyPostfix, HarmonyPriority(Priority.First)]
    private static void After(Character __result, Capture __state)
    {
        try { HeavyShieldPromotionBridge.After(__result, __state.Heavy); }
        catch (Exception e) { HeavyShieldIntegration.Fault("promotion-end", e); }
        MusketeerIdentity.OnGunPickupEnd(__result, __state.Gun);
    }

    [HarmonyFinalizer]
    private static Exception Finally(Exception __exception, Capture __state)
    {
        try { HeavyShieldPromotionBridge.Finally(__state.Heavy); }
        catch (Exception e) { HeavyShieldIntegration.Fault("promotion-finally", e); }
        MusketeerIdentity.OnGunPickupAbort(__state.Gun);
        return __exception;
    }
}

// Character.DropItem is deliberately NOT detoured. Its only parameter is
// Il2CppSystem.Nullable<Vector2> and the native call sites pass an empty Nullable (Grab and
// the death path call DropItem(null)), which HarmonyX's IL2CPP detour wrapper cannot marshal:
// the copied interop stub converts the managed-null argument through
// Il2CppObjectBaseToPtrNotNull, which throws NullReferenceException before the native body runs,
// so the detour both logged NREs and silently swallowed every native bow drop. The unit -> gun
// transfer is observed at Droppable.Drop instead (the exact native call DropItem performs).

// Droppable.Drop: the exact 2.4 overload every real tool drop goes through (Character.DropItem
// calls it for the tool it spawned). Revokes the rack claim of a tracked gun, and transfers a
// paid unit career onto the exact dropped tool when the native dropper is that unit (the
// protected OnPrepareDrop is not distinguishable from other droppables anyway).
[HarmonyPatch(typeof(Droppable), "Drop", new[]
{
    typeof(GameObject), typeof(Vector2), typeof(Vector2), typeof(PickUpPolicy), typeof(bool), typeof(bool), typeof(bool)
})]
internal static class Musketeer_DroppedStock_Patch
{
    [HarmonyPostfix]
    private static void After(Droppable __instance, GameObject __0) { MusketeerIdentity.OnDroppableDrop(__instance, __0); }
}

// Pool.FastSpawn is the only path out of a pool: a tracked root that was confirmed despawned
// starts a new life. Pool.FastDespawn (immediate) is the only confirmed end boundary.
[HarmonyPatch(typeof(Pool), nameof(Pool.FastSpawn), new[] { typeof(Vector3), typeof(Quaternion), typeof(Transform), typeof(short), typeof(bool) })]
internal static class Musketeer_PoolSpawnLife_Patch
{
    [HarmonyPostfix]
    private static void After(GameObject __result) { MusketeerIdentity.OnPoolSpawn(__result); }
}

[HarmonyPatch(typeof(Pool), nameof(Pool.FastDespawn), new[] { typeof(GameObject), typeof(float), typeof(bool) })]
internal static class Musketeer_PoolDespawnLife_Patch
{
    [HarmonyPrefix]
    private static void Before(GameObject __0, float __1, out MusketeerIdentity.PoolDespawnState __state)
    { HeavyShieldIntegration.BeforePoolDespawn(__0, __1); MusketeerIdentity.OnPoolDespawnBegin(__0, __1, out __state); }

    [HarmonyPostfix]
    private static void After(GameObject __0, float __1, MusketeerIdentity.PoolDespawnState __state)
    { HeavyShieldIntegration.AfterPoolDespawn(__0, __1); MusketeerIdentity.OnPoolDespawnEnd(__state); }
}

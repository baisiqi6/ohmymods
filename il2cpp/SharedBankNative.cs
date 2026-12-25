using System;
using System.Collections.Generic;
using System.Text.Json;
#if ANDROID
using Il2CppCoatsink.Common;
#else
using Coatsink.Common;
#endif
using HarmonyLib;
using PrivateBankR3;
using UnityEngine;

// Bind the typed MoveNext hooks to the explicitly selected interop version.
#if ANDROID
#if KTC_GAME_243 || KTC_GAME_248 || KTC_GAME_250
using SaveRoutine = Il2Cpp.GlobalSaveData._Save_d__92;
#else
using SaveRoutine = Il2Cpp.GlobalSaveData._Save_d__89;
#endif
#elif !MONO
#if KTC_GAME_243 || KTC_GAME_248 || KTC_GAME_250
using SaveRoutine = GlobalSaveData._Save_d__92;
#else
using SaveRoutine = GlobalSaveData._Save_d__89;
#endif
#endif

namespace KingdomEnhancedMod;

// H-side override of the bank file (B copy, SHA 4d83443f06f0875e54015ae648b47bb340719a78cfdeb4a22f741953311aa01d).
// Only the AsyncGate prefix differs from B: it joins the shared HarmonyX callback-once convention
// with HeroNativeRights so two gates on GlobalSaveData.SaveAsync cannot each emit a failure
// callback. Every other method, field and nested patch class is byte-identical to B.
// The sole native owner of the R3 bank state. Scopes below retain evidence only.
internal static class SharedBankNative
{
    private const string Key = "MyMod_SharedBankNative_v1";
    private static GlobalSaveData _global;
    private static PrefsSaveData _prefs;
    private static CampaignSaveData[] _campaignRefs;
    private static object _token;
    private static SharedBankState _state;
    private static string _reason;
#if ANDROID

    internal static Action<string, string> OnAndroidDiagnosticEvent;
    private static volatile string _lastRejectReason;
    private static readonly HashSet<string> AndroidLoggedRejections = new(StringComparer.Ordinal);

    private static bool RejectAndroid(string reason)
    {
        _lastRejectReason = reason;
        return false;
    }

    private static void ReportAndroidRejection()
    {
        string reason = _lastRejectReason ?? "unknown";
        try
        {
            bool log;
            lock (AndroidLoggedRejections)
                log = AndroidLoggedRejections.Count < 32 && AndroidLoggedRejections.Add(reason);
            if (log) KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[BankNative] save rejected: " + reason);
        }
        catch (Exception) { }
        try { OnAndroidDiagnosticEvent?.Invoke("SharedBankNative", reason); }
        catch (Exception) { }
    }

    internal static string GetAndroidDiagnosticSummary()
        => $"SharedBankNative bound={_state != null} corrupt={_state?.IsCorrupt} fault={_reason ?? "-"} lastReject={_lastRejectReason ?? "-"}";
#else
    private static volatile string _lastRejectReason;
    private static readonly HashSet<string> LoggedRejections = new(StringComparer.Ordinal);

    private static bool Reject(string reason)
    {
        _lastRejectReason = reason;
        return false;
    }

    private static void ReportRejection()
    {
        string reason = _lastRejectReason ?? "unknown";
        try
        {
            bool log;
            lock (LoggedRejections)
                log = LoggedRejections.Count < 32 && LoggedRejections.Add(reason);
            if (log) KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[BankNative] save rejected: " + reason);
        }
        catch (Exception) { }
    }
#endif
    private static Scope _save;
    private static Pop _pop;
    internal static Pop CurrentPop => _pop;
    private static int _bankSerial;
    private sealed class ReadyScene
    {
        internal object Owner;
        internal nint Account;
        internal int Land, Scene;
        internal IntPtr World, Layer;
    }
    private static ReadyScene _ready;

#if IL2CPP && !ANDROID
    private struct PhysicalSnapshot
    {
        internal Managers Managers;
        internal NetworkPostbox Postbox;
        internal object Registry;
        internal CRPCHeader Header;
        internal World World;
        internal Kingdom Kingdom;
        internal Transform Layer, BankTransform;
        internal GameObject LayerObject, BankObject;
        internal IntPtr BankObjectPointer;
        internal Banker Banker;
        internal Persistent Root;
        internal int ComponentCount, Serial;
    }

    [ThreadStatic] private static PhysicalSnapshot _physical;

    private static bool CachedPhysical(out Banker banker, out Persistent root)
    {
        banker = null;
        root = null;
        ref PhysicalSnapshot cached = ref _physical;
        if (cached.ComponentCount == 0 || cached.Serial != _bankSerial) return false;
        var managers = Il2CppFastRead.ManagersInst();
        var postbox = Il2CppFastRead.NetworkPostboxInst();
        if (!ReferenceEquals(managers, cached.Managers) || !ReferenceEquals(postbox, cached.Postbox)
            || !ReferenceEquals(managers.world, cached.World) || !ReferenceEquals(managers.kingdom, cached.Kingdom)
            || !Il2CppFastRead.IsLive(cached.World) || !Il2CppFastRead.IsLive(cached.Kingdom)
            || !ReferenceEquals(cached.World.gameLayer, cached.Layer)) return false;

        // Check the actual registry entry even within a frame. A replacement of 903
        // can preserve the registry pointer and count.
        var registry = postbox.DynamicObjects;
        if (!ReferenceEquals(registry, cached.Registry)
            || !registry.TryGetValue((short)903, out CRPCHeader header)
            || !ReferenceEquals(header, cached.Header) || header.HeaderType != CRPCType.Dynamic
            || header.NetID != 903 || !ReferenceEquals(header.referencedGO, cached.BankObject)) return false;

        // Unity components stay attached to their original GameObject for their
        // lifetime. AddComponent appends, and destroying either selected component
        // invalidates its liveness. A topology change forces fresh GetComponent reads.
        if (!Il2CppFastRead.IsLive(cached.BankObject) || !Il2CppFastRead.IsLive(cached.Banker, out IntPtr bankPtr)
            || !Il2CppFastRead.IsLive(cached.Root) || !Il2CppFastRead.IsLive(cached.LayerObject)
            || !Il2CppFastRead.IsLive(cached.BankTransform) || !Il2CppFastRead.IsLive(cached.Layer)
            || !Il2CppFastRead.ActiveInHierarchy(cached.LayerObject)
            || !Il2CppFastRead.ActiveInHierarchy(cached.BankObject)
            || cached.BankObject.GetComponentCount() != cached.ComponentCount
            || Il2CppFastRead.ComponentGameObjectObjectPtr(cached.Banker) != cached.BankObjectPointer
            || Il2CppFastRead.ComponentGameObjectObjectPtr(cached.Root) != cached.BankObjectPointer
            || !ReferenceEquals(cached.Banker.parentHeaderRef, header)
            || !Il2CppFastRead.TransformIsChildOf(cached.BankTransform, cached.Layer)
            || Il2CppFastRead.SceneHandle(cached.BankObject) != Il2CppFastRead.SceneHandle(cached.LayerObject))
            return false;
        Banker kingdomBanker = cached.Kingdom.banker;
        if (kingdomBanker != null && !ReferenceEquals(kingdomBanker, cached.Banker)
            && kingdomBanker.Pointer != bankPtr) return false;
        banker = cached.Banker;
        root = cached.Root;
        return true;
    }
#endif

    internal sealed class Scope
    {
        internal Scope Previous;
        internal object Owner;
        internal nint Account;
        internal int Land, Campaign, Challenge, Serial;
        internal IntPtr Game, World, Layer;
        internal int Scene, Coins;
        internal IslandSaveData Island;
        internal IntPtr Root;
        internal int RootInstance;
        internal string RootId;
        internal bool Marker, Physical, NoBank, Closed;
        internal bool Participating;
        internal bool BadId, PrimeReady;
    }

    internal sealed class Pop
    {
        internal Pop Previous;
        internal IslandSaveData Island;
        internal object Owner;
        internal nint Account;
        internal int Land;
        internal IslandSaveData.ObjectData Row;
        internal Persistent Root;
        internal Banker Banker;
        internal bool Expected, Applied;
        internal bool Participating;
    }

    private static bool Same(GlobalSaveData value)
        => value != null && _global != null && value.Pointer != IntPtr.Zero
            && value.Pointer == _global.Pointer && value.prefs != null
            && _prefs != null && value.prefs.Pointer == _prefs.Pointer;

    private static bool Catalog(GlobalSaveData value, out BankCatalogEntry[] entries,
        out CampaignSaveData[] refs)
    {
        var all = new List<BankCatalogEntry>();
        var held = new List<CampaignSaveData>();
        entries = null; refs = null;
        if (value.campaigns == null || value.challenges == null) return false;
        for (int group = 0; group < 2; group++)
        {
            var list = group == 0 ? value.campaigns : value.challenges;
            for (int i = 0; i < list.Count; i++)
            {
                CampaignSaveData item = list[i];
                if (item == null || item.Pointer == IntPtr.Zero) return false;
                all.Add(new BankCatalogEntry((nint)item.Pointer,
                    group == 0 ? BankCategory.Normal : BankCategory.Challenge, i));
                held.Add(item);
            }
        }
        entries = all.ToArray(); refs = held.ToArray();
        return true;
    }

    private static bool Ensure(bool reconcile = false)
    {
        try
        {
            GlobalSaveData raw = GlobalSaveData._loaded;
            if (raw == null || raw.prefs == null || raw.prefs.contents == null) return false;
            if (!Same(raw))
            {
                _global = raw; _prefs = raw.prefs; _token = new object();
                _state = new SharedBankState(_token); _reason = null;
                _campaignRefs = null; _ready = null;
                if (!Catalog(raw, out var initial, out var refs))
                    return Fault("initial catalog");
                string document = null;
                if (raw.prefs.contents.TryGetValue(Key, out string found)) document = found;
                if (!_state.BindOnce(_token, initial, document)) return Fault("initial bank document");
                _campaignRefs = refs;
                return true;
            }
            if (_reason != null && !reconcile) return false;
            if (!reconcile) return true;
            if (_reason != null && !Recoverable(_reason)) return false;
            if (_campaignRefs == null && !_state.IsCorrupt)
            {
                if (!Catalog(raw, out var initial, out var initialRefs)) return Fault("initial catalog");
                string original = raw.prefs.contents.TryGetValue(Key, out string found) ? found : null;
                if (!_state.BindOnce(_token, initial, original)) return Fault("initial bank document");
                _campaignRefs = initialRefs;
            }
            if (!Catalog(raw, out var entries, out var current)) return Fault("catalog");
            if (!_state.ReconcileCatalog(_token, entries)) return Fault("catalog reconcile");
            _campaignRefs = current;
            _reason = null;
            return true;
        }
        catch (Exception e) { return Fault("owner read " + e.GetType().Name); }
    }

    private static bool Fault(string reason) { _reason = reason; return false; }

    // Read faults recover through the Global gate's full catalog re-read; every other reason keeps rejecting.
    private static bool Recoverable(string reason)
        => reason.StartsWith("catalog")
            || reason.StartsWith("initial catalog")
            || reason.StartsWith("owner read")
            || reason.StartsWith("account read");

    private static bool AccountReadFaulted()
        => _reason != null && _reason.StartsWith("account read");

    private static bool Account(out nint account)
    {
        account = 0;
        try
        {
            if (!Ensure() || _campaignRefs == null) return false;
            CampaignSaveData current = _global.GetCurrentCampaign();
            if (current == null || current.Pointer == IntPtr.Zero) return false;
            int normalCount = _global.campaigns.Count;
            if (normalCount < 0 || normalCount > _campaignRefs.Length) return false;
            bool challenge = _global.currentChallenge != 0;
            int match = -1;
            for (int index = 0; index < _campaignRefs.Length; index++)
            {
                CampaignSaveData held = _campaignRefs[index];
                if (held == null || held.Pointer != current.Pointer) continue;
                if (match >= 0) return false; // duplicate wrapper/pointer across the whole catalog
                match = index;
            }
            if (match < 0) return false;
            // Native challenge rows live only in the challenges suffix; normal rows only in
            // the campaigns prefix. A pointer from the other partition is not the current row.
            if (challenge ? match < normalCount : match >= normalCount) return false;
            account = (nint)current.Pointer;
            return true;
        }
        catch (Exception e) { return Fault("account read " + e.GetType().Name); }
    }

    private static bool Scene(out IntPtr game, out IntPtr world, out IntPtr layer,
        out int handle, out int land)
    {
        game = world = layer = IntPtr.Zero; handle = land = -1;
        Managers m = Managers.Inst;
        Game g = m?.game; World w = m?.world; Transform l = w?.gameLayer;
        if (g == null || w == null || l == null || l.gameObject == null) return false;
        game = g.Pointer; world = w.Pointer; layer = l.Pointer;
        handle = l.gameObject.scene.handle; land = g.currentLand;
        return game != IntPtr.Zero && world != IntPtr.Zero && layer != IntPtr.Zero && land >= 0;
    }

    // False means absent only after the native registry and kingdom claim were both read.
    private static bool Physical(out Banker banker, out Persistent root, bool allowCache = false)
    {
#if IL2CPP && !ANDROID
        // Save and populate take fresh component evidence. Reuse is for live claims.
        bool cache = allowCache && _save == null && _pop == null;
        if (cache)
        {
            try { if (CachedPhysical(out banker, out root)) return true; }
            catch (Exception) { /* Full validation is authoritative on a failed fast read. */ }
        }
        _physical = default;
#endif
        banker = null; root = null;
        var m = Managers.Inst;
        var postbox = NetworkPostbox.Instance;
        var kingdom = m?.kingdom;
        if (kingdom == null) throw new InvalidOperationException("bank registry");
        var registry = postbox?.DynamicObjects;
        if (registry == null) throw new InvalidOperationException("bank registry");
        bool registered = registry.TryGetValue((short)903, out CRPCHeader header);
        if (!registered)
        {
            if (kingdom.banker != null) throw new InvalidOperationException("unregistered bank claim");
            return false;
        }
        if (header == null || header.HeaderType != CRPCType.Dynamic || header.NetID != 903)
            throw new InvalidOperationException("bank header");
        GameObject referenced = header.referencedGO;
        if (referenced == null) throw new InvalidOperationException("bank header");
        banker = referenced.GetComponent<Banker>();
        World world = m.world;
        Transform layer = world?.gameLayer;
        GameObject bankObject = banker != null ? banker.gameObject : null;
        if (bankObject == null || bankObject.Pointer != referenced.Pointer
            || banker.parentHeaderRef == null || banker.parentHeaderRef.Pointer != header.Pointer
            || layer == null)
            throw new InvalidOperationException("bank identity");
        GameObject layerObject = layer.gameObject;
        if (layerObject == null) throw new InvalidOperationException("bank identity");
        Transform bankTransform = banker.transform;
        if (!bankTransform.IsChildOf(layer)
            || bankObject.scene.handle != layerObject.scene.handle)
            throw new InvalidOperationException("bank identity");
        Banker kingdomBanker = kingdom.banker;
        if (kingdomBanker != null && kingdomBanker.Pointer != banker.Pointer)
            throw new InvalidOperationException("bank identity");
        root = bankObject.GetComponent<Persistent>();
        if (root == null) throw new InvalidOperationException("bank root");
#if IL2CPP && !ANDROID
        if (cache)
        {
            try
            {
                _physical = new PhysicalSnapshot
                {
                    Managers = m, Kingdom = kingdom, World = world, Layer = layer,
                    Postbox = postbox, Registry = registry, Header = header,
                    BankObject = bankObject, BankTransform = bankTransform, LayerObject = layerObject,
                    BankObjectPointer = bankObject.Pointer,
                    Banker = banker, Root = root, Serial = _bankSerial,
                    ComponentCount = bankObject.GetComponentCount()
                };
            }
            catch (Exception) { /* Cache capability never affects a verified bank. */ }
        }
#endif
        return true;
    }

    internal static bool TryLive(out object owner, out nint account, out int coins)
    {
        owner = null; account = 0; coins = 0;
        if (!Account(out account)) return false;
        owner = _token;
        return _state.TryReadLive(owner, account, out coins);
    }

    internal static bool Observe(Banker banker, object owner, nint account, int coins)
    {
        if (!Ensure() || !ReferenceEquals(owner, _token) || coins < 0) return false;
        if (!_state.ObserveLive(owner, account, coins)) return Fault("observe live");
        return true;
    }

    internal static bool Claim(Banker banker, out object owner, out nint account, out int land)
    {
        owner = null; account = 0; land = -1;
        try
        {
            if (!Account(out account) || !Scene(out _, out _, out _, out _, out land)) return false;
            if (!Physical(out Banker current, out _, allowCache: true) || current.Pointer != banker.Pointer) return false;
            owner = _token;
            return true;
        }
        catch (Exception e)
        {
            if (account != 0 && land >= 0 && _state.CaptureFailed(_token, land, account))
                return false;
            return Fault("claim " + e.GetType().Name);
        }
    }

    internal static bool SeedOrPrime(Banker banker, int? applied)
    {
        if (!Claim(banker, out object owner, out nint account, out int land)) return false;
        if (!_state.TryReadLive(owner, account, out int live))
        {
            if (!CanFirstSeed() || !applied.HasValue || applied.Value < 0) return false;
            live = applied.Value;
            if (!_state.ObserveLive(owner, account, live)) return Fault("apply seed");
        }
        try
        {
            banker._stashedCoins = live;
            if (banker._stashedCoins == live) return true;
        }
        catch (Exception) { /* this source remains unresolved until its complete capture */ }
        if (!_state.CaptureFailed(owner, land, account)) Fault("prime fault");
        return false;
    }

    private static bool CanFirstSeed()
        => GreekBankScope.IsActive && NetworkBigBoss.HasWorldAuth;

    internal static Pop BeginPop(IslandSaveData island)
    {
        var pop = new Pop { Previous = _pop, Island = island, Land = island != null ? island.land : -1 };
        _pop = pop;
        try
        {
            if (island == null || !Account(out pop.Account))
            {
                if (island != null && !AccountReadFaulted()) Fault("pop account");
                return pop;
            }
            pop.Owner = _token;
            pop.Participating = _state.TryReadLive(_token, pop.Account, out _) || CanFirstSeed();
            if (island.objects == null) return pop;
            foreach (var row in island.objects)
                if (row != null && row.netID == 903)
                {
                    pop.Expected = true;
                    if (pop.Row != null) { pop.Row = null; break; }
                    pop.Row = row;
                }
        }
        catch (Exception e) { Fault("pop begin " + e.GetType().Name); }
        return pop;
    }

    internal static void Created(IslandSaveData.ObjectData row, Persistent root)
    {
        Pop pop = _pop;
        if (pop == null || row == null || row.netID != 903) return;
        try
        {
            if (pop.Row == null || pop.Row.Pointer != row.Pointer || root == null
                || !RowAmount(row, out _)) return;
            Banker banker = root.gameObject.GetComponent<Banker>();
            if (banker != null && Physical(out Banker current, out Persistent exact)
                && current.Pointer == banker.Pointer && exact.Pointer == root.Pointer)
            {
                pop.Root = root;
                pop.Banker = banker;
            }
        }
        catch (Exception e)
        {
            if (pop.Owner == null || !_state.CaptureFailed(pop.Owner, pop.Land, pop.Account))
                Fault("create bank " + e.GetType().Name);
        }
    }

    internal static void Applied(Banker banker, Il2CppSystem.Object data)
    {
        Pop pop = _pop;
        if (pop == null || !pop.Participating || !pop.Expected || pop.Applied || pop.Banker == null) return;
        try
        {
            BankerData typed = data?.TryCast<BankerData>();
            if (typed == null || banker.Pointer != pop.Banker.Pointer
                || !ReferenceEquals(pop.Owner, _token) || !Account(out nint account)
                || account != pop.Account || !RowAmount(pop.Row, out int rowCoins)
                || rowCoins != typed.stashedCoins
                || !Physical(out Banker current, out Persistent root)
                || current.Pointer != banker.Pointer || root.Pointer != pop.Root.Pointer)
                return;
            if (PatchEconomy_Banker.AfterNativeApply(banker, typed.stashedCoins))
            {
                pop.Applied = true;
                _bankSerial++;
            }
        }
        catch (Exception e)
        {
            if (pop.Owner == null || !_state.CaptureFailed(pop.Owner, pop.Land, pop.Account))
                Fault("bank apply " + e.GetType().Name);
        }
    }

    internal static void EndPop(Pop pop, bool normal)
    {
        if (pop == null) return;
        if (ReferenceEquals(_pop, pop)) _pop = pop.Previous;
        if (!Ensure())
        {
            if (pop.Participating && pop.Expected && ReferenceEquals(pop.Owner, _token))
                _state.CaptureFailed(pop.Owner, pop.Land, pop.Account);
            return;
        }
        if (pop.Owner != null && !ReferenceEquals(pop.Owner, _token)) return;
        if (pop.Participating && pop.Expected && (!normal || !pop.Applied))
        {
            if (pop.Owner == null || !ReferenceEquals(pop.Owner, _token)
                || !_state.CaptureFailed(pop.Owner, pop.Land, pop.Account))
                Fault("bank pop failed");
        }
        else if (normal) SceneApplied();
    }

#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(Banker), nameof(Banker.Persistent_IBehaviour_ApplyData))]
#endif
    private static class ApplyPatch
    {
#if MONO
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveExplicitInterfaceMethod(typeof(Banker), typeof(Persistent.IBehaviour), "ApplyData");
#endif
        [HarmonyPrefix] private static void Prefix(Banker __instance)
            => PatchEconomy_Banker.BeforeNativeApply(__instance);
        [HarmonyPostfix] private static void Postfix(Banker __instance, Il2CppSystem.Object __0)
            => Applied(__instance, __0);
    }

    internal static void Retire(object owner, nint account, int land, Banker banker, bool captured)
    {
        BankLifecycleChanged();
        if (!Ensure() || !ReferenceEquals(owner, _token)) return;
        bool stillPresent = false;
        foreach (var item in _campaignRefs) if ((nint)item.Pointer == account) stillPresent = true;
        if (!stillPresent) return; // A deleted account has no remaining balance or source fault.
        try
        {
            int last = banker._stashedCoins;
            if (last < 0 || !_state.ObserveLive(owner, account, last)) Fault("retire observe");
        }
        catch
        {
            if ((!captured || _state.HasUncapturedBalance(owner, account))
                && !_state.CaptureFailed(owner, land, account)) Fault("retire fault");
        }
    }

    internal static void RetireFailed(object owner, nint account, int land)
    {
        BankLifecycleChanged();
        if (!Ensure() || !ReferenceEquals(owner, _token)) return;
        foreach (var item in _campaignRefs)
            if ((nint)item.Pointer == account)
            {
                if (!_state.CaptureFailed(owner, land, account)) Fault("retire source");
                return;
            }
    }

    internal static void BankLifecycleChanged()
    {
        _bankSerial++;
#if IL2CPP && !ANDROID
        _physical = default;
#endif
    }

    internal static void BeforeMutation(GlobalSaveData value)
    {
        try { if (value != null && GlobalSaveData._loaded?.Pointer == value.Pointer) Ensure(); }
        catch (Exception e) { Fault("mutation " + e.GetType().Name); }
    }

    internal static void SceneApplied()
    {
        try
        {
            if (Account(out nint account)
                && Scene(out _, out IntPtr world, out IntPtr layer, out int scene, out int land))
                _ready = new ReadyScene { Owner = _token, Account = account, Land = land,
                    World = world, Layer = layer, Scene = scene };
        }
        catch (Exception e) { Fault("scene ready " + e.GetType().Name); }
    }

    internal static Scope BeginSave(int campaign, int land, int challenge)
    {
        var scope = new Scope { Previous = _save, Campaign = campaign, Challenge = challenge, Land = -1 };
        _save = scope;
        try
        {
            if (!Account(out scope.Account))
            {
                if (!AccountReadFaulted()) Fault("save account");
                return scope;
            }
            scope.Owner = _token;
            if (_global.currentCampaign != campaign || _global.currentChallenge != challenge
                || !Scene(out scope.Game, out scope.World, out scope.Layer,
                    out scope.Scene, out scope.Land)
                || (land >= 0 && land != scope.Land)) return scope;
            bool known = _state.TryReadLive(scope.Owner, scope.Account, out _);
            scope.Participating = known || CanFirstSeed(); // retain responsibility if 903 read throws
            bool hasBank = Physical(out Banker banker, out Persistent root);
            scope.Participating = known || (hasBank && CanFirstSeed());
            if (!scope.Participating) return scope;
            if (hasBank)
            {
                scope.Physical = true;
                scope.Root = root.Pointer;
                scope.RootInstance = root.GetInstanceID();
                scope.PrimeReady = !known || PatchEconomy_Banker.EnsurePublicPrime(banker);
            }
            else if (_ready != null && ReferenceEquals(_ready.Owner, scope.Owner)
                && _ready.Account == scope.Account && _ready.Land == scope.Land
                && _ready.World == scope.World && _ready.Layer == scope.Layer
                && _ready.Scene == scope.Scene && !PatchEconomy_Banker.HasPrimeClaim()
                && _state.TryReadLive(scope.Owner, scope.Account, out scope.Coins))
                scope.NoBank = true;
            // Freeze after this scope's own preparation: the prefix-owned retirement of the old
            // claim must not veto the same native capture. Foreign lifecycle changes after this
            // point still bump the serial and reject.
            scope.Serial = _bankSerial;
        }
        catch (Exception e)
        {
            if (scope.Owner == null || scope.Land < 0
                || !_state.CaptureFailed(scope.Owner, scope.Land, scope.Account))
                Fault("save begin " + e.GetType().Name);
        }
        return scope;
    }

    internal static void ObserveId(Persistent root, string id)
    {
        Scope scope = _save;
        if (scope == null || !scope.Physical || root == null || root.Pointer != scope.Root) return;
        try
        {
            if (root.GetInstanceID() != scope.RootInstance || string.IsNullOrEmpty(id)
                || (scope.RootId != null && scope.RootId != id)) scope.BadId = true;
            else scope.RootId = id; // GetID may repeat for the same parent link.
        }
        catch (Exception) { scope.BadId = true; }
    }

    internal static void Marker(IslandSaveData island)
    {
        try
        {
            if (_save != null && island != null && IslandSaveData.CurrentlySavingIsland != null
                && IslandSaveData.CurrentlySavingIsland.Pointer == island.Pointer)
            {
                _save.Island = island;
                _save.Marker = true;
            }
        }
        catch (Exception e) { Fault("bank marker " + e.GetType().Name); }
    }

    private static bool SameScene(Scope scope)
        => ReferenceEquals(scope.Owner, _token)
            && _global.currentCampaign == scope.Campaign
            && _global.currentChallenge == scope.Challenge
            && Account(out nint account) && account == scope.Account
            && Scene(out IntPtr game, out IntPtr world, out IntPtr layer,
                out int handle, out int land)
            && game == scope.Game && world == scope.World && layer == scope.Layer
            && handle == scope.Scene && land == scope.Land && scope.Serial == _bankSerial;

    private static bool RowAmount(IslandSaveData.ObjectData row, out int coins)
    {
        coins = 0;
        if (row == null || row.netID != 903 || row.componentData2 == null) return false;
        int found = 0;
        foreach (var component in row.componentData2)
        {
            if (component == null || component.name != "Banker" || component.type != "BankerData")
                continue;
            if (++found != 1 || string.IsNullOrEmpty(component.data)) return false;
            using var json = JsonDocument.Parse(component.data);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("stashedCoins", out var value)
                || !value.TryGetInt32(out coins) || coins < 0) return false;
        }
        return found == 1;
    }

    internal static void EndSave(Scope scope, bool normal)
    {
        if (scope == null || scope.Closed) return;
        scope.Closed = true;
        if (ReferenceEquals(_save, scope)) _save = scope.Previous;
        if (!scope.Participating) return;
        if (!Ensure())
        {
            if (ReferenceEquals(scope.Owner, _token))
                _state.CaptureFailed(scope.Owner, scope.Land, scope.Account);
            return;
        }
        if (scope.Owner != null && !ReferenceEquals(scope.Owner, _token)) return;
        if (scope.Owner == null) { Fault("unbound save"); return; }
        try
        {
            bool valid = normal && scope.Marker && scope.Island != null && SameScene(scope);
            int amount = 0;
            if (valid && scope.NoBank)
            {
                int live;
                valid = !Physical(out _, out _) && !PatchEconomy_Banker.HasPrimeClaim()
                    && _state.TryReadLive(scope.Owner, scope.Account, out live)
                    && live == scope.Coins;
                amount = scope.Coins;
            }
            else if (valid && scope.Physical)
            {
                valid = scope.PrimeReady && !scope.BadId && Physical(out _, out Persistent root)
                    && root.Pointer == scope.Root && root.GetInstanceID() == scope.RootInstance
                    && scope.RootId != null;
                int count = 0;
                if (valid && scope.Island.objects != null)
                    foreach (var row in scope.Island.objects)
                        if (row != null && row.uniqueID == scope.RootId)
                        {
                            count++;
                            if (!RowAmount(row, out amount)) valid = false;
                        }
                valid &= count == 1;
            }
            else valid = false;
            if (valid && scope.Physical && !_state.TryReadLive(scope.Owner, scope.Account, out _))
                valid = CanFirstSeed() && _state.ObserveLive(scope.Owner, scope.Account, amount);
            if (valid)
                valid = _state.CaptureSucceeded(scope.Owner, scope.Land,
                    new[] { new BankCapture(scope.Account, amount) }, !scope.NoBank);
            if (valid && scope.Physical)
                PatchEconomy_Banker.CaptureClosed(scope.Owner, scope.Account, scope.Land,
                    scope.Root, scope.RootInstance, amount);
            if (!valid && !_state.CaptureFailed(scope.Owner, scope.Land, scope.Account))
                Fault("capture failed");
        }
        catch (Exception e)
        {
            if (!_state.CaptureFailed(scope.Owner, scope.Land, scope.Account))
                Fault("capture exception " + e.GetType().Name);
        }
    }

    private static bool Prepare(GlobalSaveData value)
    {
        try
        {
#if ANDROID
            if (value == null || GlobalSaveData._loaded == null || GlobalSaveData._loaded.Pointer != value.Pointer)
                return RejectAndroid("value-null-or-mismatch");
            if (!Ensure(true)) return RejectAndroid("ensure:" + (_reason ?? "unknown"));
            if (_reason != null) return RejectAndroid("fault:" + _reason);
#else
            if (value == null || GlobalSaveData._loaded == null
                || GlobalSaveData._loaded.Pointer != value.Pointer) return Reject("value-null-or-mismatch");
            if (!Ensure(true)) return Reject("ensure:" + (_reason ?? "unknown"));
            if (_reason != null) return Reject("fault:" + _reason);
#endif
            var status = _state.BuildSaveDocument(_token, out string document);
            if (status == SaveDocumentStatus.NoKey) return true;
#if ANDROID
            if (status != SaveDocumentStatus.Ready) return RejectAndroid("build-rejected:corrupt=" + _state.IsCorrupt);
#else
            if (status != SaveDocumentStatus.Ready) return Reject("build-rejected:corrupt=" + _state.IsCorrupt);
#endif
            try
            {
                _prefs.contents[Key] = document;
                if (!_prefs.contents.TryGetValue(Key, out string readback) || readback != document
#if ANDROID
                    || !_state.MarkWriteVerified(_token, readback)) return RejectAndroid("prefs-write-failed");
            }
            catch (Exception) { return RejectAndroid("prefs-write-failed"); } // same staged document may be retried
#else
                    || !_state.MarkWriteVerified(_token, readback)) return Reject("prefs-write-failed");
            }
            catch (Exception) { return Reject("prefs-write-failed"); } // same staged document may be retried
#endif
            return true;
        }
#if ANDROID
        catch (Exception e)
        {
            Fault("save " + e.GetType().Name);
            return RejectAndroid("fault:" + _reason);
        }
#else
        catch (Exception e)
        {
            Fault("save " + e.GetType().Name);
            return Reject("fault:" + _reason);
        }
#endif
    }

    [HarmonyPatch(typeof(GlobalSaveData), nameof(GlobalSaveData.SaveAsync))]
    private static class AsyncGate
    {
        [HarmonyPrefix] private static bool Prefix(GlobalSaveData __instance,
            Il2CppSystem.Action<SaveLoadResult> __0, ref bool __runOriginal)
        {
            // HarmonyX 2.10.2 runs every prefix and ANDs their results (WritePrefixes IL): the
            // hero rights gate on the same native method may refuse too. Only the first gate
            // that refuses completes the native failure callback; the shared __runOriginal flag
            // (by-ref injected) tells a later gate that the refusal was already reported.
            bool first = __runOriginal;
            if (Prepare(__instance)) return true;
#if ANDROID
            ReportAndroidRejection();
#else
            ReportRejection();
#endif
            if (first)
            {
                try { __0?.Invoke(SaveLoadResult.Save | SaveLoadResult.Failure); }
                catch (Exception e)
                {
                    try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                        "[BankNative] save failure callback threw: " + e.GetType().Name); }
                    catch (Exception) { }
                }
            }
            __runOriginal = false;
            return false;
        }
    }

#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(SaveRoutine), nameof(SaveRoutine.MoveNext))]
#endif
    private static class SyncGate
    {
#if MONO
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(GlobalSaveData), "Save");
        [HarmonyPrefix] private static bool Prefix(object __instance, ref bool __result)
#else
        [HarmonyPrefix] private static bool Prefix(SaveRoutine __instance, ref bool __result)
#endif
        {
#if MONO
            if (MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") != 0
                || Prepare(MonoStateMachineHelper.GetField<GlobalSaveData>(__instance, "<>4__this"))) return true;
#else
            if (__instance.__1__state != 0 || Prepare(__instance.__4__this)) return true;
#endif
#if ANDROID
            ReportAndroidRejection();
#endif
            try
            {
#if MONO
                var boxed = MonoStateMachineHelper.GetField<Routine.Return<SaveLoadResult>>(__instance, "return");
#else
                var boxed = __instance.@return;
#endif
                boxed.value = SaveLoadResult.Save | SaveLoadResult.Failure;
#if MONO
                MonoStateMachineHelper.SetField(__instance, "return", boxed);
#elif IL2CPP
                __instance.@return = boxed;
                if (MusketeerNativeSave.ReadSyncReturnCode(__instance.@return) != 0x88)
                    KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[BankNative] boxed readback failed");
#else
                __instance.@return = boxed;
                if ((int)__instance.@return.value != 0x88)
                    KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[BankNative] boxed readback failed");
#endif
            }
            catch (Exception) { /* this call remains blocked; no owner fault */ }
#if MONO
            MonoStateMachineHelper.SetField(__instance, "<>1__state", -1);
#else
            __instance.__1__state = -1;
#endif
            __result = false;
            return false;
        }
    }
}

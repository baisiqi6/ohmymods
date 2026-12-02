extern alias ShieldShopFixture;
extern alias ShieldRuntimeFixture;

using System.Reflection;
using Shop = ShieldShopFixture;
using Runtime = ShieldRuntimeFixture;
using ShopClock = ShieldShopFixture.UnityEngine.Time;
using RuntimeRoot = ShieldRuntimeFixture.UnityEngine.GameObject;
using System.Collections;

internal static class HeavyShieldCases
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    internal static void ShopCaches()
    {
        var assembly = typeof(Shop.Managers).Assembly;
        Type program = assembly.GetType("Program", true);
        Type shell = assembly.GetType("KingdomEnhancedMod.HeavyShieldShopShell", true);
        Type kinds = assembly.GetType("KingdomEnhancedMod.HeavyShieldPurchaseKind", true);
        Type identity = assembly.GetType("KingdomEnhancedMod.HeavyShieldIdentity", true);
        void Setup(bool mold = false) => Call(program, "Setup", mold, false);
        void Tick() => Call(shell, "Tick", true);
        Shop.PayableComponent Point(string kind) => (Shop.PayableComponent)Call(program, "Point", Enum.Parse(kinds, kind));
        Shop.Player Player() => Shop.Managers.Inst.kingdom.playerOne;

        Setup();
        var point = Point("Mold");
        var pool = Shop.Managers.Inst.pools.BowPool;
        Require(!point.forceBlockPayment && point.Owner.CanPay(Player()), "creation seeds the bow cache");
        Shop.Managers.Inst.pools.BowPool = null;
        Tick();
        Require(!point.forceBlockPayment && !point.Owner.CanPay(Player()), "hot gate uses cached bow; admission reads live");
        ShopClock.unscaledTime += .51f;
        Tick();
        Require(point.forceBlockPayment, "bow cache refresh blocks idle gates on loss");
        Shop.Managers.Inst.pools.BowPool = pool;
        ShopClock.unscaledTime += .51f;
        Tick();
        Require(!point.forceBlockPayment && point.Owner.CanPay(Player()), "idle gates reopen after pool re-resolution");

        var postbox = Shop.NetworkPostbox.Instance;
        postbox.SemiStaticObjects.Remove(point.parentHeaderRef.NetID);
        Tick();
        Require(postbox.SemiStaticObjects.Count == 4 && !point.Owner.CanPay(Player()),
            "stable postbox caches periodic checks while admission detects the lost header");
        ShopClock.unscaledTime += .51f;
        Tick();
        Require(postbox.SemiStaticObjects.Count == 0, "header poll retires shop after cached window");

        Setup();
        postbox = Shop.NetworkPostbox.Instance;
        Shop.NetworkPostbox.Instance = new Shop.NetworkPostbox();
        Tick();
        Require(postbox.SemiStaticObjects.Count == 0, "postbox replacement bypasses positive cache immediately");

        Setup();
        point = Point("Mold");
        point.Start(Player());
        Call(program, "Fill", Player(), Shop.CurrencyType.Gems, point.Price);
        Shop.Managers.Inst.pools.BowPool = null;
        Require(point.Owner.CanPay(Player()), "running gem transaction remains payable after pool loss");
        point.CompleteNative(Player());
        Require((int)Field(identity, "GemCommits", Static).GetValue(null) == 1, "armed gems still commit before pool validation");

        Setup();
        point = Point("Mold");
        postbox = Shop.NetworkPostbox.Instance;
        point.Start(Player());
        postbox.SemiStaticObjects.Remove(point.parentHeaderRef.NetID);
        Tick();
        Require(postbox.SemiStaticObjects.Count == 0, "armed transaction bypasses header cache and retires on header loss");

        Setup(mold: true);
        point = Point("ShieldLeft");
        point.Start(Player());
        Call(program, "Fill", Player(), Shop.CurrencyType.Coins, point.Price);
        point.CompleteNative(Player());
        var bow = Shop.Pool.LastIssued;
        var rack = bow.transform.position;
        Shop.Managers.Inst.pools.BowPool = null;
        var shopRoot = (Shop.UnityEngine.GameObject)Field(shell, "_object", Static).GetValue(null);
        shopRoot.transform.position += new Shop.UnityEngine.Vector3(2, 0, 0);
        Call(shell, "ObservePaidBow", bow);
        Require(Math.Abs(bow.transform.position.x - (rack.x + 2f)) < .0001f && Shop.Pool.SpawnCalls == 1,
            "paid bow follows its relocated rack without a live pool or issuing a replacement");
    }

    internal static void RuntimeOwnership()
    {
        var assembly = typeof(Runtime.Managers).Assembly;
        Type owner = assembly.GetType("KingdomEnhancedMod.HeavyShieldRuntime", true);
        Type state = assembly.GetType("KingdomEnhancedMod.HeavyShieldSavedCombatState", true);
        Type fixtureType = assembly.GetType("Fixture", true);
        using var fixture = (IDisposable)Activator.CreateInstance(fixtureType, Instance, null,
            new[] { false, Enum.ToObject(assembly.GetType("KingdomEnhancedMod.HeavyShieldQuota+Side", true), 1), (object)0 }, null);
        var wear = Activator.CreateInstance(state, 1, false, false);
        Require((bool)fixtureType.GetMethod("Attach", Instance).Invoke(fixture, new[] { wear }), "runtime attaches carrier");
        var rows = (IDictionary)Field(owner, "Entries", Static).GetValue(null);
        object entry = rows.Values.Cast<object>().Single();
        var markerField = Field(entry.GetType(), "TargetMarker", Instance);
        var marker = (Runtime.UnityEngine.Component)markerField.GetValue(entry);
        var carrier = (RuntimeRoot)Field(fixtureType, "Go", Instance).GetValue(fixture);
        var targetLife = Field(entry.GetType(), "TargetLife", Instance).GetValue(entry);
        var proof = owner.GetMethod("OriginalSourceLife", Static);
        Require(marker != null && ReferenceEquals(marker.gameObject, carrier), "entry caches the carrier marker");

        Type markerType = marker.GetType();
        carrier.Components.Remove(markerType);
        try
        {
            Require((bool)proof.Invoke(null, new[] { entry, targetLife, (object)false }), "valid cache needs no marker lookup");
            marker.gameObject = new RuntimeRoot("foreign marker root");
            Require(!(bool)proof.Invoke(null, new[] { entry, targetLife, (object)false }), "foreign marker cannot prove source life");
            Require(markerField.GetValue(entry) == null, "failed re-resolution discards the foreign marker");
        }
        finally
        {
            marker.gameObject = carrier;
            carrier.Components[markerType] = marker;
        }
        Require((bool)proof.Invoke(null, new[] { entry, targetLife, (object)false })
            && ReferenceEquals(marker, markerField.GetValue(entry)), "source life recovers by resolving the current marker");

        var world = Runtime.Managers.Inst.world;
        var layer = world.gameLayer;
        Require((bool)Call(owner, "SameRoot", entry, true) && (bool)Call(owner, "InWorld", carrier), "carrier is owned by live layer");
        try
        {
            world.gameLayer = new RuntimeRoot("replacement layer").transform;
            Require(!(bool)Call(owner, "SameRoot", entry, true) && !(bool)Call(owner, "InWorld", carrier),
                "a replacement layer revokes write and restoration authority immediately");
        }
        finally { world.gameLayer = layer; }
    }

    private static FieldInfo Field(Type type, string name, BindingFlags flags)
        => type.GetField(name, flags) ?? throw new MissingFieldException(type.FullName, name);

    private static object Call(Type type, string name, params object[] args)
        => type.GetMethod(name, Static).Invoke(null, args);

    private static void Require(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }
}

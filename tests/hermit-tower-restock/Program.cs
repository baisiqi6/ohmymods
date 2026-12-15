using KingdomEnhancedMod;
using UnityEngine;
using static KingdomEnhancedMod.HermitTowerRestock;
using static KingdomEnhancedMod.PatchEconomy_AutoRestock;
using Status = PayableShield.Status;

var cases = new Action[] { Classification, StatusAndShipment, SeedAndEvents, ContextChanges, FailClosed, PurchaseGates };
int failed = 0;
foreach (var test in cases)
{
    Reset();
    Pool.Ready = true;
    try
    {
        test();
        Console.WriteLine("PASS " + test.Method.Name);
    }
    catch (Exception e)
    {
        failed++;
        Console.Error.WriteLine("FAIL " + test.Method.Name + ": " + e.Message);
    }
}
Console.WriteLine($"{cases.Length - failed}/{cases.Length} passed");
return failed == 0 ? 0 : 1;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static Managers Context() => new()
{
    world = new World { gameLayer = new GameObject().transform },
    kingdom = new Kingdom()
};

static PayableShield Shield(Managers managers, string prefab = "ToolShield", Status status = Status.Empty)
{
    Transform layer = managers.world.gameLayer;
    return new PayableShield
    {
        gameObject = new GameObject(layer),
        syncMediator = new TowerKnight { gameObject = new GameObject(layer) },
        syncSelf = false,
        shieldPrefab = new Component { gameObject = new GameObject { name = prefab } },
        shieldPosition = new GameObject(layer).transform,
        status = status
    };
}

static void Classification()
{
    Check(Classify(false, true, "ToolBerserkerLeader", "BerzerkerTowerShop") == TowerKind.None, "castle");
    Check(Classify(false, false, "ToolShield", null) == TowerKind.None, "missing mediator");
    Check(Classify(true, true, "ToolShield", null) == TowerKind.None, "self sync");
    Check(Classify(true, false, null, "BerzerkerTowerShop") == TowerKind.None, "missing prefab");
    Check(Classify(true, false, "", "BerzerkerTowerShop") == TowerKind.None, "empty prefab name");
    Check(Classify(true, false, "ToolBerserkerLeader", null) == TowerKind.BerserkerTower, "leader prefab");
    Check(Classify(true, false, "ToolShield", "BerzerkerTowerShop_norselands(Clone)") == TowerKind.BerserkerTower, "shop prefix");
    Check(Classify(true, false, "toolberserkerleader", "berzerkertowershop") == TowerKind.KnightTower, "ordinal identity");

    var managers = Context();
    for (int i = 0; i < 4; i++)
    {
        var castle = Shield(managers);
        castle.syncMediator = null;
        castle.syncSelf = true;
        managers.kingdom.Register(castle);
    }
    var missing = Shield(managers);
    missing.shieldPrefab = null;
    managers.kingdom.Register(missing);
    managers.kingdom.Register(Shield(managers));
    managers.kingdom.Register(Shield(managers, "ToolBerserkerLeader"));
    Check(Refresh(managers, false), "seed");
    Check(TotalCount(RoleKnightTower) == 1 && TotalCount(RoleBerserkerTower) == 1, "only the two mediated shields count");
}

static void StatusAndShipment()
{
    foreach (Status status in Enum.GetValues<Status>().Append((Status)99))
    {
        bool shipped = status is Status.Available or Status.Taken;
        var target = new PayableShield { status = status };
        Check(IsDeficitStatus(status) == (status is Status.Empty or Status.Broken), $"deficit {status}");
        Check(IsConfirmedShippedStatus(status) == shipped, $"confirmation rule {status}");
        Check(ConfirmShipped(target, out var error) == shipped && (error == null) == shipped, $"shipment {status}");
    }
    Check(!ConfirmShipped(new Payable(), out _), "wrong payable type");
    Check(!ConfirmShipped(null, out _), "no target");
}

static void SeedAndEvents()
{
    var managers = Context();
    var seed = Shield(managers, status: Status.Taken);
    managers.kingdom.Register(seed);
    managers.kingdom.Register(seed);
    Check(!IsReady && TotalCount(RoleKnightTower) == 0, "seed is lazy");
    Check(Refresh(managers, false) && TotalCount(RoleKnightTower) == 1 && TakenCount(RoleKnightTower) == 1, "seed deduplication");
    long previous = HermitTowerRestock.Version;
    managers.kingdom.ClearRegistry();
    managers.kingdom.Register(Shield(managers, status: Status.Available));
    Check(Refresh(managers, true) && HermitTowerRestock.Version == previous && TakenCount(RoleKnightTower) == 1, "forced refresh reuses the seed");

    var delayed = Shield(managers, "ToolBerserkerLeader", Status.Broken);
    TowerKnight mediator = delayed.syncMediator;
    delayed.syncMediator = null;
    delayed.syncSelf = true;
    HookAddShield(managers.kingdom, delayed);
    Check(Refresh(managers, false) && TotalCount(RoleBerserkerTower) == 0, "unbound load-time shield");
    delayed.syncMediator = mediator;
    delayed.syncSelf = false;
    HookAddShield(managers.kingdom, delayed);
    Check(Refresh(managers, false) && OpenCount(RoleBerserkerTower) == 1, "late mediator establishes eligibility");
    var output = new List<Payable>();
    GetPayables(RoleBerserkerTower, output);
    Check(output.SequenceEqual(new[] { delayed }), "tracked shield appears once");
    previous = HermitTowerRestock.Version;
    delayed.status = Status.Available;
    Check(Refresh(managers, true) && HermitTowerRestock.Version > previous && AvailableCount(RoleBerserkerTower) == 1
        && OpenCount(RoleBerserkerTower) == 0, "shipment updates counts and version");

    HookRemoveShield(new Kingdom(), delayed);
    Check(Refresh(managers, false) && TotalCount(RoleBerserkerTower) == 1, "foreign remove ignored");
    HookRemoveShield(managers.kingdom, delayed);
    Check(Refresh(managers, false) && TotalCount(RoleBerserkerTower) == 0, "remove drops the shield");
    GetPayables(RoleBerserkerTower, output);
    Check(output.Count == 0, "output clears on remove");
}

static void ContextChanges()
{
    foreach (Action<Managers> change in new Action<Managers>[]
    {
        m => m.world = new World { gameLayer = m.world.gameLayer },
        m => m.world.gameLayer = new GameObject().transform,
        m => m.world.gameLayer.gameObject.scene.handle++,
        m => m.kingdom = new Kingdom(),
        _ => Reset()
    })
    {
        Reset();
        var managers = Context();
        Check(Refresh(managers, false), "empty context");
        HookAddShield(managers.kingdom, Shield(managers));
        Check(Refresh(managers, false) && TotalCount(RoleKnightTower) == 1, "event tracked");
        change(managers);
        Check(Refresh(managers, false) && TotalCount(RoleKnightTower) == 0, "context clears old events");
    }
}

static void FailClosed()
{
    var managers = Context();
    managers.kingdom.SetRegistryReady(false);
    Check(!Refresh(managers, false) && !IsReady, "missing registry cannot publish an empty snapshot");
    var addedBeforeSeed = Shield(managers, status: Status.Broken);
    HookAddShield(managers.kingdom, addedBeforeSeed);
    HookAddShield(new Kingdom(), Shield(managers));
    managers.kingdom.SetRegistryReady(true);
    managers.kingdom.Register(addedBeforeSeed);
    Check(Refresh(managers, true) && OpenCount(RoleKnightTower) == 1, "retry merges seed and events");
    addedBeforeSeed.shieldPrefab.gameObject = null;
    Check(!Refresh(managers, false) && !IsReady, "failed live read invalidates the snapshot");
    Check(!CanPurchase(addedBeforeSeed, RoleKnightTower, out _), "unready snapshot blocks purchase");
}

static void PurchaseGates()
{
    var managers = Context();
    var shield = Shield(managers);
    managers.kingdom.Register(shield);
    Check(Refresh(managers, false) && CanPurchase(shield, RoleKnightTower, out _), "ready empty shield");
    Check(!CanPurchase(shield, RoleBerserkerTower, out _), "wrong role");
    shield.status = Status.Available;
    Check(!CanPurchase(shield, RoleKnightTower, out var reason) && reason == "隐士塔已就绪", "available blocked");
    shield.status = Status.Broken;
    shield.castleConstructing = true;
    Check(!CanPurchase(shield, RoleKnightTower, out _), "building");
    shield.castleConstructing = false;
    Pool.Ready = false;
    Check(!CanPurchase(shield, RoleKnightTower, out reason) && reason == "对象池未就绪", "pool");
    Pool.Ready = true;
    shield.syncMediator.enabled = false;
    Check(!CanPurchase(shield, RoleKnightTower, out _), "disabled mediator");
    shield.syncMediator.enabled = true;
    shield.gameObject.scene.handle++;
    Check(!CanPurchase(shield, RoleKnightTower, out _), "wrong scene");
}

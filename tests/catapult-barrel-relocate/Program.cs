using KingdomEnhancedMod;
using UnityEngine;
using Hooks = KingdomEnhancedMod.PatchWorld_CatapultBarrelRelocate;

internal static class Program
{
    private static int _passed, _failed;

    private static int Main()
    {
        Run("policy load, settle and distance boundaries", PolicyBoundaries);
        Run("host moves the stack and conserves all queued barrels", FullEjection);
        Run("retreat reanchors without ejecting and still converts on later advance", RetreatDoesNotEject);
        Run("pool capacity stops partial ejection without recycling", PartialEjection);
        Run("missing pool or workshop keeps the full queue", MissingPoolOrWorkshop);
        Run("failed or inactive spawns are reclaimed and clear work without debiting the queue", FailedSpawn);
        Run("empty stack uses its own threshold and stays active for future deliveries", EmptyStack);
        Run("formation and a wall not yet reached do not eject", HostMovementGates);
        Run("initial and deserialize frames do not eject", LoadGates);
        Run("client receive and SetState repair only the visual transform", ClientVisual);
        Run("client attach drift repairs local pose even below the distance threshold", ClientAttachedDrift);
        Run("world, scene, disable and instance changes invalidate anchors", IdentityAndCleanup);
        Run("pooled catapult reuse preserves prefab pose and load guard", PooledReuse);
        Run("mod, play state, layer ancestry and finite position gate relocation", WorldGates);
        Run("replication waits for catch-up and registration when online", RpcGates);
        Console.WriteLine($"RESULT passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try { test(); _passed++; Console.WriteLine("PASS " + name); }
        catch (Exception ex) { _failed++; Console.WriteLine("FAIL " + name + " " + ex.Message); }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Near(Vector3 actual, Vector3 expected) =>
        Check((actual - expected).Native.LengthSquared() < 0.00001f, $"expected {expected}, got {actual}");

    private sealed class Rig
    {
        internal readonly World World = new();
        internal readonly Catapult Cat;
        internal readonly PayableWorkshopBarrel Shop;
        internal readonly Vector3 Offset = new(1, 2, 3);
        internal readonly Vector3 Scale = new(2, 3, 1);
        internal readonly Quaternion Rotation = Quaternion.EulerZ(0.3f);
        internal Transform Stack => Cat.storedBarrelParent.transform;

        internal Rig(int queued, bool start = true, Side side = Side.Right, float initialX = 0f)
        {
            Managers.Inst = new() { world = World, game = new Game(), kingdom = new Kingdom() };
            NetworkBigBoss.IsClientPresent = true;
            NetworkBigBoss.HasWorldAuth = NetworkBigBoss.HasClientCaughtUp = true;
            ModConfig.Enabled.Value = true;
            BiomeData.Current = new();
            Pool.Available = new();
            Pool.SpawnCalls = Pool.DespawnCalls = Pool.Recycles = Pool.FailSetupOn = Pool.InactiveOn = 0;
            Time.frameCount++;
            Cat = new Catapult
            {
                gameObject = new GameObject(World.gameLayer),
                queuedOilBarrels = queued,
                side = side,
                AtWall = true
            };
            Cat.Pointer = (IntPtr)Cat.Id;
            Cat.transform.localPosition = new Vector3(initialX, 0, 0);
            Cat.storedBarrelParent = new GameObject(Cat.transform);
            Stack.localPosition = Offset;
            Stack.localRotation = Rotation;
            Stack.localScale = Scale;
            Shop = new PayableWorkshopBarrel { gameObject = new GameObject(new GameObject(World.gameLayer).transform) };
            Shop.transform.localPosition = new Vector3(-20, 0.5f, -2);
            Cat.owningWorkshop = new PayableWorkshop { barrelCounterpart = Shop };
            Pool.OriginalPrefab = Shop.rollableBarrelPrefab;
            Hooks.Awake.Prefix(Cat);
            Cat.Awake();
            State(Catapult.State.Ready);
            if (start) FinishStart();
        }

        internal void FinishStart()
        {
            Hooks.Start.Postfix(Cat);
            Time.frameCount++;
        }

        internal void State(Catapult.State state)
        {
            Cat.SetState(state);
            Hooks.SetState.Postfix(Cat, state);
        }

        internal void Move(float x)
        {
            State(Catapult.State.Moving);
            Cat.transform.localPosition = new Vector3(x, 0, 0);
        }

        internal void Advance(float x = 12)
        {
            Move(x);
            State(Catapult.State.Reloading);
        }

        internal void CheckAnchored()
        {
            Check(Stack.parent == World.gameLayer, "active stack detached to the game layer");
            Near(Stack.position, Cat.transform.TransformPoint(Offset));
            Near(Stack.lossyScale, Scale);
            Check(Quaternion.Angle(Stack.rotation, Rotation) < 0.1f, "prefab rotation preserved");
        }

        internal void CheckStock(int queued, int active, int sends)
        {
            Check(Cat.queuedOilBarrels == queued && Cat.Displayed == queued, "queue and visuals agree");
            Check(Shop._activeBarrels.Count == active, "expected number of registered barrels");
            Check(Cat.Sends == sends, "queue RPC count");
        }
    }

    private static void PolicyBoundaries()
    {
        var policy = new CatapultBarrelRelocatePolicy();
        policy.ObserveMoving();
        Check(!policy.TrySettle(true), "initialization cannot arm relocation");
        policy.FinishLoad();
        policy.ObserveMoving();
        Check(!policy.TrySettle(false) && policy.TrySettle(true) && !policy.TrySettle(true), "settle exactly once");
        policy.ObserveMoving();
        policy.ClearMovement();
        Check(!policy.TrySettle(true), "formation or invalid world clears movement");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(2, 6, 1, 1) == RelocateAction.None, "right 4 units exact");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(2, 6.01f, 1, 1) == RelocateAction.ReanchorAndEject, "right past 4 units advances");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(6, -2, 1, 1) == RelocateAction.ReanchorOnly, "right retreat reanchors without ejecting");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(2, -2, -1, 1) == RelocateAction.None, "left 4 units exact");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(2, -2.01f, -1, 1) == RelocateAction.ReanchorAndEject, "left past 4 units advances");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(-2, 6, -1, 1) == RelocateAction.ReanchorOnly, "left retreat reanchors without ejecting");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(2, 10, 0, 1) == RelocateAction.ReanchorOnly, "unknown side never ejects");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(1, 1.5f, 1, 0) == RelocateAction.None, "0.5 units exact");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(1, 1.51f, 1, 0) == RelocateAction.ReanchorOnly, "empty stack lower threshold");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(1, 0.49f, 1, 0) == RelocateAction.ReanchorOnly, "empty stack lower threshold retreat");
        Check(!CatapultBarrelRelocatePolicy.ShouldSnapVisual(float.PositiveInfinity, 1, true), "no non-finite snap");
        Check(CatapultBarrelRelocatePolicy.EvaluateRelocate(float.MaxValue, -float.MaxValue, -1, 1) == RelocateAction.None, "overflowing distance fails closed");
        Check(CatapultBarrelRelocatePolicy.CanSpawn(0, 0, int.MaxValue), "uncapped pool");
        Check(CatapultBarrelRelocatePolicy.CanSpawn(2, 1, 2), "cached member in full pool");
        Check(!CatapultBarrelRelocatePolicy.CanSpawn(2, 0, 2), "active member must not be recycled");
    }

    private static void FullEjection()
    {
        foreach (var (side, targetX) in new[] { (Side.Left, -12f), (Side.Right, 12f) })
        {
            var r = new Rig(3, side: side);
            r.Advance(targetX);
            r.CheckAnchored();
            r.CheckStock(0, 3, 1);
            Check(Managers.Inst.kingdom.WorkCount == 3, "active barrels registered as work");
            foreach (var barrel in r.Shop._activeBarrels)
            {
                Check(barrel.Owner == r.Shop && barrel.Target == r.Cat && barrel.Side == side,
                    "original workshop and the advanced catapult own the barrel");
                Check(barrel.enabled && !barrel._delivered, "pooled state initialized");
                Check(barrel.transform.parent == r.Shop.transform.parent.parent, "native spawn container");
                Near(barrel.transform.position, new Vector3(1, 0.5f, -2));
                Near(barrel.transform.localScale, new Vector3((float)side, 1, 1));
            }
            r.State(Catapult.State.Ready);
            r.CheckStock(0, 3, 1);
        }
    }

    private static void RetreatDoesNotEject()
    {
        foreach (var (side, outerX, innerX) in new[]
        {
            (Side.Right, 24f, 10f),
            (Side.Left, -24f, -10f)
        })
        {
            var r = new Rig(3, side: side, initialX: outerX);
            r.Advance(innerX);
            r.CheckAnchored();
            r.CheckStock(3, 0, 0);
            Check(Pool.SpawnCalls == 0 && Managers.Inst.kingdom.WorkCount == 0, "retreat never ejects behind fallen wall");

            r.Advance(outerX);
            r.CheckAnchored();
            r.CheckStock(0, 3, 1);
            Near(r.Shop._activeBarrels.First().transform.position, new Vector3(innerX + r.Offset.x, 0.5f, -2));
        }
    }

    private static void PartialEjection()
    {
        var r = new Rig(4);
        var inFlight = new RollableOilBarrel();
        r.Shop._activeBarrels.Add(inFlight);
        Pool.Available.capacity = Pool.Available.total = 2;
        Pool.Available.cached = 1;
        r.Advance();
        r.CheckAnchored();
        r.CheckStock(3, 2, 1);
        Check(Pool.SpawnCalls == 1 && Pool.Recycles == 0 && inFlight.gameObject.activeSelf, "old active barrel intact");
    }

    private static void MissingPoolOrWorkshop()
    {
        var r = new Rig(2);
        Pool.Available = null;
        r.Advance();
        r.CheckAnchored();
        r.CheckStock(2, 0, 0);
        r.Cat.owningWorkshop = null;
        r.Advance(24);
        r.CheckAnchored();
        r.CheckStock(2, 0, 0);
        Check(Pool.SpawnCalls == 0, "no native spawn without required resources");
    }

    private static void FailedSpawn()
    {
        var r = new Rig(3);
        Pool.FailSetupOn = 2;
        r.Advance();
        r.CheckAnchored();
        r.CheckStock(2, 1, 1);
        Check(Pool.DespawnCalls == 1 && Pool.SpawnCalls == 2, "failed registration setup was rolled back");
        Check(Managers.Inst.kingdom.WorkCount == 1
            && Managers.Inst.kingdom.CheckWork(r.Shop._activeBarrels.Single()),
            "only surviving barrel keeps kingdom work registration");
        r = new Rig(3);
        Pool.InactiveOn = 1;
        r.Advance();
        r.CheckAnchored();
        r.CheckStock(3, 0, 0);
        Check(Pool.DespawnCalls == 1 && Pool.SpawnCalls == 1 && Managers.Inst.kingdom.WorkCount == 0,
            "inactive spawn was reclaimed with no leaked work");
    }

    private static void EmptyStack()
    {
        var r = new Rig(0);
        r.Advance(0.5f);
        Near(r.Stack.position, r.Offset);
        r.Advance(1);
        r.CheckAnchored();
        r.CheckStock(0, 0, 0);
        Check(r.Cat.storedBarrelParent.activeSelf, "future deliveries can show here");
    }

    private static void HostMovementGates()
    {
        var r = new Rig(2);
        r.Advance(4);
        Near(r.Stack.position, r.Offset);
        r.Move(12);
        r.Cat._currentFormation = new object();
        Hooks.TryRecruit.Postfix(r.Cat);
        r.State(Catapult.State.Moving);
        r.State(Catapult.State.Ready);
        r.Cat._currentFormation = null;
        r.State(Catapult.State.Ready);
        Check(Pool.SpawnCalls == 0, "formation movement never carries over");
        r.Cat.AtWall = false;
        r.Advance(16);
        Check(Pool.SpawnCalls == 0, "arrival must be confirmed");
        r.Cat.AtWall = true;
        r.State(Catapult.State.Ready);
        r.CheckStock(0, 2, 1);
    }

    private static void LoadGates()
    {
        var r = new Rig(2, start: false);
        r.Advance();
        Hooks.Start.Postfix(r.Cat);
        r.Advance();
        Time.frameCount++;
        r.Move(13);
        Hooks.DeserializeFromData.Prefix(r.Cat);
        r.Advance();
        Hooks.DeserializeFromData.Postfix(r.Cat);
        r.Advance();
        Time.frameCount++;
        r.State(Catapult.State.Ready);
        Check(r.Cat.queuedOilBarrels == 2 && Pool.SpawnCalls == 0, "no conversion from initial or deserialize transitions");
        r.Advance(14);
        r.CheckStock(0, 2, 1);
    }

    private static void ClientVisual()
    {
        var r = new Rig(2);
        NetworkBigBoss.HasWorldAuth = false;
        Managers.Inst.game.state = Game.State.NetworkClientPlaying;
        r.Cat.transform.localPosition = new Vector3(12, 0, 0);
        Hooks.RecvStateUpdate.Postfix(r.Cat);
        r.CheckAnchored();
        r.CheckStock(2, 0, 0);
        r.Cat.transform.localPosition = new Vector3(24, 0, 0);
        r.State(Catapult.State.Reloading);
        r.CheckAnchored();
        r.CheckStock(2, 0, 0);
        Check(Pool.SpawnCalls == 0, "client never calls the pool");
    }

    private static void ClientAttachedDrift()
    {
        var r = new Rig(2);
        NetworkBigBoss.HasWorldAuth = false;
        r.Cat.transform.localPosition = new Vector3(3, 0, 0);
        r.Cat.SetState(Catapult.State.Moving);
        r.Cat.queuedOilBarrels = 0;
        r.Cat.RecvOilNum();
        r.Stack.localScale = Vector3.One;
        r.Stack.localRotation = Quaternion.identity;
        Hooks.RecvOilNum.Postfix(r.Cat);
        Check(r.Stack.parent == r.Cat.transform && !r.Cat.storedBarrelParent.activeSelf, "empty moving client keeps stack attached");
        Near(r.Stack.localPosition, r.Offset);
        Near(r.Stack.localScale, r.Scale);
        Check(Quaternion.Angle(r.Stack.localRotation, r.Rotation) < 0.1f, "client repairs local rotation");
        r.CheckStock(0, 0, 0);
        Check(Pool.SpawnCalls == 0, "client never converts barrels");
    }

    private static void IdentityAndCleanup()
    {
        foreach (Action<Rig> invalidate in new Action<Rig>[]
        {
            r => Managers.Inst.world = new World { gameLayer = r.World.gameLayer },
            r => r.World.gameLayer.gameObject.scene = new(2),
            r => Hooks.OnDisable.Postfix(r.Cat),
            r => r.Cat.Id++
        })
        {
            var r = new Rig(2);
            r.Move(12);
            invalidate(r);
            r.State(Catapult.State.Ready);
            Check(r.Cat.queuedOilBarrels == 2 && Pool.SpawnCalls == 0, "invalid anchor cannot eject");
            Near(r.Stack.position, r.Offset);
        }
    }

    private static void PooledReuse()
    {
        var r = new Rig(2, side: Side.Right);
        r.Advance(12);
        r.CheckStock(0, 2, 1);
        r.Shop._activeBarrels.Clear();
        r.Cat.Sends = 0;
        Pool.SpawnCalls = 0;

        // Simulate movement in life #1 cut short by Pool.Despawn (OnDisable without Destroy).
        r.Cat.queuedOilBarrels = 2;
        r.Move(20);
        r.Cat.gameObject.SetActive(false);
        Hooks.OnDisable.Postfix(r.Cat);

        // Respawn same pointer & InstanceId from pool at workshop X=30 without Awake/Start.
        r.Cat.transform.localPosition = new Vector3(30, 0, 0);
        r.Cat.gameObject.SetActive(true);
        Hooks.OnEnable.Postfix(r.Cat);
        Check(r.Stack.parent == r.Cat.transform && !r.Cat.storedBarrelParent.activeSelf,
            "pooled reuse reattaches stack before placement");
        Near(r.Stack.localPosition, r.Offset);
        Near(r.Stack.localScale, r.Scale);
        Check(Quaternion.Angle(r.Stack.localRotation, r.Rotation) < 0.1f, "prefab rotation survives reuse");

        // Same-frame settle protection + cleared prior WasMoving prevent immediate ejection.
        r.Advance(36);
        Check(r.Cat.queuedOilBarrels == 2 && Pool.SpawnCalls == 0, "reuse frame stays protected");
        r.CheckAnchored();

        // Advance in life #2 converts from the life #2 wall X=36.
        Time.frameCount++;
        r.Advance(45);
        r.CheckAnchored();
        r.CheckStock(0, 2, 1);
        Near(r.Shop._activeBarrels.First().transform.position, new Vector3(36 + r.Offset.x, 0.5f, -2));
    }

    private static void WorldGates()
    {
        foreach (Action<Rig> inhibit in new Action<Rig>[]
        {
            _ => ModConfig.Enabled.Value = false,
            _ => Managers.Inst.game.state = Game.State.Loading,
            r => r.World.gameLayer.gameObject.SetActive(false),
            r => r.Cat.transform.parent = new GameObject().transform,
            r => r.Cat.gameObject.scene = new(2),
            r => r.Stack.localPosition = new Vector3(1, float.NaN, 3)
        })
        {
            var r = new Rig(2);
            r.Move(12);
            inhibit(r);
            r.State(Catapult.State.Ready);
            Check(r.Cat.queuedOilBarrels == 2 && Pool.SpawnCalls == 0, "invalid scope cannot eject");
        }
    }

    private static void RpcGates()
    {
        var offline = new Rig(2);
        NetworkBigBoss.IsClientPresent = false;
        NetworkBigBoss.HasClientCaughtUp = false;
        offline.Cat.parentHeaderRef = null;
        offline.Cat._oilQueueIndex = -1;
        offline.Advance();
        offline.CheckAnchored();
        offline.CheckStock(0, 2, 0);

        foreach (Action<Rig> inhibit in new Action<Rig>[]
        {
            _ => NetworkBigBoss.HasClientCaughtUp = false,
            r => r.Cat.parentHeaderRef = null,
            r => r.Cat._oilQueueIndex = -1
        })
        {
            var r = new Rig(2);
            inhibit(r);
            r.Advance();
            r.CheckAnchored();
            r.CheckStock(2, 0, 0);
            Check(Pool.SpawnCalls == 0, "unsynced multiplayer host keeps queue intact");
        }

        var online = new Rig(2);
        online.Advance();
        online.CheckAnchored();
        online.CheckStock(0, 2, 1);
    }
}

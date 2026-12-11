using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private const PayableShop.ShopType JavelinShop = PayableShop.ShopType.JavelinShop;
    private static readonly (int Index, string Name)[] Worlds =
        [(0, "Europe"), (1, "Shogun"), (2, "DeadLands"), (3, "Norse"), (5, "Greece")];
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        TestShops();
        TestPools();
        TestBoats();
        Console.WriteLine($"RESULT: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestShops()
    {
        foreach (var (biome, name) in Worlds)
            Run($"{name} queues one unsided shop at Castle3+", f =>
            {
                BiomeHolder.Inst.BiomeIndex = biome;
                foreach (var level in new[] { Castle.Level.Castle3, Castle.Level.Castle6 })
                {
                    f.Castle.level = level;
                    f.Planner._queuedShopPlacements.Clear();
                    f.EnsureShop();
                    Require(f.Planner._queuedShopPlacements.Count == 1, $"No unique queue entry at {level}");
                    var entry = f.Planner._queuedShopPlacements[0];
                    Require(entry.Type == JavelinShop && entry.Side is not null && !entry.Side.HasValue,
                        "Expected JavelinShop with boxed empty Nullable<Side> (HasValue=false)");
                }
                AssertAllPools(f);
            });

        foreach (var level in new[] { Castle.Level.Castle1, Castle.Level.Castle2 })
            Run($"{level} does not queue JavelinShop", f =>
            {
                f.Castle.level = level;
                AssertNoShop(f);
            });

        Run("Egypt leaves the native shop untouched", f =>
        {
            BiomeHolder.Inst.BiomeIndex = 6;
            AssertNoShop(f);
        });
        Run("Client without world authority does not queue", f =>
        {
            NetworkBigBoss.HasWorldAuth = false;
            AssertNoShop(f);
        });
        Run("Planner from another world is not ready", f =>
        {
            PatchRoles_Javelin.EnsureJavelinShop(f.Castle, new ShopPlanner());
            Require(f.Planner.StatusReads == 0 && f.Planner.QueueCalls == 0, "Used an uninitialized planner");
        });
        Run("Disabled mod does not queue", f =>
        {
            ModConfig.Enabled.Value = false;
            AssertNoShop(f);
        });

        Run("Already queued shop is not duplicated", f =>
        {
            f.Planner._queuedShopPlacements.Add((JavelinShop, new Il2CppSystem.Nullable<Side>()));
            f.EnsureShop();
            Require(f.Planner.QueueCalls == 0 && f.Planner._queuedShopPlacements.Count == 1,
                "Queued JavelinShop was duplicated");
            AssertAllPools(f);
        });
        Run("Placed Javelin shop is kept without requeue", f =>
        {
            f.Planner._placedShops[16] = f.Planner.shopTypePrefabPairs[JavelinShop];
            f.EnsureShop();
            Require(f.Planner.QueueCalls == 0 && f.Log.Warnings.Count == 0, "Valid placed shop was not recognized");
            AssertAllPools(f);
        });

        foreach (var kind in new[] { "foreign item", "no PayableShop", "no item", "failed tag read", "unreadable slot" })
            Run($"Slot 16 fails closed with {kind}", f =>
            {
                GameObject occupant = new("Occupant");
                if (kind is "foreign item" or "failed tag read")
                {
                    var item = new GameObject("Item", kind == "foreign item" ? "Bow" : "Javelin")
                    {
                        ThrowOnCompareTag = kind == "failed tag read"
                    };
                    occupant.Attach(new PayableShop { itemPrefab = item.Attach(new DroppableTool()) });
                }
                else if (kind == "no item")
                    occupant.Attach(new PayableShop());

                if (kind == "unreadable slot") f.Planner._placedShops = new GameObject[16];
                else f.Planner._placedShops[16] = occupant;
                AssertNoShop(f);
                Require(f.Log.Warnings.Count == 1, "Expected fail-closed warning");
                if (kind != "unreadable slot")
                    Require(f.Planner._placedShops[16] == occupant, "Foreign occupant was altered");
            });

        foreach (var missing in new[] { "prefab table", "prefab key", "raising", "placed", "queued" })
            Run($"Planner fails closed without {missing}", f =>
            {
                switch (missing)
                {
                    case "prefab table": f.Planner.shopTypePrefabPairs = null; break;
                    case "prefab key": f.Planner.shopTypePrefabPairs.Clear(); break;
                    case "raising": f.Planner.raisingShops = null; break;
                    case "placed": f.Planner._placedShops = null; break;
                    case "queued": f.Planner._queuedShopPlacements = null; break;
                }
                AssertNoShop(f);
                Require(f.Log.Errors.Count == 1, "Missing planner data was not logged");
            });

        Run("Queue exception is contained", f =>
        {
            f.Planner.ThrowOnQueue = true;
            f.EnsureShop();
            Require(f.Planner.QueueCalls == 1 && f.Log.Errors.Count == 1, "Queue failure was not logged and contained");
        });

        Run("ShopPlanner stub rejects C# null Nullable<Side> like IL2CPP interop", f =>
        {
            bool threw = false;
            try { f.Planner.QueueNewShopForPlacement(JavelinShop, null); }
            catch (NullReferenceException) { threw = true; }
            Require(threw, "Stub failed to reject C# null Nullable<Side>");
        });
    }

    private static void AssertNoShop(Fixture f)
    {
        f.EnsureShop();
        Require(f.Planner.StatusReads == 0 && f.Planner.QueueCalls == 0, "Touched the guarded shop queue");
        Require(f.Pools.Created.Count == 0, "Registered pools through the guarded shop entry");
    }

    private static void TestPools()
    {
        Run("Pools register projectile, tool, then thrower and remain idempotent", f =>
        {
            f.EnsurePools();
            AssertAllPools(f);
            Require(f.Pools.Created.Select(pool => pool.prefab).SequenceEqual(f.Dependencies),
                "Wrong pool creation order");
            Require(Resources.Loads.Count == 0, "Ignored ready Holder or linked tool");
            int infoCount = f.Log.Info.Count;
            f.EnsurePools();
            AssertAllPools(f);
            Require(f.Pools.Created.Count == 3 && f.Log.Info.Count == infoCount,
                "Repeated registration created pools or repeated success logs");
        });

        Run("Client with no Holder registers resource-backed pools", f =>
        {
            Managers.Inst.holder = null;
            NetworkBigBoss.HasWorldAuth = false;
            f.EnsurePools();
            AssertAllPools(f);
            Require(Resources.Loads.SequenceEqual(new[] { "Prefabs/Characters/Egypt/JavelinThrower" }),
                "Missing character resource fallback");
        });
        Run("An unready Holder and an unlinked tool use resource paths", f =>
        {
            Managers.Inst.holder.tagCharacterPairs = null;
            f.Projectile.GetComponent<Arrow>()._droppableTool = null;
            f.EnsurePools();
            AssertAllPools(f);
            Require(Resources.Loads.SequenceEqual(
                new[] { "Prefabs/Characters/Egypt/JavelinThrower", "Prefabs/Objects/ToolJavelin" }),
                "Missing character or tool resource fallback");
        });
        Run("Missing assets are logged without hiding surviving pools", f =>
        {
            f.Thrower.GetComponent<JavelinThrower>()._arrowAttack = null;
            Resources.Assets.Remove("Prefabs/Objects/ToolJavelin");
            f.EnsurePools();
            Require(f.Log.Errors.Count == 2, "Missing projectile and tool were not both reported");
            AssertPool(f, f.Thrower, 127);
        });

        Run("Two InitPools cycles disable orphan pools before replacing them", f =>
        {
            f.EnsurePools();
            for (int i = 0; i < 2; i++)
            {
                var previous = f.Pools.cachedPools.ToArray();
                Require(previous.Length == 3, "Expected three prior pools");
                f.Pools.InitPools();
                f.EnsurePools();
                Require(previous.All(pool => !pool.gameObject.activeSelf && pool != null),
                    "Orphan was not disabled before deferred destruction");
                AssertAllPools(f);
                UnityEngine.Object.EndFrame();
                Require(previous.All(pool => pool == null), "Orphans were not destroyed");
                AssertAllPools(f);
            }
        });

        Run("Fake-null name and sync ID entries are replaced", f =>
        {
            var stale = f.Pools.CreatePoolFor(f.Projectile);
            UnityEngine.Object.Destroy(stale.gameObject);
            UnityEngine.Object.EndFrame();
            Require(stale is not null && stale == null, "Fixture did not produce Unity fake-null");
            f.Pools.cachedNamePoolPairs[f.Projectile.name] = stale;
            f.Pools.cachedSyncIdPoolPairs[129] = stale;
            f.EnsurePools();
            AssertAllPools(f);
        });

        Run("Live foreign sync ID is preserved", f =>
        {
            var foreign = f.Pools.CreatePoolFor(new GameObject("OtherProjectile"));
            foreign.sync = true;
            foreign.syncID = 129;
            f.Pools.cachedSyncIdPoolPairs[129] = foreign;
            f.EnsurePools();
            Require(f.Pools.cachedSyncIdPoolPairs[129] == foreign && Pool.GetPoolFromPrefabAsset(f.Projectile) == null,
                "Foreign sync ID was overwritten or conflicting pool was created");
            Require(f.Log.Errors.Count == 1, "Sync ID conflict not logged");
        });
        Run("Live foreign name is preserved", f =>
        {
            var foreign = f.Pools.CreatePoolFor(new GameObject(f.Tool.name));
            f.Pools.cachedNamePoolPairs[f.Tool.name] = foreign;
            f.EnsurePools();
            Require(f.Pools.cachedNamePoolPairs[f.Tool.name] == foreign && Pool.GetPoolFromPrefabAsset(f.Tool) == null,
                "Foreign name was overwritten or conflicting pool was created");
            Require(!f.Pools.cachedSyncIdPoolPairs.ContainsKey(128) && f.Log.Errors.Count == 1,
                "Registered conflicting tool by sync ID or failed to log name conflict");
        });
        Run("Existing non-sync fallback pool upgrades in place", f =>
        {
            var fallback = f.Pools.CreatePoolFor(f.Thrower);
            f.Pools.cachedPools.Add(fallback);
            f.Pools.cachedNamePoolPairs[f.Thrower.name] = fallback;
            f.EnsurePools();
            Require(AssertPool(f, f.Thrower, 127) == fallback && f.Pools.cachedPools.Count == 3,
                "Fallback was replaced, duplicated, or left unsynchronized");
        });
        Run("Existing pool with a different sync ID is left untouched", f =>
        {
            var existing = f.Pools.CreatePoolFor(f.Thrower);
            existing.sync = true;
            existing.syncID = 777;
            f.Pools.cachedSyncIdPoolPairs[777] = existing;
            f.EnsurePools();
            Require(existing.syncID == 777 && f.Pools.cachedSyncIdPoolPairs[777] == existing
                && !f.Pools.cachedSyncIdPoolPairs.ContainsKey(127) && f.Log.Errors.Count == 1,
                "Existing live sync ID was changed or conflict was not logged");
        });

        Run("Egypt leaves native pools alone", f =>
        {
            BiomeHolder.Inst.BiomeIndex = 6;
            f.EnsurePools();
            Require(f.Pools.Created.Count == 0 && Resources.Loads.Count == 0, "Egypt pool registration was intercepted");
        });
        Run("Disabled mod does not register pools", f =>
        {
            ModConfig.Enabled.Value = false;
            f.EnsurePools();
            Require(f.Pools.Created.Count == 0, "Disabled mod registered pools");
        });
    }

    private static void AssertAllPools(Fixture f)
    {
        AssertPool(f, f.Projectile, 129);
        AssertPool(f, f.Tool, 128);
        AssertPool(f, f.Thrower, 127);
        Require(f.Pools.cachedPools.SequenceEqual(f.Dependencies.Select(Pool.GetPoolFromPrefabAsset))
            && f.Pools.cachedNamePoolPairs.Count == 3 && f.Pools.cachedSyncIdPoolPairs.Count == 3,
            "Pool caches do not contain exactly the three dependencies in registration order");
    }

    private static Pool AssertPool(Fixture f, GameObject prefab, int syncId)
    {
        var pool = Pool.GetPoolFromPrefabAsset(prefab);
        Require(pool != null && pool.prefab == prefab, $"No live pool for {prefab.name}");
        Require(pool.preload == 0 && pool.sync && pool.syncID == syncId && pool.capacity == 0 && !pool.expendable,
            $"Pool for {prefab.name} does not match native settings");
        Require(f.Pools.cachedPools.Contains(pool) && f.Pools.cachedNamePoolPairs.GetValueOrDefault(prefab.name) == pool
            && f.Pools.cachedSyncIdPoolPairs.GetValueOrDefault(syncId) == pool, $"Incomplete caches for {prefab.name}");
        return pool;
    }

    private static void TestBoats()
    {
        foreach (var (biome, name) in Worlds)
        {
            Run($"{name} boat borrows and restores 3 slots on success", _ => TestBoat(biome, false));
            Run($"{name} boat restores on exception", _ => TestBoat(biome, true));
        }
        Run("Egypt boat keeps its native capacity", _ => AssertBoatUntouched(6, 2));
        Run("Boat keeps capacity at or above 3", _ =>
        {
            AssertBoatUntouched(0, 3);
            AssertBoatUntouched(0, 5);
        });
        Run("Disabled mod does not change boat capacity", _ =>
        {
            ModConfig.Enabled.Value = false;
            AssertBoatUntouched(0, 0);
        });
    }

    private static void TestBoat(int biome, bool throws)
    {
        BiomeHolder.Inst.BiomeIndex = biome;
        var boat = new Boat();
        Boat_JavelinCapacity_Patch.Prefix(boat, out var state);
        Require(boat.maxJavelinThrower == 3 && state.Applied, "OnEnable did not receive the borrowed three slots");
        var exception = throws ? new InvalidOperationException("Native OnEnable failed") : null;
        if (!throws)
        {
            Boat_JavelinCapacity_Patch.Postfix(boat, state);
            Require(boat.maxJavelinThrower == 0 && !state.Applied, "Postfix did not restore boat capacity");
        }
        Require(Boat_JavelinCapacity_Patch.Finalizer(boat, state, exception) == exception,
            "Finalizer changed the original exception");
        Require(boat.maxJavelinThrower == 0 && !state.Applied, "Borrowed boat capacity leaked");
        boat.maxJavelinThrower = 4;
        Boat_JavelinCapacity_Patch.Finalizer(boat, state, null);
        Require(boat.maxJavelinThrower == 4, "Restoration was not idempotent");
    }

    private static void AssertBoatUntouched(int biome, int capacity)
    {
        BiomeHolder.Inst.BiomeIndex = biome;
        var boat = new Boat { maxJavelinThrower = capacity };
        Boat_JavelinCapacity_Patch.Prefix(boat, out var state);
        Require(boat.maxJavelinThrower == capacity && !state.Applied, "Boat capacity was modified");
        Boat_JavelinCapacity_Patch.Postfix(boat, state);
        Require(boat.maxJavelinThrower == capacity, "Postfix changed an untouched boat");
    }

    private static void Run(string name, Action<Fixture> test)
    {
        try
        {
            test(new Fixture());
            _passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception e)
        {
            _failed++;
            Console.WriteLine($"FAIL {name}: {e.Message}");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Fixture
    {
        public readonly Castle Castle = new() { level = Castle.Level.Castle3 };
        public readonly ShopPlanner Planner = new();
        public readonly PoolManager Pools = new();
        public readonly GameObject Projectile = new("Javelin");
        public readonly GameObject Tool = new("ToolJavelin", "Javelin");
        public readonly GameObject Thrower = new("Character@JavelinThrower");
        public TestLog Log => KingdomEnhancedPlugin.Instance.LogSource;
        public GameObject[] Dependencies => [Projectile, Tool, Thrower];

        public Fixture()
        {
            UnityEngine.Object.EndFrame();
            Pool.ClearPrefabTable();
            Resources.Assets.Clear();
            Resources.Loads.Clear();
            BiomeHolder.Inst = new BiomeHolder { BiomeIndex = 0 };
            ModConfig.Enabled.Value = true;
            NetworkBigBoss.HasWorldAuth = true;
            KingdomEnhancedPlugin.Instance = new KingdomEnhancedPlugin();

            var tool = Tool.Attach(new DroppableTool());
            var arrow = Projectile.Attach(new Arrow { _droppableTool = tool });
            var thrower = Thrower.Attach(new JavelinThrower { _arrowAttack = new ArrowAttack { _arrowPrefab = arrow } });
            var shop = new GameObject("ShopJavelin_egypt");
            shop.Attach(new PayableShop { itemPrefab = tool });
            Planner.shopTypePrefabPairs.Add(JavelinShop, shop);

            var holder = new Holder();
            holder.tagCharacterPairs.Add("JavelinThrower", thrower);
            Managers.Inst = new Managers { holder = holder, pools = Pools, shopPlanner = Planner };
            Resources.Assets.Add("Prefabs/Characters/Egypt/JavelinThrower", Thrower);
            Resources.Assets.Add("Prefabs/Objects/ToolJavelin", Tool);
        }

        public void EnsureShop() => PatchRoles_Javelin.EnsureJavelinShop(Castle, Planner);
        public void EnsurePools() => PatchRoles_Javelin.EnsureRuntimePools(Managers.Inst.holder);
    }
}

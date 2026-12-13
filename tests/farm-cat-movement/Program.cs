using System.Collections;
using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;

internal sealed class Fixture
{
    internal Cat Cat;
    internal Farmhouse Farm;
    internal World World;
    internal Kingdom Kingdom;

    internal Fixture(bool createCat = true)
    {
        foreach (var field in typeof(FarmCatMovement).GetFields(BindingFlags.Static | BindingFlags.NonPublic))
        {
            if (field.GetValue(null) is IDictionary dictionary) dictionary.Clear();
            else if (!field.IsLiteral) field.SetValue(null, field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null);
        }
        HarmonyLib.Harmony.Patches.Clear();

        Time.time = 100;
        Time.timeScale = 1;
        ModConfig.Enabled.Value = true;
        NetworkBigBoss.IsOnline = IslandSaveData.isSavingGame = false;
        NetworkBigBoss.HasWorldAuth = true;
        IslandSaveData.CurrentlySavingIsland = null;
        BiomeHolder.Inst = new();
        Scene.Cats.Clear();
        Scene.Farms.Clear();
        Scene.Scans = Pool.Spawned = 0;
        Mover.Trace.Clear();
        World = new GameObject().AddComponent<World>();
        World.gameLayer = new GameObject().transform;
        World.gameLayer.parent = World.transform;
        Kingdom = new GameObject().AddComponent<Kingdom>();
        Managers.Inst = new() { world = World, kingdom = Kingdom };
        Farm = new GameObject().AddComponent<Farmhouse>();
        Farm.transform.parent = World.gameLayer;
        Scene.Farms.Add(Farm);
        if (createCat)
        {
            Cat = MakeCat(Farm, 0, World.gameLayer);
            Scene.Cats.Add(Cat);
        }
    }

    internal static Cat MakeCat(Farmhouse farm, float x, Transform layer)
    {
        var go = new GameObject();
        go.transform.parent = layer;
        go.transform.position = new(x);
        var cat = go.AddComponent<Cat>();
        cat.domesticated = farm != null;
        cat.farmHouse = farm;
        cat.mover = go.AddComponent<Mover>();
        cat.mover.rigidbody = go.AddComponent<Rigidbody2D>();
        go.AddComponent<Droppable>();
        go.AddComponent<Embarkee>();
        cat.fsm = new() { _owner = cat };
        foreach (int key in new[] { 1, 3 })
        {
            var state = new StateMachine.State();
            state.CoroutineStack.Push(new() { __4__this = cat });
            cat.fsm._states[key] = state;
        }
        Cat_OnEnable_FarmMovement_Patch.Postfix(cat, true);
        return cat;
    }

    internal void Tick(float delta = .05f, bool native = false)
    {
        Time.time += delta;
        if (native) Cat.Update();
#if ANDROID
        Cat_Update_FarmMovement_Patch.Postfix(Cat, true);
#else
        FarmCatMovement.Tick();
#endif
    }

    internal void Run(float seconds, bool native = false)
    {
        int frames = (int)Math.Ceiling(seconds / .05f);
        for (int i = 0; i < frames; i++) Tick(native: native);
    }

    internal Droppable PrepareCoin(float x)
    {
        var go = new GameObject();
        go.transform.parent = World.gameLayer;
        go.transform.position = new(x);
        var coin = go.AddComponent<Droppable>();
        coin.Subscribed = true;
        Cat.playCoin = coin;
        Cat.fsm._states[3].CoroutineStack.Peek().__1__state = 4;
        return coin;
    }

    internal GAPS Plot(float min, float max)
    {
        var plot = new GameObject().AddComponent<Farmland>();
        plot.transform.parent = World.gameLayer;
        plot.farmhouse = Farm;
        var gaps = plot.gameObject.AddComponent<GAPS>();
        gaps.Region = new(min, max);
        Farm.farmlands.Add(plot);
        return gaps;
    }

    internal static int Tracked(string field) => ((IDictionary)typeof(FarmCatMovement)
        .GetField(field, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)).Count;
}

internal static class Program
{
    static int passed, failed;
    static void Check(bool value, string why) { if (!value) throw new Exception(why); }
    static void Eq<T>(T expected, T actual, string why)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{why}: expected {expected}, got {actual}");
    }

    static void Test(string name, Action<Fixture> body)
    {
        try { body(new()); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.GetBaseException().Message); }
    }

    static void Main()
    {
        Test("Goal hooks install on first supported bind and uninstall when no bound cat remains", _ =>
        {
            var f = new Fixture(createCat: false);
            var patches = HarmonyLib.Harmony.Patches;
            FarmCatMovement.Tick();
            Eq(0, patches.Count, "world with no cat installs nothing");
            var cat = Fixture.MakeCat(null, 0, f.World.gameLayer);
            Eq(1, Fixture.Tracked("Lives"), "unbound cat known to the lifecycle");
            Eq(0, patches.Count, "cat with no farm installs nothing");
            cat.domesticated = true;
            cat.farmHouse = f.Farm;
            BiomeHolder.Inst.BiomeIndex = BiomeHolder.NorselandsBiomeIndex;
            FarmCatMovement.Bound(cat);
            Eq(0, patches.Count, "unsupported biome installs nothing");
            BiomeHolder.Inst.BiomeIndex = BiomeHolder.GreeceBiomeIndex;
            FarmCatMovement.Bound(cat);
            Eq(1, Fixture.Tracked("ByMover"), "supported farm registers the mover");
            Eq(2, patches.Count, "both overloads patched on binding");
            Eq(typeof(float), patches[0].Original.GetParameters()[0].ParameterType, "position overload");
            Eq(typeof(GameObject), patches[1].Original.GetParameters()[0].ParameterType, "object overload");
            Check(patches.All(p => p.Id == "OhMyMods.FarmCatGoals" && p.Prefix.Name == "Prefix"), "dedicated Harmony owner and prefixes");
            Check(patches.All(p => !p.Prefix.DeclaringType.IsDefined(typeof(HarmonyLib.HarmonyPatch), false)), "patch classes are absent from startup discovery");
            FarmCatMovement.Disabled(cat);
            Eq(0, patches.Count, "disabling last bound cat uninstalls goal hooks");
            VerifyUntrackedGoals();
            FarmCatMovement.Enabled(cat, true);
            Eq(2, patches.Count, "rebind reinstalls both goal hooks");
            cat.farmHouse = null;
            cat.mover.SetGoal(10f, 1f);
            Eq(0, Fixture.Tracked("ByMover"), "detaching farm inside SetGoal unbinds mover");
            Eq(2, patches.Count, "unbinding inside SetGoal defers unpatch until outside goal hook");
            FarmCatMovement.Tick();
            Eq(0, patches.Count, "next Tick uninstalls deferred goal hooks");
        });
        Test("Position is clamped before native commits the goal, with original speed", f =>
        {
            f.Cat.mover.SetGoal(10, 1.7f);
            Eq(4f, f.Cat.mover._goalPosition, "immediate clamp");
            Eq(1.7f, f.Cat.mover._goalSpeed, "original speed");
        });
        Test("An out-of-range coin never becomes the native goal", f =>
        {
            var coin = f.PrepareCoin(9);
            var wait = f.Cat.mover.SetGoal(coin.gameObject, 3.2f);
            Eq(0, f.Cat.mover.NativeObjectCalls, "blocked at entry");
            Check(wait != null && f.Cat.mover._goalPosition == 0f, "returns native wait for a safe goal");
            Check(!coin.Subscribed && f.Cat.playCoin == null, "native subscription cleared");
            Check(f.Cat.PlayStamp >= Time.time + 5f && f.Cat.MouseStamp >= Time.time + 5f, "activities deferred");
            Eq(0, f.Cat.PlayCalls, "no fake animation event or outward throw");
            Eq("ResetCoin,Queue,Stop", string.Join(',', Mover.Trace), "queue precedes stopping old wait");
            f.Tick(native: true);
            Eq(0, f.Cat.Catches, "native old iterator did not catch target");
        });
        Test("Object pursuit is preserved for valid targets, including non-coin targets", f =>
        {
            var target = new GameObject { name = "Mouse" };
            target.transform.position = new(2);
            f.Cat.mover.SetGoal(target, 3.2f);
            f.Tick();
            Eq(1, f.Cat.mover.NativeObjectCalls, "native mouse pursuit admitted");
            Eq(Mover.GoalMode.Object, f.Cat.mover.goalMode, "mouse is not misclassified as missing playCoin");
        });
        Test("An offset cannot put an otherwise legal object goal past the farm edge", f =>
        {
            var coin = f.PrepareCoin(3.75f);
            f.Cat.mover.SetGoal(coin.gameObject, 3.2f, 1f, Mover.OffsetMode.Strict);
            Eq(0, f.Cat.mover.NativeObjectCalls, "effective target checked");
        });
        Test("A moving coin is canceled the next short tick, before geometry refresh", f =>
        {
            var coin = f.PrepareCoin(2);
            f.Cat.mover.SetGoal(coin.gameObject, 3.2f);
            f.Tick();
            coin.transform.position = new(8);
            f.Tick();
            Eq(1, f.Cat.ResetCalls, "dynamic target canceled");
            Check(f.Cat.fsm._executeQueuedState, "restart pending");
            Eq(Mover.GoalMode.Position, f.Cat.mover.goalMode, "no object pursuit remains");
        });
        Test("Picked-up coins and destroyed targets are not chased", f =>
        {
            var coin = f.PrepareCoin(2);
            f.Cat.mover.SetGoal(coin.gameObject, 3.2f);
            coin.pickedUp = true;
            f.Tick();
            Eq(1, f.Cat.ResetCalls, "picked-up coin cleared");
        });
        Test("Protected cats reject enemy-induced Fleeing and already-fleeing goals", f =>
        {
            f.Kingdom.Right = 2;
            Check(!f.Cat.ShouldFlee(), "native escape condition suppressed");
            f.Cat.fsm.Current = 1;
            f.Cat.mover.SetGoal(20, 3.2f);
            Eq(0f, f.Cat.mover._goalPosition, "flee goal redirected at entry");
            f.Tick();
            Eq(3, f.Cat.fsm._queuedState, "recover to FarmCating");
        });
        Test("An unprotected farm permits fleeing within its bounds without canceling the state", f =>
        {
            f.Kingdom.intactWall.right = null;
            Check(f.Cat.ShouldFlee(), "missing wall is not an enclosure");
            f.Cat.mover.SetGoal(20, 3.2f);
            Eq(4f, f.Cat.mover._goalPosition, "farm still bounded");
            f.Cat.fsm.Current = 1;
            f.Cat.mover.SetGoal(20, 3.2f);
            Eq(4f, f.Cat.mover._goalPosition, "genuine flee clamped to safe endpoint");
            f.Tick();
            Eq(0, f.Cat.mover.Stops, "legal flee not canceled");
            Check(!f.Cat.fsm._executeQueuedState, "native Fleeing stays active");
        });
        Test("A blocked flee on a farm with one missing wall still recovers", f =>
        {
            f.Kingdom.intactWall.right = null;
            f.Cat.transform.position = new(1f);
            f.Cat.fsm.Current = 1;
            f.Cat.mover.SetGoal(4f, 3.2f);
            f.Run(1.4f);
            Eq(1, f.Cat.mover.Stops, "stalled native flee stopped");
            Eq(3, f.Cat.fsm._queuedState, "blocked flee queues FarmCating");
            Eq(0f, f.Cat.mover._goalPosition, "blocked flee sent home");
        });
        Test("Crossed borders and a farm outside the walls keep a local birth and patrol", f =>
        {
            f.Kingdom.Left = 3;
            f.Kingdom.Right = -1;
            Check(f.Cat.ShouldFlee(), "crossed borders are not an enclosure");
            f.Cat.mover.SetGoal(30f, 1f);
            Eq(4f, f.Cat.mover._goalPosition, "crossed wall cannot erase farm");
            var prefab = new GameObject().AddComponent<Cat>();
            prefab.gameObject.scene.Valid = false;
            Check(FarmCatMovement.TryBirth(f.Farm, prefab, f.World.gameLayer, 10f, out float x), "local birth accepted");
            Eq(4f, x, "local birth clamp");
        });
        Test("A valid wall on the other side still clips an outside farmhouse", f =>
        {
            f.Kingdom.Left = 10f;
            f.Kingdom.Right = 2f;
            f.Cat.mover.SetGoal(10, 1f);
            Eq(1.9375f, f.Cat.mover._goalPosition, "kept reachable right-side margin");
        });
        Test("Farm and owned plots form one traversable envelope with cached geometry", f =>
        {
            var gaps = f.Plot(10, 12);
            int reads = 0;
            gaps.OnRead = () => reads++;
            f.Cat.mover.SetGoal(8, 1f);
            Eq(8f, f.Cat.mover._goalPosition, "no artificial edge between farm and plot");
            f.Run(.25f);
            Eq(1, reads, "no per-frame geometry refresh");
            f.Farm.farmlands[0].farmhouse = null;
            f.Run(.35f);
            Eq(4f, f.Cat.mover._goalPosition, "former plot dropped on next cache refresh");
            Eq(0, Scene.Scans, "no scene scan on patrol");
        });
        Test("An unreadable plot does not erase the farmhouse range", f =>
        {
            f.Plot(10, 12).Throw = true;
            f.Cat.mover.SetGoal(9, 2f);
            Eq(4f, f.Cat.mover._goalPosition, "local home bounds");
        });
        Test("Wall changes fix a goal that was legal when set", f =>
        {
            f.Cat.mover.SetGoal(4, 2f);
            f.Kingdom.Right = 2;
            f.Run(.55f);
            Eq(1.9375f, f.Cat.mover._goalPosition, "cached geometry changed");
        });
        Test("A blocked mover stops within 1.4 seconds without dispatching a catch", f =>
        {
            f.Cat.mover.SetGoal(3, 3.2f);
            f.Run(1.0f);
            Eq(0, f.Cat.mover.Stops, "no premature stop");
            f.Run(.4f);
            Eq(1, f.Cat.mover.Stops, "no progress stopped");
            Check(!f.Cat.mover.movingToGoal, "run state cleared at home");
            f.Tick(native: true);
            Eq(0, f.Cat.Catches, "native restart consumed first");
        });
        Test("Outside cat walks home first, then snaps to the farmhouse anchor if blocked again", f =>
        {
            f.Farm.transform.position = new(0, 2, 1);
            f.Cat.transform.position = new(6, 1, 1);
            f.Cat.mover.SetGoal(2, 3.2f);
            f.Tick();
            Eq(0f, f.Cat.mover._goalPosition, "return sent");
            Eq(6f, f.Cat.transform.position.x, "no initial teleport");
            f.Run(1.4f, native: true);
            Eq(0f, f.Cat.transform.position.x, "blocked return snaps home");
            Eq(2.5f, f.Cat.transform.position.y, "safe farmhouse height");
            Eq(0f, f.Cat.mover.rigidbody.position.x, "body follows transform");
        });
        Test("Normal progress never triggers the no-motion recovery", f =>
        {
            f.Cat.mover.SetGoal(3, 1f);
            for (int i = 0; i < 40; i++)
            {
                f.Cat.transform.position = new(i * .02f);
                f.Tick();
            }
            Eq(0, f.Cat.mover.Stops, "movement advances window");
        });
        Test("Pausing and resuming breaks the stall window", f =>
        {
            f.Cat.mover.SetGoal(3f, 1f);
            f.Run(1f);
            f.Cat.mover._pauseTimeout = 2f;
            f.Run(2f);
            f.Cat.mover._pauseTimeout = 0;
            f.Run(1f);
            Eq(0, f.Cat.mover.Stops, "previous window not reused");
        });
        Test("Near-goal motion does not false-positive as a wall", f =>
        {
            f.Cat.mover.SetGoal(.05f, 1f);
            f.Run(1.5f);
            Eq(0, f.Cat.mover.Stops, "inside native arrival epsilon");
        });
        Test("A goal outside native arrival epsilon but within home distance still recovers", f =>
        {
            f.Cat.mover.SetGoal(.2f, 1f);
            f.Run(1.4f);
            Eq(1, f.Cat.mover.Stops, "short blocked motion stopped");
            Eq(3, f.Cat.fsm._queuedState, "short blocked motion queues FarmCating");
            Check(!f.Cat.mover.movingToGoal, "run state cleared at home");
        });
        foreach (string gate in new[] { "disabled", "online", "client", "save", "grab", "follow", "following-state", "picked-up", "embark", "queued", "old-world" })
            Test("Movement interception and recovery preserve " + gate, f =>
            {
                switch (gate)
                {
                    case "disabled": ModConfig.Enabled.Value = false; break;
                    case "online": NetworkBigBoss.IsOnline = true; break;
                    case "client": NetworkBigBoss.HasWorldAuth = false; break;
                    case "save": IslandSaveData.isSavingGame = true; break;
                    case "grab": f.Cat.fsm.Current = 4; break;
                    case "follow": f.Cat.followingPlayer = f.Cat; break;
                    case "following-state": f.Cat.fsm.Current = 2; break;
                    case "picked-up": f.Cat.GetComponent<Droppable>().pickedUp = true; break;
                    case "embark": f.Cat.GetComponent<Embarkee>().IsEmbarked = true; break;
                    case "queued": f.Cat.fsm._executeQueuedState = true; f.Cat.fsm._queuedState = 4; break;
                    case "old-world": f.World.gameLayer = new GameObject().transform; break;
                }
                f.Cat.mover.SetGoal(12f, 1f);
                f.Run(1.5f);
                Eq(12f, f.Cat.mover._goalPosition, "native goal untouched");
                Eq(0, f.Cat.mover.Stops, "no stale movement recovery");
            });
        Test("Native cleanup cannot stop a new pool life", f =>
        {
            var coin = f.PrepareCoin(2);
            f.Cat.mover.SetGoal(coin.gameObject, 1f);
            f.Cat.OnReset = () =>
            {
                Cat_OnDisable_FarmMovement_Patch.Prefix(f.Cat);
                Cat_OnEnable_FarmMovement_Patch.Postfix(f.Cat, true);
            };
            coin.transform.position = new(9);
            f.Tick();
            Eq(0, f.Cat.mover.Stops, "old life cannot stop new one");
            Eq(0, f.Cat.PlayWrites, "old life cannot change cooldown");
        });
        Test("Detachment, disable and reuse clean both registries without duplicating farms", f =>
        {
            Eq(1, Fixture.Tracked("ByMover"), "bound");
            f.Cat.farmHouse = null;
            f.Tick();
            Eq(0, Fixture.Tracked("ByMover"), "detached");
            Eq(0, Fixture.Tracked("Farms"), "no unused farm cache");
            f.Cat.farmHouse = f.Farm;
            FarmCatMovement.Bound(f.Cat);
            Eq(1, Fixture.Tracked("ByMover"), "rebound");
            Cat_OnDisable_FarmMovement_Patch.Prefix(f.Cat);
            Eq(0, Fixture.Tracked("Lives"), "disabled life removed");
            Eq(0, Fixture.Tracked("ByMover"), "disabled mover removed");
        });
        Test("Untracked movers have zero managed allocations and never read world context", _ => VerifyUntrackedGoals());
        Test("Steady bound patrol allocates nothing and reuses component bindings", f =>
        {
            f.Cat.mover.SetGoal(3, 1f);
            f.Tick();
            int reads = f.Cat.gameObject.ComponentReads;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
            {
#if ANDROID
                Cat_Update_FarmMovement_Patch.Postfix(f.Cat, true);
#else
                FarmCatMovement.Tick();
#endif
            }
            Eq(0L, GC.GetAllocatedBytesForCurrentThread() - before, "steady tick allocation");
            Eq(reads, f.Cat.gameObject.ComponentReads, "no component reacquisition");
            Eq(0, Scene.Scans, "no scene scan");
        });
        Console.WriteLine($"RESULT {passed} passed, {failed} failed");
        Environment.ExitCode = failed == 0 ? 0 : 1;
    }

    private static void VerifyUntrackedGoals()
    {
        var mover = new GameObject().AddComponent<Mover>();
        var target = new GameObject();
        float x = 100;
        Coatsink.Common.Wait wait = null;
        Mover_PositionGoal_FarmCat_Patch.Prefix(mover, ref x);
        Mover_ObjectGoal_FarmCat_Patch.Prefix(mover, target, 3, 0, Mover.OffsetMode.Strict, ref wait);
        int reads = BiomeHolder.Inst.Reads;
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool ranNative = true;
        for (int i = 0; i < 10_000; i++)
        {
            ranNative &= Mover_PositionGoal_FarmCat_Patch.Prefix(mover, ref x);
            ranNative &= Mover_ObjectGoal_FarmCat_Patch.Prefix(mover, target, 3, 0, Mover.OffsetMode.Strict, ref wait);
        }
        Eq(0L, GC.GetAllocatedBytesForCurrentThread() - before, "allocation-free bypass");
        Check(ranNative && x == 100 && wait == null, "untracked inputs unchanged");
        Eq(reads, BiomeHolder.Inst.Reads, "no world reads");
    }
}

namespace HarmonyLib
{
    internal sealed class HarmonyMethod(Type type, string name)
    {
        internal readonly MethodInfo Method = type.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
    }

    internal sealed class Harmony(string id)
    {
        internal static readonly List<(string Id, MethodBase Original, MethodInfo Prefix)> Patches = new();

        internal void Patch(MethodBase original, HarmonyMethod prefix)
        {
            ArgumentNullException.ThrowIfNull(original);
            ArgumentNullException.ThrowIfNull(prefix.Method);
            Patches.Add((id, original, prefix.Method));
        }

        internal void UnpatchSelf() => Patches.RemoveAll(p => p.Id == id);
    }
}

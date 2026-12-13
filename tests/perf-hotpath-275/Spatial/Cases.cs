using System.Reflection;
using HarmonyLib;
using KingdomEnhancedMod;
using Patch = KingdomEnhancedMod.PatchPerformance_SpatialTargeting;
using Targets = Il2CppSystem.Collections.Generic.List<Damageable>;
using Drops = Il2CppSystem.Collections.Generic.List<Droppable>;
using Rule = TargetCacher.SearchConditionDelegate;

namespace PerfHotpath;

public static class SpatialCases
{
    public static void Run()
    {
        CoreDifferential();
        ScopeAndOverlays();
        EmptyPassAndMovingTargets();
        GatesAndFallback();
        LootDifferential();
        Attributes();
        Console.WriteLine("  Spatial differential: 800 target scenarios, 550 loot scenarios");
    }

    private static void EmptyPassAndMovingTargets()
    {
        var cache = Cache();
        var list = cache._trollPriorityTargets;
        var first = list[0];
        var second = list[1];
        var channel = Patch.PriorityTargetChannel;
        var used = typeof(Patch).GetField("_usedChannel", Check.Static)!;
        Array entries = null;
        InPass(() =>
        {
            Check.Equal(true, PriorityQuery(cache).Native, "initial warmup");
            Check.Equal(first, PriorityQuery(cache).Item, "first pass uses the original positions");
            entries = Field<Array>(channel.Index, "_entries");
        });
        int version = list._version;
        InPass(() =>
        {
            Check.Equal(false, (bool)used.GetValue(null), "empty pass never touches a channel");
            second.transform.position = (0.5f, 0);
        });
        Check.Equal(version, list._version, "movement alone does not change registration version");
        InPass(() =>
        {
            Check.Equal(true, PriorityQuery(cache).Native, "warmup after an empty pass");
            Check.Equal(true, (bool)used.GetValue(null), "warmup requires pass cleanup");
            Check.Equal(second, PriorityQuery(cache).Item, "rebuild reads the moved unit's new X");
            Check.Equal(entries, Field<Array>(channel.Index, "_entries"), "rebuild reuses entry storage");
            second.Destroyed = true;
            Check.Equal(first, PriorityQuery(cache).Item, "same-pass destruction falls back to the live target");
        });
        Check.Equal(false, (bool)used.GetValue(null), "outer finalizer clears channel marker");
    }

    private static void CoreDifferential()
    {
        var random = new Random(275);
        var index = new Spatial1DIndex.Sorted<Damageable>();
        var overlay = new List<Spatial1DIndex.Entry<Damageable>>();
        float[] values = [float.NaN, float.NegativeInfinity, float.PositiveInfinity, -float.MaxValue,
            float.MaxValue, -4, -2, -1, -float.Epsilon, -0f, 0f, float.Epsilon, 1, 2, 4];
        for (int run = 0; run < 800; run++)
        {
            var items = new Damageable[random.Next(2, 80)];
            for (int i = 0; i < items.Length; i++)
                if (random.Next(8) != 0) items[i] = Target(values[random.Next(values.Length)], i);
            // Force duplicate coordinates and a left/right tie with the right item earlier.
            items[0] = Target(1, 0);
            items[1] = Target(-1, 1);
            int split = random.Next(2, items.Length + 1);
            overlay.Clear();
            index.Clear();
            index.Reserve(split);
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i];
                if (item == null || float.IsNaN(item.transform.position.x)) continue;
                var entry = new Spatial1DIndex.Entry<Damageable>(item.transform.position.x, i, item);
                if (i < split) index.Add(entry);
                else overlay.Add(entry);
            }
            index.Sort();
            if (run % 4 == 0) items[0].Destroyed = true;
            if (run % 7 == 0 && items[^1] != null) items[^1].Destroyed = true;

            float pos = run % 3 == 0 ? 0 : values[random.Next(values.Length)];
            float range = run % 3 == 0 ? 2 : values[random.Next(values.Length)];
            Rule ignore = run % 2 == 0 ? new(d => d.Id % 5 == 1) : null;
            Rule condition = run % 5 == 0 ? new(d => d.Id % 3 != 2) : null;
            Check.Equal(BruteTarget(items, pos, range, condition, ignore),
                Spatial1DIndex.Closest(index, overlay, pos, range, condition, ignore), "target differential " + run);
        }

        index.Clear();
        overlay.Clear();
        index.Reserve(4);
        var right = Target(1);
        var left = Target(-1);
        index.Add(new(1, 0, right));
        index.Add(new(-1, 1, left));
        index.Add(new(1, 2, Target(1)));
        index.Sort();
        Check.Equal(right, Spatial1DIndex.Closest(index, overlay, 0, 2, null, null), "first list entry wins across sides");
        Check.Equal<Damageable>(null, Spatial1DIndex.Closest(index, overlay, 0, 1, null, null), "target radius is exclusive");
        Check.Equal(left, Spatial1DIndex.Closest(index, overlay, 0, 2, null, new(d => d.transform.position.x > 0)),
            "ignore predicate precedes eligibility");
    }

    private static Damageable BruteTarget(Damageable[] items, float pos, float range, Rule condition, Rule ignore)
    {
        Damageable best = null;
        foreach (var item in items)
        {
            if (item == null || ignore?.Invoke(item) == true) continue;
            float distance = MathF.Abs(item.transform.position.x - pos);
            if (!(distance < range) || (condition != null && !condition.Invoke(item))) continue;
            range = distance;
            best = item;
        }
        return best;
    }

    private static void ScopeAndOverlays()
    {
        var cache = Cache(17);
        var troll = LootTroll(FarDrops(16));
        var a = Target(0.25f);
        var b = Target(0.5f);
        var low = Target(0);
        Check.Equal(true, PriorityQuery(cache).Native, "outside Update is native");
        Check.Equal(true, LootQuery(troll).Native, "loot outside Update is native");
        Patch.UpdatePass.Prefix(out var outer);
        try
        {
            Check.Equal(true, PriorityQuery(cache).Native, "priority warmup");
            Check.Equal(false, PriorityQuery(cache).Native, "priority built");
            Check.Equal(true, LowQuery(cache).Native, "low warmup independent");
            Check.Equal(false, LowQuery(cache).Native, "low built");
            Check.Equal(true, LootQuery(troll).Native, "drops warmup independent");
            Check.Equal(false, LootQuery(troll).Native, "drops built");

            Patch.UpdatePass.Prefix(out var inner);
            Exception injected = new("fake Update failure");
            Check.Equal(injected, Patch.UpdatePass.Finalizer(injected, inner), "nested Finalizer preserves exception");

            Mutate(cache, a, true);
            Mutate(cache, b, true);
            Mutate(cache, low, true, lowPriority: true);
            Check.Equal(a, PriorityQuery(cache).Item, "overlay A visible");
            Check.Equal(b, PriorityQuery(cache, ignore: new(d => d == a)).Item, "overlay B visible");
            Check.Equal(low, LowQuery(cache).Item, "low overlay independent");
            Mutate(cache, Target(0), false);
            Check.Equal(a, PriorityQuery(cache).Item, "missing deregistration is a no-op");

            Mutate(cache, new Damageable { Pointer = a.Pointer }, false);
            Check.Equal(b, PriorityQuery(cache).Item, "FIFO unregister A by pointer retains B");
            Mutate(cache, b, false);
            Check.Equal(cache._trollPriorityTargets[0], PriorityQuery(cache).Item, "FIFO unregister B returns to base");
            Check.Equal(0, Field<int>(Patch.PriorityTargetChannel, "_rebuilds"), "FIFO never rebuilds");
            Mutate(cache, low, false, lowPriority: true);
            Check.Equal(cache._trollLowPriorityTargets[0], LowQuery(cache).Item, "low deregistration removes overlay");
            Mutate(cache, low, true, lowPriority: true);

            var baseItem = cache._trollPriorityTargets[0];
            Mutate(cache, baseItem, false);
            Check.Equal(false, Field<bool>(Patch.PriorityTargetChannel, "_valid"), "base removal invalidates immediately");
            Check.Equal(cache._trollPriorityTargets[0], PriorityQuery(cache).Item, "base removal rebuilds");
            Check.Equal(1, Field<int>(Patch.PriorityTargetChannel, "_rebuilds"), "base removal counts once");
            Mutate(cache, b, true); // Leave wrapper references in both overlays for Finalizer.
        }
        finally
        {
            var failure = new Exception("outer Update failure");
            Check.Equal(failure, Patch.UpdatePass.Finalizer(failure, outer), "outer Finalizer preserves exception");
        }
        Check.Equal(true, PriorityQuery(cache).Native, "after failing Update is native");
        foreach (var channel in new object[] { Patch.PriorityTargetChannel, Patch.LowPriorityTargetChannel, Patch.DroppableChannel })
        {
            var index = Field<object>(channel, "Index");
            foreach (var entry in Field<Array>(index, "_entries"))
                Check.Equal<object>(null, Field<object>(entry, "Item"), "all backing array Item slots cleared");
            Check.Equal(0, Field<System.Collections.IList>(channel, "Overlay").Count, "overlay cleared");
            var pointers = Field<object>(channel, "_basePointers");
            Check.Equal(0, (int)pointers.GetType().GetProperty("Count")!.GetValue(pointers), "base pointers cleared");
            Check.Equal(false, Field<bool>(channel, "_valid"), "valid reset");
            Check.Equal(0, Field<int>(channel, "_passQueries"), "query counter reset");
            Check.Equal(0, Field<int>(channel, "_rebuilds"), "rebuild counter reset");
            Check.Equal(false, Field<bool>(channel, "_disabledForPass"), "pass disable reset");
        }
    }

    private static void GatesAndFallback()
    {
        Check.Equal(16, Patch.Channel<Damageable>.MinIndexedCount, "count threshold");
        Check.Equal(1, Patch.Channel<Damageable>.WarmupQueriesBeforeBuild, "warmup threshold");
        Check.Equal(2, Patch.Channel<Damageable>.MaxMidPassRebuilds, "rebuild budget");

        var cache = Cache(16);
        InPass(() =>
        {
            Check.Equal(true, PriorityQuery(cache).Native, "single query falls back");
            Check.Equal(0, Patch.PriorityTargetChannel.Index.Count, "single query builds no entries");
        });

        InPass(() =>
        {
            var small = Cache(15);
            Check.Equal(true, PriorityQuery(small).Native, "15 entries fallback");
            Check.Equal(true, PriorityQuery(small).Native, "15 entries never index");
            ModConfig.Enabled.Value = false;
            try { Check.Equal(true, PriorityQuery(cache, range: -1).Native, "disabled leaves even invalid query native"); }
            finally { ModConfig.Enabled.Value = true; }

            PriorityQuery(cache);
            Check.Equal(cache._trollPriorityTargets[0], PriorityQuery(cache).Item, "original list version zero");
            cache._trollPriorityTargets = new Targets(Enumerable.Repeat(Target(-1), 16).ToArray());
            Check.Equal(0, cache._trollPriorityTargets._version, "replacement also starts at zero");
            Check.Equal(cache._trollPriorityTargets[0], PriorityQuery(cache).Item, "replacement pointer forces rebuild");
            var other = new TargetCacher { _trollPriorityTargets = cache._trollPriorityTargets };
            Check.Equal(false, PriorityQuery(other).Native, "distinct owner forces second rebuild");
            Check.Equal(2, Field<int>(Patch.PriorityTargetChannel, "_rebuilds"), "same list and version still requires owner match");
            other._trollPriorityTargets.Add(Target(0));
            Check.Equal(true, PriorityQuery(other).Native, "third invalidation falls back");
            Check.Equal(true, Field<bool>(Patch.PriorityTargetChannel, "_disabledForPass"), "remaining pass disabled");
            Check.Equal(true, PriorityQuery(cache).Native, "disabled even when querying original owner");
        });

        InPass(() =>
        {
            Check.Equal(true, PriorityQuery(cache).Native, "new pass rewarms");
            Check.Equal(false, PriorityQuery(cache).Native, "new pass enables indexing again");
            var newest = Target(0);
            bool added = false;
            Rule mutating = new(_ =>
            {
                if (!added) { Mutate(cache, newest, true); added = true; }
                return true;
            });
            Check.Equal(true, PriorityQuery(cache, condition: mutating).Native, "mutation during a query discards the result");
            Check.Equal(newest, PriorityQuery(cache, ignore: new(d => d != newest)).Item, "next query observes the live overlay");
            Check.Equal((false, (Damageable)null), PriorityQuery(cache, range: -1), "invalid active query early out");
            int before = KingdomEnhancedPlugin.Instance.LogSource.Warnings;
            Rule broken = new(_ => throw new InvalidOperationException("predicate fault"));
            Check.Equal(true, PriorityQuery(cache, condition: broken).Native, "exception falls back");
            Check.Equal(false, Field<bool>(Patch.PriorityTargetChannel, "_valid"), "exception invalidates");
            Check.Equal(true, PriorityQuery(cache, condition: broken).Native, "repeated exception falls back");
            Check.Equal(before + 1, KingdomEnhancedPlugin.Instance.LogSource.Warnings, "warning emitted once");
        });
    }

    private static void LootDifferential()
    {
        var random = new Random(27502);
        for (int run = 0; run < 550; run++)
        {
            var troll = LootTroll([]);
            troll.transform.position = (run % 4 == 0 ? 100000f : 0f, 0);
            troll.lootRange = run % 9 == 0 ? float.PositiveInfinity : random.Next(0, 10);
            var owner = troll.gameObject;
            var entries = new Droppable[random.Next(16, 80)];
            for (int i = 0; i < entries.Length; i++)
            {
                if (random.Next(10) == 0) continue;
                entries[i] = Drop(troll.transform.position.x + random.Next(-15, 16));
                entries[i]._fake = random.Next(3) == 0;
                entries[i].Pickable = random.Next(3) != 0;
                entries[i].PassesCondition = random.Next(3) != 0;
                entries[i].enemyClaimer = random.Next(3) switch { 0 => null, 1 => owner, _ => new() };
            }
            Managers.Inst.dropManager._droppedItemList = new(entries);
            InPass(() =>
            {
                troll._targetLoot = Drop(-20);
                var expected = BruteLoot(troll, entries);
                Check.Equal(true, LootQuery(troll).Native, "loot warmup");
                var (native, found) = LootQuery(troll);
                Check.Equal(false, native, "loot fast path " + run);
                Check.Equal(expected.Found, found, "loot found " + run);
                Check.Equal(expected.Item, troll._targetLoot, "loot original-order winner or retained value " + run);
            });
        }

        float pos = 100000, range = .125f;
        var boundary = Drop(pos + range);
        var near = Drop(pos);
        var saved = Drop(-1);
        var host = LootTroll([Drop(MathF.BitIncrement(pos + range)), boundary, near, .. FarDrops(13)]);
        host.transform.position = (pos, 0);
        host.lootRange = range;
        InPass(() =>
        {
            LootQuery(host);
            Check.Equal((false, true), LootQuery(host), "inclusive loot boundary");
            Check.Equal(boundary, host._targetLoot, "first eligible beats closer later item");
            Check.Equal(0, host.GameObjectReads, "unclaimed loot does not read troll gameObject");
            host._targetLoot = saved;
            boundary.Destroyed = true;
            near._fake = true;
            Check.Equal((false, false), LootQuery(host), "destroyed and fake entries rejected");
            Check.Equal(saved, host._targetLoot, "miss preserves loot");
            host._behaviour.arg0 = Troll.Birthing;
            near._fake = false;
            Check.Equal((false, false), LootQuery(host), "birthing ignores eligible loot");
            Check.Equal(saved, host._targetLoot, "birthing preserves loot");
            host._behaviour.arg0 = 0;
            host.lootRange = float.NaN;
            Check.Equal((false, false), LootQuery(host), "NaN loot radius");
            host.lootRange = -1;
            Check.Equal((false, false), LootQuery(host), "negative loot radius");
            host.lootRange = range;
            var replacement = Drop(pos);
            Managers.Inst.dropManager._droppedItemList = new Drops([replacement, .. FarDrops(15)]);
            Check.Equal((false, true), LootQuery(host), "same-version droppable replacement rebuilds");
            Check.Equal(replacement, host._targetLoot, "replacement removes previous and returns new item");
        });

        var dense = Enumerable.Range(0, 251).Select(_ => Drop(0)).ToArray();
        foreach (var drop in dense.Take(250)) drop._fake = true;
        var crowded = LootTroll(dense);
        crowded._targetLoot = saved;
        InPass(() =>
        {
            Check.Equal(true, LootQuery(crowded).Native, "dense warmup");
            Check.Equal(true, LootQuery(crowded).Native, "251-item window falls back to original buffer");
            Check.Equal((false, saved), BruteLoot(crowded, dense), "251st item is outside the original buffer");
            Check.Equal(saved, crowded._targetLoot, "fallback leaves loot unchanged for native");
            var exactlyFull = dense.Skip(1).ToArray();
            Managers.Inst.dropManager._droppedItemList = new(exactlyFull);
            Check.Equal((false, true), LootQuery(crowded), "exactly 250 entries can use the index");
            Check.Equal(BruteLoot(crowded, exactlyFull).Item, crowded._targetLoot, "exact-capacity native winner");
            crowded._behaviour = null;
            Check.Equal(true, LootQuery(crowded).Native, "missing behaviour is native");
            crowded._behaviour = new();
            var manager = Managers.Inst;
            var registrar = manager.dropManager;
            manager.dropManager = null;
            Check.Equal(true, LootQuery(crowded).Native, "missing registrar is native");
            manager.dropManager = registrar;
            Managers.Inst = null;
            Check.Equal(true, LootQuery(crowded).Native, "missing Managers is native");
            Managers.Inst = manager;
            var buffer = Troll.sharedTargetToolBuffer;
            Troll.sharedTargetToolBuffer = null;
            try { Check.Equal(true, LootQuery(crowded).Native, "missing buffer is native"); }
            finally { Troll.sharedTargetToolBuffer = buffer; }
        });

        const float wideRange = 1_000_000f;
        var roundedHit = Drop(MathF.BitIncrement(wideRange));
        var wide = LootTroll([roundedHit, .. FarDrops(15)]);
        wide.transform.position = (0.03125f, 0);
        wide.lootRange = wideRange;
        Check.Equal(wideRange, roundedHit.transform.position.x - wide.transform.position.x, "distance rounds into range");
        InPass(() =>
        {
            LootQuery(wide);
            Check.Equal(true, LootQuery(wide).Native, "unrepresentable padding must not hide a rounded-in candidate");
        });
    }

    private static (bool Found, Droppable Item) BruteLoot(Troll troll, Droppable[] entries)
    {
        // Take the first matching item from the native range buffer in registration order.
        var buffer = new Droppable[Troll.sharedTargetToolBuffer.Length];
        int count = 0;
        foreach (var item in entries)
        {
            if (item == null || !(MathF.Abs(item.transform.position.x - troll.transform.position.x) <= troll.lootRange)
                || !troll.DroppableSearchCondition(item)) continue;
            buffer[count++] = item;
            if (count == buffer.Length) break;
        }
        for (int i = 0; i < count; i++)
        {
            var d = buffer[i];
            if (!d._fake && d.CanBePickedUpByEnemy() &&
                (d.enemyClaimer == null || d.enemyClaimer == troll.gameObject))
                return (true, d);
        }
        return (false, troll._targetLoot);
    }

    private static void Attributes()
    {
        var prefixes = new[] { (typeof(Patch.PriorityQuery), nameof(TargetCacher.GetClosestPriorityTargetWithinRange)),
            (typeof(Patch.LowPriorityQuery), nameof(TargetCacher.GetClosestLowPriorityTargetWithinRange)) };
        foreach (var (name, method) in prefixes)
        {
            var target = name.GetCustomAttribute<HarmonyPatch>()!;
            var prefix = name.GetMethod("Prefix", Check.Static)!;
            Check.Equal(typeof(TargetCacher), target.Type, "patch class target");
            Check.Equal(method, target.Method, "patch method target");
            Check.Equal(true, prefix.IsDefined(typeof(HarmonyPrefix)), "Harmony prefix marking");
            Check.Equal(Priority.Low, prefix.GetCustomAttribute<HarmonyPriority>()!.Value, "after FriendlyTroll injection");
        }
        var preTarget = typeof(Patch.PriorityQueryPreInject).GetCustomAttribute<HarmonyPatch>()!;
        var prePrefix = typeof(Patch.PriorityQueryPreInject).GetMethod("Prefix", Check.Static)!;
        Check.Equal(typeof(TargetCacher), preTarget.Type, "pre-inject patch class target");
        Check.Equal(nameof(TargetCacher.GetClosestPriorityTargetWithinRange), preTarget.Method, "pre-inject method target");
        Check.Equal(Priority.High, prePrefix.GetCustomAttribute<HarmonyPriority>()!.Value, "before FriendlyTroll injection");

        // Regression: initial index build while FriendlyTroll Normal Prefix has transiently injected A and B
        // must classify A/B as overlay (never _basePointers) so repeated counter-troll queries cause 0 rebuilds.
        var cache = Cache(16);
        var injectedA = Target(0.25f);
        var injectedB = Target(0.5f);
        InPass(() =>
        {
            for (int q = 0; q < 6; q++)
            {
                Patch.PriorityQueryPreInject.Prefix(cache);
                Mutate(cache, injectedA, true);
                Mutate(cache, injectedB, true);
                var (native, item) = PriorityQuery(cache);
                Mutate(cache, injectedA, false);
                Mutate(cache, injectedB, false);
                Patch.PriorityQueryPreInject.Finalizer(null);
                if (q == 0)
                    Check.Equal(true, native, "counter-troll warmup stays native");
                else
                {
                    Check.Equal(false, native, "counter-troll query uses spatial index " + q);
                    Check.Equal(injectedA, item, "transiently injected friendly A wins " + q);
                }
            }
            Check.Equal(0, Field<int>(Patch.PriorityTargetChannel, "_rebuilds"), "transient initial build causes zero rebuilds");
            Check.Equal(true, Field<bool>(Patch.PriorityTargetChannel, "_valid"), "channel stays valid after FIFO cleanup");
            Check.Equal(false, Field<bool>(Patch.PriorityTargetChannel, "_disabledForPass"), "channel never disables on repeated counter-trolls");
            Check.Equal(cache._trollPriorityTargets[0], PriorityQuery(cache).Item, "ordinary query returns base target immediately");
        });
    }

    private static T Field<T>(object obj, string name) => (T)obj.GetType().GetField(name, Check.Instance)!.GetValue(obj);
    private static Damageable Target(float x, int id = 0)
    {
        var item = new Damageable { Id = id };
        item.transform.position = (x, 0);
        return item;
    }
    private static Droppable Drop(float x)
    {
        var item = new Droppable();
        item.transform.position = (x, 0);
        return item;
    }
    private static Droppable[] FarDrops(int count) => Enumerable.Range(0, count).Select(i => Drop(-100 - i)).ToArray();
    private static TargetCacher Cache(int count = 16) => new()
    {
        _trollPriorityTargets = new(Enumerable.Range(1, count).Select(i => Target(i)).ToArray()),
        _trollLowPriorityTargets = new(Enumerable.Range(1, count).Select(i => Target(-i)).ToArray())
    };
    private static Troll LootTroll(Droppable[] items)
    {
        Managers.Inst = new() { dropManager = new() { _droppedItemList = new(items) } };
        return new() { lootRange = 1 };
    }
    private static void InPass(Action test)
    {
        Patch.UpdatePass.Prefix(out var state);
        try { test(); }
        finally { Patch.UpdatePass.Finalizer(null, state); }
    }
    private static (bool Native, Damageable Item) PriorityQuery(TargetCacher cache, float range = 100,
        Rule condition = null, Rule ignore = null)
    {
        Damageable result = null;
        return (Patch.PriorityQuery.Prefix(cache, 0, range, condition, ignore, ref result), result);
    }
    private static (bool Native, Damageable Item) LowQuery(TargetCacher cache)
    {
        Damageable result = null;
        return (Patch.LowPriorityQuery.Prefix(cache, 0, 100, null, ref result), result);
    }
    private static (bool Native, bool Found) LootQuery(Troll troll)
    {
        bool result = false;
        return (Patch.LootQuery.Prefix(troll, ref result), result);
    }
    private static void Mutate(TargetCacher cache, Damageable item, bool add, bool lowPriority = false)
    {
        if (lowPriority && add)
        {
            Patch.RegisterLowPriority.Prefix(cache, out var state);
            cache.RegisterLowPriorityTarget(item);
            Patch.RegisterLowPriority.Postfix(cache, item, state);
        }
        else if (lowPriority)
        {
            Patch.DeregisterLowPriority.Prefix(cache, out var state);
            cache.DeregisterLowPriorityTarget(item);
            Patch.DeregisterLowPriority.Postfix(cache, item, state);
        }
        else if (add)
        {
            Patch.RegisterPriority.Prefix(cache, out var state);
            cache.RegisterPriorityTarget(item);
            Patch.RegisterPriority.Postfix(cache, item, state);
        }
        else
        {
            Patch.DeregisterPriority.Prefix(cache, out var state);
            cache.DeregisterPriorityTarget(item);
            Patch.DeregisterPriority.Postfix(cache, item, state);
        }
    }
}

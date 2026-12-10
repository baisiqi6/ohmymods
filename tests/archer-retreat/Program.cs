using System;
using System.Collections;
using Coatsink.Common;
using KingdomEnhancedMod;
using UnityEngine;
using static KingdomEnhancedMod.ArcherEarlyRetreatPolicy;

internal static class Program
{
    private static int _passed, _failed;

    private static int Main()
    {
        Test("dusk follows each season and never delays the native schedule", () =>
        {
            Equal(19.5f, ComputeDuskReturnTime(23f, true, 5f, 17.5f, 21f));
            Equal(20.5f, ComputeDuskReturnTime(23f, true, 4f, 18f, 22f));
            Equal(15.5f, ComputeDuskReturnTime(23f, true, 8f, 15f, 17f));
            Equal(18f, ComputeDuskReturnTime(18f, true, 5f, 17.5f, 21f));
            Equal(14f, ComputeDuskReturnTime(14f, true, 5f, 17.5f, 21f));
            Equal(20f, ComputeDuskReturnTime(23f, true, 5f, 20f, 20.5f));
            Equal(16f, ComputeDuskReturnTime(23f, true, 15f, 15.5f, 16f));
        });

        Test("missing or malformed day phases use the fallback", () =>
        {
            Equal(19.5f, ComputeDuskReturnTime(23f, false, 8f, 15f, 17f));
            Equal(18f, ComputeDuskReturnTime(18f, false, 0f, 0f, 0f));
            foreach (var (dawn, evening, night) in new[]
            {
                (float.NaN, 15f, 17f), (8f, float.PositiveInfinity, 17f), (8f, 15f, float.NaN),
                (-1f, 15f, 17f), (15f, 15f, 17f), (8f, 17f, 17f), (8f, 15f, 24.1f)
            })
                Equal(19.5f, ComputeDuskReturnTime(23f, true, dawn, evening, night));
        });

        Test("invalid native schedules are returned unchanged and cannot latch", () =>
        {
            foreach (float original in new[] { 0f, -2f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                Equal(original, ComputeDuskReturnTime(original, true, 5f, 17.5f, 21f));
                Equal(original, EvaluateTargetReturnTime(original, 19.5f, 44f, 1.6f,
                    new SideThreat(true, 0f), true, out bool latched));
                Equal(false, latched);
            }
        });

        Test("nearest threats are aggregated per side and interior breaches hit both", () =>
        {
            ThreatSnapshot snapshot = default;
            AccumulateEnemyThreat(ref snapshot, -138f, -100f, 100f, 0f);
            Equal(true, snapshot.Left.HasThreat);
            Equal(false, snapshot.Right.HasThreat);
            AccumulateEnemyThreat(ref snapshot, 124f, -100f, 100f, 0f);
            AccumulateEnemyThreat(ref snapshot, 144f, -100f, 100f, 0f);
            Equal(38f, snapshot.Left.NearestOutsideDistance);
            Equal(24f, snapshot.Right.NearestOutsideDistance);
            AccumulateEnemyThreat(ref snapshot, -100f, -100f, 100f, 0f);
            Equal(0f, snapshot.Left.NearestOutsideDistance);
            Equal(24f, snapshot.Right.NearestOutsideDistance);
            AccumulateEnemyThreat(ref snapshot, 100f, -100f, 100f, 0f);
            Equal(0f, snapshot.Right.NearestOutsideDistance);
            snapshot = default;
            AccumulateEnemyThreat(ref snapshot, 10f, -100f, 100f, 0f);
            Equal(true, snapshot.Left.HasThreat && snapshot.Right.HasThreat);
            Equal(0f, snapshot.Left.NearestOutsideDistance);
            Equal(0f, snapshot.Right.NearestOutsideDistance);
        });

        Test("inverted walls use the campfire and invalid geometry contributes nothing", () =>
        {
            ThreatSnapshot snapshot = default;
            AccumulateEnemyThreat(ref snapshot, 10f, 20f, -10f, 15f);
            AccumulateEnemyThreat(ref snapshot, 15f, 20f, -10f, 15f);
            Equal(10f, snapshot.Left.NearestOutsideDistance);
            Equal(25f, snapshot.Right.NearestOutsideDistance);
            snapshot = default;
            AccumulateEnemyThreat(ref snapshot, 0f, -5f, -10f, 2f);
            Equal(0f, snapshot.Left.NearestOutsideDistance);
            snapshot = default;
            AccumulateEnemyThreat(ref snapshot, float.NaN, -100f, 100f, 0f);
            AccumulateEnemyThreat(ref snapshot, 0f, float.PositiveInfinity, 100f, 0f);
            AccumulateEnemyThreat(ref snapshot, 0f, -100f, float.NaN, 0f);
            AccumulateEnemyThreat(ref snapshot, 0f, -100f, 100f, float.NegativeInfinity);
            Equal(false, snapshot.Left.HasThreat || snapshot.Right.HasThreat);
        });

        Test("the horizon grows with travel distance and adapts to running speed", () =>
        {
            Equal(55f, ComputeThreatTriggerDistance(0f, 1.6f));
            Near(123.6f, ComputeThreatTriggerDistance(32f, 1.6f));
            Near(156.6f, ComputeThreatTriggerDistance(44f, 1.6f));
            Near(107.1f, ComputeThreatTriggerDistance(44f, 4.48f), 0.01f);
            Near(123.6f, ComputeThreatTriggerDistance(32f, 0.1f));
            Near(123.6f, ComputeThreatTriggerDistance(32f, float.PositiveInfinity));
            Equal(55f, ComputeThreatTriggerDistance(float.NaN, 1.6f));
            Equal(55f, ComputeThreatTriggerDistance(-10f, 1.6f));
        });

        Test("only valid threats within the horizon start a latch", () =>
        {
            float Evaluate(SideThreat threat, bool previous, bool expectedLatch)
            {
                float result = EvaluateTargetReturnTime(23f, 19.5f, 0f, 1.6f, threat, previous, out bool latched);
                Equal(expectedLatch, latched);
                return result;
            }

            Equal(19.5f, Evaluate(new SideThreat(true, 55.01f), false, false));
            Equal(-100f, Evaluate(new SideThreat(true, 55f), false, true));
            Equal(-100f, Evaluate(new SideThreat(true, 240f), true, true));
            Equal(19.5f, Evaluate(default, true, false));
            Equal(19.5f, Evaluate(new SideThreat(true, -1f), true, false));
            Equal(19.5f, Evaluate(new SideThreat(true, float.PositiveInfinity), true, false));
        });

        Test("the supervisor starts disabled and uses the current season after enabling", () =>
        {
            ModConfig.Enabled.Value = false;
            World world = LoadWorld();
            Archer archer = AddArcher();
            Equal(23f, archer.returnToWallTime);
            Equal(1, world.Routines.Count);
            var routine = world.Routines[0];
            Equal(2f, ((WaitForSeconds)routine.Current).Seconds);
            Managers.Inst.director.CurrentTimesOfDay = new TimesOfDay { dawnStart = 8f, eveningStart = 15f, nightStart = 17f };
            ModConfig.Enabled.Value = true;
            Equal(true, routine.MoveNext());
            Equal(15.5f, archer.returnToWallTime);
            Managers.Inst.director.CurrentTimesOfDay = null;
            Managers.Inst.enemies = null;
            Tick();
            Equal(19.5f, archer.returnToWallTime);
            ModConfig.Enabled.Value = false;
            Tick();
            Equal(23f, archer.returnToWallTime);
        });

        Test("remote peers cannot write and authority loss returns the original", () =>
        {
            LoadWorld();
            Archer archer = AddArcher();
            AddEnemy(125f);
            NetworkBigBoss.HasWorldAuth = false;
            Tick();
            Equal(23f, archer.returnToWallTime);
            NetworkBigBoss.HasWorldAuth = true;
            Tick();
            Equal(-100f, archer.returnToWallTime);
            NetworkBigBoss.HasWorldAuth = false;
            Tick();
            Equal(23f, archer.returnToWallTime);
        });

        Test("pause preserves ownership and leaving Playing releases it", () =>
        {
            LoadWorld();
            Archer archer = AddArcher();
            AddEnemy(140f);
            Tick();
            Equal(-100f, archer.returnToWallTime);
            Managers.Inst.enemies._enemies = null;
            Time.timeScale = 0f;
            Tick();
            Equal(-100f, archer.returnToWallTime);
            Time.timeScale = 1f;
            Tick();
            Equal(19.5f, archer.returnToWallTime);
            Managers.Inst.game.state = Game.State.Menu;
            Tick();
            Equal(23f, archer.returnToWallTime);
        });

        Test("far hunters recall only for their own side within their travel horizon", () =>
        {
            LoadWorld();
            Archer right = AddArcher(Side.Right, 132f);
            Archer left = AddArcher(Side.Left, -144f);
            Archer faster = AddArcher(Side.Left, -144f);
            faster.runSpeed = 3.2f;
            AddEnemy(340f);
            AddEnemy(-340f);
            Tick();
            Equal(19.5f, right.returnToWallTime);
            Equal(19.5f, left.returnToWallTime);
            Managers.Inst.enemies._enemies.Clear();
            AddEnemy(220f);
            Tick();
            Equal(-100f, right.returnToWallTime);
            Equal(19.5f, left.returnToWallTime);
            AddEnemy(-255f);
            Tick();
            Equal(-100f, left.returnToWallTime);
            Equal(19.5f, faster.returnToWallTime);
        });

        Test("same-side recall stays latched when the hunter reaches the wall", () =>
        {
            LoadWorld();
            Archer archer = AddArcher(Side.Right, 144f);
            Enemy enemy = AddEnemy(250f);
            Tick();
            Equal(-100f, archer.returnToWallTime);
            archer.transform.position = new Vector3(99f);
            enemy.transform.position = new Vector3(195f);
            Tick();
            Equal(-100f, archer.returnToWallTime);
            AddEnemy(-170f);
            archer._guardSide = Side.Left;
            archer.transform.position = new Vector3(-99f);
            Tick();
            Equal(19.5f, archer.returnToWallTime, "changing sides drops the old latch");
        });

        Test("a breach recalls both sides, including archers outside either wall", () =>
        {
            LoadWorld();
            Archer right = AddArcher(Side.Right, 144f);
            Archer left = AddArcher(Side.Left, -144f);
            AddEnemy(1f);
            Tick();
            Equal(-100f, right.returnToWallTime);
            Equal(-100f, left.returnToWallTime);
        });

        Test("a wall-near enemy keeps an inside hunter recalled at the midnight rollover", () =>
        {
            LoadWorld();
            Archer archer = AddArcher(Side.Right, 99f);
            AddEnemy(155f);
            foreach (float time in new[] { 23.99f, 0f, 5f / 60f })
            {
                Managers.Inst.director.currentTime = time;
                Tick();
                Equal(-100f, archer.returnToWallTime);
                Equal(true, time > archer.returnToWallTime, "recall survives the native midnight comparison");
            }

            PatchRoles_ArcherEarlyRetreat.RestoreAndForget(archer);
            Tick();
            Equal(-100f, archer.returnToWallTime, "a fresh hunter also recalls at 00:05");
        });

        foreach (var (name, inTree, state) in new[]
        {
            ("isInTree", true, Lurker.Chase),
            ("LurkInTree", false, Lurker.LurkInTree),
            ("ClimbTree", false, Lurker.ClimbTree),
            ("GoToTree", false, Lurker.GoToTree)
        })
        {
            Test($"Lurker {name} does not recall an archer during the day", () =>
            {
                LoadWorld();
                Archer archer = AddArcher();
                AddEnemy(125f, new Lurker { isInTree = inTree, _behaviour = new Haglet { latestGoto = state } });
                Tick();
                Equal(19.5f, archer.returnToWallTime);
            });

            Test($"Lurker {name} does not hold an archer recalled overnight", () =>
            {
                LoadWorld();
                Managers.Inst.director.currentTime = 22f;
                Archer archer = AddArcher();
                Enemy enemy = AddEnemy(130f);
                AddEnemy(125f, new Lurker { isInTree = inTree, _behaviour = new Haglet { latestGoto = state } });
                Tick();
                Equal(-100f, archer.returnToWallTime);

                Managers.Inst.director.currentTime = 6f;
                enemy.shouldRetreat = true;
                Tick();
                Equal(19.5f, archer.returnToWallTime);
            });
        }

        foreach (var (transition, start, inTree, next) in new (string, int?, bool, int)[]
        {
            ("Chase to GoToTree", Lurker.Chase, false, Lurker.GoToTree),
            ("Charge to ClimbTree", Lurker.Charge, false, Lurker.ClimbTree),
            ("null behaviour to LurkInTree", null, false, Lurker.LurkInTree),
            ("Chase to isInTree", Lurker.Chase, true, Lurker.Chase)
        })
        {
            Test($"Lurker {transition} releases its same-side recall on the next tick", () =>
            {
                LoadWorld();
                Archer right = AddArcher();
                Archer left = AddArcher(Side.Left, -100f);
                Haglet behaviour = start.HasValue ? new Haglet { latestGoto = start.Value } : null;
                Lurker lurker = AddEnemy(125f, new Lurker { _behaviour = behaviour });
                Tick();
                Equal(-100f, right.returnToWallTime, "ground Lurker recalls its own side");
                Equal(19.5f, left.returnToWallTime, "opposite side keeps its dusk schedule");

                behaviour ??= new Haglet();
                behaviour.latestGoto = next;
                lurker._behaviour = behaviour;
                lurker.isInTree = inTree;
                Tick();
                Equal(19.5f, right.returnToWallTime, "returning to the tree releases the recall");
            });
        }

        Test("a same-side ground enemy recalls an archer even with a tree Lurker present", () =>
        {
            LoadWorld();
            Archer archer = AddArcher();
            AddEnemy(125f, new Lurker { isInTree = true });
            Enemy enemy = AddEnemy(130f);
            Tick();
            Equal(-100f, archer.returnToWallTime);

            Managers.Inst.enemies._enemies.Remove(enemy);
            Tick();
            Equal(19.5f, archer.returnToWallTime, "only the tree Lurker remains");
        });

        foreach (var (name, removeThreat) in new (string, Action<Enemy>)[]
        {
            ("death", e => e.damageable.isDead = true),
            ("retreat", e => e.shouldRetreat = true),
            ("loot", e => e.loot = new GameObject()),
            ("cease attack", e => e.isAttacking = false),
            ("despawn", e => e.IsDespawning = true),
            ("inactivation", e => e.gameObject.activeInHierarchy = false),
            ("destruction", e => e.Destroyed = true)
        })
        {
            Test($"enemy {name} releases the latch on the next tick", () =>
            {
                LoadWorld();
                Archer archer = AddArcher();
                Enemy enemy = AddEnemy(130f);
                Tick();
                Equal(-100f, archer.returnToWallTime);
                removeThreat(enemy);
                Tick();
                Equal(19.5f, archer.returnToWallTime);
            });
        }

        foreach (var (name, disqualify) in new (string, Action<Archer>)[]
        {
            ("knight follower", a => a._knight = new Knight()),
            ("guard slot flag", a => a.inGuardSlot = true),
            ("guard slot reference", a => a._guardSlot = new GuardSlot()),
            ("tower height", a => a.transform.position = new Vector3(100f, 2.51f)),
            ("formation", a => a.Formation = new Formation()),
            ("player control", a => a.PlayerControlled = true),
            ("embarked", a => a._embarkee = new Embarkee { IsEmbarked = true }),
            ("boarding flag", a => a._embarkee = new Embarkee { IsTargetingEmbarkable = true }),
            ("boarding target", a => a._embarkee = new Embarkee { EmbarkableTarget = new GameObject() }),
            ("heavy shield career", a => a.gameObject.HeavyShieldCareer = true),
            ("inactive root", a => a.gameObject.activeInHierarchy = false),
            ("dead archer", a => a._damageable.isDead = true),
            ("inert character", a => a._character.inert = true),
            ("grabbed character", a => a._character.grabbed = true),
            ("stationary character", a => a._character.isStationary = true),
            ("neutral guard side", a => a._guardSide = Side.Neutral)
        })
        {
            Test($"{name} releases ownership immediately", () =>
            {
                LoadWorld();
                Archer archer = AddArcher();
                AddEnemy(130f);
                Tick();
                Equal(-100f, archer.returnToWallTime);
                disqualify(archer);
                Tick();
                Equal(23f, archer.returnToWallTime);
                Tick();
                Equal(23f, archer.returnToWallTime, "a disqualified archer stays unmodified");
            });
        }

        Test("both pool prefixes hand back the field before reuse and discard the latch", () =>
        {
            LoadWorld();
            Archer archer = AddArcher();
            Enemy enemy = AddEnemy(130f);
            Tick();
            Equal(-100f, archer.returnToWallTime);
            archer.enabled = false;
            ArcherEarlyRetreatOnDisable.Prefix(archer);
            Equal(23f, archer.returnToWallTime);
            Tick();
            Equal(23f, archer.returnToWallTime, "a disabled component still in the scan cannot reacquire the field");
            archer.enabled = true;
            Tick();
            Equal(-100f, archer.returnToWallTime);
            ArcherEarlyRetreatOnEnable.Prefix(archer);
            Equal(23f, archer.returnToWallTime);
            enemy.transform.position = new Vector3(160f);
            archer.returnToWallTime = 21f;
            Tick();
            Equal(19.5f, archer.returnToWallTime);
            ArcherEarlyRetreatOnDisable.Prefix(archer);
            Equal(21f, archer.returnToWallTime);
        });

        Test("a reused pointer with a different root cannot inherit the old lease", () =>
        {
            LoadWorld();
            Archer archer = AddArcher();
            Tick();
            Equal(19.5f, archer.returnToWallTime);
            archer.gameObject = new GameObject();
            // The new actor happens to have the value last written on the previous root.
            ArcherEarlyRetreatOnEnable.Prefix(archer);
            Equal(19.5f, archer.returnToWallTime);
            archer.returnToWallTime = 22f;
            Tick();
            archer.gameObject = new GameObject();
            archer.returnToWallTime = 19.5f;
            Tick();
            PatchRoles_ArcherEarlyRetreat.RestoreAllAndClear();
            Equal(19.5f, archer.returnToWallTime, "tick takes a new lease for a replacement root");
        });

        Test("a live unseen actor keeps its lease, but an inactive orphan gives it back", () =>
        {
            LoadWorld();
            Archer archer = AddArcher();
            Tick();
            UnitScanCache.Archers = Array.Empty<Archer>();
            Tick();
            Equal(19.5f, archer.returnToWallTime);
            archer.gameObject.activeInHierarchy = false;
            Tick();
            Equal(23f, archer.returnToWallTime);
        });

        Test("CAS keeps external changes and can adopt a new positive baseline", () =>
        {
            LoadWorld();
            Archer archer = AddArcher();
            Tick();
            Equal(19.5f, archer.returnToWallTime);
            archer.returnToWallTime = 22f;
            Tick();
            Equal(19.5f, archer.returnToWallTime);
            PatchRoles_ArcherEarlyRetreat.RestoreAllAndClear();
            Equal(22f, archer.returnToWallTime);

            foreach (float external in new[] { 0f, -5f, float.NaN, float.PositiveInfinity })
            {
                archer.returnToWallTime = 23f;
                Tick();
                Equal(19.5f, archer.returnToWallTime);
                archer.returnToWallTime = external;
                Tick();
                Equal(external, archer.returnToWallTime);
                PatchRoles_ArcherEarlyRetreat.RestoreAllAndClear();
                Equal(external, archer.returnToWallTime);
            }

            archer.returnToWallTime = 23f;
            Tick();
            archer.returnToWallTime = 18f;
            ArcherEarlyRetreatOnDisable.Prefix(archer);
            Equal(18f, archer.returnToWallTime, "an external write just before pool return wins");
        });

        Test("world switches restore old actors and retire stale supervisors", () =>
        {
            World oldWorld = LoadWorld();
            Archer oldArcher = AddArcher();
            AddEnemy(130f);
            Tick();
            Equal(-100f, oldArcher.returnToWallTime);
            UnitScanCache.Archers = Array.Empty<Archer>();
            World newWorld = LoadWorld();
            Equal(23f, oldArcher.returnToWallTime);
            Archer newArcher = AddArcher();
            Tick();
            Equal(19.5f, newArcher.returnToWallTime);
            Equal(false, oldWorld.Routines[0].MoveNext());
            Equal(19.5f, newArcher.returnToWallTime);

            IEnumerator priorRoutine = newWorld.Routines[0];
            PatchRoles_ArcherEarlyRetreat.Postfix(newWorld);
            Equal(false, priorRoutine.MoveNext(), "repeated loads on one world have one supervisor");
            Equal(true, newWorld.Routines[^1].MoveNext());
            Equal(19.5f, newArcher.returnToWallTime);
        });

        Test("telemetry is bounded across repeated enemy appearances", () =>
        {
            LoadWorld();
            Archer archer = AddArcher();
            Enemy enemy = AddEnemy(130f);
            for (int i = 0; i < 10; i++)
            {
                enemy.isAttacking = !enemy.isAttacking;
                Tick();
            }

            Equal(-100f, archer.returnToWallTime);
            Equal(5, KingdomEnhancedPlugin.Instance.LogSource.Info.Count, "one activation and four summaries");
        });

        Console.WriteLine($"RESULT {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void Test(string name, Action action)
    {
        try
        {
            PatchRoles_ArcherEarlyRetreat.RestoreAllAndClear();
            UnitScanCache.Archers = Array.Empty<Archer>();
            ModConfig.Enabled = new ModConfig.Switch();
            NetworkBigBoss.HasWorldAuth = true;
            Time.timeScale = 1f;
            KingdomEnhancedPlugin.Instance.LogSource.Info.Clear();
            action();
            _passed++;
            Console.WriteLine($"PASS {name}");
        }
        catch (Exception e)
        {
            _failed++;
            Console.WriteLine($"FAIL {name}: {e.Message}");
        }
    }

    private static World LoadWorld()
    {
        Managers.Inst = new Managers();
        World world = Managers.Inst.world;
        PatchRoles_ArcherEarlyRetreat.Postfix(world);
        return world;
    }

    private static Archer AddArcher(Side side = Side.Right, float x = 100f)
    {
        var archer = new Archer { _guardSide = side };
        archer.transform.position = new Vector3(x);
        UnitScanCache.Archers = [.. UnitScanCache.Archers, archer];
        return archer;
    }

    private static Enemy AddEnemy(float x) => AddEnemy(x, new Enemy());

    private static T AddEnemy<T>(float x, T enemy) where T : Enemy
    {
        enemy.transform.position = new Vector3(x);
        Managers.Inst.enemies._enemies.Add(enemy);
        return enemy;
    }

    private static void Tick() => PatchRoles_ArcherEarlyRetreat.Tick(Managers.Inst.world);

    private static void Equal<T>(T expected, T actual, string context = null) where T : IEquatable<T>
    {
        if (!expected.Equals(actual))
            throw new InvalidOperationException($"{context ?? "value"}: expected {expected}, got {actual}");
    }

    private static void Near(float expected, float actual, float margin = 0.001f)
    {
        if (!float.IsFinite(actual) || Math.Abs(expected - actual) > margin)
            throw new InvalidOperationException($"expected approximately {expected}, got {actual}");
    }
}

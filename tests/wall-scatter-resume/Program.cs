using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private const string WallTag = "WallFoundation";
    private static int _checks;

    private static int Main()
    {
        try
        {
            Run("wall resumes past an overlap on the right", () => ResumesPastOverlap(+1f));
            Run("wall resumes past an overlap on the left", () => ResumesPastOverlap(-1f));
            Run("normal completion respects edge clearance", StopsAtEdge);
            Run("non-wall and non-expanded generation bypass the hook", BypassesInactiveCalls);
            Run("per-half retries are bounded", StopsAtCap);
            Run("hook failures preserve native result and release reentrancy guard", IsolatesFailures);
            Run("policy sanitizes inputs and uses a directional minimum step", PolicyProgress);
            Run("policy rejects invalid ranges, non-finite coordinates and non-progress", PolicyBounds);
            Console.WriteLine("wall-scatter-resume: ALL PASS — " + _checks + " checks");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void ResumesPastOverlap(float dir)
    {
        var level = new Level();
        var region = new Rect(-80f, 80f);
        var prefabs = new Il2CppReferenceArray<ScatteredObject>(
            null, Prefab("Tower"), Prefab(WallTag), Prefab(WallTag, minSpacing: 60f));
        var starts = new List<float>();
        Place(level, dir * 41f); // Preexisting same-level wall does not count as progress.
        Place(new Level(), dir * 76f); // Unrelated level does not count as progress.
        GameObject.SceneObjects.Add(null);
        level.Native = (p, r, start, end, deep) =>
        {
            starts.Add(start);
            Check(ReferenceEquals(p, prefabs) && r.xMin == -80f && r.xMax == 80f
                && end == dir * 44f && deep, "native arguments other than start are preserved");
            if (start == 0f)
            {
                Place(level, dir * 10f);
                return 1; // Native stalled at the first farmhouse/tower overlap after this wall.
            }
            if (start == dir * 20f) return 0; // The overlap blocks this attempt too.
            if (start == dir * 26f)
            {
                Place(level, dir * 38f); // Deliberately not in traversal order.
                Place(level, dir * 28f);
                return 2;
            }
            throw new InvalidOperationException("unexpected native start " + start);
        };

        int result = level.PopulateRegionWithScatteredObjects(prefabs, region, 0f, dir * 44f, true);
        Check(result == 3, "native result includes both recovered foundations");
        Check(starts.SequenceEqual(new[] { 0f, dir * 20f, dir * 26f }), "starts cross the overlap monotonically");
        Check(GameObject.Scans == 4, "one snapshot and one scan per native attempt; nested hooks bypass");
        var logs = KingdomEnhancedPlugin.Instance.LogSource.Info;
        Check(logs.Count == 1 && logs[0].Contains("resumes=2") && logs[0].Contains("initial=1")
            && logs[0].Contains("extraPlaced=2"), "only one summary per recovered half");
    }

    private static void StopsAtEdge()
    {
        var level = new Level();
        var prefabs = new Il2CppReferenceArray<ScatteredObject>(Prefab(WallTag, edge: 4f));
        int calls = 0;
        level.Native = (_, _, _, _, _) =>
        {
            calls++;
            Place(level, 32f);
            return 1;
        };
        int result = level.PopulateRegionWithScatteredObjects(prefabs, new Rect(0f, 45f), 0f, 45f, false);
        Check(result == 1 && calls == 1, "candidate 42 is beyond the usable edge 41");
        Check(KingdomEnhancedPlugin.Instance.LogSource.Info.Count == 0, "normal completion does not log recovery");
    }

    private static void BypassesInactiveCalls()
    {
        var level = new Level();
        var region = new Rect(0f, 60f);
        var wall = new Il2CppReferenceArray<ScatteredObject>(Prefab(WallTag));
        int calls = 0;
        level.Native = (_, _, _, _, _) => { calls++; return 7; };

        ModConfig.Enabled.Value = false;
        Check(level.PopulateRegionWithScatteredObjects(wall, region, 0f, 60f, false) == 7, "mod disabled");
        ModConfig.Enabled.Value = true;
        MapWidthScope.IsExpandedGenerationActive = false;
        Check(level.PopulateRegionWithScatteredObjects(wall, region, 0f, 60f, false) == 7, "not actually expanded");
        MapWidthScope.IsExpandedGenerationActive = true;
        var other = new Il2CppReferenceArray<ScatteredObject>(null, new ScatteredObject(), Prefab("Tower"));
        Check(level.PopulateRegionWithScatteredObjects(other, region, 0f, 60f, false) == 7, "non-wall family");
        Check(level.PopulateRegionWithScatteredObjects(null, region, 0f, 60f, false) == 7, "missing prefabs");
        Check(level.PopulateRegionWithScatteredObjects(wall, region, float.NaN, 60f, false) == 7, "invalid start");
        Check(calls == 5 && GameObject.Scans == 0, "all inactive cases are pure passthrough");
    }

    private static void StopsAtCap()
    {
        var level = new Level();
        var starts = new List<float>();
        level.Native = (_, _, start, _, _) => { starts.Add(start); return 0; };
        int result = level.PopulateRegionWithScatteredObjects(new(Prefab(WallTag)),
            new Rect(0f, 1000f), 0f, 1000f, false);
        Check(result == 0 && starts.Count == 65 && starts[^1] == 384f, "one original call plus at most 64 retries");
        Check(KingdomEnhancedPlugin.Instance.LogSource.Info.Count == 0, "no summary for empty recovery");
    }

    private static void IsolatesFailures()
    {
        var level = new Level();
        var region = new Rect(0f, 16f);
        var prefabs = new Il2CppReferenceArray<ScatteredObject>(Prefab(WallTag));
        level.Native = (_, _, start, _, _) =>
        {
            if (start == 0f) return 1;
            if (start == 6f)
            {
                Place(level, start);
                return 1;
            }
            throw new InvalidOperationException("nested native call failed");
        };
        Check(level.PopulateRegionWithScatteredObjects(prefabs, region, 0f, 16f, false) == 2,
            "preserve initial result and successful recovery before failure");
        Check(KingdomEnhancedPlugin.Instance.LogSource.Warnings.Count == 1, "nested failure is isolated");
        Check(KingdomEnhancedPlugin.Instance.LogSource.Info.Single().Contains("extraPlaced=1"),
            "partial recovery still produces exactly one summary");
        level.Native = (_, _, start, _, _) =>
        {
            if (start != 6f) return 0;
            Place(level, start);
            return 1;
        };
        Check(level.PopulateRegionWithScatteredObjects(prefabs, region, 0f, 16f, false) == 1,
            "retry guard reset after exception");
        GameObject.FailScan = true;
        Check(level.PopulateRegionWithScatteredObjects(prefabs, region, 0f, 16f, false) == 0,
            "failed prefix snapshot does not disturb native result");
        Check(KingdomEnhancedPlugin.Instance.LogSource.Warnings.Count == 2, "snapshot failure is isolated");
    }

    private static void PolicyProgress()
    {
        Check(Next(0f, 50f, out float next, min: float.NaN, spacing: float.PositiveInfinity,
            edge: float.NaN) && next == 6f, "bad metadata uses default stall step");
        Check(Next(0f, 50f, out next, placed: 1, hasX: true, x: 7f, min: -1f, spacing: float.NaN)
            && next == 17f, "bad spacing uses default placed step");
        Check(Next(0f, -50f, out next, placed: 1, hasX: true, x: 30f, min: 0.5f, spacing: 1f)
            && next == -2f, "wrong-side position still moves left by the floor");
        Check(Next(0f, -50f, out next, placed: 1, hasX: true, x: float.NaN)
            && next == -6f, "non-finite position falls back to stall step");
        Check(Next(0f, 50f, out next, placed: 4, x: 50f) && next == 6f, "missing position falls back");
        Check(Next(0f, 50f, out next, hasX: true, x: 50f) && next == 6f, "zero placements use stall step");
    }

    private static void PolicyBounds()
    {
        Check(!Next(0f, float.PositiveInfinity, out _), "reject infinite end");
        Check(!Next(float.NaN, 50f, out _), "reject NaN start");
        Check(!Next(0f, 50f, out _, regionMin: float.NegativeInfinity), "reject infinite region boundary");
        Check(!Next(0f, 50f, out _, regionMin: 60f, regionMax: 60f), "reject zero-width region");
        Check(!Next(0f, 0.001f, out _), "reject degenerate direction");
        Check(!Next(0f, 50f, out _, resumes: 64), "reject exhausted budget");
        Check(!Next(0f, -50f, out _, edge: 55f), "left region edge clips candidate");
        Check(Next(0f, 50f, out float next, edge: 54f) && next == 6f, "candidate may equal usable edge");
        Check(!Next(1e20f, 2e20f, out _, regionMax: 2e20f), "reject a step rounded back to the same cursor");
    }

    private static bool Next(float start, float end, out float next, int placed = 0, bool hasX = false,
        float x = 0f, float min = 6f, float spacing = 10f, float edge = 0f, int resumes = 0,
        float regionMin = -60f, float regionMax = 60f) =>
        WallScatterResumePolicy.TryComputeNextStart(regionMin, regionMax, start, end, placed, hasX, x,
            min, spacing, edge, resumes, out next);

    private static ScatteredObject Prefab(string tag, float minSpacing = 6f, float edge = 0f) =>
        new() { gameObject = new GameObject(tag), MinSpacing = minSpacing, DistFromRegionEdge = edge };

    private static void Place(Level level, float x)
    {
        var wall = new GameObject(WallTag);
        wall.transform.Parent = level.transform;
        wall.transform.position.x = x;
        GameObject.SceneObjects.Add(wall);
    }

    private static void Run(string name, Action test)
    {
        ModConfig.Enabled.Value = true;
        MapWidthScope.IsExpandedGenerationActive = true;
        GameObject.SceneObjects.Clear();
        GameObject.Scans = 0;
        GameObject.FailScan = false;
        KingdomEnhancedPlugin.Instance = new KingdomEnhancedPlugin();
        test();
        Console.WriteLine("PASS " + name);
    }

    private static void Check(bool condition, string label)
    {
        _checks++;
        if (!condition) throw new InvalidOperationException(label);
    }
}

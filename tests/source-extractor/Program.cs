// Compilation shells only: selected methods are copied unchanged from the current production file.
if (args.Length != 3) throw new ArgumentException("Usage: SourceExtractor <retreat|fleet|follow> <source.cs> <output-directory>");
string mode = args[0], source = File.ReadAllText(args[1]), output = args[2];
Directory.CreateDirectory(output);

int Find(string marker, int start = 0)
{
    int index = source.IndexOf(marker, start, StringComparison.Ordinal);
    return index >= 0 ? index : throw new InvalidOperationException("Production boundary missing: " + marker);
}
string Block(int start)
{
    int open = Find("{", start), depth = 0;
    for (int i = open; i < source.Length; i++)
    {
        if (source[i] == '{') depth++;
        if (source[i] == '}' && --depth == 0) return source[start..(i + 1)];
    }
    throw new InvalidOperationException("Unbalanced production block");
}
void Write(string file, string content) => File.WriteAllText(Path.Combine(output, file), content);

switch (mode)
{
    case "retreat":
    {
        string method = Block(Find("    internal static bool DayAssembleSpreadPrefix("));
        string role = Block(Find("    private static T MoverRole<T>("));
        int attribute = Find("[HarmonyPatch(typeof(Mover), nameof(Mover.SetGoal), new[] { typeof(float), typeof(float) })]");
        int declaration = Find("public static class Mover_DefenseSpacing_DayAssemble_Spread_Patch", attribute);
        string hook = source[attribute..declaration] + Block(declaration);
        Write("ExtractedPrefix.cs", """
using System;
using UnityEngine;
using HarmonyLib;
using Wait = Coatsink.Common.Wait;
namespace KingdomEnhancedMod;
internal static class HeavyShieldIdentity
{
    internal static bool IsKnownCareerRoot(GameObject root) => false;
}
internal static class PatchWorld_DefenseSpacing
{
    private static readonly System.Collections.Generic.Dictionary<int,int> _moverUnitType = new();
    private static bool _inSetGoalRedirect = false;
    public static int KnightBranches, ArcherBranches;
    public static float BranchGoal, BranchSpeed;
    public static float? KnightRedirectGoal;
    private static bool Live(UnityEngine.Object value) => value != null;
    private static bool KnightDayAssembleSpread(Knight knight, Mover mover, float goal, float speed, ref Wait result)
    {
        KnightBranches++;
        BranchGoal = goal;
        BranchSpeed = speed;
        if (KnightRedirectGoal is not float target) return true;
        result = mover.SetGoal(target, speed);
        return false;
    }
    private static bool MirrorNightArcherGoal(Archer archer, Mover mover, float goal, float speed, ref Wait result)
    { ArcherBranches++; BranchGoal = goal; BranchSpeed = speed; return true; }
""" + "\n" + method + "\n" + role + "\n}\n" + hook + "\n");
        break;
    }
    case "archerband":
    {
        // archer-night-band suite: extract the prefix and both redirect branches
        // verbatim, along with the night parked-follower sweep and depth-clamp pass.
        string spread = Block(Find("    internal static bool DayAssembleSpreadPrefix("));
        string role = Block(Find("    private static T MoverRole<T>("));
        string daytime = Block(Find("    private static bool IsDaytime("));
        string knight = Block(Find("    private static bool KnightDayAssembleSpread("));
        string mirror = Block(Find("    private static bool MirrorNightArcherGoal("));
        string sweep = Block(Find("    private static void NightParkedFollowerSweep("));
        string clamp = Block(Find("    internal static int ClampGuardDepthIndex("));
        string depthPass = Block(Find("    private static void DepthClampPass("));
        int dayCrowd = Find("    private static void DayCrowdSpread(");
        string crowdSpread = source[Find("    private static bool _loggedDayCrowdSpread;")..dayCrowd] + Block(dayCrowd);
        int depthClamp = Find("    private const float DepthClampRange");
        string depthClampLine = source[depthClamp..(Find(";", depthClamp) + 1)];
        int attribute = Find("[HarmonyPatch(typeof(Mover), nameof(Mover.SetGoal), new[] { typeof(float), typeof(float) })]");
        int declaration = Find("public static class Mover_DefenseSpacing_DayAssemble_Spread_Patch", attribute);
        string hook = source[attribute..declaration] + Block(declaration);
        Write("ExtractedPrefix.cs", """
using System;
using UnityEngine;
using HarmonyLib;
using Wait = Coatsink.Common.Wait;
namespace KingdomEnhancedMod;
internal static class PatchWorld_DefenseSpacing
{
""" + depthClampLine + "\n" + """
    private static readonly System.Collections.Generic.Dictionary<int,int> _moverUnitType = new();
    private static bool _inSetGoalRedirect = false;
    private static readonly System.Collections.Generic.Dictionary<int,int> _dayIndexLeft = new(), _dayIndexRight = new();
    private static bool _loggedDaySpread;
    private static readonly Side[] MirrorSides = { Side.Left, Side.Right };
    private static bool _loggedNightMirror;
    private static bool _loggedNightRegoal;
    private static bool _loggedNightRelocate;
    private static float _nextDepthClampAt;
    private static bool _loggedDepthClamp;
    private static bool _loggedHeartbeat;
    private static Knight[] ScanKnights() => System.Array.Empty<Knight>();
    private static void ToggleFriendlyCollision(Archer[] archers, Knight[] knights) { }
    private static void ScanNightArcherLineup(Kingdom kingdom, Archer[] archers) { }
""" + "\n" + spread + "\n\n" + role + "\n\n" + daytime + "\n\n" + knight + "\n\n" + mirror + "\n\n" + sweep + "\n\n" + clamp + "\n\n" + depthPass + "\n\n" + crowdSpread + "\n}\n" + hook + "\n");
        break;
    }
    case "follow":
        Write("ExtractedDefenseSpacing.cs", """
using System;
using UnityEngine;
namespace KingdomEnhancedMod;
internal static class PatchWorld_DefenseSpacing
{
""" + "\n" + Block(Find("    internal static bool NightFollowerAnchorPrefix(")) + "\n}\n");
        break;
    case "fleet":
    {
        int start = Find("    private static bool TryBuildCandidates(");
        string method = source[start..Find("    private static bool TryExpand(", start)];
        Write("CandidateSource.cs", """
using System;
using System.Collections.Generic;
using UnityEngine;
namespace KingdomEnhancedMod;
internal static class CandidateSource
{
    private const int MaxFleetBoats = 4;
    private static void LogFailureOnce(string s, Exception e) { }
    internal static bool Build(Player p, Formation f, Kingdom k, Transform root, Side side, List<FleetBoat> boats)
        => TryBuildCandidates(p, f, k, root, side, boats);
""" + "\n" + method + "\n}\n");
        string finalizer = Block(Find("        private static Exception Finalizer(Exception __exception, ActivationState __state)"));
        Write("FinalizerSource.cs", """
using System;
namespace KingdomEnhancedMod;
internal static class FinalizerSource
{
    private sealed class FormationProfile { internal Formation Formation; }
    private sealed class ActivationState { internal bool Expanded; internal FormationProfile Profile; }
    internal static int RestoreCalls;
    private static bool AllUnitsEmpty(Formation f) => f.members.Count == 0;
    private static void TryRestoreBaseline(FormationProfile p, bool ignored) { RestoreCalls++; }
    private static void LogFailureOnce(string s, Exception e) { }
    internal static Exception Run(Exception e, Formation f, bool expanded = true)
        => Finalizer(e, new ActivationState { Expanded = expanded, Profile = new FormationProfile { Formation = f } });
""" + "\n" + finalizer + "\n}\n");
        break;
    }
    default: throw new ArgumentException("Unknown extraction mode: " + mode);
}

using System.Reflection;
using HarmonyLib;
using KingdomEnhancedMod;

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Expected {expected}, got {actual}");
}

static bool TouchesGround(Mover mover)
{
    // At its scaled resting height, the circle's center is 0.0078 above its
    // unscaled equilibrium. Unity scales the radius by the larger axis.
    var scale = mover.transform.localScale;
    const float radius = .1563f, offset = .1563f;
    float restingRoot = radius - offset * .95f;
    return restingRoot + offset * scale.y - radius * MathF.Max(MathF.Abs(scale.x), scale.y) <= 0f;
}

var harmony = new Harmony();
EntityUpdateDispatch.Initialize(harmony);
var berserker = new Mover();
GreekScaleScope.Register(berserker, 1.2f);
Equal(0, harmony.InstallCount);
var neutralCustom = new Mover();
GreekScaleScope.ApplyCustomRoleY(neutralCustom.transform, neutralCustom, 1f);
Equal(0, harmony.InstallCount);
Equal(false, GreekScaleScope.HasMoverScaleDemand);
GreekScaleScope.ClearCustomRoleY(neutralCustom.transform);
GreekScaleScope.ApplyCustomRoleY(berserker.transform, berserker, .95f);
Equal(1, harmony.InstallCount);
Equal(true, TouchesGround(berserker));

var dispatch = typeof(EntityUpdateDispatch);
int Depth() => (int)dispatch.GetField("_moverDepth", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
object[] Enter(Mover mover)
{
    object[] args = [mover, null];
    Equal(true, harmony.Prefix.Method.Invoke(null, args));
    return args;
}
void Exit(object[] args, HarmonyMethod hook) => hook.Method.Invoke(null, args);

var unrelated = new Mover();
int unrelatedWrites = unrelated.transform.Writes;
Exit(Enter(unrelated), harmony.Postfix);
Equal(1, PatchDiag_FrameWatch.UntrackedCalls);
Equal(0, PatchDiag_FrameWatch.MoverProbes);
Equal(unrelatedWrites, unrelated.transform.Writes);
Equal(0, Depth());
Console.WriteLine("PASS unscaled Mover keeps the untracked fast path");

var state = Enter(berserker);
Equal(0, Depth());
Equal(0, PatchRoles_DeadlandsPowers.BeforeCalls);
berserker.Update();
Equal(false, TouchesGround(berserker));
Exit(state, harmony.Postfix);
Equal(.95f, berserker.transform.localScale.y);
Equal(-1f, berserker.transform.localScale.x);
Equal(true, TouchesGround(berserker));
Equal(1, PatchDiag_FrameWatch.MoverProbes);
Equal(1, PatchDiag_FrameWatch.UntrackedCalls);
Console.WriteLine("PASS scale-only Mover restores ground contact before LateUpdate");

PatchRoles_DeadlandsPowers.ByMover.Add(berserker.Pointer, berserker);
state = Enter(berserker);
Equal(1, Depth());
berserker.Update();
Exit(state, harmony.Postfix);
Equal(true, TouchesGround(berserker));
Equal(0, Depth());
Equal(1, PatchRoles_DeadlandsPowers.RestoreCalls);
Exit(state, harmony.Finalizer);
Equal(1, PatchRoles_DeadlandsPowers.RestoreCalls);

state = Enter(berserker);
Exit(state, harmony.Finalizer);
Equal(0, Depth());
Equal(2, PatchRoles_DeadlandsPowers.RestoreCalls);
PatchRoles_DeadlandsPowers.ByMover.Clear();
Console.WriteLine("PASS combined handlers restore boost and scale and unwind the exceptional path");

float speed = 2f;
PatchWorld_Mover_WithDirection.SetSpeedDir_Prefix(berserker, ref speed, out var speedState);
berserker.SetSpeed(speed, 1);
Equal(false, TouchesGround(berserker));
PatchWorld_Mover_WithDirection.SetSpeedDir_Postfix(berserker);
Equal(true, TouchesGround(berserker));
Equal(1f, berserker.transform.localScale.x);
Equal(2f, speed);
PatchWorld_Mover_WithDirection.SetSpeedDir_Finalizer(null, speedState);
Equal(false, PlayerSpeedPolicy.IsInDirCall(PatchWorld_Mover.MoverKey(berserker)));
Console.WriteLine("PASS directional SetSpeed restores ground contact and keeps the requested speed and direction");

var boarding = new Mover();
var targetingEmbarkee = boarding.transform.gameObject.AddComponent<Embarkee>();
targetingEmbarkee.IsTargetingEmbarkable = true;
GreekScaleScope.ApplyCustomRoleY(boarding.transform, boarding, .95f);
Exit(Enter(boarding), harmony.Postfix);
Equal(.95f, boarding.transform.localScale.y);
boarding.Update();
Exit(Enter(boarding), harmony.Postfix);
Equal(1f, boarding.transform.localScale.y);
PatchWorld_Mover_WithDirection.SetSpeedDir_Postfix(boarding);
Equal(1f, boarding.transform.localScale.y);
targetingEmbarkee.IsTargetingEmbarkable = false;
Exit(Enter(boarding), harmony.Postfix);
Equal(.95f, boarding.transform.localScale.y);
GreekScaleScope.ClearCustomRoleY(boarding.transform);

var dynamicBoat = new Mover();
GreekScaleScope.ApplyCustomRoleY(dynamicBoat.transform, dynamicBoat, .95f);
dynamicBoat.Update();
Exit(Enter(dynamicBoat), harmony.Postfix);
Equal(.95f, dynamicBoat.transform.localScale.y);
var dynamicEmbarkee = dynamicBoat.transform.gameObject.AddComponent<Embarkee>();
dynamicEmbarkee.IsEmbarked = true;
dynamicBoat.Update();
Exit(Enter(dynamicBoat), harmony.Postfix);
Equal(1f, dynamicBoat.transform.localScale.y);
dynamicBoat.SetSpeed(2f, 1);
PatchWorld_Mover_WithDirection.SetSpeedDir_Postfix(dynamicBoat);
Equal(1f, dynamicBoat.transform.localScale.y);
dynamicEmbarkee.IsEmbarked = false;
Exit(Enter(dynamicBoat), harmony.Postfix);
Equal(.95f, dynamicBoat.transform.localScale.y);
GreekScaleScope.ClearCustomRoleY(dynamicBoat.transform);
Console.WriteLine("PASS real Embarkee discovery, boat target/ride exclusion, SetSpeedDir, and disembark restore");

var boundary = dispatch.GetNestedType("MoverWorldBoundary", BindingFlags.NonPublic)
    .GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static);
boundary.Invoke(null, null);
Equal(0, harmony.UninstallCount);
GreekScaleScope.ApplyCustomRoleY(berserker.transform, berserker, 1f);
Equal(false, GreekScaleScope.HasMoverScaleDemand);
boundary.Invoke(null, null);
Equal(1, harmony.UninstallCount);
GreekScaleScope.ClearCustomRoleY(berserker.transform);
Console.WriteLine("PASS world boundary unloads the Mover hook when overrides settle to 1.0 or clear");
Console.WriteLine("6 passed, 0 failed");

using KingdomEnhancedMod;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        TestPeasantPickup();
        TestProjectileHits();
        TestUnarmedTracker();
        TestPreviousTargetRelease();
        Console.WriteLine($"RESULT: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestPeasantPickup()
    {
        (bool Shop, bool Arrow, bool Character, bool Unarmed, bool CanPickup)[] cases =
        [
            (false, false, false, false, true),
            (false, false, false, true,  false),
            (false, false, true,  false, true),
            (false, false, true,  true,  true),
            (false, true,  false, false, false),
            (false, true,  false, true,  false),
            (false, true,  true,  false, false),
            (false, true,  true,  true,  false),
            (true,  false, false, false, true),
            (true,  false, false, true,  true),
            (true,  false, true,  false, true),
            (true,  false, true,  true,  true),
            (true,  true,  false, false, true),
            (true,  true,  false, true,  true),
            (true,  true,  true,  false, true),
            (true,  true,  true,  true,  true),
        ];
        foreach (var (shop, arrow, character, unarmed, canPickup) in cases)
            Check(JavelinPickupPolicy.CanPeasantPickupJavelin(shop, arrow, character, unarmed) == canPickup,
                $"Pickup: shop={shop}, arrow={arrow}, character={character}, unarmed={unarmed}, expected={canPickup}");
    }

    private static void TestProjectileHits()
    {
        (bool Tool, bool HasHit, bool Active, bool Block, bool Mark)[] cases =
        [
            (false, false, false, false, false),
            (false, false, true,  false, false),
            (false, true,  false, false, false),
            (false, true,  true,  false, false),
            (true,  false, false, true,  true),
            (true,  false, true,  false, false),
            (true,  true,  false, true,  true),
            (true,  true,  true,  true,  false),
        ];
        foreach (var (tool, hasHit, active, block, mark) in cases)
        {
            Check(JavelinPickupPolicy.ShouldBlockDuplicateJavelinHit(tool, hasHit, active) == block,
                $"Block hit: tool={tool}, hasHit={hasHit}, active={active}, expected={block}");
            Check(JavelinPickupPolicy.ShouldMarkJavelinHit(tool, active) == mark,
                $"Mark hit: tool={tool}, active={active}, expected={mark}");
        }

        bool firstHitMarked = JavelinPickupPolicy.ShouldMarkJavelinHit(hasDroppableTool: true, isActiveSelf: false);
        Check(firstHitMarked, "First hit marks the projectile after native despawn");
        Check(JavelinPickupPolicy.ShouldBlockDuplicateJavelinHit(true, firstHitMarked, true),
            "A marked javelin blocks a repeated collision even while active");
        Check(!JavelinPickupPolicy.ShouldBlockDuplicateJavelinHit(true, false, true),
            "A pooled javelin with its hit flag reset can strike again");
    }

    private static void TestUnarmedTracker()
    {
        const int first = 11;
        const int second = 12;
        var tracker = new UnarmedJavelinTracker();
        CheckUnarmed(tracker, 0, "Empty tracker");

        tracker.SyncUnarmed(first, isActiveAndEnabled: true, hasJavelin: true);
        CheckUnarmed(tracker, 0, "New recruit starts armed");
        tracker.SyncUnarmed(first, isActiveAndEnabled: true, hasJavelin: false);
        CheckUnarmed(tracker, 1, "Throwing leaves the recruit unarmed");
        tracker.SyncUnarmed(first, isActiveAndEnabled: true, hasJavelin: false);
        CheckUnarmed(tracker, 1, "Repeated sync counts the same recruit once");
        tracker.SyncUnarmed(first, isActiveAndEnabled: true, hasJavelin: true);
        CheckUnarmed(tracker, 0, "Picking up a javelin removes the unarmed recruit");
        tracker.RemoveUnarmed(first);
        CheckUnarmed(tracker, 0, "Disabling an armed recruit preserves the empty tracker");

        tracker.SyncUnarmed(first, isActiveAndEnabled: true, hasJavelin: false);
        tracker.RemoveUnarmed(first);
        CheckUnarmed(tracker, 0, "Disabling an unarmed recruit removes the entry");
        tracker.SyncUnarmed(first, isActiveAndEnabled: false, hasJavelin: false);
        CheckUnarmed(tracker, 0, "SetHasJavelin(false) cannot re-add a disabled recruit");

        tracker.SyncUnarmed(first, isActiveAndEnabled: true, hasJavelin: true);
        CheckUnarmed(tracker, 0, "OnEnable sees the pooled recruit as armed before applying save data");
        tracker.SyncUnarmed(first, isActiveAndEnabled: true, hasJavelin: false);
        CheckUnarmed(tracker, 1, "ApplyData restores the recruit as unarmed");
        tracker.SyncUnarmed(second, isActiveAndEnabled: true, hasJavelin: false);
        CheckUnarmed(tracker, 2, "Both unarmed recruits are counted");
        tracker.SyncUnarmed(first, isActiveAndEnabled: false, hasJavelin: false);
        CheckUnarmed(tracker, 1, "Inactive sync removes only the disabled recruit");
        tracker.RemoveUnarmed(second);
        CheckUnarmed(tracker, 0, "Removing the last unarmed recruit clears presence");

        tracker.SyncUnarmed(first, isActiveAndEnabled: true, hasJavelin: false);
        tracker.SyncUnarmed(second, isActiveAndEnabled: true, hasJavelin: false);
        tracker.ClearUnarmed();
        CheckUnarmed(tracker, 0, "Changing islands clears the previous island's unarmed recruits");
    }

    private static void TestPreviousTargetRelease()
    {
        (bool Previous, bool Same, bool Owned, TargetReleaseAction Expected)[] cases =
        [
            (false, false, false, TargetReleaseAction.Keep),
            (false, false, true,  TargetReleaseAction.Keep),
            (false, true,  false, TargetReleaseAction.Keep),
            (false, true,  true,  TargetReleaseAction.Keep),
            (true,  false, false, TargetReleaseAction.ClearTargetOnly),
            (true,  false, true,  TargetReleaseAction.ClearClaimAndTarget),
            (true,  true,  false, TargetReleaseAction.Keep),
            (true,  true,  true,  TargetReleaseAction.Keep),
        ];
        foreach (var (previous, same, owned, expected) in cases)
            Check(JavelinPickupPolicy.DecidePreviousTargetRelease(previous, same, owned) == expected,
                $"Release target: previous={previous}, same={same}, owned={owned}, expected={expected}");

        Check(!JavelinPickupPolicy.ShouldSkipNativeSetTarget(nextIsNull: false), "Native code sets a non-null target");
        Check(JavelinPickupPolicy.ShouldSkipNativeSetTarget(nextIsNull: true), "Null targets skip native code");

        var firstRelease = JavelinPickupPolicy.DecidePreviousTargetRelease(true, false, ownedBySelf: true);
        Check(firstRelease == TargetReleaseAction.ClearClaimAndTarget,
            "The first thrower releases its own claim before taking the second tool");
        // The first thrower's native assignment has now claimed the second thrower's previous tool.
        var secondRelease = JavelinPickupPolicy.DecidePreviousTargetRelease(true, false, ownedBySelf: false);
        Check(secondRelease == TargetReleaseAction.ClearTargetOnly,
            "The second thrower drops its reference and preserves the first thrower's new claim");
    }

    private static void CheckUnarmed(UnarmedJavelinTracker tracker, int expected, string label)
        => Check(tracker.UnarmedCount == expected && tracker.HasUnarmedJavelinThrower == (expected > 0),
            $"{label}. Expected {expected}, got {tracker.UnarmedCount}; presence={tracker.HasUnarmedJavelinThrower}");

    private static void Check(bool passed, string label)
    {
        if (passed)
        {
            _passed++;
            return;
        }

        _failed++;
        Console.Error.WriteLine($"FAIL: {label}");
    }
}

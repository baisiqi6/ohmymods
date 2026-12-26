using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal enum TargetReleaseAction
{
    Keep,
    ClearTargetOnly,
    ClearClaimAndTarget,
}

internal static class JavelinPickupPolicy
{
    private static readonly UnarmedJavelinTracker Unarmed = new();

    internal static bool ShouldBlockDuplicateJavelinHit(bool hasDroppableTool, bool hasHit, bool isActiveSelf)
        => hasDroppableTool && (hasHit || !isActiveSelf);

    internal static bool ShouldMarkJavelinHit(bool hasDroppableTool, bool isActiveSelf)
        => hasDroppableTool && !isActiveSelf;

    internal static bool CanThrowJavelin(
        bool isActiveAndEnabled,
        bool isActiveInHierarchy,
        bool hasJavelin,
        bool isGrabbed,
        bool isInert,
        bool isDead,
        bool isPetrified)
        => isActiveAndEnabled
            && isActiveInHierarchy
            && hasJavelin
            && !isGrabbed
            && !isInert
            && !isDead
            && !isPetrified;

    internal static bool ShouldClearStaleShopRefOnEnable(bool isJavelinTag, bool hasParentShop)
        => isJavelinTag && hasParentShop;

    internal static bool CanPeasantPickupJavelin(
        bool hasParentShop, bool dropperIsArrow, bool dropperIsCharacter, bool hasUnarmedJavelinThrower)
    {
        if (hasParentShop) return true;
        if (dropperIsArrow) return false;
        return dropperIsCharacter || !hasUnarmedJavelinThrower;
    }

    internal static bool HasUnarmedJavelinThrower => Unarmed.HasUnarmedJavelinThrower;
    internal static int UnarmedCount => Unarmed.UnarmedCount;

    internal static void SyncUnarmed(int instanceId, bool isActiveAndEnabled, bool hasJavelin)
        => Unarmed.SyncUnarmed(instanceId, isActiveAndEnabled, hasJavelin);

    internal static void RemoveUnarmed(int instanceId) => Unarmed.RemoveUnarmed(instanceId);

    internal static void ClearUnarmed() => Unarmed.ClearUnarmed();

    internal static TargetReleaseAction DecidePreviousTargetRelease(bool hasPrevious, bool sameAsNext, bool ownedBySelf)
    {
        if (!hasPrevious || sameAsNext) return TargetReleaseAction.Keep;
        return ownedBySelf ? TargetReleaseAction.ClearClaimAndTarget : TargetReleaseAction.ClearTargetOnly;
    }

    internal static bool ShouldSkipNativeSetTarget(bool nextIsNull) => nextIsNull;
}

internal sealed class UnarmedJavelinTracker
{
    private readonly HashSet<int> _unarmed = new();

    internal bool HasUnarmedJavelinThrower => _unarmed.Count != 0;
    internal int UnarmedCount => _unarmed.Count;

    internal void SyncUnarmed(int instanceId, bool isActiveAndEnabled, bool hasJavelin)
    {
        if (isActiveAndEnabled && !hasJavelin)
            _unarmed.Add(instanceId);
        else
            _unarmed.Remove(instanceId);
    }

    internal void RemoveUnarmed(int instanceId) => _unarmed.Remove(instanceId);

    internal void ClearUnarmed() => _unarmed.Clear();
}

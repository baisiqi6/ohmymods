using UnityEngine;

namespace KingdomEnhancedMod;

internal static class BankAssistantHotRead
{
    internal static bool Live(UnityEngine.Object value) => value != null;
    internal static bool Active(GameObject actor) => actor.activeInHierarchy;
    internal static Vector3 Position(Transform transform) => transform.position;
    internal static int InstanceId(UnityEngine.Object value) => value.GetInstanceID();
    internal static bool IsOnline() => NetworkBigBoss.IsOnline;
}

internal static class BankAssistantTeleportVisuals
{
    internal static readonly bool[] Waiting = new bool[9];
    internal static bool IsWaiting(int index) => Waiting[index];
}

internal static class BankAssistantCoordinator
{
    internal static void FaceTowards(Transform transform, float targetX)
    {
        Vector3 scale = transform.localScale;
        scale.x = MathF.Abs(scale.x) * (targetX >= transform.position.x ? 1f : -1f);
        transform.localScale = scale;
    }
}

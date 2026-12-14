using System;
using UnityEngine;

namespace KingdomEnhancedMod;

internal readonly struct CoinCourierFxHandle
{
    internal readonly int Slot;
    internal readonly long Generation;

    internal CoinCourierFxHandle(int slot, long generation)
    {
        Slot = slot;
        Generation = generation;
    }

    internal bool IsValid => Slot >= 0;
}

internal enum CoinCourierTeleportStyle { Horizontal, Vertical }
internal enum CoinCourierTeleportDirection { Departure = 0, Arrival = 1 }
internal enum CoinCourierTeleportVariant : byte { Goblin = 0, Assistant = 1 }

internal static class CoinCourierTeleportFx
{
    internal const int MaxConcurrent = 20;
    internal const float DefaultAnchorSeconds = 0.12f;
    private const float MinAnchorSeconds = 0.03f;
    internal const float MaxAnchorSeconds = 0.32f * 0.65f;

    private static readonly CoinCourierFxHandle Invalid = new(-1, 0);
    private static int _lastTickFrame = int.MinValue;

    internal static int ActiveCount => PixelFxPlayer.ActiveCount(PixelFxChannel.Teleport);

    internal static CoinCourierFxHandle Begin(Vector3 worldPosition, Color color, float scale)
        => Begin(worldPosition, color, scale, 0, 0);

    internal static CoinCourierFxHandle Begin(Vector3 worldPosition, Color color, float scale,
        int sortingLayerID, int sortingOrder)
        => Begin(worldPosition, color, scale, sortingLayerID, sortingOrder, CoinCourierTeleportStyle.Horizontal);

    internal static CoinCourierFxHandle Begin(Vector3 worldPosition, Color color, float scale,
        int sortingLayerID, int sortingOrder, CoinCourierTeleportStyle style)
        => Begin(worldPosition, color, scale, sortingLayerID, sortingOrder, style,
            CoinCourierTeleportDirection.Departure, DefaultAnchorSeconds);

    internal static CoinCourierFxHandle Begin(Vector3 worldPosition, Color color, float scale,
        int sortingLayerID, int sortingOrder, CoinCourierTeleportStyle style,
        CoinCourierTeleportDirection direction, float anchorSeconds)
        => BeginCore(worldPosition, color, scale, sortingLayerID, sortingOrder, style,
            direction, anchorSeconds, null, CoinCourierTeleportVariant.Goblin, requireBody: false);

    internal static CoinCourierFxHandle Begin(Vector3 worldPosition, Color color, float scale,
        int sortingLayerID, int sortingOrder, CoinCourierTeleportStyle style,
        CoinCourierTeleportDirection direction, float anchorSeconds, SpriteRenderer bodySource)
        => Begin(worldPosition, color, scale, sortingLayerID, sortingOrder, style,
            direction, anchorSeconds, bodySource, CoinCourierTeleportVariant.Goblin);

    internal static CoinCourierFxHandle Begin(Vector3 worldPosition, Color color, float scale,
        int sortingLayerID, int sortingOrder, CoinCourierTeleportStyle style,
        CoinCourierTeleportDirection direction, float anchorSeconds, SpriteRenderer bodySource,
        CoinCourierTeleportVariant variant = CoinCourierTeleportVariant.Goblin)
        => Begin(worldPosition, color, scale, sortingLayerID, sortingOrder, style,
            direction, anchorSeconds, bodySource, variant, null);

    internal static CoinCourierFxHandle Begin(Vector3 worldPosition, Color color, float scale,
        int sortingLayerID, int sortingOrder, CoinCourierTeleportStyle style,
        CoinCourierTeleportDirection direction, float anchorSeconds, SpriteRenderer bodySource,
        CoinCourierTeleportVariant variant, string optionalResourceFile = null)
        => BeginCore(worldPosition, color, scale, sortingLayerID, sortingOrder, style,
            direction, anchorSeconds, bodySource, variant, requireBody: true, optionalResourceFile);

    private static CoinCourierFxHandle BeginCore(Vector3 worldPosition, Color color, float scale,
        int sortingLayerID, int sortingOrder, CoinCourierTeleportStyle style,
        CoinCourierTeleportDirection direction, float anchorSeconds, SpriteRenderer bodySource,
        CoinCourierTeleportVariant variant, bool requireBody, string optionalResourceFile = null)
    {
        if (style != CoinCourierTeleportStyle.Horizontal && style != CoinCourierTeleportStyle.Vertical)
            return Invalid;
        if (direction != CoinCourierTeleportDirection.Departure && direction != CoinCourierTeleportDirection.Arrival)
            return Invalid;
        if (!float.IsFinite(anchorSeconds) || anchorSeconds < MinAnchorSeconds || anchorSeconds > MaxAnchorSeconds)
            return Invalid;
        if (!float.IsFinite(scale) || scale <= 0f) scale = 1f;

        try
        {
            if (requireBody && (bodySource == null || bodySource.sprite == null)) return Invalid;
            PixelFxKind kind;
            switch (variant)
            {
                case CoinCourierTeleportVariant.Goblin: kind = PixelFxKind.TeleportGoblin; break;
                case CoinCourierTeleportVariant.Assistant: kind = PixelFxKind.TeleportAssistant; break;
                default: return Invalid;
            }

            // Both endpoints use the variant's authored strip, with F2 centered at the reveal time.
            int layer = bodySource != null ? bodySource.gameObject.layer : 0;
            PixelFxHandle handle = PixelFxPlayer.PlayOptionalStrip(kind, optionalResourceFile, PixelFxChannel.Teleport, worldPosition,
                false, sortingLayerID, sortingOrder, layer, bodySource, alpha: color.a, scale: scale,
                anchorSeconds: anchorSeconds, replaceOldestAtCount: MaxConcurrent, skipFrame: CurrentFrame());
            return handle.IsValid ? new CoinCourierFxHandle(handle.Slot, handle.Generation) : Invalid;
        }
        catch (Exception)
        {
            return Invalid;
        }
    }

    internal static void Cancel(CoinCourierFxHandle handle)
        => PixelFxPlayer.Cancel(new PixelFxHandle(handle.Slot, handle.Generation));

    private static int CurrentFrame()
#if BIE && IL2CPP && !ANDROID
        => FrameWorldContext.FrameCount;
#elif IL2CPP
        => Il2CppFastRead.FrameCount();
#else
        => Time.frameCount;
#endif

    internal static void Tick(float gameDelta)
        => TickCore(gameDelta, CurrentFrame(), skipSameSpawnFrame: true);

    internal static void TickForFrame(float gameDelta, int frameId)
        => TickCore(gameDelta, frameId, skipSameSpawnFrame: false);

    private static void TickCore(float gameDelta, int frameId, bool skipSameSpawnFrame)
    {
        if (!(gameDelta > 0f) || !float.IsFinite(gameDelta) || frameId == _lastTickFrame) return;
        _lastTickFrame = frameId;
        PixelFxPlayer.TickChannel(PixelFxChannel.Teleport, gameDelta, skipSameSpawnFrame ? frameId : int.MinValue);
    }

    internal static void Clear() => PixelFxPlayer.ClearChannel(PixelFxChannel.Teleport);
}

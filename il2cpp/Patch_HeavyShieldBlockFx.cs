using System;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Monotonic natural-clock gate. Cancellation leaves the last accepted hit interval intact.</summary>
internal struct HeavyShieldGemPulse
{
    internal const double MinInterval = .45;
    private const double Epsilon = .000000001;

    private double _lastAccepted;
    private double _lastObserved;
    private bool _hasAccepted;
    private bool _hasObserved;

    internal bool IsActive { get; private set; }

    internal bool TryStart(double now, bool playing)
    {
        if (!Observe(now, playing) || (_hasAccepted && now - _lastAccepted + Epsilon < MinInterval))
            return false;
        _lastAccepted = now;
        _hasAccepted = true;
        IsActive = true;
        return true;
    }

    internal bool Observe(double now, bool playing)
    {
        if (!double.IsFinite(now) || now < 0d || (_hasObserved && now < _lastObserved))
        {
            Cancel();
            return false;
        }
        _lastObserved = now;
        _hasObserved = true;
        if (!playing) Cancel();
        return playing;
    }

    internal void Cancel() => IsActive = false;
}

internal sealed class HeavyShieldBlockFx
{
    private SpriteRenderer _own;
    private HeavyShieldGemPulse _pulse;
    private PixelFxHandle _handle;

    internal static HeavyShieldBlockFx TryCreate(SpriteRenderer own)
        => own == null ? null : new HeavyShieldBlockFx { _own = own };

    internal void OnBlock()
    {
        if (_own == null) return;
        if (_pulse.TryStart(AndroidUnityCompat.UnscaledSeconds(), HeavyShieldRuntime.FxAdvancing))
        {
            PixelFxPlayer.Cancel(_handle);
            _handle = default;
        }
        else if (!_pulse.IsActive) HideAndCancel();
    }

    // Sample the shield face after the owned renderer has committed its pose.
    internal void Sync(int worldFacing)
    {
        if (!_pulse.IsActive) return;
        if (!TryReadSorting(_own, out int sortingLayer, out int order, out int layer)
            || !_pulse.Observe(AndroidUnityCompat.UnscaledSeconds(), HeavyShieldRuntime.FxAdvancing))
        {
            HideAndCancel();
            return;
        }

#if IL2CPP && !ANDROID
        bool ownFlipX = Il2CppFastRead.SpriteFlipX(_own);
        float alpha = Il2CppFastRead.SpriteColor(_own).a;
#else
        bool ownFlipX = _own.flipX;
        float alpha = _own.color.a;
#endif
        if (!(alpha > 0f) || !float.IsFinite(alpha))
        {
            HideAndCancel();
            return;
        }

        Vector3 position = _own.transform.TransformPoint(new Vector3(ownFlipX ? -0.22f : 0.22f, 0.36f, 0f));
        if (_handle.IsValid)
        {
            if (!PixelFxPlayer.UpdateSlotLook(_handle, position, worldFacing < 0, sortingLayer, order, layer, _own, alpha))
                HideAndCancel();
            return;
        }

        _handle = PixelFxPlayer.Play(PixelFxKind.ShieldBlock, PixelFxChannel.Shield,
            position, worldFacing < 0, sortingLayer, order, layer, _own, alpha);
        if (!_handle.IsValid) _pulse.Cancel();
    }

    internal static void PlayBashWave(SpriteRenderer source, Vector3 carrierPos, int facing)
    {
        if (!TryReadSorting(source, out int sortingLayer, out int order, out int layer)) return;
        carrierPos.x += facing * 0.35f;
        PixelFxPlayer.Play(PixelFxKind.ShieldBashWave, PixelFxChannel.Shield,
            carrierPos, facing < 0, sortingLayer, order, layer, source);
    }

    private static bool TryReadSorting(SpriteRenderer renderer, out int sortingLayer, out int order, out int layer)
    {
        sortingLayer = order = layer = 0;
#if IL2CPP && !ANDROID
        if (!Il2CppFastRead.IsLive(renderer)) return false;
        sortingLayer = Il2CppFastRead.RendererSortingLayerID(renderer);
        order = Il2CppFastRead.RendererSortingOrder(renderer);
        layer = Il2CppFastRead.ComponentGameObjectLayer(renderer);
#else
        if (renderer == null) return false;
        sortingLayer = renderer.sortingLayerID;
        order = renderer.sortingOrder;
        layer = renderer.gameObject.layer;
#endif
        if (order < int.MaxValue) order++;
        return true;
    }

    internal void HideAndCancel()
    {
        _pulse.Cancel();
        PixelFxPlayer.Cancel(_handle);
        _handle = default;
    }

    internal void Dispose()
    {
        HideAndCancel();
        _own = null;
    }

    internal static void ClearUnused() => PixelFxPlayer.ClearChannel(PixelFxChannel.Shield);
}

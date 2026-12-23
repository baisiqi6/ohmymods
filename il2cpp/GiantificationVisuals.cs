using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class GiantificationVisuals
{
    private sealed record Proxy(SpriteRenderer Source, SpriteRenderer Output)
    {
#if ANDROID
        internal Embarkee Passenger;
#if KTC_GAME_248 || KTC_GAME_250
        internal Arrow Projectile;
#endif
        internal bool OwnsHide;
#endif
    }
    private static readonly Dictionary<int, Proxy> Proxies = new();
    private static readonly List<int> Removed = new();
    private static MaterialPropertyBlock _properties;

    internal static bool Attach(GameObject unit, SpriteRenderer source)
    {
        if (source == null) return false;
        int id = unit.GetInstanceID();
        if (Proxies.TryGetValue(id, out var existing))
        {
            if (existing.Source == source && existing.Output != null) return true;
            Detach(id);
        }

        GameObject child = null;
        Proxy proxy = null;
        try
        {
            child = new GameObject("KEM_GiantVisual");
            child.layer = source.gameObject.layer;
            child.transform.SetParent(source.transform, false);
            child.transform.localPosition = Vector3.zero;
            child.transform.localRotation = Quaternion.identity;
            proxy = new Proxy(source, child.AddComponent<SpriteRenderer>());
#if ANDROID
            proxy.Passenger = unit.GetComponent<Embarkee>();
#if KTC_GAME_248 || KTC_GAME_250
            proxy.Projectile = unit.GetComponent<Arrow>();
#endif
#endif
            Sync(proxy, GiantificationRuntime.ActiveScale);
            Proxies.Add(id, proxy);
            return true;
        }
        catch (Exception error)
        {
            Retire(proxy, child);
            GiantificationPersistence.Warn(error);
            return false;
        }
    }

    internal static void Detach(int id)
    {
        if (Proxies.Remove(id, out var proxy))
            Retire(proxy, proxy.Output != null ? proxy.Output.gameObject : null);
    }

    private static void Retire(Proxy proxy, GameObject child)
    {
        try
        {
            if (proxy?.Source == null) return;
#if ANDROID
            if (proxy.OwnsHide && !NativeHidden(proxy)) AndroidUnityCompat.Show(proxy.Source);
#else
            proxy.Source.forceRenderingOff = false;
#endif
        }
        catch (Exception error) { GiantificationPersistence.Warn(error); }
        finally
        {
            if (child != null)
            {
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }
    }

#if ANDROID
    private static bool NativeHidden(Proxy proxy)
    {
        var passenger = proxy.Passenger;
        if (passenger != null && passenger.IsEmbarked)
        {
            var boat = passenger.EmbarkableTarget;
            if (boat != null && boat.HidesUnits) return true;
        }
#if KTC_GAME_248 || KTC_GAME_250
        if (proxy.Projectile != null && proxy.Projectile._hasHit) return true;
#endif
        return false;
    }
#endif

    internal static void Clear()
    {
        Removed.Clear();
        Removed.AddRange(Proxies.Keys);
        foreach (int id in Removed) Detach(id);
        Removed.Clear();
    }

    internal static void SyncLate()
    {
        if (!GiantificationRuntime.ActiveEnabled)
        {
            if (Proxies.Count != 0) Clear();
            return;
        }
        float scale = GiantificationRuntime.ActiveScale;
        Removed.Clear();
        foreach (var pair in Proxies)
        {
            var proxy = pair.Value;
            if (proxy.Source == null || proxy.Output == null || !proxy.Source.gameObject.activeInHierarchy)
                Removed.Add(pair.Key);
            else
            {
                try { Sync(proxy, scale); }
                catch (Exception error)
                {
                    Removed.Add(pair.Key);
                    GiantificationPersistence.Warn(error);
                }
            }
        }
        foreach (int id in Removed) Detach(id);
        Removed.Clear();
    }

    private static void Sync(Proxy proxy, float scale)
    {
        var source = proxy.Source;
        var child = proxy.Output;
        var transform = child.transform;
        var (x, y) = GiantificationPolicy.ComputeProxyScale(scale, source.transform.localScale.y);
        transform.localScale = new Vector3(x, y, 1f);
#if !ANDROID
        child.enabled = source.enabled;
#endif
        child.sprite = source.sprite;
        child.sharedMaterial = source.sharedMaterial;
        child.color = source.color;
        child.flipX = source.flipX;
#if !ANDROID
        child.flipY = source.flipY;
        child.maskInteraction = source.maskInteraction;
#endif
        child.sortingLayerID = source.sortingLayerID;
        child.sortingOrder = source.sortingOrder;
        _properties ??= new MaterialPropertyBlock();
        source.GetPropertyBlock(_properties);
        child.SetPropertyBlock(_properties);
#if ANDROID
        if (NativeHidden(proxy))
        {
            proxy.OwnsHide = false;
            child.enabled = false;
            return;
        }
        if (source.enabled)
        {
            proxy.OwnsHide = true;
            AndroidUnityCompat.Hide(source);
        }
        child.enabled = proxy.OwnsHide;
#else
        source.forceRenderingOff = true;
#endif
    }
}

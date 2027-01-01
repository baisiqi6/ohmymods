#if !ZHUGE_CORE_ONLY
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

// Called by the shared world tick, Payable owner and Patch_ZhugeHooks.
internal static class ZhugeEastWindRuntime
{
    private struct FireCapture
    {
        internal IntPtr Source;
        internal int Frame, ActiveBefore;
        internal GameObject Prefab, EnabledCandidate;
        internal Pool Pool;
        internal Vector3 Position;
    }

    private struct FireJob
    {
        internal GameObject Prefab;
        internal Vector3 Position;
        internal float NextCenterX;
        internal double Due;
    }

    private struct FireFx
    {
        internal SpriteRenderer Renderer;
        internal double Started;
        internal int LastFrame;
    }

    private static readonly Stack<FireCapture> Captures = new();
    private static readonly Queue<FireJob> Jobs = new(ZhugeFireExtension.QueueCapacity);
    private static readonly List<FireFx> Effects = new(ZhugeFireExtension.QueueCapacity);
    private static readonly ZhugeGeneratedFireMarks Generated = new();
    private static ZhugeEastWindPolicy _wind = new();
    private static ZhugeCampaignRecord _record;
    private static int _reign = -1;
    private static int _land = -1;
    private static IntPtr _gamePtr, _worldPtr, _layerPtr;
    private static World _world;
    private static Transform _layer;
    private static float _campfireX;
    private static bool _spawningExtension;
    private static readonly ZhugeFaultGate Faults = new();
    private static float _nextSkySearchAt;
#if BIE || (ANDROID && IL2CPP)
    private static double _clientFxClock;
#endif
    private static Constellation _nativeConstellation;
    private static SpriteRenderer _dipper;
    private static int _dipperFrame = -1;

    internal static bool EastWindActive =>
#if BIE || (ANDROID && IL2CPP)
        ZhugeNetwork.IsOnlineClient ? ZhugeRuntime.ClientEastWindActive :
#endif
        _wind.EastWindActive;
    internal static float Elapsed => _wind.Elapsed;
    internal static bool Engaged => _wind.Engaged;
    internal static bool ShowDipper => _wind.ShowDipper;

    internal static bool CanPray(in ZhugeWorldTimeSnapshot snapshot)
        => TryBindWorld(snapshot) && _wind.CanPray(_record, _reign, snapshot);

    internal static bool TryPray(in ZhugeWorldTimeSnapshot snapshot, int paidCoins)
        => TryBindWorld(snapshot) && _wind.TryPray(_record, _reign, snapshot, paidCoins);

    internal static int AltarFrame(in ZhugeWorldTimeSnapshot snapshot, float visualSeconds)
    {
        if (!TryBindWorld(snapshot)) return 0;
        return ZhugeStargazeAltar.Frame(_wind.CanPray(_record, _reign, snapshot), _wind.Engaged,
            ZhugeEastWindPolicy.PrayerCoolingDown(_record, _reign, snapshot.AbsGameHours), visualSeconds);
    }

    internal static void Tick(in ZhugeWorldTimeSnapshot snapshot)
    {
        try
        {
            if (!TryBindWorld(snapshot))
            {
                if (_record != null) Reset();
                return;
            }

            _campfireX = snapshot.CampfireX;
            bool bloodMoonTriggered = _wind.Tick(_record, _reign, snapshot);
#if BIE || (ANDROID && IL2CPP)
            if (bloodMoonTriggered) ZhugeNetwork.NotifyHostDirty();
#endif
            if (snapshot.IsPlaying) UpdateDipperView(_wind.ShowDipper, _wind.Elapsed);
            double now = Time.timeAsDouble;
            UpdateEffects(now);
            if (!EastWindActive) Jobs.Clear();
            while (Jobs.Count > 0 && Jobs.Peek().Due <= now)
                SpawnExtension(Jobs.Dequeue());
        }
        catch (Exception error) { Warn("Tick", error); }
    }

    private static bool TryBindWorld(in ZhugeWorldTimeSnapshot snapshot)
    {
        if (!snapshot.InPlayableWorld || snapshot.IsChallenge || !snapshot.HasWorldAuth
            || !ZhugePersistence.TryGetCurrentLiveRecord(out var record, out _, out _, out int reign)) return false;

        var managers = Managers.Inst;
        var game = managers != null ? managers.game : null;
        var world = managers != null ? managers.world : null;
        var layer = world != null ? world.gameLayer : null;
        if (game == null || world == null || layer == null || game.currentLand != snapshot.CurrentLand) return false;

        if (game.Pointer == _gamePtr && world.Pointer == _worldPtr && layer.Pointer == _layerPtr
            && game.currentLand == _land && ReferenceEquals(record, _record) && reign == _reign) return true;

        Reset();
        _record = record;
        _reign = reign;
        _land = game.currentLand;
        _gamePtr = game.Pointer;
        _worldPtr = world.Pointer;
        _layerPtr = layer.Pointer;
        _world = world;
        _layer = layer;
        return true;
    }

    internal static void Reset()
    {
        _wind = new ZhugeEastWindPolicy();
        _record = null;
        _reign = _land = -1;
        _gamePtr = _worldPtr = _layerPtr = IntPtr.Zero;
        _world = null;
        _layer = null;
        ClearVisuals();
        Jobs.Clear();
        Captures.Clear();
        Generated.Clear();
    }

    private static void ClearVisuals()
    {
        _nextSkySearchAt = 0f;
        _nativeConstellation = null;
        _dipperFrame = -1;
        if (_dipper != null)
        {
            ZhugeVisuals.SetEnabled(_dipper, false);
            Object.Destroy(_dipper.gameObject);
        }
        _dipper = null;
        for (int i = 0; i < Effects.Count; i++) DestroyEffect(Effects[i].Renderer);
        Effects.Clear();
    }

#if BIE || (ANDROID && IL2CPP)
    internal static void ClearClientVisuals()
    {
        ClearVisuals();
        _clientFxClock = 0d;
    }

    internal static void TickClient(Transform layer, SpriteRenderer reference, bool playing, bool showDipper,
        float elapsed, float dt, ZhugeSync.Engine sync)
    {
        UpdateDipperView(showDipper, elapsed);
        if (!playing)
        {
            while (sync.TryDequeueFx(out _)) { }
            return;
        }
        _clientFxClock += dt;
        UpdateEffects(_clientFxClock);
        while (sync.TryDequeueFx(out var fx))
            CreateFireFx(layer, reference, reference != null ? reference.gameObject.layer : layer.gameObject.layer,
                new Vector3(fx.X, fx.Y, fx.Z), fx.Direction == 0, _clientFxClock);
    }
#endif

    private static void UpdateDipperView(bool showDipper, float elapsed)
    {
        if (_dipper == null && showDipper && Time.unscaledTime >= _nextSkySearchAt)
        {
            _nextSkySearchAt = Time.unscaledTime + 0.5f;
            var stars = Object.FindObjectOfType<Stars>();
            if (stars != null && stars.isActiveAndEnabled) BindSky(stars);
        }
        if (_dipper == null) return;
        if (!showDipper)
        {
            ZhugeVisuals.SetEnabled(_dipper, false);
            return;
        }

        int frame = ZhugeEastWindPolicy.DipperFrameFor(elapsed);
        if (_dipperFrame != frame)
        {
            _dipperFrame = frame;
            _dipper.sprite = ZhugeVisuals.BigDipper(frame);
        }
        // The vanilla renderer tops out near 0.8. Map the native sky fade to our daylight floor and night peak.
        float nativeAlpha = _nativeConstellation != null ? _nativeConstellation._currentAlpha : 0f;
        float skyAlpha = Mathf.Lerp(0.65f, 0.92f, Mathf.Clamp01(nativeAlpha / 0.8f));
        ZhugeVisuals.SetColor(_dipper, new Color(1f, 1f, 1f, ZhugeEastWindPolicy.DipperAlphaFor(elapsed, skyAlpha)));
        ZhugeVisuals.SetEnabled(_dipper, _dipper.sprite != null);
    }

    private static void BindSky(Stars stars)
    {
        _nativeConstellation = stars._constellation;
        if (_nativeConstellation == null) return;

        SpriteRenderer reference = null;
        var sprites = _nativeConstellation._constellationSprites;
        for (int i = 0; sprites != null && i < sprites.Length; i++)
        {
            if (sprites[i] == null) continue;
            reference = sprites[i];
            if (reference.enabled) break;
        }
        if (reference == null) return;

        var view = new GameObject("KEM_ZhugeBigDipper");
        view.layer = reference.gameObject.layer;
        view.transform.SetParent(stars.transform.parent, false);
        ZhugeVisuals.SetPosition(view.transform, reference.transform.position);
        view.transform.rotation = reference.transform.rotation;
        _dipper = view.AddComponent<SpriteRenderer>();
        _dipperFrame = -1;
        _dipper.sortingLayerID = reference.sortingLayerID;
        _dipper.sortingOrder = reference.sortingOrder;
        ZhugeVisuals.SetEnabled(_dipper, false);
    }

    private static bool CanExtend()
        => !_spawningExtension && EastWindActive && _world != null && _layer != null
            && !IslandSaveData.isSavingGame && NetworkBigBoss.HasWorldAuth;

    private static bool SameWorldNow()
    {
        var managers = Managers.Inst;
        var game = managers != null ? managers.game : null;
        var world = managers != null ? managers.world : null;
        var layer = world != null ? world.gameLayer : null;
        return game != null && world != null && layer != null && (game.state == Game.State.Playing
#if BIE || (ANDROID && IL2CPP)
            || ZhugeNetwork.RemoteMenuOpen(game)
#endif
            )
            && game.currentLand == _land && game.Pointer == _gamePtr
            && world.Pointer == _worldPtr && layer.Pointer == _layerPtr;
    }

    internal static void BeginOilBarrelHit(OilBarrel barrel, bool physicalHit)
    {
        try
        {
            if (!physicalHit || !CanExtend() || barrel == null || barrel._state != Launchable.State.Launched
                || barrel._ghost || barrel._launchedByEnemies || barrel.damagingAreaPrefab == null) return;

            Vector3 position = barrel.transform.position;
            position.y = 0.73f;
            position.z = -0.5f;
            BeginCapture(barrel.Pointer, barrel.damagingAreaPrefab, position);
        }
        catch (Exception error) { Warn("BeginOilBarrelHit", error); }
    }

    internal static void EndOilBarrelHit(OilBarrel barrel)
    {
        if (barrel != null) EndCapture(barrel.Pointer);
    }

    internal static void BeginExternalFire(IntPtr source, GameObject prefab, Vector3 position)
    {
        if (source != IntPtr.Zero && prefab != null && CanExtend()) BeginCapture(source, prefab, position);
    }

    internal static void EndExternalFire(IntPtr source)
    {
        if (source != IntPtr.Zero) EndCapture(source);
    }

    internal static void BeginSpilledOilIgnite(SpilledOilPool pool)
    {
        try
        {
            if (!CanExtend() || pool == null || pool._ignited || pool._ignitedOilPoolPrefab == null) return;

            Vector3 position = pool.transform.position;
            position.z -= 0.1f;
            BeginCapture(pool.Pointer, pool._ignitedOilPoolPrefab, position);
        }
        catch (Exception error) { Warn("BeginSpilledOilIgnite", error); }
    }

    internal static void EndSpilledOilIgnite(SpilledOilPool pool)
    {
        if (pool != null) EndCapture(pool.Pointer);
    }

    private static void BeginCapture(IntPtr source, GameObject prefab, Vector3 position)
    {
        if (!SameWorldNow()) return;
        var resolved = BiomeData.GetAssetSwap(prefab);
        var pool = resolved != null ? Pool.GetPoolFromPrefabAsset(resolved) : null;
        if (pool == null) return;
        if (Captures.Count > 0 && Captures.Peek().Frame != Time.frameCount) Captures.Clear();

        Captures.Push(new FireCapture
        {
            Source = source,
            Frame = Time.frameCount,
            ActiveBefore = pool._activeCache.Count,
            Prefab = prefab,
            Pool = pool,
            Position = position,
        });
    }

    internal static void OnDamagingAreaEnabled(DamagingArea area)
    {
        if (_spawningExtension || Captures.Count == 0 || area == null) return;
        try
        {
            FireCapture capture = Captures.Peek();
            if (capture.Frame != Time.frameCount) return;
            GameObject candidate = area.gameObject;
            Vector3 position = candidate.transform.position;
            if (!ZhugeTimeMath.NearZero(position.x - capture.Position.x)
                || Generated.Contains(candidate.Pointer, position.x, position.y, capture.Frame)) return;

            // The pool adds its origin entry after SetActive has called OnEnable. Verify ownership in EndCapture.
            Captures.Pop();
            capture.EnabledCandidate = candidate;
            Captures.Push(capture);
        }
        catch (Exception error) { Warn("OnDamagingAreaEnabled", error); }
    }

    private static void EndCapture(IntPtr source)
    {
        if (Captures.Count == 0 || Captures.Peek().Source != source) return;
        FireCapture capture = Captures.Pop();
        try
        {
            if (capture.Frame != Time.frameCount || !CanExtend() || Jobs.Count >= ZhugeFireExtension.QueueCapacity
                || !SameWorldNow() || capture.Pool == null) return;

            GameObject original = ResolveOriginal(capture);
            if (original == null) return;
            Vector3 origin = original.transform.position;
            if (Generated.Contains(original.Pointer, origin.x, origin.y, capture.Frame)) return;

            if (!TryReadCollider(original, origin, useAuthoredBox: false, out Vector3 center, out float width)
                && !TryReadCollider(capture.Pool.prefab, origin, useAuthoredBox: true, out center, out width)) return;
            if (!ZhugeFireExtension.TryPlan(center.x, width, _campfireX, out int dir, out float nextCenter)) return;

            Vector3 nextPosition = origin;
            nextPosition.x = nextCenter - (center.x - origin.x);
            double now = Time.timeAsDouble;
            Jobs.Enqueue(new FireJob
            {
                Prefab = capture.Prefab,
                Position = nextPosition,
                NextCenterX = nextCenter,
                Due = now + ZhugeFireExtension.DelaySeconds,
            });
            ShowFireFx(original, center, dir, now);
        }
        catch (Exception error) { Warn("EndCapture", error); }
    }

    private static GameObject ResolveOriginal(in FireCapture capture)
    {
        var active = capture.Pool._activeCache;
        GameObject candidate = capture.EnabledCandidate;
        if (candidate != null && capture.Pool.GetIndex(candidate) >= capture.ActiveBefore)
        {
            Pool origin = Pool.GetPoolFromPrefabInstance(candidate);
            if (origin != null && origin.Pointer == capture.Pool.Pointer) return candidate;
        }

        // Some fire prefabs do not issue the DamagingArea hook. The native pool appends its spawned instance.
        for (int i = active.Count - 1; i >= capture.ActiveBefore; i--)
        {
            GameObject item = active[i];
            if (item != null && item.activeInHierarchy
                && ZhugeTimeMath.NearZero(item.transform.position.x - capture.Position.x)) return item;
        }
        return null;
    }

    private static bool TryReadCollider(GameObject root, Vector3 origin, bool useAuthoredBox,
        out Vector3 center, out float width)
    {
        center = origin;
        width = 0f;
        if (root == null) return false;
        var collider = root.GetComponentInChildren<Collider2D>(true);
        if (collider == null) return false;
        Bounds bounds = collider.bounds;
        width = bounds.size.x;
        if (width > 0f && float.IsFinite(width))
        {
            center = origin + (bounds.center - root.transform.position);
            return true;
        }

        if (!useAuthoredBox) return false;
        // Asset colliders can return empty bounds before activation. Use the box's authored world dimensions.
#if IL2CPP
        var box = collider.TryCast<BoxCollider2D>();
#else
        var box = collider as BoxCollider2D;
#endif
        if (box == null) return false;
        var size = box.size;
        var offset = box.offset;
        var tr = box.transform;
        width = MathF.Abs(tr.TransformVector(new Vector3(size.x, 0f, 0f)).x)
            + MathF.Abs(tr.TransformVector(new Vector3(0f, size.y, 0f)).x);
        center = origin + (tr.TransformPoint(new Vector3(offset.x, offset.y, 0f)) - root.transform.position);
        return width > 0f && float.IsFinite(width);
    }

    private static void SpawnExtension(FireJob job)
    {
        if (!CanExtend() || !SameWorldNow() || job.Prefab == null
            || !_world.IsWithinStrictBounds(job.NextCenterX) || !_world.IsWithinStrictBounds(job.Position.x)) return;
        _spawningExtension = true;
        try
        {
            var fire = Pool.SpawnGO(job.Prefab, job.Position, Quaternion.identity);
            if (fire == null) return;
            Vector3 position = fire.transform.position;
            Generated.Add(fire.Pointer, position.x, position.y, Time.frameCount);
        }
        finally
        {
            _spawningExtension = false;
        }
    }

    private static void ShowFireFx(GameObject original, Vector3 center, int dir, double now)
    {
        bool created = CreateFireFx(_layer, original.GetComponentInChildren<SpriteRenderer>(), original.layer,
            center, dir < 0, now);
#if BIE || (ANDROID && IL2CPP)
        if (created) ZhugeNetwork.BroadcastEastWindFx(center.x, center.y, center.z, dir);
#endif
    }

    private static bool CreateFireFx(Transform layer, SpriteRenderer reference, int renderLayer,
        Vector3 center, bool facingLeft, double now)
    {
        if (Effects.Count >= ZhugeFireExtension.QueueCapacity) return false;
        var sprite = ZhugeVisuals.EastWindFx(0);
        if (sprite == null) return false;
        var root = new GameObject("KEM_ZhugeEastWindFx");
        root.layer = renderLayer;
        root.transform.SetParent(layer, false);
        ZhugeVisuals.SetPosition(root.transform, center);
        var renderer = root.AddComponent<SpriteRenderer>();
        ZhugeVisuals.ApplyAppearance(renderer, reference, 1);
        ZhugeVisuals.SetFlipX(renderer, facingLeft);
        renderer.sprite = sprite;
        Effects.Add(new FireFx { Renderer = renderer, Started = now, LastFrame = 0 });
        return true;
    }

    private static void UpdateEffects(double now)
    {
        for (int i = Effects.Count - 1; i >= 0; i--)
        {
            FireFx effect = Effects[i];
            float elapsed = (float)(now - effect.Started);
            if (effect.Renderer == null || elapsed >= ZhugeEastWindFx.Duration)
            {
                DestroyEffect(effect.Renderer);
                Effects.RemoveAt(i);
                continue;
            }
            int frame = ZhugeEastWindFx.Frame(elapsed);
            if (frame == effect.LastFrame) continue;
            effect.Renderer.sprite = ZhugeVisuals.EastWindFx(frame);
            effect.LastFrame = frame;
            Effects[i] = effect;
        }
    }

    private static void DestroyEffect(SpriteRenderer renderer)
    {
        if (renderer == null) return;
        ZhugeVisuals.SetEnabled(renderer, false);
        Object.Destroy(renderer.gameObject);
    }

    private static void Warn(string stage, Exception error)
    {
        if (!Faults.TryBeginLog(stage, error)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[ZhugeEastWind] " + ZhugeDiagnostics.FormatException(stage, error)); }
        catch (Exception) { }
    }
}
#endif

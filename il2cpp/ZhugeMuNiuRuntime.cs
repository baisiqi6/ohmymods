#if !ZHUGE_CORE_ONLY
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class ZhugeMuNiuRuntime
{
    private const float FarmScanInterval = 0.8f;
    private const float ThreatScanInterval = 0.18f;
    private const float ThreatRange = 6f;
    private const float DustInterval = 0.09f;
    private const float DustGravity = -4.2f;
    private const float OrphanGraceSeconds = 15f;

    private struct DustGrain
    {
        internal SpriteRenderer Renderer;
        internal Transform Transform;
        internal Vector3 Position;
        internal Vector2 Velocity;
        internal Color Tint;
        internal float Lifetime;
        internal float Remaining;
    }

    private sealed class Crew
    {
        internal Farmhouse Farm;
        internal Farmland Field;
        internal SpriteRenderer Renderer;
        internal SpriteRenderer Reference;
        internal ZhugeMuNiuBehavior Behavior;
        internal readonly DustGrain[] Dust = new DustGrain[6];
        internal float DustCooldown;
        internal float OrphanSeconds;
        internal float RestX;
        internal float X => Behavior.X;
    }

    private static readonly Dictionary<int, Crew> Crews = new();
    private static readonly List<int> Removed = new();
    private static readonly List<float> Threats = new();
    private static readonly List<float> SameSideXs = new();
    private static readonly System.Random DustRandom = new();
    private static Kingdom _kingdom;
    private static Transform _layer;
    private static float _clock, _nextScan, _nextThreatScan;

    internal static int ModifyMaxFarmlands(Farmhouse farm, int nativeMax, bool featureActive)
        => farm != null ? ZhugeMuNiuPolicy.MaxFarmlands(farm.level, farm.maxFarmlands, nativeMax, featureActive) : nativeMax;

    internal static void OnFarmlandBecomeChild(Farmland farmland, Kingdom kingdom, bool featureActive)
    {
        if (!featureActive || farmland == null || kingdom == null || !NetworkBigBoss.HasWorldAuth || NetworkBigBoss.IsOnline)
            return;
        var world = Managers.Inst?.world;
        var layer = world != null ? world.gameLayer : null;
        if (layer == null || world.IsWinter) return;
        ObserveWorld(layer, kingdom);
        if (ReserveField(farmland.farmhouse, FarmerStatueActive())) kingdom.ReassignFarms();
    }

    internal static bool IsMuNiuFarmland(Farmland farmland)
    {
        if (Crews.Count == 0 || farmland == null || !farmland.farmable) return false;
        Farmhouse farm = farmland.farmhouse;
        return farm != null && Crews.TryGetValue(farm.GetInstanceID(), out Crew crew)
            && crew.Farm == farm && crew.Field == farmland;
    }

    internal static void OnPreReassignFarms(Kingdom kingdom, List<Farmland> tempRemoved)
    {
        if (kingdom == null || kingdom != _kingdom || kingdom.Farmlands == null || tempRemoved == null) return;
        foreach (Crew crew in Crews.Values)
        {
            Farmland field = crew.Field;
            if (FieldBelongsTo(field, crew.Farm) && kingdom.Farmlands.Remove(field)) tempRemoved.Add(field);
        }
    }

    internal static void OnPostReassignFarms(Kingdom kingdom, List<Farmland> tempRemoved)
    {
        if (kingdom == null || kingdom.Farmlands == null || tempRemoved == null) return;
        foreach (Farmland field in tempRemoved)
        {
            if (field != null && field.farmable && field.farmhouse != null && field.gameObject.activeInHierarchy)
                kingdom.Farmlands.Add(field);
        }
        tempRemoved.Clear();
    }

    internal static Farmland FilterClosestFarmland(Kingdom kingdom, float testX, Farmland vanillaResult)
    {
        if (kingdom == null || kingdom != _kingdom || !IsMuNiuFarmland(vanillaResult)) return vanillaResult;
        Farmland best = null;
        float nearest = float.PositiveInfinity;
        foreach (Farmland farmland in kingdom.Farmlands)
        {
            if (farmland == null || !ZhugeMuNiuPolicy.CanUseOrdinaryField(farmland.farmable, IsMuNiuFarmland(farmland))) continue;
            float distance = MathF.Abs(farmland.transform.position.x - testX);
            if (distance < nearest)
            {
                best = farmland;
                nearest = distance;
            }
        }
        return best;
    }

    internal static int OnBeforeReceiveFarming(Farmland farmland)
        => IsMuNiuFarmland(farmland) && NetworkBigBoss.HasWorldAuth && !NetworkBigBoss.IsOnline
            ? farmland.currentFarmPoints : -1;

    internal static void OnAfterReceiveFarming(Farmland farmland, int prevPoints)
    {
        if (prevPoints < 0 || !IsMuNiuFarmland(farmland) || !NetworkBigBoss.HasWorldAuth || NetworkBigBoss.IsOnline
            || farmland.backgroundRenderer == null) return;
        int count = ZhugeMuNiuPolicy.BonusCoins(prevPoints, farmland.currentFarmPoints, farmland.farmPoints, false);
        if (count == 0) return;
        count = ZhugeMuNiuPolicy.BonusCoins(prevPoints, farmland.currentFarmPoints, farmland.farmPoints,
            UnityEngine.Random.Range(0, 2) == 1);
        var dropper = farmland.backgroundRenderer.gameObject;
        for (int i = 0; i < count; i++)
        {
            Vector2 force = new(UnityEngine.Random.Range(-farmland.coinDropForce.x, farmland.coinDropForce.x), farmland.coinDropForce.y);
            Vector2 offset = new(UnityEngine.Random.Range(-1f, 1f), 0.875f);
            Vector3 position = farmland.transform.position + new Vector3(offset.x, offset.y, 0f);
            var coin = CurrencyManagerExt.SpawnCurrency(farmland.yieldCurrencyType, position, Quaternion.identity, null);
            if (coin != null) coin.Drop(dropper, force, offset, PickUpPolicy.Nobody);
        }
        if (Crews.TryGetValue(farmland.farmhouse.GetInstanceID(), out Crew crew) && crew.Field == farmland)
            crew.Behavior.MarkHarvest();
    }

    internal static void Tick(in ZhugeWorldTimeSnapshot snap, Transform layer, Kingdom kingdom, bool enabledAndUnlocked)
    {
        if (!enabledAndUnlocked || !snap.InPlayableWorld || !snap.HasWorldAuth || snap.IsOnline
            || kingdom == null || layer == null || !layer.gameObject.activeInHierarchy)
        {
            bool disabledMidGame = !enabledAndUnlocked && snap.InPlayableWorld && snap.HasWorldAuth && !snap.IsOnline
                && _kingdom != null && kingdom == _kingdom && layer != null && _layer == layer && layer.gameObject.activeInHierarchy;
            Clear(disabledMidGame ? "feature-disabled" : "context-inactive", unlinkOnDisable: disabledMidGame);
            return;
        }
        ObserveWorld(layer, kingdom);
        if (snap.IsSaving || !snap.IsPlaying || !float.IsFinite(snap.DeltaTime) || snap.DeltaTime <= 0f) return;
        float dt = MathF.Min(snap.DeltaTime, 0.1f);
        _clock += dt;
        bool reassign = false;

        bool scanned = false;
        if (_clock >= _nextScan && !snap.IsWinter)
        {
            scanned = true;
            _nextScan = _clock + FarmScanInterval;
            bool statue = FarmerStatueActive();
            var farms = kingdom.GetFarmHouses();
            if (farms != null)
                foreach (Farmhouse farm in farms) reassign |= ReserveField(farm, statue);
        }
        if (Crews.Count > 0 && _clock >= _nextThreatScan)
        {
            _nextThreatScan = _clock + ThreatScanInterval;
            ZhugeLiumaRuntime.ReadThreats(layer, Threats);
        }

        foreach (var pair in Crews)
        {
            Crew crew = pair.Value;
            Farmhouse farm = crew.Farm;
            if (!FarmAvailable(farm))
            {
                reassign |= ForgetField(crew);
                Removed.Add(pair.Key);
                DestroyVisual(crew);
                continue;
            }

            Farmland field = crew.Field;
            if (FieldBelongsTo(field, farm))
            {
                bool overLimit = !snap.IsWinter && farm.HasTooManyFarmlands();
                var release = ZhugeMuNiuPolicy.Release(true, snap.IsWinter, overLimit, field.child == null);
                if (release != ZhugeMuNiuRelease.Keep)
                {
                    ForgetField(crew);
                    if (release == ZhugeMuNiuRelease.Unlink && NetworkBigBoss.HasWorldAuth
                        && ZhugeMuNiuPolicy.IsExpanded(farm.farmlands.Count, NativeMax(farm, FarmerStatueActive())))
                        field.Unlink();
                    else reassign = true;
                }
            }
            else reassign |= ForgetField(crew);

            if (crew.Field != null || snap.IsWinter) crew.OrphanSeconds = 0f;
            else
            {
                crew.OrphanSeconds += dt;
                if (scanned && crew.Behavior.Phase == ZhugeMuNiuPhase.RestAtHome && crew.OrphanSeconds >= OrphanGraceSeconds)
                {
                    Removed.Add(pair.Key);
                    DestroyVisual(crew);
                    continue;
                }
            }
            UpdateCrew(crew, in snap, dt);
        }
        foreach (int key in Removed) Crews.Remove(key);
        Removed.Clear();
        if (reassign) kingdom.ReassignFarms();
    }

    private static void UpdateCrew(Crew crew, in ZhugeWorldTimeSnapshot snap, float dt)
    {
        var field = crew.Field;
        float farmX = crew.Farm.transform.position.x;
        float tileX = field != null ? field.transform.position.x : crew.RestX;
        float minEdge = tileX;
        float maxEdge = tileX;
        bool work = field != null && float.IsFinite(farmX) && float.IsFinite(tileX) && tileX != farmX
            && ZhugeMuNiuPolicy.CanPlow(snap.IsDaytime && !snap.IsNight, snap.IsWinter, snap.IsRedMoon,
                snap.CurrentHour, snap.DayEndHour, false);
        if (work)
        {
            SameSideXs.Clear();
            float side = tileX - farmX;
            var fields = crew.Farm.farmlands;
            for (int i = 0; fields != null && i < fields.Count; i++)
            {
                var candidate = fields[i];
                if (!FieldBelongsTo(candidate, crew.Farm)) continue;
                float x = candidate.transform.position.x;
                if (float.IsFinite(x) && (x - farmX) * side > 0f) SameSideXs.Add(x);
            }
            (minEdge, maxEdge) = ZhugeMuNiuPolicy.ComputePatrolBounds(farmX, tileX, SameSideXs);
            work = !EnemyNearbySpan(minEdge, maxEdge, crew.X);
        }

        bool cultivate = crew.Behavior.Advance(dt, work, farmX, crew.RestX, minEdge, maxEdge);
        if (cultivate && NetworkBigBoss.HasWorldAuth && FieldBelongsTo(field, crew.Farm)) field.ReceiveFarming();

        if (crew.Renderer == null)
        {
            var root = new GameObject("KEM_ZhugeMuNiu");
            root.transform.SetParent(_layer, false);
            crew.Renderer = root.AddComponent<SpriteRenderer>();
            crew.Reference = field != null && field.backgroundRenderer != null ? field.backgroundRenderer
                : ZhugeVisuals.FindReferenceRenderer(_layer, crew.Farm);
            ZhugeVisuals.ApplyAppearance(crew.Renderer, crew.Reference, 2);
        }
        int frame = ZhugeMuNiuBehavior.FrameFor(in crew.Behavior, _clock);
        var sprite = ZhugeVisuals.MuNiu(frame);
        if (crew.Renderer.sprite != sprite) crew.Renderer.sprite = sprite;
        ZhugeVisuals.SetEnabled(crew.Renderer, sprite != null);
        ZhugeVisuals.SetFlipX(crew.Renderer, !crew.Behavior.FacingRight);
        ZhugeVisuals.SetPosition(crew.Renderer.transform, new Vector3(crew.X, snap.GroundTopY, snap.LayerZ));
        UpdateDust(crew, in snap, dt);
    }

    private static void UpdateDust(Crew crew, in ZhugeWorldTimeSnapshot snap, float dt)
    {
        int free = -1;
        for (int i = 0; i < crew.Dust.Length; i++)
        {
            ref DustGrain grain = ref crew.Dust[i];
            if (grain.Remaining > 0f)
            {
                grain.Remaining -= dt;
                if (grain.Remaining <= 0f) ZhugeVisuals.SetEnabled(grain.Renderer, false);
                else
                {
                    grain.Position.x += grain.Velocity.x * dt;
                    grain.Position.y = MathF.Max(snap.GroundTopY,
                        grain.Position.y + (grain.Velocity.y + DustGravity * dt * 0.5f) * dt);
                    grain.Velocity.y += DustGravity * dt;
                    ZhugeVisuals.SetPosition(grain.Transform, grain.Position);
                    Color tint = grain.Tint;
                    tint.a *= grain.Remaining / grain.Lifetime;
                    ZhugeVisuals.SetColor(grain.Renderer, tint);
                    continue;
                }
            }
            if (free < 0) free = i;
        }

        if (!ZhugeMuNiuBehavior.EmitsDust(in crew.Behavior))
        {
            crew.DustCooldown = 0f;
            return;
        }
        crew.DustCooldown -= dt;
        if (crew.DustCooldown > 0f || free < 0) return;
        crew.DustCooldown = MathF.Max(0f, crew.DustCooldown + DustInterval);
        SpawnDust(ref crew.Dust[free], crew, in snap);
    }

    private static void SpawnDust(ref DustGrain grain, Crew crew, in ZhugeWorldTimeSnapshot snap)
    {
        var sprite = ZhugeVisuals.MuNiuClod();
        if (sprite == null) return;
        if (grain.Renderer == null)
        {
            var root = new GameObject("KEM_ZhugeMuNiuClod");
            grain.Transform = root.transform;
            grain.Transform.SetParent(_layer, false);
            grain.Renderer = root.AddComponent<SpriteRenderer>();
            ZhugeVisuals.ApplyAppearance(grain.Renderer, crew.Reference, 3);
        }

        float direction = crew.Behavior.FacingRight ? 1f : -1f;
        float variation = (float)DustRandom.NextDouble();
        grain.Lifetime = grain.Remaining = 0.28f + 0.12f * variation;
        grain.Position = new Vector3(crew.X - direction * 0.22f, snap.GroundTopY + 0.02f, snap.LayerZ);
        grain.Velocity = new Vector2(-direction * (0.18f + variation * 0.32f), 0.41f + variation * 0.35f);
        grain.Tint = DustRandom.Next(3) switch
        {
            0 => new Color(0.65f, 0.44f, 0.26f, 0.9f),
            1 => new Color(0.79f, 0.60f, 0.37f, 0.9f),
            _ => new Color(0.56f, 0.55f, 0.30f, 0.9f),
        };
        grain.Renderer.sprite = sprite;
        ZhugeVisuals.SetLocalScale(grain.Transform, Vector3.one * (variation < 0.5f ? 0.5f : 1f));
        ZhugeVisuals.SetPosition(grain.Transform, grain.Position);
        ZhugeVisuals.SetColor(grain.Renderer, grain.Tint);
        ZhugeVisuals.SetEnabled(grain.Renderer, true);
    }

    private static bool EnemyNearbySpan(float minX, float maxX, float crewX)
    {
        float left = MathF.Min(minX, crewX) - ThreatRange;
        float right = MathF.Max(maxX, crewX) + ThreatRange;
        foreach (float threat in Threats)
            if (threat >= left && threat <= right) return true;
        return false;
    }

    private static bool ReserveField(Farmhouse farm, bool statueActive)
    {
        if (!FarmAvailable(farm)) return false;
        int id = farm.GetInstanceID();
        Crews.TryGetValue(id, out Crew crew);
        var fields = farm.farmlands;
        if (fields == null || !ZhugeMuNiuPolicy.IsExpanded(fields.Count, NativeMax(farm, statueActive)))
            return crew != null && ForgetField(crew);

        float farmX = farm.transform.position.x;
        Farmland best = null;
        float bestX = 0f;
        for (int i = 0; i < fields.Count; i++)
        {
            var candidate = fields[i];
            if (!FieldBelongsTo(candidate, farm) || !ZhugeMuNiuPolicy.IsCandidateLeaf(candidate.farmable, candidate.child != null)) continue;
            float candidateX = candidate.transform.position.x;
            if (!float.IsFinite(candidateX) || (best != null && !ZhugeMuNiuPolicy.BetterLeaf(farmX, candidateX, bestX))) continue;
            best = candidate;
            bestX = candidateX;
        }
        if (best == null) return crew != null && ForgetField(crew);
        if (crew != null && crew.Field == best) return false;

        float restX = farmX + (bestX < farmX ? -1.2f : 1.2f);
        if (crew == null)
        {
            crew = new Crew { Farm = farm, Behavior = new ZhugeMuNiuBehavior(restX, bestX >= farmX) };
            Crews.Add(id, crew);
        }
        else crew.Behavior.CancelWork();
        crew.RestX = restX;
        crew.Field = best;
        crew.OrphanSeconds = 0f;
        return true;
    }

    private static bool FarmAvailable(Farmhouse farm)
        => farm != null && farm.gameObject.activeInHierarchy && farm.transform.IsChildOf(_layer)
            && ZhugeMuNiuPolicy.EligibleFarm(farm.level, farm.maxFarmlands);

    private static bool FieldBelongsTo(Farmland field, Farmhouse farm)
        => field != null && farm != null && field.farmhouse == farm && field.farmable && field.gameObject.activeInHierarchy;

    private static int NativeMax(Farmhouse farm, bool statueActive)
        => farm.maxFarmlands + (statueActive ? farm.farmerStatueExtraFarmlands : 0);

    private static bool FarmerStatueActive()
        => CampaignSaveData.GetDeityStatus(Statue.Deity.Farmer, null) == Statue.DeityStatus.Activated;

    private static bool ForgetField(Crew crew)
    {
        bool hadField = crew.Field != null;
        crew.Field = null;
        return hadField;
    }

    private static void ObserveWorld(Transform layer, Kingdom kingdom)
    {
        if (_layer == layer && _kingdom == kingdom) return;
        Clear("world-changed");
        _layer = layer;
        _kingdom = kingdom;
    }

    private static void DestroyVisual(Crew crew)
    {
        if (crew.Renderer != null) Object.Destroy(crew.Renderer.gameObject);
        crew.Renderer = null;
        crew.Reference = null;
        for (int i = 0; i < crew.Dust.Length; i++)
        {
            if (crew.Dust[i].Renderer != null) Object.Destroy(crew.Dust[i].Renderer.gameObject);
            crew.Dust[i] = default;
        }
    }

    internal static void Clear(string reason, bool unlinkOnDisable = false)
    {
        if (Crews.Count != 0)
        {
            var managers = Managers.Inst;
            bool canWrite = unlinkOnDisable && _kingdom != null && _layer != null && _layer.gameObject.activeInHierarchy
                && managers != null && managers.kingdom == _kingdom && managers.world != null && managers.world.gameLayer == _layer
                && NetworkBigBoss.HasWorldAuth;
            bool statue = canWrite && FarmerStatueActive();
            bool reassign = false;
            foreach (Crew crew in Crews.Values)
            {
                Farmland field = crew.Field;
                ForgetField(crew);
                if (canWrite && FieldBelongsTo(field, crew.Farm))
                {
                    bool excess = ZhugeMuNiuPolicy.IsExpanded(crew.Farm.farmlands.Count, NativeMax(crew.Farm, statue));
                    if (ZhugeMuNiuPolicy.Release(false, false, excess, field.child == null) == ZhugeMuNiuRelease.Unlink)
                        field.Unlink();
                    else reassign = true;
                }
                DestroyVisual(crew);
            }
            Crews.Clear();
            if (reassign) _kingdom.ReassignFarms();
        }
        _kingdom = null;
        _layer = null;
        _clock = _nextScan = _nextThreatScan = 0f;
        Threats.Clear();
        SameSideXs.Clear();
        ZhugeVisuals.ReleaseMuNiuClod();
    }
}
#endif

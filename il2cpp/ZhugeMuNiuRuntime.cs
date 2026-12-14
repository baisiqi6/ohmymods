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
    private const float WalkSpeed = 1.65f;

    private sealed class Crew
    {
        internal Farmhouse Farm;
        internal Farmland Field;
        internal SpriteRenderer Renderer;
        internal ZhugeMuNiuPlow Plow;
        internal float X;
        internal float RestX;
        internal bool FacingRight;
        internal bool InFurrow;
    }

    private static readonly Dictionary<int, Crew> Crews = new();
    private static readonly List<int> Removed = new();
    private static readonly List<float> Threats = new();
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

        if (_clock >= _nextScan && !snap.IsWinter)
        {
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

            if (crew.Field == null && !snap.IsWinter)
            {
                Removed.Add(pair.Key);
                DestroyVisual(crew);
                continue;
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
        float tileX = field != null ? field.transform.position.x : crew.RestX;
        bool work = field != null && ZhugeMuNiuPolicy.CanPlow(snap.IsDaytime, snap.IsWinter, snap.IsRedMoon,
            snap.CurrentHour, snap.DayEndHour, EnemyNearby(tileX));
        int cycle = (int)(_clock * 8f) % 8;
        int frame;
        if (work)
        {
            if (!crew.InFurrow)
            {
                bool enterRight = crew.RestX < tileX;
                float entry = tileX + ZhugeMuNiuPolicy.FurrowTravelHalfWidth * (enterRight ? -1f : 1f);
                WalkTo(crew, entry, dt);
                if (ZhugeTimeMath.NearZero(crew.X - entry))
                {
                    crew.InFurrow = true;
                    crew.Plow = new ZhugeMuNiuPlow(entry, enterRight);
                }
                frame = cycle;
            }
            else
            {
                bool cultivate = crew.Plow.Advance(dt, tileX);
                crew.X = crew.Plow.X;
                crew.FacingRight = crew.Plow.MovingRight;
                frame = crew.Plow.Turning ? 8 + Math.Min(7, (int)(crew.Plow.TurnProgress * 8f)) : cycle;
                if (cultivate && NetworkBigBoss.HasWorldAuth && FieldBelongsTo(field, crew.Farm)) field.ReceiveFarming();
            }
        }
        else
        {
            crew.InFurrow = false;
            WalkTo(crew, crew.RestX, dt);
            frame = ZhugeTimeMath.NearZero(crew.X - crew.RestX) ? 20 + ((int)(_clock * 2f) % 4) : 16 + (cycle & 3);
        }

        if (crew.Renderer == null)
        {
            var root = new GameObject("KEM_ZhugeMuNiu");
            root.transform.SetParent(_layer, false);
            crew.Renderer = root.AddComponent<SpriteRenderer>();
            var reference = field != null && field.backgroundRenderer != null ? field.backgroundRenderer
                : ZhugeVisuals.FindReferenceRenderer(_layer, crew.Farm);
            ZhugeVisuals.ApplyAppearance(crew.Renderer, reference, 2);
        }
        var sprite = ZhugeVisuals.MuNiu(frame);
        if (crew.Renderer.sprite != sprite) crew.Renderer.sprite = sprite;
        ZhugeVisuals.SetEnabled(crew.Renderer, sprite != null);
        ZhugeVisuals.SetFlipX(crew.Renderer, !crew.FacingRight);
        ZhugeVisuals.SetPosition(crew.Renderer.transform, new Vector3(crew.X, snap.GroundTopY, snap.LayerZ));
    }

    private static void WalkTo(Crew crew, float target, float dt)
    {
        if (ZhugeTimeMath.NearZero(crew.X - target)) return;
        crew.FacingRight = target > crew.X;
        crew.X = Mathf.MoveTowards(crew.X, target, WalkSpeed * dt);
    }

    private static bool EnemyNearby(float x)
    {
        foreach (float threat in Threats)
            if (MathF.Abs(threat - x) <= ThreatRange) return true;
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
            crew = new Crew { Farm = farm, X = restX, FacingRight = bestX >= farmX };
            Crews.Add(id, crew);
        }
        crew.RestX = restX;
        crew.Field = best;
        crew.InFurrow = false;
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
        crew.InFurrow = false;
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
    }
}
#endif

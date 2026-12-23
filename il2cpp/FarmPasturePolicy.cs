using System;
using System.Collections.Generic;
using System.Text.Json;
using static KingdomEnhancedMod.FarmPastureCritter;

namespace KingdomEnhancedMod;

internal enum FarmPastureCritter
{
    WhiteSheep, BrownSheep, Chicken, GrouseMale, GrouseFemale, PigGreece, PigClassic, PigBamboo,
    RabbitNorse, RabbitClassic, RabbitBamboo, RabbitGreece, Squirrel
}

internal static class FarmPastureDepthContract
{
    internal const float ToolDropLocalZ = 1.19f;
    internal const float SignLocalZ = 1.198f;
    internal const float FrontFenceLocalZ = 1.20f;
    internal const float ThrowLocalZ = 1.22f;
    internal const float HayCarryLocalZ = 1.225f;
    internal const float KeeperLocalZ = 1.24f;
    internal const float GroomLocalZ = 1.242f;
    internal const float AnimalBaseLocalZ = 1.28f;
    internal const float AnimalStepLocalZ = 0.01f;
    internal const int MaxAnimalDepthSlot = 7;
    internal const float HayStackLocalZ = 1.36f;
    internal const float GrainLocalZ = 1.375f;
    internal const float ManureALocalZ = 1.38f;
    internal const float ManureBLocalZ = 1.385f;
    internal const float HayPileLocalZ = 1.39f;
    internal const float BackFenceLocalZ = 1.42f;

    internal static float SafeLayerZ(float layerZ) => float.IsFinite(layerZ) ? layerZ : 0f;

    internal static float ResolveToolDropDepth(float layerZ) => SafeLayerZ(layerZ) + ToolDropLocalZ;
    internal static float ResolveSignDepth(float layerZ) => SafeLayerZ(layerZ) + SignLocalZ;
    internal static float ResolveFrontFenceDepth(float layerZ) => SafeLayerZ(layerZ) + FrontFenceLocalZ;
    internal static float ResolveThrowDepth(float layerZ) => SafeLayerZ(layerZ) + ThrowLocalZ;
    internal static float ResolveHayCarryDepth(float layerZ) => SafeLayerZ(layerZ) + HayCarryLocalZ;
    internal static float ResolveKeeperDepth(float layerZ) => SafeLayerZ(layerZ) + KeeperLocalZ;
    internal static float ResolveGroomDepth(float layerZ) => SafeLayerZ(layerZ) + GroomLocalZ;
    internal static float ResolveAnimalDepth(float layerZ, int index)
        => SafeLayerZ(layerZ) + (AnimalBaseLocalZ + AnimalStepLocalZ * Math.Clamp(index, 0, MaxAnimalDepthSlot));
    internal static float ResolveHayStackDepth(float layerZ) => SafeLayerZ(layerZ) + HayStackLocalZ;
    internal static float ResolveGrainDepth(float layerZ) => SafeLayerZ(layerZ) + GrainLocalZ;
    internal static float ResolveManureADepth(float layerZ) => SafeLayerZ(layerZ) + ManureALocalZ;
    internal static float ResolveManureBDepth(float layerZ) => SafeLayerZ(layerZ) + ManureBLocalZ;
    internal static float ResolveHayPileDepth(float layerZ) => SafeLayerZ(layerZ) + HayPileLocalZ;
    internal static float ResolveBackFenceDepth(float layerZ) => SafeLayerZ(layerZ) + BackFenceLocalZ;
}

internal static class FarmPasturePolicy
{
    internal const int Price = 12;
    internal const int RebuyPrice = 4;
    internal const float ActorMatchDistance = 0.05f;
    internal const float ThreatRange = 6f;
    internal const float InnerShelterOffset = 1.65f;
    internal const float ShelterOffset = 2.05f;
    internal const float PlotWidth = 3.25f;
    internal const float Width = 2f * PlotWidth;
    internal const float FarmRadius = 2.2f;
    internal const float WallClearance = 1.35f;
    internal const int GroomColorVariantCount = 4;
    internal const int PenVariantCount = 2;

    internal static int GroomColorVariant(uint seed) => (int)(seed % GroomColorVariantCount);

    internal static int PenVariant(uint seed) => (int)((seed >> 12) % PenVariantCount);

    internal static int PenBackRowBase(uint seed) => PenVariant(seed) == 0 ? 0 : 9;

    internal static (float R, float G, float B) GroomOutfitRgb(uint seed) => GroomColorVariant(seed) switch
    {
        0 => (0.710f, 0.710f, 0.423f),
        1 => (0.741f, 0.306f, 0.000f),
        2 => (0.580f, 0.365f, 0.140f),
        _ => (0.533f, 0.000f, 0.094f)
    };

    internal static (float R, float G, float B) GroomSkinRgb(uint seed)
    {
        float v = GroomColorVariant(seed) switch { 0 => 0.18f, 1 => 0.25f, 2 => 0.21f, _ => 0.31f };
        return HsbToRgb(v * 20f / 360f, 0.19f + v / 5f, 0.97f - v * 0.65f);
    }

    internal static (float R, float G, float B) HsbToRgb(float hue, float saturation, float brightness)
    {
        hue %= 1f;
        if (hue < 0f) hue += 1f;
        float degrees = hue * 360f;
        float difference = brightness * saturation;
        float min = brightness - difference;
        (float r, float g, float b) = degrees switch
        {
            < 60f => (brightness, min + degrees * difference / 60f, min),
            < 120f => (min + (120f - degrees) * difference / 60f, brightness, min),
            < 180f => (min, brightness, min + (degrees - 120f) * difference / 60f),
            < 240f => (min, min + (240f - degrees) * difference / 60f, brightness),
            < 300f => (min + (degrees - 240f) * difference / 60f, min, brightness),
            _ => (brightness, min, min + (360f - degrees) * difference / 60f)
        };
        return (Math.Clamp(r, 0f, 1f), Math.Clamp(g, 0f, 1f), Math.Clamp(b, 0f, 1f));
    }

    internal static int FarmKeyMilli(float farmX) => (int)Math.Round(farmX * 100f);

    internal static bool CanOfferSign(bool isWinter, bool canSpawnNewFarmland, bool hasMuNiu)
        => !isWinter && !canSpawnNewFarmland && hasMuNiu;

    internal static bool NeedsInitialTool(bool issued, bool rebound, bool hasCitizen)
        => !issued && rebound && !hasCitizen;

    internal static FarmSpecialistKind RebuyKind(bool issued, bool rebound, bool keeperMissing, bool groomMissing,
        int missingKeepers, int keeperTools, int missingGrooms, int groomTools)
    {
        if (!issued || !rebound) return FarmSpecialistKind.None;
        if (keeperMissing && missingKeepers > keeperTools) return FarmSpecialistKind.PastureKeeper;
        if (groomMissing && missingGrooms > groomTools) return FarmSpecialistKind.PastureGroom;
        return FarmSpecialistKind.None;
    }

    internal static bool CanWorkAtPasture(bool daytime, bool redMoon, float hour, float dayEnd, bool hasThreat)
        => ZhugeTimeMath.IsSafeDaylightWindow(daytime, redMoon, hour, dayEnd) && !hasThreat;

    internal static bool ThreatNearby(float actorX, FarmPastureSite site, IReadOnlyList<float> threats)
    {
        for (int i = 0; i < threats.Count; i++)
        {
            float threat = threats[i];
            if (MathF.Abs(threat - actorX) <= ThreatRange
                || (threat >= site.Min - ThreatRange && threat <= site.Max + ThreatRange)) return true;
        }
        return false;
    }

    internal static (FarmPasturePhase Phase, float IdleRemaining) GroomSchedule(FarmPastureCycle cycle, bool keeperWorking)
        => !keeperWorking ? (FarmPasturePhase.Idle, FarmPastureCycle.Duration(FarmPasturePhase.Idle))
            : (cycle.Phase, cycle.Phase == FarmPasturePhase.Idle
                ? (1f - cycle.Progress) * FarmPastureCycle.Duration(FarmPasturePhase.Idle) : 0f);

    internal static float KeeperWorkOffset(FarmPasturePhase phase, float progress) => phase switch
    {
        FarmPasturePhase.Idle => -2.15f,
        FarmPasturePhase.Bucket => -2.15f + 1.83f * progress,
        FarmPasturePhase.Scatter => -0.32f,
        FarmPasturePhase.Scoop => -0.32f + 1.22f * Math.Min(1f, progress * 2f),
        FarmPasturePhase.Carry => 0.9f - 2.45f * progress,
        _ => -1.55f
    };

    internal static int KeeperWalkFrame(float elapsed) => AnimationFrame(elapsed, 8f, 8);

    internal static int KeeperWorkFrame(FarmPasturePhase phase, float progress)
    {
        float p = float.IsFinite(progress) ? Math.Clamp(progress, 0f, 1f) : 0f;
        int frame = Math.Min(7, (int)(p * 8f));
        return phase switch
        {
            FarmPasturePhase.Idle => 0,
            FarmPasturePhase.Bucket => 8 + frame,
            FarmPasturePhase.Scatter => 16 + frame,
            FarmPasturePhase.Scoop => 24 + frame,
            FarmPasturePhase.Carry => 32 + frame / 2,
            FarmPasturePhase.Throw => 36 + frame / 2,
            _ => 39
        };
    }

    internal static int AnimationFrame(float time, float rate, int frames)
        => float.IsFinite(time) && time > 0f ? (int)(time % (frames / rate) * rate) % frames : 0;

    internal static FarmPastureSite Outside(float farmX, int side, float seedOffset, float outerDistance)
    {
        float distance = Math.Max(Math.Max(FarmRadius, side * seedOffset + PlotWidth / 2f), outerDistance);
        return new FarmPastureSite(farmX + side * (distance + 0.35f), side);
    }

    internal static bool Overlaps(FarmPastureSite site, float min, float max) => site.Min < max && min < site.Max;

    internal static bool OverlapsPlot(FarmPastureSite site, float centerX, float plotWidth)
    {
        float half = plotWidth * 0.5f;
        return Overlaps(site, centerX - half, centerX + half);
    }

    internal static float WallRoom(FarmPastureSite site, float wallX)
        => site.Side * (wallX - site.FarEdge) - WallClearance;

    internal static bool FitsWall(FarmPastureSite site, bool intact, float wallX)
        => intact && site.Side * (wallX - site.Side * WallClearance - site.FarEdge) > 0f;

    internal static bool Prefer(FarmPastureSite candidate, float room, FarmPastureSite current, float currentRoom)
        => room > currentRoom || (room >= currentRoom && candidate.Side < current.Side);

    internal static bool OwnsUnsettledPayment(bool settled, bool selected, bool completing, bool hasCompleting)
        => !settled && (completing || (selected && !hasCompleting));

    private static readonly FarmPastureCritter[][] Themes =
    {
        new[] { WhiteSheep, BrownSheep, Chicken, GrouseMale, GrouseFemale },
        new[] { PigGreece, PigClassic, PigBamboo, GrouseFemale, Chicken },
        new[] { WhiteSheep, BrownSheep, RabbitNorse, RabbitClassic, RabbitBamboo },
        new[] { GrouseMale, GrouseMale, GrouseFemale, GrouseFemale, Chicken, Chicken },
        new[] { Squirrel, Squirrel, RabbitNorse, GrouseMale, RabbitGreece }
    };

    internal static ReadOnlySpan<FarmPastureCritter> ThemeRoster(uint seed) => Themes[seed % 5u];

    internal static int SheepFrame(bool warmOat, bool night, bool moving, bool gathering, float time, int index)
    {
        float t = time < 0f || !float.IsFinite(time) ? 0f : time;
        int idx = Math.Max(0, index);
        if (night) return warmOat ? 15 : 14;
        if (moving) return (warmOat ? 10 : 2) + ((int)(t * 6f) + idx) % 4;
        if (gathering) return warmOat ? 10 + ((int)(t * 4f) + idx) % 4 : 6 + ((int)(t * 4f) + idx) % 2;
        return (warmOat ? 8 : 0) + ((int)(t * 2.2f) + idx) % 2;
    }
}

internal readonly struct FarmPastureSite
{
    internal readonly float NearEdge;
    internal readonly int Side;

    internal FarmPastureSite(float nearEdge, int side)
    {
        NearEdge = nearEdge;
        Side = side;
    }

    internal float FarEdge => NearEdge + Side * FarmPasturePolicy.Width;
    internal float Center => NearEdge + Side * FarmPasturePolicy.Width / 2f;
    internal float SignX => NearEdge + Side * 0.85f;
    internal float Min => Side < 0 ? FarEdge : NearEdge;
    internal float Max => Side < 0 ? NearEdge : FarEdge;

    internal bool SamePlacement(FarmPastureSite other)
        => Side == other.Side && FarmPasturePolicy.FarmKeyMilli(NearEdge) == FarmPasturePolicy.FarmKeyMilli(other.NearEdge);
}

internal sealed class FarmPasturePayment
{
    internal long Payer { get; private set; }
    internal bool Settled { get; private set; }

    internal bool TryArm(long payer)
    {
        if (payer == 0 || Payer != 0 || Settled) return false;
        Payer = payer;
        return true;
    }

    internal bool CanSettle(long payer, bool completed, int floatingCoins, int price = FarmPasturePolicy.Price)
        => !Settled && payer != 0 && payer == Payer && completed && floatingCoins == price;

    internal void Reset()
    {
        Settled = false;
        Release();
    }

    internal void Settle() => Settled = true;
    internal void Release() => Payer = 0;
}

internal sealed class FarmPastureRecord
{
    public string Campaign { get; set; }
    public int Land { get; set; }
    public int FarmKeyMilli { get; set; }
    public int Side { get; set; }
    public float NearEdge { get; set; }
    public bool InitialToolsIssued { get; set; }
    public float? KeeperActorX { get; set; }
    public float? GroomActorX { get; set; }
    public List<float> KeeperToolXs { get; set; }
    public List<float> GroomToolXs { get; set; }

    internal void SanitizeActorAndToolPositions()
    {
        if (KeeperActorX is float keeper && !float.IsFinite(keeper)) KeeperActorX = null;
        if (GroomActorX is float groom && !float.IsFinite(groom)) GroomActorX = null;
        KeeperToolXs?.RemoveAll(x => !float.IsFinite(x));
        GroomToolXs?.RemoveAll(x => !float.IsFinite(x));
    }

    internal FarmPastureSite Site => new FarmPastureSite(NearEdge, Side);
}

internal sealed class FarmPastureDocument
{
    private sealed class WireDocument
    {
        public List<string> Campaigns { get; set; }
        public List<FarmPastureRecord> Farms { get; set; }
    }

    public List<string> Campaigns { get; set; } = new List<string>();

    private readonly List<FarmPastureRecord> _farms = new List<FarmPastureRecord>();
    private readonly Dictionary<(string Campaign, int Land, int FarmKeyMilli), FarmPastureRecord> _byFarm = new();
    private readonly Dictionary<(string Campaign, int Land), List<FarmPastureRecord>> _byLand = new();

    internal IReadOnlyList<FarmPastureRecord> Farms => _farms;

    internal FarmPastureRecord Find(string campaign, int land, int farmKeyMilli)
        => _byFarm.TryGetValue((campaign, land, farmKeyMilli), out var farm) ? farm : null;

    internal IReadOnlyList<FarmPastureRecord> Enumerate(string campaign, int land)
        => _byLand.TryGetValue((campaign, land), out var farms) ? farms : Array.Empty<FarmPastureRecord>();

    internal bool TryAdd(FarmPastureRecord farm)
    {
        if (!_byFarm.TryAdd((farm.Campaign, farm.Land, farm.FarmKeyMilli), farm)) return false;
        var key = (farm.Campaign, farm.Land);
        if (!_byLand.TryGetValue(key, out var farms)) _byLand.Add(key, farms = new List<FarmPastureRecord>());
        farms.Add(farm);
        _farms.Add(farm);
        return true;
    }

    internal void Remove(FarmPastureRecord farm)
    {
        if (!_farms.Remove(farm)) return;
        _byFarm.Remove((farm.Campaign, farm.Land, farm.FarmKeyMilli));
        var key = (farm.Campaign, farm.Land);
        var farms = _byLand[key];
        farms.Remove(farm);
        if (farms.Count == 0) _byLand.Remove(key);
    }

    internal string Encode() => JsonSerializer.Serialize(new WireDocument { Campaigns = Campaigns, Farms = _farms });

    internal static FarmPastureDocument Decode(string value)
    {
        if (string.IsNullOrEmpty(value)) return new FarmPastureDocument();
        var wire = JsonSerializer.Deserialize<WireDocument>(value);
        if (wire?.Campaigns == null || wire.Farms == null) throw new FormatException("Invalid pasture document");
        var guids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string guid in wire.Campaigns)
            if (!Guid.TryParseExact(guid, "N", out _) || !guids.Add(guid)) throw new FormatException("Invalid pasture campaign GUID");
        var doc = new FarmPastureDocument { Campaigns = wire.Campaigns };
        foreach (FarmPastureRecord farm in wire.Farms)
        {
            if (farm?.Campaign == null || (!guids.Contains(farm.Campaign) && !farm.Campaign.StartsWith("challenge:", StringComparison.Ordinal))
                || farm.Land < 0 || (farm.Side != -1 && farm.Side != 1) || !float.IsFinite(farm.NearEdge)
                || !doc.TryAdd(farm))
                throw new FormatException("Invalid pasture site");
            farm.SanitizeActorAndToolPositions();
        }
        return doc;
    }
}

internal struct PastureKeeperLeisureState
{
    private float _elapsed;

    internal (float TargetX, float Speed, bool FacingRight, int Frame) Advance(float dt, float centerX)
    {
        if (float.IsFinite(dt) && dt > 0f) _elapsed = (_elapsed + dt % 20f) % 20f;
        float homeX = centerX - FarmPasturePolicy.ShelterOffset;
        float innerX = centerX - FarmPasturePolicy.InnerShelterOffset;
        return _elapsed switch
        {
            < 5f => (homeX, 0f, true, 0),
            < 8f => (homeX, 0f, false, 40 + FarmPasturePolicy.AnimationFrame(_elapsed, 2f, 4)),
            < 10f => (innerX, 0.65f, true, FarmPasturePolicy.KeeperWalkFrame(_elapsed)),
            < 12f => (innerX, 0f, true, 8 + FarmPasturePolicy.AnimationFrame(_elapsed, 4f, 8)),
            < 14f => (homeX, 0.65f, false, FarmPasturePolicy.KeeperWalkFrame(_elapsed)),
            _ => (homeX, 0f, true, 40 + FarmPasturePolicy.AnimationFrame(_elapsed, 2f, 4))
        };
    }
}

internal struct PastureGroomLeisureState
{
    private float _elapsed;

    internal (float TargetX, float Speed, bool FacingRight) Advance(float dt, float centerX)
    {
        if (float.IsFinite(dt) && dt > 0f) _elapsed = (_elapsed + dt % 18f) % 18f;
        float homeX = centerX + FarmPasturePolicy.ShelterOffset;
        float innerX = centerX + FarmPasturePolicy.InnerShelterOffset;
        return _elapsed switch
        {
            < 5f => (homeX, 0f, false),
            < 7f => (innerX, 0.6f, false),
            < 12f => (innerX, 0f, true),
            < 14f => (homeX, 0.6f, true),
            _ => (homeX, 0f, false)
        };
    }
}

internal enum FarmPasturePhase { Idle, Bucket, Scatter, Scoop, Carry, Throw, Flight }

internal enum FarmPastureHayStage { Waiting, ToStack, ForkReady, ForkStrike, ToPen, DropReady, DropStrike, DropRecover }

internal readonly struct FarmPastureHayStep
{
    internal readonly bool Active, ReadyAttack, TriggerAttack, ResetAttack, StackShaken, Carrying;
    internal readonly float Pace, Facing, PileAlpha;

    internal FarmPastureHayStep(bool active, bool readyAttack, bool triggerAttack, bool resetAttack,
        float pace, float facing, bool stackShaken, bool carrying, float pileAlpha)
    {
        Active = active;
        ReadyAttack = readyAttack;
        TriggerAttack = triggerAttack;
        ResetAttack = resetAttack;
        Pace = pace;
        Facing = facing;
        StackShaken = stackShaken;
        Carrying = carrying;
        PileAlpha = pileAlpha;
    }
}

internal sealed class FarmPastureHayChore
{
    internal const float GroomScaleY = 1.18f;
    internal const float HayStackOffset = 3.50f;
    internal const float GroomStackStandOffset = 3.05f;
    internal const float GroomDepositStandOffset = 1.95f;
    internal const float DepositPileOffset = 1.55f;
    internal const float CarryHoldOffsetX = 0.38f;
    internal const float CarryHoldHeight = 0.24f;
    internal const float CooldownMin = 28f;
    internal const float CooldownMax = 40f;
    internal const float PileDurationSeconds = 14f;
    internal const float PileFadeSeconds = 2f;
    internal const float StackShakeSeconds = 0.55f;
    internal const float MinIdleRemainingSeconds = 6.5f;
    private const float WalkPace = 1.45f;
    private uint _random;
    private float _cooldown;
    private float _stageTimer;

    internal FarmPastureHayChore(uint seed)
    {
        _random = seed == 0u ? 1u : seed;
        _cooldown = NextCooldown(12f, 18f);
    }

    internal FarmPastureHayStage Stage { get; private set; }
    internal float Cooldown => _cooldown;
    internal bool Carrying { get; private set; }
    internal float StackShakeTimer { get; private set; }
    internal float PileTimer { get; private set; }
    internal bool HasPile => PileTimer > 0f;

    internal FarmPastureHayStep Tick(FarmPasturePhase phase, float idleRemaining, bool night, float dt,
        float side, ref float groomOffset)
    {
        if (!float.IsFinite(dt) || dt < 0f) dt = 0f;
        PileTimer = Math.Max(0f, PileTimer - dt);
        StackShakeTimer = Math.Max(0f, StackShakeTimer - dt);
        bool triggerAttack = false;
        bool resetAttack = false;
        float pace = 0f;
        float facing = Stage <= FarmPastureHayStage.ForkStrike ? side : -side;

        if (night)
        {
            resetAttack = Stage >= FarmPastureHayStage.ForkReady;
            Enter(FarmPastureHayStage.Waiting);
            Carrying = false;
            StackShakeTimer = 0f;
            _cooldown = Math.Max(4f, _cooldown);
        }
        else if (Stage == FarmPastureHayStage.Waiting)
        {
            _cooldown = Math.Max(0f, _cooldown - dt);
            if (phase == FarmPasturePhase.Idle && idleRemaining >= MinIdleRemainingSeconds && _cooldown <= 0f)
                Enter(FarmPastureHayStage.ToStack);
        }
        else
        {
            // Advance at most one stage per frame so the Animator can observe ReadyAttack before Attack.
            _stageTimer -= dt;
            switch (Stage)
            {
                case FarmPastureHayStage.ToStack:
                    if (MoveTo(ref groomOffset, side * GroomStackStandOffset, dt, ref pace, ref facing))
                        Enter(FarmPastureHayStage.ForkReady, 0.30f);
                    break;
                case FarmPastureHayStage.ForkReady when _stageTimer <= 0f:
                    Enter(FarmPastureHayStage.ForkStrike, 0.35f);
                    triggerAttack = true;
                    StackShakeTimer = StackShakeSeconds;
                    break;
                case FarmPastureHayStage.ForkStrike when _stageTimer <= 0f:
                    Enter(FarmPastureHayStage.ToPen);
                    Carrying = true;
                    resetAttack = true;
                    facing = -side;
                    break;
                case FarmPastureHayStage.ToPen:
                    if (MoveTo(ref groomOffset, side * GroomDepositStandOffset, dt, ref pace, ref facing))
                        Enter(FarmPastureHayStage.DropReady, 0.30f);
                    break;
                case FarmPastureHayStage.DropReady when _stageTimer <= 0f:
                    Enter(FarmPastureHayStage.DropStrike, 0.14f);
                    triggerAttack = true;
                    break;
                case FarmPastureHayStage.DropStrike when _stageTimer <= 0f:
                    Enter(FarmPastureHayStage.DropRecover, 0.16f);
                    PileTimer = PileDurationSeconds;
                    Carrying = false;
                    break;
                case FarmPastureHayStage.DropRecover when _stageTimer <= 0f:
                    Enter(FarmPastureHayStage.Waiting);
                    _cooldown = NextCooldown(CooldownMin, CooldownMax);
                    resetAttack = true;
                    break;
            }
        }

        bool readyAttack = Stage is FarmPastureHayStage.ForkReady or FarmPastureHayStage.ForkStrike
            or FarmPastureHayStage.DropReady or FarmPastureHayStage.DropStrike or FarmPastureHayStage.DropRecover;
        return new FarmPastureHayStep(Stage != FarmPastureHayStage.Waiting, readyAttack, triggerAttack, resetAttack,
            pace, facing, StackShakeTimer > 0f, Carrying, Math.Min(1f, PileTimer / PileFadeSeconds));
    }

    private void Enter(FarmPastureHayStage stage, float seconds = 0f)
    {
        Stage = stage;
        _stageTimer = seconds;
    }

    private static bool MoveTo(ref float offset, float target, float dt, ref float pace, ref float facing)
    {
        offset = MoveTowards(offset, target, WalkPace * dt);
        if (offset == target) return true;
        facing = target < offset ? -1f : 1f;
        pace = WalkPace;
        return false;
    }

    private static float MoveTowards(float current, float target, float maxDelta)
    {
        float remaining = target - current;
        if (Math.Abs(remaining) <= maxDelta) return target;
        return current + Math.Sign(remaining) * maxDelta;
    }

    private float NextCooldown(float min, float max)
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return min + (max - min) * ((_random & 0xFFFFFFu) / 16777215f);
    }
}

internal sealed class FarmPastureCycle
{
    internal const float FeedFishSeconds = 4f;
    private const float IdleSeconds = 27f;
    private const float BucketSeconds = 2f;
    private const float ScatterSeconds = 1.6f;
    private const float ScoopSeconds = 2f;
    private const float CarrySeconds = 1.8f;
    private const float ThrowSeconds = 0.8f;
    private const float FlightSeconds = 0.8f;
    private uint _random;
    private int _cyclesUntilGold;
    private float _elapsed;

    internal FarmPastureCycle(uint seed)
    {
        _random = seed == 0 ? 1u : seed;
        _cyclesUntilGold = 1 + Next(2);
        _elapsed = Next(60) * 0.1f;
    }

    internal FarmPasturePhase Phase { get; private set; }
    internal bool Resting { get; private set; }
    internal float Progress => _elapsed / Duration(Phase);
    internal float FishFeedLeft { get; private set; }
    internal bool Gathering => !Resting && (Phase == FarmPasturePhase.Scatter || Phase == FarmPasturePhase.Scoop);
    internal bool HasManure => !Resting && (Phase == FarmPasturePhase.Scatter && Progress >= 0.6f
        || Phase == FarmPasturePhase.Scoop && Progress < 0.75f);
    internal int Tick(float dt, bool day)
    {
        Resting = !day && Phase != FarmPasturePhase.Flight;
        if (!float.IsFinite(dt) || dt <= 0f) return 0;
        FishFeedLeft = Math.Max(0f, FishFeedLeft - dt);
        int coins = 0;
        while (!Resting && dt > 0f)
        {
            float remaining = Duration(Phase) - _elapsed;
            if (dt < remaining)
            {
                _elapsed += dt;
                break;
            }

            dt -= remaining;
            _elapsed = 0f;
            if (Phase != FarmPasturePhase.Flight)
            {
                Phase++;
                continue;
            }

            Phase = FarmPasturePhase.Idle;
            FishFeedLeft = Math.Max(0f, FeedFishSeconds - dt);
            if (--_cyclesUntilGold == 0)
            {
                coins += 2 + Next(3);
                _cyclesUntilGold = 1 + Next(2);
            }
            Resting = !day;
        }
        return coins;
    }

    internal static float Duration(FarmPasturePhase phase) => phase switch
    {
        FarmPasturePhase.Idle => IdleSeconds,
        FarmPasturePhase.Bucket => BucketSeconds,
        FarmPasturePhase.Scatter => ScatterSeconds,
        FarmPasturePhase.Scoop => ScoopSeconds,
        FarmPasturePhase.Carry => CarrySeconds,
        FarmPasturePhase.Throw => ThrowSeconds,
        _ => FlightSeconds
    };

    private int Next(uint max)
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return (int)(_random % max);
    }
}

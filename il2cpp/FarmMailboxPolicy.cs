using System;

namespace KingdomEnhancedMod;

internal enum FarmPigeonAction { Idle, Walk, Peck, Flutter, Sunbathe, FlyEmpty, FlyLoaded, Preen, Stretch }
internal enum FarmMailboxPhase { IdleReady, RecallToBox, Transferring, OutboundFlight, AwayCooldown, ReturningFlight }
internal enum PigeonGroundActivity { Idle, Walk, Peck, ForageStep, Flutter, Sunbathe, Preen, Stretch, PerchIdle, HopToPerch, HopToGround }

internal static class FarmMailboxPolicy
{
    internal const int PostageCoins = 2;
    internal const int StyleCount = 3;
    internal const int PigeonFramesPerStyle = 54;
    internal const int PigeonCellWidth = 56;
    internal const int PigeonCellHeight = 40;
    internal const float MinRestBufferSeconds = 5f;
    internal const float MaxRestBufferSeconds = 12f;
    internal const float MinRoundTripSeconds = 8f;
    internal const float MaxRoundTripSeconds = 18f;
    internal const float RecallDurationSeconds = 0.42f;
    internal const float TransferDurationSeconds = 0.90f;
    internal const float OutboundDurationSeconds = 1.35f;
    internal const float ReturnDurationSeconds = 1.25f;
    internal const float MailboxPerchOffsetY = 35f / 32f;
    internal const float MailboxHorizontalOffset = 2.6f;
    internal const float GroundRoamHalfWidth = 1.15f;
    internal const float TransferFlutterSeconds = 0.66f;

    private readonly struct FrameBeat
    {
        internal readonly int Frame;
        internal readonly float Duration;

        internal FrameBeat(int frame, float duration)
        {
            Frame = frame;
            Duration = duration;
        }
    }

    // Dynamic non-uniform ("动静结合") timelines with keyframe reuse:
    // calm rests hold ~1.5-2.5 FPS while blinks, pecks, and wingbeats snap at 10-15 FPS.
    private static readonly FrameBeat[] IdleTimeline =
    {
        new(0, 0.85f), new(1, 0.45f), new(0, 0.65f), new(2, 0.10f),
        new(3, 0.60f), new(4, 0.38f), new(5, 0.32f), new(0, 0.50f),
    };
    private static readonly FrameBeat[] WalkTimeline =
    {
        new(6, 0.085f), new(7, 0.11f), new(8, 0.125f), new(9, 0.08f),
        new(10, 0.085f), new(11, 0.11f), new(12, 0.125f), new(13, 0.08f),
    };
    private static readonly FrameBeat[] PeckTimeline =
    {
        new(14, 0.10f), new(15, 0.075f), new(16, 0.08f), new(17, 0.075f),
        new(16, 0.09f), new(15, 0.075f), new(16, 0.11f), new(18, 0.24f), new(19, 0.30f),
    };
    private static readonly FrameBeat[] FlutterTimeline =
    {
        new(20, 0.18f),
        new(21, 0.08f), new(22, 0.10f), new(23, 0.09f),
        new(21, 0.075f), new(22, 0.10f), new(23, 0.09f),
        new(21, 0.09f), new(23, 0.11f),
        new(24, 0.18f), new(25, 0.28f),
    };
    private static readonly FrameBeat[] SunbatheBreathTimeline =
    {
        new(28, 0.68f), new(29, 0.72f), new(28, 0.65f), new(29, 0.72f),
        new(30, 0.50f), new(31, 0.65f),
    };
    private static readonly FrameBeat[] FlyEmptyTimeline =
    {
        new(32, 0.07f), new(33, 0.065f), new(34, 0.07f), new(35, 0.085f), new(36, 0.105f), new(37, 0.08f),
    };
    private static readonly FrameBeat[] FlyLoadedTimeline =
    {
        new(38, 0.08f), new(39, 0.075f), new(40, 0.08f), new(41, 0.095f), new(42, 0.115f), new(43, 0.09f),
    };
    private static readonly FrameBeat[] PreenTimeline =
    {
        new(44, 0.18f), new(45, 0.13f), new(46, 0.13f), new(45, 0.13f),
        new(46, 0.13f), new(45, 0.13f), new(44, 0.15f), new(47, 0.26f),
    };
    private static readonly FrameBeat[] StretchTimeline =
    {
        new(48, 0.24f), new(49, 0.15f), new(50, 0.48f), new(51, 0.09f), new(52, 0.09f),
        new(51, 0.08f), new(52, 0.08f), new(51, 0.10f), new(53, 0.22f),
    };
    private static readonly FrameBeat[] AlbatrossWalkTimeline =
    {
        new(6, 0.11f), new(7, 0.13f), new(8, 0.145f), new(9, 0.10f),
        new(10, 0.11f), new(11, 0.13f), new(12, 0.145f), new(13, 0.10f),
    };
    private static readonly FrameBeat[] AlbatrossFlyEmptyTimeline =
    {
        new(32, 0.08f), new(33, 0.08f), new(34, 0.09f), new(35, 0.24f),
        new(36, 0.24f), new(35, 0.22f), new(36, 0.21f), new(37, 0.09f),
    };
    private static readonly FrameBeat[] AlbatrossFlyLoadedTimeline =
    {
        new(38, 0.09f), new(39, 0.085f), new(40, 0.095f), new(41, 0.26f),
        new(42, 0.26f), new(41, 0.24f), new(42, 0.24f), new(43, 0.10f),
    };

    internal static readonly float IdleCycle = SumDuration(IdleTimeline);
    private static readonly float WalkTimelineDuration = SumDuration(WalkTimeline);
    internal static readonly float PeckCycle = SumDuration(PeckTimeline);
    internal static readonly float FlutterCycle = SumDuration(FlutterTimeline);
    private static readonly float SunbatheBreathDuration = SumDuration(SunbatheBreathTimeline);
    internal static readonly float EmptyFlightCycle = SumDuration(FlyEmptyTimeline);
    private static readonly float FlyLoadedTimelineDuration = SumDuration(FlyLoadedTimeline);
    internal static readonly float PreenCycle = SumDuration(PreenTimeline);
    internal static readonly float StretchCycle = SumDuration(StretchTimeline);
    private static readonly float AlbatrossWalkCycle = SumDuration(AlbatrossWalkTimeline);
    private static readonly float AlbatrossEmptyFlightCycle = SumDuration(AlbatrossFlyEmptyTimeline);
    private static readonly float AlbatrossLoadedFlightCycle = SumDuration(AlbatrossFlyLoadedTimeline);

    private static float SumDuration(FrameBeat[] timeline)
    {
        float sum = 0f;
        for (int i = 0; i < timeline.Length; i++) sum += timeline[i].Duration;
        return sum;
    }

    internal static bool IsEligibleFarmhouse(int level, bool isStable) => level >= 2 || isStable;

    internal static bool IsAlbatrossStyle(int style) => style == 1 || style == 2;
    internal static float SanitizeScaleY(float scaleY) => float.IsFinite(scaleY) && scaleY > 0f ? scaleY : 1f;

    internal static bool CanStartDeposit(bool modEnabled, bool offlineAuthority, bool playing, bool saving,
        bool bankerReady, FarmMailboxPhase phase, int walletCoins)
        => modEnabled && offlineAuthority && playing && !saving && bankerReady
            && phase == FarmMailboxPhase.IdleReady && walletCoins > PostageCoins;

    internal static bool CanRefundPostageToWallet(int totalCapacity, int totalCurrency, int coins)
        => coins >= 0 && totalCurrency >= coins && (long)totalCapacity - totalCurrency >= PostageCoins;

    internal static float ComputeMailboxX(float farmhouseX, float campfireX)
        => !float.IsFinite(farmhouseX) ? 0f
            : farmhouseX + (float.IsFinite(campfireX) && campfireX < farmhouseX
                ? -MailboxHorizontalOffset : MailboxHorizontalOffset);

    internal static int SelectStyleIndex(float farmhouseX, float campfireX)
    {
        float origin = float.IsFinite(campfireX) ? campfireX : 0f;
        float relativeX = farmhouseX - origin;
        if (!float.IsFinite(relativeX)) return 0;

        // Two-unit buckets absorb normal transform drift. Mix the signed bucket to avoid
        // repeated styles when farms lie on regularly spaced construction points.
        uint bucket = unchecked((uint)(int)MathF.Round(Math.Clamp(relativeX / 2f, -1e9f, 1e9f)));
        return (int)(MixPosition(bucket) % StyleCount);
    }

    private static uint MixPosition(uint value)
    {
        unchecked
        {
            value ^= value >> 16;
            value *= 0x7FEB352Du;
            value ^= value >> 15;
            value *= 0x846CA68Bu;
            return value ^ (value >> 16);
        }
    }

    internal static float ComputeRoundTripSeconds(float distanceToCampfire)
        => !float.IsFinite(distanceToCampfire) || distanceToCampfire <= 0f ? MinRoundTripSeconds
            : MinRoundTripSeconds + Math.Clamp(distanceToCampfire / 140f, 0f, 1f)
                * (MaxRoundTripSeconds - MinRoundTripSeconds);

    internal static float ComputeAwayCooldownSeconds(float distanceToCampfire)
        => Math.Max(2.5f, ComputeRoundTripSeconds(distanceToCampfire) - OutboundDurationSeconds - ReturnDurationSeconds);

    internal static int VisualCoinCount(int depositedCoins)
        => depositedCoins < 8 ? Math.Max(0, depositedCoins)
#if NETSTANDARD2_1
            : Math.Clamp(8 + (int)MonoBclCompat.Log2(depositedCoins), 8, 16);
#else
            : Math.Clamp(8 + (int)MathF.Log2(depositedCoins), 8, 16);
#endif

    internal static int ResolvePigeonFrame(FarmPigeonAction action, float elapsed, float totalDuration, int style = 0)
    {
        int start = action switch
        {
            FarmPigeonAction.Walk => 6,
            FarmPigeonAction.Peck => 14,
            FarmPigeonAction.Flutter => 20,
            FarmPigeonAction.Sunbathe => 26,
            FarmPigeonAction.FlyEmpty => 32,
            FarmPigeonAction.FlyLoaded => 38,
            FarmPigeonAction.Preen => 44,
            FarmPigeonAction.Stretch => 48,
            _ => 0,
        };

        if (!float.IsFinite(elapsed) || elapsed < 0f
            || !float.IsFinite(totalDuration) || totalDuration < 0f) return start;

        if (action == FarmPigeonAction.Sunbathe)
        {
            if (elapsed < 0.22f || (totalDuration > 0f && elapsed >= totalDuration - 0.18f)) return 26;
            if (elapsed < 0.54f) return 27;
            return SampleTimeline(SunbatheBreathTimeline, SunbatheBreathDuration, elapsed - 0.54f);
        }

        bool albatross = IsAlbatrossStyle(style);
        var (timeline, period) = action switch
        {
            FarmPigeonAction.Walk when albatross => (AlbatrossWalkTimeline, AlbatrossWalkCycle),
            FarmPigeonAction.Walk => (WalkTimeline, WalkTimelineDuration),
            FarmPigeonAction.Peck => (PeckTimeline, PeckCycle),
            FarmPigeonAction.Flutter => (FlutterTimeline, FlutterCycle),
            FarmPigeonAction.FlyEmpty when albatross => (AlbatrossFlyEmptyTimeline, AlbatrossEmptyFlightCycle),
            FarmPigeonAction.FlyEmpty => (FlyEmptyTimeline, EmptyFlightCycle),
            FarmPigeonAction.FlyLoaded when albatross => (AlbatrossFlyLoadedTimeline, AlbatrossLoadedFlightCycle),
            FarmPigeonAction.FlyLoaded => (FlyLoadedTimeline, FlyLoadedTimelineDuration),
            FarmPigeonAction.Preen => (PreenTimeline, PreenCycle),
            FarmPigeonAction.Stretch => (StretchTimeline, StretchCycle),
            _ => (IdleTimeline, IdleCycle),
        };

        // A positive clip duration holds the frame that was showing immediately before its end.
#if NETSTANDARD2_1
        if (totalDuration > 0f && elapsed >= totalDuration) elapsed = MonoBclCompat.BitDecrement(totalDuration);
#else
        if (totalDuration > 0f && elapsed >= totalDuration) elapsed = MathF.BitDecrement(totalDuration);
#endif
        return SampleTimeline(timeline, period, elapsed);
    }

    private static int SampleTimeline(FrameBeat[] timeline, float period, float elapsed)
    {
        float local = elapsed % period;
        float acc = 0f;
        for (int i = 0; i < timeline.Length; i++)
        {
            acc += timeline[i].Duration;
            if (local < acc) return timeline[i].Frame;
        }
        return timeline[timeline.Length - 1].Frame;
    }
}

internal static class FarmMailboxGrounding
{
    internal const float PigeonDepthOffset = -0.002f;
    internal const int BoxSortingOrderOffset = 0;
    internal const int PigeonSortingOrderOffset = 0;

    internal static bool TryResolveGroundY(bool hasCollider, bool enabled, bool activeInHierarchy, bool sameScene,
        bool isTrigger, bool axisAligned, float x, float minX, float maxX, float minY, float maxY, out float groundY)
    {
        groundY = 0f;
        if (!hasCollider || !enabled || !activeInHierarchy || !sameScene || isTrigger || !axisAligned
            || !float.IsFinite(x) || !float.IsFinite(minX) || !float.IsFinite(maxX)
            || !float.IsFinite(minY) || !float.IsFinite(maxY)
            || maxX <= minX || maxY <= minY || x < minX || x > maxX) return false;

        groundY = maxY;
        return true;
    }

    internal static bool TryResolveLayerDepths(float layerZ, out float mailboxZ, out float pigeonZ)
    {
        mailboxZ = pigeonZ = 0f;
        if (!float.IsFinite(layerZ)) return false;

        mailboxZ = layerZ;
        pigeonZ = layerZ + PigeonDepthOffset;
        return true;
    }
}

internal sealed class FarmMailboxPaymentReceipt
{
    internal long Payer { get; private set; }
    private bool _consumed;

    internal bool TryArm(long payer)
    {
        if (Payer != 0 || payer == 0) return false;
        Payer = payer;
        return true;
    }

    internal bool IsArmedFor(long payer) => Payer != 0 && Payer == payer && !_consumed;
    internal bool WasConsumedBy(long payer) => Payer != 0 && Payer == payer && _consumed;

    internal bool Consume(long payer, bool completed, int coins)
    {
        if (!IsArmedFor(payer) || !completed || coins != FarmMailboxPolicy.PostageCoins) return false;
        _consumed = true;
        return true;
    }

    internal void Reset()
    {
        Payer = 0;
        _consumed = false;
    }
}

internal sealed class FarmMailboxActorState
{
    private const float HopSeconds = 0.35f;
    private const float MinForageStep = 0.24f;
    private const float MaxForageStep = 0.48f;
    private const float FlightDistance = 6.5f;
    private const float FlightHeight = 5.2f;

    private readonly int _style;
    private uint _random;
    private float _mailboxX;
    private float _mailboxY;
    private float _elapsed;
    private float _duration;
    private float _startX;
    private float _startY;
    private float _walkTarget;
    private float _awayDuration;
    private int _campDirection;
    private int _foragePecksRemaining;

    internal FarmMailboxPhase Phase { get; private set; }
    internal int MailboxVisualState => Phase switch
    {
        FarmMailboxPhase.IdleReady => 0,
        FarmMailboxPhase.AwayCooldown or FarmMailboxPhase.ReturningFlight => 2,
        _ => 1,
    };
    internal PigeonGroundActivity GroundActivity { get; private set; }
    internal int PigeonFrame { get; private set; }
    internal float PigeonX { get; private set; }
    internal float PigeonY { get; private set; }
    internal bool FacingRight { get; private set; }
    internal bool PigeonVisible => Phase != FarmMailboxPhase.AwayCooldown;
    internal float PigeonAlpha { get; private set; } = 1f;
    internal bool IsAcceptingPayment => Phase == FarmMailboxPhase.IdleReady;

    private float PerchY => _mailboxY + FarmMailboxPolicy.MailboxPerchOffsetY;
    private float FlightX => _mailboxX + _campDirection * FlightDistance;
    private float FlightY => _mailboxY + FlightHeight;
    private float CurrentWalkSpeed => FarmMailboxPolicy.IsAlbatrossStyle(_style) ? 0.45f : 0.60f;

    internal FarmMailboxActorState(float mailboxX, float mailboxY, uint seed, int style = 0)
    {
        _style = style;
        _random = seed != 0 ? seed : 0xA341316Cu;
        _mailboxX = PigeonX = mailboxX;
        _mailboxY = PigeonY = mailboxY;
        FacingRight = NextRandom() < 0.5f;
        StartGround(PigeonGroundActivity.Idle, FarmMailboxPolicy.IdleCycle);
    }

    internal bool BeginDelivery(float mailboxX, float mailboxY, float campfireX)
    {
        if (!IsAcceptingPayment || !float.IsFinite(mailboxX) || !float.IsFinite(mailboxY)) return false;
        _foragePecksRemaining = 0;
        _mailboxX = mailboxX;
        _mailboxY = mailboxY;
        _campDirection = !float.IsFinite(campfireX) || campfireX >= mailboxX ? 1 : -1;
        _awayDuration = FarmMailboxPolicy.ComputeAwayCooldownSeconds(MathF.Abs(campfireX - mailboxX));
        Face(mailboxX);
        StartPhase(FarmMailboxPhase.RecallToBox, FarmMailboxPolicy.RecallDurationSeconds);
        return true;
    }

    internal void Tick(float dt)
    {
        if (!(dt > 0f) || !float.IsFinite(dt)) return;

        // Bound ambient work after a long stall while still allowing a whole delivery to complete.
        float remaining = Math.Min(dt, 60f);
        while (remaining > 0f)
        {
            float untilTransition = _duration - _elapsed;
            if (remaining < untilTransition)
            {
                _elapsed += remaining;
                UpdatePose();
                return;
            }

            _elapsed = _duration;
            UpdatePose();
            remaining -= untilTransition;
            if (IsAcceptingPayment) AdvanceGround();
            else AdvanceDelivery();
        }
    }

    private void StartPhase(FarmMailboxPhase phase, float duration)
    {
        Phase = phase;
        StartMotion(duration);
    }

    private void StartGround(PigeonGroundActivity activity, float duration)
    {
        GroundActivity = activity;
        StartMotion(duration);
    }

    private void StartMotion(float duration)
    {
        _startX = PigeonX;
        _startY = PigeonY;
        _elapsed = 0f;
        _duration = duration;
        UpdatePose();
    }

    private void AdvanceDelivery()
    {
        switch (Phase)
        {
            case FarmMailboxPhase.RecallToBox:
                StartPhase(FarmMailboxPhase.Transferring, FarmMailboxPolicy.TransferDurationSeconds);
                break;
            case FarmMailboxPhase.Transferring:
                FacingRight = _campDirection > 0;
                StartPhase(FarmMailboxPhase.OutboundFlight, FarmMailboxPolicy.OutboundDurationSeconds);
                break;
            case FarmMailboxPhase.OutboundFlight:
                StartPhase(FarmMailboxPhase.AwayCooldown, _awayDuration);
                break;
            case FarmMailboxPhase.AwayCooldown:
                FacingRight = _campDirection < 0;
                StartPhase(FarmMailboxPhase.ReturningFlight, FarmMailboxPolicy.ReturnDurationSeconds);
                break;
            case FarmMailboxPhase.ReturningFlight:
                Phase = FarmMailboxPhase.IdleReady;
                StartGround(PigeonGroundActivity.PerchIdle, 1f);
                break;
        }
    }

    private void AdvanceGround()
    {
        switch (GroundActivity)
        {
            case PigeonGroundActivity.HopToPerch:
                StartGround(PigeonGroundActivity.PerchIdle, NextRestDuration());
                return;
            case PigeonGroundActivity.PerchIdle:
                StartGround(PigeonGroundActivity.HopToGround, HopSeconds);
                return;
            case PigeonGroundActivity.Peck when _foragePecksRemaining > 0:
                _foragePecksRemaining--;
                StartForageStep();
                return;
            case PigeonGroundActivity.ForageStep:
                StartGround(PigeonGroundActivity.Peck, FarmMailboxPolicy.PeckCycle);
                return;
            case PigeonGroundActivity.Walk:
            case PigeonGroundActivity.Peck:
            case PigeonGroundActivity.Flutter:
            case PigeonGroundActivity.Preen:
            case PigeonGroundActivity.Stretch:
            case PigeonGroundActivity.HopToGround:
                StartGround(PigeonGroundActivity.Idle, NextRestDuration());
                return;
        }

        // Balanced ground variety after each calm rest; steady-state resting stays ~76-79%.
        float choice = NextRandom();
        if (choice < 0.07f)
        {
            Face(_mailboxX);
            StartGround(PigeonGroundActivity.HopToPerch, HopSeconds);
        }
        else if (choice < 0.14f)
            StartGround(PigeonGroundActivity.Sunbathe, 5.0f + 4.0f * NextRandom());
        else if (choice < 0.34f)
        {
            float width = FarmMailboxPolicy.GroundRoamHalfWidth;
            _walkTarget = _mailboxX + (2f * NextRandom() - 1f) * width;
            if (MathF.Abs(_walkTarget - PigeonX) < 0.25f)
                _walkTarget = _mailboxX + (PigeonX >= _mailboxX ? -width : width);
            Face(_walkTarget);
            StartGround(PigeonGroundActivity.Walk, MathF.Abs(_walkTarget - PigeonX) / CurrentWalkSpeed);
        }
        else if (choice < 0.62f)
        {
            _foragePecksRemaining = NextRandom() < 0.45f ? 1 : 2;
            StartGround(PigeonGroundActivity.Peck, FarmMailboxPolicy.PeckCycle);
        }
        else if (choice < 0.76f)
            StartGround(PigeonGroundActivity.Preen, FarmMailboxPolicy.PreenCycle * (NextRandom() < 0.5f ? 1f : 2f));
        else if (choice < 0.90f)
            StartGround(PigeonGroundActivity.Stretch, FarmMailboxPolicy.StretchCycle);
        else
            StartGround(PigeonGroundActivity.Flutter, FarmMailboxPolicy.FlutterCycle);
    }

    private float NextRestDuration() => FarmMailboxPolicy.MinRestBufferSeconds
        + (FarmMailboxPolicy.MaxRestBufferSeconds - FarmMailboxPolicy.MinRestBufferSeconds)
            * MathF.Min(NextRandom(), NextRandom());

    private void StartForageStep()
    {
        float left = _mailboxX - FarmMailboxPolicy.GroundRoamHalfWidth;
        float right = _mailboxX + FarmMailboxPolicy.GroundRoamHalfWidth;
        float direction = FacingRight ? 1f : -1f;
        // Turn before the minimum step would be clipped, including when less than 0.20 units remain.
        if ((FacingRight ? right - PigeonX : PigeonX - left) < MinForageStep) direction = -direction;
        float distance = Lerp(MinForageStep, MaxForageStep, NextRandom());
        _walkTarget = Math.Clamp(PigeonX + direction * distance, left, right);
        Face(_walkTarget);
        StartGround(PigeonGroundActivity.ForageStep, MathF.Abs(_walkTarget - PigeonX) / CurrentWalkSpeed);
    }

    private void UpdatePose()
    {
        float t = Math.Clamp(_elapsed / _duration, 0f, 1f);
        PigeonAlpha = 1f;
        switch (Phase)
        {
            case FarmMailboxPhase.IdleReady:
                UpdateGroundPose(t);
                break;
            case FarmMailboxPhase.RecallToBox:
                Hop(_mailboxX, PerchY, t, _startX == _mailboxX && _startY == PerchY ? 0.11f : 0.33f);
                break;
            case FarmMailboxPhase.Transferring:
                if (_elapsed < FarmMailboxPolicy.TransferFlutterSeconds) Animate(FarmPigeonAction.Flutter);
                else PigeonFrame = FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Idle,
                    _elapsed - FarmMailboxPolicy.TransferFlutterSeconds, 0f, _style);
                break;
            case FarmMailboxPhase.OutboundFlight:
                PigeonX = Lerp(_mailboxX, FlightX, t);
                PigeonY = Lerp(PerchY, FlightY, t * (2f - t));
                PigeonAlpha = Smooth(Math.Clamp((_duration - _elapsed) / 0.30f, 0f, 1f));
                Animate(FarmPigeonAction.FlyLoaded);
                break;
            case FarmMailboxPhase.AwayCooldown:
                PigeonAlpha = 0f;
                break;
            case FarmMailboxPhase.ReturningFlight:
                PigeonX = Lerp(FlightX, _mailboxX, t * (2f - t));
                PigeonY = Lerp(FlightY, PerchY, t * (2f - t));
                PigeonAlpha = Smooth(Math.Clamp(_elapsed / 0.25f, 0f, 1f));
                Animate(FarmPigeonAction.FlyEmpty);
                break;
        }
    }

    private void UpdateGroundPose(float t)
    {
        switch (GroundActivity)
        {
            case PigeonGroundActivity.Walk:
            case PigeonGroundActivity.ForageStep:
                PigeonX = Lerp(_startX, _walkTarget, t);
                Animate(FarmPigeonAction.Walk);
                break;
            case PigeonGroundActivity.Peck:
                Animate(FarmPigeonAction.Peck);
                break;
            case PigeonGroundActivity.Flutter:
                Animate(FarmPigeonAction.Flutter);
                break;
            case PigeonGroundActivity.Sunbathe:
                Animate(FarmPigeonAction.Sunbathe);
                break;
            case PigeonGroundActivity.Preen:
                Animate(FarmPigeonAction.Preen);
                break;
            case PigeonGroundActivity.Stretch:
                Animate(FarmPigeonAction.Stretch);
                break;
            case PigeonGroundActivity.HopToPerch:
                Hop(_mailboxX, PerchY, t, 0.26f);
                break;
            case PigeonGroundActivity.HopToGround:
                Hop(_mailboxX, _mailboxY, t, 0.22f);
                break;
            default:
                Animate(FarmPigeonAction.Idle);
                break;
        }
    }

    private void Hop(float targetX, float targetY, float t, float arc)
    {
        float eased = Smooth(t);
        PigeonX = Lerp(_startX, targetX, eased);
        PigeonY = Lerp(_startY, targetY, eased) + 4f * arc * t * (1f - t);
        PigeonFrame = FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.FlyEmpty,
            t * FarmMailboxPolicy.EmptyFlightCycle, FarmMailboxPolicy.EmptyFlightCycle, style: 0);
    }

    private void Animate(FarmPigeonAction action)
        => PigeonFrame = FarmMailboxPolicy.ResolvePigeonFrame(action, _elapsed, _duration, _style);

    private void Face(float x)
    {
        if (x != PigeonX) FacingRight = x > PigeonX;
    }

    private float NextRandom()
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return (_random >> 8) * (1f / 16777216f);
    }

    private static float Lerp(float start, float end, float t) => start + (end - start) * t;
    private static float Smooth(float t) => t * t * (3f - 2f * t);
}

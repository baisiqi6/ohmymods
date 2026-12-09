using System;

namespace KingdomEnhancedMod;

internal enum FarmPigeonAction { Idle, Walk, Peck, Flutter, Sunbathe, FlyEmpty, FlyLoaded }
internal enum FarmMailboxPhase { IdleReady, RecallToBox, Transferring, OutboundFlight, AwayCooldown, ReturningFlight }
internal enum PigeonGroundActivity { Idle, Walk, Peck, Flutter, Sunbathe, PerchIdle, HopToPerch, HopToGround }

internal static class FarmMailboxPolicy
{
    internal const int PostageCoins = 2;
    internal const int StyleCount = 3;
    internal const int PigeonFramesPerStyle = 44;
    internal const float MinRoundTripSeconds = 8f;
    internal const float MaxRoundTripSeconds = 18f;
    internal const float RecallDurationSeconds = 0.42f;
    internal const float TransferDurationSeconds = 0.90f;
    internal const float OutboundDurationSeconds = 1.35f;
    internal const float ReturnDurationSeconds = 1.25f;
    internal const float MailboxPerchOffsetY = 35f / 32f;
    internal const float MailboxHorizontalOffset = 2.6f;
    internal const float GroundRoamHalfWidth = 1.15f;
    internal const float IdleCycle = 6 * 0.24f;
    internal const float PeckCycle = 6 * 0.14f;
    internal const float FlutterCycle = 6 * 0.11f;
    internal const float EmptyFlightCycle = 6 * 0.085f;

    internal static bool IsEligibleFarmhouse(int level, bool isStable) => level >= 2 || isStable;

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
            : Math.Clamp(8 + (int)MathF.Log2(depositedCoins), 8, 16);

    internal static int ResolvePigeonFrame(FarmPigeonAction action, float elapsed, float totalDuration)
    {
        var (start, count, step) = action switch
        {
            FarmPigeonAction.Walk => (6, 8, 0.105f),
            FarmPigeonAction.Peck => (14, 6, 0.14f),
            FarmPigeonAction.Flutter => (20, 6, 0.11f),
            FarmPigeonAction.Sunbathe => (26, 6, 0.36f),
            FarmPigeonAction.FlyEmpty => (32, 6, 0.085f),
            FarmPigeonAction.FlyLoaded => (38, 6, 0.095f),
            _ => (0, 6, 0.24f),
        };

        if (!float.IsFinite(elapsed) || elapsed < 0f
            || !float.IsFinite(totalDuration) || totalDuration < 0f) return start;

        if (action == FarmPigeonAction.Sunbathe)
        {
            if (elapsed < 0.22f || (totalDuration > 0f && elapsed >= totalDuration - 0.18f)) return start;
            if (elapsed < 0.48f) return start + 1;
            return 28 + LoopFrame(elapsed - 0.48f, step, 4);
        }

        // A positive clip duration holds the frame that was showing immediately before its end.
        if (totalDuration > 0f && elapsed >= totalDuration) elapsed = MathF.BitDecrement(totalDuration);
        return start + LoopFrame(elapsed, step, count);
    }

    private static int LoopFrame(float elapsed, float step, int count)
        => Math.Min(count - 1, (int)((elapsed % (step * count)) / step));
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
    private const float WalkSpeed = 0.60f;
    private const float FlightDistance = 6.5f;
    private const float FlightHeight = 5.2f;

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

    internal FarmMailboxActorState(float mailboxX, float mailboxY, uint seed)
    {
        _random = seed != 0 ? seed : 0xA341316Cu;
        _mailboxX = PigeonX = mailboxX;
        _mailboxY = PigeonY = mailboxY;
        FacingRight = NextRandom() < 0.5f;
        StartGround(PigeonGroundActivity.Idle, FarmMailboxPolicy.IdleCycle);
    }

    internal bool BeginDelivery(float mailboxX, float mailboxY, float campfireX)
    {
        if (!IsAcceptingPayment || !float.IsFinite(mailboxX) || !float.IsFinite(mailboxY)) return false;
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
                StartGround(PigeonGroundActivity.PerchIdle, FarmMailboxPolicy.IdleCycle * (1f + NextRandom()));
                return;
            case PigeonGroundActivity.PerchIdle:
                StartGround(PigeonGroundActivity.HopToGround, HopSeconds);
                return;
            case PigeonGroundActivity.HopToGround:
                StartGround(PigeonGroundActivity.Idle, FarmMailboxPolicy.IdleCycle);
                return;
        }

        float choice = NextRandom();
        if (choice < 0.14f)
        {
            Face(_mailboxX);
            StartGround(PigeonGroundActivity.HopToPerch, HopSeconds);
        }
        else if (choice < 0.43f)
        {
            float width = FarmMailboxPolicy.GroundRoamHalfWidth;
            _walkTarget = _mailboxX + (2f * NextRandom() - 1f) * width;
            if (MathF.Abs(_walkTarget - PigeonX) < 0.25f)
                _walkTarget = _mailboxX + (PigeonX >= _mailboxX ? -width : width);
            Face(_walkTarget);
            StartGround(PigeonGroundActivity.Walk, MathF.Abs(_walkTarget - PigeonX) / WalkSpeed);
        }
        else if (choice < 0.65f)
            StartGround(PigeonGroundActivity.Peck, FarmMailboxPolicy.PeckCycle * (NextRandom() < 0.65f ? 1f : 2f));
        else if (choice < 0.76f)
            StartGround(PigeonGroundActivity.Flutter, FarmMailboxPolicy.FlutterCycle);
        else if (choice < 0.88f)
            StartGround(PigeonGroundActivity.Sunbathe, 2.6f + 1.6f * NextRandom());
        else
            StartGround(PigeonGroundActivity.Idle, FarmMailboxPolicy.IdleCycle);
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
                if (_elapsed < FarmMailboxPolicy.FlutterCycle) Animate(FarmPigeonAction.Flutter);
                else PigeonFrame = FarmMailboxPolicy.ResolvePigeonFrame(FarmPigeonAction.Idle,
                    _elapsed - FarmMailboxPolicy.FlutterCycle, 0f);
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
            t * FarmMailboxPolicy.EmptyFlightCycle, FarmMailboxPolicy.EmptyFlightCycle);
    }

    private void Animate(FarmPigeonAction action)
        => PigeonFrame = FarmMailboxPolicy.ResolvePigeonFrame(action, _elapsed, _duration);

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

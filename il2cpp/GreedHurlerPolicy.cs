using System;
using System.Buffers.Binary;

namespace KingdomEnhancedMod;

internal static class GreedHurlerPolicy
{
    internal const float MainPixelsPerUnit = 32f, VictimPixelsPerUnit = 32f;
    internal const int MainFrames = 55, VictimFrames = 6;
    internal const int ReleaseFrame = 32, MaxThrows = 2, MaxBlueprints = 256;
    internal const int WallDamageMin = 10, WallDamageMax = 12, WallDamageNominal = 11, UnitMeleeDamage = 4;
    internal const float MeleeCameraShake = 0.5f;
    internal const float GrabFrameSeconds = 0.09f, WindupSeconds = 0.45f;
    internal const float FlightSeconds = 0.65f, SquashSeconds = 0.15f, DeathSeconds = 1.65f;
    internal const float MeleeFrameSeconds = 0.085f, MeleeCooldown = 1.4f;
    internal const float MeleeImpactSeconds = 5f * MeleeFrameSeconds;
    internal const float ThrowSoundProgressLimit = 0.15f;

    internal static bool ShouldPlayThrowSound(bool alreadyReleased, float progress) =>
        !alreadyReleased && float.IsFinite(progress) && progress >= 0f && progress < ThrowSoundProgressLimit;

    internal static bool ShouldTriggerMeleeImpact(Pose pose, bool impactDone, float elapsed) =>
        pose == Pose.Melee && !impactDone && float.IsFinite(elapsed) && elapsed >= MeleeImpactSeconds;
    internal const float CaptureRange = 2.5f, AbortCooldown = 2f, FlashSeconds = 0.2f;
    internal const float DefaultWalkSpeed = 0.8f, MaxApproachSpeed = 1.6f;

    internal static float FlashAlpha(float remaining, float baseAlpha)
    {
        if (!float.IsFinite(remaining) || !float.IsFinite(baseAlpha) || remaining <= 0f || baseAlpha <= 0f)
            return 0f;
        return Math.Clamp(remaining / FlashSeconds, 0f, 1f) * Math.Clamp(baseAlpha, 0f, 1f);
    }

    internal static float ApproachSpeed(float walkSpeed, float waveMultiplier, bool hasEngaged)
    {
        if (!float.IsFinite(walkSpeed) || walkSpeed <= 0f) return 0f;
        if (hasEngaged) return walkSpeed;
        float mult = float.IsFinite(waveMultiplier) && waveMultiplier > 0f ? waveMultiplier : 0f;
        return Math.Min(MaxApproachSpeed, walkSpeed * 2f * mult);
    }

    internal enum Pose : byte { Walk, Melee, Hit, Idle, Death, Grab }
    internal enum Event : byte { Appear = 1, ActionState, ThrowStart, ThrowAbort }
    internal enum Windup { Hold, Release, Abort }

    private static readonly (int X, int Y)[] Hands = { (68, 57), (72, 60), (72, 42), (57, 15), (51, 12), (81, 20) };
    private static readonly (int X, int Y)[] Grips = { (16, 24), (16, 16), (16, 16), (16, 16), (16, 16), (16, 31) };

    internal static float CarrierMass(float originalMass) => Math.Max(originalMass * 3f, 15f);
    internal static float CarrierImpulseScale(float originalMass) => originalMass / CarrierMass(originalMass);

    internal static int WaveCount(int day, int startDay, bool bloodMoon)
    {
        startDay = Math.Clamp(startDay, 1, 50);
        int effectiveStart = bloodMoon ? Math.Max(1, startDay - 5) : startDay;
        if (day < effectiveStart) return 0;
        return day >= startDay + (bloodMoon ? 10 : 15) ? 2 : 1;
    }

    internal static (int X, int Y) MainCell(int frame) => (frame % 8 * 96, (6 - frame / 8) * 72);
    internal static int VictimCellX(int frame) => frame * 32;

    internal static (float X, float Y) GripOffset(int frame, int victimFrame, int facing)
    {
        var (hx, hy) = Hands[frame - 27];
        var (gx, gy) = Grips[victimFrame];
        return (((hx - 48f) / MainPixelsPerUnit - (gx - 16f) / VictimPixelsPerUnit) * facing,
            (72f - hy) / MainPixelsPerUnit - (32f - gy) / VictimPixelsPerUnit);
    }

    internal static int Frame(Pose pose, float elapsed) => pose switch
    {
        Pose.Walk => (int)(elapsed / 0.075f) % 16,
        Pose.Melee => 16 + Math.Min(9, (int)(elapsed / MeleeFrameSeconds)),
        Pose.Hit => 26,
        Pose.Death => 43 + Math.Min(11, (int)(elapsed / (DeathSeconds / 12))),
        Pose.Grab => elapsed < WindupSeconds
            ? 27 + Math.Min(4, (int)(elapsed / GrabFrameSeconds))
            : ReleaseFrame + Math.Min(2, (int)((elapsed - WindupSeconds) / GrabFrameSeconds)),
        _ => 35 + (int)(elapsed / 0.12f) % 8
    };

    internal static int HeldFrame(int mainFrame) => mainFrame < 29 ? 0 : 1 + (mainFrame - 29) % 2;

    internal static bool CanThrow(int used, float cooldown, bool canAct) =>
        used < MaxThrows && cooldown <= 0 && canAct;

    internal static Windup ResolveWindup(float elapsed, bool canAct, bool victimValid) =>
        !canAct || !victimValid ? Windup.Abort : elapsed >= WindupSeconds ? Windup.Release : Windup.Hold;

    internal static bool IsOutsideWall(float x, float wallX, int facing)
    {
        float distance = (wallX - x) * facing;
        return distance >= 0.4f && distance <= 5f;
    }

    internal static float AbortX(float originalX, float wallX, int facing) =>
        facing > 0 ? Math.Min(originalX, wallX - 0.6f) : Math.Max(originalX, wallX + 0.6f);

    internal static bool PreferVictim(bool masked, float distanceSquared, bool bestMasked, float bestDistanceSquared) =>
        distanceSquared <= CaptureRange * CaptureRange
        && (masked == bestMasked ? distanceSquared < bestDistanceSquared : !masked);

    internal static bool TryLanding(float wallX, float campX, int facing, float monarchOneX, float monarchTwoX, out float landX)
    {
        landX = 0;
        float wallToCamp = (campX - wallX) * facing;
        if (wallToCamp < 6.5f) return false;

        float maxDepth = Math.Min(6f, wallToCamp - 3f);
        float preferred = Math.Min(4.75f, maxDepth);
        Span<float> depths = stackalloc float[]
        {
            preferred, 3.5f, maxDepth,
            (monarchOneX - wallX) * facing - 2f, (monarchOneX - wallX) * facing + 2f,
            (monarchTwoX - wallX) * facing - 2f, (monarchTwoX - wallX) * facing + 2f
        };
        float best = float.PositiveInfinity;
        foreach (float depth in depths)
        {
            float x = wallX + depth * facing;
            if (depth < 3.5f || depth > maxDepth || Math.Abs(x - monarchOneX) < 2f || Math.Abs(x - monarchTwoX) < 2f)
                continue;
            float distance = Math.Abs(depth - preferred);
            if (distance >= best) continue;
            best = distance;
            landX = x;
        }
        return !float.IsPositiveInfinity(best);
    }

    internal static (float X, float Y, int Frame) FlightAt(float elapsed, in ThrowPath path)
    {
        if (elapsed >= path.Flight) return (path.LandX, path.LandY, 5);
        float t = Math.Clamp(elapsed / path.Flight, 0f, 1f);
        return (path.StartX + (path.LandX - path.StartX) * t,
            path.StartY + (path.LandY - path.StartY) * t + 4f * 2.8f * t * (1f - t),
            3 + (int)(elapsed / 0.09f) % 2);
    }

    internal readonly record struct ThrowPath(float StartX, float StartY, float LandX, float LandY,
        float Windup, float Flight, float Squash, float Progress = 0f);

    internal readonly record struct Message(Event Kind, int HurlerId, int VictimId, sbyte Facing, Pose Pose, ThrowPath Path);
    internal const int MaxWireBytes = 37;

    internal static int Encode(Span<byte> bytes, in Message message)
    {
        int count = WireSize(message.Kind);
        if (count == 0 || bytes.Length < count || !Valid(message)) return 0;
        BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)message.HurlerId);
        if (message.Kind is Event.Appear or Event.ActionState)
        {
            bytes[2] = (byte)message.Pose;
            bytes[3] = unchecked((byte)message.Facing);
        }
        else
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.Slice(2), (short)message.VictimId);
            var path = message.Path;
            if (message.Kind == Event.ThrowAbort)
            {
                WriteFloat(bytes.Slice(4), path.LandX);
                WriteFloat(bytes.Slice(8), path.LandY);
            }
            else
            {
                bytes[4] = unchecked((byte)message.Facing);
                WriteFloat(bytes.Slice(5), path.StartX);
                WriteFloat(bytes.Slice(9), path.StartY);
                WriteFloat(bytes.Slice(13), path.LandX);
                WriteFloat(bytes.Slice(17), path.LandY);
                WriteFloat(bytes.Slice(21), path.Windup);
                WriteFloat(bytes.Slice(25), path.Flight);
                WriteFloat(bytes.Slice(29), path.Squash);
                WriteFloat(bytes.Slice(33), path.Progress);
            }
        }
        return count;
    }

    internal static bool Decode(byte kind, ReadOnlySpan<byte> bytes, out Message message)
    {
        message = default;
        Event type = (Event)kind;
        int count = WireSize(type);
        if (count == 0 || bytes.Length != count) return false;

        int hurlerId = BinaryPrimitives.ReadInt16LittleEndian(bytes);
        if (type is Event.Appear or Event.ActionState)
            message = new(type, hurlerId, 0, unchecked((sbyte)bytes[3]), (Pose)bytes[2], default);
        else
        {
            int victimId = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(2));
            message = type == Event.ThrowAbort
                ? new(type, hurlerId, victimId, 0, default,
                    new(0, 0, ReadFloat(bytes.Slice(4)), ReadFloat(bytes.Slice(8)), 0, 0, 0))
                : new(type, hurlerId, victimId, unchecked((sbyte)bytes[4]), Pose.Grab,
                    new(ReadFloat(bytes.Slice(5)), ReadFloat(bytes.Slice(9)), ReadFloat(bytes.Slice(13)),
                        ReadFloat(bytes.Slice(17)), ReadFloat(bytes.Slice(21)), ReadFloat(bytes.Slice(25)), ReadFloat(bytes.Slice(29)),
                        ReadFloat(bytes.Slice(33))));
        }
        return Valid(message);
    }

    private static int WireSize(Event kind) => kind switch
    {
        Event.Appear or Event.ActionState => 4,
        Event.ThrowStart => MaxWireBytes,
        Event.ThrowAbort => 12,
        _ => 0
    };

    private static bool Valid(in Message message)
    {
        if (message.HurlerId is < 1 or > short.MaxValue) return false;
        if (message.Kind is Event.Appear or Event.ActionState)
            return message.Facing is -1 or 1 && message.Pose <= Pose.Death;
        if (message.VictimId is < 1 or > short.MaxValue || message.VictimId == message.HurlerId) return false;

        var path = message.Path;
        if (!float.IsFinite(path.LandX) || !float.IsFinite(path.LandY)) return false;
        if (message.Kind == Event.ThrowAbort) return true;
        return message.Facing is -1 or 1 && float.IsFinite(path.StartX) && float.IsFinite(path.StartY)
            && path.Windup is >= 0f and <= WindupSeconds && path.Flight is > 0f and <= FlightSeconds
            && path.Squash is > 0f and <= SquashSeconds
            && float.IsFinite(path.Progress) && path.Progress >= 0f && path.Progress <= path.Flight + path.Squash
            && (path.Windup == 0f || path.Progress == 0f);
    }

    internal static bool IsMeleeAhead(float originX, float targetX, sbyte facing) =>
        (targetX - originX) * facing >= 0f;

    internal static bool IsMeleeUnitInRange(float originX, float unitX, sbyte facing, float wallLimit) =>
        IsMeleeAhead(originX, unitX, facing) && unitX * facing < wallLimit;

    private static void WriteFloat(Span<byte> bytes, float value) =>
        BinaryPrimitives.WriteInt32LittleEndian(bytes, BitConverter.SingleToInt32Bits(value));
    private static float ReadFloat(ReadOnlySpan<byte> bytes) =>
        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes));
}

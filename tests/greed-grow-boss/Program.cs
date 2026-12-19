using System;
using System.Buffers.Binary;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.GreedGrowBossPolicy;

Action[] cases = { ChanceCurve, HitMatrix, DoubledHealth, LifetimeTracking, FrameClock, WireCodec };
foreach (var test in cases)
{
    test();
    Console.WriteLine("PASS " + test.Method.Name);
}
Console.WriteLine($"{cases.Length} cases passed.");

static void ChanceCurve()
{
    Near(0f, ComputeChance(9, 10, 5, false));
    Near(0f, ComputeChance(9, 10, 5, true));
    for (int offset = 0; offset <= 40; offset++)
    {
        float regular = (1f + 0.1f * offset) / 100f;
        Near(regular, ComputeChance(10 + offset, 10, 5, false));
        Near(regular * 1.5f, ComputeChance(10 + offset, 10, 5, true));
    }
    Near(0.05f, ComputeChance(int.MaxValue, 10, 5, false));
    Near(0.075f, ComputeChance(int.MaxValue, 10, 5, true));
    Near(0.01f, ComputeChance(10, 10, 1, false));
    Near(0.015f, ComputeChance(51, 10, 1, true));
    Near(0.20f, ComputeChance(90, 50, 20, false));
    Near(0.243f, ComputeChance(82, 50, 20, true));
    Near(0.25f, ComputeChance(89, 50, 20, true));
    Near(0.25f, ComputeChance(90, 50, 20, true));
}

static void HitMatrix()
{
    Check(Hit(1, 1), "unmasked lethal");
    Check(Hit(1, 3), "unmasked overkill");
    Check(Hit(2, 1, mask: true), "mask breaks at one HP");
    Check(Hit(3, 3, mask: true), "one hit kills masked Troll");
    Check(Hit(3, 4, mask: true), "one hit overkills masked Troll");
    Check(!Hit(3, 1, mask: true), "mask survives");
    Check(!Hit(1, 1, mask: true), "stale mask at one HP");
    Check(!Hit(2, 2), "unmasked Troll above one HP");
    Check(!Hit(0, 1), "dead");
    Check(!Hit(1, 0), "zero damage");
    Check(!Hit(1, -1), "negative damage");
    Check(!Hit(1, 1, friendly: true), "friendly");
    Check(!Hit(1, 1, playerControlled: true), "player-controlled Troll");
    Check(!Hit(1, 1, retreating: true), "retreat");
    Check(!Hit(1, 1, self: true), "self-damage");
    Check(!Hit(1, 1, fatal: true), "native fatal damage");
    Check(!Hit(1, 1, loot: true), "loot, puzzle or page");
    Check(MaxConcurrentTransforms == 3 && Hit(1, 1, active: 2) && !Hit(1, 1, active: 3), "three transforms");
}

static void DoubledHealth()
{
    var health = new EnemyHealthPolicy();
    int Applied(int id, int damage) => health.ApplyDamage(id, damage, false, false).AppliedDamage;
    Check(!Hit(1, Applied(1, 1)), "zero applied damage does not consume roll");
    Check(Hit(1, Applied(1, 1)), "second odd hit applies one");
    Check(!Hit(3, Applied(2, 2), mask: true), "raw hit would break mask, halved hit does not");
    Check(Hit(3, Applied(2, 4), mask: true), "halved hit breaks mask");
    Check(Hit(3, Applied(3, 6), mask: true), "halved hit kills through mask");
}

static bool Hit(int hp, int damage, bool mask = false, bool friendly = false, bool retreating = false,
    bool self = false, bool fatal = false, bool loot = false, int active = 0, bool playerControlled = false)
    => CanEvaluateHit(hp, damage, mask, friendly, retreating, self, fatal, loot, active, playerControlled);

static void LifetimeTracking()
{
    var tracker = new EvaluationTracker();
    Check(tracker.TryMarkEvaluated(1) && !tracker.TryMarkEvaluated(1), "one roll per lifetime");
    tracker.Reset(1);
    Check(tracker.TryMarkEvaluated(1), "pooled lifetime can roll again");
    for (int id = 2; id <= MaxEvaluatedTrolls; id++)
        Check(tracker.TryMarkEvaluated(id), "new lifetime");
    Check(MaxEvaluatedTrolls == 4096 && !tracker.TryMarkEvaluated(1), "holds exactly 4096 evaluated IDs");
    Check(tracker.TryMarkEvaluated(MaxEvaluatedTrolls + 1), "pool overflow admits new ID");
    Check(!tracker.TryMarkEvaluated(2), "second evaluated ID still tracked");
    Check(tracker.TryMarkEvaluated(1) && tracker.TryMarkEvaluated(2), "overflow evicts in FIFO order");
    tracker.Reset(100);
    Check(tracker.TryMarkEvaluated(100) && !tracker.TryMarkEvaluated(100), "reset removes the old FIFO entry");
    tracker.Clear();
    Check(tracker.TryMarkEvaluated(100), "new session clears all lifetimes");
}

static void FrameClock()
{
    Check(ComputeFrameIndex(-0.01f) == -1 && ComputeFrameIndex(float.NaN) == -1, "invalid age");
    for (int frame = 0; frame < 18; frame++)
    {
        Check(ComputeFrameIndex(frame / 10f) == frame, $"start of frame {frame}");
        Check(ComputeFrameIndex((frame + 0.9f) / 10f) == frame, $"end of frame {frame}");
    }
    Check(ComputeFrameIndex(MathF.BitDecrement(1.8f)) == 17, "last playable instant");
    Check(ComputeFrameIndex(1.8f) == -1 && ComputeFrameIndex(2f) == -1, "animation finished");
}

static void WireCodec()
{
    Span<byte> payload = stackalloc byte[WireBytes];
    Check(WireKindTransform == 1 && WireBytes == 6, "wire constants");
    foreach (int id in new[] { 1, 0x1234, short.MaxValue })
    foreach (sbyte sign in new sbyte[] { -1, 1 })
    {
        Check(TryEncodeTransform(payload, id, sign), "encode valid transform");
        Check(payload[0] == (byte)id && payload[1] == (byte)(id >> 8) && payload[2] == 0
            && payload[3] == 0 && payload[4] == unchecked((byte)sign) && payload[5] == 0, "LE payload");
        Check(TryDecodeTransform(payload, out int decodedId, out sbyte decodedSign)
            && decodedId == id && decodedSign == sign, "round trip");
    }
    foreach (int length in new[] { 0, 5, 7 })
    {
        var invalid = new byte[length];
        Check(!TryEncodeTransform(invalid, 1, 1) && !TryDecodeTransform(invalid, out _, out _), "invalid length");
    }
    foreach (int id in new[] { -1, 0, short.MaxValue + 1, int.MaxValue })
    {
        BinaryPrimitives.WriteInt32LittleEndian(payload, id);
        Check(!TryEncodeTransform(payload, id, 1) && !TryDecodeTransform(payload, out _, out _), "invalid ID");
    }
    TryEncodeTransform(payload, 1, 1);
    foreach (sbyte sign in new sbyte[] { -128, -2, 0, 2, 127 })
    {
        payload[4] = unchecked((byte)sign);
        Check(!TryEncodeTransform(payload, 1, sign) && !TryDecodeTransform(payload, out _, out _), "invalid facing");
    }
    TryEncodeTransform(payload, 1, -1);
    foreach (byte flags in new byte[] { 1, 2, 255 })
    {
        payload[5] = flags;
        Check(!TryDecodeTransform(payload, out _, out _), "reserved flags");
    }
}

static void Near(float expected, float actual)
{
    Check(MathF.Abs(expected - actual) < 0.000001f, $"expected {expected}, got {actual}");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

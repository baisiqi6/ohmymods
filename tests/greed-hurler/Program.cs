using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using static KingdomEnhancedMod.GreedHurlerPolicy;
using KingdomEnhancedMod;

Action[] cases = [WaveMix, CellsAndSampling, PalmAlignment, WallAndMonarchClearance, MeleeBounds, MeleeFeedback, ThrowFeedback, BossWallOcclusion, VictimPriority,
    ThrowBudgetAndAbort, CarrierWeight, HitFlashFade, ApproachSpeedBounds, FlightAndRecovery, Codec, FlightRejoin, RejectBadRejoin, RejectBadPackets, PngHeaders];
int passed = 0;
foreach (var test in cases)
{
    try
    {
        test();
        Console.WriteLine("PASS " + test.Method.Name.Split('|')[0].Replace("<<Main>$>g__", ""));
        passed++;
    }
    catch (Exception error) { Console.Error.WriteLine("FAIL " + test.Method.Name + " " + error.Message); }
}
foreach (string assembly in args) VerifyEmbeddedAtlases(assembly);
Console.WriteLine($"{passed}/{cases.Length} passed");
return passed == cases.Length ? 0 : 1;

static void MeleeFeedback()
{
    Equal(5f * MeleeFrameSeconds, MeleeImpactSeconds);
    Near(0.425f, MeleeImpactSeconds);
    Equal(false, ShouldTriggerMeleeImpact(Pose.Melee, false, MeleeImpactSeconds - 0.001f));
    Equal(true, ShouldTriggerMeleeImpact(Pose.Melee, false, MeleeImpactSeconds));
    Equal(true, ShouldTriggerMeleeImpact(Pose.Melee, false, MeleeImpactSeconds + 0.1f));
    Equal(false, ShouldTriggerMeleeImpact(Pose.Melee, true, MeleeImpactSeconds));
    Equal(false, ShouldTriggerMeleeImpact(Pose.Melee, true, MeleeImpactSeconds + 0.1f));
    foreach (Pose pose in new[] { Pose.Walk, Pose.Idle, Pose.Hit, Pose.Death, Pose.Grab })
        Equal(false, ShouldTriggerMeleeImpact(pose, false, MeleeImpactSeconds));
    foreach (float invalid in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        Equal(false, ShouldTriggerMeleeImpact(Pose.Melee, false, invalid));
}

static void ThrowFeedback()
{
    Equal(0.15f, ThrowSoundProgressLimit);
    Equal(true, ShouldPlayThrowSound(false, 0f));
    Equal(true, ShouldPlayThrowSound(false, ThrowSoundProgressLimit - 0.001f));
    Equal(false, ShouldPlayThrowSound(false, ThrowSoundProgressLimit));
    Equal(false, ShouldPlayThrowSound(false, 0.5f));
    Equal(false, ShouldPlayThrowSound(true, 0f));
    Equal(false, ShouldPlayThrowSound(true, 0.1f));
    foreach (float invalid in new[] { -0.001f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        Equal(false, ShouldPlayThrowSound(false, invalid));
}

static void BossWallOcclusion()
{
    const int boss = 42;
    Equal(true, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, -11f, -9f, true, -10f, true, 10f));
    Equal(true, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, 11f, 9f, true, -10f, true, 10f));
    Equal(true, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, -11f, -10f, true, -10f, false, 10f));
    Equal(true, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, 11f, 10f, false, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, true, -11f, -10f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, true, 11f, 10f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, -12f, -11f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, 12f, 11f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, -11f, -9f, false, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, 11f, 9f, true, -10f, false, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, -9f, -8f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, 9f, 8f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, -10f, -9f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, 10f, 9f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(false, boss, boss, false, 11f, 9f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss + 1, false, 11f, 9f, true, -10f, true, 10f));
    Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, 0, 0, false, 11f, 9f, true, -10f, true, 10f));
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, invalid, 9f, true, -10f, true, 10f));
        Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, 11f, invalid, true, -10f, true, 10f));
        Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, -11f, -9f, true, invalid, true, 10f));
        Equal(false, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, 11f, 9f, true, -10f, true, invalid));
        Equal(true, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, 11f, 9f, true, invalid, true, 10f));
        Equal(true, BossWallOcclusionPolicy.ShouldBlockImpact(true, boss, boss, false, -11f, -9f, true, -10f, true, invalid));
    }
}

static void HitFlashFade()
{
    Equal(0.2f, FlashSeconds);
    Equal(1f, FlashAlpha(0.2f, 1f));
    Equal(0.5f, FlashAlpha(0.1f, 1f));
    Equal(0.25f, FlashAlpha(0.1f, 0.5f));
    Equal(1f, FlashAlpha(1f, 2f));
    foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Equal(0f, FlashAlpha(invalid, 1f));
        Equal(0f, FlashAlpha(0.2f, invalid));
    }
}

static void ApproachSpeedBounds()
{
    Equal(0.8f, DefaultWalkSpeed);
    Equal(1.6f, ApproachSpeed(0.8f, 1f, false));
    Equal(1.6f, ApproachSpeed(0.8f, 3f, false));
    Equal(0.8f, ApproachSpeed(0.8f, 0.5f, false));
    Equal(0.8f, ApproachSpeed(0.8f, 3f, true));
    foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Equal(0f, ApproachSpeed(invalid, 1f, false));
        Equal(0f, ApproachSpeed(invalid, 1f, true));
        Equal(0f, ApproachSpeed(0.8f, invalid, false));
        Equal(0.8f, ApproachSpeed(0.8f, invalid, true));
    }
}

static void WaveMix()
{
    Equal(0, WaveCount(14, 15, false));
    Equal(1, WaveCount(15, 15, false));
    Equal(1, WaveCount(29, 15, false));
    Equal(2, WaveCount(30, 15, false));
    Equal(0, WaveCount(9, 15, true));
    Equal(1, WaveCount(10, 15, true));
    Equal(1, WaveCount(24, 15, true));
    Equal(2, WaveCount(25, 15, true));
    Equal(1, WaveCount(1, -1, true));
    Equal(0, WaveCount(49, 999, false));
    Equal(2, WaveCount(int.MaxValue, 50, true));
}

static void CellsAndSampling()
{
    Equal(55, Enumerable.Range(0, MainFrames).Select(MainCell).Distinct().Count());
    Equal((0, 432), MainCell(0));
    Equal((672, 432), MainCell(7));
    Equal((0, 360), MainCell(8));
    Equal((576, 0), MainCell(54));
    Equal(160, VictimCellX(VictimFrames - 1));
    Equal(0, Frame(Pose.Walk, 0f));
    for (int i = 0; i < 16; i++)
        Equal(i, Frame(Pose.Walk, (i + 0.5f) * 0.075f));
    Equal(15, Frame(Pose.Walk, 1.19f));
    Equal(0, Frame(Pose.Walk, 1.201f));
    Equal(16, Frame(Pose.Melee, 0f));
    for (int i = 0; i < 10; i++)
        Equal(16 + i, Frame(Pose.Melee, (i + 0.5f) * MeleeFrameSeconds));
    Equal(21, Frame(Pose.Melee, 0.426f));
    Equal(25, Frame(Pose.Melee, 0.85f));
    Equal(26, Frame(Pose.Hit, 0.12f));
    Equal(27, Frame(Pose.Grab, 0f));
    for (int i = 0; i < 5; i++)
        Equal(27 + i, Frame(Pose.Grab, (i + 0.5f) * GrabFrameSeconds));
    Equal(31, Frame(Pose.Grab, MathF.BitDecrement(WindupSeconds)));
    Equal(32, ReleaseFrame);
    Equal(32, Frame(Pose.Grab, WindupSeconds));
    for (int i = 0; i < 3; i++)
        Equal(32 + i, Frame(Pose.Grab, WindupSeconds + (i + 0.5f) * GrabFrameSeconds));
    Equal(34, Frame(Pose.Grab, 0.72f));
    Equal(35, Frame(Pose.Idle, 0f));
    for (int i = 0; i < 8; i++)
        Equal(35 + i, Frame(Pose.Idle, (i + 0.5f) * 0.12f));
    Equal(42, Frame(Pose.Idle, 0.959f));
    Equal(43, Frame(Pose.Death, 0f));
    for (int i = 0; i < 12; i++)
        Equal(43 + i, Frame(Pose.Death, (i + 0.5f) * (DeathSeconds / 12)));
    Equal(54, Frame(Pose.Death, MathF.BitDecrement(DeathSeconds)));
    Equal(54, Frame(Pose.Death, DeathSeconds));
    Equal(54, Frame(Pose.Death, DeathSeconds + 1f));
}

static void PalmAlignment()
{
    Equal(32f, MainPixelsPerUnit);
    Equal(32f, VictimPixelsPerUnit);
    Equal(1.65f, DeathSeconds);
    Equal(10, WallDamageMin);
    Equal(12, WallDamageMax);
    Equal(11, WallDamageNominal);
    Equal(4, UnitMeleeDamage);
    Equal(0.5f, MeleeCameraShake);
    Equal(true, MathF.Abs(54f / MainPixelsPerUnit - 36f / 21f) < 0.05f);

    int[] victimFrames = [0, 0, 1, 2, 1, 3];
    (int X, int Y)[] hands = [(68, 57), (72, 60), (72, 42), (57, 15), (51, 12), (81, 20)];
    int[] gripY = [24, 16, 16, 16];
    for (int i = 0; i < hands.Length; i++)
    {
        int frame = 27 + i;
        int victim = victimFrames[i];
        if (frame < ReleaseFrame) Equal(victim, HeldFrame(frame));
        var (hx, hy) = hands[i];
        float x = (hx - 48f) / 32f;
        float y = (72f - hy) / 32f - (32f - gripY[victim]) / 32f;
        var (rightX, rightY) = GripOffset(frame, victim, 1);
        var (leftX, leftY) = GripOffset(frame, victim, -1);
        Near(x, rightX);
        Near(y, rightY);
        Near(-x, leftX);
        Near(y, leftY);
    }
}

static void WallAndMonarchClearance()
{
    foreach (int facing in new[] { -1, 1 })
    {
        Equal(true, IsOutsideWall(-0.4f * facing, 0f, facing));
        Equal(true, IsOutsideWall(-5f * facing, 0f, facing));
        Equal(false, IsOutsideWall(-0.399f * facing, 0f, facing));
        Equal(false, IsOutsideWall(-5.001f * facing, 0f, facing));
        Equal(false, IsOutsideWall(0.5f * facing, 0f, facing));
        Equal(false, TryLanding(0, 6.499f * facing, facing, 100, 200, out _));
        Equal(true, TryLanding(0, 6.5f * facing, facing, 100, 200, out float nearCamp));
        Equal(3.5f * facing, nearCamp);
        Equal(true, TryLanding(0, 10 * facing, facing, float.PositiveInfinity, float.PositiveInfinity, out float land));
        Equal(4.75f * facing, land);
        Equal(true, TryLanding(0, 10 * facing, facing, 3.8f * facing, 100, out float shifted));
        Near(5.8f * facing, shifted);
        Equal(false, TryLanding(0, 10 * facing, facing, 3.8f * facing, 6 * facing, out _));
    }
}

static void VictimPriority()
{
    Equal(true, PreferVictim(false, 6.25f, true, 0.25f));
    Equal(false, PreferVictim(true, 0.25f, false, 6.25f));
    Equal(false, PreferVictim(false, 6.26f, true, 0.25f));
    Equal(true, PreferVictim(true, 2f, true, 3f));
    Equal(false, PreferVictim(false, 3f, false, 2f));
}

static void ThrowBudgetAndAbort()
{
    Equal(true, CanThrow(0, 0f, true));
    Equal(true, CanThrow(1, 0f, true));
    Equal(false, CanThrow(2, -1f, true));
    Equal(false, CanThrow(1, AbortCooldown, true));
    Equal(false, CanThrow(0, 0f, false));
    Equal(Windup.Hold, ResolveWindup(MathF.BitDecrement(WindupSeconds), true, true));
    Equal(Windup.Release, ResolveWindup(WindupSeconds, true, true));
    Equal(Windup.Abort, ResolveWindup(WindupSeconds, false, true));
    Equal(Windup.Abort, ResolveWindup(WindupSeconds, true, false));
    Near(-0.6f, AbortX(3f, 0f, 1));
    Near(0.6f, AbortX(-3f, 0f, -1));
    Near(-2f, AbortX(-2f, 0f, 1));
    Near(2f, AbortX(2f, 0f, -1));
}

static void CarrierWeight()
{
    Near(15f, CarrierMass(3f));
    Near(36f, CarrierMass(12f));
    Near(0.2f, CarrierImpulseScale(3f));
    Near(1f / 3f, CarrierImpulseScale(12f));
}

static void FlightAndRecovery()
{
    var path = new ThrowPath(-1, 0.6f, 4.75f, 0, WindupSeconds, FlightSeconds, SquashSeconds);
    Equal((-1f, 0.6f, 3), FlightAt(0f, path));
    Equal(4, FlightAt(0.09f, path).Frame);
    var middle = FlightAt(FlightSeconds / 2, path);
    Near(1.875f, middle.X);
    Near(3.1f, middle.Y);
    Equal((4.75f, 0f, 5), FlightAt(FlightSeconds, path));
    Equal((4.75f, 0f, 5), FlightAt(FlightSeconds + SquashSeconds / 2f, path));
}

static void Codec()
{
    var path = new ThrowPath(-1.75f, 0.6f, 4.5f, 0.02f, WindupSeconds, FlightSeconds, SquashSeconds);
    var cases = new (Message Message, int Size)[]
    {
        (new(Event.Appear, short.MaxValue, 0, -1, Pose.Walk, default), 4),
        (new(Event.ActionState, 64, 0, 1, Pose.Death, default), 4),
        (new(Event.ThrowStart, 3, 9, 1, Pose.Grab, path), 37),
        (new(Event.ThrowStart, 3, 9, 1, Pose.Grab, path with { Windup = 0f }), 37),
        (new(Event.ThrowAbort, 3, 9, 0, default, new(0, 0, -1f, 0.1f, 0, 0, 0)), 12)
    };
    Span<byte> bytes = stackalloc byte[MaxWireBytes];
    foreach (var item in cases)
    {
        int size = Encode(bytes, item.Message);
        Equal(item.Size, size);
        Equal(true, Decode((byte)item.Message.Kind, bytes[..size], out var decoded));
        Equal(item.Message, decoded);
        Equal(false, Decode((byte)item.Message.Kind, bytes[..(size - 1)], out _));
    }
}

static void FlightRejoin()
{
    var path = new ThrowPath(-1.75f, 0.6f, 4.5f, 0.02f, 0f, FlightSeconds, SquashSeconds);
    Span<byte> bytes = stackalloc byte[MaxWireBytes];
    foreach (float progress in new[] { FlightSeconds / 2f, FlightSeconds, FlightSeconds + SquashSeconds / 2f,
                 FlightSeconds + SquashSeconds })
    {
        var message = new Message(Event.ThrowStart, 3, 9, 1, Pose.Grab, path with { Progress = progress });
        Equal(37, Encode(bytes, message));
        Equal(true, Decode((byte)Event.ThrowStart, bytes, out var decoded));
        Equal(progress, decoded.Path.Progress);
        float remaining = decoded.Path.Flight + decoded.Path.Squash - decoded.Path.Progress;
        Near(FlightSeconds + SquashSeconds - progress, remaining);
        var (x, y, frame) = FlightAt(decoded.Path.Progress, decoded.Path);
        if (progress >= FlightSeconds)
            Equal((path.LandX, path.LandY, 5), (x, y, frame));
        else
        {
            Near((path.StartX + path.LandX) / 2f, x);
            Near((path.StartY + path.LandY) / 2f + 2.8f, y);
            Equal(4, frame);
        }
    }
}

static void RejectBadRejoin()
{
    var path = new ThrowPath(-2f, 0.75f, 5f, 0f, 0f, FlightSeconds, SquashSeconds);
    var message = new Message(Event.ThrowStart, 1, 2, 1, Pose.Grab, path);
    Span<byte> bytes = stackalloc byte[MaxWireBytes];
    Equal(37, Encode(bytes, message));
    Equal(false, Decode((byte)Event.ThrowStart, bytes[..33], out _));
    foreach (float progress in new[] { -0.01f, MathF.BitIncrement(FlightSeconds + SquashSeconds),
                 float.NaN, float.NegativeInfinity, float.PositiveInfinity })
    {
        Equal(0, Encode(bytes, message with { Path = path with { Progress = progress } }));
        BinaryPrimitives.WriteInt32LittleEndian(bytes[33..], BitConverter.SingleToInt32Bits(progress));
        Equal(false, Decode((byte)Event.ThrowStart, bytes, out _));
    }

    var windup = path with { Windup = WindupSeconds };
    Equal(0, Encode(bytes, message with { Path = windup with { Progress = 0.01f } }));
    Equal(37, Encode(bytes, message with { Path = windup }));
    BinaryPrimitives.WriteInt32LittleEndian(bytes[33..], BitConverter.SingleToInt32Bits(0.01f));
    Equal(false, Decode((byte)Event.ThrowStart, bytes, out _));
}

static void RejectBadPackets()
{
    Span<byte> bytes = stackalloc byte[MaxWireBytes];
    var path = new ThrowPath(-2f, 0.75f, 5f, 0f, WindupSeconds, FlightSeconds, SquashSeconds);
    var grab = new Message(Event.ThrowStart, 1, 2, 1, Pose.Grab, path);
    Equal(0, Encode(bytes, grab with { HurlerId = 0 }));
    Equal(0, Encode(bytes, grab with { VictimId = 32768 }));
    Equal(0, Encode(bytes, grab with { VictimId = 1 }));
    Equal(0, Encode(bytes, grab with { Facing = 0 }));
    Equal(0, Encode(bytes, grab with { Path = path with { Windup = 0.451f } }));
    Equal(0, Encode(bytes, grab with { Path = path with { Flight = 0f } }));
    Equal(0, Encode(bytes, grab with { Path = path with { Squash = float.PositiveInfinity } }));
    Equal(MaxWireBytes, Encode(bytes, grab));
    Equal(false, Decode(0xFF, bytes, out _));
    BinaryPrimitives.WriteInt32LittleEndian(bytes[13..], BitConverter.SingleToInt32Bits(float.NaN));
    Equal(false, Decode((byte)Event.ThrowStart, bytes, out _));

    var action = new Message(Event.ActionState, 1, 0, 1, Pose.Walk, default);
    Equal(4, Encode(bytes, action));
    bytes[2] = (byte)Pose.Grab;
    Equal(false, Decode((byte)Event.ActionState, bytes[..4], out _));
    bytes[2] = (byte)Pose.Walk;
    Equal(false, Decode((byte)Event.ActionState, bytes[..5], out _));
    bytes[3] = 2;
    Equal(false, Decode((byte)Event.ActionState, bytes[..4], out _));
}

static void MeleeBounds()
{
    Equal(false, IsMeleeAhead(10f, 9.75f, 1));
    Equal(false, IsMeleeAhead(10f, 9.99f, 1));
    Equal(true, IsMeleeAhead(10f, 10f, 1));
    Equal(true, IsMeleeAhead(10f, 10.5f, 1));
    Equal(false, IsMeleeUnitInRange(10f, 9.85f, 1, float.PositiveInfinity));
    Equal(false, IsMeleeUnitInRange(10f, 9.85f, 1, 11f));
    Equal(true, IsMeleeUnitInRange(10f, 10f, 1, 11f));
    Equal(true, IsMeleeUnitInRange(10f, 10.5f, 1, 11f));
    Equal(false, IsMeleeUnitInRange(10f, 11f, 1, 11f));
    Equal(false, IsMeleeUnitInRange(10f, 11.2f, 1, 11f));
    Equal(true, IsMeleeUnitInRange(10f, 11.2f, 1, float.PositiveInfinity));

    Equal(false, IsMeleeAhead(-10f, -9.75f, -1));
    Equal(false, IsMeleeAhead(-10f, -9.99f, -1));
    Equal(true, IsMeleeAhead(-10f, -10f, -1));
    Equal(true, IsMeleeAhead(-10f, -10.5f, -1));
    Equal(false, IsMeleeUnitInRange(-10f, -9.85f, -1, float.PositiveInfinity));
    Equal(false, IsMeleeUnitInRange(-10f, -9.85f, -1, 11f));
    Equal(true, IsMeleeUnitInRange(-10f, -10f, -1, 11f));
    Equal(true, IsMeleeUnitInRange(-10f, -10.5f, -1, 11f));
    Equal(false, IsMeleeUnitInRange(-10f, -11f, -1, 11f));
    Equal(false, IsMeleeUnitInRange(-10f, -11.2f, -1, 11f));
    Equal(true, IsMeleeUnitInRange(-10f, -11.2f, -1, float.PositiveInfinity));
}

static void PngHeaders()
{
    foreach (var (name, width, height) in new[] { ("GreedHurlerAtlas.png", 768, 504), ("GreedHurlerVictimAtlas.png", 192, 32) })
    {
        byte[] png = AtlasBytes(name);
        Equal(0x89504e470d0a1a0aUL, BinaryPrimitives.ReadUInt64BigEndian(png));
        Equal(width, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Equal(height, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        Equal((byte)8, png[24]);
        Equal((byte)6, png[25]);
        if (name == "GreedHurlerAtlas.png")
            Equal("7d0477b5cdb8bcc6f9c5f59bb00ee377a587e873620af70920970ee8a5bcc094",
                Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant());
    }
}

static void VerifyEmbeddedAtlases(string assembly)
{
    using var pe = new PEReader(File.OpenRead(assembly));
    var reader = pe.GetMetadataReader();
    int rva = pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress;
    foreach (string atlas in new[] { "GreedHurlerAtlas.png", "GreedHurlerVictimAtlas.png" })
    {
        string name = "KingdomEnhancedMod." + atlas;
        var resource = reader.ManifestResources.Select(reader.GetManifestResource)
            .Single(r => r.Implementation.IsNil && reader.GetString(r.Name) == name);
        var embedded = pe.GetSectionData(rva + checked((int)resource.Offset)).GetReader();
        byte[] embeddedBytes = embedded.ReadBytes(embedded.ReadInt32());
        byte[] diskBytes = AtlasBytes(atlas);
        Equal(true, embeddedBytes.AsSpan().SequenceEqual(diskBytes));
        string embeddedSha256 = Convert.ToHexString(SHA256.HashData(embeddedBytes)).ToLowerInvariant();
        string diskSha256 = Convert.ToHexString(SHA256.HashData(diskBytes)).ToLowerInvariant();
        Equal(diskSha256, embeddedSha256);
        Console.WriteLine($"{name} SHA-256 {embeddedSha256} (matches disk)");
    }
    Console.WriteLine("PASS embedded atlases " + assembly);
}

static byte[] AtlasBytes(string name, [CallerFilePath] string testSource = "") =>
    File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(testSource)!, "../../il2cpp/Assets", name));

static void Near(float expected, float actual)
{
    if (MathF.Abs(expected - actual) > 0.00001f) throw new Exception($"Expected {expected}, got {actual}");
}

static void Equal<T>(T expected, T actual)
{
    if (!Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}");
}

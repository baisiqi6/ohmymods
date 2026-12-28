using System.Buffers.Binary;
using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.ForeignMercenaryPolicy;
using Codec = KingdomEnhancedMod.ForeignMercenarySync;

Action[] tests = { Catalog, Geometry, Animation, Formation, SpawnBounds, ShoveBounds, IntactWallOcclusion, MeleeChaseBounds, Cannon, Crossbow, General, Musketeer, Samurai, HitAndRecovery,
    KnockbackSpecs, HeavyEnemyImmunity, KnockbackTiming, KnockbackInvalidInputs, KnockbackCleanup,
    Voyage, VoyageFullDestination, ReloadSpecial, SaveRows, BadSaveRows, Snapshot, InvalidSnapshots, Effects };
int failed = 0;
foreach (var test in tests)
{
    try { test(); Console.WriteLine("PASS " + test.Method.Name.Split('|')[0]); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL " + test.Method.Name + ": " + e.Message); }
}
Console.WriteLine($"total: passed={tests.Length-failed} failed={failed}");
return failed == 0 ? 0 : 1;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}
static void IntactWallOcclusion()
{
    Check(Policy.IsBlockedByIntactWall(-11f, -9f, true, -10f, true, 10f), "left wall blocks outside attacker");
    Check(Policy.IsBlockedByIntactWall(11f, 9f, true, -10f, true, 10f), "right wall blocks outside attacker");
    Check(Policy.IsBlockedByIntactWall(-11f, -10f, true, -10f, false, 10f), "unit on left wall protected");
    Check(Policy.IsBlockedByIntactWall(11f, 10f, false, -10f, true, 10f), "unit on right wall protected");
    Check(!Policy.IsBlockedByIntactWall(-11f, -9f, false, -10f, true, 10f), "broken left wall");
    Check(!Policy.IsBlockedByIntactWall(11f, 9f, true, -10f, false, 10f), "broken right wall");
    Check(!Policy.IsBlockedByIntactWall(-12f, -11f, true, -10f, true, 10f), "left outside recruit");
    Check(!Policy.IsBlockedByIntactWall(12f, 11f, true, -10f, true, 10f), "right outside recruit");
    Check(!Policy.IsBlockedByIntactWall(-9f, -8f, true, -10f, true, 10f), "thrown enemy inside left wall");
    Check(!Policy.IsBlockedByIntactWall(9f, 8f, true, -10f, true, 10f), "thrown enemy inside right wall");
    Check(!Policy.IsBlockedByIntactWall(-10f, -9f, true, -10f, true, 10f), "attacker on left wall");
    Check(!Policy.IsBlockedByIntactWall(10f, 9f, true, -10f, true, 10f), "attacker on right wall");
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Check(!Policy.IsBlockedByIntactWall(invalid, 0f, true, -10f, true, 10f), "invalid attacker");
        Check(!Policy.IsBlockedByIntactWall(-11f, invalid, true, -10f, true, 10f), "invalid unit");
        Check(!Policy.IsBlockedByIntactWall(-11f, 0f, true, invalid, false, 10f), "invalid left wall");
        Check(!Policy.IsBlockedByIntactWall(11f, 0f, false, -10f, true, invalid), "invalid right wall");
        Check(Policy.IsBlockedByIntactWall(11f, 0f, true, invalid, true, 10f), "valid right wall still protects");
        Check(Policy.IsBlockedByIntactWall(-11f, 0f, true, -10f, true, invalid), "valid left wall still protects");
    }
}

static void MeleeChaseBounds()
{
    Check(Policy.MeleeWallStandOff == 0.9f, "melee standoff");
    Check(Policy.ClampMeleeChaseX(-12f, -8f, true, -10f, true, 10f) == -9.1f, "left chase clamped");
    Check(Policy.ClampMeleeChaseX(12f, 8f, true, -10f, true, 10f) == 9.1f, "right chase clamped");
    Check(Policy.ClampMeleeChaseX(-12f, -10f, true, -10f, true, 10f) == -9.1f, "left wall edge");
    Check(Policy.ClampMeleeChaseX(12f, 10f, true, -10f, true, 10f) == 9.1f, "right wall edge");
    Check(Policy.ClampMeleeChaseX(-12f, -8f, false, -10f, true, 10f) == -12f, "broken left wall");
    Check(Policy.ClampMeleeChaseX(12f, 8f, true, -10f, false, 10f) == 12f, "broken right wall");
    Check(Policy.ClampMeleeChaseX(-11f, -13f, true, -10f, true, 10f) == -11f, "left recruit returning outside");
    Check(Policy.ClampMeleeChaseX(11f, 13f, true, -10f, true, 10f) == 11f, "right recruit returning outside");
    Check(Policy.ClampMeleeChaseX(-8f, -13f, true, -10f, true, 10f) == -8f, "left recruit crosses inward");
    Check(Policy.ClampMeleeChaseX(8f, 13f, true, -10f, true, 10f) == 8f, "right recruit crosses inward");
    Check(Policy.ClampMeleeChaseX(-7f, -8f, true, -10f, true, 10f) == -7f, "chase thrown enemy inside left wall");
    Check(Policy.ClampMeleeChaseX(7f, 8f, true, -10f, true, 10f) == 7f, "chase thrown enemy inside right wall");
    Check(Policy.ClampMeleeChaseX(-3f, 0.5f, true, 0f, true, 1f) == 0.5f, "narrow kingdom left target");
    Check(Policy.ClampMeleeChaseX(3f, 0.5f, true, 0f, true, 1f) == 0.5f, "narrow kingdom right target");
    Check(Policy.ClampMeleeChaseX(3f, 0f, true, -0.9f, true, 0.9f) == 0f, "exactly meeting standoffs");
    foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Check(Policy.ClampMeleeChaseX(invalid, 2f, true, -10f, true, 10f) == 2f, "invalid target preserves current X");
        Check(Policy.ClampMeleeChaseX(4f, invalid, true, -10f, true, 10f).Equals(invalid), "invalid current X");
        Check(Policy.ClampMeleeChaseX(-12f, 0f, true, invalid, true, 10f) == -12f, "invalid left wall ignored");
        Check(Policy.ClampMeleeChaseX(12f, 0f, true, -10f, true, invalid) == 12f, "invalid right wall ignored");
        Check(Policy.ClampMeleeChaseX(12f, 0f, true, invalid, true, 10f) == 9.1f, "valid right wall still clamps");
        Check(Policy.ClampMeleeChaseX(-12f, 0f, true, -10f, true, invalid) == -9.1f, "valid left wall still clamps");
    }
}

static void Catalog()
{
    var all = ForeignMercenaryCatalog.All;
    Check(all.Count == 5 && all.Select(r => r.Code).SequenceEqual(new[] {"M1","M3","M4","M5","M10"}), "catalog");
    Check(all.Select(r => r.RecruitPrice).SequenceEqual(new[] {6,5,8,5,7}), "prices");
    Check(all.Select(r => r.MaxCap).SequenceEqual(new[] {4,6,2,6,4}) && all.All(r => r.BoatCarryCap == 2), "caps");
    Check(all.Select(r => Policy.Combat(r.Kind).HP).SequenceEqual(new[] {5,4,10,4,7}), "HP");
    Check(all.Select(r => Policy.Combat(r.Kind).Shield).SequenceEqual(new[] {0,2,1,0,0}), "shield");
}
static void Geometry()
{
    Check(Policy.AtlasWidth == 512 && Policy.AtlasHeight == 216 && Policy.Ppu == 32, "atlas constants");
    Check(Policy.FrameOrigin(0) == (0,180) && Policy.FrameOrigin(47) == (448,0), "texture Y origin");
    var pixels = new HashSet<(int,int)>();
    for (int i=0;i<48;i++)
    {
        var (x,y)=Policy.FrameOrigin(i);
        for (int j=x;j<x+64;j++)
        for (int k=y;k<y+36;k++)
            Check(j>=0 && j<512 && k>=0 && k<216 && pixels.Add((j,k)), "overlap/bounds");
    }
    Check(pixels.Count == 512*216, "complete coverage");
}
static void Animation()
{
    int offset=0;
    foreach (var state in Enum.GetValues<MercAnimState>())
    {
        var (start,count)=Policy.Frames(state);
        Check(start==offset && count>0,"state frame ranges");
        offset+=count;
        for (float t=0;t<2;t+=0.045f)
        {
            int frame=Policy.Frame(state,t,t*Policy.WalkSpeed);
            Check(frame>=start && frame<start+count,"valid animation frame");
        }
    }
    Check(offset==48,"all frames");
    Check(Policy.Frame(MercAnimState.Walk,0,Policy.WalkCycleDistance*0.5f)==12,"walk distance driven");
    Check(Policy.Frame(MercAnimState.Run,0,Policy.RunCycleDistance*0.5f)==36 && Policy.RunSpeed>Policy.WalkSpeed,"run distance driven");
    Check(Policy.Frame(MercAnimState.Special,2,0)==29 && Policy.Frame(MercAnimState.Attack,2,0)==23,"one shot states");
    Check(Policy.GuardState(true,false)==MercAnimState.Idle && Policy.GuardState(false,false)==MercAnimState.Alert && Policy.GuardState(true,true)==MercAnimState.Alert,"day/night/alert");
    Check(Policy.LeisureInterval(0)==6 && Policy.LeisureInterval(1)==12 && Policy.LeisureInterval(0.5f)==9,"leisure timing");
}
static void Formation()
{
    Check(Policy.PickBalancedSide(1,2,10,0,MercSide.Right)==MercSide.Left,"kind priority");
    Check(Policy.PickBalancedSide(2,2,10,5,MercSide.Left)==MercSide.Right,"total priority");
    Check(Policy.PickBalancedSide(1,1,2,2,MercSide.Right)==MercSide.Right,"tie");
    float l=Policy.ComputeAnchorX(0,-30,MercSide.Left,2),r=Policy.ComputeAnchorX(0,30,MercSide.Right,2);
    Check(l==-r && r<30 && r>0,"symmetric interior");
    Check(Policy.ComputeAnchorX(0,40,MercSide.Right,2)>r && Policy.ComputeAnchorX(0,10,MercSide.Right,2)<r,"wall advances/destroyed");
    var recruited = new[] { ForeignMercenaryKind.SultanCannoneer, ForeignMercenaryKind.HeavyCrossbow,
        ForeignMercenaryKind.LineMusketeer, ForeignMercenaryKind.HeavyCrossbow,
        ForeignMercenaryKind.EasternGeneral, ForeignMercenaryKind.SengokuSamurai };
    var ordered = recruited.OrderByDescending(Policy.IsMeleeKind).ToArray();
    Check(ordered.Take(2).All(Policy.IsMeleeKind) && ordered.Skip(2).SequenceEqual(recruited.Take(4)),
        "late melee recruits form the front row, ranged order stays stable");
    foreach (var side in new[] { MercSide.Left, MercSide.Right })
    {
        float wall = side == MercSide.Left ? -30 : 30;
        var offsets = ordered.Select((kind,rank) => Math.Abs(wall-Policy.ComputeAnchorX(0,wall,side,rank))).ToArray();
        Check(offsets.Take(2).All(offset => offset <= 2.4f) && offsets.Skip(2).All(offset => offset > offsets[1]),
            "melee anchors within 2.4 units of either wall");
    }
}
static void SpawnBounds()
{
    const float worldMin = -100f, worldMax = 100f;
    Check(Policy.ClampSpawnX(15f, worldMin, worldMax) == 15f, "spawn inside walls");
    Check(Policy.ClampSpawnX(65f, worldMin, worldMax) == 65f, "spawn outside right wall");
    Check(Policy.ClampSpawnX(-65f, worldMin, worldMax) == -65f, "spawn outside left wall");
    Check(Policy.ClampSpawnX(120f, worldMin, worldMax) == worldMax, "spawn beyond right world edge");
    Check(Policy.ClampSpawnX(-120f, worldMin, worldMax) == worldMin, "spawn beyond left world edge");
    Check(Policy.ClampSpawnX(120f, worldMax, worldMin) == worldMax, "reversed bounds clamp right");
    Check(Policy.ClampSpawnX(-120f, worldMax, worldMin) == worldMin, "reversed bounds clamp left");
    Check(Policy.ClampSpawnX(65f, worldMax, worldMin) == 65f, "reversed bounds preserve site");
}
static void ShoveBounds()
{
    const float leftWall = -30f, rightWall = 30f, worldMin = -100f, worldMax = 100f;
    Check(Policy.ClampShoveX(0f, 1f, leftWall, rightWall, worldMin, worldMax) == 1f, "interior shove");
    Check(Policy.ClampShoveX(29f, 2f, leftWall, rightWall, worldMin, worldMax) == rightWall, "right wall defense");
    Check(Policy.ClampShoveX(-29f, -2f, leftWall, rightWall, worldMin, worldMax) == leftWall, "left wall defense");
    Check(Policy.ClampShoveX(rightWall, 1f, leftWall, rightWall, worldMin, worldMax) == rightWall, "wall edge defense");
    Check(Policy.ClampShoveX(65f, -1f, leftWall, rightWall, worldMin, worldMax) == 64f, "return from right bazaar");
    Check(Policy.ClampShoveX(-65f, 1f, leftWall, rightWall, worldMin, worldMax) == -64f, "return from left bazaar");
    Check(Policy.ClampShoveX(65f, 1f, leftWall, rightWall, worldMin, worldMax) == 66f, "shove away from right wall");
    Check(Policy.ClampShoveX(-65f, -1f, leftWall, rightWall, worldMin, worldMax) == -66f, "shove away from left wall");
    Check(Policy.ClampShoveX(99f, 2f, leftWall, rightWall, worldMin, worldMax) == worldMax, "right world edge");
    Check(Policy.ClampShoveX(-99f, -2f, leftWall, rightWall, worldMin, worldMax) == worldMin, "left world edge");
    Check(Policy.ClampShoveX(31f, -2f, leftWall, rightWall, worldMin, worldMax) == 29f, "cross wall naturally");
    Check(Policy.ClampShoveX(31f, 1f, leftWall, rightWall, -20f, 20f) == rightWall, "world limits include walls");
}
static void Cannon()
{
    var s=Policy.Combat(ForeignMercenaryKind.SultanCannoneer);
    Check(s.Range==8.5f && s.Damage==5 && s.SplashDamage==3 && s.SplashRadius==2.6f,"cannon");
    Check(Policy.InRadius(2.6f,0,s.SplashRadius) && !Policy.InRadius(2.7f,0,s.SplashRadius),"splash edge");
}
static void Crossbow()
{
    var s=Policy.Combat(ForeignMercenaryKind.HeavyCrossbow);
    Check(s.Shield==2 && Policy.ShieldDelay==8 && Policy.ShieldInterval==4,"armor recovery");
    Check(s.Range==11.5f && s.Damage==3 && s.Pierce==3,"piercing");
    Check(Policy.ValidHealth(ForeignMercenaryKind.HeavyCrossbow,4,0) && !Policy.ValidHealth(ForeignMercenaryKind.HeavyCrossbow,4,3),"shield bounds");
}
static void General()
{
    var s=Policy.Combat(ForeignMercenaryKind.EasternGeneral);
    Check(s.HP==10 && s.Shield==1 && s.Damage==5 && s.SplashRadius==3 && s.Range==2.6f,"sweep");
    Check(Policy.WarcryCooldown==12 && Policy.WarcryDuration==6 && Policy.WarcryRadius==6 && Policy.WarcryAttackMultiplier==1.35f,"cry");
    Check(Policy.ReduceDamage(10,0.1f)==7 && Policy.ReduceDamage(10,0.8f)==6,"35% damage rounding");
    Check(Policy.ReduceDamage(1,0.2f)==1 && Policy.ReduceDamage(1,0.9f)==0,"single hit mitigation");
    Check(Policy.ReduceDamage(1,Policy.WarcryDamageMultiplier)==0,"zero damage skips native hit");
}
static void Musketeer()
{
    var s=Policy.Combat(ForeignMercenaryKind.LineMusketeer);
    Check(s.Range==11f && s.Damage==4 && s.Pierce==1 && s.SplashDamage==0,"single shot");
}
static void Samurai()
{
    var s=Policy.Combat(ForeignMercenaryKind.SengokuSamurai);
    Check(s.HP==7 && s.Damage==6 && s.Range==2.4f && Policy.ParryCooldown==3.5f,"parry and counter");
    Check(Policy.Frames(MercAnimState.Special)==(24,6) && Policy.Frames(MercAnimState.Attack)==(16,8),"counter states");
}
static void KnockbackSpecs()
{
    foreach (var (kind, push, splashPush) in new[] {
        (ForeignMercenaryKind.SultanCannoneer, 1.8f, 1.0f),
        (ForeignMercenaryKind.HeavyCrossbow, 0f, 0f),
        (ForeignMercenaryKind.EasternGeneral, 1.5f, 0f),
        (ForeignMercenaryKind.LineMusketeer, 0f, 0f),
        (ForeignMercenaryKind.SengokuSamurai, 0f, 0f) })
    {
        var spec = Policy.Combat(kind);
        Check(spec.Push == push && spec.SplashPush == splashPush, $"{kind} knockback");
    }
    Check(Policy.ParryKnockback == 3.5f && Policy.KnockbackCooldown == 2.5f, "knockback constants");
}
static void HeavyEnemyImmunity()
{
    foreach (int type in new[] { 5, 6, 8, 9, 10 })
    {
        Check(Policy.IsHeavyEnemyType(type), $"heavy type {type}");
        Check(Policy.IsKnockbackImmune(false, false, type), $"type-only immunity {type}");
    }
    foreach (int type in new[] { 0, 1, 2, 4, 7, 11, 12, 14, -1, int.MaxValue })
    {
        Check(!Policy.IsHeavyEnemyType(type), $"non-heavy type {type}");
        Check(!Policy.IsKnockbackImmune(false, false, type), $"non-heavy enemy {type}");
        Check(Policy.IsKnockbackImmune(true, false, type), $"Boss component immunity {type}");
        Check(Policy.IsKnockbackImmune(false, true, type), $"Crusher component immunity {type}");
    }
}
static void KnockbackTiming()
{
    var tracker = new MercKnockbackTracker();
    var first = new IntPtr(1);
    var second = new IntPtr(2);
    Check(tracker.TryConsume(first, false, 1.8f, 10f), "first push succeeds");
    Check(!tracker.TryConsume(first, false, 1.0f, 10f), "same-frame push blocked");
    Check(!tracker.TryConsume(first, false, 1.5f, 11f), "one-second push blocked");
    Check(tracker.TryConsume(second, false, 1.8f, 11f), "second enemy independent");
    Check(!tracker.TryConsume(first, false, 3.5f, 12.49f), "push before expiry blocked");
    Check(tracker.TryConsume(first, false, 1.8f, 12.5f), "expiry boundary succeeds without extension");
    Check(!tracker.TryConsume(second, false, 1.0f, 12.5f), "second enemy still immune");
    Check(!tracker.TryConsume(first, false, 1.5f, 13.5f), "new cooldown active");
    Check(tracker.TryConsume(second, false, 1.0f, 13.5f), "second enemy expiry boundary");
    Check(tracker.Count == 2, "one entry per enemy");
}
static void KnockbackInvalidInputs()
{
    var tracker = new MercKnockbackTracker();
    var target = new IntPtr(1);
    var invalid = new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity };
    void RejectInvalid(float now, int count)
    {
        Check(!tracker.TryConsume(IntPtr.Zero, false, 1f, now), "zero key rejected");
        Check(!tracker.TryConsume(target, true, 1f, now), "heavy enemy rejected");
        foreach (float push in invalid.Concat(new[] { 0f, -1f }))
            Check(!tracker.TryConsume(target, false, push, now), $"invalid push {push}");
        foreach (float time in invalid)
            Check(!tracker.TryConsume(target, false, 1f, time), $"invalid time {time}");
        Check(tracker.Count == count, "invalid input leaves tracker count unchanged");
    }
    RejectInvalid(10f, 0);
    Check(tracker.TryConsume(target, false, 1f, 10f), "invalid inputs do not consume first push");
    RejectInvalid(11f, 1);
    Check(!tracker.TryConsume(target, false, 1f, 11f), "invalid inputs do not erase active cooldown");
    RejectInvalid(12.5f, 1);
    Check(tracker.TryConsume(target, false, 1f, 12.5f), "invalid inputs do not extend or consume expired cooldown");
}
static void KnockbackCleanup()
{
    var tracker = new MercKnockbackTracker();
    var first = new IntPtr(1);
    var second = new IntPtr(2);
    var third = new IntPtr(3);
    tracker.PruneExpired(10f);
    Check(tracker.Count == 0, "empty prune");
    Check(tracker.TryConsume(first, false, 1f, 10f), "first cleanup entry");
    Check(tracker.TryConsume(second, false, 1f, 9f), "second cleanup entry");
    Check(tracker.TryConsume(third, false, 1f, 11f), "third cleanup entry");
    foreach (float now in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        tracker.PruneExpired(now);
        Check(tracker.Count == 3, "non-finite prune ignored");
    }
    tracker.PruneExpired(11f);
    Check(tracker.Count == 3, "active entries retained");
    tracker.PruneExpired(12.5f);
    Check(tracker.Count == 1 && !tracker.TryConsume(third, false, 1f, 12.5f), "expired entries removed, active entry retained");
    Check(tracker.TryConsume(first, false, 1f, 12.5f), "pruned key reusable");
    tracker.Clear();
    Check(tracker.Count == 0 && tracker.TryConsume(third, false, 1f, 12.5f), "clear resets cooldowns");
    tracker.PruneExpired(15f);
    Check(tracker.Count == 0, "last entry pruned at expiry");
}
static void HitAndRecovery()
{
    var crossbow=new MercRecord("test",1,1,ForeignMercenaryKind.HeavyCrossbow,MercSide.Left,4,2);
    var first=Policy.ReceiveHit(crossbow,false,false,0).Record;
    var second=Policy.ReceiveHit(first,false,false,0).Record;
    var third=Policy.ReceiveHit(second,false,false,0).Record;
    Check(first.HP==4 && first.Shield==1 && second.HP==4 && second.Shield==0 && third.HP==3,"two armor hits then HP");
    Check(!Policy.CanRecoverShield(second,false,7.9f,8) && Policy.CanRecoverShield(second,false,8,8)
        && !Policy.CanRecoverShield(second,true,9,8),"out of combat recovery");
    Check(!Policy.CanRecoverShield(second,false,11.9f,12) && Policy.CanRecoverShield(second,false,12,12),"next shield recovery");
    var samurai=crossbow with { Kind=ForeignMercenaryKind.SengokuSamurai, HP=7, Shield=0 };
    var parry=Policy.ReceiveHit(samurai,true,false,0);
    Check(parry.Parried && parry.Record==samurai && Policy.ReceiveHit(samurai,false,false,0).Record.HP==6,"parry blocks once");
    Check(Policy.AttackInterval(ForeignMercenaryKind.LineMusketeer,true) < Policy.AttackInterval(ForeignMercenaryKind.LineMusketeer,false),"cry attack speed");
}
static ForeignMercenarySaveDocument NewDoc(out string campaign)
{
    var doc=new ForeignMercenarySaveDocument();
    campaign=Guid.NewGuid().ToString("N");doc.Campaigns.Add(campaign);return doc;
}
static void Voyage()
{
    var doc=NewDoc(out string c);
    foreach(var s in ForeignMercenaryCatalog.All)
        for(int i=0;i<3;i++)
            Check(doc.Add(new(c,1,doc.NextId(c),s.Kind,MercSide.Left,Policy.Combat(s.Kind).HP,0)),"populate");
    var original=doc.Mercenaries.Select(r=>r.Id).Order().ToArray();
    var split=Policy.SelectVoyageCarry(doc.Mercenaries,1);
    Check(split.Carried.Length==10 && split.Remaining.Length==5,"carry limits");
    Check(split.Carried.GroupBy(r=>r.Kind).All(g=>g.Count()==2),"kind limit");
    Check(doc.DeductVoyage(c,1).Length==10 && doc.DeductVoyage(c,1).Length==0,"deduction idempotent");
    Check(doc.Mercenaries.Count==5 && doc.Voyage.Count==10 && !doc.ApplyVoyageIfDifferentLand(c,1),"same island");
    doc=ForeignMercenarySaveDocument.Decode(doc.Encode());
    Check(doc.ApplyVoyageIfDifferentLand(c,2) && !doc.ApplyVoyageIfDifferentLand(c,2),"apply once");
    Check(doc.Voyage.Count==0 && doc.Mercenaries.Count(r=>r.Land==1)==5 && doc.Mercenaries.Count(r=>r.Land==2)==10,"all retained");
    Check(doc.Mercenaries.Select(r=>r.Id).Order().SequenceEqual(original),"no duplicates/loss");
    Check(doc.Mercenaries.Count(r=>r.Land==2 && r.Side==MercSide.Left)==5,"arrival balance");
}
static void VoyageFullDestination()
{
    var doc=NewDoc(out string c);
    var kind=ForeignMercenaryKind.SultanCannoneer;
    for (int i=0;i<4;i++)
        Check(doc.Add(new(c,1,doc.NextId(c),kind,(MercSide)(i%2),5,0)),"fill A");
    // Disabled on departure: A retains all four. Re-enable and recruit on B.
    Check(!doc.ApplyVoyageIfDifferentLand(c,2),"disabled crossing has no passengers");
    for (int i=0;i<2;i++)
        Check(doc.Add(new(c,2,doc.NextId(c),kind,(MercSide)(i%2),4-i,0)),"recruit on B");
    var original=doc.Mercenaries.OrderBy(r=>r.Id).ToArray();
    Check(doc.DeductVoyage(c,2).Length==2,"depart B");
    doc=ForeignMercenarySaveDocument.Decode(doc.Encode());
    Check(doc.ApplyVoyageIfDifferentLand(c,1),"return to full A");
    Check(doc.Mercenaries.Count(r=>r.Land==1)==4 && doc.Mercenaries.Count(r=>r.Land==2)==2 && doc.Voyage.Count==0,
        "overflow returns to B");
    Check(doc.Mercenaries.OrderBy(r=>r.Id).SequenceEqual(original),"all six records preserved exactly");
    Check(!doc.ApplyVoyageIfDifferentLand(c,1),"arrival idempotent");
}
static void ReloadSpecial()
{
    foreach (var spec in ForeignMercenaryCatalog.All)
    {
        bool reload = spec.Kind is ForeignMercenaryKind.SultanCannoneer or ForeignMercenaryKind.HeavyCrossbow or ForeignMercenaryKind.LineMusketeer;
        Check(Policy.UsesReloadSpecial(spec.Kind)==reload,"reload kind");
        Check(Policy.PostAttackState(spec.Kind)==(reload ? MercAnimState.Special : MercAnimState.Idle),"postattack state");
        if (reload) Check(0.8f+0.6f <= Policy.AttackInterval(spec.Kind,true),"reload fits fastest cooldown");
    }
}
static void SaveRows()
{
    var doc=NewDoc(out string c);
    string challenge=Guid.NewGuid().ToString("N"); doc.Challenges.Add(2,challenge);
    var row=new MercRecord(c,1,1,ForeignMercenaryKind.HeavyCrossbow,MercSide.Right,3,1);
    Check(doc.Add(row) && !doc.Add(row),"unique id");
    Check(doc.Add(row with { Campaign=challenge }),"distinct campaign");
    var decoded=ForeignMercenarySaveDocument.Decode(doc.Encode());
    Check(decoded.Mercenaries.SequenceEqual(doc.Mercenaries) && decoded.Challenges[2]==challenge,"roundtrip");
    decoded.DeleteIsland(c,1);
    Check(decoded.Mercenaries.Count==1,"delete island only");
    decoded.Challenges.Clear();decoded.Prune();
    Check(decoded.Mercenaries.Count==0,"delete campaign/challenge");
}
static void BadSaveRows()
{
    string c=Guid.NewGuid().ToString("N");
    var doc=ForeignMercenarySaveDocument.Decode($"v1\nC|bad\nC|{c}\nC|{c}\nM|{c}|1|1|1|0|4|2\nV|{c}|1|1|1|0|4|2\nM|{c}|1|2|256|0|4|2\nM|{c}|1|3|1|0|99|2\nM|bad\n");
    Check(doc.Campaigns.SequenceEqual(new[]{"",c,""}),"slot placeholders");
    Check(doc.Voyage.Count==1 && doc.Mercenaries.Count==0,"malformed and duplicate lines");
}
static Codec.Entity Entity(int id) => new(id,ForeignMercenaryKind.HeavyCrossbow,MercSide.Left,MercAnimState.Attack,16,true,4,2,false,10,1);
static void Snapshot()
{
    var rows=Enumerable.Range(1,Codec.MaxRows).Select(Entity).ToArray();
    var packet=Codec.EncodeSnapshot(3,1,0,2,rows);
    Check(packet.Length<=192 && Codec.TryDecodeSnapshot(packet,out int land,out uint rev,out int page,out int pages,out var result),"decode");
    Check(Codec.TryDecodeSnapshot(packet,out land,out rev,out page,out pages,out result) && land==3 && rev==1 && page==0 && pages==2 && result.SequenceEqual(rows),"roundtrip");
    Check(Codec.TryDecodeSnapshot(Codec.EncodeSnapshot(3,2,0,1,Array.Empty<Codec.Entity>()),out _,out _,out _,out _,out var empty) && empty.Length==0,"empty roster");
}
static void InvalidSnapshots()
{
    var packet=Codec.EncodeSnapshot(1,1,0,1,new[]{Entity(1)});
    for(int i=0;i<packet.Length;i++)
        Check(!Codec.TryDecodeSnapshot(packet.AsSpan(0,i),out _,out _,out _,out _,out _),"truncated");
    foreach(int offset in new[]{16,17,18,19,20,21,22,23})
    {
        var bad=(byte[])packet.Clone();bad[offset]=255;
        Check(!Codec.TryDecodeSnapshot(bad,out _,out _,out _,out _,out _),"invalid enum/flags/HP");
    }
    foreach(float value in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity,1000000f})
    {
        var bad=(byte[])packet.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(24),BitConverter.SingleToInt32Bits(value));
        Check(!Codec.TryDecodeSnapshot(bad,out _,out _,out _,out _,out _),"invalid position");
        Check(Codec.EncodeSnapshot(1,1,0,1,new[]{Entity(1) with {X=value}})==null,"encoder rejects");
    }
    Check(Codec.EncodeSnapshot(1,1,1,1,new[]{Entity(1)})==null,"invalid page");
    Check(Codec.EncodeSnapshot(65,1,0,1,new[]{Entity(1)})==null,"invalid land");
    Check(Codec.EncodeSnapshot(1,1,0,1,new[]{Entity(1),Entity(1)})==null,"duplicate IDs");
}
static void Effects()
{
    foreach(var k in Enum.GetValues<MercFx>())
    {
        var fx=new Codec.Fx(1,k,2,3,4,5);
        var packet=Codec.EncodeFx(fx);
        Check(packet.Length<192 && Codec.TryDecodeFx(packet,out var decoded) && decoded==fx,"fx roundtrip");
        packet[1]=255;Check(!Codec.TryDecodeFx(packet,out _),"fx kind");
    }
    var recruit = new Codec.Fx(1, MercFx.Recruit, 65f, 1f, 65f, 1f);
    var recruitPacket = Codec.EncodeFx(recruit);
    Check(recruitPacket != null && recruitPacket[1] == 7 && Codec.TryDecodeFx(recruitPacket, out var arrival)
        && arrival == recruit, "recruit fx roundtrip and appended wire value");
    var invalidKind = (MercFx)((byte)MercFx.Recruit + 1);
    Check(Codec.EncodeFx(recruit with { Kind = invalidKind }) == null, "encode rejects kind above Recruit");
    recruitPacket[1] = (byte)invalidKind;
    Check(!Codec.TryDecodeFx(recruitPacket, out _), "decode rejects kind above Recruit");
    Check(Codec.EncodeFx(new(1,MercFx.Hit,float.NaN,0,0,0))==null,"invalid fx");
}

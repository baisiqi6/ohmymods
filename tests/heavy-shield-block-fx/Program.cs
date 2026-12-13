using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;

int checks = 0;
void Check(bool ok, string label) { checks++; if (!ok) throw new Exception(label); }
void At(double t) { Time.unscaledTimeAsDouble = t; Time.unscaledTime = (float)t; }
void SetPlaying(bool on) { Time.timeScale = on ? 1f : 0f; Managers.Inst.game.state = on ? Game.State.Playing : Game.State.Other; }
var visuals = (System.Collections.IDictionary)typeof(HeavyShieldActorVisuals).GetField("Active", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
object Row(FxFixture f) => visuals[f.Handle.GoId];
object Field(object target, string name) => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target);
SpriteRenderer OwnOf(FxFixture f) => (SpriteRenderer)Field(Row(f), "Own");
HeavyShieldBlockFx FxOf(FxFixture f) => (HeavyShieldBlockFx)Field(Row(f), "Fx");
SpriteRenderer[] ActiveFx() => GameObject.FxRoots.Where(g => g.name == "KEM_PixelFx" && g.activeInHierarchy)
    .Select(g => g.GetComponent<SpriteRenderer>()).Where(r => r != null && r.enabled).ToArray();
void Guard(FxFixture f)
{
    HeavyShieldRuntime.Tick();
    for (int i = 0; i < 8; i++)
    {
        Time.deltaTime = .25f; Time.time += .25f; Time.frameCount++;
        At(Time.unscaledTimeAsDouble + .25);
        HeavyShieldActorVisuals.Tick(f.Handle.GoId);
        HeavyShieldRuntime.Tick();
    }
    Check(HeavyShieldActorVisuals.GuardReady(f.Archer, f.Handle.Life), "guard ready");
}
void TickAt(FxFixture f, double now, float dt = .02f)
{
    At(now); Time.deltaTime = dt; Time.frameCount++;
    HeavyShieldActorVisuals.Tick(f.Handle.GoId);
}
bool Trigger(FxFixture f, HeavyShieldAction action)
{
    if (action != HeavyShieldAction.Block && action != HeavyShieldAction.Break)
        return HeavyShieldActorVisuals.Trigger(f.Archer, f.Handle.Life, action);
    f.Enemy.transform.position = new Vector3(f.Go.transform.position.x + .3f, f.Go.transform.position.y);
    int nativeHits = f.Damage.NativeHits;
    HeavyShieldCombat.ObserveCollisionIntent(f.Enemy, f.Damage);
    using var scope = HeavyShieldCombat.EnterCollision(f.Enemy, f.Damage);
    f.Damage.ReceiveDamage(1, f.Enemy.gameObject, DamageSource.Troll);
    return f.Damage.NativeHits == nativeHits;
}

GeometryContractRegression.Run(Check);

void StartBlock(FxFixture f, double now, HeavyShieldAction action = HeavyShieldAction.Block)
{
    At(now);
    Check(Trigger(f, action), $"{action} accepted");
    TickAt(f, now);
}

{
    using var f = new FxFixture();
    At(400);
    SetPlaying(true);
    Check(f.Attach(), "actor attach");
    Guard(f);
    Check(FxOf(f) != null && ActiveFx().Length == 0, "attachment allocates no effect renderer");
    At(500);
    Check(Trigger(f, HeavyShieldAction.Bash), "manual bash starts a pose");
    TickAt(f, 500.02);
    Check(ActiveFx().Length == 0, "bash pose alone never plays block FX");

    StartBlock(f, 501);
    var fx = ActiveFx().Single();
    var own = OwnOf(f);
    var atlas = own.sprite.texture;
    Check(fx.sprite.rect.width == 32 && fx.sprite.texture.width == 192, "block uses the six-frame shield strip");
    Check(fx.sortingOrder == own.sortingOrder + 1 && fx.sortingLayerID == own.sortingLayerID
        && fx.gameObject.layer == own.gameObject.layer && ReferenceEquals(fx.sharedMaterial, own.sharedMaterial),
        "block inherits Own+1 sorting, layer and material");
    Check(fx.transform.parent == null && fx.transform.Children.Count == 0, "one freestanding renderer per block");

    Time.deltaTime = 0f;
    At(501.14);
    HeavyShieldRuntime.Tick();
    Check(fx.sprite.rect.x == 0f, "advancing unscaled clock alone does not step frames");
    Time.deltaTime = .045f;
    HeavyShieldRuntime.Tick();
    Check(fx.sprite.rect.x == 32f, "scaled game delta advances the strip");
    int objects = GameObject.Created;
    StartBlock(f, 501.2);
    Check(fx.sprite.rect.x == 32f, "cooldown blocks a same-life restart");
    StartBlock(f, 501.45);
    Check(ReferenceEquals(fx, ActiveFx().Single()) && fx.sprite.rect.x == 0f && GameObject.Created == objects,
        "new accepted block reuses the renderer and starts at frame zero");

    var replacement = new Material();
    f.Archer._spriteRenderer.sharedMaterial = replacement;
    TickAt(f, 501.46);
    Check(ReferenceEquals(fx.sharedMaterial, replacement), "borrowed material follows actor changes");
    Check(atlas.GetPixels32Calls == 0, "no full-atlas pixel read");

    SetPlaying(false);
    TickAt(f, 501.5);
    HeavyShieldRuntime.Tick();
    Check(ActiveFx().Length == 0, "pause cancels the flash");
    SetPlaying(true);
    TickAt(f, 501.6);
    Check(ActiveFx().Length == 0, "resume never replays a flash");

    StartBlock(f, 502);
    Check(ActiveFx().Length == 1, "save begins with a live flash");
    IslandSaveData.isSavingGame = true;
    try
    {
        TickAt(f, 502.01);
        HeavyShieldRuntime.Tick();
        Check(ActiveFx().Length == 0, "save cancels the flash");
    }
    finally { IslandSaveData.isSavingGame = false; }
    TickAt(f, 502.02);
    Check(ActiveFx().Length == 0, "save completion never replays a flash");

    StartBlock(f, 503);
    Check(ActiveFx().Length == 1, "suspend begins with a live flash");
    HeavyShieldActorVisuals.Suspend(f.Archer, f.Handle.Life);
    Check(ActiveFx().Length == 0, "suspend clears the effect");
}

foreach (string reason in new[] { "native hide", "unregister", "world change", "death", "clock failure" })
{
    using var f = new FxFixture();
    At(600);
    SetPlaying(true);
    bool breaking = reason == "native hide";
    Check(f.Attach(breaking ? 1 : 40), reason + ": attach");
    Guard(f);
    if (reason == "clock failure")
    {
        Time.UnscaledFails = true;
        try { Check(Trigger(f, HeavyShieldAction.Block), "failed visual clock preserves the block result"); }
        finally { Time.UnscaledFails = false; }
        Check(HeavyShieldActorVisuals.HasQualifiedVisual(f.Archer, f.Handle.Life) && ActiveFx().Length == 0,
            "clock failure leaves the body qualified and produces no FX");
        continue;
    }
    StartBlock(f, 610, breaking ? HeavyShieldAction.Break : HeavyShieldAction.Block);
    Check(ActiveFx().Length == 1, reason + ": starts with a live flash");
    if (breaking)
    {
        Check(HeavyShieldActorVisuals.TryPose(f.Archer, f.Handle.Life, out var action, out _)
            && action == HeavyShieldAction.Break, "final block keeps its Break pose");
        f.Archer._spriteRenderer.enabled = false;
        TickAt(f, 610.02);
    }
    else if (reason == "unregister")
    {
        Check(HeavyShieldActorVisuals.Unregister(f.Archer, f.Handle.Life), "unregister");
        Check(!visuals.Contains(f.Handle.GoId), "removed visual row");
        Check(HeavyShieldActorVisuals.Register(f.Archer, f.Handle.Life), "same life rebinds");
    }
    else if (reason == "world change")
    {
        var previous = Managers.Inst.world.gameLayer;
        try
        {
            Managers.Inst.world.gameLayer = new GameObject("other-world").transform;
            HeavyShieldRuntime.Tick();
            HeavyShieldActorVisuals.Tick(f.Handle.GoId);
        }
        finally { Managers.Inst.world.gameLayer = previous; }
    }
    else
    {
        f.Damage.isDead = true;
        HeavyShieldRuntime.ObserveNativeDeath(f.Damage);
        Check(!visuals.Contains(f.Handle.GoId), "death removed the visual row");
    }
    Check(ActiveFx().Length == 0, reason + ": previous flash cleared");
}

Check(typeof(HeavyShieldBlockFx).Assembly.GetType("KingdomEnhancedMod.HeavyShieldGemPalette") == null,
    "no gem palette implementation");
Check(!GameObject.FxRoots.Any(g => g.name == "KEM_HeavyShieldGemFx"), "no gem child objects");
PixelFxPlayer.ResetForTests();
Console.WriteLine($"PASS heavy-shield block FX: {checks} assertions");

sealed class FxFixture : IDisposable
{
    internal GameObject Go = new("shield");
    internal Archer Archer;
    internal Damageable Damage;
    internal Troll Enemy;
    internal HeavyShieldCareerHandle Handle;
    internal FxFixture()
    {
        HeavyShieldIdentity.Current.World = Managers.Inst.world.gameLayer.Pointer.ToInt64();
        HeavyShieldIdentity.Current.Land = 0;
        Go.transform.SetParent(Managers.Inst.world.gameLayer, false);
        Go.transform.position = new(4.75f, 0);
        Archer = Go.AddComponent<Archer>();
        Damage = Go.AddComponent<Damageable>();
        var enemyGo = new GameObject("fx-source-troll");
        enemyGo.transform.SetParent(Managers.Inst.world.gameLayer, false);
        Enemy = enemyGo.AddComponent<Troll>(); Enemy.Type = EnemyType.TrollWeak;
        enemyGo.AddComponent<Damageable>();
        Archer._enemyScanner.observer = Go.transform;
        Archer._damageable = Damage;
        Archer._character = Go.AddComponent<Character>();
        Archer._mover = Go.AddComponent<Mover>();
        Archer.persistent = Go.AddComponent<Persistent>();
        Archer._spriteRenderer = Go.AddComponent<SpriteRenderer>();
        Archer._animator = Go.AddComponent<Animator>();
        Archer.Embarkee = Go.AddComponent<Embarkee>();
        Archer._guardSide = Side.Right;
        Archer._guardDepth = 3;
        Archer._absoluteFaceIndex = 9;
        Archer._cooldown = 7;
        Archer._mover.goalMode = Mover.GoalMode.Position;
        Archer._mover._goalPosition = 23;
        Archer._mover._goalSpeed = 2;
        Handle = new(Guid.NewGuid(), "campaign", HeavyShieldQuota.Side.Right, 0, Go.Pointer, Go.GetInstanceID(),
            Managers.Inst.world.gameLayer.Pointer.ToInt64(), Go.GetInstanceID());
        HeavyShieldIdentity.Careers.Add(Handle);
        HeavyShieldIdentity.Lives[Handle.Root] = Handle.Life;
        Managers.Inst.targetCache.RegisterPriorityTarget(Damage);
        Archer.MutationCheck = () => { if (!HeavyShieldRuntime.CarrierMutationInProgress) throw new Exception("missing carrier mutation mask"); };
        Embarkee.MutationCheck = Archer.MutationCheck;
    }
    internal bool Attach(int durability = 40, bool pendingBreak = false) => HeavyShieldRuntime.AttachCarrier(Archer, Handle, new HeavyShieldSavedCombatState(durability, pendingBreak, false));
    public void Dispose()
    {
        HeavyShieldRuntime.DetachCarrier(Handle);
        HeavyShieldIdentity.Careers.Remove(Handle);
        Managers.Inst.targetCache._trollPriorityTargets.Remove(Damage);
    }
}

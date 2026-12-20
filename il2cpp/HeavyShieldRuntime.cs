using System;
using System.Collections.Generic;
#if ANDROID
using Il2CppCoatsink.Common;
#else
using Coatsink.Common;
#endif
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

#if !MONO
using Il2CppObjectBase = Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase;
#endif

namespace KingdomEnhancedMod;

// Four paid, exact island careers at most. No scene enumeration or replacement character creation.
internal static class HeavyShieldRuntime
{
    internal static Action<Archer> RoleScaleChanged = null;

    internal enum AttachResult { Deferred, Attached, Failed }
    internal sealed class Entry
    {
        internal Archer Carrier;
        internal GameObject Root;
        internal Character Character;
        internal Damageable Damage;
        internal IntPtr DamagePtr;
        internal Mover Mover;
        internal Embarkee Embarkee;
        internal TargetCacher Targets;
        internal HeavyShieldCareerHandle Career;
        internal HeavyShieldBlockPolicy Policy = new();
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
        internal readonly List<(BuffType Type, int Id)> BannerBuffs = new(3);
#endif
        internal bool EnabledBefore, EnabledWrite, EmbarkBefore, EmbarkWrite, TargetOwned;
        internal bool GrabbableBefore, GrabbableWrite, RecoveryDetachPending;
        internal bool Demoting, ExitConfirmed;
        internal bool ThreatKnown, Threatened, RepairWearPending, SourceVerifiedThisTick;
#if BIE || (ANDROID && IL2CPP)
        internal HeavyShieldStance LastStance;
        internal bool LastThreatened, LastMotionKnown;
#endif
#if (IL2CPP || MONO) && !ANDROID
        private bool _attached, _repairUncertain;
        internal bool Attached
        {
            get => _attached;
            set { if (_attached != value) { _attached = value; InvalidateCarrierPreflight(); } }
        }
        internal bool RepairUncertain
        {
            get => _repairUncertain;
            set { if (_repairUncertain != value) { _repairUncertain = value; InvalidateCarrierPreflight(); } }
        }
#else
        internal bool Attached, RepairUncertain;
#endif
#if IL2CPP
        internal (IntPtr Ptr, Haglet Cast) BehaviourRoutine, ShootRoutine, AttackRoutine;
#endif
        internal double LastThreatAt;
        internal HeavyShieldCampaignToken DemoteCampaign;
        internal CombatTargetToken DemoteLife;
        internal int Facing;
        internal float NextScan;
        internal MoverFields MoveBefore, MoveWrite;
        internal bool MoveOwned;
        internal NativeFields NativeBefore, NativeWrite;
        internal bool NativeOwned;
        internal CombatTargetToken TargetLife;
        internal CombatTargetLifeMarker TargetMarker;
#if MONO
        internal GameObject[] Enemies;
#else
        internal Il2CppReferenceArray<GameObject> Enemies;
#endif
        internal int EnemyCount;
    }
    internal readonly struct MoverFields
    {
        internal readonly Mover.GoalMode Mode;
        internal readonly float Position, Speed, Offset;
        internal readonly GameObject Object, FacingTarget;
        internal readonly Mover.OffsetMode OffsetMode;
        internal readonly Mover.FacingMode FacingMode;
        internal MoverFields(Mover m)
        { Mode = GoalMode(m); Position = m._goalPosition; Speed = m._goalSpeed; Offset = m._goalOffset;
          Object = m._goalObject; OffsetMode = m._goalOffsetMode; FacingMode = m.facingMode; FacingTarget = m.facingTarget; }
        internal bool Matches(Mover m) => Mode == GoalMode(m) && Position == m._goalPosition && Speed == m._goalSpeed
            && Offset == m._goalOffset && Ptr(Object) == Ptr(m._goalObject) && OffsetMode == m._goalOffsetMode
            && FacingMode == m.facingMode && Ptr(FacingTarget) == Ptr(m.facingTarget);
        internal void Restore(Mover m)
        { m._goalPosition = Position; m._goalSpeed = Speed; m._goalOffset = Offset; m._goalObject = Object;
          m._goalOffsetMode = OffsetMode; m.goalMode = Mode; m.facingMode = FacingMode; m.facingTarget = FacingTarget; }
    }
    internal readonly struct NativeFields
    {
        internal readonly Side Side;
        internal readonly int Depth, Face;
        internal readonly Archer.AttackMode Desired, Mode;
        internal readonly ArrowAttack Attack;
        internal readonly float Cooldown;
        internal readonly RuntimeAnimatorController Animator;
        internal readonly Color Outfit, Secondary;
        internal NativeFields(Archer a)
        { Side = a._guardSide; Depth = a._guardDepth; Face = a._absoluteFaceIndex; Desired = a._desiredAttackMode;
          Mode = a._attackMode; Attack = a.ActiveArrowAttack; Cooldown = a._cooldown;
          Animator = a._animator.runtimeAnimatorController; Outfit = a._character.outfitColor;
          Secondary = a._character.outfitSecondaryColor; }
        internal void Restore(Archer a, in NativeFields written)
        {
            if (a._guardSide == written.Side) a._guardSide = Side;
            if (a._guardDepth == written.Depth) a._guardDepth = Depth;
            if (a._absoluteFaceIndex == written.Face) a._absoluteFaceIndex = Face;
            if (a._desiredAttackMode == written.Desired) a._desiredAttackMode = Desired;
            if (a._attackMode == written.Mode) a._attackMode = Mode;
            if (Ptr(a.ActiveArrowAttack) == Ptr(written.Attack)) a.ActiveArrowAttack = Attack;
            if (a._cooldown == written.Cooldown) a._cooldown = Cooldown;
            if (Ptr(a._animator.runtimeAnimatorController) == Ptr(written.Animator)) a._animator.runtimeAnimatorController = Animator;
            if (a._character.outfitColor == written.Outfit) a._character.outfitColor = Outfit;
            if (a._character.outfitSecondaryColor == written.Secondary) a._character.outfitSecondaryColor = Secondary;
        }
    }
    private static readonly Dictionary<int, Entry> Entries = new(4);
    private static readonly HashSet<IntPtr> TrackedDamageablePtrs = new();
    internal static bool HasActiveEntries => Entries.Count > 0;
    internal static bool IsTrackedDamageable(Damageable target)
        => Live(target) && TrackedDamageablePtrs.Contains(target.Pointer);

    private static void RemoveEntry(int id)
    {
        if (!Entries.Remove(id, out var entry)) return;
        InvalidateCarrierPreflight();
        foreach (var row in Entries.Values)
            if (row.DamagePtr == entry.DamagePtr) return;
        TrackedDamageablePtrs.Remove(entry.DamagePtr);
    }
    private static readonly List<Entry> Scratch = new(4);
    private static readonly List<Entry> CurrentRoster = new(4);
    // Reuse Tick's bounded current-world roster. Membership is a cheap broad phase,
    // never a credential: an ingress can see a death, break or pool return before Tick.
    internal static bool HasActiveBarriers => CurrentRoster.Count != 0 && HasActiveEntries;
    internal const float ShieldFrontClearance = .45f;
    internal const float OverrunDepth = 1.75f;
    internal const float MinFrontBounceSpeedX = 2.5f;
    private const float ProtectedDepth = 2.5f;
    private const float RearContactFrontReach = .95f;
    private const float RearVictimMargin = .45f;
    private const float FrontHeight = 1.5f;
    private const float NativeStealerBounce = .8f;
    internal const float StealerBouncePauseSeconds = .35f;

    internal readonly struct FrontContact
    {
        internal readonly Entry Barrier;
        internal readonly GameObject Source;
        internal readonly Damageable SourceDamage;
        internal readonly CombatTargetToken SourceLife;
        internal readonly Rigidbody2D Body;
        internal readonly float VelocityX;
        internal readonly Vector3 Position;
        internal readonly int Facing;
        internal readonly float ShieldX;
        internal readonly float FrontX;

        internal FrontContact(Entry barrier, GameObject source, Damageable sourceDamage,
            in CombatTargetToken life, Rigidbody2D body, float velocityX, Vector3 position, float shieldX, float frontX)
        {
            Barrier = barrier; Source = source; SourceDamage = sourceDamage; SourceLife = life;
            Body = body; VelocityX = velocityX; Position = position; Facing = barrier.Facing; ShieldX = shieldX; FrontX = frontX;
        }

        // No intervening callbacks for intent/Drive. After TryBlock, recheck life and
        // ownership before touching anything that block FX or retirement could have changed.
        internal void Stop(bool push, bool afterBlock = false)
        {
            var position = Position;
            float velocityX = VelocityX;
            if (afterBlock)
            {
                if (!Playing || !IsFrontBarrier(Barrier) || Barrier.Facing != Facing || !InWorld(Source)
                    || !IsLiveDamage(SourceDamage) || !CombatTargetLife.TryResolve(SourceDamage, out var current)
                    || !CombatTargetToken.Matches(current, SourceLife)) return;
                position = HeavyShieldRuntime.Position(Source);
                var shield = HeavyShieldRuntime.Position(Barrier.Carrier);
                // Compare the stored float32 carrier X directly; recomputing shield.x + Facing * clearance
                // stays float64 on Mono's evaluation stack and false-mismatches float32 FrontX.
                if (!Finite(position) || !Finite(shield) || shield.x != ShieldX
                    || !IsFrontZone((position.x - shield.x) * Facing, position.y - shield.y)) return;
                if (Live(Body)) velocityX = ReadVelocityX(Body);
            }
            ClampFront(Source, position, FrontX, Facing);
            if (!Live(Body) || !float.IsFinite(velocityX)) return;
            float outward = velocityX * Facing;
            if (push)
            {
                float minimum = MinFrontBounceSpeedX / NativeStealerBounce;
                if (outward < minimum) WriteVelocityX(Body, Facing * minimum);
            }
            else if (outward < 0f) WriteVelocityX(Body, 0f);
        }
    }

    private static bool IsLiveDamage(Damageable damage)
        => Live(damage) && BehaviourEnabled(damage) && !Dead(damage);

    private static bool IsFrontBarrier(Entry e, bool exactSelection = true)
        => e.Attached && !e.ExitConfirmed && !e.Demoting && !e.RecoveryDetachPending && !e.RepairUncertain
            && !e.Policy.PendingBreak && !e.Policy.RetirementUnknown && e.Policy.State == HeavyShieldBlockPolicy.LifeState.Guarding
            && (e.Facing == -1 || e.Facing == 1) && Entries.TryGetValue(e.Career.GoId, out var current) && current == e
            && IsLiveDamage(e.Damage) && !BehaviourEnabled(e.Carrier) && HasNativeSourceLife(e, false)
            && HeavyShieldActorVisuals.GuardReady(e.Carrier, e.Career.Life, exactSelection);

    internal static bool Finite(Vector3 p)
        => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);

    private static bool IsFrontZone(float depth, float relativeY)
        => float.IsFinite(depth) && depth >= -OverrunDepth && Math.Abs(relativeY) < FrontHeight;

    // Behind the center, zero velocity (including a native pause) is not proof
    // of direction. A prior successful front stop already puts X at the front.
    private static bool CameFromFront(float depth, float outwardVelocity) => depth >= 0f || outwardVelocity < 0f;

    private static float ReadVelocityX(Rigidbody2D body)
#if IL2CPP && !ANDROID
        => body.linearVelocityX;
#else
        => body.linearVelocity.x;
#endif

    private static void WriteVelocityX(Rigidbody2D body, float vx)
    {
#if IL2CPP && !ANDROID
        body.linearVelocityX = vx;
#else
        var v = body.linearVelocity;
        v.x = vx;
        body.linearVelocity = v;
#endif
    }

    private static bool TryEnemyMotion(GameObject source, out Rigidbody2D body, out float velocityX)
    {
        body = Lookup<Rigidbody2D>(source);
        velocityX = Live(body) ? ReadVelocityX(body) : 0f;
        return float.IsFinite(velocityX);
    }

    private static bool TryContact(Entry e, GameObject source, Vector3 position, float shieldX,
        Rigidbody2D body, float velocityX, out FrontContact contact)
    {
        contact = default;
        float frontX = shieldX + e.Facing * ShieldFrontClearance;
        if (!float.IsFinite(frontX)) return false;
        var damage = Lookup<Damageable>(source);
        if (!IsLiveDamage(damage) || !CombatTargetLife.TryResolve(damage, out var life)) return false;
        contact = new(e, source, damage, life, body, velocityX, position, shieldX, frontX);
        return true;
    }

    internal static bool TryFrontContact(GameObject source, Damageable target, bool trackedTarget,
        out FrontContact contact, bool checkInspiration = false)
        => TryFrontContactCore(source, null, target, trackedTarget, out contact, checkInspiration);

    internal static bool TryFrontContact(Component source, Damageable target, bool trackedTarget,
        out FrontContact contact, bool checkInspiration = false)
        => TryFrontContactCore(null, source, target, trackedTarget, out contact, checkInspiration);

    private static bool TryFrontContactCore(GameObject sourceObj, Component sourceComp, Damageable target, bool trackedTarget,
        out FrontContact contact, bool checkInspiration = false)
    {
        contact = default;
        if (!HasActiveBarriers || !IsLiveDamage(target)) return false;
        if (sourceObj is not null ? !Live(sourceObj) : !Live(sourceComp)) return false;
        var sourcePos = sourceObj is not null ? Position(sourceObj) : Position(sourceComp);
        if (!Finite(sourcePos)) return false;
        bool? playing = null;
        // A second shield can itself be in the rear rank. Don't overwrite the
        // outer shield's original native collision ticket with that inner one.
        if ((!trackedTarget || CurrentRoster.Count > 1)
            && TryRearContact(ref sourceObj, sourceComp, sourcePos, target, checkInspiration, ref playing, out contact)) return true;
        if (!trackedTarget || !Entries.TryGetValue(RootId(target), out var e) || e.DamagePtr != target.Pointer) return false;
        var shieldPos = Position(e.Carrier);
        float dx = (sourcePos.x - shieldPos.x) * e.Facing;
        if (!Finite(shieldPos) || dx > RearContactFrontReach || !IsFrontZone(dx, sourcePos.y - shieldPos.y)) return false;
        var source = sourceObj ?? sourceComp.gameObject;
        if (!InWorld(source) || !TryEnemyMotion(source, out var body, out var velocityX) || !CameFromFront(dx, velocityX * e.Facing)
            || !(playing ?? Playing) || !IsFrontBarrier(e)) return false;
        return TryContact(e, source, sourcePos, shieldPos.x, body, velocityX, out contact);
    }

    private static bool TryRearContact(ref GameObject source, Component sourceComp, Vector3 sourcePos, Damageable target,
        bool checkInspiration, ref bool? playing, out FrontContact contact)
    {
        contact = default;
        var victimPos = Position(target);
        if (!Finite(victimPos) || Math.Abs(sourcePos.y - victimPos.y) >= FrontHeight) return false;
        Entry selected = null;
        float selectedX = 0f, outermost = 0f;
        Rigidbody2D rearBody = null;
        float rearVelocityX = 0f;
        bool motionKnown = false;
        for (int i = 0; i < CurrentRoster.Count; i++)
        {
            var e = CurrentRoster[i];
            if (e.DamagePtr == target.Pointer) continue;
            var shieldPos = Position(e.Carrier);
            if (!Finite(shieldPos)) continue;
            int facing = e.Facing;
            float rearDepth = (shieldPos.x - victimPos.x) * facing;
            float dx = (sourcePos.x - shieldPos.x) * facing;
            if (!(rearDepth > 0f && rearDepth <= ProtectedDepth) || dx + rearDepth < -RearVictimMargin || dx > RearContactFrontReach
                || Math.Abs(victimPos.y - shieldPos.y) >= FrontHeight
                || !IsFrontZone(dx, sourcePos.y - shieldPos.y) || rearDepth <= outermost) continue;
            if (!motionKnown)
            {
                // Buildings, walls and scenery are not rear-rank soldiers.
                var character = Lookup<Character>(target);
                if (!Live(character) || !InWorld(target.gameObject) || (checkInspiration && character.IsInspired())) return false;
                source ??= sourceComp.gameObject;
                if (!InWorld(source) || !TryEnemyMotion(source, out rearBody, out rearVelocityX)) return false;
                motionKnown = true;
            }
            if (!CameFromFront(dx, rearVelocityX * facing)) continue;
            if (!(playing ??= Playing)) return false;
            if (!IsFrontBarrier(e)) continue;
            selected = e; selectedX = shieldPos.x; outermost = rearDepth;
        }
        return selected != null && TryContact(selected, source, sourcePos, selectedX, rearBody, rearVelocityX, out contact);
    }

    internal static bool IsReboundTarget(Damageable target, in HeavyShieldCareerHandle career)
        => IsLiveDamage(target) && TryEntry(career, out var e) && e.DamagePtr == target.Pointer
            && e.Attached && !e.Demoting && !e.ExitConfirmed && !e.RepairUncertain
            && e.Policy.State == HeavyShieldBlockPolicy.LifeState.Guarding && !BehaviourEnabled(e.Carrier)
            && HasNativeSourceLife(e, false)
            && HeavyShieldActorVisuals.HasQualifiedVisual(e.Carrier, e.Career.Life, exactSelection: true);

    // Rebound keeps its scope's witnessed side even if native code crossed the center
    // after ReceiveDamage. Only a still-current front wall can authorize repositioning.
    internal static bool TryReboundFront(Damageable target, int facing, Vector3 source, out float frontX)
    {
        frontX = 0f;
        if (!Entries.TryGetValue(RootId(target), out var e) || e.DamagePtr != target.Pointer
            || e.Facing != facing || !IsFrontBarrier(e, exactSelection: false)) return false;
        var shield = Position(e.Carrier);
        if (!Finite(shield) || !IsFrontZone((source.x - shield.x) * facing, source.y - shield.y)) return false;
        frontX = shield.x + facing * ShieldFrontClearance;
        return float.IsFinite(frontX);
    }

    internal static void ClampFront(GameObject source, Vector3 position, float frontX, int facing)
    {
        if (!Finite(position) || !float.IsFinite(frontX) || (position.x - frontX) * facing >= 0f) return;
        position.x = frontX;
        var transform = source.transform;
        if (!Live(transform)) return;
#if HEAVY_SHIELD_ART_CORE_ONLY || !IL2CPP
        transform.position = position;
#else
        Il2CppFastRead.TransformSetPosition(transform, position);
#endif
    }

    internal static Vector3 ReboundScale(Enemy source)
    {
#if HEAVY_SHIELD_ART_CORE_ONLY || !IL2CPP
        return source.transform.localScale;
#else
        return Il2CppFastRead.ComponentLocalScale(source);
#endif
    }
    private static readonly List<HeavyShieldBannerCandidate> BannerCandidates = new(4);
    private static HeavyShieldCampaignToken _activityCampaign;
    private static HeavyShieldIdentity.Session _activitySession;
    private static long _activityWorld;
    private static int _activityLand = -1;
    private static readonly HashSet<string> ThreatFaults = new();
    private static readonly HashSet<string> LoggedFaults = new();
    /// <summary>
    /// Android 2.4 player 未编译 <c>Animator.GetFloat(string)</c> 的 ICall（pinned native 注册名
    /// <c>UnityEngine.Animator::GetFloatString_Injected</c> = 0/1）；int 重载
    /// <c>UnityEngine.Animator::GetFloatID_Injected</c> = 1。缓存一次性 hash 后走 int 重载：string 重载
    /// 在 Unity 托管层本即 StringToHash(参数名) + GetFloat(int)，参数语义相同。
    /// </summary>
    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    [ThreadStatic] private static int _carrierMutationDepth;
    [ThreadStatic] private static HeavyShieldIngressStack<NativeDemoteCapture> _nativeDemotes;
    private static HeavyShieldIngressStack<NativeDemoteCapture> NativeDemotes => _nativeDemotes ??= new();
    internal sealed class NativeDemoteCapture : IDisposable
    {
        internal Entry Entry;
        internal Character Source;
        internal HeavyShieldCareerHandle Career;
        internal HeavyShieldCampaignToken Campaign;
        internal CombatTargetToken Life;
        internal bool Active, Confirmed, Closed;
        internal IDisposable Scope;
        public void Dispose()
        {
            if (Closed) return;
            Closed = true;
            Scope?.Dispose(); // the unknown path runs only after the per-call mask has been returned
            if (Active && !Confirmed)
            {
                try { if (OriginalSourceLife(Entry, Life, out _)) ObserveNativeDeath(Entry.Damage); } catch { }
                if (!Entry.ExitConfirmed) HoldNativeDemoteUnknown(Entry);
            }
        }
    }
    internal static bool CarrierMutationInProgress => _carrierMutationDepth > 0;
    private static void MutateCarrier(Action mutation)
    { ++_carrierMutationDepth; try { mutation(); } finally { --_carrierMutationDepth; } }
    private static void MutateCarrier<TState>(TState state, Action<TState> mutation)
    { ++_carrierMutationDepth; try { mutation(state); } finally { --_carrierMutationDepth; } }
#if BIE || (ANDROID && IL2CPP)
    static HeavyShieldRuntime()
    {
        HeavyShieldBanner.HasOnlineWorldAuthority = () => NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth;
    }
#endif

    internal static bool Enabled
    {
        get
        {
            try { return ModConfig.Enabled?.Value == true && ModConfig.HeavyShieldEnabled?.Value == true
#if IL2CPP
                && Il2CppFastRead.HasWorldAuth() && Il2CppFastRead.IsMainSceneActive()
#else
                && NetworkBigBoss.HasWorldAuth && ProgramDirector.IsMainSceneActive()
#endif
                && Live(CurrentLayer()); }
            catch { return false; }
        }
    }
    internal static bool IsActivePlayState(Game game)
        => Live(game) && (game.state == Game.State.Playing
#if BIE || (ANDROID && IL2CPP)
            || (game.state == Game.State.Menu && NetworkBigBoss.IsOnline && game.playingOrInMenuWithClient)
#endif
            );

    internal static bool Playing
    {
#if IL2CPP
        get
        {
            try
            {
                if (!Enabled || !(Il2CppFastRead.TimeScale() > 0f)) return false;
                var game = Il2CppFastRead.ManagersInst()?.game;
                return IsActivePlayState(game);
            }
            catch { return false; }
        }
#else
        get { try { return Enabled && Time.timeScale > 0f && IsActivePlayState(Managers.Inst?.game); } catch { return false; } }
#endif
    }
    internal static bool Advancing
    {
        get { try { return Playing && !HeavyShieldIntegration.SerializationInProgress; } catch { return false; } }
    }

    internal static bool FxAdvancing => Advancing
#if BIE || (ANDROID && IL2CPP)
        || HeavyShieldNetwork.ClientPlaying
#endif
        ;

    // Existence/ownership is independent of pause. Scheduling adds threat and time gates.
    internal static bool IsMaintenanceEligible(Entry e) => IsMaintenanceEligible(e, false);

    // Only for the roster produced by the current Tick. Transactional callers
    // still validate the carrier, visual selection and native life in real time.
    internal static bool IsVerifiedRosterState(Entry e, long world)
    {
        var session = HeavyShieldIdentity.Current;
        return e.Career.World == world && e.Attached && !e.ExitConfirmed && !e.Demoting
            && !e.RepairUncertain && !e.Policy.PendingBreak && !e.Policy.RetirementUnknown
            && e.Policy.State == HeavyShieldBlockPolicy.LifeState.Guarding
            && ModConfig.Enabled?.Value == true && ModConfig.HeavyShieldEnabled?.Value == true
            && session != null && ReferenceEquals(session, _activitySession)
            && session.KeyReady && !session.Unknown && !session.StageFault;
    }

    private static bool IsMaintenanceEligible(Entry e, bool visualVerified,
        bool carrierVerified = false, bool exactSelection = false)
    {
        try
        {
            var session = HeavyShieldIdentity.Current;
            return e != null && Enabled && e.Attached && !e.ExitConfirmed && !e.Demoting
                && !e.RepairUncertain && !e.Policy.PendingBreak && !e.Policy.RetirementUnknown
                && e.Policy.State == HeavyShieldBlockPolicy.LifeState.Guarding
                && session != null && session.KeyReady && !session.Unknown && !session.StageFault
                && (carrierVerified || (!Dead(e.Damage) && !BehaviourEnabled(e.Carrier) && CleanCarrier(e.Carrier, knownRoot: e.Root)))
                && (!Live(e.Embarkee) || !BehaviourEnabled(e.Embarkee))
                && !HoldsNativeDemoteProof(e.Root)
                && (carrierVerified || BehaviourStopped(e)) && ShootAndAttackStopped(e)
                // A roster observation can reuse the proof from immediately above in
                // Tick. Repairs, writes and re-entrant callers take the live path.
                && (carrierVerified || (visualVerified ? HasNativeSourceLife(e, false)
                    : HeavyShieldActorVisuals.HasQualifiedVisual(e.Carrier, e.Career.Life, exactSelection)));
        }
        catch { return false; }
    }
#if (IL2CPP || MONO) && !ANDROID
    private static int _entriesVersion;
    private static (int Frame, int Version, int Count, HeavyShieldIdentity.Session Session, bool Ready) _preflight;
#endif

    internal static void InvalidateCarrierPreflight()
    {
#if (IL2CPP || MONO) && !ANDROID
        unchecked { _entriesVersion++; }
#endif
    }

    // Same-frame reuse is for shop presentation and forceBlockPayment only.
    // Attachment and the actual payment permission still need a live proof.
    internal static bool CarrierPreflightReady
    {
        get
        {
#if (IL2CPP || MONO) && !ANDROID
            try
            {
                int frame = Il2CppFastRead.FrameCount(), version = _entriesVersion, count = Entries.Count;
                var session = HeavyShieldIdentity.Current;
                if (frame > 0 && _preflight.Frame == frame && _preflight.Version == version
                    && _preflight.Count == count && ReferenceEquals(_preflight.Session, session)) return _preflight.Ready;
                bool ready = CheckCarrierPreflightReady();
                _preflight = (frame, version, count, session, ready);
                return ready;
            }
            catch { return false; }
#else
            return CheckCarrierPreflightReady();
#endif
        }
    }

    internal static bool CheckCarrierPreflightReady(bool exactSelection = false)
    {
        try
        {
            if (!Playing || Entries.Count >= 64 || !HeavyShieldNativeHooks.Installed) return false;
#if (IL2CPP || MONO) && !ANDROID
            var managers = Il2CppFastRead.ManagersInst();
            if (!Il2CppFastRead.IsLive(managers)) return false;
#else
            var managers = Managers.Inst;
#endif
            if (managers.targetCache == null || !CombatTargetLife.EnsureRegistered()
                || !HeavyShieldArt.TryGetSoldierSprite(0, out var sprite) || sprite == null) return false;
            long world = managers.world.gameLayer.Pointer.ToInt64();
            foreach (var e in Entries.Values)
                if (e.Career.World == world && (e.RepairUncertain || !e.Attached || !SameRoot(e)
                    || !HeavyShieldIdentity.ValidateCareer(e.Career)
                    || (exactSelection && !HeavyShieldActorVisuals.HasQualifiedVisual(e.Carrier, e.Career.Life, exactSelection: true)))) return false;
            return true;
        }
        catch { return false; }
    }
    internal static bool IsControlled(Archer carrier)
    {
        try { return Live(carrier) && Entries.TryGetValue(RootId(carrier), out var e)
                && SameRoot(e) && HeavyShieldIdentity.ValidateCareer(e.Career) && Ptr(e.Carrier) == Ptr(carrier) && !e.ExitConfirmed; }
        catch { return false; }
    }
    // Independent native marker proof. This lookup never initializes a marker or takes a life number.
    internal static bool HasNativeSourceLife(Archer carrier, long careerLife, bool allowInactive)
    {
        try
        {
            return Live(carrier) && careerLife > 0 && Entries.TryGetValue(RootId(carrier), out var e)
                && Ptr(e.Carrier) == Ptr(carrier) && e.Career.Life == careerLife && HasNativeSourceLife(e, allowInactive);
        }
        catch { return false; }
    }

    internal static bool HasNativeSourceLife(Archer carrier, in HeavyShieldCareerHandle career, bool allowInactive)
    {
        try
        {
            return Live(carrier) && Entries.TryGetValue(career.GoId, out var e)
                && e.Career == career && Ptr(e.Carrier) == Ptr(carrier)
                && HasNativeSourceLife(e, allowInactive);
        }
        catch { return false; }
    }

    private static bool HasNativeSourceLife(Entry e, bool allowInactive)
        => SameRoot(e, allowInactive) && HeavyShieldIdentity.ValidateCareer(e.Career)
            && OriginalSourceLife(e, e.TargetLife, out bool ended) && (allowInactive || !ended);

    // Read-only activation proof for A's deferred attach/reserve gate. Ownership remains IsControlled.
    internal static bool IsCarrierActive(in HeavyShieldCareerHandle handle)
    {
        try
        {
            if (!Playing || !Entries.TryGetValue(handle.GoId, out var e) || e.Career != handle
                || !e.Attached || e.ExitConfirmed || e.Demoting || e.RepairUncertain || e.Policy.RetirementUnknown || e.Policy.PendingBreak
                || BehaviourEnabled(e.Carrier) || !CleanCarrier(e.Carrier, knownRoot: e.Root)
                || (Live(e.Embarkee) && BehaviourEnabled(e.Embarkee)) || HoldsNativeDemoteProof(e.Root)
                || !BehaviourStopped(e) || !ShootAndAttackStopped(e)
                || !HeavyShieldActorVisuals.HasQualifiedVisual(e.Carrier, handle.Life)) return false;
            return true;
        }
        catch { return false; }
    }
    internal static bool TryGetCareer(Damageable damage, out HeavyShieldCareerHandle handle)
    {
        handle = default;
        try
        {
            if (damage == null || !Entries.TryGetValue(damage.gameObject.GetInstanceID(), out var e)
                || !SameRoot(e) || Ptr(damage) != Ptr(e.Damage)
                || !HasNativeSourceLife(e.Carrier, e.Career.Life, false)) return false;
            handle = e.Career; return true;
        }
        catch { return false; }
    }
    internal static bool CaptureCombat(in HeavyShieldCareerHandle handle, out HeavyShieldSavedCombatState saved)
    {
        saved = default;
        if (!TryEntry(handle, out var e)) return false;
        saved = new(e.Policy.Durability, e.Policy.PendingBreak, e.Policy.RetirementUnknown);
        return true;
    }
    internal static bool AttachCarrier(Archer carrier, in HeavyShieldCareerHandle handle, in HeavyShieldSavedCombatState restored)
        => TryAttachCarrier(carrier, handle, restored) == AttachResult.Attached;
    internal static AttachResult TryAttachCarrier(Archer carrier, in HeavyShieldCareerHandle handle, in HeavyShieldSavedCombatState restored)
    {
        AttachResult result = TryAttachCarrierCore(carrier, handle, restored);
        RoleScaleChanged?.Invoke(carrier);
        return result;
    }

    private static AttachResult TryAttachCarrierCore(Archer carrier, in HeavyShieldCareerHandle handle, in HeavyShieldSavedCombatState restored)
    {
        bool attempted = false;
        InvalidateCarrierPreflight();
        try
        {
            // All Deferred exits precede marker/resource registration and native writes, and create no Entry.
            if (carrier == null || carrier.gameObject == null || !HeavyShieldIdentity.ValidateCareer(handle)
                || !HeavyShieldIdentity.TryGetSoldier(carrier, out var career) || career != handle
                || carrier.gameObject.Pointer != handle.Root || carrier.gameObject.GetInstanceID() != handle.GoId
                || !CarrierComponentsValid(carrier) || carrier._damageable.isDead) return AttachResult.Failed;
            if (!Playing) return AttachResult.Deferred;
            if (!InWorld(carrier.gameObject)) return AttachResult.Failed;
            if (HeavyShieldRepair.IsUncertainCareer(handle)) return AttachResult.Failed;
            if (Entries.TryGetValue(handle.GoId, out var endedEntry) && endedEntry.RepairUncertain)
                TryReleaseEndedRepairLife(endedEntry);
            if (Entries.TryGetValue(handle.GoId, out var existing))
            {
                if (existing.RepairUncertain || existing.Career != handle || !SameRoot(existing) || !existing.Attached) return AttachResult.Failed;
                if (!CleanCarrier(carrier)) return AttachResult.Deferred;
                // Ownership is not activation: do not reborrow or re-register an unqualified owned visual.
                return !carrier.enabled && BehaviourStopped(existing) && ShootAndAttackStopped(existing)
                    && HeavyShieldActorVisuals.HasQualifiedVisual(carrier, handle.Life, exactSelection: true) ? AttachResult.Attached : AttachResult.Failed;
            }
            int currentCount = 0;
            foreach (var row in Entries.Values) if (row.Career.World == handle.World) ++currentCount;
            if (currentCount >= 4 || Entries.Count >= 64) return AttachResult.Failed;
            // Only native tower/knight/formation membership is relaxed. OnDisable, not field writes, exits these jobs.
            if (!carrier.enabled || !CleanCarrier(carrier, allowNativeJobs: true)
                || !AndroidUnityCompat.WouldRender(carrier._spriteRenderer)) return AttachResult.Deferred;
            if (!HeavyShieldNativeHooks.Installed || Managers.Inst.targetCache == null) return AttachResult.Deferred;
            foreach (var row in Entries.Values)
                if (row.Career.World == handle.World && (!row.Attached || !SameRoot(row)
                    || !HeavyShieldIdentity.ValidateCareer(row.Career))) return AttachResult.Deferred;
            var policy = new HeavyShieldBlockPolicy();
            if (!policy.Restore(restored.Durability, restored.PendingBreak, restored.RetirementUnknown)) return AttachResult.Failed;
            attempted = true; // registration/assets can mutate native state; there are no Deferred exits beyond this point
            if (!CheckCarrierPreflightReady()) return AttachResult.Failed;
            var e = new Entry { Carrier = carrier, Root = carrier.gameObject, Character = carrier._character, Damage = carrier._damageable,
                Mover = carrier._mover, Embarkee = carrier.Embarkee, Targets = Managers.Inst.targetCache,
                Career = handle, Policy = policy, Facing = handle.Side == HeavyShieldQuota.Side.Left ? -1 : 1,
                LastThreatAt = Clock };
            if (!CombatTargetLife.TryResolve(e.Damage, out e.TargetLife)) return AttachResult.Failed;
            e.EnabledBefore = carrier.enabled;
            e.EmbarkBefore = e.Embarkee != null && e.Embarkee.enabled;
            e.MoveBefore = new(e.Mover); e.NativeBefore = new(carrier);
            e.DamagePtr = e.Damage.Pointer;
            Entries.Add(handle.GoId, e); // fence precedes native OnDisable + mod fanout
            InvalidateCarrierPreflight();
            TrackedDamageablePtrs.Add(e.DamagePtr);
            e.EnabledWrite = true;
            try { MutateCarrier(() => carrier.enabled = false); }
            finally
            {
                e.NativeWrite = new(carrier); e.NativeOwned = true;
                e.MoveWrite = new(e.Mover); e.MoveOwned = true;
            }
            if (!SameRoot(e) || !HeavyShieldIdentity.ValidateCareer(handle)
                || !OriginalSourceLife(e, e.TargetLife, out bool ended) || ended)
                throw new InvalidOperationException("carrier life changed during suspension");
            if (e.Embarkee != null && e.EmbarkBefore) { e.EmbarkWrite = true; MutateCarrier(() => e.Embarkee.enabled = false); }
            e.GrabbableBefore = e.Character.grabbable;
            e.GrabbableWrite = true;
            MutateCarrier(() => e.Character.grabbable = false);
            if (!Playing || carrier.enabled || !BehaviourStopped(e) || !ShootAndAttackStopped(e)
                || !CleanCarrier(carrier) || !SameRoot(e) || !HeavyShieldIdentity.ValidateCareer(handle)
                || !OriginalSourceLife(e, e.TargetLife, out ended) || ended) throw new InvalidOperationException("native suspension unconfirmed");
            e.TargetOwned = true; e.Targets.RegisterPriorityTarget(e.Damage);
            if (!HasPriority(e)) throw new InvalidOperationException("priority target registration unconfirmed");
            if (!HeavyShieldActorVisuals.Register(carrier, handle.Life)) throw new InvalidOperationException("visual registration unconfirmed");
            HeavyShieldActorVisuals.SetFacing(carrier, handle.Life, e.Facing);
            Wear(e);
            if (e.Policy.PendingBreak) HeavyShieldActorVisuals.Trigger(carrier, handle.Life, HeavyShieldAction.Break);
            if (!Playing || !HeavyShieldActorVisuals.HasQualifiedVisual(carrier, handle.Life, exactSelection: true))
                throw new InvalidOperationException("initial visual unqualified");
            e.Attached = true;
            if (!Persist(e)) throw new InvalidOperationException("combat state receipt rejected");
            return AttachResult.Attached;
        }
        catch (Exception ex)
        {
#if ANDROID
            var icall = ex as Il2CppInterop.Runtime.MissingIl2CppInternalCallException;
            Log("attach held: " + ex.GetType().Name
                + (icall == null ? string.Empty
                   : " sig=" + (icall.Signature ?? "<null>") + " msg=" + (icall.Message ?? "<null>")));
#else
            Log("attach held: " + ex.GetType().Name);
#endif
            if (attempted) DetachCarrier(handle); // failed CAS/identity leaves the only credential in Entries
            return AttachResult.Failed;
        }
    }
    internal static bool DetachCarrier(in HeavyShieldCareerHandle handle)
    {
        InvalidateCarrierPreflight();
        if (!Entries.TryGetValue(handle.GoId, out var e)) return true;
        if (e.Career != handle || e.RepairUncertain) return false;
        if (!ReturnBorrowed(e, true)) return false; // ended original life is safe only with its exact managed stamp
        RemoveEntry(handle.GoId); return true;
    }
    private static bool ReturnBorrowed(Entry e, bool allowInactive = false)
    {
        var handle = e.Career;
        try
        {
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
            ClearBannerBuffs(e);
#endif
            e.Attached = false; e.Policy.EndBash(); Persist(e);
            if (!HasNativeSourceLife(e.Carrier, handle.Life, allowInactive))
            { HeavyShieldActorVisuals.Suspend(e.Carrier, handle.Life); return false; }
            if (HeavyShieldActorVisuals.HasVisual(e.Carrier, handle.Life)
                && !HeavyShieldActorVisuals.Unregister(e.Carrier, handle.Life)) return false;
            if (e.EnabledWrite && !e.NativeOwned) return false; // partial suspension with unreadable fields retains its only snapshot
            if (e.TargetOwned)
            {
                e.Targets.DeregisterPriorityTarget(e.Damage);
                if (HasPriority(e)) return false;
                e.TargetOwned = false;
            }
            if (e.MoveOwned)
            {
                if (e.MoveWrite.Matches(e.Mover)) e.MoveBefore.Restore(e.Mover);
                e.MoveOwned = false;
            }
            if (e.NativeOwned) { e.NativeBefore.Restore(e.Carrier, e.NativeWrite); e.NativeOwned = false; }
            if (e.GrabbableWrite)
            {
                if (e.Character == null) return false;
                MutateCarrier(() => e.Character.grabbable = e.GrabbableBefore);
                e.GrabbableWrite = false;
            }
            // Enable resumes by native Reset+Start, after our target registration has been returned.
            if (e.EmbarkWrite && e.Embarkee != null && !e.Embarkee.enabled)
            { MutateCarrier(() => e.Embarkee.enabled = e.EmbarkBefore); e.EmbarkWrite = false; }
            if (e.EnabledWrite && !e.Carrier.enabled)
            { MutateCarrier(() => e.Carrier.enabled = e.EnabledBefore); e.EnabledWrite = false; }
            return true;
        }
        catch (Exception ex) { Log("detach pending: " + ex.GetType().Name); return false; }
    }
    internal static void Tick()
    {
        Scratch.Clear(); Scratch.AddRange(Entries.Values);
        CurrentRoster.Clear(); BannerCandidates.Clear();
#if BIE && (IL2CPP || MONO) && !ANDROID
        bool enabled = FrameWorldContext.Frame < 0 ? Enabled
            : ModConfig.Enabled?.Value == true && ModConfig.HeavyShieldEnabled?.Value == true
                && FrameWorldContext.HasWorldAuth
                && Il2CppFastRead.IsLive(FrameWorldContext.Layer) && FrameWorldContext.IsMainSceneActive;
        bool advancing = enabled && FrameWorldContext.TimeScale > 0f
            && (FrameWorldContext.State == Game.State.Playing
                || (FrameWorldContext.State == Game.State.Menu && FrameWorldContext.IsOnline
                    && FrameWorldContext.Game?.playingOrInMenuWithClient == true))
            && !HeavyShieldIntegration.SerializationInProgress;
        if (!enabled)
#else
        bool advancing = Advancing;
        if (!Enabled)
#endif
        {
#if BIE || (ANDROID && IL2CPP)
            if (!HeavyShieldNetwork.IsOnlineClient || !HeavyShieldNetwork.ClientActive)
#endif
                PixelFxPlayer.ClearChannel(PixelFxChannel.Shield);
            InvalidateCarrierPreflight();
            HeavyShieldBanner.Reset();
            // A configuration switch is not proof of a new owner or an ended life.
            // The policy cancels ordinary work while retaining an issued unknown result.
            HeavyShieldRepair.Tick(_activityWorld, CurrentRoster, false);
            foreach (var entry in Scratch)
            {
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
                ClearBannerBuffs(entry);
#endif
                if (!entry.RepairUncertain || TryReleaseEndedRepairLife(entry)) DetachCarrier(entry.Career);
            }
            return;
        }
        if (!HeavyShieldIdentity.TryGetCampaign(out var campaign))
        {
            PixelFxPlayer.ClearChannel(PixelFxChannel.Shield);
            foreach (var e in Scratch)
            {
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
                ClearBannerBuffs(e);
#endif
                if (!HasNativeSourceLife(e.Carrier, e.Career.Life, false))
                { e.Attached = false; HeavyShieldActorVisuals.Suspend(e.Carrier, e.Career.Life); }
            }
            return;
        }
#if BIE && (IL2CPP || MONO) && !ANDROID
        long world = FrameWorldContext.Layer?.Pointer.ToInt64() ?? 0;
        if (world == 0)
        {
            PixelFxPlayer.ClearChannel(PixelFxChannel.Shield);
            return;
        }
#else
        long world = Managers.Inst.world.gameLayer.Pointer.ToInt64();
#endif
        int land = HeavyShieldIdentity.Current.Land;
        if (world != _activityWorld || land != _activityLand || !SameActivityOwner(campaign)
            || !ReferenceEquals(_activitySession, HeavyShieldIdentity.Current))
        {
            // ReplaceIslandSession installs a new authority object even for same-world
            // reloads with unchanged campaign generation. Old work cannot span that owner.
            PixelFxPlayer.ClearChannel(PixelFxChannel.Shield);
            InvalidateCarrierPreflight();
            HeavyShieldRepair.Reset();
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
            foreach (var old in Scratch) ClearBannerBuffs(old);
#endif
            foreach (var old in Scratch)
                if (old.RepairUncertain)
                {
                    old.RepairUncertain = false;
                    if (BorrowedReturned(old)) RemoveEntry(old.Career.GoId);
                }
            _activityWorld = world; _activityLand = land; _activityCampaign = campaign;
            _activitySession = HeavyShieldIdentity.Current;
            // Banner owns its own context: Activate may already have captured this new
            // context before our first Tick, so resetting it here would lose that request.
        }
        if (advancing)
        {
#if IL2CPP && !ANDROID
            PixelFxPlayer.TickChannel(PixelFxChannel.Shield, Il2CppFastRead.DeltaTime());
#else
            PixelFxPlayer.TickChannel(PixelFxChannel.Shield, Time.deltaTime);
#endif
        }
        else PixelFxPlayer.ClearChannel(PixelFxChannel.Shield);

        for (int i = 0; i < Scratch.Count; i++)
        {
            var e = Scratch[i];
            e.SourceVerifiedThisTick = false;
            try
            {
                if (e.RepairUncertain && TryReleaseEndedRepairLife(e)) continue;
                if (!HasNativeSourceLife(e.Carrier, e.Career.Life, false))
                { e.Attached = false; HeavyShieldActorVisuals.Suspend(e.Carrier, e.Career.Life); continue; }
                e.SourceVerifiedThisTick = true;
#if IL2CPP
                if (Il2CppFastRead.DamageableIsDead(e.Damage)) { ObserveNativeDeath(e.Damage); continue; }
#else
                if (e.Damage.isDead) { ObserveNativeDeath(e.Damage); continue; }
#endif
                if (e.RecoveryDetachPending)
                {
                    if (!e.RepairUncertain && !e.Policy.PendingBreak && !e.Policy.RetirementUnknown && !e.Demoting)
                        DetachCarrier(e.Career);
                    continue;
                }
                if (!e.Attached) continue;
                if (BehaviourEnabled(e.Carrier) || !BehaviourStopped(e) || !CleanCarrier(e.Carrier, knownRoot: e.Root)) { DetachCarrier(e.Career); continue; }
#if IL2CPP || MONO
                bool carrierVerified = !e.Character.grabbable;
                if (!carrierVerified) MutateCarrier(e.Character, static c => c.grabbable = false);
#else
                const bool carrierVerified = false;
                if (e.Character.grabbable) MutateCarrier(e.Character, static c => c.grabbable = false);
#endif
#if IL2CPP || MONO
                bool visualReady = carrierVerified
                    ? HeavyShieldActorVisuals.HasQualifiedVisualAfterSourceProof(e.Carrier, e.Career)
                    : HeavyShieldActorVisuals.HasQualifiedVisual(e.Carrier, e.Career.Life);
#else
                bool visualReady = HeavyShieldActorVisuals.HasQualifiedVisual(e.Carrier, e.Career.Life);
#endif
                if (!visualReady)
                {
                    e.Attached = false; e.Policy.EndBash();
                    if (e.MoveOwned && e.MoveWrite.Matches(e.Mover)) Move(e, Position(e.Carrier).x, 0f);
                    HeavyShieldActorVisuals.Suspend(e.Carrier, e.Career.Life); continue;
                }
                if (e.Policy.PendingBreak)
                {
                    if (advancing)
                    {
#if IL2CPP && !ANDROID
                        if (!HeavyShieldActorVisuals.HasQualifiedVisual(e.Carrier, e.Career.Life, exactSelection: true))
                        {
                            e.Attached = false; e.Policy.EndBash();
                            if (e.MoveOwned && e.MoveWrite.Matches(e.Mover)) Move(e, Position(e.Carrier).x, 0f);
                            HeavyShieldActorVisuals.Suspend(e.Carrier, e.Career.Life); continue;
                        }
#endif
                        Retire(e);
                    }
                    continue;
                }
                if (e.Career.World != world || e.Career.Land != land || !IsMaintenanceEligible(e, visualVerified: true, carrierVerified: carrierVerified)) continue;
                if (advancing) RefreshThreats(e, false);
                BannerCandidates.Add(new(e.Career.Receipt, e.Career.Life,
                    e.Career.Side == HeavyShieldQuota.Side.Left ? -1 : 1, Position(e.Carrier).x,
                    !e.Policy.BashActive && !HeavyShieldRepair.IsQueued(e.Career.Receipt, e.Career.Life)));
                CurrentRoster.Add(e);
            }
            catch (Exception ex) { RecoverDriver(e, ex); }
        }
        HeavyShieldBanner.Tick(campaign, world, BannerCandidates, advancing);
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
        foreach (var e in Scratch)
            if (e.BannerBuffs.Count > 0 && (!e.Attached || ModConfig.Enabled?.Value != true
                || !HeavyShieldBanner.IsAssigned(e.Career.Receipt, e.Career.Life)))
                ClearBannerBuffs(e);
#endif
        bool repairMutated = HeavyShieldRepair.Tick(world, CurrentRoster, advancing, rosterVerified: true);
        if (!advancing || CurrentRoster.Count == 0) return;
#if BIE && (IL2CPP || MONO) && !ANDROID
        var kingdom = FrameWorldContext.Kingdom;
#else
        var managers = Managers.Inst;
        var kingdom = managers != null ? managers.kingdom : null;
#endif
        var left = ReadGuardAnchor(kingdom, Side.Left);
        var right = ReadGuardAnchor(kingdom, Side.Right);
        foreach (var e in CurrentRoster)
        {
            try
            {
                if (e.RepairWearPending)
                { e.RepairWearPending = false; Wear(e); }
                if (e.RepairUncertain)
                { Move(e, Position(e.Carrier).x, 0f); continue; }
                if (repairMutated ? IsMaintenanceEligible(e) : IsVerifiedRosterState(e, world))
                    Drive(e, left, right, repairMutated);
            }
            catch (Exception ex) { RecoverDriver(e, ex); }
        }
    }
    private static void RecoverDriver(Entry e, Exception fault)
    {
        Log("driver held: " + fault.GetType().Name);
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
        ClearBannerBuffs(e);
#endif
        // Pending break before Demote keeps this live entry so the next Tick still runs Retire.
        if (e.Policy.PendingBreak && !e.Policy.RetirementUnknown && !e.Demoting) return;
        // An issued/uncertain retirement or uncertain repair must keep its original credential.
        if (!e.RepairUncertain && !e.Policy.RetirementUnknown && !e.Demoting)
        {
            if (DetachCarrier(e.Career)) return;
            e.RecoveryDetachPending = true;
        }
        e.Attached = false;
        HeavyShieldActorVisuals.Suspend(e.Carrier, e.Career.Life);
    }
    private static bool SameActivityOwner(in HeavyShieldCampaignToken campaign)
        => campaign.Guid == _activityCampaign.Guid && campaign.Global == _activityCampaign.Global
            && campaign.Campaign == _activityCampaign.Campaign && campaign.OwnerGeneration == _activityCampaign.OwnerGeneration;
    // Keep a failing side lookup in the existing per-driver fault path. In particular,
    // a shield on a repair order does not depend on either guard anchor.
    private static (float X, Exception Fault) ReadGuardAnchor(Kingdom kingdom, Side side)
    {
        try { return (kingdom.GetGuardPosition(side).Value, null); }
        catch (Exception ex) { return (float.NaN, ex); }
    }

    private static void Drive(Entry e, (float X, Exception Fault) left, (float X, Exception Fault) right,
        bool repairMutated)
    {
        float now = Clock;
        var carrierPosition = Position(e.Carrier);
        float x = carrierPosition.x;
        int homeFacing = e.Career.Side == HeavyShieldQuota.Side.Left ? -1 : 1;
        if (HeavyShieldRepair.TryGetOrder(e.Career, out var repair))
        {
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
            ClearBannerBuffs(e);
#endif
            SetFacing(e, repair.Facing);
            HeavyShieldActorVisuals.InterruptLeisure(e.Carrier, e.Career.Life);
            bool known = TryActualMotion(e, out var repairMotion);
            if (HeavyShieldActorVisuals.GuardReady(e.Carrier, e.Career.Life))
                TriggerAction(e, HeavyShieldAction.Stow);
            SetPresentation(e,
                repair.Working ? HeavyShieldStance.BackIdle : repairMotion, false, known);
            Move(e, repair.Working ? x : repair.X,
                repair.Working || Math.Abs(repair.X - x) <= .1f ? 0f : Math.Max(.1f, e.Carrier.walkSpeed));
            return;
        }
        SetFacing(e, homeFacing);
        var anchor = homeFacing < 0 ? left : right;
        if (anchor.Fault != null) throw anchor.Fault;
        if (!float.IsFinite(anchor.X)) return;
        int seat = 0;
        foreach (var other in Entries.Values)
            if (other.Attached && other.Career.Side == e.Career.Side && other.Career.GoId < e.Career.GoId
                && other.Career.World == e.Career.World && other.Career.Land == e.Career.Land
                && other.Career.CampaignGuid == e.Career.CampaignGuid
                && (repairMutated ? SameRoot(other) && HeavyShieldIdentity.ValidateCareer(other.Career)
                    : other.SourceVerifiedThisTick)) ++seat;
        float home = anchor.X - homeFacing * (0.25f + seat * 0.5f);
        float travelSpeed = Math.Max(.1f, e.Carrier.walkSpeed);
        bool inBanner = HeavyShieldBanner.TryGetOrder(e.Career.Receipt, e.Career.Life, out var banner);
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
        if (inBanner && ModConfig.Enabled?.Value == true
            && HeavyShieldBanner.TryGetBoundFormation(e.Career.Receipt, e.Career.Life, out var formation))
            SyncBannerBuffs(e, formation);
        else
            ClearBannerBuffs(e);
#endif
        if (inBanner)
        {
            SetFacing(e, banner.Facing);
            home = banner.X;
            if (float.IsFinite(banner.Speed) && banner.Speed > 0f) travelSpeed = banner.Speed;
        }
        GameObject closest = null;
        float nearest = 3f;
        bool bashTargetInRange = false, holdFront = false;
        bool? frontReady = null;
        int count = Math.Min(e.EnemyCount, e.Enemies?.Length ?? 0);
        for (int i = 0; i < count; i++)
        {
            GameObject target = e.Enemies[i];
            if (!TryGetGroundEnemy(target, out var type)) continue;
            var targetPosition = Position(target);
            float dx = (targetPosition.x - x) * e.Facing;
            float dy = targetPosition.y - carrierPosition.y;
            if (!(dx < 3f && Math.Abs(dy) < FrontHeight)) continue;
            // First contact in front of the center belongs to the native collision path.
            if (dx <= 0f
                && IsFrontZone(dx, dy)
                && (IsOrdinaryTroll(type) || (int)type == LurkerEnemyType || type == EnemyType.Stealer)
                && Finite(targetPosition) && Finite(carrierPosition)
                && TryEnemyMotion(target, out var body, out var velocityX)
                && CameFromFront(dx, velocityX * e.Facing)
                && (frontReady ??= Playing && IsFrontBarrier(e, exactSelection: false)) == true
                && TryContact(e, target, targetPosition, x, body, velocityX, out var contact))
            {
                contact.Stop(push: false);
                holdFront = true;
                dx = ShieldFrontClearance;
            }
            if (!(dx > 0f)) continue;
            if (dx < nearest) { closest = target; nearest = dx; }
            if (!bashTargetInRange && dx <= .9f) bashTargetInRange = IsBashTarget(target, type);
        }
        if (inBanner && banner.Hold) { Move(e, x, 0f); return; }
        bool guard = inBanner || Live(closest) || Math.Abs(home - x) < 0.15f;
        bool motionKnown = TryActualMotion(e, out HeavyShieldStance backMotion);
        bool actuallyMoving = motionKnown && backMotion != HeavyShieldStance.BackIdle;
        if (Live(closest) || actuallyMoving || !motionKnown)
            HeavyShieldActorVisuals.InterruptLeisure(e.Carrier, e.Career.Life);
        HeavyShieldActorVisuals.TryPose(e.Carrier, e.Career.Life, out var action, out float elapsed);
        if (action == HeavyShieldAction.Bash)
        {
            Move(e, x, 0f);
            if (elapsed >= HeavyShieldLeapBash.ImpactAtSeconds && e.Policy.TryClaimBashImpact())
            {
                try
                {
                    var own = HeavyShieldActorVisuals.GetOwnedRenderer(e.Carrier, e.Career.Life);
                    HeavyShieldBlockFx.PlayBashWave(own != null ? own : e.Carrier._spriteRenderer,
                        Position(e.Carrier), e.Facing);
#if BIE || (ANDROID && IL2CPP)
                    HeavyShieldNetwork.BroadcastHostAction(e.Carrier, HeavyShieldSync.ActionKind.BashWave);
#endif
                }
                catch { }
                BashImpact(e);
            }
            return;
        }
        if (e.Policy.BashActive) e.Policy.EndBash();
        bool ready = HeavyShieldActorVisuals.GuardReady(e.Carrier, e.Career.Life);
        bool presentation = HeavyShieldPoseMachine.IsPresentationAction(action);
        if (presentation)
        {
            if (guard && !ready) TriggerAction(e, HeavyShieldAction.Equip);
            else if (!guard && ready) TriggerAction(e, HeavyShieldAction.Stow);
        }
        float bashReduction = 0f;
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
        if (bashTargetInRange && inBanner && e.BannerBuffs.Count > 0 && e.Carrier != null
            && e.Carrier._buffable?.IsBuffActive(BuffType.AttackCooldownReduction) == true)
            bashReduction = Math.Max(0f, e.Carrier._cooldownReduction);
#endif
        if (bashTargetInRange && ready && presentation
#if IL2CPP && !ANDROID
            && HeavyShieldActorVisuals.GuardReady(e.Carrier, e.Career.Life, exactSelection: true)
#endif
            && e.Policy.TryBeginBash(now, bashReduction))
        {
            if (!TriggerAction(e, HeavyShieldAction.Bash)) e.Policy.EndBash();
            Move(e, x, 0); return;
        }
        float goal = home;
        if (Live(closest) && ready)
        {
            float limit = x + e.Facing * (nearest - .7f);
            goal = Math.Clamp(limit, home - 1f, home + 1f);
            // The home clamp must not move the goal through a close enemy
            // or let it pull the shield backward past its current ground.
            if ((goal - limit) * e.Facing > 0f) goal = (limit - x) * e.Facing > 0f ? limit : x;
        }
        if (holdFront || (Live(closest) && nearest <= .7f && (goal - x) * e.Facing > 0f)) goal = x;
        bool moving = Math.Abs(goal - x) > 0.1f;
        SetPresentation(e,
            guard ? (actuallyMoving && ready ? HeavyShieldStance.Advance : HeavyShieldStance.GuardIdle) : backMotion,
            Live(closest), motionKnown);
        Move(e, goal, moving ? travelSpeed : 0f);
    }
#if (KTC_GAME_248 || KTC_GAME_250) && (IL2CPP || MONO)
    private static Buffable BannerBuffable(Archer carrier)
        => carrier != null ? (carrier.Buffable ?? carrier._buffable) : null;

    private static void SyncBannerBuffs(Entry e, Formation formation)
    {
        var buffs = formation.currentFormationBuffs;
        var buffable = BannerBuffable(e.Carrier);
        if (buffable == null || buffs == null)
        {
            ClearBannerBuffs(e);
            return;
        }
        for (int i = e.BannerBuffs.Count - 1; i >= 0; i--)
        {
            var owned = e.BannerBuffs[i];
            bool retained = false;
            for (int j = 0; j < buffs.Count; j++)
            {
                var buff = buffs[j];
                if (buff != null && buff.BuffType == owned.Type && buff.ID == owned.Id)
                {
                    retained = true;
                    break;
                }
            }
            bool active = buffable.IsBuffActive(owned.Type);
            if (retained && active) continue;
            if (active) buffable.DeactivateBuff(owned.Type);
            e.BannerBuffs.RemoveAt(i);
        }

        for (int i = 0; i < buffs.Count; i++)
        {
            var buff = buffs[i];
            if (buff == null || buffable.IsBuffActive(buff.BuffType)) continue;
            buffable.ActivateBuff(buff);
            if (buffable.IsBuffActive(buff.BuffType)) e.BannerBuffs.Add((buff.BuffType, buff.ID));
        }
    }

    private static void ClearBannerBuffs(Entry e)
    {
        if (e.BannerBuffs.Count == 0) return;
        try
        {
            // A pooled replacement can occupy the same root. Only the original life owns these buffs.
            var buffable = OriginalSourceLife(e, e.TargetLife, out _) ? BannerBuffable(e.Carrier) : null;
            if (buffable != null)
                for (int i = 0; i < e.BannerBuffs.Count; i++)
                {
                    var type = e.BannerBuffs[i].Type;
                    if (buffable.IsBuffActive(type)) buffable.DeactivateBuff(type);
                }
        }
        catch (Exception ex) { Log("banner buff removal: " + ex.GetType().Name); }
        finally { e.BannerBuffs.Clear(); }
    }
#endif

    private static void SetFacing(Entry e, int facing)
    {
        if (facing != -1 && facing != 1) throw new InvalidOperationException("unknown shield facing");
        if (e.Facing == facing) return;
        e.Facing = facing;
        HeavyShieldActorVisuals.SetFacing(e.Carrier, e.Career.Life, facing);
    }

    private static void RefreshThreats(Entry e, bool force)
    {
        float now = Clock;
        if (!force && now < e.NextScan) return;
        e.NextScan = now + .2f;
        e.ThreatKnown = false; e.Threatened = e.Policy.BashActive; e.EnemyCount = 0;
        string unknown = null;
        try
        {
            var scanner = e.Carrier._enemyScanner;
            if (scanner == null) { ThreatUnknown(e, "missing-scanner", now); return; }
            var observer = scanner.observer;
            var position = Position(e.Carrier);
            float scale = Math.Abs(ScaleX(e.Carrier));
            var filter = scanner._contactFilter;
            // Current 2.4 ARM64 scanner geometry: x +/- localScale.x*range,
            // bottom y=.5, top observer.y+height. The repair predicate covers
            // this local Enemies-layer rectangle; damage requests cover other sources.
            if (!Live(observer) || observer.Pointer != TransformPointer(e.Carrier)
                || !float.IsFinite(position.x) || !float.IsFinite(position.y)
                || !float.IsFinite(scale) || scale < .5f || scale > 2f
                || !float.IsFinite(scanner.range) || !float.IsFinite(scanner.rangeBehind)
                || scanner.range * scale < 3f || scanner.rangeBehind * scale < 3f
                || !float.IsFinite(scanner._height) || scanner._height < 6f
                || position.y + scanner._height <= .5f
                || !float.IsFinite(scanner._interval) || scanner._interval <= 0f)
                unknown = "scanner-geometry";
            if (filter.layerMask.value != 65536 || !filter.useLayerMask || !filter.useTriggers
                || filter.useDepth || filter.useOutsideDepth || filter.useNormalAngle || filter.useOutsideNormalAngle
                || scanner._excludeDead || scanner._tags != null || scanner.additionalRequirements != null)
                unknown = "scanner-filter";

            scanner.Refresh(true);
            int uncompressed = scanner._numFiltered;
            var buffer = scanner._filtered;
            float refreshedAt = scanner._lastRefresh;
            int count = scanner.GetAll(out e.Enemies);
            if (count < 0 || e.Enemies == null || count > e.Enemies.Length)
            { ThreatUnknown(e, "scanner-count", now); return; }
            e.EnemyCount = count; // Combat and repair consume this same effective prefix.
            if (buffer == null || buffer.Length != 12 || uncompressed < 0 || uncompressed >= 12
                || count > uncompressed || buffer.Pointer != e.Enemies.Pointer
                || !float.IsFinite(refreshedAt) || scanner._lastRefresh != refreshedAt)
                unknown = "scanner-capacity-or-refresh";
            if (unknown != null) { ThreatUnknown(e, unknown, now); return; }
            for (int i = 0; i < count; i++)
            {
                var target = e.Enemies[i];
                if (!InWorld(target))
                { unknown = "scanner-target"; break; }
                var enemy = Lookup<Enemy>(target);
                var damage = Lookup<Damageable>(target);
                if (!Live(enemy) || !Live(damage) || !BehaviourEnabled(damage))
                { unknown = "scanner-target"; break; }
                if (!Dead(damage)) e.Threatened = true;
            }
            if (unknown != null) { ThreatUnknown(e, unknown, now); return; }
            e.ThreatKnown = true;
            if (e.Threatened) e.LastThreatAt = now;
        }
        catch { ThreatUnknown(e, "scanner-read", now); }
    }

    private static void ThreatUnknown(Entry e, string reason, float now)
    {
        e.ThreatKnown = false; e.LastThreatAt = now;
        if (ThreatFaults.Count >= 12 || !ThreatFaults.Add(reason)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[HeavyShieldRepair] waiting for known local safety: " + reason); }
        catch { }
    }

    internal static void ObserveIncomingDamage(Damageable damage, int amount)
    {
        try
        {
            if (amount <= 0 || !Playing || !TryGetCareer(damage, out var career)
                || !TryEntry(career, out var e) || e.ExitConfirmed) return;
            e.LastThreatAt = Clock;
            e.Threatened = true;
        }
        catch { }
    }

    internal static bool TryCompleteRepair(in HeavyShieldRepairCompletion completion,
        in HeavyShieldRepairSite site, out bool uncertain)
    {
        uncertain = false;
        Entry entry = null;
        bool committing = false;
        try
        {
            if (!HeavyShieldRepair.IsCompleting(completion) || !Advancing
                || HeavyShieldCombat.InNativeDamageStack || completion.World != _activityWorld
                || site.World != completion.World || site.Life != completion.ShopLife) return false;
            foreach (var e in CurrentRoster)
                if (e.Career.Receipt == completion.Receipt && e.Career.Life == completion.Life)
                { entry = e; break; }
            if (!IsMaintenanceEligible(entry, visualVerified: false, exactSelection: true) || entry.Policy.BashActive
                || HeavyShieldBanner.IsAssigned(completion.Receipt, completion.Life)
                || !HeavyShieldShopShell.TryGetRepairSite(out var currentSite) || currentSite != site) return false;
            RefreshThreats(entry, true); // final local observation, never an old .2-second cache
            var position = entry.Carrier.transform.position;
            if (!entry.ThreatKnown || entry.Threatened || !double.IsFinite(entry.LastThreatAt)
                || Clock - entry.LastThreatAt < HeavyShieldMaintenancePolicy.QuietSeconds
                || !float.IsFinite(position.x) || !float.IsFinite(position.y)
                || Math.Abs(position.x - site.X) > .20f || Math.Abs(position.y - site.Y) > .50f
                || entry.Policy.Durability != completion.ExpectedDurability
                || !Advancing || !HeavyShieldRepair.IsCompleting(completion)) return false;
            committing = true;
            if (!HeavyShieldIdentity.TryCompleteRepair(entry.Career, completion, entry.Policy)) return false;
            // No native/visual call after the adjacent policy+claim commit. Adapter settles
            // the exact completion first; the normal driver then refreshes the existing wear.
            entry.RepairWearPending = true;
            return true;
        }
        catch (Exception ex)
        {
            uncertain = committing;
            if (committing && entry != null) entry.RepairUncertain = true;
            Log("repair commit held: " + ex.GetType().Name);
            return false;
        }
    }

    internal static bool IsRepairSettled(in HeavyShieldRepairCompletion completion)
    {
        Entry entry = null;
        try
        {
            foreach (var e in CurrentRoster)
                if (e.Career.Receipt == completion.Receipt && e.Career.Life == completion.Life)
                { entry = e; break; }
            bool settled = entry != null && HeavyShieldRepair.IsCompleting(completion)
                && entry.Career.World == completion.World && !entry.RepairUncertain
                && HasNativeSourceLife(entry.Carrier, entry.Career.Life, false)
                && HeavyShieldIdentity.TryGetCombatState(entry.Career, out var combat)
                && combat.Durability == HeavyShieldDurabilityMigration.Maximum && !combat.PendingBreak && !combat.RetirementUnknown
                && entry.Policy.Durability == HeavyShieldDurabilityMigration.Maximum && !entry.Policy.PendingBreak && !entry.Policy.RetirementUnknown;
            if (!settled && entry != null) entry.RepairUncertain = true;
            return settled;
        }
        catch { if (entry != null) entry.RepairUncertain = true; return false; }
    }
    private static bool TryActualMotion(Entry e, out HeavyShieldStance stance)
    {
        stance = HeavyShieldStance.BackIdle;
        float speed = float.NaN;
        // 2.1.0 read-only reference: Mover feeds Animator Speed from |rigidbody.velocity.x| and
        // feeds zero while paused. Actual 2.4 interop independently confirms GetFloat/rigidbody.
        // ActualSpeed in the reference is moveSpeed*multiplier, not physical motion evidence.
        // Only the current carrier root's finite physical velocity may replace a failed sample.
        try
        {
            var animator = e.Carrier._animator;
#if IL2CPP && !ANDROID
            if (Live(animator) && BehaviourEnabled(animator)) speed = Il2CppFastRead.AnimatorGetFloat(animator, SpeedHash);
#else
            if (animator != null && animator.enabled) speed = animator.GetFloat(SpeedHash);
#endif
        }
        catch { }
        if (!float.IsFinite(speed))
        {
            try
            {
                var body = e.Mover.rigidbody;
                if (!Live(body) || !Live(e.Root) || RootPointer(body) != e.Root.Pointer
                    || RootPointer(e.Carrier) != e.Root.Pointer || RootId(body) != RootId(e.Carrier)) return false;
                speed = ReadVelocityX(body);
            }
            catch { return false; }
        }
        if (!float.IsFinite(speed)) return false;
        stance = ClassifyActualMotion(speed, e.Carrier.walkSpeed);
        return true;
    }
    internal static HeavyShieldStance ClassifyActualMotion(float speed, float walkSpeed)
    {
        if (!float.IsFinite(speed) || Math.Abs(speed) <= 0.05f) return HeavyShieldStance.BackIdle;
        return float.IsFinite(walkSpeed) && walkSpeed > 0f && Math.Abs(speed) > walkSpeed + 0.05f
            ? HeavyShieldStance.BackRun : HeavyShieldStance.BackWalk;
    }
    private static void Move(Entry e, float goal, float speed)
    {
        if (!HasNativeSourceLife(e.Carrier, e.Career.Life, false)) throw new InvalidOperationException("native mover life unconfirmed");
        if (e.MoveOwned && !e.MoveWrite.Matches(e.Mover)
            && (GoalMode(e.Mover) != Mover.GoalMode.Off || e.Mover._goalSpeed != 0f || !CleanCarrier(e.Carrier)))
            throw new InvalidOperationException("mover taken by another owner");
        e.Mover.SetGoalNoHaglet(goal, speed);
        e.Mover.SetFacingMode(e.Facing < 0 ? Mover.FacingMode.Left : Mover.FacingMode.Right, null);
        e.MoveWrite = new(e.Mover); e.MoveOwned = true;
    }
    private static void BashImpact(Entry e)
    {
        int count = Math.Min(e.EnemyCount, e.Enemies?.Length ?? 0);
        for (int i = 0; i < count && e.Policy.BashActive; i++)
        {
            try
            {
                var root = e.Enemies[i];
                if (!Playing || !HasNativeSourceLife(e.Carrier, e.Career.Life, false)
                    || !HeavyShieldActorVisuals.GuardReady(e.Carrier, e.Career.Life, exactSelection: true)
                    || !TryGetGroundEnemy(root, out var type) || !IsBashTarget(root, type)) continue;
                Vector3 delta = root.transform.position - Position(e.Carrier);
                if (delta.x * e.Facing < 0f || Math.Abs(delta.x) > 1.2f || Math.Abs(delta.y) > 1.5f) continue;
                var damage = Lookup<Damageable>(root);
                if (!CombatTargetLife.TryResolve(damage, out var life) || !e.Policy.TryRegisterBashTarget(life.Life, true)
                    || !CombatTargetLife.TryResolve(damage, out var again) || !CombatTargetToken.Matches(life, again)) continue;
                CombatDamage.Submit(damage, HeavyShieldBlockPolicy.BashDamage, e.Carrier.gameObject, DamageSource.Knight);
            }
            catch { } // one partially faulted native hit is never retried
        }
    }
    internal static bool TryBlock(in HeavyShieldCareerHandle handle)
    {
        if (!Playing || !HeavyShieldIdentity.ValidateCareer(handle) || !TryEntry(handle, out var e) || !e.Attached || e.Carrier.enabled
            || e.RepairUncertain
            || !HasNativeSourceLife(e.Carrier, handle.Life, false)
            || !HeavyShieldActorVisuals.HasQualifiedVisual(e.Carrier, handle.Life, exactSelection: true)) return false;
        // Native Character.OnPreDamageInspired zeroes this request before HP damage.
        // Read the same native condition; let its callback and side effects run.
        if (e.Character.IsInspired()) return false;
        double now;
        try { now = AndroidUnityCompat.UnscaledSeconds(); }
        catch { now = double.NaN; }
        var result = e.Policy.EvaluateHit(now);
        if (result == HeavyShieldBlockPolicy.HitResult.PassThrough) return false;
        // The life policy has committed this block. Persistence/visual feedback may
        // suspend later protection, but must never give this damage back to native.
        try
        {
            if (!Persist(e))
            {
                e.Attached = false;
                HeavyShieldActorVisuals.Suspend(e.Carrier, handle.Life);
            }
        }
        catch
        {
            e.Attached = false;
            try { HeavyShieldActorVisuals.Suspend(e.Carrier, handle.Life); } catch { }
        }
        try { Wear(e); } catch { }
        try
        {
            TriggerAction(e,
                result == HeavyShieldBlockPolicy.HitResult.ShieldBroken ? HeavyShieldAction.Break : HeavyShieldAction.Block);
        }
        catch { }
        try { HeavyShieldActorVisuals.NotifySuccessfulBlock(e.Carrier, handle.Life); } catch { }
        return true;
    }
    private static void Retire(Entry e)
    {
        if (HeavyShieldCombat.InNativeDamageStack || e.Demoting || e.Policy.RetirementUnknown || !SameRoot(e)
            || !HasNativeSourceLife(e.Carrier, e.Career.Life, false)) return;
        if (e.Damage.isDead) { ObserveNativeDeath(e.Damage); return; }
        if (HeavyShieldActorVisuals.TryPose(e.Carrier, e.Career.Life, out var action, out float elapsed)
            && action == HeavyShieldAction.Break && HeavyShieldArtLayout.TryGetSequence(HeavyShieldAtlasId.Soldier, "break", out var clip)
            && elapsed < HeavyShieldPoseMachine.SequenceDuration(clip)) return;
        if (!e.Policy.TryBeginDemote(out ulong lease)) return;
        if (!Persist(e)) { e.Attached = false; return; } // reject native conversion if identity refused its pre-call unknown receipt
        var sourceLife = e.TargetLife;
        if (!HeavyShieldIdentity.TryGetCampaign(out var campaign) || !OriginalSourceLife(e, sourceLife, out bool alreadyEnded) || alreadyEnded)
        { e.Attached = false; HoldNativeDemoteUnknown(e); return; }
        e.DemoteCampaign = campaign; e.DemoteLife = sourceLife; e.Demoting = true;
        try
        {
            Character successor = e.Character.Demote();
            if (CompleteDemote(e, e.Career, campaign, sourceLife, successor)) e.Policy.ConfirmDemote(lease);
        }
        catch (Exception ex) { Log("native demote unknown, receipt held: " + ex.GetType().Name); }
        finally
        {
            e.Demoting = false;
            ObserveNativeDeath(e.Damage);
            if (!e.ExitConfirmed) HoldNativeDemoteUnknown(e);
        }
    }

    internal static NativeDemoteCapture BeginNativeDemote(Character source)
    {
        var capture = new NativeDemoteCapture();
        try
        {
            // A nested or overflow native call never borrows an outer source proof. Our own Retire owns its exit separately.
            if (Enabled && NativeDemotes.Depth == 0 && source != null && source.gameObject != null
                && source.gameObject.activeInHierarchy && Entries.TryGetValue(source.gameObject.GetInstanceID(), out var e)
                && e.Attached && !e.Demoting && Ptr(source) == Ptr(e.Character) && SameRoot(e)
                && HeavyShieldIdentity.TryGetSoldier(e.Carrier, out var career) && career == e.Career
                && HeavyShieldIdentity.ValidateCareer(career) && HeavyShieldIdentity.TryGetCampaign(out var campaign)
                && HasNativeSourceLife(e.Carrier, career.Life, false)
                && CombatTargetLife.TryResolve(e.Damage, out var life) && CombatTargetToken.Matches(life, e.TargetLife))
            {
                capture.Entry = e; capture.Source = source; capture.Career = career; capture.Campaign = campaign;
                capture.Life = life; capture.Active = true;
            }
        }
        catch { }
        capture.Scope = NativeDemotes.Push(capture, capture.Active);
        return capture;
    }
    internal static void ObserveNativeDemoteReturn(NativeDemoteCapture capture, Character successor)
    {
        try
        {
            if (capture == null || !capture.Active || capture.Closed || !NativeDemotes.TryPeek(out var top)
                || !ReferenceEquals(top, capture)) return;
            capture.Confirmed = CompleteDemote(capture.Entry, capture.Career, capture.Campaign, capture.Life, successor);
        }
        catch { } // the finalizer preserves the unknown paid claim after the stack closes
    }
    internal static bool HoldsNativeDemoteProof(GameObject root)
    {
        try
        {
            if (!Live(root) || !Entries.TryGetValue(ObjectId(root), out var e) || root.Pointer != e.Career.Root
                || (!e.Demoting && (_nativeDemotes == null || _nativeDemotes.Depth == 0))
                || !SameRoot(e, true) || !HeavyShieldIdentity.ValidateCareer(e.Career)) return false;
            if (e.Demoting) return HeavyShieldIdentity.ValidateCampaign(e.DemoteCampaign)
                && OriginalSourceLife(e, e.DemoteLife, out _);
            return NativeDemotes.TryPeek(out var capture) && capture.Active && !capture.Closed && capture.Entry == e
                && capture.Career == e.Career && Ptr(capture.Source) == Ptr(e.Character)
                && HeavyShieldIdentity.ValidateCampaign(capture.Campaign) && OriginalSourceLife(e, capture.Life, out _);
        }
        catch { return false; }
    }
    private static bool OriginalSourceLife(Entry e, in CombatTargetToken life, out bool ended)
    {
        ended = false;
        var root = e.Root;
        if (!Live(root) || root.Pointer != life.GoPointer || ObjectId(root) != life.GoId
            || RootPointer(e.Carrier) != life.GoPointer || Ptr(e.Damage) != life.Damageable || life.Life == 0) return false;
        var marker = e.TargetMarker;
        if (!Live(marker) || marker.Pointer == IntPtr.Zero || RootPointer(marker) != life.GoPointer)
            e.TargetMarker = marker = Lookup<CombatTargetLifeMarker>(root);
        if (!Live(marker) || !BehaviourEnabled(marker) || !marker.Observing) return false;
        if (!ActiveRoot(root))
        { ended = true; return marker.Life == 0 && marker.LastObservedLife == life.Life; }
        // A current new life is an ended old source, but cannot authorize reads/writes on the new life.
        ended = marker.Life != life.Life;
        return !ended;
    }
    private static bool CompleteDemote(Entry e, in HeavyShieldCareerHandle career, in HeavyShieldCampaignToken campaign,
        in CombatTargetToken life, Character successor)
    {
        if (e == null || e.ExitConfirmed) return e?.ExitConfirmed == true;
        if (e.Career != career || !SameRoot(e, true) || !HeavyShieldIdentity.ValidateCareer(career)
            || !HeavyShieldIdentity.ValidateCampaign(campaign) || !OriginalSourceLife(e, life, out bool ended)) return false;
        if (e.Damage.isDead)
        {
            bool wasDemoting = e.Demoting; e.Demoting = false;
            try { ObserveNativeDeath(e.Damage); }
            finally { e.Demoting = wasDemoting; }
            return e.ExitConfirmed; // same-life Dead always wins over a returned Peasant
        }
        if (!ended || successor == null || successor.gameObject == null || !InWorld(successor.gameObject)
            || successor.gameObject.GetComponent<Peasant>() == null || successor.gameObject.Pointer == career.Root
            || !ReturnBorrowed(e, true)) return false;
        if (!HeavyShieldIdentity.ObserveNativeExitProof(career, HeavyShieldExitKind.DemotedToPeasant)
            || !HeavyShieldIdentity.ConfirmExit(career, HeavyShieldExitKind.DemotedToPeasant, successor)) return false;
        e.ExitConfirmed = true; ReleaseEnded(e); return true;
    }
    private static void HoldNativeDemoteUnknown(Entry e)
    {
        if (e == null || e.ExitConfirmed) return;
        e.Attached = false;
        try
        {
            // Never hand a recycled root to A: that would mark the new career unresolved.
            if (!SameRoot(e, true) || !HeavyShieldIdentity.ValidateCareer(e.Career)) return;
            ReturnBorrowed(e, true);
            HeavyShieldIdentity.ObservePoolDespawn(e.Carrier.gameObject, 0f);
        }
        catch { }
    }
    internal static void ObserveNativeDeath(Damageable damage)
    {
        try
        {
            if (damage == null || !Entries.TryGetValue(damage.gameObject.GetInstanceID(), out var e)
                || !SameRoot(e, true) || Ptr(damage) != Ptr(e.Damage) || !damage.isDead
                || !HeavyShieldIdentity.ValidateCareer(e.Career) || e.Demoting
                || !OriginalSourceLife(e, e.TargetLife, out _)) return;
            if (!ReturnBorrowed(e, true)) return;
            HeavyShieldIdentity.ObserveNativeExitProof(e.Career, HeavyShieldExitKind.Dead);
            if (!HeavyShieldIdentity.ConfirmExit(e.Career, HeavyShieldExitKind.Dead, null)) return;
            e.Policy.MarkDead();
            e.ExitConfirmed = true; ReleaseEnded(e);
        }
        catch { }
    }
    internal static void BeforeNativePoolDespawn(GameObject root)
    {
        try
        {
            if (root == null || !Entries.TryGetValue(root.GetInstanceID(), out var e) || root.Pointer != e.Career.Root) return;
            if (!e.Demoting && e.Damage.isDead) { ObserveNativeDeath(e.Damage); return; }
            bool held = HoldsNativeDemoteProof(root);
            if (ReturnBorrowed(e) && !held && !e.RepairUncertain) RemoveEntry(e.Career.GoId);
            // Uncertain repair credentials survive this BEFORE notification. The actual
            // native inactive/marker proof in AfterNativePoolDespawn may end their scope.
        }
        catch { }
    }
    internal static void AfterNativePoolDespawn(GameObject root, float delay)
    {
        try
        {
            if (delay > 0f || root == null || root.activeInHierarchy
                || !Entries.TryGetValue(root.GetInstanceID(), out var e) || root.Pointer != e.Career.Root) return;
            TryReleaseEndedRepairLife(e);
        }
        catch { }
    }
    private static bool BorrowedReturned(Entry e) => !e.MoveOwned && !e.NativeOwned && !e.TargetOwned
        && !e.EnabledWrite && !e.EmbarkWrite && !e.GrabbableWrite;
    private static bool TryReleaseEndedRepairLife(Entry e)
    {
        if (!e.RepairUncertain || !BorrowedReturned(e)) return false;
        try
        {
            // OriginalSourceLife can prove an ended old life without permitting any native
            // access on its replacement. This path only drops the old managed credential.
            bool originalProof = OriginalSourceLife(e, e.TargetLife, out bool ended);
            if (!ended) return false;
            if (!originalProof)
            {
                // Inactive after an observation gap also sets ended=true, but has no
                // exact last-life receipt. Only an independently observed positive
                // replacement life can authorize dropping the old credential here.
                var root = e.Carrier != null ? e.Carrier.gameObject : null;
                var marker = root != null ? root.GetComponent<CombatTargetLifeMarker>() : null;
                if (root == null || root.Pointer != e.TargetLife.GoPointer
                    || root.GetInstanceID() != e.TargetLife.GoId || !root.activeInHierarchy
                    || marker == null || !marker.enabled || !marker.Observing
                    || marker.Life <= 0 || marker.Life == e.TargetLife.Life) return false;
            }
            HeavyShieldRepair.EndConfirmedCareer(e.Career);
            e.RepairUncertain = false; e.Attached = false;
            RemoveEntry(e.Career.GoId);
            return true;
        }
        catch { return false; }
    }
    private static void ReleaseEnded(Entry e)
    {
        // No native field/enable writes after a terminal career: the old root may be pooled already.
        HeavyShieldRepair.EndConfirmedCareer(e.Career);
        e.Attached = false;
        HeavyShieldActorVisuals.Unregister(e.Carrier, e.Career.Life);
        if (e.TargetOwned) { e.Targets.DeregisterPriorityTarget(e.Damage); e.TargetOwned = false; }
        RemoveEntry(e.Career.GoId);
    }
    private static bool Persist(Entry e)
        => !e.RepairUncertain && HeavyShieldIdentity.UpdateCombatState(e.Career, new(e.Policy.Durability, e.Policy.PendingBreak, e.Policy.RetirementUnknown));
    private static void SetPresentation(Entry e, HeavyShieldStance stance, bool threatened, bool motionKnown)
    {
        HeavyShieldActorVisuals.SetPresentation(e.Carrier, e.Career.Life, stance, threatened, motionKnown);
#if BIE || (ANDROID && IL2CPP)
        (e.LastStance, e.LastThreatened, e.LastMotionKnown) = (stance, threatened, motionKnown);
#endif
    }

    private static bool TriggerAction(Entry e, HeavyShieldAction action)
    {
        if (!HeavyShieldActorVisuals.Trigger(e.Carrier, e.Career.Life, action)) return false;
#if BIE || (ANDROID && IL2CPP)
        // The five transient pose actions share the protocol's 1..5 values.
        HeavyShieldNetwork.BroadcastHostAction(e.Carrier, (HeavyShieldSync.ActionKind)action);
#endif
        return true;
    }

#if BIE || (ANDROID && IL2CPP)
    internal static bool TryReadHostSoldierPresentation(Archer archer, long life, out HeavyShieldStance stance,
        out HeavyShieldWear wear, out int facing, out bool threatened, out bool motionKnown)
    {
        (stance, wear, facing, threatened, motionKnown) = (default, default, 1, false, false);
        if (!Live(archer) || !Entries.TryGetValue(RootId(archer), out var e)
            || e.Career.Life != life || e.Carrier.Pointer != archer.Pointer || !e.Attached || e.ExitConfirmed) return false;
        (stance, wear, facing, threatened, motionKnown) = (e.LastStance,
            (HeavyShieldWear)HeavyShieldDurabilityMigration.WearBand(e.Policy.Durability),
            e.Facing, e.LastThreatened, e.LastMotionKnown);
        return true;
    }
#endif

    private static void Wear(Entry e)
    { HeavyShieldActorVisuals.SetWear(e.Carrier, e.Career.Life, (HeavyShieldWear)HeavyShieldDurabilityMigration.WearBand(e.Policy.Durability)); }
    internal const int LurkerEnemyType = 14; // The named enum member starts in 2.4.8.
    internal static EnemyType EnemyTypeOf(Enemy enemy)
#if HEAVY_SHIELD_ART_CORE_ONLY || !IL2CPP
        => enemy.Type;
#else
        => enemy._type; // Generated field load, unlike get_Type's boxed runtime invoke.
#endif

    private static bool TryGetGroundEnemy(GameObject root, out EnemyType type)
    {
        type = default;
        try
        {
            if (!InWorld(root)) return false;
            var enemy = Lookup<Enemy>(root); var damage = Lookup<Damageable>(root);
            if (!Live(enemy) || !Live(damage) || !BehaviourEnabled(damage) || Dead(damage)) return false;
            type = EnemyTypeOf(enemy);
            return type != EnemyType.Object && type != EnemyType.Squid;
        }
        catch { return false; }
    }
    private static bool IsBashTarget(GameObject root, EnemyType type)
    {
        if ((int)type == LurkerEnemyType) return true;
#if (KTC_GAME_248 || KTC_GAME_250) && !ANDROID
        if (Live(Lookup<AnubisWarriorEnemy>(root))) return true;
#endif
        return IsOrdinaryTroll(type) && Live(Lookup<Troll>(root))
            || type == EnemyType.Archer && Live(Lookup<GreedArcher>(root));
    }
    internal static bool IsOrdinaryTroll(EnemyType type)
        => type == EnemyType.TrollWeak || type == EnemyType.TrollMedium || type == EnemyType.ToughTroll;
    private static bool CarrierComponentsValid(Archer a)
    {
        return Live(a._character) && Live(a._damageable) && Live(a._mover) && Live(a.persistent)
            && a.behaviour != null && a.shoot != null && a.attack != null
            && Live(a._spriteRenderer) && Live(a._animator) && a._enemyScanner != null
            && !HeroArcherRuntime.IsHero(a) && !MusketeerRuntime.IsMusketeer(a);
    }
    private static bool CleanCarrier(Archer a, bool allowNativeJobs = false, GameObject knownRoot = null)
    {
        if (!Live(a)) return false;
        var root = ReferenceEquals(knownRoot, null) ? a.gameObject : knownRoot;
        if (ReferenceEquals(root, null) || RootPointer(a) != root.Pointer || !InWorld(root) || !CarrierComponentsValid(a))
            return false;
        var character = a._character;
        var damage = a._damageable;
        if (!BehaviourEnabled(character) || Grabbed(character) || !BehaviourEnabled(damage) || Dead(damage)
            || !BehaviourEnabled(a._mover) || !BehaviourEnabled(a.persistent)
            || (!allowNativeJobs && (Live(a._guardSlot) || Live(a._knight) || Live(a._currentFormation)))
            || a._unitController != null) return false;
#if IL2CPP
        var embarkee = a._embarkee;
#else
        var embarkee = a.Embarkee;
#endif
#if IL2CPP && !ANDROID
        return !Live(embarkee) || !Il2CppFastRead.EmbarkeeIsEmbarked(embarkee)
            && !Il2CppFastRead.EmbarkeeTargetingEmbarkable(embarkee);
#else
        return embarkee == null || !embarkee.IsEmbarked && !embarkee.IsTargetingEmbarkable;
#endif
    }
    private static bool BehaviourStopped(Entry e)
#if IL2CPP
        => Stopped(e.Carrier.behaviour, ref e.BehaviourRoutine);
#else
        => Stopped(e.Carrier.behaviour);
#endif

    private static bool ShootAndAttackStopped(Entry e)
#if IL2CPP
        => Stopped(e.Carrier.shoot, ref e.ShootRoutine) && Stopped(e.Carrier.attack, ref e.AttackRoutine);
#else
        => Stopped(e.Carrier.shoot) && Stopped(e.Carrier.attack);
#endif

#if IL2CPP
    private static bool Stopped(IHaglet routine, ref (IntPtr Ptr, Haglet Cast) cached)
    {
        IntPtr pointer = routine?.Pointer ?? IntPtr.Zero;
        if (pointer == IntPtr.Zero) { cached = default; return false; }
        if (pointer != cached.Ptr || cached.Cast is null || cached.Cast.WasCollected)
            cached = (pointer, routine.TryCast<Haglet>());
        var haglet = cached.Cast;
        if (haglet == null) return false;
#if !ANDROID
        return Il2CppFastRead.HagletStoppedAndIdle(haglet);
#else
        return (haglet.stopped || haglet.completed) && !haglet.executing;
#endif
    }
#else
    private static bool Stopped(IHaglet routine)
    {
        var haglet = routine?.TryCast<Haglet>();
        return haglet != null && (haglet.stopped || haglet.completed) && !haglet.executing;
    }
#endif
    private static bool HasPriority(Entry e)
    {
        var rows = e.Targets._trollPriorityTargets;
        if (rows == null) return false;
        for (int i = 0; i < rows.Count; i++) if (Ptr(rows[i]) == Ptr(e.Damage)) return true;
        return false;
    }
    private static bool TryEntry(in HeavyShieldCareerHandle handle, out Entry e)
    { e = null; return Entries.TryGetValue(handle.GoId, out e) && e.Career == handle && SameRoot(e); }
    private static bool SameRoot(Entry e, bool allowInactive = false)
    {
        try
        {
            var root = e.Root;
            var layer = CurrentLayer();
            return Live(e.Carrier) && Live(root) && RootPointer(e.Carrier) == root.Pointer
                && Live(layer) && (allowInactive || InWorld(root, layer))
                && root.Pointer == e.Career.Root && ObjectId(root) == e.Career.GoId
                && layer.Pointer.ToInt64() == e.Career.World && e.Career.Life > 0;
        }
        catch { return false; }
    }
    private static IntPtr Ptr(Il2CppObjectBase value) => value?.Pointer ?? IntPtr.Zero;
    private static Transform CurrentLayer()
    {
#if (IL2CPP || MONO) && !ANDROID
        var managers = Il2CppFastRead.ManagersInst();
        var world = Live(managers) ? managers.world : null;
        return Live(world) ? world.gameLayer : null;
#else
        var managers = Managers.Inst;
        var world = managers != null ? managers.world : null;
        return world != null ? world.gameLayer : null;
#endif
    }

    internal static bool InWorld(GameObject root) => InWorld(root, CurrentLayer());

    private static bool InWorld(GameObject root, Transform layer)
    {
        if (!Live(root) || !ActiveRoot(root) || !Live(layer)) return false;
#if !ANDROID && (IL2CPP || MONO)
        return OptionalQoLScope.TryGetLayerSceneInfo(layer, out int sceneHandle)
            && Il2CppFastRead.SceneHandle(root) == sceneHandle && Il2CppFastRead.GameObjectIsInLayer(root, layer);
#else
        var layerObject = layer.gameObject;
        if (layerObject == null || !layerObject.activeInHierarchy || root.scene.handle != layerObject.scene.handle) return false;
        Transform t = root.transform;
        if (t == null) return false;
        Transform p = t.parent;
        return (p != null && p.Pointer == layer.Pointer) || t.IsChildOf(layer);
#endif
    }

#if (IL2CPP || MONO) && !ANDROID
#if BIE
    internal static float Clock => FrameWorldContext.TimeNow;
#else
    internal static float Clock => Il2CppFastRead.TimeNow();
#endif
    private static bool Live(UnityEngine.Object value) => Il2CppFastRead.IsLive(value);
    private static bool BehaviourEnabled(Behaviour value) => Il2CppFastRead.BehaviourEnabled(value);
    private static bool ActiveRoot(GameObject root) => Il2CppFastRead.ActiveInHierarchy(root);
    private static int ObjectId(UnityEngine.Object value) => Il2CppFastRead.InstanceId(value);
    internal static int RootId(Component value) => Il2CppFastRead.ComponentGameObjectInstanceId(value);
    private static IntPtr RootPointer(Component value) => Il2CppFastRead.ComponentGameObjectObjectPtr(value);
    private static IntPtr TransformPointer(Component value) => Il2CppFastRead.ComponentTransformObjectPtr(value);
    private static bool Dead(Damageable value) => Il2CppFastRead.DamageableIsDead(value);
    private static Mover.GoalMode GoalMode(Mover value) => Il2CppFastRead.MoverGoalMode(value);
    private static bool Grabbed(Character value) => Il2CppFastRead.CharacterGrabbed(value);
    private static float ScaleX(Component value) => Il2CppFastRead.ComponentLocalScale(value).x;
#else
    internal static float Clock => Time.time;
    private static bool Live(object value) => value is UnityEngine.Object unity ? unity != null : value != null;
    private static bool BehaviourEnabled(Behaviour value) => value.enabled;
    private static bool ActiveRoot(GameObject root) => root.activeInHierarchy;
    private static int ObjectId(UnityEngine.Object value) => value.GetInstanceID();
    internal static int RootId(Component value) => value.gameObject.GetInstanceID();
    private static IntPtr RootPointer(Component value) => value.gameObject?.Pointer ?? IntPtr.Zero;
    private static IntPtr TransformPointer(Component value) => value.transform.Pointer;
    private static bool Dead(Damageable value) => value.isDead;
    private static Mover.GoalMode GoalMode(Mover value) => value.goalMode;
    private static bool Grabbed(Character value) => value.grabbed;
    private static float ScaleX(Component value) => value.transform.localScale.x;
#endif
    internal static bool IsLive(UnityEngine.Object value) => Live(value);

#if HEAVY_SHIELD_ART_CORE_ONLY || !IL2CPP
    internal static Vector3 Position(Component value) => value.transform.position;
    private static Vector3 Position(GameObject value) => value.transform.position;
    internal static T Lookup<T>(GameObject root) where T : Component => root.GetComponent<T>();
    internal static T Lookup<T>(Component root) where T : Component => Live(root) ? root.gameObject.GetComponent<T>() : null;
#else
    internal static Vector3 Position(Component value) => Il2CppFastRead.ComponentPosition(value);
    private static Vector3 Position(GameObject value) => Il2CppFastRead.GameObjectPosition(value);
    internal static T Lookup<T>(GameObject root) where T : Component => Il2CppFastRead.GameObjectLookup<T>(root);
    internal static T Lookup<T>(Component root) where T : Component => Il2CppFastRead.ComponentLookupOnRoot<T>(root);
#endif
    private static void Log(string message)
    {
        if (LoggedFaults.Count >= 16) return;
        int separator = message.IndexOf(':');
        string key = separator >= 0 ? message.Substring(0, separator) : message;
        if (!LoggedFaults.Add(key)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[HeavyShieldRuntime] " + message); }
        catch { }
    }
}

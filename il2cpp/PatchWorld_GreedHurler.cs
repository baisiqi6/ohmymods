#if BIE || ANDROID
using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
#if IL2CPP
#if ANDROID
using BlueprintList = Il2CppSystem.Collections.Generic.List<Il2Cpp.EnemyBlueprint>;
using BlueprintArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2Cpp.EnemyBlueprint>;
using Haglet = Il2CppCoatsink.Common.Haglet;
#else
using BlueprintList = Il2CppSystem.Collections.Generic.List<EnemyBlueprint>;
using BlueprintArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EnemyBlueprint>;
using Haglet = Coatsink.Common.Haglet;
#endif
using BlueprintKey = System.IntPtr;
using ColliderBuffer = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.Collider2D>;
#else
using BlueprintList = System.Collections.Generic.List<EnemyBlueprint>;
using Haglet = Coatsink.Common.Haglet;
using BlueprintKey = EnemyBlueprint;
using ColliderBuffer = UnityEngine.Collider2D[];
#endif
using static KingdomEnhancedMod.GreedHurlerPolicy;
using Pose = KingdomEnhancedMod.GreedHurlerPolicy.Pose;
using Event = KingdomEnhancedMod.GreedHurlerPolicy.Event;

namespace KingdomEnhancedMod;

internal static class PatchWorld_GreedHurler
{
    private const string OverlayName = "KEM_GreedHurlerOverlay", VictimName = "KEM_GreedHurlerVictim";
    private const int PlayerOne = 0, QueueLimit = 64;
    private const float SendTtl = 1f, ReceiveTtl = 2f;
    private const float WaveRefreshSeconds = 0.5f, IndefinitePause = 1e6f;

    private sealed class Hurler
    {
        internal Boss Boss;
        internal int DamageId;
        internal bool Authority;
        internal StateMachine HostAi;
        internal int OrigHitDamage, OrigWallHitDamage, OrigPhysicalLayer;
        internal float OrigWalkSpeed, OrigRetreatSpeed, OrigMass, OrigPause, OrigSpeed, OrigFacing, OrigGoalX, OrigGoalSpeed;
        internal Mover.GoalMode OrigGoalMode;
        internal RigidbodyType2D OrigBodyType;
        internal Rect OrigHitBox;
        internal bool OrigRearingDisabled, OrigRetreatAtDawn, OrigDestroyOnDeath, OrigAttacking, OrigDespawnOnLoad;
        internal bool HasOrigRearing, DeathBodyFrozen, DeathCollidersDisabled;
        internal SpriteRenderer Renderer;
        internal Material NormalMaterial;
        internal Color FlashColor;
        internal bool HasOverlayProperty, OverlayDirty;
#if ANDROID
        internal Material FlashMaterial;
#endif
        internal readonly List<SpriteRenderer> OwnsHide = new();
        internal readonly List<Collider2D> DisabledColliders = new();
        internal Pose Action;
        internal sbyte Facing;
        internal float Elapsed, Flash, Cooldown, MeleeWait, RetreatElapsed;
        internal float WaveRefreshWait, WaveTargetX, WaveMultiplier;
        internal bool ImpactDone, Retreating, HasEngaged;
        internal bool NextLeftPunch;
        internal int ThrowsUsed, AnnouncedGeneration, NetId;
        internal VictimFlight Held;
    }

    private sealed class VictimFlight
    {
        internal Hurler Owner;
        internal Troll Troll;
        internal Haglet Behaviour;
        internal int DamageId, NetId;
        internal bool Released, PausedBehaviour, OwnsPhysics;
        internal RigidbodyType2D BodyType;
        internal float OriginalPause, OriginalSpeed, Elapsed, WallX;
        internal double AwaitReleaseUntil;
        internal Vector3 OriginalPosition;
        internal sbyte Facing;
        internal SpriteRenderer Renderer;
        internal Transform GroundParent;
        internal ThrowPath Path;
        internal readonly List<(Collider2D Collider, bool Enabled)> Colliders = new();
        internal readonly List<SpriteRenderer> OwnsHide = new();
    }

    // Retain the wrapper until consumption/eviction so its IL2CPP address cannot be reused.
    private static readonly Dictionary<BlueprintKey, EnemyBlueprint> Blueprints = new();
    private static readonly Dictionary<int, Hurler> HurlersByDamage = new();
    private static readonly Dictionary<int, VictimFlight> VictimsByDamage = new();
    private static readonly List<Hurler> Active = new();
    private static readonly List<VictimFlight> Victims = new();
    private static readonly List<(Hurler Owner, VictimFlight Victim, Message Message, double Expires)> Sends = new();
    private static readonly List<(int Generation, Message Message, double Expires)> Receives = new();
    private static readonly HashSet<int> Waiting = new();
    private static readonly HashSet<int> HitUnits = new();
    private static ColliderBuffer _query;
    private static ContactFilter2D _wallFilter, _unitFilter, _victimFilter;
    private static bool _atlasLoadFailed;
    private static Sprite[] _frames, _victimFrames;
    private static int _overlayColorId;
#if !ANDROID
    private static MaterialPropertyBlock _overlayBlock;
#endif

    static PatchWorld_GreedHurler()
    {
        CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelGreedHurler, Receive,
            onBindingInvalidated: OnBindingInvalidated, onSessionReset: ResetNetwork);
    }

    private static BlueprintKey Key(EnemyBlueprint blueprint) =>
#if IL2CPP
        blueprint.Pointer;
#else
        blueprint;
#endif

    [HarmonyPatch(typeof(EnemyManager), nameof(EnemyManager.GetEnemies),
        new[] { typeof(Wave), typeof(int), typeof(int), typeof(int), typeof(bool) })]
    private static class WavePatch
    {
        [HarmonyPostfix]
        private static void Postfix(EnemyManager __instance, Wave __0, BlueprintList __result)
        {
            if (!NetworkBigBoss.HasWorldAuth || !ModConfig.Enabled.Value || !ModConfig.GreedHurlerEnabled.Value
                || __0 == null || __0.type is not (WaveType.Regular or WaveType.BossWave)
                || __result == null || __result.Count == 0 || __instance.director == null)
                return;

            // Use the actual spawn day, independent of EnemyTimelineSpeed's argument rewrite.
            int count = WaveCount(__instance.director.CurrentDayForSpawning, ModConfig.GreedHurlerStartDay.Value,
                __0.type == WaveType.BossWave || __instance.isRedMoon);
            if (count == 0 || __instance.GetPrefab(EnemyType.Boss) == null || !EnsureAtlases()) return;
            uint waveId = __result[0].waveID;
            for (int i = 0; i < count && Blueprints.Count < MaxBlueprints; i++)
            {
                var blueprint = new EnemyBlueprint(EnemyType.Boss, waveId) { waveType = __0.type, trollRetreatAtDawn = true };
                Blueprints.Add(Key(blueprint), blueprint);
                __result.Add(blueprint);
            }
        }
    }

    [HarmonyPatch(typeof(EnemyBlueprint), nameof(EnemyBlueprint.Instantiate), new[] { typeof(Vector3), typeof(Transform) })]
    private static class BlueprintPatch
    {
        [HarmonyPostfix]
        private static void Postfix(EnemyBlueprint __instance, Enemy __result)
        {
            if (__instance == null || Blueprints.Count == 0) return;
            if (!Blueprints.Remove(Key(__instance)) || !NetworkBigBoss.HasWorldAuth || __result == null) return;

            // Once a wave is queued, its extra carriers remain Hurlers across a setting change.
            var boss = __result.GetComponent<Boss>();
            if (boss == null || BeginHurler(boss, authority: true, FacingSign(boss.transform.localScale.x)) == null)
                Pool.Despawn(__result.gameObject, syncDespawn: true);
        }
    }

    // A saved spawn queue is reconstructed with new blueprint identities.
#if IL2CPP
    [HarmonyPatch(typeof(Portal), nameof(Portal.Persistent_IBehaviour_RetrieveData), new Type[0])]
#else
    [HarmonyPatch(typeof(Portal), "Persistent.IBehaviour.RetrieveData", new Type[0])]
#endif
    private static class PortalSavePatch
    {
        [HarmonyPostfix]
#if IL2CPP
        private static void Postfix(Il2CppSystem.Object __result)
#else
        private static void Postfix(object __result)
#endif
        {
            if (Blueprints.Count == 0) return;
#if IL2CPP
            var data = __result?.TryCast<PortalData>();
#else
            var data = __result as PortalData;
#endif
            var queue = data?.spawnQueue;
            if (queue == null || queue.Length == 0) return;
            int count = 0;
            foreach (var blueprint in queue)
                if (!IsMarked(blueprint)) count++;
            if (count == queue.Length) return;

#if IL2CPP
            var saved = new BlueprintArray((long)count);
#else
            var saved = new EnemyBlueprint[count];
#endif
            int index = 0;
            foreach (var blueprint in queue)
                if (!IsMarked(blueprint)) saved[index++] = blueprint;
            data.spawnQueue = saved;
        }
    }

    private static bool IsMarked(EnemyBlueprint blueprint) => blueprint != null && Blueprints.ContainsKey(Key(blueprint));

    [HarmonyPatch(typeof(Boss))]
    private static class BossHooks
    {
        [HarmonyPrefix, HarmonyPatch(nameof(Boss.OnDisable), new Type[0])]
        private static void Disable(Boss __instance)
        {
            var entry = FindHurler(__instance.damageable);
            if (entry != null) EndHurler(entry);
        }

        [HarmonyPrefix, HarmonyPatch(nameof(Boss.OnPush), new[] { typeof(Vector2) })]
        private static bool Push(Boss __instance, Vector2 __0)
        {
            var entry = FindHurler(__instance.damageable);
            if (entry?.HostAi == null) return true;
            if (entry.Action != Pose.Death && !DamageableIsDead(__instance.damageable) && DamageableHp(__instance.damageable) > 0)
            {
                __instance._mover.Pause(__instance._personalStunRecoveryTime);
                __instance._rigidbody.linearVelocity = new Vector2(__0.x * 0.2f, __0.y * 0.35f);
            }
            return false;
        }

        // The native damage callback drops equipment and the death callback spawns a stealer.
        [HarmonyPrefix, HarmonyPatch(nameof(Boss.HandleOnReceiveDamage),
            new[] { typeof(int), typeof(GameObject), typeof(DamageSource) })]
        private static bool NativeDamage(Boss __instance) => FindHurler(__instance.damageable)?.HostAi == null;

        [HarmonyPrefix, HarmonyPatch(nameof(Boss.HandleOnDeath), new[] { typeof(GameObject) })]
        private static bool NativeDeath(Boss __instance) => FindHurler(__instance.damageable)?.HostAi == null;
    }

    [HarmonyPatch(typeof(Damageable))]
    private static class DamageHooks
    {
        [HarmonyPostfix, HarmonyPatch(nameof(Damageable.HitFlash), new Type[0])]
        private static void Flash(Damageable __instance)
        {
            var entry = FindHurler(__instance);
            if (entry == null || entry.Action == Pose.Death || DamageableInvulnerable(__instance)) return;
            entry.Flash = FlashSeconds;
            if (entry.Authority && entry.Action != Pose.Grab)
                Queue(entry, Event.ActionState, pose: Pose.Hit);
        }

#if ANDROID
        [HarmonyPrefix, HarmonyPatch(nameof(Damageable.ReceiveDamage),
            new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) })]
        private static void ScaleImpulse(Damageable __instance, ref Vector2 __3)
        {
            // The Android player keeps Rigidbody2D's mass getter but strips its setter.
            var entry = FindHurler(__instance);
            if (entry?.HostAi != null) __3 *= CarrierImpulseScale(entry.OrigMass);
        }
#endif

        [HarmonyPostfix, HarmonyPatch(nameof(Damageable.ReceiveDamage),
            new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) })]
        private static void Died(Damageable __instance)
        {
            if (HurlersByDamage.Count != 0 && DamageableIsDead(__instance))
            {
                var entry = FindHurler(__instance);
                if (entry?.HostAi != null) BeginDeath(entry);
            }

            var victim = FindVictim(__instance);
            if (victim != null && !IsAlive(victim.Troll))
            {
                if (victim.Released) EndVictim(victim, null);
                else AbortGrab(victim);
            }
        }

        [HarmonyPrefix, HarmonyPatch(nameof(Damageable.OnDisable), new Type[0])]
        private static void Disable(Damageable __instance)
        {
            // Guest Boss.enabled is false, so it has no OnDisable at the end of its pool life.
            var entry = FindHurler(__instance);
            if (entry != null) EndHurler(entry);
            var victim = FindVictim(__instance);
            if (victim != null) DisableVictim(victim);
        }
    }

    [HarmonyPatch(typeof(Troll))]
    private static class TrollHooks
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(Troll.OnTriggerEnter2D), new[] { typeof(Collider2D) })]
        private static bool Enter(Troll __instance) => FindVictim(__instance.damageable) == null;

        [HarmonyPrefix, HarmonyPatch(nameof(Troll.OnTriggerStay2D), new[] { typeof(Collider2D) })]
        private static bool Stay(Troll __instance) => FindVictim(__instance.damageable) == null;

        [HarmonyPrefix, HarmonyPatch(nameof(Troll.OnPush), new[] { typeof(Vector2) })]
        private static bool Push(Troll __instance) => FindVictim(__instance.damageable)?.OwnsPhysics != true;

        [HarmonyPrefix, HarmonyPatch(nameof(Troll.OnDisable), new Type[0])]
        private static void Disable(Troll __instance)
        {
            var victim = FindVictim(__instance.damageable);
            if (victim != null) DisableVictim(victim);
        }
    }

    private static Hurler FindHurler(Damageable damageable) =>
        HurlersByDamage.Count != 0 && damageable != null
            && HurlersByDamage.TryGetValue(damageable.GetInstanceID(), out var entry) ? entry : null;

    private static VictimFlight FindVictim(Damageable damageable) =>
        VictimsByDamage.Count != 0 && damageable != null
            && VictimsByDamage.TryGetValue(damageable.GetInstanceID(), out var entry) ? entry : null;

    private static Hurler BeginHurler(Boss boss, bool authority, sbyte facing)
    {
        if (!boss.gameObject.activeInHierarchy || boss.damageable == null || !EnsureAtlases()) return null;
        var damageable = boss.damageable;
        var tracked = FindHurler(damageable);
        if (tracked != null) return tracked;
        var entry = new Hurler { Boss = boss, DamageId = damageable.GetInstanceID(), Authority = authority, Facing = facing };
        HurlersByDamage.Add(entry.DamageId, entry);
        Active.Add(entry);
        try
        {
            if (authority)
            {
                var nativeAi = boss._fsm;
                if (nativeAi == null || boss._mover == null || boss._physicalCollider == null
                    || boss._rigidbody == null || boss._rearingTrigger == null)
                    throw new InvalidOperationException("Boss carrier is not initialized.");
                entry.OrigDestroyOnDeath = damageable.destroyOnDeath;
                entry.OrigWalkSpeed = boss.walkSpeed;
                entry.OrigRetreatSpeed = boss.retreatSpeed;
                entry.OrigHitDamage = boss.hitDamage;
                entry.OrigWallHitDamage = boss.wallHitDamage;
                entry.OrigHitBox = boss.hitBox;
                entry.OrigMass = boss._rigidbody.mass;
                entry.OrigRearingDisabled = boss._rearingTrigger.Disabled;
                entry.HasOrigRearing = true;
                entry.OrigPhysicalLayer = boss._physicalCollider.gameObject.layer;
                entry.OrigRetreatAtDawn = boss.retreatAtDawn;
                entry.OrigDespawnOnLoad = boss.despawnOnLoad;
                entry.OrigAttacking = boss.isAttacking;
                entry.OrigPause = boss._mover._pauseTimeout;
                entry.OrigSpeed = boss._mover.Speed;
                entry.OrigGoalMode = boss._mover.goalMode;
                entry.OrigGoalX = boss._mover.GetGoal().x;
                entry.OrigGoalSpeed = boss._mover.goalSpeed;
                entry.OrigFacing = boss.transform.localScale.x;

                var idle = new StateMachine(0, boss);
#if IL2CPP
                idle.AddState(0, nextState: new Il2CppSystem.Nullable<int>());
#else
                idle.AddState(0);
#endif
                entry.HostAi = nativeAi;
                boss._fsm = idle;
                ResetFreeze(boss);
                damageable.destroyOnDeath = false;
                boss.retreatAtDawn = true;
                boss.despawnOnLoad = true;
#if !ANDROID
                boss._rigidbody.mass = CarrierMass(entry.OrigMass);
#endif
                boss.walkSpeed = entry.OrigWalkSpeed > 0f ? entry.OrigWalkSpeed : DefaultWalkSpeed;
                boss.retreatSpeed = entry.OrigRetreatSpeed > 0f ? entry.OrigRetreatSpeed : boss.walkSpeed * 1.5f;
                boss.hitDamage = UnitMeleeDamage;
                boss.wallHitDamage = WallDamageNominal;
                boss._rearingTrigger.Disabled = false;
                int layer = LayerMask.NameToLayer("CollideWithObstacles");
                if (layer >= 0) boss._physicalCollider.gameObject.layer = layer;
                var damageCollider = boss.GetComponent<Collider2D>();
                if (damageCollider != null) damageCollider.enabled = true;
                boss._physicalCollider.enabled = true;
                var rearingCollider = boss._rearingTrigger.GetComponent<Collider2D>();
                if (rearingCollider != null) rearingCollider.enabled = true;
                boss._mover.Stop();
            }

            HideRenderers(boss.gameObject, entry.OwnsHide);
            entry.Renderer = CreateRenderer(OverlayName, boss.transform, boss._spriteRenderer);
            entry.NormalMaterial = entry.Renderer.sharedMaterial;
            entry.FlashColor = damageable.flashColor;
            if (entry.FlashColor.a <= 0.001f) entry.FlashColor = new Color(0.51f, 0f, 0f, 1f);
            entry.HasOverlayProperty = entry.NormalMaterial != null && entry.NormalMaterial.HasProperty("_Overlay");
            DrawHurler(entry);
            return entry;
        }
        catch (Exception e)
        {
            EndHurler(entry);
            Log("begin", e);
            return null;
        }
    }

    private static void EndHurler(Hurler entry)
    {
        HurlersByDamage.Remove(entry.DamageId);
        Active.Remove(entry);
        Sends.RemoveAll(p => p.Owner == entry);
        if (entry.Held != null) AbortGrab(entry.Held, send: false);
        var boss = entry.Boss;
        if (boss != null)
        {
            if (entry.DeathBodyFrozen && boss._rigidbody != null)
            {
                boss._rigidbody.bodyType = entry.OrigBodyType;
                boss._rigidbody.linearVelocity = Vector2.zero;
                entry.DeathBodyFrozen = false;
            }
            foreach (var collider in entry.DisabledColliders)
                if (collider != null) collider.enabled = true;
            entry.DisabledColliders.Clear();
            entry.DeathCollidersDisabled = false;
            if (entry.HasOrigRearing && boss._rearingTrigger != null)
            {
                boss._rearingTrigger.Disabled = entry.OrigRearingDisabled;
                entry.HasOrigRearing = false;
            }
            if (entry.HostAi != null)
            {
                boss._fsm = entry.HostAi;
                if (!boss.gameObject.activeInHierarchy || entry.Action == Pose.Death) ResetFreeze(boss);
                boss.walkSpeed = entry.OrigWalkSpeed;
                boss.retreatSpeed = entry.OrigRetreatSpeed;
                boss.hitDamage = entry.OrigHitDamage;
                boss.wallHitDamage = entry.OrigWallHitDamage;
                boss.hitBox = entry.OrigHitBox;
                boss.retreatAtDawn = entry.OrigRetreatAtDawn;
                boss.despawnOnLoad = entry.OrigDespawnOnLoad;
                boss.isAttacking = entry.OrigAttacking;
                if (boss.damageable != null)
                {
                    boss.damageable.destroyOnDeath = entry.OrigDestroyOnDeath;
                }
#if !ANDROID
                if (boss._rigidbody != null) boss._rigidbody.mass = entry.OrigMass;
#endif
                if (boss._physicalCollider != null) boss._physicalCollider.gameObject.layer = entry.OrigPhysicalLayer;
                if (boss._mover != null)
                {
                    boss._mover.UnPause();
                    if (entry.OrigPause is > 0f and < IndefinitePause) boss._mover._pauseTimeout = entry.OrigPause;
                    boss._mover.SetSpeed(entry.OrigSpeed);
                    if (entry.OrigGoalMode == Mover.GoalMode.Position)
                        boss._mover.SetGoalNoHaglet(entry.OrigGoalX, entry.OrigGoalSpeed);
                    else if (entry.OrigGoalMode == Mover.GoalMode.Object && boss._mover._goalObject != null)
                        boss._mover.SetGoal(boss._mover._goalObject, entry.OrigGoalSpeed, boss._mover._goalOffset, boss._mover._goalOffsetMode);
                }
                var scale = boss.transform.localScale;
                scale.x = entry.OrigFacing;
                boss.transform.localScale = scale;
            }
        }
        entry.Flash = 0f;
        entry.OverlayDirty = false;
#if ANDROID
        if (entry.FlashMaterial != null)
        {
            UnityEngine.Object.Destroy(entry.FlashMaterial);
            entry.FlashMaterial = null;
        }
#endif
        DestroyRenderer(entry.Renderer);
        RestoreRenderers(entry.OwnsHide);
    }

    private static void ResetFreeze(Boss boss)
    {
        // Native Freeze can exit on death or be stopped by deactivation before thawing.
        if (boss._debuffMultiplier >= 0.99f) return;
        boss._debuffMultiplier = 1f;
        if (boss._animator != null) boss._animator.speed = 1f;
        if (boss.damageable != null) boss.damageable.EnableDamagedBy(DamageSource.Fire);
    }

    internal static void ClearAll()
    {
        Sends.Clear();
        Receives.Clear();
        if (Blueprints.Count != 0 && Managers.Inst?.kingdom?.AllPortals is { } portals)
        {
            foreach (var portal in portals)
            {
                if (portal == null || portal._spawnQueue == null) continue;
                var queue = portal._spawnQueue;
                for (int i = queue.Count - 1; i >= 0; i--)
                    if (IsMarked(queue[i])) queue.RemoveAt(i);
            }
        }
        Blueprints.Clear();
        for (int i = Active.Count - 1; i >= 0; i--) EndHurler(Active[i]);
        for (int i = Victims.Count - 1; i >= 0; i--)
        {
            var victim = Victims[i];
            EndVictim(victim, new Vector2(victim.Path.LandX, victim.Path.LandY));
        }
    }

    internal static void Tick()
    {
        if (Active.Count == 0 && Victims.Count == 0 && Receives.Count == 0) return;
        float delta = Time.deltaTime;
        bool authority = Il2CppFastRead.HasWorldAuth();
        for (int i = Victims.Count - 1; i >= 0; i--)
        {
            var victim = Victims[i];
            if (victim.Owner.Authority != authority || !IsAlive(victim.Troll))
            {
                if (victim.Released) EndVictim(victim, new Vector2(victim.Path.LandX, victim.Path.LandY));
                else AbortGrab(victim);
            }
            else if (victim.Released) TickFlight(victim, delta);
        }
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            var entry = Active[i];
            if (entry.Boss == null || !entry.Boss.gameObject.activeInHierarchy || entry.Authority != authority)
            {
                EndHurler(entry);
                continue;
            }

            entry.Elapsed += delta;
            entry.Flash = Mathf.Max(0f, entry.Flash - delta);
            if (authority) TickAuthority(entry, delta);
            else if (ShouldTriggerMeleeImpact(entry.Action, entry.ImpactDone, entry.Elapsed))
            {
                entry.ImpactDone = true;
                ShakeMeleeImpact(entry.Boss);
            }
            if (entry.Renderer != null && entry.Boss.gameObject.activeInHierarchy) DrawHurler(entry);
        }
        double now = AndroidUnityCompat.UnscaledSeconds();
        if (authority) FlushSends(now);
        else FlushReceives(now);
    }

    private static void TickAuthority(Hurler entry, float delta)
    {
        var boss = entry.Boss;
        if (DamageableIsDead(boss.damageable) || DamageableHp(boss.damageable) <= 0) BeginDeath(entry);
        if (entry.Action == Pose.Death)
        {
            if (entry.Elapsed >= DeathSeconds)
            {
                entry.Renderer.enabled = false;
                Pool.Despawn(boss.gameObject, syncDespawn: true);
            }
            return;
        }

        entry.Cooldown -= delta;
        entry.MeleeWait -= delta;
        entry.WaveRefreshWait -= delta;
        var kingdom = Managers.Inst?.kingdom;
        if (kingdom == null) return;
        bool paused = boss._mover._pauseTimeout > 0f;
        bool immobilized = PetrifiableIsPetrified(boss._petrifiable) || boss._debuffMultiplier < 0.99f || paused;
        bool retreating = EnemyShouldRetreat(boss);
        bool canAct = !immobilized && !retreating;
        if (entry.Held != null)
        {
            var held = entry.Held;
            var windup = ResolveWindup(entry.Elapsed, canAct, CanKeepHolding(held));
            if (windup == Windup.Hold)
            {
                DrawHeld(held, entry.Elapsed);
                return;
            }
            if (windup == Windup.Abort || !ReleaseGrab(entry, kingdom)) AbortGrab(held);
        }

        if (immobilized)
        {
            entry.WaveRefreshWait = 0f;
            if (entry.Action != Pose.Idle)
            {
                if (paused) boss._mover.Stop(); // Preserve the impulse while the native stun runs.
                else boss._mover.ForceStop();
            }
            SetPose(entry, Pose.Idle, entry.Facing);
            return;
        }
        if (retreating)
        {
            Retreat(entry, kingdom, delta);
            return;
        }

        if (entry.Action == Pose.Grab && entry.Elapsed < WindupSeconds + 3f * GrabFrameSeconds) return;
        if (entry.Action == Pose.Melee)
        {
            if (ShouldTriggerMeleeImpact(entry.Action, entry.ImpactDone, entry.Elapsed))
            {
                entry.ImpactDone = true;
                ShakeMeleeImpact(boss);
                var wall = FindMeleeTarget(entry, entry.Facing, structure: true);
                // Keep the wall boundary for this impact even if the punch destroys it.
                float wallLimit = wall != null ? wall.transform.position.x * entry.Facing : float.PositiveInfinity;
                if (wall != null)
                {
                    entry.HasEngaged = true;
                    wall.ReceiveDamage(UnityEngine.Random.Range(WallDamageMin, WallDamageMax + 1), boss.gameObject, DamageSource.Ogre, Vector2.zero);
                }
                HitMeleeUnits(entry, wallLimit);
            }
            if (entry.Elapsed < 10f * MeleeFrameSeconds) return;
        }

        float x = boss.transform.position.x;
        if (entry.WaveRefreshWait <= 0f)
        {
            entry.WaveMultiplier = boss.GetWaveSpeedMultiplier(x, EnemyWaveType(boss), out entry.WaveTargetX,
                boss._waveTargetOffset);
            entry.WaveRefreshWait = WaveRefreshSeconds;
        }
        sbyte facing = entry.WaveTargetX == x ? entry.Facing : FacingSign(entry.WaveTargetX - x);
        Face(boss.transform, facing);

        if (CanThrow(entry.ThrowsUsed, entry.Cooldown, canAct) && TryGrab(entry, kingdom, facing)) return;
        bool wallAhead = FindMeleeTarget(entry, facing, structure: true) != null;
        bool unitAhead = !wallAhead && FindMeleeTarget(entry, facing, structure: false) != null;
        if (entry.MeleeWait <= 0f && (wallAhead || unitAhead))
        {
            boss._mover.ForceStop();
            entry.MeleeWait = MeleeCooldown;
            SetPose(entry, Pose.Melee, facing, restart: true);
            return;
        }
        if (!wallAhead)
            boss._mover.SetSpeed(ApproachSpeed(boss.walkSpeed, entry.WaveMultiplier, entry.HasEngaged));
        else if (entry.Action != Pose.Idle) boss._mover.ForceStop();
        SetPose(entry, wallAhead ? Pose.Idle : Pose.Walk, facing);
    }

    private static void Retreat(Hurler entry, Kingdom kingdom, float delta)
    {
        var boss = entry.Boss;
        if (!entry.Retreating)
        {
            entry.Retreating = true;
            boss.isAttacking = false;
            int layer = LayerMask.NameToLayer("CollideWithGround");
            if (layer >= 0) boss._physicalCollider.gameObject.layer = layer;
        }
        entry.RetreatElapsed += delta;
        var portal = kingdom.ClosestSpawnerOnSameSideOfCampfire(boss.transform);
        float x = boss.transform.position.x;
        if (portal != null && Mathf.Abs(portal.transform.position.x - x) <= 0.15f
            || portal == null && entry.RetreatElapsed >= 8f)
        {
            portal?.OpenWithDelayedClose();
            Pool.Despawn(boss.gameObject, syncDespawn: true);
            return;
        }
        var facing = FacingSign(portal != null ? portal.transform.position.x - x : x - kingdom.campfirePosition);
        Face(boss.transform, facing);
        boss._mover.SetSpeed(boss.retreatSpeed);
        SetPose(entry, Pose.Walk, facing);
    }

    private static void FreezeDeathState(Hurler entry)
    {
        var boss = entry.Boss;
        if (boss == null) return;
        if (boss._rigidbody != null && !entry.DeathBodyFrozen)
        {
            entry.OrigBodyType = boss._rigidbody.bodyType;
            entry.DeathBodyFrozen = true;
            boss._rigidbody.bodyType = RigidbodyType2D.Kinematic;
            boss._rigidbody.linearVelocity = Vector2.zero;
        }
        if (!entry.DeathCollidersDisabled)
        {
            entry.DeathCollidersDisabled = true;
            foreach (var collider in boss.GetComponentsInChildren<Collider2D>(true))
            {
                if (collider == null || !collider.enabled) continue;
                entry.DisabledColliders.Add(collider);
                collider.enabled = false;
            }
            if (boss._rearingTrigger != null)
            {
                if (!entry.HasOrigRearing)
                {
                    entry.OrigRearingDisabled = boss._rearingTrigger.Disabled;
                    entry.HasOrigRearing = true;
                }
                boss._rearingTrigger.Disabled = true;
            }
        }
    }

    private static void BeginDeath(Hurler entry)
    {
        if (entry.Action == Pose.Death) return;
        entry.Flash = 0f;
        if (entry.Held != null) AbortGrab(entry.Held);
        var boss = entry.Boss;
        boss.isAttacking = false;
        boss._mover.ForceStop();
        boss._mover.Pause(float.MaxValue);
        SetPose(entry, Pose.Death, entry.Facing);
        var managers = Managers.Inst;
        if (managers == null) return;

        managers.stats.Increment(Stat.KilledEnemies);
        var gameLayer = managers.world?.gameLayer;
        if (gameLayer == null) return;
        for (int i = -1; i <= 1; i += 2)
        {
            var coin = CurrencyType.Coins.SpawnCurrency(boss.transform.position, Quaternion.identity, gameLayer);
            if (coin != null)
                coin.Drop(boss.gameObject, new Vector2(i * 1.6f, 3.2f), new Vector2(0f, 0.4f),
                    PickUpPolicy.Nobody, switchToAnyPlayer: true);
        }
    }

    private static int Query(Vector2 min, Vector2 max, ContactFilter2D filter)
    {
#if IL2CPP
        _query ??= new ColliderBuffer(128L);
#else
        _query ??= new Collider2D[128];
#endif
        return Physics2D.OverlapArea(min, max, filter, _query);
    }

    private static int QueryMeleeTargets(Vector3 origin, sbyte facing, bool structure)
    {
        float back = origin.x - 0.25f * facing;
        float front = origin.x + 1.55f * facing;
        return Query(new Vector2(Mathf.Min(back, front), origin.y - 0.1f),
            new Vector2(Mathf.Max(back, front), origin.y + 1.75f), structure ? _wallFilter : _unitFilter);
    }

    private static Damageable MeleeCandidate(Collider2D collider, float originX, sbyte facing, bool structure)
    {
        if (collider == null) return null;
        var candidate = collider.GetComponentInParent<Damageable>();
        if (candidate == null || DamageableIsDead(candidate)
            || (candidate.surface == DamageSurface.Structure) != structure
            || !IsMeleeAhead(originX, candidate.transform.position.x, facing)
            || !candidate.IsDamagedBy(DamageSource.Ogre))
            return null;
        return candidate;
    }

    private static Damageable FindMeleeTarget(Hurler entry, sbyte facing, bool structure)
    {
        Vector3 origin = entry.Boss.transform.position;
        int count = QueryMeleeTargets(origin, facing, structure);
        Damageable best = null;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            var collider = _query[i];
            var candidate = MeleeCandidate(collider, origin.x, facing, structure);
            if (candidate == null) continue;
            var bounds = collider.bounds;
            float x = Mathf.Clamp(origin.x, bounds.min.x, bounds.max.x);
            float next = Mathf.Abs(x - origin.x);
            if (next >= distance) continue;
            best = candidate;
            distance = next;
        }
        return best;
    }

    private static void HitMeleeUnits(Hurler entry, float wallLimit)
    {
        var boss = entry.Boss;
        Vector3 origin = boss.transform.position;
        int count = QueryMeleeTargets(origin, entry.Facing, structure: false);
        HitUnits.Clear();
        for (int i = 0; i < count; i++)
        {
            var unit = MeleeCandidate(_query[i], origin.x, entry.Facing, structure: false);
            if (unit == null || !IsMeleeUnitInRange(origin.x, unit.transform.position.x, entry.Facing, wallLimit)
                || !HitUnits.Add(unit.GetInstanceID()))
                continue;
            unit.ReceiveDamage(UnitMeleeDamage, boss.gameObject, DamageSource.Ogre, new Vector2(entry.Facing * 6f, 2.2f));
        }
    }

    private static Wall GetStandingWall(Kingdom kingdom, Side side)
    {
        return StandingWall(kingdom.outerWall?[side]) ?? StandingWall(kingdom.intactWall?[side]);
    }

    private static Wall StandingWall(GameObject wallObject)
    {
        if (wallObject == null || !wallObject.activeInHierarchy) return null;
        var wall = wallObject.GetComponent<Wall>();
        return wall != null && wall._workableBuilding != null && !BuildingUnderConstruction(wall._workableBuilding)
            && wall._damageable != null && !DamageableIsDead(wall._damageable) && DamageableHp(wall._damageable) > 0 ? wall : null;
    }

    private static bool TryThrowSite(Hurler entry, Kingdom kingdom, sbyte facing, out float wallX, out float landX)
    {
        wallX = landX = 0f;
        float bossX = entry.Boss.transform.position.x;
        var side = facing > 0 ? Side.Left : Side.Right;
        var wall = GetStandingWall(kingdom, side);
        if (wall == null) return false;
        wallX = wall.transform.position.x;
        return IsOutsideWall(bossX, wallX, facing)
            && TryLanding(wallX, kingdom.campfirePosition, facing,
                MonarchX(kingdom.playerOne), MonarchX(kingdom.playerTwo), out landX);
    }

    private static float MonarchX(Player player) =>
        player != null && player.gameObject.activeInHierarchy ? player.transform.position.x : float.PositiveInfinity;

    private static Haglet Behaviour(Troll troll) =>
#if IL2CPP
        troll._behaviour?.Cast<Haglet>();
#else
        troll._behaviour as Haglet;
#endif

    private static bool IsThrowableTrollType(EnemyType type) =>
        type == EnemyType.TrollWeak || type == EnemyType.TrollMedium || type == EnemyType.ToughTroll;

    private static Troll ChooseVictim(Hurler entry, Transform gameLayer)
    {
        Vector3 center = entry.Boss.transform.position;
        var range = new Vector2(CaptureRange, CaptureRange);
        int count = Query((Vector2)center - range, (Vector2)center + range, _victimFilter);
        Troll best = null;
        bool bestMasked = true;
        float bestDistance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            var collider = _query[i];
            if (collider == null) continue;
            var troll = collider.GetComponentInParent<Troll>();
            if (!IsAlive(troll)) continue;
            var behaviour = Behaviour(troll);
            if (troll.transform.parent != gameLayer || EnemyShouldRetreat(troll) || EnemyIsDespawning(troll)
                || !IsThrowableTrollType(troll._type) || troll.loot != null || troll._hasPuzzleLoot
                || troll.GetComponent<FriendlyTroll>() != null || TrollPlayerId(troll) != -1 || troll.GetCurrentController() != null
                || PetrifiableIsPetrified(troll._petrifiable) || TrollFrozen(troll, behaviour) || FindVictim(troll.damageable) != null
                || troll._mover == null || troll._mover._pauseTimeout >= IndefinitePause
                || troll._rigidbody == null || troll._rigidbody.bodyType != RigidbodyType2D.Dynamic
                || Mathf.Abs(troll._rigidbody.linearVelocity.y) > 0.25f)
                continue;
            Vector3 pos = troll.transform.position;
            if (pos.y - center.y > 0.2f) continue;
#if KTC_GAME_248 || KTC_GAME_250 || MONO
            if (troll._hasPageLoot) continue;
#endif
            if (behaviour == null || Il2CppFastRead.HagletLatestGoto(behaviour) == 32 || !BehaviourStarted(behaviour)) continue;
            float distance = (pos - center).sqrMagnitude;
            bool masked = AndroidUnityCompat.WouldRender(troll._mask) && troll._mask.gameObject.activeInHierarchy;
            if (!PreferVictim(masked, distance, bestMasked, bestDistance)) continue;
            best = troll;
            bestMasked = masked;
            bestDistance = distance;
        }
        return best;
    }

    private static bool TryGrab(Hurler entry, Kingdom kingdom, sbyte facing)
    {
        if (!TryThrowSite(entry, kingdom, facing, out float wallX, out float landX)) return false;
        var gameLayer = Managers.Inst?.world?.gameLayer;
        if (gameLayer == null) return false;
        var troll = ChooseVictim(entry, gameLayer);
        if (troll == null) return false;
        Vector3 start = PalmPosition(entry, ReleaseFrame, 3, facing);
        var path = new ThrowPath(start.x, start.y, landX, entry.Boss.transform.position.y,
            WindupSeconds, FlightSeconds, SquashSeconds);
        var victim = BeginVictim(entry, troll, gameLayer, path, facing);
        if (victim == null) return false;
        entry.HasEngaged = true;
        victim.WallX = wallX;
        entry.Boss._mover.ForceStop();
        SetPose(entry, Pose.Grab, facing);
        DrawHeld(victim, 0f);
        Queue(entry, Event.ThrowStart, victim, path);
        return true;
    }

    private static VictimFlight BeginVictim(Hurler entry, Troll troll, Transform gameLayer, ThrowPath path, sbyte facing)
    {
        if (!IsAlive(troll) || troll.transform.parent != gameLayer || FindVictim(troll.damageable) != null) return null;
        var victim = new VictimFlight
        {
            Owner = entry, Troll = troll, DamageId = troll.damageable.GetInstanceID(), NetId = NetId(troll),
            Path = path, Facing = facing, OriginalPosition = troll.transform.position, GroundParent = gameLayer,
            AwaitReleaseUntil = entry.Authority ? 0d : AndroidUnityCompat.UnscaledSeconds() + ReceiveTtl
        };
        entry.Held = victim;
        Victims.Add(victim);
        VictimsByDamage.Add(victim.DamageId, victim);
        try
        {
            if (entry.Authority)
            {
                if (troll._mover == null || troll._rigidbody == null) throw new InvalidOperationException("Troll carrier is not initialized.");
                victim.BodyType = troll._rigidbody.bodyType;
                victim.OriginalPause = troll._mover._pauseTimeout;
                victim.OriginalSpeed = troll._mover.Speed;
                victim.Behaviour = Behaviour(troll);
                victim.OwnsPhysics = true;
                if (victim.Behaviour != null && victim.Behaviour.state == Haglet.State.Started)
                {
                    victim.Behaviour.Pause();
                    victim.PausedBehaviour = true;
                }
                troll._mover.Stop();
                troll._mover.Pause(float.MaxValue);
                troll._rigidbody.bodyType = RigidbodyType2D.Kinematic;
                troll._rigidbody.linearVelocity = Vector2.zero;
                foreach (var collider in troll.GetComponentsInChildren<Collider2D>(true))
                {
                    if (collider == null || collider.isTrigger) continue;
                    victim.Colliders.Add((collider, collider.enabled));
                    collider.enabled = false;
                }
            }

            HideRenderers(troll.gameObject, victim.OwnsHide);
            victim.Renderer = CreateRenderer(VictimName, gameLayer, troll._spriteRenderer);
            victim.Renderer.flipX = facing < 0;
            return victim;
        }
        catch (Exception e)
        {
            EndVictim(victim, null);
            Log("capture", e);
            return null;
        }
    }

    private static bool ReleaseGrab(Hurler entry, Kingdom kingdom)
    {
        var victim = entry.Held;
        if (!TryThrowSite(entry, kingdom, victim.Facing, out float wallX, out float landX) || wallX != victim.WallX) return false;
        Vector3 start = PalmPosition(entry, ReleaseFrame, 3, victim.Facing);
        victim.Path = victim.Path with { StartX = start.x, StartY = start.y, LandX = landX, Windup = 0f };
        // The real Troll waits on the ground until landing. Take its remaining
        // hurtboxes out of combat while the airborne proxy represents it.
        foreach (var collider in victim.Troll.GetComponentsInChildren<Collider2D>(true))
        {
            if (collider == null || !collider.isTrigger) continue;
            victim.Colliders.Add((collider, collider.enabled));
            collider.enabled = false;
        }
        entry.ThrowsUsed++;
        entry.Cooldown = UnityEngine.Random.Range(10f, 12f);
        StartFlight(victim);
        // The windup uses the live hand anchor. Publish the authoritative origin at release
        // because knockback can move the hand after the initial throw announcement.
        Queue(entry, Event.ThrowStart, victim, victim.Path);
        return true;
    }

    private static void StartFlight(VictimFlight victim, float progress = 0f)
    {
        bool wasReleased = victim.Released;
        var owner = victim.Owner;
        victim.Released = true;
        if (ShouldPlayThrowSound(wasReleased, progress) && owner.Boss != null)
            PlaySound(owner.Boss.throwSound, owner.Boss.transform.position);
        if (owner.Held == victim) owner.Held = null;
        victim.Elapsed = progress;
        if (owner.Action == Pose.Grab)
        {
            owner.Elapsed = WindupSeconds + progress;
            if (!owner.Authority) DrawHurler(owner);
        }
        DrawFlight(victim);
    }

    private static void AbortGrab(VictimFlight victim, bool send = true)
    {
        var owner = victim.Owner;
        var position = (Vector2)victim.OriginalPosition;
        if (owner.Authority)
        {
            position.x = AbortX(position.x, victim.WallX, victim.Facing);
            owner.Cooldown = AbortCooldown;
            if (send)
                Queue(owner, Event.ThrowAbort, victim, victim.Path with { LandX = position.x, LandY = position.y });
        }
        EndVictim(victim, position);
        if (send && owner.Action == Pose.Grab) SetPose(owner, Pose.Idle, owner.Facing);
    }

    private static void DisableVictim(VictimFlight victim)
    {
        if (!victim.Released && victim.Owner.Authority)
        {
            victim.Owner.Cooldown = AbortCooldown;
            var original = victim.OriginalPosition;
            Queue(victim.Owner, Event.ThrowAbort, victim, victim.Path with { LandX = original.x, LandY = original.y });
            SetPose(victim.Owner, Pose.Idle, victim.Owner.Facing);
        }
        EndVictim(victim, null);
    }

    private static void EndVictim(VictimFlight victim, Vector2? position)
    {
        var owner = victim.Owner;
        if (owner.Held == victim) owner.Held = null;
        VictimsByDamage.Remove(victim.DamageId);
        Victims.Remove(victim);
        var troll = victim.Troll;
        var body = troll != null ? troll._rigidbody : null;
        if (victim.OwnsPhysics && troll != null)
        {
            bool alive = IsAlive(troll);
            if (position.HasValue && alive && (!victim.Released || victim.Elapsed < victim.Path.Flight))
                PlaceVictim(victim, position.Value);
            if (body != null)
            {
                body.bodyType = victim.BodyType;
                body.linearVelocity = Vector2.zero;
            }
            foreach (var item in victim.Colliders)
                if (item.Collider != null) item.Collider.enabled = item.Enabled;
            if (troll._mover != null)
            {
                if (!PetrifiableIsPetrified(troll._petrifiable))
                {
                    troll._mover.UnPause();
                    if (victim.OriginalPause is > 0f and < IndefinitePause)
                        troll._mover._pauseTimeout = victim.OriginalPause;
                }
                if (alive) troll._mover.SetSpeed(victim.OriginalSpeed);
            }
            if (victim.PausedBehaviour && troll.gameObject.activeInHierarchy
                && victim.Behaviour.state == Haglet.State.Paused)
                victim.Behaviour.Resume();
        }
        DestroyRenderer(victim.Renderer);
        RestoreRenderers(victim.OwnsHide);
    }

    private static void PlaceVictim(VictimFlight victim, Vector2 point)
    {
        var troll = victim.Troll;
        if (!victim.OwnsPhysics || !IsAlive(troll)) return;
        troll.transform.position = new Vector3(point.x, point.y, victim.OriginalPosition.z);
        if (troll._rigidbody != null) troll._rigidbody.position = point;
        if (victim.Released)
        {
            Face(troll.transform, victim.Facing);
            troll._collidingDamageable = null;
        }
        // Reset the guest's native interpolation while the squash frame still covers the body.
        if (Il2CppFastRead.IsOnline() && Il2CppFastRead.HasClientCaughtUp())
            troll.GetComponent<PositionSync>()?.SendFullPos(true);
    }

    private static void TickFlight(VictimFlight victim, float delta)
    {
        float previous = victim.Elapsed;
        victim.Elapsed += delta;
        var path = victim.Path;
        var landing = new Vector2(path.LandX, path.LandY);
        if (previous < path.Flight && victim.Elapsed >= path.Flight) PlaceVictim(victim, landing);
        if (victim.Elapsed >= path.Flight + path.Squash) EndVictim(victim, landing);
        else DrawFlight(victim);
    }

    private static bool CanKeepHolding(VictimFlight victim)
    {
        var troll = victim.Troll;
        return IsAlive(troll) && troll.transform.parent == victim.GroundParent && !EnemyIsDespawning(troll)
            && !EnemyShouldRetreat(troll) && !PetrifiableIsPetrified(troll._petrifiable) && !TrollFrozen(troll, victim.Behaviour)
            && troll._rigidbody.bodyType == RigidbodyType2D.Kinematic;
    }

#if ANDROID
    private static unsafe readonly delegate* unmanaged[Cdecl]<float> LevelLoadTime = ResolveLevelLoadTime();

    private static unsafe delegate* unmanaged[Cdecl]<float> ResolveLevelLoadTime()
    {
        try
        {
            return (delegate* unmanaged[Cdecl]<float>)Il2CppInterop.Runtime.IL2CPP
                .il2cpp_resolve_icall("UnityEngine.Time::get_timeSinceLevelLoad()");
        }
        catch { return null; }
    }

    private static unsafe float TimeSinceLevelLoadNow() =>
        LevelLoadTime != null ? LevelLoadTime() : Time.timeSinceLevelLoad;
#endif

    private static bool TrollFrozen(Troll troll, Haglet behaviour = null) =>
#if ANDROID
        troll._lastFrozenTime + troll._personalFreezeRecoveryTime > TimeSinceLevelLoadNow()
            || ((behaviour ?? Behaviour(troll)) is { } active && Il2CppFastRead.HagletLatestGoto(active) == 128);
#else
        troll._animator.speed <= 0.01f;
#endif

    private static bool IsAlive(Troll troll) => troll != null && troll.gameObject.activeInHierarchy
        && troll.damageable != null && !DamageableIsDead(troll.damageable) && DamageableHp(troll.damageable) > 0;

#if IL2CPP
    private static bool DamageableIsDead(Damageable d) => Il2CppFastRead.DamageableIsDead(d);
    private static int DamageableHp(Damageable d) => d._hitPoints;
    private static bool DamageableInvulnerable(Damageable d) => d._isInvulnerable;
    private static bool EnemyShouldRetreat(Enemy e) => e._shouldRetreat_k__BackingField;
    private static bool EnemyIsDespawning(Enemy e) => e._despawnRoutine != null;
    private static WaveType EnemyWaveType(Enemy e) => e._waveType_k__BackingField;
    private static int TrollPlayerId(Troll t) => t._PlayerId_k__BackingField;
    private static bool BehaviourStarted(Haglet behaviour) => Il2CppFastRead.HagletStarted(behaviour);
    private static bool BuildingUnderConstruction(WorkableBuilding building) =>
        building._constructionBuilding != null
        && building._constructionBuilding._currentBuildPoints < building._constructionBuilding._buildPoints;
    private static bool PetrifiableIsPetrified(Petrifiable p) => p != null && p._IsPetrified_k__BackingField;
#else
    private static bool DamageableIsDead(Damageable d) => d.isDead;
    private static int DamageableHp(Damageable d) => d.hitPoints;
    private static bool DamageableInvulnerable(Damageable d) => d.invulnerable;
    private static bool EnemyShouldRetreat(Enemy e) => e.shouldRetreat;
    private static bool EnemyIsDespawning(Enemy e) => e.IsDespawning;
    private static WaveType EnemyWaveType(Enemy e) => e.waveType;
    private static int TrollPlayerId(Troll t) => t.PlayerId;
    private static bool BehaviourStarted(Haglet behaviour) => behaviour.state == Haglet.State.Started;
    private static bool BuildingUnderConstruction(WorkableBuilding building) => building.UnderConstruction;
    private static bool PetrifiableIsPetrified(Petrifiable p) => p != null && p.IsPetrified;
#endif

    private static void PlaySound(AudioEmitter sound, Vector3 position)
    {
        try
        {
            if (sound != null) sound.Play(position, forceUnsynced: true, clipIndex: -1, followTransform: null);
        }
        catch (Exception) { }
    }

    private static void ShakeMeleeImpact(Boss boss)
    {
        try
        {
            if (boss != null && CameraMarshaller.InstExists)
                CameraMarshaller.Inst?.GetClosestCamera(boss.transform)?.Shake((Vector2)boss.transform.position, MeleeCameraShake);
        }
        catch (Exception) { }
    }

    private static void SetPose(Hurler entry, Pose pose, sbyte facing, bool restart = false, bool playMeleeSound = true)
    {
        if (!restart && entry.Action == pose && entry.Facing == facing)
        {
            if (pose == Pose.Death) FreezeDeathState(entry);
            return;
        }
        if (entry.Action != pose || restart)
        {
            entry.Elapsed = 0f;
            if (pose == Pose.Melee)
            {
                entry.ImpactDone = false;
                if (playMeleeSound && entry.Boss != null)
                {
                    var sound = entry.NextLeftPunch ? entry.Boss.bashLeftSound : entry.Boss.bashRightSound;
                    if (sound == null)
                        sound = entry.NextLeftPunch ? entry.Boss.bashRightSound : entry.Boss.bashLeftSound;
                    entry.NextLeftPunch = !entry.NextLeftPunch;
                    PlaySound(sound, entry.Boss.transform.position);
                }
            }
        }
        entry.Action = pose;
        entry.Facing = facing;
        if (pose == Pose.Death) FreezeDeathState(entry);
        if (entry.Authority && pose != Pose.Grab) Queue(entry, Event.ActionState);
    }

    private static sbyte FacingSign(float x) => x < 0f ? (sbyte)-1 : (sbyte)1;

    private static void Face(Transform transform, sbyte facing)
    {
        var scale = transform.localScale;
        if (FacingSign(scale.x) == facing) return;
        scale.x = Mathf.Abs(scale.x) * facing;
        transform.localScale = scale;
    }

    private static Vector3 PalmPosition(Hurler entry, int mainFrame, int victimFrame, sbyte facing)
    {
        var (x, y) = GripOffset(mainFrame, victimFrame, facing);
        return entry.Boss.transform.position + new Vector3(x, y, 0f);
    }

    private static void DrawHeld(VictimFlight victim, float elapsed)
    {
        int frame = Math.Min(ReleaseFrame - 1, Frame(Pose.Grab, elapsed));
        int image = HeldFrame(frame);
        victim.Renderer.sprite = _victimFrames[image];
        victim.Renderer.transform.position = PalmPosition(victim.Owner, frame, image, victim.Facing);
    }

    private static void DrawFlight(VictimFlight victim)
    {
        var (x, y, frame) = FlightAt(victim.Elapsed, victim.Path);
        victim.Renderer.sprite = _victimFrames[frame];
        victim.Renderer.transform.position = new Vector3(x, y, victim.OriginalPosition.z);
    }

    private static void DrawHurler(Hurler entry)
    {
        var renderer = entry.Renderer;
        int frame = Frame(entry.Action, entry.Elapsed);
        if (entry.Held != null) frame = Math.Min(frame, ReleaseFrame - 1);
        renderer.sprite = _frames[frame];
        renderer.flipX = FacingSign(entry.Boss.transform.localScale.x) != entry.Facing;
        bool flash = entry.Action != Pose.Death && entry.Flash > 0f;
        if (entry.HasOverlayProperty)
        {
            if (flash)
            {
                if (_overlayColorId == 0) _overlayColorId = Shader.PropertyToID("_Overlay");
                Color color = entry.FlashColor;
                color.a = FlashAlpha(entry.Flash, color.a);
#if ANDROID
                entry.FlashMaterial ??= new Material(entry.NormalMaterial);
                entry.FlashMaterial.SetColor(_overlayColorId, color);
                renderer.sharedMaterial = entry.FlashMaterial;
#else
                _overlayBlock ??= new MaterialPropertyBlock();
                _overlayBlock.Clear();
#if IL2CPP
                Il2CppFastRead.PropertyBlockSetColor(_overlayBlock, _overlayColorId, color);
                Il2CppFastRead.RendererSetPropertyBlock(renderer, _overlayBlock);
#else
                _overlayBlock.SetColor(_overlayColorId, color);
                renderer.SetPropertyBlock(_overlayBlock);
#endif
#endif
                entry.OverlayDirty = true;
            }
            else if (entry.OverlayDirty)
            {
#if ANDROID
                renderer.sharedMaterial = entry.NormalMaterial;
#else
                _overlayBlock.Clear();
#if IL2CPP
                Il2CppFastRead.RendererSetPropertyBlock(renderer, _overlayBlock);
#else
                renderer.SetPropertyBlock(_overlayBlock);
#endif
#endif
                entry.OverlayDirty = false;
            }
        }
        renderer.color = Color.white;
        renderer.enabled = entry.Action != Pose.Death || entry.Elapsed < DeathSeconds;
    }

    private static void HideRenderers(GameObject owner, List<SpriteRenderer> owned)
    {
        foreach (var renderer in owner.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (!AndroidUnityCompat.WouldRender(renderer) || !renderer.gameObject.activeInHierarchy) continue;
            owned.Add(renderer);
            AndroidUnityCompat.Hide(renderer);
        }
    }

    private static void RestoreRenderers(List<SpriteRenderer> owned)
    {
        foreach (var renderer in owned)
        {
            if (renderer == null) continue;
            try { AndroidUnityCompat.Show(renderer); }
            catch (Exception e) { Log("restore renderer", e); }
        }
    }

    private static Material _cleanSharedMaterial;

    internal static Material ResolveSharedMaterial(SpriteRenderer source)
    {
        var mat = source != null ? source.sharedMaterial : null;
        if (mat == null) return null;
        var hasOverlay = mat.HasProperty("_Overlay") && mat.GetColor("_Overlay").a > 0.001f;
        var hasFlash = mat.HasProperty("_Flash") && mat.GetFloat("_Flash") > 0.001f;
        if (!hasOverlay && !hasFlash) return mat;
        if (_cleanSharedMaterial == null || _cleanSharedMaterial.shader != mat.shader)
        {
            _cleanSharedMaterial = new Material(mat) { hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (_cleanSharedMaterial.HasProperty("_Overlay")) _cleanSharedMaterial.SetColor("_Overlay", Color.clear);
            if (_cleanSharedMaterial.HasProperty("_Flash")) _cleanSharedMaterial.SetFloat("_Flash", 0f);
        }
        return _cleanSharedMaterial;
    }

    private static SpriteRenderer CreateRenderer(string name, Transform parent, SpriteRenderer source)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        var renderer = obj.AddComponent<SpriteRenderer>();
        if (source != null)
        {
            obj.layer = source.gameObject.layer;
            renderer.sortingLayerID = source.sortingLayerID;
            renderer.sortingOrder = source.sortingOrder;
            renderer.sharedMaterial = ResolveSharedMaterial(source);
        }
        return renderer;
    }

    private static void DestroyRenderer(SpriteRenderer renderer)
    {
        if (renderer == null) return;
        renderer.enabled = false;
        UnityEngine.Object.Destroy(renderer.gameObject);
    }

    private static bool EnsureAtlases()
    {
        if (_frames != null && _victimFrames != null && _frames[0] != null && _victimFrames[0] != null) return true;
        if (_atlasLoadFailed) return false;
        try
        {
            _wallFilter = new ContactFilter2D { useTriggers = true };
            _unitFilter = new ContactFilter2D { useTriggers = true };
            _victimFilter = new ContactFilter2D { useTriggers = true };
            _wallFilter.SetLayerMask(LayerMask.GetMask("Obstacles"));
            _unitFilter.SetLayerMask(LayerMask.GetMask("Player", "Citizens"));
            _victimFilter.SetLayerMask(LayerMask.GetMask("Enemies"));
            if (_frames == null || _frames[0] == null)
                _frames = LoadAtlas("KingdomEnhancedMod.GreedHurlerAtlas.png", 768, 504, 96, 72, MainFrames);
            if (_victimFrames == null || _victimFrames[0] == null)
                _victimFrames = LoadAtlas("KingdomEnhancedMod.GreedHurlerVictimAtlas.png", 192, 32, 32, 32, VictimFrames);
            return true;
        }
        catch (Exception e)
        {
            _atlasLoadFailed = true;
            Log("load atlases", e);
            return false;
        }
    }

    private static Sprite[] LoadAtlas(string resource, int width, int height, int cellWidth, int cellHeight, int length)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontUnloadUnusedAsset
        };
        var frames = new Sprite[length];
        try
        {
            using var stream = typeof(PatchWorld_GreedHurler).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidDataException(resource);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            if (!ImageConversion.LoadImage(texture, buffer.ToArray(), true) || texture.width != width || texture.height != height)
                throw new InvalidDataException(resource + " dimensions");
            float ppu = length == MainFrames ? MainPixelsPerUnit : VictimPixelsPerUnit;
            for (int i = 0; i < length; i++)
            {
                var (x, y) = length == MainFrames ? MainCell(i) : (VictimCellX(i), 0);
                frames[i] = Sprite.Create(texture, new Rect(x, y, cellWidth, cellHeight),
                    new Vector2(0.5f, 0f), ppu, 0u, SpriteMeshType.FullRect);
                if (frames[i] == null) throw new InvalidDataException(resource + " frame " + i);
                frames[i].hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            return frames;
        }
        catch
        {
            foreach (var frame in frames)
                if (frame != null) UnityEngine.Object.Destroy(frame);
            UnityEngine.Object.Destroy(texture);
            throw;
        }
    }

    private static int NetId(Enemy enemy) =>
        enemy != null && enemy.parentHeaderRef != null ? enemy.parentHeaderRef.netID : 0;

    private static GameObject Resolve(int id)
    {
        var postbox = NetworkPostbox.Instance;
        if (postbox == null || id is < 1 or > short.MaxValue) return null;
        return postbox.GetObjectFromID((short)id, CRPCType.Dynamic);
    }

    private static void Queue(Hurler owner, Event kind, VictimFlight victim = null, ThrowPath path = default, Pose? pose = null)
    {
        if (!Il2CppFastRead.IsOnline() || !Il2CppFastRead.IsClientPresent()) return;
        if (Sends.Count == QueueLimit) Sends.RemoveAt(0);
        Sends.Add((owner, victim, new Message(kind, 0, 0, owner.Facing, pose ?? owner.Action, path),
            AndroidUnityCompat.UnscaledSeconds() + SendTtl));
    }

    private static bool Send(in Message message)
    {
        Span<byte> payload = stackalloc byte[MaxWireBytes];
        int size = Encode(payload, message);
        return size > 0 && CoopRpcTransport.Enqueue(PlayerOne, CoopRpcTransport.ChannelGreedHurler, (byte)message.Kind, payload.Slice(0, size));
    }

    private static void FlushSends(double now)
    {
        Sends.RemoveAll(p => now >= p.Expires);
        if (!Il2CppFastRead.IsOnline() || !Il2CppFastRead.IsClientPresent() || !Il2CppFastRead.HasClientCaughtUp()
            || !CoopRpcTransport.TryGetBindingGeneration(PlayerOne, out int generation)) return;

        foreach (var entry in Active)
        {
            if (entry.AnnouncedGeneration == generation) continue;
            entry.NetId = NetId(entry.Boss);
            // Appear establishes the lease. Ordered queued actions can then advance it.
            var initial = entry.Action == Pose.Grab ? Pose.Idle : entry.Action;
            if (Send(new Message(Event.Appear, entry.NetId, 0, entry.Facing, initial, default)))
            {
                entry.AnnouncedGeneration = generation;
                var held = entry.Held;
                if (held != null)
                {
                    Sends.RemoveAll(p => p.Victim == held && p.Message.Kind == Event.ThrowStart);
                    var path = held.Path with { Windup = Mathf.Clamp(WindupSeconds - entry.Elapsed, 0f, WindupSeconds) };
                    Queue(entry, Event.ThrowStart, held, path);
                }
                foreach (var victim in Victims)
                {
                    if (victim.Owner != entry || !victim.Released) continue;
                    var path = victim.Path;
                    float duration = path.Flight + path.Squash;
                    if (victim.Elapsed >= duration) continue;
                    Sends.RemoveAll(p => p.Victim == victim && p.Message.Kind == Event.ThrowStart);
                    Queue(entry, Event.ThrowStart, victim,
                        path with { Windup = 0f, Progress = Mathf.Clamp(victim.Elapsed, 0f, duration) });
                    if (victim.Elapsed >= path.Flight)
                        victim.Troll.GetComponent<PositionSync>()?.SendFullPos(true);
                }
            }
        }
        Waiting.Clear();
        for (int i = 0; i < Sends.Count;)
        {
            var pending = Sends[i];
            var owner = pending.Owner;
            if (pending.Victim != null && pending.Victim.NetId <= 0) pending.Victim.NetId = NetId(pending.Victim.Troll);
            if (owner.AnnouncedGeneration != generation || Waiting.Contains(owner.DamageId)
                || !Send(pending.Message with { HurlerId = owner.NetId, VictimId = pending.Victim?.NetId ?? 0 }))
            {
                Waiting.Add(owner.DamageId);
                i++;
            }
            else Sends.RemoveAt(i);
        }
    }

    private static void ResetNetwork()
    {
        Sends.Clear();
        Receives.Clear();
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            var entry = Active[i];
            if (entry.Authority) entry.AnnouncedGeneration = 0;
            else EndHurler(entry);
        }
        for (int i = Victims.Count - 1; i >= 0; i--)
            if (!Victims[i].Owner.Authority) EndVictim(Victims[i], null);
    }

    private static void OnBindingInvalidated(int player, int generation)
    {
        if (player != PlayerOne) return;
        Receives.RemoveAll(p => p.Generation == generation);
        Sends.Clear();
    }

    private static void Receive(int player, int generation, byte kind, ReadOnlySpan<byte> bytes)
    {
        if (player != PlayerOne || !Il2CppFastRead.IsOnline() || Il2CppFastRead.HasWorldAuth()
            || !Decode(kind, bytes, out var message)) return;
        if (message.Kind == Event.ThrowAbort)
            Receives.RemoveAll(p => p.Message.Kind == Event.ThrowStart
                && p.Message.HurlerId == message.HurlerId && p.Message.VictimId == message.VictimId);
        if (Receives.Count == QueueLimit) Receives.RemoveAt(0);
        Receives.Add((generation, message, AndroidUnityCompat.UnscaledSeconds() + ReceiveTtl));
    }

    private static void FlushReceives(double now)
    {
        Waiting.Clear();
        for (int i = 0; i < Receives.Count;)
        {
            var pending = Receives[i];
            int id = pending.Message.HurlerId;
            if (now >= pending.Expires || !Waiting.Contains(id) && Apply(pending.Message)) Receives.RemoveAt(i);
            else
            {
                Waiting.Add(id);
                i++;
            }
        }

        for (int i = Victims.Count - 1; i >= 0; i--)
        {
            var victim = Victims[i];
            if (victim.Released) continue;
            // Wait for the authoritative release. A delayed abort must never play a guest throw.
            if (now >= victim.AwaitReleaseUntil) AbortGrab(victim);
            else DrawHeld(victim, victim.Owner.Elapsed);
        }
    }

    private static bool Apply(Message message)
    {
        var target = Resolve(message.HurlerId);
        if (target == null || !target.activeInHierarchy) return false;
        var boss = target.GetComponent<Boss>();
        if (boss == null) return true;
        var entry = FindHurler(boss.damageable);
        if (message.Kind == Event.Appear)
        {
            entry ??= BeginHurler(boss, authority: false, message.Facing);
            if (entry != null)
            {
                entry.NetId = message.HurlerId;
                SetPose(entry, message.Pose, message.Facing, restart: true, playMeleeSound: false);
            }
            return true;
        }
        if (entry == null) return false;

        if (message.Kind == Event.ActionState)
        {
            if (message.Pose == Pose.Hit)
            {
                entry.Flash = FlashSeconds;
                return true;
            }
            if (entry.Held != null) AbortGrab(entry.Held, send: false);
            SetPose(entry, message.Pose, message.Facing, restart: message.Pose == Pose.Melee);
            return true;
        }
        if (message.Kind == Event.ThrowAbort)
        {
            var victim = Victims.Find(v => v.Owner == entry && v.NetId == message.VictimId);
            if (victim != null) EndVictim(victim, null);
            if (entry.Action == Pose.Grab) SetPose(entry, Pose.Idle, entry.Facing);
            return true;
        }

        if (entry.Action == Pose.Death && message.Path.Windup > 0f) return true;
        var victimObject = Resolve(message.VictimId);
        if (victimObject == null || !victimObject.activeInHierarchy) return false;
        var troll = victimObject.GetComponent<Troll>();
        if (!IsAlive(troll)) return true;
        var existing = FindVictim(troll.damageable);
        if (existing != null)
        {
            if (existing.Owner == entry && message.Path.Windup == 0f
                && (!existing.Released || message.Path.Progress > existing.Elapsed + 0.05f))
            {
                existing.Path = message.Path;
                StartFlight(existing, message.Path.Progress);
            }
            return true;
        }
        var gameLayer = Managers.Inst?.world?.gameLayer;
        if (gameLayer == null) return false;
        if (entry.Held != null) AbortGrab(entry.Held, send: false);
        var flight = BeginVictim(entry, troll, gameLayer, message.Path, message.Facing);
        if (flight == null) return true;
        if (entry.Action != Pose.Death && (message.Path.Windup > 0f || message.Path.Progress < 3f * GrabFrameSeconds))
            SetPose(entry, Pose.Grab, message.Facing, restart: true);
        if (message.Path.Windup == 0f) StartFlight(flight, message.Path.Progress);
        else
        {
            entry.Elapsed = WindupSeconds - message.Path.Windup;
            DrawHurler(entry);
            DrawHeld(flight, entry.Elapsed);
        }
        return true;
    }

    private static void Log(string operation, Exception e) =>
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[GreedHurler] " + operation + ": " + e.Message);
}
#endif

using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

#if MONO
using SlashRoutine = System.Object;
#elif ANDROID
#if KTC_GAME_248 || KTC_GAME_250
using SlashRoutine = Il2Cpp.Knight._Slash_d__169;
#else
using SlashRoutine = Il2Cpp.Knight._Slash_d__168;
#endif
#else
#if KTC_GAME_248 || KTC_GAME_250
using SlashRoutine = Knight._Slash_d__169;
#else
using SlashRoutine = Knight._Slash_d__168;
#endif
#endif

#if MONO
using ShootRoutine = System.Object;
#elif ANDROID && IL2CPP
using ShootRoutine = Il2Cpp.Archer._Shoot_d__225;
#else
using ShootRoutine = Archer._Shoot_d__225;
#endif

namespace KingdomEnhancedMod;

/// <summary>
/// 死地骑士强化：死地风格（style==1）骑士及其随从（_knight 指向合格骑士，按队籍）
/// 攻击节奏 ×2、移动最高 ×1.5；独立弩手（_knight==null）不受影响。
/// 全部写入为每调用临时作用域（Harmony __state）或有界动画加速（注入观察者组件），
/// 无持久字段污染。玩法钩子门控 配置开 + 世界权威；恢复路径不受配置门。
/// 细节/限制见 DEADLANDS-RESULT.md。
/// </summary>
public static partial class PatchRoles_DeadlandsPowers
{
    internal const int DeadlandsStyleIndex = 1;
    internal const float MoveScale = 1.5f;
    private const float AnimCaptureSeconds = 0.3f;
    private const float AnimTimeoutSeconds = 2.5f;

    private static readonly int HashSlash = Animator.StringToHash("Slash");
    private static readonly int HashShoot = Animator.StringToHash("Shoot");
    private static readonly int HashShootPerfect = Animator.StringToHash("ShootPerfect");
    private static readonly int HashAttack = Animator.StringToHash("Attack");

    private static readonly HashSet<string> LoggedErrors = new();
    private static bool _loggedFirstBoost;

    internal static void LogOnce(string key, Exception e)
    {
        if (!LoggedErrors.Add(key)) return;
        KingdomEnhancedPlugin.Instance?.LogSource.LogError("[DeadlandsPowers/" + key + "] " + e);
    }

    internal static bool ConfigEnabled()
    {
        try { return ModConfig.Enabled != null && ModConfig.Enabled.Value; }
        catch { return false; }
    }

    internal static bool GameplayActive()
    {
#if IL2CPP
        return ConfigEnabled() && Il2CppFastRead.HasWorldAuth();
#else
        return ConfigEnabled() && NetworkBigBoss.HasWorldAuth;
#endif
    }

    internal static bool Live(UnityEngine.Object obj)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(obj);
#else
        return obj != null;
#endif
    }

    internal static float DeltaTime()
    {
#if IL2CPP
        return Il2CppFastRead.DeltaTime();
#else
        return Time.deltaTime;
#endif
    }

    // ============================================================
    // 资格判定（每调用重算）
    // ============================================================

    internal static bool IsDeadlandsKnight(Knight knight)
    {
        return Live(knight)
            && PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int style)
            && style == DeadlandsStyleIndex;
    }

    internal static bool IsDeadlandsKnightOnUpdate(Knight knight)
    {
#if IL2CPP
        return Il2CppFastRead.KnightStyle(knight) == DeadlandsStyleIndex;
#else
        return IsDeadlandsKnight(knight);
#endif
    }

    internal static bool IsDeadlandsFollower(Archer archer)
    {
        return Live(archer) && IsDeadlandsKnight(archer._knight);
    }

    // ============================================================
    // 单位注册表：仅 Knight/Archer（其 Update prefix 注册），键 = mover 指针 /
    // animator 所在 GO id；Mover/动画触发 O(1) 查找，无 GetComponent/场景扫描。
    // OnDisable 按指针比对移除（防 instanceID/指针复用误删）。
    // ============================================================

    internal sealed class UnitRef
    {
        internal Knight Knight;
        internal Archer Archer;
        internal IntPtr UnitPtr;
        internal IntPtr? MoverKey;
#if MONO || (IL2CPP && (BIE || ANDROID))
        internal Mover Mover;
#endif
        internal IntPtr AnimPtr;
        internal int? AnimKey;
        internal IntPtr ShootKey;
        internal Coatsink.Common.Haglet Shoot;
    }

    private static readonly Dictionary<IntPtr, UnitRef> ByUnit = new();
#if BIE || ANDROID
    private static readonly HashSet<IntPtr> ActiveDeadlandsKnights = new();
    internal static bool HasArcherUpdateWork => ActiveDeadlandsKnights.Count != 0 || ByUnit.Count != 0;

    // The style writer can run between Knight.Update and Archer.Update (including promotion
    // and panel restyle). Observe it too, so an archer need not wait for the knight's next frame.
    internal static void ObserveKnightStyle(Knight knight, int style)
    {
        if (ReferenceEquals(knight, null)) return;
        if (style == DeadlandsStyleIndex) ActiveDeadlandsKnights.Add(knight.Pointer);
        else ActiveDeadlandsKnights.Remove(knight.Pointer);
    }
#endif
    internal static readonly Dictionary<IntPtr, UnitRef> ByMover = new();
#if MONO
    private static readonly Dictionary<Mover, UnitRef> ByMoverRef = new(MonoRefEqualityComparer<Mover>.Instance);
    internal static bool IsTrackedMover(Mover mover) => mover is not null && ByMoverRef.Count != 0 && ByMoverRef.ContainsKey(mover);
#endif
    internal static readonly Dictionary<int, UnitRef> ByAnimatorGo = new();
    private static readonly HashSet<IntPtr> BoostedObserverGoPtrs = new();

#if IL2CPP && (BIE || ANDROID)
    internal static bool TryGetTrackedMover(IntPtr pointer, out Mover mover)
    {
        bool tracked = ByMover.TryGetValue(pointer, out var unit);
        mover = unit?.Mover;
        return tracked;
    }
#endif

    private static void AttachKeys(UnitRef u, Mover mover, Animator animator)
    {
        IntPtr? moverKey = Live(mover) ? mover.Pointer : null;
        if (u.MoverKey != moverKey
#if MONO
            || (moverKey.HasValue && !ReferenceEquals(u.Mover, mover))
#endif
            )
        {
            if (u.MoverKey.HasValue && ByMover.TryGetValue(u.MoverKey.Value, out var old) && ReferenceEquals(old, u))
            {
                ByMover.Remove(u.MoverKey.Value);
#if MONO
                if (u.Mover is not null) ByMoverRef.Remove(u.Mover);
#endif
            }
            u.MoverKey = moverKey;
#if MONO || (IL2CPP && (BIE || ANDROID))
            u.Mover = moverKey.HasValue ? mover : null;
#endif
            if (moverKey.HasValue)
            {
#if MONO
                if (ByMover.TryGetValue(moverKey.Value, out var previous) && previous.Mover is not null)
                    ByMoverRef.Remove(previous.Mover);
                if (mover is not null) ByMoverRef[mover] = u;
#endif
                ByMover[moverKey.Value] = u;
            }
#if BIE || ANDROID
            EntityUpdateDispatch.NotifyMoverDemand();
#endif
        }
        IntPtr animPtr = Live(animator) ? animator.Pointer : IntPtr.Zero;
        if (u.AnimPtr != animPtr || (animPtr != IntPtr.Zero && !u.AnimKey.HasValue))
        {
#if IL2CPP
            int rootId = Il2CppFastRead.ComponentGameObjectInstanceId(animator);
            int? animKey = rootId != 0 ? rootId : null;
#else
            var go = animPtr != IntPtr.Zero ? animator.gameObject : null;
            int? animKey = go != null ? go.GetInstanceID() : null;
#endif
            if (u.AnimKey.HasValue && ByAnimatorGo.TryGetValue(u.AnimKey.Value, out var old) && ReferenceEquals(old, u))
                ByAnimatorGo.Remove(u.AnimKey.Value);
            u.AnimPtr = animPtr;
            u.AnimKey = animKey;
            if (animKey.HasValue) ByAnimatorGo[animKey.Value] = u;
        }
    }

    internal static void Register(Knight knight)
    {
        if (!Live(knight)) return;
        IntPtr p = knight.Pointer;
        if (!ByUnit.TryGetValue(p, out UnitRef u) || !SameUnit(u.Knight, knight))
        {
#if IL2CPP
            if (Il2CppFastRead.ComponentGameObjectPtr(knight) == IntPtr.Zero) return;
#else
            if (!Live(knight.gameObject)) return;
#endif
            if (u != null) AttachKeys(u, null, null);
            u = new UnitRef { Knight = knight, UnitPtr = p };
            ByUnit[p] = u;
        }
        AttachKeys(u, knight._mover, knight._animator);
    }

    internal static void Register(Archer archer)
    {
        if (ReferenceEquals(archer, null)) return;
        IntPtr p = archer.Pointer;
        if (!ByUnit.TryGetValue(p, out UnitRef u)
            || (!ReferenceEquals(u.Archer, archer) && !SameUnit(u.Archer, archer)))
        {
#if IL2CPP
            if (Il2CppFastRead.ComponentGameObjectPtr(archer) == IntPtr.Zero) return;
#else
            if (!Live(archer) || !Live(archer.gameObject)) return;
#endif
            if (u != null) AttachKeys(u, null, null);
            u = new UnitRef { Archer = archer, UnitPtr = p };
            ByUnit[p] = u;
        }
        AttachKeys(u, archer._mover, archer._animator);
    }

    private static bool SameUnit(UnityEngine.Object a, UnityEngine.Object b)
    {
#if IL2CPP
        return Live(a) && Live(b) && a.Pointer == b.Pointer;
#else
        return a == b;
#endif
    }

    internal static void UnbindOtherKnight(Knight knight)
    {
        if (!ByUnit.ContainsKey(knight.Pointer)) return;
        // Style changes relinquish speed/animation keys, not a live Slash iterator's reentry guard.
        if (Live(knight._animator)) ForceRestoreObserver(knight._animator.gameObject);
        Unregister(knight.Pointer, knight.gameObject);
    }

    internal static void UnbindIdleArcher(Archer archer)
    {
        if (ByUnit.ContainsKey(archer.Pointer)) OnArcherDisabled(archer);
    }

    internal static void BindRecruitedArcher(Archer archer)
    {
        // Recruitment can run between Archer.Update and the next movement or attack.
        try
        {
            if (!Live(archer)) return;
            if (!IsDeadlandsKnight(archer._knight)) UnbindIdleArcher(archer);
            else if (GameplayActive()) Register(archer);
        }
        catch (Exception e) { LogOnce("archer recruit binding failed", e); }
    }

    internal static bool IsShooting(Archer archer)
    {
        if (!ByUnit.TryGetValue(archer.Pointer, out UnitRef u)) return false;
        var shoot = archer.shoot;
        IntPtr shootKey = shoot != null ? shoot.Pointer : IntPtr.Zero;
        if (u.ShootKey != shootKey)
        {
            u.Shoot = shoot != null ? shoot.Cast<Coatsink.Common.Haglet>() : null;
            u.ShootKey = shootKey;
        }
#if IL2CPP
        return u.Shoot != null && Il2CppFastRead.HagletStarted(u.Shoot);
#else
        return u.Shoot != null && u.Shoot.started;
#endif
    }

    private static void Unregister(IntPtr unitPtr, GameObject go)
    {
        try
        {
            ForceRestoreObserver(go);
            if (!ByUnit.TryGetValue(unitPtr, out UnitRef u)) return;
            ByUnit.Remove(unitPtr);
            AttachKeys(u, null, null);
        }
        catch (Exception e)
        {
            LogOnce("unregister failed", e);
        }
    }

    internal static void OnKnightDisabled(Knight knight)
    {
#if IL2CPP
        Il2CppFastRead.InvalidateKnightStyles();
#endif
        if (ReferenceEquals(knight, null)) return;
#if BIE || ANDROID
        ActiveDeadlandsKnights.Remove(knight.Pointer);
#endif
        if (!Live(knight)) return;
        try
        {
            if (ActiveSlash.TryGetValue(knight.Pointer, out SlashLease lease)) RetireSlash(lease);
        }
        catch (Exception e) { LogOnce("slash guard cleanup failed", e); }
        if (knight._animator != null) ForceRestoreObserver(knight._animator.gameObject);
        Unregister(knight.Pointer, knight.gameObject);
    }

    internal static void OnArcherDisabled(Archer archer)
    {
        if (archer == null) return;
        if (archer._animator != null) ForceRestoreObserver(archer._animator.gameObject);
        Unregister(archer.Pointer, archer.gameObject);
    }

    internal static void ResetPooledArcherMover(Archer archer)
    {
        if (!Live(archer)) return;
        Mover mover = archer._mover;
        if (!Live(mover)) return;
        GameObject go = archer.gameObject;
        if (!Live(go) || go.activeInHierarchy) return;

        // Clear pooled state without firing movement callbacks during OnDisable.
        mover.goalMode = Mover.GoalMode.Off;
        mover._goalObject = null;
        mover._goalSpeed = 0f;
        mover._moveSpeed = 0f;
        mover._goalOffset = 0f;
    }

    // ============================================================
    // Slash 重入守卫：同一骑士同时只允许一个活跃 Slash 枚举器
    // （半窗后雕像/减冷却 buff 下两个 Slash 协程可能重叠，共享 _hitObjects）。
    // state==0 时注册；每次 MoveNext 更新 scaled Time.time 心跳。
    // 2 秒无心跳允许下一次 Slash 接管，但先终止旧枚举器；暂停不消耗租期。
    // 强引用 wrapper 持有 Il2CppInterop 的强 GC handle，不从裸指针重建对象。
    // false/异常/OnDisable 终止并移除，配置/风格/权威变化不提前撤销活跃守卫。
    // ============================================================

    internal const float SlashLeaseSeconds = 2f;

    internal sealed class SlashLease
    {
        internal readonly IntPtr KnightPtr;
        internal readonly SlashRoutine Iterator;
        internal float Heartbeat;
        internal bool Retired;

        internal SlashLease(IntPtr knightPtr, SlashRoutine iterator)
        {
            KnightPtr = knightPtr;
            Iterator = iterator;
            Heartbeat = Time.time;
        }
    }

    // 每骑士至多一个持久强引用；无扫描、墓碑或过期宽限期。
    internal static readonly Dictionary<IntPtr, SlashLease> ActiveSlash = new();

    internal static void RetireSlash(SlashLease lease)
    {
        // __state 持有当次 lease：原生 MoveNext 中重入 OnDisable 后，即使原生
        // 又写回 state=1，postfix 仍可看到 Retired 并再次强制终止。
        lease.Retired = true;
#if MONO
        MonoStateMachineHelper.SetField(lease.Iterator, "<>1__state", -1);
#else
        lease.Iterator.__1__state = -1;
#endif
        if (ActiveSlash.TryGetValue(lease.KnightPtr, out SlashLease current)
            && ReferenceEquals(current, lease))
            ActiveSlash.Remove(lease.KnightPtr);
    }

    // ============================================================
    // 攻击动画 ×2（本地观感）：保存的正速 ×2（暂停 speed<=0 不动），仅在
    // 速度仍等于我们的提升值时恢复（外部冻结/buff 改速不被覆盖）。状态跟踪：
    ///  触发后有限窗口捕获新状态 hash，状态退出 / normalizedTime>=1 / 超时恢复。
    // 配置关/风格丢失/池禁用立即恢复。观察者为注入组件，只挂在被加速的 actor 上。
    // ============================================================

    private static bool _observerRegistered;

    private static void EnsureObserverRegistered()
    {
        if (_observerRegistered) return;
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(DeadlandsAnimObserver)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(DeadlandsAnimObserver));
        _observerRegistered = true;
    }

    internal static void ObserverTick(DeadlandsAnimObserver o)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherShoot);
#endif
        try
        {
            Animator a = o.Animator;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(a) || !ConfigEnabled()
                || (Il2CppFastRead.IsLive(o.Knight) && !IsDeadlandsKnight(o.Knight))
                || (Il2CppFastRead.IsLive(o.Archer) && !IsDeadlandsFollower(o.Archer))
                || Il2CppFastRead.TimeNow() >= o.Deadline)
#else
            if (a == null || !ConfigEnabled()
                || (o.Knight != null && !IsDeadlandsKnight(o.Knight))
                || (o.Archer != null && !IsDeadlandsFollower(o.Archer))
                || Time.time >= o.Deadline)
#endif
            {
                RestoreObserver(o);
                return;
            }
            if (!o.Captured)
            {
#if IL2CPP
                if (Il2CppFastRead.TimeNow() - o.TriggerTime > AnimCaptureSeconds)
#else
                if (Time.time - o.TriggerTime > AnimCaptureSeconds)
#endif
                {
                    RestoreObserver(o); // 未切换状态：不白加速非攻击动画
                    return;
                }
                int h = a.GetCurrentAnimatorStateInfo(0).shortNameHash;
                if (h != o.PreTriggerStateHash)
                {
                    o.AttackStateHash = h;
                    o.Captured = true;
                }
                return;
            }
            AnimatorStateInfo st = a.GetCurrentAnimatorStateInfo(0);
            if (st.shortNameHash != o.AttackStateHash || st.normalizedTime >= 1f)
                RestoreObserver(o);
        }
        catch (Exception e)
        {
            RestoreObserver(o);
            LogOnce("observer tick failed", e);
        }
    }

    private static void RestoreObserver(DeadlandsAnimObserver o) => RestoreObserverCore(o, destroying: false);

    internal static void ObserverDestroyed(DeadlandsAnimObserver o)
    {
        if (o.BoostedGoPtr != IntPtr.Zero) RestoreObserverCore(o, destroying: true);
    }

    private static void RestoreObserverCore(DeadlandsAnimObserver o, bool destroying)
    {
        try
        {
            if (ReferenceEquals(o, null) || (!destroying && o == null)) return;
            var animator = o.Animator;
#if ANDROID
            if (animator != null && o.Boosting)
            {
                float captureBefore = o.BoostedSpeed;
#else
            if (animator != null && animator.speed == o.BoostedSpeed)
            {
                // issue-79 只读取证：已有 speed 写点，前后各读一次（原行为不变）。
                float captureBefore = animator.speed;
#endif
                animator.speed = o.OriginalSpeed;
                DeadlandsFollowerCapture.OnAnimatorSpeedWrite(animator, o, 0, captureBefore, o.OriginalSpeed, true);
            }
            o.Boosting = false;
            o.Captured = false;
            if (!destroying) o.enabled = false;
            BoostedObserverGoPtrs.Remove(o.BoostedGoPtr);
            o.BoostedGoPtr = IntPtr.Zero;
        }
        catch (Exception e)
        {
            LogOnce("observer restore failed", e);
        }
    }

    private static void ForceRestoreObserver(GameObject go)
    {
        if (BoostedObserverGoPtrs.Count == 0 || go == null) return;
        try
        {
            if (!BoostedObserverGoPtrs.Contains(go.Pointer)) return;
            EnsureObserverRegistered();
            DeadlandsAnimObserver o = go.GetComponent<DeadlandsAnimObserver>();
            if (o != null) RestoreObserver(o);
        }
        catch (Exception e)
        {
            LogOnce("observer force restore failed", e);
        }
    }

    /// <summary>加速入口（三个触发钩子共用）：Animator 正速 ×2；已加速时只刷新
    /// 捕获窗/截止（原速沿用首建时保存值）。非攻击触发 → 立即恢复。</summary>
    internal static void HandleAnimTrigger(Animator animator, int animTrigger, UnitRef owner)
        => HandleAnimTrigger(animator, animTrigger, owner?.Knight, owner?.Archer);

    internal static void HandleAnimTrigger(Animator animator, int animTrigger, Knight knight, Archer archer)
    {
        if (!ConfigEnabled() || animator == null) return;
        try
        {
            bool isAttack = animTrigger == HashSlash || animTrigger == HashShoot
                || animTrigger == HashShootPerfect || animTrigger == HashAttack;
            if (!isAttack)
            {
                ForceRestoreObserver(animator.gameObject);
                return;
            }
            if (knight == null && archer == null) return;
            if (knight != null && !IsDeadlandsKnight(knight)) return;
            if (archer != null && !IsDeadlandsFollower(archer)) return;

#if ANDROID
            // The Android player retains Animator's speed setter, but not its getter.
            if (Time.timeScale <= 0f) return;
            const float speed = 1f;
#else
            float speed = animator.speed;
            if (speed <= 0f) return; // 暂停/冻结保持
#endif

            EnsureObserverRegistered();
            GameObject go = animator.gameObject;
            DeadlandsAnimObserver o = go.GetComponent<DeadlandsAnimObserver>();
            if (o == null)
            {
                o = go.AddComponent<DeadlandsAnimObserver>();
            }
#if !ANDROID
            // A new native/buff speed supersedes the previous saved speed.
            // Rebase the next attack rather than overwriting it with our stale boost.
            if (o.Boosting && speed != o.BoostedSpeed) o.Boosting = false;
#endif
            if (!o.Boosting)
            {
                o.Animator = animator;
                o.Knight = knight;
                o.Archer = archer;
                o.OriginalSpeed = speed;
                o.BoostedSpeed = speed * 2f;
                if (!_loggedFirstBoost)
                {
                    _loggedFirstBoost = true;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        "[DeadlandsPowers] attack animation boost active (2x, bounded)");
                }
            }
            o.Boosting = true;
            o.BoostedGoPtr = go.Pointer;
            BoostedObserverGoPtrs.Add(o.BoostedGoPtr);
            o.enabled = true;
            o.Captured = false;
            o.AttackStateHash = 0;
            o.PreTriggerStateHash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            o.TriggerTime = Time.time;
            o.Deadline = Time.time + AnimTimeoutSeconds;
#if ANDROID
            float captureBefore = o.OriginalSpeed;
#else
            float captureBefore = animator.speed;
#endif
            animator.speed = o.BoostedSpeed;
            DeadlandsFollowerCapture.OnAnimatorSpeedWrite(animator, o, animTrigger, captureBefore, o.BoostedSpeed, false);
        }
        catch (Exception e)
        {
            LogOnce("anim trigger handling failed", e);
        }
    }

    // ============================================================
    // 临时作用域数据（Harmony __state）
    // ============================================================

    internal readonly struct MoverBoost
    {
        internal readonly bool Applied;
#if MONO
        internal readonly Mover Mover;
#else
        internal readonly IntPtr MoverPtr;
#endif
        internal readonly float GoalSpeed;
        internal readonly float MoveSpeed;
        internal readonly float BoostedGoalSpeed;
        internal readonly float BoostedMoveSpeed;
        internal readonly float Scale;
        internal readonly Mover.GoalMode GoalMode;
        internal MoverBoost(bool applied,
#if MONO
            Mover mover,
#else
            IntPtr moverPtr,
#endif
            float goalSpeed, float moveSpeed,
            float boostedGoalSpeed, float boostedMoveSpeed, Mover.GoalMode goalMode, float scale)
        {
            Applied = applied;
#if MONO
            Mover = mover;
#else
            MoverPtr = moverPtr;
#endif
            GoalSpeed = goalSpeed;
            MoveSpeed = moveSpeed;
            BoostedGoalSpeed = boostedGoalSpeed;
            BoostedMoveSpeed = boostedMoveSpeed;
            GoalMode = goalMode;
            Scale = scale;
        }
    }

    internal readonly struct ShootBoost
    {
        internal readonly bool Applied;
        internal readonly IntPtr ArcherPtr;
        internal readonly float PrepTime;
        internal readonly Vector2 Interval;
        internal readonly Vector2 IntervalFormation;
        internal ShootBoost(bool applied, IntPtr archerPtr, float prepTime, Vector2 interval, Vector2 intervalFormation)
        { Applied = applied; ArcherPtr = archerPtr; PrepTime = prepTime; Interval = interval; IntervalFormation = intervalFormation; }
    }
}

/// <summary>攻击动画加速观察者（注入组件，仅挂在被加速的 actor 上）：
/// 每帧 O(1) 状态检查，状态退出/超时/资格丢失恢复原速并禁用；下次攻击复用。</summary>
public sealed class DeadlandsAnimObserver : MonoBehaviour
{
    internal Animator Animator;
    internal Knight Knight;
    internal Archer Archer;
    internal float OriginalSpeed;
    internal float BoostedSpeed;
    internal int PreTriggerStateHash;
    internal int AttackStateHash;
    internal bool Captured;
    internal bool Boosting;
    internal IntPtr BoostedGoPtr;
    internal float TriggerTime;
    internal float Deadline;

#if IL2CPP
    public DeadlandsAnimObserver(IntPtr pointer) : base(pointer) { }
#endif

    private void Update() => PatchRoles_DeadlandsPowers.ObserverTick(this);

    private void OnDestroy() => PatchRoles_DeadlandsPowers.ObserverDestroyed(this);
}

// ============================================================
// Knight.Update prefix：注册 + _cooldown 额外衰减（原生减 1 份 + 本 1 份 = ×2；
// 先于原方法执行，避免减到本帧新建的冷却）
// ============================================================

public static partial class PatchRoles_DeadlandsPowers
{
    internal static void KnightUpdatePrefix(Knight __instance)
    {
        if (!PatchRoles_DeadlandsPowers.Live(__instance)) return;
        try
        {
            bool deadlands = IsDeadlandsKnightOnUpdate(__instance);
#if BIE || ANDROID
            if (deadlands) ActiveDeadlandsKnights.Add(__instance.Pointer);
            else if (ActiveDeadlandsKnights.Count != 0) ActiveDeadlandsKnights.Remove(__instance.Pointer);
#endif
            if (!deadlands)
            {
                PatchRoles_DeadlandsPowers.UnbindOtherKnight(__instance);
                return;
            }
            if (!PatchRoles_DeadlandsPowers.GameplayActive()) return;
            PatchRoles_DeadlandsPowers.Register(__instance);
            float cooldown = __instance._cooldown;
            if (cooldown > 0f) __instance._cooldown = cooldown - PatchRoles_DeadlandsPowers.DeltaTime();
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("knight update prefix failed", e);
        }
    }

    internal static void ArcherUpdatePrefix(Archer __instance)
    {
#if BIE || ANDROID
        if (ActiveDeadlandsKnights.Count == 0 && ByUnit.Count == 0) return;
#endif
        if (ReferenceEquals(__instance, null)) return;
        try
        {
            var knight = __instance._knight;
            if (!PatchRoles_DeadlandsPowers.IsDeadlandsKnightOnUpdate(knight))
            {
                PatchRoles_DeadlandsPowers.UnbindIdleArcher(__instance);
                return;
            }
            if (!PatchRoles_DeadlandsPowers.Live(__instance) || !PatchRoles_DeadlandsPowers.GameplayActive()) return;
            PatchRoles_DeadlandsPowers.Register(__instance);
            if (PlayerControlled(__instance)) return;
            if (PatchRoles_DeadlandsPowers.IsShooting(__instance)) return;
            float cooldown = __instance._cooldown;
            if (cooldown > 0f)
                __instance._cooldown = cooldown - PatchRoles_DeadlandsPowers.DeltaTime();
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("archer update prefix failed", e);
        }
    }

    private static bool PlayerControlled(Archer archer)
    {
        try { return archer.ShouldPlayerControl(); }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("player-control probe failed", e);
            return true; // 无法判定时保守跳过衰减
        }
    }
}

#if !BIE && !ANDROID
[HarmonyPatch(typeof(Knight), "Update")]
public static class Knight_Update_DeadlandsCadence_Patch
{
    [HarmonyPrefix]
    private static void Prefix(Knight __instance) => PatchRoles_DeadlandsPowers.KnightUpdatePrefix(__instance);
}

[HarmonyPatch(typeof(Archer), "Update")]
public static class Archer_Update_DeadlandsCadence_Patch
{
    [HarmonyPrefix]
    private static void Prefix(Archer __instance) => PatchRoles_DeadlandsPowers.ArcherUpdatePrefix(__instance);
}
#endif

[HarmonyPatch(typeof(Archer), "SetKnight")]
internal static class Archer_SetKnight_DeadlandsBinding_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Archer __instance) => PatchRoles_DeadlandsPowers.BindRecruitedArcher(__instance);
}

// Native AssignJob may inline SetKnight.
[HarmonyPatch(typeof(Archer), "AssignJob")]
internal static class Archer_AssignJob_DeadlandsBinding_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Archer __instance) => PatchRoles_DeadlandsPowers.BindRecruitedArcher(__instance);
}

// ============================================================
// Archer._Shoot_d__225.MoveNext prefix+finalizer：调用期内 prep/interval ×0.5
// （构造原生 Wait 时生效）；finalizer 只还原自己的 __state（配置/风格变更/原生
// 异常都照样还原）。终段 _cooldown 不缩（Update ×2 衰减覆盖，避免双重计）
// ============================================================

#if MONO
[HarmonyPatch]
#else
[HarmonyPatch(typeof(Archer._Shoot_d__225), "MoveNext")]
#endif
public static class Archer_ShootCoroutine_DeadlandsInterval_Patch
{
#if MONO
    private static System.Reflection.MethodBase TargetMethod()
        => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Archer), "Shoot");
#endif
    [HarmonyPrefix]
    private static void Prefix(ref PatchRoles_DeadlandsPowers.ShootBoost __state, ShootRoutine __instance)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherShoot);
#endif
        __state = default;
        if (__instance == null || !PatchRoles_DeadlandsPowers.GameplayActive()) return;
        try
        {
#if MONO
            Archer archer = MonoStateMachineHelper.GetField<Archer>(__instance, "<>4__this");
#else
            Archer archer = __instance.__4__this;
#endif
            if (archer == null || !PatchRoles_DeadlandsPowers.IsDeadlandsFollower(archer)) return;
            __state = new PatchRoles_DeadlandsPowers.ShootBoost(true, archer.Pointer,
                archer.shootPrepTime, archer._shootIntervalRange, archer._shootIntervalRangeFormation);
            archer.shootPrepTime *= 0.5f;
            archer._shootIntervalRange *= 0.5f;
            archer._shootIntervalRangeFormation *= 0.5f;
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("shoot prefix failed", e);
        }
    }

    [HarmonyFinalizer]
    private static void Finalizer(PatchRoles_DeadlandsPowers.ShootBoost __state, Exception __exception, ShootRoutine __instance)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherShoot);
#endif
        if (!__state.Applied) return;
        try
        {
#if MONO
            Archer archer = __instance != null ? MonoStateMachineHelper.GetField<Archer>(__instance, "<>4__this") : null;
#else
            Archer archer = __instance != null ? __instance.__4__this : null;
#endif
            if (archer != null && archer.Pointer == __state.ArcherPtr)
            {
                archer.shootPrepTime = __state.PrepTime;
                archer._shootIntervalRange = __state.Interval;
                archer._shootIntervalRangeFormation = __state.IntervalFormation;
            }
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("shoot finalizer failed", e);
        }
    }
}

// ============================================================
// SlashRoutine.MoveNext：
// prefix：已终止枚举器直接 false；state==0 注册/接管，活跃 owner 每调用心跳。
// 接管先将旧 owner 标为终止，迟到 MoveNext 不得恢复共享 _hitObjects 写入。
// postfix 用 __state 检查本次 lease 是否在原生调用中被禁用/接管。
// postfix：_elapsedTime_5__4 额外 += dt（命中窗口实际时长减半；伤害按
// _hitObjects 去重不变；精确 2x 受帧率/守卫门限制，有界）
// ============================================================

#if MONO
[HarmonyPatch]
#else
[HarmonyPatch(typeof(SlashRoutine), "MoveNext")]
#endif
public static class Knight_SlashCoroutine_Deadlands_Patch
{
#if MONO
    private static System.Reflection.MethodBase TargetMethod()
        => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Knight), "Slash");
#endif
    [HarmonyPrefix]
    private static bool Prefix(ref bool __result, SlashRoutine __instance,
        out PatchRoles_DeadlandsPowers.SlashLease __state)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherShoot);
#endif
        __state = null;
        try
        {
            if (__instance == null) return true;
#if MONO
            if (MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") == -1)
#else
            if (__instance.__1__state == -1)
#endif
            {
                __result = false;
                return false;
            }
#if MONO
            Knight knight = MonoStateMachineHelper.GetField<Knight>(__instance, "<>4__this");
#else
#if MONO
            Knight knight = MonoStateMachineHelper.GetField<Archer>(__instance, "<>4__this");
#else
            Knight knight = __instance.__4__this;
#endif
#endif
            if (knight == null) return true;

            IntPtr knightPtr = knight.Pointer;
            if (PatchRoles_DeadlandsPowers.ActiveSlash.TryGetValue(knightPtr,
                out PatchRoles_DeadlandsPowers.SlashLease owner))
            {
                if (owner.Iterator.Pointer == __instance.Pointer)
                {
                    __state = owner;
                    if (owner.Retired)
                    {
#if MONO
                        MonoStateMachineHelper.SetField(__instance, "<>1__state", -1);
#else
                        __instance.__1__state = -1;
#endif
                        __result = false;
                        return false;
                    }
                    owner.Heartbeat = Time.time;
                    return true;
                }
                // 不接管或取消未注册、已经在运行的 vanilla 枚举器。
#if MONO
                if (MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") != 0) return true;
#else
                if (__instance.__1__state != 0) return true;
#endif
                if (Time.time - owner.Heartbeat < PatchRoles_DeadlandsPowers.SlashLeaseSeconds)
                {
                    __result = false;
#if MONO
                    MonoStateMachineHelper.SetField(__instance, "<>1__state", -1);
#else
                    __instance.__1__state = -1;
#endif
                    if (!_loggedOverlap)
                    {
                        _loggedOverlap = true;
                        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                            "[DeadlandsPowers] overlapping Slash suppressed (shared _hitObjects guard)");
                    }
                    return false;
                }
                // 即使新枚举器已不合资格，也必须先永久终止过期的旧 owner。
                PatchRoles_DeadlandsPowers.RetireSlash(owner);
            }
#if MONO
            if (MonoStateMachineHelper.GetField<int>(__instance, "<>1__state") != 0) return true;
#else
            if (__instance.__1__state != 0) return true;
#endif
            if (PatchRoles_DeadlandsPowers.GameplayActive()
                && PatchRoles_DeadlandsPowers.IsDeadlandsKnight(knight))
            {
                __state = new PatchRoles_DeadlandsPowers.SlashLease(knightPtr, __instance);
                PatchRoles_DeadlandsPowers.ActiveSlash[knightPtr] = __state;
            }
            return true;
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("slash guard prefix failed", e);
            return true;
        }
    }

    private static bool _loggedOverlap;

    [HarmonyPostfix]
    private static void Postfix(ref bool __result, SlashRoutine __instance,
        PatchRoles_DeadlandsPowers.SlashLease __state)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherShoot);
#endif
        try
        {
            if (__state != null && __state.Retired)
            {
#if MONO
                MonoStateMachineHelper.SetField(__state.Iterator, "<>1__state", -1);
#else
                __state.Iterator.__1__state = -1;
#endif
                __result = false;
                return;
            }
            if (!__result)
            {
                if (__state != null) PatchRoles_DeadlandsPowers.RetireSlash(__state);
                return;
            }
            if (__instance != null && PatchRoles_DeadlandsPowers.GameplayActive())
            {
#if MONO
                Knight knight = MonoStateMachineHelper.GetField<Knight>(__instance, "<>4__this");
#else
#if MONO
                Knight knight = MonoStateMachineHelper.GetField<Archer>(__instance, "<>4__this");
#else
                Knight knight = __instance.__4__this;
#endif
#endif
                if (knight != null && PatchRoles_DeadlandsPowers.IsDeadlandsKnight(knight))
#if MONO
                    MonoStateMachineHelper.SetField(__instance, "<elapsedTime>5__4", MonoStateMachineHelper.GetField<float>(__instance, "<elapsedTime>5__4") + Time.deltaTime);
#else
                    __instance._elapsedTime_5__4 += Time.deltaTime;
#endif
            }
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("slash postfix failed", e);
        }
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception,
        PatchRoles_DeadlandsPowers.SlashLease __state)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.ArcherShoot);
#endif
        if (__exception != null && __state != null)
        {
            try
            {
                PatchRoles_DeadlandsPowers.RetireSlash(__state);
            }
            catch { }
        }
        return __exception;
    }
}

// ============================================================
// Mover.Update prefix+finalizer：合格注册单位移动最高 ×1.5（__state 作用域）。
// 恢复条件：_goalSpeed 仍等于提升值（goal-reached 回调 SetGoal/SetSpeed 新值
// 不被覆盖）；goalMode 变化（SetSpeed→Off）时不除回 _moveSpeed。
// _multiplier 原生 buff 乘法天然复合，无漂移。
// ============================================================

public static partial class PatchRoles_DeadlandsPowers
{
    internal static float ComputeFollowerMoveScale(float moverX, float goalX, float goalScaleX,
        float goalOffset, Mover.OffsetMode offsetMode, Mover.GoalMode goalMode)
    {
        if (goalMode != Mover.GoalMode.Object) return MoveScale;

        float targetX = offsetMode switch
        {
            Mover.OffsetMode.Formation => goalX + goalOffset * goalScaleX,
            Mover.OffsetMode.Strict => goalX + goalOffset,
            Mover.OffsetMode.Distance => Math.Clamp(moverX, MathF.Min(goalX - goalOffset, goalX + goalOffset),
                MathF.Max(goalX - goalOffset, goalX + goalOffset)),
            _ => goalX
        };
        float dist = MathF.Abs(moverX - targetX);
        if (float.IsNaN(dist)) return MoveScale;
        // Near the formation slot, native walking and coasting stay below the
        // Animator's Speed=1 switch. Restore the full boost as the follower falls behind.
        return 1f + (MoveScale - 1f) * Math.Clamp((dist - 0.25f) / 0.50f, 0f, 1f);
    }

    internal static void BeforeMoverUpdate(ref MoverBoost __state, Mover __instance)
    {
        __state = default;
#if MONO
        if (ByMoverRef.Count == 0 || __instance is null) return;
#else
        if (PatchRoles_DeadlandsPowers.ByMover.Count == 0 || ReferenceEquals(__instance, null)) return;
#endif
        try
        {
#if MONO
            if (!ByMoverRef.TryGetValue(__instance, out UnitRef unit)) return;
#else
            if (!PatchRoles_DeadlandsPowers.ByMover.TryGetValue(__instance.Pointer,
                out PatchRoles_DeadlandsPowers.UnitRef unit)) return;
#endif
#if IL2CPP
            if (!Il2CppFastRead.IsLive(__instance) || !PatchRoles_DeadlandsPowers.GameplayActive()) return;
            Knight knight = unit.Knight;
            if (!Il2CppFastRead.IsLive(knight))
            {
                if (!Il2CppFastRead.IsLive(unit.Archer)) return;
                knight = unit.Archer._knight;
            }
            if (!PatchRoles_DeadlandsPowers.IsDeadlandsKnightOnUpdate(knight)) return;
            bool isFollower = ReferenceEquals(unit.Knight, null) && !ReferenceEquals(unit.Archer, null);
            Mover.GoalMode goalMode = Il2CppFastRead.MoverGoalMode(__instance);
#else
            if (__instance == null || !PatchRoles_DeadlandsPowers.GameplayActive()) return;
            if (unit.Knight != null)
            {
                if (!PatchRoles_DeadlandsPowers.IsDeadlandsKnight(unit.Knight)) return;
            }
            else if (unit.Archer == null || unit.Archer._knight == null
                || !PatchRoles_DeadlandsPowers.IsDeadlandsFollower(unit.Archer))
            {
                return;
            }
            bool isFollower = unit.Knight == null && unit.Archer != null;
            Mover.GoalMode goalMode = __instance.goalMode;
#endif
            float goalSpeed = __instance._goalSpeed;
            float scale = MoveScale;
            if (isFollower && goalMode == Mover.GoalMode.Object && goalSpeed > 0f)
            {
                GameObject goal = __instance._goalObject;
#if IL2CPP
                if (Il2CppFastRead.IsLive(goal))
                    scale = ComputeFollowerMoveScale(Il2CppFastRead.ComponentPosition(__instance).x,
                        Il2CppFastRead.GameObjectPosition(goal).x, Il2CppFastRead.GameObjectLocalScale(goal).x,
                        __instance._goalOffset, __instance._goalOffsetMode, goalMode);
#else
                if (goal != null)
                    scale = ComputeFollowerMoveScale(__instance.transform.position.x, goal.transform.position.x,
                        goal.transform.localScale.x, __instance._goalOffset, __instance._goalOffsetMode, goalMode);
#endif
            }
            if (scale <= 1f) return;

            float moveSpeed = __instance._moveSpeed;
            if (!float.IsFinite(goalSpeed) || !float.IsFinite(moveSpeed)) return;

            float boostedGoal = goalSpeed * scale;
            float boostedMove = moveSpeed * scale;
            if (!float.IsFinite(boostedGoal) || !float.IsFinite(boostedMove)) return;

            __instance._goalSpeed = boostedGoal;
            __instance._moveSpeed = boostedMove;
            // Mono may keep the products at higher precision until the field writes.
            __state = new MoverBoost(true,
#if MONO
                __instance,
#else
                __instance.Pointer,
#endif
                goalSpeed, moveSpeed,
                __instance._goalSpeed, __instance._moveSpeed, goalMode, scale);
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("mover prefix failed", e);
        }
    }

    internal static void RestoreMoverBoost(MoverBoost __state, Mover __instance)
    {
        if (!__state.Applied) return;
        try
        {
#if IL2CPP
            if (!Il2CppFastRead.IsLive(__instance) || __instance.Pointer != __state.MoverPtr) return;
#elif MONO
            if (!MonoFastRead.IsLive(__instance) || !ReferenceEquals(__state.Mover, __instance)) return;
#else
            if (__instance == null || __instance.Pointer != __state.MoverPtr) return;
#endif
            if (__instance._goalSpeed != __state.BoostedGoalSpeed)
                return; // 回调写了新目标速度：两个原值都不碰
            __instance._goalSpeed = __state.GoalSpeed;
            // An untouched boosted speed can be restored exactly even if the goal vanished.
            if (__instance._moveSpeed == __state.BoostedMoveSpeed)
                __instance._moveSpeed = __state.MoveSpeed;
#if IL2CPP
            else if (Il2CppFastRead.MoverGoalMode(__instance) == __state.GoalMode)
#else
            else if (__instance.goalMode == __state.GoalMode)
#endif
                __instance._moveSpeed /= __state.Scale;
            // goalMode 变化（SetSpeed 等回调直写 _moveSpeed）：除回会污染，保持原样
        }

        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("mover finalizer failed", e);
        }
    }
}

#if !BIE && !ANDROID
[HarmonyPatch(typeof(Mover), "Update")]
public static class Mover_Update_DeadlandsSpeed_Patch
{
    [HarmonyPrefix]
    private static void Prefix(ref PatchRoles_DeadlandsPowers.MoverBoost __state, Mover __instance)
    {
        SquadFollowGuard.BeforeMoverUpdate(__instance);
        PatchRoles_DeadlandsPowers.BeforeMoverUpdate(ref __state, __instance);
    }

    [HarmonyFinalizer]
    private static void Finalizer(PatchRoles_DeadlandsPowers.MoverBoost __state, Exception __exception, Mover __instance)
        => PatchRoles_DeadlandsPowers.RestoreMoverBoost(__state, __instance);
}
#endif

// ============================================================
// 动画触发钩子 ×3：权威发送路径 SetAndSendAnimationTrigger（按 animator GO id
// O(1) 反查注册单位）；双端接收路径 Knight/Archer.SetAnimation(int)（不读
// ByteBuffer，只看 animCode）。非攻击触发 → 立即恢复。
// ============================================================

[HarmonyPatch(typeof(AnimationSync), nameof(AnimationSync.SetAndSendAnimationTrigger))]
public static class AnimationSync_Trigger_DeadlandsAnim_Patch
{
    [HarmonyPrefix]
    private static void Prefix(Animator animator, int animTrigger)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.OtherUpd);
#endif
        if (!PatchRoles_DeadlandsPowers.ConfigEnabled() || animator == null) return;
        try
        {
            PatchRoles_DeadlandsPowers.UnitRef unit = null;
            if (PatchRoles_DeadlandsPowers.ByAnimatorGo.Count > 0)
            {
                var go = animator.gameObject;
                if (go != null) PatchRoles_DeadlandsPowers.ByAnimatorGo.TryGetValue(go.GetInstanceID(), out unit);
            }
            PatchRoles_DeadlandsPowers.HandleAnimTrigger(animator, animTrigger, unit);
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("anim send hook failed", e);
        }
    }
}

[HarmonyPatch(typeof(Knight), "SetAnimation")]
public static class Knight_SetAnimation_DeadlandsAnim_Patch
{
    [HarmonyPrefix]
    private static void Prefix(Knight __instance, int animCode)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.OtherUpd);
#endif
        if (__instance == null || !PatchRoles_DeadlandsPowers.ConfigEnabled()) return;
        try
        {
            PatchRoles_DeadlandsPowers.HandleAnimTrigger(__instance._animator, animCode, __instance, null);
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("knight anim hook failed", e);
        }
    }
}

[HarmonyPatch(typeof(Archer), "SetAnimation")]
public static class Archer_SetAnimation_DeadlandsAnim_Patch
{
    [HarmonyPrefix]
    private static void Prefix(Archer __instance, int animCode)
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.OtherUpd);
#endif
        if (__instance == null || !PatchRoles_DeadlandsPowers.ConfigEnabled()) return;
        try
        {
            PatchRoles_DeadlandsPowers.HandleAnimTrigger(__instance._animator, animCode, null, __instance);
        }
        catch (Exception e)
        {
            PatchRoles_DeadlandsPowers.LogOnce("archer anim hook failed", e);
        }
    }
}

// ============================================================
// 禁用/池复用清理：Slash 守卫、动画原速、注册表
// ============================================================

[HarmonyPatch(typeof(Knight), "OnDisable")]
public static class Knight_OnDisable_DeadlandsCleanup_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Knight __instance)
    {
        try { PatchRoles_DeadlandsPowers.OnKnightDisabled(__instance); }
        catch (Exception e) { PatchRoles_DeadlandsPowers.LogOnce("knight disable cleanup failed", e); }
    }
}

[HarmonyPatch(typeof(Archer), "OnDisable")]
public static class Archer_OnDisable_DeadlandsCleanup_Patch
{
    [HarmonyPostfix]
    private static void Postfix(Archer __instance)
    {
        // issue-79 只读取证：单点通知（自身隔离异常、不写盘），绝不改变原清理的行为与异常传播。
        DeadlandsFollowerCapture.NotifyDisabled(__instance);
#if IL2CPP && (BIE || ANDROID)
        try { PatchArcher_Options.ForgetUpdateCache(__instance); }
        catch (Exception e) { PatchRoles_DeadlandsPowers.LogOnce("archer cadence cache cleanup failed", e); }
#endif
        try
        {
            PatchRoles_DeadlandsPowers.OnArcherDisabled(__instance);
            PatchRoles_DeadlandsPowers.ResetPooledArcherMover(__instance);
        }
        catch (Exception e) { PatchRoles_DeadlandsPowers.LogOnce("archer disable cleanup failed", e); }
    }
}

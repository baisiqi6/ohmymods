using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

#if !MONO
using Il2CppObjectBase = Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase;
#endif

#if MONO
using LoadRoutine = System.Object;
#elif ANDROID && IL2CPP
using LoadRoutine = Il2Cpp.IslandSaveData.__TryLoad_d__54;
#else
using LoadRoutine = IslandSaveData.__TryLoad_d__54;
#endif

namespace KingdomEnhancedMod
{
    /// <summary>
    /// <c>IslandSaveData.&lt;_TryLoad&gt;d__54.MoveNext</c> 完成的**只读**观察与 fresh 票据门
    /// （private proposal，root 审查 + endpoint 审验注册前不得进入 tracked 主线）。
    ///
    /// 只读性契约：只经 typed getter 读取；不写 <c>__1__state</c>/<c>@return</c>/<c>_buffer_5__2</c>/
    /// campaign/land，不调用 factory / <c>MoveNext</c>/<c>Dispose</c>/<c>GetIsland</c>/<c>CurrentIsland</c>，
    /// 不为制造数据主动 load/storage；<c>@return</c> 只读 copy；不写 intent key、不周期扫描、不创建 config。
    ///
    /// R3 advance：每次 MoveNext 由 <see cref="MountIslandAdvanceClassifier"/> 判定——正常 yield
    /// （Result true + 活动 postState 1/2 + 同 envelope）保持 Started 且**不读 return flags**；
    /// 只有活动恢复的真实终末（false + -1）才进入 terminal 分类并读取 typed flags。
    /// closed state -1 重复 Ignore；mutated/skipped/非法 postState Abort（仅撤属于本 routine 的 envelope）。
    ///
    /// R3 stamp 闭合：oncompleted/claim/recheck/binding 一律 before（owner+完整请求+holder）→ **一次**
    /// history/slot + config 读取 → after 同 stamp，纯 <see cref="MountIslandStampMatch"/> 复核，
    /// 紧邻 publish/take/return true；任何字段变化或读取 fault 走 sticky 失效
    /// （<see cref="MountIslandFrameTicket.InvalidateAgainst"/>，不误撤另一新请求）。
    /// </summary>
    internal static class MountIslandFreshObservation
    {
        private const string LogPrefix = "[MountIslandFresh]";
        internal static readonly MountIslandFreshGate Gate = new MountIslandFreshGate();
        private static readonly MountIslandTransitionHistory Departures = new MountIslandTransitionHistory();
        private static readonly MountIslandRequestEntryTracker EntryTracker = new MountIslandRequestEntryTracker();
        private static readonly HashSet<string> LoggedKeys = new HashSet<string>(StringComparer.Ordinal);
        private static bool _departureEvidenceFailed;
        private static ulong _failedDepartureRoutine;
        private static ulong _lastBenignNoDepartureRoutine;

        internal static void BeginDeparture(object show)
        {
            _departureEvidenceFailed = false;
            _failedDepartureRoutine = 0UL;
            _lastBenignNoDepartureRoutine = 0UL;
            Departures.Begin(show);
            Gate.Revoke(); // next show also supersedes an already claimed generation frame.
            EntryTracker.Clear();
        }
        internal static void CancelDeparture(object show)
        {
            _departureEvidenceFailed = false;
            _failedDepartureRoutine = 0UL;
            _lastBenignNoDepartureRoutine = 0UL;
            Departures.Cancel(show);
        }

        // Existing Completed boundary only. Failed evidence must never block the native departure.
        internal static MountIslandDeparturePreimage CaptureDeparture(object show, object confirmation,
            object token, int targetLand, IntPtr campaign)
        {
            try
            {
                if (!TryReadRawOwnerIdentitySingle(out MountIslandOwnerIdentity before)
                    || before.CampaignPointer != (ulong)campaign.ToInt64()
                    || before.CurrentLand == targetLand || !ExtensionIslandRuntime.IsExtensionLand(before.HolderBiomeIndex, targetLand)
                    || GlobalSaveData.loaded.InChallenge || (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) || IslandSaveData.isSavingGame)
                    return null;
                if (!TryReadHistory(targetLand, out MountIslandHistoryView history))
                    return null;
                if (!TryReadRawOwnerIdentitySingle(out MountIslandOwnerIdentity after)
                    || !MountIslandOwnerIdentity.Matches(before, after)) return null;
                Log("departure preimage source=" + before.CurrentLand + " target=" + targetLand
                    + " slot=0x" + history.SlotPointer.ToString("X") + " rawPositive=" + history.AnyPositive
                    + " mapDays=" + history.MapDays.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                return Departures.Capture(show, confirmation, token, before, targetLand, history);
            }
            catch (Exception) { return null; }
        }

        internal static void PublishDeparture(MountIslandDeparturePreimage pre, object confirmation,
            object token, bool committedAndCurrent)
        {
            try
            {
                if (pre == null)
                {
                    _departureEvidenceFailed = true;
                    _failedDepartureRoutine = 0UL;
                    return;
                }
                bool ownerOk = TryReadRawOwnerIdentitySingle(out MountIslandOwnerIdentity source);
                bool published = Departures.Publish(pre, confirmation, token, source, committedAndCurrent && ownerOk);
                _departureEvidenceFailed = !published
                    && !(committedAndCurrent && ownerOk && pre.History.ReadsOk && pre.History.AnyPositive);
                _failedDepartureRoutine = 0UL;
                Log("departure proof published=" + published + " source=" + pre.Source.CurrentLand + " target=" + pre.TargetLand);
            }
            catch (Exception)
            {
                _departureEvidenceFailed = true;
                _failedDepartureRoutine = 0UL;
                if (pre != null) Departures.Cancel(pre.Show);
            }
        }

        internal static bool TryGetCurrentTransitionTime(CrossWorldMountRuntime.Frame frame, int land,
            out MountIslandCurrentTransitionTime time)
        {
            time = default;
            if (!IsGrantAuthorized(frame, land, out _)) return false;
            var operand = new MountIslandCurrentTransitionTime(frame, frame.FreshTicket, Gate);
            if (!operand.IsCurrent) return false;
            time = operand;
            Log("transition map time admitted for generation frame: source=" + frame.FreshTicket.TransitionProof.SourceLand
                    + " target=" + land + " epoch=" + frame.FreshTicket.TransitionProof.Epoch
                    + " routine=0x" + frame.FreshTicket.RoutinePointer.ToString("X")
                    + " issuedGen=" + frame.FreshTicket.IssuedGeneration);
            return true;
        }

        private enum FactKind
        {
            History = 0,
            SlotOnly = 1,
        }

        // ------------------------------------------------------------------ endpoint 侧

        /// <summary>
        /// prefix：唯一入口判定。PC0 初始化 seal；PC1 在同一 generation 首次进入时续用，restart/其他
        /// 则重读前像封印新代次；PC2 只 resume，绝不补 seal；closed/首见 PC2 拒绝。
        /// </summary>
        internal static bool OnLoadStart(LoadRoutine instance, long prefixGeneration,
            out long issuedGeneration, out string detail, out bool benignNoDeparture)
        {
            issuedGeneration = -1;
            detail = "unreadable";
            benignNoDeparture = false;
            try
            {
                if (instance == null) return false;
                if (!TryReadEntryInput(instance, out MountIslandRequestEntryInput input, out detail))
                {
                    // instance 请求字段读不了：本次 attempt 不可 fence（Unfenced → no-op）。
                    MountIslandRouteFence fence = EvaluateAttempt(instance, snapshotOk: false,
                        prefixGeneration: prefixGeneration);
                    MountIslandAdapterRouteFence.ApplyRevocation(Gate, fence);
                    return false;
                }

                // closed（-1）/未知 preState：拒绝且不 fence、不撤任何 current（重复 closed 无副作用）。
                if (input.PreState != 0 && input.PreState != 1 && input.PreState != 2)
                {
                    detail = "closed/unknown state " + input.PreState;
                    return false;
                }

                EntryTracker.ObserveGeneration(Gate.Generation);
                input.Entry1SeenForCurrentGeneration = EntryTracker.Entry1SeenFor(Gate.Generation);

                MountIslandRequestEntryAction action = MountIslandRequestEntryPolicy.Decide(input);
                switch (action)
                {
                    case MountIslandRequestEntryAction.SealInitial:
                        {
                            // state 0 = 新请求边界：撤旧 envelope/票据（R5 next-state0 语义）。
                            if (!TryBuildEnvelope(instance, out MountIslandRequestEnvelope envelope, out detail,
                                    out bool outOfExtensionScope, out benignNoDeparture))
                            {
                                if (Gate.Generation == prefixGeneration) Gate.Revoke();
                                EntryTracker.ObserveGeneration(Gate.Generation);
                                if (!outOfExtensionScope)
                                {
                                    string message = "state 0 envelope not sealed; this request stays Unknown: " + detail;
                                    if (benignNoDeparture) LogOnce("no-departure-" + input.PreState, message);
                                    else LogError(message);
                                }
                                return false;
                            }
                            if (!Gate.TrySealEnvelope(envelope))
                            {
                                EntryTracker.ObserveGeneration(Gate.Generation);
                                LogError("state 0 envelope failed seal validation: " + detail);
                                return false;
                            }
                            issuedGeneration = Gate.Generation;
                            EntryTracker.ObserveGeneration(issuedGeneration);
                            Log("state 0 envelope sealed (Started): routine=0x" + envelope.RoutinePointer.ToString("X")
                                + " campaignIndex=" + envelope.RequestCampaignIndex + " challenge=" + envelope.RequestChallengeId
                                + " land=" + envelope.RequestLand + " currentLand=" + envelope.Owner.CurrentLand
                                + " slot=0x" + envelope.PreSlotPointer.ToString("X")
                                + " prePositive=" + envelope.PreHistoryAnyPositive
                                + " issuedGen=" + issuedGeneration);
                            detail = "ok";
                            return true;
                        }

                    case MountIslandRequestEntryAction.ContinueAndMarkEntry1:
                        {
                            issuedGeneration = Gate.Generation;
                            EntryTracker.MarkEntry1(issuedGeneration);
                            detail = "ok";
                            return true;
                        }

                    case MountIslandRequestEntryAction.SealNewGeneration:
                        {
                            // PC1 合法复用/restart：在 Native 原执行之前读取当前前像并封印新代次。
                            if (!TryBuildEnvelope(instance, out MountIslandRequestEnvelope envelope, out detail,
                                    out bool outOfExtensionScope, out benignNoDeparture))
                            {
                                MountIslandRouteFence fence = EvaluateAttempt(instance, snapshotOk: true,
                                    prefixGeneration: prefixGeneration);
                                MountIslandAdapterRouteFence.ApplyRevocation(Gate, fence);
                                if (MountIslandAdapterRouteFence.CanRevoke(fence)) EntryTracker.Clear();
                                else EntryTracker.ObserveGeneration(Gate.Generation);
                                if (!outOfExtensionScope)
                                {
                                    string message = "state 1 new request envelope not sealed (fence=" + fence
                                        + ", preState=" + input.PreState + "): " + detail;
                                    if (benignNoDeparture) LogOnce("no-departure-" + input.PreState, message);
                                    else LogError(message);
                                }
                                return false;
                            }
                            if (!Gate.TrySealEnvelope(envelope))
                            {
                                // TrySealEnvelope 已在失败时 Revoke；这里只同步 tracker，不再二次撤。
                                EntryTracker.ObserveGeneration(Gate.Generation);
                                LogError("state 1 new request failed seal validation: " + detail);
                                return false;
                            }
                            issuedGeneration = Gate.Generation;
                            EntryTracker.MarkEntry1(issuedGeneration);
                            Log("state 1 data entry sealed new generation: routine=0x"
                                + envelope.RoutinePointer.ToString("X")
                                + " campaignIndex=" + envelope.RequestCampaignIndex
                                + " challenge=" + envelope.RequestChallengeId
                                + " land=" + envelope.RequestLand
                                + " slot=0x" + envelope.PreSlotPointer.ToString("X")
                                + " prePositive=" + envelope.PreHistoryAnyPositive
                                + " issuedGen=" + issuedGeneration);
                            detail = "ok";
                            return true;
                        }

                    case MountIslandRequestEntryAction.ResumeOnly:
                        {
                            issuedGeneration = Gate.Generation;
                            detail = "ok";
                            return true;
                        }

                    default:
                        {
                            MountIslandRouteFence fence = EvaluateAttempt(instance, snapshotOk: true,
                                prefixGeneration: prefixGeneration);
                            MountIslandAdapterRouteFence.ApplyRevocation(Gate, fence);
                            if (MountIslandAdapterRouteFence.CanRevoke(fence)) EntryTracker.Clear();
                            benignNoDeparture = input.PreState == 2 && fence == MountIslandRouteFence.NoEnvelope
                                && _lastBenignNoDepartureRoutine != 0UL && PointerOf(instance) == _lastBenignNoDepartureRoutine;
                            detail = "request entry rejected (preState=" + input.PreState + ", fence=" + fence + ")";
                            return false;
                        }
                }
            }
            catch (Exception e)
            {
                benignNoDeparture = false;
                _lastBenignNoDepartureRoutine = 0UL;
                detail = "load start read fault: " + e.GetType().Name;
                // 读 fault 的 attempt 不可 fence（Unfenced/NoEnvelope → no-op）；不凭空撤新 current。
                MountIslandRouteFence fence = EvaluateAttempt(instance, snapshotOk: false, prefixGeneration: prefixGeneration);
                MountIslandAdapterRouteFence.ApplyRevocation(Gate, fence);
                if (MountIslandAdapterRouteFence.CanRevoke(fence)) EntryTracker.Clear();
                return false;
            }
        }

        /// <summary>
        /// 构造入口策略输入：请求字段/指针读失败 → false（本 attempt Unfenced）；envelope 状态与
        /// 同 routine/同请求都由 live gate 精确比较，不使用上一轮的猜测值。
        /// </summary>
        private static bool TryReadEntryInput(LoadRoutine instance,
            out MountIslandRequestEntryInput input, out string detail)
        {
            input = default;
            detail = "entry unreadable";
            try
            {
#if MONO
                input.PreState = MonoStateMachineHelper.GetField<int>(instance, "<>1__state");
#else
                input.PreState = instance.__1__state;
#endif
                input.EnvelopeState = Gate.State;
                bool sealedNow = Gate.EnvelopeSealed;
                input.SameRoutine = sealedNow && Gate.Envelope.RoutinePointer == PointerOf(instance);
                input.SameRequest = input.SameRoutine
#if MONO
                    && Gate.Envelope.RequestCampaignIndex == MonoStateMachineHelper.GetField<int>(instance, "campaignIndex")
#else
                    && Gate.Envelope.RequestCampaignIndex == instance.campaignIndex
#endif
#if MONO
                    && Gate.Envelope.RequestChallengeId == MonoStateMachineHelper.GetField<int>(instance, "challengeId")
#else
                    && Gate.Envelope.RequestChallengeId == instance.challengeId
#endif
#if MONO
                    && Gate.Envelope.RequestLand == MonoStateMachineHelper.GetField<int>(instance, "land");
#else
                    && Gate.Envelope.RequestLand == instance.land;
#endif
                detail = "ok";
                return true;
            }
            catch (Exception e)
            {
                detail = "entry read fault: " + e.GetType().Name;
                return false;
            }
        }

        /// <summary>
        /// 构造一次 attempt 的 route fence（统一撤销策略；Observer 各 prefix/finalizer/error 入口共用）。
        /// instance/请求字段读取失败 → Unfenced（禁撤）；prefix 之后已发生新 seal/撤销 → Stale（禁撤）。
        /// </summary>
        private static MountIslandRouteFence EvaluateAttempt(LoadRoutine instance,
            bool snapshotOk, long prefixGeneration)
        {
            try
            {
                if (instance == null) return MountIslandRouteFence.Unfenced;
                bool sealedNow = Gate.EnvelopeSealed;
                MountIslandRequestEnvelope envelope = sealedNow ? Gate.Envelope : default;
                return MountIslandAdapterRouteFence.Evaluate(
                    sealedNow, envelope.RoutinePointer,
                    envelope.RequestCampaignIndex, envelope.RequestChallengeId, envelope.RequestLand,
                    attemptSnapshotOk: snapshotOk, attemptRoutine: PointerOf(instance),
#if MONO
                    attemptCampaignIndex: MonoStateMachineHelper.GetField<int>(instance, "campaignIndex"),
#else
                    attemptCampaignIndex: instance.campaignIndex,
#endif
#if MONO
                    attemptChallengeId: MonoStateMachineHelper.GetField<int>(instance, "challengeId"),
#else
                    attemptChallengeId: instance.challengeId,
#endif
#if MONO
                    attemptLand: MonoStateMachineHelper.GetField<int>(instance, "land"),
#else
                    attemptLand: instance.land,
#endif
                    attemptGeneration: prefixGeneration, liveGeneration: Gate.Generation);
            }
            catch (Exception)
            {
                return MountIslandRouteFence.Unfenced;
            }
        }

        /// <summary>finalizer 唯一完成点（无外层异常）：先 advance 判定，再按分支处理。</summary>
        internal static void OnFinalized(LoadRoutine instance, MoveNextObservation observation)
        {
            try
            {
                if (instance == null || observation == null) return;
                if (observation.PreState == -1)
                {
                    LogOnce("closed-repeat", "repeated closed (state -1) call ignored; current envelope untouched");
                    return;
                }

                int postState;
                bool postOk;
                try
                {
#if MONO
                    postState = MonoStateMachineHelper.GetField<int>(instance, "<>1__state");
#else
                    postState = instance.__1__state;
#endif
                    postOk = true;
                }
                catch (Exception)
                {
                    postState = -99;
                    postOk = false;
                }

                bool envelopeSealed = Gate.EnvelopeSealed && Gate.State != MountIslandEnvelopeState.Closed;
                bool sameRoutine = false;
                bool sameRequest = false;
                if (envelopeSealed)
                {
                    try
                    {
                        MountIslandRequestEnvelope envelope = Gate.Envelope;
                        sameRoutine = envelope.RoutinePointer == PointerOf(instance);
                        if (sameRoutine)
#if MONO
                            sameRequest = envelope.RequestCampaignIndex == MonoStateMachineHelper.GetField<int>(instance, "campaignIndex")
#else
                            sameRequest = envelope.RequestCampaignIndex == instance.campaignIndex
#endif
#if MONO
                                && envelope.RequestChallengeId == MonoStateMachineHelper.GetField<int>(instance, "challengeId")
#else
                                && envelope.RequestChallengeId == instance.challengeId
#endif
#if MONO
                                && envelope.RequestLand == MonoStateMachineHelper.GetField<int>(instance, "land");
#else
                                && envelope.RequestLand == instance.land;
#endif
                    }
                    catch (Exception)
                    {
                        sameRoutine = false;
                        sameRequest = false;
                    }
                }

                MountIslandAdvanceOutcome outcome = MountIslandAdvanceClassifier.Classify(new MountIslandAdvanceInput
                {
                    PreState = observation.PreState,
                    RunOriginal = observation.RunOriginal,
                    PostfixRan = observation.PostfixRan,
                    Result = observation.Result,
                    PostState = postOk ? postState : -99,
                    EnvelopeSealed = envelopeSealed,
                    SameRoutine = sameRoutine,
                    SameRequest = sameRequest,
                });

                if (outcome == MountIslandAdvanceOutcome.Ignore)
                {
                    LogOnce("advance-ignore", "advance Ignore: closed repeat call; no gate change");
                    return;
                }

                // 统一 route fence：仅属于当前 envelope 的 own/mutated attempt 才撤；
                // foreign/stale/unfenced/无 envelope 一律 no-op（外来调用不毁另一新请求）。
                MountIslandRouteFence fence = EvaluateAttempt(instance, snapshotOk: observation.SnapshotReadOk,
                    prefixGeneration: observation.PrefixGeneration);

                if (outcome == MountIslandAdvanceOutcome.Continue)
                {
                    LogOnce("advance-yield-" + observation.PreState,
                        "advance Continue: normal yield (postState=" + postState + "); Started preserved, flags not read");
                    return;
                }
                if (outcome == MountIslandAdvanceOutcome.Abort)
                {
                    MountIslandAdapterRouteFence.ApplyRevocation(Gate, fence);
                    if (MountIslandAdapterRouteFence.CanRevoke(fence)) EntryTracker.Clear();
                    string message = "advance Abort (mutated/skipped/invalid postState/no envelope; preState="
                        + observation.PreState + " postState=" + (postOk ? postState.ToString() : "read-fault")
                        + " fence=" + fence + ")";
                    if (fence == MountIslandRouteFence.NoEnvelope && observation.SnapshotReadOk && postOk && observation.BenignNoDeparture)
                        LogOnce("abort-no-departure-" + observation.PreState, message);
                    else if (fence != MountIslandRouteFence.NoEnvelope || !observation.SnapshotReadOk || !postOk
                        || (observation.RequestChallengeId == 0 && ExtensionIslandRuntime.IsExtensionLand(ExtensionIslandRuntime.CurrentBiomeIndex, observation.RequestLand)))
                        LogError(message);
                    return;
                }

                // Terminal：flags 读取前必须先通过 snapshot + Terminal + OwnCurrent。Stale/Foreign/
                // Unfenced 只记录，不读 flags、不发布、不撤新 current；不能再用 live generation 重建
                // attempt stamp 把旧 N 洗成新 N+1。
                if (!MountIslandTerminalReadGate.IsAuthorized(outcome, fence, observation.SnapshotReadOk,
                        observation.EnvelopeSealed))
                {
                    LogError("terminal attempt not authorized (fence=" + fence
                        + ", preState=" + observation.PreState + ", snapshotOk=" + observation.SnapshotReadOk
                        + ", entryAuthorized=" + observation.EnvelopeSealed
                        + "); flags not read, no publish, current preserved");
                    return;
                }
                CompleteTerminal(instance, observation, outcome, fence);
            }
            catch (Exception e)
            {
                MountIslandRouteFence fence = EvaluateAttempt(instance, snapshotOk: observation != null && observation.SnapshotReadOk,
                    prefixGeneration: observation != null ? observation.PrefixGeneration : -1);
                MountIslandAdapterRouteFence.ApplyRevocation(Gate, fence);
                if (MountIslandAdapterRouteFence.CanRevoke(fence)) EntryTracker.Clear();
                LogError("finalized observation failed (fence=" + fence + "): " + e.GetType().Name + " " + e.Message);
            }
        }

        private static void CompleteTerminal(LoadRoutine instance, MoveNextObservation observation,
            MountIslandAdvanceOutcome outcome, MountIslandRouteFence fence)
        {
            // 非当前 Started envelope：连 flags 都不读（已完成/已转交/已关闭请求的候选保持不动）。
            if (Gate.State != MountIslandEnvelopeState.Started || !Gate.EnvelopeSealed)
            {
                LogOnce("terminal-not-started", "terminal missing-data-capable call but envelope is not Started; no flags read, no publish");
                return;
            }

            // 1) 在 flags 之前固定本 attempt 的 envelope 和 issued generation；live 只做一致性检查，
            //    漂移时绝不拿新 live 重建 expected。
            MountIslandRequestEnvelope envelope = Gate.Envelope;
            long expectedGeneration = observation.PrefixGeneration;
            if (expectedGeneration < 0 || expectedGeneration != Gate.Generation)
            {
                RevokeTerminalScope(instance, observation);
                LogError("terminal expected generation unavailable/mismatched (prefix=" + expectedGeneration
                    + ", live=" + Gate.Generation + "); flags not read, current preserved");
                return;
            }
            MountIslandObservationStamp expected = NewOwnerStamp(envelope.Owner, envelope.RoutinePointer,
                envelope.RequestCampaignIndex, envelope.RequestChallengeId, envelope.RequestLand, expectedGeneration);

            // 2) flags 之前闭合 request/owner/stamp。
            if (!TryReadInstanceStamp(instance, out MountIslandObservationStamp before, out string beforeReason)
                || !MountIslandStampMatch.Matches(before, expected))
            {
                RevokeTerminalScope(instance, observation);
                LogError("terminal before-flags stamp mismatch (live gen="
                    + (beforeReason == "ok" ? before.Generation.ToString() : beforeReason)
                    + ", expected=" + expectedGeneration + "); flags not read");
                return;
            }

            // 3) 现在才读 flags。
            int flags;
            bool flagsReadOk = MountIslandTerminalReadGate.TryReadFlags(outcome, fence,
                observation.SnapshotReadOk, observation.EnvelopeSealed,
                new MountIslandNativeResultReader(instance), out flags, out string flagsReason);

            // 4) 立刻闭合 after：必须与 before/expected 一致；读取期间任何漂移都丢弃 flags。
            if (!TryReadInstanceStamp(instance, out MountIslandObservationStamp afterFlags, out string afterFlagsReason)
                || !MountIslandStampMatch.Matches(before, afterFlags)
                || !MountIslandStampMatch.Matches(afterFlags, expected))
            {
                RevokeTerminalScope(instance, observation);
                LogError("terminal after-flags stamp mismatch (live gen=" + afterFlags.Generation
                    + " vs " + before.Generation + ", " + afterFlagsReason + "); flags not trusted");
                return;
            }

            // 5) flags 闭合后才分类。
            var completion = new MountIslandLoadCompletion
            {
                FlagsReadOk = flagsReadOk,
                RawFlags = flags,
                ActiveResume = observation.PreState == 1 || observation.PreState == 2,
                RunOriginal = observation.RunOriginal,
                CompletedNormally = observation.PostfixRan && !observation.Result,
                PostState = observation.PreState == 1 || observation.PreState == 2 ? -1 : 0,
            };
            MountIslandCompletionClass classification = MountIslandCompletionClassifier.Classify(completion);
            if (classification != MountIslandCompletionClass.MissingData)
            {
                RevokeTerminalScope(instance, observation);
                LogOnce("closed-terminal-" + observation.PreState + "-" + (flagsReadOk ? flags : -1),
                    "terminal classified " + classification + " (flags="
                    + (flagsReadOk ? "0x" + flags.ToString("X") : "unreadable")
                    + ", reason=" + flagsReason + "); active request revoked, no fresh candidate");
                return;
            }

            // 6) 原有 history 闭合：一次 history → after stamp，仍与 before/expected 闭合。
            if (!TryReadHistory(envelope.RequestLand, out MountIslandHistoryView post))
            {
                RevokeTerminalScope(instance, observation);
                LogError("terminal history unreadable; active request revoked, no candidate");
                return;
            }
            if (!TryReadInstanceStamp(instance, out MountIslandObservationStamp after, out string afterReason)
                || !MountIslandStampMatch.Matches(before, after)
                || !MountIslandStampMatch.Matches(after, expected))
            {
                RevokeTerminalScope(instance, observation);
                LogError("terminal after-history stamp mismatch (live gen=" + after.Generation
                    + " vs " + before.Generation + ", " + afterReason + "); no candidate");
                return;
            }

            if (envelope.PreHistoryAnyPositive || !envelope.TransitionProof.AllowsHistory(post))
            {
                RevokeTerminalScope(instance, observation);
                Log("terminal revoked: prior/post generation evidence present (pre="
                    + envelope.PreHistoryAnyPositive + " post=" + post.AnyPositive + ")");
                return;
            }
            if (envelope.PreSlotPointer != 0UL && post.SlotPointer != envelope.PreSlotPointer)
            {
                RevokeTerminalScope(instance, observation);
                LogError("terminal revoked: target raw slot unexpectedly replaced (pre=0x"
                    + envelope.PreSlotPointer.ToString("X") + " post=0x" + post.SlotPointer.ToString("X") + ")");
                return;
            }
            if (post.SlotPointer == 0UL)
            {
                RevokeTerminalScope(instance, observation);
                Log("terminal MissingData with zero post slot stays Unknown (no wildcard)");
                return;
            }

            var draft = new MountIslandTicketDraft
            {
                CompletionClass = classification,
                RawFlags = flags,
                Owner = after.Owner,
                RoutinePointer = envelope.RoutinePointer,
                RequestCampaignIndex = envelope.RequestCampaignIndex,
                RequestChallengeId = envelope.RequestChallengeId,
                RequestLand = envelope.RequestLand,
                HistoryReadsOk = post.ReadsOk,
                HistoryAnyPositive = !envelope.TransitionProof.AllowsHistory(post),
                TransitionProof = envelope.TransitionProof,
                SlotPointer = post.SlotPointer,
            };
            if (Gate.TryPublish(draft))
                Log("native missing-record fresh candidate captured (CompletedOnce): " + DescribeDraft(draft));
            else
            {
                RevokeTerminalScope(instance, observation);
                LogOnce("publish-rejected-" + envelope.RequestLand,
                    "terminal MissingData did not publish (gen=" + Gate.Generation + "); active request revoked");
            }
        }

                /// <summary>
        /// terminal 分支统一撤销：按本 attempt 的 issued generation 与当前 live 代次评估 route fence
        /// （foreign/stale/unfenced 一律 no-op；own-current negative/success 撤本自己，不产生 fresh）。
        /// </summary>
        private static void RevokeTerminalScope(LoadRoutine instance, MoveNextObservation observation)
        {
            MountIslandRouteFence fence = EvaluateAttempt(instance,
                snapshotOk: observation != null && observation.SnapshotReadOk,
                prefixGeneration: observation != null ? observation.PrefixGeneration : -1);
            MountIslandAdapterRouteFence.ApplyRevocation(Gate, fence);
            if (MountIslandAdapterRouteFence.CanRevoke(fence)) EntryTracker.Clear();
        }

internal static void OnAborted(LoadRoutine instance, MoveNextObservation observation, Exception exception)
        {
            MountIslandRouteFence fence = EvaluateAttempt(instance,
                snapshotOk: observation != null && observation.SnapshotReadOk,
                prefixGeneration: observation != null ? observation.PrefixGeneration : -1);
            MountIslandAdapterRouteFence.ApplyRevocation(Gate, fence);
            if (MountIslandAdapterRouteFence.CanRevoke(fence))
            {
                EntryTracker.Clear();
                LogError("TryLoad MoveNext threw (" + exception.GetType().Name + "); fenced revocation applied (fence=" + fence + ")");
            }
            else
                LogError("TryLoad MoveNext threw (" + exception.GetType().Name + "); attempt not fenced (fence=" + fence
                    + "); new current request preserved, this attempt produces no fresh");
        }

        // ------------------------------------------------------------------ frame 侧

        /// <summary>GetBlocks/Clone/Close 的 ticket 来源段：Usable + 代次 + land，sticky。</summary>
        private static bool TryBeginTicketPath(CrossWorldMountRuntime.Frame frame, int land, out MountIslandFrameTicket ticket, out string reason)
        {
            ticket = frame != null ? frame.FreshTicket : null;
            reason = "no fresh candidate ticket for this frame";
            if (ticket == null) return false;
            if (!ticket.BelongsToFrame(frame)) { ticket.InvalidateAgainst(Gate); reason = "ticket belongs to another generation frame"; return false; }
            if (!ticket.Usable) { reason = "ticket consumed/invalidated (sticky)"; return false; }
            if (ticket.IssuedGeneration != Gate.Generation)
            {
                ticket.InvalidateAgainst(Gate);
                reason = "ticket generation superseded";
                return false;
            }
            if (land >= 0 && land != ticket.RequestLand)
            {
                ticket.InvalidateAgainst(Gate);
                reason = "ticket land mismatch (ticket=" + ticket.RequestLand + " request=" + land + ")";
                return false;
            }
            return true;
        }

        /// <summary>GenerateInternal prefix 的 claim：stamp 闭合 + 五条件，失败撤销，成功单次转交。</summary>
        internal static MountIslandFrameTicket ClaimForFrame(CrossWorldMountRuntime.Frame frame)
        {
            try
            {
                if (frame == null || frame.Config == null) return null;
                if (!Gate.TryPeekPending(out MountIslandTicketDraft draft))
                {
                    LogOnce("claim-none", "no pending fresh candidate at generation open (frame holds Unknown)");
                    return null;
                }

                MountIslandObservationStamp expected = NewOwnerStamp(draft.Owner, draft.RoutinePointer,
                    draft.RequestCampaignIndex, draft.RequestChallengeId, draft.RequestLand, draft.IssuedGeneration);
                bool factsOk = TryReadStampedFacts(frame.Config, draft.RequestLand, expected, FactKind.History,
                    out MountIslandHistoryView history, out ulong slotPointer, out bool ownedConfig, out string factsReason);
                bool generationMatches = draft.IssuedGeneration == Gate.Generation;
                bool targetLevelCaptured = frame.TargetLevelPointer != 0UL;
                bool slotPolicyOk = factsOk && history.ReadsOk && draft.TransitionProof != null && draft.TransitionProof.AllowsHistory(history)
                    && draft.SlotPointer != 0UL && slotPointer == draft.SlotPointer;

                if (!factsOk
                    || !MountIslandClaimEvaluator.Evaluate(draft, generationMatches, identityMatches: true,
                        ownedConfigConfirmed: ownedConfig, targetLevelCaptured: targetLevelCaptured, slotPolicyOk: slotPolicyOk))
                {
                    RevokeDraftScope(draft);
                    LogError("pending fresh candidate dropped at claim (generation=" + generationMatches
                        + " ownedConfig=" + ownedConfig + " targetLevel=" + targetLevelCaptured
                        + " slot=" + slotPolicyOk + " facts=" + factsOk + " [" + factsReason + "]); active request revoked");
                    return null;
                }
                if (draft.IssuedGeneration != Gate.Generation)   // take 前再核 live 代次
                {
                    LogError("pending fresh candidate dropped: generation changed immediately before take (newer gate preserved)");
                    return null;
                }

                MountIslandFrameTicket ticket = Gate.TakeFrameTicket();
                if (ticket != null)
                {
                    if (!ticket.BindFrame(frame)) { ticket.InvalidateAgainst(Gate); return null; }
                    // 只清理本 ticket 代次的 tracker；更新的请求可能已经建立自己的入口标记。
                    if (EntryTracker.Generation == ticket.IssuedGeneration) EntryTracker.Clear();
                    Log("fresh candidate transferred to generation frame (Transferred): " + ticket.Describe());
                }
                return ticket;
            }
            catch (Exception e)
            {
                LogError("claim failed: " + e.GetType().Name + " " + e.Message);
                return null;
            }
        }

        /// <summary>claim 拒绝的撤销只作用于仍属该 draft 代次的请求，绝不误撤已出现的新 gate。</summary>
        private static void RevokeDraftScope(MountIslandTicketDraft draft)
        {
            if (draft.IssuedGeneration == Gate.Generation)
            {
                Gate.Revoke();
                EntryTracker.Clear();
            }
        }

        /// <summary>GetBlocks 授权复核（读已存在历史反证）。任何 unknown/拒绝 → sticky 失效。</summary>
        internal static bool IsGrantAuthorized(CrossWorldMountRuntime.Frame frame, int land, out string reason)
        {
            return Recheck(frame, land, frame != null && frame.TargetLevelPointer != 0UL, out reason);
        }

        /// <summary>CloneInto 放置记录前的复核（含目标 Level 指针精确匹配）。</summary>
        internal static bool IsPlacementAuthorized(CrossWorldMountRuntime.Frame frame, Level level, out string reason)
        {
            return Recheck(frame, -1, frame != null && frame.TargetLevelPointer != 0UL
                && PointerOf(level) == frame.TargetLevelPointer, out reason);
        }

        /// <summary>Close 的**一次** batch fresh 复核（在任何本帧 marker 写入之前）。</summary>
        internal static bool BeginCommitBatch(CrossWorldMountRuntime.Frame frame, out string reason)
        {
            return Recheck(frame, -1, frame != null && frame.LevelPointer != 0UL
                && frame.LevelPointer == frame.TargetLevelPointer, out reason);
        }

        /// <summary>GetBlocks/Clone/Close 通用复核：stamp 闭合 + 单次 history；拒绝即 sticky。</summary>
        private static bool Recheck(CrossWorldMountRuntime.Frame frame, int land, bool levelMatches, out string reason)
        {
            if (!TryBeginTicketPath(frame, land, out MountIslandFrameTicket ticket, out reason)) return false;
            try
            {
                MountIslandObservationStamp expected = NewOwnerStamp(ticket.Owner, ticket.RoutinePointer,
                    ticket.RequestCampaignIndex, ticket.RequestChallengeId, ticket.RequestLand, ticket.IssuedGeneration);
                if (!TryReadStampedFacts(frame.Config, ticket.RequestLand, expected, FactKind.History,
                        out MountIslandHistoryView history, out ulong slotPointer, out bool ownedConfig, out string factsReason))
                {
                    ticket.InvalidateAgainst(Gate);
                    reason = "stamped facts unavailable: " + factsReason;
                    return false;
                }

                bool slotMatches = ticket.SlotPointer != 0UL && slotPointer == ticket.SlotPointer;
                bool configMatches = frame.Config != null && frame.ConfigPointer != 0UL;
                bool generationMatches = ticket.IssuedGeneration == Gate.Generation;   // live（facts 之后）
                MountIslandGrantAdmission admission = MountIslandGrantAdmissionEvaluator.EvaluateFrameRecheck(
                    ticket, generationMatches: generationMatches, ownerMatches: true, levelMatches: levelMatches,
                    configMatches: configMatches, ownedConfigConfirmed: ownedConfig,
                    historyReadsOk: history.ReadsOk, historyAnyPositive: ticket.TransitionProof == null || !ticket.TransitionProof.AllowsHistory(history), slotMatches: slotMatches);

                if (admission != MountIslandGrantAdmission.Fresh)
                {
                    ticket.InvalidateAgainst(Gate);
                    reason = "fresh recheck denied (admission=" + admission
                        + ", slotMatches=" + slotMatches + ", ownedConfig=" + ownedConfig
                        + ", generationMatches=" + generationMatches
                        + ", historyReadsOk=" + history.ReadsOk
                        + (history.ReadsOk ? ", historyPositive=" + history.AnyPositive : "")
                        + ", levelMatches=" + levelMatches + ")";
                    return false;
                }
                if (ticket.IssuedGeneration != Gate.Generation)
                {
                    ticket.InvalidateAgainst(Gate);
                    reason = "generation changed immediately before confirm";
                    return false;
                }

                reason = "fresh candidate confirmed (" + ticket.Describe() + ", slot=0x" + slotPointer.ToString("X") + ")";
                return true;
            }
            catch (Exception e)
            {
                ticket.InvalidateAgainst(Gate);
                reason = "recheck failed (sticky): " + e.GetType().Name + " " + e.Message;
                return false;
            }
        }

        /// <summary>
        /// 提交批量逐条 binding：stamp 闭合的 slot 指针 + config 事实（**不读 history**），
        /// 本帧 own marker 写入不影响判定；任何拒绝 sticky 失效。
        /// </summary>
        internal static bool IsCommitBindingAuthorized(CrossWorldMountRuntime.Frame frame, int land, out string reason)
        {
            if (!TryBeginTicketPath(frame, land, out MountIslandFrameTicket ticket, out reason)) return false;
            try
            {
                MountIslandObservationStamp expected = NewOwnerStamp(ticket.Owner, ticket.RoutinePointer,
                    ticket.RequestCampaignIndex, ticket.RequestChallengeId, ticket.RequestLand, ticket.IssuedGeneration);
                if (!TryReadStampedFacts(frame.Config, ticket.RequestLand, expected, FactKind.SlotOnly,
                        out _, out ulong slotNow, out bool ownedConfig, out string factsReason))
                {
                    ticket.InvalidateAgainst(Gate);
                    reason = "stamped slot/config facts unavailable: " + factsReason;
                    return false;
                }

                if (frame.LevelPointer == 0UL || frame.LevelPointer != frame.TargetLevelPointer)
                {
                    ticket.InvalidateAgainst(Gate);
                    reason = "target level identity mismatch";
                    return false;
                }
                if (frame.Config == null || frame.ConfigPointer == 0UL || !ownedConfig)
                {
                    ticket.InvalidateAgainst(Gate);
                    reason = "target config is not the exact private owned config";
                    return false;
                }
                if (ticket.SlotPointer == 0UL || slotNow != ticket.SlotPointer)
                {
                    ticket.InvalidateAgainst(Gate);
                    reason = "frozen slot pointer replaced/missing at commit binding";
                    return false;
                }
                if (ticket.IssuedGeneration != Gate.Generation)   // binding ok 前再核 live 代次
                {
                    ticket.InvalidateAgainst(Gate);
                    reason = "generation changed immediately before binding confirm";
                    return false;
                }
                reason = "binding ok (" + ticket.Describe() + ")";
                return true;
            }
            catch (Exception e)
            {
                ticket.InvalidateAgainst(Gate);
                reason = "commit binding failed (sticky): " + e.GetType().Name + " " + e.Message;
                return false;
            }
        }

        /// <summary>批量写入之后的 owner/land 终核（不回溯已写 marker；失败 sticky）。</summary>
        internal static bool EndCommitBatch(CrossWorldMountRuntime.Frame frame, out string reason)
        {
            reason = "unknown";
            try
            {
                MountIslandFrameTicket ticket = frame != null ? frame.FreshTicket : null;
                if (ticket == null) { reason = "no ticket"; return true; }
                if (TryReadOwnerIdentitySingle(ticket.RequestLand, out MountIslandOwnerIdentity now)
                    && MountIslandOwnerIdentity.Matches(ticket.Owner, now))
                {
                    reason = "ok";
                    return true;
                }
                ticket.InvalidateAgainst(Gate);
                reason = "owner/currentLand changed during marker batch (already-written markers cannot be reverted)";
                return false;
            }
            catch (Exception e)
            {
                reason = e.GetType().Name;
                return false;
            }
        }

        internal static void OnFrameClosed(CrossWorldMountRuntime.Frame frame)
        {
            try
            {
                MountIslandFrameTicket ticket = frame != null ? frame.FreshTicket : null;
                if (ticket == null) return;
                // 旧 frame 关闭不得清掉更新请求的入口标记：只清理同一代次。
                if (EntryTracker.Generation == ticket.IssuedGeneration) EntryTracker.Clear();
                ticket.Consume();
                LogOnce("frame-closed-" + ticket.RequestLand,
                    "frame closed; fresh candidate ticket consumed/discarded (land=" + ticket.RequestLand + ")");
            }
            catch (Exception)
            {
            }
        }

        // ------------------------------------------------------------------ stamp 闭合 / typed 读取

        private static bool TryReadStampedFacts(LevelConfig config, int land, MountIslandObservationStamp expected,
            FactKind kind, out MountIslandHistoryView history, out ulong slotPointer, out bool ownedConfig, out string reason)
        {
            history = default;
            slotPointer = 0UL;
            ownedConfig = false;
            reason = "unknown";

            if (!TryReadOwnerStamp(land, expected.RoutinePointer, expected.RequestCampaignIndex,
                    expected.RequestChallengeId, out MountIslandObservationStamp before, out string beforeReason))
            {
                reason = "before stamp: " + beforeReason;
                return false;
            }
            if (!MountIslandStampMatch.Matches(before, expected))
            {
                reason = "before stamp != expected (owner/request/holder/gen; live gen=" + before.Generation
                    + " expected=" + expected.Generation + ")";
                return false;
            }

            // 唯一一次 facts 读取（history 或 slot 指针）+ config 事实，随后立即 after stamp（再次 live gen）。
            if (kind == FactKind.History)
            {
                if (!TryReadHistory(land, out history)) { reason = "history unreadable"; return false; }
                slotPointer = history.SlotPointer;
            }
            else
            {
                if (!TryReadSlotPointerOnly(land, out slotPointer)) { reason = "slot pointer unreadable"; return false; }
            }
            ownedConfig = ExtensionIslandRuntime.IsOwnedConfig(config, land);

            if (!TryReadOwnerStamp(land, expected.RoutinePointer, expected.RequestCampaignIndex,
                    expected.RequestChallengeId, out MountIslandObservationStamp after, out string afterReason))
            {
                reason = "after stamp: " + afterReason;
                return false;
            }
            if (!MountIslandStampMatch.Matches(before, after))
            {
                reason = "stamp changed across facts read (live gen=" + after.Generation + " vs " + before.Generation
                    + "; holder/global/selected/currentLand/container)";
                return false;
            }
            if (after.Generation != expected.Generation)
            {
                reason = "generation changed across facts read (live=" + after.Generation
                    + " expected=" + expected.Generation + ")";
                return false;
            }
            reason = "ok";
            return true;
        }

        private static MountIslandObservationStamp NewOwnerStamp(MountIslandOwnerIdentity owner, ulong routine,
            int campaignIndex, int challengeId, int land, long generation)
        {
            return new MountIslandObservationStamp
            {
                Owner = owner,
                RoutinePointer = routine,
                RequestCampaignIndex = campaignIndex,
                RequestChallengeId = challengeId,
                RequestLand = land,
                Generation = generation,
            };
        }

        /// <summary>
        /// 单次 owner 读 + 传入 immutable fields 组成 stamp；**generation 取 live Gate.Generation**
        /// （绝不回填 expected 值），因此 facts 读取期间的新 seal/撤销会体现在 after stamp 上。
        /// </summary>
        private static bool TryReadOwnerStamp(int land, ulong routine, int campaignIndex, int challengeId,
            out MountIslandObservationStamp stamp, out string reason)
        {
            stamp = default;
            reason = "owner unreadable";
            if (!TryReadOwnerIdentitySingle(land, out MountIslandOwnerIdentity owner)) return false;
            stamp = NewOwnerStamp(owner, routine, campaignIndex, challengeId, land, Gate.Generation);
            reason = "ok";
            return true;
        }

        /// <summary>completion 用：读实例请求 immutable + owner + **live Gate.Generation** 组成 stamp。</summary>
        private static bool TryReadInstanceStamp(LoadRoutine instance,
            out MountIslandObservationStamp stamp, out string reason)
        {
            stamp = default;
            reason = "instance stamp unreadable";
            try
            {
#if MONO
                int campaignIndex = MonoStateMachineHelper.GetField<int>(instance, "campaignIndex");
#else
                int campaignIndex = instance.campaignIndex;
#endif
#if MONO
                int challengeId = MonoStateMachineHelper.GetField<int>(instance, "challengeId");
#else
                int challengeId = instance.challengeId;
#endif
#if MONO
                int land = MonoStateMachineHelper.GetField<int>(instance, "land");
#else
                int land = instance.land;
#endif
                if (!TryReadOwnerIdentitySingle(land, out MountIslandOwnerIdentity owner)) return false;
                stamp = NewOwnerStamp(owner, PointerOf(instance), campaignIndex, challengeId, land, Gate.Generation);
                reason = "ok";
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryBuildEnvelope(LoadRoutine instance,
            out MountIslandRequestEnvelope envelope, out string detail, out bool outOfExtensionScope, out bool benignNoDeparture)
        {
            envelope = default;
            detail = "unreadable";
            outOfExtensionScope = false;
            benignNoDeparture = false;
            _lastBenignNoDepartureRoutine = 0UL;
            // Spend at entry even if a getter faults or this request fails scope. A retry cannot reacquire it.
            MountIslandDeparturePreimage departure = Departures.TakePending();
            try
            {
#if MONO
                int campaignIndex = MonoStateMachineHelper.GetField<int>(instance, "campaignIndex");
#else
                int campaignIndex = instance.campaignIndex;
#endif
#if MONO
                int challengeId = MonoStateMachineHelper.GetField<int>(instance, "challengeId");
#else
                int challengeId = instance.challengeId;
#endif
#if MONO
                int land = MonoStateMachineHelper.GetField<int>(instance, "land");
#else
                int land = instance.land;
#endif
                if (challengeId != 0) { detail = "challenge != 0"; outOfExtensionScope = true; return false; }
                if (!ExtensionIslandRuntime.IsExtensionLand(ExtensionIslandRuntime.CurrentBiomeIndex, land)) { detail = "not extension land " + land; outOfExtensionScope = true; return false; }
                GlobalSaveData global = GlobalSaveData.loaded;
                if (global == null) { detail = "loaded global missing"; return false; }
                if (global.InChallenge) { detail = "in-challenge"; return false; }
                if (NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth) { detail = "online-client"; return false; }
                if (IslandSaveData.isSavingGame) { detail = "isSavingGame"; return false; }

                // stamp 闭合：before → 一次 history（前像）→ after（两侧都读 live generation）。
                ulong routine = PointerOf(instance);
                if (!TryReadOwnerStamp(land, routine, campaignIndex, challengeId, out MountIslandObservationStamp before, out string beforeReason))
                {
                    detail = "owner identity unreadable (" + beforeReason + ")";
                    return false;
                }
                if (!TryReadHistory(land, out MountIslandHistoryView pre)) { detail = "pre history unreadable"; return false; }
                if (!TryReadOwnerStamp(land, routine, campaignIndex, challengeId, out MountIslandObservationStamp after, out string afterReason)
                    || !MountIslandStampMatch.Matches(before, after))
                {
                    detail = "stamp changed during pre-image read (live gen=" + after.Generation
                        + " vs " + before.Generation + ")";
                    return false;
                }
                MountIslandOwnerIdentity owner = after.Owner;
                if (owner.SelectedCampaignIndex != campaignIndex) { detail = "request campaignIndex != raw selected index"; return false; }
                if (!ExtensionIslandRuntime.IsExtensionLand(owner.HolderBiomeIndex, land)) { detail = "unsupported extension land for owner biome"; return false; }

                // The route is now closed. One departure can bind only this routine and next gate generation.
                if (_departureEvidenceFailed)
                {
                    _departureEvidenceFailed = false;
                    _failedDepartureRoutine = routine;
                }
                if (!Departures.TryBindTaken(departure, owner, land, routine, Gate.Generation + 1, pre,
                    out MountIslandTransitionProof transition))
                {
                    bool isFailedDeparture = routine != 0UL && routine == _failedDepartureRoutine;
                    benignNoDeparture = departure == null && !isFailedDeparture && routine != 0UL;
                    if (benignNoDeparture) _lastBenignNoDepartureRoutine = routine;
                    detail = "no usable departure preimage (Unknown)";
                    return false;
                }

                _failedDepartureRoutine = 0UL;
                Log("transition proof bound: source=" + transition.SourceLand + " target=" + land
                    + " epoch=" + transition.Epoch + " routine=0x" + routine.ToString("X")
                    + " issuedGen=" + (Gate.Generation + 1) + " rawEntryPositive=" + pre.AnyPositive
                    + " effectivePositive=" + !transition.AllowsHistory(pre));
                envelope = new MountIslandRequestEnvelope
                {
                    ScopeOk = true,
                    RoutinePointer = routine,
                    RequestCampaignIndex = campaignIndex,
                    RequestChallengeId = challengeId,
                    RequestLand = land,
                    Owner = owner,
                    PreSlotPresent = pre.SlotPresent,
                    PreSlotPointer = pre.SlotPointer,
                    PreHistoryReadsOk = pre.ReadsOk,
                    PreHistoryAnyPositive = !transition.AllowsHistory(pre),
                    TransitionProof = transition,
                };
                detail = "ok";
                return true;
            }
            catch (Exception e)
            {
                detail = "envelope read fault: " + e.GetType().Name;
                return false;
            }
        }

        /// <summary>单次 owner 读（真实 <c>campaign.CurrentLand</c> 必须 == 请求 land，不回填参数）。</summary>
        private static bool TryReadOwnerIdentitySingle(int land, out MountIslandOwnerIdentity identity)
        {
            identity = default;
            return land >= 0 && TryReadRawOwnerIdentitySingle(out identity) && identity.CurrentLand == land;
        }

        private static bool TryReadRawOwnerIdentitySingle(out MountIslandOwnerIdentity identity)
        {
            identity = default;
            try
            {
                // runtime 已发布 raw owner helper（无 GetCurrentCampaign fallback）：
                //   ExtensionIslandRuntime.TryResolveRawOwner(out GlobalSaveData global, out int selectedIndex, out CampaignSaveData owner)
                if (!ExtensionIslandRuntime.TryResolveRawOwner(out GlobalSaveData global, out int selected, out CampaignSaveData current))
                    return false;

                CampaignSaveData.ReignInfo reign = current.currentReign;
                Il2CppSystem.Collections.Generic.List<CampaignSaveData.LandMapData> landData =
#if MONO
                    reign.landData;
#else
                    reign != null ? reign.landData : null;
#endif
                Il2CppSystem.Collections.Generic.List<IslandSaveData> islands = current._islands;
                BiomeHolder holder = BiomeHolder.Inst;

                identity = new MountIslandOwnerIdentity
                {
                    GlobalPointer = PointerOf(global),
                    SelectedCampaignIndex = selected,
                    CampaignPointer = PointerOf(current),
                    ReignIndex = current.reign,
                    LandDataPointer = landData != null ? CrossWorldMountDependencies.PointerOfList(landData) : 0UL,
                    IslandsPointer = PointerOf(islands),
                    HolderInstancePointer = PointerOf(holder),
                    HolderBiomeIndex = holder != null ? holder.BiomeIndex : -1,
                    CurrentLand = current.CurrentLand,
                };
                return identity.IsComplete;
            }
            catch (Exception e)
            {
                LogOnce("identity-" + e.GetType().Name, "owner identity read failed: " + e.Message);
                identity = default;
                return false;
            }
        }

        /// <summary>
        /// raw <c>_islands</c> 槽只读（不 GetIsland）；结构/played 不可读 → false（unknown）。
        /// 单次读取同时产生 transition 判定所需 non-map 正证与 mapDays，不增加 native getter。
        /// </summary>
        private static bool TryReadHistory(int land, out MountIslandHistoryView view)
        {
            view = default;
            try
            {
                if (land < 0) return false;
                CampaignSaveData campaign = CampaignSaveData.current;
                if (campaign == null) return false;
                Il2CppSystem.Collections.Generic.List<IslandSaveData> islands = campaign._islands;
                if (islands == null) return false;
                Il2CppSystem.Collections.Generic.List<int> visited = campaign.visitedIslands;
                if (visited == null) return false;
                CampaignSaveData.ReignInfo reign = campaign.currentReign;
#if !MONO
                if (reign == null) return false;
#endif
                Il2CppSystem.Collections.Generic.List<CampaignSaveData.LandMapData> landData = reign.landData;
                if (landData == null) return false;

                bool slotPresent = false;
                bool anyPositive = false;
                bool nonMapPositive = false;
                double observedMapDays = 0d;
                ulong slotPointer = 0UL;
                int islandsCount = islands.Count;
                if (land < islandsCount)
                {
                    IslandSaveData slot = islands[land];
                    if (slot != null)
                    {
                        slotPresent = true;
                        slotPointer = PointerOf(slot);

                        double playDays = slot.playTimeDays;
                        double lastPlayed = slot.lastPlayedTimeDays;
                        if (BadDays(playDays) || BadDays(lastPlayed)) return false;
                        if (playDays > 0d || lastPlayed > 0d) anyPositive = nonMapPositive = true;

                        Il2CppSystem.Collections.Generic.List<IslandSaveData.ObjectData> objects = slot.objects;
                        if (objects != null && objects.Count > 0) anyPositive = nonMapPositive = true;
                        Il2CppSystem.Collections.Generic.List<int> revisions = slot.savedWithRevisions;
                        if (revisions != null && revisions.Count > 0) anyPositive = nonMapPositive = true;
                    }
                }

                if (visited.Contains(land)) anyPositive = nonMapPositive = true;

                int landDataCount = landData.Count;
                if (land < landDataCount)
                {
                    CampaignSaveData.LandMapData entry = landData[land];
#if !MONO
                    if (entry != null)
#endif
                    {
                        double mapDays = entry.lastPlayedTimeDays;
                        observedMapDays = mapDays;
                        if (BadDays(mapDays)) return false;
                        if (mapDays > 0d) anyPositive = true;
                        Il2CppStructArray<SteedType> spawns = entry.steedSpawns;
                        if (spawns != null && spawns.Length > 0) anyPositive = nonMapPositive = true;
                    }
                }

                view = MountIslandHistoryView.CreateObserved(true, anyPositive, slotPresent, slotPointer, nonMapPositive, observedMapDays);
                return true;
            }
            catch (Exception e)
            {
                LogOnce("history-" + land + "-" + e.GetType().Name,
                    "island history read failed (land " + land + "): " + e.Message);
                view = default;
                return false;
            }
        }

        /// <summary>只读 raw slot 指针（不读 objects/played/revision/visited/landData）：commit binding 用。</summary>
        private static bool TryReadSlotPointerOnly(int land, out ulong pointer)
        {
            pointer = 0UL;
            try
            {
                if (land < 0) return false;
                CampaignSaveData campaign = CampaignSaveData.current;
                if (campaign == null) return false;
                Il2CppSystem.Collections.Generic.List<IslandSaveData> islands = campaign._islands;
                if (islands == null) return false;
                if (land >= islands.Count) return true;
                IslandSaveData slot = islands[land];
                pointer = PointerOf(slot);
                return true;
            }
            catch (Exception)
            {
                pointer = 0UL;
                return false;
            }
        }

        private static bool BadDays(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value) || value < 0d;
        }

        private static ulong PointerOf(Il2CppObjectBase value)
        {
            try { return value != null ? (ulong)value.Pointer.ToInt64() : 0UL; }
            catch (Exception) { return 0UL; }
        }

        private static string DescribeDraft(MountIslandTicketDraft draft)
        {
            return "class=" + draft.CompletionClass + " flags=0x" + draft.RawFlags.ToString("X")
                + " campaignIndex=" + draft.RequestCampaignIndex + " challenge=" + draft.RequestChallengeId
                + " land=" + draft.RequestLand + " currentLand=" + draft.Owner.CurrentLand
                + " slot=0x" + draft.SlotPointer.ToString("X") + " gen=" + draft.IssuedGeneration;
        }

        // ------------------------------------------------------------------ logging

        private static void Log(string message)
        {
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(LogPrefix + " " + message); }
            catch (Exception) { }
        }

        private static void LogOnce(string key, string message)
        {
            try
            {
                if (!LoggedKeys.Add(key)) return;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(LogPrefix + " " + message);
            }
            catch (Exception) { }
        }

        private static void LogError(string message)
        {
            try { KingdomEnhancedPlugin.Instance?.LogSource.LogError(LogPrefix + " " + message); }
            catch (Exception) { }
        }
    }

    /// <summary>prefix/postfix/finalizer 共享的一次调用状态（只读快照，不写原字段）。</summary>
    internal sealed class MoveNextObservation
    {
        internal bool SnapshotReadOk;
        internal bool EnvelopeSealed;
        internal bool BenignNoDeparture;
        internal int PreState;
        internal int RequestCampaignIndex;
        internal int RequestChallengeId;
        internal int RequestLand;
        internal bool RunOriginal;
        internal bool PostfixRan;
        internal bool Result;
        internal bool Finalized;
        internal long PrefixGeneration = -1;   // prefix 时刻的 gate 代次（route fence 用）
    }

    /// <summary>
    /// 只读 endpoint observer：<c>IslandSaveData.&lt;_TryLoad&gt;d__54.MoveNext</c>（attrs 已写、**未注册**）。
    ///
    /// 注册边界：**root 审查 + endpoint 独立审验（typed target、实际运行原执行透明性、Native 地址
    /// alias/owner/桥接核验）通过后**才可加入注册；本文件不注册、不写安装。静态依据：token 0x06003abd /
    /// ARM 0x892aec / 3284 bytes / LC 下一界 0x8937c0（native-capacity-audit/tryload54-exact.json）。
    /// </summary>
#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(IslandSaveData.__TryLoad_d__54), "MoveNext")]
#endif
    internal static class Patch_MountIslandFreshObserver
    {
#if MONO
        private static System.Reflection.MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(IslandSaveData), "_TryLoad");
#endif
        [HarmonyPrefix]
        private static void Prefix(LoadRoutine __instance, bool __runOriginal, out MoveNextObservation __state)
        {
            var observation = new MoveNextObservation();
            __state = observation;
            try
            {
                if (__instance == null) return;
#if MONO
                observation.PreState = MonoStateMachineHelper.GetField<int>(__instance, "<>1__state");
#else
                observation.PreState = __instance.__1__state;
#endif
#if MONO
                observation.RequestCampaignIndex = MonoStateMachineHelper.GetField<int>(__instance, "campaignIndex");
#else
                observation.RequestCampaignIndex = __instance.campaignIndex;
#endif
#if MONO
                observation.RequestChallengeId = MonoStateMachineHelper.GetField<int>(__instance, "challengeId");
#else
                observation.RequestChallengeId = __instance.challengeId;
#endif
#if MONO
                observation.RequestLand = MonoStateMachineHelper.GetField<int>(__instance, "land");
#else
                observation.RequestLand = __instance.land;
#endif
                observation.RunOriginal = __runOriginal;
                observation.SnapshotReadOk = true;
                long preGeneration = MountIslandFreshObservation.Gate.Generation;
                observation.PrefixGeneration = preGeneration;
                observation.EnvelopeSealed = MountIslandFreshObservation.OnLoadStart(__instance, preGeneration,
                    out long issuedGeneration, out _, out observation.BenignNoDeparture);
                if (observation.EnvelopeSealed && issuedGeneration >= 0)
                    observation.PrefixGeneration = issuedGeneration;   // 本次成功 seal 的 issued generation
            }
            catch (Exception)
            {
                observation.SnapshotReadOk = false;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(bool __result, bool __runOriginal, MoveNextObservation __state)
        {
            try
            {
                if (__state == null) return;
                __state.PostfixRan = true;
                __state.Result = __result;
                __state.RunOriginal = __runOriginal;
            }
            catch (Exception)
            {
            }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, LoadRoutine __instance, MoveNextObservation __state)
        {
            try
            {
                if (__state == null || __state.Finalized) return __exception;
                __state.Finalized = true;
                if (__exception != null)
                    MountIslandFreshObservation.OnAborted(__instance, __state, __exception);
                else
                    MountIslandFreshObservation.OnFinalized(__instance, __state);
            }
            catch (Exception)
            {
            }
            return __exception;
        }
    }
}

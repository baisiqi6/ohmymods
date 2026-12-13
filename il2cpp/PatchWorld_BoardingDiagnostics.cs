#if !ANDROID
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

[HarmonyPatch(typeof(Boat), nameof(Boat.OnBoatSummonBellRang))]
internal static class PatchWorld_BoardingDiagnostics
{
    private const float WindowSeconds = 35f;
    private const float SampleInterval = 0.75f;
    private const int MaxSamples = (int)(WindowSeconds / SampleInterval);
    private const int MaxPerUnit = 2;
    private const int MaxPerSession = 25;
    private static long _sessionId;
    private static Session _active;

    private sealed class Session(long id, Boat boat, float start)
    {
        internal readonly long Id = id;
        internal readonly Boat Boat = boat;
        internal readonly float Deadline = start + WindowSeconds;
        internal Coroutine Routine;
        internal Dictionary<int, (float X, int StuckTicks)> Previous = new();
        internal Dictionary<int, (float X, int StuckTicks)> Current = new();
        internal readonly Dictionary<int, int> UnitLogs = new();
        internal int Logs;
        internal bool LoggedFault;
    }

    private struct Counts
    {
        internal int Active, Targeting, Embarked;
    }

    [HarmonyPostfix]
    private static void Postfix(Boat __instance)
    {
        Session session = null;
        try
        {
            if (!ModConfig.Enabled.Value || __instance == null || !NetworkBigBoss.HasWorldAuth) return;
            float now = Time.time;
            session = new Session(++_sessionId, __instance, now);
            var previous = _active;
            _active = session;
            if (previous != null)
            {
                try
                {
                    if (previous.Routine != null && previous.Boat != null)
                        previous.Boat.StopCoroutine(previous.Routine);
                }
                catch (Exception e) { ReportFault(session, e); }
            }

            float boatX = __instance.transform.position.x;
            var (workers, archers) = Scan(session, boatX, baseline: true);
#if MONO
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                FormattableString.Invariant($"[BoardingDiag] bell rang: session={session.Id} boatX={boatX:F2} time={now:F2}") +
                FormattableString.Invariant($" workers={workers.Active} archers={archers.Active} targetingW={workers.Targeting}") +
                FormattableString.Invariant($" targetingA={archers.Targeting} embarkedW={workers.Embarked} embarkedA={archers.Embarked}"));
#else
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(string.Create(CultureInfo.InvariantCulture,
                $"[BoardingDiag] bell rang: session={session.Id} boatX={boatX:F2} time={now:F2}" +
                $" workers={workers.Active} archers={archers.Active} targetingW={workers.Targeting}" +
                $" targetingA={archers.Targeting} embarkedW={workers.Embarked} embarkedA={archers.Embarked}"));
#endif
            if (__instance.isActiveAndEnabled && __instance.state != Boat.State.Sailing)
                session.Routine = __instance.StartCoroutine(Poll(session, new WaitForSeconds(SampleInterval)).WrapToIl2Cpp());
        }
        catch (Exception e) { ReportFault(session, e); }
        finally
        {
            if (session != null && session.Routine is null && ReferenceEquals(_active, session))
                _active = null;
        }
    }

    private static IEnumerator Poll(Session session, WaitForSeconds delay)
    {
        try
        {
            for (int sample = 0; sample < MaxSamples; sample++)
            {
                yield return delay;
                if (session.Id != _sessionId || !TrySample(session)) yield break;
            }
        }
        finally
        {
            if (ReferenceEquals(_active, session)) _active = null;
        }
    }

    private static bool TrySample(Session session)
    {
        try
        {
            var boat = session.Boat;
            if (Time.time >= session.Deadline || !ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth
                || boat == null || !boat.isActiveAndEnabled || boat.state == Boat.State.Sailing) return false;
            if (session.Logs < MaxPerSession)
                Scan(session, boat.transform.position.x, baseline: false);
            return true;
        }
        catch (Exception e)
        {
            ReportFault(session, e);
            return false;
        }
    }

    private static (Counts Workers, Counts Archers) Scan(Session session, float boatX, bool baseline)
    {
        Counts workers = default, archers = default;
        try
        {
            foreach (var worker in UnityEngine.Object.FindObjectsOfType<Worker>())
                Observe(session, worker, boatX, baseline, ref workers);
        }
        catch (Exception e) { ReportFault(session, e); }

        try
        {
            foreach (var archer in UnitScanCache.GetArchers())
                Observe(session, archer, boatX, baseline, ref archers);
        }
        catch (Exception e) { ReportFault(session, e); }

        // An absent frame breaks the consecutive samples used for stuck detection.
        (session.Previous, session.Current) = (session.Current, session.Previous);
        session.Current.Clear();
        return (workers, archers);
    }

    private static void Observe(Session session, Component unit, float boatX, bool baseline, ref Counts counts)
    {
        if (session.Logs >= MaxPerSession) return;
        try
        {
            if (unit == null) return;
            var go = unit.gameObject;
            if (go == null || !go.activeInHierarchy) return;
            if (baseline) counts.Active++;
            var archer = unit as Archer;
            var worker = unit as Worker;
            var embarkee = archer != null ? archer._embarkee : worker._embarkee;
            bool isEmbarked = embarkee != null && embarkee.IsEmbarked;
            var target = embarkee != null ? embarkee.EmbarkableTarget : null;
            bool targeting = !isEmbarked && (target != null || (embarkee != null && embarkee.IsTargetingEmbarkable));
            if (baseline)
            {
                if (targeting) counts.Targeting++;
                if (isEmbarked) counts.Embarked++;
            }

            var transform = go.transform;
            float x = transform.position.x;
            float distance = Mathf.Abs(x - boatX);
            if (!targeting && distance > 25f) return;
            int id = go.GetInstanceID();
            bool seen = session.Previous.TryGetValue(id, out var prior);
            float dx = seen ? x - prior.X : 0f;
            bool hasPendingTarget = !isEmbarked && target != null;
            int stuckTicks = seen && hasPendingTarget && distance > 3f && Mathf.Abs(dx) < 0.08f
                ? prior.StuckTicks + 1 : 0;
            session.Current[id] = (x, stuckTicks);
            if (baseline || (session.UnitLogs.TryGetValue(id, out int logs) && logs >= MaxPerUnit)) return;

            var mover = archer != null ? archer._mover : worker._mover;
            var body = mover != null ? mover.rigidbody : null;
            float velX = body != null ? body.velocity.x : 0f;
            float scaleX = transform.localScale.x;
            bool moonwalk = Mathf.Abs(velX) > 0.15f
                && ((velX > 0f && scaleX < 0f) || (velX < 0f && scaleX > 0f));
            bool away = seen && hasPendingTarget && distance - Mathf.Abs(prior.X - boatX) > 0.35f;
            if (stuckTicks < 2 && !moonwalk && !away) return;

            var haglet = (archer != null ? archer.behaviour : worker.behaviour)?.TryCast<Coatsink.Common.Haglet>();
            bool canEmbark = archer != null ? archer.CanEmbark : worker.CanEmbark;
            bool stationary = archer != null ? archer.IsStationary() : worker.IsStationary();
            string role = archer != null ? "Archer" : "Worker";
#if MONO
            string extra = archer != null ? $"hasKnight:{archer.HasKnight()}" : $"hasWork:{worker._currentWork != null}";
#else
            string extra = archer != null ? $"hasKnight:{archer.HasKnight}" : $"hasWork:{worker._currentWork != null}";
#endif
            bool hasMover = mover != null;
            string goalModeText = hasMover ? mover.goalMode.ToString() : "-";
            string goalPosText = hasMover ? mover._goalPosition.ToString("F2", CultureInfo.InvariantCulture) : "-";
            string goalObjText = hasMover ? NameOf(mover._goalObject) : "-";
            string goalOffText = hasMover ? mover._goalOffset.ToString("F2", CultureInfo.InvariantCulture) : "-";
            string offModeText = hasMover ? mover._goalOffsetMode.ToString() : "-";
            string facingText = hasMover ? mover.facingMode.ToString() : "-";
            string speedText = hasMover ? mover.ActualSpeed.ToString("F2", CultureInfo.InvariantCulture) : "-";
            string pausedText = hasMover ? mover.IsPaused().ToString() : "-";
            string avoidText = hasMover ? mover.shouldAvoidAreas.ToString() : "-";
            string targetText = target != null ? NameOf(target.gameObject) : "-";
            string slotText = embarkee != null ? embarkee.SlotID.ToString(CultureInfo.InvariantCulture) : "-";
            string hagletText = haglet != null ? haglet.latestGoto.ToString(CultureInfo.InvariantCulture) : "-";
#if MONO
            string details =
                FormattableString.Invariant($"role={role} go.name={go.name} id={id} x={x:F2} dx={dx:F2} boatX={boatX:F2}") +
                FormattableString.Invariant($" velX={velX:F2} scaleX={scaleX:F2} goalMode={goalModeText} goalPos={goalPosText}") +
                FormattableString.Invariant($" goalObj={goalObjText} goalOff={goalOffText} offMode={offModeText}") +
                FormattableString.Invariant($" facing={facingText} speed={speedText} paused={pausedText} avoid={avoidText}") +
                FormattableString.Invariant($" isEmbarked={isEmbarked} target={targetText} slotId={slotText}") +
                FormattableString.Invariant($" canEmbark={canEmbark} haglet={hagletText} stationary={stationary} extra={extra}");
#else
            string details = string.Create(CultureInfo.InvariantCulture,
                $"role={role} go.name={go.name} id={id} x={x:F2} dx={dx:F2} boatX={boatX:F2}" +
                $" velX={velX:F2} scaleX={scaleX:F2} goalMode={goalModeText} goalPos={goalPosText}" +
                $" goalObj={goalObjText} goalOff={goalOffText} offMode={offModeText}" +
                $" facing={facingText} speed={speedText} paused={pausedText} avoid={avoidText}" +
                $" isEmbarked={isEmbarked} target={targetText} slotId={slotText}" +
                $" canEmbark={canEmbark} haglet={hagletText} stationary={stationary} extra={extra}");
#endif
            if (stuckTicks >= 2) LogAnomaly(session, id, "STUCK", details);
            if (moonwalk) LogAnomaly(session, id, "MOONWALK", details);
            if (away) LogAnomaly(session, id, "AWAY", details);
        }
        catch (Exception e) { ReportFault(session, e); }
    }

    private static string NameOf(GameObject go) => go != null ? go.name : "-";

    private static void LogAnomaly(Session session, int id, string kind, string details)
    {
        session.UnitLogs.TryGetValue(id, out int logs);
        if (logs >= MaxPerUnit || session.Logs >= MaxPerSession) return;
        session.UnitLogs[id] = logs + 1;
        session.Logs++;
        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo($"[BoardingDiag] session={session.Id} kind={kind} {details}");
    }

    private static void ReportFault(Session session, Exception e)
    {
        if (session == null || session.LoggedFault) return;
        session.LoggedFault = true;
        try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[BoardingDiag] session={session.Id} read failed: {e}"); }
        catch { }
    }
}
#endif

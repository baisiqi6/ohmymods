using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// Owns additive PlayerFormation layouts, including the optional Greek fleet block.
/// Units join and leave through the native formation lifecycle.
/// </summary>
public static class PatchWorld_FleetBoatFormation
{
    private const int MaxFleetBoats = 4;
    private const float MultiBoatSpacing = 1f;
    private const float MaintenanceInterval = 0.5f;

    private const int MusketeerFamily = PatchMusketeerFormation.DirectedMusketeerFamily;
    private const int CrossbowFamily = PatchMusketeerFormation.DirectedCrossbowFamily;
    private const int HeroFamily = PatchMusketeerFormation.DirectedHeroFamily;
    private const int FamilyCount = 3;

    private sealed class FormationProfile
    {
        internal Formation Formation;
        internal IntPtr FormationPointer;
        internal int FormationInstanceId;
        internal int GameObjectInstanceId;
        internal IntPtr WorldPointer;
        internal IntPtr SceneRootPointer;
        internal Formation.UnitTypes[] BaselineTypes;
        internal float[] BaselineSpacing;
        internal int BaselineFleetSlot;
        internal float BaselineStartOffset;
        internal int[] ReservedSlots = Array.Empty<int>();
        internal int[] MusketeerSlots = Array.Empty<int>();
        internal int[] CrossbowSlots = Array.Empty<int>();
        internal int[] HeroSlots = Array.Empty<int>();
        internal float RowSpacing;
        internal IntPtr ExpandedUnitsPointer;
#if KTC_GAME_248 || KTC_GAME_250
        internal bool PreparingNativeRebuild;
        internal bool AwaitingNativeReload;
        internal int RowStart;
        internal (int Id, long Lease)[] RowSeatLives = Array.Empty<(int, long)>();
#endif
        internal readonly List<MusketeerRollback> PendingRollbacks = new();
        internal bool Expanded;
        internal bool NeedsBaselineRestore;
        internal float NextMaintenanceAt;
    }

    /// <summary>
    /// Coordinator receipt for one directed-recruit step that could not be fully unwound. It is
    /// retried by the maintenance pass instead of being forgotten: the seat half releases a
    /// half-registered archer, the type half returns cells this transaction still owns.
    /// <see cref="Family"/> decides which career life proof and which release rule apply.
    /// </summary>
    private sealed class MusketeerRollback
    {
        internal int Family;
        internal int Slot = -1;
        internal int GameObjectInstanceId;
        internal long Lease;
        internal Archer SeatlessActor;
#if KTC_GAME_248 || KTC_GAME_250
        internal FleetBoat SeatlessBoat;
        internal Il2CppReferenceArray<Formation.IFormationUnit> RebuildUnits;
        internal int RebuildSlot;
        internal bool HalfJoined;
        internal List<BuffType> RebuildBuffTypes;
#endif
        internal IntPtr TypesPointer;
        internal Formation.UnitTypes[] TypesBefore;
        internal Formation.UnitTypes[] TypesWritten;
    }

    private sealed class ActivationState
    {
        internal FormationProfile Profile;
        internal Side RequestedSide;
        internal readonly List<FleetBoat> Candidates = new(MaxFleetBoats);
        internal bool Expanded;
#if KTC_GAME_248 || KTC_GAME_250
        internal Formation ActivatingFormation;
        internal ActivationState PreviousActivation;
#endif
    }

#if KTC_GAME_248 || KTC_GAME_250
    private static ActivationState _activateState;
    private static int _activateFormationDepth;
#endif

    private sealed class UnregisterState
    {
        internal FormationProfile Profile;
        internal int Slot = -1;
        internal bool Additive;
        internal IntPtr UnitsPointer;
    }

    private static readonly Dictionary<int, FormationProfile> Profiles = new();
    private static readonly Dictionary<int, FormationProfile> ProfilesByGameObject = new();
    private static readonly HashSet<string> LoggedFailures = new();
    private static readonly HashSet<string> LoggedInfo = new();
    private static readonly List<Archer>[] RowCandidates =
    {
        new(PatchMusketeerFormation.MaxMusketeers),
        new(PatchCrossbowFormation.MaxCrossbows),
        new(PatchHeroBannerFormation.MaxHeroes)
    };
    private static bool _coordinatorRegistered;
    private static bool _unregisterCanaryLogged;
    private static bool _disableCanaryLogged;

    private static void LogFailureOnce(string key, Exception exception)
    {
        if (!LoggedFailures.Add(key)) return;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
            "[FleetBoatFormation] " + key + ": " + exception.GetType().Name);
    }

    private static void LogInfoOnce(string key, string message)
    {
        if (!LoggedInfo.Add(key)) return;
        try
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                "[BannerRow] " + message);
        }
        catch { }
    }

    private static void RemoveProfile(FormationProfile profile)
    {
        if (profile == null) return;
        FleetGreekSquads.Release(profile.Formation);
        Profiles.Remove(profile.FormationInstanceId);
        if (ProfilesByGameObject.TryGetValue(profile.GameObjectInstanceId,
                out FormationProfile mapped)
            && ReferenceEquals(mapped, profile))
        {
            ProfilesByGameObject.Remove(profile.GameObjectInstanceId);
        }
    }

    private static bool TryGetMatchingProfile(Formation formation,
        out FormationProfile profile)
    {
        profile = null;
        if (formation == null) return false;

        try
        {
            int id = formation.GetInstanceID();
            if (!Profiles.TryGetValue(id, out FormationProfile existing)) return false;
            if (existing.Formation == null || existing.FormationPointer != formation.Pointer
                || existing.FormationInstanceId != id)
            {
                RemoveProfile(existing);
                return false;
            }

            profile = existing;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryCaptureProfile(Formation formation, World world,
        Transform sceneRoot, out FormationProfile profile, bool refresh = false)
    {
        profile = null;
        try
        {
            int id = formation.GetInstanceID();
            TryGetMatchingProfile(formation, out FormationProfile existing);
            if (!refresh && existing != null)
            {
                profile = existing;
                return true;
            }

            Il2CppStructArray<Formation.UnitTypes> types = formation.unitTypes;
            Il2CppStructArray<float> spacing = formation.UnitSpacing;
            Il2CppReferenceArray<Formation.IFormationUnit> units = formation.units;
            if (types == null || spacing == null || units == null
                || types.Length == 0 || types.Length != units.Length
                || spacing.Length <= (int)Formation.UnitTypes.Squire)
            {
                return false;
            }

            var baselineTypes = new Formation.UnitTypes[types.Length];
            int fleetSlot = -1;
            int fleetSlots = 0;
            for (int i = 0; i < types.Length; i++)
            {
                baselineTypes[i] = types[i];
                if (types[i] != Formation.UnitTypes.FleetBoat) continue;
                fleetSlot = i;
                fleetSlots++;
            }
            if (fleetSlots > 1
                || (fleetSlots == 1 && spacing.Length <= (int)Formation.UnitTypes.FleetBoat))
                return false;

            var baselineSpacing = new float[spacing.Length];
            for (int i = 0; i < spacing.Length; i++) baselineSpacing[i] = spacing[i];

            profile = new FormationProfile
            {
                Formation = formation,
                FormationPointer = formation.Pointer,
                FormationInstanceId = id,
                GameObjectInstanceId = formation.gameObject.GetInstanceID(),
                WorldPointer = world.Pointer,
                SceneRootPointer = sceneRoot.Pointer,
                BaselineTypes = baselineTypes,
                BaselineSpacing = baselineSpacing,
                BaselineFleetSlot = fleetSlot,
                BaselineStartOffset = formation.startOffset,
                NextMaintenanceAt = Time.unscaledTime + MaintenanceInterval
            };
            if (existing != null && existing.WorldPointer == profile.WorldPointer
                && existing.SceneRootPointer == profile.SceneRootPointer)
                profile.PendingRollbacks.AddRange(existing.PendingRollbacks);
            Profiles[id] = profile;
            ProfilesByGameObject[profile.GameObjectInstanceId] = profile;
            return true;
        }
        catch (Exception e)
        {
            LogFailureOnce("profile-capture", e);
            return false;
        }
    }

    private static bool AllUnitsEmpty(Formation formation)
    {
        try
        {
            Il2CppReferenceArray<Formation.IFormationUnit> units = formation?.units;
            if (units == null) return false;
            for (int i = 0; i < units.Length; i++)
            {
                if (units[i] != null) return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryRestoreBaseline(FormationProfile profile, bool requireInactive)
    {
        if (profile == null || profile.Formation == null) return false;
        try
        {
            Formation formation = profile.Formation;
            if (formation.Pointer != profile.FormationPointer
                || (requireInactive && formation.enabled)
                || !AllUnitsEmpty(formation))
            {
                return false;
            }

            if (profile.NeedsBaselineRestore && formation.units.Pointer == profile.ExpandedUnitsPointer)
            {
                var types = new Il2CppStructArray<Formation.UnitTypes>(profile.BaselineTypes.Length);
                for (int i = 0; i < profile.BaselineTypes.Length; i++)
                    types[i] = profile.BaselineTypes[i];

                var spacing = CopyBaselineSpacing(profile);
                var units = new Il2CppReferenceArray<Formation.IFormationUnit>(types.Length);
                formation.units = units;
                formation.unitTypes = types;
                formation.UnitSpacing = spacing;
                formation.startOffset = profile.BaselineStartOffset;
            }
            profile.ReservedSlots = Array.Empty<int>();
            profile.MusketeerSlots = Array.Empty<int>();
            profile.CrossbowSlots = Array.Empty<int>();
            profile.HeroSlots = Array.Empty<int>();
#if KTC_GAME_248 || KTC_GAME_250
            // A furl can occur while the replacement arrays are already empty but a native
            // rebuild leave is still owed. Retire the layout now and service that exact actor
            // debt once the scene is lawful again, even with the formation disabled.
            for (int i = profile.PendingRollbacks.Count - 1; i >= 0; i--)
            {
                MusketeerRollback pending = profile.PendingRollbacks[i];
                if (pending.RebuildUnits == null)
                {
                    profile.PendingRollbacks.RemoveAt(i);
                    continue;
                }
                pending.Slot = -1;
                pending.TypesPointer = IntPtr.Zero;
                pending.TypesBefore = null;
                pending.TypesWritten = null;
            }
#else
            profile.PendingRollbacks.Clear();
#endif
            profile.Expanded = false;
            profile.NeedsBaselineRestore = false;
            return true;
        }
        catch (Exception e)
        {
            LogFailureOnce("baseline-restore", e);
            return false;
        }
    }

    private static void RestoreOldInactiveProfile(Formation formation)
    {
        if (!TryGetMatchingProfile(formation, out FormationProfile profile)) return;
        if (TryRetireInactiveProfile(profile, true)) RemoveProfile(profile);
    }

    private static bool TryRetireInactiveProfile(FormationProfile profile, bool requireInactive)
    {
        if (!TryRestoreBaseline(profile, requireInactive)) return false;
        if (!IsCurrentScene(profile)) return true;
        bool live = LawfulActorLeaveWindow(profile, MusketeerFamily);
        if (live) RetryPendingMusketeerRollbacks(profile);
#if KTC_GAME_248 || KTC_GAME_250
        if (!live || NetworkBigBoss.IsOnline) RetryFleetRebuildRollbacks(profile);
#endif
        return profile.PendingRollbacks.Count == 0;
    }

    private static void PruneStaleProfiles()
    {
        if (Profiles.Count == 0) return;
        var remove = new List<int>(Profiles.Count);
        foreach (KeyValuePair<int, FormationProfile> pair in Profiles)
        {
            FormationProfile profile = pair.Value;
            try
            {
                if (profile == null || profile.Formation == null
                    || profile.Formation.Pointer != profile.FormationPointer)
                {
                    remove.Add(pair.Key);
                    continue;
                }

                if (IsCurrentScene(profile)) continue;
                if (!profile.Formation.enabled && AllUnitsEmpty(profile.Formation))
                {
                    if (TryRestoreBaseline(profile, true)) remove.Add(pair.Key);
                }
                // A valid, still-active profile belongs to an older scene that is in the
                // process of unloading. Keep its baseline until native OnDisable has emptied
                // the formation; dropping it here would orphan the expanded arrays.
            }
            catch
            {
                remove.Add(pair.Key);
            }
        }

        for (int i = 0; i < remove.Count; i++)
        {
            if (Profiles.TryGetValue(remove[i], out FormationProfile profile))
                RemoveProfile(profile);
        }
    }

    private static bool IsCurrentScene(FormationProfile profile)
    {
        try
        {
            Managers managers = Managers.Inst;
            return profile != null && profile.Formation != null
                && profile.Formation.Pointer == profile.FormationPointer
                && managers?.world != null && managers.world.gameLayer != null
                && managers.world.Pointer == profile.WorldPointer
                && managers.world.gameLayer.Pointer == profile.SceneRootPointer
                && profile.Formation.gameObject != null
                && profile.Formation.gameObject.GetInstanceID() == profile.GameObjectInstanceId;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryBuildCandidates(Player player, Formation formation,
        Kingdom kingdom, Transform sceneRoot, Side requestedSide, List<FleetBoat> output)
    {
        output.Clear();
        if (kingdom?.FleetBoats == null || sceneRoot == null) return false;

        var pointers = new HashSet<IntPtr>();
        var boatNumbers = new HashSet<int>();
        try
        {
            for (int i = 0; i < kingdom.FleetBoats.Count; i++)
            {
                FleetBoat boat = kingdom.FleetBoats[i];
                if (boat == null || boat.gameObject == null || boat.transform == null
                    || !boat.gameObject.activeInHierarchy || !boat.enabled
                    || !boat.transform.IsChildOf(sceneRoot) || boat.Side != requestedSide)
                {
                    continue;
                }

                if (boat.Pointer == IntPtr.Zero || !pointers.Add(boat.Pointer)
                    || boat._boatNumber < 1 || boat._boatNumber > MaxFleetBoats
                    || !boatNumbers.Add(boat._boatNumber))
                {
                    return false;
                }
                if (boat.HasFormation || boat._currentFormation != null
                    || boat._fsm == null
                    || !FleetBoat.State.CanJoinFormation(boat._fsm.Current)
                    || !boat.IsAccessible
                    || !FleetGreekSquads.NativeCandidateCanJoin(boat, requestedSide))
                {
                    continue;
                }

                output.Add(boat);
                if (output.Count > MaxFleetBoats) return false;
            }

            // RegisterUnit searches from the array tail. Descending BoatNumber calls therefore
            // place Boat 1..N into increasing slots and give every peer a stable layout.
            output.Sort((left, right) => right._boatNumber.CompareTo(left._boatNumber));
            return true;
        }
        catch (Exception e)
        {
            LogFailureOnce("candidate-snapshot", e);
            output.Clear();
            return false;
        }
    }

    private static bool TryExpand(FormationProfile profile, int count, bool musketeerRow,
        bool crossbowRow, bool heroRow)
    {
        try
        {
            float rowSpacing = RearRowSpacing(profile.BaselineSpacing);
            bool rowUsable = rowSpacing > 0f;
            if ((musketeerRow || crossbowRow || heroRow) && !rowUsable)
                LogInfoOnce("row-spacing-unusable", "rear rows skipped: no usable land unit spacing");

            Formation formation = profile.Formation;
            Il2CppReferenceArray<Formation.IFormationUnit> existingUnits = formation.units;
            if (existingUnits == null || existingUnits.Length != profile.BaselineTypes.Length) return false;
            int fleetSlot = profile.BaselineFleetSlot;
            if (fleetSlot >= 0 && existingUnits[fleetSlot] != null)
                count = Math.Min(MaxFleetBoats, count + 1);

            if (!MusketeerFormationLayout.TryCompose(profile.BaselineTypes, count,
                    musketeerRow && rowUsable, crossbowRow && rowUsable, heroRow && rowUsable,
                    out Formation.UnitTypes[] plannedTypes, out int[] boatSlots,
                    out int[] musketeerSlots, out int[] crossbowSlots, out int[] heroSlots, out int rowLength))
                return false;
            if (fleetSlot < 0 && rowLength == 0) return false;

            var types = new Il2CppStructArray<Formation.UnitTypes>(plannedTypes.Length);
            for (int i = 0; i < plannedTypes.Length; i++) types[i] = plannedTypes[i];
            var units = new Il2CppReferenceArray<Formation.IFormationUnit>(plannedTypes.Length);

            int rowStart = heroSlots.Length > 0 ? heroSlots[0]
                : crossbowSlots.Length > 0 ? crossbowSlots[0]
                : musketeerSlots.Length > 0 ? musketeerSlots[0] : -1;
            int write = 0;
            for (int read = 0; read < existingUnits.Length; read++)
            {
                if (write == rowStart) write += rowLength;
                units[write] = existingUnits[read];
                write += read == fleetSlot ? Math.Max(1, boatSlots.Length) : 1;
            }

            var spacing = CopyBaselineSpacing(profile);
            if (boatSlots.Length >= 2)
                spacing[(int)Formation.UnitTypes.FleetBoat] = MultiBoatSpacing;
            if (rowLength > 0)
                spacing[(int)Formation.UnitTypes.Squire] = rowSpacing;

            profile.NeedsBaselineRestore = true;
            profile.ExpandedUnitsPointer = units.Pointer;
            formation.units = units;
            formation.unitTypes = types;
            formation.UnitSpacing = spacing;
            profile.ReservedSlots = boatSlots;
            profile.MusketeerSlots = musketeerSlots;
            profile.CrossbowSlots = crossbowSlots;
            profile.HeroSlots = heroSlots;
#if KTC_GAME_248 || KTC_GAME_250
            profile.RowStart = rowStart;
            profile.RowSeatLives = new (int, long)[rowLength];
#endif
            profile.RowSpacing = rowSpacing;
            profile.Expanded = true;
            profile.NextMaintenanceAt = Time.unscaledTime + MaintenanceInterval;
            SyncAdditiveStartOffset(profile);
            if (rowLength > 0)
                LogInfoOnce("row-reserved", "rear rows reserved: musketeers=" + musketeerSlots.Length
                    + " crossbows=" + crossbowSlots.Length + " heroes=" + heroSlots.Length);
            return true;
        }
        catch (Exception e)
        {
            LogFailureOnce("layout-expand", e);
            if (AllUnitsEmpty(profile.Formation)) TryRestoreBaseline(profile, false);
            return false;
        }
    }

    private static Il2CppStructArray<float> CopyBaselineSpacing(FormationProfile profile)
    {
        var spacing = new Il2CppStructArray<float>(profile.BaselineSpacing.Length);
        for (int i = 0; i < profile.BaselineSpacing.Length; i++)
            spacing[i] = profile.BaselineSpacing[i];
        return spacing;
    }

    private static float RearRowSpacing(float[] spacing)
    {
        float step = PositiveSpacing(spacing, Formation.UnitTypes.Archer);
#if KTC_GAME_248 || KTC_GAME_250
        if (step == 0f) step = PositiveSpacing(spacing, Formation.UnitTypes.JavelinThrower);
#endif
        if (step == 0f) step = PositiveSpacing(spacing, Formation.UnitTypes.Pikemen);
        if (step == 0f) step = PositiveSpacing(spacing, Formation.UnitTypes.Knight);
        return step;
    }

    private static float PositiveSpacing(float[] spacing, Formation.UnitTypes type)
    {
        int index = (int)type;
        if (index >= spacing.Length) return 0f;
        float step = spacing[index];
        return float.IsFinite(step) && step > 0f ? step : 0f;
    }

    private static void SyncAdditiveStartOffset(FormationProfile profile)
    {
        if (profile == null || !profile.Expanded || profile.Formation == null) return;
        Il2CppReferenceArray<Formation.IFormationUnit> units = profile.Formation.units;
        if (units == null || units.Pointer != profile.ExpandedUnitsPointer) return;

        int occupied = 0;
        for (int family = 0; family < FamilyCount; family++)
        {
            int[] slots = RowSlots(profile, family);
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] < units.Length && units[slots[i]] != null) occupied++;
        }
        float offset = MusketeerFormationLayout.ComputeTailStartOffset(
            profile.BaselineStartOffset, profile.RowSpacing, occupied);
        if (profile.Formation.startOffset != offset) profile.Formation.startOffset = offset;
    }

    /// <summary>True while this exact formation has a live reserved musketeer row.</summary>
    internal static bool HasMusketeerRow(Formation formation)
    {
        try
        {
            return TryGetMatchingProfile(formation, out FormationProfile profile)
                && profile.Expanded && RowReserved(profile, MusketeerFamily);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True while this exact formation has a live reserved crossbow row.</summary>
    internal static bool HasCrossbowRow(Formation formation)
    {
        try
        {
            return TryGetMatchingProfile(formation, out FormationProfile profile)
                && profile.Expanded && RowReserved(profile, CrossbowFamily);
        }
        catch
        {
            return false;
        }
    }

    private static int[] RowSlots(FormationProfile profile, int family) => family switch
    {
        MusketeerFamily => profile.MusketeerSlots,
        CrossbowFamily => profile.CrossbowSlots,
        HeroFamily => profile.HeroSlots,
        _ => Array.Empty<int>()
    };

    private static bool RowReserved(FormationProfile profile, int family)
        => RowSlots(profile, family).Length > 0;

    private static bool RowRequested(int family) => family switch
    {
        MusketeerFamily => PatchMusketeerFormation.RowRequested,
        CrossbowFamily => !NetworkBigBoss.IsOnline && PatchCrossbowFormation.RowRequested,
        HeroFamily => !NetworkBigBoss.IsOnline && PatchHeroBannerFormation.RowRequested,
        _ => false
    };

    private static bool IsEligible(Archer archer, Formation formation, int family) => family switch
    {
        MusketeerFamily => PatchMusketeerFormation.IsEligible(archer),
        CrossbowFamily => PatchCrossbowFormation.IsEligible(archer),
        HeroFamily => PatchHeroBannerFormation.IsEligible(archer, formation.side),
        _ => false
    };

    private static int Collect(Formation formation, int free, List<Archer> output, int family) => family switch
    {
        MusketeerFamily => PatchMusketeerFormation.Collect(formation, free, output),
        CrossbowFamily => PatchCrossbowFormation.Collect(formation, free, output),
        HeroFamily => PatchHeroBannerFormation.Collect(formation, free, output),
        _ => 0
    };

    private static string FamilyName(int family) => family switch
    {
        MusketeerFamily => "musketeer",
        CrossbowFamily => "crossbow",
        HeroFamily => "hero",
        _ => "unknown"
    };

    private static int CountFreeRowSlots(FormationProfile profile, int family)
    {
        try
        {
            if (profile == null || !RowReserved(profile, family) || profile.Formation == null) return 0;
            Il2CppReferenceArray<Formation.IFormationUnit> units = profile.Formation.units;
            if (units == null) return 0;
            int[] slots = RowSlots(profile, family);
            int free = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                int slot = slots[i];
                if (slot >= 0 && slot < units.Length && units[slot] == null) free++;
            }
            return free;
        }
        catch
        {
            return 0;
        }
    }

    // Fill from the bow side of the row (highest slot index) so occupied members always line up
    // adjacent to the next line ahead. Empty Squire slots consume no spacing.
    private static int NextFreeRowSlot(FormationProfile profile, int family)
    {
        try
        {
            if (profile == null || profile.Formation == null) return -1;
            Il2CppReferenceArray<Formation.IFormationUnit> units = profile.Formation.units;
            if (units == null) return -1;
            int[] slots = RowSlots(profile, family);
            for (int i = slots.Length - 1; i >= 0; i--)
            {
                int slot = slots[i];
                if (slot >= 0 && slot < units.Length && units[slot] == null) return slot;
            }
        }
        catch { }
        return -1;
    }

    /// <summary>
    /// Maintenance half of both rear rows. Runs on the activation postfix and on the existing
    /// half-second coordinator pass and only touches the tracked seats and hero roster:
    ///  * retries receipts left by a directed recruit that could not be fully unwound,
    ///  * cleans only the reserved seats (a member whose feature was switched off, died or lost
    ///    its identity is released through native UnregisterUnit; a seat holding an archer that
    ///    already belongs to another formation, an unmarked non-member or a stale/destroyed
    ///    source only loses this array's reference and is never sent through OnLeave),
    ///  * releases newly promoted heroes from other slots, then tops up the rows.
    /// Authority loss and scene changes never write here; the existing inactive+empty baseline
    /// restore stays the only path for those states.
    /// </summary>
    private static void ReconcileRearRows(FormationProfile profile)
    {
        try
        {
            if (profile == null) return;
            Formation formation = profile.Formation;
            if (formation == null || !formation.enabled || !IsCurrentScene(profile)) return;
            if (!LiveRearRowWorld)
            {
#if KTC_GAME_248 || KTC_GAME_250
                RetryFleetRebuildRollbacks(profile);
#endif
                return;
            }

            RetryPendingMusketeerRollbacks(profile);
#if KTC_GAME_248 || KTC_GAME_250
            if (NetworkBigBoss.IsOnline) RetryFleetRebuildRollbacks(profile);
#endif
            if (!profile.Expanded || (NetworkBigBoss.IsOnline && !RowReserved(profile, MusketeerFamily))) return;

            Il2CppReferenceArray<Formation.IFormationUnit> units = formation.units;
            if (units != null)
            {
                for (int family = 0; family < FamilyCount; family++)
                {
                    int[] slots = RowSlots(profile, family);
                    for (int i = 0; i < slots.Length; i++)
                    {
                        int slot = slots[i];
                        if (slot < 0 || slot >= units.Length || units[slot] == null) continue;
                        if (HasPendingMusketeerRollback(profile, slot)) continue;   // the receipt owns that seat
                        TryCleanupRowSeat(profile, family, slot, 0, 0L);
                    }
                }
            }

            ReleaseMisplacedHeroesFromNativeSlots(profile);
            for (int family = 0; family < FamilyCount; family++)
                TopUpRow(profile, family);
            SyncAdditiveStartOffset(profile);
        }
        catch (Exception e)
        {
            LogFailureOnce("row-reconcile", e);
        }
    }

    private static void ReleaseMisplacedHeroesFromNativeSlots(FormationProfile profile)
    {
        if (!PatchHeroBannerFormation.Playing || !LawfulActorLeaveWindow(profile)) return;
        Formation formation = profile.Formation;
        List<Archer> heroes = RowCandidates[HeroFamily];
        try
        {
            HeroArcherRuntime.CopyActiveHeroes(heroes);
            for (int i = 0; i < heroes.Count; i++)
            {
                try
                {
                    Archer hero = heroes[i];
                    if (!PatchHeroBannerFormation.OwnsArcher(hero) || MusketeerIdentity.IsUnit(hero)
                        || CrossbowmanLifecycle.IsCrossbowman(hero) || !MusketeerAccess.InWorld(hero)
                        || HeroArcherRuntime.FormationLife(hero) <= 0L)
                        continue;

                    int id = SafeInstanceId(hero);
                    Il2CppReferenceArray<Formation.IFormationUnit> units = formation.units;
                    if (id == 0 || units == null || !ArcherOwnsFormation(hero, profile)
                        || FindSlot(units, profile.HeroSlots, id) >= 0 || !LawfulActorLeaveWindow(profile))
                        continue;

                    // Use the registered IL2CPP interface wrapper, not the Archer component.
                    // This array is searched only for a current paid archer bound outside its row.
                    for (int slot = 0; slot < units.Length; slot++)
                    {
                        Formation.IFormationUnit unit = units[slot];
                        GameObject root = unit?.GetGO;
                        if (root == null || root.GetInstanceID() != id) continue;
                        formation.UnregisterUnit(unit);
#if KTC_GAME_248 || KTC_GAME_250
                        Formation owner = hero.GetFormation();
                        if (owner == null || owner.Pointer != formation.Pointer)
                            DeactivateFormationBuffs(formation, hero);
#endif
                        break;
                    }
                }
                catch (Exception e) { LogFailureOnce("hero-native-seat", e); }
            }
        }
        finally { heroes.Clear(); }
    }

    private static bool IsActivePlayState(Game game)
    {
#if BIE || (ANDROID && IL2CPP)
        return MusketeerAccess.IsActivePlayState(game);
#else
        return game != null && game.state == Game.State.Playing;
#endif
    }

    /// <summary>
    /// Live, authoritative, unpaused world. The individual row guards limit online changes to musketeers.
    /// </summary>
    private static bool LiveRearRowWorld
    {
        get
        {
            try
            {
                Managers managers = Managers.Inst;
                return NetworkBigBoss.HasWorldAuth
                    && Time.timeScale > 0f
                    && IsActivePlayState(managers?.game);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Lawful window for mutating a bound actor through the native leave path: same managed
    /// profile/scene still current, family-specific world authority, unpaused and Playing.
    /// Musketeers also allow the host's Menu while an online client is playing. Deliberately
    /// excludes the row feature switches: a switched-off feature still owes same-life debt
    /// clearing (global off must be able to return the debt). Anything outside this window keeps
    /// the receipt.
    /// </summary>
    private static bool LawfulActorLeaveWindow(FormationProfile profile, int family = -1, bool fleet = false)
    {
        try
        {
            if (!NetworkBigBoss.HasWorldAuth || (!fleet && family != MusketeerFamily && NetworkBigBoss.IsOnline)) return false;
            if (Time.timeScale <= 0f) return false;
            Game game = Managers.Inst?.game;
            if (game == null || (family == MusketeerFamily
                ? !IsActivePlayState(game) : game.state != Game.State.Playing)) return false;
            if (profile == null || profile.Formation == null
                || profile.Formation.Pointer != profile.FormationPointer) return false;
            return IsCurrentScene(profile);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>The musketeer switch (or the whole mod) is definitively off in the config.</summary>
    private static bool MusketeerFeatureOff
    {
        get
        {
            try
            {
                if (ModConfig.Enabled == null || ModConfig.MusketeerEnabled == null) return false;
                return !ModConfig.Enabled.Value || !ModConfig.MusketeerEnabled.Value;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// A live member of one row is released when its feature is off, when it died, or when the
    /// identity registry no longer marks it (the seat belongs to the career, not to a ghost).
    /// Family decides which switch and which identity reader apply; both are fail-closed readers.
    /// </summary>
    private static bool ShouldReleaseRowSeat(Archer archer, Formation formation, int family)
    {
        try
        {
            if (archer == null) return true;
            Damageable damageable = archer._damageable;
            if (damageable == null || damageable.isDead) return true;
            return family switch
            {
                MusketeerFamily => MusketeerFeatureOff || !MusketeerIdentity.IsUnit(archer),
                CrossbowFamily => ModConfig.Enabled?.Value != true || !CrossbowmanLifecycle.IsCrossbowman(archer),
                HeroFamily => !RowRequested(family) || !PatchHeroBannerFormation.HasRowIdentity(archer, formation.side),
                _ => false
            };
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Ownership-safe cleanup for one reserved seat. Returns true when the seat needs no further
    /// work (already empty, released now, legitimately occupied, or held by an occupant this owner
    /// must not touch); false keeps a pending receipt for a later maintenance retry.
    /// expectedInstanceId 0 classifies whatever this owned seat currently holds. A seat without a
    /// formation binding is only sent through the native leave path when the same-life proof
    /// captured at recruit time still matches; otherwise the actor may be a pooled re-arm of the
    /// same GameObject, so only this array's stale reference is dropped.
    /// </summary>
    private static bool TryCleanupRowSeat(FormationProfile profile, int family, int slot,
        int expectedInstanceId, long capturedLease)
    {
        try
        {
            Formation formation = profile != null ? profile.Formation : null;
            if (formation == null || formation.Pointer != profile.FormationPointer) return true;
            if (!NetworkBigBoss.HasWorldAuth || (family != MusketeerFamily && NetworkBigBoss.IsOnline)) return false;
            if (Time.timeScale <= 0f) return false;   // paused: keep the debt for a lawful window
            if (!IsCurrentScene(profile)) return false;

            Il2CppReferenceArray<Formation.IFormationUnit> units = formation.units;
            if (units == null || slot < 0 || slot >= units.Length) return true;
            Formation.IFormationUnit occupant = units[slot];
            if (occupant == null) return true;

            GameObject gameObject = occupant.GetGO;
            if (gameObject == null)
                return TryDropRowSeatReference(profile, units, slot, 0);
            int instanceId = gameObject.GetInstanceID();
            if (expectedInstanceId != 0 && instanceId != expectedInstanceId) return true;   // seat reused: not ours
            if (!gameObject.activeInHierarchy)
                return TryDropRowSeatReference(profile, units, slot, instanceId);
            if (!gameObject.TryGetComponent<Archer>(out Archer archer) || archer == null)
                return TryDropRowSeatReference(profile, units, slot, instanceId);
            // An actor moved out of the current world layer is never sent through native leave;
            // only this owner's provably stale array reference is dropped.
            if (!MusketeerAccess.InWorld(archer))
                return TryDropRowSeatReference(profile, units, slot, instanceId);

#if KTC_GAME_248 || KTC_GAME_250
            if (capturedLease <= 0L)
                capturedLease = CapturedRowLife(profile, slot, instanceId);
#endif
            Formation current = archer.GetFormation();
            if (current != null)
            {
                if (current.Pointer != formation.Pointer)
                    return TryDropRowSeatReference(profile, units, slot, instanceId);   // foreign owner: never OnLeave
                // A seat classified with a captured life may hold a same-GO re-arm that is now
                // legitimately bound to this very formation: the old receipt owns only this
                // array's stale reference, never the new life's membership.
                if (capturedLease > 0L && !SameRowLife(archer, capturedLease, family))
                    return TryDropRowSeatReference(profile, units, slot, instanceId);
                if (!ShouldReleaseRowSeat(archer, formation, family)) return true;                     // legitimate member
            }
            else if (!SameRowLife(archer, capturedLease, family))
            {
                // No formation binding and no same-life proof: the same GameObject may have been
                // re-armed as a new life, so only this array's stale reference goes away and the
                // actor itself is never OnLeave-ed.
                return TryDropRowSeatReference(profile, units, slot, instanceId);
            }

            // Every actor-mutating path uses the one lawful window (authority/online/pause/Playing/
            // scene) so a synchronous Menu switch can never leak a native leave.
            if (!LawfulActorLeaveWindow(profile, family)) return false;
            formation.UnregisterUnit(occupant);     // native leave: clears the seat + OnLeaveFormation
            Il2CppReferenceArray<Formation.IFormationUnit> after = formation.units;
            bool cleared = after == null || slot >= after.Length || after[slot] == null;
#if KTC_GAME_248 || KTC_GAME_250
            if (cleared && archer.GetFormation() == null && SameRowLife(archer, capturedLease, family))
                DeactivateFormationBuffs(formation, archer);
#endif
            return cleared;
        }
        catch (Exception e)
        {
            LogFailureOnce("row-seat", e);
            return false;
        }
    }

    /// <summary>
    /// Drops this array's reference to a stale occupant without touching the occupant itself.
    /// Never writes when another owner already replaced the array or the seat content changed.
    /// </summary>
    private static bool TryDropRowSeatReference(FormationProfile profile,
        Il2CppReferenceArray<Formation.IFormationUnit> observed, int slot, int instanceId)
    {
        try
        {
            Formation formation = profile != null ? profile.Formation : null;
            if (formation == null) return true;
            Il2CppReferenceArray<Formation.IFormationUnit> current = formation.units;
            if (current == null || observed == null || current.Pointer != observed.Pointer) return true;
            if (slot < 0 || slot >= current.Length) return true;
            Formation.IFormationUnit occupant = current[slot];
            if (occupant == null) return true;
            if (instanceId != 0)
            {
                GameObject gameObject = occupant.GetGO;
                if (gameObject == null || gameObject.GetInstanceID() != instanceId) return true;
            }
            current[slot] = null;
            return true;
        }
        catch (Exception e)
        {
            LogFailureOnce("row-seat", e);
            return false;
        }
    }

    private static bool HasPendingMusketeerRollback(FormationProfile profile, int slot)
    {
        for (int i = 0; i < profile.PendingRollbacks.Count; i++)
        {
            MusketeerRollback pending = profile.PendingRollbacks[i];
            if (pending != null && pending.Slot == slot) return true;
        }
        return false;
    }

    private static void QueueMusketeerRollback(FormationProfile profile, int family, int slot,
        int instanceId, long lease, Archer seatlessActor, IntPtr typesPointer,
        Formation.UnitTypes[] typesBefore, Formation.UnitTypes[] typesWritten)
    {
        if (profile == null) return;
        try
        {
            for (int i = 0; i < profile.PendingRollbacks.Count; i++)
            {
                MusketeerRollback existing = profile.PendingRollbacks[i];
                if (existing.Slot == slot && existing.Family == family
                    && existing.GameObjectInstanceId == instanceId
                    && existing.TypesPointer == typesPointer && existing.Lease == lease)
                {
                    if (existing.SeatlessActor == null) existing.SeatlessActor = seatlessActor;
                    return;
                }
            }
            profile.PendingRollbacks.Add(new MusketeerRollback
            {
                Family = family,
                Slot = slot,
                GameObjectInstanceId = instanceId,
                Lease = lease,
                SeatlessActor = seatlessActor,
                TypesPointer = typesPointer,
                TypesBefore = typesBefore,
                TypesWritten = typesWritten
            });
            LogInfoOnce("rollback-pending", "directed recruit rollback pending; maintenance will retry");
        }
        catch { }
    }

    /// <summary>
    /// Retries every outstanding receipt (types CAS restore, then the seat, then a bound-but-seatless
    /// actor whose direct leave failed); a resolved receipt is dropped, the rest stay queued.
    /// </summary>
    private static void RetryPendingMusketeerRollbacks(FormationProfile profile)
    {
        for (int i = profile.PendingRollbacks.Count - 1; i >= 0; i--)
        {
            MusketeerRollback pending = profile.PendingRollbacks[i];
            if (pending == null)
            {
                profile.PendingRollbacks.RemoveAt(i);
                continue;
            }
            if (NetworkBigBoss.IsOnline && pending.Family != MusketeerFamily) continue;
            bool resolved = true;
            if (pending.TypesBefore != null && pending.TypesWritten != null)
            {
                resolved = TryRestoreDirectedTypes(profile, pending.TypesPointer,
                    pending.TypesBefore, pending.TypesWritten, pending.TypesBefore.Length);
            }
            if (resolved && pending.Slot >= 0)
                resolved = TryCleanupRowSeat(profile, pending.Family, pending.Slot,
                    pending.GameObjectInstanceId, pending.Lease);
            if (resolved && pending.SeatlessActor != null)
                resolved = TryFinishSeatlessLeave(profile, pending);
#if KTC_GAME_248 || KTC_GAME_250
            if (resolved && pending.SeatlessBoat != null)
                resolved = TryFinishRebuildBoatLeave(profile, pending);
#endif
            if (resolved) profile.PendingRollbacks.RemoveAt(i);
        }
    }

    /// <summary>
    /// True while this formation still owes a temporary-type restore (a receipt with a type
    /// snapshot is pending). While dirty, a leftover Archer-typed row seat is open, so every other
    /// Archer recruit for this formation is refused until the CAS restore completes or the array is
    /// confirmed to belong to another owner. Scoped to this formation and shared by both rows.
    /// </summary>
    internal static bool HasDirtyRowTypes(Formation formation)
    {
        try
        {
            if (!TryGetMatchingProfile(formation, out FormationProfile profile)) return false;
            for (int i = 0; i < profile.PendingRollbacks.Count; i++)
            {
                MusketeerRollback pending = profile.PendingRollbacks[i];
                if (pending != null && pending.TypesBefore != null && pending.TypesWritten != null)
                    return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static long BindingLeaseOf(Archer archer, int family)
    {
        try
        {
            return family switch
            {
                MusketeerFamily => MusketeerRuntime.BindingLease(archer),
                CrossbowFamily => CrossbowmanLifecycle.FormationLife(archer),
                HeroFamily => HeroArcherRuntime.FormationLife(archer),
                _ => 0L
            };
        }
        catch
        {
            return 0L;
        }
    }

    /// <summary>
    /// Same-life proof for a half-registered seat: only the exact life captured at recruit time
    /// may be sent through the native leave path. A different (or unknown) life may be a pooled
    /// re-arm of the same GameObject and only loses this array's stale reference. The readers are
    /// deliberately separate from the identity readers: a switched-off feature still owes the
    /// same-life seat accounting.
    /// </summary>
    private static bool SameRowLife(Archer archer, long capturedLease, int family)
    {
        try
        {
            if (capturedLease <= 0L) return false;
            return family switch
            {
                MusketeerFamily => MusketeerRuntime.MatchesBindingLease(archer, capturedLease),
                CrossbowFamily => CrossbowmanLifecycle.MatchesFormationLife(archer, capturedLease),
                HeroFamily => HeroArcherRuntime.MatchesFormationLife(archer, capturedLease),
                _ => false
            };
        }
        catch
        {
            return false;
        }
    }

    private static int SafeInstanceId(Archer archer)
    {
        try { return archer != null && archer.gameObject != null ? archer.gameObject.GetInstanceID() : 0; }
        catch { return 0; }
    }

    /// <summary>True while the reserved seat still holds the given GameObject instance.</summary>
    private static bool RowSeatHolds(FormationProfile profile, int slot, int instanceId)
    {
        try
        {
            Formation formation = profile != null ? profile.Formation : null;
            Il2CppReferenceArray<Formation.IFormationUnit> units = formation != null ? formation.units : null;
            if (units == null || instanceId == 0 || slot < 0 || slot >= units.Length) return false;
            Formation.IFormationUnit occupant = units[slot];
            if (occupant == null) return false;
            GameObject gameObject = occupant.GetGO;
            return gameObject != null && gameObject.GetInstanceID() == instanceId;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True while the archer's current formation is exactly the managed one.</summary>
    private static bool ArcherOwnsFormation(Archer archer, FormationProfile profile)
    {
        try
        {
            Formation formation = profile != null ? profile.Formation : null;
            if (formation == null || formation.Pointer != profile.FormationPointer) return false;
            Formation current = archer.GetFormation();
            return current != null && current.Pointer == formation.Pointer;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Retries the bound-but-seatless half of a failed transaction: another owner replaced the
    /// arrays, so native UnregisterUnit has no seat left to clear, and the direct leave failed.
    /// The captured actor is released only while its captured life still matches (same life for
    /// its row's career reader) and its current formation is exactly this one; an actor that is
    /// seated again, has a different life, is foreign or is already free is left alone. Returns
    /// true when the receipt no longer needs to be kept (released now, already resolved, or never
    /// ours to touch).
    /// </summary>
    private static bool TryFinishSeatlessLeave(FormationProfile profile, MusketeerRollback pending)
    {
        try
        {
            Archer archer = pending.SeatlessActor;
            if (archer == null) return true;                                 // destroyed: nothing left to release
            Formation formation = profile != null ? profile.Formation : null;
            if (formation == null || formation.Pointer != profile.FormationPointer) return true;
            if (!LawfulActorLeaveWindow(profile, pending.Family)) return false; // authority/pause/scene: keep the debt
            if (!SameRowLife(archer, pending.Lease, pending.Family)) return true;   // different/unknown life: never OnLeave
            if (!MusketeerAccess.InWorld(archer)) return false;              // temporarily foreign: keep the debt
            if (!PatchMusketeerFormation.IsDirectedActorLive(archer)) return false;  // not provably live: keep it
            Formation current = archer.GetFormation();
            if (current != null && current.Pointer != formation.Pointer) return true;
#if KTC_GAME_248 || KTC_GAME_250
            if (pending.RebuildUnits != null)
            {
                Formation.IFormationUnit oldOccupant = GetRebuildOccupant(pending);
                if (current == null && !pending.HalfJoined) return true;
                if (oldOccupant != null && formation.units?.Pointer == pending.RebuildUnits.Pointer)
                {
                    formation.UnregisterUnit(oldOccupant);
                    bool cleared = GetRebuildOccupant(pending) == null;
                    if (cleared) RemoveDeferredRebuildBuffs(archer, pending);
                    return cleared;
                }
            }
            else if (current == null) return true;
#else
            if (current == null) return true;
#endif
            if (AnyManagedSeatHolds(profile, pending.GameObjectInstanceId)) return true;
            archer.OnLeaveFormation();
            Formation after = archer.GetFormation();
#if KTC_GAME_248 || KTC_GAME_250
            if (after == null) RemoveDeferredRebuildBuffs(archer, pending);
#endif
            return after == null || after.Pointer != formation.Pointer;
        }
        catch (Exception e)
        {
            LogFailureOnce("row-seatless", e);
            return false;
        }
    }

    /// <summary>True while any seat of the managed formation holds the given GameObject instance.</summary>
    private static bool AnyManagedSeatHolds(FormationProfile profile, int instanceId)
    {
        try
        {
            Formation formation = profile != null ? profile.Formation : null;
            Il2CppReferenceArray<Formation.IFormationUnit> units = formation != null ? formation.units : null;
            if (units == null || instanceId == 0) return false;
            for (int i = 0; i < units.Length; i++)
            {
                Formation.IFormationUnit occupant = units[i];
                if (occupant == null) continue;
                GameObject gameObject = occupant.GetGO;
                if (gameObject != null && gameObject.GetInstanceID() == instanceId) return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Bounded top-up of one reserved rear row: the activation-time fill plus the same pass on the
    /// existing half-second maintenance tick, so a member that was grabbed/inert at banner time can
    /// still walk in later and a dead member's seat is refilled by an eligible one. Never scans the
    /// scene: musketeer candidates come from the identity career registry, crossbow candidates from
    /// the bounded owned registry, both bounded and nearest-first.
    /// </summary>
    private static void TopUpRow(FormationProfile profile, int family)
    {
        try
        {
            if (profile == null || !profile.Expanded || !RowReserved(profile, family)) return;
            if (!PlayingFor(family) || !NetworkBigBoss.HasWorldAuth || !IsCurrentScene(profile))
                return;
            Formation formation = profile.Formation;
            if (formation == null || !formation.enabled) return;

            int free = CountFreeRowSlots(profile, family);
            if (free <= 0) return;
            List<Archer> candidates = RowCandidates[family];
            if (Collect(formation, free, candidates, family) <= 0) return;

            for (int i = 0; i < candidates.Count; i++)
            {
                Archer archer = candidates[i];
                if (!IsEligible(archer, formation, family)) continue;
                if (!TryDirectedRecruit(profile, family, archer)) continue;
                if (--free <= 0) break;
            }
        }
        catch (Exception e)
        {
            LogFailureOnce(FamilyName(family) + "-topup", e);
        }
    }

    /// <summary>
    /// The live, playing gate for one row: the musketeer row keeps its existing feature-enabling
    /// predicate, the crossbow row uses its own switch-independent predicate. Never shared so a
    /// disabled musketeer feature can never stop the crossbow row (and vice versa).
    /// </summary>
    private static bool PlayingFor(int family)
        => (family == MusketeerFamily || !NetworkBigBoss.IsOnline) && PatchMusketeerFormation.DirectedFeaturePlaying(family);

    /// <summary>
    /// One directed native recruit into a reserved row seat. The target seat is advertised as
    /// Archer and every other empty seat an Archer could take is closed to Gap, so the marked
    /// career unit can only land in its own seat. Native TryRecruit writes in order
    /// RegisterUnit -> ConvertToSoldier -> _npcShieldUser -> _currentFormation, so a throw in the
    /// middle can leave the seat registered while the archer is not a member yet: success is
    /// therefore decided by that final state (seat holds this archer AND its GetFormation() is
    /// this formation), never by the return value alone. The temporary type write and the directed
    /// bypass are one transaction - a throw in either half still restores the cells this
    /// transaction actually wrote (only cells that still hold the written value are returned) and
    /// drops the bypass; a step that cannot be unwound leaves a coordinator receipt for the next
    /// maintenance pass instead of being forgotten. The captured life is the family's own stable
    /// number (binding lease / career formation life), never a sync generation.
    /// </summary>
    private static bool TryDirectedRecruit(FormationProfile profile, int family, Archer archer)
    {
        try
        {
            Formation formation = profile != null ? profile.Formation : null;
            if (formation == null || archer == null) return false;
            if (formation.Pointer != profile.FormationPointer || !IsCurrentScene(profile)) return false;
            int slot = NextFreeRowSlot(profile, family);
            if (slot < 0) return false;

            // Same-life proof for every rollback path: a life of 0 means the career runtime has no
            // proven life for this actor right now, so it is never recruited (and never
            // OnLeave-ed) on the strength of an unproven life.
            long lease = BindingLeaseOf(archer, family);
            if (lease <= 0L) return false;

            Il2CppStructArray<Formation.UnitTypes> types = formation.unitTypes;
            Il2CppReferenceArray<Formation.IFormationUnit> units = formation.units;
            if (types == null || units == null || types.Length == 0 || types.Length != units.Length
                || slot >= types.Length || units[slot] != null)
            {
                return false;
            }

            var snapshot = new Formation.UnitTypes[types.Length];
            var occupied = new bool[types.Length];
            for (int i = 0; i < types.Length; i++)
            {
                snapshot[i] = types[i];
                occupied[i] = units[i] != null;
            }
            if (!MusketeerFormationLayout.TryPlanDirected(snapshot, occupied, slot,
                    out Formation.UnitTypes[] temporary))
            {
                return false;
            }

            IntPtr arrayPointer = types.Pointer;
            int applied = 0;
            Exception failure = null;
            try
            {
                // The bypass, the temporary types and the real native recruit are ONE step: the
                // guard only lets this exact archer/formation pair through while the bypass is
                // armed AND the captured life/row identity still hold; the snapshot may only be
                // returned after the native call has completed or thrown.
                PatchMusketeerFormation.BeginDirected(archer, formation, family, lease);
                for (; applied < types.Length; applied++) types[applied] = temporary[applied];
                try { archer.TryRecruit(formation); }
                catch (Exception e) { failure = e; }
            }
            catch (Exception e)
            {
                failure = e;
            }
            finally
            {
                if (!TryRestoreDirectedTypes(profile, arrayPointer, snapshot, temporary,
                        Math.Min(applied + 1, snapshot.Length)))
                {
                    QueueMusketeerRollback(profile, family, -1, 0, 0L, archer, arrayPointer,
                        snapshot, temporary);
                }
                PatchMusketeerFormation.EndDirected();
            }

            if (DirectedSeatJoined(profile, family, slot, archer, lease))
            {
                // The host reconcile may synchronously trigger native callbacks (Convert/Enable/
                // Strip); the seat is only accepted after the same-life/identity/world state still
                // holds on the other side of that boundary.
                if (family == CrossbowFamily) PatchCrossbowFormation.OnSeated(archer);
                if (DirectedSeatJoined(profile, family, slot, archer, lease))
                {
#if KTC_GAME_248 || KTC_GAME_250
                    profile.RowSeatLives[slot - profile.RowStart] = (SafeInstanceId(archer), lease);
                    ApplyFormationBuffs(formation, archer);
#endif
                    SyncAdditiveStartOffset(profile);
                    LogInfoOnce("row-recruit", FamilyName(family) + " joined the rear row");
                    if (failure != null) LogFailureOnce(FamilyName(family) + "-recruit", failure);
                    return true;
                }
            }

            int instanceId = SafeInstanceId(archer);
            bool cleaned = TryCleanupRowSeat(profile, family, slot, instanceId, lease);
            if (cleaned && !RowSeatHolds(profile, slot, instanceId)
                && SameRowLife(archer, lease, family) && ArcherOwnsFormation(archer, profile))
            {
                // Another owner replaced the arrays mid-call: the seat (and therefore native
                // UnregisterUnit) is gone while this transaction's captured life is still bound.
                // The direct leave is only lawful while the actor is still in this world in a live
                // window; a foreign/paused/dead actor keeps the same-life debt as a receipt until
                // a lawful window returns (never a native leave into another world).
                bool left = false;
                if (LawfulActorLeaveWindow(profile, family) && MusketeerAccess.InWorld(archer)
                    && PatchMusketeerFormation.IsDirectedActorLive(archer))
                {
                    try
                    {
                        archer.OnLeaveFormation();
                        left = !ArcherOwnsFormation(archer, profile);
                    }
                    catch (Exception e) { LogFailureOnce("row-seatless", e); }
                }
                if (!left)
                    QueueMusketeerRollback(profile, family, slot, instanceId, lease, archer,
                        IntPtr.Zero, null, null);
            }
            else if (!cleaned)
            {
                QueueMusketeerRollback(profile, family, slot, instanceId, lease, archer,
                    IntPtr.Zero, null, null);
            }
            if (failure != null) LogFailureOnce(FamilyName(family) + "-recruit", failure);
            return false;
        }
        catch (Exception e)
        {
            LogFailureOnce(FamilyName(family) + "-recruit", e);
            return false;
        }
    }

    /// <summary>
    /// Returns cells this transaction wrote to their pre-transaction values. Only a cell that
    /// still holds the value this transaction wrote is restored (a cell someone else changed is
    /// theirs); the read-back decides completion so a failure can be retried from the coordinator
    /// receipt, and an array another owner replaced is never written.
    /// </summary>
    private static bool TryRestoreDirectedTypes(FormationProfile profile, IntPtr arrayPointer,
        Formation.UnitTypes[] before, Formation.UnitTypes[] written, int writtenCount)
    {
        try
        {
            Formation formation = profile != null ? profile.Formation : null;
            if (formation == null || formation.Pointer != profile.FormationPointer) return true;
            if (before == null || written == null) return true;
            if (!IsCurrentScene(profile)) return false;

            Il2CppStructArray<Formation.UnitTypes> current = formation.unitTypes;
            if (current == null || current.Pointer != arrayPointer || current.Length != before.Length)
                return true;   // replaced by another owner: nothing of ours is left in it

            int limit = Math.Min(Math.Max(writtenCount, 0), before.Length);
            for (int i = 0; i < limit; i++)
            {
                if (written[i] == before[i] || current[i] != written[i]) continue;
                current[i] = before[i];
            }
            for (int i = 0; i < before.Length; i++)
            {
                if (written[i] == before[i]) continue;
                if (current[i] == written[i]) return false;   // still ours: keep the receipt
            }
            return true;
        }
        catch (Exception e)
        {
            LogFailureOnce("directed-restore", e);
            return false;
        }
    }

    /// <summary>
    /// State-based success check: the seat holds this archer, the archer is bound to this
    /// formation, the captured positive life is still current for its row, the row identity is
    /// live and mutually exclusive with the other family, the unit is still in the current world
    /// layer, the row's own feature predicate is still playing, and this profile is still the
    /// current scene with authority. Never the raw return value. The pre-join free gate cannot be
    /// reused here because the archer is now bound to this formation.
    /// </summary>
    private static bool DirectedSeatJoined(FormationProfile profile, int family, int slot,
        Archer archer, long capturedLease)
    {
        try
        {
            Formation formation = profile != null ? profile.Formation : null;
            if (formation == null || formation.Pointer != profile.FormationPointer) return false;
            if (!IsCurrentScene(profile)) return false;
            if (!NetworkBigBoss.HasWorldAuth || (family != MusketeerFamily && NetworkBigBoss.IsOnline)) return false;
            if (!PlayingFor(family)) return false;
            if (!PatchMusketeerFormation.IsDirectedActorLive(archer)) return false;
            if (!MusketeerAccess.InWorld(archer)) return false;
            if (capturedLease <= 0L || !SameRowLife(archer, capturedLease, family)) return false;
            Il2CppReferenceArray<Formation.IFormationUnit> units = formation.units;
            if (units == null || slot < 0 || slot >= units.Length || units[slot] == null) return false;
            GameObject seated = units[slot].GetGO;
            if (seated == null || seated.GetInstanceID() != SafeInstanceId(archer)) return false;
            Formation current = archer.GetFormation();
            if (current == null || current.Pointer != formation.Pointer) return false;
            return family switch
            {
                MusketeerFamily => MusketeerIdentity.IsUnit(archer)
                    && !CrossbowmanLifecycle.IsCrossbowman(archer) && !HeroArcherRuntime.IsHero(archer),
                CrossbowFamily => CrossbowmanLifecycle.IsCrossbowman(archer)
                    && !MusketeerIdentity.IsUnit(archer) && !HeroArcherRuntime.IsHero(archer),
                HeroFamily => PatchHeroBannerFormation.HasRowIdentity(archer, formation.side),
                _ => false
            };
        }
        catch
        {
            return false;
        }
    }

    private static bool IsCandidateStillValid(FleetBoat boat, Formation formation,
        FormationProfile profile, Side requestedSide)
    {
        try
        {
            return NetworkBigBoss.HasWorldAuth && IsCurrentScene(profile)
                && boat != null && boat.Pointer != IntPtr.Zero
                && boat.gameObject != null && boat.gameObject.activeInHierarchy
                && boat.enabled && boat.transform != null
                && boat.transform.IsChildOf(Managers.Inst.world.gameLayer)
                && boat.Side == requestedSide
                && boat._boatNumber >= 1 && boat._boatNumber <= MaxFleetBoats
                && !boat.HasFormation && boat._currentFormation == null
                && boat._fsm != null
                && FleetBoat.State.CanJoinFormation(boat._fsm.Current)
                && boat.IsAccessible
                && boat.CanJoinFormation(Formation.FormationType.PlayerFormation,
                    requestedSide);
        }
        catch
        {
            return false;
        }
    }

    private static void ConvertEmptyReservedSlotsToGaps(FormationProfile profile)
    {
        if (profile == null || !profile.Expanded || profile.Formation == null) return;
        try
        {
            Il2CppStructArray<Formation.UnitTypes> types = profile.Formation.unitTypes;
            Il2CppReferenceArray<Formation.IFormationUnit> units = profile.Formation.units;
            if (types == null || units == null || types.Length != units.Length) return;

            for (int i = 0; i < profile.ReservedSlots.Length; i++)
            {
                int slot = profile.ReservedSlots[i];
                if (slot < 0 || slot >= types.Length) continue;
                if (units[slot] == null && types[slot] == Formation.UnitTypes.FleetBoat)
                    types[slot] = Formation.UnitTypes.Gap;
            }
        }
        catch (Exception e)
        {
            LogFailureOnce("empty-slot-gap", e);
        }
    }

    private static bool TryEnsureCoordinator(Formation formation)
    {
        try
        {
            if (!_coordinatorRegistered)
            {
                if (!ClassInjector.IsTypeRegisteredInIl2Cpp(
                        typeof(FleetBoatFormationCoordinator)))
                {
                    ClassInjector.RegisterTypeInIl2Cpp(
                        typeof(FleetBoatFormationCoordinator));
                }
                _coordinatorRegistered = true;
            }

            FleetBoatFormationCoordinator coordinator =
                formation.GetComponent<FleetBoatFormationCoordinator>();
            if (coordinator == null)
                coordinator = formation.gameObject.AddComponent<FleetBoatFormationCoordinator>();
            return coordinator != null;
        }
        catch (Exception e)
        {
            LogFailureOnce("coordinator-attach", e);
            return false;
        }
    }

    internal static void TickCoordinator(FleetBoatFormationCoordinator coordinator)
    {
        if (coordinator == null || coordinator.gameObject == null) return;
        FormationProfile profile;
        try
        {
            int gameObjectId = coordinator.gameObject.GetInstanceID();
            if (!ProfilesByGameObject.TryGetValue(gameObjectId, out profile)) return;
        }
        catch { return; }
        if (Time.unscaledTime < profile.NextMaintenanceAt) return;
        profile.NextMaintenanceAt = Time.unscaledTime + MaintenanceInterval;
        FleetGreekSquads.Maintain();

        if (!IsCurrentScene(profile))
        {
            if (profile.Formation != null && !profile.Formation.enabled
                && AllUnitsEmpty(profile.Formation))
            {
                if (TryRestoreBaseline(profile, true)) RemoveProfile(profile);
            }
            return;
        }

        if (!profile.Formation.enabled && AllUnitsEmpty(profile.Formation))
        {
            if (TryRetireInactiveProfile(profile, true))
                RemoveProfile(profile);
            return;
        }

        // Disabled or authority loss never hot-shrinks an active formation. Empty slots can
        // still be sealed locally because that does not touch any recruited FleetBoat state.
        ConvertEmptyReservedSlotsToGaps(profile);
        ReconcileRearRows(profile);
    }

    private static int FindSlot(Il2CppReferenceArray<Formation.IFormationUnit> units,
        int[] slots, int unitId)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            int slot = slots[i];
            if (slot >= units.Length || units[slot] == null) continue;
            GameObject registered = units[slot].GetGO;
            if (registered != null && registered.GetInstanceID() == unitId) return slot;
        }
        return -1;
    }

    private static void ExpandForActivation(FormationProfile profile, Kingdom kingdom,
        Transform sceneRoot, Side requestedSide, ActivationState state)
    {
        Formation formation = profile.Formation;
        if (profile.BaselineFleetSlot >= 0)
        {
            if (TryBuildCandidates(null, formation, kingdom, sceneRoot, requestedSide, state.Candidates))
                FleetGreekSquads.Select(formation, sceneRoot, requestedSide, state.Candidates);
            else
            {
                // A partial/invalid fleet snapshot must never reach directed boat recruitment.
                // Leave an empty fleet slot closed, but let the independent land rows compose.
                state.Candidates.Clear();
                FleetGreekSquads.Release(formation);
            }
        }

        if (!TryExpand(profile, state.Candidates.Count, RowRequested(MusketeerFamily),
                RowRequested(CrossbowFamily), RowRequested(HeroFamily)))
        {
            FleetGreekSquads.Release(formation);
            return;
        }
        state.Profile = profile;
        state.RequestedSide = requestedSide;
        state.Expanded = true;
    }

    private static void CompleteActivation(ActivationState state)
    {
        if (state == null || !state.Expanded || state.Profile == null) return;
        FormationProfile profile = state.Profile;
        try
        {
            Formation formation = profile.Formation;
            if (!NetworkBigBoss.HasWorldAuth || !IsCurrentScene(profile)
                || formation == null || !formation.enabled || formation.side != state.RequestedSide)
                return;

            for (int i = 0; i < state.Candidates.Count; i++)
            {
                FleetBoat boat = state.Candidates[i];
                if (!IsCandidateStillValid(boat, formation, profile, state.RequestedSide)) continue;
                try { boat.TryRecruit(formation); }
                catch (Exception e) { LogFailureOnce("try-recruit", e); }
            }
            ReconcileRearRows(profile);
            SyncAdditiveStartOffset(profile);
        }
        catch (Exception e)
        {
            LogFailureOnce("activate-postfix", e);
        }
        finally
        {
            if (profile.BaselineFleetSlot >= 0) FleetGreekSquads.Complete(profile.Formation);
            ConvertEmptyReservedSlotsToGaps(profile);
        }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.ActivateFormation))]
    private static class PlayerActivateFormationPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Player __instance, out ActivationState __state)
        {
            __state = new ActivationState();
            if (__instance == null || __instance._formation == null) return;

            Formation formation = __instance._formation;
            PruneStaleProfiles();
            RestoreOldInactiveProfile(formation);

            try
            {
                if (formation.enabled || formation.GetFormationType != Formation.FormationType.PlayerFormation)
                    return;

                Side requestedSide = Util.SideApproximately(__instance.transform.position.x);
#if KTC_GAME_248 || KTC_GAME_250
                __state.ActivatingFormation = formation;
                __state.PreviousActivation = _activateState;
                __state.RequestedSide = requestedSide;
                _activateState = __state;
                _activateFormationDepth++;
#else
                if (ModConfig.Enabled?.Value != true || !NetworkBigBoss.HasWorldAuth
                    || !AllUnitsEmpty(formation))
                    return;

                Managers managers = Managers.Inst;
                World world = managers?.world;
                Transform sceneRoot = world?.gameLayer;
                if (!IsActivePlayState(managers?.game)
                    || sceneRoot == null || !__instance.transform.IsChildOf(sceneRoot))
                    return;

                if (!TryCaptureProfile(formation, world, sceneRoot, out FormationProfile profile)
                    || profile.Expanded || !TryEnsureCoordinator(formation))
                    return;

                ExpandForActivation(profile, managers.kingdom, sceneRoot, requestedSide, __state);
#endif
            }
            catch (Exception e)
            {
                FleetGreekSquads.Release(formation);
                LogFailureOnce("activate-prefix", e);
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Player __instance, ActivationState __state)
        {
#if KTC_GAME_248 || KTC_GAME_250
            try { CompleteActivation(__state); }
            finally { ExitActivation(__state); }
#else
            CompleteActivation(__state);
#endif
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, ActivationState __state)
        {
#if KTC_GAME_248 || KTC_GAME_250
            ExitActivation(__state);
#endif
            if (__exception != null && __state != null && __state.Expanded && __state.Profile != null)
            {
                // Native exceptions skip Postfix. End pending reservations even when the
                // candidate was already embarked (which intentionally has no boarding timeout).
                try { FleetGreekSquads.Complete(__state.Profile.Formation); }
                catch (Exception e) { LogFailureOnce("activation-plan-finalizer", e); }
                if (AllUnitsEmpty(__state.Profile.Formation)) TryRestoreBaseline(__state.Profile, false);
            }
            return __exception;
        }
    }

#if KTC_GAME_248 || KTC_GAME_250
    private static Buffable ResolveBuffable(Archer archer)
        => archer == null ? null : (archer.Buffable ?? archer._buffable);

    private static void ApplyFormationBuffs(Formation formation, Archer archer)
    {
        Buffable buffable = ResolveBuffable(archer);
        if (buffable == null) return;
        var buffs = formation?.currentFormationBuffs;
        if (buffs == null) return;
        for (int i = 0; i < buffs.Count; i++)
        {
            try
            {
                BuffData buff = buffs[i];
                if (buff != null) buffable.ActivateBuff(buff);
            }
            catch (Exception e) { LogFailureOnce("row-buff-apply", e); }
        }
    }

    private static void DeactivateFormationBuffs(Formation formation, Archer archer)
    {
        Buffable buffable = ResolveBuffable(archer);
        if (buffable == null) return;
        var buffs = formation?.currentFormationBuffs;
        if (buffs == null) return;
        for (int i = 0; i < buffs.Count; i++)
        {
            try
            {
                BuffData buff = buffs[i];
                if (buff != null && buffable.IsBuffActive(buff.BuffType))
                    buffable.DeactivateBuff(buff.BuffType);
            }
            catch (Exception e) { LogFailureOnce("row-buff-remove", e); }
        }
    }

    private static List<BuffType> CaptureRebuildBuffTypes(Formation formation)
    {
        var buffs = formation.currentFormationBuffs;
        List<BuffType> types = null;
        if (buffs == null) return null;
        for (int i = 0; i < buffs.Count; i++)
        {
            try
            {
                BuffData buff = buffs[i];
                if (buff != null) (types ??= new List<BuffType>(buffs.Count)).Add(buff.BuffType);
            }
            catch (Exception e) { LogFailureOnce("row-buff-remove", e); }
        }
        return types;
    }

    private static void RemoveDeferredRebuildBuffs(Archer archer, MusketeerRollback pending)
    {
        if (pending.RebuildBuffTypes == null || archer.GetFormation() != null
            || !SameRowLife(archer, pending.Lease, pending.Family)) return;
        Buffable buffable = ResolveBuffable(archer);
        if (buffable == null) return;
        foreach (BuffType type in pending.RebuildBuffTypes)
        {
            try
            {
                if (buffable.IsBuffActive(type)) buffable.DeactivateBuff(type);
            }
            catch (Exception e) { LogFailureOnce("row-buff-remove", e); }
        }
    }

    private static long CapturedRowLife(FormationProfile profile, int slot, int id)
    {
        int index = slot - profile.RowStart;
        if (index < 0 || index >= profile.RowSeatLives.Length) return 0L;
        var life = profile.RowSeatLives[index];
        return life.Id == id ? life.Lease : 0L;
    }

    private static void ExitActivation(ActivationState state)
    {
        if (state == null || !ReferenceEquals(_activateState, state)) return;
        _activateState = state.PreviousActivation;
        _activateFormationDepth--;
    }

    private static void SanitizeSeatsBeforeNativeReload(FormationProfile profile)
    {
        for (int family = 0; family < FamilyCount; family++)
        {
            int[] slots = RowSlots(profile, family);
            for (int i = 0; i < slots.Length; i++)
                ReleaseBeforeNativeRebuild(profile, slots[i], family, beforeNativeReload: true);
        }
        for (int i = 0; i < profile.ReservedSlots.Length; i++)
            ReleaseBeforeNativeRebuild(profile, profile.ReservedSlots[i], -1, beforeNativeReload: true);
    }

    private static void PrepareProfileForNativeRebuild(Formation formation)
    {
        if (formation == null || formation.GetFormationType != Formation.FormationType.PlayerFormation
            || !TryGetMatchingProfile(formation, out FormationProfile profile) || !profile.Expanded
            || profile.PreparingNativeRebuild)
            return;

        profile.PreparingNativeRebuild = true;
        try
        {
            for (int family = 0; family < FamilyCount; family++)
            {
                int[] slots = RowSlots(profile, family);
                for (int i = 0; i < slots.Length; i++)
                    ReleaseBeforeNativeRebuild(profile, slots[i], family);
            }
            for (int i = 0; i < profile.ReservedSlots.Length; i++)
                ReleaseBeforeNativeRebuild(profile, profile.ReservedSlots[i], -1);

            // Seat indices in these receipts refer to the outgoing array. The release above
            // carried any unfinished native leave forward with its exact actor and old seat.
            for (int i = 0; i < profile.PendingRollbacks.Count; i++)
                profile.PendingRollbacks[i].Slot = -1;
            DropRebuildTypeReceipts(profile);

            formation.UnitSpacing = CopyBaselineSpacing(profile);
            formation.startOffset = profile.BaselineStartOffset;
            profile.Expanded = false;
        }
        finally
        {
            profile.PreparingNativeRebuild = false;
            if (profile.BaselineFleetSlot >= 0) FleetGreekSquads.Release(formation);
        }
    }

    private static void DropRebuildTypeReceipts(FormationProfile profile)
    {
        for (int i = profile.PendingRollbacks.Count - 1; i >= 0; i--)
        {
            MusketeerRollback pending = profile.PendingRollbacks[i];
            if (pending.TypesBefore != null && TryRestoreDirectedTypes(profile, pending.TypesPointer,
                    pending.TypesBefore, pending.TypesWritten, pending.TypesBefore.Length))
            {
                pending.TypesPointer = IntPtr.Zero;
                pending.TypesBefore = null;
                pending.TypesWritten = null;
            }
            if (pending.Slot < 0 && pending.TypesBefore == null && pending.SeatlessBoat == null
                && (pending.SeatlessActor == null || pending.Lease <= 0L))
                profile.PendingRollbacks.RemoveAt(i);
        }
    }

    private static Formation.IFormationUnit GetRebuildOccupant(MusketeerRollback pending)
    {
        Formation.IFormationUnit unit = pending.RebuildUnits[pending.RebuildSlot];
        GameObject root = unit?.GetGO;
        return root != null && root.GetInstanceID() == pending.GameObjectInstanceId ? unit : null;
    }

    private static bool TryFinishRebuildBoatLeave(FormationProfile profile, MusketeerRollback pending)
    {
        FleetBoat boat = pending.SeatlessBoat;
        Formation formation = profile.Formation;
        if (boat == null || boat.gameObject == null
            || boat.gameObject.GetInstanceID() != pending.GameObjectInstanceId
            || boat._currentFormation == null || boat._currentFormation.Pointer != profile.FormationPointer)
            return true;
        if (!LawfulActorLeaveWindow(profile, fleet: true) || boat.transform == null
            || !boat.transform.IsChildOf(Managers.Inst.world.gameLayer))
            return false;

        try
        {
            if (formation.units?.Pointer == pending.RebuildUnits.Pointer)
            {
                Formation.IFormationUnit unit = GetRebuildOccupant(pending);
                if (unit != null) formation.UnregisterUnit(unit);
                else boat.OnLeaveFormation();
            }
            else
            {
                if (AnyManagedSeatHolds(profile, pending.GameObjectInstanceId)) return true;
                boat.OnLeaveFormation();
            }
            return boat._currentFormation == null || boat._currentFormation.Pointer != formation.Pointer;
        }
        catch (Exception e)
        {
            LogFailureOnce("boat-native-rebuild", e);
            return false;
        }
    }

    private static void RetryFleetRebuildRollbacks(FormationProfile profile)
    {
        if (profile.PendingRollbacks.Count == 0 || !LawfulActorLeaveWindow(profile, fleet: true)) return;
        for (int i = profile.PendingRollbacks.Count - 1; i >= 0; i--)
        {
            MusketeerRollback pending = profile.PendingRollbacks[i];
            if (pending.SeatlessBoat != null && TryFinishRebuildBoatLeave(profile, pending))
                profile.PendingRollbacks.RemoveAt(i);
        }
    }

    private static void ReleaseBeforeNativeRebuild(FormationProfile profile, int slot, int family,
        bool beforeNativeReload = false)
    {
        try
        {
            Formation formation = profile.Formation;
            Il2CppReferenceArray<Formation.IFormationUnit> units = formation.units;
            if (units == null || units.Pointer != profile.ExpandedUnitsPointer
                || slot >= units.Length || units[slot] == null) return;
            Formation.IFormationUnit unit = units[slot];
            GameObject root = unit.GetGO;
            int id = root != null ? root.GetInstanceID() : 0;
            if (root == null || !root.activeInHierarchy)
            {
                TryDropRowSeatReference(profile, units, slot, id);
                return;
            }

            Formation owner = unit.GetFormation();
            bool foreign = owner != null && owner.Pointer != formation.Pointer;
            if (family < 0)
            {
                if (!foreign && owner != null && root.TryGetComponent<FleetBoat>(out FleetBoat boat)
                    && boat != null && MusketeerAccess.InWorld(boat))
                {
                    if (beforeNativeReload) return;    // native owns bound boats during teardown
                    var pending = new MusketeerRollback
                    {
                        Family = family, GameObjectInstanceId = id,
                        RebuildUnits = units, RebuildSlot = slot, SeatlessBoat = boat
                    };
                    if (!TryFinishRebuildBoatLeave(profile, pending)) profile.PendingRollbacks.Add(pending);
                    return;
                }
            }
            else if (!foreign && root.TryGetComponent<Archer>(out Archer archer)
                && archer != null && MusketeerAccess.InWorld(archer))
            {
                MusketeerRollback oldSeat = profile.PendingRollbacks.Find(receipt =>
                    receipt.Slot == slot && receipt.Family == family
                    && receipt.GameObjectInstanceId == id && receipt.Lease > 0L);
                long lease = oldSeat?.Lease ?? CapturedRowLife(profile, slot, id);
                bool halfJoined = owner == null && oldSeat != null;
                if ((owner != null || halfJoined) && SameRowLife(archer, lease, family))
                {
                    if (beforeNativeReload && !halfJoined)
                    {
                        // Native must see bound rear archers when it removes the active buffs.
                        // Keep their life proof in case native unregister fails after this.
                        profile.RowSeatLives[slot - profile.RowStart] = (id, lease);
                        return;
                    }

                    var pending = new MusketeerRollback
                    {
                        Family = family, GameObjectInstanceId = id, RebuildUnits = units,
                        RebuildSlot = slot, SeatlessActor = archer, Lease = lease, HalfJoined = halfJoined
                    };
                    try
                    {
                        if (LawfulActorLeaveWindow(profile, family))
                        {
                            formation.UnregisterUnit(unit);
                            if (archer.GetFormation() == null && GetRebuildOccupant(pending) == null
                                && SameRowLife(archer, lease, family))
                                DeactivateFormationBuffs(formation, archer);
                        }
                    }
                    finally
                    {
                        bool halfStillSeated = halfJoined && GetRebuildOccupant(pending) != null;
                        bool stillBound = ArcherOwnsFormation(archer, profile);
                        if (SameRowLife(archer, lease, family) && (stillBound || halfStillSeated))
                        {
                            if (stillBound) pending.RebuildBuffTypes = CaptureRebuildBuffTypes(formation);
                            profile.PendingRollbacks.Add(pending);
                        }
                        if (beforeNativeReload && halfStillSeated)
                            TryDropRowSeatReference(profile, units, slot, id);
                    }
                    return;
                }
            }

            // Vanilla reload can visit the outgoing array. Foreign and recycled actors
            // must never receive a leave through this formation's stale reference.
            TryDropRowSeatReference(profile, units, slot, id);
        }
        catch (Exception e)
        {
            LogFailureOnce("row-native-rebuild", e);
        }
    }

    private static void PrepareNativeRebuild(Formation formation)
    {
        try { PrepareProfileForNativeRebuild(formation); }
        catch (Exception e) { LogFailureOnce("native-rebuild-prefix", e); }
    }

    [HarmonyPatch(typeof(Formation), nameof(Formation.ReloadFormation))]
    private static class FormationReloadFormationPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Formation __instance)
        {
            try
            {
                if (!TryGetMatchingProfile(__instance, out FormationProfile profile)
                    || !profile.Expanded || profile.PreparingNativeRebuild)
                    return;

                SanitizeSeatsBeforeNativeReload(profile);
                DropRebuildTypeReceipts(profile);
                for (int i = 0; i < profile.PendingRollbacks.Count; i++)
                    profile.PendingRollbacks[i].Slot = -1;
                profile.AwaitingNativeReload = true;
            }
            catch (Exception e) { LogFailureOnce("reload-prefix", e); }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, Formation __instance)
        {
            try
            {
                if (TryGetMatchingProfile(__instance, out FormationProfile profile) && profile.AwaitingNativeReload)
                {
                    profile.AwaitingNativeReload = false;
                    PrepareProfileForNativeRebuild(__instance);
                }
            }
            catch (Exception e) { LogFailureOnce("reload-finalizer", e); }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(Formation), nameof(Formation.StartRecruiting))]
    private static class FormationStartRecruitingPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Formation __instance)
        {
            if (TryGetMatchingProfile(__instance, out FormationProfile profile))
                profile.AwaitingNativeReload = false;
            PrepareNativeRebuild(__instance);
        }

        [HarmonyPostfix]
        private static void Postfix(Formation __instance)
        {
            try
            {
                if (__instance == null || !__instance.enabled
                    || __instance.GetFormationType != Formation.FormationType.PlayerFormation)
                    return;
                if (TryGetMatchingProfile(__instance, out FormationProfile oldProfile))
                {
                    if (oldProfile.PreparingNativeRebuild || oldProfile.Expanded) return;
                    // Native StartRecruiting has replaced the array. The old baseline can no
                    // longer be restored, but any same-life actor debt still needs maintenance.
                    oldProfile.NeedsBaselineRestore = false;
                    DropRebuildTypeReceipts(oldProfile);
                    bool live = LiveRearRowWorld && IsCurrentScene(oldProfile);
                    if (live) RetryPendingMusketeerRollbacks(oldProfile);
                    if (!live || NetworkBigBoss.IsOnline) RetryFleetRebuildRollbacks(oldProfile);
                }

                Managers managers = Managers.Inst;
                World world = managers?.world;
                Transform sceneRoot = world?.gameLayer;
                if (ModConfig.Enabled?.Value != true || !NetworkBigBoss.HasWorldAuth
                    || !IsActivePlayState(managers?.game) || sceneRoot == null
                    || __instance.transform == null || !__instance.transform.IsChildOf(sceneRoot))
                    return;
                if (!TryCaptureProfile(__instance, world, sceneRoot, out FormationProfile profile, refresh: true)
                    || !TryEnsureCoordinator(__instance))
                    return;

                ActivationState activation = _activateFormationDepth > 0 ? _activateState : null;
                if (activation?.ActivatingFormation == null
                    || activation.ActivatingFormation.Pointer != __instance.Pointer)
                    activation = null;
                Side side = activation != null ? activation.RequestedSide : __instance.side;
                if (side != Side.Left && side != Side.Right) side = __instance.side;
                if (side != Side.Left && side != Side.Right) return;

                ActivationState state = activation ?? new ActivationState();
                state.Candidates.Clear();
                state.Profile = null;
                state.Expanded = false;
                ExpandForActivation(profile, managers.kingdom, sceneRoot, side, state);
                if (activation == null) CompleteActivation(state);
            }
            catch (Exception e)
            {
                FleetGreekSquads.Release(__instance);
                LogFailureOnce("start-recruiting-postfix", e);
            }
        }
    }
#endif

    [HarmonyPatch(typeof(Formation), nameof(Formation.UnregisterUnit))]
    private static class FormationUnregisterUnitPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Formation __instance,
            Formation.IFormationUnit __0, out UnregisterState __state)
        {
            __state = null;
            if (!TryGetMatchingProfile(__instance, out FormationProfile profile)
                || !profile.Expanded) return;
#if KTC_GAME_248 || KTC_GAME_250
            if (profile.AwaitingNativeReload || profile.PreparingNativeRebuild) return;
#endif
            try
            {
                GameObject root = __0?.GetGO;
                Il2CppReferenceArray<Formation.IFormationUnit> units = __instance.units;
                if (root == null || units == null) return;
                int id = root.GetInstanceID();
                int slot = FindSlot(units, profile.ReservedSlots, id);
                if (slot >= 0)
                {
                    __state = new UnregisterState { Profile = profile, Slot = slot, UnitsPointer = units.Pointer };
                    return;
                }
                for (int family = 0; family < FamilyCount; family++)
                {
                    slot = FindSlot(units, RowSlots(profile, family), id);
                    if (slot < 0) continue;
                    __state = new UnregisterState
                    {
                        Profile = profile, Slot = slot, Additive = true, UnitsPointer = units.Pointer
                    };
                    return;
                }
            }
            catch (Exception e) { LogFailureOnce("unregister-prefix", e); }
        }

        [HarmonyPostfix]
        private static void Postfix(UnregisterState __state)
        {
            if (__state == null || __state.Profile == null || __state.Slot < 0) return;
            try
            {
                Formation formation = __state.Profile.Formation;
                if (formation == null || formation.units == null || formation.unitTypes == null
                    || formation.units.Pointer != __state.UnitsPointer
                    || __state.Slot >= formation.units.Length
                    || __state.Slot >= formation.unitTypes.Length
                    || formation.units[__state.Slot] != null)
                {
                    return;
                }

                if (__state.Additive)
                {
                    SyncAdditiveStartOffset(__state.Profile);
                    return;
                }
                if (formation.unitTypes[__state.Slot] != Formation.UnitTypes.FleetBoat) return;
                formation.unitTypes[__state.Slot] = Formation.UnitTypes.Gap;
                if (!_unregisterCanaryLogged)
                {
                    _unregisterCanaryLogged = true;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        "[FleetBoatFormation] UnregisterUnit canary hit; empty boat slot sealed.");
                }
            }
            catch (Exception e)
            {
                LogFailureOnce("unregister-postfix", e);
            }
        }
    }

    [HarmonyPatch(typeof(Formation), nameof(Formation.OnDisable))]
    private static class FormationOnDisablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Formation __instance)
        {
            if (!TryGetMatchingProfile(__instance, out FormationProfile profile)
                || !AllUnitsEmpty(__instance)) return;
            if (!TryRetireInactiveProfile(profile, false)) return;

            RemoveProfile(profile);
            if (!_disableCanaryLogged)
            {
                _disableCanaryLogged = true;
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                    "[FleetBoatFormation] Formation.OnDisable canary hit; native layout restored.");
            }
        }
    }
}

/// <summary>
/// Local-only guard for at most four reserved slots on one player's Formation.
/// It owns no network or persistent state.
/// </summary>
public sealed class FleetBoatFormationCoordinator : MonoBehaviour
{
#if IL2CPP
    public FleetBoatFormationCoordinator(IntPtr pointer) : base(pointer) { }
#endif

    private void Update()
    {
#if !ANDROID && BIE
        using var frameWatch = new PatchDiag_FrameWatch.Probe(FrameWatchBucket.OtherUpd);
#endif
        PatchWorld_FleetBoatFormation.TickCoordinator(this);
    }

    private void OnDisable()
    {
        PatchWorld_FleetBoatFormation.TickCoordinator(this);
    }
}

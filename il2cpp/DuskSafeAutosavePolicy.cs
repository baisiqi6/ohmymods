namespace KingdomEnhancedMod;

internal static class DuskSafeAutosavePolicy
{
    internal const float DuskLockoutStartHour = 18.0f;

    internal struct State
    {
        internal bool HasSafeAutosaveRecord;
        internal int LastTotalDaysInReign;
        internal int LastIslandDays;
        internal bool NightSeenSinceLastSafeSave;
    }

    internal static bool ShouldBlockDuskBecomeSafe(bool modEnabled, bool hasWorldAuth, bool isLevelLoading,
        bool isDaytime, bool isSafe, float currentTime)
        => modEnabled && hasWorldAuth && !isLevelLoading && isDaytime && !isSafe
            && float.IsFinite(currentTime) && currentTime >= DuskLockoutStartHour && currentTime < 24.0f;

    internal static void SeedOnLevelLoaded(ref State state, int totalDaysInReign, int islandDays,
        bool isDaytime, bool isSafe)
    {
        state = default;
        if (isDaytime && isSafe)
        {
            state.HasSafeAutosaveRecord = true;
            state.LastTotalDaysInReign = totalDaysInReign;
            state.LastIslandDays = islandDays;
        }

        state.NightSeenSinceLastSafeSave = !isDaytime;
    }

    internal static void RecordBecomeUnsafe(ref State state, bool isDaytime)
    {
        if (!isDaytime) state.NightSeenSinceLastSafeSave = true;
    }

    internal static bool IsPureSafeAutosaveTrigger(bool inActiveGameRun, bool nativeCanSave,
        bool safeMet, bool saveNowMet, bool forceRetry)
        => inActiveGameRun && nativeCanSave && safeMet && !saveNowMet && !forceRetry;

    internal static bool EvaluatePureSafeAutosave(ref State state, bool modEnabled, bool hasWorldAuth,
        int totalDaysInReign, int islandDays)
    {
        if (!modEnabled || !hasWorldAuth) return true;

        bool sameRecordedDay = state.HasSafeAutosaveRecord && state.LastTotalDaysInReign == totalDaysInReign
            && state.LastIslandDays == islandDays;
        if (sameRecordedDay && !state.NightSeenSinceLastSafeSave) return false;

        state.HasSafeAutosaveRecord = true;
        state.LastTotalDaysInReign = totalDaysInReign;
        state.LastIslandDays = islandDays;
        state.NightSeenSinceLastSafeSave = false;
        return true;
    }
}

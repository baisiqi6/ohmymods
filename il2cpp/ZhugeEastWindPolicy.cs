using System;

namespace KingdomEnhancedMod;

internal sealed class ZhugeEastWindPolicy
{
    internal const float InvocationSeconds = 3.2f;
    internal const float ActiveSeconds = 60f;
    internal const float FadeSeconds = 2f;
    internal const float TotalDuration = InvocationSeconds + ActiveSeconds + FadeSeconds;
    internal const double PrayerCooldownHours = 12d;

    private bool _bloodMoonEpisodeTriggered;
    private float _elapsed = TotalDuration;

    internal float Elapsed => _elapsed;

    internal bool Invoking => _elapsed < InvocationSeconds;
    internal bool EastWindActive => _elapsed >= InvocationSeconds && _elapsed < InvocationSeconds + ActiveSeconds;
    internal bool Engaged => _elapsed < InvocationSeconds + ActiveSeconds;
    internal bool ShowDipper => ShowDipperFor(_elapsed);
    internal int DipperFrame => DipperFrameFor(_elapsed);
    internal float DipperAlpha(float nativeSkyAlpha) => DipperAlphaFor(_elapsed, nativeSkyAlpha);

    internal static bool ShowDipperFor(float elapsed) => elapsed < TotalDuration;

    internal static int DipperFrameFor(float elapsed)
        => elapsed < InvocationSeconds ? Math.Min((int)(elapsed * 7f / InvocationSeconds), 6)
            : 7 + (int)((elapsed - InvocationSeconds) / 0.30f) % 3;

    internal static float DipperAlphaFor(float elapsed, float nativeSkyAlpha)
    {
        float alpha = Math.Clamp(nativeSkyAlpha, 0.65f, 0.92f);
        float fade = Math.Clamp((elapsed - InvocationSeconds - ActiveSeconds) / FadeSeconds, 0f, 1f);
        return alpha * (1f - fade);
    }

    internal static bool CanUse(ZhugeCampaignRecord record, in ZhugeWorldTimeSnapshot world)
        => record != null && record.Unlocked && world.InPlayableWorld && world.IsPlaying
            && !world.IsSaving && world.HasWorldAuth && !world.IsChallenge;

    internal static bool PrayerCoolingDown(ZhugeCampaignRecord record, int reign, double absGameHours)
        => record?.LastPrayerAbsHours is double lastPrayer && record.LastPrayerReign == reign
            && absGameHours < lastPrayer + PrayerCooldownHours;

    internal bool CanPray(ZhugeCampaignRecord record, int reign, in ZhugeWorldTimeSnapshot world)
        => reign >= 0 && CanUse(record, world) && !Engaged && float.IsFinite(world.CurrentHour)
            && !PrayerCoolingDown(record, reign, world.AbsGameHours);

    // A false return leaves both wind state and the cooldown untouched. The payable owns the native refund.
    internal bool TryPray(ZhugeCampaignRecord record, int reign, in ZhugeWorldTimeSnapshot world, int paidCoins)
    {
        if (paidCoins != ZhugeStargazeAltar.Price || !CanPray(record, reign, world)) return false;
        record.LastPrayerReign = reign;
        record.LastPrayerAbsHours = world.AbsGameHours;
        _elapsed = 0f;
        return true;
    }

    internal bool Tick(ZhugeCampaignRecord record, int reign, in ZhugeWorldTimeSnapshot world)
    {
        if (!world.IsRedMoon) _bloodMoonEpisodeTriggered = false;
        if (!CanUse(record, world)) return false;

        if (float.IsFinite(world.DeltaTime) && world.DeltaTime > 0f && ShowDipper)
            _elapsed = Math.Min(_elapsed + world.DeltaTime, TotalDuration);

        if (!world.IsRedMoon || !world.IsNight || _bloodMoonEpisodeTriggered || reign < 0
            || !float.IsFinite(world.CurrentHour) || !float.IsFinite(world.DayStartHour)) return false;

        // Native day counters roll at midnight, while the event continues into the early morning.
        int nightDay = world.CurrentHour < world.DayStartHour && world.TotalDaysInReign > 0
            ? world.TotalDaysInReign - 1 : Math.Max(0, world.TotalDaysInReign);
        if (record.LastBloodMoonAutoReign == reign && record.LastBloodMoonAutoDay == nightDay)
        {
            _bloodMoonEpisodeTriggered = true;
            return false;
        }
        if (Engaged) return false;

        record.LastBloodMoonAutoReign = reign;
        record.LastBloodMoonAutoDay = nightDay;
        _bloodMoonEpisodeTriggered = true;
        _elapsed = 0f;
        return true;
    }
}

internal static class ZhugeEastWindFx
{
    internal const float FrameSeconds = 0.10f;
    internal const float Duration = ZhugeAtlasContract.EastWindFxCols * FrameSeconds;

    // 0..1 ingress, 2..6 sweep, 7 trailing wind.
    internal static int Frame(float elapsed)
        => Math.Clamp((int)(elapsed / FrameSeconds), 0, ZhugeAtlasContract.EastWindFxCols - 1);
}

internal static class ZhugeFireExtension
{
    internal const float DelaySeconds = 0.30f;
    internal const int QueueCapacity = 32;

    internal static bool TryPlan(float centerX, float colliderWidth, float campfireX, out int direction, out float nextX)
    {
        direction = centerX >= campfireX ? 1 : -1;
        nextX = centerX + direction * colliderWidth;
        return float.IsFinite(centerX) && float.IsFinite(campfireX)
            && float.IsFinite(colliderWidth) && colliderWidth > 0f && float.IsFinite(nextX);
    }
}

internal sealed class ZhugeGeneratedFireMarks
{
    internal const int Capacity = 256;
    private const double CellsPerUnit = 100d;

    private struct Mark
    {
        internal IntPtr Pointer;
        internal double CellX, CellY;
        internal int Frame;
    }

    private readonly Mark[] _marks = new Mark[Capacity];
    private int _next, _count;

    internal bool Contains(IntPtr pointer, float x, float y, int frame)
    {
        double cellX = Math.Floor(x * CellsPerUnit);
        double cellY = Math.Floor(y * CellsPerUnit);
        for (int i = 0; i < _count; i++)
        {
            ref Mark mark = ref _marks[i];
            // Unity may reuse the pointer on a later native spawn. The same-frame window belongs to this spawn.
            if (frame != mark.Frame) continue;
            if (pointer != IntPtr.Zero && pointer == mark.Pointer) return true;
            if (Math.Abs(cellX - mark.CellX) < 0.5d && Math.Abs(cellY - mark.CellY) < 0.5d) return true;
        }
        return false;
    }

    internal void Add(IntPtr pointer, float x, float y, int frame)
    {
        _marks[_next] = new Mark
        {
            Pointer = pointer,
            CellX = Math.Floor(x * CellsPerUnit),
            CellY = Math.Floor(y * CellsPerUnit),
            Frame = frame,
        };
        _next = (_next + 1) % Capacity;
        if (_count < Capacity) _count++;
    }

    internal void Clear() => _count = _next = 0;
}

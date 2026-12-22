using System;

namespace KingdomEnhancedMod;

internal readonly record struct SamuraiMusketeerFrames(int FirstFrame, int Count, double Seconds)
{
    internal int At(double progress) => FirstFrame + Math.Clamp((int)(progress * Count + 1e-9d), 0, Count - 1);
}

internal sealed record SamuraiMusketeerAtlasLayout(
    int CellWidth, int CellHeight, int Columns, int Rows, int FrameCount, float PixelsPerUnit,
    float PivotPixelX, float PivotPixelY, float MuzzlePixelX, float MuzzlePixelY,
    float AppearanceScale, bool DefaultFacingRight, SamuraiMusketeerFrames Idle,
    SamuraiMusketeerFrames Walk, SamuraiMusketeerFrames Run, SamuraiMusketeerFrames Aim,
    SamuraiMusketeerFrames Fire, SamuraiMusketeerFrames Reload, SamuraiMusketeerFrames Recover)
{
    internal (float X, float Y) NormalizedPivot => (PivotPixelX / CellWidth, 1f - PivotPixelY / CellHeight);

    internal (float X, float Y) AnchorToLocal(float pixelX, float pixelY)
        => ((pixelX - PivotPixelX) / PixelsPerUnit, (PivotPixelY - pixelY) / PixelsPerUnit);

    internal bool TryMapFrameToCell(int frame, out int col, out int row)
    {
        col = row = -1;
        if (frame < 0 || frame >= FrameCount) return false;

        // Idle, Walk and Run leave unused cells at the right edge of their rows.
        int cell = frame;
        if (frame >= Walk.FirstFrame) cell += Columns - Idle.Count;
        if (frame >= Run.FirstFrame) cell += Columns - Walk.Count;
        if (frame >= Aim.FirstFrame) cell += Columns - Run.Count;
        col = cell % Columns;
        row = cell / Columns;
        return true;
    }
}

internal static class SamuraiMusketeerAtlas
{
    internal const string AtlasResourceName = "KingdomEnhancedMod.SamuraiMusketeerAtlas.png";
    internal const string BlastFxResourceName = "SamuraiMusketeerBlastFx.png";
    internal const float MuzzleAimPixelX = 33f, MuzzleAimPixelY = 25f;
    internal const float BlastFxAttachPixelX = 32f, BlastFxAttachPixelY = 25f;

    // Gate-2 v3 manifest. Cell origins are at the top left.
    internal static readonly SamuraiMusketeerAtlasLayout DefaultLayout = new(
        50, 40, 7, 7, 44, 32f, 11f, 40f, 31f, 25f, 0.9f, true,
        new(0, 4, 1d), new(4, 6, 6d / 7d), new(10, 6, 0.6d),
        new(16, 2, 0.2d), new(18, 3, 0.3d), new(21, 20, 2d), new(41, 3, 0.3d));
}

internal sealed class SamuraiMusketeerAnimationState
{
    private const double BoundaryEpsilon = 1e-9d;
    private readonly SamuraiMusketeerAtlasLayout _layout;
    private MusketeerMotion _motion;
    private double _gaitPhase, _idleElapsed, _standNormalizedTime = double.NaN;
    private double _aimStart = double.NaN, _shot = double.NaN, _nextShot;
    private bool _aiming, _interruptAfterFire;
    private double _lastNow = double.NaN;

    internal SamuraiMusketeerAnimationState(SamuraiMusketeerAtlasLayout layout = null)
        => _layout = layout ?? SamuraiMusketeerAtlas.DefaultLayout;

    internal void SetMotion(MusketeerMotion motion, double now, double normalizedTime, double clipLength, float delta)
    {
        if (motion == MusketeerMotion.Unknown || !double.IsFinite(now) || now < 0d)
        {
            _motion = MusketeerMotion.Unknown;
            _shot = _aimStart = _lastNow = double.NaN;
            _idleElapsed = 0d;
            _standNormalizedTime = double.NaN;
            _aiming = false;
            return;
        }
        if (motion == MusketeerMotion.Idle)
        {
            if (_motion != motion) _idleElapsed = 0d;
            else if (normalizedTime != _standNormalizedTime && double.IsFinite(normalizedTime)
                && now > _lastNow && float.IsFinite(delta) && delta > 0f)
                _idleElapsed += Math.Min(delta, now - _lastNow);
            _standNormalizedTime = normalizedTime;
        }
        _lastNow = now;
        _motion = motion;
        if (IsMoving)
        {
            double duration = motion == MusketeerMotion.Walk ? _layout.Walk.Seconds : _layout.Run.Seconds;
            _gaitPhase = MusketeerAtlas.TryLocomotionPhaseSeconds(normalizedTime, clipLength, duration, out double gait)
                ? gait / duration : double.NaN;
        }
        if (IsMoving && double.IsFinite(_shot))
        {
            _interruptAfterFire = true;
            if (now - _shot + BoundaryEpsilon >= _layout.Fire.Seconds) _shot = double.NaN;
        }
    }

    internal void SetAiming(bool aiming, double now)
    {
        if (_aiming == aiming || !double.IsFinite(now)) return;
        _aiming = aiming;
        _aimStart = aiming ? now : double.NaN;
    }

    internal void NotifyShot(double now, double nextEligibleShotTime)
    {
        if (!double.IsFinite(now) || now < 0d) return;
        _shot = now;
        _nextShot = double.IsFinite(nextEligibleShotTime) ? nextEligibleShotTime : now;
        _interruptAfterFire = IsMoving;
    }

    internal int FrameAt(double now)
    {
        if (!double.IsFinite(now) || _motion == MusketeerMotion.Unknown) return -1;
        if (double.IsFinite(_shot))
        {
            double elapsed = Math.Max(0d, now - _shot);
            if (elapsed + BoundaryEpsilon < _layout.Fire.Seconds) return _layout.Fire.At(elapsed / _layout.Fire.Seconds);
            elapsed -= _layout.Fire.Seconds;
            if (!_interruptAfterFire && !IsMoving)
            {
                double reloadWindow = Math.Max(0d,
                    _nextShot - _shot - _layout.Fire.Seconds - _layout.Recover.Seconds - _layout.Aim.Seconds);
                if (elapsed + BoundaryEpsilon < reloadWindow) return _layout.Reload.At(elapsed / reloadWindow);
                elapsed -= reloadWindow;
                if (elapsed + BoundaryEpsilon < _layout.Recover.Seconds) return _layout.Recover.At(elapsed / _layout.Recover.Seconds);
                if (_aiming) _aimStart = _shot + _layout.Fire.Seconds + reloadWindow + _layout.Recover.Seconds;
            }
            _shot = double.NaN;
        }
        if (IsMoving)
        {
            if (!double.IsFinite(_gaitPhase)) return -1;
            return (_motion == MusketeerMotion.Walk ? _layout.Walk : _layout.Run).At(_gaitPhase);
        }
        if (_aiming) return _layout.Aim.At(Math.Clamp((now - _aimStart) / _layout.Aim.Seconds, 0d, 1d));
        if (_motion == MusketeerMotion.Gun) return _layout.Aim.At(1d);
        double idlePhase = (_idleElapsed + BoundaryEpsilon) % _layout.Idle.Seconds;
        // Cumulative holds from Gate-2 v3: 0.32, 0.20, 0.28, 0.20 seconds.
        return _layout.Idle.FirstFrame + (idlePhase switch
        {
            < 0.32d => 0,
            < 0.52d => 1,
            < 0.80d => 2,
            _ => 3
        });
    }

    private bool IsMoving => _motion == MusketeerMotion.Walk || _motion == MusketeerMotion.Run;
}

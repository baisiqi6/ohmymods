using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

public readonly struct TeleporterStation
{
    public readonly long Key;
    public readonly float X;
    public readonly bool IsLive;

    public TeleporterStation(long key, float x, bool isLive)
    {
        Key = key;
        X = x;
        IsLive = isLive;
    }
}

public static class TeleporterNetworkPolicy
{
    public struct DirectionalInputState
    {
        public int HeldDirection;
        public float RepeatCooldown;
    }

    public readonly struct BeaconAssignment
    {
        public readonly long Key;
        public readonly bool IsDockPortal;
        public readonly int PaletteSlot;
        public readonly (byte R, byte G, byte B) Primary, Highlight, Shadow;

        public BeaconAssignment(long key, bool isDockPortal, int paletteSlot,
            (byte, byte, byte) primary, (byte, byte, byte) highlight, (byte, byte, byte) shadow)
        {
            Key = key;
            IsDockPortal = isDockPortal;
            PaletteSlot = paletteSlot;
            Primary = primary;
            Highlight = highlight;
            Shadow = shadow;
        }
    }

    private static readonly BeaconAssignment[] Palette =
    {
        new(0, false, 0, (245, 194, 66), (255, 237, 156), (143, 99, 37)),
        new(0, false, 1, (56, 212, 122), (174, 255, 190), (26, 111, 65)),
        new(0, false, 2, (232, 74, 95), (255, 169, 175), (128, 37, 61)),
        new(0, false, 3, (168, 100, 245), (226, 186, 255), (87, 47, 148)),
        new(0, false, 4, (242, 133, 48), (255, 211, 145), (146, 65, 29)),
        new(0, false, 5, (50, 201, 184), (167, 255, 231), (25, 106, 103))
    };

    public static void SortStations(ReadOnlySpan<TeleporterStation> raw, List<TeleporterStation> destination)
    {
        destination.Clear();
        foreach (var station in raw)
            if (station.IsLive && float.IsFinite(station.X))
                destination.Add(station);
        destination.Sort(CompareStations);
    }

    internal static int CompareStations(TeleporterStation a, TeleporterStation b)
    {
        int byX = a.X.CompareTo(b.X);
        return byX != 0 ? byX : a.Key.CompareTo(b.Key);
    }

    public static int ChooseInitialIndex(IReadOnlyList<TeleporterStation> sorted, long entranceKey, long linkedKey)
    {
        if (sorted.Count == 0) return -1;
        if (linkedKey != 0 && linkedKey != entranceKey)
        {
            int linked = IndexOf(sorted, linkedKey);
            if (linked >= 0) return linked;
        }
        int entrance = IndexOf(sorted, entranceKey);
        return Nearest(sorted, entrance >= 0 ? sorted[entrance].X : float.NaN, entranceKey);
    }

    private static int IndexOf(IReadOnlyList<TeleporterStation> sorted, long key)
    {
        for (int i = 0; i < sorted.Count; i++)
            if (sorted[i].Key == key) return i;
        return -1;
    }

    private static int Nearest(IReadOnlyList<TeleporterStation> sorted, float x, long entranceKey)
    {
        int best = -1;
        double distance = double.PositiveInfinity;
        for (int i = 0; i < sorted.Count; i++)
        {
            if (sorted.Count >= 2 && sorted[i].Key == entranceKey) continue;
            double d = float.IsFinite(x) ? Math.Abs((double)sorted[i].X - x) : 0;
            if (best < 0 || d < distance)
            {
                best = i;
                distance = d;
            }
        }
        return best;
    }

    public static int NormalizeAxis(float rawAxis) =>
        !float.IsFinite(rawAxis) ? 0 : rawAxis <= -0.45f ? -1 : rawAxis >= 0.45f ? 1 : 0;

    public static int StepDirectionInput(ref DirectionalInputState state, int direction, float dt,
        float initialRepeatDelay = 0.32f, float repeatInterval = 0.22f)
    {
        if (direction == 0)
        {
            state = default;
            return 0;
        }
        if (direction != state.HeldDirection)
        {
            state.HeldDirection = direction;
            state.RepeatCooldown = initialRepeatDelay;
            return direction;
        }
        if (float.IsFinite(dt) && dt > 0) state.RepeatCooldown -= dt;
        if (state.RepeatCooldown > 0) return 0;
        state.RepeatCooldown = repeatInterval;
        return direction;
    }

    public static int WrapIndex(int index, int count)
    {
        if (count <= 0) return -1;
        int remainder = index % count;
        return remainder < 0 ? remainder + count : remainder;
    }

    public static int ReconcileSelectionIndex(IReadOnlyList<TeleporterStation> sorted,
        long previousSelectedKey, float previousSelectedX, long entranceKey)
    {
        int index = IndexOf(sorted, previousSelectedKey);
        return index >= 0 ? index : Nearest(sorted, previousSelectedX, entranceKey);
    }

    public static float RefreshTimeRemaining(float currentRemaining, float nativeTimeout, float minOnSwitch = 5f)
    {
        if (!float.IsFinite(nativeTimeout) || nativeTimeout <= 0f) nativeTimeout = 10f;
        if (float.IsNaN(currentRemaining)) currentRemaining = minOnSwitch;
        return Math.Clamp(currentRemaining, minOnSwitch, MathF.Max(minOnSwitch, nativeTimeout));
    }

    public static bool ShouldSnapCamera(float cameraX, float targetX, float snapThreshold = 18f) =>
        !float.IsFinite(cameraX) || MathF.Abs(cameraX - targetX) > snapThreshold;

    public static int FindDockPortalIndex(IReadOnlyList<TeleporterStation> sorted, bool hasDockReference,
        float dockX, float dockMaxDistance = 28f)
    {
        if (!hasDockReference || !float.IsFinite(dockX)) return -1;
        int best = -1;
        float distance = dockMaxDistance;
        for (int i = 0; i < sorted.Count; i++)
        {
            float d = MathF.Abs(sorted[i].X - dockX);
            if (d <= dockMaxDistance && (best < 0 || d < distance))
            {
                best = i;
                distance = d;
            }
        }
        return best;
    }

    public static void AssignBeacons(IReadOnlyList<TeleporterStation> sorted, bool hasDockReference,
        float dockX, List<BeaconAssignment> destination, float dockMaxDistance = 28f)
    {
        destination.Clear();
        int dock = FindDockPortalIndex(sorted, hasDockReference, dockX, dockMaxDistance);
        int ordinal = 0;
        for (int i = 0; i < sorted.Count; i++)
        {
            long key = sorted[i].Key;
            if (i == dock)
                destination.Add(new(key, true, -1, (56, 182, 255), (184, 242, 255), (22, 90, 138)));
            else
            {
                var palette = Palette[ordinal++ % Palette.Length];
                destination.Add(new(key, false, palette.PaletteSlot, palette.Primary, palette.Highlight, palette.Shadow));
            }
        }
    }
}

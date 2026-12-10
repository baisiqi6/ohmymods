using System;

namespace KingdomEnhancedMod;

internal static class RolePortraitLayout
{
    private static readonly string[] ExactPoseMarkers = { "die", "dead", "hit" };
    private static readonly string[] SuffixedPoseMarkers =
        { "slash", "attack", "death", "hurt", "jump", "fall", "swim", "sleep", "smoke", "vanish" };

    internal static bool IsTransientPose(string pose)
    {
        if (string.IsNullOrEmpty(pose)) return false;
        foreach (string marker in ExactPoseMarkers)
            if (HasPoseMarker(pose, marker, exact: true)) return true;
        foreach (string marker in SuffixedPoseMarkers)
            if (HasPoseMarker(pose, marker, exact: false)) return true;
        return false;
    }

    private static bool HasPoseMarker(string pose, string marker, bool exact)
    {
        int index = -1;
        while ((index = pose.IndexOf(marker, index + 1, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            if (index != 0 && char.IsLetter(pose[index - 1])
                && !(char.IsUpper(pose[index]) && char.IsLower(pose[index - 1]))) continue;

            int end = index + marker.Length;
            if (!exact || end == pose.Length || !char.IsLetter(pose[end])
                || (char.IsUpper(pose[end]) && !char.IsUpper(pose[end - 1]))) return true;
        }
        return false;
    }

    internal static int ScorePortraitClip(string key, string clipName, string originalName, bool overridden)
    {
        if (string.IsNullOrEmpty(clipName) || IsTransientPose(clipName) || HasMarker(clipName, "transition")) return 0;

        bool fishing = HasMarker(clipName, "fish");
        if (key == "ninja.attack" && (fishing || HasMarker(clipName, "merchant"))) return 0;
        if (key == "ninja.fisher" && (HasMarker(clipName, "catch") || HasMarker(clipName, "throw"))) return 0;

        bool standing = IsStandingClip(clipName) || (overridden && IsStandingClip(originalName));
        bool moving = HasMarker(clipName, "run") || HasMarker(clipName, "walk");
        int baseScore = key == "ninja.fisher" && fishing
            ? (standing ? (HasMarker(clipName, "fishing") ? 8 : 10) : (moving ? 0 : 6))
            : (standing ? 4 : (moving ? 0 : 2));
        return baseScore > 0 && overridden ? baseScore + 1 : baseScore;
    }

    private static bool IsStandingClip(string name) => HasMarker(name, "idle") || HasMarker(name, "stand");

    private static bool HasMarker(string name, string marker) =>
        name?.Contains(marker, StringComparison.OrdinalIgnoreCase) == true;

    // Pixel rows use a bottom-left origin, as in Texture2D.GetPixels32.
    internal static (int X, int Y, int Width, int Height) FindAlphaBounds(
        ReadOnlySpan<byte> alphas, int width, int height, byte threshold = 10)
    {
        if (width <= 0 || height <= 0 || (long)width * height > alphas.Length) return default;

        int minX = width, minY = height, maxX = -1, maxY = -1;
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                if (alphas[row + x] <= threshold) continue;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }
        return maxX < 0 ? default : (minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    // IMGUI uses a top-left origin. Align the visible bottom to the slot's foot line.
    internal static (float X, float Y, float Width, float Height) FitUniformHeight(
        float texW, float texH, float slotX, float slotY, float slotW, float slotH, float targetHeight)
    {
        if (!(texW > 0 && texH > 0 && slotW > 0 && slotH > 0 && targetHeight > 0)) return default;

        float drawH = targetHeight;
        float drawW = texW * (targetHeight / texH);
        if (drawW > slotW)
        {
            drawH *= slotW / drawW;
            drawW = slotW;
        }
        return (slotX + (slotW - drawW) / 2f, slotY + slotH - drawH, drawW, drawH);
    }
}

using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal readonly struct ArtefactMonumentSkinSpec
{
    internal readonly string ResourceName;
    internal readonly (float X, float Y)[] OrbAnchors;
    internal readonly float UnlockLocalX, SwitchLocalX;

    internal ArtefactMonumentSkinSpec(string resourceName, (float X, float Y)[] orbAnchors,
        float unlockLocalX, float switchLocalX)
        => (ResourceName, OrbAnchors, UnlockLocalX, SwitchLocalX) = (resourceName, orbAnchors, unlockLocalX, switchLocalX);
}

internal static class ArtefactOrbitArtContract
{
    internal const string OrbsResourceName = "KingdomEnhancedMod.ArtefactOrbitOrbs.png";
    internal const int MonumentWidth = 184, MonumentHeight = 112, OrbSize = 16, OrbFrames = 4;
    internal const float PixelsPerUnit = 32f, OrbitShrineHalfWidth = 2.85f;
    internal static readonly (float X, float Y) MonumentPivot = (0.5f, 0f), OrbPivot = (0.5f, 0.5f);

    internal static readonly ArtefactMonumentSkinSpec NorseSkin = new(
        "KingdomEnhancedMod.ArtefactOrbitMonumentNorse.png",
        new[] { (-55f / 32f, 64f / 32f), (-42f / 32f, 85f / 32f), (-19f / 32f, 95f / 32f), (2f / 32f, 85f / 32f), (15f / 32f, 65f / 32f) },
        -0.59375f, 1.40625f);

    internal static readonly ArtefactMonumentSkinSpec GreeceSkin = new(
        "KingdomEnhancedMod.ArtefactOrbitMonumentGreece.png",
        new[] { (-54f / 32f, 75f / 32f), (-42f / 32f, 90f / 32f), (-23f / 32f, 95f / 32f), (-4f / 32f, 90f / 32f), (8f / 32f, 75f / 32f) },
        -0.71875f, 1.25000f);

    internal static readonly ArtefactMonumentSkinSpec EgyptSkin = new(
        "KingdomEnhancedMod.ArtefactOrbitMonumentEgypt.png",
        new[] { (-54f / 32f, 89f / 32f), (-38f / 32f, 89f / 32f), (-22f / 32f, 89f / 32f), (-7f / 32f, 89f / 32f), (9f / 32f, 89f / 32f) },
        -0.68750f, 1.65625f);

    internal static ArtefactMonumentSkinSpec ForBiome(int biome) => biome switch
    {
        CrossWorldArtefactsPolicy.GreeceBiomeIndex => GreeceSkin,
        CrossWorldArtefactsPolicy.EgyptBiomeIndex => EgyptSkin,
        _ => NorseSkin
    };
}

internal static class ArtefactOrbitPolicy
{
    internal const int MaxExtensionSlots = 5, SwitchSlotPrice = 1;
    internal const float RotateAnimationDuration = 0.30f, ReadyFlashDuration = 0.28f;
    internal const float OrbitShrineHalfWidth = ArtefactOrbitArtContract.OrbitShrineHalfWidth;

    internal static int UnlockPrice(int unlockedSlots) => unlockedSlots switch
    {
        0 => 12,
        1 => 24,
        2 => 36,
        3 => 48,
        4 => 60,
        _ => 0
    };
    internal static float ClampNonNeg(float value) => float.IsFinite(value) && value > 0f ? value : 0f;
    internal static bool IsItem(int item) => item is >= 1 and <= CrossWorldArtefactsPolicy.MaximumItemType;
    internal static int RequiredForeignShrines(bool egyptAvailable) => egyptAvailable ? 2 : 1;

    internal static float ComputeIconScale(float visibleWidth, float visibleHeight)
    {
        float maxDim = MathF.Max(visibleWidth, visibleHeight);
        if (!(maxDim > 0.001f) || !float.IsFinite(maxDim)) return 1f;
        return Math.Clamp(0.78f / maxDim, 0.58f, 1.28f);
    }

    internal static (float R, float G, float B) ResolveRealmAccent(int itemType) => itemType switch
    {
        1 or 3 or 4 => (0.42f, 0.84f, 1.00f),
        2 => (0.46f, 0.96f, 0.88f),
        5 => (1.00f, 0.56f, 0.22f),
        6 or 7 or 8 => (1.00f, 0.84f, 0.38f),
        9 or 12 => (1.00f, 0.80f, 0.26f),
        10 or 11 => (0.34f, 0.92f, 0.82f),
        _ => (1f, 1f, 1f)
    };

    internal static bool CanShowMonument(bool enabled, bool authority, bool challenge, int biome,
        bool egyptAvailable, bool nativeShrineInTown, bool foreignShrinesInTown)
        => enabled && authority && !challenge && CrossWorldArtefactsPolicy.FirstItem(biome, egyptAvailable) != 0
            && nativeShrineInTown && foreignShrinesInTown;

    internal static (float X, float Y, float Z) ComputeOrbitOffset(int index, int count, float time, float facing)
    {
        float dir = facing < 0f ? 1f : -1f;
        float bob = MathF.Sin(time * 2.7f + index * 0.9f) * 0.08f;
        float backX, y;
        if (count <= 3)
        {
            float step = index - (count - 1) * 0.5f;
            backX = 0.86f + index * 0.54f;
            y = 2.25f + step * 0.28f - step * step * 0.11f;
        }
        else
        {
            int lowerCount = count == 4 ? 2 : 3;
            if (index < lowerCount)
            {
                backX = 0.84f + index * (count == 4 ? 0.60f : 0.58f);
                y = index == 1 ? 2.22f : 2.04f;
            }
            else
            {
                int upperIndex = index - lowerCount;
                backX = (count == 4 ? 1.12f : 1.13f) + upperIndex * 0.58f;
                y = count == 5 && upperIndex == 1 ? 2.84f : 2.74f;
            }
        }
        return (dir * backX, y + bob, -0.035f - index * 0.015f);
    }
}

internal sealed class ArtefactOrbitEntry
{
    internal readonly int ItemType;
    internal float RemainingCooldown, FlashRemaining;

    internal ArtefactOrbitEntry(int itemType, float remainingCooldown, float flashRemaining = 0f)
        => (ItemType, RemainingCooldown, FlashRemaining) = (itemType,
            ArtefactOrbitPolicy.ClampNonNeg(remainingCooldown), flashRemaining);
}

internal readonly struct ShrinePurchaseOutcome
{
    internal readonly int NewHandItem, OutgoingIndex;
    internal readonly float NewHandCd;
    internal readonly bool FromOrbit;
    internal ShrinePurchaseOutcome(int item, float cd, int outgoingIndex = -1, bool fromOrbit = false)
        => (NewHandItem, NewHandCd, OutgoingIndex, FromOrbit) = (item, cd, outgoingIndex, fromOrbit);
}

internal sealed class ArtefactOrbitPlayerState
{
    internal int UnlockedSlots { get; private set; }
    internal int EnabledSlots { get; private set; }
    internal readonly List<ArtefactOrbitEntry> Orbit = new();
    internal int HandItem;
    internal float HandRemainingCd;

    internal ArtefactOrbitPlayerState(int unlocked = 0, int enabled = 0)
    {
        UnlockedSlots = Math.Clamp(unlocked, 0, ArtefactOrbitPolicy.MaxExtensionSlots);
        EnabledSlots = Math.Clamp(enabled, 0, UnlockedSlots);
    }

    internal bool UnlockNextSlot()
    {
        if (UnlockedSlots >= ArtefactOrbitPolicy.MaxExtensionSlots) return false;
        EnabledSlots = ++UnlockedSlots;
        return true;
    }

    internal bool CycleEnabledSlots(out int dissipated)
    {
        dissipated = 0;
        if (UnlockedSlots == 0) return false;
        EnabledSlots = (EnabledSlots + 1) % (UnlockedSlots + 1);
        dissipated = Math.Max(0, Orbit.Count - EnabledSlots);
        if (dissipated > 0) Orbit.RemoveRange(EnabledSlots, dissipated);
        return true;
    }

    internal int IndexOf(int item)
    {
        for (int i = 0; i < Orbit.Count; i++)
            if (Orbit[i].ItemType == item) return i;
        return -1;
    }

    internal bool TryRotate(int currentHandItem, float currentHandCd, out int nextHandItem,
        out float nextHandCd, out int outgoingTailIndex)
    {
        nextHandItem = currentHandItem;
        nextHandCd = ArtefactOrbitPolicy.ClampNonNeg(currentHandCd);
        outgoingTailIndex = -1;
        if (EnabledSlots == 0 || Orbit.Count == 0) return false;
        var front = Orbit[0];
        Orbit.RemoveAt(0);
        nextHandItem = front.ItemType;
        nextHandCd = front.RemainingCooldown;
        if (currentHandItem > 0 && IndexOf(currentHandItem) < 0)
        {
            Orbit.Add(new ArtefactOrbitEntry(currentHandItem, currentHandCd));
            outgoingTailIndex = Orbit.Count - 1;
        }
        return true;
    }

    internal void ApplyShrinePurchase(int oldHandItem, float oldHandCd, int boughtItem, out ShrinePurchaseOutcome outcome)
    {
        if (boughtItem <= 0)
        {
            outcome = new ShrinePurchaseOutcome(0, 0f);
            return;
        }
        if (boughtItem == oldHandItem)
        {
            outcome = new ShrinePurchaseOutcome(boughtItem, ArtefactOrbitPolicy.ClampNonNeg(oldHandCd));
            return;
        }

        int index = IndexOf(boughtItem);
        if (index >= 0)
        {
            outcome = new ShrinePurchaseOutcome(boughtItem, Orbit[index].RemainingCooldown, index, true);
            if (oldHandItem > 0) Orbit[index] = new ArtefactOrbitEntry(oldHandItem, oldHandCd);
            else Orbit.RemoveAt(index);
            return;
        }

        if (oldHandItem > 0 && Orbit.Count < EnabledSlots)
        {
            outcome = new ShrinePurchaseOutcome(boughtItem, 0f, Orbit.Count);
            Orbit.Add(new ArtefactOrbitEntry(oldHandItem, oldHandCd));
        }
        else outcome = new ShrinePurchaseOutcome(boughtItem, 0f);
    }

    internal int TickCooldowns(float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0f) return 0;
        int ready = 0;
        for (int i = 0; i < Orbit.Count; i++)
        {
            var entry = Orbit[i];
            entry.FlashRemaining = Math.Max(0f, entry.FlashRemaining - dt);
            if (entry.RemainingCooldown <= 0f) continue;
            entry.RemainingCooldown = Math.Max(0f, entry.RemainingCooldown - dt);
            if (entry.RemainingCooldown > 0f) continue;
            entry.FlashRemaining = ArtefactOrbitPolicy.ReadyFlashDuration;
            ready |= 1 << i;
        }
        return ready;
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class PatchHeroBannerFormation
{
    internal const int MaxHeroes = MusketeerFormationLayout.HeroSeats;

    private static readonly List<Archer> Roster = new(2);
    private static readonly RearRowNearestFirst Ranking = new();

    internal static bool RowRequested =>
        ModConfig.Enabled?.Value == true && HeroArcherRuntime.Enabled && MusketeerAccess.TrackAllowed;

    internal static bool Playing =>
        RowRequested && Time.timeScale > 0f && Managers.Inst?.game?.state == Game.State.Playing;

    // Banner ownership follows the paid career, not transient aiming/visual/attack state
    // during ConvertToSoldier, buff changes, or native teardown and re-recruitment.
    internal static bool OwnsArcher(Archer archer)
        => HeroArcherRuntime.Enabled && HeroArcherRuntime.SideKeyOf(archer) != 0;

    internal static bool HasRowIdentity(Archer archer, Side formationSide)
    {
        if (archer == null || !HeroArcherRuntime.Enabled
            || MusketeerIdentity.IsUnit(archer) || CrossbowmanLifecycle.IsCrossbowman(archer))
            return false;

        int heroSide = HeroArcherRuntime.SideKeyOf(archer);
        return heroSide != 0 && heroSide == (int)formationSide;
    }

    internal static bool IsEligible(Archer archer, Side formationSide)
        => Playing && HasRowIdentity(archer, formationSide)
            && PatchMusketeerFormation.IsFreeForRearRowBase(archer);

    internal static int Collect(Formation formation, int freeSlots, List<Archer> output)
    {
        if (output == null) return 0;
        output.Clear();
        if (formation == null || formation.transform == null || freeSlots <= 0 || !Playing) return 0;

        float formationX = formation.transform.position.x;
        if (!float.IsFinite(formationX)) return 0;
        try
        {
            HeroArcherRuntime.CopyActiveHeroes(Roster);
            Ranking.X = formationX;
            Roster.Sort(Ranking);
            int limit = Math.Min(freeSlots, MaxHeroes);
            for (int i = 0; i < Roster.Count && output.Count < limit; i++)
            {
                Archer archer = Roster[i];
                if (IsEligible(archer, formation.side)) output.Add(archer);
            }
            return output.Count;
        }
        finally
        {
            Roster.Clear();
        }
    }
}

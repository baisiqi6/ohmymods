using System;

namespace KingdomEnhancedMod;

internal enum EgyptWeaponKind { None = 0, StaffOfRa = 9, BookOfTheDead = 10, FlailOfAnubus = 11, ScepterOfKhonsu = 12 }
internal enum EgyptSteedArchetype { Expansion, HeavyArmor, SwiftWind }
internal enum EgyptBannerUnit { Archer = 0, Pikemen = 3, Worker = 9, FleetBoat = 11, JavelinThrower = 12 }
internal enum EgyptBuffKind { AttackCooldownReduction, MovementSpeed125, MovementSpeed150, WorkersWorkFaster, HpIncrease3 }

internal static class EgyptBannerBoostPolicy
{
    internal const int KnownSteedTypeCount = 46;
    internal const int NativeWorkSpeedBuffId = 2, NativeAttackSpeedBuffId = 3;
    internal const int NativeMoveSpeed150BuffId = 6, NativeExtraHpBuffId = 11;
    internal const int CustomMoveSpeed125BuffId = 30201, CustomHpIncrease3BuffId = 30202;
    internal const float ExpansionMoveSpeedMultiplier = 1.25f, HeavyArmorMoveSpeedMultiplier = 1.25f;
    internal const int HeavyArmorHpIncrease = 3;

    private static readonly EgyptBuffKind[] ExpansionBuffs = { EgyptBuffKind.MovementSpeed125 };
    private static readonly EgyptBuffKind[] HeavyArmorBuffs =
        { EgyptBuffKind.HpIncrease3, EgyptBuffKind.AttackCooldownReduction, EgyptBuffKind.MovementSpeed125 };
    private static readonly EgyptBuffKind[] SwiftWindBuffs =
        { EgyptBuffKind.AttackCooldownReduction, EgyptBuffKind.MovementSpeed150, EgyptBuffKind.WorkersWorkFaster };

    internal static EgyptSteedArchetype ResolveArchetype(int steedType, out bool isKnown)
    {
        isKnown = true;
        switch (steedType)
        {
            case 1 or 3 or 5 or 6 or 8 or 9 or 10 or 11 or 12 or 18 or 20 or 23 or 24 or 28 or 35 or 38 or 39 or 42 or 45:
                return EgyptSteedArchetype.Expansion;
            case 0 or 2 or 4 or 7 or 14 or 15 or 19 or 21 or 30 or 31 or 36 or 37 or 40 or 43:
                return EgyptSteedArchetype.HeavyArmor;
            case 13 or 16 or 17 or 22 or 25 or 26 or 27 or 29 or 32 or 33 or 34 or 41 or 44:
                return EgyptSteedArchetype.SwiftWind;
            default:
                isKnown = false;
                return EgyptSteedArchetype.Expansion;
        }
    }

    internal static bool HasSteedUnitIncrease(int steedType)
        => ResolveArchetype(steedType, out _) != EgyptSteedArchetype.HeavyArmor;

    internal static ReadOnlySpan<EgyptBuffKind> GetBuffs(int steedType)
        => ResolveArchetype(steedType, out _) switch
        {
            EgyptSteedArchetype.HeavyArmor => HeavyArmorBuffs,
            EgyptSteedArchetype.SwiftWind => SwiftWindBuffs,
            _ => ExpansionBuffs
        };

    internal static int MapItem(int itemType, bool crossWorldArtefacts) => !crossWorldArtefacts ? itemType : itemType switch
    {
        1 or 7 => (int)EgyptWeaponKind.StaffOfRa,
        2 or 6 => (int)EgyptWeaponKind.FlailOfAnubus,
        8 => (int)EgyptWeaponKind.BookOfTheDead,
        3 or 4 or 5 => (int)EgyptWeaponKind.ScepterOfKhonsu,
        _ => itemType
    };

    internal static EgyptBannerUnit[] BuildFormationUnits(int itemType, int steedType, bool prependFleetBoat,
        bool crossWorldArtefacts = true)
    {
        itemType = MapItem(itemType, crossWorldArtefacts);
        (int workers, int archers, int javelins, int pikemen) = (EgyptWeaponKind)itemType switch
        {
            EgyptWeaponKind.FlailOfAnubus => (0, 3, 5, 2),
            EgyptWeaponKind.BookOfTheDead => (0, 3, 2, 5),
            EgyptWeaponKind.StaffOfRa => (0, 8, 2, 1),
            EgyptWeaponKind.ScepterOfKhonsu => (4, 4, 2, 2),
            _ => (0, 4, 2, 1)
        };
        int extra = ResolveArchetype(steedType, out _) switch
        {
            EgyptSteedArchetype.HeavyArmor => 0,
            EgyptSteedArchetype.SwiftWind => 1,
            _ => 2
        };
        if (workers > 0) workers += extra;
        else archers += extra;
        int start = prependFleetBoat ? 1 : 0;
        var units = new EgyptBannerUnit[start + workers + archers + javelins + pikemen];
        if (prependFleetBoat) units[0] = EgyptBannerUnit.FleetBoat;
        Array.Fill(units, EgyptBannerUnit.Worker, start, workers);
        Array.Fill(units, EgyptBannerUnit.Archer, start + workers, archers);
        Array.Fill(units, EgyptBannerUnit.JavelinThrower, start + workers + archers, javelins);
        Array.Fill(units, EgyptBannerUnit.Pikemen, start + workers + archers + javelins, pikemen);
        return units;
    }
}

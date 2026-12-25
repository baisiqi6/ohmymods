using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal enum ForeignMercenaryKind : byte
{
    SultanCannoneer, HeavyCrossbow, EasternGeneral, LineMusketeer, SengokuSamurai
}

internal readonly record struct ForeignMercenarySpec(ForeignMercenaryKind Kind, string Code, string DisplayNameZh,
    int RecruitPrice, int MaxCap, int BoatCarryCap, byte AccentR, byte AccentG, byte AccentB);

internal static class ForeignMercenaryCatalog
{
    internal const int Count = 5;
    internal static IReadOnlyList<ForeignMercenarySpec> All { get; } = Array.AsReadOnly(new ForeignMercenarySpec[]
    {
        new(ForeignMercenaryKind.SultanCannoneer, "M1", "苏丹炮兵", 6, 4, 2, 212, 74, 58),
        new(ForeignMercenaryKind.HeavyCrossbow, "M3", "重装弩手", 5, 6, 2, 68, 130, 212),
        new(ForeignMercenaryKind.EasternGeneral, "M4", "东方将军", 8, 2, 2, 224, 180, 60),
        new(ForeignMercenaryKind.LineMusketeer, "M5", "欧陆火枪兵", 5, 6, 2, 62, 140, 86),
        new(ForeignMercenaryKind.SengokuSamurai, "M10", "战国武士", 7, 4, 2, 200, 50, 50)
    });

    internal static ForeignMercenarySpec Get(ForeignMercenaryKind kind) => All[(int)kind];
}

#if BIE || ANDROID || TEST_MERCENARY_BRIDGE
internal interface IForeignMercenaryBridge
{
    bool IsAvailable { get; }
    int GetActiveCount(ForeignMercenaryKind kind);
    bool CanRecruit(ForeignMercenaryKind kind, Player player);
    bool TryRecruit(ForeignMercenaryKind kind, float worldX, float groundY, Player payer);
}

internal static class ForeignMercenaryBridge
{
    private static IForeignMercenaryBridge _bridge;
    internal static void Register(IForeignMercenaryBridge bridge) => _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
    internal static void Unregister(IForeignMercenaryBridge bridge) { if (ReferenceEquals(_bridge, bridge)) Clear(); }
    internal static void Clear() => _bridge = null;
    internal static bool IsAvailable => _bridge?.IsAvailable == true;
    internal static int GetActiveCount(ForeignMercenaryKind kind) => IsAvailable ? _bridge.GetActiveCount(kind) : 0;
    internal static bool CanRecruit(ForeignMercenaryKind kind, Player player) => IsAvailable
        && GetActiveCount(kind) < ForeignMercenaryCatalog.Get(kind).MaxCap && _bridge.CanRecruit(kind, player);
    internal static bool TryRecruit(ForeignMercenaryKind kind, float worldX, float groundY, Player payer)
        => CanRecruit(kind, payer) && _bridge.TryRecruit(kind, worldX, groundY, payer);
}
#endif

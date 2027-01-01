using System;
using System.Collections.Generic;

namespace KingdomEnhancedMod;

internal static class ZhugeDiagnostics
{
    internal const int MaxDistinctFaults = 16;
    internal const int MaxStackLines = 4;

    internal static string FormatException(string stage, Exception error)
    {
        string prefix = string.IsNullOrWhiteSpace(stage) ? "" : "stage=" + stage + " ";
        string message = error?.Message;
        string result = prefix + (error?.GetType().Name ?? "UnknownException") + ": "
            + (string.IsNullOrWhiteSpace(message) ? "(no message)" : message);
        string stack = error?.StackTrace;
        if (string.IsNullOrWhiteSpace(stack)) return result;

        var lines = new List<string>(MaxStackLines);
        foreach (string line in stack.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            lines.Add(trimmed);
            if (lines.Count == MaxStackLines) break;
        }
        return result + " | stack=" + string.Join(" <- ", lines);
    }
}

internal sealed class ZhugeFaultGate
{
    private readonly HashSet<(string Stage, Type ErrorType)> _faults = new();

    internal bool TryBeginLog(string stage, Exception error)
        => _faults.Count < ZhugeDiagnostics.MaxDistinctFaults
            && _faults.Add((stage ?? "", error?.GetType() ?? typeof(Exception)));
}

internal static class ZhugeAtlasContract
{
    internal const float PixelsPerUnit = 32f;
    internal const float ActorGroundLocalZ = 0.80f; // Farmer prefab and FixedTransform.z
    internal const float ToolGroundLocalZ = 1.25f; // Native ground tools such as ToolScythe
    internal const float MuNiuClodLocalZOffset = -0.005f;
    internal const float LiumaWagonStepLocalZ = 0.002f;
    internal const float LiumaCargoLocalZOffset = -0.004f;

    internal const string CottageFile = "ZhugeCottage.png";
    internal const string CottageResource = "KingdomEnhancedMod.ZhugeCottage.png";
    internal const int CottageCols = 8;
    internal const int CottageRows = 1;
    internal const int CottageCellWidth = 104;
    internal const int CottageCellHeight = 64;
    internal const float CottagePivotX = 0.5f;
    internal const float CottagePivotY = 0f;
    internal const float CottageDoorOffsetX = 14f / PixelsPerUnit;

    internal const string AltarFile = "ZhugeStargazeAltar.png";
    internal const string AltarResource = "KingdomEnhancedMod.ZhugeStargazeAltar.png";
    internal const int AltarCols = 6;
    internal const int AltarRows = 1;
    internal const int AltarCellWidth = 32;
    internal const int AltarCellHeight = 32;
    internal const float AltarPivotX = 0.5f;
    internal const float AltarPivotY = 0f;

    internal const string PavilionFile = "ZhugeStargazePavilion.png";
    internal const string PavilionResource = "KingdomEnhancedMod.ZhugeStargazePavilion.png";
    internal const int PavilionCols = 4;
    internal const int PavilionRows = 3;
    internal const int PavilionCellWidth = 192;
    internal const int PavilionCellHeight = 96;
    internal const float PavilionPivotX = 0.5f;
    internal const float PavilionPivotY = 0f;
    internal const float PavilionRearLocalZ = 0f;
    internal const float PavilionDecorLocalZ = -0.001f;
    internal const float PavilionLeftLocalZ = -0.002f;
    internal const float PavilionRightLocalZ = -0.0025f;
    internal const float PavilionKongmingLocalZ = -0.003f;
    internal const float PavilionFrontLocalZ = -0.004f;
    internal const float PavilionBuildingHalfWidth = 2.84375f;
    internal const float PavilionExclusionHalfWidth = 3.25f;
    internal const float NativeShopMinHalfWidth = 2.4f;
    internal const float NativeShopOverlapMinHalfWidth = 1.8f;
    internal const float PavilionBaseZOffset = 0.02f;
    internal const float PavilionLeftSlotOffsetX = -1.375f;
    internal const float PavilionRightSlotOffsetX = 1.5f;
    internal const float PavilionKongmingHomeOffsetX = 0f;
    internal const float PavilionKongmingMinWalkOffsetX = -0.50f;
    internal const float PavilionKongmingMaxWalkOffsetX = 0.40f;
    internal const float PavilionMuNiuRackDisplayOffsetX = 1.3125f;
    internal const float PavilionMuNiuRackDisplayOffsetY = 0.5f;
    internal const float PavilionMuNiuGroundPickupFrontOffsetX = 1.5f;
    internal const float PavilionMuNiuGroundPickupSideOffsetX = 2.4f;

    internal const string KongmingFile = "ZhugeKongmingAtlas.png";
    internal const string KongmingResource = "KingdomEnhancedMod.ZhugeKongmingAtlas.png";
    internal const int KongmingCols = 8;
    internal const int KongmingRows = 4;
    internal const int KongmingCellWidth = 40;
    internal const int KongmingCellHeight = 45;
    internal const float KongmingPixelsPerUnit = 40f;
    internal const float KongmingPivotX = 0.5f;
    internal const float KongmingPivotY = 0f;

    internal const string LiumaFile = "ZhugeLiumaAtlas.png";
    internal const string LiumaResource = "KingdomEnhancedMod.ZhugeLiumaAtlas.png";
    internal const int LiumaCols = 8;
    internal const int LiumaRows = 5;
    internal const int LiumaCellWidth = 40;
    internal const int LiumaCellHeight = 32;
    internal const float LiumaPixelsPerUnit = 32f;
    internal const float LiumaPivotX = 0.5f;
    internal const float LiumaPivotY = 0f;

    internal const string MuNiuFile = "ZhugeMuNiuAtlas.png";
    internal const string MuNiuResource = "KingdomEnhancedMod.ZhugeMuNiuAtlas.png";
    internal const int MuNiuCols = 8;
    internal const int MuNiuRows = 6;
    internal const int MuNiuCellWidth = 48;
    internal const int MuNiuCellHeight = 32;
    internal const float MuNiuPixelsPerUnit = 32f;
    internal const float MuNiuPivotX = 0.5f;
    internal const float MuNiuPivotY = 0f;

    internal const string MuNiuToolFile = "ZhugeMuNiuTool.png";
    internal const string MuNiuToolResource = "KingdomEnhancedMod.ZhugeMuNiuTool.png";
    internal const int MuNiuToolCols = 1;
    internal const int MuNiuToolRows = 1;
    internal const int MuNiuToolCellWidth = 32;
    internal const int MuNiuToolCellHeight = 24;
    internal const float MuNiuToolPivotX = 0.5f;
    internal const float MuNiuToolPivotY = 0f;

    internal const string BigDipperFile = "ZhugeBigDipper.png";
    internal const string BigDipperResource = "KingdomEnhancedMod.ZhugeBigDipper.png";
    internal const int BigDipperCols = 5;
    internal const int BigDipperRows = 2;
    internal const int BigDipperCellWidth = 160;
    internal const int BigDipperCellHeight = 96;
    internal const float BigDipperPivotX = 0.5f;
    internal const float BigDipperPivotY = 0.5f;

    internal const string EastWindFxFile = "ZhugeEastWindFx.png";
    internal const string EastWindFxResource = "KingdomEnhancedMod.ZhugeEastWindFx.png";
    internal const int EastWindFxCols = 8;
    internal const int EastWindFxRows = 1;
    internal const int EastWindFxCellWidth = 64;
    internal const int EastWindFxCellHeight = 32;
    internal const float EastWindFxPivotX = 0.25f;
    internal const float EastWindFxPivotY = 0.25f;
}

internal static class ZhugeDepthContract
{
    internal static float SafeLayerZ(float layerZ) => float.IsFinite(layerZ) ? layerZ : 0f;

    internal static float ResolvePavilionRootZ(float shopZ)
        => SafeLayerZ(shopZ) + ZhugeAtlasContract.PavilionBaseZOffset;

    internal static float ResolveMuNiuDepth(float? citizenZ, float layerZ)
        => citizenZ is float z && float.IsFinite(z) ? z : SafeLayerZ(layerZ) + ZhugeAtlasContract.ActorGroundLocalZ;

    internal static float ResolveMuNiuClodDepth(float muNiuZ)
        => muNiuZ + ZhugeAtlasContract.MuNiuClodLocalZOffset;

    internal static float ResolveLiumaHeadDepth(float layerZ)
        => SafeLayerZ(layerZ) + ZhugeAtlasContract.ActorGroundLocalZ;

    internal static float ResolveLiumaWagonDepth(float layerZ, int wagonIndex)
        => ResolveLiumaHeadDepth(layerZ) + (Math.Max(0, wagonIndex) + 1) * ZhugeAtlasContract.LiumaWagonStepLocalZ;

    internal static float ResolveLiumaCarriedToolDepth(float wagonZ)
        => wagonZ + ZhugeAtlasContract.LiumaCargoLocalZOffset;

    internal static float ResolveMuNiuToolDropDepth(float layerZ)
        => SafeLayerZ(layerZ) + ZhugeAtlasContract.ToolGroundLocalZ;
}

internal readonly struct ZhugeWorldTimeSnapshot
{
    internal readonly bool InPlayableWorld;
    internal readonly bool IsPlaying;
    internal readonly bool IsSaving;
    internal readonly bool IsOnline;
    internal readonly bool HasWorldAuth;
    internal readonly bool IsChallenge;
    internal readonly int CurrentLand;
    internal readonly int BiomeIndex;
    internal readonly bool IsDaytime;
    internal readonly bool IsNight;
    internal readonly bool IsRedMoon;
    internal readonly bool IsWinter;
    internal readonly float CurrentHour;
    internal readonly float DayStartHour;
    internal readonly float DayEndHour;
    internal readonly int TotalDaysInReign;
    internal readonly float CampfireX;
    internal readonly float GroundMinX;
    internal readonly float GroundMaxX;
    internal readonly float GroundTopY;
    internal readonly float LayerZ;
    internal readonly float DeltaTime;

    internal ZhugeWorldTimeSnapshot(
        bool inPlayableWorld,
        bool isPlaying,
        bool isSaving,
        bool isOnline,
        bool hasWorldAuth,
        bool isChallenge,
        int currentLand,
        int biomeIndex,
        bool isDaytime,
        bool isNight,
        bool isRedMoon,
        bool isWinter,
        float currentHour,
        float dayStartHour,
        float dayEndHour,
        int totalDaysInReign,
        float campfireX,
        float groundMinX,
        float groundMaxX,
        float groundTopY,
        float layerZ,
        float deltaTime)
    {
        InPlayableWorld = inPlayableWorld;
        IsPlaying = isPlaying;
        IsSaving = isSaving;
        IsOnline = isOnline;
        HasWorldAuth = hasWorldAuth;
        IsChallenge = isChallenge;
        CurrentLand = currentLand;
        BiomeIndex = biomeIndex;
        IsDaytime = isDaytime;
        IsNight = isNight;
        IsRedMoon = isRedMoon;
        IsWinter = isWinter;
        CurrentHour = currentHour;
        DayStartHour = dayStartHour;
        DayEndHour = dayEndHour;
        TotalDaysInReign = totalDaysInReign;
        CampfireX = campfireX;
        GroundMinX = groundMinX;
        GroundMaxX = groundMaxX;
        GroundTopY = groundTopY;
        LayerZ = layerZ;
        DeltaTime = deltaTime;
    }

    internal double AbsGameHours => ZhugeTimeMath.ComputeAbsGameHours(TotalDaysInReign, CurrentHour);
}

internal static class ZhugeTimeMath
{
    internal const float HoursPerDay = 24f;
    internal const float DuskRetreatMarginHours = 1.25f;

    internal static double ComputeAbsGameHours(int totalDaysInReign, float currentHour)
    {
        if (totalDaysInReign < 0) totalDaysInReign = 0;
        float clampedHour = float.IsFinite(currentHour) ? Math.Clamp(currentHour, 0f, 24f) : 0f;
        return totalDaysInReign * (double)HoursPerDay + clampedHour;
    }

    internal static bool IsSafeDaylightWindow(bool isDaytime, bool isRedMoon, float currentHour, float dayEndHour,
        float marginHours = DuskRetreatMarginHours)
    {
        if (!isDaytime || isRedMoon) return false;
        if (!float.IsFinite(currentHour) || !float.IsFinite(dayEndHour)) return false;
        return currentHour <= dayEndHour - marginHours;
    }

    internal static bool NearZero(float delta, float eps = 1e-4f)
        => float.IsFinite(delta) && MathF.Abs(delta) <= eps;

    internal static float SanitizeScale(float value, float fallback = 1f)
        => float.IsFinite(value) && value > 0f ? value : fallback;
}

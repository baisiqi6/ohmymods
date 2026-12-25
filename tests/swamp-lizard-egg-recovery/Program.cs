using System;
using System.Collections.Generic;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.CrossWorldMountSavePersistencePolicy;

namespace SwampLizardEggRecoveryTests;

internal static class Program
{
    private const string CurrencyEggPath = "Prefabs/Objects/Egg";
    private static int _assertions;

    private static void Main()
    {
        CheckPoolGuard();
        CheckReceipts();
        CheckRecovery();
        CheckConstants();
        CheckSkeletonHorse();
        CheckSteedSpawnTriggerAndDedup();
        Console.WriteLine($"PASS swamp-lizard-egg-recovery ({_assertions} assertions)");
    }

    private static void CheckSkeletonHorse()
    {
        Equal(45, SkeletonHorseSteedTypeId, "SkeletonHorse type");
        Equal(3, SkeletonHorseGemPrice, "SkeletonHorse gem price");
        Equal("SteedSpawnTrigger", SkeletonHorseTriggerName, "SkeletonHorse trigger");
        Equal(true, ShouldUpdateSkeletonHorsePrice(true, 0), "zero gem price needs initialization");
        Equal(false, ShouldUpdateSkeletonHorsePrice(true, 3), "initialized gem price is preserved");
        Equal(false, ShouldUpdateSkeletonHorsePrice(false, 0), "zero coin price is preserved");
        Equal(false, ShouldUpdateSkeletonHorsePrice(false, 10), "unlocked coin price is preserved");
        Equal(true, IsSkeletonHorseFacilityName("Steed_SkeletonHorse_Egypt"), "exact facility name");
        Equal(true, IsSkeletonHorseFacilityName(" Steed_SkeletonHorse_Egypt (Clone) "), "clone facility name");
        Equal(true, IsSkeletonHorseFacilityName(@"Prefabs\Egypt\Steed_SkeletonHorse_Egypt"), "persistent path leaf");
        Equal(false, IsSkeletonHorseFacilityName("steed_skeletonhorse_egypt"), "facility name is case-sensitive");
        Equal(false, IsSkeletonHorseFacilityName("Steed_SkeletonHorse_Egypt_Completed"), "different facility suffix");
        Equal(false, IsSkeletonHorseFacilityName(null), "missing facility name");

        string runtimeSource = System.IO.File.ReadAllText(ResolveSourcePath("il2cpp", "PatchRide_CrossWorldMountSavePersistence.cs"));
        int start = runtimeSource.IndexOf("private static void InitializeSkeletonHorseFacility", StringComparison.Ordinal);
        int end = start >= 0 ? runtimeSource.IndexOf("private static Transform FindTransformByName", start, StringComparison.Ordinal) : -1;
        Equal(true, start >= 0 && end > start, "SkeletonHorse initializer located");
        string body = runtimeSource.Substring(start, end - start);
        Equal(false, body.Contains("SetActive(true)", StringComparison.Ordinal),
            "SteedSpawnTrigger must never be activated before gem payment");
        Equal(true, body.Contains("enabler.enabled = false;", StringComparison.Ordinal)
            && body.Contains("trigger.enabled = false;", StringComparison.Ordinal)
            && body.Contains("trigger.hasSpawned = false;", StringComparison.Ordinal)
            && body.Contains("SetActive(false)", StringComparison.Ordinal)
            && body.Contains("spawn.UpdateCurrency(CurrencyType.Gems, SkeletonHorseGemPrice);", StringComparison.Ordinal),
            "SkeletonHorse initializer suppresses QuestStepEnabler and SteedSpawnTrigger while setting 3-Gem cost");
    }

    private static void CheckSteedSpawnTriggerAndDedup()
    {
        Equal(false, ShouldSuppressSteedSpawnTrigger(true, true, true, false, false, false), "host first quest unlock");
        Equal(false, ShouldSuppressSteedSpawnTrigger(true, true, false, true, false, false), "caught-up client first quest unlock");
        Equal(true, ShouldSuppressSteedSpawnTrigger(true, true, true, true, true, false), "host already spawned on load");
        Equal(true, ShouldSuppressSteedSpawnTrigger(true, true, false, true, true, false), "client already spawned");
        Equal(true, ShouldSuppressSteedSpawnTrigger(true, true, true, true, false, true), "host has a matching live steed");
        Equal(true, ShouldSuppressSteedSpawnTrigger(true, true, false, true, false, true), "client has a matching live steed");
        Equal(true, ShouldSuppressSteedSpawnTrigger(true, true, false, false, false, false), "client has not caught up");
        Equal(false, ShouldSuppressSteedSpawnTrigger(false, true, false, false, true, true), "disabled mod allows native trigger");
        Equal(false, ShouldSuppressSteedSpawnTrigger(true, false, false, false, true, true), "missing spawn allows native trigger");
        Equal(true, ShouldSuppressSteedSpawnTrigger(true, true, true, false, false, false, requiresCoinRebuy: true), "host coin rebuy suppresses trigger");
        Equal(true, ShouldSuppressSteedSpawnTrigger(true, true, false, true, false, false, requiresCoinRebuy: true), "caught-up client coin rebuy suppresses trigger");
        Equal(false, ShouldSuppressSteedSpawnTrigger(false, true, true, false, false, false, requiresCoinRebuy: true), "disabled mod allows native coin rebuy trigger");
        Equal(false, ShouldSuppressSteedSpawnTrigger(true, false, true, false, false, false, requiresCoinRebuy: true), "missing spawn allows native coin rebuy trigger");

        var wild = new SteedDedupCandidate(false, false);
        var stabled = new SteedDedupCandidate(false, true);
        var ridden = new SteedDedupCandidate(true, false);
        var riddenStabled = new SteedDedupCandidate(true, true);
        Equal(-1, SelectSteedToKeep(null), "missing candidates");
        Equal(-1, SelectSteedToKeep(Array.Empty<SteedDedupCandidate>()), "empty candidates");
        Equal(0, SelectSteedToKeep(new[] { wild }), "single steed");
        Equal(2, SelectSteedToKeep(new[] { wild, stabled, ridden }), "ridden steed has highest priority");
        Equal(1, SelectSteedToKeep(new[] { wild, stabled }), "stabled steed has priority over wild");
        Equal(0, SelectSteedToKeep(new[] { wild, wild, wild }), "first wild steed wins ties");
        Equal(1, SelectSteedToKeep(new[] { wild, stabled, stabled }), "first stabled steed wins ties");
        Equal(1, SelectSteedToKeep(new[] { stabled, ridden, riddenStabled }), "first ridden steed wins ties");
        Equal(-1, SelectSteedToKeep(new[] { wild }, playerRidesMatchingSteedInSave: true), "saved rider leaves no wild keeper");
        Equal(-1, SelectSteedToKeep(new[] { stabled, wild }, playerRidesMatchingSteedInSave: true), "saved rider leaves no stabled or wild keeper");
        Equal(1, SelectSteedToKeep(new[] { wild, ridden }, playerRidesMatchingSteedInSave: true), "saved rider keeps an existing ridden steed");
    }

    private static string ResolveSourcePath(string folder, string file)
    {
        string root = Environment.GetEnvironmentVariable("KEM_SOURCE_ROOT");
        if (!string.IsNullOrEmpty(root))
        {
            string candidate = System.IO.Path.Combine(root, folder, file);
            if (System.IO.File.Exists(candidate)) return candidate;
        }
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = System.IO.Path.Combine(dir.FullName, folder, file);
            if (System.IO.File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Unable to locate source path: " + folder + "/" + file);
    }

    private static void CheckPoolGuard()
    {
        const string grassPath = "Prefabs/Environment/Grass";
        Equal(true, ShouldRejectPooledSaveLoad(SwampEggPrefabPath, 1, 2, CurrencyEggPath), "Greek Egg name collision");
        Equal(false, ShouldRejectPooledSaveLoad(CurrencyEggPath, 2, 2, CurrencyEggPath), "currency Egg keeps its pool");
        Equal(false, ShouldRejectPooledSaveLoad(grassPath, 3, 3, grassPath), "Grass keeps its pool");
        Equal(true, ShouldRejectPooledSaveLoad(SwampEggPrefabPath, 1, 2, SwampEggPrefabPath), "pointer mismatch takes precedence");
        Equal(false, ShouldRejectPooledSaveLoad(CurrencyEggPath, 2, 2, SwampEggPrefabPath), "pointer match takes precedence");
        Equal(true, ShouldRejectPooledSaveLoad(SwampEggPrefabPath, 0, 2, CurrencyEggPath), "fallback when request pointer is absent");
        Equal(true, ShouldRejectPooledSaveLoad(SwampEggPrefabPath, 1, 0, CurrencyEggPath), "fallback when pool pointer is absent");
        Equal(false, ShouldRejectPooledSaveLoad(@" prefabs\ENVIRONMENT\mountareas\egg ", 0, 0, SwampEggPrefabPath),
            "fallback ignores case, slash direction and surrounding whitespace");
        Equal(false, ShouldRejectPooledSaveLoad(grassPath, 3, 0, @" prefabs\environment\GRASS "),
            "normalization also applies to the pool path");
        Equal(false, ShouldRejectPooledSaveLoad(null, 1, 2, CurrencyEggPath), "missing request path keeps native result");
        Equal(false, ShouldRejectPooledSaveLoad("", 1, 2, CurrencyEggPath), "empty request path keeps native result");
        Equal(false, ShouldRejectPooledSaveLoad(SwampEggPrefabPath, 0, 2, null), "missing fallback path keeps native result");
        Equal(false, ShouldRejectPooledSaveLoad(SwampEggPrefabPath, 1, 0, " "), "blank fallback path keeps native result");
    }

    private static void CheckReceipts()
    {
        var swamp = CrossWorldMountCatalog.BySteedType(SwampLizardSteedTypeId);
        Equal("swamp.eggsteed", swamp.Id, "Swamp definition");
        Equal(SwampEggPrefabPath, swamp.ReceiptPrefabPath, "Swamp receipt uses the altar resource path");
        Equal(true, swamp.ReceiptRecordMatches(SwampEggPrefabPath, "", ""), "exact Swamp receipt");
        Equal(true, swamp.ReceiptRecordMatches(@" prefabs\environment\MOUNTAREAS\egg ", null, null),
            "Swamp receipt normalizes path");
        Equal(false, swamp.ReceiptRecordMatches(CurrencyEggPath, "Egg", "Island/Egg(Clone)"),
            "currency receipt overrides matching name and hierarchy");
        Equal(true, swamp.ReceiptRecordMatches(null, "Egg", null), "legacy receipt falls back to name");
        Equal(true, swamp.ReceiptRecordMatches("", "Other", "Island/Egg(Clone)"), "legacy receipt falls back to hierarchy");
        Equal(false, swamp.ReceiptRecordMatches(null, "Other", "Island/Other"), "unrelated legacy record");

        var boar = CrossWorldMountCatalog.BySteedType(21);
        Equal<string>(null, boar.ReceiptPrefabPath, "other definitions preserve the optional default");
        Equal(true, boar.ReceiptRecordMatches("Prefabs/Old/BoarAltar_norselands", null, null), "old prefab leaf match");
        Equal(true, boar.ReceiptRecordMatches("WrongPath", "BoarAltar_norselands(Clone)", null), "old name fallback");
        Equal(true, boar.ReceiptRecordMatches("WrongPath", "Other", "Island/BoarAltar_norselands"), "old hierarchy fallback");
        Equal(false, boar.ReceiptRecordMatches("Prefabs/Old/Other", "Other", "Island/Other"), "old unrelated record");
    }

    private static void CheckRecovery()
    {
        Equal(SwampEggRecoveryDecision.SpawnGemLocked, Recovery(position: 0), "recover a gem-locked Egg");
        Equal(SwampEggRecoveryDecision.SpawnCoinLocked, Recovery(position: 1), "recover a coin-locked Egg");
        Equal(SwampEggRecoveryDecision.None, Recovery(existingEgg: true), "skip recovery after an Egg already exists");
        Equal(SwampEggRecoveryDecision.None, Recovery(position: 2), "skip roaming Lizard");
        Equal(SwampEggRecoveryDecision.None, Recovery(position: 3), "skip ridden Lizard");
        Equal(SwampEggRecoveryDecision.None, Recovery(position: 4), "skip Lizard being spawned");
        Equal(SwampEggRecoveryDecision.None, Recovery(position: -1), "skip unavailable status");
        Equal(SwampEggRecoveryDecision.None, Recovery(position: 99), "skip unknown status");
        Equal(SwampEggRecoveryDecision.None, Recovery(liveLizard: true), "skip when a live Lizard is already present");
        Equal(SwampEggRecoveryDecision.None, Recovery(otherLandGrant: true), "skip when granted on another island");
        Equal(SwampEggRecoveryDecision.None, Recovery(fromSave: false), "skip fresh generation");
        Equal(SwampEggRecoveryDecision.None, Recovery(land13: false), "skip outside land 13");
        Equal(SwampEggRecoveryDecision.None, Recovery(modEnabled: false), "skip when mod is disabled");
        Equal(SwampEggRecoveryDecision.None, Recovery(temple: false), "skip without the Swamp Temple anchor");
    }

    private static SwampEggRecoveryDecision Recovery(bool modEnabled = true, bool land13 = true, bool fromSave = true,
        bool temple = true, bool existingEgg = false, int position = 0, bool liveLizard = false, bool otherLandGrant = false)
        => EvaluateSwampEggRecovery(modEnabled, land13, fromSave, temple, existingEgg, position, liveLizard, otherLandGrant);

    private static void CheckConstants()
    {
        Equal("Prefabs/Environment/MountAreas/Temple", SwampTemplePrefabPath, "Temple path");
        Equal("Prefabs/Environment/MountAreas/Egg", SwampEggPrefabPath, "payable Egg path");
        Equal(2, SwampLizardSteedTypeId, "Lizard type");
        Equal(2.33f - 2.51f, SwampEggOffsetFromTempleX, "original Egg x relative to Temple");
        Equal(0.85f, SwampEggOffsetFromTempleY, "original Egg y relative to Temple");
        Equal(1.40f, SwampEggOffsetFromTempleZ, "original Egg z relative to Temple");
    }

    private static void Equal<T>(T expected, T actual, string message)
    {
        _assertions++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{message}. Expected {expected}, got {actual}.");
    }
}

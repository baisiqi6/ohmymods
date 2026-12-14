using System;
using UnityEngine;
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
using System.Collections;
using System.Collections.Generic;
using BepInEx.Unity.IL2CPP.Utils.Collections;
#endif

namespace KingdomEnhancedMod;

internal static class EgyptNorsePeasantRuntime
{
    private const string PeasantTag = "Peasant";

    internal sealed class PromotionState(Holder holder, Character original, int holderId, bool expectedNorse)
    {
        internal Holder Holder { get; } = holder;
        internal Character Original { get; } = original;
        internal int HolderId { get; } = holderId;
        internal bool ExpectedNorse { get; } = expectedNorse;
        internal bool Restored { get; set; }
    }

    internal static void BeginPromotion(Character beggar, ref PromotionState state)
    {
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
        if (!IsEgyptEnabled() || !HasAuthority() || beggar == null || !beggar.CompareTag("Beggar")) return;
        var holder = Managers.Inst?.holder;
        var tags = holder?.tagCharacterPairs;
        if (tags == null || !tags.TryGetValue(PeasantTag, out var original) || original == null) return;

        int holderId = holder.GetInstanceID();
        bool expectedNorse = Sequence.NextUsesNorse(holderId);
        var norse = expectedNorse ? PatchRoles_Castle.EnsureEgyptNorsePeasantPool() : null;
        if (expectedNorse && norse == null) return;

        state = new PromotionState(holder, original, holderId, expectedNorse);
        if (expectedNorse) tags[PeasantTag] = norse;
#endif
    }

    internal static void RestorePromotion(PromotionState state)
    {
        if (state == null || state.Restored) return;
        try
        {
            if (state.Holder != null && state.Holder.tagCharacterPairs != null)
                state.Holder.tagCharacterPairs[PeasantTag] = state.Original;
            state.Restored = true;
        }
        catch (Exception e) { KingdomEnhancedPlugin.Instance?.LogSource.LogError(e); }
    }

    internal static void CompletePromotion(Character source, Character result, PromotionState state, bool ranOriginal)
    {
        RestorePromotion(state);
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
        if (ranOriginal && source != null && result != null && result != source
            && BiomeHolder.Inst?.BiomeIndex == WorldShopPlan.EgyptBiomeIndex
            && source.gameObject != null && source.gameObject.activeSelf
            && source.GetComponent<WarriorPeasant>() != null
            && Pool.GetPoolByInstance(source.gameObject) == null)
        {
            source.GetComponent<Persistent>()?.DontPersistInstance(false);
            UnityEngine.Object.Destroy(source.gameObject);
        }
        if (state == null || !state.Restored || !ranOriginal || result == null || result.gameObject == null) return;
        bool isNorse = result.GetComponent<WarriorPeasant>() != null;
        Sequence.Complete(state.HolderId, state.ExpectedNorse, isNorse);
        if (isNorse) ApplyEgyptScale(result);
#endif
    }

    internal static void OnWorldLoaded(World world)
    {
#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
        int generation = ++_loadGeneration;
        _lastScannedIsland = default;
        if (world == null || !IsEgyptEnabled() || !HasAuthority()) return;
        world.StartCoroutine(BackfillWhenReady(world, generation).WrapToIl2Cpp());
#endif
    }

#if !ANDROID || KTC_GAME_248 || KTC_GAME_250
    private const string NorsePrefabName = "Peasant_norselands";
    private const string CharacterDirectory = "Prefabs/Characters";
    private static readonly EgyptNorsePeasantPolicy.PromotionSequence Sequence = new();
    private static Character _norsePrefab;
    private static bool _searchedCharacterDirectory;
    private static int _loadGeneration;
    private static (IntPtr World, IntPtr Layer) _lastScannedIsland;

    private static bool IsEgyptEnabled()
        => ModConfig.Enabled?.Value == true && BiomeHolder.Inst?.BiomeIndex == WorldShopPlan.EgyptBiomeIndex;

    private static bool HasAuthority() => NetworkBigBoss.HasWorldAuth && !ProgramDirector.IsClient;

    internal static Character ResolveNorsePrefab()
    {
        if (_norsePrefab != null) return _norsePrefab;

        var prefab = FindNorseCharacter(Resources.Load<GameObject>(CharacterDirectory + "/norselands/" + NorsePrefabName))
            ?? FindNorseCharacter(Resources.Load<GameObject>(CharacterDirectory + "/Norselands/" + NorsePrefabName));
        if (prefab != null) return _norsePrefab = prefab;

        var paths = BiomeHolder.Inst?.biomePathStrings;
        int index = WorldShopPlan.NorseBiomeIndex;
        if (paths != null && paths.Length > index && !string.IsNullOrEmpty(paths[index]))
        {
            var swaps = Resources.Load<BiomeData>(paths[index])?.swapData?.prefabSwapPool;
            for (int i = 0; swaps != null && i < swaps.Count; i++)
            {
                prefab = FindNorseCharacter(swaps[i].swap);
                if (prefab != null) return _norsePrefab = prefab;
            }
        }

        if (!_searchedCharacterDirectory)
        {
            _searchedCharacterDirectory = true;
            foreach (var character in Resources.LoadAll<Character>(CharacterDirectory))
            {
                if (character != null && FindNorseCharacter(character.gameObject) != null)
                    return _norsePrefab = character;
            }
        }
        return null;
    }

    private static Character FindNorseCharacter(GameObject prefab)
        => prefab != null && prefab.name == NorsePrefabName && prefab.CompareTag(PeasantTag)
            && prefab.GetComponent<WarriorPeasant>() != null ? prefab.GetComponent<Character>() : null;

    internal static void ApplyEgyptScale(Character character)
    {
        if (character == null || character.transform == null || !GreekScaleScope.IsEgyptScaleBiome()) return;
        const float y = EgyptNorsePeasantPolicy.EgyptNorseCivilianScaleY;
        GreekScaleScope.ApplyYEgypt(character.transform, y);
        GreekScaleScope.RegisterEgypt(character.GetComponent<Mover>(), y);
    }

#if ANDROID
    private static Pool _androidScalePool;

    internal static void BindAndroidPoolScale(Pool pool)
    {
        if (_androidScalePool == pool) return;
        // Native pool spawns (host TryPopObjectsToScene and remote clients) bypass WarriorPeasant_OnEnable_Patch on Android.
        pool.onSpawnDelegates += (Pool.OnSpawnDelegate)new Action<GameObject>(ScalePooledPeasant);
        _androidScalePool = pool;
    }

    private static void ScalePooledPeasant(GameObject root)
    {
        try
        {
            if (root == null || !IsEgyptEnabled()) return;
            var character = root.GetComponent<Character>();
            if (character != null) ApplyEgyptScale(character);
        }
        catch (Exception e) { KingdomEnhancedPlugin.Instance?.LogSource.LogError(e); }
    }
#endif

    private static IEnumerator BackfillWhenReady(World world, int generation)
    {
        Transform readyLayer = null;
        while (generation == _loadGeneration && Il2CppFastRead.IsLive(world)
            && IsEgyptEnabled() && HasAuthority())
        {
            var managers = Managers.Inst;
            if (managers != null && Il2CppFastRead.IsLive(managers.game)
                && Il2CppFastRead.GameState(managers.game) == Game.State.Quitting)
                yield break;

            var layer = ReadyGameLayer(world);
            if (layer != null && layer == readyLayer)
            {
                var island = (world.Pointer, layer.Pointer);
                if (island == _lastScannedIsland) yield break;
                _lastScannedIsland = island;
                try { TryBackfillCurrentEgyptIsland(layer); }
                catch (Exception e) { KingdomEnhancedPlugin.Instance?.LogSource.LogError(e); }
                yield break;
            }

            readyLayer = layer;
            yield return null;
        }
    }

    private static Transform ReadyGameLayer(World world)
    {
        var managers = Managers.Inst;
        if (managers == null || managers.world != world || world.gameLayer == null
            || managers.game == null || managers.kingdom == null || managers.pools == null
            || managers.holder?.tagCharacterPairs == null
            || Il2CppFastRead.GameState(managers.game) != Game.State.Playing
            || Il2CppFastRead.IsSavingGame() || Il2CppFastRead.PoppingObjectsToScene()
            || (NetworkBigBoss.IsOnline && NetworkBigBoss.IsClientPresent && !NetworkBigBoss.HasClientCaughtUp))
            return null;
#if MONO
        return managers.kingdom._hasBorderLoaded ? world.gameLayer : null;
#else
        return Il2CppFastRead.KingdomHasBorderLoaded(managers.kingdom) ? world.gameLayer : null;
#endif
    }

    private static void TryBackfillCurrentEgyptIsland(Transform gameLayer)
    {
        var seen = new HashSet<int>();
        var candidates = new List<(Peasant Peasant, float X, int Id)>();
        int norseCount = 0, egyptCount = 0;

        void CountPeasant(Peasant peasant)
        {
            if (peasant == null) return;
            var root = peasant.gameObject;
            if (!root.activeInHierarchy || !peasant.transform.IsChildOf(gameLayer) || !root.CompareTag(PeasantTag)) return;
            var damageable = root.GetComponent<Damageable>();
            if (damageable != null && damageable.isDead) return;
            int id = root.GetInstanceID();
            if (!seen.Add(id)) return;
            var norse = root.GetComponent<WarriorPeasant>();
            var character = root.GetComponent<Character>();
            if (character == null) return;
            if (norse != null)
            {
                if (norse.DespawnOnLoad) return;
                norseCount++;
                ApplyEgyptScale(character);
                return;
            }

            egyptCount++;
            if (IsSafeIdlePeasant(peasant, character))
                candidates.Add((peasant, peasant.transform.position.x, id));
        }

        foreach (var peasant in UnityEngine.Object.FindObjectsByType<Peasant>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            CountPeasant(peasant);
        foreach (var peasant in UnityEngine.Object.FindObjectsByType<WarriorPeasant>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            CountPeasant(peasant);

        int need = Math.Min(candidates.Count, EgyptNorsePeasantPolicy.ComputeBackfillCount(norseCount, egyptCount));
        if (need <= 0) return;
        var prefab = PatchRoles_Castle.EnsureEgyptNorsePeasantPool();
        if (prefab == null) return;

        candidates.Sort((left, right) => EgyptNorsePeasantPolicy.CompareCandidates(left.X, left.Id, right.X, right.Id));
        foreach (var candidate in candidates)
        {
            if (ReplacePeasant(candidate.Peasant.gameObject, prefab) && --need == 0) break;
        }
    }

    private static bool IsSafeIdlePeasant(Peasant peasant, Character character)
    {
        var embarkee = peasant.GetComponent<Embarkee>();
        var petrifiable = peasant.GetComponent<Petrifiable>();
#if IL2CPP
        int gotoState = peasant.behaviour?.Cast<Coatsink.Common.Haglet>().latestGoto ?? 0;
#else
        int gotoState = peasant.behaviour?.latestGoto ?? 0;
#endif
        return EgyptNorsePeasantPolicy.IsIdleCandidate(peasant.enabled, character.inert, character.grabbed,
            character.isStationary, (int)peasant._stunState != 0, peasant._target != null,
            petrifiable != null && petrifiable.IsPetrified,
            embarkee != null && Il2CppFastRead.EmbarkeeIsEmbarked(embarkee),
            embarkee != null && Il2CppFastRead.EmbarkeeTargetingEmbarkable(embarkee),
            HeroRecruitment.HasPurchasedCareer(character), gotoState);
    }

    private static bool ReplacePeasant(GameObject oldRoot, Character prefab)
    {
        // Despawn can silently leave a non-pooled object alive. Keep those out of the swap.
        var oldPool = Pool.GetPoolByInstance(oldRoot);
        if (oldPool == null) return false;
        bool syncColours = NetworkBigBoss.IsOnline && NetworkBigBoss.IsClientPresent;
        var postbox = syncColours ? NetworkPostbox.Instance : null;
        if (syncColours && (!oldPool.sync || postbox == null
            || postbox.GetHeaderFromDynamicObject(oldRoot, true) == null)) return false;

        var old = oldRoot.GetComponent<Character>();
        var transform = old.transform;
        var parent = transform.parent;
        var position = transform.localPosition; // FastSpawn sets local position before parenting.
        var oldScale = transform.localScale;
        var skin = old.skinColor;
        var outfit = old.outfitColor;
        var secondary = old.outfitSecondaryColor;
        var coins = old.GetComponent<Wallet>()?.Coins ?? 0;
        var body = old.GetComponent<Rigidbody2D>();
        var velocity = body != null ? body.linearVelocity : Vector2.zero;
        float angularVelocity = body != null ? body.angularVelocity : 0f;
        var persistent = oldRoot.GetComponent<Persistent>();
        bool wasPersistent = persistent != null && persistent.ShouldPersist();

        var replacement = Pool.Spawn(prefab, position, Quaternion.identity, parent);
        if (replacement == null) return false;
        try
        {
            if (syncColours && postbox.GetHeaderFromDynamicObject(replacement.gameObject, true) == null)
                return false;
            replacement.skinColor = skin;
            replacement.outfitColor = outfit;
            replacement.outfitSecondaryColor = secondary;
            var scale = replacement.transform.localScale;
            scale.x = Mathf.Abs(scale.x) * Mathf.Sign(oldScale.x);
            scale.z = oldScale.z;
            replacement.transform.localScale = scale;
            ApplyEgyptScale(replacement);
            var wallet = replacement.GetComponent<Wallet>();
            if (wallet != null) wallet.Coins = coins;
            var replacementBody = replacement.GetComponent<Rigidbody2D>();
            if (body != null && replacementBody != null)
            {
                replacementBody.linearVelocity = velocity;
                replacementBody.angularVelocity = angularVelocity;
            }
            if (syncColours) replacement.SendSyncColours();

            if (persistent != null) persistent.DontPersistInstance(false);
            Pool.Despawn(oldRoot, true);
            return oldRoot == null || !oldRoot.activeSelf;
        }
        finally
        {
            if (oldRoot != null && oldRoot.activeSelf)
            {
                Pool.Despawn(replacement.gameObject, true);
                if (wasPersistent) persistent.DoPersistInstance();
            }
        }
    }
#endif
}

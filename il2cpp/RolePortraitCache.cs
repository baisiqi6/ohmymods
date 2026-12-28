#if !ANDROID
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class RolePortraitCache
{
    private const int GpuReadsPerFrame = 4;
    private const int NativeLookupsPerFrame = 4;
    private const int MaxSpriteSide = 512;
    private const string CharacterPath = "Prefabs/Characters/";

    private sealed class Entry
    {
        internal Texture2D Texture;
        internal Sprite LastSprite;
        internal int RetryFrame;
        internal int Biome = int.MinValue;
        internal bool HadLiveUnits;
        internal bool IsEmbedded;
        internal bool Confirmed;
    }

    // Only the cropped output is retained, with at most one native portrait per catalog key.
    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Texture2D> Embedded = new(StringComparer.Ordinal);
    private static Texture2D _placeholder;
    private static int _frame = -1, _gpuReads, _nativeLookups;
    private static bool _loggedFailure;

    internal static void BeginFrame(int frame)
    {
        if (frame == _frame) return;
        _frame = frame;
        _gpuReads = 0;
        _nativeLookups = 0;
    }

    internal static void Draw(string key, int biome, bool hasLiveUnits, bool repaint, Rect slot)
    {
        if (!Entries.TryGetValue(key, out Entry entry)) Entries.Add(key, entry = new Entry());
        bool biomeInvalidated = entry.Biome != int.MinValue && entry.Biome != biome && key == "animal.deer";
        if (repaint && (biomeInvalidated || entry.Texture == null || (!entry.Confirmed && hasLiveUnits)))
            Populate(key, biome, hasLiveUnits, biomeInvalidated, entry);

        Texture2D texture = entry.Texture;
        var draw = RolePortraitLayout.FitUniformHeight(texture == null ? 24f : texture.width,
            texture == null ? 40f : texture.height, slot.x, slot.y, slot.width, slot.height, 40f);
        ImGuiCompat.DrawTexture(new Rect(draw.X, draw.Y, draw.Width, draw.Height), texture ?? Placeholder());
    }

    private static void Populate(string key, int biome, bool hasLiveUnits, bool biomeInvalidated, Entry entry)
    {
        if (biomeInvalidated)
        {
            if (entry.Texture != null && !entry.IsEmbedded) UnityEngine.Object.Destroy(entry.Texture);
            entry.Texture = null;
            entry.LastSprite = null;
            entry.Confirmed = false;
            entry.RetryFrame = _frame;
        }
        else if (entry.Biome != biome || (hasLiveUnits && !entry.HadLiveUnits))
        {
            entry.RetryFrame = _frame;
        }
        entry.HadLiveUnits = hasLiveUnits;
        entry.Biome = biome;
        if (_frame < entry.RetryFrame) return;

        if (entry.Texture == null)
        {
            entry.Texture = EmbeddedPortrait(key);
            if (entry.Texture != null)
            {
                entry.IsEmbedded = true;
                entry.Confirmed = true;
                return;
            }
        }
        if (_nativeLookups >= NativeLookupsPerFrame || _gpuReads >= GpuReadsPerFrame) return;

        _nativeLookups++;
        try
        {
            Sprite live = null;
            if (hasLiveUnits && RoleScaleRuntime.TryGetSampleSprite(key, out live, out bool confirmed))
            {
                // Keep a clean prefab standing frame until a confirmed idle/stand live frame arrives;
                // also avoid repeating GPU readbacks when the sampled Sprite instance has not changed.
                if (entry.Texture == null || confirmed)
                {
                    if (live == entry.LastSprite && entry.Texture != null)
                    {
                        if (confirmed) entry.Confirmed = true;
                        if (entry.Confirmed) return;
                    }
                    else
                    {
                        Texture2D portrait = TryExtract(live);
                        if (portrait != null)
                        {
                            Texture2D previous = entry.Texture;
                            entry.Texture = portrait;
                            entry.LastSprite = live;
                            entry.Confirmed = confirmed;
                            if (previous != null && !entry.IsEmbedded) UnityEngine.Object.Destroy(previous);
                            if (confirmed) return;
                        }
                    }
                }
            }
            if (entry.Texture == null && _gpuReads < GpuReadsPerFrame)
            {
                Sprite prefab = FindPrefabSprite(key, biome);
                if (prefab != live)
                {
                    entry.Texture = TryExtract(prefab);
                    if (entry.Texture != null) entry.LastSprite = prefab;
                }
                entry.Confirmed = false;
            }
        }
        catch (Exception e) { ReportFailure(e); }
        entry.RetryFrame = _frame + (entry.Texture != null ? 120 : hasLiveUnits ? 24 : 120);
    }

    internal static Texture2D GetKnightPreview(int style) =>
        EmbeddedFrame("KingdomEnhancedMod.KnightStylePreview" + style + ".png");

    private static Texture2D EmbeddedPortrait(string key) => key switch
    {
        "knight.medieval" => GetKnightPreview(KnightStylePanelCore.MedievalStyle),
        "knight.deadlands" => GetKnightPreview(KnightStylePanelCore.DeadlandsStyle),
        "knight.shogun" => GetKnightPreview(KnightStylePanelCore.ShogunStyle),
        "knight.greece" => GetKnightPreview(KnightStylePanelCore.GreeceStyle),
        "knight.norse" => GetKnightPreview(KnightStylePanelCore.NorseStyle),
        "knight.egypt" => GetKnightPreview(KnightStylePanelCore.EgyptStyle),
        RoleScaleRuntime.HeroKey => EmbeddedFrame("KingdomEnhancedMod.HeroArcherAtlas.png",
            HeroArcherPoseAtlas.CellWidth, HeroArcherPoseAtlas.CellHeight, HeroArcherPoseAtlas.Rows),
        RoleScaleRuntime.MusketeerKey => EmbeddedFrame("KingdomEnhancedMod.MusketeerAtlas.png",
            MusketeerAtlas.CellWidth, MusketeerAtlas.CellHeight, MusketeerAtlas.Rows),
        RoleScaleRuntime.MetroTrooperKey => EmbeddedFrame("KingdomEnhancedMod.MetroAssaultTrooperAtlas.png", 52, 52, 6),
        RoleScaleRuntime.MetroEngineerKey => EmbeddedFrame("KingdomEnhancedMod.MetroFieldEngineerAtlas.png", 52, 52, 6),
        RoleScaleRuntime.MercSultanKey => EmbeddedFrame("KingdomEnhancedMod.MercM1_SultanCannoneerAtlas.png",
            ForeignMercenaryPolicy.FrameWidth, ForeignMercenaryPolicy.FrameHeight, ForeignMercenaryPolicy.AtlasRows),
        RoleScaleRuntime.MercCrossbowKey => EmbeddedFrame("KingdomEnhancedMod.MercM3_HeavyCrossbowAtlas.png",
            ForeignMercenaryPolicy.FrameWidth, ForeignMercenaryPolicy.FrameHeight, ForeignMercenaryPolicy.AtlasRows),
        RoleScaleRuntime.MercGeneralKey => EmbeddedFrame("KingdomEnhancedMod.MercM4_EasternGeneralAtlas.png",
            ForeignMercenaryPolicy.FrameWidth, ForeignMercenaryPolicy.FrameHeight, ForeignMercenaryPolicy.AtlasRows),
        RoleScaleRuntime.MercMusketeerKey => EmbeddedFrame("KingdomEnhancedMod.MercM5_LineMusketeerAtlas.png",
            ForeignMercenaryPolicy.FrameWidth, ForeignMercenaryPolicy.FrameHeight, ForeignMercenaryPolicy.AtlasRows),
        RoleScaleRuntime.MercSamuraiKey => EmbeddedFrame("KingdomEnhancedMod.MercM10_SengokuSamuraiAtlas.png",
            ForeignMercenaryPolicy.FrameWidth, ForeignMercenaryPolicy.FrameHeight, ForeignMercenaryPolicy.AtlasRows),
        RoleScaleRuntime.CourierKey => EmbeddedFrame(CoinCourierVisuals.ResourceName,
            CoinCourierPoseTable.CellPixels, CoinCourierPoseTable.CellPixels, CoinCourierPoseTable.AtlasRows),
        RoleScaleRuntime.FarmPigeonKey => EmbeddedFrame("KingdomEnhancedMod.FarmPigeonAtlas.png",
            FarmMailboxPolicy.PigeonCellWidth, FarmMailboxPolicy.PigeonCellHeight, FarmMailboxPolicy.StyleCount, row: 0),
        RoleScaleRuntime.FarmAlbatrossKey => EmbeddedFrame("KingdomEnhancedMod.FarmPigeonAtlas.png",
            FarmMailboxPolicy.PigeonCellWidth, FarmMailboxPolicy.PigeonCellHeight, FarmMailboxPolicy.StyleCount, row: 1),
        RoleScaleRuntime.HeavyShieldKey => EmbeddedFrame(HeavyShieldArtLayout.SoldierResource,
            HeavyShieldArtLayout.SoldierCellWidth, HeavyShieldArtLayout.SoldierCellHeight, HeavyShieldArtLayout.SoldierRows),
        "assistant.shogun" => AssistantFrame(0),
        "assistant.egypt" => AssistantFrame(1),
        "assistant.medieval" => AssistantFrame(2),
        "assistant.norse" => AssistantFrame(3),
        _ => null,
    };

    private static Texture2D AssistantFrame(int index)
    {
        BankAssistantAtlasStyle style = BankAssistantAtlasMetadata.Styles[index];
        return EmbeddedFrame(style.ResourceName, (int)style.Rects[0].width, (int)style.Rects[0].height,
            BankAssistantAtlasMetadata.Rows);
    }

    private static Texture2D EmbeddedFrame(string resource, int cellWidth = 0, int cellHeight = 0, int rows = 1, int row = 0)
    {
        string cacheKey = row == 0 ? resource : resource + "#" + row;
        if (Embedded.TryGetValue(cacheKey, out Texture2D portrait)) return portrait;

        Texture2D sheet = null;
        try
        {
            using Stream stream = typeof(RolePortraitCache).Assembly.GetManifestResourceStream(resource);
            if (stream != null)
            {
                using var bytes = new MemoryStream();
                stream.CopyTo(bytes);
                sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (ImageConversion.LoadImage(sheet, bytes.ToArray(), false))
                {
                    int width = cellWidth == 0 ? sheet.width : cellWidth;
                    int height = cellHeight == 0 ? sheet.height : cellHeight;
                    // Frame zero is the leftmost cell of the style row. Unity reads rows bottom-up.
                    if ((uint)row < (uint)rows && width <= sheet.width && height * rows == sheet.height)
                    {
                        Color[] frame = sheet.GetPixels(0, (rows - 1 - row) * height, width, height);
                        var pixels = new Color32[frame.Length];
                        for (int i = 0; i < frame.Length; i++) pixels[i] = frame[i];
                        portrait = Crop(pixels, width, height);
                    }
                }
            }
        }
        catch (Exception e) { ReportFailure(e); }
        finally { if (sheet != null) UnityEngine.Object.Destroy(sheet); }
        Embedded[cacheKey] = portrait;
        return portrait;
    }

    internal static Sprite FindSprite(GameObject root, bool live = false) =>
        FindBodyRenderer(root, live, needSprite: true)?.sprite;

    private static SpriteRenderer FindBodyRenderer(GameObject root, bool live, bool needSprite)
    {
        if (!Il2CppFastRead.IsLive(root)) return null;
#if KTC_GAME_248 || KTC_GAME_250
        ShadufWorker shaduf = root.GetComponentInChildren<ShadufWorker>(!live);
        if (Il2CppFastRead.IsLive(shaduf))
        {
            Animator animator = shaduf._animator;
            // The rig includes the irrigation lever. Never search outside the worker's animator branch.
            return Il2CppFastRead.IsLive(animator)
                ? FindBodyInChildren(animator.gameObject, live, needSprite) : null;
        }
#endif
        SpriteRenderer renderer = root.GetComponent<Character>()?.spriteFX?.Renderer;
        if (IsBodyRenderer(renderer, live, needSprite)) return renderer;
        renderer = root.GetComponent<WarriorGhostLeader>()?._spriteFX?.Renderer;
        if (IsBodyRenderer(renderer, live, needSprite)) return renderer;
        renderer = root.GetComponent<Archer>()?._spriteRenderer;
        if (IsBodyRenderer(renderer, live, needSprite)) return renderer;
        renderer = root.GetComponent<SpriteRenderer>();
        return IsBodyRenderer(renderer, live, needSprite) ? renderer : FindBodyInChildren(root, live, needSprite);
    }

    private static SpriteRenderer FindBodyInChildren(GameObject root, bool live, bool needSprite)
    {
        var renderers = root.GetComponentsInChildren<SpriteRenderer>(!live);
        for (int i = 0; renderers != null && i < renderers.Length; i++)
        {
            SpriteRenderer renderer = renderers[i];
            if (IsBodyRenderer(renderer, live, needSprite)) return renderer;
        }
        return null;
    }

    private static bool IsBodyRenderer(SpriteRenderer renderer, bool live, bool needSprite)
    {
        if (!Il2CppFastRead.IsLive(renderer) || (live && !Il2CppFastRead.RendererEnabled(renderer))) return false;
        string name = renderer.name;
        if (IsPropOrFxRenderer(name) || (!live && needSprite && HasMarker(name, "slash"))) return false;
        Sprite sprite = renderer.sprite;
        if (!Il2CppFastRead.IsLive(sprite)) return !needSprite;
        string spriteName = sprite.name;
        return !IsPropOrFxSprite(spriteName) && (live || !needSprite || !HasMarker(spriteName, "slash"));
    }

    private static bool IsPropOrFxRenderer(string name) =>
        (HasMarker(name, "shaduf") && !HasMarker(name, "worker"))
        || IsPropOrFxSprite(name);

    private static bool IsPropOrFxSprite(string name) =>
        HasMarker(name, "lever") || HasMarker(name, "beam") || HasMarker(name, "bucket")
        || HasMarker(name, "water") || HasMarker(name, "splash") || HasMarker(name, "shadow")
        || HasMarker(name, "glow") || HasMarker(name, "outline") || HasMarker(name, "indicator")
        || HasMarker(name, "coin");

    private static bool HasMarker(string name, string marker) =>
        name?.Contains(marker, StringComparison.OrdinalIgnoreCase) == true;

    private static Sprite FindPrefabSprite(string key, int biome)
    {
        int styleIndex = key switch
        {
            "follower.medieval" => KnightStylePanelCore.MedievalStyle,
            "follower.deadlands" or "crossbowman" => KnightStylePanelCore.DeadlandsStyle,
            "follower.shogun" => KnightStylePanelCore.ShogunStyle,
            "follower.greece" => KnightStylePanelCore.GreeceStyle,
            "follower.norse" => KnightStylePanelCore.NorseStyle,
            "follower.egypt" => KnightStylePanelCore.EgyptStyle,
            _ => -1
        };
        if (styleIndex >= 0)
        {
            RuntimeAnimatorController controller = PatchRoles_KnightStyle.GetSoldierController(styleIndex);
            GameObject reference = Resources.Load<GameObject>(CharacterPath + "Archer");
            if (!Il2CppFastRead.IsLive(reference)) reference = ResolvePrefab("archer", biome);
            if (!Il2CppFastRead.IsLive(controller) && key == "crossbowman")
            {
                var loaded = Resources.FindObjectsOfTypeAll<RuntimeAnimatorController>();
                for (int i = 0; i < loaded.Length; i++)
                {
                    RuntimeAnimatorController candidate = loaded[i];
                    if (!Il2CppFastRead.IsLive(candidate) || candidate.name != "archer_soldier_deadlands") continue;
                    controller = candidate;
                    break;
                }
            }
            Sprite soldier = SampleIdleSprite(controller, reference, key);
            if (Il2CppFastRead.IsLive(soldier) || key != "follower.norse") return soldier;
            // This native prefab has the correct soldier look even without the style table.
            GameObject norse = Resources.Load<GameObject>(CharacterPath + "Norselands/Archer_Soldier_norselands");
            return FindSprite(norse) ?? SampleIdleSprite(ControllerOf(FindAnimator(norse)), norse, key);
        }

        GameObject prefab = ResolvePrefab(key, biome);
        if (!Il2CppFastRead.IsLive(prefab)) return null;
        Sprite sprite = FindSprite(prefab);
        if (Il2CppFastRead.IsLive(sprite))
        {
            if (key is not ("ninja.attack" or "ninja.fisher")) return sprite;
            Ninja ninja = prefab.GetComponent<Ninja>();
            bool fisher = key == "ninja.fisher";
            string pose = sprite.name;
            if (Il2CppFastRead.IsLive(ninja) && ninja._isFisher == fisher
                && (fisher || !HasMarker(pose, "fish")) && !RolePortraitLayout.IsTransientPose(pose)) return sprite;
        }
        return SampleIdleSprite(ControllerOf(FindAnimator(prefab)), prefab, key);
    }

    private static Animator FindAnimator(GameObject root)
    {
        if (!Il2CppFastRead.IsLive(root)) return null;
#if KTC_GAME_248 || KTC_GAME_250
        ShadufWorker shaduf = root.GetComponentInChildren<ShadufWorker>(true);
        if (Il2CppFastRead.IsLive(shaduf))
            return shaduf._animator;
#endif
        Animator animator = root.GetComponent<WarriorGhostLeader>()?._animator
            ?? root.GetComponent<WarriorGhost>()?._animator
            ?? root.GetComponent<Cat>()?.animator
            ?? root.GetComponent<Ninja>()?._animator
            ?? root.GetComponent<Archer>()?._animator;
        return Il2CppFastRead.IsLive(animator) ? animator : root.GetComponentInChildren<Animator>(true);
    }

    private static RuntimeAnimatorController ControllerOf(Animator animator) =>
        Il2CppFastRead.IsLive(animator) ? animator.runtimeAnimatorController : null;

    private static Sprite SampleIdleSprite(RuntimeAnimatorController controller, GameObject referenceRoot, string key)
    {
        if (!Il2CppFastRead.IsLive(controller)) return null;
        AnimationClip clip = PickIdleClip(controller, key);
        if (!Il2CppFastRead.IsLive(clip)) return null;

        Animator animator = FindAnimator(referenceRoot);
        SpriteRenderer body = FindBodyRenderer(referenceRoot, live: false, needSprite: false);
        var path = new List<string>();
        if (Il2CppFastRead.IsLive(body) && Il2CppFastRead.IsLive(referenceRoot)
            && (!Il2CppFastRead.IsLive(animator) || !TryGetPath(body.transform, animator.transform, path)))
            TryGetPath(body.transform, referenceRoot.transform, path);

        GameObject scratchRoot = null;
        try
        {
            // Recreate the binding path only. Never instantiate a gameplay prefab or run its callbacks.
            scratchRoot = new GameObject("KEM_PortraitSample") { hideFlags = HideFlags.HideAndDontSave };
            scratchRoot.AddComponent<Animator>();
            Transform target = scratchRoot.transform;
            for (int i = path.Count - 1; i >= 0; i--)
            {
                var child = new GameObject(path[i]) { hideFlags = HideFlags.HideAndDontSave };
                child.transform.SetParent(target, false);
                target = child.transform;
            }

            Sprite sampled = SampleAt(scratchRoot, target.gameObject, clip);
            // Some overrides place their sprite binding on the animator root.
            return sampled ?? (path.Count == 0 ? null : SampleAt(scratchRoot, scratchRoot, clip));
        }
        finally
        {
            if (Il2CppFastRead.IsLive(scratchRoot)) UnityEngine.Object.Destroy(scratchRoot);
        }
    }

    private static Sprite SampleAt(GameObject scratchRoot, GameObject target, AnimationClip clip)
    {
        SpriteRenderer renderer = target.AddComponent<SpriteRenderer>();
        // Destroy is deferred, so keep the scratch renderer invisible even if the clip animates enabled.
        Il2CppFastRead.RendererSetForceRenderingOff(renderer, true);
        clip.SampleAnimation(scratchRoot, 0f);
        Sprite sprite = renderer.sprite;
        if (!Il2CppFastRead.IsLive(sprite)) return null;
        string name = sprite.name;
        return !IsPropOrFxSprite(name) && !HasMarker(name, "slash") ? sprite : null;
    }

    private static bool TryGetPath(Transform target, Transform root, List<string> path)
    {
        for (Transform current = target; Il2CppFastRead.IsLive(current); current = current.parent)
        {
            if (current.Pointer == root.Pointer) return true;
            path.Add(current.name);
        }
        path.Clear();
        return false;
    }

    private static AnimationClip PickIdleClip(RuntimeAnimatorController controller, string key)
    {
        // Resolve against the base binding when the biome provides a soldier override.
        // Sampling the original clip would render the base medieval look.
        var overrides = controller.TryCast<AnimatorOverrideController>();
        RuntimeAnimatorController baseController = Il2CppFastRead.IsLive(overrides) ? overrides.runtimeAnimatorController : null;
        bool useOverrides = Il2CppFastRead.IsLive(baseController);
        var clips = (useOverrides ? baseController : controller).animationClips;
        AnimationClip best = null;
        int bestScore = 0;
        for (int i = 0; clips != null && i < clips.Length; i++)
        {
            AnimationClip original = clips[i];
            if (!Il2CppFastRead.IsLive(original)) continue;
            AnimationClip clip = useOverrides ? overrides[original] : original;
            if (!Il2CppFastRead.IsLive(clip)) clip = original;
            string name = clip.name;
            bool overridden = clip.Pointer != original.Pointer;
            int score = RolePortraitLayout.ScorePortraitClip(key, name, original.name, overridden);
            if (score <= bestScore) continue;
            bestScore = score;
            best = clip;
        }
        return best;
    }

    private static GameObject ResolvePrefab(string key, int biome)
    {
        var holder = Managers.Inst?.holder;
        if (key.StartsWith("hermit.", StringComparison.Ordinal))
            return FindHermitPrefab(holder, key);

        switch (key)
        {
            case "pet.dog": return holder?.dogPrefab?.gameObject;
            case "pet.cat_norse": return FindCatPrefab(holder, egypt: false);
            case "pet.cat_egypt": return FindCatPrefab(holder, egypt: true);
            case "animal.deer": return Resources.Load<GameObject>(biome == 1 ? "Prefabs/Wildlife/Deer_bamboo" : "Prefabs/Wildlife/Deer");
            case "summon.ghost_knight_greece": return FindGhostPrefab<WarriorGhostLeader>("Greece/Warrior_Ghost_Leader_Greece", "Greece");
            case "summon.ghost_archer_greece": return FindGhostPrefab<WarriorGhost>("Greece/Warrior_Ghost_Greece", "Greece");
            case "summon.ghost_knight_norse": return FindGhostPrefab<WarriorGhostLeader>("Norselands/Warrior_Ghost_Leader_norselands", "Norse");
            case "summon.ghost_archer_norse": return FindGhostPrefab<WarriorGhost>("Norselands/Warrior_Ghost_norselands", "Norse");
            case "summon.anubis_egypt": return Resources.Load<GameObject>(CharacterPath + "Egypt/Anubis_Warrior_egypt");
            case "javelin.egypt" when biome != 6:
                return FindBiomePrefab(6, "JavelinThrower")
                    ?? Resources.Load<GameObject>(CharacterPath + "Egypt/JavelinThrower");
        }

        int dot = key.IndexOf('.');
        string role = dot < 0 ? key : key.Substring(0, dot);
        string variant = dot < 0 ? null : key.Substring(dot + 1);
        string tag = role switch
        {
            "worker" => "Worker",
            "peasant" => "Peasant",
            "farmer" => "Farmer",
            "archer" => "Archer",
            "banker" or "assistant" => "Banker",
            "pikeman" => "Pikeman",
            "shaduf" => "ShadufWorker",
            "javelin" => "JavelinThrower",
            "ninja" => "Ninja",
            "berserker" => variant == "leader" ? "BerserkerLeader" : "Berserker",
            _ => null,
        };
        if (tag == null) return null;

        int requestedBiome = variant switch
        {
            "europe" or "medieval" => 0, "shogun" => 1, "deadlands" => 2,
            "norse" => 3, "greece" => 5, "egypt" => 6, _ => -1,
        };
        GameObject prefab = null;
        if (holder != null && holder.tagCharacterPairs != null
            && holder.tagCharacterPairs.TryGetValue(tag, out Character character) && character != null)
            prefab = character.gameObject;

#if KTC_GAME_248 || KTC_GAME_250
        if (key == "shaduf.egypt")
        {
            GameObject shaduf = FindBiomePrefab(6, "ShadufWorker");
            if (Il2CppFastRead.IsLive(shaduf)) return shaduf;
            if (Il2CppFastRead.IsLive(prefab)) return prefab;
            return FindLoadedRoot<ShadufWorker>(static (_, _) => true);
        }
#endif

        if (requestedBiome >= 0)
        {
            GameObject variantPrefab = FindBiomePrefab(requestedBiome, tag);
            if (variantPrefab != null) return variantPrefab;
            if (requestedBiome == 3 && role is "worker" or "peasant" or "farmer" or "archer")
                return Resources.Load<GameObject>(CharacterPath + "Norselands/" + tag + "_norselands");
            // These Holder entries can point to imported Norse characters in Greece.
            if ((role == "worker" || role == "peasant") && prefab != null
                && prefab.name.IndexOf("norselands", StringComparison.OrdinalIgnoreCase) >= 0)
                return requestedBiome == 0 ? Resources.Load<GameObject>(CharacterPath + tag) : null;
            if (requestedBiome != biome)
                return requestedBiome == 0 ? Resources.Load<GameObject>(CharacterPath + tag) : null;
        }
        if (prefab == null)
        {
            string path = key switch
            {
                "berserker.normal" => "Norselands/Berserker_norselands",
                "berserker.leader" => "Norselands/Berserker_Leader_norselands",
                _ => tag,
            };
            prefab = Resources.Load<GameObject>(CharacterPath + path);
        }
        return prefab;
    }

    private static GameObject FindGhostPrefab<T>(string path, string world) where T : Component
    {
        GameObject prefab = Resources.Load<GameObject>(CharacterPath + path);
        return Il2CppFastRead.IsLive(prefab) ? prefab
            : FindLoadedRoot<T>((_, root) =>
            {
                string name = root.name;
                return HasMarker(name, world) && !HasMarker(name, "Anubis");
            });
    }

    private static GameObject FindCatPrefab(Holder holder, bool egypt)
    {
        GameObject root = Resources.Load<GameObject>(CharacterPath
            + (egypt ? "Norselands/Cat_egypt" : "Norselands/Cat_norselands"));
        if (CatMatches(root?.GetComponent<Cat>(), root, egypt)) return root;

        root = FindBiomePrefab(egypt ? 6 : 3, "Cat");
        if (CatMatches(root?.GetComponent<Cat>(), root, egypt)) return root;

        Cat cat = holder?.catPrefab;
        root = Il2CppFastRead.IsLive(cat) ? cat.gameObject : null;
        if (CatMatches(cat, root, egypt)) return root;
        return FindLoadedRoot<Cat>((candidate, candidateRoot) => CatMatches(candidate, candidateRoot, egypt));
    }

    private static bool CatMatches(Cat cat, GameObject root, bool egypt)
    {
        if (!Il2CppFastRead.IsLive(cat) || !Il2CppFastRead.IsLive(root)) return false;
        RuntimeAnimatorController controller = ControllerOf(cat.animator);
        string controllerName = Il2CppFastRead.IsLive(controller) ? controller.name : null;
        string rootName = root.name;
        bool rootEgypt = HasMarker(rootName, "egypt"), rootNorse = HasMarker(rootName, "norse");
        bool controllerEgypt = HasMarker(controllerName, "egypt");
        if (egypt) return rootEgypt || (!rootNorse && controllerEgypt);
        if (rootEgypt || controllerEgypt) return false;
        if (rootNorse || HasMarker(controllerName, "norse") || !root.scene.IsValid()) return true;
        // An opaque live name may be a renamed farm cat. Do not guess its breed for the cache.
        Sprite sprite = FindSprite(root, live: true);
        return Il2CppFastRead.IsLive(sprite) && HasMarker(sprite.name, "norse") && !HasMarker(sprite.name, "egypt");
    }

    private static GameObject FindLoadedRoot<T>(Func<T, GameObject, bool> matches) where T : Component
    {
        var candidates = Resources.FindObjectsOfTypeAll<T>();
        GameObject instance = null;
        for (int i = 0; i < candidates.Length; i++)
        {
            T candidate = candidates[i];
            if (!Il2CppFastRead.IsLive(candidate)) continue;
            GameObject root = candidate.gameObject;
            if (!Il2CppFastRead.IsLive(root) || !matches(candidate, root)) continue;
            if (!root.scene.IsValid()) return root;
            instance ??= root;
        }
        return instance;
    }

    private static GameObject FindHermitPrefab(Holder holder, string key)
    {
        (Hermit.HermitType type, string path) = key switch
        {
            "hermit.baker" => (Hermit.HermitType.Baker, "Hermit Baker"),
            "hermit.horn" => (Hermit.HermitType.Horn, "Hermit Horn"),
            "hermit.horse" => (Hermit.HermitType.Horse, "Hermit Horsekeeper"),
            "hermit.ballista" => (Hermit.HermitType.Ballista, "Hermit Ballista"),
            "hermit.knight" => (Hermit.HermitType.Knight, "Hermit Knight"),
            "hermit.fire" => (Hermit.HermitType.Fire, "Greece/Hermit Fire"),
            _ => (default, null),
        };
        if (path == null) return null;

        var hermits = holder?.hermits;
        int index = (int)type;
        if (hermits != null && (uint)index < hermits.Length && hermits[index] != null)
            return hermits[index].gameObject;
        return Resources.Load<GameObject>(CharacterPath + path);
    }

    private static GameObject FindBiomePrefab(int biome, string tag)
    {
        var paths = BiomeHolder.Inst?.biomePathStrings;
        if (paths == null || biome >= paths.Length || string.IsNullOrEmpty(paths[biome])) return null;
        BiomeData data = Resources.Load<BiomeData>(paths[biome]);
        var swaps = data?.swapData?.prefabSwapPool;
        for (int i = 0; swaps != null && i < swaps.Count; i++)
        {
            var swap = swaps[i];
            if (swap != null && swap.original != null && swap.original.tag == tag && swap.swap != null)
                return swap.swap;
        }
        var unique = data?.biomeSpecificAssets?.uniqueCharacters;
        for (int i = 0; unique != null && i < unique.Count; i++)
        {
            Character character = unique[i];
            if (character != null && character.gameObject.tag == tag) return character.gameObject;
        }
        return null;
    }

    private static Texture2D TryExtract(Sprite sprite)
    {
        if (sprite == null) return null;
        try
        {
            Texture2D source = sprite.texture;
            if (source == null) return null;
            bool readable = source.isReadable;
            return readable || _gpuReads < GpuReadsPerFrame ? ExtractSprite(sprite, source, readable) : null;
        }
        catch (Exception e)
        {
            ReportFailure(e);
            return null;
        }
    }

    private static Texture2D ExtractSprite(Sprite sprite, Texture2D source, bool readable)
    {
        Rect rect = sprite.rect;
        int width = (int)MathF.Round(rect.width), height = (int)MathF.Round(rect.height);
        float pixelsPerUnit = sprite.pixelsPerUnit;
        if (width < 1 || height < 1 || width > MaxSpriteSide || height > MaxSpriteSide
            || !(pixelsPerUnit > 0) || !float.IsFinite(pixelsPerUnit)) return null;

        Vector2[] vertices = sprite.vertices, uvs = sprite.uv;
        ushort[] triangles = sprite.triangles;
        if (vertices == null || uvs == null || triangles == null || vertices.Length < 3
            || vertices.Length != uvs.Length || triangles.Length < 3 || triangles.Length % 3 != 0) return null;

        int atlasW = source.width, atlasH = source.height;
        if (atlasW < 1 || atlasH < 1) return null;
        Vector2 pivot = sprite.pivot;
        float minX = atlasW, minY = atlasH, maxX = 0f, maxY = 0f;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector2 vertex = vertices[i];
            Vector2 uv = uvs[i];
            float x = vertex.x * pixelsPerUnit + pivot.x, y = vertex.y * pixelsPerUnit + pivot.y;
            if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(uv.x) || !float.IsFinite(uv.y)) return null;
            vertices[i] = new Vector2(x, y);
            uv = new Vector2(Math.Clamp(uv.x, 0f, 1f) * atlasW, Math.Clamp(uv.y, 0f, 1f) * atlasH);
            uvs[i] = uv;
            minX = MathF.Min(minX, uv.x);
            minY = MathF.Min(minY, uv.y);
            maxX = MathF.Max(maxX, uv.x);
            maxY = MathF.Max(maxY, uv.y);
        }

        int patchX = 0, patchY = 0, patchW = atlasW, patchH = atlasH;
        Color32[] atlas;
        if (readable) atlas = source.GetPixels32();
        else
        {
            patchX = (int)MathF.Floor(minX);
            patchY = (int)MathF.Floor(minY);
            patchW = (int)MathF.Ceiling(maxX) - patchX;
            patchH = (int)MathF.Ceiling(maxY) - patchY;
            if (patchW < 1 || patchH < 1 || patchW > MaxSpriteSide || patchH > MaxSpriteSide) return null;
            atlas = ReadGpuPatch(source, patchX, patchY, patchW, patchH, atlasW, atlasH);
        }
        if (atlas == null || atlas.Length != patchW * patchH) return null;

        var pixels = new Color32[width * height];
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            if (a >= vertices.Length || b >= vertices.Length || c >= vertices.Length) return null;
            Rasterize(pixels, width, height, vertices[a], vertices[b], vertices[c], uvs[a], uvs[b], uvs[c],
                atlas, patchX, patchY, patchW, patchH);
        }
        return Crop(pixels, width, height);
    }

    private static Color32[] ReadGpuPatch(Texture2D source, int x, int y, int width, int height, int atlasW, int atlasH)
    {
        _gpuReads++;
        RenderTexture previous = RenderTexture.active;
        RenderTexture temporary = null;
        Texture2D staging = null;
        try
        {
            temporary = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Default);
            if (temporary == null) return null;
            Graphics.Blit(source, temporary, new Vector2((float)width / atlasW, (float)height / atlasH),
                new Vector2((float)x / atlasW, (float)y / atlasH));
            RenderTexture.active = temporary;
            staging = new Texture2D(width, height, TextureFormat.RGBA32, false);
            staging.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            return staging.GetPixels32();
        }
        finally
        {
            try { RenderTexture.active = previous; }
            finally
            {
                try { if (temporary != null) RenderTexture.ReleaseTemporary(temporary); }
                finally { if (staging != null) UnityEngine.Object.Destroy(staging); }
            }
        }
    }

    private static void Rasterize(Color32[] pixels, int width, int height, Vector2 a, Vector2 b, Vector2 c,
        Vector2 uvA, Vector2 uvB, Vector2 uvC, Color32[] atlas, int patchX, int patchY, int patchW, int patchH)
    {
        float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        if (MathF.Abs(area) < .0001f) return;
        int left = Math.Max(0, (int)MathF.Floor(MathF.Min(a.x, MathF.Min(b.x, c.x))));
        int right = Math.Min(width, (int)MathF.Ceiling(MathF.Max(a.x, MathF.Max(b.x, c.x))));
        int bottom = Math.Max(0, (int)MathF.Floor(MathF.Min(a.y, MathF.Min(b.y, c.y))));
        int top = Math.Min(height, (int)MathF.Ceiling(MathF.Max(a.y, MathF.Max(b.y, c.y))));
        for (int y = bottom; y < top; y++)
        {
            for (int x = left; x < right; x++)
            {
                float px = x + .5f, py = y + .5f;
                float wa = ((b.x - px) * (c.y - py) - (b.y - py) * (c.x - px)) / area;
                float wb = ((c.x - px) * (a.y - py) - (c.y - py) * (a.x - px)) / area;
                float wc = 1f - wa - wb;
                if (wa < -1e-4f || wb < -1e-4f || wc < -1e-4f) continue;
                int sx = Math.Clamp((int)(wa * uvA.x + wb * uvB.x + wc * uvC.x) - patchX, 0, patchW - 1);
                int sy = Math.Clamp((int)(wa * uvA.y + wb * uvB.y + wc * uvC.y) - patchY, 0, patchH - 1);
                pixels[y * width + x] = atlas[sy * patchW + sx];
            }
        }
    }

    private static Texture2D Crop(Color32[] pixels, int width, int height)
    {
        var alpha = new byte[pixels.Length];
        for (int i = 0; i < pixels.Length; i++) alpha[i] = pixels[i].a;
        var crop = RolePortraitLayout.FindAlphaBounds(alpha, width, height);
        if (crop.Width == 0) return null;
        var cropped = new Color32[crop.Width * crop.Height];
        for (int row = 0; row < crop.Height; row++)
            Array.Copy(pixels, (crop.Y + row) * width + crop.X, cropped, row * crop.Width, crop.Width);
        return CreateTexture(cropped, crop.Width, crop.Height);
    }

    private static Texture2D Placeholder() => _placeholder ??= CreateTexture(new[] { new Color32(143, 160, 166, 52) }, 1, 1);

    private static Texture2D CreateTexture(Color32[] pixels, int width, int height)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        try
        {
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }
        catch
        {
            UnityEngine.Object.Destroy(texture);
            throw;
        }
    }

    private static void ReportFailure(Exception e)
    {
        if (_loggedFailure) return;
        _loggedFailure = true;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[RolePortraits] Portrait unavailable: " + e.GetType().Name);
    }
}
#endif

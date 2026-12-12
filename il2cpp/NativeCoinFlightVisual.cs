using System;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Read the world's coin appearance and apply it to a display-only pooled node.</summary>
internal static class NativeCoinFlightVisual
{
    private const int MaxHierarchyDepth = 8;

    private readonly record struct EnvironmentStamp(IntPtr CurrencyPtr, IntPtr WorldPtr,
        IntPtr LayerPtr, int SceneHandle, IntPtr BiomePtr);

    internal readonly record struct CoinTemplate(Sprite Sprite, Material Material,
        RuntimeAnimatorController Controller, Color Color, Vector3 Scale)
    {
        // A destroyed Unity object compares equal to null but still has a managed wrapper.
        internal bool AssetsLive => (ReferenceEquals(Sprite, null) || IsLive(Sprite))
            && (ReferenceEquals(Material, null) || IsLive(Material))
            && (ReferenceEquals(Controller, null) || IsLive(Controller));
    }

    private readonly record struct TemplateCache(EnvironmentStamp Stamp, CoinTemplate Template);

    private static TemplateCache? _cache;
    private static Sprite _fallbackSprite;
    private static Texture2D _fallbackTexture;
    private static int? _spinStateHash;
    private static uint _phaseSequence;

    internal static void ClearTemplateCache() => _cache = null;

    internal static bool BeginNode(GameObject root, SpriteRenderer renderer, Animator animator,
        Vector3 origin, int sortingLayerID, int sortingOrder, Material fallbackMaterial)
    {
        if (!IsLive(root) || !IsLive(renderer) || !IsLive(animator)) return false;
        if (root.activeSelf) root.SetActive(false);

        CoinTemplate template = GetTemplate();
        RuntimeAnimatorController controller = template.Controller;
        bool animate = IsLive(controller);
        animator.enabled = false;
        if (animator.runtimeAnimatorController != controller)
            animator.runtimeAnimatorController = controller;

        Transform transform = root.transform;
        transform.localScale = template.Scale;
        renderer.color = template.Color;
        renderer.sortingLayerID = sortingLayerID;
        renderer.sortingOrder = sortingOrder;
        Material material = IsLive(template.Material) ? template.Material : fallbackMaterial;
        if (IsLive(material)) renderer.sharedMaterial = material;
        Sprite sprite = animate && IsLive(template.Sprite) ? template.Sprite : EnsureFallbackSprite();
        renderer.sprite = sprite;

        if (animate)
        {
            animator.updateMode = AnimatorUpdateMode.Normal;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.enabled = true;
        }
        bool visible = animate || IsLive(sprite);
        renderer.enabled = visible;
        SetPosition(transform, origin);
        root.SetActive(visible);
        if (animate && IsActiveInHierarchy(root))
        {
            animator.Play(_spinStateHash ??= Animator.StringToHash("coin_spin"), 0, NextPhase(ref _phaseSequence));
            animator.Update(0f);
        }
        return visible;
    }

    internal static void DeactivateNode(GameObject root, SpriteRenderer renderer)
    {
        if (IsLive(root)) root.SetActive(false);
        if (IsLive(renderer)) renderer.enabled = false;
    }

    internal static void SetPosition(Transform transform, Vector3 position)
    {
#if IL2CPP
        Il2CppFastRead.TransformSetPosition(transform, position);
#else
        transform.position = position;
#endif
    }

    internal static float NextPhase(ref uint sequence)
        => (float)((unchecked(sequence++) * 0.61803398875d) % 1d) % 1f;

    internal static bool TrySampleArc(Vector3 from, Vector3 to, float progress, float arc, out Vector3 position)
    {
        position = from;
        if (!float.IsFinite(progress) || !float.IsFinite(arc)
            || !float.IsFinite(from.x) || !float.IsFinite(from.y) || !float.IsFinite(from.z)
            || !float.IsFinite(to.x) || !float.IsFinite(to.y) || !float.IsFinite(to.z)) return false;
        float t = Math.Clamp(progress, 0f, 1f);
        position = t == 0f ? from : t == 1f ? to : new Vector3(
            from.x + (to.x - from.x) * t,
            from.y + (to.y - from.y) * t + 4f * arc * t * (1f - t),
            from.z + (to.z - from.z) * t);
        return float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z);
    }

    private static CoinTemplate GetTemplate()
    {
        try
        {
            var managers = Managers.Inst;
            var currency = managers?.currency;
            var world = managers?.world;
            var layer = world?.gameLayer;
            var biome = BiomeData.Current;
            int sceneHandle = 0;
            if (IsLive(layer))
            {
#if IL2CPP
                sceneHandle = Il2CppFastRead.ComponentSceneHandle(layer);
#else
                sceneHandle = layer.gameObject.scene.handle;
#endif
            }
            var stamp = new EnvironmentStamp(Pointer(currency), world == null ? IntPtr.Zero : world.Pointer,
                Pointer(layer), sceneHandle, Pointer(biome));
            if (_cache is TemplateCache cached && cached.Stamp == stamp && cached.Template.AssetsLive)
                return cached.Template;

            _cache = null;
            // A prefab may become ready later under the same stamp during world loading.
            if (TryResolveCoinTemplate(currency, biome, out CoinTemplate template) && IsLive(template.Controller))
            {
                _cache = new TemplateCache(stamp, template);
                return template;
            }
        }
        catch (Exception)
        {
            // During load/unload the game's currency or biome asset access can be unavailable.
            _cache = null;
        }
        return new CoinTemplate(null, null, null, Color.white, Vector3.one);
    }

    internal static bool TryResolveCoinTemplate(CurrencyManager currency, BiomeData biome, out CoinTemplate template)
    {
        template = default;
        if (!IsLive(currency) || !currency.TryGetData(CurrencyType.Coins, out CurrencyConfig config)
            || config == null || !IsLive(config.Prefab)) return false;
        GameObject baseGo = config.Prefab.gameObject;
        if (!IsLive(baseGo)) return false;

        GameObject worldGo = baseGo;
        BiomeData current = biome;
        for (int depth = 0; depth < MaxHierarchyDepth && IsLive(current); depth++, current = current.baseData)
        {
            GameObject replacement = FindPrefabSwap(current.swapData, baseGo);
            if (IsLive(replacement) && !SameAsset(replacement, baseGo))
            {
                worldGo = replacement;
                break;
            }
        }

        SpriteRenderer sr = worldGo.GetComponentInChildren<SpriteRenderer>();
        if (!IsLive(sr)) return false;
        Animator anim = worldGo.GetComponentInChildren<Animator>();
        Sprite sprite = sr.sprite;
        RuntimeAnimatorController controller = IsLive(anim) ? anim.runtimeAnimatorController : null;

        // Prefab and per-asset swaps are independent. For each asset the closest biome wins.
        Sprite spriteSwap = null;
        RuntimeAnimatorController controllerSwap = null;
        current = biome;
        for (int depth = 0; depth < MaxHierarchyDepth && IsLive(current); depth++, current = current.baseData)
        {
            BiomeSwapData swap = current.swapData;
            if (!IsLive(swap)) continue;
            controllerSwap ??= FindAnimatorSwap(swap, controller);
            spriteSwap ??= FindSpriteSwap(swap, sprite);
            if (controllerSwap != null && spriteSwap != null) break;
        }

        Material material = sr.sharedMaterial;
#if IL2CPP
        Color color = Il2CppFastRead.SpriteColor(sr);
#else
        Color color = sr.color;
#endif
        template = new CoinTemplate(LiveOrNull(spriteSwap ?? sprite), LiveOrNull(material),
            LiveOrNull(controllerSwap ?? controller), color, ReadScale(worldGo.transform, sr.transform));
        return true;
    }

    private static GameObject FindPrefabSwap(BiomeSwapData swap, GameObject original)
    {
        if (!IsLive(swap)) return null;
        try
        {
            GameObject result = swap.GetPrefabSwap(original);
            if (IsLive(result) && !SameAsset(result, original)) return result;
        }
        catch (Exception) { } // Some hosts do not initialize the native swap lookup dictionary.

        var entries = swap.prefabSwapPool;
        if (entries == null) return null;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry != null && SameAsset(entry.original, original)
                && IsLive(entry.swap) && !SameAsset(entry.swap, original)) return entry.swap;
        }
        return null;
    }

    private static RuntimeAnimatorController FindAnimatorSwap(BiomeSwapData swap, RuntimeAnimatorController original)
    {
        if (!IsLive(original)) return null;
        var entries = swap.animatorSwapPool;
        if (entries == null) return null;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry != null && SameAsset(entry.original, original)
                && IsLive(entry.swap) && !SameAsset(entry.swap, original)) return entry.swap;
        }
        return null;
    }

    private static Sprite FindSpriteSwap(BiomeSwapData swap, Sprite original)
    {
        if (!IsLive(original)) return null;
        var entries = swap.spriteSwapPool;
        if (entries == null) return null;
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry != null && SameAsset(entry.original, original)
                && IsLive(entry.swap) && !SameAsset(entry.swap, original)) return entry.swap;
        }
        return null;
    }

    private static Vector3 ReadScale(Transform root, Transform child)
    {
        Vector3 scale = Vector3.one;
        for (int depth = 0; depth < MaxHierarchyDepth && IsLive(child); depth++)
        {
            Vector3 local = child.localScale;
            scale.x *= PositiveScale(local.x);
            scale.y *= PositiveScale(local.y);
            scale.z *= PositiveScale(local.z);
            if (SameAsset(child, root)) break;
            child = child.parent;
        }
        return new Vector3(PositiveScale(scale.x), PositiveScale(scale.y), PositiveScale(scale.z));
    }

    private static float PositiveScale(float value) => float.IsFinite(value) && value > 0f ? value : 1f;

    private static Sprite EnsureFallbackSprite()
    {
        if (IsLive(_fallbackSprite) && IsLive(_fallbackTexture)) return _fallbackSprite;
        if (IsLive(_fallbackSprite)) UnityEngine.Object.Destroy(_fallbackSprite);
        if (IsLive(_fallbackTexture)) UnityEngine.Object.Destroy(_fallbackTexture);
        _fallbackSprite = null;
        _fallbackTexture = null;

        const int size = 10;
        Texture2D texture = null;
        try
        {
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x - 4.5f;
                float dy = y - 4.5f;
                float radiusSquared = dx * dx + dy * dy;
                if (radiusSquared > 23f) continue;
                pixels[y * size + x] = radiusSquared > 14f ? new Color32(163, 98, 25, 255)
                    : dx < -0.5f && dy > 0.5f ? new Color32(255, 240, 161, 255)
                    : new Color32(244, 182, 58, 255);
            }
            texture.SetPixels32(pixels);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.Apply(false, true);
            _fallbackSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0f),
                32f, 0u, SpriteMeshType.FullRect);
            if (IsLive(_fallbackSprite)) _fallbackTexture = texture;
            else UnityEngine.Object.Destroy(texture);
        }
        catch (Exception)
        {
            if (IsLive(texture)) UnityEngine.Object.Destroy(texture);
        }
        return _fallbackSprite;
    }

    private static T LiveOrNull<T>(T value) where T : UnityEngine.Object => IsLive(value) ? value : null;

    private static bool SameAsset(UnityEngine.Object left, UnityEngine.Object right)
        => IsLive(left) && IsLive(right) && (left == right || left.Pointer == right.Pointer);

    private static IntPtr Pointer(UnityEngine.Object value) => IsLive(value) ? value.Pointer : IntPtr.Zero;

    private static bool IsActiveInHierarchy(GameObject root)
    {
#if IL2CPP
        return Il2CppFastRead.ActiveInHierarchy(root);
#else
        return root != null && root.activeInHierarchy;
#endif
    }

    private static bool IsLive(UnityEngine.Object value)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(value);
#else
        return value != null;
#endif
    }
}

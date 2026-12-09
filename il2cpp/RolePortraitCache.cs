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
                Sprite prefab = FindSprite(ResolvePrefab(key, biome));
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
        RoleScaleRuntime.CourierKey => EmbeddedFrame(CoinCourierVisuals.ResourceName,
            CoinCourierPoseTable.CellPixels, CoinCourierPoseTable.CellPixels, CoinCourierPoseTable.AtlasRows),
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

    private static Texture2D EmbeddedFrame(string resource, int cellWidth = 0, int cellHeight = 0, int rows = 1)
    {
        if (Embedded.TryGetValue(resource, out Texture2D portrait)) return portrait;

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
                    // Frame zero is the top-left cell, but Unity reads pixel rows from the bottom.
                    if (width <= sheet.width && height * rows == sheet.height)
                    {
                        Color[] frame = sheet.GetPixels(0, (rows - 1) * height, width, height);
                        var pixels = new Color32[frame.Length];
                        for (int i = 0; i < frame.Length; i++) pixels[i] = frame[i];
                        portrait = Crop(pixels, width, height);
                    }
                }
            }
        }
        catch (Exception e) { ReportFailure(e); }
        finally { if (sheet != null) UnityEngine.Object.Destroy(sheet); }
        Embedded[resource] = portrait;
        return portrait;
    }

    internal static Sprite FindSprite(GameObject root, bool live = false)
    {
        if (root == null) return null;
        SpriteRenderer main = root.GetComponent<SpriteRenderer>();
        if (main != null && main.enabled && main.sprite != null) return main.sprite;
        var renderers = root.GetComponentsInChildren<SpriteRenderer>(!live);
        for (int i = 0; renderers != null && i < renderers.Length; i++)
        {
            SpriteRenderer renderer = renderers[i];
            if (renderer != null && renderer.enabled && renderer.sprite != null) return renderer.sprite;
        }
        return null;
    }

    private static GameObject ResolvePrefab(string key, int biome)
    {
        var holder = Managers.Inst?.holder;
        if (key.StartsWith("hermit.", StringComparison.Ordinal))
            return FindHermitPrefab(holder, key);

        switch (key)
        {
            case "pet.dog": return holder?.dogPrefab?.gameObject;
            case "pet.cat_norse": return holder?.catPrefab?.gameObject
                ?? Resources.Load<GameObject>(CharacterPath + "Norselands/Cat_norselands");
            case "pet.cat_egypt": return Resources.Load<GameObject>(CharacterPath + "Norselands/Cat_egypt");
            case "animal.deer": return Resources.Load<GameObject>(biome == 1 ? "Prefabs/Wildlife/Deer_bamboo" : "Prefabs/Wildlife/Deer");
            case "follower.norse": return Resources.Load<GameObject>(CharacterPath + "Norselands/Archer_Soldier_norselands");
            case "summon.ghost_greece": return Resources.Load<GameObject>(CharacterPath + "Greece/Warrior_Ghost_Greece");
            case "summon.ghost_norse": return Resources.Load<GameObject>(CharacterPath + "Norselands/Warrior_Ghost_norselands");
            case "summon.anubis_egypt": return Resources.Load<GameObject>(CharacterPath + "Egypt/Anubis_Warrior_egypt");
        }

        int dot = key.IndexOf('.');
        string role = dot < 0 ? key : key.Substring(0, dot);
        string variant = dot < 0 ? null : key.Substring(dot + 1);
        string tag = role switch
        {
            "worker" => "Worker",
            "peasant" => "Peasant",
            "farmer" => "Farmer",
            // Follower looks come from the soldier animator override on a live Archer.
            "archer" => "Archer",
            "banker" or "assistant" => "Banker",
            "crossbowman" => "Crossbowman",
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
        if (role == "ninja" && (prefab == null || prefab.GetComponent<Ninja>()?._isFisher != (variant == "fisher")))
            return null;
        // The base Ninja prefab's serialized sprite is a slash frame.
        if (role == "ninja" && FindSprite(prefab)?.name.IndexOf("slash", StringComparison.OrdinalIgnoreCase) >= 0)
            return null;
        return prefab;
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

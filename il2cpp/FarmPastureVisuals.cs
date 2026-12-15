using System;
using System.IO;
#if IL2CPP
using Il2CppInterop.Runtime.Injection;
#endif
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class FarmPastureVisuals
{
    private const float PixelsPerUnit = 32f;
    private static readonly Atlas Sign = new Atlas("Sign", 4, 1, 48, 48, 0f);
    private static readonly Atlas Pen = new Atlas("Pen", 3, 3, 224, 56, 0f);
    private static readonly Atlas Keeper = new Atlas("Caretaker", 8, 6, 60, 60, 0f, 47.628f);
    private static readonly Atlas Pond = new Atlas("Pond", 8, 5, 32, 24, 0.5f);
    private static readonly Atlas Sheep = new Atlas("Sheep", 8, 2, 24, 16, 0f);
    private static readonly Atlas Hay = new Atlas("Hay", 4, 1, 32, 32, 0f);
    private static AnimalTemplate[] _critters;
    private static AnimalTemplate _groomTemplate;
#if ANDROID
    private static Material[] _groomMaterials;
#else
    private static MaterialPropertyBlock _groomPropertyBlock;
#endif
    private static bool _searchedGroom;
    private static Material _groundMaterial;
    private static Water _water;
    private static Renderer _waterRenderer;
    private static bool _searchedWater;
    private static readonly int Speed = Animator.StringToHash("Speed");
    private static readonly int ReadyAttack = Animator.StringToHash("ReadyAttack");
    private static readonly int Attack = Animator.StringToHash("Attack");
    private static readonly int RecolorA = Shader.PropertyToID("_RecolorA");
    private static readonly int RecolorB = Shader.PropertyToID("_RecolorB");

    private sealed class Atlas
    {
        private readonly string _resource;
        private readonly int _columns, _rows, _width, _height;
        private readonly float _pivotY;
        private readonly float _pixelsPerUnit;
        private Texture2D _texture;
        private Sprite[] _frames;

        internal Atlas(string name, int columns, int rows, int width, int height, float pivotY,
            float pixelsPerUnit = PixelsPerUnit)
        {
            _resource = "KingdomEnhancedMod.FarmPasture" + name + "Atlas.png";
            _columns = columns;
            _rows = rows;
            _width = width;
            _height = height;
            _pivotY = pivotY;
            _pixelsPerUnit = pixelsPerUnit;
        }

        internal Sprite this[int index] => _frames[index];

        internal void Load()
        {
            if (_frames != null) return;
            using var stream = typeof(FarmPastureVisuals).Assembly.GetManifestResourceStream(_resource);
            if (stream == null) throw new InvalidOperationException("Missing " + _resource);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            _texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            _frames = new Sprite[_columns * _rows];
            try
            {
                if (!ImageConversion.LoadImage(_texture, buffer.ToArray(), false)
                    || _texture.width != _columns * _width || _texture.height != _rows * _height)
                    throw new InvalidOperationException("Invalid atlas dimensions for " + _resource);
                _texture.filterMode = FilterMode.Point;
                _texture.wrapMode = TextureWrapMode.Clamp;
                for (int row = 0; row < _rows; row++)
                for (int col = 0; col < _columns; col++)
                {
                    var rect = new Rect(col * _width, (_rows - 1 - row) * _height, _width, _height);
                    Sprite frame = Sprite.Create(_texture, rect, new Vector2(0.5f, _pivotY), _pixelsPerUnit, 0u, SpriteMeshType.FullRect);
                    if (frame == null) throw new InvalidOperationException("Could not slice " + _resource);
                    frame.hideFlags = HideFlags.HideAndDontSave;
                    _frames[row * _columns + col] = frame;
                }
            }
            catch
            {
                Clear();
                throw;
            }
        }

        internal void Clear()
        {
            if (_frames != null)
                foreach (Sprite sprite in _frames) if (sprite != null) Object.Destroy(sprite);
            if (_texture != null) Object.Destroy(_texture);
            _frames = null;
            _texture = null;
        }
    }

    internal static void Prepare(Farmhouse farm)
    {
#if IL2CPP
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(FarmPastureAnimReceiver)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(FarmPastureAnimReceiver));
#endif
        Sign.Load();
        Pen.Load();
        Keeper.Load();
        Pond.Load();
        Sheep.Load();
        Hay.Load();
        if (_groundMaterial != null) return;
        foreach (SpriteRenderer sr in farm.GetComponentsInChildren<SpriteRenderer>(true))
        {
            Material material = sr.sharedMaterial;
            if (material != null && material.name.StartsWith("Pow-Diffuse", StringComparison.Ordinal))
            {
                _groundMaterial = material;
                return;
            }
        }

        // Some farmhouse skins use another shader. A live farmer still has the ground sprite material.
        Farmer farmer = Object.FindObjectOfType<Farmer>();
        SpriteRenderer renderer = farmer != null ? farmer.GetComponentInChildren<SpriteRenderer>() : null;
        Material fallback = renderer != null ? renderer.sharedMaterial : null;
        if (fallback != null && fallback.name.StartsWith("Pow-Diffuse", StringComparison.Ordinal))
            _groundMaterial = fallback;
    }

    private static SpriteRenderer SpriteChild(Transform parent, string name, Sprite sprite,
        float x, float y, float z, int order, Material material = null)
    {
        var go = new GameObject(name);
        Transform transform = go.transform;
        transform.SetParent(parent, false);
        transform.position = new Vector3(x, y, z);
        var renderer = go.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingLayerID = 0;
        renderer.sortingOrder = order;
        if (material == null) material = _groundMaterial;
        if (material != null) renderer.sharedMaterial = material;
        return renderer;
    }

    internal static SpriteRenderer CreateSign(Transform parent, float x, float y, float z, bool built)
        => SpriteChild(parent, "KEM_PastureSign", Sign[built ? 3 : 0], x, y, z - 0.05f, 31);

    internal static void AnimateSign(SpriteRenderer sign, float time, bool selected)
        => Frame(sign, Sign[selected ? 1 : time % 5f < 0.6f ? 2 : 0]);

    private static void Frame(SpriteRenderer renderer, Sprite sprite)
    {
        if (renderer.sprite != sprite) renderer.sprite = sprite;
    }

    private static void WaterLine(Transform parent, float ground, out float top, out float z, out int order)
    {
        if (!_searchedWater)
        {
            _searchedWater = true;
            foreach (Water water in Object.FindObjectsOfType<Water>())
            {
                if (water == null || !water.gameObject.activeInHierarchy
                    || water.gameObject.scene.handle != parent.gameObject.scene.handle) continue;
                Renderer renderer = water.GetComponent<MeshRenderer>();
                if (renderer == null) renderer = water.GetComponent<Renderer>();
                if (renderer == null) renderer = water.GetComponentInChildren<Renderer>();
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy
                    || renderer.bounds.size.y <= 0.05f) continue;
                _water = water;
                _waterRenderer = renderer;
                break;
            }
        }

        top = _waterRenderer != null ? _waterRenderer.bounds.max.y : ground - 0.12f;
        z = _water != null ? _water.transform.position.z : -0.5f;
        order = _waterRenderer != null ? _waterRenderer.sortingOrder : 0;
    }

    private sealed class AnimalTemplate
    {
        internal Sprite Sprite;
        internal Material Material;
        internal RuntimeAnimatorController Controller;
    }

    private static GameObject FindPrefab(string folder, string name)
    {
        foreach (GameObject asset in Resources.LoadAll<GameObject>(folder))
            if (asset != null && string.Equals(asset.name, name, StringComparison.OrdinalIgnoreCase)) return asset;
        return null;
    }

    private static AnimalTemplate ReadAnimalTemplate(GameObject prefab)
    {
        if (prefab == null) return null;
        Animator animator = prefab.GetComponentInChildren<Animator>(true);
        RuntimeAnimatorController controller = animator != null ? animator.runtimeAnimatorController : null;
        if (controller == null) return null;
        SpriteRenderer renderer = animator.GetComponent<SpriteRenderer>();
        if (renderer == null) renderer = prefab.GetComponentInChildren<SpriteRenderer>(true);
        return renderer == null ? null : new AnimalTemplate
            { Sprite = renderer.sprite, Material = renderer.sharedMaterial, Controller = controller };
    }

    private static Animator AddVisualAnimator(GameObject node, RuntimeAnimatorController controller)
    {
        node.AddComponent<FarmPastureAnimReceiver>();
        var animator = node.AddComponent<Animator>();
        animator.runtimeAnimatorController = controller;
        return animator;
    }

    private static AnimalTemplate AnimalAsset(string name, string swapName = null)
    {
        GameObject original = Resources.Load<GameObject>("prefabs/wildlife/" + name);
        if (original == null) original = FindPrefab("prefabs/wildlife", name);
        if (original == null) return null;
        BiomeSwapData swap = swapName == null ? null : Resources.Load<BiomeSwapData>("biome/swapdata/" + swapName);
        var prefab = original;
        var prefabs = swap?.prefabSwapPool;
        if (prefabs != null)
            for (int i = 0; i < prefabs.Count; i++)
            {
                var entry = prefabs[i];
                if (entry != null && entry.original == original && entry.swap != null)
                {
                    prefab = entry.swap;
                    break;
                }
            }
        AnimalTemplate asset = ReadAnimalTemplate(prefab);
        if (asset == null) return null;

        RuntimeAnimatorController controller = asset.Controller;
        var overrides = swap?.animatorSwapPool;
        if (overrides != null)
            for (int i = 0; i < overrides.Count; i++)
            {
                var entry = overrides[i];
                if (entry != null && entry.original == controller && entry.swap != null)
                {
                    controller = entry.swap;
                    break;
                }
            }
        if (swap != null && prefab == original && controller == asset.Controller
            && !string.Equals(name, "boarpiglet", StringComparison.Ordinal)) return null;

        asset.Controller = controller;
        return asset;
    }

    private static void LoadGroom()
    {
        if (_searchedGroom) return;
        _searchedGroom = true;
        GameObject prefab = Resources.Load<GameObject>("Prefabs/Characters/norselands/Stable_Keeper_norselands");
        if (prefab == null) prefab = Resources.Load<GameObject>("Prefabs/Characters/Norselands/Stable_Keeper_norselands");
        if (prefab == null) prefab = FindPrefab("Prefabs/Characters", "Stable_Keeper_norselands");
        _groomTemplate = ReadAnimalTemplate(prefab);
    }

    private static Color ToColor((float R, float G, float B) rgb) => new Color(rgb.R, rgb.G, rgb.B, 1f);

#if ANDROID
    private static Material GroomMaterial(Material template, uint seed)
    {
        if (template == null) return null;
        _groomMaterials ??= new Material[FarmPasturePolicy.GroomColorVariantCount];
        int variant = FarmPasturePolicy.GroomColorVariant(seed);
        Material material = _groomMaterials[variant];
#if IL2CPP
        if (Il2CppFastRead.IsLive(material)) return material;
#else
        if (material != null) return material;
#endif
        material = new Material(template) { hideFlags = HideFlags.HideAndDontSave };
        material.SetColor(RecolorA, ToColor(FarmPasturePolicy.GroomOutfitRgb(seed)));
        material.SetColor(RecolorB, ToColor(FarmPasturePolicy.GroomSkinRgb(seed)));
        _groomMaterials[variant] = material;
        return material;
    }
#else
    private static void RecolorGroom(SpriteRenderer groom, uint seed)
    {
        _groomPropertyBlock ??= new MaterialPropertyBlock();
        Color outfit = ToColor(FarmPasturePolicy.GroomOutfitRgb(seed));
        Color skin = ToColor(FarmPasturePolicy.GroomSkinRgb(seed));
#if IL2CPP && BIE
        Il2CppFastRead.PropertyBlockSetColor(_groomPropertyBlock, RecolorA, outfit);
        Il2CppFastRead.PropertyBlockSetColor(_groomPropertyBlock, RecolorB, skin);
        Il2CppFastRead.RendererSetPropertyBlock(groom, _groomPropertyBlock);
#else
        _groomPropertyBlock.SetColor(RecolorA, outfit);
        _groomPropertyBlock.SetColor(RecolorB, skin);
        groom.SetPropertyBlock(_groomPropertyBlock);
#endif
    }
#endif

    private static void LoadAnimals()
    {
        if (_critters != null) return;
        var rabbit = AnimalAsset("critter");
        var pig = AnimalAsset("boarpiglet");
        var grouseMale = AnimalAsset("crittervariant_grouse_m_norselands");
        var grouseFemale = AnimalAsset("crittervariant_grouse_f_norselands");
        var critters = new AnimalTemplate[(int)FarmPastureCritter.Squirrel + 1];
        critters[(int)FarmPastureCritter.GrouseMale] = grouseMale ?? grouseFemale;
        critters[(int)FarmPastureCritter.GrouseFemale] = grouseFemale ?? grouseMale;
        critters[(int)FarmPastureCritter.Chicken] = AnimalAsset("critter_chicken_egypt variant")
            ?? AnimalAsset("crittervariant", "deadlandsswapdata") ?? critters[(int)FarmPastureCritter.GrouseMale] ?? rabbit;
        critters[(int)FarmPastureCritter.PigGreece] = AnimalAsset("boarpiglet", "greeceswapdata") ?? pig;
        critters[(int)FarmPastureCritter.PigClassic] = pig;
        critters[(int)FarmPastureCritter.PigBamboo] = AnimalAsset("boarpiglet", "bambooswapdata") ?? pig;
        critters[(int)FarmPastureCritter.RabbitNorse] = AnimalAsset("critter", "norselandsswapdata") ?? rabbit;
        critters[(int)FarmPastureCritter.RabbitClassic] = rabbit;
        critters[(int)FarmPastureCritter.RabbitBamboo] = AnimalAsset("critter", "bambooswapdata") ?? rabbit;
        critters[(int)FarmPastureCritter.RabbitGreece] = AnimalAsset("critter", "greeceswapdata") ?? rabbit;
        critters[(int)FarmPastureCritter.Squirrel] = AnimalAsset("crittervariant_squirrel_norselands") ?? rabbit;
        _critters = critters;
    }

    private static bool IsSheep(FarmPastureCritter critter)
        => critter is FarmPastureCritter.WhiteSheep or FarmPastureCritter.BrownSheep;

    internal sealed class View
    {
        private enum GroomSwing { Waiting, Ready, Triggered, Done }

        private struct Animal
        {
            internal SpriteRenderer Renderer;
            internal Transform Transform;
            internal Animator Animator;
            internal float X, Home, Phase, LastSpeed;
            internal int Facing;
            internal bool WarmOat;
        }

        private struct FrySchool
        {
            internal SpriteRenderer Renderer;
            internal Transform Transform;
            internal float X;
        }

        private readonly SpriteRenderer _back, _front, _net, _keeper, _grain, _manureA, _manureB, _flight, _ripple, _splash;
        private readonly SpriteRenderer _hayStack, _hayPile, _hayCarry;
        private readonly Transform _keeperTransform, _flightTransform, _groomTransform;
        private readonly Transform _hayCarryTransform;
        private readonly Animator _groomAnimator;
        private readonly FarmPastureHayChore _hayChore;
        private readonly SpriteRenderer[] _fish = new SpriteRenderer[3];
        private readonly Transform[] _fishTransforms = new Transform[3];
        private readonly FrySchool[] _fry;
        private readonly Animal[] _residents;
        private readonly float[] _fishX = new float[3];
        private readonly float _center, _ground, _z, _side, _top, _fishDepth, _fryDepth, _effectDepth, _tankSide;
        private readonly int _fishOrder, _manureCount;
        private float _time;
        private float _keeperX;
        private float _hayPileAlpha;
        private float _groomX, _groomFacing, _groomSpeed, _groomDelay;
        private FarmPasturePhase _groomPhase;
        private bool _groomNight;
        private GroomSwing _groomSwing;

        internal View(Transform parent, FarmPastureSite site, float y, float layerZ, uint seed)
        {
            _center = site.Center;
            _ground = y;
            _z = layerZ;
            _side = site.Side;
            _tankSide = _side;
            _manureCount = 1 + (int)((seed >> 8) % 2);
            _keeperX = _side * -2.15f;
            WaterLine(parent, y, out _top, out float waterZ, out int waterOrder);
            _fishDepth = Mathf.Min(layerZ - 0.84f, waterZ - 0.34f);
            _fryDepth = Mathf.Min(layerZ - 0.835f, waterZ - 0.335f);
            _effectDepth = Mathf.Min(layerZ - 0.86f, waterZ - 0.36f);
            _fishOrder = waterOrder + 2;
            float netDepth = Mathf.Min(layerZ - 0.83f, waterZ - 0.33f);

            _back = SpriteChild(parent, "KEM_PastureBack", Pen[0], _center, y, layerZ + 0.05f, 10);
            _front = SpriteChild(parent, "KEM_PastureFront", Pen[3], _center, y, layerZ - 0.05f, 30);
            _net = SpriteChild(parent, "KEM_PastureNet", Pen[6], _center, _top - 1.45f, netDepth, waterOrder + 3);
            _back.flipX = _side < 0f;
            // The fence artwork spans 208 px inside each 224 px cell, exactly two plots.
            // Net posts occupy 48 px below the transparent top margin. Bring their tips
            // to waterTop + 0.30 while keeping the submerged baseline at waterTop - 1.45.
            _net.transform.localScale = new Vector3(1f, 56f / 48f, 1f);
            CreateSign(parent, site.SignX, y, layerZ, true);
            _grain = SpriteChild(parent, "KEM_PastureGrain", Keeper[47], _center + _side * 0.35f, y, layerZ + 0.02f, 14);
            _manureA = SpriteChild(parent, "KEM_PastureManure", Keeper[44], _center + _side * 0.8f, y, layerZ + 0.02f, 14);
            _manureB = SpriteChild(parent, "KEM_PastureManure", Keeper[45], _center + _side * 1.25f, y, layerZ + 0.02f, 14);
            _flight = SpriteChild(parent, "KEM_PastureThrow", Keeper[46], _center, y, layerZ - 0.02f, 26);
            _keeper = SpriteChild(parent, "KEM_PastureKeeper", Keeper[0], _center + _keeperX, y, layerZ - 0.02f, 26);
            _keeperTransform = _keeper.transform;
            _flightTransform = _flight.transform;
            _hayChore = new FarmPastureHayChore(seed);
            LoadGroom();
            if (_groomTemplate != null)
            {
                _groomX = 1.15f * _side;
                _groomFacing = -_side;
                _groomSpeed = -1f;
                Material material = _groomTemplate.Material;
#if ANDROID
                material = GroomMaterial(material, seed);
#endif
                var groom = SpriteChild(parent, "KEM_PastureGroom", _groomTemplate.Sprite,
                    _center + _groomX, y, layerZ - 0.015f, 24, material);
#if !ANDROID
                if (material != null) RecolorGroom(groom, seed);
#endif
                _groomTransform = groom.transform;
                _groomTransform.localScale = new Vector3(_groomFacing, FarmPastureHayChore.GroomScaleY, 1f);
                _groomAnimator = AddVisualAnimator(groom.gameObject, _groomTemplate.Controller);
            }
            _hayStack = SpriteChild(parent, "KEM_PastureHayStack", Hay[0],
                _center + _side * FarmPastureHayChore.HayStackOffset, y, layerZ + 0.01f, 15);
            _hayPile = SpriteChild(parent, "KEM_PastureHayPile", Hay[3],
                _center + _side * FarmPastureHayChore.DepositPileOffset, y, layerZ + 0.02f, 14);
            _hayCarry = SpriteChild(parent, "KEM_PastureHayCarry", Hay[2], _center + _groomX, y, layerZ - 0.018f, 25);
            _hayCarryTransform = _hayCarry.transform;
            _hayPile.enabled = _hayCarry.enabled = false;
            _ripple = SpriteChild(parent, "KEM_PastureRipple", Pond[16], _center + _tankSide * 1.7f, _top - 0.50f, _effectDepth, waterOrder + 4);
            _splash = SpriteChild(parent, "KEM_PastureSplash", Pond[24], _center + _tankSide * 1.7f, _top - 0.45f, _effectDepth, waterOrder + 4);
            for (int i = 0; i < _fish.Length; i++)
            {
                _fishX[i] = (i - 1) * 1.65f;
                _fish[i] = SpriteChild(parent, "KEM_PastureFish", Pond[(i % 2) * 8], _center + _fishX[i],
                    _top - 0.64f - i * 0.16f, _fishDepth, _fishOrder);
                _fishTransforms[i] = _fish[i].transform;
            }
            _fry = new FrySchool[2 + (int)((seed >> 4) % 2)];
            for (int i = 0; i < _fry.Length; i++)
            {
                float x = (i - (_fry.Length - 1) * 0.5f) * 1.35f;
                var renderer = SpriteChild(parent, "KEM_PastureFry", Pond[32 + i % 8], _center + x,
                    _top - 0.58f - i * 0.16f, _fryDepth, waterOrder + 1);
                _fry[i] = new FrySchool { Renderer = renderer, Transform = renderer.transform, X = x };
            }

            LoadAnimals();
            var roster = FarmPasturePolicy.ThemeRoster(seed);
            int count = 0;
            foreach (var critter in roster)
                if (IsSheep(critter) || _critters[(int)critter] != null) count++;
            _residents = new Animal[count];
            int next = 0;
            foreach (var critter in roster)
            {
                bool sheep = IsSheep(critter);
                AnimalTemplate asset = _critters[(int)critter];
                if (!sheep && asset == null) continue;
                float x = count == 1 ? 0f : -2.35f + next * 4.7f / (count - 1);
                bool warmOat = critter == FarmPastureCritter.BrownSheep;
                var renderer = sheep
                    ? SpriteChild(parent, "KEM_PastureSheep", Sheep[warmOat ? 8 : 0], _center + x, y, layerZ, 18 + next)
                    : SpriteChild(parent, "KEM_PastureAnimal", asset.Sprite, _center + x, y, layerZ, 18 + next, asset.Material);
                _residents[next] = new Animal
                {
                    Renderer = renderer, Transform = renderer.transform,
                    Animator = sheep ? null : AddVisualAnimator(renderer.gameObject, asset.Controller),
                    X = x, Home = x, LastSpeed = -1f, Facing = 1, WarmOat = warmOat,
                    Phase = next * 1.63f + (seed % 17) * 0.19f
                };
                next++;
            }
            _grain.enabled = _manureA.enabled = _manureB.enabled = _flight.enabled = _ripple.enabled = _splash.enabled = false;
        }

        internal void Draw(FarmPastureCycle cycle, float dt)
        {
            _time += dt;
            FarmPasturePhase phase = cycle.Phase;
            float p = cycle.Progress;
            bool night = cycle.Resting;
            bool feeding = cycle.Gathering;
            Frame(_back, Pen[night ? 2 : feeding ? 1 : 0]);
            Frame(_front, Pen[night ? 5 : feeding ? 4 : 3]);
            Frame(_net, Pen[night ? 8 : 6 + (int)(_time * 1.3f) % 2]);
            _grain.enabled = feeding;
            _manureA.enabled = cycle.HasManure && (phase != FarmPasturePhase.Scoop || p < 0.55f);
            _manureB.enabled = cycle.HasManure && _manureCount == 2;

            float target = phase switch
            {
                FarmPasturePhase.Idle => -2.15f + Mathf.Sin(_time * 0.6f) * 0.3f,
                FarmPasturePhase.Bucket => Mathf.Lerp(-2.15f, -0.32f, p),
                FarmPasturePhase.Scatter => -0.32f,
                FarmPasturePhase.Scoop => Mathf.Lerp(-0.32f, 0.9f, Mathf.Min(1f, p * 2f)),
                FarmPasturePhase.Carry => Mathf.Lerp(0.9f, -1.55f, p),
                _ => -1.55f
            };
            target = (night ? -2.25f : target) * _side;
            float before = _keeperX;
            _keeperX = Mathf.MoveTowards(_keeperX, target, 1.8f * dt);
            int loop = (int)(_time * 3f);
            int keeperFrame = night ? 40 + loop % 4 : phase switch
            {
                FarmPasturePhase.Idle => loop % 8,
                FarmPasturePhase.Bucket => 8 + (int)(p * 8f) % 8,
                FarmPasturePhase.Scatter => 16 + (int)(p * 8f) % 8,
                FarmPasturePhase.Scoop => 24 + (int)(p * 8f) % 8,
                FarmPasturePhase.Carry => 32 + (int)(p * 8f) % 4,
                FarmPasturePhase.Throw => 36 + (int)(p * 4f) % 4,
                _ => 39
            };
            Frame(_keeper, Keeper[keeperFrame]);
            _keeperTransform.position = new Vector3(_center + _keeperX, _ground, _z - 0.02f);
            _keeper.flipX = night ? _side < 0f : phase >= FarmPasturePhase.Throw ? _tankSide < 0f
                : Mathf.Abs(_keeperX - before) > 0.001f ? _keeperX < before : _side < 0f;
            float idleRemaining = phase == FarmPasturePhase.Idle
                ? Math.Max(0f, (1f - p) * FarmPastureCycle.Duration(FarmPasturePhase.Idle)) : 0f;
            DrawGroom(phase, p, idleRemaining, night, dt);

            _flight.enabled = !night && phase == FarmPasturePhase.Flight;
            if (_flight.enabled)
                _flightTransform.position = new Vector3(_center + Mathf.Lerp(-1.55f * _side, _tankSide * 1.7f, p),
                    Mathf.Lerp(_ground + 0.75f, _top - 0.45f, p) + 1.4f * 4f * p * (1f - p), Mathf.Lerp(_z - 0.02f, _effectDepth, p));

            for (int i = 0; i < _residents.Length; i++) DrawAnimal(ref _residents[i], i, night, feeding, dt);
            DrawFish(cycle.FishFeedLeft, dt);
        }

        private void DrawGroom(FarmPasturePhase phase, float progress, float idleRemaining, bool night, float dt)
        {
            if (_groomAnimator == null) return;
            FarmPastureHayStage previous = _hayChore.Stage;
            bool wasCarrying = _hayChore.Carrying;
            bool wasShaken = _hayChore.StackShakeTimer > 0f;
            var hay = _hayChore.Tick(phase, idleRemaining, night, dt, _side, ref _groomX);
            if (hay.ResetAttack || (hay.Active && previous == FarmPastureHayStage.Waiting)
                || (night && previous != FarmPastureHayStage.Waiting))
            {
                _groomAnimator.SetBool(ReadyAttack, false);
                _groomAnimator.ResetTrigger(Attack);
                _groomSwing = GroomSwing.Waiting;
                _groomDelay = 0f;
            }
            if (hay.Active)
            {
                if (previous != _hayChore.Stage && !hay.ResetAttack)
                    _groomAnimator.SetBool(ReadyAttack, hay.ReadyAttack);
                if (hay.TriggerAttack) _groomAnimator.SetTrigger(Attack);
                _groomTransform.position = new Vector3(_center + _groomX, _ground, _z - 0.015f);
                SetGroomPose(hay.Pace, hay.Facing);
            }
            DrawHay(hay, wasCarrying, wasShaken, night);
            if (hay.Active) return;

            if (phase != _groomPhase || night != _groomNight)
            {
                if (_groomSwing is GroomSwing.Ready or GroomSwing.Triggered)
                    _groomAnimator.SetBool(ReadyAttack, false);
                _groomAnimator.ResetTrigger(Attack);
                _groomSwing = GroomSwing.Waiting;
                _groomDelay = 0f;
                _groomPhase = phase;
                _groomNight = night;
            }

            (float offset, float pace) = night ? (2.20f, 1.1f) : phase switch
            {
                FarmPasturePhase.Idle =>
                    (1.15f + (int)(progress * FarmPastureCycle.Duration(phase) / 7.5f) % 3 * 0.45f, 0.9f),
                FarmPasturePhase.Bucket or FarmPasturePhase.Scatter => (0.75f, 1.45f),
                FarmPasturePhase.Scoop => (1.95f, 1.45f),
                FarmPasturePhase.Carry => (1.45f, 1.45f),
                _ => (1.85f, 1.3f)
            };
            float target = offset * _side;
            float next = Mathf.MoveTowards(_groomX, target, pace * dt);
            if (!Mathf.Approximately(next, _groomX))
            {
                _groomX = next;
                _groomTransform.position = new Vector3(_center + next, _ground, _z - 0.015f);
            }

            bool arrived = Mathf.Approximately(next, target);
            SetGroomPose(arrived ? 0f : pace, arrived ? -_side : target < next ? -1f : 1f);
            if (!night && arrived && phase is (FarmPasturePhase.Scatter or FarmPasturePhase.Carry))
                AdvanceGroomSwing(dt);
        }

        private void SetGroomPose(float speed, float facing)
        {
            if (!Mathf.Approximately(speed, _groomSpeed))
            {
                _groomAnimator.SetFloat(Speed, speed);
                _groomSpeed = speed;
            }

            if (!Mathf.Approximately(facing, _groomFacing))
            {
                _groomFacing = facing;
                _groomTransform.localScale = new Vector3(_groomFacing, FarmPastureHayChore.GroomScaleY, 1f);
            }
        }

        private void DrawHay(FarmPastureHayStep hay, bool wasCarrying, bool wasShaken, bool night)
        {
            if (wasShaken != hay.StackShaken) _hayStack.sprite = Hay[hay.StackShaken ? 1 : 0];
            bool carrying = !night && hay.Carrying;
            if (wasCarrying != carrying) _hayCarry.enabled = carrying;
            if (carrying)
            {
                _hayCarryTransform.position = new Vector3(_center + _groomX + _groomFacing * FarmPastureHayChore.CarryHoldOffsetX,
                    _ground + FarmPastureHayChore.CarryHoldHeight, _z - 0.018f);
                _hayCarryTransform.localScale = new Vector3(_groomFacing, 1f, 1f);
            }
            if (_hayPileAlpha != hay.PileAlpha)
            {
                if ((_hayPileAlpha > 0f) != (hay.PileAlpha > 0f)) _hayPile.enabled = hay.PileAlpha > 0f;
                _hayPile.color = new Color(1f, 1f, 1f, hay.PileAlpha);
                _hayPileAlpha = hay.PileAlpha;
            }
        }

        private void AdvanceGroomSwing(float dt)
        {
            if (_groomSwing == GroomSwing.Done) return;
            _groomDelay -= dt;
            if (_groomDelay > 0f) return;

            // The native controller can only consume Attack after entering ReadyAttack.
            switch (_groomSwing)
            {
                case GroomSwing.Waiting:
                    _groomAnimator.SetBool(ReadyAttack, true);
                    _groomDelay = 0.30f;
                    _groomSwing = GroomSwing.Ready;
                    break;
                case GroomSwing.Ready:
                    _groomAnimator.SetTrigger(Attack);
                    _groomDelay = 0.12f;
                    _groomSwing = GroomSwing.Triggered;
                    break;
                case GroomSwing.Triggered:
                    _groomAnimator.SetBool(ReadyAttack, false);
                    _groomSwing = GroomSwing.Done;
                    break;
            }
        }

        private void DrawAnimal(ref Animal animal, int index, bool night, bool gathering, float dt)
        {
            if (animal.Transform == null) return;
            float step = _time + animal.Phase;
            bool wander = !night && step % 10f < 2.4f;
            bool seekingHay = !night && !gathering && _hayChore.HasPile && index % 2 == 0;
            float hayX = _side * FarmPastureHayChore.DepositPileOffset;
            float target = gathering ? _side * 0.35f + (index - 2.5f) * 0.36f
                : seekingHay ? Mathf.Clamp(hayX + (index - 2) * 0.28f, -2.65f, 2.65f)
                : animal.Home + Mathf.Sin(step * 0.9f) * 0.45f;
            float old = animal.X;
            if (gathering || seekingHay || wander)
                animal.X = Mathf.MoveTowards(old, target, (gathering ? 0.85f : 0.38f) * dt);
            animal.X = Mathf.Clamp(animal.X, -2.65f, 2.65f);
            float motion = animal.X - old;
            float speed = Mathf.Abs(motion) > 0.001f ? 0.35f : 0f;
            bool nibbling = seekingHay && Mathf.Approximately(animal.X, target);
            if (speed > 0f) animal.Facing = motion < 0f ? -1 : 1;
            else if (gathering) animal.Facing = animal.X > _side * 0.35f ? -1 : 1;
            else if (nibbling && animal.X != hayX) animal.Facing = animal.X > hayX ? -1 : 1;
            if (animal.Animator == null)
                Frame(animal.Renderer, Sheep[FarmPasturePolicy.SheepFrame(animal.WarmOat, night, speed > 0f, gathering || nibbling, _time, index)]);
            else if (!Mathf.Approximately(speed, animal.LastSpeed))
            {
                animal.Animator.SetFloat(Speed, speed);
                animal.LastSpeed = speed;
            }
            animal.Transform.localScale = new Vector3(animal.Facing, 1f, 1f);
            animal.Transform.position = new Vector3(_center + animal.X, _ground + (index % 2) * 0.12f, _z);
        }

        private void DrawFish(float feedLeft, float dt)
        {
            bool feeding = feedLeft > 0f;
            float sinceSplash = FarmPastureCycle.FeedFishSeconds - feedLeft;
            _splash.enabled = feeding && sinceSplash < 0.65f;
            _ripple.enabled = feeding;
            if (_splash.enabled) Frame(_splash, Pond[24 + Mathf.Min(7, (int)(sinceSplash * 13f))]);
            if (feeding) Frame(_ripple, Pond[sinceSplash < 1.25f
                ? 16 + Mathf.Min(3, (int)(sinceSplash * 3.2f)) : 20 + (int)(_time * 6f) % 4]);
            for (int i = 0; i < _fish.Length; i++)
            {
                float wave = _time * 0.8f + i * 2.1f;
                float target = feeding ? _tankSide * 1.7f + Mathf.Sin(wave * 3f) * 0.46f : Mathf.Sin(wave) * 2.3f;
                float before = _fishX[i];
                _fishX[i] = Mathf.MoveTowards(before, target, (feeding ? 2.6f : 0.9f) * dt);
                bool jump = feeding && sinceSplash > 0.65f && sinceSplash < 3.6f
                    && Mathf.Abs(target - _fishX[i]) < 0.65f && (_time + i * 0.36f) % 1.45f < 0.26f;
                if (!Mathf.Approximately(before, _fishX[i])) _fish[i].flipX = _fishX[i] < before;
                int frame = jump ? 6 + (int)(_time * 12f) % 2 : (int)(_time * 7f + i) % 6;
                Frame(_fish[i], Pond[(i % 2) * 8 + frame]);
                _fish[i].sortingOrder = jump ? _fishOrder + 2 : _fishOrder;
                _fishTransforms[i].position = new Vector3(_center + _fishX[i],
                    jump ? _top - 0.22f : _top - 0.6f - i * 0.18f + Mathf.Sin(wave * 1.4f) * 0.08f,
                    jump ? _effectDepth : _fishDepth);
            }
            for (int i = 0; i < _fry.Length; i++)
            {
                ref var school = ref _fry[i];
                float wave = _time * 0.8f + i * 2.1f;
                float target = feeding ? _tankSide * 1.7f + Mathf.Sin(wave * 1.8f) * 0.6f
                    : Mathf.Sin(_time * 0.45f + i * 2.4f) * 1.95f;
                float before = school.X;
                school.X = Mathf.MoveTowards(before, target, (feeding ? 1.55f : 0.55f) * dt);
                if (!Mathf.Approximately(before, school.X)) school.Renderer.flipX = school.X < before;
                float y = Mathf.Clamp(_top - 0.58f - i * 0.16f + Mathf.Sin(wave * 0.9f) * 0.05f,
                    _top - 1.02f, _top - 0.52f);
                school.Transform.position = new Vector3(_center + school.X, y, _fryDepth);
                Frame(school.Renderer, Pond[32 + ((int)(_time * 8f) + i * 2) % 8]);
            }
        }
    }

    internal static void Clear()
    {
        Sign.Clear();
        Pen.Clear();
        Keeper.Clear();
        Pond.Clear();
        Sheep.Clear();
        Hay.Clear();
#if ANDROID
        if (_groomMaterials != null)
            foreach (Material material in _groomMaterials) if (material != null) Object.Destroy(material);
        _groomMaterials = null;
#endif
        _groundMaterial = null;
        _critters = null;
        _groomTemplate = null;
        _searchedGroom = false;
        _water = null;
        _waterRenderer = null;
        _searchedWater = false;
    }
}

public sealed class FarmPastureAnimReceiver : MonoBehaviour
{
#if IL2CPP
    public FarmPastureAnimReceiver(IntPtr pointer) : base(pointer) { }
#endif
    public void OnAnimAttackReady() { }
    public void PlayAudioWithIndex(int index) { }
}

#if (IL2CPP || MONO) && (BIE || ANDROID)
using System;
using System.Collections.Generic;
#if ANDROID
using Il2CppCoatsink.Common;
#else
using Coatsink.Common;
#endif
using HarmonyLib;
#if IL2CPP
using Il2CppInterop.Common;
using Il2CppInterop.Runtime.Runtime;
#endif
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

[HarmonyPatch]
internal static unsafe class PatchEconomy_PurseCounter
{
    private static readonly List<BagEntry> Bags = new(4);
    private static readonly Vector2 TopLeft = new(0f, 1f);
    private static readonly Texture2D[] DigitTextures = new Texture2D[10];
    private static int _textureGeneration;
    private static GameObject _root;
    private static bool _rootShown;
    private static (World World, Transform Layer, Game Game) _world;
    private static Il2CppObjectBase _gameRun;
    private static CameraMarshaller _cameraMarshaller;
    private static readonly HashSet<string> LoggedFaults = new();

    private sealed class BagEntry
    {
        internal readonly CurrencyBag Bag;
        internal readonly Transform Transform;
        internal Player Player;
        internal Wallet Wallet;
        internal InterfaceCamera InterfaceCamera;
        internal Camera Camera;
        internal RenderTexture TargetTexture;
        internal SpriteRenderer Front, Back, Closed;
        internal bool CoinsDirty = true, LayoutDirty = true, HasLayout;
        internal int LastCoins = -1;
        internal LayoutStamp Stamp;
        internal PurseCounterLayout Layout;
        internal Slot View;

        internal BagEntry(CurrencyBag bag)
        {
            Bag = bag;
            Transform = bag.transform;
        }
    }

    // Scalar tuples use CLR equality and avoid marshaling Unity struct comparisons.
    private readonly record struct LayoutStamp((float, float, float) BagPosition,
        (float, float, float) BagScale, IntPtr Camera, (float, float, float) CameraPosition,
        float OrthographicSize, PurseCounterViewport PixelRect, bool ProjectsIntoTexture,
        PurseCounterSplit Split, int ScreenWidth, int ScreenHeight, int DigitCount);

    private sealed class Slot
    {
        internal readonly GameObject Root;
        internal readonly RectTransform Rect;
        private readonly List<DigitView> _views = new();
        private int _lastAlphaPct = -1, _pixelScale;
        internal int LastCoins = -1, TextureGeneration;
        private bool _shown;

        internal Slot() => Rect = AddRect(_root.transform, "PurseCounterSlot", out Root);

        internal void UpdateDigits(in PurseCounterLayout layout, int coins, int alphaPct)
        {
            bool texturesChanged = TextureGeneration != _textureGeneration;
            bool digitsChanged = coins != LastCoins || texturesChanged;
            bool scaleChanged = _pixelScale != layout.PixelScale, alphaChanged = _lastAlphaPct != alphaPct;
            if (!digitsChanged && !scaleChanged && !alphaChanged) return;

            int count = layout.DigitCount;
            Span<byte> digits = stackalloc byte[10];
            if (digitsChanged)
            {
                PurseCounterPolicy.ExtractDigits(coins, digits);
                while (_views.Count < count) _views.Add(new DigitView(Rect));
                for (int i = count; i < _views.Count; i++) _views[i].SetShown(false);
            }

            int stride = PurseCounterPolicy.DigitStride * layout.PixelScale;
            var size = new Vector2(PurseCounterPolicy.TextureWidth * layout.PixelScale, layout.Height);
            var gold = new Color(0.93f, 0.78f, 0.47f, alphaPct / 100f);
            for (int i = 0; i < count; i++)
            {
                var view = _views[i];
                if (digitsChanged && (texturesChanged || !view.Shown || view.LastDigit != digits[i]))
                {
                    view.Image.texture = DigitTextures[digits[i]];
                    view.LastDigit = digits[i];
                }
                if (scaleChanged || !view.Shown)
                {
                    view.Rect.anchoredPosition = new Vector2(i * stride, 0f);
                    view.Rect.sizeDelta = size;
                }
                if (alphaChanged || !view.Shown) view.Image.color = gold;
                view.SetShown(true);
            }
            LastCoins = coins;
            TextureGeneration = _textureGeneration;
            _pixelScale = layout.PixelScale;
            _lastAlphaPct = alphaPct;
        }

        internal void SetShown(bool shown) => SetActive(Root, shown, ref _shown);
    }

    private sealed class DigitView
    {
        internal readonly RectTransform Rect;
        internal readonly GameObject Root;
        internal readonly RawImage Image;
        internal int LastDigit = -1;
        internal bool Shown;

        internal DigitView(RectTransform parent)
        {
            Rect = AddRect(parent, "Digit", out Root);
            try
            {
                Image = Root.AddComponent<RawImage>();
                Image.raycastTarget = false;
            }
            catch
            {
                Object.Destroy(Root);
                throw;
            }
        }

        internal void SetShown(bool shown) => SetActive(Root, shown, ref Shown);
    }

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.Awake))]
    [HarmonyPostfix]
    private static void BagAwake(CurrencyBag __instance)
    {
        try
        {
#if !ANDROID
            PatchEconomy_BottomlessPurse.Sync();
#endif
            Track(__instance);
        }
        catch (Exception e) { LogOnce(nameof(BagAwake), e); }
    }

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.SetPlayer))]
    [HarmonyPostfix]
    private static void SetPlayer(CurrencyBag __instance)
    {
        try { MarkBag(__instance, coins: true, layout: true); }
        catch (Exception e) { LogOnce(nameof(SetPlayer), e); }
    }

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.RecalcPosition))]
    [HarmonyPostfix, HarmonyPriority(Priority.Last)]
    private static void RecalcPosition(CurrencyBag __instance)
    {
        try { MarkBag(__instance, coins: false, layout: true); }
        catch (Exception e) { LogOnce(nameof(RecalcPosition), e); }
    }

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.StartShow))]
    [HarmonyPostfix]
    private static void StartShow(CurrencyBag __instance)
    {
        try
        {
#if !ANDROID
            PatchEconomy_BottomlessPurse.Sync();
#endif
            MarkBag(__instance, coins: true, layout: true);
        }
        catch (Exception e) { LogOnce(nameof(StartShow), e); }
    }

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.ShowCurrency))]
    [HarmonyPostfix]
    private static void ShowCurrency(CurrencyBag __instance) => MarkBagCoins(__instance, nameof(ShowCurrency));

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.AddCurrency))]
    [HarmonyPostfix]
    private static void AddCurrency(CurrencyBag __instance) => MarkBagCoins(__instance, nameof(AddCurrency));

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.RemoveCurrency))]
    [HarmonyPostfix]
    private static void RemoveCurrency(CurrencyBag __instance) => MarkBagCoins(__instance, nameof(RemoveCurrency));

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.OnDestroy))]
    [HarmonyPostfix]
    private static void BagDestroyed(CurrencyBag __instance)
    {
        try
        {
            var entry = FindBag(__instance);
            if (entry != null)
            {
                Bags.Remove(entry);
                DestroySlot(entry);
            }
            if (Bags.Count == 0) SetRootShown(false);
        }
        catch (Exception e) { LogOnce(nameof(BagDestroyed), e); }
    }

    [HarmonyPatch(typeof(CurrencyBagHandler), nameof(CurrencyBagHandler.SetCurrencyBag))]
    [HarmonyPostfix]
    private static void HandlerSetBag(CurrencyBag __result)
    {
        try { MarkBag(__result, coins: true, layout: true); }
        catch (Exception e) { LogOnce(nameof(HandlerSetBag), e); }
    }

    [HarmonyPatch(typeof(Wallet), nameof(Wallet.SetCurrencyBag))]
    [HarmonyPostfix]
    private static void WalletSetBag(Wallet __instance, CurrencyBag currencyBag)
    {
        try
        {
            MarkWalletCoins(__instance);
            MarkBag(currencyBag, coins: true, layout: false);
        }
        catch (Exception e) { LogOnce(nameof(WalletSetBag), e); }
    }

    [HarmonyPatch(typeof(Wallet), nameof(Wallet.SetCurrency))]
    [HarmonyPostfix]
    private static void SetCurrency(Wallet __instance) => MarkWalletCoins(__instance, nameof(SetCurrency));

    [HarmonyPatch(typeof(Wallet), nameof(Wallet.FastSetCurrency))]
    [HarmonyPostfix]
    private static void FastSetCurrency(Wallet __instance) => MarkWalletCoins(__instance, nameof(FastSetCurrency));

    [HarmonyPatch(typeof(Wallet), nameof(Wallet.Reset))]
    [HarmonyPostfix]
    private static void ResetWallet(Wallet __instance) => MarkWalletCoins(__instance, nameof(ResetWallet));

    [HarmonyPatch(typeof(Wallet), nameof(Wallet.DeserializeFromData))]
    [HarmonyPostfix]
    private static void DeserializeWallet(Wallet __instance) => MarkWalletCoins(__instance, nameof(DeserializeWallet));

    [HarmonyPatch(typeof(Wallet), nameof(Wallet.OnLevelLoadedHandler))]
    [HarmonyPostfix]
    private static void WalletLevelLoaded()
    {
        try
        {
            foreach (var entry in Bags) entry.CoinsDirty = entry.LayoutDirty = true;
        }
        catch (Exception e) { LogOnce(nameof(WalletLevelLoaded), e); }
    }

    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.OnDisable))]
    [HarmonyPrefix]
    private static void KingdomDisabled()
    {
        try { ClearBags(); }
        catch (Exception e) { LogOnce(nameof(KingdomDisabled), e); }
    }

    [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
    [HarmonyPrefix]
    private static void PrepareUnload()
    {
        try { ClearBags(); }
        catch (Exception e) { LogOnce(nameof(PrepareUnload), e); }
    }

    private static BagEntry FindBag(CurrencyBag bag)
    {
        if (ReferenceEquals(bag, null)) return null;
        IntPtr pointer = bag.Pointer;
        foreach (var entry in Bags)
            if (entry.Bag.Pointer == pointer) return entry;
        return null;
    }

    private static BagEntry Track(CurrencyBag bag)
    {
        if (!Il2CppFastRead.IsLive(bag)) return null;
        var entry = FindBag(bag);
        if (entry != null) return entry;
        entry = new BagEntry(bag);
        Bags.Add(entry);
        return entry;
    }

    private static void MarkBag(CurrencyBag bag, bool coins, bool layout)
    {
        var entry = Track(bag);
        if (entry == null) return;
        entry.CoinsDirty |= coins;
        entry.LayoutDirty |= layout;
    }

    private static void MarkBagCoins(CurrencyBag bag, string hook)
    {
        try
        {
            var entry = FindBag(bag);
            if (entry != null) entry.CoinsDirty = true;
        }
        catch (Exception e) { LogOnce(hook, e); }
    }

    private static void MarkWalletCoins(Wallet wallet, string hook)
    {
        try { MarkWalletCoins(wallet); }
        catch (Exception e) { LogOnce(hook, e); }
    }

    private static void MarkWalletCoins(Wallet wallet)
    {
        if (ReferenceEquals(wallet, null)) return;
        IntPtr pointer = wallet.Pointer;
        foreach (var entry in Bags)
            if (entry.Wallet?.Pointer == pointer) entry.CoinsDirty = true;
    }

    internal static void TickLate(bool panelShown = false)
    {
        try
        {
            if (Bags.Count == 0 || ModConfig.Enabled?.Value != true
#if ANDROID
                || panelShown
#else
                || ModPanel.IsShown || panelShown
#endif
#if MONO
                || CurrencyBag.DebugHideCurrencyBag || !WorldPlaying())
#else
                || CurrencyBag._DebugHideCurrencyBag_k__BackingField || !WorldPlaying())
#endif
            {
                SetRootShown(false);
                return;
            }

            int width = Il2CppFastRead.ScreenWidth(), height = Il2CppFastRead.ScreenHeight();
            _cameraMarshaller = SingletonMonoBehaviour<CameraMarshaller>._Inst;
            bool split = Il2CppFastRead.IsLive(_cameraMarshaller)
#if MONO
                && _cameraMarshaller.camerasCurrentlySplit;
#else
                && _cameraMarshaller._camerasCurrentlySplit_k__BackingField;
#endif
            bool anyShown = false;
            foreach (var entry in Bags)
            {
                bool shown = false;
                try { shown = RenderBag(entry, width, height, split); }
                catch (Exception e) { LogOnce(nameof(RenderBag), e); }
                entry.View?.SetShown(shown);
                anyShown |= shown;
            }
            SetRootShown(anyShown);
        }
        catch (Exception e)
        {
            try { SetRootShown(false); }
            catch (Exception hideError) { LogOnce(nameof(SetRootShown), hideError); }
            LogOnce(nameof(TickLate), e);
        }
    }

    private static bool WorldPlaying()
    {
#if ANDROID || MONO
        var managers = Il2CppFastRead.ManagersInst();
        bool managersLive = Il2CppFastRead.IsLive(managers);
        var world = managersLive ? managers.world : null;
        var game = managersLive ? managers.game : null;
        var layer = Il2CppFastRead.IsLive(world) ? world.gameLayer : null;
        _world = (world, layer, game);
        if (ReferenceEquals(layer, null) || !Il2CppFastRead.IsLive(game)
            || !Il2CppFastRead.ComponentActiveInHierarchy(layer) || !(Time.timeScale > 0f)) return false;
#else
        _world = (FrameWorldContext.World, FrameWorldContext.Layer, FrameWorldContext.Game);
        if (ReferenceEquals(_world.World, null) || ReferenceEquals(_world.Layer, null)
            || ReferenceEquals(_world.Game, null) || !Il2CppFastRead.ComponentActiveInHierarchy(_world.Layer)
            || !(FrameWorldContext.TimeScale > 0f)) return false;
#endif

        // LateUpdate is outside FrameWorldContext's Update scope. Invoke the same live
        // getter's native entry, since the generated Game.state wrapper boxes the enum.
        // The getter dispatches through Game.run, which can be absent during transitions.
        _gameRun = _world.Game.run;
        if (ReferenceEquals(_gameRun, null)) return false;
#if MONO
        Game.State state = Il2CppFastRead.GameState(_world.Game);
#else
        var read = GameStateBinding.Read;
        Game.State state = read != null
            ? read(_world.Game.Pointer, GameStateBinding.Method)
            : Il2CppFastRead.GameState(_world.Game);
#endif
        return state == Game.State.Playing || state == Game.State.NetworkClientPlaying;
    }

    private static bool RenderBag(BagEntry entry, int screenWidth, int screenHeight, bool split)
    {
        var bag = entry.Bag;
        if (!Il2CppFastRead.IsLive(bag) || !Il2CppFastRead.BehaviourEnabled(bag)
            || !Il2CppFastRead.ComponentActiveInHierarchy(bag)) return false;
#if MONO
        var fade = bag.CurrentFadeState;
#else
        var fade = bag._CurrentFadeState_k__BackingField;
#endif
        if (fade == CurrencyBag.FadeState.Hidden) return false;

#if MONO
        entry.Player = bag.player;
#else
        entry.Player = bag._player_k__BackingField;
#endif
        bool playerActive = Il2CppFastRead.IsLive(entry.Player) && Il2CppFastRead.ComponentActiveInHierarchy(entry.Player);
        if (!playerActive) return false;
        Wallet wallet =
#if MONO
            entry.Player.wallet;
#else
            entry.Player._wallet_k__BackingField;
#endif
        if (!Il2CppFastRead.IsLive(wallet)) return false;
        if (entry.Wallet?.Pointer != wallet.Pointer)
        {
            entry.Wallet = wallet;
            entry.CoinsDirty = true;
        }

        entry.Front = bag._front;
        entry.Back = bag._back;
        entry.Closed = bag._closed;
        float maxAlpha = MathF.Max(SpriteAlpha(entry.Front), MathF.Max(SpriteAlpha(entry.Back), SpriteAlpha(entry.Closed)));
        // Global and activation gates have already passed, so no sprite or wallet reads occur for hidden bags.
        if (!PurseCounterPolicy.ShouldShowBag(true, false, true, false, true, playerActive, true,
                (int)fade, (int)CurrencyBag.FadeState.Hidden, maxAlpha, out float alpha)) return false;

        entry.InterfaceCamera = bag.CachedInterfaceCam;
        entry.Camera = Il2CppFastRead.IsLive(entry.InterfaceCamera) ? entry.InterfaceCamera.InterfaceCam : null;
        var camera = entry.Camera;
        if (!Il2CppFastRead.IsLive(camera) || !ReadOrthographic(camera)) return false;
        float ortho = ReadOrthographicSize(camera);
        if (!float.IsFinite(ortho) || ortho <= 0f) return false;

        if (entry.CoinsDirty || entry.LastCoins < 0)
        {
            entry.LastCoins = Math.Max(0, wallet.Coins);
            entry.CoinsDirty = false;
        }
        int coins = entry.LastCoins;
        PurseCounterViewport pixelRect = ReadViewport(camera);
        entry.TargetTexture = camera.targetTexture;
        bool projectsIntoTexture = Il2CppFastRead.IsLive(entry.TargetTexture);
        PurseCounterSplit orientation = !split ? PurseCounterSplit.None
            : entry.InterfaceCamera._splitIsHorizontal ? PurseCounterSplit.TopBottom : PurseCounterSplit.LeftRight;
        var stamp = new LayoutStamp(Components(Il2CppFastRead.Position(entry.Transform)),
            Components(Il2CppFastRead.LossyScale(entry.Transform)), camera.m_CachedPtr,
            Components(Il2CppFastRead.ComponentPosition(camera)), ortho, pixelRect, projectsIntoTexture, orientation,
            screenWidth, screenHeight, PurseCounterPolicy.DigitCount(coins));
        if (entry.LayoutDirty || entry.Stamp != stamp)
        {
            entry.HasLayout = TryLayout(entry, stamp, coins, out entry.Layout);
            entry.Stamp = stamp;
            entry.LayoutDirty = entry.HasLayout;
        }
        if (!entry.HasLayout) return false;

        EnsureCanvas();
        EnsureTextures();
        var slot = entry.View;
        if (slot == null || !Il2CppFastRead.IsLive(slot.Root))
            entry.View = slot = new Slot();
        if (entry.LayoutDirty || slot.LastCoins < 0)
        {
            slot.Rect.anchoredPosition = new Vector2(entry.Layout.TopLeftX, -entry.Layout.TopLeftY);
            slot.Rect.sizeDelta = new Vector2(entry.Layout.Width, entry.Layout.Height);
        }
        slot.UpdateDigits(entry.Layout, coins, PurseCounterPolicy.QuantizeAlpha(alpha));
        entry.LayoutDirty = false;
        return true;
    }

    private static (float, float, float) Components(Vector3 vector) => (vector.x, vector.y, vector.z);

    private static float SpriteAlpha(SpriteRenderer sprite) =>
        Il2CppFastRead.IsLive(sprite) && Il2CppFastRead.RendererEnabled(sprite)
        && Il2CppFastRead.ComponentActiveInHierarchy(sprite) ? Il2CppFastRead.SpriteColor(sprite).a : 0f;

    private static bool TryLayout(BagEntry entry, in LayoutStamp stamp, int coins, out PurseCounterLayout layout)
    {
        layout = default;
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
        Camera camera = entry.Camera;
        // Use all authored bag sprites for a stable anchor through the open/closed crossfade.
        if (!Include(entry.Front, camera, ref minX, ref maxX, ref minY, ref maxY)
            || !Include(entry.Back, camera, ref minX, ref maxX, ref minY, ref maxY)
            || !Include(entry.Closed, camera, ref minX, ref maxX, ref minY, ref maxY)) return false;
        int screenWidth = stamp.ScreenWidth, screenHeight = stamp.ScreenHeight;
        var display = stamp.PixelRect;
        if (stamp.ProjectsIntoTexture)
        {
            // The interface render target is composited across the final display.
            // Projection into its pixels can use a different resolution from uGUI.
            if (!(display.Width > 0f) || !(display.Height > 0f)) return false;
            display = new(0f, 0f, screenWidth, screenHeight);
            (minX, minY) = stamp.PixelRect.MapPoint(minX, minY, display);
            (maxX, maxY) = stamp.PixelRect.MapPoint(maxX, maxY, display);
        }
        if (!display.TryClipForBag(stamp.Split, minX + (maxX - minX) * 0.5f,
                minY + (maxY - minY) * 0.5f, screenWidth, screenHeight, out var viewport)) return false;
        var (x, y, width, height) = viewport;
        if (maxX <= MathF.Max(0f, x) || minX >= MathF.Min(screenWidth, x + width)
            || maxY <= MathF.Max(0f, y) || minY >= MathF.Min(screenHeight, y + height)) return false;
        return PurseCounterPolicy.TryComputeLayout(minX, maxX, minY, maxY, x, y, width,
            height, screenWidth, screenHeight, coins, out layout);
    }

    private static bool Include(SpriteRenderer sprite, Camera camera,
        ref float minX, ref float maxX, ref float minY, ref float maxY)
    {
        if (!Il2CppFastRead.IsLive(sprite)) return true;
        Bounds bounds = ReadBounds(sprite);
#if MONO
        Vector3 center = bounds.center, extent = bounds.extents;
#else
        Vector3 center = bounds.m_Center, extent = bounds.m_Extents;
#endif
        if (extent.x <= 0f || extent.y <= 0f) return true;
        for (int i = 0; i < 8; i++)
        {
            var point = new Vector3
            {
                x = center.x + ((i & 1) == 0 ? -extent.x : extent.x),
                y = center.y + ((i & 2) == 0 ? -extent.y : extent.y),
                z = center.z + ((i & 4) == 0 ? -extent.z : extent.z)
            };
            Vector3 pixel = Project(camera, point);
            if (!float.IsFinite(pixel.x) || !float.IsFinite(pixel.y) || !float.IsFinite(pixel.z) || pixel.z <= 0f)
                return false;
            minX = MathF.Min(minX, pixel.x);
            maxX = MathF.Max(maxX, pixel.x);
            minY = MathF.Min(minY, pixel.y);
            maxY = MathF.Max(maxY, pixel.y);
        }
        return true;
    }

    private static void EnsureTextures()
    {
        bool ready = true;
        for (int i = 0; i < DigitTextures.Length; i++)
            if (!Il2CppFastRead.IsLive(DigitTextures[i])) { ready = false; break; }
        if (ready) return;
        DestroyTextures();
        const int width = PurseCounterPolicy.TextureWidth, height = PurseCounterPolicy.TextureHeight;
        var pixels = new Color[width * height];
        try
        {
            for (int digit = 0; digit < DigitTextures.Length; digit++)
            {
                for (int row = 0; row < height; row++)
                    for (int col = 0; col < width; col++)
                        pixels[(height - 1 - row) * width + col] = PurseCounterPolicy.SampleDigitTexture(digit, col, row) switch
                        {
                            PixelKind.Foreground => new Color(1f, 1f, 1f, 1f),
                            PixelKind.Shadow => new Color(0.10f, 0.07f, 0.04f, 0.78f),
                            _ => new Color(0f, 0f, 0f, 0f)
                        };
                var texture = DigitTextures[digit] = new Texture2D(width, height, TextureFormat.RGBA32, false);
                texture.hideFlags = HideFlags.HideAndDontSave;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Point;
                texture.SetPixels(pixels);
                texture.Apply(false, true);
            }
            _textureGeneration++;
        }
        catch
        {
            DestroyTextures();
            throw;
        }
    }

    private static void DestroyTextures()
    {
        for (int i = 0; i < DigitTextures.Length; i++)
        {
            if (Il2CppFastRead.IsLive(DigitTextures[i])) Object.Destroy(DigitTextures[i]);
            DigitTextures[i] = null;
        }
    }

    private static void EnsureCanvas()
    {
        if (Il2CppFastRead.IsLive(_root)) return;
        _root = null;
        _rootShown = false;
        foreach (var entry in Bags)
        {
            entry.View = null;
            entry.LayoutDirty = true;
        }
        var root = new GameObject("OhMyMods.PurseCounter");
        try
        {
            root.SetActive(false);
            root.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(root);
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 101;
#if !ANDROID
            canvas.pixelPerfect = true;
#endif
            _root = root;
        }
        catch
        {
            Object.Destroy(root);
            throw;
        }
    }

    private static RectTransform AddRect(Transform parent, string name, out GameObject child)
    {
        var types = new Il2CppReferenceArray<Il2CppSystem.Type>(1);
        types[0] = Il2CppType.Of<RectTransform>();
        child = new GameObject(name, types);
        try
        {
            child.SetActive(false);
            child.hideFlags = HideFlags.HideAndDontSave;
            var rect = child.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = TopLeft;
            return rect;
        }
        catch
        {
            Object.Destroy(child);
            throw;
        }
    }

    private static void SetRootShown(bool shown)
    {
        if (!Il2CppFastRead.IsLive(_root))
        {
            _root = null;
            _rootShown = false;
            return;
        }
        SetActive(_root, shown, ref _rootShown);
    }

    private static void SetActive(GameObject root, bool shown, ref bool current)
    {
        if (current == shown || !Il2CppFastRead.IsLive(root)) return;
        root.SetActive(shown);
        current = shown;
    }

    private static void DestroySlot(BagEntry entry)
    {
        var slot = entry.View;
        entry.View = null;
        if (slot == null) return;
        slot.SetShown(false);
        if (Il2CppFastRead.IsLive(slot.Root)) Object.Destroy(slot.Root);
    }

    private static void ClearBags()
    {
        SetRootShown(false);
        foreach (var entry in Bags) DestroySlot(entry);
        Bags.Clear();
        _world = default;
        _gameRun = null;
        _cameraMarshaller = null;
    }

    internal static void Destroy()
    {
        try
        {
            ClearBags();
            if (Il2CppFastRead.IsLive(_root)) Object.Destroy(_root);
            _root = null;
            _rootShown = false;
            DestroyTextures();
        }
        catch (Exception e) { LogOnce(nameof(Destroy), e); }
    }

    private static void LogOnce(string location, Exception error)
    {
        if (LoggedFaults.Add(location))
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[PurseCounter] " + location + ": " + error.Message);
    }

#if MONO
    private static bool ReadOrthographic(Camera camera) => camera.orthographic;
    private static float ReadOrthographicSize(Camera camera) => camera.orthographicSize;
    private static PurseCounterViewport ReadViewport(Camera camera)
    {
        Rect pixels = camera.pixelRect;
        return new(pixels.x, pixels.y, pixels.width, pixels.height);
    }
    private static Vector3 Project(Camera camera, Vector3 point) => camera.WorldToScreenPoint(point);
    private static Bounds ReadBounds(Renderer renderer) => renderer.bounds;
#else
    private static class GameStateBinding
    {
        internal static readonly IntPtr Method;
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, Game.State> Read;

        static GameStateBinding()
        {
            try
            {
                var getter = AccessTools.PropertyGetter(typeof(Game), nameof(Game.state));
                if (getter == null || getter.IsStatic || getter.IsVirtual || getter.ReturnType != typeof(Game.State))
                    throw new MissingMethodException(typeof(Game).FullName, "get_state");
                var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(getter);
                if (field?.GetValue(null) is not IntPtr method || method == IntPtr.Zero)
                    throw new MissingMethodException(typeof(Game).FullName, "get_state");
                var info = UnityVersionHandler.Wrap((Il2CppMethodInfo*)method);
                if (info.MethodPointer == IntPtr.Zero || info.ParametersCount != 0 || info.Token == 0)
                    throw new InvalidOperationException("Invalid Game.state native entry.");
                Method = method;
                Read = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, Game.State>)info.MethodPointer;
            }
            catch (Exception e) { LogOnce(nameof(GameStateBinding), e); }
        }
    }

    private static class NativeReads
    {
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> Orthographic =
            (delegate* unmanaged[Cdecl]<IntPtr, byte>)UnityTimeRead.Resolve("UnityEngine.Camera::get_orthographic_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, float> OrthographicSize =
            (delegate* unmanaged[Cdecl]<IntPtr, float>)UnityTimeRead.Resolve("UnityEngine.Camera::get_orthographicSize_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Rect*, void> PixelRect =
            (delegate* unmanaged[Cdecl]<IntPtr, Rect*, void>)UnityTimeRead.Resolve("UnityEngine.Camera::get_pixelRect_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, int, Vector3*, void> WorldToScreen =
            (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, int, Vector3*, void>)UnityTimeRead.Resolve("UnityEngine.Camera::WorldToScreenPoint_Injected");
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, Bounds*, void> Bounds =
            (delegate* unmanaged[Cdecl]<IntPtr, Bounds*, void>)UnityTimeRead.Resolve("UnityEngine.Renderer::get_bounds_Injected");
    }

    private static bool ReadOrthographic(Camera camera) => NativeReads.Orthographic != null
        ? NativeReads.Orthographic(camera.m_CachedPtr) != 0 : camera.orthographic;

    private static float ReadOrthographicSize(Camera camera) => NativeReads.OrthographicSize != null
        ? NativeReads.OrthographicSize(camera.m_CachedPtr) : camera.orthographicSize;

    private static PurseCounterViewport ReadViewport(Camera camera)
    {
        Rect pixels = default;
        if (NativeReads.PixelRect != null) NativeReads.PixelRect(camera.m_CachedPtr, &pixels);
        else pixels = camera.pixelRect;
        return new(pixels.m_XMin, pixels.m_YMin, pixels.m_Width, pixels.m_Height);
    }

    private static Vector3 Project(Camera camera, Vector3 point)
    {
        if (NativeReads.WorldToScreen == null) return camera.WorldToScreenPoint(point);
        Vector3 result = default;
        NativeReads.WorldToScreen(camera.m_CachedPtr, &point, (int)Camera.MonoOrStereoscopicEye.Mono, &result);
        return result;
    }

    private static Bounds ReadBounds(Renderer renderer)
    {
        if (NativeReads.Bounds == null) return renderer.bounds;
        Bounds bounds = default;
        NativeReads.Bounds(renderer.m_CachedPtr, &bounds);
        return bounds;
    }
#endif
}
#endif

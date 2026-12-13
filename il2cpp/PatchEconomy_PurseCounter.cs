#if IL2CPP && !ANDROID && BIE
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Coatsink.Common;
using HarmonyLib;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.Runtime;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

[HarmonyPatch]
internal static unsafe class PatchEconomy_PurseCounter
{
    private static readonly List<BagEntry> Bags = new(4);
    private static readonly Vector2 TopLeft = new(0f, 1f);
    private const string Digits = "0123456789";
    private static GameObject _root;
    private static Font _font;
    private static bool _rootShown, _fontFault;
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
        PurseCounterSplit Split, int ScreenWidth, int ScreenHeight, int DigitBucket);

    private sealed class Slot
    {
        internal readonly GameObject Root;
        internal readonly RectTransform Rect;
        internal readonly Text Text;
        internal readonly Outline Outline;
        internal int LastAlphaPct = -1;
        internal int LastCoins = -1;
        internal int FontSize;
        internal bool Shown;

        internal Slot()
        {
            Rect = AddRect(_root.transform, "PurseCounterSlot");
            Root = Rect.gameObject;
            Root.SetActive(false);
            try
            {
                var label = AddRect(Rect, "Coins");
                label.anchorMin = Vector2.zero;
                label.anchorMax = Vector2.one;
                label.sizeDelta = Vector2.zero;
                Text = label.gameObject.AddComponent<Text>();
                Text.font = _font;
                Text.horizontalOverflow = HorizontalWrapMode.Overflow;
                Text.verticalOverflow = VerticalWrapMode.Overflow;
                Text.supportRichText = false;
                Text.raycastTarget = false;
                Outline = label.gameObject.AddComponent<Outline>();
                Outline.useGraphicAlpha = false;
            }
            catch
            {
                Object.Destroy(Root);
                throw;
            }
        }

        internal void SetShown(bool shown)
        {
            if (Shown == shown) return;
            Root.SetActive(shown);
            Shown = shown;
        }
    }

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.Awake))]
    [HarmonyPostfix]
    private static void BagAwake(CurrencyBag __instance)
    {
        try
        {
            PatchEconomy_BottomlessPurse.Sync();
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
            PatchEconomy_BottomlessPurse.Sync();
            MarkBag(__instance, coins: true, layout: true);
        }
        catch (Exception e) { LogOnce(nameof(StartShow), e); }
    }

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.ShowCurrency))]
    [HarmonyPostfix]
    private static void ShowCurrency(CurrencyBag __instance)
    {
        try { MarkCoins(FindBag(__instance)); }
        catch (Exception e) { LogOnce(nameof(ShowCurrency), e); }
    }

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.AddCurrency))]
    [HarmonyPostfix]
    private static void AddCurrency(CurrencyBag __instance)
    {
        try { MarkCoins(FindBag(__instance)); }
        catch (Exception e) { LogOnce(nameof(AddCurrency), e); }
    }

    [HarmonyPatch(typeof(CurrencyBag), nameof(CurrencyBag.RemoveCurrency))]
    [HarmonyPostfix]
    private static void RemoveCurrency(CurrencyBag __instance)
    {
        try { MarkCoins(FindBag(__instance)); }
        catch (Exception e) { LogOnce(nameof(RemoveCurrency), e); }
    }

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
    private static void SetCurrency(Wallet __instance)
    {
        try { MarkWalletCoins(__instance); }
        catch (Exception e) { LogOnce(nameof(SetCurrency), e); }
    }

    [HarmonyPatch(typeof(Wallet), nameof(Wallet.FastSetCurrency))]
    [HarmonyPostfix]
    private static void FastSetCurrency(Wallet __instance)
    {
        try { MarkWalletCoins(__instance); }
        catch (Exception e) { LogOnce(nameof(FastSetCurrency), e); }
    }

    [HarmonyPatch(typeof(Wallet), nameof(Wallet.Reset))]
    [HarmonyPostfix]
    private static void ResetWallet(Wallet __instance)
    {
        try { MarkWalletCoins(__instance); }
        catch (Exception e) { LogOnce(nameof(ResetWallet), e); }
    }

    [HarmonyPatch(typeof(Wallet), nameof(Wallet.DeserializeFromData))]
    [HarmonyPostfix]
    private static void DeserializeWallet(Wallet __instance)
    {
        try { MarkWalletCoins(__instance); }
        catch (Exception e) { LogOnce(nameof(DeserializeWallet), e); }
    }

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

    private static void MarkCoins(BagEntry entry)
    {
        if (entry != null) entry.CoinsDirty = true;
    }

    private static void MarkWalletCoins(Wallet wallet)
    {
        if (ReferenceEquals(wallet, null)) return;
        IntPtr pointer = wallet.Pointer;
        foreach (var entry in Bags)
            if (entry.Wallet?.Pointer == pointer) entry.CoinsDirty = true;
    }

    internal static void TickLate()
    {
        try
        {
            if (Bags.Count == 0 || ModConfig.Enabled?.Value != true || ModPanel.IsShown
                || CurrencyBag._DebugHideCurrencyBag_k__BackingField || !Il2CppFastRead.IsLive(_font)
                || !WorldPlaying())
            {
                SetRootShown(false);
                return;
            }

            int width = Il2CppFastRead.ScreenWidth(), height = Il2CppFastRead.ScreenHeight();
            _cameraMarshaller = SingletonMonoBehaviour<CameraMarshaller>._Inst;
            bool split = Il2CppFastRead.IsLive(_cameraMarshaller)
                && _cameraMarshaller._camerasCurrentlySplit_k__BackingField;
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
        _world = (FrameWorldContext.World, FrameWorldContext.Layer, FrameWorldContext.Game);
        if (ReferenceEquals(_world.World, null) || ReferenceEquals(_world.Layer, null)
            || ReferenceEquals(_world.Game, null) || !Il2CppFastRead.ComponentActiveInHierarchy(_world.Layer)
            || !(FrameWorldContext.TimeScale > 0f)) return false;

        // LateUpdate is outside FrameWorldContext's Update scope. Invoke the same live
        // getter's native entry, since the generated Game.state wrapper boxes the enum.
        // The getter dispatches through Game.run, which can be absent during transitions.
        _gameRun = _world.Game.run;
        if (ReferenceEquals(_gameRun, null)) return false;
        var read = GameStateBinding.Read;
        Game.State state = read != null
            ? read(_world.Game.Pointer, GameStateBinding.Method)
            : Il2CppFastRead.GameState(_world.Game);
        return state == Game.State.Playing || state == Game.State.NetworkClientPlaying;
    }

    private static bool RenderBag(BagEntry entry, int screenWidth, int screenHeight, bool split)
    {
        var bag = entry.Bag;
        if (!Il2CppFastRead.IsLive(bag) || !Il2CppFastRead.BehaviourEnabled(bag)
            || !Il2CppFastRead.ComponentActiveInHierarchy(bag)) return false;
        var fade = bag._CurrentFadeState_k__BackingField;
        if (fade == CurrencyBag.FadeState.Hidden) return false;

        entry.Player = bag._player_k__BackingField;
        bool playerActive = Il2CppFastRead.IsLive(entry.Player) && Il2CppFastRead.ComponentActiveInHierarchy(entry.Player);
        if (!playerActive) return false;
        Wallet wallet = entry.Player._wallet_k__BackingField;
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
            screenWidth, screenHeight, PurseCounterPolicy.DigitBucket(coins));
        bool layoutDirty = entry.LayoutDirty || entry.Stamp != stamp;
        if (layoutDirty)
        {
            entry.HasLayout = TryLayout(entry, stamp, coins, out entry.Layout);
            entry.Stamp = stamp;
            entry.LayoutDirty = entry.HasLayout;
        }
        if (!entry.HasLayout) return false;

        EnsureCanvas();
        var slot = entry.View ??= new Slot();
        if (layoutDirty || slot.FontSize == 0)
        {
            ApplyLayout(slot, entry.Layout);
            entry.LayoutDirty = false;
        }
        if (coins != slot.LastCoins)
        {
            slot.Text.text = PurseCounterPolicy.FormatCoins(coins);
            slot.LastCoins = coins;
        }

        int alphaPct = PurseCounterPolicy.QuantizeAlpha(alpha);
        if (alphaPct != slot.LastAlphaPct)
        {
            float opacity = alphaPct / 100f;
            slot.Text.color = new Color(1f, 0.89f, 0.56f, opacity);
            slot.Outline.effectColor = new Color(0.06f, 0.04f, 0.02f, 0.88f * opacity);
            slot.LastAlphaPct = alphaPct;
        }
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
        Vector3 center = bounds.m_Center, extent = bounds.m_Extents;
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

    private static void ApplyLayout(Slot slot, in PurseCounterLayout layout)
    {
        slot.Rect.anchoredPosition = new Vector2(layout.TopLeftX, -layout.TopLeftY);
        slot.Rect.sizeDelta = new Vector2(layout.Width, layout.Height);
        if (slot.FontSize != layout.FontSize)
        {
            PrewarmDigits(layout.FontSize);
            slot.Text.fontSize = layout.FontSize;
            slot.FontSize = layout.FontSize;
        }
        slot.Text.alignment = layout.AlignRight ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
        slot.Outline.effectDistance = new Vector2(layout.OutlinePx, -layout.OutlinePx);
    }

    internal static void TryCaptureFont()
    {
        if (_fontFault || ModConfig.Enabled?.Value != true || Bags.Count == 0 || Il2CppFastRead.IsLive(_font)) return;
        try
        {
            Font shared = HudUguiOverlay.SharedFont;
            Font font = Il2CppFastRead.IsLive(shared) ? shared : GUI.skin?.font;
            if (!Il2CppFastRead.IsLive(font) || !font.dynamic) return;
            if (NativeReads.RequestCharacters == null)
                throw new InvalidOperationException("Purse counter font prewarm binding is unavailable.");
            if (!ReferenceEquals(_root, null)) DestroyCanvas();
            _font = font;
        }
        catch (Exception e)
        {
            _fontFault = true;
            LogOnce(nameof(TryCaptureFont), e);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct FontCharacters(IntPtr begin, int length)
    {
        internal readonly IntPtr Begin = begin;
        internal readonly int Length = length;
    }

    private static void PrewarmDigits(int size)
    {
        fixed (char* pinned = Digits)
        {
            var characters = new FontCharacters((IntPtr)pinned, Digits.Length);
            NativeReads.RequestCharacters(_font.m_CachedPtr, &characters, size, FontStyle.Normal);
        }
        GC.KeepAlive(_font);
    }

    private static void EnsureCanvas()
    {
        if (Il2CppFastRead.IsLive(_root)) return;
        _root = null;
        _rootShown = false;
        var root = new GameObject("OhMyMods.PurseCounter");
        try
        {
            root.SetActive(false);
            root.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(root);
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 101;
            canvas.pixelPerfect = true;
            _root = root;
        }
        catch
        {
            Object.Destroy(root);
            throw;
        }
    }

    private static RectTransform AddRect(Transform parent, string name)
    {
        var types = new Il2CppReferenceArray<Il2CppSystem.Type>(1);
        types[0] = Il2CppType.Of<RectTransform>();
        var child = new GameObject(name, types);
        try
        {
            child.hideFlags = HideFlags.HideAndDontSave;
            var rect = child.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = TopLeft;
            rect.anchoredPosition = Vector2.zero;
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
        if (_rootShown == shown) return;
        _root.SetActive(shown);
        _rootShown = shown;
    }

    private static void DestroySlot(BagEntry entry)
    {
        var slot = entry.View;
        entry.View = null;
        if (slot == null) return;
        slot.SetShown(false);
        Object.Destroy(slot.Root);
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

    private static void DestroyCanvas()
    {
        SetRootShown(false);
        if (Il2CppFastRead.IsLive(_root)) Object.Destroy(_root);
        _root = null;
        foreach (var entry in Bags)
        {
            entry.View = null;
            entry.LayoutDirty = true;
        }
    }

    internal static void Destroy()
    {
        try
        {
            DestroyCanvas();
            Bags.Clear();
            _world = default;
            _gameRun = null;
            _cameraMarshaller = null;
            _font = null;
        }
        catch (Exception e) { LogOnce(nameof(Destroy), e); }
    }

    private static void LogOnce(string location, Exception error)
    {
        if (LoggedFaults.Add(location))
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[PurseCounter] " + location + ": " + error.Message);
    }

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
        internal static readonly delegate* unmanaged[Cdecl]<IntPtr, FontCharacters*, int, FontStyle, void> RequestCharacters =
            (delegate* unmanaged[Cdecl]<IntPtr, FontCharacters*, int, FontStyle, void>)
                UnityTimeRead.Resolve("UnityEngine.Font::RequestCharactersInTexture_Injected");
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
}
#endif

#if BIE && !ANDROID
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
#if IL2CPP
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif
using UnityEngine;
using UnityEngine.UI;
using static KingdomEnhancedMod.IslandMapAtlasContract;
using static KingdomEnhancedMod.IslandMapLayoutPolicy;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class PatchUI_IslandMap
{
    private enum OpenedFrom { Closed, GameplayTab, EscapeMenu }
    private enum PressTarget { None, ScrollButton, CloseButton, Map }

    private static readonly Vector2 TopLeft = new(0, 1);
    private static readonly Func<bool> BlockPlayerInput = () => _openedFrom == OpenedFrom.GameplayTab;
    private static readonly Texture2D[] Textures = new Texture2D[3];
    private static readonly Dictionary<(Atlas, int, int), Sprite> Sprites = new();

    private static Menu _liveMenu, _ownedMenu;
    private static CanvasGroup _ownedMenuGroup;
    private static bool _menuWasInteractable, _menuGroupWasInteractable;
    private static CursorSystem _ownedCursor;
    private static bool _cursorWasForced, _ownsPause;
    private static float _originalTimeScale;
    private static OpenedFrom _openedFrom;
    private static int _escapeFrame = -1;

    private static GameObject _canvas;
    private static Image _menuButton;
    private static MapView _view;
    private static PressTarget _pressTarget;
    private static bool _menuButtonShown, _visualFault;

    private static bool Enabled => ModConfig.Enabled?.Value == true && ModConfig.IslandMapEnabled?.Value == true;

    internal static void CloseIfModPanelShown()
    {
        if (!ModPanel.IsShown) return;
        if (_openedFrom != OpenedFrom.Closed) Close();
        if (_menuButtonShown) ShowMenuButton(false);
    }

    internal static void Tick()
    {
        if (_escapeFrame >= 0 && _escapeFrame != Time.frameCount) _escapeFrame = -1;
        if (_openedFrom == OpenedFrom.Closed && ReferenceEquals(_liveMenu, null))
        {
            // The sole input read while playing with the map closed.
            if (_visualFault || ModPanel.IsShown || !Enabled || !KeyDown(KeyCode.Tab)) return;
            TryOpenFromGameplay();
            return;
        }

        if (_visualFault || ModPanel.IsShown || !Enabled)
        {
            Close();
            ShowMenuButton(false);
            return;
        }

        try
        {
            bool topMenu = IsRootMenu();
            if (_openedFrom == OpenedFrom.Closed && !topMenu)
            {
                ShowMenuButton(false);
                return;
            }

            if (_openedFrom != OpenedFrom.Closed)
            {
                if (!WorldStillCurrent() || (_openedFrom == OpenedFrom.EscapeMenu && (!topMenu || _ownedMenu != _liveMenu))
                    || (_openedFrom == OpenedFrom.GameplayTab && (_liveMenu != null || !Playing(Managers.Inst.game))))
                {
                    Close();
                    ShowMenuButton(false);
                    return;
                }
                if (KeyDown(KeyCode.Escape))
                {
                    ConsumeEscape();
                    return;
                }
                if (KeyDown(KeyCode.Tab) || (_openedFrom == OpenedFrom.EscapeMenu && KeyDown(KeyCode.M)))
                {
                    Close(restoreFocus: true);
                    return;
                }
            }
            else if (KeyDown(KeyCode.Tab) || KeyDown(KeyCode.M))
            {
                TryOpen(OpenedFrom.EscapeMenu, Managers.Inst);
                return;
            }

            ShowMenuButton(topMenu);
            var cursor = Input.mousePosition;
            int width = Screen.width, height = Screen.height;
            float x = cursor.x, y = height - cursor.y;
            int scale = IntegerScale(width, height);
            float buttonX = width - 44 * scale, buttonY = 12 * scale, buttonSize = 32 * scale;
            bool overMenuButton = topMenu && Contains(x, y, buttonX, buttonY, buttonSize, buttonSize);
            if (topMenu)
            {
                Place(_menuButton.rectTransform, buttonX, buttonY, buttonSize, buttonSize);
                _menuButton.sprite = GetSprite(Atlas.Parchment, MenuButton(overMenuButton));
            }

            if (_view != null)
            {
                _view.Resize(width, height, scale);
                _view.PaintClose(x, y);
            }
            bool overClose = _view?.OverClose(x, y) == true;
            bool overMap = _view?.OverViewport(x, y) == true;
            if (Input.GetMouseButtonDown(0))
            {
                _pressTarget = overMenuButton ? PressTarget.ScrollButton : overClose ? PressTarget.CloseButton
                    : overMap ? PressTarget.Map : PressTarget.None;
                if (_pressTarget == PressTarget.Map) _view.BeginDrag(x);
            }
            if (Input.GetMouseButtonUp(0))
            {
                var pressed = _pressTarget;
                _pressTarget = PressTarget.None;
                if ((pressed == PressTarget.ScrollButton && overMenuButton) || (pressed == PressTarget.CloseButton && overClose))
                {
                    if (_view != null) Close(restoreFocus: true);
                    else TryOpen(OpenedFrom.EscapeMenu, Managers.Inst);
                    return;
                }
            }
            if (_view != null)
            {
                bool dragging = _pressTarget == PressTarget.Map && Input.GetMouseButton(0);
                var wheel = overMap ? Input.mouseScrollDelta : default;
                _view.Point(x, y, overMap && !overClose && !overMenuButton, dragging, wheel.x != 0 ? wheel.x : wheel.y);
            }
        }
        catch (Exception error) { FailVisuals(error); }
    }

    private static bool KeyDown(KeyCode key) => Il2CppFastRead.GetKeyDown(key);

    private static bool Playing(Game game)
        => game != null && (game.state == Game.State.Playing || game.state == Game.State.NetworkClientPlaying);

    private static bool IsRootMenu()
    {
        var menu = _liveMenu;
        return Il2CppFastRead.IsLive(menu) && menu.gameObject.activeInHierarchy && menu.atTopLevel
            && menu.targetDepth != null && menu.targetDepth.value == 1
            && menu._openPanel == null && menu.MapState == MapTimelineMenu.State.Closed
            && menu.mainButtons != null && menu.mainButtons.activeInHierarchy
            && (menu.statsPanel == null || !menu.statsPanel.gameObject.activeInHierarchy)
            && !ModPanel.IsShown && ProgramDirector.IsMainSceneActive() && Managers.InstExists
            && Managers.Inst.game != null && Managers.Inst.game.state == Game.State.Menu;
    }

    private static void TryOpenFromGameplay()
    {
        try
        {
            if (!ProgramDirector.IsMainSceneActive() || !Managers.InstExists) return;
            var managers = Managers.Inst;
            if (managers == null || !Playing(managers.game)) return;
            var kingdom = managers.kingdom;
            if (kingdom == null) return;
            bool anyLocal = false;
            var p1 = kingdom.playerOne;
            if (p1 != null && p1.isActiveAndEnabled && p1.hasLocalAuthority)
            {
                if (!managers.game.IsPlayerControllable(p1)) return;
                anyLocal = true;
            }
            var p2 = kingdom.playerTwo;
            if (Managers.IsP2Active && p2 != null && p2.isActiveAndEnabled && p2.hasLocalAuthority)
            {
                if (!managers.game.IsPlayerControllable(p2)) return;
                anyLocal = true;
            }
            if (anyLocal) TryOpen(OpenedFrom.GameplayTab, managers);
        }
        catch (Exception error) { FailVisuals(error); }
    }

    private static void TryOpen(OpenedFrom origin, Managers managers)
    {
        var snapshot = IslandMapSnapshot.Capture(managers);
        if (snapshot == null) return;

        EnsureCanvas();
        _view = new MapView(_canvas.transform);
        _view.Build(snapshot);
        _view.Resize(Screen.width, Screen.height, IntegerScale(Screen.width, Screen.height));
        _openedFrom = origin;
        if (origin == OpenedFrom.GameplayTab)
        {
            bool hadSecondary = managers.game._secondaryControllable != null;
            managers.game.ResetInput();
            if (!hadSecondary && managers.game._secondaryControllable != null)
                managers.game.SendSecondaryInputTo(null);
            PatchUI_PanelFocus.ExternalInputBlock = BlockPlayerInput;
            if (CursorSystem.InstExists && CursorSystem.Inst != null)
            {
                var cursor = CursorSystem.Inst;
                _cursorWasForced = cursor.forceVisibleCursor;
                _ownedCursor = cursor;
                cursor.SetForceVisibleCursor(true);
            }
            if (!NetworkBigBoss.IsOnline && NetworkBigBoss.HasWorldAuth && !NetworkBigBoss.IsClientPresent && Time.timeScale > 0f)
            {
                _originalTimeScale = Time.timeScale;
                _ownsPause = true;
                Time.timeScale = 0f;
            }
        }
        else
        {
            _ownedMenu = _liveMenu;
            _ownedMenuGroup = _ownedMenu._canvasGroup;
            _menuWasInteractable = _ownedMenu.interactable;
            _menuGroupWasInteractable = _ownedMenuGroup != null && _ownedMenuGroup.interactable;
            _ownedMenu.interactable = false;
            if (_ownedMenuGroup != null) _ownedMenuGroup.interactable = false;
            ShowMenuButton(true);
        }
        _canvas.SetActive(true);
        if (_menuButton != null) _menuButton.transform.SetAsLastSibling();
    }

    private static bool WorldStillCurrent()
    {
        if (!Managers.InstExists) return false;
        var managers = Managers.Inst;
        var snapshot = _view.Snapshot;
        var world = managers.world;
        if (snapshot.IslandIdentity != IntPtr.Zero && FrameWorldContext.TryGetSave(out var save)
            && save.Stamp.Island != snapshot.IslandIdentity) return false;
        return world != null && world == snapshot.World && world.gameLayer == snapshot.Layer
            && snapshot.Layer != null && snapshot.Layer.gameObject.activeInHierarchy
            && managers.game != null && managers.game.currentLand == snapshot.Land;
    }

    private static void Close(bool restoreFocus = false)
    {
        _openedFrom = OpenedFrom.Closed;
        _pressTarget = PressTarget.None;
        if (PatchUI_PanelFocus.ExternalInputBlock == BlockPlayerInput) PatchUI_PanelFocus.ExternalInputBlock = null;

        if (_ownsPause)
        {
            _ownsPause = false;
            if (Time.timeScale == 0f) Time.timeScale = _originalTimeScale;
        }

        var cursor = _ownedCursor;
        var menu = _ownedMenu;
        var group = _ownedMenuGroup;
        var view = _view;
        _ownedCursor = null;
        _ownedMenu = null;
        _ownedMenuGroup = null;
        _view = null;

        try
        {
            if (cursor != null) cursor.SetForceVisibleCursor(_cursorWasForced);
            if (menu != null)
            {
                bool active = menu.gameObject.activeInHierarchy;
                if (active) menu.interactable = _menuWasInteractable;
                if (group != null && group == menu._canvasGroup) group.interactable = _menuGroupWasInteractable;
                if (active && restoreFocus && _menuWasInteractable && menu.continueButton != null
                    && menu.continueButton.gameObject.activeInHierarchy) menu.continueButton.Select();
            }
        }
        finally
        {
            view?.Dispose();
            if (_canvas != null && !_menuButtonShown) _canvas.SetActive(false);
        }
    }

    internal static void Destroy()
    {
        Close();
        if (_canvas != null) Object.Destroy(_canvas);
        _canvas = null;
        _menuButton = null;
        _liveMenu = null;
        _menuButtonShown = false;
        foreach (var sprite in Sprites.Values) Object.Destroy(sprite);
        Sprites.Clear();
        for (int i = 0; i < Textures.Length; i++)
        {
            if (Textures[i] != null) Object.Destroy(Textures[i]);
            Textures[i] = null;
        }
    }

    private static void FailVisuals(Exception error)
    {
        _visualFault = true;
        Destroy();
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[IslandMap] " + error);
    }

    private static bool ConsumeEscape()
    {
        if (_escapeFrame >= 0 && _escapeFrame == Time.frameCount) return true;
        if (_openedFrom == OpenedFrom.Closed || !KeyDown(KeyCode.Escape)) return false;
        _escapeFrame = Time.frameCount;
        Close(restoreFocus: true);
        return true;
    }

    private static void TrackMenu(Menu menu)
    {
        if (menu == null || !menu.gameObject.activeInHierarchy) return;
        if (_openedFrom == OpenedFrom.GameplayTab) Close();
        _liveMenu = menu;
    }

    private static void MenuHidden(Menu menu)
    {
        if (_liveMenu != menu) return;
        Close();
        ShowMenuButton(false);
        _liveMenu = null;
    }

    [HarmonyPatch(typeof(Menu), "Awake")]
    private static class MenuAwake
    {
        private static void Postfix(Menu __instance) => TrackMenu(__instance);
    }

    [HarmonyPatch(typeof(Menu), "OnEnable")]
    private static class MenuEnabled
    {
        private static void Postfix(Menu __instance) => TrackMenu(__instance);
    }

    [HarmonyPatch]
    private static class MenuClosing
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Menu), "OnDisable");
            yield return AccessTools.DeclaredMethod(typeof(Menu), "Hide");
        }

        [HarmonyPriority(Priority.First)]
        private static void Prefix(Menu __instance) => MenuHidden(__instance);
    }

    [HarmonyPatch(typeof(Game), "CheckForPause")]
    private static class NativePauseInput
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix() => !ConsumeEscape();
    }

    [HarmonyPatch]
    private static class MenuBackInput
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Menu), "HideOne");
            yield return AccessTools.DeclaredMethod(typeof(Menu), "OnCancel");
        }

        [HarmonyPriority(Priority.First)]
        private static bool Prefix() => !ConsumeEscape() && _openedFrom != OpenedFrom.EscapeMenu;
    }

    [HarmonyPatch(typeof(Game), "TryShowMenu")]
    private static class NativePauseOpening
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix()
        {
            if (_openedFrom == OpenedFrom.GameplayTab) Close();
        }

        // A pause request can reopen an already-active menu before its hide animation
        // ends, in which case Unity has no second OnEnable to report.
        private static void Postfix()
        {
            if (ReferenceEquals(_liveMenu, null) && Menu.InstExists) TrackMenu(Menu.Inst);
        }
    }

    [HarmonyPatch]
    private static class LifecycleClose
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Game), "HideMenu");
            yield return AccessTools.DeclaredMethod(typeof(Game), "PreExitCampaign");
            yield return AccessTools.DeclaredMethod(typeof(Game), "OnLevelLoaded");
            yield return AccessTools.DeclaredMethod(typeof(Managers), "PrepareUnload");
            yield return AccessTools.DeclaredMethod(typeof(NetworkBigBoss), "Server_OnClientDisconnected");
            yield return AccessTools.DeclaredMethod(typeof(NetworkBigBoss), "Client_OnDisconnected");
        }

        [HarmonyPriority(Priority.First)]
        private static void Prefix()
        {
            if (_openedFrom != OpenedFrom.Closed) Close();
            if (_menuButtonShown) ShowMenuButton(false);
        }
    }

#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(Crown._TweenTimescaleInternal_d__54), nameof(Crown._TweenTimescaleInternal_d__54.MoveNext))]
#endif
    private static class CrownTimescaleWait
    {
#if MONO
        private static MethodBase TargetMethod()
            => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Crown), "TweenTimescaleInternal");
#endif

        [HarmonyPriority(Priority.First)]
        private static bool Prefix(ref bool __result)
        {
            if (_openedFrom != OpenedFrom.GameplayTab || !_ownsPause) return true;
            __result = true;
            return false;
        }
    }

    private static void EnsureCanvas()
    {
        if (_canvas != null) return;
        _canvas = NewRect(null, "OhMyMods.IslandMap").gameObject;
        _canvas.SetActive(false);
        _canvas.hideFlags = HideFlags.HideAndDontSave;
        Object.DontDestroyOnLoad(_canvas);
        var canvas = _canvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 120;
        canvas.pixelPerfect = true;
        canvas.scaleFactor = 1f;
        canvas.referencePixelsPerUnit = Ppu;
        _canvas.AddComponent<GraphicRaycaster>();
    }

    private static void ShowMenuButton(bool visible)
    {
        if (_menuButtonShown == visible) return;
        if (visible)
        {
            EnsureCanvas();
            if (_menuButton == null)
            {
                int scale = IntegerScale(Screen.width, Screen.height);
                _menuButton = Paint(_canvas.transform, Atlas.Parchment, MenuButton(false),
                    Screen.width - scale * 44, scale * 12, scale * 32, scale * 32);
                _menuButton.raycastTarget = true;
            }
        }
        _menuButtonShown = visible;
        if (_menuButton != null) _menuButton.gameObject.SetActive(visible);
        if (_canvas != null) _canvas.SetActive(visible || _view != null);
    }

    private static RectTransform NewRect(Transform parent, string name)
    {
#if IL2CPP
        var types = new Il2CppReferenceArray<Il2CppSystem.Type>(1);
        types[0] = Il2CppType.Of<RectTransform>();
        var obj = new GameObject(name, types);
#else
        var obj = new GameObject(name, typeof(RectTransform));
#endif
        var rect = obj.GetComponent<RectTransform>();
        if (parent != null) rect.SetParent(parent, false);
        rect.anchorMin = TopLeft;
        rect.anchorMax = TopLeft;
        rect.pivot = TopLeft;
        return rect;
    }

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static Sprite GetSprite(Atlas atlas, Cell cell)
    {
        var key = (atlas, cell.X, cell.Y);
        if (Sprites.TryGetValue(key, out var sprite)) return sprite;
        var texture = Textures[(int)atlas];
        if (texture == null)
        {
            using var stream = typeof(PatchUI_IslandMap).Assembly.GetManifestResourceStream(ResourcePrefix + FileName(atlas))
                ?? throw new InvalidOperationException("Missing atlas " + atlas);
            using var data = new MemoryStream();
            stream.CopyTo(data);
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            Textures[(int)atlas] = texture;
            var (width, height) = Size(atlas);
            if (!ImageConversion.LoadImage(texture, data.ToArray(), false) || texture.width != width || texture.height != height)
                throw new InvalidOperationException("Invalid atlas " + atlas);
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
        }
        sprite = Sprite.Create(texture, new Rect(cell.X, texture.height - cell.Y - cell.Height, cell.Width, cell.Height),
            new Vector2(0.5f, 0.5f), Ppu, 0, SpriteMeshType.FullRect,
            new Vector4(cell.Left, cell.Bottom, cell.Right, cell.Top));
        if (sprite == null) throw new InvalidOperationException("Invalid atlas cell " + atlas);
        Sprites.Add(key, sprite);
        return sprite;
    }

    private static Image Paint(Transform parent, Atlas atlas, Cell cell, float x, float y, float width, float height,
        Image.Type type = Image.Type.Simple)
    {
        var rect = NewRect(parent, "IslandMapImage");
        Place(rect, x, y, width, height);
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = GetSprite(atlas, cell);
        image.type = type;
        image.raycastTarget = false;
        return image;
    }

    private static bool Contains(float x, float y, float left, float top, float width, float height)
        => x >= left && x < left + width && y >= top && y < top + height;

    private sealed class MapView
    {
        private const float AxisY = MapHeight / 2f;
        private const float TooltipWidth = 124;

        private readonly RectTransform _overlay, _map, _viewport, _content;
        private readonly Image _parchment, _close;
        private Image _ring, _scrollTrack, _scrollThumb;
        private RectTransform _tooltip;
        private readonly List<VisualPin> _pins = new();
        private VisualPin _hover;
        private float _width, _visibleAxis, _contentWidth, _left, _top, _scroll, _dragX, _dragOffset, _tooltipHeight;
        private int _scale, _screenWidth, _screenHeight;
        private bool _dragging;
        internal IslandMapSnapshot Snapshot { get; private set; }

        private sealed class VisualPin
        {
            internal readonly IslandMapSnapshot.Landmark Landmark;
            internal readonly Rect Rect;
            internal VisualPin(IslandMapSnapshot.Landmark landmark, Rect rect) { Landmark = landmark; Rect = rect; }
        }

        internal MapView(Transform parent)
        {
            _overlay = NewRect(parent, "IslandMapOverlay");
            _overlay.anchorMin = Vector2.zero;
            _overlay.anchorMax = Vector2.one;
            _overlay.offsetMin = Vector2.zero;
            _overlay.offsetMax = Vector2.zero;

            var shade = Paint(_overlay, Atlas.Parchment, White, 0, 0, 0, 0);
            shade.rectTransform.anchorMin = Vector2.zero;
            shade.rectTransform.anchorMax = Vector2.one;
            shade.rectTransform.offsetMin = Vector2.zero;
            shade.rectTransform.offsetMax = Vector2.zero;
            shade.color = new Color(0.12f, 0.08f, 0.06f, 0.34f);
            shade.raycastTarget = true;

            _map = NewRect(_overlay, "IslandMapScroll");
            _parchment = Paint(_map, Atlas.Parchment, Scroll, 0, 0, MapWidth, MapHeight, Image.Type.Sliced);
            _viewport = NewRect(_map, "IslandMapViewport");
            _viewport.gameObject.AddComponent<RectMask2D>();
            _content = NewRect(_viewport, "IslandMapContent");
            _close = Paint(_map, Atlas.Parchment, CloseButton(false), MapWidth - 48, 18, 20, 20);
        }

        internal void Build(IslandMapSnapshot snapshot)
        {
            Snapshot = snapshot;
            var friendly = Sorted(IslandMapSnapshot.Track.Kingdom);
            var wild = Sorted(IslandMapSnapshot.Track.Wild);
            var crowns = Sorted(IslandMapSnapshot.Track.Crown);
            var friendlyDensity = ForCount(friendly.Length);
            var wildDensity = ForCount(wild.Length);
            _contentWidth = (float)Math.Max(friendlyDensity.ContentWidth, wildDensity.ContentWidth);
            _scroll = (_contentWidth - AxisWidth) / 2;

            float left = (float)Axis(snapshot.SafeLeft);
            float right = (float)Axis(snapshot.SafeRight);
            PaintForest(0, left);
            PaintForest(right, _contentWidth - right);
            Paint(_content, Atlas.Parchment, Road, 0, AxisY - 8, _contentWidth, 16, Image.Type.Tiled);
            if (right > left)
                Paint(_content, Atlas.Parchment, Territory, left, AxisY - 8, right - left, 16, Image.Type.Tiled);
            DrawTrack(friendly, friendlyDensity, upper: true);
            DrawTrack(wild, wildDensity, upper: false);
            for (int i = 0; i < crowns.Length; i++)
            {
                float y = AxisY + (crowns.Length == 1 ? 0 : i == 0 ? -9 : 9);
                DrawPin(crowns[i], (float)Math.Clamp(Axis(crowns[i].X), 8, _contentWidth - 8), y, 16);
            }

            _ring = Paint(_content, Atlas.Icons, Badge((int)IslandMapSnapshot.Badge.Hover), 0, 0, 24, 24);
            _ring.gameObject.SetActive(false);
            _scrollTrack = Paint(_map, Atlas.Tooltip, ProgressTrack, 0, 0, 0, 0);
            _scrollThumb = Paint(_map, Atlas.Tooltip, ProgressFill, 0, 0, 0, 0);
        }

        private IslandMapSnapshot.Landmark[] Sorted(IslandMapSnapshot.Track track)
            => Snapshot.Landmarks.Where(pin => pin.Track == track).OrderBy(pin => pin.X).ThenBy(pin => pin.Icon).ToArray();

        private double Axis(float x) => Project(x, Snapshot.Minimum, Snapshot.Campfire, Snapshot.Maximum, _contentWidth);

        private void PaintForest(float start, float width)
        {
            if (width <= 0) return;
            var region = NewRect(_content, "IslandMapForest");
            Place(region, start, AxisY - 43, width, 36);
            region.gameObject.AddComponent<RectMask2D>();
            var strip = Strip(StripIndexForBiome(Snapshot.Biome));
            float phase = start % strip.Width;
            Paint(region, Atlas.Parchment, strip, -phase, 0, width + phase, strip.Height, Image.Type.Tiled);
        }

        private void DrawTrack(IslandMapSnapshot.Landmark[] landmarks, Density density, bool upper)
        {
            var layout = PlacePins(landmarks, density);
            for (int i = 0; i < layout.Length; i++)
            {
                var pin = layout[i];
                float x = (float)pin.CenterX, anchor = (float)pin.AxisX;
                float distance = 30 + pin.Tier * 32;
                float y = AxisY + (upper ? -distance : distance);
                // Route each elbow in the gap before its badge. The dot marks the true world X.
                float elbow = y + (upper ? 16 : -16);
                float dx = Math.Abs(x - anchor);
                if (dx > 1)
                    Paint(_content, Atlas.Parchment, White, Math.Min(x, anchor), elbow - 1, dx, 2).color
                        = new Color(0.50f, 0.35f, 0.22f, 1f);
                Paint(_content, Atlas.Parchment, Stem, anchor - 4, Math.Min(elbow, AxisY), 8, Math.Abs(elbow - AxisY), Image.Type.Sliced);
                Paint(_content, Atlas.Parchment, Stem, x - 4, Math.Min(y, elbow), 8, Math.Abs(y - elbow), Image.Type.Sliced);
                Paint(_content, Atlas.Parchment, Junction, anchor - 4, AxisY - 4, 8, 8);
            }
            for (int i = 0; i < layout.Length; i++)
            {
                var pin = layout[i];
                float distance = 30 + pin.Tier * 32;
                DrawPin(landmarks[i], (float)pin.CenterX, AxisY + (upper ? -distance : distance), (float)density.PinSpacing);
            }
        }

        private Pin[] PlacePins(IslandMapSnapshot.Landmark[] landmarks, Density density)
        {
            var positions = new double[landmarks.Length];
            for (int i = 0; i < positions.Length; i++) positions[i] = Axis(landmarks[i].X);
            return IslandMapLayoutPolicy.Place(positions, density, _contentWidth);
        }

        private void DrawPin(IslandMapSnapshot.Landmark pin, float x, float y, float size)
        {
            float fraction = size / 24f, half = size / 2f;
            Paint(_content, Atlas.Icons, Badge((int)pin.Badge), x - half, y - half, size, size);
            Paint(_content, Atlas.Icons, Icon(pin.Icon), x - 8 * fraction, y - 8 * fraction, 16 * fraction, 16 * fraction);
            if (pin.Corner >= 0)
                DrawCorner(pin.Corner, x + 4 * fraction, y - half, fraction);
            if ((pin.FarmFeatures & 1) != 0)
                DrawCorner(2, x - half, y - half, fraction);
            if ((pin.FarmFeatures & 2) != 0)
                DrawCorner(3, x - half, y + 4 * fraction, fraction);
            _pins.Add(new VisualPin(pin, new Rect(x - half, y - half, size, size)));
        }

        private void DrawCorner(int corner, float x, float y, float scale)
            => Paint(_content, Atlas.Icons, Corner(corner), x, y, 8 * scale, 8 * scale);

        internal void Resize(int width, int height, int scale)
        {
            if (_screenWidth == width && _screenHeight == height && _scale == scale) return;
            _screenWidth = width;
            _screenHeight = height;
            _scale = scale;
            _width = Math.Min(MapWidth, width / scale);
            _visibleAxis = Math.Max(1, _width - SideInset * 2);
            _left = Mathf.Floor((width - _width * scale) / 2);
            _top = Mathf.Floor((height - MapHeight * scale) / 2f);
            _map.localScale = new Vector3(scale, scale, 1);
            Place(_map, _left, _top, _width, MapHeight);
            Place(_parchment.rectTransform, 0, 0, _width, MapHeight);
            Place(_viewport, SideInset, 0, _visibleAxis, MapHeight);
            Place(_close.rectTransform, _width - 48, 18, 20, 20);
            SetScroll(_scroll);
        }

        internal bool OverClose(float x, float y)
            => Contains((x - _left) / _scale, (y - _top) / _scale, _width - 48, 18, 20, 20);

        internal bool OverViewport(float x, float y)
            => Contains((x - _left) / _scale, (y - _top) / _scale, SideInset, 0, _visibleAxis, MapHeight);

        internal void PaintClose(float x, float y)
            => _close.sprite = GetSprite(Atlas.Parchment, CloseButton(OverClose(x, y)));

        private void SetScroll(float value)
        {
            float maximum = Math.Max(0, _contentWidth - _visibleAxis);
            _scroll = Mathf.Round(Math.Clamp(value, 0, maximum) * _scale) / _scale;
            Place(_content, -_scroll, 0, _contentWidth, MapHeight);
            _scrollTrack.gameObject.SetActive(maximum > 0);
            _scrollThumb.gameObject.SetActive(maximum > 0);
            if (maximum <= 0) return;
            float thumb = Math.Max(12, _visibleAxis * _visibleAxis / _contentWidth);
            Place(_scrollTrack.rectTransform, SideInset, MapHeight - 15, _visibleAxis, 4);
            Place(_scrollThumb.rectTransform, SideInset + (_visibleAxis - thumb) * _scroll / maximum, MapHeight - 14, thumb, 2);
        }

        internal void BeginDrag(float x)
        {
            _dragX = x;
            _dragOffset = _scroll;
            _dragging = false;
        }

        internal void Point(float screenX, float screenY, bool inside, bool held, float wheel)
        {
            if (wheel != 0) SetScroll(_scroll - wheel * 36);
            if (held && _contentWidth > _visibleAxis)
            {
                float delta = (screenX - _dragX) / _scale;
                _dragging |= Math.Abs(delta) >= 3;
                if (_dragging) SetScroll(_dragOffset - delta);
            }
            else _dragging = false;

            VisualPin target = null;
            if (inside && !_dragging)
            {
                var position = new Vector2((screenX - _left) / _scale - SideInset + _scroll, (screenY - _top) / _scale);
                for (int i = _pins.Count - 1; i >= 0; i--)
                    if (_pins[i].Rect.Contains(position))
                    {
                        target = _pins[i];
                        break;
                    }
            }

            if (target != _hover)
            {
                _hover = target;
                if (_tooltip != null)
                {
                    _tooltip.gameObject.SetActive(false);
                    Object.Destroy(_tooltip.gameObject);
                    _tooltip = null;
                }
                _ring.gameObject.SetActive(target != null);
                if (target != null)
                {
                    var rect = target.Rect;
                    Place(_ring.rectTransform, rect.x, rect.y, rect.width, rect.height);
                    BuildTooltip(target.Landmark);
                }
            }
            if (_tooltip == null) return;
            var pin = _hover.Rect;
            double top = pin.y > MapHeight / 2f ? pin.y - _tooltipHeight - 3 : pin.yMax + 3;
            var (x, y) = Tooltip(SideInset + pin.center.x - _scroll - TooltipWidth / 2, top, TooltipWidth, _tooltipHeight,
                0, Math.Max(0, -_top / _scale), _width, Math.Min(MapHeight, (_screenHeight - _top) / _scale));
            Place(_tooltip, (float)x, (float)y, TooltipWidth, _tooltipHeight);
        }

        private void BuildTooltip(IslandMapSnapshot.Landmark pin)
        {
            _tooltipHeight = pin.Progress >= 0 ? 44 : 32;
            _tooltip = Paint(_map, Atlas.Tooltip, Plaque, 0, 0, TooltipWidth, _tooltipHeight, Image.Type.Sliced).rectTransform;
            Paint(_tooltip, Atlas.Icons, Icon(pin.Icon), 7, 8, 16, 16);
            float x = 26;
            if (pin.First is { } first) DrawReading(first, ref x);
            if (pin.Second is { } second)
            {
                Paint(_tooltip, Atlas.Tooltip, Divider, x, 8, 4, 16);
                x += 6;
                DrawReading(second, ref x);
            }
            if ((pin.FarmFeatures & 1) != 0) DrawReading(new IslandMapSnapshot.Reading(IslandMapIcon.MiniOx), ref x);
            if ((pin.FarmFeatures & 2) != 0) DrawReading(new IslandMapSnapshot.Reading(IslandMapIcon.MiniPasture), ref x);
            if (pin.Progress < 0) return;
            Paint(_tooltip, Atlas.Icons, Icon(IslandMapIcon.MiniHammer), 7, 25, 12, 12);
            Paint(_tooltip, Atlas.Tooltip, ProgressTrack, 26, 28, 88, 6);
            float fill = Mathf.Floor(Math.Clamp(pin.Progress, 0, 1) * 86);
            if (fill > 0) Paint(_tooltip, Atlas.Tooltip, ProgressFill, 27, 29, fill, 4);
        }

        private void DrawReading(IslandMapSnapshot.Reading reading, ref float x)
        {
            if (x + 12 > TooltipWidth - 7) return;
            Paint(_tooltip, Atlas.Icons, Icon(reading.Icon), x, 10, 12, 12);
            x += 12;
            if (reading.Style == IslandMapSnapshot.ReadingStyle.Symbol) return;
            if (reading.Total is > 0 and <= 5 && reading.Style != IslandMapSnapshot.ReadingStyle.Number)
            {
                for (int i = 0; i < reading.Total; i++, x += 8)
                {
                    int dot = i < reading.Value ? 0 : reading.Style == IslandMapSnapshot.ReadingStyle.Damage ? 2 : 1;
                    Paint(_tooltip, Atlas.Tooltip, Dot(dot), x, 12, 8, 8);
                }
                return;
            }

            string value = Math.Clamp(reading.Value, 0, 999).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (reading.Total > 0)
                value += "/" + Math.Min(reading.Total, 999).ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (char digit in value)
            {
                if (x + 6 > TooltipWidth - 7) break;
                Paint(_tooltip, Atlas.Tooltip, Digit(Digits.IndexOf(digit)), x, 12, 8, 8);
                x += 6;
            }
        }

        internal void Dispose()
        {
            if (_overlay == null) return;
            _overlay.gameObject.SetActive(false);
            Object.Destroy(_overlay.gameObject);
        }
    }
}
#endif

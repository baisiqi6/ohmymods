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
    private enum PressTarget { None, ScrollButton, CloseButton, ModeButton, Map, Scrollbar }

    private static readonly Vector2 TopLeft = new(0, 1);
    private static readonly Func<bool> BlockPlayerInput = () => _openedFrom == OpenedFrom.GameplayTab;
    private static readonly Texture2D[] Textures = new Texture2D[3];
    private static readonly Dictionary<(Atlas, int, int, int, int), Sprite> Sprites = new();

    private static bool IsBlockedLocalPlayer(Player player)
        => player != null && player.isActiveAndEnabled && player.hasLocalAuthority;

    private static bool HoldingTunneledAction(Game game, Player player)
    {
        if (game == null || !IsBlockedLocalPlayer(player) || !player.TunnelInput) return false;
        bool primary = !NetworkBigBoss.HasWorldAuth || player.playerId == 0 || (player.hasLocalAuthority && NetworkBigBoss.IsOnline);
        var rewired = primary ? game._rewired : game._secondRewired;
        return rewired != null && (rewired.GetButton(1) || rewired.GetButtonUp(1));
    }

    private static void ReleaseTunneledInput(Player player)
    {
        if (!IsBlockedLocalPlayer(player) || !player.TunnelInput) return;
        if (NetworkBigBoss.HasWorldAuth && player._inputChannel != null)
        {
            player._inputChannel.UpdatePayState(false, false, false);
            player._inputChannel.UpdateActionState(0, false, true, false, false);
        }
        else if (!NetworkBigBoss.HasWorldAuth)
        {
            player.SendInputViaTunnel(0, false, true, false, false, false, false, false);
        }
    }

    [HarmonyPatch(typeof(RulerAbility), "Update")]
    private static class RulerAbilityInputGate
    {
        private static bool Prefix(RulerAbility __instance)
            => _openedFrom != OpenedFrom.GameplayTab || __instance == null || !IsBlockedLocalPlayer(__instance.player);
    }

    [HarmonyPatch(typeof(GebelRulerAbility), "Update")]
    private static class GebelAbilityInputGate
    {
        private static bool Prefix(GebelRulerAbility __instance)
        {
            if (_openedFrom != OpenedFrom.GameplayTab || __instance == null || !IsBlockedLocalPlayer(__instance.player)) return true;
            if (__instance.player.actionState == Player.ActionState.Transformed)
                __instance.player.mover?.ForceStop();
            return false;
        }
    }

    [HarmonyPatch(typeof(GlideMovementSteedAbility), "Update")]
    private static class GlideAbilityInputGate
    {
        private static bool Prefix(GlideMovementSteedAbility __instance)
        {
            if (_openedFrom != OpenedFrom.GameplayTab || __instance == null || !IsBlockedLocalPlayer(__instance._rider)) return true;
            __instance._rider.mover?.ForceStop();
            __instance.Deactivate();
            return false;
        }
    }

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
    private static bool _menuButtonShown, _visualFault, _pendingTabOpen;

    private static bool Enabled => ModConfig.Enabled?.Value == true && ModConfig.IslandMapEnabled?.Value == true;

    internal static void CloseIfModPanelShown()
    {
        if (!ModPanel.IsShown) return;
        _pendingTabOpen = false;
        if (_openedFrom != OpenedFrom.Closed) Close();
        if (_menuButtonShown) ShowMenuButton(false);
    }

    internal static void Tick()
    {
        if (_escapeFrame >= 0 && _escapeFrame != Time.frameCount) _escapeFrame = -1;
        if (_openedFrom == OpenedFrom.Closed && ReferenceEquals(_liveMenu, null))
        {
            // The sole input read while playing with the map closed.
            if (_visualFault || ModPanel.IsShown || !Enabled)
            {
                _pendingTabOpen = false;
                return;
            }
            if (_pendingTabOpen)
            {
                if (KeyDown(KeyCode.Escape) || KeyDown(KeyCode.Tab)) { _pendingTabOpen = false; return; }
                TryOpenFromGameplay();
                return;
            }
            if (!KeyDown(KeyCode.Tab)) return;
            TryOpenFromGameplay();
            return;
        }
        _pendingTabOpen = false;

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

            _view?.Resize(width, height, scale);
            bool overClose = _view?.OverClose(x, y) == true;
            bool overMode = _view?.OverMode(x, y) == true;
            bool overTrack = _view?.OverScrollbar(x, y) == true;
            bool overMap = _view?.OverViewport(x, y) == true;
            _view?.PaintControls(overClose, overMode, x, y);
            if (Input.GetMouseButtonDown(0))
            {
                _pressTarget = overMenuButton ? PressTarget.ScrollButton : overClose ? PressTarget.CloseButton
                    : overMode ? PressTarget.ModeButton : overTrack ? PressTarget.Scrollbar
                    : overMap ? PressTarget.Map : PressTarget.None;
                if (_pressTarget is PressTarget.Map or PressTarget.Scrollbar) _view.BeginDrag(x, _pressTarget);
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
                if (pressed == PressTarget.ModeButton && overMode)
                {
                    bool detailed = !_view.Detailed;
                    var snapshot = IslandMapSnapshot.Capture(Managers.Inst, detailed);
                    if (snapshot != null)
                    {
                        _view.Build(snapshot, detailed);
                        if (ModConfig.IslandMapDetailedView != null) ModConfig.IslandMapDetailedView.Value = detailed;
                    }
                    return;
                }
            }
            if (_view != null)
            {
                var drag = Input.GetMouseButton(0) ? _pressTarget : PressTarget.None;
                var wheel = overMap ? Input.mouseScrollDelta : default;
                _view.Point(x, y, overMap && !overClose && !overMode && !overTrack && !overMenuButton,
                    drag, wheel.x != 0 ? wheel.x : wheel.y);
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
            if (!ProgramDirector.IsMainSceneActive() || !Managers.InstExists) { _pendingTabOpen = false; return; }
            var managers = Managers.Inst;
            if (managers == null || !Playing(managers.game)) { _pendingTabOpen = false; return; }
            var kingdom = managers.kingdom;
            if (kingdom == null) { _pendingTabOpen = false; return; }
            bool anyLocal = false;
            var p1 = kingdom.playerOne;
            if (p1 != null && p1.isActiveAndEnabled && p1.hasLocalAuthority)
            {
                if (!managers.game.IsPlayerControllable(p1)) { _pendingTabOpen = false; return; }
                anyLocal = true;
            }
            var p2 = kingdom.playerTwo;
            if (Managers.IsP2Active && p2 != null && p2.isActiveAndEnabled && p2.hasLocalAuthority)
            {
                if (!managers.game.IsPlayerControllable(p2)) { _pendingTabOpen = false; return; }
                anyLocal = true;
            }
            if (!anyLocal) { _pendingTabOpen = false; return; }
            if (HoldingTunneledAction(managers.game, p1) || (Managers.IsP2Active && HoldingTunneledAction(managers.game, p2)))
            {
                _pendingTabOpen = true;
                return;
            }
            _pendingTabOpen = false;
            TryOpen(OpenedFrom.GameplayTab, managers);
        }
        catch (Exception error) { _pendingTabOpen = false; FailVisuals(error); }
    }

    private static void TryOpen(OpenedFrom origin, Managers managers)
    {
#if BIE6 && !ANDROID
        if (UndergroundLandRuntime.IsCurrentLandUnderground()) return;
#endif
        bool detailed = ModConfig.IslandMapDetailedView?.Value ?? true;
        var snapshot = IslandMapSnapshot.Capture(managers, detailed);
        if (snapshot == null) return;

        EnsureCanvas();
        _view = new MapView(_canvas.transform);
        _view.Resize(Screen.width, Screen.height, IntegerScale(Screen.width, Screen.height));
        _view.Build(snapshot, detailed);
        _openedFrom = origin;
        if (origin == OpenedFrom.GameplayTab)
        {
            var kingdom = managers.kingdom;
            ReleaseTunneledInput(kingdom?.playerOne);
            if (Managers.IsP2Active) ReleaseTunneledInput(kingdom?.playerTwo);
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
        var key = (atlas, cell.X, cell.Y, cell.Width, cell.Height);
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
            if (!ImageConversion.LoadImage(texture, data.ToArray(), true) || texture.width != width || texture.height != height)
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
        private const float TooltipWidth = 124;

        private readonly RectTransform _overlay, _map, _viewport;
        private readonly Image _parchment, _close, _modeToggle, _scrollTrack, _scrollThumb;
        private RectTransform _content, _leaderLayer;
        private Image _bracket;
        private RectTransform _tooltip;
        private readonly List<VisualPin> _pins = new();
        private readonly List<RectTransform> _upperLevelPins = new();
        private VisualPin _hover;
        private float _width, _visibleAxis, _contentWidth, _left, _top, _scroll, _dragX, _dragOffset, _tooltipHeight, _thumbLeft, _thumbWidth;
        private int _scale, _screenWidth, _screenHeight;
        private bool _dragging;
        internal IslandMapSnapshot Snapshot { get; private set; }
        internal bool Detailed { get; private set; }

        private sealed class VisualPin
        {
            internal readonly IslandMapSnapshot.Landmark Landmark;
            internal readonly Rect Rect;
            internal readonly Image[] Leader;
            internal readonly Color LeaderColor;
            internal readonly float AnchorX;
            internal readonly RectTransform ScaledRoot;

            internal VisualPin(IslandMapSnapshot.Landmark landmark, Rect rect, Image[] leader,
                Color leaderColor = default, float anchorX = float.NaN, RectTransform scaledRoot = null)
            {
                Landmark = landmark;
                Rect = rect;
                Leader = leader;
                LeaderColor = leaderColor;
                AnchorX = float.IsNaN(anchorX) ? rect.center.x : anchorX;
                ScaledRoot = scaledRoot;
            }

            internal Rect CurrentRect
            {
                get
                {
                    float scale = ScaledRoot == null ? 1f : ScaledRoot.localScale.x;
                    if (Math.Abs(scale - 1f) < 1e-4f) return Rect;
                    float size = Rect.width * scale;
                    return new Rect(Rect.center.x - size * 0.5f, Rect.yMax - size, size, size);
                }
            }

            internal void SetLeaderHighlight(bool highlighted)
            {
                for (int i = 0; i < Leader.Length; i++)
                {
                    var color = highlighted ? new Color(0.84f, 0.56f, 0.14f, 1f) : LeaderColor;
                    if (!highlighted && i == Leader.Length - 1) color.a = 0.72f;
                    Leader[i].color = color;
                    if (highlighted) Leader[i].transform.SetAsLastSibling();
                }
            }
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
            _scrollTrack = Paint(_map, Atlas.Parchment, ScrollTrack, 0, 0, 0, 0, Image.Type.Sliced);
            _scrollThumb = Paint(_map, Atlas.Parchment, ScrollThumb(false), 0, 0, 0, 0, Image.Type.Sliced);
            _close = Paint(_map, Atlas.Parchment, CloseButton(false), MapWidth - CloseInset, ControlY, ControlSize, ControlSize);
            _modeToggle = Paint(_map, Atlas.Parchment, ModeButtonOverview(false), MapWidth - ModeInset, ControlY, ControlSize, ControlSize);
        }

        internal void Build(IslandMapSnapshot snapshot, bool detailed)
        {
            ClearTooltip();
            if (_content != null)
            {
                _content.gameObject.SetActive(false);
                Object.Destroy(_content.gameObject);
            }
            _content = NewRect(_viewport, "IslandMapContent");
            _pins.Clear();
            _upperLevelPins.Clear();
            _dragging = false;
            Snapshot = snapshot;
            Detailed = detailed;
            var friendly = Sorted(IslandMapSnapshot.Track.Kingdom);
            var wild = Sorted(IslandMapSnapshot.Track.Wild);
            var friendlyDensity = ForCount(friendly.Length);
            var wildDensity = ForCount(wild.Length);
            if (Detailed)
            {
                _contentWidth = (float)(DetailedWidth((double)snapshot.Maximum - snapshot.Minimum) * _visibleAxis / AxisWidth);
                friendlyDensity = ForDetailedCount(friendly.Length, _contentWidth);
                wildDensity = ForDetailedCount(wild.Length, _contentWidth);
                DrawTerrain();
            }
            else
            {
                _contentWidth = (float)Math.Max(friendlyDensity.ContentWidth, wildDensity.ContentWidth);
                float left = (float)Axis(snapshot.SafeLeft);
                float right = (float)Axis(snapshot.SafeRight);
                PaintForest(0, left);
                PaintForest(right, _contentWidth - right);
                Paint(_content, Atlas.Parchment, Road, 0, AxisY - 8, _contentWidth, 16, Image.Type.Tiled);
                if (right > left)
                    Paint(_content, Atlas.Parchment, Territory, left, AxisY - 8, right - left, 16, Image.Type.Tiled);
            }
            _leaderLayer = NewRect(_content, "IslandMapLeaders");
            DrawTrack(friendly, friendlyDensity, upper: true);
            DrawTrack(wild, wildDensity, upper: false);
            DrawCrowns(Sorted(IslandMapSnapshot.Track.Crown));
            _bracket = Paint(_content, Atlas.Icons, HoverBracket, 0, 0, 24, 24);
            _bracket.gameObject.SetActive(false);
            _modeToggle.sprite = GetSprite(Atlas.Parchment, Detailed ? ModeButtonOverview(false) : ModeButtonDetail(false));
            SetScroll((float)CenterScrollX(Detailed ? Axis(snapshot.LocalPlayerX) : _contentWidth / 2, _visibleAxis, _contentWidth));
        }

        private IslandMapSnapshot.Landmark[] Sorted(IslandMapSnapshot.Track track)
            => Snapshot.Landmarks.Where(pin => pin.Track == track && (Detailed || !pin.DetailedOnly))
                .OrderBy(pin => pin.X).ThenBy(pin => pin.Icon).ToArray();

        private double Axis(float x) => Project(x, Snapshot.Minimum, Snapshot.Campfire, Snapshot.Maximum, _contentWidth);

        private void DrawTerrain()
        {
            Paint(_content, Atlas.Parchment, ClearedGround, 0, AxisY - 12, _contentWidth, 16, Image.Type.Tiled);
            float safeLeft = (float)Axis(Snapshot.SafeLeft);
            float safeRight = (float)Axis(Snapshot.SafeRight);
            if (safeRight > safeLeft)
                Paint(_content, Atlas.Parchment, Territory, safeLeft, AxisY - 6, safeRight - safeLeft, 12, Image.Type.Tiled).color
                    = new Color(1f, 1f, 1f, 0.55f);
            foreach (var (start, end) in BuildForestSegments(Snapshot.Minimum, Snapshot.Campfire, Snapshot.Maximum,
                _contentWidth, Snapshot.Forests))
            {
                float left = (float)start, right = (float)end, width = right - left;
                if (width <= 24)
                {
                    PaintForest(left, width);
                    continue;
                }
                float edge = Math.Min(SparseEdgeTree.Width, (width - 12) / 2);
                PaintForest(left + edge, width - edge * 2);
                PaintMaskedStrip(SparseEdgeTree, left, AxisY - SparseEdgeTree.Height, edge, 0);
                PaintMaskedStrip(SparseEdgeTree, right - edge, AxisY - SparseEdgeTree.Height, edge, 0);
            }
        }

        private void PaintForest(float start, float width)
            => PaintMaskedStrip(ForestCanopy(StripIndexForBiome(Snapshot.Biome)), start, AxisY - (Detailed ? 36 : 43), width);

        private void PaintMaskedStrip(Cell cell, float start, float top, float width, float? phaseOverride = null)
        {
            if (width <= 0) return;
            var region = NewRect(_content, "IslandMapForest");
            Place(region, start, top, width, cell.Height);
            region.gameObject.AddComponent<RectMask2D>();
            float phase = phaseOverride ?? start % cell.Width;
            Paint(region, Atlas.Parchment, cell, -phase, 0, width + phase, cell.Height, Image.Type.Tiled);
        }

        private void DrawCrowns(IslandMapSnapshot.Landmark[] crowns)
        {
            var markers = crowns.Where(pin => pin.IsPlayerMarker).OrderBy(pin => pin.PlayerIndex).ToArray();
            var dropped = crowns.Where(pin => !pin.IsPlayerMarker).ToArray();
            DrawPair(dropped, DroppedCrownSize, (pin, x) => DrawPin(pin, x, DroppedCrownCenterY, DroppedCrownSize,
                upper: false, tier: 0, leader: Array.Empty<Image>()));
            DrawPair(markers, PlayerMarkerWidth, (pin, x) =>
            {
                Paint(_content, Atlas.Parchment, pin.PlayerIndex == 0 ? PlayerMarkerP1 : PlayerMarkerP2,
                    x - PlayerMarkerWidth / 2f, PlayerMarkerTop, PlayerMarkerWidth, PlayerMarkerHeight);
                _pins.Add(new VisualPin(pin, new Rect(x - PlayerMarkerWidth / 2f, PlayerMarkerTop,
                    PlayerMarkerWidth, PlayerMarkerHeight), Array.Empty<Image>()));
            });

            void DrawPair(IslandMapSnapshot.Landmark[] pair, float size, Action<IslandMapSnapshot.Landmark, float> draw)
            {
                if (pair.Length == 0) return;
                float first = (float)Axis(pair[0].X);
                float half = size / 2;
                if (pair.Length == 1)
                {
                    draw(pair[0], Math.Clamp(first, half, _contentWidth - half));
                    return;
                }
                float second = (float)Axis(pair[1].X);
                float left = Math.Clamp(Math.Min(first, second), half, _contentWidth - half - size);
                float right = Math.Clamp(Math.Max(first, second), left + size, _contentWidth - half);
                if (Math.Abs(first - second) < size)
                {
                    left = Math.Clamp((first + second) / 2 - half, half, _contentWidth - half - size);
                    right = left + size;
                }
                draw(pair[0], first <= second ? left : right);
                draw(pair[1], first <= second ? right : left);
            }
        }

        private void DrawTrack(IslandMapSnapshot.Landmark[] landmarks, Density density, bool upper)
        {
            var layout = PlacePins(landmarks, density);
            float pinSize = PinIconSize * (float)density.PinDisplayScale;
            var routes = RouteLeaders(layout, pinSize, upper);
            for (int i = 0; i < routes.Length; i++)
            {
                var route = routes[i];
                var color = new Color(0.46f, 0.34f, 0.22f, route.Tier == 0 ? 0.52f : 0.36f);
                var (stemX, dotLeft) = ClampLeaderAnchor(route.AnchorX, _contentWidth);
                float x = (float)route.PinX, anchor = (float)stemX;
                float edge = (float)route.InnerEdgeY, elbow = (float)route.ElbowY;
                var leader = new Image[route.HasOffset ? 4 : 2];
                float stemStart = upper ? (route.HasOffset ? elbow + 1 : edge) : AxisY + 2;
                float stemEnd = upper ? AxisY - 1 : (route.HasOffset ? elbow : edge);
                leader[0] = Vertical(anchor, stemStart, stemEnd);
                if (route.HasOffset)
                {
                    leader[1] = Paint(_leaderLayer, Atlas.Parchment, White, Math.Min(x, anchor), elbow,
                        Math.Abs(x - anchor) + 1, 1);
                    leader[2] = Vertical(x, upper ? edge : elbow + 1, upper ? elbow : edge);
                }
                leader[leader.Length - 1] = Paint(_leaderLayer, Atlas.Parchment, White, (float)dotLeft, AxisY - 1, 3, 3);
                DrawPin(landmarks[i], x, (float)route.PinY, pinSize, upper, route.Tier, leader, color, (float)route.AnchorX);
            }

            Image Vertical(float x, float top, float bottom)
                => Paint(_leaderLayer, Atlas.Parchment, White, x, top, 1, Math.Max(0, bottom - top));
        }

        private Pin[] PlacePins(IslandMapSnapshot.Landmark[] landmarks, Density density)
        {
            var positions = new double[landmarks.Length];
            for (int i = 0; i < positions.Length; i++) positions[i] = Axis(landmarks[i].X);
            return IslandMapLayoutPolicy.Place(positions, density, _contentWidth);
        }

        private void DrawPin(IslandMapSnapshot.Landmark pin, float x, float y, float size, bool upper, int tier,
            Image[] leader, Color leaderColor = default, float anchorX = float.NaN)
        {
            float fraction = size / PinIconSize, half = size / 2f;
            var parent = _content;
            if (upper && tier == 1 && pin.Level > 0 && RomanTop(y, size, true) < ControlY + ControlSize)
            {
                parent = NewRect(_content, "IslandMapLevelPin");
                // Keep the inner edge attached to its leader when scaled beneath the controls.
                Place(parent, x, y + half, size, size);
                _upperLevelPins.Add(parent);
            }
            float px = parent == _content ? x : 0;
            float py = parent == _content ? y : -half;
            PaintPin(parent, pin, px - half, py - half, size);
            if (pin.Level > 0)
                Paint(parent, Atlas.Icons, Roman(pin.Level), px - 8 * fraction, (float)RomanTop(py, size, upper),
                    16 * fraction, 12 * fraction);
            if (pin.Corner >= 0)
                DrawCorner(parent, pin.Corner, px + half - 8 * fraction, py - half, fraction);
            if ((pin.FarmFeatures & 1) != 0)
                DrawCorner(parent, 2, px - half, py - half, fraction);
            if ((pin.FarmFeatures & 2) != 0)
                DrawCorner(parent, 3, px - half, py + half - 8 * fraction, fraction);
            var visual = new VisualPin(pin, new Rect(x - half, y - half, size, size), leader, leaderColor,
                anchorX, parent == _content ? null : parent);
            visual.SetLeaderHighlight(false);
            _pins.Add(visual);
        }

        private static void PaintPin(Transform parent, IslandMapSnapshot.Landmark pin, float x, float y, float size)
        {
            var image = Paint(parent, Atlas.Icons, Icon(pin.Icon), x, y, size, size);
            if (pin.NativeSprite != null)
            {
                image.sprite = pin.NativeSprite;
                image.preserveAspect = true;
            }
        }

        private static void DrawCorner(Transform parent, int corner, float x, float y, float scale)
            => Paint(parent, Atlas.Icons, Corner(corner), x, y, 8 * scale, 8 * scale);

        internal void Resize(int width, int height, int scale)
        {
            if (_screenWidth == width && _screenHeight == height && _scale == scale) return;
            _screenWidth = width;
            _screenHeight = height;
            _scale = scale;
            _width = Math.Min(MapWidth, width / scale);
            float previousAxis = _visibleAxis;
            _visibleAxis = Math.Max(48, _width - SideInset * 2);
            _left = Mathf.Floor((width - _width * scale) / 2);
            _top = Mathf.Floor((height - MapHeight * scale) / 2f);
            _map.localScale = new Vector3(scale, scale, 1);
            Place(_map, _left, _top, _width, MapHeight);
            Place(_parchment.rectTransform, 0, 0, _width, MapHeight);
            Place(_viewport, SideInset, 0, _visibleAxis, MapHeight);
            Place(_close.rectTransform, _width - CloseInset, ControlY, ControlSize, ControlSize);
            Place(_modeToggle.rectTransform, _width - ModeInset, ControlY, ControlSize, ControlSize);
            if (Snapshot == null) return;
            if (Detailed && previousAxis != _visibleAxis) Build(Snapshot, Detailed);
            else SetScroll(_scroll);
        }

        private float MapX(float x) => (x - _left) / _scale;
        private float MapY(float y) => (y - _top) / _scale;

        internal bool OverClose(float x, float y)
            => Contains(MapX(x), MapY(y), _width - CloseInset, ControlY, ControlSize, ControlSize);

        internal bool OverMode(float x, float y)
            => Contains(MapX(x), MapY(y), _width - ModeInset, ControlY, ControlSize, ControlSize);

        internal bool OverViewport(float x, float y)
            => Contains(MapX(x), MapY(y), SideInset, 0, _visibleAxis, MapHeight);

        internal bool OverScrollbar(float x, float y)
            => _contentWidth > _visibleAxis && Contains(MapX(x), MapY(y), SideInset, ScrollbarY, _visibleAxis, ScrollbarHeight);

        internal void PaintControls(bool overClose, bool overMode, float x, float y)
        {
            _close.sprite = GetSprite(Atlas.Parchment, CloseButton(overClose));
            _modeToggle.sprite = GetSprite(Atlas.Parchment, Detailed ? ModeButtonOverview(overMode) : ModeButtonDetail(overMode));
            bool thumbHover = Contains(MapX(x), MapY(y), SideInset + _thumbLeft, ScrollbarY, _thumbWidth, ScrollbarHeight)
                || _pressTarget == PressTarget.Scrollbar;
            if (_contentWidth > _visibleAxis)
                _scrollThumb.sprite = GetSprite(Atlas.Parchment, ScrollThumb(thumbHover));
        }

        private void SetScroll(float value)
        {
            float maximum = Math.Max(0, _contentWidth - _visibleAxis);
            _scroll = Math.Min(maximum, Mathf.Round(Math.Clamp(value, 0, maximum) * _scale) / _scale);
            Place(_content, -_scroll, 0, _contentWidth, MapHeight);
            _scrollTrack.gameObject.SetActive(maximum > 0);
            _scrollThumb.gameObject.SetActive(maximum > 0);
            foreach (var pin in _upperLevelPins)
            {
                float x = SideInset + pin.anchoredPosition.x - _scroll;
                float half = pin.sizeDelta.x * 0.5f;
                bool underControls = x + half > _width - ModeInset && x - half < _width - CloseInset + ControlSize;
                // Clear the controls while keeping the pin's inner edge fixed.
                float scale = underControls
                    ? Math.Min(1f, (PinCenterY(1, true) + half - ControlY - ControlSize)
                        / (float)(half - RomanTop(0, pin.sizeDelta.x, true)))
                    : 1;
                pin.localScale = new Vector3(scale, scale, 1);
            }
            if (maximum <= 0) return;
            _thumbWidth = (float)ScrollThumbWidth(_visibleAxis, _contentWidth);
            _thumbLeft = (_visibleAxis - _thumbWidth) * _scroll / maximum;
            Place(_scrollTrack.rectTransform, SideInset, ScrollbarY, _visibleAxis, ScrollbarHeight);
            Place(_scrollThumb.rectTransform, SideInset + _thumbLeft, ScrollbarY, _thumbWidth, ScrollbarHeight);
        }

        internal void BeginDrag(float x, PressTarget target)
        {
            _dragX = x;
            _dragOffset = _scroll;
            _dragging = target == PressTarget.Scrollbar;
            if (!_dragging) return;
            float relative = MapX(x) - SideInset;
            _dragOffset = relative - _thumbLeft;
            if (_dragOffset >= 0 && _dragOffset <= _thumbWidth) return;
            _dragOffset = _thumbWidth / 2;
            SetScroll((float)ScrollFromThumb(relative - _dragOffset, _visibleAxis, _contentWidth));
        }

        internal void Point(float screenX, float screenY, bool inside, PressTarget drag, float wheel)
        {
            if (wheel != 0 && drag != PressTarget.Scrollbar) SetScroll(_scroll - wheel * 36);
            if (drag == PressTarget.Scrollbar)
            {
                float value = (float)ScrollFromThumb(MapX(screenX) - SideInset - _dragOffset, _visibleAxis, _contentWidth);
                if (Math.Abs(value - _scroll) >= 0.5f / _scale) SetScroll(value);
            }
            else if (drag == PressTarget.Map && _contentWidth > _visibleAxis)
            {
                float delta = (screenX - _dragX) / _scale;
                _dragging |= Math.Abs(delta) >= 3;
                if (_dragging)
                {
                    float value = Math.Clamp(_dragOffset - delta, 0, _contentWidth - _visibleAxis);
                    if (Math.Abs(value - _scroll) >= 0.5f / _scale) SetScroll(value);
                }
            }
            else _dragging = false;

            VisualPin target = null;
            if (inside && !_dragging)
            {
                var position = new Vector2(MapX(screenX) - SideInset + _scroll, MapY(screenY));
                for (int i = _pins.Count - 1; i >= 0; i--)
                {
                    if (!_pins[i].CurrentRect.Contains(position)) continue;
                    target = _pins[i];
                    if (!target.Landmark.IsPlayerMarker) break;
                }
            }

            if (target != _hover)
            {
                ClearTooltip();
                _hover = target;
                _bracket.gameObject.SetActive(target != null);
                if (target != null)
                {
                    target.SetLeaderHighlight(true);
                    if (!target.Landmark.IsPlayerMarker) BuildTooltip(target.Landmark);
                }
            }
            if (_hover == null) return;
            var hoverRect = _hover.CurrentRect;
            Place(_bracket.rectTransform, hoverRect.x, hoverRect.y, hoverRect.width, hoverRect.height);
            if (_tooltip == null) return;
            double pinLeft = SideInset + hoverRect.x - _scroll;
            double pinRight = SideInset + hoverRect.xMax - _scroll;
            var (x, y) = TooltipBesidePin(pinLeft, pinRight, hoverRect.center.y,
                SideInset + _hover.AnchorX - _scroll, TooltipWidth, _tooltipHeight,
                0, Math.Max(0, -_top / _scale), _width, Math.Min(MapHeight, (_screenHeight - _top) / _scale));
            Place(_tooltip, (float)x, (float)y, TooltipWidth, _tooltipHeight);
        }

        private void ClearTooltip()
        {
            _hover?.SetLeaderHighlight(false);
            _hover = null;
            if (_tooltip == null) return;
            _tooltip.gameObject.SetActive(false);
            Object.Destroy(_tooltip.gameObject);
            _tooltip = null;
        }

        private void BuildTooltip(IslandMapSnapshot.Landmark pin)
        {
            _tooltipHeight = pin.Progress >= 0 ? 44 : 32;
            _tooltip = Paint(_map, Atlas.Tooltip, Plaque, 0, 0, TooltipWidth, _tooltipHeight, Image.Type.Sliced).rectTransform;
            PaintPin(_tooltip, pin, 7, 8, 16);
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

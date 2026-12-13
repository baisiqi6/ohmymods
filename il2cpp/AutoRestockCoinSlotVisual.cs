#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class AutoRestockCoinSlotVisual
{
    private const int MaxVisualOrders = 4;
    private const int MaxSlotNodes = 200;
    private const int MaxPerRow = 6;
    private const int LargeGridPerRow = 16;
    private const float ArcHeight = 0.45f;
    private const float PopSeconds = 0.08f;
    private const float DissipateSeconds = 0.12f;

    private struct SlotNode
    {
        internal GameObject Root;
        internal Transform Transform;
        internal SpriteRenderer Renderer;
        internal Material DefaultMaterial;
        internal Vector3 CoinPos, RingPos;
        internal float PopAge;
        internal bool Filled;
    }

    private struct CoinNode
    {
        internal GameObject Root;
        internal Transform Transform;
        internal SpriteRenderer Renderer;
        internal Animator Animator;
        internal Material DefaultMaterial;
        internal Vector3 From, To, BaseScale;
        internal Color BaseColor;
        internal int SlotIndex;
        internal float FlightAge, LandPopAge;
        internal bool InFlight, Seated, Spinning;
    }

    private sealed class VisualOrder
    {
        internal readonly SlotNode[] Slots = new SlotNode[MaxSlotNodes];
        internal readonly CoinNode[] Coins = new CoinNode[MaxSlotNodes];
        internal long Id;
        internal Payable Target;
        internal GameObject TargetRoot;
        internal Transform TargetTransform;
        internal int Count, Layer, BaseOrder;
        internal float FadeAge;
        internal bool Dissipating;
        internal RingTemplate Template;
    }

    private readonly record struct EnvironmentStamp(IntPtr Currency, IntPtr World,
        IntPtr Layer, int SceneHandle, IntPtr Biome);

    private readonly record struct RingTemplate(Sprite Sprite, Material Material, Color Color,
        Vector3 Scale, Vector3 Offset, int Layer, int Order);

    private static readonly VisualOrder[] Orders = new VisualOrder[MaxVisualOrders];
    private static int _activeVisualCount;
    private static GameObject _root;
    private static Transform _rootTransform;
    private static Transform _layer;
    private static EnvironmentStamp _environment;
    private static RingTemplate _nativeRing;
    private static Sprite _fallbackRing;
    private static Texture2D _fallbackTexture;
    private static int? _spinStateHash;

    internal static bool HasActiveOrder(long id) => Find(id) is { Dissipating: false };

    internal static bool BeginOrder(Payable target, long id, int nativePrice, int totalCost, GameObject assistant)
    {
        if (!IsLive(target) || id == 0 || nativePrice <= 0 || totalCost <= 0) return false;
        var stamp = ReadEnvironment(out CurrencyManager currency, out Transform layer);
        if (stamp.Layer == IntPtr.Zero) return false;
        if (!IsLive(_root) || stamp != _environment)
        {
            ClearAll();
            _environment = stamp;
            _layer = layer;
            _root = new GameObject("KEM_AutoRestockCoinSlots");
            _rootTransform = _root.transform;
            _rootTransform.SetParent(layer, true);
            // The bank driver calls only its tax hook on paused frames.
            BankAssistantCoordinator.TaxCollectionTickHook += ClearOnSuspendedFrame;
            BankAssistantCoordinator.TaxCollectionResetHook += ClearOnBankReset;
        }
        if (HasActiveOrder(id)) return true;

        int poolIndex = 0;
        while (poolIndex < Orders.Length && Orders[poolIndex] is { Id: not 0 }) poolIndex++;
        if (poolIndex == Orders.Length) return false;

        VisualOrder order = Orders[poolIndex] ??= new VisualOrder();
        order.Target = target;
        order.TargetRoot = target.gameObject;
        order.TargetTransform = target.transform;
        order.Count = Math.Clamp(totalCost, 1, MaxSlotNodes);
        order.Template = GetRingTemplate(currency, order.TargetRoot, assistant);
        order.Layer = order.Template.Layer;
        order.BaseOrder = order.Template.Order;
        order.Id = id;
        _activeVisualCount++;

        ReadLayout(target, order.TargetTransform, nativePrice, out Vector3 anchor, out float spacing,
            out float rowSpacing, out bool liftedZeroOffset);
        bool useDirectNative = totalCost <= nativePrice && !liftedZeroOffset;
        for (int i = 0; i < order.Count; i++)
        {
            ref SlotNode slot = ref order.Slots[i];
            if (!IsLive(slot.Root))
            {
                slot.Root = CreateNode("KEM_RestockSlot", out slot.Transform);
                slot.Renderer = slot.Root.AddComponent<SpriteRenderer>();
                slot.DefaultMaterial = slot.Renderer.sharedMaterial;
            }
            slot.CoinPos = useDirectNative && TryFloatingCoinPosition(target, i, out Vector3 native)
                ? native : LayoutPosition(anchor, order.Count, i, spacing, rowSpacing);
            slot.RingPos = AddVec3(slot.CoinPos, new Vector3(0f, 0f, 0.1f));
            NativeCoinFlightVisual.SetPosition(slot.Transform, AddVec3(slot.RingPos, order.Template.Offset));
            slot.Renderer.sprite = order.Template.Sprite;
            slot.Renderer.sharedMaterial = IsLive(order.Template.Material) ? order.Template.Material : slot.DefaultMaterial;
            slot.Renderer.sortingLayerID = order.Layer;
            slot.Renderer.sortingOrder = order.BaseOrder + 1;
            slot.Renderer.enabled = true;
            SetScale(slot.Transform, order.Template.Scale);
            SetColor(slot.Renderer, RingColor(order.Template.Color, false, 1f));
            slot.PopAge = PopSeconds;
            slot.Filled = false;
            slot.Root.SetActive(true);
        }
#if !IL2CPP && !MONO
        TotalOrdersOpened++;
#endif
        return true;
    }

    internal static bool LaunchCoin(long id, int coinIndex, Vector3 origin)
    {
#if !IL2CPP && !MONO
        if (ForceNextLaunchFail)
        {
            ForceNextLaunchFail = false;
            return false;
        }
#endif
        VisualOrder order = Find(id);
        if (order == null || order.Dissipating || coinIndex < 0 || coinIndex >= order.Count || !IsFinite(origin))
            return false;
        if (!BeginCoin(order, coinIndex, origin)) return false;
#if !IL2CPP && !MONO
        TotalCoinsLaunched++;
#endif
        return true;
    }

    internal static bool RestoreOrder(Payable target, long id, int nativePrice, int totalCost,
        int coinsSent, GameObject assistant)
    {
        if (!BeginOrder(target, id, nativePrice, totalCost, assistant)) return false;
        VisualOrder order = Find(id);
        int restored = Math.Min(coinsSent, order.Count);
        for (int i = 0; i < restored; i++)
        {
            if (!BeginCoin(order, i, order.Slots[i].CoinPos)) return false;
            LandCoin(order, ref order.Coins[i], pop: false);
        }
        return true;
    }

    internal static bool ReadyForPurchase(long id, int coinIndex)
    {
        VisualOrder order = Find(id);
        if (order == null || coinIndex < 0 || coinIndex >= order.Count) return false;
        ref CoinNode coin = ref order.Coins[coinIndex];
        return coin.Seated && coin.LandPopAge >= PatchEconomy_AutoRestock.PostLandingPause;
    }

    internal static void Tick(float deltaTime)
    {
        if (_activeVisualCount == 0) return;
        if (!IsLive(_root) || ReadEnvironment(out _, out _) != _environment)
        {
            ClearAll();
            return;
        }
        if (!float.IsFinite(deltaTime) || deltaTime < 0f) return;
        for (int i = 0; i < Orders.Length; i++)
        {
            VisualOrder order = Orders[i];
            if (order == null || order.Id == 0) continue;
            if (order.Dissipating)
            {
                order.FadeAge += deltaTime;
                if (order.FadeAge >= DissipateSeconds || !CanDissipate(order)) Hide(order);
                else RenderDissipation(order);
                continue;
            }
            for (int j = 0; j < order.Count; j++)
            {
                ref SlotNode slot = ref order.Slots[j];
                ref CoinNode coin = ref order.Coins[j];
                if (slot.Filled && slot.PopAge < PopSeconds)
                {
                    slot.PopAge += deltaTime;
                    SetScale(slot.Transform, ScaleVec3(order.Template.Scale, PopScale(slot.PopAge)));
                }
                if (coin.InFlight)
                {
                    coin.FlightAge += deltaTime;
                    if (coin.FlightAge >= PatchEconomy_AutoRestock.CoinFlightSeconds)
                        LandCoin(order, ref coin);
                    else if (NativeCoinFlightVisual.TrySampleArc(coin.From, coin.To,
                        coin.FlightAge / PatchEconomy_AutoRestock.CoinFlightSeconds, ArcHeight, out Vector3 pos))
                        NativeCoinFlightVisual.SetPosition(coin.Transform, pos);
                }
                else if (coin.Seated && coin.LandPopAge < PatchEconomy_AutoRestock.PostLandingPause)
                {
                    float previousAge = coin.LandPopAge;
                    coin.LandPopAge += deltaTime;
                    if (previousAge < PopSeconds)
                        SetScale(coin.Transform, ScaleVec3(coin.BaseScale, PopScale(coin.LandPopAge)));
                }
            }
        }
    }

    internal static void CompleteOrder(long id)
    {
        VisualOrder order = Find(id);
        if (order == null || order.Dissipating) return;
        for (int i = 0; i < order.Count; i++)
        {
            if (order.Coins[i].InFlight) LandCoin(order, ref order.Coins[i], pop: false);
        }
        if (!CanDissipate(order))
        {
            Hide(order);
            return;
        }
        order.Dissipating = true;
        RenderDissipation(order);
    }

    internal static void ClearOrder(long id)
    {
        VisualOrder order = Find(id);
        if (order != null) Hide(order);
    }

    internal static void ClearAll()
    {
        if (ReferenceEquals(_root, null)) return;
        BankAssistantCoordinator.TaxCollectionTickHook -= ClearOnSuspendedFrame;
        BankAssistantCoordinator.TaxCollectionResetHook -= ClearOnBankReset;
        if (IsLive(_root))
        {
            _root.SetActive(false);
            Object.Destroy(_root);
        }
        Array.Clear(Orders, 0, Orders.Length);
        _activeVisualCount = 0;
        _root = null;
        _rootTransform = null;
        _layer = null;
        _environment = default;
        _nativeRing = default;
        if (IsLive(_fallbackRing)) Object.Destroy(_fallbackRing);
        if (IsLive(_fallbackTexture)) Object.Destroy(_fallbackTexture);
        _fallbackRing = null;
        _fallbackTexture = null;
        NativeCoinFlightVisual.ClearTemplateCache();
    }

    private static void ClearOnSuspendedFrame(Banker banker, Managers managers, bool scan)
    {
        if (PatchEconomy_AutoRestock.VisualsSuspended(managers)) ClearAll();
    }

    private static void ClearOnBankReset(bool returnHome) => ClearAll();

    private static VisualOrder Find(long id)
    {
        if (_activeVisualCount == 0 || id == 0) return null;
        for (int i = 0; i < Orders.Length; i++)
            if (Orders[i]?.Id == id) return Orders[i];
        return null;
    }

    private static GameObject CreateNode(string name, out Transform transform)
    {
        var node = new GameObject(name);
        node.SetActive(false);
        transform = node.transform;
        transform.SetParent(_rootTransform, false);
        return node;
    }

    private static bool BeginCoin(VisualOrder order, int slotIndex, Vector3 origin)
    {
        ref CoinNode coin = ref order.Coins[slotIndex];
        if (!IsLive(coin.Root))
        {
            coin.Root = CreateNode("KEM_RestockCoin", out coin.Transform);
            coin.Renderer = coin.Root.AddComponent<SpriteRenderer>();
            coin.Animator = coin.Root.AddComponent<Animator>();
            coin.DefaultMaterial = coin.Renderer.sharedMaterial;
        }
        Material material = IsLive(order.Template.Material) ? order.Template.Material : coin.DefaultMaterial;
        if (!NativeCoinFlightVisual.BeginNode(coin.Root, coin.Renderer, coin.Animator, origin,
            order.Layer, order.BaseOrder + 2, material)) return false;
        coin.From = origin;
        coin.To = order.Slots[slotIndex].CoinPos;
        coin.SlotIndex = slotIndex;
        coin.BaseScale = coin.Transform.localScale;
        coin.BaseColor = ReadColor(coin.Renderer);
        coin.FlightAge = coin.LandPopAge = 0f;
        coin.InFlight = true;
        coin.Seated = false;
        coin.Spinning = coin.Animator.enabled && IsLive(coin.Animator.runtimeAnimatorController);
        if (coin.Spinning) _spinStateHash ??= Animator.StringToHash("coin_spin");
        return true;
    }

    private static void LandCoin(VisualOrder order, ref CoinNode coin, bool pop = true)
    {
        NativeCoinFlightVisual.SetPosition(coin.Transform, coin.To);
        if (coin.Spinning)
        {
            coin.Animator.Play(_spinStateHash.GetValueOrDefault(), 0, 0f);
            coin.Animator.Update(0f);
            coin.Animator.enabled = false;
            coin.Spinning = false;
        }
        coin.InFlight = false;
        coin.Seated = true;
        coin.LandPopAge = pop ? 0f : PatchEconomy_AutoRestock.PostLandingPause;
        ref SlotNode slot = ref order.Slots[coin.SlotIndex];
        slot.Filled = true;
        slot.PopAge = pop ? 0f : PopSeconds;
        float scale = PopScale(slot.PopAge);
        SetScale(slot.Transform, ScaleVec3(order.Template.Scale, scale));
        SetScale(coin.Transform, ScaleVec3(coin.BaseScale, scale));
        SetColor(slot.Renderer, RingColor(order.Template.Color, true, 1f));
    }

    private static float PopScale(float age) => 1f + 0.16f * Math.Max(0f, 1f - age / PopSeconds);

    private static bool CanDissipate(VisualOrder order)
    {
        Payable target = order.Target;
        return IsLive(target) && IsLive(order.TargetRoot) && IsLive(order.TargetTransform)
#if IL2CPP
            && Il2CppFastRead.BehaviourEnabled(target) && Il2CppFastRead.ActiveInHierarchy(order.TargetRoot)
#else
            && target.enabled && order.TargetRoot.activeInHierarchy
#endif
            && !PatchEconomy_AutoRestock.PlayerSelectedOrEngaging(target);
    }

    private static void RenderDissipation(VisualOrder order)
    {
        float opacity = 1f - order.FadeAge / DissipateSeconds;
        float scale = 0.65f + 0.35f * opacity;
        float flash = opacity * 0.25f;
        Vector3 ringScale = ScaleVec3(order.Template.Scale, scale);
        for (int i = 0; i < order.Count; i++)
        {
            ref SlotNode slot = ref order.Slots[i];
            ref CoinNode coin = ref order.Coins[i];
            Color ring = RingColor(order.Template.Color, slot.Filled, opacity);
            ring.r += (1f - ring.r) * flash;
            ring.g += (1f - ring.g) * flash;
            ring.b += (1f - ring.b) * flash;
            SetColor(slot.Renderer, ring);
            SetScale(slot.Transform, ringScale);
            if (!coin.Seated) continue;
            Color color = coin.BaseColor;
            color.a *= opacity;
            SetColor(coin.Renderer, color);
            SetScale(coin.Transform, ScaleVec3(coin.BaseScale, scale));
        }
    }

    private static void Hide(VisualOrder order)
    {
        for (int i = 0; i < order.Count; i++)
        {
            ref SlotNode slot = ref order.Slots[i];
            ref CoinNode coin = ref order.Coins[i];
            NativeCoinFlightVisual.DeactivateNode(slot.Root, slot.Renderer);
            NativeCoinFlightVisual.DeactivateNode(coin.Root, coin.Renderer);
            slot.Filled = coin.InFlight = coin.Seated = false;
        }
        order.Id = 0;
        order.Count = 0;
        order.Target = null;
        order.TargetRoot = null;
        order.TargetTransform = null;
        order.Template = default;
        order.Dissipating = false;
        order.FadeAge = 0f;
        _activeVisualCount--;
    }

    private static Color RingColor(Color color, bool filled, float opacity)
    {
        color.a *= (filled ? 0.95f : 0.50f) * opacity;
        return color;
    }

    private static Vector3 ScaleVec3(Vector3 value, float scale)
    {
        value.x *= scale;
        value.y *= scale;
        value.z *= scale;
        return value;
    }

    private static Vector3 AddVec3(Vector3 left, Vector3 right)
    {
        left.x += right.x;
        left.y += right.y;
        left.z += right.z;
        return left;
    }

    private static void ReadLayout(Payable target, Transform transform, int nativePrice,
        out Vector3 anchor, out float spacing, out float rowSpacing, out bool liftedZeroOffset)
    {
        int bottom = Math.Clamp(nativePrice <= 6 ? nativePrice : nativePrice / 2, 1, 100);
        bool native = TryFloatingCoinPosition(target, 0, out Vector3 p0);
        anchor = native ? p0 : FallbackAnchor(target, transform);
        if (native && bottom > 1 && TryFloatingCoinPosition(target, bottom - 1, out Vector3 last))
            anchor = p0 * 0.5f + last * 0.5f;
        liftedZeroOffset = native && LiftZeroOffsetAnchor(target, transform, ref anchor);

        spacing = 0.4f;
        rowSpacing = 0.4f;
        try { spacing = target.indicatorSpacing; } catch (Exception) { }
        if (!ValidSpacing(spacing))
            spacing = native && TryFloatingCoinPosition(target, 1, out Vector3 p1) && ValidSpacing(p1.x - p0.x)
                ? p1.x - p0.x : 0.4f;
        if (native && nativePrice > 6 && TryFloatingCoinPosition(target, bottom, out Vector3 row2)
            && ValidSpacing(row2.y - p0.y))
            rowSpacing = row2.y - p0.y;
    }

    private static Vector3 FallbackAnchor(Payable target, Transform transform)
    {
        Vector3 pos = IsLive(transform) ? ReadPosition(transform) : default;
        if (!IsFinite(pos)) pos = default;
        Vector2 offset = default;
        try { offset = target.indicatorOffset + target.coinOffset; } catch (Exception) { }
        if (!float.IsFinite(offset.x) || !float.IsFinite(offset.y) || (offset.x == 0f && offset.y == 0f))
            offset = new Vector2(ReadOverheadOffsetX(target), ReadOverheadHeight(target, 1.35f));
        return new Vector3(pos.x + offset.x, pos.y + offset.y, pos.z - 3.1f);
    }

    private static bool LiftZeroOffsetAnchor(Payable target, Transform transform, ref Vector3 anchor)
    {
        if (!IsLive(transform)) return false;
        Vector3 pos = ReadPosition(transform);
        if (!IsFinite(pos) || anchor.y - pos.y >= 0.25f) return false;
        try
        {
            Vector2 totalOffset = target.indicatorOffset + target.coinOffset;
            if (MathF.Abs(totalOffset.x) > 0.001f || MathF.Abs(totalOffset.y) > 0.001f) return false;
        }
        catch (Exception) { return false; }
        float offsetX = ReadOverheadOffsetX(target);
        if (offsetX != 0f) anchor.x = pos.x + offsetX;
        anchor.y = pos.y + ReadOverheadHeight(target, 1.65f);
        return true;
    }

    private static float ReadOverheadOffsetX(Payable target)
    {
        try
        {
            float ex = target.payablePlacementExclusionOffset.x;
            if (float.IsFinite(ex) && MathF.Abs(ex) > 0.01f && MathF.Abs(ex) < 3f) return ex;
        }
        catch (Exception) { }
        return 0f;
    }

    private static float ReadOverheadHeight(Payable target, float fallback)
    {
        try
        {
            GameObject go = IsLive(target) ? target.gameObject : null;
            SpriteRenderer sr = IsLive(go) ? go.GetComponentInChildren<SpriteRenderer>() : null;
            Sprite sprite = IsLive(sr) ? sr.sprite : null;
            if (IsLive(sprite))
            {
                float maxY = sprite.bounds.max.y * PositiveScale(sr.transform.localScale.y);
                if (float.IsFinite(maxY) && maxY > 0.5f)
                    return Math.Clamp(maxY * 0.80f, 1.55f, 2.15f);
            }
        }
        catch (Exception) { }
        return fallback;
    }

    private static bool TryFloatingCoinPosition(Payable target, int index, out Vector3 position)
    {
        try
        {
            position = target.FloatingCoinPosition(index);
            return IsFinite(position);
        }
        catch (Exception)
        {
            position = default;
            return false;
        }
    }

    private static Vector3 LayoutPosition(Vector3 anchor, int count, int index, float spacing, float rowSpacing)
    {
        int row, column, width;
        if (count <= 2 * MaxPerRow)
        {
            int bottom = count <= MaxPerRow ? count : count / 2;
            row = index < bottom ? 0 : 1;
            column = index - row * bottom;
            width = row == 0 ? bottom : count - bottom;
        }
        else
        {
            int perRow = count <= 36 ? MaxPerRow : LargeGridPerRow;
            row = index / perRow;
            column = index % perRow;
            width = Math.Min(perRow, count - row * perRow);
        }
        Vector3 pos = anchor;
        pos.x = anchor.x + (column - 0.5f * (width - 1)) * spacing;
        pos.y = anchor.y + row * rowSpacing;
        return pos;
    }

    private static bool ValidSpacing(float value) => value >= 0.2f && value <= 0.8f;

    private static bool IsFinite(Vector3 position)
        => float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z);

    private static RingTemplate GetRingTemplate(CurrencyManager currency, GameObject target, GameObject assistant)
    {
        if (IsLive(_nativeRing.Sprite)
            && (ReferenceEquals(_nativeRing.Material, null) || IsLive(_nativeRing.Material))) return _nativeRing;
        try
        {
            CurrencyIndicator indicator = IsLive(currency) ? currency.GetCurrencyTypeIndicator(CurrencyType.Coins) : null;
            SpriteRenderer renderer = IsLive(indicator) ? indicator.Renderer : null;
            Sprite sprite = IsLive(renderer) ? renderer.sprite : null;
            if (IsLive(sprite))
            {
                Transform root = indicator.transform;
                Transform child = renderer.transform;
                Vector3 offset = child != root ? root.InverseTransformPoint(ReadPosition(child)) : default;
                _nativeRing = new RingTemplate(sprite, renderer.sharedMaterial, ReadColor(renderer),
                    ReadScale(root, child), offset, renderer.sortingLayerID, renderer.sortingOrder);
                return _nativeRing;
            }
        }
        catch (Exception)
        {
            // Native indicator assets can be unavailable while a world is coming online.
        }

        SpriteRenderer source = IsLive(target) ? target.GetComponentInChildren<SpriteRenderer>() : null;
        if (!IsLive(source) && IsLive(assistant)) source = assistant.GetComponentInChildren<SpriteRenderer>();
        return new RingTemplate(EnsureFallbackRing(), IsLive(source) ? source.sharedMaterial : null,
            Color.white, Vector3.one, default, IsLive(source) ? source.sortingLayerID : 0,
            IsLive(source) ? source.sortingOrder : 0);
    }

    private static Vector3 ReadScale(Transform root, Transform child)
    {
        Vector3 scale = Vector3.one;
        for (int depth = 0; depth < 8 && IsLive(child); depth++, child = child.parent)
        {
            Vector3 local = child.localScale;
            scale.x *= PositiveScale(local.x);
            scale.y *= PositiveScale(local.y);
            scale.z *= PositiveScale(local.z);
            if (child == root) break;
        }
        return scale;
    }

    private static float PositiveScale(float value) => float.IsFinite(value) && value > 0f ? value : 1f;

    private static Sprite EnsureFallbackRing()
    {
        if (IsLive(_fallbackRing)) return _fallbackRing;
        const int size = 14;
        _fallbackTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x - 6.5f, dy = y - 6.5f;
            float radiusSquared = dx * dx + dy * dy;
            if (radiusSquared > 47f) continue;
            pixels[y * size + x] = radiusSquared > 35f ? new Color32(55, 39, 26, 255)
                : radiusSquared > 23f ? new Color32(216, 173, 100, 255)
                : new Color32(34, 24, 20, 96);
        }
        _fallbackTexture.SetPixels32(pixels);
        _fallbackTexture.filterMode = FilterMode.Point;
        _fallbackTexture.wrapMode = TextureWrapMode.Clamp;
        _fallbackTexture.Apply(false, true);
        _fallbackRing = Sprite.Create(_fallbackTexture, new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0f), 32f, 0u, SpriteMeshType.FullRect);
        return _fallbackRing;
    }

    private static EnvironmentStamp ReadEnvironment(out CurrencyManager currency, out Transform layer)
    {
        currency = null;
        layer = null;
        World world = null;
        BiomeData biome = null;
        try
        {
            Managers managers = Managers.Inst;
#if IL2CPP
            if (IsLive(managers))
            {
                currency = managers.currency;
                world = managers.world;
                if (IsLive(world)) layer = world.gameLayer;
            }
            biome = BiomeData.Current;
        }
        catch (Exception) { }
        int scene = IsLive(layer) ? Il2CppFastRead.ComponentSceneHandle(layer) : 0;
        return new EnvironmentStamp(Pointer(currency), Pointer(world),
            Pointer(layer), scene, Pointer(biome));
#else
            if (managers != null)
            {
                currency = managers.currency;
                world = managers.world;
                if (world != null) layer = world.gameLayer;
            }
            biome = BiomeData.Current;
        }
        catch (Exception) { }
        int scene = IsLive(layer) ? layer.gameObject.scene.handle : 0;
        return new EnvironmentStamp(Pointer(currency), world == null ? IntPtr.Zero : world.Pointer,
            Pointer(layer), scene, Pointer(biome));
#endif
    }

    private static IntPtr Pointer(Object value) => IsLive(value) ? value.Pointer : IntPtr.Zero;

#if IL2CPP
    private static bool IsLive(Object value) => Il2CppFastRead.IsLive(value);
    private static Vector3 ReadPosition(Transform transform) => Il2CppFastRead.Position(transform);
    private static Color ReadColor(SpriteRenderer renderer) => Il2CppFastRead.SpriteColor(renderer);
    private static void SetColor(SpriteRenderer renderer, Color color) => Il2CppFastRead.SpriteSetColor(renderer, color);
    private static void SetScale(Transform transform, Vector3 scale) => Il2CppFastRead.TransformSetLocalScale(transform, scale);
#else
#if MONO
    private static bool IsLive(Object value) => value != null;
#else
    private static bool IsLive(Object value) => value != null && !value.Destroyed;
#endif
    private static Vector3 ReadPosition(Transform transform) => transform.position;
    private static Color ReadColor(SpriteRenderer renderer) => renderer.color;
    private static void SetColor(SpriteRenderer renderer, Color color) => renderer.color = color;
    private static void SetScale(Transform transform, Vector3 scale) => transform.localScale = scale;
#endif

#if AUTO_RESTOCK_VISUAL_TESTS && !IL2CPP && !MONO
    internal static bool ForceNextLaunchFail;
    internal static int TotalOrdersOpened, TotalCoinsLaunched;
    internal static int ActiveOrderCount => _activeVisualCount;
    internal static int ActiveSlotCount => CountNodes(0);
    internal static int ActiveFlightCount => CountNodes(1);
    internal static int SeatedCoinCount => CountNodes(2);
    internal static int FilledSlotCount => CountNodes(3);

    private static int CountNodes(int kind)
    {
        int count = 0;
        foreach (VisualOrder order in Orders)
        {
            if (order == null || order.Id == 0) continue;
            for (int i = 0; i < order.Count; i++)
                if (kind == 0 || (kind == 1 && order.Coins[i].InFlight)
                    || (kind == 2 && order.Coins[i].Seated) || (kind == 3 && order.Slots[i].Filled)) count++;
        }
        return count;
    }

    internal static long FindOrderId(Payable target)
    {
        foreach (VisualOrder order in Orders)
            if (order is { Id: not 0 } && order.Target == target) return order.Id;
        return 0;
    }

    internal static (Vector3 CoinPos, Vector3 RingPos, SpriteRenderer Ring, SpriteRenderer Coin, Animator Animator)
        InspectSlot(long id, int slot)
    {
        VisualOrder order = Find(id);
        ref SlotNode node = ref order.Slots[slot];
        return (node.CoinPos, node.RingPos, node.Renderer, order.Coins[slot].Renderer, order.Coins[slot].Animator);
    }

    internal static GameObject SceneRoot => _root;
#endif
}
#endif

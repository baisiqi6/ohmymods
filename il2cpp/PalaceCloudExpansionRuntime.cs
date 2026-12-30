using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class PalaceCloudExpansionRuntime
{
    internal const float PayDistance = 2.1f;
    internal const float DissolveSeconds = 1.8f;
    private const string Key = PalaceCloudStoreDocument.Key;

    internal readonly record struct Dissolve(int District, float OldBoundary, float NewBoundary, double Started)
    {
        internal bool Active(double now) => District != 0 && now - Started < DissolveSeconds;
        internal float Progress(double now) => PalaceCloudExpansionPolicy.ComputeDissolveProgress(now, Started, DissolveSeconds);
        internal float Alpha(double now) => (float)(1d - Math.Clamp((now - Started) / DissolveSeconds, 0d, 1d));
        internal float SteleX(int side, double now)
            => OldBoundary + (NewBoundary - OldBoundary) * Progress(now) - side * 1.5f;
    }

    internal readonly record struct VisualSnapshot(bool Active, PalaceCloudProgress Progress,
        Dissolve West, Dissolve East, double Now);

    // This state belongs to a single live Capital400 scene and its bound campaign.
    private sealed class Session
    {
        internal PalaceCloudExpansionVisuals Owner;
        internal IntPtr Game, Kingdom, Global, Campaign;
        internal string Guid;
        internal float AnchorX;
        internal double Elapsed;
        internal PalaceCloudProgress Progress;
        internal Dissolve West, East;
        internal string Feedback = "";
        internal double FeedbackUntil;
        internal float FeedbackX;
    }

    private static Session _session;

    internal static bool TryBind(PalaceCloudExpansionVisuals owner, float anchorX)
    {
        try
        {
            var managers = Managers.Inst;
            var global = GlobalSaveData.loaded;
            var campaign = CampaignSaveData.current;
            if (managers?.game == null || managers.kingdom == null
                || managers.game.currentLand != PalaceLand12Runtime.LandIndex || !float.IsFinite(anchorX)
                || !PalaceTripContext.TryBinding(global, campaign, out string guid, out _, out _)) return false;
            bool readable = TryRead(global, out var document, out _);
            _session = new Session
            {
                Owner = owner, AnchorX = anchorX, Game = managers.game.Pointer, Kingdom = managers.kingdom.Pointer,
                Global = global.Pointer, Campaign = campaign.Pointer, Guid = guid,
                Progress = readable ? document.GetOrDefault(guid) : default,
            };
            return true;
        }
        catch (Exception) { return false; }
    }

    internal static void Unbind(PalaceCloudExpansionVisuals owner)
    {
        if (_session?.Owner == owner) _session = null;
    }

    internal static void SetElapsed(PalaceCloudExpansionVisuals owner, double elapsed)
    {
        if (_session?.Owner == owner) _session.Elapsed = elapsed;
    }

    private static Session Current()
    {
        var session = _session;
        if (session == null || !(ModConfig.Enabled?.Value ?? true)
            || !(ModConfig.PalaceCloudExpansionEnabled?.Value ?? true)) return null;
        var managers = Managers.Inst;
        var game = managers?.game;
        if (game == null || game.currentLand != PalaceLand12Runtime.LandIndex || game.Pointer != session.Game
            || managers.kingdom?.Pointer != session.Kingdom
            || GlobalSaveData.loaded?.Pointer != session.Global
            || CampaignSaveData.current?.Pointer != session.Campaign
            || CampaignSaveData.current.CurrentLand != PalaceLand12Runtime.LandIndex
            || !session.Owner.IsBound) return null;
        return session;
    }

    internal static bool IsFeatureActive()
    {
        try { return Current() != null; }
        catch (Exception) { return false; }
    }

    internal static bool IsDistrictUnlockedForCurrentCampaign(int district)
    {
        var session = Current();
        return session == null || PalaceCloudExpansionPolicy.IsDistrictUnlocked(session.Progress, district);
    }

    internal static bool IsRelativeXUnlockedForCurrentCampaign(float relX)
    {
        var session = Current();
        return session == null || PalaceCloudExpansionPolicy.IsRelativeXUnlocked(session.Progress, relX);
    }

    internal static VisualSnapshot GetVisualSnapshot()
    {
        var session = Current();
        return session == null ? default
            : new VisualSnapshot(true, session.Progress, session.West, session.East, session.Elapsed);
    }

    internal static bool TryShouldBlockPlayerMover(Mover mover, int moveDir)
        => TryShouldBlockPlayerMover(mover, (int?)moveDir);

    // The one-argument native SetSpeed uses the Mover's current facing.
    internal static bool TryShouldBlockPlayerMover(Mover mover)
        => TryShouldBlockPlayerMover(mover, null);

    private static bool TryShouldBlockPlayerMover(Mover mover, int? moveDir)
    {
        if (_session == null || mover == null) return false;
        try
        {
            var session = Current();
            if (session == null) return false;
            var kingdom = Managers.Inst.kingdom;
            Player player = IsPlayerMover(kingdom.playerOne, mover) ? kingdom.playerOne
                : IsPlayerMover(kingdom.playerTwo, mover) ? kingdom.playerTwo : null;
            if (player == null) return false;
            int direction = moveDir ?? Math.Sign(mover.transform.localScale.x);
            return PalaceCloudExpansionPolicy.ShouldBlockWalk(session.Progress,
                player.transform.position.x - session.AnchorX, direction);
        }
        catch (Exception) { return false; }
    }

    private static bool IsPlayerMover(Player player, Mover mover)
        => player != null && player.hasLocalAuthority && player.mover != null && player.mover.Pointer == mover.Pointer;

    private static bool LocalPlayer(Kingdom kingdom, Player player)
        => player != null && player.hasLocalAuthority && kingdom != null
            && (kingdom.playerOne?.Pointer == player.Pointer || kingdom.playerTwo?.Pointer == player.Pointer);

    private static bool TryNear(Session session, Player player, out int side, out int cost,
        out int paid, out string name, out float steleX)
    {
        float relX = player.transform.position.x - session.AnchorX;
        double now = session.Elapsed;
        for (side = -1; side <= 1; side += 2)
        {
            bool next = PalaceCloudExpansionPolicy.TryGetStele(session.Progress, side,
                out _, out name, out cost, out paid, out steleX);
            var animation = side < 0 ? session.West : session.East;
            bool moving = animation.Active(now);
            if (moving) steleX = animation.SteleX(side, now);
            if ((next || moving) && Math.Abs(relX - steleX) <= PayDistance) return true;
        }
        side = cost = paid = 0;
        name = "";
        steleX = 0f;
        return false;
    }

    internal static bool TryHandlePayInput(Game game, Kingdom kingdom, Player player,
        bool payKey, bool payKeyDown, out bool consumed)
    {
        consumed = false;
        var session = Current();
        if (session == null || game?.Pointer != session.Game || kingdom?.Pointer != session.Kingdom
            || !LocalPlayer(kingdom, player)
            || !TryNear(session, player, out int side, out int cost, out int paid, out string name, out float steleX))
            return false;
        consumed = payKey || payKeyDown;
        if (!payKeyDown) return true;
        try
        {
            if (IslandSaveData.isSavingGame)
            {
                Feedback(session, steleX, "正在保存，请稍后投币");
                return true;
            }
            if ((side < 0 ? session.West : session.East).Active(session.Elapsed))
            {
                Feedback(session, steleX, "祥云正在退散，请稍候");
                return true;
            }
            var global = GlobalSaveData.loaded;
            if (!PalaceTripContext.TryBinding(global, CampaignSaveData.current, out string guid, out _, out _)
                || !string.Equals(guid, session.Guid, StringComparison.Ordinal)
                || !TryRead(global, out var document, out string previous))
            {
                Feedback(session, steleX, "拓疆进度暂不可用");
                return true;
            }

            var progress = document.GetOrDefault(guid);
            if (!progress.Equals(session.Progress))
            {
                Feedback(session, steleX, "拓疆进度已变更，请重新进入天朝");
                return true;
            }
            var wallet = player.wallet;
            int coins = wallet?.Coins ?? 0;
            if (!PalaceCloudExpansionPolicy.ApplyPayment(ref progress, side, coins,
                out int charged, out bool unlocked, out int district, out float oldBoundary, out float newBoundary))
            {
                Feedback(session, steleX, $"金币不足（还需 {cost - paid} 币），请携带金币再来");
                return true;
            }
            document.Set(guid, progress);
            string encoded = document.Encode(); // Prepare the complete document before touching the purse.
            var prefs = global.prefs;
            try { wallet.RemoveCurrency(CurrencyType.Coins, charged); }
            catch (Exception) { }
            int debited = coins - wallet.Coins;
            if (debited != charged)
            {
                if (debited > 0) wallet.AddCurrency(CurrencyType.Coins, debited);
                Feedback(session, steleX, "扣款失败，请重试");
                return true;
            }

            if (!TryWrite(prefs, encoded))
            {
                // Restore the original document even if SetString partially succeeded.
                bool restored = TryRestore(prefs, previous);
                wallet.AddCurrency(CurrencyType.Coins, charged);
                Feedback(session, steleX, restored ? "拓疆记录失败，金币已退回" : "金币已退回，拓疆记录恢复异常");
                return true;
            }

            // Exactly the same native save captures both the wallet and the campaign document.
            bool saveRequested = false;
            try
            {
                if (game != null)
                {
                    game.TriggerSave();
                    saveRequested = true;
                }
            }
            catch (Exception) { saveRequested = false; }
            if (!saveRequested)
            {
                bool restored = TryRestore(prefs, previous);
                wallet.AddCurrency(CurrencyType.Coins, charged);
                Feedback(session, steleX, restored ? "存档保存异常，金币已退回" : "存档保存异常，金币已退回但拓疆记录恢复异常");
                return true;
            }

            session.Progress = progress;
            if (unlocked)
            {
                var animation = new Dissolve(district, oldBoundary, newBoundary, session.Elapsed);
                if (side < 0) session.West = animation;
                else session.East = animation;
                Feedback(session, steleX, "祥云退散！已开拓：" + name);
            }
            else Feedback(session, steleX, $"已筹 {paid + charged} / {cost} 金币，继续投币即可拨云");
            return true;
        }
        catch (Exception)
        {
            Feedback(session, steleX, "拓疆暂不可用");
            return true;
        }
    }

    internal static bool TryViewStele(Player player, out string text)
    {
        text = "";
        var session = Current();
        if (session == null || !LocalPlayer(Managers.Inst.kingdom, player)) return false;
        if (TryNear(session, player, out int side, out int cost, out int paid, out string name, out _))
        {
            string label = side < 0 ? "西疆界碑" : "东疆界碑";
            text = (side < 0 ? session.West : session.East).Active(session.Elapsed)
                ? label + " · 祥云正在退散"
                : $"{label} · {name}｜按 ↓ 投币拓疆（{paid} / {cost} 币）";
        }
        if (session.Elapsed < session.FeedbackUntil
            && (text.Length > 0 || Math.Abs(player.transform.position.x - session.AnchorX - session.FeedbackX) <= PayDistance))
            text = text.Length == 0 ? session.Feedback : text + "\n" + session.Feedback;
        return text.Length > 0;
    }

    private static void Feedback(Session session, float relX, string text)
    {
        session.Feedback = text;
        session.FeedbackX = relX;
        session.FeedbackUntil = session.Elapsed + 4d;
    }

    private static bool TryRead(GlobalSaveData global, out PalaceCloudStoreDocument document, out string raw)
    {
        document = null;
        raw = null;
        var contents = global?.prefs?.contents;
        if (contents == null) return false;
        if (!contents.TryGetValue(Key, out raw))
        {
            raw = null;
            document = new PalaceCloudStoreDocument();
            return true;
        }
        return PalaceCloudStoreDocument.TryDecode(raw, out document);
    }

    private static bool TryRestore(PrefsSaveData prefs, string previous)
    {
        try
        {
            if (previous == null) prefs.contents.Remove(Key);
            else prefs.SetString(Key, previous);
            bool present = prefs.contents.TryGetValue(Key, out string readback);
            return previous == null ? !present : present && string.Equals(previous, readback, StringComparison.Ordinal);
        }
        catch (Exception) { return false; }
    }

    private static bool TryWrite(PrefsSaveData prefs, string encoded)
    {
        try
        {
            prefs.SetString(Key, encoded);
            return prefs.contents.TryGetValue(Key, out string readback)
                && string.Equals(readback, encoded, StringComparison.Ordinal)
                && PalaceCloudStoreDocument.TryDecode(readback, out _);
        }
        catch (Exception) { return false; }
    }
}

internal sealed class PalaceCloudExpansionVisuals
{
    private const int CloudWidth = 128, CloudHeight = 96;
    private const int SteleWidth = 24, SteleHeight = 40;
    private GameObject _root, _pending;
    private Texture2D _cloudTexture, _steleTexture;
    private Sprite _cloudSprite, _steleSprite;
    private Material _material;
    private readonly GameObject[,] _curtains = new GameObject[11, 2];
    private readonly List<SpriteRenderer>[,] _renderers = new List<SpriteRenderer>[11, 2];
    private readonly SpriteRenderer[] _steles = new SpriteRenderer[2];
    private readonly float[] _opacity = new float[11];
    private float _anchorX, _groundY, _unitZ;

    internal bool IsBound => _root != null && (bool)_root;

    internal static PalaceCloudExpansionVisuals TryCreate(CourtBinding binding, float unitZ,
        double anchorWorldX, double groundWorldY)
    {
        var owner = new PalaceCloudExpansionVisuals();
        try
        {
            owner.Build(binding, unitZ, (float)anchorWorldX, (float)groundWorldY);
            return owner;
        }
        catch (Exception)
        {
            owner.TryClear();
            return null;
        }
    }

    private void Build(CourtBinding binding, float unitZ, float anchorX, float groundY)
    {
        _anchorX = anchorX;
        _groundY = groundY;
        _unitZ = unitZ;
        SpriteRenderer reference = binding.Reference;
        _material = reference.sharedMaterial;
        if (_material == null) throw new InvalidOperationException("cloud material unavailable");
        _root = new GameObject("palace-cloud-expansion");
        _root.SetActive(false);
        _root.layer = reference.gameObject.layer;
        _root.transform.SetParent(binding.Parent, false);
        _root.transform.position = new Vector3(anchorX, groundY, unitZ);
        _root.transform.localScale = Vector3.one;

        _cloudTexture = new Texture2D(CloudWidth, CloudHeight, TextureFormat.RGBA32, false);
        _cloudSprite = CreateSprite(_cloudTexture, DrawCloud(), "palace-cloud");
        _steleTexture = new Texture2D(SteleWidth, SteleHeight, TextureFormat.RGBA32, false);
        _steleSprite = CreateSprite(_steleTexture, DrawStele(), "palace-expansion-stele");

        for (int district = 1; district <= 11; district++)
        {
            if (district == 6) continue;
            float left = PalaceCloudExpansionPolicy.Edges[district - 1];
            float right = PalaceCloudExpansionPolicy.Edges[district];
            int count = (int)Math.Ceiling((right - left) / 6f);
            float width = (right - left) / count;
            for (int layer = 0; layer < 2; layer++)
            {
                float z = unitZ - (layer == 0 ? 0.078f : 0.086f);
                var group = AddObject(reference, _root.transform, $"cloud-{district}-{layer}",
                    new Vector3(anchorX, groundY, z));
                _curtains[district - 1, layer] = group;
                var renderers = new List<SpriteRenderer>(count);
                _renderers[district - 1, layer] = renderers;
                for (int i = 0; i < count; i++)
                {
                    float x = anchorX + left + (i + 0.5f) * width;
                    float height = layer == 0 ? 12.0f : 8.6f;
                    var renderer = AddRenderer(reference, group.transform, _cloudSprite, "cloud-tile",
                        new Vector3(x, groundY - 1.15f, z));
                    renderer.transform.localScale = new Vector3(width / 4f, height / 3f, 1f);
                    renderers.Add(renderer);
                }
            }
        }
        for (int i = 0; i < 2; i++)
            _steles[i] = AddRenderer(reference, _root.transform, _steleSprite, i == 0 ? "west-stele" : "east-stele",
                new Vector3(anchorX, groundY, unitZ + 0.006f));
    }

    private GameObject AddObject(SpriteRenderer reference, Transform parent, string name, Vector3 position)
    {
        _pending = new GameObject(name);
        _pending.transform.SetParent(parent, false);
        GameObject go = _pending;
        _pending = null;
        go.layer = reference.gameObject.layer;
        go.transform.position = position;
        return go;
    }

    private SpriteRenderer AddRenderer(SpriteRenderer reference, Transform parent, Sprite sprite, string name, Vector3 position)
    {
        var renderer = AddObject(reference, parent, name, position).AddComponent<SpriteRenderer>();
        renderer.sortingLayerID = reference.sortingLayerID;
        renderer.sortingOrder = reference.sortingOrder;
        renderer.sharedMaterial = _material;
        renderer.sprite = sprite;
        return renderer;
    }

    private static Sprite CreateSprite(Texture2D texture, Color32[] pixels, string name)
    {
        texture.name = name;
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.anisoLevel = 0;
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0f), 32f, 0u, SpriteMeshType.FullRect)
            ?? throw new InvalidOperationException("cloud expansion sprite unavailable");
    }

    // A continuous opaque base covers architecture; rounded tiers and a stepped curl silhouette
    // at the crest give the two separately drifting sheets a traditional cloud profile.
    private static Color32[] DrawCloud()
    {
        var pixels = new Color32[CloudWidth * CloudHeight];
        var deep = new Color32(150, 177, 180, 255);
        var middle = new Color32(181, 206, 207, 255);
        var light = new Color32(211, 228, 224, 255);
        var crest = new Color32(232, 239, 231, 255);
        for (int x = 0; x < CloudWidth; x++)
        {
            // Repeat at the edges so adjacent tiles join seamlessly.
            double arch = Math.Sin(x * Math.PI * 2d / 64d);
            int top = 76 + (int)Math.Round(12d * arch / 2d) * 2;
            for (int y = 0; y <= top; y++)
            {
                Color32 color = y < 22 ? deep : y < 44 ? middle : y < top - 8 ? light : crest;
                pixels[y * CloudWidth + x] = color;
            }
        }
        // Broad curled bands across each cloud crest, with clean hard pixel edges.
        for (int y = 48; y < 76; y++)
            for (int x = 0; x < CloudWidth; x++)
            {
                int dx = x % 64 - 16, dy = (y - 62) * 2;
                int radius = dx * dx + dy * dy;
                int index = y * CloudWidth + x;
                if (radius >= 150 && radius <= 300 && (dx < 0 || dy > 0) && pixels[index].a != 0)
                    pixels[index] = middle;
            }
        return pixels;
    }

    private static Color32[] DrawStele()
    {
        var pixels = new Color32[SteleWidth * SteleHeight];
        for (int y = 0; y < SteleHeight; y++)
            for (int x = 0; x < SteleWidth; x++)
            {
                Color32 color = default;
                if (y < 4 && x >= 1 && x < 23) color = new Color32(111, 125, 126, 255);
                else if (y < 7 && x >= 3 && x < 21) color = new Color32(173, 186, 179, 255);
                else if (y >= 7 && y < 32 && x >= 5 && x < 19)
                    color = x < 8 ? new Color32(110, 135, 132, 255) : new Color32(159, 182, 169, 255);
                else if (y >= 32 && y < 36 && x >= 2 && x < 22) color = new Color32(145, 55, 43, 255);
                else if (y >= 36 && x >= y - 32 && x < 56 - y)
                    color = new Color32(210, 164, 76, 255);
                if (y >= 12 && y <= 27 && x >= 11 && x <= 12)
                    color = new Color32(100, 123, 120, 255);
                pixels[y * SteleWidth + x] = color;
            }
        return pixels;
    }

    internal void Tick(double elapsedSeconds)
    {
        if (!IsBound) return;
        var snapshot = PalaceCloudExpansionRuntime.GetVisualSnapshot();
        bool westMoving = snapshot.West.Active(snapshot.Now);
        bool eastMoving = snapshot.East.Active(snapshot.Now);
        bool active = snapshot.Active
            && (snapshot.Progress.WestSteps < PalaceCloudExpansionPolicy.MaxStepsPerSide
                || snapshot.Progress.EastSteps < PalaceCloudExpansionPolicy.MaxStepsPerSide || westMoving || eastMoving);
        if (!active)
        {
            if (_root.activeSelf) _root.SetActive(false);
            return;
        }
        for (int district = 1; district <= 11; district++)
        {
            if (district == 6) continue;
            var animation = district < 6 ? snapshot.West : snapshot.East;
            bool dissolving = animation.District == district && animation.Active(snapshot.Now);
            bool visible = dissolving || !PalaceCloudExpansionPolicy.IsDistrictUnlocked(snapshot.Progress, district);
            float shift = dissolving ? (animation.NewBoundary - animation.OldBoundary) * animation.Progress(snapshot.Now) : 0f;
            float alpha = dissolving ? animation.Alpha(snapshot.Now) : 1f;
            for (int layer = 0; layer < 2; layer++)
            {
                var group = _curtains[district - 1, layer];
                if (group.activeSelf != visible) group.SetActive(visible);
                if (!visible) continue;
                float drift = (float)Math.Sin(elapsedSeconds * (layer == 0 ? 0.36d : 0.51d)) * (layer == 0 ? 0.25f : -0.35f);
                group.transform.position = new Vector3(_anchorX + shift + drift, _groundY,
                    _unitZ - (layer == 0 ? 0.078f : 0.086f));
                if (_opacity[district - 1] != alpha)
                    foreach (var renderer in _renderers[district - 1, layer])
                        renderer.color = layer == 0 ? new Color(0.91f, 0.95f, 0.97f, alpha) : new Color(1f, 1f, 1f, alpha);
            }
            _opacity[district - 1] = alpha;
        }
        UpdateStele(snapshot, -1, _steles[0]);
        UpdateStele(snapshot, 1, _steles[1]);
        if (!_root.activeSelf) _root.SetActive(true);
    }

    private void UpdateStele(PalaceCloudExpansionRuntime.VisualSnapshot snapshot, int side, SpriteRenderer renderer)
    {
        bool next = PalaceCloudExpansionPolicy.TryGetStele(snapshot.Progress, side, out _, out _, out _, out _, out float x);
        var animation = side < 0 ? snapshot.West : snapshot.East;
        bool moving = animation.Active(snapshot.Now);
        renderer.enabled = next || moving;
        if (!renderer.enabled) return;
        if (moving) x = animation.SteleX(side, snapshot.Now);
        renderer.transform.position = new Vector3(_anchorX + x, _groundY, _unitZ + 0.006f);
        renderer.color = new Color(1f, 1f, 1f, next ? 1f : animation.Alpha(snapshot.Now));
    }

    internal bool TryClear()
    {
        bool cleared = true;
        try { if (IsBound && _root.activeSelf) _root.SetActive(false); }
        catch (Exception) { cleared = false; }
        cleared &= DestroyOwned(ref _pending);
        cleared &= DestroyOwned(ref _root);
        cleared &= DestroyOwned(ref _cloudSprite);
        cleared &= DestroyOwned(ref _steleSprite);
        cleared &= DestroyOwned(ref _cloudTexture);
        cleared &= DestroyOwned(ref _steleTexture);
        return cleared;
    }

    private static bool DestroyOwned<T>(ref T value) where T : UnityEngine.Object
    {
        try
        {
            if (value != null && (bool)value) UnityEngine.Object.Destroy(value);
            value = null;
            return true;
        }
        catch (Exception) { return false; }
    }
}

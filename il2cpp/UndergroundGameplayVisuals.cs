#if BIE6 && !ANDROID
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

// The scene owns the root; all actors and mutable props here are ordinary presentation-only GameObjects.
internal static class UndergroundGameplayVisuals
{
    private static GameObject _root;
    private static IntPtr _global, _campaign;
    private static int _slot;
    private static string _guid;
    private static UndergroundBattleEngine _battle;
    private static int _savedRevision = -1;
    private static float _ground, _z, _retryReturn;
    private static int _layer, _sortingLayer, _order;
    private static Material _material;
    private static readonly Dictionary<string, Sprite[]> Sprites = new();
    private static readonly List<Texture2D> Textures = new();
    private static readonly Dictionary<string, SpriteRenderer> Views = new();
    private static readonly HashSet<string> Visible = new();
    internal static bool Riot => _battle?.Riot == true;
    internal static float BattleTime => _battle?.Time ?? 0;
    internal static int EffectiveCleared => _battle?.EffectiveCleared ?? 0;
    internal static float SegmentLight(float x)
    {
        int wing = x < 0 ? 0 : 1;
        int zone = Math.Abs(x) < 22 ? 0 : Math.Abs(x) < 48 ? 1 : 2;
        return _battle == null || UndergroundCampaignPolicy.ZoneOpen(_battle.EffectiveCleared, wing, zone) ? 1 : .68f;
    }
    internal static string Status => _battle == null ? "地下战役存档尚未就绪" :
        $"发电站 Lv{_battle.State.Power}  HP {Mathf.CeilToInt(_battle.PowerHealth)}/{UndergroundCampaignPolicy.PowerHP[_battle.State.Power]}  |  菌巢 {UndergroundCampaignPolicy.CountBits(_battle.State.Destroyed)}/6  |  " +
        (_battle.State.Victory ? "战役胜利 · " : "") + $"已清 {_battle.State.Waves} 轮  |  " + (_battle.Emergency ? "紧急升井" : _battle.WaveActive ? (_battle.Riot ? "红灯暴动进行中" : "怪潮进行中") : $"{(_battle.State.Waves % 3 == 2 ? "红灯暴动" : "下一波")} {Mathf.CeilToInt(_battle.WaveTime)}s");

    internal static void Prepare(Transform parent, Material material, int layer, int sortingLayer, int order, float ground, float z)
    {
        if (_root != null) return;
        _root = new GameObject("KEM Underground Campaign"); _root.layer = layer; _root.transform.SetParent(parent, false);
        _material = material; _layer = layer; _sortingLayer = sortingLayer; _order = order; _ground = ground; _z = z;
    }

    private static bool MatchOwner(GlobalSaveData global, CampaignSaveData campaign) => global != null && campaign != null
        && global.Pointer == _global && campaign.Pointer == _campaign && global.currentCampaign == _slot;

    private static bool Bind()
    {
        if (!UndergroundLandRuntime.TryHostScope(out var campaign)) { ClearBattle(); return false; }
        var global = GlobalSaveData.loaded;
        if (_battle != null && MatchOwner(global, campaign)) return true;
        ClearBattle();
        if (!PalaceLand12Runtime.TryReadSavedCampaignBinding(global, campaign, out string guid, out _, out _)
            || !ReadDocument(global, out var doc, out _)) return false;
        _battle = new UndergroundBattleEngine(doc.GetOrDefault(guid));
        _global = global.Pointer; _campaign = campaign.Pointer; _slot = global.currentCampaign; _guid = guid;
        return true;
    }
    private static bool ReadDocument(GlobalSaveData global, out UndergroundStateStoreDocument doc, out string raw)
    {
        raw = null; doc = null;
        try
        {
            raw = global.prefs.GetString(UndergroundStateStoreDocument.Key, "");
            if (string.IsNullOrEmpty(raw)) { doc = new UndergroundStateStoreDocument(); return true; }
            return UndergroundStateStoreDocument.TryDecode(raw, out doc);
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(error);
            return false;
        }
    }
    private static void Write(GlobalSaveData global, string encoded)
    {
        global.prefs.SetString(UndergroundStateStoreDocument.Key, encoded);
        if (global.prefs.GetString(UndergroundStateStoreDocument.Key, "") != encoded) throw new InvalidOperationException("Underground checkpoint write mismatch");
    }
    private static string Encode(UndergroundStateStoreDocument doc, UndergroundCampaignState state)
    { doc.Set(_guid, state); return doc.Encode(); }

    private static void Restore(GlobalSaveData global, string raw, Wallet wallet, int balance)
    {
        try
        {
            if (wallet != null && wallet.Coins != balance) wallet.SetCurrency(CurrencyType.Coins, balance);
            if (wallet != null && wallet.Coins != balance) throw new InvalidOperationException("Underground refund mismatch");
        }
        catch (Exception error) { KingdomEnhancedPlugin.Instance?.LogSource.LogError(error); }
        try { Write(global, raw); }
        catch (Exception error) { KingdomEnhancedPlugin.Instance?.LogSource.LogError(error); }
    }

    internal static bool Flush(GlobalSaveData global)
    {
        if (_battle == null || !MatchOwner(global, CampaignSaveData.current)) return true;
        if (_savedRevision == _battle.Revision && _battle.Reward == 0) return true;
        var player = Managers.Inst?.kingdom?.playerOne;
        var wallet = player?.wallet;
        int reward = _battle.Reward;
        if (reward > 0 && wallet == null) return false;
        if (!ReadDocument(global, out var doc, out string raw)) return false;
        int balance = wallet == null ? 0 : wallet.Coins;
        List<DroppableCurrency> overflow = null;
        try
        {
            Write(global, Encode(doc, _battle.State));
            if (reward > 0)
            {
                int credit = UndergroundCampaignPolicy.RewardCredit(reward, balance, wallet.TotalCapacity);
                if (credit > 0) wallet.SetCurrency(CurrencyType.Coins, checked(balance + credit));
                int credited = wallet.Coins - balance;
                if (credited < 0 || credited > credit) throw new InvalidOperationException("Underground reward mismatch");
                // Native wallets can clamp to TotalCapacity. Deliver the excess as normal island coins.
                int remaining = reward - credited;
                if (remaining > 0)
                {
                    overflow = new List<DroppableCurrency>(remaining);
                    DropReward(player, remaining, overflow);
                }
                _battle.ConsumeReward(reward);
            }
            _savedRevision = _battle.Revision;
            return true;
        }
        catch (Exception error)
        {
            if (overflow != null)
                foreach (var coin in overflow)
                    try { if (coin != null) Pool.Despawn(coin.gameObject, true); }
                    catch (Exception cleanupError) { KingdomEnhancedPlugin.Instance?.LogSource.LogError(cleanupError); }
            Restore(global, raw, wallet, balance);
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(error);
            return false;
        }
    }
    private static void DropReward(Player player, int count, List<DroppableCurrency> spawned)
    {
        var layer = Managers.Inst?.world?.gameLayer;
        if (_root == null || layer == null) throw new InvalidOperationException("Underground reward scene unavailable");
        float x = Mathf.Clamp(player.transform.position.x, -75.5f, 75.5f);
        Vector3 origin = _root.transform.position;
        for (int i = 0; i < count; i++)
        {
            float spread = (i - (count - 1) * .5f) * .06f;
            var position = new Vector3(x + spread, _ground + .4f, _z);
            var coin = CurrencyType.Coins.SpawnCurrency(position, Quaternion.identity, layer);
            if (coin == null) throw new InvalidOperationException("Underground reward coin pool unavailable");
            spawned.Add(coin);
            coin.Drop(_root, new Vector2(spread, 1.5f), new Vector2(position.x - origin.x, position.y - origin.y),
                PickUpPolicy.Nobody, switchToAnyPlayer: true);
        }
    }
    internal static string Prompt(float x) => _battle?.Quote(x) is { } offer ? $"按 ↓ {offer.Label}（{offer.Cost} 币）" : null;
    internal static bool HasInteraction(float x) => _battle?.Quote(x) != null;
    internal static bool TryInteract(Player player, float x)
    {
        if (_root == null || !Bind() || _battle.Quote(x) is not { } offer) return false;
        if (UndergroundTravelRuntime.Frozen || player.wallet == null) return true;
        var wallet = player.wallet;
        if (wallet.Coins < offer.Cost) { UndergroundTravelRuntime.Feedback("金币不足"); return true; }
        var global = GlobalSaveData.loaded;
        if (!Flush(global) || !ReadDocument(global, out var doc, out string raw))
        { UndergroundTravelRuntime.Feedback("地下战役存档暂未就绪"); return true; }
        var next = _battle.Preview(offer);
        if (next == null) return false;
        int balance = wallet.Coins;
        try
        {
            string encoded = Encode(doc, next);
            wallet.RemoveCurrency(CurrencyType.Coins, offer.Cost);
            if (wallet.Coins != balance - offer.Cost) throw new InvalidOperationException("Underground debit mismatch");
            Write(global, encoded);
            _battle.Commit(offer, next); _savedRevision = _battle.Revision;
            UndergroundTravelRuntime.Feedback(offer.Label + " · 完成付款");
        }
        catch (Exception error)
        {
            Restore(global, raw, wallet, balance);
            UndergroundTravelRuntime.Feedback("地下战役付款失败");
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(error);
        }
        return true;
    }

    internal static void Tick(bool frozen)
    {
        if (_root == null || !Bind()) return;
        EnforcePlayerBounds(Managers.Inst?.kingdom, _battle.EffectiveCleared);
        var global = GlobalSaveData.loaded;
        if (!frozen && Flush(global))
        {
            _battle.Tick(Mathf.Clamp(Time.deltaTime, 0, .25f));
            if (Flush(global) && _battle.Emergency && Time.realtimeSinceStartup >= _retryReturn)
            {
                _retryReturn = Time.realtimeSinceStartup + 1;
                UndergroundTravelRuntime.RequestEmergencyReturn();
            }
        }
        Render();
    }

    private static void EnforcePlayerBounds(Kingdom kingdom, int cleared)
    {
        if (kingdom == null) return;
        ClampPlayer(kingdom.playerOne, cleared);
        if (Managers.IsP2Active) ClampPlayer(kingdom.playerTwo, cleared);
    }

    private static void ClampPlayer(Player player, int cleared)
    {
        if (player == null || !player.hasLocalAuthority) return;
        var pos = player.transform.position;
        float clamped = UndergroundCampaignPolicy.ClampPlayerX(pos.x, cleared);
        if (Mathf.Abs(clamped - pos.x) <= .0001f) return;
        player.transform.position = new Vector3(clamped, pos.y, pos.z);
        var mover = player.mover;
        if (mover != null && UndergroundCampaignPolicy.ShouldBlockPlayerWalk(clamped, Math.Sign(mover.transform.localScale.x), cleared))
            mover.SetSpeed(0f);
        var body = player.GetComponent<Rigidbody2D>();
        if (body != null) body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
    }

    private static Sprite[] Atlas(string name, bool underground, int w, int h, int columns = 1, int rows = 1, float px = .5f, float py = 0)
    {
        if (Sprites.TryGetValue(name, out var sprites)) return sprites;
        using var stream = typeof(UndergroundGameplayVisuals).Assembly.GetManifestResourceStream("KingdomEnhancedMod." + (underground ? "Underground." : "") + name + ".png");
        if (stream == null) throw new InvalidDataException(name);
        using var data = new MemoryStream(); stream.CopyTo(data);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        Textures.Add(texture);
        if (!ImageConversion.LoadImage(texture, data.ToArray(), true) || (w > 0 && (texture.width != w * columns || texture.height != h * rows))) throw new InvalidDataException(name);
        if (w == 0) { w = texture.width; h = texture.height; }
        sprites = new Sprite[columns * rows]; Sprites.Add(name, sprites);
        for (int i = 0; i < sprites.Length; i++) sprites[i] = Sprite.Create(texture, new Rect(i % columns * w, (rows - 1 - i / columns) * h, w, h), new Vector2(px, py), 32);
        return sprites;
    }
    private static Sprite Single(string name, int w = 0, int h = 0) => Atlas(name, true, w, h)[0];
    private static Sprite Pixel()
    {
        if (Sprites.TryGetValue("pixel", out var sprites)) return sprites[0];
        var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        Textures.Add(texture); texture.SetPixel(0, 0, Color.white); texture.Apply();
        var sprite = Sprite.Create(texture, new Rect(0, 0, 1, 1), new Vector2(.5f, 0), 32);
        Sprites.Add("pixel", new[] { sprite }); return sprite;
    }
    private static SpriteRenderer Paint(string key, Sprite sprite, float x, float y, float depth, bool flip, Color color)
    {
        Visible.Add(key);
        if (!Views.TryGetValue(key, out var view) || view == null)
        {
            var node = new GameObject("KEM Underground " + key); node.layer = _layer; node.transform.SetParent(_root.transform, false);
            view = node.AddComponent<SpriteRenderer>(); view.sortingLayerID = _sortingLayer; view.sortingOrder = _order;
            if (_material != null) view.sharedMaterial = _material;
            Views[key] = view;
        }
        view.enabled = true; view.sprite = sprite; view.flipX = flip; view.color = color;
        view.transform.position = new Vector3(x, _ground + y, _z + depth);
        view.transform.localScale = Vector3.one;
        return view;
    }
    private static void Rectangle(string key, float x, float y, float width, float height, Color color)
    {
        var view = Paint(key, Pixel(), x, y, -.035f, false, color);
        view.transform.localScale = new Vector3(width * 32, height * 32, 1);
    }
    private static void Health(string key, float x, float y, float hp, float max)
    {
        if (hp >= max || max <= 0) return;
        const float width = .85f;
        Rectangle(key + "bg", x, y, width, .065f, new Color(.17f, .1f, .12f));
        float fraction = Mathf.Clamp01(hp / max);
        if (fraction > 0) Rectangle(key, x - width * (1 - fraction) / 2, y, width * fraction, .065f, new Color(.35f, .86f, .35f));
    }
    private static void Render()
    {
        Visible.Clear(); var b = _battle; var s = b.State; float clock = b.Time;
        Color glow = b.Riot ? new Color(1, .5f + .4f * Mathf.Abs(Mathf.Sin(clock * 10)), .5f) : Color.white;
        Paint("station", Single(UndergroundCampaignPolicy.PowerStationAsset(s.Power), 128, s.Power == 1 ? 90 : 96), 0, 0, .02f, false, glow);
        Health("power", 0, s.Power == 1 ? 2.95f : 3.12f, b.PowerHealth, UndergroundCampaignPolicy.PowerHP[s.Power]);
        Paint("crateL", Single("supply_crate", 24, 20), -5.3f, 0, .035f, false, Color.white);
        Paint("crateR", Single("supply_crate", 24, 20), 5.3f, 0, .035f, true, Color.white);
        for (int i = 0; i < s.Walls.Length; i++) if (s.Walls[i] > 0)
        {
            float x = UndergroundCampaignPolicy.Walls[i]; int level = s.Walls[i];
            Paint("wall" + i, Single(UndergroundCampaignPolicy.BlastWallAsset(level), level == 1 ? 44 : 64, level == 1 ? 26 : level == 2 ? 58 : 62), x, 0, .02f, x < 0,
                b.WallHealth[i] <= 0 ? new Color(.35f, .35f, .35f) : level == 3 ? new Color(.9f, .96f + .04f * Mathf.Sin(clock * 8), 1) : Color.white);
            Health("wallhp" + i, x, level == 1 ? .95f : level == 2 ? 1.95f : 2.08f, b.WallHealth[i], UndergroundCampaignPolicy.WallHP[level]);
        }
        for (int i = 0; i < s.Turrets.Length; i++) if (s.Turrets[i] > 0)
        {
            float x = UndergroundCampaignPolicy.Turrets[i]; int tier = s.Turrets[i];
            Paint("turret" + i, Single(UndergroundCampaignPolicy.SentryTurretAsset(tier), tier >= 2 ? 48 : 44, tier >= 2 ? 40 : 36), x, 0, .025f, x < 0, b.TurretCooling[i] > 0 ? new Color(1, .45f, .3f) : Color.white);
        }
        for (int i = 0; i < UndergroundCampaignPolicy.Wrecks.Length; i++)
        {
            float x = UndergroundCampaignPolicy.Wrecks[i];
            if (!UndergroundCampaignPolicy.Has(b.EffectiveCleared, i))
            {
                Paint("wreck" + i, Single("metro_wreck_car"), x, 0, .04f, x < 0, Color.white);
                if (b.Cutting[i] > 0) Paint("cut" + i, Weld(clock), x - Math.Sign(x), .65f, -.025f, x < 0, Color.white);
            }
            else
            {
                Paint("rubble" + i, Single("tunnel_rubble_pile", 56, 34), x, 0, .045f, x < 0, Color.white);
                Paint("crateW" + i, Single("supply_crate", 24, 20), x - Math.Sign(x) * 1.4f, 0, .035f, x < 0, Color.white);
            }
        }
        for (int i = 0; i < UndergroundCampaignPolicy.Nests.Length; i++) if (b.NestHealth[i] > 0)
        {
            float x = UndergroundCampaignPolicy.Nests[i];
            Paint("nest" + i, Single(i % 3 == 2 ? "spore_hive_mother" : "spore_nest_outpost"), x, 0, .02f, x < 0, glow);
            Health("nesthp" + i, x, i % 3 == 2 ? 3.6f : 1.8f, b.NestHealth[i], UndergroundCampaignPolicy.NestHP[i]);
        }
        for (int i = 0; i < 2; i++) if (b.WireState[i] != MetroWireState.Absent)
        {
            int frame = b.WireState[i] == MetroWireState.Construction ? 0 : b.WireState[i] == MetroWireState.Intact ? 1 : 2;
            Paint("wire" + i, Atlas("MetroBarbedWireAtlas", false, 36, 18, 3)[frame], b.WireX[i], 0, .015f, i == 0, Color.white);
        }
        foreach (var a in b.Friends) RenderActor(a);
        foreach (var a in b.Enemies) RenderActor(a);
        for (int i = 0; i < b.Effects.Count; i++)
        {
            var e = b.Effects[i]; string key = "fx" + i;
            if (e.Kind == "shot" || e.Kind == "shot2") Rectangle(key, (e.X + e.Target) / 2, e.Kind == "shot2" ? .68f : .55f, Math.Max(.05f, Math.Abs(e.X - e.Target)), .03125f, new Color(1, .94f, .62f));
            else if (e.Kind == "arc") Paint(key, Weld(clock), e.X, .65f, -.04f, false, new Color(.3f, .9f, 1));
            else if (e.Kind == "burst") Paint(key, Single("boomer_burst0", 32, 32), e.X, 0, -.03f, e.X > 0, Color.white);
            else Rectangle(key, (e.X + e.Target) / 2, .04f, e.Kind == "fire" ? 5 : Math.Max(.6f, Math.Abs(e.X - e.Target)), .15f + .12f * Mathf.Abs(Mathf.Sin(clock * 18)), new Color(1, .35f, .04f, .8f));
        }
        // Retire actors and effects whose simulation identity has expired.
        var stale = new List<string>();
        foreach (var pair in Views) if (!Visible.Contains(pair.Key)) { if (pair.Value != null) Object.Destroy(pair.Value.gameObject); stale.Add(pair.Key); }
        foreach (string key in stale) Views.Remove(key);
    }
    private static Sprite Weld(float clock) => Atlas("MetroWeldingArcAtlas", false, 16, 16, 4)[(int)(clock * 12) % 4];
    private static void RenderActor(UndergroundBattleEngine.Actor a)
    {
        Sprite sprite; bool walking = a.Action == MetroAction.Walk, attacking = a.Action == MetroAction.Burst;
        int frame = (int)(a.ActionTime * 6) % 2;
        switch (a.Kind)
        {
            case UndergroundUnitKind.Trooper: case UndergroundUnitKind.Engineer:
                bool trooper = a.Kind == UndergroundUnitKind.Trooper; var role = trooper ? MetroRole.Trooper : MetroRole.Engineer;
                var timeline = MetroOutpostPolicy.Animation(role, a.Action) ?? MetroOutpostPolicy.Animation(role, MetroAction.Idle);
                sprite = Atlas(trooper ? "MetroAssaultTrooperAtlas" : "MetroFieldEngineerAtlas", false, 52, 52, 8, 6, trooper ? .2596f : .2981f, .2308f)[timeline.Frame(a.ActionTime)]; break;
            case UndergroundUnitKind.Flame: sprite = Single("flamethrower_" + (attacking ? "fire" + frame : walking ? "walk" + frame : "idle"), 32, 32); break;
            case UndergroundUnitKind.Railcar: sprite = Single(walking ? "armored_railcar_move" : "armored_railcar_idle", 96, 44); break;
            case UndergroundUnitKind.Crawler: sprite = Single("crawler_" + (attacking ? "attack0" : "walk" + frame), 28, 20); break;
            case UndergroundUnitKind.Boomer: sprite = Single("boomer_" + (attacking ? "burst0" : "walk" + frame), 32, 32); break;
            default: sprite = Single("brute_" + (attacking ? "slam" : "walk") + frame, 56, 48); break;
        }
        string key = "actor" + a.Id;
        Paint(key, sprite, a.X, 0, -.01f, a.Left, Color.white);
        Health(key + "hp", a.X, (sprite.rect.height - sprite.pivot.y) / 32 + .08f, a.HP, a.MaxHP);
        if (a.Action == MetroAction.Weld || a.Action == MetroAction.Pickaxe) Paint(key + "weld", Weld(a.ActionTime), a.X + (a.Left ? -.45f : .45f), .45f, -.03f, a.Left, Color.white);
    }
    private static void ClearBattle()
    {
        _battle = null; _global = _campaign = IntPtr.Zero; _guid = null; _savedRevision = -1; _retryReturn = 0;
        foreach (var view in Views.Values) if (view != null) Object.Destroy(view.gameObject);
        Views.Clear(); Visible.Clear();
    }
    internal static void Clear()
    {
        ClearBattle();
        if (_root != null) Object.Destroy(_root);
        foreach (var sprites in Sprites.Values) foreach (var sprite in sprites) if (sprite != null) Object.Destroy(sprite);
        foreach (var texture in Textures) if (texture != null) Object.Destroy(texture);
        Sprites.Clear(); Textures.Clear(); _root = null; _material = null;
    }
}
#endif

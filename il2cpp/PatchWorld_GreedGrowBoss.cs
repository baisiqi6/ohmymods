#if BIE || ANDROID
using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using static KingdomEnhancedMod.GreedGrowBossPolicy;

namespace KingdomEnhancedMod;

[HarmonyPatch(typeof(Damageable))]
internal static class PatchWorld_GreedGrowBoss
{
    private const string OverlayName = "KEM_GreedGrowOverlay";
    private const string AtlasResource = "KingdomEnhancedMod.GreedGrowBossAtlas.png";
    private const int PlayerOne = 0;
    private const int MaxPendingSends = 8;
    private const int MaxPendingReceives = 16;
    private const float SendTtl = 1f;
    private const float ReceiveTtl = 2f;
    private const float FlashDuration = 0.15f;

    private sealed class TransformEntry
    {
        internal Boss Boss;
        internal int DamageableId;
        internal sbyte FacingSign;
        internal StateMachine HostAi;
        internal GameObject Overlay;
        internal SpriteRenderer Renderer;
        internal Material NormalMaterial;
        internal readonly List<SpriteRenderer> Hidden = new();
        internal float Elapsed;
        internal float FlashRemaining;
    }

    private static readonly EvaluationTracker _tracker = new();
    private static readonly List<TransformEntry> _active = new(MaxConcurrentTransforms);
    private static readonly List<(TransformEntry Entry, double Expires)> _pendingSends = new(MaxPendingSends);
    private static readonly List<(int NetId, sbyte FacingSign, double Expires)> _pendingReceives = new(MaxPendingReceives);
    private static bool _atlasLoadAttempted;
    private static Texture2D _atlasTexture;
    private static Sprite[] _frames;
    private static Material _flashMaterial;

    static PatchWorld_GreedGrowBoss()
    {
        CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelEnemyEvents, ReceiveTransform, onSessionReset: ClearAll);
    }

    [HarmonyPatch(nameof(Damageable.ReceiveDamage), new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) })]
    [HarmonyPrefix, HarmonyPriority(Priority.VeryLow)]
    internal static bool ReceiveDamage_Prefix(Damageable __instance, int __0, GameObject __1)
    {
        if (__0 <= 0 || __instance == null) return true;

        try
        {
            if (_active.Count != 0) NotifyBossHit(__instance.GetInstanceID());
            if (!ModConfig.Enabled.Value || !ModConfig.GreedGrowBossEnabled.Value || !NetworkBigBoss.HasWorldAuth
                || __instance.invulnerable || !__instance.useHitPoints)
                return true;

            var target = __instance.gameObject;
            if (target == null || !target.activeInHierarchy) return true;
            var troll = target.GetComponent<Troll>();
            if (troll == null) return true;

            bool hasLoot = troll.loot != null || troll._hasPuzzleLoot;
#if KTC_GAME_248 || KTC_GAME_250
            hasLoot |= troll._hasPageLoot;
#endif
            var mask = troll._mask;
            bool hasMask = mask != null && mask.enabled && mask.gameObject != null && mask.gameObject.activeInHierarchy;
            bool playerControlled = troll.PlayerId != -1 || troll.GetCurrentController() != null;
            if (!CanEvaluateHit(__instance.hitPoints, __0, hasMask, troll.GetComponent<FriendlyTroll>() != null,
                    troll.shouldRetreat, __1 == target, PatchWorld_EnemyHealth.IsFatalDamageActive, hasLoot, _active.Count,
                    playerControlled)
                || !_tracker.TryMarkEvaluated(__instance.GetInstanceID()))
                return true;

            var managers = Managers.Inst;
            if (managers == null || managers.enemies == null || managers.director == null || managers.world == null)
                return true;
            float chance = ComputeChance(managers.director.CurrentDayForSpawning, ModConfig.GreedGrowBossStartDay.Value,
                ModConfig.GreedGrowBossMaxChancePercent.Value, managers.enemies.isRedMoon);
            if (chance <= 0f || UnityEngine.Random.value >= chance) return true;

            return !TryReplaceTroll(managers, troll, target);
        }
        catch (Exception ex)
        {
            LogFailure("ReceiveDamage", ex);
            return true;
        }
    }

    private static bool TryReplaceTroll(Managers managers, Troll troll, GameObject target)
    {
        var prefab = managers.enemies.GetPrefab(EnemyType.Boss);
        var gameLayer = managers.world.gameLayer;
        if (prefab == null || gameLayer == null || !EnsureAtlas()) return false;

        sbyte facingSign = Facing(troll.transform.localScale.x);
        Vector3 position = gameLayer.InverseTransformPoint(troll.transform.position);
        var spawned = Pool.Spawn(prefab, position, Quaternion.identity, gameLayer);
        if (spawned == null) return false;

        TransformEntry entry = null;
        try
        {
            var boss = spawned.GetComponent<Boss>();
            if (boss != null)
            {
                Vector3 scale = boss.transform.localScale;
                scale.x = Mathf.Abs(scale.x) * facingSign;
                boss.transform.localScale = scale;
                boss.waveID = troll.waveID;
                boss.waveType = troll.waveType;
                entry = BeginTransform(boss, facingSign, frozeHost: true);
            }
            if (entry != null)
            {
                troll.StopTrackingLoot();
                Pool.Despawn(target, syncDespawn: true);
                if (target != null && target.activeInHierarchy)
                {
                    EndTransform(_active.IndexOf(entry));
                    entry = null;
                }
            }
        }
        catch (Exception ex)
        {
            LogFailure("replace Troll", ex);
            if (target != null && target.activeInHierarchy && entry != null)
            {
                EndTransform(_active.IndexOf(entry));
                entry = null;
            }
        }

        if (entry == null)
        {
            Pool.Despawn(spawned.gameObject, syncDespawn: true);
            return false;
        }

        // The Troll has already retired. A transport failure must not replay its original hit.
        try
        {
            if (NetworkBigBoss.IsOnline && !TrySend(entry) && _pendingSends.Count < MaxPendingSends)
                _pendingSends.Add((entry, AndroidUnityCompat.UnscaledSeconds() + SendTtl));
        }
        catch (Exception ex) { LogFailure("send transform", ex); }
        return true;
    }

    private static TransformEntry BeginTransform(Boss boss, sbyte facingSign, bool frozeHost)
    {
        if (_active.Count >= MaxConcurrentTransforms || !IsLive(boss) || !EnsureAtlas()) return null;
        var damageable = boss.damageable;
        if (damageable == null) return null;
        int damageableId = damageable.GetInstanceID();
        if (FindTransform(damageableId) >= 0) return null;

        var entry = new TransformEntry { Boss = boss, DamageableId = damageableId, FacingSign = facingSign };
        _active.Add(entry);
        try
        {
            if (frozeHost)
            {
                // Boss.OnDisable deregisters it and unhooks damage/death, and OnEnable resets HP.
                // Give Update an idle machine while keeping the native Boss lifecycle active.
                var nativeAi = boss._fsm;
                if (nativeAi == null) throw new InvalidOperationException("Boss AI is not initialized.");
                var idleAi = new StateMachine(0, boss);
#if IL2CPP
                idleAi.AddState(0, nextState: new Il2CppSystem.Nullable<int>());
#else
                idleAi.AddState(0);
#endif
                entry.HostAi = nativeAi;
                boss._fsm = idleAi;
                var mover = boss._mover;
                if (mover == null) mover = boss.GetComponent<Mover>();
                if (mover != null) mover.Stop();
            }

            foreach (var renderer in boss.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (!AndroidUnityCompat.WouldRender(renderer) || renderer.gameObject.name == OverlayName) continue;
                entry.Hidden.Add(renderer);
                AndroidUnityCompat.Hide(renderer);
            }

            entry.Overlay = new GameObject(OverlayName);
            var overlay = entry.Overlay.transform;
            overlay.SetParent(boss.transform, false);
            overlay.localPosition = Vector3.zero;
            overlay.localRotation = Quaternion.identity;
            overlay.localScale = Vector3.one;
            entry.Renderer = entry.Overlay.AddComponent<SpriteRenderer>();
            var nativeRenderer = boss._spriteRenderer;
            if (nativeRenderer != null)
            {
                entry.Overlay.layer = nativeRenderer.gameObject.layer;
                entry.Renderer.sortingLayerID = nativeRenderer.sortingLayerID;
                entry.Renderer.sortingOrder = nativeRenderer.sortingOrder;
                var baseMaterial = PatchWorld_GreedHurler.ResolveSharedMaterial(nativeRenderer);
                if (baseMaterial != null) entry.Renderer.sharedMaterial = baseMaterial;
            }
            entry.NormalMaterial = entry.Renderer.sharedMaterial;
            if (_flashMaterial == null)
            {
                var source = entry.NormalMaterial ?? nativeRenderer?.sharedMaterial;
                if (source != null && source.HasProperty("_Overlay"))
                {
                    _flashMaterial = new Material(source) { hideFlags = HideFlags.DontUnloadUnusedAsset };
                    _flashMaterial.SetColor("_Overlay", Color.white);
                    if (_flashMaterial.HasProperty("_Flash")) _flashMaterial.SetFloat("_Flash", 1f);
                }
            }

            UpdateOverlay(entry, 0);
            return entry;
        }
        catch (Exception ex)
        {
            EndTransform(_active.IndexOf(entry));
            LogFailure("begin transform", ex);
            return null;
        }
    }

    internal static void NotifyBossHit(int damageableId)
    {
        int index = FindTransform(damageableId);
        if (index >= 0) _active[index].FlashRemaining = FlashDuration;
    }

    private static int FindTransform(int damageableId)
    {
        for (int i = 0; i < _active.Count; i++)
            if (_active[i].DamageableId == damageableId) return i;
        return -1;
    }

    internal static void ResetDamageable(Damageable damageable)
    {
        if (damageable == null) return;
        int id = damageable.GetInstanceID();
        _tracker.Reset(id);
        int index = FindTransform(id);
        if (index >= 0) EndTransform(index);
    }

    internal static void ResetEnemy(Enemy enemy, Damageable damageable)
    {
        // Native spawn may assign its new netID before AddEnemy. Leave early packets for the
        // new lifetime in the receive table; EndTransform removes sends belonging to the old one.
        if (enemy != null) ResetDamageable(damageable);
    }

    internal static void ClearAll()
    {
        for (int i = _active.Count - 1; i >= 0; i--) EndTransform(i);
        _pendingSends.Clear();
        _pendingReceives.Clear();
        _tracker.Clear();
    }

    private static void EndTransform(int index)
    {
        var entry = _active[index];
        _active.RemoveAt(index);
        _pendingSends.RemoveAll(pending => pending.Entry == entry);
        if (entry.HostAi != null && entry.Boss != null) entry.Boss._fsm = entry.HostAi;
        if (entry.Overlay != null)
        {
            entry.Overlay.SetActive(false);
            UnityEngine.Object.Destroy(entry.Overlay);
        }
        foreach (var renderer in entry.Hidden)
        {
            if (renderer == null) continue;
            try { AndroidUnityCompat.Show(renderer); }
            catch (Exception ex) { LogFailure("restore renderer", ex); }
        }
    }

    internal static void Tick()
    {
        if (_active.Count == 0 && _pendingReceives.Count == 0) return;
        float delta = Time.deltaTime;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var entry = _active[i];
            entry.Elapsed += delta;
            int frame = ComputeFrameIndex(entry.Elapsed);
            if (frame < 0 || !IsLive(entry.Boss) || entry.Renderer == null)
            {
                EndTransform(i);
                continue;
            }
            UpdateOverlay(entry, frame);
            entry.FlashRemaining = Mathf.Max(0f, entry.FlashRemaining - delta);
        }

        if (_pendingSends.Count == 0 && _pendingReceives.Count == 0) return;
        double now = AndroidUnityCompat.UnscaledSeconds();
        for (int i = _pendingSends.Count - 1; i >= 0; i--)
        {
            var pending = _pendingSends[i];
            if (now >= pending.Expires || TrySend(pending.Entry)) _pendingSends.RemoveAt(i);
        }
        for (int i = _pendingReceives.Count - 1; i >= 0; i--)
        {
            var pending = _pendingReceives[i];
            if (now >= pending.Expires || TryMatch(pending.NetId, pending.FacingSign)) _pendingReceives.RemoveAt(i);
        }
    }

    private static void UpdateOverlay(TransformEntry entry, int frame)
    {
        var renderer = entry.Renderer;
        renderer.sprite = _frames[frame];
        renderer.flipX = Facing(entry.Boss.transform.localScale.x) != entry.FacingSign;
        bool flash = entry.FlashRemaining > 0f;
        renderer.sharedMaterial = flash && _flashMaterial != null ? _flashMaterial : entry.NormalMaterial;
        renderer.color = flash && _flashMaterial == null ? new Color(1f, 0.85f, 0.55f) : Color.white;
    }

    private static bool TrySend(TransformEntry entry)
    {
        if (!NetworkBigBoss.IsOnline || !NetworkBigBoss.HasWorldAuth) return false;
        var header = entry.Boss.parentHeaderRef;
        int netId = header != null ? header.netID : 0;
        Span<byte> payload = stackalloc byte[WireBytes];
        return TryEncodeTransform(payload, netId, entry.FacingSign)
            && CoopRpcTransport.Enqueue(PlayerOne, CoopRpcTransport.ChannelEnemyEvents, WireKindTransform, payload);
    }

    private static void ReceiveTransform(int playerId, int generation, byte kind, ReadOnlySpan<byte> payload)
    {
        if (playerId != PlayerOne || !NetworkBigBoss.IsOnline || NetworkBigBoss.HasWorldAuth || kind != WireKindTransform
            || !TryDecodeTransform(payload, out int netId, out sbyte facingSign))
            return;

        foreach (var pending in _pendingReceives)
            if (pending.NetId == netId) return;
        if (!TryMatch(netId, facingSign) && _pendingReceives.Count < MaxPendingReceives)
            _pendingReceives.Add((netId, facingSign, AndroidUnityCompat.UnscaledSeconds() + ReceiveTtl));
    }

    private static bool TryMatch(int netId, sbyte facingSign)
    {
        if (netId is < 1 or > short.MaxValue || !NetworkBigBoss.IsOnline || NetworkBigBoss.HasWorldAuth) return false;
        var postbox = NetworkPostbox.Instance;
        if (postbox == null) return false;
        var target = postbox.GetObjectFromID((short)netId, CRPCType.Dynamic);
        if (target == null || !target.activeInHierarchy) return false;
        var boss = target.GetComponent<Boss>();
        if (IsLive(boss)) BeginTransform(boss, facingSign, frozeHost: false);
        return true;
    }

    private static bool IsLive(Boss boss)
        => boss != null && boss.gameObject != null && boss.gameObject.activeInHierarchy
            && (boss.damageable == null || boss.damageable.hitPoints > 0);

    private static sbyte Facing(float scaleX) => scaleX < 0f ? (sbyte)-1 : (sbyte)1;

    private static bool EnsureAtlas()
    {
        if (_atlasLoadAttempted) return _atlasTexture != null && _frames != null;
        _atlasLoadAttempted = true;
        Texture2D texture = null;
        var frames = new Sprite[FrameCount];
        try
        {
            using var stream = typeof(PatchWorld_GreedGrowBoss).Assembly.GetManifestResourceStream(AtlasResource);
            if (stream == null) throw new InvalidDataException("Missing " + AtlasResource);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            if (!ImageConversion.LoadImage(texture, buffer.ToArray(), false) || texture.width != 528 || texture.height != 204)
                throw new InvalidDataException("GreedGrowBoss atlas must be 528×204.");
            for (int i = 0; i < frames.Length; i++)
            {
                var rect = new Rect(i % 6 * 88, (2 - i / 6) * 68, 88, 68);
                frames[i] = Sprite.Create(texture, rect, new Vector2(0.5f, 0f), 32f, 0u, SpriteMeshType.FullRect);
                if (frames[i] == null) throw new InvalidDataException("Could not create GreedGrowBoss frame " + i);
            }
            _atlasTexture = texture;
            _frames = frames;
            return true;
        }
        catch (Exception ex)
        {
            foreach (var frame in frames)
                if (frame != null) UnityEngine.Object.Destroy(frame);
            if (texture != null) UnityEngine.Object.Destroy(texture);
            LogFailure("load atlas", ex);
            return false;
        }
    }

    private static void LogFailure(string operation, Exception ex)
        => KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[GreedGrowBoss] " + operation + ": " + ex.Message);
}
#endif

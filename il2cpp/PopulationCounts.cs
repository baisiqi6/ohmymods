using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Read-only current-world roster cache. No scene scans, subscriptions, or gameplay writes.</summary>
internal static class PopulationCounts
{
    internal const int WorkerRole = 0, ArcherRole = 1, FarmerRole = 2, PikemanRole = 3;
    internal const int NinjaRole = 4, BerserkerRole = 5, PeasantRole = 6, BeggarRole = 7;
    internal const int MusketeerRole = 8, FollowerRole = 9, SquireRole = 10, CrossbowmanRole = 11, HeavyShieldRole = 12;
    internal const int JavelinThrowerRole = 13;
    internal const int BerserkerLeaderRole = 14;
    internal const int RoleCount = 15, KnightRole = 15, StyleCount = 6;
    private const int MaxFailures = 3, DelayedRebuilds = 2;

    private sealed class Entry
    {
        internal Character Character;
        internal GameObject Object;
        internal Damageable Damageable;
        internal Knight Knight;
        internal Archer Archer;
        internal Berserker Berserker;
        internal IntPtr CharacterPtr, ObjectPtr;
#if IL2CPP
        internal Transform Transform;
        internal IntPtr ObjectEnginePtr;
#endif
        internal int ObjectId, Role;
    }

    private static readonly List<Entry> Entries = new();
    private static readonly HashSet<IntPtr> CharacterPointers = new(), ObjectPointers = new();
    private static readonly int[] Roles = new int[RoleCount], Styles = new int[StyleCount];
    private static readonly int[] SampledRoles = new int[RoleCount], SampledStyles = new int[StyleCount];
    private static IntPtr _kingdom, _world, _layer;
    private static int _scene;
    private static bool _hasContext, _dirty = true, _rebuild, _latched, _faultLogged;
    private static int _remainingRebuilds, _failures;
    private static float _nextRead, _retryAfter;
    internal static bool Ready { get; private set; }
    internal static bool ClientUnavailable { get; private set; }
    internal static long Version { get; private set; }
    internal static int Knights { get; private set; }
    internal static int UnknownKnights { get; private set; }
    internal static int Role(int index) => Ready && (uint)index < RoleCount ? Roles[index] : 0;
    internal static int Style(int index) => Ready && (uint)index < StyleCount ? Styles[index] : 0;

    // Existing Add/Remove hooks call this even when automatic restocking is disabled.
    // Never touch a native object or logger in the hook; multiple events collapse into one rebuild.
    internal static void NotifyRosterChanged() => _dirty = true;

    internal static void Reset()
    {
        ResetContext();
        PublishUnavailable(client: false);
    }

    private static void ResetContext()
    {
        Entries.Clear(); CharacterPointers.Clear(); ObjectPointers.Clear();
        _hasContext = _rebuild = _latched = false;
        _dirty = true;
        _kingdom = _world = _layer = IntPtr.Zero;
        _scene = _remainingRebuilds = _failures = 0;
        _nextRead = _retryAfter = 0;
    }

    private static void PublishUnavailable(bool client)
    {
        if (!Ready && ClientUnavailable == client) return;
        Array.Clear(Roles, 0, Roles.Length); Array.Clear(Styles, 0, Styles.Length);
        Knights = UnknownKnights = 0;
        Ready = false;
        ClientUnavailable = client;
        Version++;
    }

    internal static bool Refresh(Managers managers, bool enabled, float now)
    {
        if (!enabled)
        {
            if (_hasContext || Ready || Entries.Count != 0) Reset();
            return false;
        }
        // This also throttles failures while obtaining the native context itself.
        if (now < _retryAfter) return false;
        try
        {
#if BIE && IL2CPP && !ANDROID
            bool observed = FrameWorldContext.Uses(managers);
            Kingdom kingdom = observed ? FrameWorldContext.Kingdom : Il2CppFastRead.IsLive(managers) ? managers.kingdom : null;
            World world = observed ? FrameWorldContext.World : Il2CppFastRead.IsLive(managers) ? managers.world : null;
            Game game = observed ? FrameWorldContext.Game : Il2CppFastRead.IsLive(managers) ? managers.game : null;
            Transform layer = observed ? FrameWorldContext.Layer : Il2CppFastRead.IsLive(world) ? world.gameLayer : null;
            if (!Il2CppFastRead.IsLive(kingdom) || !Il2CppFastRead.IsLive(world) || !Il2CppFastRead.IsLive(game) || !Il2CppFastRead.IsLive(layer))
#elif IL2CPP
            Kingdom kingdom = Il2CppFastRead.IsLive(managers) ? managers.kingdom : null;
            World world = Il2CppFastRead.IsLive(managers) ? managers.world : null;
            Game game = Il2CppFastRead.IsLive(managers) ? managers.game : null;
            Transform layer = Il2CppFastRead.IsLive(world) ? world.gameLayer : null;
            if (!Il2CppFastRead.IsLive(kingdom) || !Il2CppFastRead.IsLive(world) || !Il2CppFastRead.IsLive(game) || !Il2CppFastRead.IsLive(layer))
#else
            Kingdom kingdom = managers != null ? managers.kingdom : null;
            World world = managers != null ? managers.world : null;
            Game game = managers != null ? managers.game : null;
            Transform layer = world != null ? world.gameLayer : null;
            if (kingdom == null || world == null || game == null || layer == null)
#endif
            { ClearUnavailableContext(); return false; }

            IntPtr kingdomPtr = kingdom.Pointer, worldPtr = world.Pointer, layerPtr = layer.Pointer;
#if BIE && IL2CPP && !ANDROID
            int scene = observed ? FrameWorldContext.SceneHandle(layer)
                : FrameWorldContext.LiveSceneHandle(layer);
#elif IL2CPP
            int scene = Il2CppFastRead.SceneHandle(layer.gameObject);
#else
            int scene = layer.gameObject.scene.handle;
#endif
            bool sameContext = _hasContext && kingdomPtr == _kingdom && worldPtr == _world
                && layerPtr == _layer && scene == _scene;
#if BIE && IL2CPP && !ANDROID
            Game.State state = observed ? FrameWorldContext.State : Il2CppFastRead.GameState(game);
#elif IL2CPP
            Game.State state = Il2CppFastRead.GameState(game);
#else
            Game.State state = game.state;
#endif
            bool pausedInKnownWorld = state == Game.State.Menu && sameContext;
            if (state != Game.State.Playing && state != Game.State.NetworkClientPlaying && !pausedInKnownWorld)
            { ClearUnavailableContext(); return false; }

            if (!sameContext)
            {
                ResetContext();
                _hasContext = true;
                _kingdom = kingdomPtr; _world = worldPtr; _layer = layerPtr; _scene = scene;
                _remainingRebuilds = DelayedRebuilds;
            }
            // Native Character.OnEnable registers the kingdom roster only with world authority.
            // A client's empty/incomplete roster is not a trustworthy zero population.
#if BIE && IL2CPP && !ANDROID
            if (!(observed ? FrameWorldContext.HasWorldAuth : Il2CppFastRead.HasWorldAuth()))
#elif IL2CPP
            if (!Il2CppFastRead.HasWorldAuth())
#else
            if (!NetworkBigBoss.HasWorldAuth)
#endif
            {
                if (!ClientUnavailable)
                {
                    Entries.Clear(); CharacterPointers.Clear(); ObjectPointers.Clear();
                    PublishUnavailable(client: true);
                }
                return false;
            }
            if (ClientUnavailable)
            {
                _dirty = true;
                _nextRead = _retryAfter = 0;
            }
            if (_dirty)
            {
                _dirty = false;
                _rebuild = true;
                _failures = 0;
                _latched = false;
                // Keep the last complete snapshot until sampling; Add/Remove bursts must not flicker the HUD.
            }
            if (_latched || now < _nextRead) return Ready;
            _nextRead = now + 1f;
            if (_rebuild)
            {
                Rebuild(kingdom);
                _rebuild = _remainingRebuilds > 0;
                if (_remainingRebuilds > 0) _remainingRebuilds--;
            }
            Sample(layer);
            _failures = 0;
            return true;
        }
        catch (Exception ex)
        {
            // Hide invalid/partial data; at most three attempts per incident, one second apart.
            PublishUnavailable(client: false);
            _rebuild = true;
            _nextRead = now + 1f;
            _retryAfter = _nextRead;
            if (++_failures >= MaxFailures) _latched = true;
            if (!_faultLogged)
            {
                _faultLogged = true;
                try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[PopulationHUD] counts unavailable: " + ex.GetType().Name); }
                catch { }
            }
            return false;
        }
    }

    private static void ClearUnavailableContext()
    {
        if (_hasContext || Ready || Entries.Count != 0) Reset();
    }

    private static void Rebuild(Kingdom kingdom)
    {
        if (kingdom._characters == null) throw new InvalidOperationException("Population roster is not ready");
        Entries.Clear(); CharacterPointers.Clear(); ObjectPointers.Clear();
        foreach (Character character in kingdom._characters)
        {
            if (character == null) continue;
            IntPtr pointer = character.Pointer;
            if (pointer == IntPtr.Zero || !CharacterPointers.Add(pointer)) continue;
            GameObject go = character.gameObject;
            if (go == null) continue; // AddCharacter may precede full pool attachment; delayed seeds retry.
            IntPtr objectPtr = go.Pointer;
            if (objectPtr == IntPtr.Zero || !ObjectPointers.Add(objectPtr)) continue;
            int role = Classify(go, out Knight knight, out Archer archer, out Berserker berserker);
            if (role < 0) continue; // Unknown NPCs never become unemployed villagers by default.
            Damageable damageable = character._damageable;
            if (damageable == null) damageable = go.GetComponent<Damageable>();
            Entries.Add(new Entry
            {
                Character = character, Object = go, Damageable = damageable, Knight = knight,
                Archer = archer, Berserker = berserker,
                CharacterPtr = pointer, ObjectPtr = objectPtr,
#if IL2CPP
                Transform = go.transform, ObjectEnginePtr = go.m_CachedPtr,
                ObjectId = go.m_CachedPtr == IntPtr.Zero ? go.GetInstanceID() : 0, Role = role
#else
                ObjectId = go.GetInstanceID(), Role = role
#endif
            });
        }
    }

    private static int Classify(GameObject go, out Knight knight, out Archer archer, out Berserker berserker)
    {
        knight = null;
        archer = null;
        berserker = null;
        // Native profession tags identify the component to check. Older builds need no Javelin interop type.
        string tag = go.tag;
        switch (tag)
        {
            case "Knight":
            case "Squire":
                knight = go.GetComponent<Knight>();
                if (knight != null) return tag == "Squire" ? SquireRole : KnightRole;
                break;
            case "JavelinThrower":
                archer = go.GetComponent<Archer>();
                return archer != null ? ArcherRole : JavelinThrowerRole;
            case "BerserkerLeader":
                berserker = go.GetComponent<Berserker>();
                if (berserker != null) return BerserkerLeaderRole;
                break;
            case "Berserker":
                berserker = go.GetComponent<Berserker>();
                if (berserker != null) return berserker.isLeader ? BerserkerLeaderRole : BerserkerRole;
                break;
            case "Ninja" when go.GetComponent<Ninja>() != null: return NinjaRole;
            case "Pikeman" when go.GetComponent<Pikeman>() != null: return PikemanRole;
            case "Farmer" when go.GetComponent<Farmer>() != null: return FarmerRole;
            case "Archer":
                archer = go.GetComponent<Archer>();
                if (archer != null) return ArcherRole;
                break;
            case "Worker" when go.GetComponent<Worker>() != null: return WorkerRole;
            case "Beggar" when go.GetComponent<Beggar>() != null: return BeggarRole;
            case "Peasant" when go.GetComponent<Peasant>() != null: return PeasantRole;
        }

        knight = go.GetComponent<Knight>();
        // 2026-09-24 对账修正（用户裁定：侍从只有一种，独立一行计数）：侍从（tag "Squire"）
        // 也带 Knight 组件——此前被数进骑士行且永远进"待识别"（按设计不上风格），造成
        // HUD 12/待识别1 vs 面板 11/0 的假性不一致。归入独立"侍从"行。
        if (knight != null) return knight.tag == "Squire" ? SquireRole : KnightRole;
        berserker = go.GetComponent<Berserker>();
        if (berserker != null) return berserker.isLeader || tag == "BerserkerLeader" ? BerserkerLeaderRole : BerserkerRole;
        if (go.GetComponent<Ninja>() != null) return NinjaRole;
        if (go.GetComponent<Pikeman>() != null) return PikemanRole;
        if (go.GetComponent<Farmer>() != null) return FarmerRole;
        archer = go.GetComponent<Archer>();
        if (archer != null) return ArcherRole;
        if (go.GetComponent<Worker>() != null) return WorkerRole;
        if (go.GetComponent<Beggar>() != null) return BeggarRole;
        if (go.GetComponent<Peasant>() != null) return PeasantRole;
        return -1;
    }

    private static void Sample(Transform layer)
    {
        Array.Clear(SampledRoles, 0, SampledRoles.Length); Array.Clear(SampledStyles, 0, SampledStyles.Length);
        int knights = 0, unknownKnights = 0;
        foreach (Entry entry in Entries)
        {
            Character character = entry.Character;
            GameObject go = entry.Object;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(character) || !Il2CppFastRead.IsLive(go) || character.Pointer != entry.CharacterPtr
                || go.Pointer != entry.ObjectPtr
                || (entry.ObjectEnginePtr != IntPtr.Zero
                    ? go.m_CachedPtr != entry.ObjectEnginePtr : go.GetInstanceID() != entry.ObjectId)) continue;
            if (!Il2CppFastRead.ActiveInHierarchy(go) || Il2CppFastRead.SceneHandle(go) != _scene
                || !Il2CppFastRead.TransformIsChildOf(entry.Transform, layer)) continue;
#else
            if (character == null || go == null || character.Pointer != entry.CharacterPtr
                || go.Pointer != entry.ObjectPtr || go.GetInstanceID() != entry.ObjectId) continue;
            if (!go.activeInHierarchy || go.scene.handle != _scene || !go.transform.IsChildOf(layer)) continue;
#endif
            // Missing liveness data must not turn an incompletely initialized profession into a false zero.
#if IL2CPP
            if (!Il2CppFastRead.IsLive(entry.Damageable)) throw new InvalidOperationException("Population damageable is not ready");
            if (Il2CppFastRead.DamageableIsDead(entry.Damageable)) continue;
#else
            if (entry.Damageable == null) throw new InvalidOperationException("Population damageable is not ready");
            if (entry.Damageable.isDead) continue;
#endif
            if (entry.Role != KnightRole)
            {
                // AddCharacter can precede promotion/load identity binding. Recheck the cached
                // Archer at the existing sample cadence, including when the shop is disabled.
                // IsUnit exposes only confirmed current-world, offline authority identities.
                int role = entry.Role;
                if (role == ArcherRole)
                {
                    // 随从拆分（2026-09-23 用户需求）：弓箭手计数只含自由弓箭手，挂了骑士的
                    // 随从单独成行，玩家可精确知道剩余可支配弓箭手。火枪手身份优先（两者实际
                    // 互斥：火枪手 IsAvailableForJob 已排除骑士队，此处只是防御性定序）。
                    if (HeavyShieldIdentity.IsKnownCareerRoot(go)) role = HeavyShieldRole;
                    else if (MusketeerIdentity.IsUnit(entry.Archer)) role = MusketeerRole;
#if IL2CPP
                    else if (Il2CppFastRead.IsLive(entry.Archer) && Il2CppFastRead.IsLive(entry.Archer._knight)) role = FollowerRole;
                    else if (Il2CppFastRead.IsLive(entry.Archer) && (Il2CppFastRead.ArcherInGuardSlot(entry.Archer)
                        || Il2CppFastRead.IsLive(entry.Archer._guardSlot))) continue;
#else
                    else if (entry.Archer != null && entry.Archer._knight != null) role = FollowerRole;
                    else if (entry.Archer != null && (entry.Archer.inGuardSlot || entry.Archer._guardSlot != null)) continue;
#endif
                    // 弩手拆行（2026-09-24 用户需求）：自由弓箭手里的弩手单独计数，玩家可
                    // 区分猎人与弩手（也服务于夜间箭道上墙问题的现场分辨）。随从弩手仍计入
                    // 骑士随从行，保持该行语义不变。
                    else if (PatchRoles_Crossbowman.IsCrossbowman(entry.Archer)) role = CrossbowmanRole;
                }
#if IL2CPP
                else if (role == BerserkerRole && Il2CppFastRead.IsLive(entry.Berserker) && entry.Berserker.isLeader)
#else
                else if (role == BerserkerRole && entry.Berserker != null && entry.Berserker.isLeader)
#endif
                    role = BerserkerLeaderRole;
                SampledRoles[role]++;
                continue;
            }
            knights++;
#if IL2CPP
            if (Il2CppFastRead.IsLive(entry.Knight) && PatchRoles_KnightStyle.TryGetResolvedStyleIndex(entry.Knight, out int style)
#else
            if (entry.Knight != null && PatchRoles_KnightStyle.TryGetResolvedStyleIndex(entry.Knight, out int style)
#endif
                && (uint)style < StyleCount) SampledStyles[style]++;
            else unknownKnights++;
        }
        if (Ready && !ClientUnavailable && knights == Knights && unknownKnights == UnknownKnights
            && SampledRoles.AsSpan().SequenceEqual(Roles) && SampledStyles.AsSpan().SequenceEqual(Styles)) return;

        SampledRoles.CopyTo(Roles, 0);
        SampledStyles.CopyTo(Styles, 0);
        Knights = knights;
        UnknownKnights = unknownKnights;
        Ready = true;
        ClientUnavailable = false;
        Version++;
    }
}

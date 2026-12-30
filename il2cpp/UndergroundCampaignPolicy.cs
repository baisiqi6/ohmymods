#if BIE6 && !ANDROID
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal enum UndergroundPurchase { Trooper, Engineer, Power, Flame, Railcar, Clear, Wall, Turret }
internal enum UndergroundUnitKind { Trooper, Engineer, Flame, Railcar, Crawler, Boomer, Brute }

internal static class UndergroundCampaignPolicy
{
    internal readonly record struct Node(UndergroundPurchase Kind, int Index, float X, float Radius);
    internal static readonly float[] Walls = { -14, -36, -56, 14, 36, 56 };
    internal static readonly float[] Turrets = { -16, -38, 16, 38 };
    internal static readonly float[] Wrecks = { -22, -48, 22, 48 };
    internal static readonly float[] Nests = { -42, -62, -74, 42, 62, 74 };
    internal static readonly int[] PowerHP = { 0, 120, 200, 320 };
    internal static readonly int[] WallHP = { 0, 80, 160, 280 };
    internal static readonly int[] NestHP = { 180, 260, 500, 180, 260, 500 };
    internal const int TerminalMask = (1 << 2) | (1 << 5);
    internal static readonly Node[] Nodes = BuildNodes();

    private static Node[] BuildNodes()
    {
        var nodes = new List<Node> { new(UndergroundPurchase.Trooper, 0, -4.2f, 1),
            new(UndergroundPurchase.Engineer, 0, -6.4f, 1), new(UndergroundPurchase.Power, 0, 4.2f, 1),
            new(UndergroundPurchase.Flame, 0, 6.4f, 1), new(UndergroundPurchase.Railcar, 0, 8.8f, 1) };
        for (int i = 0; i < Wrecks.Length; i++) nodes.Add(new(UndergroundPurchase.Clear, i, Wrecks[i] - Math.Sign(Wrecks[i]) * 1.8f, 1.2f));
        for (int i = 0; i < Walls.Length; i++) nodes.Add(new(UndergroundPurchase.Wall, i, Walls[i] - Math.Sign(Walls[i]), 1.1f));
        for (int i = 0; i < Turrets.Length; i++) nodes.Add(new(UndergroundPurchase.Turret, i, Turrets[i] + Math.Sign(Turrets[i]) * .8f, 1.1f));
        return nodes.ToArray();
    }

    internal static Node? Resolve(float x)
    {
        if (!float.IsFinite(x) || UndergroundMetroPolicy.IsNearReturnDoor(x)) return null;
        Node? nearest = null;
        float best = float.MaxValue;
        foreach (var node in Nodes)
        {
            float distance = Math.Abs(x - node.X);
            if (distance <= node.Radius && distance < best) { nearest = node; best = distance; }
        }
        return nearest;
    }

    internal static bool Has(int mask, int index) => (mask & (1 << index)) != 0;
    internal static int Cap(int power, int role) => role switch { 0 => power == 1 ? 3 : 4, 1 => power == 1 ? 1 : 2, 2 => power == 3 ? 2 : 0, _ => 0 };
    internal static string PowerStationAsset(int level) => level switch { 2 => "central_power_station_lv2", 3 => "central_power_station_lv3", _ => "central_power_station" };
    internal static string BlastWallAsset(int level) => level switch { 2 => "blast_wall_lv2", 3 => "blast_wall_lv3", _ => "blast_wall_lv1" };
    internal static string SentryTurretAsset(int tier) => tier >= 2 ? "sentry_turret_t2" : "sentry_turret_t1";
    internal static bool ZoneOpen(int mask, int wing, int zone) => zone == 0 || Has(mask, wing * 2) && (zone == 1 || Has(mask, wing * 2 + 1));
    internal static bool ShouldBlockPlayerWalk(float x, int moveDir, int effectiveCleared)
    {
        if (UndergroundMetroPolicy.ShouldBlockWalk(x, moveDir)) return true;
        if (moveDir == 0) return false;
        int wing = moveDir < 0 ? 0 : 1;
        float limit = !Has(effectiveCleared, wing * 2) ? 20.8f : !Has(effectiveCleared, wing * 2 + 1) ? 46.8f : UndergroundMetroPolicy.WalkClampX;
        return wing == 0 ? x <= -limit : x >= limit;
    }
    internal static float ClampPlayerX(float x, int effectiveCleared)
    {
        float left = !Has(effectiveCleared, 0) ? 20.8f : !Has(effectiveCleared, 1) ? 46.8f : UndergroundMetroPolicy.WalkClampX;
        float right = !Has(effectiveCleared, 2) ? 20.8f : !Has(effectiveCleared, 3) ? 46.8f : UndergroundMetroPolicy.WalkClampX;
        return Math.Clamp(x, -left, right);
    }
    internal static int RewardCredit(int reward, int balance, int capacity) => (int)Math.Clamp((long)capacity - balance, 0, Math.Max(0, reward));
    internal static int CountBits(int mask) { int count = 0; while (mask != 0) { count += mask & 1; mask >>= 1; } return count; }
}

// Only the strategic checkpoint is serialized. HP, positions, animation and wave actors are visit-local.
internal sealed class UndergroundCampaignState
{
    internal int Power = 1, Cleared, Destroyed, Waves;
    internal int[] Walls = { 1, 0, 0, 1, 0, 0 }, Turrets = new int[4], Units = { 1, 1, 0, 1, 1, 0 };
    internal bool Railcar, Victory;
    internal UndergroundCampaignState Copy() => new() { Power = Power, Cleared = Cleared, Destroyed = Destroyed, Waves = Waves,
        Walls = (int[])Walls.Clone(), Turrets = (int[])Turrets.Clone(), Units = (int[])Units.Clone(), Railcar = Railcar, Victory = Victory };
}

internal sealed class UndergroundStateStoreDocument
{
    internal const string Key = "KEM.Underground.State.v1";
    internal const int MaxCampaigns = 32, MaxBytes = 8192;
    private readonly List<KeyValuePair<string, UndergroundCampaignState>> _entries = new();
    private static string Normalize(string guid) => guid?.Length == 36 && Guid.TryParseExact(guid, "D", out var id) && id != Guid.Empty ? id.ToString("D") : null;

    internal UndergroundCampaignState GetOrDefault(string guid)
    {
        string key = Normalize(guid);
        if (key != null)
            foreach (var entry in _entries) if (entry.Key == key) return entry.Value.Copy();
        return new UndergroundCampaignState();
    }
    internal void Set(string guid, UndergroundCampaignState state)
    {
        string key = Normalize(guid);
        if (key == null || !Valid(state)) throw new ArgumentException("Invalid underground campaign checkpoint");
        _entries.RemoveAll(entry => entry.Key == key);
        if (_entries.Count == MaxCampaigns) _entries.RemoveAt(0);
        _entries.Add(new KeyValuePair<string, UndergroundCampaignState>(key, state.Copy()));
    }
    internal string Encode()
    {
        var entries = new Dictionary<string, object>();
        foreach (var pair in _entries)
        {
            var s = pair.Value;
            entries.Add(pair.Key, new { p = s.Power, c = s.Cleared, n = s.Destroyed, w = s.Walls, t = s.Turrets,
                u = s.Units, r = s.Railcar ? 1 : 0, b = s.Waves, v = s.Victory ? 1 : 0 });
        }
        string json = JsonSerializer.Serialize(entries);
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new InvalidOperationException("Underground campaign document too large");
        return json;
    }
    internal static bool TryDecode(string json, out UndergroundStateStoreDocument document)
    {
        document = null;
        if (string.IsNullOrEmpty(json) || Encoding.UTF8.GetByteCount(json) > MaxBytes) return false;
        try
        {
            using var parsed = JsonDocument.Parse(json);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object) return false;
            var result = new UndergroundStateStoreDocument();
            foreach (var entry in parsed.RootElement.EnumerateObject())
            {
                string key = Normalize(entry.Name);
                if (key == null || result._entries.Exists(existing => existing.Key == key) || result._entries.Count == MaxCampaigns || entry.Value.ValueKind != JsonValueKind.Object) return false;
                var s = new UndergroundCampaignState();
                var fields = new HashSet<string>();
                foreach (var field in entry.Value.EnumerateObject())
                {
                    if (!fields.Add(field.Name)) return false;
                    if (field.Name is "w" or "t" or "u")
                    {
                        int size = field.Name == "t" ? 4 : 6;
                        if (field.Value.ValueKind != JsonValueKind.Array || field.Value.GetArrayLength() != size) return false;
                        var values = new int[size]; int i = 0;
                        foreach (var item in field.Value.EnumerateArray())
                            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out values[i++])) return false;
                        if (field.Name == "w") s.Walls = values;
                        else if (field.Name == "t") s.Turrets = values;
                        else s.Units = values;
                        continue;
                    }
                    if (field.Value.ValueKind != JsonValueKind.Number || !field.Value.TryGetInt32(out int value)) return false;
                    switch (field.Name)
                    {
                        case "p": s.Power = value; break;
                        case "c": s.Cleared = value; break;
                        case "n": s.Destroyed = value; break;
                        case "b": s.Waves = value; break;
                        case "r": if (value is < 0 or > 1) return false; s.Railcar = value == 1; break;
                        case "v": if (value is < 0 or > 1) return false; s.Victory = value == 1; break;
                        default: return false;
                    }
                }
                if (fields.Count != 9 || !Valid(s)) return false;
                result.Set(key, s);
            }
            document = result;
            return true;
        }
        catch (JsonException) { return false; }
    }
    internal static bool Valid(UndergroundCampaignState s)
    {
        if (s == null || s.Power is < 1 or > 3 || s.Cleared is < 0 or > 15 || s.Destroyed is < 0 or > 63 || s.Waves < 0
            || s.Walls?.Length != 6 || s.Turrets?.Length != 4 || s.Units?.Length != 6
            || s.Victory != ((s.Destroyed & UndergroundCampaignPolicy.TerminalMask) == UndergroundCampaignPolicy.TerminalMask)
            || s.Railcar && (s.Destroyed & UndergroundCampaignPolicy.TerminalMask) == 0 || s.Power == 3 && (s.Destroyed & 27) == 0) return false;
        for (int wing = 0; wing < 2; wing++)
        {
            if (UndergroundCampaignPolicy.Has(s.Cleared, wing * 2 + 1) && !UndergroundCampaignPolicy.Has(s.Cleared, wing * 2)) return false;
            for (int j = 0; j < 3; j++)
            {
                int i = wing * 3 + j;
                if (s.Units[i] < 0 || s.Units[i] > UndergroundCampaignPolicy.Cap(s.Power, j) || s.Walls[i] < 0 || s.Walls[i] > s.Power
                    || s.Walls[i] != 0 && !UndergroundCampaignPolicy.ZoneOpen(s.Cleared, wing, j)) return false;
                if (UndergroundCampaignPolicy.Has(s.Destroyed, i) && (!UndergroundCampaignPolicy.ZoneOpen(s.Cleared, wing, Math.Min(j + 1, 2))
                    || j > 0 && !UndergroundCampaignPolicy.Has(s.Destroyed, i - 1))) return false;
            }
            for (int j = 0; j < 2; j++)
            {
                int i = wing * 2 + j;
                if (s.Turrets[i] < 0 || s.Turrets[i] > s.Power - 1 || s.Turrets[i] != 0 && !UndergroundCampaignPolicy.ZoneOpen(s.Cleared, wing, j)) return false;
            }
        }
        return true;
    }
}

internal sealed class UndergroundBattleEngine
{
    internal sealed class Actor
    {
        internal int Id, Wing, Shots;
        internal UndergroundUnitKind Kind;
        internal float X, HP, MaxHP, Cooldown, Molotov, ActionTime, TargetX, Slow;
        internal MetroAction Action;
        internal bool Left;
        internal bool Heavy => Kind is UndergroundUnitKind.Boomer or UndergroundUnitKind.Brute;
    }
    internal readonly record struct Effect(float X, float Target, string Kind, float Duration);
    internal readonly record struct Offer(UndergroundCampaignPolicy.Node Node, int Cost, int Index, string Label);
    private const float StepSize = .1f;
    internal UndergroundCampaignState State { get; private set; }
    internal readonly List<Actor> Friends = new(), Enemies = new();
    internal readonly List<Effect> Effects = new();
    internal readonly float[] WallHealth = new float[6], NestHealth = new float[6], Cutting = new float[4], WireHealth = new float[2], WireX = new float[2], TurretCooling = new float[4];
    internal readonly MetroWireState[] WireState = new MetroWireState[2];
    private readonly float[] _turretShot = new float[4], _turretHeat = new float[4], _fireTime = new float[2], _fireX = new float[2];
    private int _nextId, _waveRemaining;
    private double _remainder;
    private float _spawnDelay;
    internal float PowerHealth { get; private set; }
    internal float WaveTime { get; private set; } = 45;
    internal float Time { get; private set; }
    internal int Revision { get; private set; }
    internal int Reward { get; private set; }
    internal bool Emergency { get; private set; }
    internal bool WaveActive { get; private set; }
    internal bool Riot => WaveActive && State.Waves % 3 == 2;
    internal int EffectiveCleared
    {
        get { int mask = State.Cleared; for (int i = 0; i < Cutting.Length; i++) if (Cutting[i] > 0) mask &= ~(1 << i); return mask; }
    }
    internal UndergroundBattleEngine(UndergroundCampaignState state)
    {
        if (!UndergroundStateStoreDocument.Valid(state)) throw new ArgumentException("Invalid checkpoint");
        State = state.Copy();
        ResetVisit();
    }
    private void ResetVisit()
    {
        Friends.Clear(); Enemies.Clear(); Effects.Clear(); _nextId = 0;
        Array.Clear(Cutting, 0, Cutting.Length); Array.Clear(WireHealth, 0, WireHealth.Length);
        Array.Clear(WireX, 0, WireX.Length); Array.Clear(WireState, 0, WireState.Length);
        Array.Clear(TurretCooling, 0, TurretCooling.Length); Array.Clear(_turretShot, 0, _turretShot.Length); Array.Clear(_turretHeat, 0, _turretHeat.Length);
        Array.Clear(_fireTime, 0, _fireTime.Length);
        PowerHealth = UndergroundCampaignPolicy.PowerHP[State.Power];
        for (int i = 0; i < WallHealth.Length; i++) WallHealth[i] = UndergroundCampaignPolicy.WallHP[State.Walls[i]];
        for (int i = 0; i < NestHealth.Length; i++) NestHealth[i] = UndergroundCampaignPolicy.Has(State.Destroyed, i) ? 0 : UndergroundCampaignPolicy.NestHP[i];
        for (int i = 0; i < State.Units.Length; i++) for (int j = 0; j < State.Units[i]; j++) Recruit(i);
        if (State.Railcar) Friends.Add(NewActor(UndergroundUnitKind.Railcar, 1, 0, 160));
        WaveTime = 45; WaveActive = false; _waveRemaining = 0; _spawnDelay = 0; _remainder = 0;
    }
    private static int Sign(int wing) => wing == 0 ? -1 : 1;
    private Actor NewActor(UndergroundUnitKind kind, int wing, float x, float hp) => new() { Id = ++_nextId, Kind = kind, Wing = wing,
        X = x, HP = hp, MaxHP = hp, Left = wing == 0, TargetX = x };
    private void Recruit(int index)
    {
        var kind = (UndergroundUnitKind)(index % 3);
        float position = 7 + .38f * Friends.Count(a => a.Wing == index / 3);
        Friends.Add(NewActor(kind, index / 3, Sign(index / 3) * position, kind == UndergroundUnitKind.Flame ? 48 : kind == UndergroundUnitKind.Engineer ? 32 : 38));
    }
    internal void ConsumeReward(int amount) => Reward -= amount;
    internal Offer? Quote(float x)
    {
        if (Emergency || UndergroundCampaignPolicy.Resolve(x) is not { } node) return null;
        int i = node.Index, price; string label;
        switch (node.Kind)
        {
            case UndergroundPurchase.Trooper: case UndergroundPurchase.Engineer: case UndergroundPurchase.Flame:
                int role = node.Kind == UndergroundPurchase.Trooper ? 0 : node.Kind == UndergroundPurchase.Engineer ? 1 : 2;
                int cap = UndergroundCampaignPolicy.Cap(State.Power, role);
                i = State.Units[role] <= State.Units[role + 3] ? role : role + 3;
                if (State.Units[i] >= cap) return null;
                price = role == 0 ? 4 : role == 1 ? 5 : 12; label = role == 0 ? "募突击步兵" : role == 1 ? "募战地工程兵" : "募地下喷火兵"; break;
            case UndergroundPurchase.Power:
                if (State.Power == 3 || State.Power == 2 && (State.Destroyed & 27) == 0) return null;
                price = State.Power == 1 ? 14 : 24; label = $"发电站 Lv{State.Power + 1}"; break;
            case UndergroundPurchase.Railcar:
                if (State.Railcar || (State.Destroyed & UndergroundCampaignPolicy.TerminalMask) == 0) return null;
                price = 20; label = "部署装甲轨道车"; break;
            case UndergroundPurchase.Clear:
                if (UndergroundCampaignPolicy.Has(State.Cleared, i) || !UndergroundCampaignPolicy.ZoneOpen(EffectiveCleared, i / 2, i % 2)) return null;
                price = i % 2 == 0 ? 6 : 10; label = "切割车厢路障"; break;
            case UndergroundPurchase.Wall:
                if (State.Walls[i] >= State.Power || !UndergroundCampaignPolicy.ZoneOpen(EffectiveCleared, i / 3, i % 3)) return null;
                price = State.Walls[i] == 0 ? 4 : State.Walls[i] == 1 ? 8 : 14; label = $"防爆墙 Lv{State.Walls[i] + 1}"; break;
            case UndergroundPurchase.Turret:
                if (State.Turrets[i] >= State.Power - 1 || !UndergroundCampaignPolicy.ZoneOpen(EffectiveCleared, i / 2, i % 2)) return null;
                price = State.Turrets[i] == 0 ? 10 : 16; label = $"机枪哨塔 T{State.Turrets[i] + 1}"; break;
            default: return null;
        }
        return new Offer(node, price, i, label);
    }
    // The adapter persists this candidate before committing it to the live battle.
    internal UndergroundCampaignState Preview(Offer offer)
    {
        if (Quote(offer.Node.X) != offer) return null;
        var next = State.Copy(); int i = offer.Index;
        switch (offer.Node.Kind)
        {
            case UndergroundPurchase.Trooper: case UndergroundPurchase.Engineer: case UndergroundPurchase.Flame: next.Units[i]++; break;
            case UndergroundPurchase.Power: next.Power++; break;
            case UndergroundPurchase.Railcar: next.Railcar = true; break;
            case UndergroundPurchase.Clear: next.Cleared |= 1 << i; break;
            case UndergroundPurchase.Wall: next.Walls[i]++; break;
            case UndergroundPurchase.Turret: next.Turrets[i]++; break;
        }
        return next;
    }
    internal void Commit(Offer offer, UndergroundCampaignState next)
    {
        int i = offer.Index;
        switch (offer.Node.Kind)
        {
            case UndergroundPurchase.Trooper: case UndergroundPurchase.Engineer: case UndergroundPurchase.Flame: Recruit(i); break;
            case UndergroundPurchase.Power: PowerHealth = UndergroundCampaignPolicy.PowerHP[next.Power]; break;
            case UndergroundPurchase.Railcar: Friends.Add(NewActor(UndergroundUnitKind.Railcar, 1, 0, 160)); break;
            // A paid clearance is a durable commitment; its remaining visual/physical cutting time is visit-local.
            case UndergroundPurchase.Clear: Cutting[i] = 4; break;
            case UndergroundPurchase.Wall: WallHealth[i] = UndergroundCampaignPolicy.WallHP[next.Walls[i]]; break;
            case UndergroundPurchase.Turret: _turretHeat[i] = _turretShot[i] = TurretCooling[i] = 0; break;
        }
        State = next; Revision++;
    }
    internal void Tick(float dt)
    {
        if (Emergency || !float.IsFinite(dt) || dt <= 0) return;
        _remainder += dt;
        while (_remainder >= StepSize - .00001f && !Emergency)
        { _remainder -= StepSize; Step(); }
    }
    private void Step()
    {
        Time += StepSize;
        for (int i = Effects.Count - 1; i >= 0; i--)
        {
            var e = Effects[i]; if (e.Duration <= StepSize) Effects.RemoveAt(i); else Effects[i] = e with { Duration = e.Duration - StepSize };
        }
        for (int i = 0; i < Cutting.Length; i++)
            if (Cutting[i] > 0) Cutting[i] = Math.Max(0, Cutting[i] - StepSize * (Friends.Any(a => a.Wing == i / 2 && a.Kind == UndergroundUnitKind.Engineer && a.HP > 0) ? 1 : .5f));
        AdvanceWave();
        foreach (var friend in Friends) if (friend.HP > 0) UpdateFriend(friend);
        for (int i = 0; i < State.Turrets.Length; i++) UpdateTurret(i);
        for (int wing = 0; wing < 2; wing++)
        {
            if (_fireTime[wing] <= 0) continue;
            _fireTime[wing] -= StepSize;
            foreach (var enemy in Enemies) if (enemy.HP > 0 && Math.Abs(enemy.X - _fireX[wing]) < 2.5f) enemy.HP -= 5 * StepSize;
        }
        foreach (var enemy in Enemies) if (enemy.HP > 0) UpdateEnemy(enemy);
        Enemies.RemoveAll(a => a.HP <= 0);
        for (int i = Friends.Count - 1; i >= 0; i--)
        {
            var actor = Friends[i]; if (actor.HP > 0) continue;
            if (actor.Kind == UndergroundUnitKind.Railcar) State.Railcar = false;
            else State.Units[actor.Wing * 3 + (int)actor.Kind]--;
            Friends.RemoveAt(i); Revision++;
        }
        if (PowerHealth <= 0)
        {
            ResetVisit(); Emergency = true; Revision++; return;
        }
        if (WaveActive && _waveRemaining == 0 && Enemies.Count == 0)
        { WaveActive = false; if (State.Waves < int.MaxValue) State.Waves++; Revision++; }
    }
    private void AdvanceWave()
    {
        WaveTime = Math.Max(0, WaveTime - StepSize);
        if (!WaveActive && WaveTime <= 0)
        {
            WaveActive = true; WaveTime = 150; _waveRemaining = (Riot ? 24 : 10) + Math.Min(State.Waves, 12); _spawnDelay = 0;
        }
        if (_waveRemaining <= 0) return;
        _spawnDelay -= StepSize;
        if (_spawnDelay > 0) return;
        int wing = _waveRemaining % 2;
        var kind = _waveRemaining % 7 == 0 ? UndergroundUnitKind.Brute : _waveRemaining % 4 == 0 ? UndergroundUnitKind.Boomer : UndergroundUnitKind.Crawler;
        Enemies.Add(NewActor(kind, wing, Sign(wing) * 77, kind == UndergroundUnitKind.Brute ? 46 : kind == UndergroundUnitKind.Boomer ? 18 : 12));
        _waveRemaining--; _spawnDelay = Riot ? .45f : 1.2f;
    }
    private float Boundary(int wing, bool railcar = false) => Sign(wing) * (!UndergroundCampaignPolicy.Has(EffectiveCleared, wing * 2) ? 21 : !UndergroundCampaignPolicy.Has(EffectiveCleared, wing * 2 + 1) ? 47 : railcar ? 70 : 76);
    private int NextNest(int wing)
    {
        for (int i = wing * 3; i < wing * 3 + 3; i++) if (NestHealth[i] > 0) return i;
        return -1;
    }
    private Actor NearestEnemy(float x, int wing, float range) => Enemies.Where(a => a.HP > 0 && a.Wing == wing && Math.Abs(a.X - x) <= range).OrderBy(a => Math.Abs(a.X - x)).FirstOrDefault();
    private static void Pose(Actor actor, MetroAction action)
    {
        if (actor.Action != action) { actor.Action = action; actor.ActionTime = 0; }
    }
    private static void Move(Actor actor, float x, float speed)
    {
        float distance = x - actor.X;
        if (Math.Abs(distance) < .04f) { Pose(actor, MetroAction.Guard); return; }
        actor.Left = distance < 0; actor.X += Math.Sign(distance) * Math.Min(Math.Abs(distance), speed * StepSize); Pose(actor, MetroAction.Walk);
    }
    private void UpdateFriend(Actor a)
    {
        a.ActionTime += StepSize; a.Cooldown = Math.Max(0, a.Cooldown - StepSize); a.Molotov = Math.Max(0, a.Molotov - StepSize);
        int wing = a.Wing; int sign = Sign(wing);
        if (a.Kind == UndergroundUnitKind.Engineer) { UpdateEngineer(a); return; }
        if (a.Kind == UndergroundUnitKind.Railcar)
        {
            float left = 0, right = 0;
            foreach (var e in Enemies)
            {
                if (e.HP <= 0) continue;
                float pressure = 1 + (77 - Math.Abs(e.X)) / 25 + (e.Heavy ? 1 : 0);
                if (e.Wing == 0) left += pressure; else right += pressure;
            }
            if (left != right) a.Wing = left > right ? 0 : 1;
            else if (Math.Abs(a.X - Boundary(a.Wing, true)) <= 1.1f) a.Wing = 1 - a.Wing;
            wing = a.Wing; sign = Sign(wing);
        }
        bool railcar = a.Kind == UndergroundUnitKind.Railcar;
        float range = railcar ? 9 : (a.Kind == UndergroundUnitKind.Flame ? 3.8f : 6) - .18f * (a.Id % 4);
        float boundary = Boundary(wing, railcar);
        var enemy = NearestEnemy(a.X, wing, range);
        int nest = NextNest(wing);
        bool reachableNest = nest >= 0 && UndergroundCampaignPolicy.ZoneOpen(EffectiveCleared, wing, Math.Min(nest % 3 + 1, 2));
        float nestX = reachableNest ? UndergroundCampaignPolicy.Nests[nest] : boundary;
        bool nestInRange = reachableNest && Math.Abs(a.X - nestX) <= range + .1f;
        if (a.Kind == UndergroundUnitKind.Trooper && a.Shots == 10)
        {
            if (a.Cooldown > 0) { Pose(a, MetroAction.Reload); return; }
            a.Shots = 0;
        }
        if (enemy == null && !nestInRange)
        {
            var threat = NearestEnemy(a.X, wing, 160);
            float target = threat != null ? threat.X - sign * (range - .3f) : nestX - sign * (reachableNest ? range - .2f : 1);
            target = Math.Clamp(target, railcar ? Boundary(0, true) : Math.Min(boundary, 0),
                railcar ? Boundary(1, true) : Math.Max(boundary, 0));
            Move(a, target, a.Kind == UndergroundUnitKind.Railcar ? 5 : 2.3f); return;
        }
        float targetX = enemy?.X ?? nestX; a.Left = targetX < a.X; a.TargetX = targetX;
        bool buff = Friends.Any(e => e.Kind == UndergroundUnitKind.Engineer && e.Wing == wing && e.HP > 0);
        bool heavyAtWall = enemy != null && enemy.Heavy && Enumerable.Range(wing * 3, 3).Any(i => WallHealth[i] > 0 && Math.Abs(enemy.X - UndergroundCampaignPolicy.Walls[i]) <= 1.5f);
        if (a.Kind == UndergroundUnitKind.Trooper && a.Molotov <= 0 && enemy != null && MetroOutpostPolicy.ShouldThrow(Enemies.Count(e => e.HP > 0 && e.Wing == wing && Math.Abs(e.X - targetX) <= 3), heavyAtWall))
        {
            a.Molotov = MetroOutpostPolicy.MolotovCooldown(buff); a.Cooldown = 1; Pose(a, MetroAction.Throw);
            _fireX[wing] = targetX; _fireTime[wing] = 4.5f; Effects.Add(new(targetX, targetX, "fire", 4.5f)); return;
        }
        if (a.Cooldown > 0) return;
        Pose(a, MetroAction.Burst);
        if (a.Kind == UndergroundUnitKind.Flame)
        {
            a.Cooldown = .2f; Effects.Add(new(a.X, targetX, "flame", .2f));
            foreach (var e in Enemies) if (e.HP > 0 && e.Wing == wing && Math.Abs(e.X - a.X) <= range && (e.X - a.X) * (targetX - a.X) >= 0) e.HP -= 2.5f;
            if (nestInRange && (nestX - a.X) * (targetX - a.X) >= 0) DamageNest(nest, 2.5f); return;
        }
        float damage = a.Kind == UndergroundUnitKind.Railcar ? 5 : 1;
        if (enemy != null) Hit(enemy, damage); else DamageNest(nest, damage);
        Effects.Add(new(a.X, targetX, "shot", .15f));
        a.Cooldown = .2f;
        if (a.Kind == UndergroundUnitKind.Trooper)
        {
            a.Shots++;
            if (a.Shots == 5) a.Cooldown = .5f;
            if (a.Shots == 10) { a.Cooldown = MetroOutpostPolicy.Reload(buff); Pose(a, MetroAction.Reload); }
            else if (a.Shots % 5 == 1) a.ActionTime = .2f;
        }
    }
    private static void Hit(Actor enemy, float damage)
    {
        enemy.HP -= damage;
        if (enemy.Kind != UndergroundUnitKind.Brute)
            enemy.X = Math.Clamp(enemy.X + Sign(enemy.Wing) * .08f, -77.5f, 77.5f);
    }
    private void DamageNest(int index, float damage)
    {
        if (NestHealth[index] <= 0) return;
        NestHealth[index] = Math.Max(0, NestHealth[index] - damage);
        if (NestHealth[index] > 0) return;
        State.Destroyed |= 1 << index; Reward += index % 3 == 2 ? 20 : 10;
        State.Victory = (State.Destroyed & UndergroundCampaignPolicy.TerminalMask) == UndergroundCampaignPolicy.TerminalMask; Revision++;
    }
    private void UpdateEngineer(Actor a)
    {
        int wing = a.Wing;
        for (int i = wing * 2; i < wing * 2 + 2; i++) if (Cutting[i] > 0)
        { Move(a, UndergroundCampaignPolicy.Wrecks[i] - Sign(wing), 8); Pose(a, MetroAction.Pickaxe); return; }
        int outer = -1;
        for (int i = wing * 3 + 2; i >= wing * 3; i--)
        {
            if (State.Walls[i] == 0) continue;
            if (outer < 0) outer = i;
            if (WallHealth[i] >= UndergroundCampaignPolicy.WallHP[State.Walls[i]]) continue;
            float x = UndergroundCampaignPolicy.Walls[i] - Sign(wing);
            Move(a, x, 4);
            if (Math.Abs(a.X - x) < .3f) { Pose(a, MetroAction.Weld); WallHealth[i] = Math.Min(UndergroundCampaignPolicy.WallHP[State.Walls[i]], WallHealth[i] + 12 * StepSize); }
            return;
        }
        if (outer >= 0)
        {
            float x = UndergroundCampaignPolicy.Walls[outer]; float wire = x + Sign(wing) * 1.6f;
            if (WireX[wing] != wire) { WireX[wing] = wire; WireHealth[wing] = 0; WireState[wing] = MetroWireState.Construction; }
            if (WireHealth[wing] < MetroOutpostPolicy.WireHP)
            {
                Move(a, x, 4);
                if (Math.Abs(a.X - x) < .3f)
                {
                    Pose(a, MetroAction.LayWire);
                    WireHealth[wing] = Math.Min(MetroOutpostPolicy.WireHP, WireHealth[wing] + 20 * StepSize);
                    if (WireHealth[wing] >= MetroOutpostPolicy.WireHP) WireState[wing] = MetroWireState.Intact;
                }
                return;
            }
        }
        Move(a, (outer < 0 ? 8 : Math.Abs(UndergroundCampaignPolicy.Walls[outer]) - 2) * Sign(wing), 4);
        if (a.Action == MetroAction.Guard) Pose(a, MetroAction.Resupply);
    }
    private void UpdateTurret(int i)
    {
        if (State.Turrets[i] == 0) return;
        if (TurretCooling[i] > 0) { TurretCooling[i] = TurretCooling[i] <= StepSize + .0001f ? 0 : TurretCooling[i] - StepSize; return; }
        _turretShot[i] -= StepSize;
        float x = UndergroundCampaignPolicy.Turrets[i]; var enemy = NearestEnemy(x, i / 2, 9);
        if (enemy == null) { _turretHeat[i] = Math.Max(0, _turretHeat[i] - StepSize); return; }
        if (_turretShot[i] > 0) return;
        int level = State.Turrets[i]; Hit(enemy, level * 2); _turretShot[i] = level == 1 ? .3f : .2f;
        Effects.Add(new(x, enemy.X, "shot", .15f)); if (level == 2) Effects.Add(new(x, enemy.X, "shot2", .15f));
        if (++_turretHeat[i] >= 12) { _turretHeat[i] = 0; TurretCooling[i] = 3; }
    }
    private void UpdateEnemy(Actor a)
    {
        a.ActionTime += StepSize; a.Cooldown -= StepSize; int wing = a.Wing, sign = Sign(wing);
        float speed = a.Kind == UndergroundUnitKind.Crawler ? 3.4f : a.Kind == UndergroundUnitKind.Boomer ? 2.6f : 1.4f;
        if (WireState[wing] == MetroWireState.Intact && WireHealth[wing] > 0 && Math.Abs(a.X - WireX[wing]) < 1.1f)
        {
            if (a.Slow <= 0)
            {
                WireHealth[wing] = Math.Max(0, WireHealth[wing] - MetroOutpostPolicy.WireDamage(a.Heavy));
                if (WireHealth[wing] == 0) WireState[wing] = MetroWireState.Broken;
            }
            a.Slow = .35f;
        }
        if (a.Slow > 0) { speed *= MetroOutpostPolicy.WireSpeed; a.Slow -= StepSize; }
        int wall = -1;
        for (int i = wing * 3 + 2; i >= wing * 3; i--)
            if (WallHealth[i] > 0 && Math.Abs(a.X - UndergroundCampaignPolicy.Walls[i]) < 1.15f) { wall = i; break; }
        var friend = Friends.Where(f => f.HP > 0 && Math.Abs(a.X - f.X) < .95f).OrderBy(f => Math.Abs(a.X - f.X)).FirstOrDefault();
        if (wall < 0 && friend == null && Math.Abs(a.X) > 1.2f) { Move(a, 0, speed); return; }
        Pose(a, MetroAction.Burst); if (a.Cooldown > 0) return;
        float damage = a.Kind == UndergroundUnitKind.Brute ? 13 : a.Kind == UndergroundUnitKind.Boomer ? 28 : 3;
        if (wall >= 0)
        {
            WallHealth[wall] = Math.Max(0, WallHealth[wall] - damage);
            if (State.Walls[wall] == 3) { a.HP -= 8; Effects.Add(new(UndergroundCampaignPolicy.Walls[wall], a.X, "arc", .3f)); }
        }
        else if (friend != null) friend.HP -= damage;
        else PowerHealth = Math.Max(0, PowerHealth - damage);
        if (a.Kind == UndergroundUnitKind.Boomer) { a.HP = 0; Effects.Add(new(a.X, a.X, "burst", .3f)); }
        a.Cooldown = a.Kind == UndergroundUnitKind.Brute ? 1.6f : .85f;
    }
}
#endif

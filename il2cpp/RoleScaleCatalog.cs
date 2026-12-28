using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal enum RoleScaleGroup { Basic, RangedDefense, Special, Knights, SummonsNpcs, ModArt }

[Flags]
internal enum RoleScaleWorld
{
    None = 0,
    Europe = 1 << 0,
    Shogun = 1 << 1,
    Deadlands = 1 << 2,
    Norse = 1 << 3,
    Greece = 1 << 5,
    Egypt = 1 << 6,
    All = Europe | Shogun | Deadlands | Norse | Greece | Egypt
}

internal sealed record RoleScaleEntry(string Key, string Name, RoleScaleGroup Group,
    RoleScaleWorld Worlds, float DefaultY = 1f)
{
    // Historical calibrations belong to the Greek scope except the Egypt summon.
    // When actors are present the panel can sample their native/default scale.
    internal float DefaultForWorld(int biome) =>
        Key == "summon.anubis_egypt"
            ? (biome is 6 or < 0 ? DefaultY : 1f)
            : (biome is 5 or < 0 ? DefaultY : 1f);

    internal bool IsVisible(int biome)
    {
        RoleScaleWorld world = RoleScaleCatalog.WorldBit(biome);
        return world == RoleScaleWorld.None || (Worlds & world) != 0;
    }
}

internal static class RoleScaleCatalog
{
    internal const float Min = .50f;
    internal const float Max = 1.60f;
    internal const float Step = .025f;

    private static readonly (string Key, string Name, RoleScaleWorld Mask)[] Worlds =
    {
        ("egypt", "埃及", RoleScaleWorld.Egypt),
        ("norse", "北欧", RoleScaleWorld.Norse),
        ("greece", "希腊", RoleScaleWorld.Greece),
        ("europe", "中世纪", RoleScaleWorld.Europe),
        ("shogun", "幕府", RoleScaleWorld.Shogun),
        ("deadlands", "死地", RoleScaleWorld.Deadlands)
    };

    internal static IReadOnlyList<RoleScaleEntry> Entries { get; } = Build().AsReadOnly();
    private static readonly Dictionary<string, RoleScaleEntry> ByKey = Index();

    internal static RoleScaleEntry Find(string key) =>
        key != null && ByKey.TryGetValue(key, out var entry) ? entry : null;

    internal static float Normalize(float value)
    {
        if (float.IsNaN(value)) return 1f;
        // Integer fortieths keep the endpoints and saved values on the same grid.
        return MathF.Round(Math.Clamp(value, Min, Max) * 40f, MidpointRounding.AwayFromZero) / 40f;
    }

    internal static RoleScaleWorld WorldBit(int biome) => biome switch
    {
        0 => RoleScaleWorld.Europe,
        1 => RoleScaleWorld.Shogun,
        2 => RoleScaleWorld.Deadlands,
        3 => RoleScaleWorld.Norse,
        5 => RoleScaleWorld.Greece,
        6 => RoleScaleWorld.Egypt,
        _ => RoleScaleWorld.None
    };

    internal static string WorldKey(int biome) => biome switch
    {
        0 => "europe", 1 => "shogun", 2 => "deadlands",
        3 => "norse", 5 => "greece", 6 => "egypt", _ => null
    };

    private static Dictionary<string, RoleScaleEntry> Index()
    {
        var index = new Dictionary<string, RoleScaleEntry>(StringComparer.Ordinal);
        foreach (var entry in Entries) index.Add(entry.Key, entry);
        return index;
    }

    private static List<RoleScaleEntry> Build()
    {
        const RoleScaleWorld all = RoleScaleWorld.All;
        const RoleScaleWorld greece = RoleScaleWorld.Greece;
        const RoleScaleWorld egypt = RoleScaleWorld.Egypt;
        const RoleScaleWorld norse = RoleScaleWorld.Norse;
        const RoleScaleGroup basic = RoleScaleGroup.Basic;
        const RoleScaleGroup ranged = RoleScaleGroup.RangedDefense;
        const RoleScaleGroup special = RoleScaleGroup.Special;
        const RoleScaleGroup knights = RoleScaleGroup.Knights;
        const RoleScaleGroup npcs = RoleScaleGroup.SummonsNpcs;
        const RoleScaleGroup art = RoleScaleGroup.ModArt;
        var entries = new List<RoleScaleEntry>();

        void Add(string key, string name, RoleScaleGroup group, RoleScaleWorld mask = all, float y = 1f)
            => entries.Add(new RoleScaleEntry(key, name, group, mask, y));

        void AddWorlds(string key, string name, RoleScaleGroup group)
        {
            foreach (var (suffix, label, mask) in Worlds)
            {
                bool importedNorse = mask == norse && (key == "worker" || key == "peasant");
                float y = (key, suffix) switch
                {
                    ("worker", "greece") or ("banker", "greece") => 1.075f,
                    ("peasant", "greece") => 1.05f,
                    ("worker", "norse") => 1.2f,
                    ("peasant", "norse") => .70f * 32f / 18f,
                    _ => 1f
                };
                Add(key + "." + suffix, name + " · " + label, group, importedNorse ? all : mask, y);
            }
        }

        AddWorlds("worker", "工匠", basic);
        Add("shaduf.egypt", "灌溉工 · 埃及", basic, egypt);
        AddWorlds("peasant", "平民", basic);
        AddWorlds("farmer", "农民", basic);
        AddWorlds("archer", "弓箭手", ranged);
        Add("crossbowman", "普通弩手", ranged, all, 1.15f);
        Add("pikeman.egypt", "长矛兵 · 埃及", ranged, egypt);
        Add("pikeman.greece", "重步兵 · 希腊", ranged, greece);
        Add("pikeman.europe", "长矛兵 · 中世纪", ranged, RoleScaleWorld.Europe);
        Add("pikeman.deadlands", "长矛兵 · 死地", ranged, RoleScaleWorld.Deadlands);
        Add("javelin.egypt", "标枪手 · 埃及", ranged, all);
        Add("ninja.attack", "忍者 · 夜行战斗态", special, all, 1.1f);
        Add("ninja.fisher", "忍者 · 白天钓鱼态", special);
        Add("berserker.normal", "狂战士 · 普通", special);
        Add("berserker.leader", "狂战士 · 队长", special);
        Add("mod.heavy_shield", "宝石盾卫", special);

        foreach (var (world, label, _) in Worlds)
        {
            string style = world == "europe" ? "medieval" : world;
            float knightY = style switch
            {
                "medieval" => .70f * 32f / 25f, "greece" => .9f, "shogun" => .95f,
                "deadlands" or "egypt" => 1.05f, "norse" => 1.15f, _ => 1f
            };
            float followerY = style switch
            {
                "medieval" => .70f * 32f / 20f * .95f, "norse" => 1.15f,
                "deadlands" => 1.15f, _ => 1f
            };
            Add("knight." + style, "骑士 · " + label, knights, all, knightY);
            Add("follower." + style, "骑士随从弓手 · " + label, knights, all, followerY);
        }

        Add("summon.anubis_egypt", "阿努比斯战士 · 埃及", npcs, all, .775f);
        Add("summon.ghost_knight_greece", "亡灵骑士 · 希腊", npcs, all);
        Add("summon.ghost_archer_greece", "亡灵随从弓手 · 希腊", npcs, all);
        Add("summon.ghost_knight_norse", "亡灵骑士 · 北欧", npcs, all);
        Add("summon.ghost_archer_norse", "亡灵随从弓手 · 北欧", npcs, all);
        AddWorlds("banker", "银行家", npcs);
        foreach (var (world, label, mask) in Worlds)
        {
            string style = world == "europe" ? "medieval" : world;
            float y = style switch
            {
                "medieval" => .70f * 32f / 24f, "deadlands" => .70f * 32f / 19f,
                "norse" => 1.2f, "egypt" => 1.075f, _ => 1f
            };
            Add("assistant." + style, "税收助手 · " + label, npcs, greece | mask, y);
        }
        Add("hermit.baker", "隐士 · 酿酒师", npcs, all, 1.15f);
        Add("hermit.horn", "隐士 · 号角", npcs, all, 1.15f);
        Add("hermit.horse", "隐士 · 马厩", npcs, all, 1.1f);
        Add("hermit.ballista", "隐士 · 弩箭塔", npcs, all, 1.2f);
        Add("hermit.knight", "隐士 · 骑士塔", npcs, all, 1.05f);
        Add("hermit.fire", "隐士 · 火焰", npcs, all, 1.25f);
        Add("pet.dog", "狗", npcs, all, 1.3f);
        Add("pet.cat_egypt", "农场猫 · 埃及", npcs, egypt, 1.25f);
        Add("pet.cat_norse", "农场猫 · 北欧/希腊", npcs, norse | greece | egypt, 1.25f);
        Add("animal.deer", "鹿", npcs, all, .55f);
        Add("mod.hero_archer", "英雄弓箭手", art);
        Add("mod.musketeer", "火枪手", art);
        Add("mod.coin_courier", "金币哥布林", art);
        Add("mod.farm_pigeon", "农场信鸽", art);
        Add("mod.farm_albatross", "农场信天翁", art);
        Add("mod.metro_trooper", "现代突击步兵", art);
        Add("mod.metro_engineer", "战地工程兵", art);
        Add("mod.merc_sultan", "雇佣兵 · 苏丹炮兵", art);
        Add("mod.merc_crossbow", "雇佣兵 · 重装弩手", art);
        Add("mod.merc_general", "雇佣兵 · 东方将军", art);
        Add("mod.merc_musketeer", "雇佣兵 · 欧陆火枪兵", art);
        Add("mod.merc_samurai", "雇佣兵 · 战国武士", art);
        return entries;
    }
}

internal sealed class RoleScaleStore
{
    internal const string FileName = "KingdomEnhancedMod.RoleScales.json";
    private readonly string _path;
    private readonly Dictionary<string, float> _values = new(StringComparer.Ordinal);
    internal Exception LoadError { get; }
    internal bool Dirty { get; private set; }
    internal bool HasOverrides => _values.Count != 0;

    internal RoleScaleStore(string path)
    {
        _path = path;
        try
        {
            using var input = File.OpenRead(path);
            using var json = JsonDocument.Parse(input);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return;
            float? ghostGreece = null, ghostNorse = null;
            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Number
                    || !property.Value.TryGetSingle(out float y) || !float.IsFinite(y)) continue;
                string key = property.Name;
                y = RoleScaleCatalog.Normalize(y);
                if (key == "summon.ghost_greece") ghostGreece = y;
                else if (key == "summon.ghost_norse") ghostNorse = y;
                else if (RoleScaleCatalog.Find(key) != null) _values[key] = y;
            }
            // Apply the old squad value only after reading all explicit role values.
            if (ghostGreece is float greece)
            {
                _values.TryAdd("summon.ghost_knight_greece", greece);
                _values.TryAdd("summon.ghost_archer_greece", greece);
            }
            if (ghostNorse is float norse)
            {
                _values.TryAdd("summon.ghost_knight_norse", norse);
                _values.TryAdd("summon.ghost_archer_norse", norse);
            }
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadError = e;
        }
    }

    internal bool TryGet(string key, out float y) => _values.TryGetValue(key, out y);

    internal bool Set(string key, float y)
    {
        if (RoleScaleCatalog.Find(key) == null || !float.IsFinite(y)) return false;
        y = RoleScaleCatalog.Normalize(y);
        if (_values.TryGetValue(key, out var old) && old == y) return false;
        _values[key] = y;
        return Dirty = true;
    }

    internal bool Reset(string key)
    {
        if (!_values.Remove(key)) return false;
        return Dirty = true;
    }

    internal bool ResetAll()
    {
        if (_values.Count == 0) return false;
        _values.Clear();
        return Dirty = true;
    }

    internal void Save()
    {
        if (!Dirty) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path)));
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew))
            {
                JsonSerializer.Serialize(output, _values);
                output.Flush(flushToDisk: true);
            }
            if (File.Exists(_path)) File.Replace(temp, _path, null);
            else File.Move(temp, _path);
            Dirty = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}

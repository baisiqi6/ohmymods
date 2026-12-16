using System;
using System.Collections.Generic;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal sealed class ZhugeMuNiuPersistedOperator
{
    public int Land { get; set; } = -1;
    public float FarmX { get; set; }
    public float ActorX { get; set; }
}

internal sealed class ZhugeMuNiuPersistedTool
{
    public int Land { get; set; } = -1;
    public float ToolX { get; set; }
}

internal sealed class ZhugeCampaignRecord
{
    public int Slot { get; set; } = -1;
    public int BiomeIndex { get; set; } = -1;
    public int Visits { get; set; }
    public int CottageLand { get; set; } = -1;
    public float? CottageX { get; set; }
    public int LastBloodMoonAutoReign { get; set; } = -1;
    public int LastBloodMoonAutoDay { get; set; } = -1;
    public int LastPrayerReign { get; set; } = -1;
    public double? LastPrayerAbsHours { get; set; }
    public List<int> UnlockedWorkshopLands { get; set; } = new();
    public List<ZhugeMuNiuPersistedOperator> MuNiuOperators { get; set; } = new();
    public List<ZhugeMuNiuPersistedTool> MuNiuTools { get; set; } = new();

    internal bool Unlocked => Visits >= ZhugeThreeVisitsReceipt.RequiredVisits;
    internal bool HasState => Visits > 0 || CottageX.HasValue || UnlockedWorkshopLands?.Count > 0
        || MuNiuOperators?.Count > 0 || MuNiuTools?.Count > 0;

    internal ZhugeCampaignRecord Copy()
    {
        var copy = (ZhugeCampaignRecord)MemberwiseClone();
        copy.UnlockedWorkshopLands = UnlockedWorkshopLands == null ? new() : new(UnlockedWorkshopLands);
        copy.MuNiuOperators = MuNiuOperators?.ConvertAll(actor => actor == null ? null :
            new ZhugeMuNiuPersistedOperator { Land = actor.Land, FarmX = actor.FarmX, ActorX = actor.ActorX }) ?? new();
        copy.MuNiuTools = MuNiuTools?.ConvertAll(tool => tool == null ? null :
            new ZhugeMuNiuPersistedTool { Land = tool.Land, ToolX = tool.ToolX }) ?? new();
        return copy;
    }

    internal bool IsWorkshopUnlocked(int land)
        => Unlocked && land >= 0 && UnlockedWorkshopLands?.Contains(land) == true;

    internal bool UnlockWorkshop(int land)
    {
        if (!Unlocked || land < 0 || IsWorkshopUnlocked(land)) return false;
        (UnlockedWorkshopLands ??= new()).Add(land);
        return true;
    }

    internal void SetMuNiuIslandSnapshot(int land, IReadOnlyList<(float FarmX, float ActorX)> operators,
        IReadOnlyList<float> toolXs)
    {
        if (!IsWorkshopUnlocked(land)) return;
        (MuNiuOperators ??= new()).RemoveAll(actor => actor?.Land == land);
        (MuNiuTools ??= new()).RemoveAll(tool => tool?.Land == land);
        if (operators != null)
            foreach (var (farmX, actorX) in operators)
                MuNiuOperators.Add(new() { Land = land, FarmX = farmX, ActorX = actorX });
        if (toolXs != null)
            foreach (float toolX in toolXs)
                MuNiuTools.Add(new() { Land = land, ToolX = toolX });
    }

    internal bool IsValid()
        => Slot >= 0 && BiomeIndex >= 0 && Visits >= 0 && Visits <= ZhugeThreeVisitsReceipt.RequiredVisits
            && (CottageX.HasValue ? CottageLand > 0 && float.IsFinite(CottageX.Value) : CottageLand == -1)
            && (LastBloodMoonAutoReign >= 0 ? Unlocked && LastBloodMoonAutoDay >= 0
                : LastBloodMoonAutoReign == -1 && LastBloodMoonAutoDay == -1)
            && (LastPrayerAbsHours.HasValue ? Unlocked && LastPrayerReign >= 0
                && double.IsFinite(LastPrayerAbsHours.Value) && LastPrayerAbsHours.Value >= 0d
                : LastPrayerReign == -1)
            && HasValidWorkshops();

    private bool HasValidWorkshops()
    {
        if (UnlockedWorkshopLands != null)
        {
            for (int i = 0; i < UnlockedWorkshopLands.Count; i++)
            {
                int land = UnlockedWorkshopLands[i];
                if (!Unlocked || land < 0 || UnlockedWorkshopLands.IndexOf(land) != i) return false;
            }
        }
        if (MuNiuOperators != null)
            foreach (var actor in MuNiuOperators)
                if (actor == null || !IsWorkshopUnlocked(actor.Land)
                    || !float.IsFinite(actor.FarmX) || !float.IsFinite(actor.ActorX)) return false;
        if (MuNiuTools != null)
            foreach (var tool in MuNiuTools)
                if (tool == null || !IsWorkshopUnlocked(tool.Land) || !float.IsFinite(tool.ToolX)) return false;
        return true;
    }
}

internal readonly struct ZhugeSaveScene
{
    internal readonly IntPtr Game, World, Layer;
    internal readonly int SceneLand;

    internal ZhugeSaveScene(IntPtr game, IntPtr world, IntPtr layer, int sceneLand)
        => (Game, World, Layer, SceneLand) = (game, world, layer, sceneLand);

    internal bool Matches(in ZhugeSaveScene other, int effectiveLand)
        => Game != IntPtr.Zero && World != IntPtr.Zero && Layer != IntPtr.Zero && SceneLand >= 0
            && SceneLand == effectiveLand && SceneLand == other.SceneLand
            && Game == other.Game && World == other.World && Layer == other.Layer;
}

internal sealed class ZhugeCampaignState
{
    internal readonly ZhugeCampaignRecord Live;
    private ZhugeCampaignRecord _staged;

    internal ZhugeCampaignState(int slot, int biome, ZhugeCampaignRecord saved = null)
    {
        Live = saved?.Copy() ?? new ZhugeCampaignRecord { Slot = slot, BiomeIndex = biome };
        _staged = Live.Copy();
    }

    internal bool TryStage(in ZhugeSaveScene start, in ZhugeSaveScene current, int effectiveLand,
        IntPtr island, IntPtr currentlySavingIsland)
    {
        if (island == IntPtr.Zero || island != currentlySavingIsland || !start.Matches(current, effectiveLand)
            || !Live.IsValid()) return false;
        _staged = Live.Copy();
        return true;
    }

    internal ZhugeCampaignRecord CopyStaged(int slot)
    {
        if (!_staged.HasState) return null;
        var record = _staged.Copy();
        record.Slot = slot;
        return record;
    }
}

internal sealed class ZhugePersistenceState
{
    internal const string PrefsKey = "KEM.ZhugeKongming.Campaigns.v1";

    private sealed class Document
    {
        public int Version { get; set; }
        public List<ZhugeCampaignRecord> Campaigns { get; set; }
    }

    private readonly Dictionary<int, ZhugeCampaignRecord> _saved = new();
    private bool _keyPresent;
    internal bool IsCorrupt { get; }

    internal ZhugePersistenceState(bool keyPresent, string raw)
    {
        _keyPresent = keyPresent;
        if (!keyPresent) return;

        try
        {
            Document doc = raw == null ? null : JsonSerializer.Deserialize<Document>(raw);
            if (doc?.Version == 1 && doc.Campaigns != null)
            {
                foreach (var record in doc.Campaigns)
                {
                    if (record == null || !record.IsValid() || !_saved.TryAdd(record.Slot, record))
                    {
                        IsCorrupt = true;
                        break;
                    }
                    record.UnlockedWorkshopLands ??= new();
                    record.MuNiuOperators ??= new();
                    record.MuNiuTools ??= new();
                }

                if (!IsCorrupt) return;
            }
        }
        catch (JsonException) { }

        IsCorrupt = true;
        _saved.Clear();
    }

    internal ZhugeCampaignState BindInitialCampaign(int slot, int biome)
    {
        if (IsCorrupt) return null;
        return new ZhugeCampaignState(slot, biome,
            _saved.TryGetValue(slot, out var record) && record.BiomeIndex == biome ? record : null);
    }

    internal bool TrySerializeStaged(IReadOnlyList<ZhugeCampaignState> slots, out string json)
    {
        json = null;
        if (IsCorrupt) return false;

        var records = new List<ZhugeCampaignRecord>();
        for (int i = 0; i < slots.Count; i++)
        {
            var record = slots[i]?.CopyStaged(i);
            if (record != null) records.Add(record);
        }

        if (records.Count == 0 && !_keyPresent) return false;
        json = JsonSerializer.Serialize(new Document { Version = 1, Campaigns = records });
        return true;
    }

    internal void MarkWritten() => _keyPresent = true;
}

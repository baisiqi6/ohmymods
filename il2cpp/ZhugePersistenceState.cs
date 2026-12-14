using System;
using System.Collections.Generic;
using System.Text.Json;

namespace KingdomEnhancedMod;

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

    internal bool Unlocked => Visits >= ZhugeThreeVisitsReceipt.RequiredVisits;
    internal bool HasState => Visits > 0 || CottageX.HasValue;
    internal ZhugeCampaignRecord Copy() => (ZhugeCampaignRecord)MemberwiseClone();

    internal bool IsValid()
        => Slot >= 0 && BiomeIndex >= 0 && Visits >= 0 && Visits <= ZhugeThreeVisitsReceipt.RequiredVisits
            && (CottageX.HasValue ? CottageLand > 0 && float.IsFinite(CottageX.Value) : CottageLand == -1)
            && (LastBloodMoonAutoReign >= 0 ? Unlocked && LastBloodMoonAutoDay >= 0
                : LastBloodMoonAutoReign == -1 && LastBloodMoonAutoDay == -1)
            && (LastPrayerAbsHours.HasValue ? Unlocked && LastPrayerReign >= 0
                && double.IsFinite(LastPrayerAbsHours.Value) && LastPrayerAbsHours.Value >= 0d
                : LastPrayerReign == -1);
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

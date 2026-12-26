using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KingdomEnhancedMod;

internal static class CitizenSettlementPolicy
{
    internal const float DefaultGroundY = 0.875f;
    internal static float ResolveGroundY(bool hasGroundCollider, float groundMaxY)
        => hasGroundCollider && float.IsFinite(groundMaxY) ? groundMaxY : DefaultGroundY;

    internal const int AtlasWidth = 576, AtlasHeight = 384, AtlasColumns = 2, AtlasRows = 4,
        FrameWidth = 288, FrameHeight = 96, FrameCount = 8, FramesPerLevel = 4;
    internal const int SignAtlasWidth = 96, SignAtlasHeight = 48, SignAtlasColumns = 2, SignAtlasRows = 1,
        SignFrameWidth = 48, SignFrameHeight = 48, SignFrameCount = 2;
    internal const float PixelsPerUnit = 32f, FrameSeconds = 0.35f;
    internal const int MinLevel = 1, MaxLevel = 3, Level2UpgradePrice = 12, Level3UpgradePrice = 16,
        MaxLevel3Capacity = 6;
    internal const float BeggarCampSpawnIntervalSeconds = 120f, DefaultNativeCooldownSeconds = 240f;
    internal const float SignOffsetX = 2.35f, SignRadius = 0.85f, WellOffsetX = 0f, WellRadius = 2.2f,
        WellStaminaRecoveryPerSecond = 0.40f, WellTiredClearThreshold = 0.40f, WellFeedbackIntervalSeconds = 1.4f,
        LeftStallOffsetX = -1.55f, RightStallOffsetX = 1.55f;

    private static readonly float[] VillageOffsets = { -2.8f, -1.1f, 1.1f, 2.8f };
    private static readonly float[] TownOffsets = { -3.3f, -2f, -0.8f, 0.8f, 2f, 3.3f };

    internal static int MaxCitizens(int level) => level switch { 2 => 4, 3 => 6, _ => 1 };
    internal static float ComputeCooldown(float nativeCooldown, int level)
    {
        float safeNative = float.IsFinite(nativeCooldown) && nativeCooldown > 0f ? nativeCooldown : DefaultNativeCooldownSeconds;
        return level switch
        {
            2 => MathF.Min(safeNative, 0.5f * (safeNative + BeggarCampSpawnIntervalSeconds)),
            3 => MathF.Min(safeNative, BeggarCampSpawnIntervalSeconds),
            _ => safeNative
        };
    }

    internal static int UpgradePrice(int currentLevel) => currentLevel switch { 1 => Level2UpgradePrice, 2 => Level3UpgradePrice, _ => 0 };
    internal static bool IsUpgradeUnlocked(int currentLevel, bool stoneUnlocked, bool ironUnlocked)
        => currentLevel switch { 1 => stoneUnlocked, 2 => ironUnlocked, _ => false };
    internal static float CitizenOffset(int level, int index) => level switch
    {
        2 => VillageOffsets[index],
        3 => TownOffsets[index],
        _ => 0f
    };
    internal static (int X, int Y) FrameOrigin(int frame)
    {
        if (frame < 0 || frame >= FrameCount) throw new ArgumentOutOfRangeException(nameof(frame));
        return (frame % AtlasColumns * FrameWidth, (AtlasRows - 1 - frame / AtlasColumns) * FrameHeight);
    }
    internal static (int X, int Y) SignFrameOrigin(int frame)
    {
        if (frame < 0 || frame >= SignFrameCount) throw new ArgumentOutOfRangeException(nameof(frame));
        return (frame * SignFrameWidth, 0);
    }
    internal static int QuantizeX(float x) => checked((int)MathF.Round(x * 100f));
    internal static bool MatchKey(int a, int b, int tolerance = 25) => Math.Abs((long)a - b) <= tolerance;
    internal static float RecoverStamina(float stamina, float dt)
        => Math.Min(1f, stamina + Math.Max(0f, dt) * WellStaminaRecoveryPerSecond);
    internal static bool CoinsPaid(int before, int after, int price)
        => price > 0 && before >= price && after >= 0 && after <= before - price;
}

internal readonly record struct CitizenSettlementRecord(string Campaign, int Land, int Key, int Level);

internal sealed class CitizenSettlementSaveDocument
{
    internal List<string> Campaigns { get; } = new();
    internal SortedDictionary<int, string> Challenges { get; } = new();
    internal List<CitizenSettlementRecord> Settlements { get; } = new();

    internal int GetLevel(string campaign, int land, int key)
    {
        int index = Find(campaign, land, key);
        return index < 0 ? 1 : Settlements[index].Level;
    }

    private int Find(string campaign, int land, int key)
    {
        int best = -1;
        long distance = 26;
        for (int i = 0; i < Settlements.Count; i++)
        {
            var item = Settlements[i];
            long delta = Math.Abs((long)item.Key - key);
            if (item.Campaign == campaign && item.Land == land && delta < distance)
            {
                best = i;
                distance = delta;
            }
        }
        return best;
    }

    internal bool SetLevel(string campaign, int land, int key, int level)
    {
        if (!ValidGuid(campaign) || (!Campaigns.Contains(campaign) && !Challenges.ContainsValue(campaign))
            || land < 0 || level < 1 || level > 3) return false;
        int index = Find(campaign, land, key);
        if (index >= 0)
        {
            if (level == 1) Settlements.RemoveAt(index);
            else Settlements[index] = Settlements[index] with { Level = level };
        }
        else if (level > 1) Settlements.Add(new(campaign, land, key, level));
        return true;
    }

    internal void DeleteIsland(string campaign, int land) => Settlements.RemoveAll(item => item.Campaign == campaign && item.Land == land);
    internal void Prune() => Settlements.RemoveAll(item => !Campaigns.Contains(item.Campaign) && !Challenges.ContainsValue(item.Campaign));

    internal string Encode()
    {
        var lines = new List<string> { "v1" };
        foreach (string campaign in Campaigns) lines.Add("C|" + campaign);
        foreach (var challenge in Challenges) lines.Add(FormattableString.Invariant($"H|{challenge.Key}|{challenge.Value}"));
        foreach (var item in Settlements.OrderBy(r => r.Campaign, StringComparer.Ordinal).ThenBy(r => r.Land).ThenBy(r => r.Key))
            lines.Add(FormattableString.Invariant($"S|{item.Campaign}|{item.Land}|{item.Key}|{item.Level}"));
        return string.Join("\n", lines);
    }

    internal static CitizenSettlementSaveDocument Decode(string text)
    {
        var document = new CitizenSettlementSaveDocument();
        if (string.IsNullOrEmpty(text)) return document;
        string[] lines = text.Split('\n');
        if (lines[0].TrimEnd('\r') != "v1") return document;
        for (int i = 1; i < lines.Length; i++)
        {
            string[] p = lines[i].TrimEnd('\r').Split('|');
            if (p[0] == "C")
                // Keep exact slot alignment for trailing campaigns even if a C row is malformed or duplicate.
                document.Campaigns.Add(p.Length == 2 && ValidGuid(p[1]) && !document.Campaigns.Contains(p[1]) ? p[1] : "");
            else if (p.Length == 3 && p[0] == "H" && Integer(p[1], out int id) && id > 0 && ValidGuid(p[2]))
                document.Challenges.TryAdd(id, p[2]);
        }
        for (int i = 1; i < lines.Length; i++)
        {
            string[] p = lines[i].TrimEnd('\r').Split('|');
            if (p.Length == 5 && p[0] == "S" && ValidGuid(p[1]) && Integer(p[2], out int land)
                && Integer(p[3], out int key) && Integer(p[4], out int level) && level >= 2 && level <= 3)
                document.SetLevel(p[1], land, key, level);
        }
        return document;
    }

    internal static bool ValidGuid(string value) => Guid.TryParseExact(value, "N", out var guid) && guid != Guid.Empty;
    private static bool Integer(string value, out int result) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
}

internal static class CitizenSettlementSyncCodec
{
    internal const byte ChannelCitizenSettlement = 17, ProtocolVersion = 1, KindSnapshot = 1,
        KindPurchaseRequest = 2, KindPurchaseResult = 3, KindPurchaseArm = 4, KindPurchaseArmResult = 5;
    internal const int MaxPayloadBytes = 192, MaxSettlementsPerPacket = 14;
    private const int Header = 13, Entry = 11, PurchaseBytes = 15, ResultBytes = 14;

    internal readonly record struct Settlement(int Key, float WorldX, int Level, bool Sheltered, int AvailableCitizens = 0);
    internal readonly record struct PurchaseRequest(int Land, uint Id, int Key, int Level, int Price);
    internal readonly record struct PurchaseResult(int Land, uint Id, int Key, bool Approved);

    internal static byte[] EncodeSnapshot(int land, uint revision, int page, int pages, IReadOnlyList<Settlement> settlements)
    {
        if (!ValidScope(land, revision) || pages < 1 || pages > 255 || page < 0 || page >= pages
            || settlements.Count > MaxSettlementsPerPacket) throw new ArgumentException("Invalid snapshot");
        var packet = new byte[Header + settlements.Count * Entry];
        WriteScope(packet, land, revision);
        packet[9] = (byte)page;
        packet[10] = (byte)pages;
        packet[11] = (byte)settlements.Count;
        for (int i = 0; i < settlements.Count; i++)
        {
            var s = settlements[i];
            if (!ValidSettlement(s)) throw new ArgumentException("Invalid settlement");
            int offset = Header + i * Entry;
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(offset), s.Key);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(offset + 4), BitConverter.SingleToInt32Bits(s.WorldX));
            packet[offset + 8] = (byte)s.Level;
            packet[offset + 9] = s.Sheltered ? (byte)1 : (byte)0;
            packet[offset + 10] = (byte)s.AvailableCitizens;
        }
        return packet;
    }

    internal static bool TryDecodeSnapshot(ReadOnlySpan<byte> packet, out int land, out uint revision,
        out int page, out int pages, out Settlement[] settlements)
    {
        page = pages = 0;
        settlements = null;
        if (!ReadScope(packet, out land, out revision) || packet.Length < Header) return false;
        page = packet[9]; pages = packet[10]; int count = packet[11];
        if (pages == 0 || page >= pages || count > MaxSettlementsPerPacket || packet[12] != 0
            || packet.Length != Header + count * Entry || (pages > 1 && count == 0)) return false;
        var rows = new Settlement[count];
        var keys = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            int offset = Header + i * Entry;
            var row = new Settlement(BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(offset)),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(offset + 4))),
                packet[offset + 8], packet[offset + 9] == 1, packet[offset + 10]);
            if (packet[offset + 9] > 1 || !ValidSettlement(row) || !keys.Add(row.Key)) return false;
            rows[i] = row;
        }
        settlements = rows;
        return true;
    }

    internal static byte[] EncodePurchaseRequest(PurchaseRequest request)
    {
        if (!ValidScope(request.Land, request.Id) || !ValidPurchase(request.Level, request.Price)) throw new ArgumentException("Invalid purchase");
        var packet = new byte[PurchaseBytes];
        WriteScope(packet, request.Land, request.Id);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(9), request.Key);
        packet[13] = (byte)request.Level;
        packet[14] = (byte)request.Price;
        return packet;
    }

    internal static bool TryDecodePurchaseRequest(ReadOnlySpan<byte> packet, out PurchaseRequest request)
    {
        request = default;
        if (packet.Length != PurchaseBytes || !ReadScope(packet, out int land, out uint id)
            || !ValidPurchase(packet[13], packet[14])) return false;
        request = new(land, id, BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(9)), packet[13], packet[14]);
        return true;
    }

    internal static byte[] EncodePurchaseResult(PurchaseResult result)
    {
        if (!ValidScope(result.Land, result.Id)) throw new ArgumentException("Invalid result");
        var packet = new byte[ResultBytes];
        WriteScope(packet, result.Land, result.Id);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(9), result.Key);
        packet[13] = result.Approved ? (byte)1 : (byte)0;
        return packet;
    }

    internal static bool TryDecodePurchaseResult(ReadOnlySpan<byte> packet, out PurchaseResult result)
    {
        result = default;
        if (packet.Length != ResultBytes || !ReadScope(packet, out int land, out uint id) || packet[13] > 1) return false;
        result = new(land, id, BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(9)), packet[13] == 1);
        return true;
    }

    private static bool ValidPurchase(int level, int price) => level is 1 or 2 && CitizenSettlementPolicy.UpgradePrice(level) == price;
    private static bool ValidScope(int land, uint id) => land >= 0 && land <= 64 && id != 0;
    private static bool ValidSettlement(Settlement s) => s.Level is >= 1 and <= 3 && (!s.Sheltered || s.Level >= 2)
        && s.AvailableCitizens >= 0 && s.AvailableCitizens <= CitizenSettlementPolicy.MaxCitizens(s.Level)
        && float.IsFinite(s.WorldX) && Math.Abs(s.WorldX) < 100000f
        && CitizenSettlementPolicy.MatchKey(s.Key, CitizenSettlementPolicy.QuantizeX(s.WorldX));

    private static void WriteScope(Span<byte> packet, int land, uint id)
    {
        packet[0] = ProtocolVersion;
        BinaryPrimitives.WriteInt32LittleEndian(packet.Slice(1), land);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.Slice(5), id);
    }

    private static bool ReadScope(ReadOnlySpan<byte> packet, out int land, out uint id)
    {
        land = 0; id = 0;
        if (packet.Length < 9 || packet.Length > MaxPayloadBytes || packet[0] != ProtocolVersion) return false;
        land = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(1));
        id = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(5));
        return ValidScope(land, id);
    }
}

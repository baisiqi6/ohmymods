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

    internal const int AtlasWidth = 320, AtlasHeight = 416, AtlasColumns = 2, AtlasRows = 4,
        FrameWidth = 160, FrameHeight = 104, FrameCount = 8, FramesPerLevel = 4;
    internal const int SignAtlasWidth = 96, SignAtlasHeight = 48, SignAtlasColumns = 2, SignAtlasRows = 1,
        SignFrameWidth = 48, SignFrameHeight = 48, SignFrameCount = 2;
    internal const float PixelsPerUnit = 32f, FrameSeconds = 0.35f;
    internal const int MinLevel = 1, MaxLevel = 3, Level2UpgradePrice = 12, Level3UpgradePrice = 16,
        MaxLevel3Capacity = 6;
    internal const float Level2SpawnIntervalSeconds = 150f, Level3SpawnIntervalSeconds = 90f, DefaultNativeCooldownSeconds = 240f;
    internal const float SignOffsetX = 2.25f, SignRadius = 0.85f, WellOffsetX = 0f, WellRadius = 2.2f,
        WellStaminaRecoveryPerSecond = 0.40f, WellTiredClearThreshold = 0.40f, WellFeedbackIntervalSeconds = 1.4f,
        LeftStallOffsetX = -1.40625f, RightStallOffsetX = 1.40625f;

    internal const float SettlementHalfWidth = FrameWidth / PixelsPerUnit * 0.5f;
    internal const float NativeHouseHalfWidth = 1.5f;
    internal const float NativeHouseDoorHalfSpan = 1.25f;
    internal static float MaxVisualOffsetX => MathF.Max(0f, SettlementHalfWidth - NativeHouseDoorHalfSpan);
    internal const float BuildingZOffset = 0.02f, SignZOffset = -0.004f, DropZOffset = -0.006f;
    internal const float FarmhouseHalfWidth = 2.2f, FarmlandHalfWidth = 1.625f, NativeShopMinHalfWidth = 2.4f;
    internal const float WallMargin = 0.5f;
    internal const int ObstaclePriorityStandard = 1, ObstaclePriorityHigh = 2;

    internal readonly record struct SettlementObstacle(float MinX, float MaxX, int Priority = ObstaclePriorityStandard);
    internal readonly record struct SettlementLayoutInput(int Key, float HouseX, int Level, float? MinBoundX, float? MaxBoundX);

    internal static float ComputeVisualOffsetX(float houseX, float halfWidth, float maxOffset,
        float? minBoundX, float? maxBoundX, IReadOnlyList<SettlementObstacle> obstacles)
    {
        if (!float.IsFinite(houseX) || !float.IsFinite(halfWidth) || halfWidth <= 0f || !float.IsFinite(maxOffset)) return 0f;
        float maxOff = MathF.Max(0f, maxOffset);
        float leftLimit = minBoundX is float left && float.IsFinite(left) && houseX >= left
            ? left + halfWidth - houseX : -maxOff;
        float rightLimit = maxBoundX is float right && float.IsFinite(right) && houseX <= right
            ? right - halfWidth - houseX : maxOff;
        float low = Math.Clamp(MathF.Min(leftLimit, rightLimit), -maxOff, maxOff);
        float high = Math.Clamp(MathF.Max(leftLimit, rightLimit), -maxOff, maxOff);

        var nearby = new List<SettlementObstacle>();
        float minX = houseX + low - halfWidth - WallMargin, maxX = houseX + high + halfWidth + WallMargin;
        if (obstacles != null)
            foreach (var obstacle in obstacles)
                if (float.IsFinite(obstacle.MinX) && float.IsFinite(obstacle.MaxX) && obstacle.MinX < obstacle.MaxX
                    && obstacle.MaxX > minX && obstacle.MinX < maxX)
                    nearby.Add(obstacle);
        // Host and client may enumerate the same obstacles in a different order.
        nearby.Sort((a, b) =>
        {
            int order = a.MinX.CompareTo(b.MinX);
            if (order == 0) order = a.MaxX.CompareTo(b.MaxX);
            return order == 0 ? a.Priority.CompareTo(b.Priority) : order;
        });

        float bestOffset = Math.Clamp(0f, low, high);
        var best = Evaluate(bestOffset);
        if (best.TotalOverlap == 0f) return Math.Clamp(MathF.Round(bestOffset * 100f) / 100f, low, high);
        Consider(low);
        Consider(high);
        foreach (var obstacle in nearby)
        {
            Consider(Math.Clamp(obstacle.MaxX + halfWidth - houseX, low, high));
            Consider(Math.Clamp(obstacle.MinX - halfWidth - houseX, low, high));
        }
        for (float offset = low; offset < high && offset + 0.25f > offset; offset += 0.25f)
            Consider(offset);

        return Math.Clamp(MathF.Round(bestOffset * 100f) / 100f, low, high);

        (float WeightedOverlap, float HighOverlap, float TotalOverlap) Evaluate(float offset)
        {
            float sMin = houseX + offset - halfWidth, sMax = houseX + offset + halfWidth;
            float weighted = 0f, highPriority = 0f, total = 0f;
            foreach (var obstacle in nearby)
            {
                float overlap = MathF.Min(sMax, obstacle.MaxX) - MathF.Max(sMin, obstacle.MinX);
                if (overlap <= 0f) continue;
                bool important = obstacle.Priority >= ObstaclePriorityHigh;
                if (important) highPriority += overlap;
                weighted += overlap * (important ? 4f : 1f);
                total += overlap;
            }
            return (weighted, highPriority, total);
        }

        void Consider(float offset)
        {
            var score = Evaluate(offset);
            int order = Compare(score.WeightedOverlap, best.WeightedOverlap);
            if (order == 0) order = Compare(score.HighOverlap, best.HighOverlap);
            if (order == 0) order = Compare(score.TotalOverlap, best.TotalOverlap);
            if (order == 0) order = Compare(MathF.Abs(offset), MathF.Abs(bestOffset));
            if (order < 0 || (order == 0 && offset > bestOffset))
            {
                bestOffset = offset;
                best = score;
            }
        }

        static int Compare(float a, float b) => MathF.Abs(a - b) <= 1e-4f ? 0 : a.CompareTo(b);
    }

    internal static float[] ComputeCanonicalVisualOffsets(IReadOnlyList<SettlementLayoutInput> settlements,
        IReadOnlyList<SettlementObstacle> staticObstacles, float halfWidth = SettlementHalfWidth, float? maxOffset = null)
    {
        var offsets = new float[settlements.Count];
        var order = Enumerable.Range(0, settlements.Count)
            .OrderBy(i => settlements[i].Key).ThenBy(i => settlements[i].HouseX).ThenBy(i => i).ToArray();
        var obstacles = new List<SettlementObstacle>();
        for (int pos = 0; pos < order.Length; pos++)
        {
            int idx = order[pos];
            var settlement = settlements[idx];
            if (settlement.Level < 2) continue;
            obstacles.Clear();
            obstacles.AddRange(staticObstacles);
            for (int otherPos = 0; otherPos < order.Length; otherPos++)
            {
                if (otherPos == pos) continue;
                int otherIdx = order[otherPos];
                var other = settlements[otherIdx];
                bool resolved = otherPos < pos && other.Level >= 2;
                float center = other.HouseX + (resolved ? offsets[otherIdx] : 0f);
                float width = resolved ? halfWidth : NativeHouseHalfWidth;
                obstacles.Add(new(center - width, center + width));
            }
            offsets[idx] = ComputeVisualOffsetX(settlement.HouseX, halfWidth,
                maxOffset ?? MathF.Max(0f, halfWidth - NativeHouseDoorHalfSpan),
                settlement.MinBoundX, settlement.MaxBoundX, obstacles);
        }
        return offsets;
    }

    internal static float ClampInsideWalls(float x, float houseX, float? wallLeft, float? wallRight,
        float margin = WallMargin)
    {
        if (wallLeft is float left && wallRight is float right && float.IsFinite(left) && float.IsFinite(right)
            && houseX > left && houseX < right && right - left > 2f * margin)
            return Math.Clamp(x, left + margin, right - margin);
        return x;
    }

    internal static float ResolveSignWorldX(float houseX, int level, float visualOffsetX, float? wallLeft, float? wallRight)
    {
        float x = houseX + (level >= 2 ? visualOffsetX : 0f) + SignOffsetX;
        return level >= 2 ? ClampInsideWalls(x, houseX, wallLeft, wallRight) : x;
    }

    internal static bool IsWithinSignRange(float playerX, float signX, float margin)
        => float.IsFinite(playerX) && float.IsFinite(signX) && MathF.Abs(playerX - signX) <= SignRadius + margin;

    private static readonly float[] VillageOffsets = { -1.50f, -0.8125f, 0.8125f, 1.50f };
    private static readonly float[] TownOffsets = { -1.875f, -1.3125f, -0.75f, 0.75f, 1.3125f, 1.875f };

    internal static int MaxCitizens(int level) => level switch { 2 => 4, 3 => 6, _ => 1 };
    internal static float ComputeCooldown(float nativeCooldown, int level)
    {
        float safeNative = float.IsFinite(nativeCooldown) && nativeCooldown > 0f ? nativeCooldown : DefaultNativeCooldownSeconds;
        return level switch
        {
            2 => MathF.Min(safeNative, Level2SpawnIntervalSeconds),
            3 => MathF.Min(safeNative, Level3SpawnIntervalSeconds),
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

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace KingdomEnhancedMod;

// Five durable market slots fit in one bounded snapshot page.
internal static class TradingPostCaravanSyncCodec
{
    internal const byte Version = 1, Snapshot = 1, Arm = 2, ArmResult = 3, Request = 4, Receipt = 5, Pose = 6, Warp = 7, Payout = 8, PayoutAck = 9;
    internal const int MaxPayloadBytes = 192;
    internal enum PurchaseKind : byte { Rebuild, Dispatch, Market, Recruit }
    internal readonly record struct Purchase(int Land, uint Id, PurchaseKind Kind, int Key, ForeignMercenaryKind Mercenary, int Price);
    internal readonly record struct Result(Purchase Purchase, bool Approved);
    internal readonly record struct Position(int Land, uint Revision, CaravanState State, float X, int Direction, int CompletedStops = 0);
    internal readonly record struct Teleport(int Land, uint Revision, float From, float To);
    internal readonly record struct PayoutGrant(int Land, uint Id, int Coins);
    internal readonly record struct PayoutReceipt(int Land, uint Id, int Credited);

    private static void Write(Span<byte> bytes, int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes[offset..], value);
    private static int Read(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
    private static bool ValidScope(int land, uint revision) => land is >= 0 and <= 64 && revision != 0;
    private static bool ValidKey(int key) => Math.Abs((long)key) < 10000000;
    private static byte[] Header(int length, int land, uint id)
    {
        if (!ValidScope(land, id)) throw new ArgumentException("Invalid scope");
        var bytes = new byte[length];
        bytes[0] = Version; Write(bytes, 1, land); Write(bytes, 5, unchecked((int)id));
        return bytes;
    }
    private static bool Scope(ReadOnlySpan<byte> bytes, out int land, out uint id)
    {
        land = 0; id = 0;
        if (bytes.Length < 9 || bytes.Length > MaxPayloadBytes || bytes[0] != Version) return false;
        land = Read(bytes, 1); id = unchecked((uint)Read(bytes, 5));
        return ValidScope(land, id);
    }
    internal static int Price(PurchaseKind kind, ForeignMercenaryKind mercenary) => kind switch
    {
        PurchaseKind.Rebuild => TradingPostCaravanPolicy.PostRebuildPrice,
        PurchaseKind.Dispatch => TradingPostCaravanPolicy.CaravanDispatchPrice,
        PurchaseKind.Market => TradingPostCaravanPolicy.PortalMarketBuildPrice,
        PurchaseKind.Recruit when (int)mercenary < ForeignMercenaryCatalog.Count => ForeignMercenaryCatalog.Get(mercenary).RecruitPrice,
        _ => 0
    };
    private static bool ValidPurchase(Purchase p) => ValidScope(p.Land, p.Id) && ValidKey(p.Key)
        && (int)p.Mercenary < ForeignMercenaryCatalog.Count && p.Price > 0 && p.Price == Price(p.Kind, p.Mercenary);
    internal static byte[] EncodePurchase(Purchase p)
    {
        if (!ValidPurchase(p)) throw new ArgumentException("Invalid purchase");
        var bytes = Header(16, p.Land, p.Id);
        bytes[9] = (byte)p.Kind; Write(bytes, 10, p.Key); bytes[14] = (byte)p.Mercenary; bytes[15] = (byte)p.Price;
        return bytes;
    }
    internal static bool TryPurchase(ReadOnlySpan<byte> bytes, out Purchase p)
    {
        p = default;
        if (bytes.Length != 16 || !Scope(bytes, out int land, out uint id)) return false;
        p = new(land, id, (PurchaseKind)bytes[9], Read(bytes, 10), (ForeignMercenaryKind)bytes[14], bytes[15]);
        return ValidPurchase(p);
    }
    internal static byte[] EncodeResult(Result result)
    {
        var bytes = EncodePurchase(result.Purchase);
        Array.Resize(ref bytes, 17);
        bytes[16] = result.Approved ? (byte)1 : (byte)0;
        return bytes;
    }
    internal static bool TryResult(ReadOnlySpan<byte> bytes, out Result result)
    {
        result = default;
        if (bytes.Length != 17 || bytes[16] > 1 || !TryPurchase(bytes[..16], out var purchase)) return false;
        result = new(purchase, bytes[16] == 1);
        return true;
    }
    internal static byte[] EncodeSnapshot(int land, uint revision, TradingPostCaravanSaveDocument.Island island)
    {
        var post = island.Post;
        if (island.Markets.Count > ForeignMercenaryCatalog.Count || post.ChestCoins < 0 || post.ChestCoins > 500
            || !post.Built && post.ChestCoins != 0 || post.Built && !post.PostKey.HasValue
            || post.PostKey is int key && !ValidKey(key)
            || island.Markets.Select(m => m.Kind).Distinct().Count() != island.Markets.Count) throw new ArgumentException("Invalid island");
        var bytes = Header(19 + island.Markets.Count * 6, land, revision);
        bytes[9] = post.PostKey.HasValue ? (byte)1 : (byte)0;
        Write(bytes, 10, post.PostKey ?? 0);
        bytes[14] = post.Built ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(15), (ushort)post.ChestCoins);
        bytes[17] = 0; // page 0
        bytes[18] = (byte)island.Markets.Count;
        int offset = 19;
        foreach (var market in island.Markets)
        {
            if (!ValidKey(market.Key) || (int)market.Kind >= ForeignMercenaryCatalog.Count) throw new ArgumentException("Invalid market");
            Write(bytes, offset, market.Key);
            bytes[offset + 4] = (byte)market.Kind; bytes[offset + 5] = market.Built ? (byte)1 : (byte)0;
            offset += 6;
        }
        return bytes;
    }
    internal static bool TrySnapshot(ReadOnlySpan<byte> bytes, out int land, out uint revision, out TradingPostCaravanSaveDocument.Island island)
    {
        island = null;
        if (!Scope(bytes, out land, out revision) || bytes.Length < 19 || bytes[9] > 1 || bytes[14] > 1 || bytes[17] != 0
            || bytes[18] > ForeignMercenaryCatalog.Count || bytes.Length != 19 + bytes[18] * 6) return false;
        int key = Read(bytes, 10), coins = BinaryPrimitives.ReadUInt16LittleEndian(bytes[15..]);
        if (!ValidKey(key) || coins > 500 || bytes[14] == 0 && coins != 0 || bytes[9] == 0 && (key != 0 || bytes[14] != 0)) return false;
        var candidate = new TradingPostCaravanSaveDocument.Island { Post = new(bytes[9] == 1 ? key : null, bytes[14] == 1, coins) };
        for (int offset = 19; offset < bytes.Length; offset += 6)
        {
            int mk = Read(bytes, offset), kind = bytes[offset + 4];
            if (!ValidKey(mk) || kind >= ForeignMercenaryCatalog.Count || bytes[offset + 5] > 1
                || candidate.Markets.Any(m => m.Kind == (ForeignMercenaryKind)kind || Math.Abs((long)m.Key - mk) <= 25)) return false;
            candidate.Markets.Add(new(mk, (ForeignMercenaryKind)kind, bytes[offset + 5] == 1));
        }
        island = candidate;
        return true;
    }
    internal static byte[] EncodePose(Position p)
    {
        if (!TradingPostCaravanPolicy.ValidX(p.X) || p.Direction is not (-1 or 1) || p.State > CaravanState.Retreating
            || p.CompletedStops < 0 || p.CompletedStops > ushort.MaxValue) throw new ArgumentException();
        var bytes = Header(17, p.Land, p.Revision);
        bytes[9] = (byte)p.State; Write(bytes, 10, BitConverter.SingleToInt32Bits(p.X)); bytes[14] = (byte)(p.Direction == 1 ? 1 : 0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(15), (ushort)p.CompletedStops);
        return bytes;
    }
    internal static bool TryPose(ReadOnlySpan<byte> bytes, out Position p)
    {
        p = default;
        if (bytes.Length != 17 || !Scope(bytes, out int land, out uint id) || bytes[9] > (byte)CaravanState.Retreating || bytes[14] > 1) return false;
        float x = BitConverter.Int32BitsToSingle(Read(bytes, 10));
        if (!TradingPostCaravanPolicy.ValidX(x)) return false;
        p = new(land, id, (CaravanState)bytes[9], x, bytes[14] == 1 ? 1 : -1, BinaryPrimitives.ReadUInt16LittleEndian(bytes[15..]));
        return true;
    }
    internal static byte[] EncodeWarp(Teleport p)
    {
        if (!TradingPostCaravanPolicy.ValidX(p.From) || !TradingPostCaravanPolicy.ValidX(p.To)) throw new ArgumentException();
        var bytes = Header(17, p.Land, p.Revision);
        Write(bytes, 9, BitConverter.SingleToInt32Bits(p.From)); Write(bytes, 13, BitConverter.SingleToInt32Bits(p.To));
        return bytes;
    }
    internal static bool TryWarp(ReadOnlySpan<byte> bytes, out Teleport p)
    {
        p = default;
        if (bytes.Length != 17 || !Scope(bytes, out int land, out uint id)) return false;
        float from = BitConverter.Int32BitsToSingle(Read(bytes, 9)), to = BitConverter.Int32BitsToSingle(Read(bytes, 13));
        if (!TradingPostCaravanPolicy.ValidX(from) || !TradingPostCaravanPolicy.ValidX(to)) return false;
        p = new(land, id, from, to);
        return true;
    }
    internal static byte[] EncodePayout(PayoutGrant p)
    {
        if (p.Coins is < 1 or > 10) throw new ArgumentException();
        var bytes = Header(10, p.Land, p.Id);
        bytes[9] = (byte)p.Coins;
        return bytes;
    }
    internal static bool TryPayout(ReadOnlySpan<byte> bytes, out PayoutGrant p)
    {
        p = default;
        if (bytes.Length != 10 || !Scope(bytes, out int land, out uint id) || bytes[9] is < 1 or > 10) return false;
        p = new(land, id, bytes[9]);
        return true;
    }
    internal static byte[] EncodePayoutAck(PayoutReceipt r)
    {
        if (r.Credited is < 0 or > 10) throw new ArgumentException();
        var bytes = Header(10, r.Land, r.Id);
        bytes[9] = (byte)r.Credited;
        return bytes;
    }
    internal static bool TryPayoutAck(ReadOnlySpan<byte> bytes, out PayoutReceipt r)
    {
        r = default;
        if (bytes.Length != 10 || !Scope(bytes, out int land, out uint id) || bytes[9] > 10) return false;
        r = new(land, id, bytes[9]);
        return true;
    }
}

internal sealed class TradingPostCaravanHostPayout
{
    internal TradingPostCaravanSyncCodec.PayoutGrant? Pending { get; private set; }
    internal float NextRetryAt { get; private set; }
    internal int Attempts { get; private set; }

    internal bool Start(int land, uint id, int coins, float now, out TradingPostCaravanSyncCodec.PayoutGrant grant)
    {
        if (Pending.HasValue || coins <= 0) { grant = default; return false; }
        Pending = grant = new(land, id, coins);
        Attempts = 1;
        NextRetryAt = now + 0.5f;
        return true;
    }

    internal bool TryGetRetry(float now, bool online, bool clientPresent, int currentLand, out TradingPostCaravanSyncCodec.PayoutGrant grant)
    {
        if (!online || !clientPresent || Pending is not { } open || open.Land != currentLand || now < NextRetryAt)
        {
            grant = default;
            return false;
        }
        grant = open;
        return true;
    }

    internal void MarkRetrySent(float now)
    {
        Attempts++;
        NextRetryAt = now + Math.Min(1.5f, 0.5f * Attempts);
    }

    internal bool TryAcknowledge(TradingPostCaravanSyncCodec.PayoutReceipt ack, out int land, out int credited, out int refund)
    {
        if (Pending is not { } pending || ack.Land != pending.Land || ack.Id != pending.Id)
        {
            land = credited = refund = 0;
            return false;
        }
        Pending = null;
        Attempts = 0;
        NextRetryAt = 0f;
        land = pending.Land;
        credited = Math.Clamp(ack.Credited, 0, pending.Coins);
        refund = pending.Coins - credited;
        return true;
    }

    internal bool TryAbandon(bool online, bool clientPresent, int currentLand, bool sessionEnded, out int land, out int refund)
    {
        if (Pending is not { } open) { land = refund = 0; return false; }
        bool disconnected = !online || !clientPresent;
        bool switchedIsland = currentLand >= 0 && open.Land != currentLand;
        if (!sessionEnded && !disconnected && !switchedIsland)
        {
            land = refund = 0;
            return false;
        }
        Pending = null;
        Attempts = 0;
        NextRetryAt = 0f;
        land = open.Land;
        refund = open.Coins;
        return true;
    }

    internal void Clear()
    {
        Pending = null;
        Attempts = 0;
        NextRetryAt = 0f;
    }
}

internal sealed class TradingPostCaravanClientPayout
{
    internal uint LastId { get; private set; }
    internal int LastCredited { get; private set; }

    private static bool Newer(uint value, uint previous) => previous == 0 || unchecked((int)(value - previous)) > 0;

    internal bool TryBeginApply(TradingPostCaravanSyncCodec.PayoutGrant payout, int currentLand, bool enabled,
        out int maxCoinsToApply, out TradingPostCaravanSyncCodec.PayoutReceipt immediateAck)
    {
        maxCoinsToApply = 0;
        immediateAck = default;
        if (payout.Land != currentLand) return false;
        if (payout.Id == LastId)
        {
            immediateAck = new(currentLand, payout.Id, LastCredited);
            return true;
        }
        if (!Newer(payout.Id, LastId)) return false;
        if (!enabled)
        {
            LastId = payout.Id;
            LastCredited = 0;
            immediateAck = new(currentLand, payout.Id, 0);
            return true;
        }
        maxCoinsToApply = payout.Coins;
        return true;
    }

    internal TradingPostCaravanSyncCodec.PayoutReceipt CompleteApply(int currentLand, uint id, int credited)
    {
        LastId = id;
        LastCredited = Math.Max(0, credited);
        return new(currentLand, id, LastCredited);
    }

    internal void Reset()
    {
        LastId = 0;
        LastCredited = 0;
    }
}

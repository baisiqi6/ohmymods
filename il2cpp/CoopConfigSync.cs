using System;
using System.Buffers.Binary;

namespace KingdomEnhancedMod;

internal struct CoopSyncPayload
{
    internal int BiomeIndex;
    internal WorldConfigSnapshot Snapshot;
    internal bool NonNorseWorkerSpeedEnabled;
    internal bool NorsePeasantSpeedEnabled;
    internal bool BottomlessPurseEnabled;
}

internal static class CoopConfigSync
{
    internal const byte KindRequest = 1;
    internal const byte KindSnapshotChunk = 2;
    internal const byte KindAck = 3;
    internal const byte KindMismatch = 4;
    internal const int ChunkHeaderBytes = 20;
    internal const int MaxChunkDataBytes = CoopRpcTransport.MaxPayloadBytes - ChunkHeaderBytes;
    private const int MaxSnapshotBytes = 4096;
    private const int MaxChunks = 24;
    private const float RetrySeconds = 2f;
    private const float KeepAliveSeconds = 5f;
    private const int PlayerOne = 0;

    internal static readonly uint LocalSchemaHash;
    internal static readonly int SnapshotBytes;

    static CoopConfigSync()
    {
        var manifest = new PayloadCodec(CodecMode.Manifest);
        var payload = default(CoopSyncPayload);
        VisitFields(ref manifest, ref payload);
        LocalSchemaHash = manifest.Hash;
        SnapshotBytes = manifest.Offset;
#if BIE || ANDROID
        Runtime = CreateRuntime();
#endif
    }

    internal static bool TryEncode(CoopSyncPayload payload, Span<byte> destination)
    {
        if (!IsValidBiome(payload.BiomeIndex) || destination.Length != SnapshotBytes) return false;
        var writer = new PayloadCodec(CodecMode.Write, destination: destination);
        VisitFields(ref writer, ref payload);
        return writer.Valid;
    }

    internal static bool TryDecode(ReadOnlySpan<byte> source, out CoopSyncPayload payload)
    {
        payload = default;
        if (source.Length != SnapshotBytes) return false;
        var reader = new PayloadCodec(CodecMode.Read, source: source);
        var decoded = default(CoopSyncPayload);
        VisitFields(ref reader, ref decoded);
        if (!reader.Valid || !IsValidBiome(decoded.BiomeIndex)) return false;
        decoded.Snapshot = WorldConfigPresets.SanitizeForBiome(decoded.Snapshot, decoded.BiomeIndex);
        payload = decoded;
        return true;
    }

    private static bool IsValidBiome(int index)
        => index is >= WorldConfigProfiles.ClassicBiomeIndex and <= WorldConfigProfiles.EgyptBiomeIndex;

    // The declaration order and field overloads are the wire manifest.
    // The three HUD fields occupy reserved zero bytes and never populate the decoded snapshot.
    private static void VisitFields(ref PayloadCodec codec, ref CoopSyncPayload payload)
    {
        payload.BiomeIndex = codec.Field(nameof(payload.BiomeIndex), payload.BiomeIndex);
        ref var s = ref payload.Snapshot;
        s.Enabled = codec.Field(nameof(s.Enabled), s.Enabled);
        s.InfiniteMoney = codec.Field(nameof(s.InfiniteMoney), s.InfiniteMoney);
        s.NativeGemChestBonus = codec.Field(nameof(s.NativeGemChestBonus), s.NativeGemChestBonus);
        s.InfiniteSteedStamina = codec.Field(nameof(s.InfiniteSteedStamina), s.InfiniteSteedStamina);
        s.SpeedMultiplier = codec.Field(nameof(s.SpeedMultiplier), s.SpeedMultiplier);
        s.FastBuild = codec.Field(nameof(s.FastBuild), s.FastBuild);
        codec.Field(nameof(s.ShowCalendarHud), false);
        codec.Field(nameof(s.IslandMapEnabled), false);
        codec.Field(nameof(s.ShowPopulationHud), false);
        s.HoldPurchaseEnabled = codec.Field(nameof(s.HoldPurchaseEnabled), s.HoldPurchaseEnabled);
        s.DenseThicketsEnabled = codec.Field(nameof(s.DenseThicketsEnabled), s.DenseThicketsEnabled);
        s.FastForestRecedeEnabled = codec.Field(nameof(s.FastForestRecedeEnabled), s.FastForestRecedeEnabled);
        s.PetGuardEnabled = codec.Field(nameof(s.PetGuardEnabled), s.PetGuardEnabled);
        s.ArcherScatterEnabled = codec.Field(nameof(s.ArcherScatterEnabled), s.ArcherScatterEnabled);
        s.ArcherRateEnabled = codec.Field(nameof(s.ArcherRateEnabled), s.ArcherRateEnabled);
        s.ArcherImpactEnabled = codec.Field(nameof(s.ArcherImpactEnabled), s.ArcherImpactEnabled);
        s.HeroArcherEnabled = codec.Field(nameof(s.HeroArcherEnabled), s.HeroArcherEnabled);
        s.CrossbowRecruitmentRatio = codec.Field(nameof(s.CrossbowRecruitmentRatio), s.CrossbowRecruitmentRatio);
        s.MusketeerEnabled = codec.Field(nameof(s.MusketeerEnabled), s.MusketeerEnabled);
        s.CoinCourierEnabled = codec.Field(nameof(s.CoinCourierEnabled), s.CoinCourierEnabled);
        s.HeavyShieldEnabled = codec.Field(nameof(s.HeavyShieldEnabled), s.HeavyShieldEnabled);
        s.CoinCourierRecruitPrice = codec.Field(nameof(s.CoinCourierRecruitPrice), s.CoinCourierRecruitPrice);
        s.CoinCourierPurseCapacity = codec.Field(nameof(s.CoinCourierPurseCapacity), s.CoinCourierPurseCapacity);
        s.CoinCourierMaxCoinsPerVisit = codec.Field(nameof(s.CoinCourierMaxCoinsPerVisit), s.CoinCourierMaxCoinsPerVisit);
        s.CoinCourierKnightCooldown = codec.Field(nameof(s.CoinCourierKnightCooldown), s.CoinCourierKnightCooldown);
        s.ArcherVolleyCount = codec.Field(nameof(s.ArcherVolleyCount), s.ArcherVolleyCount);
        s.ArcherRateMultiplier = codec.Field(nameof(s.ArcherRateMultiplier), s.ArcherRateMultiplier);
        s.HermesHeadwearEnabled = codec.Field(nameof(s.HermesHeadwearEnabled), s.HermesHeadwearEnabled);
        s.HermesHeadwearChancePercent = codec.Field(nameof(s.HermesHeadwearChancePercent), s.HermesHeadwearChancePercent);
        s.BeggarSpawnIntervalSeconds = codec.Field(nameof(s.BeggarSpawnIntervalSeconds), s.BeggarSpawnIntervalSeconds);
        s.BeggarCampCapacity = codec.Field(nameof(s.BeggarCampCapacity), s.BeggarCampCapacity);
        s.MapSizeMultiplier = codec.Field(nameof(s.MapSizeMultiplier), s.MapSizeMultiplier);
        s.TowerSpotMultiplier = codec.Field(nameof(s.TowerSpotMultiplier), s.TowerSpotMultiplier);
        s.WallSpotMultiplier = codec.Field(nameof(s.WallSpotMultiplier), s.WallSpotMultiplier);
        s.CrossWorldMountsEnabled = codec.Field(nameof(s.CrossWorldMountsEnabled), s.CrossWorldMountsEnabled);
        s.FarmPastureEnabled = codec.Field(nameof(s.FarmPastureEnabled), s.FarmPastureEnabled);
        s.EnemyCountMultiplier = codec.Field(nameof(s.EnemyCountMultiplier), s.EnemyCountMultiplier);
        s.EnemyTimelineSpeed = codec.Field(nameof(s.EnemyTimelineSpeed), s.EnemyTimelineSpeed);
        s.EnemyDoubleHealth = codec.Field(nameof(s.EnemyDoubleHealth), s.EnemyDoubleHealth);
        s.GreedGrowBossEnabled = codec.Field(nameof(s.GreedGrowBossEnabled), s.GreedGrowBossEnabled);
        s.GreedGrowBossStartDay = codec.Field(nameof(s.GreedGrowBossStartDay), s.GreedGrowBossStartDay);
        s.GreedGrowBossMaxChancePercent = codec.Field(nameof(s.GreedGrowBossMaxChancePercent), s.GreedGrowBossMaxChancePercent);
        s.StaffCooldownMultiplier = codec.Field(nameof(s.StaffCooldownMultiplier), s.StaffCooldownMultiplier);
        s.FlailOfAnubisCooldownMultiplier = codec.Field(nameof(s.FlailOfAnubisCooldownMultiplier), s.FlailOfAnubisCooldownMultiplier);
        s.CrossWorldArtefactsEnabled = codec.Field(nameof(s.CrossWorldArtefactsEnabled), s.CrossWorldArtefactsEnabled);
        s.OtherArtefactCooldownMultiplier = codec.Field(nameof(s.OtherArtefactCooldownMultiplier), s.OtherArtefactCooldownMultiplier);
        s.FlailOfAnubisWarriorCount = codec.Field(nameof(s.FlailOfAnubisWarriorCount), s.FlailOfAnubisWarriorCount);
        s.FlailOfAnubisGreeceSquadCount = codec.Field(nameof(s.FlailOfAnubisGreeceSquadCount), s.FlailOfAnubisGreeceSquadCount);
        s.FlailOfAnubisNorseSquadCount = codec.Field(nameof(s.FlailOfAnubisNorseSquadCount), s.FlailOfAnubisNorseSquadCount);
        s.SteedCooldownMultiplier = codec.Field(nameof(s.SteedCooldownMultiplier), s.SteedCooldownMultiplier);
        s.AutoTaxCollectionEnabled = codec.Field(nameof(s.AutoTaxCollectionEnabled), s.AutoTaxCollectionEnabled);
        s.AutoRestockWorkersEnabled = codec.Field(nameof(s.AutoRestockWorkersEnabled), s.AutoRestockWorkersEnabled);
        s.AutoRestockArchersEnabled = codec.Field(nameof(s.AutoRestockArchersEnabled), s.AutoRestockArchersEnabled);
        s.AutoRestockNinjasEnabled = codec.Field(nameof(s.AutoRestockNinjasEnabled), s.AutoRestockNinjasEnabled);
        s.AutoRestockBerserkersEnabled = codec.Field(nameof(s.AutoRestockBerserkersEnabled), s.AutoRestockBerserkersEnabled);
        s.AutoRestockPeasantsEnabled = codec.Field(nameof(s.AutoRestockPeasantsEnabled), s.AutoRestockPeasantsEnabled);
        s.AutoRestockFarmersEnabled = codec.Field(nameof(s.AutoRestockFarmersEnabled), s.AutoRestockFarmersEnabled);
        s.AutoRestockCatapultBarrelsEnabled = codec.Field(nameof(s.AutoRestockCatapultBarrelsEnabled), s.AutoRestockCatapultBarrelsEnabled);
        s.AutoRestockFireTowerAmmoEnabled = codec.Field(nameof(s.AutoRestockFireTowerAmmoEnabled), s.AutoRestockFireTowerAmmoEnabled);
        s.AutoRestockMusketeersEnabled = codec.Field(nameof(s.AutoRestockMusketeersEnabled), s.AutoRestockMusketeersEnabled);
        s.AutoRestockPapyrusScrollsEnabled = codec.Field(nameof(s.AutoRestockPapyrusScrollsEnabled), s.AutoRestockPapyrusScrollsEnabled);
        s.EgyptFleetBoatsEnabled = codec.Field(nameof(s.EgyptFleetBoatsEnabled), s.EgyptFleetBoatsEnabled);
        s.EgyptBannerBoostEnabled = codec.Field(nameof(s.EgyptBannerBoostEnabled), s.EgyptBannerBoostEnabled);
        s.AutoRestockForgeSwordsEnabled = codec.Field(nameof(s.AutoRestockForgeSwordsEnabled), s.AutoRestockForgeSwordsEnabled);
        s.AutoRestockBerserkerTowersEnabled = codec.Field(nameof(s.AutoRestockBerserkerTowersEnabled), s.AutoRestockBerserkerTowersEnabled);
        s.AutoRestockKnightTowersEnabled = codec.Field(nameof(s.AutoRestockKnightTowersEnabled), s.AutoRestockKnightTowersEnabled);
        s.AutoRestockWorkersTarget = codec.Field(nameof(s.AutoRestockWorkersTarget), s.AutoRestockWorkersTarget);
        s.AutoRestockArchersTarget = codec.Field(nameof(s.AutoRestockArchersTarget), s.AutoRestockArchersTarget);
        s.AutoRestockNinjasTarget = codec.Field(nameof(s.AutoRestockNinjasTarget), s.AutoRestockNinjasTarget);
        s.AutoRestockBerserkersTarget = codec.Field(nameof(s.AutoRestockBerserkersTarget), s.AutoRestockBerserkersTarget);
        s.AutoRestockPeasantsTarget = codec.Field(nameof(s.AutoRestockPeasantsTarget), s.AutoRestockPeasantsTarget);
        s.AutoRestockFarmersTarget = codec.Field(nameof(s.AutoRestockFarmersTarget), s.AutoRestockFarmersTarget);
        s.AutoRestockCatapultBarrelsTarget = codec.Field(nameof(s.AutoRestockCatapultBarrelsTarget), s.AutoRestockCatapultBarrelsTarget);
        s.AutoRestockFireTowerAmmoTarget = codec.Field(nameof(s.AutoRestockFireTowerAmmoTarget), s.AutoRestockFireTowerAmmoTarget);
        s.AutoRestockMusketeersTarget = codec.Field(nameof(s.AutoRestockMusketeersTarget), s.AutoRestockMusketeersTarget);
        s.AutoRestockPapyrusScrollsTarget = codec.Field(nameof(s.AutoRestockPapyrusScrollsTarget), s.AutoRestockPapyrusScrollsTarget);
        s.AutoRestockForgeSwordsTarget = codec.Field(nameof(s.AutoRestockForgeSwordsTarget), s.AutoRestockForgeSwordsTarget);
        s.AutoRestockNinjasLeftTarget = codec.Field(nameof(s.AutoRestockNinjasLeftTarget), s.AutoRestockNinjasLeftTarget);
        s.AutoRestockNinjasRightTarget = codec.Field(nameof(s.AutoRestockNinjasRightTarget), s.AutoRestockNinjasRightTarget);
        s.AutoRestockBerserkersLeftTarget = codec.Field(nameof(s.AutoRestockBerserkersLeftTarget), s.AutoRestockBerserkersLeftTarget);
        s.AutoRestockBerserkersRightTarget = codec.Field(nameof(s.AutoRestockBerserkersRightTarget), s.AutoRestockBerserkersRightTarget);
        s.AutoRestockCatapultBarrelsLeftTarget = codec.Field(nameof(s.AutoRestockCatapultBarrelsLeftTarget), s.AutoRestockCatapultBarrelsLeftTarget);
        s.AutoRestockCatapultBarrelsRightTarget = codec.Field(nameof(s.AutoRestockCatapultBarrelsRightTarget), s.AutoRestockCatapultBarrelsRightTarget);
        s.AutoRestockFireTowerAmmoLeftTarget = codec.Field(nameof(s.AutoRestockFireTowerAmmoLeftTarget), s.AutoRestockFireTowerAmmoLeftTarget);
        s.AutoRestockFireTowerAmmoRightTarget = codec.Field(nameof(s.AutoRestockFireTowerAmmoRightTarget), s.AutoRestockFireTowerAmmoRightTarget);
        s.ZhugeKongmingEnabled = codec.Field(nameof(s.ZhugeKongmingEnabled), s.ZhugeKongmingEnabled);
        payload.NonNorseWorkerSpeedEnabled = codec.Field(nameof(payload.NonNorseWorkerSpeedEnabled), payload.NonNorseWorkerSpeedEnabled);
        payload.NorsePeasantSpeedEnabled = codec.Field(nameof(payload.NorsePeasantSpeedEnabled), payload.NorsePeasantSpeedEnabled);
        payload.BottomlessPurseEnabled = codec.Field(nameof(payload.BottomlessPurseEnabled), payload.BottomlessPurseEnabled);
        s.GreedHurlerEnabled = codec.Field(nameof(s.GreedHurlerEnabled), s.GreedHurlerEnabled);
        s.GreedHurlerStartDay = codec.Field(nameof(s.GreedHurlerStartDay), s.GreedHurlerStartDay);
        s.UnifiedBiomeEnemiesEnabled = codec.Field(nameof(s.UnifiedBiomeEnemiesEnabled), s.UnifiedBiomeEnemiesEnabled);
        s.TeleporterNetworkEnabled = codec.Field(nameof(s.TeleporterNetworkEnabled), s.TeleporterNetworkEnabled);
        s.CitizenSettlementEnabled = codec.Field(nameof(s.CitizenSettlementEnabled), s.CitizenSettlementEnabled);
        s.ForeignMercenariesEnabled = codec.Field(nameof(s.ForeignMercenariesEnabled), s.ForeignMercenariesEnabled);
        s.TradingPostCaravanEnabled = codec.Field(nameof(s.TradingPostCaravanEnabled), s.TradingPostCaravanEnabled);
        s.ArtefactBoostEnabled = codec.Field(nameof(s.ArtefactBoostEnabled), s.ArtefactBoostEnabled);
        s.ThorLightningStrikeCount = codec.Field(nameof(s.ThorLightningStrikeCount), s.ThorLightningStrikeCount);
        s.ArtemisBowArrowCount = codec.Field(nameof(s.ArtemisBowArrowCount), s.ArtemisBowArrowCount);
        s.AutoRestockPikemenEnabled = codec.Field(nameof(s.AutoRestockPikemenEnabled), s.AutoRestockPikemenEnabled);
        s.AutoRestockPikemenLeftTarget = codec.Field(nameof(s.AutoRestockPikemenLeftTarget), s.AutoRestockPikemenLeftTarget);
        s.AutoRestockPikemenRightTarget = codec.Field(nameof(s.AutoRestockPikemenRightTarget), s.AutoRestockPikemenRightTarget);
        s.AutoRestockJavelinThrowersEnabled = codec.Field(nameof(s.AutoRestockJavelinThrowersEnabled), s.AutoRestockJavelinThrowersEnabled);
        s.AutoRestockJavelinThrowersTarget = codec.Field(nameof(s.AutoRestockJavelinThrowersTarget), s.AutoRestockJavelinThrowersTarget);
        s.MetroOutpostEnabled = codec.Field(nameof(s.MetroOutpostEnabled), s.MetroOutpostEnabled);
        s.AutoRestockCitizenHallsEnabled = codec.Field(nameof(s.AutoRestockCitizenHallsEnabled), s.AutoRestockCitizenHallsEnabled);
        s.AutoRestockCitizenHallsTarget = codec.Field(nameof(s.AutoRestockCitizenHallsTarget), s.AutoRestockCitizenHallsTarget);
    }

    private enum CodecMode { Manifest, Read, Write }

    private ref struct PayloadCodec
    {
        private readonly CodecMode _mode;
        private readonly ReadOnlySpan<byte> _source;
        private readonly Span<byte> _destination;
        internal int Offset;
        internal uint Hash;
        internal bool Valid;

        internal PayloadCodec(CodecMode mode, ReadOnlySpan<byte> source = default, Span<byte> destination = default)
        {
            _mode = mode;
            _source = source;
            _destination = destination;
            Offset = 0;
            Hash = 2166136261u;
            Valid = true;
        }

        private void Record(string name, byte type)
        {
            // Names are ASCII C# identifiers. Hash name, NUL, then type code for each field.
            foreach (char c in name) HashByte((byte)c);
            HashByte(0);
            HashByte(type);
        }

        private void HashByte(byte value) => Hash = unchecked((Hash ^ value) * 16777619u);

        internal bool Field(string name, bool value)
        {
            if (_mode == CodecMode.Manifest) Record(name, (byte)'b');
            else if (_mode == CodecMode.Write) _destination[Offset] = value ? (byte)1 : (byte)0;
            else
            {
                byte raw = _source[Offset];
                Valid &= raw <= 1;
                value = raw == 1;
            }
            Offset++;
            return value;
        }

        private int Word(string name, byte type, int bits)
        {
            if (_mode == CodecMode.Manifest) Record(name, type);
            else if (_mode == CodecMode.Write) BinaryPrimitives.WriteInt32LittleEndian(_destination.Slice(Offset), bits);
            else bits = BinaryPrimitives.ReadInt32LittleEndian(_source.Slice(Offset));
            Offset += sizeof(int);
            return bits;
        }

        internal int Field(string name, int value) => Word(name, (byte)'i', value);

        internal float Field(string name, float value)
        {
            var decoded = BitConverter.Int32BitsToSingle(Word(name, (byte)'f', BitConverter.SingleToInt32Bits(value)));
            Valid &= !float.IsNaN(decoded) && !float.IsInfinity(decoded);
            return decoded;
        }
    }

    internal delegate bool CaptureState(out CoopSyncPayload payload);
    internal delegate void QueuePacket(byte kind, ReadOnlySpan<byte> payload);

    internal sealed class Engine
    {
        private readonly CaptureState _capture;
        private readonly Action<CoopSyncPayload> _apply;
        private readonly Action _clear;
        private readonly QueuePacket _queue;
        private int _generation;
        private bool _host;
        private long _clientNonce, _activeClientNonce;
        private float _lastRequestAt;
        private uint _hostRevision, _appliedRevision, _acknowledgedRevision;
        private bool _hostDirty;
        private byte[] _hostBytes;
        private Assembly _assembly;

        internal Engine(CaptureState capture, Action<CoopSyncPayload> apply, Action clear, QueuePacket queue)
        {
            _capture = capture;
            _apply = apply;
            _clear = clear;
            _queue = queue;
        }

        internal void Tick(bool online, bool host, int generation, float now)
        {
            if (!online || generation == 0)
            {
                if (_generation != 0) OnSessionReset();
                return;
            }
            if (_generation != generation || _host != host)
            {
                OnSessionReset();
                _generation = generation;
                _host = host;
                _lastRequestAt = float.NegativeInfinity;
                if (!host)
                {
                    long nonce = BinaryPrimitives.ReadInt64LittleEndian(Guid.NewGuid().ToByteArray());
                    _clientNonce = nonce != 0 ? nonce : 1L;
                }
            }

            if (host)
            {
                if (_activeClientNonce != 0 && _hostDirty && RefreshSnapshot()) QueueSnapshot();
            }
            else if (now >= _lastRequestAt + (_appliedRevision == 0 ? RetrySeconds : KeepAliveSeconds))
            {
                Span<byte> request = stackalloc byte[12];
                BinaryPrimitives.WriteInt64LittleEndian(request, _clientNonce);
                BinaryPrimitives.WriteUInt32LittleEndian(request.Slice(8), LocalSchemaHash);
                _queue(KindRequest, request);
                _lastRequestAt = now;
            }
        }

        internal void NotifyHostConfigChanged()
        {
            if (_host && _activeClientNonce != 0) _hostDirty = true;
        }

        internal void OnSessionReset()
        {
            _generation = 0;
            _clientNonce = _activeClientNonce = 0;
            _appliedRevision = _acknowledgedRevision = 0;
            _assembly = null;
            _hostDirty = false;
            _hostBytes = null;
            _clear();
        }

        internal void OnBindingInvalidated(int playerId, int generation)
        {
            if (playerId == PlayerOne && generation == _generation) OnSessionReset();
        }

        internal void Receive(int playerId, int generation, byte kind, ReadOnlySpan<byte> bytes)
        {
            if (playerId != PlayerOne || _generation == 0 || generation != _generation) return;
            if (_host)
            {
                if (kind == KindRequest && bytes.Length == 12) ReceiveRequest(bytes);
                if (kind == KindAck && bytes.Length == 16 && _activeClientNonce != 0
                    && BinaryPrimitives.ReadInt64LittleEndian(bytes) == _activeClientNonce
                    && BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(12)) == LocalSchemaHash
                    && BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(8)) == _hostRevision)
                    _acknowledgedRevision = _hostRevision;
            }
            else if (kind == KindSnapshotChunk)
            {
                ReceiveChunk(bytes);
            }
            // A mismatch carries no snapshot. The normal request timer remains in effect.
        }

        private void ReceiveRequest(ReadOnlySpan<byte> bytes)
        {
            long nonce = BinaryPrimitives.ReadInt64LittleEndian(bytes);
            if (nonce == 0) return;
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(8)) != LocalSchemaHash)
            {
                Span<byte> mismatch = stackalloc byte[16];
                mismatch.Clear();
                BinaryPrimitives.WriteInt64LittleEndian(mismatch, nonce);
                BinaryPrimitives.WriteUInt32LittleEndian(mismatch.Slice(8), LocalSchemaHash);
                BinaryPrimitives.WriteUInt16LittleEndian(mismatch.Slice(12), CoopRpcTransport.ProtocolVersion);
                _queue(KindMismatch, mismatch);
                return;
            }

            RefreshSnapshot();
            if (_activeClientNonce == nonce && _hostBytes != null && _acknowledgedRevision == _hostRevision)
                return;
            if (_activeClientNonce != nonce)
            {
                _activeClientNonce = nonce;
                _acknowledgedRevision = 0;
            }
            if (_hostBytes != null) QueueSnapshot();
        }

        private bool RefreshSnapshot()
        {
            _hostDirty = false;
            if (!_capture(out var payload))
            {
                _hostBytes = null;
                return false;
            }
            Span<byte> bytes = stackalloc byte[SnapshotBytes];
            if (!TryEncode(payload, bytes) || (_hostBytes != null && bytes.SequenceEqual(_hostBytes))) return false;
            _hostBytes = bytes.ToArray();
            _hostRevision++;
            _acknowledgedRevision = 0;
            return true;
        }

        private void QueueSnapshot()
        {
            int count = ChunkCount(_hostBytes.Length);
            Span<byte> chunk = stackalloc byte[CoopRpcTransport.MaxPayloadBytes];
            BinaryPrimitives.WriteInt64LittleEndian(chunk, _activeClientNonce);
            BinaryPrimitives.WriteUInt32LittleEndian(chunk.Slice(8), _hostRevision);
            BinaryPrimitives.WriteUInt32LittleEndian(chunk.Slice(12), LocalSchemaHash);
            BinaryPrimitives.WriteUInt16LittleEndian(chunk.Slice(16), (ushort)_hostBytes.Length);
            chunk[19] = (byte)count;
            for (int i = 0; i < count; i++)
            {
                chunk[18] = (byte)i;
                int offset = i * MaxChunkDataBytes;
                int length = Math.Min(MaxChunkDataBytes, _hostBytes.Length - offset);
                _hostBytes.AsSpan(offset, length).CopyTo(chunk.Slice(ChunkHeaderBytes));
                _queue(KindSnapshotChunk, chunk.Slice(0, ChunkHeaderBytes + length));
            }
        }

        private static int ChunkCount(int total) => (total + MaxChunkDataBytes - 1) / MaxChunkDataBytes;

        private void ReceiveChunk(ReadOnlySpan<byte> bytes)
        {
            if (_clientNonce == 0 || bytes.Length <= ChunkHeaderBytes
                || BinaryPrimitives.ReadInt64LittleEndian(bytes) != _clientNonce
                || BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(12)) != LocalSchemaHash)
                return;
            uint revision = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(8));
            if (revision == 0 || revision < _appliedRevision) return;

            int total = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(16));
            int index = bytes[18];
            int count = bytes[19];
            if (total != SnapshotBytes || total > MaxSnapshotBytes || count > MaxChunks
                || count != ChunkCount(total) || index >= count)
                return;
            int offset = index * MaxChunkDataBytes;
            ReadOnlySpan<byte> data = bytes.Slice(ChunkHeaderBytes);
            if (data.Length != Math.Min(MaxChunkDataBytes, total - offset)) return;
            if (revision == _appliedRevision)
            {
                // Re-ACK the final chunk if the host lost the ACK or changed active nonce.
                if (index == count - 1) QueueAck(revision);
                return;
            }
            if (_assembly != null && revision < _assembly.Revision) return;

            // Nonce, schema, total and count have already been checked against this session and schema.
            if (_assembly == null || revision > _assembly.Revision)
                _assembly = new Assembly(revision, total);
            uint bit = 1u << index;
            Span<byte> destination = _assembly.Bytes.AsSpan(offset, data.Length);
            if ((_assembly.Received & bit) != 0)
            {
                if (!data.SequenceEqual(destination)) return;
                // Identical retransmits leave the original chunk and its receipt bit in place.
            }
            else
            {
                data.CopyTo(destination);
                _assembly.Received |= bit;
            }
            if (_assembly.Received != (1u << count) - 1) return;

            byte[] complete = _assembly.Bytes;
            _assembly = null;
            if (!TryDecode(complete, out var payload)) return;
            _apply(payload);
            _appliedRevision = revision;
            QueueAck(revision);
        }

        private void QueueAck(uint revision)
        {
            Span<byte> ack = stackalloc byte[16];
            BinaryPrimitives.WriteInt64LittleEndian(ack, _clientNonce);
            BinaryPrimitives.WriteUInt32LittleEndian(ack.Slice(8), revision);
            BinaryPrimitives.WriteUInt32LittleEndian(ack.Slice(12), LocalSchemaHash);
            _queue(KindAck, ack);
        }

        private sealed class Assembly
        {
            internal readonly uint Revision;
            internal readonly byte[] Bytes;
            internal uint Received;

            internal Assembly(uint revision, int total)
            {
                Revision = revision;
                Bytes = new byte[total];
            }
        }
    }

#if BIE || ANDROID
    private static readonly Engine Runtime;

    // Registered from the normal frame driver even if the first frame is offline.
    private static Engine CreateRuntime()
    {
        var engine = new Engine(WorldConfigProfiles.TryCaptureHostSyncState,
            WorldConfigProfiles.ApplyHostOverride, WorldConfigProfiles.ClearHostOverride, QueueRuntimePacket);
        CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelConfigSync, engine.Receive,
            engine.OnBindingInvalidated, engine.OnSessionReset);
        return engine;
    }

    private static void QueueRuntimePacket(byte kind, ReadOnlySpan<byte> payload)
        => CoopRpcTransport.Enqueue(PlayerOne, CoopRpcTransport.ChannelConfigSync, kind, payload);

    internal static void Tick()
    {
        bool online = NetworkBigBoss.IsOnline;
        int generation = 0;
        if (online) CoopRpcTransport.TryGetBindingGeneration(PlayerOne, out generation);
        Runtime.Tick(online, online && NetworkBigBoss.HasWorldAuth, generation, UnityEngine.Time.unscaledTime);
    }

    internal static void NotifyHostConfigChanged() => Runtime.NotifyHostConfigChanged();
#endif
}

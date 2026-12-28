using System;
using System.Collections.Generic;
using UnityEngine;


namespace KingdomEnhancedMod
{
    /// <summary>
    /// 自动补货服务，复用银行助手调度。
    /// 目标 = 现有职业人数 + 店内待领取道具 + 已预留尚未出货的订单；
    /// 角色 0..5 读取事件维护的 AutoRestockCounts 缓存（5=农夫，含存活农夫与 Scythe 店库存）；
    /// 角色 6=投石车油桶、7=火塔罐 读取 SiegeAmmoCounts 弹药缓存（全岛未用弹药）；
    /// role 8=火枪手，独立读取本世界已绑定职业/枪具快照并使用显式枪铺银行入口。
    /// 角色 9=埃及卷轴书，目标只看 AutoRestockCounts 的货架库存。
    /// 各类计数各自就绪：弹药-only 时职业缓存不可用也不阻断弹药；
    /// 复用税收官调度，无周期全角色扫描，订单最多2并发，每帧step最多处理2单。
    /// 经济commit只走 PatchEconomy_Banker.TrySpendForAutoRestock，随后
    /// 原生 Payable.TransactionComplete()（PerformPay→Pay/CreateItem/RollableOilBarrel…）。
    /// 旧店的 slots/_items/maxItems 门只作用于真正的 PayableShop；弹药目标只走
    /// 原生 Payable 门（CanPay/Currency/forceBlock/选中/玩家占用/网络）并由
    /// SiegeAmmoCounts 计数，付款前不碰弹药字段、不造池。
    /// 当前世界就绪且总开关开启时生效：Tick/订单上下文/扣款最终口都有 GreekBankScope 闸门。
    /// </summary>
    internal static class PatchEconomy_AutoRestock
    {
        private const int RoleWorker = 0;           // 工匠（锤子店）
        private const int RoleArcher = 1;           // 弓箭手（弓店）
        private const int RoleNinja = 2;            // 忍者（武士刀店）
        private const int RoleBerserker = 3;        // 狂战士（药水店）
        private const int RolePeasant = 4;          // 无业村民（面包房）
        private const int RoleFarmer = 5;           // 农夫（Scythe 店）
        private const int RoleCatapultBarrel = 6;   // 投石车油桶（PayableWorkshopBarrel）
        private const int RoleFireTowerAmmo = 7;    // 火塔罐（FireTower 上的 PayableComponent）
        private const int RoleMusketeer = 8;
        private const int RolePapyrusScroll = 9;
        private const int RoleForgeSword = 10;
        internal const int RoleBerserkerTower = 11;
        internal const int RoleKnightTower = 12;
        internal const int RolePikeman = 13;
        internal const int RoleJavelinThrower = 14;
        internal const int RoleCitizenHall = 15;
        private const int RoleCount = 16;
        private const int SideAny = -1, SideLeft = 0, SideRight = 1;
        private const int NinjaRightLane = 16, BerserkerRightLane = 17, BarrelRightLane = 18, TowerRightLane = 19, PikemanRightLane = 20;

        // The first RoleCount slots retain the role index (left for sided roles).
        private const int LaneCount = 21;
        private static bool SafeSideRedirectRole(int role) => role == RoleNinja || role == RoleBerserker || role == RolePikeman;
        private static bool SidedRole(int role) => SafeSideRedirectRole(role) || AmmoRole(role);
        private static int LaneIndex(int role, int side) => side != SideRight ? role : role switch
        {
            RoleNinja => NinjaRightLane, RoleBerserker => BerserkerRightLane,
            RoleCatapultBarrel => BarrelRightLane, RoleFireTowerAmmo => TowerRightLane, RolePikeman => PikemanRightLane, _ => role
        };
        private static int LaneRole(int lane) => lane switch
        {
            NinjaRightLane => RoleNinja, BerserkerRightLane => RoleBerserker,
            BarrelRightLane => RoleCatapultBarrel, TowerRightLane => RoleFireTowerAmmo, PikemanRightLane => RolePikeman, _ => lane
        };
        private static int LaneSide(int lane) => lane >= RoleCount ? SideRight : SidedRole(lane) ? SideLeft : SideAny;

        private static int TierLength(int tier) => tier == 1 ? 4 : tier == 2 ? 3 : 14;
        private static int TierLane(int tier, int offset) => (tier, offset) switch
        {
            (1, 0) => RoleCatapultBarrel, (1, 1) => BarrelRightLane,
            (1, 2) => RoleFireTowerAmmo, (1, 3) => TowerRightLane,
            (2, 0) => RoleWorker, (2, 1) => RoleFarmer, (2, 2) => RolePapyrusScroll,
            (3, 0) => RoleForgeSword, (3, 1) => RoleMusketeer, (3, 2) => RoleArcher,
            (3, 3) => RoleNinja, (3, 4) => NinjaRightLane,
            (3, 5) => RoleBerserker, (3, 6) => BerserkerRightLane,
            (3, 8) => RoleBerserkerTower, (3, 9) => RoleKnightTower,
            (3, 10) => RolePikeman, (3, 11) => PikemanRightLane, (3, 12) => RoleJavelinThrower, (3, 13) => RoleCitizenHall,
            _ => RolePeasant
        };
        private const int MaxOrders = 2;
        private const float ScanInterval = 2f;
        private const float StartDelay = 0.15f;
        private const float CoinInterval = 0.2f;
        internal const float CoinFlightSeconds = 0.22f;
        internal const float PostLandingPause = 0.12f;
        private const float FinalDelay = CoinFlightSeconds + PostLandingPause;
        private const float StandoffDistance = 1f;
        private const float EntryDistance = 5f;
        private const float DepartureDistance = 4f;
        private const float ApproachSpeed = 3.2f;
        private const float DepartureSpeed = 1.6f;
        private const float MovementTimeout = 8f;
        private const int MinPrice = 1;
        private const int MaxPrice = 100;
        private const int AutoRestockCostMultiplier = 2;

        private static readonly string[] RoleNames =
            { "工人", "弓箭手", "忍者", "狂战士", "无业村民", "农夫", "投石车油桶", "火塔罐", "火枪手", "卷轴书", "大铁剑", "狂战士隐士塔", "骑士隐士塔", "长枪兵", "标枪兵", "国民厅" };

        // Approach through FinalWait owns budget/incoming stock. Departing owns only
        // the assistant and shop slot: the debit already happened and is never retried.
        private enum Phase { Approach, StartDelay, SendingCoins, FinalWait, Departing }

        private sealed class Order
        {
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
            public long VisualId;
#endif
            public int Role;
            public int Side = SideAny;
            public int Lane => LaneIndex(Role, Side);
            public GameObject TargetGO;
            public IntPtr TargetPtr;
            public int TargetInstanceId;
            public Payable Target;          // 店或弹药 Payable：唯一的原生付款/购买入口
            public PayableShop Shop;        // 仅 0..5 角色的店视图；弹药目标为 null
            public int NativePrice;
            public int TotalCost => AutoRestockCost(NativePrice);
            public int AssistantIndex;
            public GameObject Assistant;
            public Phase Phase;
            public float NextActionTime;
            public int CoinsSent;
            public float ArrivalX;
            public float DepartureX;
            public float MovementElapsed;
            public float TargetX;
        }

        private static readonly List<Order> _orders = new List<Order>(MaxOrders);
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
        private static long _nextVisualId;
#endif
        private static readonly Dictionary<IntPtr, int> _faultedTargets =
            new Dictionary<IntPtr, int>();
        private static readonly string[] _summary = new string[LaneCount];
        private static readonly string[] _summaryKey = new string[LaneCount];
        private static readonly string[] _sidedSummary = new string[RoleCount];
        private static readonly bool[] _successLogged = new bool[RoleCount];
        private static readonly int[] _motionLogged = new int[RoleCount];
        private static float _nextScanTime;
        private static readonly int[] _tierCursors = new int[3];
        private static IntPtr _worldPtr = IntPtr.Zero;
        private static int _sceneHandle;
        private static IntPtr _layerPtr;
        private static long _lastVersion = -1;
        private static long _lastAmmoVersion = -1;
        private static long _lastTowerVersion = -1;
        private static long _lastCitizenHallVersion = -1;
        private static int _lastPeasantCap = -1;
        private static long _lastSettings = -1;
        private static readonly int[] _laneSettingValues = new int[LaneCount];
        private static int _lastBalance = -1;
        private static int _lastSafeSideMask = -1;
        // One independent set of planning gates per lane.
        private static readonly string[] _laneBlockReason = new string[LaneCount];
        private static readonly string[] _statusKey = new string[LaneCount];
        private static int _summaryLogs;
        private const int SummaryLogBudget = 24;
        private static bool _needsPlan = true;
        private static bool _countsReady;                   // AutoRestockCounts 名册/店库存
        private static bool _musketeerReady;
        private static int _musketeerLive, _musketeerGuns;
#if IL2CPP
        private static bool _musketeerCountsSubscribed, _musketeerCountsDirty;
#endif
        private static bool _ammoReady;                     // 6..7：SiegeAmmoCounts 弹药
        private static bool _towerReady;
        private static readonly int[] _towerTotal = new int[LaneCount];
        private static readonly int[] _towerOpen = new int[LaneCount];
        private static readonly int[] _roster = new int[LaneCount];
        private static readonly int[] _stock = new int[LaneCount];
        private static readonly int[] _incoming = new int[LaneCount];
        private static readonly int[] _ammo = new int[LaneCount];
        private static readonly int[] _reserved = new int[LaneCount];
        private static readonly bool[] _laneBuilt = new bool[LaneCount];
        private static readonly bool[] _laneSafeRedirected = new bool[LaneCount];
        private static readonly bool[] _retiredSite = new bool[LaneCount];
        private static readonly float[] _laneRetryAfter = new float[LaneCount];
#if !IL2CPP && !MONO
        // The frozen GreekBankScope regression harness resets the old names by reflection.
        private static readonly string[] _blockReason = _laneBlockReason;
        private static readonly float[] _retryAfter = _laneRetryAfter;
#pragma warning disable CS0414
        private static int _roleCursor = 0;
#pragma warning restore CS0414
#endif
        private static bool _faultLoggedWorld;

        // ------------------------------------------------------------------ API
        internal static void Tick(Banker banker, Managers managers, bool taxTick)
        {
            try
            {
                if (!AnyRoleEnabled() && _orders.Count == 0 && !_countsReady && !_ammoReady && !_musketeerReady && !_towerReady)
                {
                    if (_lastSafeSideMask != -1) Array.Clear(_laneSafeRedirected, 0, LaneCount);
                    _lastSafeSideMask = -1;
                    return;
                }
                // 仅在已就绪的世界采购。离开作用域时释放本地预约并清除订单摘要。
                if (!GreekBankScope.IsActive)
                {
                    Reset(false);
                    AutoRestockCounts.Reset();
                    _countsReady = false;
                    _ammoReady = false;
                    _musketeerReady = false;
                    _lastSafeSideMask = -1;
                    ClearSummaryState();
                    return;
                }
#if IL2CPP
                if (!ModConfig.Enabled.Value || !Il2CppFastRead.HasWorldAuth())
#else
                if (!ModConfig.Enabled.Value || !NetworkBigBoss.HasWorldAuth)
#endif
                {
                    Reset(false);
                    AutoRestockCounts.Reset();
                    _countsReady = false;
                    _ammoReady = false;
                    _musketeerReady = false;
                    _lastSafeSideMask = -1;
                    Array.Clear(_laneSafeRedirected, 0, LaneCount);
                    return;
                }
                World world = managers?.world;
                Kingdom kingdom = managers?.kingdom;
#if IL2CPP
                if (!Il2CppFastRead.IsLive(world) || !Il2CppFastRead.IsLive(world.gameLayer)
                    || !Il2CppFastRead.IsLive(kingdom) || !Il2CppFastRead.IsLive(banker)
                    || !BankerInCurrentWorld(banker, world))
#else
                if (world == null || world.gameLayer == null || kingdom == null
                    || banker == null || !BankerInCurrentWorld(banker, world))
#endif
                { Reset(false); AutoRestockCounts.Reset(); return; }
                DetectWorldChange(world);
                if (!AnyRoleEnabled())
                {
                    Reset(true); AutoRestockCounts.Reset();
                    _countsReady = false;
                    _ammoReady = false;
                    _musketeerReady = false;
                    _lastSafeSideMask = -1;
                    Array.Clear(_laneSafeRedirected, 0, LaneCount);
                    UpdateSummaries(_reserved);
                    return;
                }
                if (VisualsSuspended(managers))
                {
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
                    AutoRestockCoinSlotVisual.ClearAll();
#endif
                    return;
                }
                if (taxTick)
                {
                    // 每类计数独立就绪。
                    bool shopReady = ShopRolesEnabled() && AutoRestockCounts.Refresh(managers);
                    bool ammoReady = AmmoRolesEnabled() && RefreshedAmmo(managers, false);
                    bool musketeerReady = RoleEnabled(RoleMusketeer) && RefreshMusketeers();
                    bool towerReady = TowerRolesEnabled() && HermitTowerRestock.Refresh(managers, false);
                    if (RoleEnabled(RoleCitizenHall)) CitizenHallRestock.Refresh(managers, false);
                    else CitizenHallRestock.Reset();
                    // 就绪翻转即重规划，摘要随该族真实状态刷新（不残留旧世界的达标文案）。
                    if (shopReady != _countsReady || ammoReady != _ammoReady || musketeerReady != _musketeerReady
                        || towerReady != _towerReady) _needsPlan = true;
                    _countsReady = shopReady;
                    _ammoReady = ammoReady;
                    _musketeerReady = musketeerReady;
                    _towerReady = towerReady;
                    if (!AnyReady())
                    {
                        ResetOrders(true);
                        _lastSafeSideMask = -1;
                        Array.Clear(_laneSafeRedirected, 0, LaneCount);
                        UpdateSummaries(_reserved);
                        return;
                    }
                }
#if IL2CPP
                float now = Il2CppFastRead.TimeNow();
#else
                float now = Time.time;
#endif
                StepOrders(banker, managers, world, now, taxTick);
                if (!taxTick) return;
                if (!AnyReady())
                {
                    _lastSafeSideMask = -1;
                    Array.Clear(_laneSafeRedirected, 0, LaneCount);
                    return;
                }
                long settings = ReadLaneSettings();
                int safeSideMask = ReadSafeSideMask(managers);
                // 计数快照变化触发重新规划。
                long countsVersion = AutoRestockCounts.Version;
                bool changed = _needsPlan || _lastVersion != countsVersion
                    || _lastAmmoVersion != SiegeAmmoCounts.Version
                    || _lastTowerVersion != HermitTowerRestock.Version
                    || _lastCitizenHallVersion != CitizenHallRestock.Version
                    || _lastSettings != settings || _lastBalance != banker._stashedCoins
                    || _lastSafeSideMask != safeSideMask;
                // A blocked shop may finish construction or player payment without a roster event.
                // Retry only cached candidate targets; no actor/scene/registrar enumeration.
                if (changed || now >= _nextScanTime)
                {
                    _nextScanTime = now + ScanInterval;
                    ScanAndAssign(banker, managers, safeSideMask);
                    _needsPlan = false;
                    _lastVersion = countsVersion;
                    _lastAmmoVersion = SiegeAmmoCounts.Version;
                    _lastTowerVersion = HermitTowerRestock.Version;
                    _lastCitizenHallVersion = CitizenHallRestock.Version;
                    _lastSettings = settings;
                    _lastBalance = banker._stashedCoins;
                    _lastSafeSideMask = safeSideMask;
                }
            }
            catch (Exception e)
            {
                foreach (var order in _orders) _laneRetryAfter[order.Lane] = Time.time + ScanInterval;
                Reset(true);
                _countsReady = false;
                _ammoReady = false;
                    _musketeerReady = false;
                if (!_faultLoggedWorld)
                {
                    _faultLoggedWorld = true;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                        "[AutoRestock] tick fault: " + e.GetType().Name + " " + e.Message);
                }
            }
        }

        internal static bool VisualsSuspended(Managers managers)
        {
#if IL2CPP
            float scale = Il2CppFastRead.TimeScale();
            if (scale <= 0f || Il2CppFastRead.ApproximatelyF(scale, 0f)) return true;
            Game game = Il2CppFastRead.IsLive(managers) ? managers.game : null;
            return !Il2CppFastRead.IsLive(game) || Il2CppFastRead.GameState(game) != Game.State.Playing;
#else
            return Time.timeScale <= 0f || managers?.game == null || managers.game.state != Game.State.Playing;
#endif
        }

        internal static void Reset(bool returnAssistants)
        {
            ResetOrders(returnAssistants);
            HermitTowerRestock.Reset();
            CitizenHallRestock.Reset();
            _towerReady = false;
        }

        private static void ResetOrders(bool returnAssistants)
        {
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
            AutoRestockCoinSlotVisual.ClearAll();
#endif
            for (int i = _orders.Count - 1; i >= 0; i--)
                ReleaseOrder(_orders[i], returnAssistants);
            _orders.Clear();
            _needsPlan = true;
        }

        internal static string GetSummary(int role)
        {
            if ((uint)role >= RoleCount) return string.Empty;
            string scope = SummaryScope();
            if (TowerRole(role))
            {
                if (!RoleEnabled(role)) return "已关闭";
                if (scope != null) return scope;
                if (!RoleReady(role)) return "当前世界未就绪";
            }
            return scope ?? (!RoleEnabled(role) ? "已关闭"
                : (SidedRole(role) ? _sidedSummary[role] : _summary[role]) ?? "初始化中");
        }

        internal static string GetSummary(int role, int side)
        {
            if ((uint)role >= RoleCount || (uint)side > SideRight) return string.Empty;
            return SummaryScope() ?? (RoleEnabled(role) && RoleTarget(role, side) > 0
                ? _summary[LaneIndex(role, side)] ?? "初始化中" : "已关闭");
        }

        internal static string GetTowerBadge(int role)
        {
            if (!TowerRole(role) || !RoleEnabled(role) || ModConfig.Enabled is { Value: false }) return "已关闭";
            int total = _towerTotal[role];
            if (RoleReady(role) && total > 0 && SnapshotCoverage(role) >= total)
                return "已满 " + total + "/" + total + " 座";
            return "空位自动补满";
        }

        private static string SummaryScope() => GreekBankScope.Current() switch
        {
            GreekBankScope.Scope.Unknown => "世界加载中",
            GreekBankScope.Scope.Inactive => ModConfig.Enabled != null && ModConfig.Enabled.Value
                ? "当前世界未就绪" : "已关闭",
            _ => null
        };

        private static void ClearSummaryState()
        {
            Array.Clear(_summary, 0, LaneCount);
            Array.Clear(_summaryKey, 0, LaneCount);
            Array.Clear(_sidedSummary, 0, RoleCount);
            Array.Clear(_statusKey, 0, LaneCount);
            Array.Clear(_laneBlockReason, 0, LaneCount);
            Array.Clear(_retiredSite, 0, LaneCount);
            Array.Clear(_laneSafeRedirected, 0, LaneCount);
        }

        // ------------------------------------------------------------- gating
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
        private static bool TryNativeSide(int side, out Side nativeSide)
        {
            switch (side)
            {
                case SideLeft: nativeSide = Side.Left; return true;
                case SideRight: nativeSide = Side.Right; return true;
                default: nativeSide = default; return false;
            }
        }
#endif

        private static bool SafeSideRedirected(Managers managers, int side)
        {
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
            if (!TryNativeSide(side, out Side nativeSide)) return false;
            try
            {
#if IL2CPP
                if (!Il2CppFastRead.IsLive(managers)) return false;
                EnemyManager enemies = managers.enemies;
                if (!Il2CppFastRead.IsLive(enemies)) return false;
#else
                EnemyManager enemies = managers?.enemies;
                if (enemies == null) return false;
#endif
                return enemies.GetSafeSideOverride(nativeSide, out _);
            }
            catch { return false; }
#else
            return false;
#endif
        }

        private static int ReadSafeSideMask(Managers managers)
        {
            if (!RoleEnabled(RoleNinja) && !RoleEnabled(RoleBerserker) && !RoleEnabled(RolePikeman)) return 0;
            int mask = 0;
            if (SafeSideRedirected(managers, SideLeft)) mask |= 1 << SideLeft;
            if (SafeSideRedirected(managers, SideRight)) mask |= 1 << SideRight;
            return mask;
        }

        private static bool SafeSideBit(int mask, int side) => (mask & (1 << side)) != 0;

        private static bool AnyRoleEnabled()
        {
            for (int r = 0; r < RoleCount; r++)
                if (RoleEnabled(r)) return true;
            return false;
        }

        private static bool ShopRole(int role) => role <= RoleFarmer || role == RolePapyrusScroll || role == RoleForgeSword
            || role == RolePikeman || role == RoleJavelinThrower;

        private static int CountsRole(int role) => role switch
        {
            RolePapyrusScroll => AutoRestockCounts.RolePapyrusScroll,
            RoleForgeSword => AutoRestockCounts.RoleForgeSword,
            RolePikeman => AutoRestockCounts.RolePikeman,
            RoleJavelinThrower => AutoRestockCounts.RoleJavelinThrower,
            _ => role
        };

        private static bool AmmoRole(int role) => role == RoleCatapultBarrel || role == RoleFireTowerAmmo;

        private static bool TowerRole(int role) => role == RoleBerserkerTower || role == RoleKnightTower;
        private static bool TowerRolesEnabled() => RoleEnabled(RoleBerserkerTower) || RoleEnabled(RoleKnightTower);

        private static bool ShopRolesEnabled()
        {
            for (int r = 0; r <= RoleFarmer; r++)
                if (RoleEnabled(r)) return true;
            return RoleEnabled(RolePapyrusScroll) || RoleEnabled(RoleForgeSword)
                || RoleEnabled(RolePikeman) || RoleEnabled(RoleJavelinThrower) || RoleEnabled(RoleCitizenHall);
        }

        private static bool AmmoRolesEnabled()
            => RoleEnabled(RoleCatapultBarrel) || RoleEnabled(RoleFireTowerAmmo);

        private static bool RoleReady(int role) => role == RoleMusketeer ? _musketeerReady
            : role == RoleCitizenHall ? _countsReady && CitizenHallRestock.IsReady
            : TowerRole(role) ? _towerReady && HermitTowerRestock.IsReady
            : ShopRole(role) ? _countsReady : _ammoReady;

        private static bool RefreshMusketeers()
        {
#if IL2CPP
            if (!_musketeerCountsSubscribed)
            {
                MusketeerIdentity.CareerChanged += MarkMusketeerCountsDirty;
                MusketeerIdentity.GunChanged += MarkMusketeerCountsDirty;
                _musketeerCountsSubscribed = true;
            }
            _musketeerCountsDirty = false;
#endif
            bool ready = MusketeerIdentity.TryGetRestockCounts(out int live, out int guns);
            if (ready != _musketeerReady || (ready && (live != _musketeerLive || guns != _musketeerGuns))) _needsPlan = true;
            _musketeerLive = live; _musketeerGuns = guns;
            _musketeerReady = ready;
            return ready;
        }

#if IL2CPP
        private static void MarkMusketeerCountsDirty(Component _) => _musketeerCountsDirty = true;
#endif

        private static bool AnyReady()
            => (ShopRolesEnabled() && _countsReady) || (AmmoRolesEnabled() && _ammoReady)
                || (RoleEnabled(RoleMusketeer) && _musketeerReady)
                || (TowerRolesEnabled() && _towerReady && HermitTowerRestock.IsReady);

        /// <summary>刷新弹药快照：失败或客机/未就绪一律视为不可用，绝不兜底成低计数。</summary>
        private static bool RefreshedAmmo(Managers managers, bool force)
        {
            if (!SiegeAmmoCounts.Refresh(managers, true, Time.unscaledTime, force)) return false;
            return SiegeAmmoCounts.IsReady && !SiegeAmmoCounts.ClientUnavailable;
        }

        /// <summary>按角色族刷新计数快照；force 用于弹药和隐士塔的最终 commit。</summary>
        private static bool RefreshRoleCounts(int role, bool force)
            => role == RoleMusketeer ? RefreshMusketeers()
                : role == RoleCitizenHall ? AutoRestockCounts.Refresh(Managers.Inst) && CitizenHallRestock.Refresh(Managers.Inst, force)
                : TowerRole(role) ? (force ? HermitTowerRestock.Refresh(Managers.Inst, true) : RoleReady(role))
                : ShopRole(role) ? AutoRestockCounts.Refresh(Managers.Inst)
                : RefreshedAmmo(Managers.Inst, force);

        private static bool RoleEnabled(int role)
        {
            switch (role)
            {
                case RoleWorker: return ModConfig.AutoRestockWorkersEnabled.Value;
                case RoleArcher: return ModConfig.AutoRestockArchersEnabled.Value;
                case RoleNinja: return ModConfig.AutoRestockNinjasEnabled.Value;
                case RoleBerserker: return ModConfig.AutoRestockBerserkersEnabled.Value;
                case RolePeasant: return ModConfig.AutoRestockPeasantsEnabled.Value;
                case RoleCitizenHall: return ModConfig.AutoRestockCitizenHallsEnabled?.Value == true;
                case RoleFarmer: return ModConfig.AutoRestockFarmersEnabled.Value;
                case RoleCatapultBarrel: return ModConfig.AutoRestockCatapultBarrelsEnabled.Value;
                case RoleFireTowerAmmo: return ModConfig.AutoRestockFireTowerAmmoEnabled.Value;
                case RoleMusketeer: return ModConfig.AutoRestockMusketeersEnabled.Value;
                case RolePapyrusScroll: return ModConfig.AutoRestockPapyrusScrollsEnabled.Value && GreekBankScope.IsEgyptActive;
                case RoleForgeSword: return ModConfig.AutoRestockForgeSwordsEnabled.Value;
                case RolePikeman: return ModConfig.AutoRestockPikemenEnabled.Value;
                case RoleJavelinThrower: return ModConfig.AutoRestockJavelinThrowersEnabled.Value && GreekBankScope.IsEgyptActive;
                case RoleBerserkerTower: return ModConfig.AutoRestockBerserkerTowersEnabled.Value;
                case RoleKnightTower: return ModConfig.AutoRestockKnightTowersEnabled.Value;
                default: return false;
            }
        }

        private static int RoleTarget(int role, int side)
        {
            switch (role)
            {
                case RoleWorker: return ModConfig.AutoRestockWorkersTarget.Value;
                case RoleArcher: return ModConfig.AutoRestockArchersTarget.Value;
                case RoleNinja:
                    return (side == SideLeft ? ModConfig.AutoRestockNinjasLeftTarget : ModConfig.AutoRestockNinjasRightTarget).Value;
                case RoleBerserker:
                    return (side == SideLeft ? ModConfig.AutoRestockBerserkersLeftTarget : ModConfig.AutoRestockBerserkersRightTarget).Value;
                case RolePeasant: return ModConfig.AutoRestockPeasantsTarget.Value;
                case RoleCitizenHall: return ModConfig.AutoRestockCitizenHallsTarget.Value;
                case RoleFarmer: return ModConfig.AutoRestockFarmersTarget.Value;
                case RoleCatapultBarrel:
                    return (side == SideLeft ? ModConfig.AutoRestockCatapultBarrelsLeftTarget : ModConfig.AutoRestockCatapultBarrelsRightTarget).Value;
                case RoleFireTowerAmmo:
                    return (side == SideLeft ? ModConfig.AutoRestockFireTowerAmmoLeftTarget : ModConfig.AutoRestockFireTowerAmmoRightTarget).Value;
                case RoleMusketeer: return ModConfig.AutoRestockMusketeersTarget.Value;
                case RolePapyrusScroll: return ModConfig.AutoRestockPapyrusScrollsTarget.Value;
                case RoleForgeSword: return ModConfig.AutoRestockForgeSwordsTarget.Value;
                case RolePikeman:
                    return (side == SideLeft ? ModConfig.AutoRestockPikemenLeftTarget : ModConfig.AutoRestockPikemenRightTarget).Value;
                case RoleJavelinThrower: return ModConfig.AutoRestockJavelinThrowersTarget.Value;
                case RoleBerserkerTower:
                case RoleKnightTower: return RoleEnabled(role) ? 1 : 0;
                default: return 0;
            }
        }

        private static int EffectiveTarget(int role, int side) => TowerRole(role)
            ? HermitTowerRestock.TotalCount(role) : role == RoleCitizenHall ? ModConfig.AutoRestockPeasantsTarget.Value : RoleTarget(role, side);

        private static long ReadLaneSettings()
        {
            int peasantCap = RoleEnabled(RoleCitizenHall) ? ModConfig.AutoRestockPeasantsTarget.Value : -1;
            bool changed = peasantCap != _lastPeasantCap;
            if (changed) _laneRetryAfter[RoleCitizenHall] = 0f;
            _lastPeasantCap = peasantCap;
            for (int lane = 0; lane < LaneCount; lane++)
            {
                int role = LaneRole(lane);
                int value = RoleEnabled(role) ? RoleTarget(role, LaneSide(lane)) : -1;
                if (_laneSettingValues[lane] == value) continue;
                _laneSettingValues[lane] = value;
                _laneRetryAfter[lane] = 0f;
                changed = true;
            }
            return changed ? unchecked(_lastSettings + 1) : _lastSettings;
        }

        private static bool BankerInCurrentWorld(Banker banker, World world)
        {
            Transform layer = world.gameLayer;
#if IL2CPP
            return Il2CppFastRead.IsLive(banker) && Il2CppFastRead.IsLive(layer)
                && Il2CppFastRead.ComponentIsInLayer(banker, layer)
                && Il2CppFastRead.ComponentSceneHandle(banker) == Il2CppFastRead.ComponentSceneHandle(layer);
#else
            if (!Alive(banker) || layer == null) return false;
            Transform t = banker.transform;
            return t != null && t.IsChildOf(layer)
                && banker.gameObject.scene.handle == layer.gameObject.scene.handle;
#endif
        }

        private static bool NetworkReady()
        {
            return !NetworkBigBoss.IsOnline || !NetworkBigBoss.IsClientPresent
                || NetworkBigBoss.HasClientCaughtUp;
        }

        private static void DetectWorldChange(World world)
        {
            Transform layer = world.gameLayer;
#if IL2CPP
            int handle = Il2CppFastRead.ComponentSceneHandle(layer);
#else
            int handle = layer.gameObject.scene.handle;
#endif
            if (_worldPtr == world.Pointer && _layerPtr == layer.Pointer && _sceneHandle == handle) return;
            // Release local reservation flags without teleporting old-world actors.
            Reset(false);
            AutoRestockCounts.Reset();
            _countsReady = false;
            _ammoReady = false;
            _musketeerReady = false;
            _layerPtr = layer.Pointer;
            _faultedTargets.Clear();
            Array.Clear(_laneRetryAfter, 0, LaneCount);
            Array.Clear(_tierCursors, 0, _tierCursors.Length);
            _lastSafeSideMask = -1;
            ClearSummaryState();
            Array.Clear(_motionLogged, 0, RoleCount);
            _summaryLogs = 0;
            _worldPtr = world.Pointer;
            _sceneHandle = handle;
            _faultLoggedWorld = false;
            _nextScanTime = Time.time + ScanInterval;
        }

        // -------------------------------------------------------------- roster
        private static bool Alive(Component c)
        {
            return c != null && c.gameObject != null;
        }

        // -------------------------------------------------------------- targets
        private struct ShopSnapshot
        {
            public GameObject GO;
            public IntPtr Ptr;
            public int InstanceId;
            public Payable Target;          // 店或弹药 Payable：原生付款对象
            public PayableShop Shop;        // 仅真店非空（slots/_items/maxItems 门专用）
            public int Role;
            public int Side;
            public int Lane => LaneIndex(Role, Side);
            public int Price;
            public int Items;
            public int CountAt;             // 弹药：该站点本地未用量，用于公平选择
        }

        private static readonly List<Payable> _payableScratch = new List<Payable>(16);

        /// <summary>按角色族收集候选：0..5 读事件缓存店列表，6..7 读弹药缓存目标；均不扫描场景。</summary>
        private static void CollectTargets(Managers managers, List<ShopSnapshot> output)
        {
            output.Clear();
            for (int role = 0; role < RoleCount; role++)
            {
                if (!NeedsOrder(role) && (!SidedRole(role) || !NeedsOrder(LaneIndex(role, SideRight)))) continue;
                if (ShopRole(role)) CollectShopTargets(managers, role, output);
                else if (role == RoleMusketeer)
                {
                    if (MusketeerShop.TryGetAutoRestockTarget(out var target))
                    {
                        var go = target.gameObject;
                        output.Add(new ShopSnapshot { GO = go, Ptr = go.Pointer,
                            InstanceId = go.GetInstanceID(), Target = target, Role = role, Side = SideAny, Price = MusketeerShop.Price });
                    }
                }
                else CollectPayableTargets(managers, role, output);
            }
        }

        private static void CollectShopTargets(Managers managers, int role, List<ShopSnapshot> output)
        {
            foreach (PayableShop shop in AutoRestockCounts.Shops)
            {
                if (shop == null || !shop.enabled) continue;
                GameObject go = shop.gameObject;
                if (go == null || !go.activeInHierarchy
                    || !go.transform.IsChildOf(managers.world.gameLayer)) continue;
                Droppable prefab = shop.itemPrefab;
                if (prefab == null) continue;
                if (AutoRestockCounts.ClassifyShop(shop) != CountsRole(role)) continue;
                int side = SidedRole(role) ? AutoRestockCounts.SideOf(shop) : SideAny;
                if ((SidedRole(role) && (uint)side > SideRight) || !NeedsOrder(LaneIndex(role, side))) continue;
                output.Add(new ShopSnapshot
                {
                    GO = go,
                    Ptr = go.Pointer,
                    InstanceId = go.GetInstanceID(),
                    Target = shop,
                    Shop = shop,
                    Role = role,
                    Side = side,
                    Price = shop.Price,
                    Items = shop.GetItemCount()
                });
            }
        }

        private static void CollectPayableTargets(Managers managers, int role, List<ShopSnapshot> output)
        {
            bool tower = TowerRole(role);
            bool citizenHall = role == RoleCitizenHall;
            if (tower) HermitTowerRestock.GetPayables(role, _payableScratch);
            else if (citizenHall) CitizenHallRestock.GetPayables(_payableScratch);
            else SiegeAmmoCounts.GetPayables(role, _payableScratch);
            for (int i = 0; i < _payableScratch.Count; i++)
            {
                Payable payable = _payableScratch[i];
                if (payable == null) continue;
                GameObject go = payable.gameObject;
                if (go == null || !go.activeInHierarchy
                    || !go.transform.IsChildOf(managers.world.gameLayer)) continue;
                if (!tower && !citizenHall && SiegeAmmoCounts.Classify(payable) != role) continue;
                int side = SidedRole(role) ? SiegeAmmoCounts.SideOf(payable) : SideAny;
                if ((SidedRole(role) && (uint)side > SideRight) || !NeedsOrder(LaneIndex(role, side))) continue;
                output.Add(new ShopSnapshot
                {
                    GO = go,
                    Ptr = go.Pointer,
                    InstanceId = go.GetInstanceID(),
                    Target = payable,
                    Role = role,
                    Side = side,
                    Price = payable.Price,
                    CountAt = tower ? 0 : citizenHall ? CitizenHallRestock.Available(payable) : SiegeAmmoCounts.CountAt(payable)
                });
            }
        }

        private static int Live(int role, int side) => role == RoleMusketeer ? _musketeerLive
            : role == RoleCitizenHall ? Live(RolePeasant, SideAny)
            : TowerRole(role) ? HermitTowerRestock.TakenCount(role)
            : side == SideAny ? AutoRestockCounts.LiveCount(CountsRole(role)) : AutoRestockCounts.LiveCount(CountsRole(role), side);
        private static int Stock(int role, int side) => role == RoleMusketeer ? _musketeerGuns
            : role == RoleCitizenHall ? 0
            : TowerRole(role) ? HermitTowerRestock.AvailableCount(role)
            : side == SideAny ? AutoRestockCounts.StockCount(CountsRole(role)) : AutoRestockCounts.StockCount(CountsRole(role), side);
        private static int Incoming(int role, int side) => role == RoleMusketeer || TowerRole(role) ? 0
            : role == RoleCitizenHall ? Incoming(RolePeasant, SideAny)
            : side == SideAny ? AutoRestockCounts.IncomingCount(CountsRole(role)) : AutoRestockCounts.IncomingCount(CountsRole(role), side);

        private static int ExistingCoverage(int role, int side) => AmmoRole(role)
            ? (side == SideAny ? SiegeAmmoCounts.Count(role) : SiegeAmmoCounts.Count(role, side))
            : Live(role, side) + Stock(role, side) + Incoming(role, side);

        private static bool LaneBuilt(int role, int side)
        {
            if (TowerRole(role)) return HermitTowerRestock.TotalCount(role) > 0;
            if (role == RoleCitizenHall) return CitizenHallRestock.TotalCount > 0;
            if (role == RoleForgeSword)
                return AutoRestockCounts.HasShop(CountsRole(role), SideLeft) || AutoRestockCounts.HasShop(CountsRole(role), SideRight);
            return side == SideAny
                || (AmmoRole(role) ? SiegeAmmoCounts.HasSite(role, side) : AutoRestockCounts.HasShop(CountsRole(role), side));
        }

        private static int SnapshotCoverage(int lane)
            => _roster[lane] + _stock[lane] + _incoming[lane] + _ammo[lane];

        private static int PeasantReservations(Order except = null)
        {
            int count = 0;
            foreach (var order in _orders)
                if (order != except && order.Phase != Phase.Departing
                    && (order.Role == RolePeasant || order.Role == RoleCitizenHall)) count++;
            return count;
        }

        private static bool NeedsOrder(int lane)
        {
            int role = LaneRole(lane);
            return RoleReady(role) && _laneBuilt[lane] && _reserved[lane] == 0 && _laneSettingValues[lane] > 0
                && !_laneSafeRedirected[lane]
                && (role == RoleCitizenHall ? CitizenHallRestock.EligibleCount > 0
                    && SnapshotCoverage(lane) + PeasantReservations() < EffectiveTarget(role, SideAny)
                    : TowerRole(role) ? _towerOpen[lane] > 0 : _laneSettingValues[lane] > SnapshotCoverage(lane));
        }

        // 同一门控评估，可选输出真实阻塞原因；门控顺序与含义保持不变。
        // PayableShop 保留 slots/_items/maxItems 与对象池门；弹药（6..7）只走
        // 原生 Payable 门（CanPay/Currency/forceBlock/选中/玩家占用/网络/持冠）。
        private static bool ShopBuyable(ShopSnapshot s, bool onlineReady)
            { return ShopBuyable(s, onlineReady, out _); }

        private static bool ShopBuyable(ShopSnapshot s, bool onlineReady, out string reason)
        {
            Payable payable = s.Target;
            PayableShop shop = s.Shop;
            reason = "店铺失效";
            if (payable == null || !payable.enabled || s.GO == null || !s.GO.activeInHierarchy) return false;
            if (shop != null && !shop.enabled) return false;
            var world = Managers.Inst?.world;
            if (world?.gameLayer == null || !s.GO.transform.IsChildOf(world.gameLayer)) return false;
            bool hermitTower = TowerRole(s.Role);
            if (!hermitTower && s.Role != RoleMusketeer && s.Role != RoleCitizenHall && (shop != null ? AutoRestockCounts.ClassifyShop(shop) != CountsRole(s.Role)
                             : SiegeAmmoCounts.Classify(payable) != s.Role)) return false;
            reason = "店铺故障";
            if (_faultedTargets.TryGetValue(s.Ptr, out int faultId) && faultId == s.InstanceId) return false;
            if (shop != null)
            {
                WorkableBuilding wb = shop._workableBuilding;
                reason = "店铺建造中";
                if (wb == null || wb.UnderConstruction) return false;
            }
            reason = "非金币交易";
            if (payable.Currency != CurrencyType.Coins) return false;
            reason = "价格异常";
            if (s.Price < MinPrice || s.Price > MaxPrice) return false;
            reason = "支付被阻止";
            if (payable.forceBlockPayment) return false;
            reason = "玩家支付占用";
            if (payable.selectedByP1 || payable.selectedByP2) return false;
            if (payable.PlayerSelecting != null || payable.interactingPlayer != null) return false;
            if (PlayersEngaging(payable)) return false;
            reason = "网络未就绪";
            if (NetworkBigBoss.IsOnline && (payable.parentHeaderRef == null || payable._payRPCIndex < 0))
                return false;
            if (onlineReady && !NetworkReady()) return false;
            if (s.Role == RoleCatapultBarrel)
            {
                reason = "火药桶对象池未就绪";
                var barrelSite = s.GO.GetComponent<PayableWorkshopBarrel>();
                var barrelPrefab = barrelSite != null ? barrelSite.rollableBarrelPrefab : null;
                if (barrelPrefab == null || BiomeData.Current == null) return false;
                var resolved = BiomeData.Current.GetAssetSwapForThis<GameObject>(barrelPrefab.gameObject);
                if (resolved == null || Pool.GetPoolFromPrefabAsset(resolved) == null) return false;
            }
            if (s.Role == RoleFireTowerAmmo && NetworkBigBoss.IsClientPresent)
            {
                reason = "火焰塔弹药同步未就绪";
                var tower = s.GO.GetComponent<FireTower>();
                if (tower == null || tower._parentHeaderRef == null || tower._fireJarsActiveIndex < 0) return false;
            }
            reason = "无持冠玩家";
            if ((hermitTower || NetworkBigBoss.IsOnline || payable.priceIncrease != 0) && Managers.Inst.kingdom.GetNearestPlayerWithCrown(
                payable.GetApproximateGameLayerPosition()) == null) return false;
            reason = "统计未就绪";
            if (Managers.Inst.stats == null || Managers.Inst.currency == null) return false;
            if (shop != null)
            {
                reason = "对象池未就绪";
                if (Pool.GetPoolFromPrefabAsset(shop.itemPrefab.gameObject) == null) return false;
                reason = "店铺已满";
                int capacity = Mathf.Min(shop.maxItems, shop._limitedNumItems);
                if (shop.GetItemCount() >= capacity) return false;
            }
            if (s.Role == RoleFireTowerAmmo && !FireTowerRestockCapacity.CanPurchase(payable, out reason))
                return false;
            if (s.Role == RoleMusketeer) return MusketeerShop.CanAutoRestock(payable, out reason);
            if (hermitTower && !HermitTowerRestock.CanPurchase(payable, s.Role, out reason)) return false;
            if (s.Role == RoleCitizenHall && !CitizenHallRestock.CanPurchase(payable, out reason)) return false;
            reason = "原生付款暂不可用";
            return payable.CanPay(null);
        }

        internal static bool PlayerSelectedOrEngaging(Payable target)
        {
#if IL2CPP
            if (target._selectedByP1_k__BackingField || target._selectedByP2_k__BackingField
                || Il2CppFastRead.IsLive(target._PlayerSelecting_k__BackingField)
                || Il2CppFastRead.IsLive(target._interactingPlayer)) return true;
#else
            if (target.selectedByP1 || target.selectedByP2
                || target.PlayerSelecting != null
                || target.interactingPlayer != null) return true;
#endif
            return PlayersEngaging(target);
        }

        internal static bool PlayersEngaging(Payable target)
        {
#if IL2CPP
            Managers managers = Managers.Inst;
            Kingdom kingdom = Il2CppFastRead.IsLive(managers) ? managers.kingdom : null;
            if (!Il2CppFastRead.IsLive(kingdom)) return false;
            Player p1 = kingdom.playerOne, p2 = kingdom.playerTwo;
            return (Il2CppFastRead.IsLive(p1) && (SamePayable(p1._selectedPayable_k__BackingField, target)
                        || SamePayable(p1._completingPayable, target)))
                || (Il2CppFastRead.IsLive(p2) && (SamePayable(p2._selectedPayable_k__BackingField, target)
                        || SamePayable(p2._completingPayable, target)));
#else
            Kingdom kingdom = Managers.Inst?.kingdom;
            if (kingdom == null) return false;
            Player p1 = kingdom.playerOne, p2 = kingdom.playerTwo;
            return (p1 != null && (SamePayable(p1.selectedPayable, target)
                        || SamePayable(p1._completingPayable, target)))
                || (p2 != null && (SamePayable(p2.selectedPayable, target)
                        || SamePayable(p2._completingPayable, target)));
#endif
        }

        private static bool SamePayable(Payable payable, Payable target)
        {
#if IL2CPP
            return Il2CppFastRead.IsLive(payable) && payable.Pointer == target.Pointer;
#else
            return payable != null && payable.Pointer == target.Pointer;
#endif
        }

        // --------------------------------------------------------------- orders
        private static void StepOrders(Banker banker, Managers managers,
            World world, float now, bool taxTick)
        {
#if IL2CPP
            AutoRestockCoinSlotVisual.Tick(Il2CppFastRead.DeltaTime());
#elif MONO || AUTO_RESTOCK_VISUAL_TESTS
            AutoRestockCoinSlotVisual.Tick(Time.deltaTime);
#endif
            int stepped = 0;
            for (int i = _orders.Count - 1; i >= 0 && stepped < MaxOrders; i--)
            {
                Order o = _orders[i];
                // Movement runs each frame, independent of the slower coin cadence.
                if (o.Phase == Phase.Departing)
                {
                    stepped++;
                    StepMovement(o, banker, world, i, true);
                    continue;
                }
                stepped++;
                bool actionDue = now >= o.NextActionTime;
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
                if (o.Phase == Phase.FinalWait && !AutoRestockCoinSlotVisual.ReadyForPurchase(o.VisualId, o.CoinsSent - 1))
                    actionDue = false;
#endif
                if (!OrderContextValid(o, banker, managers, world, actionDue, taxTick))
                {
                    CancelOrder(i, "context");
                    continue;
                }
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
                if (o.Phase != Phase.Approach && !AutoRestockCoinSlotVisual.HasActiveOrder(o.VisualId))
                {
                    if (!AutoRestockCoinSlotVisual.RestoreOrder(o.Target, o.VisualId, o.NativePrice,
                        o.TotalCost, o.CoinsSent, o.Assistant))
                    {
                        CancelOrder(i, "visual");
                        continue;
                    }
                    if (o.Phase == Phase.FinalWait)
                        o.NextActionTime = Math.Max(o.NextActionTime, now + PostLandingPause);
                }
#endif
                if (!actionDue) continue;
                switch (o.Phase)
                {
                    case Phase.Approach:
                        if (StepMovement(o, banker, world, i, false))
                        {
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
                            if (!AutoRestockCoinSlotVisual.BeginOrder(o.Target, o.VisualId,
                                o.NativePrice, o.TotalCost, o.Assistant))
                            {
                                CancelOrder(i, "visual");
                                continue;
                            }
#endif
                            o.Phase = Phase.StartDelay;
                            o.NextActionTime = now + StartDelay;
                            TraceMotion(o, 2, "arrived");
                        }
                        break;
                    case Phase.StartDelay:
                        o.Phase = Phase.SendingCoins;
                        goto case Phase.SendingCoins;
                    case Phase.SendingCoins:
                        if (!EmitCoin(o))
                        {
                            CancelOrder(i, "coin");
                            continue;
                        }
                        if (o.CoinsSent >= o.TotalCost)
                        {
                            o.Phase = Phase.FinalWait;
                            o.NextActionTime = now + FinalDelay;
                        }
                        else o.NextActionTime = now + CoinInterval;
                        break;
                    case Phase.FinalWait:
                        FinalizePurchase(o, banker, i);
                        break;
                }
            }
        }

        private static bool StepMovement(Order o, Banker banker, World world,
            int orderIndex, bool departing)
        {
            bool arrived = false;
            bool valid = false;
            try
            {
                // Scaled actual frame time; pause does not accrue travel.
#if IL2CPP
                float delta = Il2CppFastRead.DeltaTime();
#else
                float delta = Time.deltaTime;
#endif
                valid = BankerInCurrentWorld(banker, world)
                    && BankAssistantCoordinator.IsCurrentRestockBanker(banker)
                    && float.IsFinite(delta) && delta >= 0f;
                if (valid)
                {
                    o.MovementElapsed += delta;
                    valid = BankAssistantCoordinator.MoveRestockAssistant(o.AssistantIndex,
                        o.Assistant, departing ? o.DepartureX : o.ArrivalX,
                        departing ? DepartureSpeed : ApproachSpeed, delta, out arrived);
                }
            }
            catch { valid = false; }
            if (!valid || o.MovementElapsed >= MovementTimeout)
            {
                // A paid order only releases its lease; no purchase path can run again.
                if (!departing) _laneRetryAfter[o.Lane] = Time.time + ScanInterval;
                ReleaseOrder(o, true); // Coordinator validates current world before any teleport.
                _orders.RemoveAt(orderIndex);
                return false;
            }
            if (departing && arrived)
            {
                TraceMotion(o, 4, "walked-out");
                ReleaseOrder(o, true, keepVisual: true);
                _orders.RemoveAt(orderIndex);
                return false;
            }
            return arrived;
        }

        private static bool OrderContextValid(Order o, Banker banker, Managers managers,
            World world, bool actionDue = true, bool taxTick = true)
        {
            if (!GreekBankScope.IsActive) return false; // 作用域未激活时不处理订单
            if (!ModConfig.Enabled.Value || !RoleEnabled(o.Role) || !RoleReady(o.Role)) return false;
#if IL2CPP
            if (Il2CppFastRead.TimeScale() <= 0f || !Il2CppFastRead.HasWorldAuth()) return false;
            if (!Il2CppFastRead.IsLive(o.Assistant) || !Il2CppFastRead.IsLive(o.TargetGO)) return false;
#else
            if (Time.timeScale <= 0f || !NetworkBigBoss.HasWorldAuth) return false;
            if (o.Assistant == null || o.TargetGO == null) return false;
#endif
            if (!BankerInCurrentWorld(banker, world)) return false;
            // Once at the counter, never emit/pay after external displacement.
            if (o.Phase != Phase.Approach)
            {
#if IL2CPP
                float distance = MathF.Abs(Il2CppFastRead.Position(o.Assistant.transform).x - o.ArrivalX);
#else
                float distance = MathF.Abs(o.Assistant.transform.position.x - o.ArrivalX);
#endif
                if (!float.IsFinite(distance) || distance > 0.02f) return false;
            }
#if IL2CPP
            if (o.TargetGO.Pointer != o.TargetPtr
                || Il2CppFastRead.InstanceId(o.TargetGO) != o.TargetInstanceId) return false;
#else
            if (o.TargetGO.Pointer != o.TargetPtr
                || o.TargetGO.GetInstanceID() != o.TargetInstanceId) return false;
#endif
            Payable target = o.Target;
#if IL2CPP
            if (!Il2CppFastRead.IsLive(target) || !Il2CppFastRead.BehaviourEnabled(target)
                || !Il2CppFastRead.ActiveInHierarchy(o.TargetGO)) return false;
            if (Il2CppFastRead.IsLive(o.Shop) && !Il2CppFastRead.BehaviourEnabled(o.Shop)) return false;
            float targetX = Il2CppFastRead.Position(o.TargetGO.transform).x;
            int nativePrice = target.price;
            CurrencyType currency = target._currency;
#else
            if (target == null || !target.enabled || !o.TargetGO.activeInHierarchy) return false;
            if (o.Shop != null && !o.Shop.enabled) return false;
            float targetX = o.TargetGO.transform.position.x;
            int nativePrice = target.Price;
            CurrencyType currency = target.Currency;
#endif
            if (!float.IsFinite(targetX) || MathF.Abs(targetX - o.TargetX) > 0.02f) return false;
            // 原价变化或君主介入/余额不足：每帧即时退让清场（IL2CPP 走直读 backing fields，零装箱）。
            if (nativePrice != o.NativePrice || PlayerSelectedOrEngaging(target)
                || target.forceBlockPayment || currency != CurrencyType.Coins
                || banker._stashedCoins < o.TotalCost) return false;
            bool checkCadenceGates = actionDue || taxTick;
            if (!checkCadenceGates && o.Phase != Phase.Approach) return true;
            if (!BankAssistantCoordinator.IsCurrentRestockBanker(banker)
                || !BankAssistantCoordinator.RestockReservationValid(o.AssistantIndex, o.Assistant))
                return false;
            if (!checkCadenceGates) return true;
            if (!o.TargetGO.transform.IsChildOf(world.gameLayer)) return false;
            // Firearm counts resolve the save identity and traverse the career registry.
            // Refresh them on identity changes or before the next action.
            bool refreshCounts = actionDue || o.Role != RoleMusketeer;
#if IL2CPP
            refreshCounts |= _musketeerCountsDirty && o.Role == RoleMusketeer;
#endif
            if (refreshCounts && !RefreshRoleCounts(o.Role, false)) return false;
            if (o.Side != SideAny)
            {
                if (!LaneBuilt(o.Role, o.Side)) return false;
                if (SafeSideRedirectRole(o.Role) && SafeSideRedirected(managers, o.Side)) return false;
                int actualSide = AmmoRole(o.Role)
                    ? SiegeAmmoCounts.SideOfCached(o.TargetPtr, o.TargetInstanceId, target.Pointer)
                    : AutoRestockCounts.SideOfCached(o.TargetPtr, !ReferenceEquals(o.Shop, null) ? o.Shop.Pointer : IntPtr.Zero);
                if (actualSide != o.Side) return false;
            }
            if (o.Role == RoleCitizenHall && (!CitizenHallRestock.CanPurchase(target, out _)
                || ExistingCoverage(o.Role, o.Side) + PeasantReservations(o) >= EffectiveTarget(o.Role, o.Side))) return false;
            if (EffectiveTarget(o.Role, o.Side) <= ExistingCoverage(o.Role, o.Side)) return false;
            return !actionDue || ShopBuyableSnapshot(o);
        }

        private static bool EmitCoin(Order o)
        {
            Transform helper = o.Assistant.transform;
            Transform targetT = o.Target.transform;
            if (helper == null || targetT == null) return false;
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
#if IL2CPP
            Vector3 pos = Il2CppFastRead.Position(helper);
#else
            Vector3 pos = helper.position;
#endif
            float facing = pos.x <= o.TargetX ? 1f : -1f;
            Vector3 hand = pos + new Vector3(facing * 0.10f, 0.72f, 0f);
            if (!AutoRestockCoinSlotVisual.LaunchCoin(o.VisualId, o.CoinsSent, hand)) return false;
#endif
            o.CoinsSent++;
            return true;
        }

        private static void FinalizePurchase(Order o, Banker banker, int orderIndex)
        {
            // 扣款最终口的入口闸门：关闭或加载中立即取消，不做任何计数或付款准备。
            // TrySpendForAutoRestock 也会复核作用域和当前权威银行家。
            if (!GreekBankScope.IsActive)
            {
                CancelOrder(orderIndex, "scope");
                return;
            }
            // Flush event deltas and compare stock across every shop of this role.
            Managers managers = Managers.Inst;
            Kingdom kingdom = managers?.kingdom;
            World world = managers?.world;
            if (kingdom == null || world == null
                || !BankerInCurrentWorld(banker, world))
            {
                CancelOrder(orderIndex, "world");
                return;
            }
            if (!RefreshRoleCounts(o.Role, !ShopRole(o.Role))
                || !OrderContextValid(o, banker, managers, world))
            { CancelOrder(orderIndex, "counts"); return; }
            int existing = ExistingCoverage(o.Role, o.Side);
            // 扣除本订单自身那1个预留，避免自我阻塞。
            int others = 0;
            for (int i = 0; i < _orders.Count; i++)
                if (i != orderIndex && _orders[i].Lane == o.Lane
                    && _orders[i].Phase != Phase.Departing) others++;
            if (o.Role == RoleCitizenHall) others = PeasantReservations(o);
            if (EffectiveTarget(o.Role, o.Side) <= existing + others)
            {
                CancelOrder(orderIndex, "met");
                return;
            }
            if (!NetworkReady() || !ShopBuyableSnapshot(o))
            {
                CancelOrder(orderIndex, "gate");
                return;
            }
            int price = o.TotalCost;
            if (o.Role == RoleMusketeer)
            {
                var result = MusketeerShop.PurchaseForAutoRestock(o.Target, banker, () =>
                {
                    o.Phase = Phase.Departing;
                    o.MovementElapsed = 0f;
                    _needsPlan = true;
                }, out string reason);
                if (result == MusketeerShop.AutoPurchaseResult.Rejected)
                { CancelOrder(orderIndex, reason); return; }
                // Even an exception in the paid callback cannot leave this order chargeable.
                o.Phase = Phase.Departing;
                o.MovementElapsed = 0f;
                _needsPlan = true;
                if (result == MusketeerShop.AutoPurchaseResult.PaidUncertain)
                    MarkFault(o, new InvalidOperationException("paid gun shipment unconfirmed: " + reason));
                else
                {
                    RefreshMusketeers();
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
                    AutoRestockCoinSlotVisual.CompleteOrder(o.VisualId);
#endif
                }
                return;
            }
            // 付前闸（2026-09-24 #49 实机根因）：离线 TransactionComplete 不给 ShopScythe/
            // ShopForge 的统计分支赋 interactingPlayer（PayableShop.Pay 直接解引用 playerId），
            // 该 NRE 会被 Il2CppInterop trampoline 吞掉——原生调用方与我们都不见异常，照记
            // "成功"而 CreateItem 永不执行=扣款不出货死循环。镜像原生在线分支
            // （Payable.TransactionComplete :702 的 GetNearestPlayerWithCrown 赋值，含同款
            // 位置读法）付款前确保玩家附着；仍拿不到玩家则本单取消不扣款（funds 早退自行
            // 释放；成功路径由收尾 finally 的既有清理释放）。Crown 查询抛错与本店无关，
            // 不拉黑——落回 no-player 取消走 2s 重试。
            bool playerAttachedByUs = false;
            try
            {
                if (o.Target.interactingPlayer == null)
                {
                    o.Target.interactingPlayer = kingdom.GetNearestPlayerWithCrown(
                        o.Target.GetApproximateGameLayerPosition());
                    playerAttachedByUs = o.Target.interactingPlayer != null;
                }
            }
            catch { }
            if (o.Target.interactingPlayer == null)
            {
                CancelOrder(orderIndex, "no-player");
                return;
            }
            int availableBefore = o.Role == RoleCitizenHall ? CitizenHallRestock.Available(o.Target) : -1;
            int itemsBefore = -1;
            if (ShopRole(o.Role))
            {
                try { itemsBefore = o.Shop.GetItemCount(); } catch { }
            }
            // 唯一经济commit：原子扣款，同步ledger/Castle/Stats。
            if (!PatchEconomy_Banker.TrySpendForAutoRestock(banker, price))
            {
                // funds 早退不走下面的 finally：先释放我们刚合成的附着，别让它压住
                // 规划门（"玩家支付占用"）把本店锁出本会话的自动补货。
                if (playerAttachedByUs)
                {
                    try { o.Target.interactingPlayer = null; } catch { }
                }
                CancelOrder(orderIndex, "funds");
                return;
            }
            // Commit boundary: discard budget/incoming reservation before calling native
            // code, even if that call or its cleanup fails after spawning stock.
            o.Phase = Phase.Departing;
            o.MovementElapsed = 0f;
            _needsPlan = true;
            try
            {
                // 先扣款后原生购买，同一同步函数内完成，不中间yield。
                o.Target.TransactionComplete();
                if (ShopRole(o.Role))
                {
                    // 出货验证（#49 保险丝）：被吞的 NRE 死在 CreateItem 之前，GetItemCount
                    // 不变。只认实物 +1 才计数记成功；否则按 fault 拉黑本店（本会话），
                    // 掐断"扣款→不出货→再下单"的漏币循环。
                    int itemsAfter = -2;
                    try { itemsAfter = o.Shop.GetItemCount(); } catch { }
                    if (itemsAfter >= 0 && itemsBefore >= 0 && itemsAfter <= itemsBefore)
                    {
                        MarkFault(o, new InvalidOperationException(
                            "paid but no item spawned: " + itemsBefore + "->" + itemsAfter));
                        return;
                    }
                    AutoRestockCounts.HookShopAddItem(o.Shop);
                }
                else if (o.Role == RoleCitizenHall)
                {
                    int availableAfter = CitizenHallRestock.Available(o.Target);
                    if (availableAfter < 0 || availableAfter >= availableBefore)
                    {
                        MarkFault(o, new InvalidOperationException("paid but no citizen purchased: " + availableBefore + "->" + availableAfter));
                        return;
                    }
                    CitizenHallRestock.Refresh(managers, true);
                    _countsReady = AutoRestockCounts.Refresh(managers);
                }
                else if (TowerRole(o.Role))
                {
                    if (!HermitTowerRestock.ConfirmShipped(o.Target, out string error))
                    {
                        MarkFault(o, new InvalidOperationException(error));
                        return;
                    }
                    _towerReady = HermitTowerRestock.Refresh(managers, true);
                }
                // 弹药原生付款不出事件：强制刷新快照，下一单立即看到新弹药，不靠低计数兜底。
                else RefreshedAmmo(managers, true);
                if (!_successLogged[o.Role])
                {
                    _successLogged[o.Role] = true;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        "[AutoRestock] " + RoleNames[o.Role] + " 补货成功 price=" + price
                        + " nativePrice=" + o.NativePrice + " coins=" + o.CoinsSent);
                }
            }
            catch (Exception e)
            {
                // 已扣款但购买未确认：不退款、不重试，本world该店标fault一次。
                MarkFault(o, e);
            }
            finally
            {
                try
                {
                    var selected = o.Target.PlayerSelecting;
                    // PerformPay may Select a nearby player after increasing price, even offline.
                    // The preflight had no selection; preserve only an actual new player-owned payment.
                    if (selected != null && !SamePayable(selected.selectedPayable, o.Target)
                        && !SamePayable(selected._completingPayable, o.Target))
                        o.Target.Deselect(selected);
                    // Native online TransactionComplete temporarily selects its nearest player.
                    // No player owned this target on entry; release only the synthetic interaction.
                    if (!o.Target.selectedByP1 && !o.Target.selectedByP2
                        && o.Target.PlayerSelecting == null && !PlayersEngaging(o.Target))
                        o.Target.interactingPlayer = null;
                }
                catch (Exception e)
                {
                    // A cleanup fault is also uncertain native completion; retain the
                    // paid phase and never allow a second debit for this order.
                    MarkFault(o, e);
                }
            }
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
            AutoRestockCoinSlotVisual.CompleteOrder(o.VisualId);
#endif
        }

        private static bool ShopBuyableSnapshot(Order o)
        {
            var snap = new ShopSnapshot
            {
                GO = o.TargetGO,
                Ptr = o.TargetPtr,
                InstanceId = o.TargetInstanceId,
                Target = o.Target,
                Shop = o.Shop,
                Role = o.Role,
                Side = o.Side,
                Price = o.Target.Price
            };
            return ShopBuyable(snap, true);
        }

        private static void MarkFault(Order o, Exception e)
        {
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
            AutoRestockCoinSlotVisual.ClearOrder(o.VisualId);
#endif
            // Use the captured identity: native failure may already have destroyed the target.
            if (_faultedTargets.TryGetValue(o.TargetPtr, out int oldId) && oldId == o.TargetInstanceId) return;
            _faultedTargets[o.TargetPtr] = o.TargetInstanceId;
            try
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
                    "[AutoRestock] shop fault id=" + o.TargetInstanceId + ": " + e.GetType().Name);
            }
            catch { } // Diagnostics must not interrupt a paid assistant's departure.
        }

        private static void CancelOrder(int index, string reason)
        {
            Order o = _orders[index];
            _laneRetryAfter[o.Lane] = Time.time + ScanInterval;
            // 未扣款即取消：助手回家，保留原有收币功能。
            ReleaseOrder(o, true);
            _orders.RemoveAt(index);
        }

        private static void ReleaseOrder(Order o, bool returnHome, bool keepVisual = false)
        {
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
            if (!keepVisual) AutoRestockCoinSlotVisual.ClearOrder(o.VisualId);
#endif
            try
            {
                BankAssistantCoordinator.ReleaseRestockAssistant(
                    o.AssistantIndex, o.Assistant, returnHome);
            }
            catch { }
            _needsPlan = true;
            o.Assistant = null;
            o.Target = null;
            o.Shop = null;
            o.TargetGO = null;
        }

        // ------------------------------------------------------------------ scan
        private static readonly List<ShopSnapshot> _candidateCache = new List<ShopSnapshot>();

        private static void ScanAndAssign(Banker banker, Managers managers, int safeSideMask)
        {
            for (int lane = 0; lane < LaneCount; lane++)
            {
                int role = LaneRole(lane), side = LaneSide(lane);
                bool wasSafeRedirected = _laneSafeRedirected[lane];
                bool safeRedirected = SafeSideRedirectRole(role) && SafeSideBit(safeSideMask, side);
                _laneSafeRedirected[lane] = safeRedirected;
                if (wasSafeRedirected && !safeRedirected) _laneRetryAfter[lane] = 0f;
                bool ammo = AmmoRole(role);
                _roster[lane] = ammo ? 0 : Live(role, side);
                _stock[lane] = ammo ? 0 : Stock(role, side);
                _incoming[lane] = ammo ? 0 : Incoming(role, side);
                _ammo[lane] = ammo ? (side == SideAny ? SiegeAmmoCounts.Count(role) : SiegeAmmoCounts.Count(role, side)) : 0;
                _towerTotal[lane] = TowerRole(role) ? HermitTowerRestock.TotalCount(role) : 0;
                _towerOpen[lane] = TowerRole(role) ? HermitTowerRestock.OpenCount(role) : 0;
                _laneBuilt[lane] = LaneBuilt(role, side);
                _retiredSite[lane] = role == RoleFireTowerAmmo && SiegeAmmoCounts.HasRetiredSite(role, side);
                _reserved[lane] = 0;
                _laneBlockReason[lane] = null;
            }
            CancelSurplusOrders();
            long held = 0;
            foreach (Order order in _orders)
            {
                if (order.Phase == Phase.Departing) continue;
                _reserved[order.Lane]++;
                held += order.TotalCost;
            }

            bool deficit = false;
            for (int lane = 0; lane < LaneCount; lane++)
                deficit |= NeedsOrder(lane);
            _candidateCache.Clear();
            if (!deficit)
            {
                UpdateSummaries(_reserved);
                _nextScanTime = float.PositiveInfinity;
                return;
            }

            CollectTargets(managers, _candidateCache);
            long stashed = banker._stashedCoins;
            for (int tier = 1; tier <= 3; tier++)
            {
                int length = TierLength(tier);
                int start = _tierCursors[tier - 1];
                for (int probe = 0; probe < length; probe++)
                {
                    int offset = (start + probe) % length;
                    int lane = TierLane(tier, offset);
                    if (!NeedsOrder(lane)) continue;
                    if (_orders.Count >= MaxOrders) { _laneBlockReason[lane] = "订单已满"; continue; }
                    if (Time.time < _laneRetryAfter[lane]) { _laneBlockReason[lane] = "冷却中"; continue; }
                    if (!NetworkReady()) { _laneBlockReason[lane] = "网络未就绪"; continue; }

                    int role = LaneRole(lane);
                    bool ammo = AmmoRole(role), found = false;
                    ShopSnapshot best = default;
                    string bestReason = null;
                    foreach (ShopSnapshot candidate in _candidateCache)
                    {
                        if (candidate.Lane != lane || ShopHasOrder(candidate.Ptr)) continue;
                        if (ShopBuyable(candidate, true, out string why))
                        {
                            if (!found || (role == RoleCitizenHall ? candidate.CountAt > best.CountAt
                                : ammo ? candidate.CountAt < best.CountAt
                                : candidate.Price < best.Price || (candidate.Price == best.Price && candidate.Items < best.Items)))
                            {
                                best = candidate;
                                found = true;
                            }
                        }
                        else if (!found && (bestReason == null || ReasonRank(why) > ReasonRank(bestReason)))
                            bestReason = why;
                    }
                    if (!found) { _laneBlockReason[lane] = bestReason ?? "无可用目标"; continue; }
                    int totalCost = AutoRestockCost(best.Price);
                    if (stashed - held < totalCost) { _laneBlockReason[lane] = "金币不足"; continue; }
                    if (TryCreateOrder(best, tier, out string fail))
                    {
                        held += totalCost;
                        _reserved[lane]++;
                        _tierCursors[tier - 1] = (offset + 1) % length;
                    }
                    else _laneBlockReason[lane] = fail;
                }
            }
            UpdateSummaries(_reserved);
        }

        // Deeper gates describe a target closer to being purchasable.
        private static int ReasonRank(string reason) => reason switch
        {
            "店铺失效" => 1,
            "店铺故障" => 2,
            "店铺建造中" => 3,
            "非金币交易" => 4,
            "价格异常" => 5,
            "支付被阻止" => 6,
            "玩家支付占用" => 7,
            "网络未就绪" => 8,
            "无持冠玩家" => 9,
            "统计未就绪" => 10,
            "对象池未就绪" => 11,
            "店铺已满" => 12,
            FireTowerRestockCapacity.ReasonRetired => 13,
            FireTowerRestockCapacity.ReasonNotReady => 14,
            FireTowerRestockCapacity.ReasonFull => 15,
            "原生付款暂不可用" => 16,
            "隐士塔未就绪" => 3,
            "隐士塔已就绪" => 1,
            _ => 0
        };

        private static bool ShopHasOrder(IntPtr targetPtr)
        {
            foreach (Order o in _orders)
                if (o.TargetPtr == targetPtr) return true;
            return false;
        }

        // Only validated native prices (1..100) reach an order. Never modify target.Price:
        // the surcharge belongs to automatic procurement, with one native purchase.
        private static int AutoRestockCost(int nativePrice) => nativePrice * AutoRestockCostMultiplier;

        private static bool TryCreateOrder(ShopSnapshot s, int tier,
            out string failReason)
        {
            failReason = "税收官暂不可用";
            if (!BankAssistantCoordinator.TryReserveForRestock(out int index, out GameObject actor, allowSecondBusyBorrow: tier == 1))
                return false;
            if (actor == null) return false;
            try
            {
                Transform targetT = s.Target.transform;
                Transform actorT = actor.transform;
                if (actorT == null || targetT == null) throw new InvalidOperationException("missing transform");
                // Teleport nearby, then run to the same-side counter. Actor owns ground Y/Z.
                float targetX = targetT.position.x;
                float side = actorT.position.x < targetX ? -1f : 1f;
                float entry = EntryDistance, arrival = StandoffDistance, departure = DepartureDistance;
                if (s.Role == RoleCitizenHall)
                {
                    if (!CitizenHallRestock.TryWallBounds(Managers.Inst?.kingdom, out float left, out float right))
                        throw new InvalidOperationException("citizen hall outside intact walls");
                    // Keep the approach, counter and departure positions inside the intact walls.
                    side = targetX - left < right - targetX ? 1f : -1f;
                    float room = Math.Max(0f, (side > 0f ? right - targetX : targetX - left) - 0.1f);
                    entry = Math.Min(entry, room);
                    arrival = Math.Min(arrival, room);
                    departure = Math.Min(departure, room);
                }
                Vector3 pos = actorT.position;
                pos.x = targetX + side * entry;
                if (!BankAssistantCoordinator.PlaceRestockAssistant(index, actor, pos,
                        targetT.position.x))
                {
                    BankAssistantCoordinator.ReleaseRestockAssistant(index, actor, true);
                    failReason = "税收官到店失败";
                    return false;
                }
                var order = new Order
                {
#if IL2CPP || MONO || AUTO_RESTOCK_VISUAL_TESTS
                    VisualId = ++_nextVisualId,
#endif
                    Role = s.Role,
                    Side = s.Side,
                    TargetGO = s.GO,
                    TargetPtr = s.Ptr,
                    TargetInstanceId = s.InstanceId,
                    Target = s.Target,
                    Shop = s.Shop,
                    NativePrice = s.Price,
                    AssistantIndex = index,
                    Assistant = actor,
                    Phase = Phase.Approach,
                    NextActionTime = Time.time,
                    ArrivalX = targetX + side * arrival,
                    DepartureX = targetX + side * departure,
                    MovementElapsed = 0f,
                    TargetX = targetX
                };
                _orders.Add(order);
                TraceMotion(order, 1, "approach");
                _needsPlan = true;
                return true;
            }
            catch
            {
                try { BankAssistantCoordinator.ReleaseRestockAssistant(index, actor, true); }
                catch { }
                failReason = "税收官暂不可用";
                return false;
            }
        }

        private static void TraceMotion(Order order, int flag, string phase)
        {
            if ((_motionLogged[order.Role] & flag) != 0) return;
            _motionLogged[order.Role] |= flag;
            try
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[RestockMotion] role="
                    + RoleNames[order.Role] + " phase=" + phase + " x="
                    + order.Assistant.transform.position.x.ToString("F2") + " shopX="
                    + order.TargetX.ToString("F2") + " gameTime=" + Time.time.ToString("F2"));
            }
            catch { } // Presentation evidence cannot change the purchase or lease outcome.
        }

        private static void CancelSurplusOrders()
        {
            for (int i = _orders.Count - 1; i >= 0; i--)
            {
                Order o = _orders[i];
                if (o.Phase == Phase.Departing) continue; // Paid orders only hold visual/lease slots.
                if (!RoleEnabled(o.Role) || !RoleReady(o.Role) || !_laneBuilt[o.Lane] || _laneSafeRedirected[o.Lane])
                {
                    CancelOrder(i, _laneSafeRedirected[o.Lane] ? "safe-side" : "off");
                    continue;
                }
                int others = 0;
                for (int j = 0; j < _orders.Count; j++)
                    if (j != i && _orders[j].Lane == o.Lane
                        && _orders[j].Phase != Phase.Departing) others++;
                // 目标降低/手动购买/转职已满足：扣除本单自身预留后判定。
                if (o.Role == RoleCitizenHall) others = PeasantReservations(o);
                if (EffectiveTarget(o.Role, o.Side) <= SnapshotCoverage(o.Lane) + others)
                    CancelOrder(i, "surplus");
            }
        }

        // -------------------------------------------------------------- summary
        private static void UpdateSummaries(int[] reserved)
        {
            bool recombine = false;
            for (int lane = 0; lane < LaneCount; lane++)
            {
                int role = LaneRole(lane), side = LaneSide(lane);
                int target = RoleEnabled(role) ? RoleTarget(role, side) : 0;
                string text, status;
                if (target == 0) { text = status = "已关闭"; }
                else if (role == RoleMusketeer && !ModConfig.MusketeerEnabled.Value) { text = status = "请先开启火铳铺"; }
                else if (!RoleReady(role)) { text = status = role == RoleMusketeer ? "火枪人数或身份尚未确认" : TowerRole(role) ? "当前世界未就绪" : "计数初始化中"; }
                else if (role == RoleCitizenHall)
                {
                    if (CitizenHallRestock.TotalCount == 0) text = status = "未建";
                    else if (CitizenHallRestock.SafeCount == 0) text = status = "墙外跳过";
                    else if (CitizenHallRestock.UnshelteredSafeCount == 0) text = status = "夜间避难中";
                    else
                    {
                        int peasants = SnapshotCoverage(lane), cap = EffectiveTarget(role, side);
                        status = reserved[lane] > 0 ? "采购中" : peasants >= cap ? "已达上限"
                            : CitizenHallRestock.EligibleCount == 0
                                ? (CitizenHallRestock.MaxAvailable >= target ? "出货位在墙外" : "待攒满")
                                : _laneBlockReason[lane] ?? "等待采购";
                        text = "国民厅 " + CitizenHallRestock.TotalCount + " 座(最高 " + CitizenHallRestock.MaxAvailable
                            + "/" + target + " 人) · 闲民 " + peasants + "/" + cap + " · " + status;
                    }
                }
                else if (!_laneBuilt[lane])
                {
                    text = status = TowerRole(role) ? "未建造" : _retiredSite[lane]
                        ? (side == SideLeft ? "左侧无前线火塔（仅剩旧内塔）" : "右侧无前线火塔（仅剩旧内塔）")
                        : (side == SideAny ? "未建" : side == SideLeft ? "左侧未建" : "右侧未建");
                }
                else
                {
                    string head;
                    if (TowerRole(role))
                        head = "在岗 " + _roster[lane] + " · 待拾 " + _stock[lane] + " · 空位 " + _towerOpen[lane] + " · 采购 " + reserved[lane];
                    else if (role == RolePeasant)
                        head = "现有 " + _roster[lane] + " · 面包 " + _stock[lane] + " · 招募中 " + _incoming[lane] + " · 采购 " + reserved[lane];
                    else if (role == RolePapyrusScroll || role == RoleForgeSword)
                        head = "货架 " + _stock[lane] + " · 采购 " + reserved[lane];
                    else if (ShopRole(role) || role == RoleMusketeer)
                        head = "现有 " + _roster[lane] + " · 待领 " + _stock[lane] + " · 采购 " + reserved[lane];
                    else
                        head = "弹药 " + _ammo[lane] + " · 采购 " + reserved[lane];
                    if (reserved[lane] > 0) status = "采购中";
                    else if (_laneSafeRedirected[lane]) status = "该侧已安全";
                    else if (TowerRole(role))
                        status = SnapshotCoverage(lane) >= _towerTotal[lane]
                            ? "已满 " + _towerTotal[lane] + " 座" : _laneBlockReason[lane] ?? "等待采购";
                    else if (SnapshotCoverage(lane) >= target)
                        status = role == RolePeasant && _roster[lane] < target
                            ? (_incoming[lane] > 0 ? "等待入籍" : "面包已备足") : "已达标";
                    else status = _laneBlockReason[lane] ?? "等待采购";
                    text = head + " · " + status;
                }
                if (_summaryKey[lane] != text)
                {
                    _summaryKey[lane] = text;
                    _summary[lane] = text;
                    recombine |= side != SideAny;
                }
                if (_statusKey[lane] != status)
                {
                    _statusKey[lane] = status;
                    if (_summaryLogs < SummaryLogBudget)
                    {
                        _summaryLogs++;
                        KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                            "[AutoRestock] role=" + RoleNames[role]
                            + (side == SideLeft ? " 左翼" : side == SideRight ? " 右翼" : "") + " " + text);
                    }
                }
            }
            if (!recombine) return;
            for (int role = 0; role < RoleCount; role++)
            {
                if (!SidedRole(role)) continue;
                string left = _summary[role], right = _summary[LaneIndex(role, SideRight)];
                _sidedSummary[role] = RoleEnabled(role) && RoleReady(role)
                    ? "左翼 " + left + " / 右翼 " + right
                    : left == right ? left : "左翼 " + left + " / 右翼 " + right;
            }
        }
    }
}

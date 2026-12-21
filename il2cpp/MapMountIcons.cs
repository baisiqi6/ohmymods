using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KingdomEnhancedMod
{
    /// <summary>
    /// 原生地图资源图标（issue-98 地图部分；r2 修订）。
    ///
    /// 依据 CONTRACT.md / native-map-abi.json / map-layout.json / r1 REVIEW.md：
    /// - 复用原生 UIMapIcon prefab（clone 后由原生 UIMapIcon.UpdateIcon 决定已获得/未获得态、
    ///   BiomeData 替换与显隐），不改原生全局模板；
    /// - **作用域（issue-156）**：Mod 资源接管只对 ExtensionIslandMap 已登记的 exact 扩展 UILand
    ///   （physical11）生效。原版十岛没有任何新增获取点——其资源剪影的生成、位置、状态与显隐完全由
    ///   UIDynamicMapIcon/UIMapIcon/UILand 原生路径负责，Mod 不建自有 holder、不压制原生槽、不读
    ///   resource catalog、不 Repaint、不按 mesh/slot 重排（旧 native planner 已删除）；
    /// - 条目唯一来源 = 当次 UILand.UpdateLand 传入的 reignInfo.landData[land]；不带 currentReign
    ///   回退（数据不可用即失效并清掉该 land 旧自有显示，不混用存在性/状态源）；
    /// - 动态槽接管（仅登记扩展）：对扩展 land 的 Steed/Hermit/Statue 三类 UIDynamicMapIcon，
    ///   原生 _spawnedIcon 在 ON 期间统一压制（记录原 activeSelf，teardown 精确还原），
    ///   全部条目由自有 UIMapIcon clone 按当次数组显示；扩展的静态剧情/建筑/船/狗/矿等图标一律不动。
    ///   统一归还处（DropView/prune/Invalidate/Suspend/WithdrawIcons）只对**已捕获扩展**
    ///   view（CapturedExtension）执行还原；legacy/native 账目仅销毁自有 holder 并清账，
    ///   绝不按旧 activeSelf 快照改写原生当次值；
    /// - 总览布局（r7，用户 2026-10-02 否定 5×2 网格后重做）：**保留原生 10 簇地理关系**——
    ///   冻结原始快照后只施加统一倍率 scale + 整体平移（MapOverviewLayout 纯函数），底部固定预留
    ///   扩展带；不做每岛压缩/网格化/地理排序，也不为挤图标移动或缩岛；
    /// - 排版（issue-156 后仅扩展岛）：图标只落在扩展岛自己的 banner/shore 内——detail 用绑定的
    ///   shore/outline 与顶面 PlacementMask 终检，overview 用 banner 专属 free-scatter + mask；
    ///   扩展自有的船标/礁石/状态等真实 native 图形继续避障；放不下整体不显示（日志记精确缺口与原因），
    ///   scale 下限 = PreferScale，绝不部分贴图、绝不岛外兜底；
    /// - 实机视口（r10）：布局装入"实际可见 paper 矩形"（Screen/safeArea/rootCanvas/camera.pixelRect 与真实
    ///   RectMask2D 交集，投影回 paper 本地），而不是只在 paper 内 fit；缓存含视口签名且只在 world 稳定帧
    ///   重算（连续两次一致才换布局），GrowTo 不再承担收缩（mask clamp 走可逆 ResizeExact）；
    ///   每视口签名一次有界只读诊断；
    /// - 布局链（r2）：Content Area/Lands Container 命名节点与 paper 一起显式扩到
    ///   min(MapArea-8, cap)，只受真正带 RectMask2D 的祖先约束（单次显式夹取，不做多轮回退），
    ///   快照可逆；未解锁岛簇沿用 UIMainMapLand.IsUnlocked（云层语义保留）；
    /// - clone 的 Image/Text raycastTarget=false，不拦截原生选岛 Button。
    /// </summary>
    internal sealed class MapMountIconView
    {
        /// <summary>详情分页当前页（仅 detail-paged view 使用；数据刷新按内容 fingerprint 决定是否重建）。</summary>
        internal int PageIndex;

        internal UILand Land;
        internal bool Overview;
        internal int LandIndex = -1;
        /// <summary>issue-156 资源责任标记：只有经登记桥捕获的扩展 view 才持有"原生动态槽压制"责任；
        /// 统一归还处（DropView/prune/Invalidate/Suspend/WithdrawIcons）据此决定是否 RestoreSuppressed。
        /// 绝不反过来作为新接管授权（入口只认登记桥）。</summary>
        internal bool CapturedExtension;
        internal GameObject Holder;
        internal int Fingerprint = int.MinValue;
        /// <summary>上次判定"放不下"的请求指纹：同内容不重复压制/重建，保持原生动态槽可见。</summary>
        internal int FailedFingerprint = int.MinValue;
        internal bool HiddenByNativeGate;
        /// <summary>布局键的一部分：几何版本（viewport 提交递增）；与 fingerprint 一起决定 fast-path。</summary>
        internal int LayoutVersion = -1;
        /// <summary>当前页 icons（翻页时与 Holder 一起整组交换；旧组在新组就绪后才销毁）。</summary>
        internal List<UIMapIcon> Icons = new List<UIMapIcon>(12);
        internal List<int> IconCustomTypes = new List<int>(12);
        internal readonly List<SuppressedIcon> Suppressed = new List<SuppressedIcon>(4);
    }

    internal sealed class SuppressedIcon
    {
        internal GameObject Target;
        internal bool OriginalActive;
    }

    internal static class MapMountIcons
    {
        private const int TypeStatue = 0;   // UIMapIcon/MapIconType（native 枚举）
        private const int TypeSteed = 1;
        private const int TypeHermit = 2;
        internal const int NorseBerserkerHermitIconTypeId = 1004;

        private static readonly List<int> Land11HermitScratch = new(4);
        internal static Action<List<int>> CollectLand11HermitTypeIds { get; set; }
        internal static Func<bool> CanShowLand13BerserkerHermitIcon { get; set; }
#if KTC_GAME_248 || KTC_GAME_250
        internal static Func<bool> CanShowEgyptBerserkerHermitIcon { get; set; } = NorseBerserkerHermitRuntime.CanShowEgyptMapIcon;
#endif
        internal static Func<UIMapIcon> ResolveLand13BerserkerHermitIcon { get; set; }
        internal static Action<UIMapIcon, CampaignSaveData.ReignInfo, int> RepaintLand13BerserkerHermitIcon { get; set; }

        private const int DynSteed = 0;     // UIDynamicMapIcon/DynamicIcon（native 主机实测）
        private const int DynHermit = 1;
        private const int DynStatue = 4;

        private const int OverviewButtonBandPx = 18;   // paper 顶部原生按钮带（实测 [Map] 按钮占位）
        /// <summary>总览图标可读下限档：0.36（不再自动降到 0.2 超小档）。</summary>

        /// <summary>Map Area 322×216 减 8 的确定值（真实层级实测；r2 不再用 318×212 名义 cap）。</summary>
        private const float PaperMaxW = 314f;
        private const float PaperMaxH = 208f;
        private const float MapAreaPad = 8f;

        private static readonly List<MapMountIconView> Views = new List<MapMountIconView>(24);
        // 复用缓冲：刷新路径不产生每帧分配（UpdateLands 节奏未静态证明）。
        private static readonly int[] SteedBuffer = new int[64];
        private static readonly int[] HermitBuffer = new int[16];
        private static readonly int[] StatueBuffer = new int[16];
        private static readonly List<MapIconRequest> RequestScratch = new List<MapIconRequest>(16);
        private static readonly List<UIMapIcon> SourceScratch = new List<UIMapIcon>(16);

        private static readonly List<OverviewEntry> Overview = new List<OverviewEntry>(10);
        private static readonly List<OverviewLandmark> OverviewLandmarks = new List<OverviewLandmark>(2);
        private static readonly List<OverviewSeaDecor> OverviewSeaDecors = new List<OverviewSeaDecor>(4);
        private static readonly List<RectSnapshot> Expanded = new List<RectSnapshot>(4);
        private static bool _overviewApplied;
        private static int _overviewLandCount = -1;
        private static UILand _overviewExtensionLand;
        // r11 实机视口：已提交的视口签名 / 提交用 paper / 几何版本 / 缓存 mask / tick 有界周期 / 诊断去重。
        private static long _overviewAppliedSignature = long.MinValue;
        private static RectTransform _overviewPaper;
        private static int _overviewGeometryVersion;
        private static readonly List<RectTransform> _overviewMasks = new List<RectTransform>(12);
        private static ViewportCycle _viewportCycle;
        private static long _overviewDiagnosedViewport = long.MinValue;
        private static int _worldMasksFitCount;                    // 本帧 world mask fit 数量（诊断）
        private static MapIconBox _worldDomain;                    // 最近一次提交的 world 域（诊断/holder 尺寸）
        private static MapIconBox _worldUpperArea;
        private static MapIconBox _worldBandArea;
        private static bool _worldSuspended;                       // world override 挂起（single1/未知）：数据回调不重建
        private static RectTransform _worldPhysicalPaper;          // exact 物理纸缓存引用（stamp/fit 共用）
        private static RectTransform _observedPhysicalPaper;
        private static float _observedFullPhysicalWidth;
        private static readonly List<RectTransform> _bannerExcludedRects = new List<RectTransform>(4);
        // 新岸线（KEM_MapExtensionIsland）绑定状态：canonical owner token（登记代际）+ 岸内 mask 缓存 + detail memo。
        // owner = ExtensionIslandMap 的登记 Owner 实例（跨 wrapper alias 同一 token；换 campaign/同 menu 换
        // mainMap → 重建登记 → 新 token），绝不把 raw menu wrapper 当 owner。
        // shore 生命期与 icons 开关解耦（icons OFF 但 current/visited 扩展仍展示岸线），
        // 只在真正 owner 失效/Clear/OnDisable 时按 exact menu 门收尾（旧 sender 不得撤新 owner）。
        private static readonly object[] _shoreTokens = new object[ExtensionIslandMapPlan.SlotCount];   // 每 tuple 独立 shore 租约 token
        private static readonly MapTimelineMenuGreece[] _shoreMenus = new MapTimelineMenuGreece[ExtensionIslandMapPlan.SlotCount];
        private static int _overviewExtensionCount;                 // 最近一次提交识别的扩展实例数（漂移检测）
        private static readonly MapShoreMask[] PlacementMasks = new MapShoreMask[ExtensionIslandMapPlan.SlotCount];
        private static readonly object[] PlacementMaskSources = new object[ExtensionIslandMapPlan.SlotCount];
        private static readonly MapTimelineMenuGreece[] _detailMenus = new MapTimelineMenuGreece[ExtensionIslandMapPlan.SlotCount];   // 每 tuple detail 绑定时捕获的 exact menu
        private static readonly UILand[] _detailShapeLands = new UILand[ExtensionIslandMapPlan.SlotCount];        // 每 tuple 已应用 detail 形状的 exact 实例
        private static readonly object[] _detailShapeTokens = new object[ExtensionIslandMapPlan.SlotCount];       // 每 tuple 独立 detail 租约 token（贴图存续按 slot，与 pager 焦点分离）
        private static readonly Image[] _detailShapeOutlineImages = new Image[ExtensionIslandMapPlan.SlotCount];  // 每 tuple outline 原生 Image（四图事务）
        // P2：失败归还的 exact cleanup 责任（有界队列）——setter 临时失败等留下 live 租约时，保留 owner token/menu，
        // 由该 owner 的后续 exact 回调（或菜单已死时）重试收尾；完成即出队。绝不 ReleaseAll/Reset 绕过范围。
        private static int SlotIndexOfLand(int physicalLand)
            => MountIslandSplitPolicy.GetLandSlot(ExtensionIslandRuntime.CurrentBiomeIndex, physicalLand);

        private static int ArtworkLand(int physicalLand)
            => MountIslandSplitPolicy.SharedArtworkLand(ExtensionIslandRuntime.CurrentBiomeIndex, physicalLand);

        private static int NativeUiCount()
        {
            int biomeIndex = ExtensionIslandRuntime.CurrentBiomeIndex;
            return MountIslandSplitPolicy.IsSupportedExtensionBiome(biomeIndex)
                ? ExtensionIslandMapPlan.GetNativeUiCount(biomeIndex) : MapOverviewLayout.NativeUiClusterCount;
        }

        private sealed class DeferredRelease
        {
            internal object Token;
            internal MapTimelineMenuGreece Menu;
        }
        private static readonly List<DeferredRelease> _deferredReleases = new List<DeferredRelease>(2);
        private const int MaxDeferredReleases = 8;
        // 队列满导致 captured 身份被保留（fail-closed）：仅在 DeferRelease 拒绝时置位，身份清理时复位。
        // 与「健康租约」区分：健康的在租状态不影响注册换代重绑（S3），只有真正的未收尾责任才拒绝新接管。
        private static bool _shoreReleaseRetained;
        private static readonly List<RectSnapshot> _detailSnapshots = new List<RectSnapshot>(2);   // detail 独立快照（与 world Expanded 分离）
        // world pending 显示门（消闪）：**自有 CanvasGroup**（AddComponent 创建、绝不用/改 native 既有组）在
        // 同帧渲染前把 exact 当前 _mainMap 子树 alpha 归 0，直到几何提交 + 真实 focused-reign 刷新成功后
        // **同帧** reveal。保留 _mainMap 原 activeSelf（不 SetActive：整 branch OnDisable/OnEnable 不触发），
        // world/detail 组彼此独立（只动 mainMap 子树，不遮纸/导航按钮/详情）。
        // 自有有界超时/失败还原（fail-open，绝不永久 blank）；失败 memo 按 owner/map/menu/campaign+viewport
        // 绑定（不是全局 stamp）：同 tuple 不 hide/retry 热循环，新 owner/同尺寸新 B 仍正常准备。
        private static UIMainMap _worldGateMap;
        private static GameObject _worldGateGo;                 // 组宿主（= exact mainMap GameObject，身份核验）
        private static CanvasGroup _worldGateGroup;             // 自有组（只可能由本模块 AddComponent 创建）
        private static MapTimelineMenuGreece _worldGateMenu;    // hide 时 exact owner（迟到 sender 不撤新门）
        private static object _worldGateOwnerToken;              // hide 时 canonical owner token（换代检测）
        private static IntPtr _worldGateCampaign;                // hide 时 campaign 身份（换代检测）
        private static bool _worldGateHidden;
        private static int _worldGateStartFrame = -1;
        private static long _worldGateStamp = long.MinValue;
        private static WorldGateMemo _worldGateFailed;          // 失败 memo（同 tuple 才跳过 hide/retry）
        private const int WorldGateMaxFrames = 120;   // 自有有界超时（scroll 永不稳定也必须 fail-open）
        private static bool _nativeRefreshActive;                  // 同步重入门
        private static int _nativeRefreshAttemptedVersion = -1;    // 每几何版本至多一次刷新尝试

        // r14/WORLD-OVERVIEW-ONLY：world0 只显示群岛。绑定 exact Greek/menu/map/holder + **稳定 owner 身份**
        // （campaign ptr / scene handle / currentLand int，不用每读取变化的装箱 reign 代理）+ 自有 CanvasGroup；
        // 稳定态 O(1)（只读 state/身份/绑定），只在目标态变化时写自有组 alpha/blocksRaycasts。
        private static MapTimelineMenuGreece _presentationMenu;
        private static UIMainMap _presentationMap;
        private static RectTransform _presentationHolder;
        private static CanvasGroup _presentationGroup;
        private static bool _presentationHidden;                   // 自有组当前是否 alpha0（memo，避免重复写）
        private static IntPtr _presentationCampaign;               // 绑定时 capture 的 campaign 指针身份
        private static int _presentationScene = -1;                // 绑定时 capture 的 scene.handle（valid+loaded）
        private static int _presentationLand = int.MinValue;       // 绑定时 capture 的 campaign.CurrentLand
        private static int _presentationReign = int.MinValue;      // 绑定时 capture 的 campaign.reign（稳定 int）
        // 校验 memo：同一身份 tuple 的结构校验只做一次；拒绝（外部组/未知树/写失败）保持到真实结构换代。
        private static MapTimelineMenuGreece _attemptMenu;
        private static UIMainMap _attemptMap;                      // map 身份：null→ready 可再次尝试
        private static RectTransform _attemptHolder;
        private static IntPtr _attemptCampaign;
        private static int _attemptScene = -1;
        private static int _attemptLand = int.MinValue;
        private static int _attemptReign = int.MinValue;
        private static int _attemptGeneration = -1;                // 详情重建代次（exact Clear 递增）
        private static int _presentationGeneration;                // 代次计数器（只在 exact Clear 递增）
        private static bool _presentationRejected;                 // 该 tuple 已判拒：不接管/不热重建

        private sealed class OverviewEntry
        {
            internal UILand Cluster;
            internal RectTransform Rect;
            internal Vector2 AnchoredPosition;   // 原始（还原用）
            internal Vector3 LocalScale;         // 原始（还原用）
            internal int LandIndex = -1;
            internal bool IsExtension;
            internal MapOverviewClusterInput Input;
            internal MapIconBox TargetArtBox;
            internal MapIconBox BannerArea;       // r15：扩展簇 banner（底部预留带；对应 tuple 的独立 frame）
            internal readonly List<RectTransform> BannerExcluded = new List<RectTransform>(4);   // 该 tuple 自己的接管子 rect（不作为兄弟岛 blocker）
        }

        private enum CompactAdmission { Legacy, Ready, Abort }

        private sealed class CompactRoot
        {
            internal RectTransform Rect;
            internal OverviewEntry Land;
            internal Vector3 Scale;
            internal Vector2 Position;
            internal MountIslandFrame Graphics;
        }

        private sealed class CompactGeometry
        {
            internal readonly List<CompactRoot> Roots = new List<CompactRoot>(14);
            internal MountIslandFrame Native;
            internal MountIslandFrame Upper;
            internal MountIslandFrame Band;
            internal readonly MountIslandFrame[] Frames = new MountIslandFrame[ExtensionIslandMapPlan.SlotCount];
            internal float Scale;
            internal readonly MountIslandFrame[] States = new MountIslandFrame[ExtensionIslandMapPlan.SlotCount];
            internal readonly bool[] HasState = new bool[ExtensionIslandMapPlan.SlotCount];
        }

        /// <summary>
        /// 私有 owned 详情分页器（不借 native left/right/confirm 岛导航，不改它们 callback）。
        /// 按钮/文字是原生 Button/Text 的克隆（保游戏字体/style），onClick 全部替换为自有事件；
        /// 点击捕获 ownerToken/land/reign int/请求快照 fingerprint/page，任一失效即 no-op 并清 pager。
        /// </summary>
        private sealed class DetailPager
        {
            internal GameObject Root;
            internal Button Prev;
            internal Button Next;
            internal Text Label;
            internal int PageIndex;
            internal int Pages;
            internal int PerPage;
            internal int RequestCount;
            internal int Fingerprint;
            internal int BaseFingerprint;
            internal int RequestSignature;
            internal int FocusIndex;      // capture 的 actual menu.focusedReign（浏览 reign；0=current，>0=历史）
            internal int ExpectedFocusedLandUi;   // 将来交互契约：本 tuple 的 UI 岛值（10/11/12），
                                                   // 点击时 actual menu.focusedLand 必须等于它（world 预建期 actual 是 9，不冒称 observed）
            internal int ExpectedOpenWorldState;  // 将来交互契约：ShowingSingleIsland；点击时 actual menu._openWorldMapState 必须等于它
            internal MapTimelineMenuGreece Menu;
            internal UIMainMap Map;           // capture 的 exact map（派发桥要求与登记 map 同一实例）
            internal UILand Land;
            internal MapMountIconView View;   // 绑定的 exact detail view（overview 销毁不得清本 pager）
            internal int PhysicalLand;
            internal object OwnerToken;   // 该 tuple 的 detail token（capture；不用 boxed ReignInfo proxy）
            internal int ReignIndex;      // capture 的 campaign.reign（int）
        }

        // issue-272：每 tuple 一个 pager（各岛互不抢占；pager 焦点与 per-slot 贴图租约分离）。
        private static readonly DetailPager[] _detailPagers = new DetailPager[ExtensionIslandMapPlan.SlotCount];

        private sealed class RectSnapshot
        {
            internal RectTransform Rect;
            internal Vector2 SizeDelta;
            internal Vector2 AnchoredPosition;
            internal Vector3 LocalScale;   // r15：宽岛 banner 子 rect（terrain/outline/Button）还原用
        }

        // ------------------------------------------------------------------ gate

        /// <summary>资源 icons 门（可关闭）：Mod 总门 + CrossWorld 新授予开关 + 当前 Greek。
        /// **不等于**扩展地图必需几何门——current/visited 11 的注册扩展在开关 OFF 时仍须底部布局（见
        /// MapOverviewLifecycle），否则恢复/返航时 UI10 会叠回 Oracle 原位。</summary>
        internal static bool FeatureEnabled()
        {
            try
            {
                if (ModConfig.Enabled == null || !ModConfig.Enabled.Value
                    || ModConfig.CrossWorldMountsEnabled == null || !ModConfig.CrossWorldMountsEnabled.Value) return false;
                int biomeIndex = ExtensionIslandRuntime.CurrentBiomeIndex;
                return MountIslandSplitPolicy.IsSupportedExtensionBiome(biomeIndex)
                    && (biomeIndex != MountIslandSplitPolicy.EgyptBiomeIndex
                        || ExtensionIslandMap.TryGetVisualOwnerToken() != null);
            }
            catch (Exception) { return false; }
        }

        /// <summary>扩展岛可用性（含开关 OFF 但 current/visited 11 的恢复场景）：island-worker 的现成门。</summary>
        private static bool IsExtensionAccessAvailable()
        {
            try
            {
                int biomeIndex = ExtensionIslandRuntime.CurrentBiomeIndex;
                if (!MountIslandSplitPolicy.IsSupportedExtensionBiome(biomeIndex)) return false;
                int nativeCount = ExtensionIslandMapPlan.GetNativeUiCount(biomeIndex);
                for (int s = 0; s < ExtensionIslandMapPlan.SlotCount; s++)
                {
                    if (ExtensionIslandMapPlan.TryGetSlotPhysical(biomeIndex, nativeCount + s, out int physical)
                        && ExtensionIslandRuntime.IsAvailableForCurrentCampaign(physical)) return true;
                }
                return false;
            }
            catch (Exception) { return false; }
        }

        /// <summary>缓存几何是否仍需保留（非本菜单/未知 owner 入口用）：缓存实例仍登记且本 campaign 可用。</summary>
        private static bool CachedExtensionGeometryRequired()
        {
            // 单实例缓存不能证明兄弟 tuple 仍在同一数组；现场有界复算已登记实例数。
            if (_overviewExtensionCount <= 0) return false;
            UIMainMap map = null;
            try
            {
                Menu menuInst = Menu.InstExists ? Menu.Inst : null;
                MapTimelineMenuGreece greek = menuInst != null ? menuInst.ActiveMap as MapTimelineMenuGreece : null;
                map = greek != null ? greek._mainMap : null;
            }
            catch (Exception) { map = null; }
            if (map == null) return false;
            if (FindRegisteredExtensionCount(map) < _overviewExtensionCount) return false;
            return IsExtensionAccessAvailable();
        }

        // ------------------------------------------------------------------ bridge

        /// <summary>
        /// 登记桥（travel-worker `ExtensionIslandMap.TryGetPhysicalLandIndex`，集成时链接真源）：
        /// 仅对**已登记**的扩展 UILand exact 实例返回 true + physical index（11）；原生实例与未登记
        /// extra 一律 false。本功能只用它做两件事：识别第 11 项、把资源索引换成 physical11
        /// （physical 索引不得反过来索引 UI 数组）。桥缺失/异常一律按未登记处理（fail-closed）。
        /// </summary>
        private static bool TryGetRegisteredExtensionIndex(UILand land, out int physical)
        {
            physical = -1;
            if (land == null) return false;
            try
            {
                if (!ExtensionIslandMap.TryGetPhysicalLandIndex(land, out int index)) return false;
                if (index < 0) return false;
                physical = index;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>数组位置解析（capture 用）：登记扩展 → physical11；原生 → 数组位置；未登记 extra → false（不画）。</summary>
        private static bool TryResolveClusterLandIndex(UILand cluster, int uiPosition, out int landIndex)
        {
            landIndex = -1;
            // 只认 exact 登记扩展（bridge）；否则仅接受**当前 native 前 10 位**（0..9）作为 native 成员。
            // 未登记 extra（含 array index 10/11 或任意数字）一律 false —— 不凭 UI 数字/array index 造 authority。
            if (TryGetRegisteredExtensionIndex(cluster, out int physical)) { landIndex = physical; return true; }
            if (uiPosition < 0 || uiPosition >= NativeUiCount()) return false;
            landIndex = uiPosition;
            return true;
        }

        /// <summary>UpdateLand 参数解析：登记扩展 → physical11（extensionScope=true，无论原生前缀是否已改写）；
        /// 原生 → 当次 index（false）；未登记 extra / 越界 → false（不画、不建 view、不接管）。
        /// extensionScope 只来自登记桥的 exact 实例判定，绝不从 incoming 数值推断。</summary>
        private static bool TryResolveIncomingLandIndex(UILand land, int incoming, out int landIndex,
            out bool extensionScope)
        {
            landIndex = -1;
            extensionScope = false;
            if (TryGetRegisteredExtensionIndex(land, out int physical))
            {
                landIndex = physical;
                extensionScope = true;
                return true;
            }
            // native physical 0..10（含 native 10→UI9 的合法成员）原样交还原生；11/13/14 只有 bridge exact 才认；
            // 其余（12/未知 extra/数组位置冒充）一律 false（fail-closed，不建资源/shape/band）。
            int biomeIndex = ExtensionIslandRuntime.CurrentBiomeIndex;
            int lastNative = biomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex
                ? MountIslandSplitPolicy.EgyptNativeUiCount - 1 : MapOverviewLayout.NativeUiClusterCount;
            if (incoming < 0 || incoming > lastNative) return false;
            landIndex = incoming;
            return true;
        }

        /// <summary>当前 map 中已登记的扩展实例（用于布局缓存漂移检测；有界扫描，只在 OnLandUpdated/布局时调用）。</summary>
        private static UILand FindRegisteredExtension(UIMainMap map)
        {
            try
            {
                Il2CppReferenceArray<UILand> lands = map != null ? map._lands : null;
                if (lands == null) return null;
                for (int i = 0; i < lands.Length; i++)
                {
                    if (lands[i] == null) continue;
                    if (TryGetRegisteredExtensionIndex(lands[i], out _)) return lands[i];
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>已登记扩展实例个数（0..2；漂移检测：单实例缓存不能证明兄弟岛仍在同一数组）。</summary>
        private static int FindRegisteredExtensionCount(UIMainMap map)
        {
            try
            {
                Il2CppReferenceArray<UILand> lands = map != null ? map._lands : null;
                if (lands == null) return 0;
                int count = 0;
                for (int i = 0; i < lands.Length; i++)
                {
                    if (lands[i] == null) continue;
                    if (TryGetRegisteredExtensionIndex(lands[i], out _)) count++;
                }
                return count;
            }
            catch (Exception) { return 0; }
        }

        /// <summary>未登记 extra 的陈旧 view（登记被清理后）：撤显示并还原原生槽，之后完全交还原生。</summary>
        private static void DropUnregisteredView(UILand land)
        {
            MapMountIconView view = FindView(land, true);
            if (view == null) return;
            DropView(view, true);
            Views.Remove(view);
            MapIconLog.Once("unregistered-extra", "unregistered extra UILand dropped (native untouched)");
        }

        // ------------------------------------------------------------------ entry

        internal static void OnLandAwake(UILand land)
        {
            if (land == null) return;
            var icons = land._mapIcons;
            if (icons == null || icons.Length == 0) return;

            // Inactive details can Awake after Rebuild has attached our transient icons.
            Transform root = land.transform;
            bool excludeBespoke = ExtensionIslandMap.TryGetPhysicalLandIndex(land, out _);
            int count = 0;
            for (int i = 0; i < icons.Length; i++)
            {
                if (!IsExcludedFromStaticIconCache(icons[i], root, excludeBespoke)) count++;
            }
            if (count == icons.Length) return;

            var filtered = new Il2CppReferenceArray<UIMapIcon>(count);
            int next = 0;
            for (int i = 0; i < icons.Length; i++)
            {
                UIMapIcon icon = icons[i];
                if (!IsExcludedFromStaticIconCache(icon, root, excludeBespoke)) filtered[next++] = icon;
            }
            land._mapIcons = filtered;
        }

        internal static bool IsExcludedFromStaticIconCache(UIMapIcon icon, Transform root, bool excludeBespoke)
        {
            if (icon == null) return true;
            Transform cursor = icon.transform;
            for (int depth = 0; cursor != null && cursor != root && depth < 32; depth++, cursor = cursor.parent)
            {
                string name = cursor.name;
                if (ExtensionIslandMapPlan.IsSelfGeneratedNode(name) || (excludeBespoke && name == "Bespoke"))
                    return true;
            }
            return false;
        }

        /// <summary>UILand.UpdateLand postfix：仅处理确切属于 Greek 菜单两套 land 的实例。</summary>
        internal static void OnLandUpdated(UILand land, int landIndex, CampaignSaveData.ReignInfo reign)
        {
            try
            {
                if (land == null || landIndex < 0) return;
                int incomingUi = landIndex;

                bool iconsEnabled = FeatureEnabled();

                // r15/R3：任何全局 Teardown/WithdrawIcons/几何请求/overview 重建前，先确认 exact 当前 owner。
                // unknown/迟到 sender 不是清理当前 owner 状态的授权（数据回调窗口可能早于下一次 tick）。
                MapTimelineMenu activeMap = null;
                bool activeFault = false;
                try
                {
                    Menu menuInst = Menu.Inst;
                    if (menuInst != null) activeMap = menuInst.ActiveMap;
                }
                catch (Exception) { activeFault = true; }
                bool OwnerIsCurrent(MapTimelineMenuGreece candidate)
                    => !activeFault && candidate != null && activeMap == candidate;

                if (!TryGetOwnedMenu(land, out MapTimelineMenuGreece menu, out bool overview))
                {
                    // 非本菜单/未知 owner：icons OFF 且缓存几何也不再需要时完整还原（与旧 OFF 清理一致）；
                    // 必需几何（current/visited11 注册扩展）在生效时**不**被这里的 Teardown 撤回。
                    if (TryGetRegisteredExtensionIndex(land, out int orphanPhysical))
                    {
                        DiagnoseDetail(menu, land, orphanPhysical, incomingUi, "owner-missing", reign, null,
                            LandReadStatus.Unknown, -1, -1, -1, -1, -1, -1);
                    }
                    if (OwnerIsCurrent(menu) &&
                        MapOverviewLifecycle.ShouldTeardownOnForeignLand(iconsEnabled, CachedExtensionGeometryRequired()))
                    {
                        Teardown(menu);
                    }
                    return;   // 未知/迟到 sender：不动当前 owner
                }

                // 登记桥优先：登记扩展实例 → physical11（extensionScope）；未登记 extra → 完全不属于本功能
                // （不建 view/不压制/不布局）。
                if (!TryResolveIncomingLandIndex(land, landIndex, out int resolvedLandIndex,
                        out bool extensionScope))
                {
                    DestroyOverviewLandmark(FindOverviewLandmark(land));
                    DestroyOverviewSeaDecorsForLand(land);
                    DropUnregisteredView(land);
                    return;
                }
                landIndex = resolvedLandIndex;

                // 生命周期裁决（纯函数决策表）：把"扩展地图必需几何"与"可关闭的 icons"分开。
                UIMainMap ownedMainMap = menu != null ? menu._mainMap : null;
                bool extensionRegistered = FindRegisteredExtensionCount(ownedMainMap) > 0;
                bool extensionAvailable = extensionRegistered && IsExtensionAccessAvailable();
                MapOverviewAction action = MapOverviewLifecycle.DecideForOwnedLand(
                    extensionRegistered, iconsEnabled, extensionAvailable);

                if (action == MapOverviewAction.Teardown)
                {
                    if (!overview && extensionScope)
                    {
                        DiagnoseDetail(menu, land, landIndex, incomingUi, "teardown", reign, FindView(land, false),
                            LandReadStatus.Unknown, -1, -1, -1, -1, -1, -1);
                    }
                    if (OwnerIsCurrent(menu)) Teardown(menu);
                    return;
                }
                if (action == MapOverviewAction.LayoutWithoutIcons)
                {
                    if (!overview && extensionScope)
                    {
                        DiagnoseDetail(menu, land, landIndex, incomingUi, "feature-off", reign, FindView(land, false),
                            LandReadStatus.Unknown, -1, -1, -1, -1, -1, -1);
                    }
                    if (!OwnerIsCurrent(menu)) return;
                    // icons 关闭：撤自有 holder + 归还原生槽（不得借必要 layout 继续画 disabled 资源）；
                    // 但保留扩展地图必需几何（底部带 + 原 10 统一 shift + 真实 paper/mask），供恢复/返航。
                    // 新岸线属于“扩展地图必需几何”：icons OFF 也要绑定/保持（current/visited 11 恢复场景）；
                    // 只有 exact 登记扩展走 shape 绑定（native 0..9 一律不碰）。
                    if (!overview && extensionScope) EnsureDetailShape(land, menu);
                    WithdrawIcons();
                    if (ownedMainMap != null) EnsureOverviewLayout(ownedMainMap, menu);
                    return;
                }

                if (overview)
                {
                    // r15/R3：world 几何只归 exact 当前 owner + world0 状态；
                    // state1/未知时**同帧**收回 captured overview 或直接拒旧 commit（不等 tick）。
                    if (!OwnerIsCurrent(menu)) return;
                    int callerWorldState = -1;
                    bool callerStateFault = false;
                    try { callerWorldState = (int)menu._openWorldMapState; }
                    catch (Exception) { callerStateFault = true; }
                    if (callerStateFault || callerWorldState != MapOverviewPresentationPolicy.ShowingWorld)
                    {
                        SuspendWorldGeometry(menu);
                        return;
                    }
                    // 几何未提交（viewport 周期 pending/失败）：不动原生槽、不建自有 holder；
                    // 提交发生在 MapTimelineMenu.Update tick，之后由提交触发的**一次 native 刷新**接管。
                    RectTransform overviewPaper = ownedMainMap != null
                        ? ownedMainMap.gameObject.GetComponent<RectTransform>() : null;
                    if (!OverviewLayoutCommitted(ownedMainMap, overviewPaper))
                    {
                        EnsureOverviewLayout(ownedMainMap, menu);
                        return;
                    }
                }

                // ---- issue-156 资源边界（原版十岛零接管）--------------------------------------------------
                // 到此为止的共享几何（生命周期裁决 / OFF 布局 / overview owner+state 门 / 未提交几何的
                // EnsureOverviewLayout 请求）对全部 owned land 生效。以下整段是 Mod 资源接管路径：
                // 只允许 exact 登记扩展实例进入——不 FindView/prune、不读 reign、不建请求、不压制原生槽、
                // 不建 clone、不 Repaint。原生 0..9 的资源剪影由游戏原生生成/定位/显隐，Mod 不规划也不补画。
                // extensionScope 只来自登记桥（exact 实例），绝不从传入 landIndex/incoming 推断。
                if (!extensionScope) return;

                if (!overview) DestroyOverviewSeaDecorsForLand(land);
                MapMountIconView view = FindView(land, true);

                // 唯一自有 extension detail：在数据/图标路径之前绑定并摆放新岸线（shape 先于测量；
                // 与 icons 开关解耦，失败不写任何东西、保留 native 详情）。
                if (!overview && !EnsureDetailShape(land, menu))
                {
                    // A failed pair cannot authorize cached icons or a pager on the old shore.
                    // Retry only on the next ordinary data callback; keep other lands untouched.
                    DiagnoseDetail(menu, land, landIndex, incomingUi, "shape-fail", reign, view,
                        LandReadStatus.Unknown, -1, -1, -1, -1, -1, -1);
                    DestroyHolder(view);
                    return;
                }

                // 只用当次 reign：无真实数据或可用详情预览时，清掉该 land 旧自有显示，
                // 但 ON+owned 期间**不归还**原生资源槽的接管责任：若此刻还原，原生 _spawnedIcon 会带着
                // 上一历史 reign 的旧 type 回显（R1 缺陷 3 的第三条路径）。数据不可用 ≠ 原生云层门。
                int steedCount, hermitCount, statueCount, dataCount;
                LandReadStatus readStatus;
                bool resourcesResolved = overview
                    ? TryReadLandWithStatus(reign, landIndex, out steedCount, out hermitCount, out statueCount,
                        out readStatus, out dataCount)
                    : TryResolveDetailResources(land, landIndex, reign, menu == null || ReadFocusedReignIndex(menu) <= 0,
                        out steedCount, out hermitCount, out statueCount, out readStatus, out dataCount);
                if (!resourcesResolved)
                {
                    MapMountIconView stale = EnsureView(view, land, landIndex, overview);
                    SuppressNativeDynamicIcons(land, stale);
                    if (!overview)
                    {
                        DiagnoseDetail(menu, land, landIndex, incomingUi, ReadStatusReason(readStatus), reign, stale,
                            readStatus, -1, -1, -1, -1, -1, dataCount);
                    }
                    DestroyHolder(stale);
                    stale.HiddenByNativeGate = false;
                    if (overview)
                    {
                        SyncOverviewLandmark(land, landIndex);
                        SyncOverviewSeaDecor(land, landIndex);
                    }
                    return;
                }

                if (overview && menu != null && menu._mainMap != null) EnsureOverviewLayout(menu._mainMap, menu);

                if (overview)
                {
                    // 总览视图（用户 2026-10-09 双岛契约）：**不建立自有全资源 requests/clones**。
                    // 清本 owned view 的旧 holder/剪影，并按 suppression lease 归还原生动态槽
                    //（保留 native 必要状态/船/云/可点击），绝不早 return 留下旧剪影。
                    MapMountIconView overviewView = EnsureView(view, land, landIndex, true);
                    overviewView.LandIndex = landIndex;
                    overviewView.Overview = true;
                    DestroyHolder(overviewView);
                    RestoreSuppressed(overviewView);
                    SyncOverviewLandmark(land, landIndex);
                    SyncOverviewSeaDecor(land, landIndex);
                    overviewView.Fingerprint = int.MinValue;
                    overviewView.FailedFingerprint = int.MinValue;
                    overviewView.HiddenByNativeGate = false;
                    return;
                }

                BuildRequests(land, landIndex, steedCount, hermitCount, statueCount,
                    out List<MapIconRequest> requests, out List<UIMapIcon> sources);
                AppendExtensionHermitRequests(land, landIndex, requests, sources);
                int fingerprint = Fingerprint(landIndex, overview, requests);

                // 合法空集/首次开启也必须建 view：只要 ON 且 owned，接管责任就必须存在
                // （否则 native 自带的旧 _spawnedIcon 原样可见；R1 缺陷 3 的第一、二条路径）。
                view = EnsureView(view, land, landIndex, overview);
                view.LandIndex = landIndex;
                view.Overview = overview;

                // 同内容上次已裁决放不下：保持原生动态槽可见（已还原），不重复压制/重建；
                // 岛完全保持原生可用，详情仍可打开并给出完整真实资源列表。
                if (view.Holder == null && view.FailedFingerprint == fingerprint &&
                    view.LayoutVersion == _overviewGeometryVersion)
                {
                    DiagnoseDetail(menu, land, landIndex, incomingUi, "failed-fallback", reign, view,
                        readStatus, steedCount, hermitCount, statueCount, requests.Count, sources.Count, dataCount);
                    RestoreSuppressed(view);
                    return;
                }

                // ON 期间统一接管三类动态槽：压制原生 _spawnedIcon（原 activeSelf 记录在案，可还原）。
                SuppressNativeDynamicIcons(land, view);

                // 原生揭露门：未解锁岛簇保持原生云层语义（不建/即毁自有图标根）。
                if (overview && !IsClusterUnlocked(land))
                {
                    if (view.Holder != null || view.Icons.Count > 0) DestroyHolder(view);
                    view.HiddenByNativeGate = true;
                    view.Fingerprint = fingerprint;
                    return;
                }
                view.HiddenByNativeGate = false;

                if (view.Holder != null && view.Fingerprint == fingerprint && view.Icons.Count == requests.Count &&
                    (!overview || view.LayoutVersion == _overviewGeometryVersion))
                {
                    DiagnoseDetail(menu, land, landIndex, incomingUi, "holder-fastpath", reign, view,
                        readStatus, steedCount, hermitCount, statueCount, requests.Count, sources.Count, dataCount);
                    Repaint(view, landIndex, reign);
                    return;
                }

                if (requests.Count == 0)
                {
                    // 合法空集：只清自有图根/fingerprint；原生槽保持压制（还原只发生在 OFF/退出）。
                    DiagnoseDetail(menu, land, landIndex, incomingUi,
                        readStatus == LandReadStatus.SuccessEmpty ? "empty" : "no-requests", reign, view,
                        readStatus, steedCount, hermitCount, statueCount, requests.Count, sources.Count, dataCount);
                    DestroyHolder(view);
                    view.Fingerprint = fingerprint;
                    return;
                }

                Rebuild(view, land, landIndex, overview, menu, reign, requests, sources, fingerprint,
                    readStatus, steedCount, hermitCount, statueCount, dataCount);
            }
            catch (Exception e)
            {
                MapIconLog.Once("refresh-" + e.GetType().Name, "refresh failed: " + e.Message);
            }
        }

        /// <summary>UIMainMapLand.OnEnable：随原生揭露状态刷新自有图标根的显隐（不重跑 Awake、不改原生对象）。</summary>
        internal static void OnClusterEnabled(UIMainMapLand mainMapLand)
        {
            try
            {
                if (mainMapLand == null) return;
                UILand land = mainMapLand.gameObject.GetComponent<UILand>();
                if (land == null) return;
                OverviewLandmark landmark = FindOverviewLandmark(land);
                OverviewSeaDecor seaDecor = FindOverviewSeaDecor(land, 0) ?? FindOverviewSeaDecor(land, 1);
                bool iconsEnabled = FeatureEnabled();
                // issue-156：只有 exact 登记扩展实例的 cluster 才允许触碰自有 view/holder；
                // native cluster / 未登记 extra 的揭露状态完全由原生 OnEnable 处理，Mod 不写任何东西。
                if (!iconsEnabled)
                {
                    if (landmark != null) DestroyOverviewLandmarks(landmark.Menu);
                    if (seaDecor != null) DestroyOverviewSeaDecors(seaDecor.Menu);
                    return;
                }
                if (!TryGetRegisteredExtensionIndex(land, out int physicalLand))
                {
                    DestroyOverviewLandmark(landmark);
                    DestroyOverviewSeaDecorsForLand(land);
                    return;
                }
                if (landmark != null) SyncOverviewLandmark(land, physicalLand);
                if (seaDecor != null) SyncOverviewSeaDecor(land, physicalLand);
                MapMountIconView view = FindView(land, false);
                if (view == null) return;
                bool visible = IsClusterUnlocked(land);
                view.HiddenByNativeGate = !visible;
                if (view.Holder != null) view.Holder.SetActive(visible);
            }
            catch (Exception) { }
        }

        /// <summary>OnDisable postfix（现成入口，带 __instance）：**只按 exact owner 门控**——未知 sender 与
        /// 迟到旧 menu 一律不动任何 owner 的展示/几何；当前 owner 自己的 disable 才撤自有组 + 几何回收。</summary>
        internal static void OnMenuDisabled(MapTimelineMenuGreece menu)
        {
            DestroyDetailPager();
            try
            {
                if (menu == null) return;                       // 未知 sender：不动任何 owner 的状态
                ReleaseShoreFor(menu);                          // exact owner 收尾：先恢复 borrowedImage 再释放自有资源
                TeardownWorldGateFor(menu);
                if (_presentationMenu == menu)
                {
                    ReleaseOwnGroup();
                    ClearAttemptMemo();
                }
                if (OwnsCurrentGeometry(menu)) Teardown(menu);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// exact owner 的 shore/detail 收尾（OnDisable/ClearLands）：**以本模块自己捕获的 owner 身份为主门**
        /// （native ClearLands 的真实顺序是 `ExtensionIslandMap.OnLandsCleared` 先清 registry/owner，才轮到
        /// `MapMountIcons.OnMenuLandsCleared`，此刻 registry 查询必然已拒绝）——绝不以"当前 registry 仍活着"
        /// 作为恢复旧自己 Image/快照责任的前提；只有自己捕获的 owner 可以清理，迟到旧 A 不撤新 B。
        /// 对象可能已被 Destroy：租约归还内部容忍 dead wrapper（prune 注销，无破坏性写入），责任/缓存照清不
        /// 泄漏到下个 menu。
        /// </summary>
        private static void ReleaseShoreFor(MapTimelineMenuGreece menu)
        {
            try
            {
                if (menu == null) return;
                DrainDeferredReleases(menu);   // 该 sender 自身的遗留责任（迟到 A 只收 A，不动 B）
                bool mine = false;
                bool anyCaptured = false;
                for (int i = 0; i < ExtensionIslandMapPlan.SlotCount; i++)
                {
                    MapTimelineMenuGreece captured = _shoreMenus[i] != null ? _shoreMenus[i] : _detailMenus[i];
                    if (captured == null) continue;
                    anyCaptured = true;
                    if (SameInstance(captured, menu)) { mine = true; break; }
                    // fail-closed 保留身份时：捕获的 exact menu 已死（dead wrapper）→ 允许本次重试收尾
                    //（对象已死时租约到期即“确证 native death”），否则 retained 责任会永远堵住新 owner 的借用。
                    if (captured.gameObject == null) { mine = true; break; }
                }
                if (!mine && !anyCaptured && ExtensionIslandMap.IsVisualOwnerMenu(menu)) mine = true;
                if (!mine) return;
                ReleaseShoreState();
            }
            catch (Exception e)
            {
                MapIconLog.Once("shore-release-" + e.GetType().Name, "shore release failed: " + e.Message);
            }
        }

        /// <summary>
        /// 归还本模块持有的全部 shore/detail 绑定：ReleaseOwner(canonical token)（归还仍持有的 Image →
        /// 恢复 native sprite）→ 恢复 detail 独立快照队列（**几何归还与 sprite 租约成功分开**）→
        /// 仅在该 owner 全部租约完成/确证 native dead 时才清 captured 身份，预制岸线继续供重开复用。
        /// P2：setter 临时失败会留下 live 租约/pending restore —— 此时保留 captured owner/menu（cleanup 身份），
        /// 后续 exact owner 回调（OnDisable/Clear）可再次收尾；显示幂等标记（land/token）清掉，两者分离。
        /// 绝不 ReleaseAll/Reset 绕过范围。
        /// </summary>
        private static void ReleaseShoreState()
        {
            DestroyOverviewLandmarks();
            DestroyOverviewSeaDecors();
            // per-tuple 归还：每个 tuple 的独立 token 只 ReleaseOwner 自己的租约（绝不误灭兄弟岛）。
            bool outstanding = false;
            for (int i = 0; i < ExtensionIslandMapPlan.SlotCount; i++)
            {
                object token = _shoreTokens[i];
                if (token != null) MapExtensionIslandArt.ReleaseOwner(token);
                if (token != null && MapExtensionIslandArt.HasOutstanding(token)) outstanding = true;
                object detailToken = _detailShapeTokens[i];
                if (detailToken != null && !ReferenceEquals(detailToken, token))
                {
                    MapExtensionIslandArt.ReleaseOwner(detailToken);
                    if (MapExtensionIslandArt.HasOutstanding(detailToken)) outstanding = true;
                }
            }
            // 几何归还先行（失败重试不依赖几何状态）
            RestoreDetailSnapshots();
            Array.Clear(PlacementMasks, 0, PlacementMasks.Length);
            Array.Clear(PlacementMaskSources, 0, PlacementMaskSources.Length);
            bool queued = true;
            if (outstanding)
            {
                for (int i = 0; i < ExtensionIslandMapPlan.SlotCount; i++)
                {
                    object token = _shoreTokens[i];
                    if (token != null && MapExtensionIslandArt.HasOutstanding(token))
                    {
                        queued = DeferRelease(token, _shoreMenus[i]) && queued;   // exact cleanup 责任入队（有界）
                    }
                    object detailToken = _detailShapeTokens[i];
                    if (detailToken != null && !ReferenceEquals(detailToken, token) &&
                        MapExtensionIslandArt.HasOutstanding(detailToken))
                    {
                        queued = DeferRelease(detailToken, _detailMenus[i]) && queued;   // detail 用自己捕获的 menu，
                                                                                          // 不以 world menu（或 null）当 dead/wrong identity
                    }
                }
                if (queued)
                {
                    MapIconLog.Once("shore-release-deferred",
                        "shore release deferred: owner still has outstanding lease(s); queued for exact retry");
                }
            }
            if (!queued)
            {
                // fail-closed（supervisor 跟进项）：有界队列接不下这条责任时，**绝不丢 captured owner 身份** ——
                // 否则 outstanding 租约再无 exact cleanup 索引（只能等全局 Reset，等于责任丢弃）。保留身份后：
                // 1) exact owner 回调（OnDisable/ClearLands）可再次收尾；2) ShoreTakeoverBlocked 拒绝新 owner 接管，
                // 直到旧责任成功归还或确证 native death。几何/快照已在上方归还，这里保留的只是 cleanup 身份。
                _shoreReleaseRetained = true;
                MapIconLog.Once("shore-release-retained",
                    "shore release queue full; captured owner retained for exact retry (new takeovers refused)");
                return;
            }
            for (int i = 0; i < ExtensionIslandMapPlan.SlotCount; i++)
            {
                _shoreTokens[i] = null;
                _shoreMenus[i] = null;
                _detailShapeLands[i] = null;
                _detailShapeTokens[i] = null;
                _detailShapeOutlineImages[i] = null;
            }
            _shoreReleaseRetained = false;   // 身份已清 = 责任已收尾/已入队 → 解除 fail-closed 接管门
        }

        /// <summary>
        /// 把失败归还的 exact owner 责任入队（去重；有界）。返回是否已**被接收**（已在队列中视为接收）：
        /// false = 队列已满，调用方必须 fail-closed 保留 captured 身份并拒绝新接管，绝不当成功丢弃责任。
        /// </summary>
        private static bool DeferRelease(object token, MapTimelineMenuGreece menu)
        {
            if (token == null) return true;
            for (int i = 0; i < _deferredReleases.Count; i++)
            {
                if (ReferenceEquals(_deferredReleases[i].Token, token))
                {
                    _deferredReleases[i].Menu = menu;
                    return true;
                }
            }
            if (_deferredReleases.Count >= MaxDeferredReleases)
            {
                MapIconLog.Once("shore-release-queue-full",
                    "shore release queue full; entry refused (caller keeps captured owner, no new takeover)");
                return false;
            }
            _deferredReleases.Add(new DeferredRelease { Token = token, Menu = menu });
            return true;
        }

        /// <summary>
        /// fail-closed 接管门：captured owner 仍有未完成归还责任（队列满被保留）时，**不得**为新的 exact owner
        /// 建立接管/借用 —— 否则旧责任未收尾就继续叠加，且 A 的 cleanup 索引会被 B 的接管吞掉。同 owner 的
        /// 重 bind 不算新接管（幂等重试允许）；旧责任成功归还/确证 native death 后本门自动解除。
        /// </summary>
        private static bool ShoreTakeoverBlocked(object requester)
        {
            if (!_shoreReleaseRetained) return false;   // 正常路径（含健康租约的注册换代）不受影响
            try
            {
                for (int i = 0; i < ExtensionIslandMapPlan.SlotCount; i++)
                {
                    object token = _shoreTokens[i];
                    if (token != null && MapExtensionIslandArt.HasOutstanding(token) && !ReferenceEquals(token, requester))
                    {
                        return true;
                    }
                    object detailToken = _detailShapeTokens[i];
                    if (detailToken != null && !ReferenceEquals(detailToken, token) &&
                        MapExtensionIslandArt.HasOutstanding(detailToken) && !ReferenceEquals(detailToken, requester))
                    {
                        return true;
                    }
                }
                return false;   // 责任已自然了结（prune/native death）→ 门自动解除，等回调清身份
            }
            catch (Exception)
            {
                return true;   // 读故障：拒绝新接管（fail-closed）
            }
        }

        /// <summary>
        /// 尝试收尾排队中的归还责任（每次调用有界：每条目一次 ReleaseOwner，owner 作用域）。
        /// sender 非 null 时只处理属于该 exact menu 的条目（迟到旧 A 只收 A，绝不动新 B）；菜单已死的条目随时收尾。
        /// </summary>
        private static void DrainDeferredReleases(MapTimelineMenuGreece sender)
        {
            for (int i = _deferredReleases.Count - 1; i >= 0; i--)
            {
                DeferredRelease entry = _deferredReleases[i];
                // 已了结（无 outstanding 租约：外部替换/对象销毁 prune/被更新代接管）→ 无条件出队：
                // 陈旧条目不得占住有限容量（否则有效容量被耗尽，真实责任更早被拒）。
                if (!MapExtensionIslandArt.HasOutstanding(entry.Token))
                {
                    _deferredReleases.RemoveAt(i);
                    continue;
                }
                bool menuDead = entry.Menu == null || entry.Menu.gameObject == null;
                bool owned = sender != null && entry.Menu != null && SameInstance(entry.Menu, sender);
                if (!owned && !menuDead) continue;
                MapExtensionIslandArt.ReleaseOwner(entry.Token);
                if (!MapExtensionIslandArt.HasOutstanding(entry.Token)) _deferredReleases.RemoveAt(i);
            }
        }

        /// <summary>exact 实例身份（native pointer；绝不按 managed 引用认人）。</summary>
        private static bool SameInstance(UnityEngine.Object a, UnityEngine.Object b)
        {
            if (a == null || b == null) return false;
            try { return a.Pointer == b.Pointer; } catch (Exception) { return false; }
        }

        /// <summary>该 menu 是否就是当前已提交几何的 exact owner（map 的 RectTransform == 已提交 paper）。</summary>
        private static bool OwnsCurrentGeometry(MapTimelineMenuGreece menu)
        {
            try
            {
                if (_overviewPaper == null) return false;
                UIMainMap map = menu._mainMap;
                if (map == null || map.gameObject == null) return false;
                return map.gameObject.GetComponent<RectTransform>() == _overviewPaper;
            }
            catch (Exception) { return false; }
        }

        /// <summary>r15：world→single/未知 时撤 world override。只回收 **overview 专属** 资源根（销毁 holder +
        /// 归还其 native 动态槽）、还原原 10 transform/扩展 banner 子 rect/mask/物理纸快照与提交标记；
        /// detail views/holder/缓存与 R14 presentation 组一律不动（single1 只中性）。幂等、有界、异常隔离。</summary>
        private static void SuspendWorldGeometry()
            => SuspendWorldGeometry(null);

        /// <summary>owner 非 null 时只回收**属于该 captured menu** 的 overview view（其他 owner/详情 holder 绝不波及）。</summary>
        private static void SuspendWorldGeometry(MapTimelineMenuGreece owner)
        {
            try
            {
                bool any = false;
                for (int i = Views.Count - 1; i >= 0; i--)
                {
                    MapMountIconView view = Views[i];
                    if (view == null || !view.Overview) continue;   // 窄回收：只 overview
                    if (owner != null &&
                        FindAncestor<MapTimelineMenuGreece>(view.Land != null ? view.Land.transform : null) != owner)
                    {
                        continue;   // 非 captured owner 的 overview：不动
                    }
                    any = true;
                    DropView(view, true);
                    Views.RemoveAt(i);
                }
                if (any) MapIconLog.Once("world-suspend-views", "overview views reclaimed on world exit");
                bool hadGeometry = _overviewApplied || Overview.Count > 0 || Expanded.Count > 0;
                RestoreOverview(owner);
                RestoreExpansion();
                ReleaseWorldGate(owner);   // world 挂起（single/未知）：详情与纸必须可见
                if (hadGeometry || !_worldSuspended)
                {
                    _overviewApplied = false;
                    _overviewLandCount = -1;
                    _overviewGeometryVersion++;
                    _overviewAppliedSignature = long.MinValue;
                    _viewportCycle = null;          // state1→0 重新请求 world 稳定测量（不复用分页 offset）
                    _worldDomain = default;
                    _worldUpperArea = default;
                    _worldBandArea = default;
                    _worldSuspended = true;
                }
            }
            catch (Exception e)
            {
                MapIconLog.Once("world-suspend-" + e.GetType().Name, "world geometry suspend failed: " + e.Message);
            }
        }

        /// <summary>我们的地图 scope 结束（tick 自己判定的 OFF/结束路径）：展示组先撤，再做几何回收。</summary>
        internal static void Teardown(MapTimelineMenuGreece owner)
        {
            DestroyDetailPager();
            try { WithdrawPresentation(); }
            catch (Exception) { }
            TeardownGeometry(owner);
        }

        /// <summary>几何/图标回收（既有语义；不触碰展示组——旧 owner 迟到 disable 也要安全调用）。</summary>
        private static void TeardownGeometry(MapTimelineMenuGreece owner)
        {
            try
            {
                WithdrawIcons();
                RestoreExpansion();
                RestoreOverview();
                ReleaseWorldGate(owner);   // 几何全撤：不再需要门（下个周期按新状态重新评估）
                _worldSuspended = true;  // r15：数据回调不得借旧 commit 重建全纸面 holder
                _worldPhysicalPaper = null;
                _observedPhysicalPaper = null;
                _observedFullPhysicalWidth = 0f;
                _overviewApplied = false;
                _overviewLandCount = -1;
                _viewportCycle = null;   // 重开/换 owner 后从零请求新的有界周期
            }
            catch (Exception e)
            {
                MapIconLog.Once("teardown-" + e.GetType().Name, "teardown failed: " + e.Message);
            }
        }

        /// <summary>只撤自有资源 icons（holder 销毁 + 原生动态槽还原 + 自有 source/assets 归还），
        /// **不动**扩展地图必需几何（不动 cluster 变换与 paper/mask 扩张）。</summary>
        internal static void WithdrawIcons()
        {
            DestroyDetailPager();   // 整代撤销：显式销 pager（不依赖 holder 销毁）
            try
            {
                DestroyOverviewLandmarks();
                DestroyOverviewSeaDecors();
                for (int i = 0; i < Views.Count; i++)
                {
                    MapMountIconView view = Views[i];
                    if (view != null) DropView(view, true);
                }
                Views.Clear();
                MapIconSources.Reset();
                // r6：Views 已销毁之后再归还有自 source/assets（只销毁自有对象，原生模板不动）。
                MapCustomIconAssets.Reset();
            }
            catch (Exception e)
            {
                MapIconLog.Once("withdraw-" + e.GetType().Name, "icon withdraw failed: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ presentation (r14)

        /// <summary>world0 只显示群岛：OnMenuTick 顶部调用（**先于** world/animating/scrolled/frame 等一切早退）。
        /// 只按当前权威 owner（Menu.Inst.ActiveMap）驱动：迟到/外部 sender 既不 bind 也不撤当前 owner 的组；
        /// 已捕获 owner 失效（换 map/holder/campaign/scene/land 或读 fault）才撤自有 effect（fail-closed）。
        /// 稳定态 O(1)、无层级扫描；只在目标态变化时写自有组。</summary>
        internal static void SyncOverviewPresentation(MapTimelineMenuGreece greek)
        {
            try
            {
                MapTimelineMenu active = null;
                bool activeFault = false;
                try
                {
                    Menu menuInst = Menu.Inst;
                    if (menuInst != null) active = menuInst.ActiveMap;
                }
                catch (Exception) { activeFault = true; }

                // 已绑定 owner 是否仍是当前有效 owner；否则只撤**自己**的 effect（绝不动别人 owner）。
                if (_presentationMenu != null && !CapturedOwnerStillCurrent(active, activeFault))
                {
                    ReleaseOwnGroup();
                    ClearAttemptMemo();
                }

                // 输入 sender 不是当前 owner（迟到旧 menu/外部 tick/未知）：不 bind、不撤当前组。
                if (activeFault || greek == null || active != greek) return;

                int worldState = -1;
                bool readFault = false;
                try { worldState = (int)greek._openWorldMapState; }
                catch (Exception) { readFault = true; }

                bool scopeActive = false;
                if (!readFault)
                {
                    try
                    {
                        // 与 tick 几何门一致：icons ON；或 OFF 但缓存登记扩展仍可用（current/visited11 必要几何）。
                        scopeActive = FeatureEnabled();
                        if (!scopeActive && _overviewExtensionLand != null) scopeActive = IsExtensionAccessAvailable();
                    }
                    catch (Exception) { readFault = true; }
                }

                bool bound = _presentationGroup != null;
                if (!bound && !readFault && scopeActive &&
                    MapOverviewPresentationPolicy.TryDesiredVisible(worldState, out _) &&
                    PresentationAttemptNeeded(greek))
                {
                    bound = TryBindPresentation(greek);
                }

                MapPresentationAction action = MapOverviewPresentationPolicy.Decide(readFault, scopeActive, bound,
                    _presentationRejected, bound, worldState, _presentationHidden,
                    out MapPresentationReason reason);
                if (action == MapPresentationAction.Hide)
                {
                    if (!ApplyPresentationHidden()) RejectPresentationTuple();
                }
                else if (action == MapPresentationAction.Show)
                {
                    if (!ApplyPresentationNeutral()) RejectPresentationTuple();
                }
                else if (action == MapPresentationAction.Withdraw)
                {
                    // 结构拒绝（外部组/未知树/被 memo 拒绝）保持 memo；状态/scope/读 fault 类撤销允许重绑。
                    bool keepMemo = reason == MapPresentationReason.ExternalGroup ||
                        reason == MapPresentationReason.BindingInvalid;
                    ReleaseOwnGroup();
                    if (!keepMemo) ClearAttemptMemo();
                }

                if (reason == MapPresentationReason.ExternalGroup)
                {
                    MapIconLog.Once("presentation-external-group",
                        "lands holder already has a foreign CanvasGroup; own overview hiding stays off");
                }
                else if (reason == MapPresentationReason.BindingInvalid)
                {
                    MapIconLog.Once("presentation-binding-invalid", "overview presentation skipped: binding invalid");
                }
                else if (reason == MapPresentationReason.UnknownState)
                {
                    MapIconLog.Once("presentation-unknown-state",
                        "overview presentation restored: unknown world state=" + worldState);
                }
                else if (reason == MapPresentationReason.ReadFault)
                {
                    MapIconLog.Once("presentation-read-fault", "overview presentation restored: state/scope read fault");
                }
            }
            catch (Exception e)
            {
                MapIconLog.Once("presentation-sync-" + e.GetType().Name, "overview presentation sync failed: " + e.Message);
                try
                {
                    ReleaseOwnGroup();       // 意外异常也绝不留下永久 alpha0；拒绝 tuple 防下一帧热重建
                    RejectPresentationTuple();
                }
                catch (Exception) { }
            }
        }

        /// <summary>ClearLands postfix（现成第三方 hook 调用）：exact owner 的展示组即刻中性化并销毁，
        /// 避免同一 holder 重建详情时旧组继续压制；其它 owner 的清理不影响本绑定。
        /// shore 租约同样按 exact owner 收尾（对象可能已被 Destroy：归还容忍 dead wrapper）。</summary>
        internal static void OnMenuLandsCleared(MapTimelineMenuGreece menu)
        {
            try
            {
                if (menu == null) return;
                ReleaseShoreFor(menu);
                TeardownWorldGateFor(menu);
                // exact owner：捕获的或已尝试的（拒绝后 _presentationMenu 已清）任一匹配都失效 memo；
                // 别的 owner 的 Clear 不动当前 owner 的组/memo。
                if (menu != _presentationMenu && menu != _attemptMenu) return;
                ReleaseOwnGroup();
                _presentationGeneration++;               // 详情重建代次：允许同 holder 重建后重试一次
                ClearAttemptMemo();
            }
            catch (Exception e)
            {
                MapIconLog.Once("presentation-cleared-" + e.GetType().Name, "overview presentation clear failed: " + e.Message);
            }
        }

        /// <summary>已捕获 owner 是否仍是当前有效 owner（O(1) 身份/存活；任何 fault → 视为失效 → 撤自有 effect）。</summary>
        private static bool CapturedOwnerStillCurrent(MapTimelineMenu active, bool activeFault)
        {
            try
            {
                if (activeFault || active == null || active != _presentationMenu) return false;
                if (_presentationMap == null || _presentationHolder == null) return false;
                if (_presentationMenu._mainMap != _presentationMap) return false;
                if (_presentationMenu._landsHolder != _presentationHolder) return false;
                if (CurrentCampaignPointer() != _presentationCampaign) return false;
                if (!TryReadSceneIdentity(_presentationHolder, out int holderScene) ||
                    holderScene != _presentationScene) return false;
                if (!TryReadSceneIdentity(_presentationMenu.transform, out int menuScene) ||
                    menuScene != _presentationScene) return false;
                if (!TryReadSceneIdentity(_presentationMap.transform, out int mapScene) ||
                    mapScene != _presentationScene) return false;
                if (CurrentLandOf() != _presentationLand) return false;
                if (CurrentReignOf() != _presentationReign) return false;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>同一身份 tuple（menu/holder/campaign/scene/land）只允许一次结构校验/扫描；tuple 不变则沿用
        /// 上次结论（含拒绝）。不读 List.Count、不扫描层级。</summary>
        private static bool PresentationAttemptNeeded(MapTimelineMenuGreece greek)
        {
            try
            {
                UIMainMap map = greek._mainMap;
                RectTransform holder = greek._landsHolder;
                IntPtr campaign = CurrentCampaignPointer();
                int scene = TryReadSceneIdentity(holder, out int holderScene) ? holderScene : -1;
                int land = CurrentLandOf();
                int reign = CurrentReignOf();
                if (_attemptMenu == greek && _attemptMap == map && _attemptHolder == holder &&
                    _attemptCampaign == campaign && _attemptScene == scene && _attemptLand == land &&
                    _attemptReign == reign && _attemptGeneration == _presentationGeneration)
                {
                    return false;   // 同身份 tuple：沿用结论（含拒绝），不重扫
                }
                _attemptMenu = greek;
                _attemptMap = map;
                _attemptHolder = holder;
                _attemptCampaign = campaign;
                _attemptScene = scene;
                _attemptLand = land;
                _attemptReign = reign;
                _attemptGeneration = _presentationGeneration;
                _presentationRejected = false;
                return true;
            }
            catch (Exception) { return false; }
        }

        private static void ClearAttemptMemo()
        {
            _attemptMenu = null;
            _attemptMap = null;
            _attemptHolder = null;
            _attemptCampaign = IntPtr.Zero;
            _attemptScene = -1;
            _attemptLand = int.MinValue;
            _attemptReign = int.MinValue;
            _attemptGeneration = -1;
            _presentationRejected = false;
        }

        /// <summary>写失败/结构拒绝：保持拒绝 tuple（同身份不再热重建），直到 Clear/换代/换 owner。</summary>
        private static void RejectPresentationTuple()
        {
            ReleaseOwnGroup();
            _presentationRejected = true;
        }

        private static IntPtr CurrentCampaignPointer()
        {
            try
            {
                CampaignSaveData campaign = CampaignSaveData.current;
                return campaign != null ? campaign.Pointer : IntPtr.Zero;
            }
            catch (Exception) { return IntPtr.Zero; }
        }

        private static int CurrentLandOf()
        {
            try
            {
                CampaignSaveData campaign = CampaignSaveData.current;
                return campaign != null ? campaign.CurrentLand : int.MinValue;
            }
            catch (Exception) { return int.MinValue; }
        }

        /// <summary>campaign.reign：稳定 int 身份（不使用每次读取重新装箱的 currentReign 代理）。</summary>
        private static int CurrentReignOf()
        {
            try
            {
                CampaignSaveData campaign = CampaignSaveData.current;
                return campaign != null ? campaign.reign : int.MinValue;
            }
            catch (Exception) { return int.MinValue; }
        }

        /// <summary>scene 身份：必须 valid+loaded 才返回 true；无效/未加载场景不得以 handle/哨兵等值通过。</summary>
        private static bool TryReadSceneIdentity(Transform transform, out int handle)
        {
            handle = -1;
            try
            {
                if (transform == null || transform.gameObject == null) return false;
                Scene scene = transform.gameObject.scene;
                if (!scene.IsValid() || !scene.isLoaded) return false;
                handle = scene.handle;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>祖先判定三态：Under/Outside/Unknown（读 fault 不算 Outside）。深度上限内有界。</summary>
        private enum Ancestry
        {
            Unknown = 0,
            Under = 1,
            Outside = 2,
        }

        private static Ancestry CheckAncestry(Transform node, Transform ancestor, int maxDepth)
        {
            try
            {
                if (node == null || ancestor == null) return Ancestry.Unknown;
                Transform cursor = node;
                for (int depth = 0; depth <= maxDepth; depth++)
                {
                    if (cursor == null) return Ancestry.Outside;   // 自然走完：可证明 Outside
                    if (cursor == ancestor) return Ancestry.Under;
                    cursor = cursor.parent;
                }
                return Ancestry.Unknown;   // 深度截止仍非 null：不可证明 Outside（fail-closed）
            }
            catch (Exception) { return Ancestry.Unknown; }
        }

        /// <summary>一次性绑定：exact ActiveMap 已由 caller 保证；再核 scroller/结构/身份/外部组/后代组；全部通过
        /// 才创建自有 CanvasGroup（中性起步）。任何 unknown/fault 一律拒绝并记 tuple（不接管）。</summary>
        private static bool TryBindPresentation(MapTimelineMenuGreece greek)
        {
            RectTransform holder = null;
            try
            {
                holder = greek._landsHolder;
                if (holder == null || holder.gameObject == null)
                {
                    MapIconLog.Once("presentation-no-holder", "overview presentation skipped: no lands holder");
                    return false;
                }

                UIMainMap map = greek._mainMap;
                if (map == null || map.gameObject == null)
                {
                    MapIconLog.Once("presentation-no-map", "overview presentation skipped: no owned main map");
                    return false;
                }

                // 身份 capture：campaign ptr + 稳定 reign/land int + 同 scene（valid+loaded）；
                // 任一读不到/无效/不同一 → 拒绝，绝不拿哨兵等值通过。
                CampaignSaveData campaign = CampaignSaveData.current;
                if (campaign == null)
                {
                    MapIconLog.Once("presentation-no-campaign", "overview presentation skipped: no current campaign");
                    return false;
                }
                IntPtr campaignPtr = campaign.Pointer;
                int land = campaign.CurrentLand;
                int reign = campaign.reign;
                if (!TryReadSceneIdentity(greek.transform, out int menuScene) ||
                    !TryReadSceneIdentity(map.transform, out int mapScene) ||
                    !TryReadSceneIdentity(holder, out int holderScene))
                {
                    MapIconLog.Once("presentation-scene-identity",
                        "overview presentation skipped: scene identity invalid/unloaded");
                    return false;
                }
                if (menuScene != mapScene || menuScene != holderScene)
                {
                    MapIconLog.Once("presentation-scene-mismatch",
                        "overview presentation skipped: menu/map/holder not in the same scene");
                    return false;
                }
                int scene = holderScene;

                if (!ValidateDetailBranch(greek, map, holder, out string structureReason))
                {
                    MapIconLog.Once("presentation-structure-" + structureReason,
                        "overview presentation skipped: " + structureReason);
                    return false;
                }

                CanvasGroup existing = null;
                try { existing = holder.gameObject.GetComponent<CanvasGroup>(); }
                catch (Exception e)
                {
                    // 读不到不得当 null 继续 Add：拒绝本 tuple。
                    MapIconLog.Once("presentation-holder-get-" + e.GetType().Name,
                        "overview presentation skipped: holder CanvasGroup read failed: " + e.Message);
                    return false;
                }
                if (existing != null)
                {
                    MapIconLog.Once("presentation-external-group-bound",
                        "overview presentation skipped: holder already has a foreign CanvasGroup");
                    return false;
                }

                if (HasIgnoringDescendantGroup(holder, out string descendantReason))
                {
                    MapIconLog.Once("presentation-descendant-" + descendantReason,
                        "overview presentation skipped: descendant canvas group " + descendantReason);
                    return false;
                }

                CanvasGroup group = null;
                try
                {
                    group = holder.gameObject.AddComponent<CanvasGroup>();
                    if (group == null) return false;
                    group.ignoreParentGroups = false;
                    group.interactable = true;
                    group.alpha = MapOverviewPresentationPolicy.NeutralAlpha;
                    group.blocksRaycasts = MapOverviewPresentationPolicy.NeutralBlocksRaycasts;
                }
                catch (Exception e)
                {
                    MapIconLog.Once("presentation-create-" + e.GetType().Name,
                        "overview presentation group create failed: " + e.Message);
                    if (group != null) { try { UnityEngine.Object.Destroy(group); } catch (Exception) { } }
                    return false;
                }

                _presentationMenu = greek;
                _presentationMap = map;
                _presentationHolder = holder;
                _presentationGroup = group;
                _presentationHidden = false;
                _presentationCampaign = campaignPtr;
                _presentationScene = scene;
                _presentationLand = land;
                _presentationReign = reign;
                MapIconLog.Once("presentation-bound", "overview presentation group bound to exact lands holder");
                return true;
            }
            catch (Exception e)
            {
                MapIconLog.Once("presentation-bind-" + e.GetType().Name,
                    "overview presentation bind failed: " + e.Message);
                return false;
            }
        }

        /// <summary>结构校验（一次性有界）：holder 必须在 menu.landScroller 下；map 也在 scroller 下；menu.lands
        /// 的非空详情都在 holder 下；_mainMap 与总览簇都在 holder 外（含超界拒绝与读 fault 拒绝）。</summary>
        private static bool ValidateDetailBranch(MapTimelineMenuGreece greek, UIMainMap map, RectTransform holder,
            out string reason)
        {
            reason = null;
            Transform holderTransform = holder;

            RectTransform scroller;
            try { scroller = greek.landScroller; }
            catch (Exception) { reason = "scroller-read-fault"; return false; }
            if (scroller == null) { reason = "no-scroller"; return false; }
            if (CheckAncestry(holderTransform, scroller, 12) != Ancestry.Under)
            {
                reason = "holder-not-under-scroller";
                return false;
            }
            if (map.gameObject != null && CheckAncestry(map.gameObject.transform, scroller, 12) != Ancestry.Under)
            {
                reason = "map-not-under-scroller";
                return false;
            }

            Il2CppSystem.Collections.Generic.List<UILand> lands;
            int count;
            try
            {
                lands = greek.lands;
                if (lands == null) { reason = "lands-null"; return false; }
                count = lands.Count;
            }
            catch (Exception) { reason = "lands-read-fault"; return false; }
            if (count > 64) { reason = "lands-too-many"; return false; }
            for (int i = 0; i < count; i++)
            {
                UILand land;
                try { land = lands[i]; }
                catch (Exception) { reason = "land-read-fault-" + i; return false; }
                if (land == null) continue;
                Ancestry ancestry = CheckAncestry(land.transform, holderTransform, 12);
                if (ancestry != Ancestry.Under) { reason = "detail-" + ancestry + "-" + i; return false; }
            }

            if (map.gameObject != null)
            {
                Ancestry mapAncestry = CheckAncestry(map.gameObject.transform, holderTransform, 12);
                if (mapAncestry != Ancestry.Outside) { reason = "map-" + mapAncestry + "-under-holder"; return false; }
            }
            Il2CppReferenceArray<UILand> mapLands;
            try { mapLands = map._lands; }
            catch (Exception) { reason = "map-lands-read-fault"; return false; }
            if (mapLands == null) { reason = "map-lands-null"; return false; }
            int mapCount;
            try { mapCount = mapLands.Length; }
            catch (Exception) { reason = "map-lands-length-fault"; return false; }
            if (mapCount > 24) { reason = "map-lands-too-many"; return false; }
            for (int i = 0; i < mapCount; i++)
            {
                UILand cluster;
                try { cluster = mapLands[i]; }
                catch (Exception) { reason = "map-land-read-fault-" + i; return false; }
                if (cluster == null) continue;
                Ancestry ancestry = CheckAncestry(cluster.transform, holderTransform, 12);
                if (ancestry != Ancestry.Outside) { reason = "overview-" + ancestry + "-" + i; return false; }
            }
            return true;
        }

        /// <summary>后代 CanvasGroup（**含 inactive**）：>256 或读异常 ⇒ 整笔拒绝（不能只核前 256 就当全过）；
        /// 存在 ignoreParentGroups=true ⇒ 拒绝（父 alpha 遮不住整支）。</summary>
        private static bool HasIgnoringDescendantGroup(RectTransform holder, out string reason)
        {
            reason = null;
            CanvasGroup[] groups;
            try { groups = holder.gameObject.GetComponentsInChildren<CanvasGroup>(true); }
            catch (Exception e)
            {
                reason = "scan-" + e.GetType().Name;
                return true;
            }
            if (groups == null) { reason = "scan-null"; return true; }
            if (groups.Length > 256) { reason = "scan-overcap-" + groups.Length; return true; }
            for (int i = 0; i < groups.Length; i++)
            {
                CanvasGroup group = groups[i];
                if (group == null) continue;
                if (group.ignoreParentGroups) { reason = "ignore-parent-groups"; return true; }
            }
            return false;
        }

        /// <summary>隐藏：任何 setter 异常 ⇒ false（caller 转入 reject/释放，绝不留在半隐藏态）。</summary>
        private static bool ApplyPresentationHidden()
        {
            CanvasGroup group = _presentationGroup;
            if (group == null || _presentationHidden) return true;
            try
            {
                group.alpha = MapOverviewPresentationPolicy.HiddenAlpha;
                group.blocksRaycasts = MapOverviewPresentationPolicy.HiddenBlocksRaycasts;
                _presentationHidden = true;
                return true;
            }
            catch (Exception e)
            {
                MapIconLog.Once("presentation-hide-" + e.GetType().Name, "overview presentation hide failed: " + e.Message);
                return false;
            }
        }

        /// <summary>中性（state1/清理前）：逐项独立尝试（一项异常不跳过其余），任一项失败 ⇒ false。
        /// alpha1 乘数不改变原 native outline 内部动画；interactable 保持 true 不改 Selectable 资格。</summary>
        private static bool ApplyPresentationNeutral()
        {
            CanvasGroup group = _presentationGroup;
            if (group == null) return true;
            bool ok = true;
            try { if (group.alpha != MapOverviewPresentationPolicy.NeutralAlpha) group.alpha = MapOverviewPresentationPolicy.NeutralAlpha; }
            catch (Exception e) { ok = false; MapIconLog.Once("presentation-show-a-" + e.GetType().Name, "neutral alpha failed: " + e.Message); }
            try { if (!group.blocksRaycasts) group.blocksRaycasts = MapOverviewPresentationPolicy.NeutralBlocksRaycasts; }
            catch (Exception e) { ok = false; MapIconLog.Once("presentation-show-b-" + e.GetType().Name, "neutral raycast failed: " + e.Message); }
            try { if (!group.interactable) group.interactable = true; }
            catch (Exception e) { ok = false; MapIconLog.Once("presentation-show-c-" + e.GetType().Name, "neutral interactable failed: " + e.Message); }
            try { if (group.ignoreParentGroups) group.ignoreParentGroups = false; }
            catch (Exception e) { ok = false; MapIconLog.Once("presentation-show-d-" + e.GetType().Name, "neutral ignore-parent failed: " + e.Message); }
            if (ok) _presentationHidden = false;
            return ok;
        }

        /// <summary>释放自有组：清绑定引用 + 逐项独立尝试中性化 + **一定** Destroy（一步异常不跳过销毁）。
        /// 只动捕获的那个组件，绝不重新 resolve holder 代清。校验 memo 由 caller 决定是否清。</summary>
        private static void ReleaseOwnGroup()
        {
            CanvasGroup group = _presentationGroup;
            _presentationMenu = null;
            _presentationMap = null;
            _presentationHolder = null;
            _presentationGroup = null;
            _presentationHidden = false;
            _presentationCampaign = IntPtr.Zero;
            _presentationScene = -1;
            _presentationLand = int.MinValue;
            _presentationReign = int.MinValue;
            if (group == null) return;
            try { group.alpha = MapOverviewPresentationPolicy.NeutralAlpha; } catch (Exception) { }
            try
            {
                if (!group.blocksRaycasts) group.blocksRaycasts = MapOverviewPresentationPolicy.NeutralBlocksRaycasts;
            }
            catch (Exception) { }
            try { if (!group.interactable) group.interactable = true; } catch (Exception) { }
            try { UnityEngine.Object.Destroy(group); }
            catch (Exception e)
            {
                MapIconLog.Once("presentation-destroy-" + e.GetType().Name,
                    "overview presentation destroy failed: " + e.Message);
            }
        }

        /// <summary>我们的地图 scope 结束（tick OFF 分支 / 同 owner 失效路径）：释放展示组 + 几何回收。</summary>
        private static void WithdrawPresentation()
        {
            ReleaseOwnGroup();
            ClearAttemptMemo();
        }

        // ------------------------------------------------------------------ ownership

        // ------------------------------------------------------------------ ownership

        /// <summary>land 是否属于 Greek 菜单的两套 land（menu.lands / menu._mainMap._lands）。</summary>
        private static bool TryGetOwnedMenu(UILand land, out MapTimelineMenuGreece menu, out bool overview)
        {
            menu = FindAncestor<MapTimelineMenuGreece>(land.transform);
            overview = false;
            if (menu == null) return false;
            try
            {
                Il2CppSystem.Collections.Generic.List<UILand> lands = menu.lands;
                if (lands != null)
                {
                    for (int i = 0; i < lands.Count; i++)
                    {
                        if (lands[i] == land) return true;
                    }
                }

                UIMainMap map = menu._mainMap;
                if (map == null) return false;
                Il2CppReferenceArray<UILand> mapLands = map._lands;
                if (mapLands == null) return false;
                for (int i = 0; i < mapLands.Length; i++)
                {
                    if (mapLands[i] == land)
                    {
                        overview = true;
                        return true;
                    }
                }
            }
            catch (Exception) { }
            return false;
        }

        // ------------------------------------------------------------------ data

        internal enum LandReadStatus
        {
            Unknown,
            Success,
            SuccessEmpty,
            NullReign,
            NullLandData,
            LandOutOfRange,
            NullEntry,
            ReadFault,
        }

        private static bool TryResolveDetailResources(UILand land, int landIndex, CampaignSaveData.ReignInfo reign,
            bool focusIsCurrentReign, out int steedCount, out int hermitCount, out int statueCount,
            out LandReadStatus readStatus, out int dataCount)
        {
            bool readOk = TryReadLandWithStatus(reign, landIndex, out steedCount, out hermitCount, out statueCount,
                out readStatus, out dataCount);
            if (!focusIsCurrentReign || steedCount > 0
                || (!readOk && readStatus != LandReadStatus.LandOutOfRange && readStatus != LandReadStatus.NullEntry))
                return readOk;

            if (!ExtensionIslandRuntime.TryCollectUnvisitedSteedPreview(reign, landIndex, SteedBuffer,
                    out int previewCount)) return readOk;

            steedCount = previewCount;
            if (!readOk) hermitCount = statueCount = 0;
            return true;
        }

        /// <summary>保留原签名和实际存档读取语义，供测试探针调用。</summary>
        private static bool TryReadLand(CampaignSaveData.ReignInfo reign, int land,
            out int steedCount, out int hermitCount, out int statueCount)
            => TryReadLandWithStatus(reign, land, out steedCount, out hermitCount, out statueCount,
                out _, out _);

        /// <summary>只读当次 reign；读取顺序/成功语义与原 TryReadLand 相同，每个返回处填 status/dataCount。
        /// 绝不回退 currentReign；失败时 counts 不当作事实（调用方应看 status）。</summary>
        private static bool TryReadLandWithStatus(CampaignSaveData.ReignInfo reign, int land,
            out int steedCount, out int hermitCount, out int statueCount,
            out LandReadStatus status, out int dataCount)
        {
            steedCount = hermitCount = statueCount = 0;
            status = LandReadStatus.Unknown;
            dataCount = -1;
            try
            {
#if !MONO
                if (reign == null) { status = LandReadStatus.NullReign; return false; }
#endif
                Il2CppSystem.Collections.Generic.List<CampaignSaveData.LandMapData> landData = reign.landData;
                if (landData == null) { status = LandReadStatus.NullLandData; return false; }
                dataCount = landData.Count;
                if (land < 0 || land >= dataCount) { status = LandReadStatus.LandOutOfRange; return false; }
                CampaignSaveData.LandMapData entry = landData[land];
#if !MONO
                if (entry == null) { status = LandReadStatus.NullEntry; return false; }
#endif
                steedCount = CopyInto(entry.steedSpawns, SteedBuffer);
                hermitCount = CopyInto(entry.hermit, HermitBuffer);
                statueCount = CopyInto(entry.statue, StatueBuffer);
                status = steedCount == 0 && hermitCount == 0 && statueCount == 0
                    ? LandReadStatus.SuccessEmpty : LandReadStatus.Success;
                return true;
            }
            catch (Exception)
            {
                status = LandReadStatus.ReadFault;
                return false;
            }
        }

        private static int CopyInto(Il2CppStructArray<SteedType> source, int[] buffer)
        {
            if (source == null) return 0;
            int count = Math.Min(source.Length, buffer.Length);
            for (int i = 0; i < count; i++) buffer[i] = (int)source[i];
            return count;
        }

        private static int CopyInto(Il2CppStructArray<Hermit.HermitType> source, int[] buffer)
        {
            if (source == null) return 0;
            int count = Math.Min(source.Length, buffer.Length);
            for (int i = 0; i < count; i++) buffer[i] = (int)source[i];
            return count;
        }

        private static int CopyInto(Il2CppStructArray<Statue.Deity> source, int[] buffer)
        {
            if (source == null) return 0;
            int count = Math.Min(source.Length, buffer.Length);
            for (int i = 0; i < count; i++) buffer[i] = (int)source[i];
            return count;
        }

        /// <summary>动态槽接管：压制三类资源 UIDynamicMapIcon 的原生 _spawnedIcon（可还原）。</summary>
        private static void SuppressNativeDynamicIcons(UILand land, MapMountIconView view)
        {
            Il2CppReferenceArray<UIDynamicMapIcon> hosts = null;
            try { hosts = land._dynamicMapIcons; } catch (Exception) { }
            if (hosts == null) return;
            for (int i = 0; i < hosts.Length; i++)
            {
                UIDynamicMapIcon host = hosts[i];
                if (host == null) continue;
                try
                {
                    int dyn = (int)host._type;
                    if (dyn != DynSteed && dyn != DynHermit && dyn != DynStatue) continue;
                    UIMapIcon spawned = host._spawnedIcon;
                    if (spawned == null) continue;
                    GameObject target = spawned.gameObject;
                    if (target == null) continue;

                    bool known = false;
                    for (int s = 0; s < view.Suppressed.Count; s++)
                    {
                        if (view.Suppressed[s].Target == target) { known = true; break; }
                    }
                    if (!known)
                    {
                        view.Suppressed.Add(new SuppressedIcon { Target = target, OriginalActive = target.activeSelf });
                    }
                    if (target.activeSelf) target.SetActive(false);
                }
                catch (Exception) { }
            }
        }

        private static void RestoreSuppressed(MapMountIconView view)
        {
            for (int i = 0; i < view.Suppressed.Count; i++)
            {
                SuppressedIcon item = view.Suppressed[i];
                if (item.Target == null) continue;
                try
                {
                    if (item.Target.activeSelf != item.OriginalActive) item.Target.SetActive(item.OriginalActive);
                }
                catch (Exception) { }
            }
            view.Suppressed.Clear();
        }

        /// <summary>全部条目（接管模式下三类动态槽不再抵扣）；缺资产按精确 (iconType,type) 记一次日志。</summary>
        private static void BuildRequests(UILand land, int physicalLand, int steedCount, int hermitCount, int statueCount,
            out List<MapIconRequest> requests, out List<UIMapIcon> sources)
        {
            requests = RequestScratch;
            sources = SourceScratch;
            requests.Clear();
            sources.Clear();

            bool egyptExtension = false;
#if KTC_GAME_248 || KTC_GAME_250
            egyptExtension = ExtensionIslandRuntime.CurrentBiomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex
                && MountIslandSplitPolicy.IsExtensionLand(MountIslandSplitPolicy.EgyptBiomeIndex, physicalLand);
#endif
            AddRequests(land, MapIconKind.Steed, TypeSteed, SteedBuffer, steedCount, requests, sources, egyptExtension);
            AddRequests(land, MapIconKind.Hermit, TypeHermit, HermitBuffer, hermitCount, requests, sources);
            AddRequests(land, MapIconKind.Statue, TypeStatue, StatueBuffer, statueCount, requests, sources);
        }

        private static void AppendExtensionHermitRequests(UILand land, int landIndex,
            List<MapIconRequest> requests, List<UIMapIcon> sources)
        {
            if (landIndex == ExtensionIslandMapPlan.PrimaryPhysical && CollectLand11HermitTypeIds != null)
            {
                Land11HermitScratch.Clear();
                CollectLand11HermitTypeIds(Land11HermitScratch);
                foreach (int typeId in Land11HermitScratch)
                {
                    if (HasHermitRequest(requests, typeId)) continue;
                    AddExtensionHermitRequest(typeId, MapIconSources.Resolve(land, TypeHermit, typeId), requests, sources);
                }
            }
            else if (landIndex == ExtensionIslandMapPlan.SecondaryPhysical
                && CanShowLand13BerserkerHermitIcon != null && CanShowLand13BerserkerHermitIcon()
                && ResolveLand13BerserkerHermitIcon != null && !HasHermitRequest(requests, NorseBerserkerHermitIconTypeId))
            {
                AddExtensionHermitRequest(NorseBerserkerHermitIconTypeId, ResolveLand13BerserkerHermitIcon(), requests, sources);
            }
#if KTC_GAME_248 || KTC_GAME_250
            else if (landIndex == MountIslandSplitPolicy.EgyptPrimaryLand
                && CanShowEgyptBerserkerHermitIcon != null && CanShowEgyptBerserkerHermitIcon()
                && ResolveLand13BerserkerHermitIcon != null && !HasHermitRequest(requests, NorseBerserkerHermitIconTypeId))
            {
                AddExtensionHermitRequest(NorseBerserkerHermitIconTypeId, ResolveLand13BerserkerHermitIcon(), requests, sources);
            }
            else if (landIndex == ExtensionIslandMapPlan.TertiaryPhysical
                && PatchRoles_EgyptDemolisherHermit.CanShowGreeceMapIcon()
                && !HasHermitRequest(requests, EgyptDemolisherHermitPolicy.HermitTypeId))
            {
                AddExtensionHermitRequest(EgyptDemolisherHermitPolicy.HermitTypeId,
                    ResolveDemolisherMapIcon(land), requests, sources);
            }
#endif
        }

#if KTC_GAME_248 || KTC_GAME_250
        private static UIMapIcon _demolisherMapIcon;

        private static UIMapIcon ResolveDemolisherMapIcon(UILand land)
        {
            if (IsDemolisherMapIcon(_demolisherMapIcon)) return _demolisherMapIcon;

            var found = MapIconSources.Resolve(land, TypeHermit, EgyptDemolisherHermitPolicy.HermitTypeId);
            if (!IsDemolisherMapIcon(found))
            {
                found = FindDemolisherMapIcon(Resources.Load<CampaignData>("data/campaigndata_egyptian"));
            }
            if (!IsDemolisherMapIcon(found))
            {
                foreach (var campaign in Resources.LoadAll<CampaignData>("data"))
                {
                    found = FindDemolisherMapIcon(campaign);
                    if (IsDemolisherMapIcon(found)) break;
                }
            }
            return IsDemolisherMapIcon(found) ? (_demolisherMapIcon = BuildDemolisherMapIconTemplate(found)) : null;
        }

        private static UIMapIcon BuildDemolisherMapIconTemplate(UIMapIcon source)
        {
            // Map_Icon_Hermit_Demolisher prefab ships with sizeDelta 2x22 and relies on Egypt-only UpdateIcon sizing.
            var clone = UnityEngine.Object.Instantiate(source);
            if (clone == null) return null;
            clone.gameObject.name = "KEM_DemolisherMapIconTemplate";
            clone.gameObject.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(clone.gameObject);
            var sprite = clone.sprites[0] != null ? clone.sprites[0] : clone.sprites[1];
            var rect = clone.gameObject.GetComponent<RectTransform>();
            if (rect != null && sprite != null && sprite.rect.width > 0.5f && sprite.rect.height > 0.5f)
            {
                rect.sizeDelta = new Vector2(sprite.rect.width, sprite.rect.height);
            }
            return clone;
        }

        private static UIMapIcon FindDemolisherMapIcon(CampaignData campaign)
        {
            if (campaign == null || campaign.mapLandPrefabs == null) return null;
            foreach (var prefab in campaign.mapLandPrefabs)
            {
                if (prefab == null) continue;
                foreach (var icon in prefab.GetComponentsInChildren<UIMapIcon>(true))
                    if (IsDemolisherMapIcon(icon)) return icon;
                foreach (var host in prefab.GetComponentsInChildren<UIDynamicMapIcon>(true))
                {
                    if (host == null || host._mapIcons == null) continue;
                    foreach (var icon in host._mapIcons)
                        if (IsDemolisherMapIcon(icon)) return icon;
                }
            }
            return null;
        }

        private static bool IsDemolisherMapIcon(UIMapIcon icon)
            => icon != null && (int)icon.iconType == TypeHermit
                && icon.typeSelection == EgyptDemolisherHermitPolicy.HermitTypeId
                && icon.sprites != null && icon.sprites.Length >= 2 && icon.sprites[0] != null && icon.sprites[1] != null;
#endif

        private static bool HasHermitRequest(List<MapIconRequest> requests, int typeId)
        {
            foreach (var request in requests)
            {
                if (request.Kind == MapIconKind.Hermit && request.TypeId == typeId) return true;
            }
            return false;
        }

        private static void AddExtensionHermitRequest(int typeId, UIMapIcon source,
            List<MapIconRequest> requests, List<UIMapIcon> sources)
        {
            if (source == null || !TryIconSize(source, out float width, out float height)) return;
            requests.Add(new MapIconRequest(MapIconKind.Hermit, typeId, requests.Count, width, height));
            sources.Add(source);
        }

        private static void AddRequests(UILand land, MapIconKind kind, int iconType, int[] values, int count,
            List<MapIconRequest> requests, List<UIMapIcon> sources, bool egyptExtensionSteed = false)
        {
            for (int i = 0; i < count; i++)
            {
                int type = values[i];
                if (type < 0) continue;

                UIMapIcon source;
#if KTC_GAME_248 || KTC_GAME_250
                if (egyptExtensionSteed) source = MapIconSources.ResolveEgyptExtensionSteed(land, type);
                else
#endif
                    source = MapIconSources.Resolve(land, iconType, type);
                if (source == null)
                {
                    // 精确缺口（如 3/4/38）：记录一次并保持原生"无此图标"语义，不替换。
                    MapIconLog.Once("missing-" + iconType + "-" + type,
                        "native map icon absent for " + kind + " type=" + type + " (iconType=" + iconType +
                        "); entry stays native-absent");
                    continue;
                }

                if (!TryIconSize(source, out float w, out float h))
                {
                    MapIconLog.Once("size-" + iconType + "-" + type, "icon size unreadable type=" + type);
                    continue;
                }
                requests.Add(new MapIconRequest(kind, type, i, w, h));
                sources.Add(source);
            }
        }

        private static bool TryIconSize(UIMapIcon icon, out float width, out float height)
        {
            width = 0f;
            height = 0f;
            try
            {
                RectTransform rect = icon.gameObject.GetComponent<RectTransform>();
                if (rect == null) return false;
                Vector2 size = rect.sizeDelta;
#if KTC_GAME_248 || KTC_GAME_250
                if (ExtensionIslandRuntime.CurrentBiomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex
                    && (int)icon.iconType is TypeSteed or TypeHermit && icon.sprites != null)
                {
                    if (MapIconSources.TryGetOwnedSteedSize(icon, out float w, out float h))
                    {
                        size = new Vector2(w, h);
                    }
                    else
                    {
                        // UpdateIcon sizes Egypt icons to the selected sprite. Reserve room for both states.
                        Vector2 spriteSize = Vector2.zero;
                        foreach (Sprite candidate in icon.sprites)
                        {
                            if (candidate == null) continue;
                            Sprite sprite = BiomeData.GetAssetSwap(candidate);
                            if (sprite == null) continue;
                            spriteSize.x = Mathf.Max(spriteSize.x, sprite.rect.width);
                            spriteSize.y = Mathf.Max(spriteSize.y, sprite.rect.height);
                        }
                        if (spriteSize.x > 0f && spriteSize.y > 0f) size = spriteSize;
                    }
                }
#endif
                Vector3 scale = rect.localScale;
                width = Mathf.Abs(size.x * scale.x);
                height = Mathf.Abs(size.y * scale.y);
                return width > 0.5f && height > 0.5f;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 扩展簇专属规划（自由错落）：完整图标区 = banner 内缩 margin（不再预留空状态车道；船标/灯塔/
        /// 状态等真实 native 图形仍作为 blockers 参与碰撞）。逐像素可放置终检用**顶面 PlacementMask**
        /// （art.Prep.PlacementMask，排除崖面/岸缘与贴边像素），shoreFrame 为其 paper 映射框。
        /// 放不下 → failed&gt;0，调用方整体 fallback（绝不部分显示/截断）。
        /// </summary>
        private static void PlanExtensionIsland(RectTransform paper, OverviewEntry entry,
            List<MapIconRequest> requests, List<MapIconPlacement> placements, out float usedScale, out int failed)
        {
            usedScale = 0f;
            failed = requests.Count;
            if (paper == null || entry == null || entry.BannerArea.Width <= 1f) return;
            MapIconBox shoreFrame = entry.TargetArtBox;
            if (shoreFrame.Width <= 1f || shoreFrame.Height <= 1f) return;
            if (!TryGetPlacementMask(entry.LandIndex, out MapShoreMask mask)) return;

            var native = new List<MapIconBox>(240);
            List<RectTransform> bannerExcluded = entry.BannerExcluded.Count > 0 ? entry.BannerExcluded : _bannerExcludedRects;
            CollectNativeBoxes(paper, paper, native, true, bannerExcluded);
            var blockers = new List<MapIconBox>(32);
            for (int i = 0; i < native.Count; i++)
            {
                if (BoxesIntersect(native[i], entry.BannerArea, 0.01f)) blockers.Add(native[i]);
            }

            MapIconBox area = MapWorldLayout.IconAreaOf(shoreFrame);
            // 正常 world 视口同样显式 .60 下限（与 detail 一致）：低于可读下限不再算成功，
            // 真实容量不足一律整组 fallback，绝不让 .36–.50 的降级档冒充正常验收。
            if (MapExtensionIslandLayout.TryPlan(area, requests, blockers, shoreFrame, mask,
                    placements, out usedScale, out failed, MapExtensionIslandLayout.PreferScale,
                    MapExtensionIslandArtVariant.AnchorsFor(ArtworkLand(entry.LandIndex))))
            {
                return;
            }
            placements.Clear();
            MapIconLog.Warn("extension island capacity failed: requests=" + requests.Count +
                " area=[" + Fmt(area) + "] shore=[" + Fmt(shoreFrame) + "] blockers=" + blockers.Count +
                "; display suppressed (no partial)");
        }

        /// <summary>顶面 PlacementMask 缓存（来自 art.Prep.PlacementMask；按 prep 实例缓存，art Reset 后自动重建）。</summary>
        private static bool TryGetPlacementMask(int physicalLand, out MapShoreMask mask)
        {
            mask = null;
            int slot = SlotIndexOfLand(physicalLand);
            if (slot < 0 || !MapExtensionIslandArt.TryEnsure(ArtworkLand(physicalLand))) return false;
            MapExtensionIslandArt.ShorePrep prep = MapExtensionIslandArt.PrepFor(ArtworkLand(physicalLand));
            if (prep == null || prep.PlacementMask == null || prep.Width <= 0 || prep.Height <= 0) return false;
            if (PlacementMasks[slot] == null || !ReferenceEquals(PlacementMaskSources[slot], prep))
            {
                PlacementMasks[slot] = new MapShoreMask(prep.Width, prep.Height, prep.PlacementMask);
                PlacementMaskSources[slot] = prep;
            }
            mask = PlacementMasks[slot];
            return true;
        }

        /// <summary>几何提交时兜底：对已登记扩展 detail（有界扫描 menu.lands）应用岸线形状。
        /// 返回 false = 任一已登记 detail 的 terrain/outline 绑定或几何失败（提交方据此整次回滚）；
        /// 没有已登记 detail（尚未加载/未登记）时返回 true（不是失败，属"尚未适用"）。</summary>
        private static bool EnsureRegisteredDetailShape(MapTimelineMenuGreece menu)
        {
            try
            {
                Il2CppSystem.Collections.Generic.List<UILand> lands = menu != null ? menu.lands : null;
                if (lands == null) return true;
                bool ok = true;
                int count = Math.Min(lands.Count, ExtensionIslandMapPlan.ExtendedUiCount);
                for (int i = 0; i < count; i++)
                {
                    UILand land = lands[i];
                    if (land == null) continue;
                    if (!TryGetRegisteredExtensionIndex(land, out _)) continue;
                    if (!EnsureDetailShape(land, menu)) ok = false;
                }
                return ok;
            }
            catch (Exception e)
            {
                MapIconLog.Once("detail-commit-" + e.GetType().Name, "detail shape commit scan failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// exact detail 克隆的新岸线：绑定自有 shore/outline（owner = canonical token）并按实际 Sprite.rect
        /// 等比放到 detail 页（左缘让出 native legend −96 + 4UI 水道、右缘不出 page282、垂直中心 −4 保留旧锚点）。
        /// - 冷启动可直接工作：`shore == null` 时也会先 TryEnsure（不依赖此前是否跑过 world）；
        /// - outline 为**必需**参与者（首绑/重绑都要求存在且是 Image）；
        /// - 幂等（P3 四图事务）：同 token/land + **两个捕获 Image 身份** + 两份 sprite 应用 + 两份几何都在
        ///   目标态时 O(1) 返回；任一失效走有界重解（只丢弃这两个 Image 自身的陈旧租约后重绑两份），
        ///   失败整体 false 由调用方回滚；
        /// - issue-272：贴图存续按 tuple slot 各自独立（per-slot lands/tokens/outline 数组）——为兄弟 tuple
        ///   绑定形状绝不释放本 tuple 的租约；归还只发生在 exact owner 收尾（OnDisable/Clear/Teardown）。
        /// </summary>
        private static bool EnsureDetailShape(UILand land, MapTimelineMenuGreece menu)
        {
            var touched = new List<RectTransform>(2);
            Image artImage = null;
            Image outlineImage = null;
            try
            {
                if (land == null || menu == null) return true;   // 不是本 detail：非失败
                // 只服务 exact 登记扩展 detail：native 0..9 与其 clone 一律不碰（登记桥 fail-closed）。
                if (!TryGetRegisteredExtensionIndex(land, out int detailPhysical)) return true;
                int detailSlot = SlotIndexOfLand(detailPhysical);
                if (detailSlot < 0) return true;
                if (!ExtensionIslandMap.TryGetDetailTokenForLand(detailPhysical, out object token) || token == null)
                {
                    return false;   // 该 tuple 已登记但 token 不可用：绑定失败（fail-closed）
                }
                RectTransform landRect = land.gameObject.GetComponent<RectTransform>();
                RectTransform art = FindArtTransform(land);
                if (landRect == null || art == null) return false;
                artImage = art.GetComponent<Image>();
                if (artImage == null) return false;
                // 四图事务必需参与者：detail 必须同时有 terrain 与 outline 两个 Image（首绑也不允许 null outline 成功）。
                RectTransform outline = FindNamedDescendant(land.transform, "Land Outline", 4);
                if (outline == null) return false;
                outlineImage = outline.GetComponent<Image>();
                if (outlineImage == null) return false;

                Sprite shore = MapExtensionIslandArt.ShoreFor(ArtworkLand(detailPhysical));
                Sprite outlineSprite = MapExtensionIslandArt.OutlineFor(ArtworkLand(detailPhysical));
                // O(1) 快路（P3）：token/land + **两个捕获的原生 Image 身份** + 两份已应用 sprite + 两份几何；
                // 任一 required Image 缺失/读故障/被外部替换都不能算四图 ready（否则会 reveal 混合 pair）。
                if (shore != null && ReferenceEquals(token, _detailShapeTokens[detailSlot]) &&
                    SameInstance(_detailShapeLands[detailSlot], land) &&
                    SameInstance(_detailShapeOutlineImages[detailSlot], outlineImage) &&
                    MapExtensionIslandArt.IsApplied(artImage, shore) &&
                    MapExtensionIslandArt.IsApplied(outlineImage, outlineSprite) &&
                    DetailGeometryApplied(art, shore.rect.width, shore.rect.height) &&
                    DetailGeometryApplied(outline, shore.rect.width, shore.rect.height))
                {
                    return true;
                }
                if (!MapExtensionIslandArt.TryEnsure(ArtworkLand(detailPhysical))) return false;   // 冷启动：直接 detail 也能加载
                shore = MapExtensionIslandArt.ShoreFor(ArtworkLand(detailPhysical));
                outlineSprite = MapExtensionIslandArt.OutlineFor(ArtworkLand(detailPhysical));
                if (shore == null || outlineSprite == null) return false;
                // fail-closed：同上（detail 视角）——旧 owner 责任未收尾时不为新 owner 建租约。
                if (ShoreTakeoverBlocked(token))
                {
                    MapIconLog.Once("shore-takeover-blocked",
                        "new owner takeover refused: previous exact owner still has outstanding lease(s)");
                    return false;
                }
                float aspect = SpriteAspect(shore);
                if (!MapExtensionShapePlan.TryPlanDetailBox(MapExtensionShapePlan.DetailPageHalfWidth,
                        MapExtensionShapePlan.DetailLegendRight, MapExtensionShapePlan.DetailWaterGap,
                        MapExtensionShapePlan.DetailMaxWidth, aspect, MapExtensionShapePlan.DetailCenterY,
                        out MapIconBox frame, out _))
                {
                    return false;
                }
                // detail frame（相对 land 中心）→ 本模块统一 box 空间（原点 = land rect 左下，见 TryLocalBox）：
                // 加半个 land rect 尺寸（= 空间中心，与 pivot 无关）。绝不在生产写假 fixture 的偏移补偿。
                Rect landRectRect = landRect.rect;
                var local = new MapIconBox(
                    frame.X0 + landRectRect.width * 0.5f, frame.Y0 + landRectRect.height * 0.5f,
                    frame.X1 + landRectRect.width * 0.5f, frame.Y1 + landRectRect.height * 0.5f);

                // 快路失效：**有界重解**——只丢弃这两个 Image 自身的陈旧租约（不逐帧全树扫描，也绝不
                // 触碰兄弟 tuple 的 detail 租约：贴图存续按 slot 各自独立），再按正常事务重绑两份 sprite；
                // 失败则整体失败（调用方按四图事务回滚）。
                MapExtensionIslandArt.ReleaseBorrowed(artImage);
                MapExtensionIslandArt.ReleaseBorrowed(outlineImage);
                if (MapExtensionIslandArt.TryBorrow(artImage, shore, token) == null &&
                    !MapExtensionIslandArt.IsApplied(artImage, shore))
                {
                    return false;
                }
                if (MapExtensionIslandArt.TryBorrow(outlineImage, outlineSprite, token) == null &&
                    !MapExtensionIslandArt.IsApplied(outlineImage, outlineSprite))
                {
                    MapExtensionIslandArt.ReleaseBorrowed(artImage);   // 事务：outline 失败 → 回滚 art
                    return false;
                }
                // detail 用独立 owner/captured menu：**绝不覆盖** world 数组（否则切换扩展岛详情会撤总览背景）。
                _detailMenus[detailSlot] = menu;
                SnapshotDetail(art);
                touched.Add(art);
                SnapshotDetail(outline);
                touched.Add(outline);
                bool placed = PlaceSpriteFrameInSpace(art, landRect, local, shore.rect.width, shore.rect.height);
                if (placed)
                {
                    placed = PlaceSpriteFrameInSpace(outline, landRect, local, shore.rect.width, shore.rect.height);
                }
                if (!placed)
                {
                    RollbackDetailSnapshots(touched);
                    MapExtensionIslandArt.ReleaseBorrowed(artImage);
                    MapExtensionIslandArt.ReleaseBorrowed(outlineImage);
                    return false;
                }

                _detailShapeLands[detailSlot] = land;
                _detailShapeTokens[detailSlot] = token;
                _detailShapeOutlineImages[detailSlot] = outlineImage;
                MapIconLog.Info("detail shore bound w=" + frame.Width.ToString("0.#") +
                    " centerX=" + ((frame.X0 + frame.X1) * 0.5f).ToString("0.#") +
                    " centerY=" + MapExtensionShapePlan.DetailCenterY.ToString("0.#"));
                return true;
            }
            catch (Exception e)
            {
                RollbackDetailSnapshots(touched);
                if (artImage != null) MapExtensionIslandArt.ReleaseBorrowed(artImage);
                if (outlineImage != null) MapExtensionIslandArt.ReleaseBorrowed(outlineImage);
                MapIconLog.Once("detail-shape-" + e.GetType().Name, "detail shore binding failed: " + e.Message);
                return false;
            }
        }

        /// <summary>扩展 detail 未发布 clone 的 `_ship` 初始化结果；Failed 表示写后无法验证且无法恢复原 transform。</summary>
        internal enum DetailShipInit
        {
            Applied,
            Unavailable,
            Failed,
        }

        /// <summary>ship footprint 有界节点上限（root + 原生绘图子树；含 inactive 涟漪）。</summary>
        private const int ShipFootprintMaxRects = 24;

        private static bool IsDescendantOf(Transform node, Transform root)
        {
            for (int depth = 0; node != null && depth < 24; depth++, node = node.parent)
            {
                if (SameInstance(node, root)) return true;
            }
            return false;
        }

        private static bool IsFiniteVector(Vector3 v)
            => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        private static bool IsFiniteQuaternion(Quaternion q)
            => float.IsFinite(q.x) && float.IsFinite(q.y) && float.IsFinite(q.z) && float.IsFinite(q.w);

        private static bool IsFiniteRect(Rect r)
            => float.IsFinite(r.x) && float.IsFinite(r.y) &&
               float.IsFinite(r.width) && float.IsFinite(r.height);

        private static bool IsFiniteBox(in MapIconBox box)
            => float.IsFinite(box.X0) && float.IsFinite(box.Y0) &&
               float.IsFinite(box.X1) && float.IsFinite(box.Y1) &&
               float.IsFinite(box.Width) && float.IsFinite(box.Height);

        private static bool SameVector(Vector3 a, Vector3 b)
            => a.x == b.x && a.y == b.y && a.z == b.z;

        /// <summary>逐角有限性校验的本地 bbox（不全局改 TryLocalBox）：任一 corner/rect/结果非有限即 Unknown。</summary>
        private static bool TryFiniteLocalBox(RectTransform space, RectTransform target, out MapIconBox box)
        {
            box = default;
            if (space == null || target == null) return false;
            try
            {
                Rect r = target.rect;
                if (!IsFiniteRect(r)) return false;
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                for (int i = 0; i < 4; i++)
                {
                    float x = (i & 1) == 0 ? r.xMin : r.xMax;
                    float y = (i & 2) == 0 ? r.yMin : r.yMax;
                    Vector3 world = target.TransformPoint(new Vector3(x, y, 0f));
                    if (!IsFiniteVector(world)) return false;
                    Vector3 local = space.InverseTransformPoint(world);
                    if (!IsFiniteVector(local)) return false;
                    if (local.x < minX) minX = local.x;
                    if (local.x > maxX) maxX = local.x;
                    if (local.y < minY) minY = local.y;
                    if (local.y > maxY) maxY = local.y;
                }
                Rect sr = space.rect;
                if (!IsFiniteRect(sr)) return false;
                box = new MapIconBox(minX - sr.xMin, minY - sr.yMin, maxX - sr.xMin, maxY - sr.yMin);
                return IsFiniteBox(box);
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// 未发布 detail clone 的船位初始化（ExtensionIslandMap 在 RebuildStaticIconCache 之后、登记/激活之前调用）：
        /// - 只接受 exact clone 自身的 `_ship` 后代；clone 必须已隐藏，绝不移动外部对象；
        /// - 保持船原 page-local x、size/scale/rotation；用最终 detail frame（真实 Sprite.rect aspect、
        ///   共用 DetailCenterY）的北缘 + DetailWaterGap + 完整绘图 footprint 半高计算 y；
        /// - 完整写前阶段（含 rect/Sprite.rect/transform 快照/父级变换）全部 catch → Unavailable 零写；
        /// - 写后复核 page 内、岸线外、尺寸/x 不变；失败只恢复 localPosition 并读回验证，
        ///   读回不相等/读回异常才 Failed（scale/rotation 只核验，不重写）；
        /// - 资源/几何不可读时只记有界诊断并保 native fallback（不阻断岛可旅行/append）。
        /// </summary>
        internal static DetailShipInit TryInitializeExtensionDetailShip(UILand land, int physicalLand)
        {
            RectTransform landRect = null;
            RectTransform ship = null;
            try
            {
                if (land == null) return DetailShipInit.Unavailable;
                landRect = land.gameObject.GetComponent<RectTransform>();
                GameObject shipGo = land._ship;
                // typed 组件查找：interop 的 GameObject.transform 返回 managed 基类包装器，CLR `as` 不做原生类型判定。
                ship = shipGo != null ? shipGo.GetComponent<RectTransform>() : null;
            }
            catch (Exception e)
            {
                MapIconLog.Once("ship-read-" + physicalLand,
                    "detail ship init skipped land=" + physicalLand + ": ship read failed: " + e.GetType().Name);
                return DetailShipInit.Unavailable;
            }

            MapIconBox frame = default;
            MapIconBox before = default;
            Rect landSize;
            float centerX, targetY;
            Vector3 originalLocal, originalScale, parentDelta;
            Quaternion originalRotation;
            try
            {
                if (landRect == null)
                {
                    MapIconLog.Once("ship-noroot-" + physicalLand,
                        "detail ship init skipped land=" + physicalLand + ": no land RectTransform");
                    return DetailShipInit.Unavailable;
                }
                if (ship == null || !IsDescendantOf(ship, land.transform))
                {
                    MapIconLog.Once("ship-missing-" + physicalLand,
                        "detail ship init skipped land=" + physicalLand + ": _ship missing or not a descendant of the clone");
                    return DetailShipInit.Unavailable;
                }
                if (land.gameObject.activeSelf)
                {
                    MapIconLog.Once("ship-visible-" + physicalLand,
                        "detail ship init skipped land=" + physicalLand + ": clone is active (must be unpublished/hidden)");
                    return DetailShipInit.Unavailable;
                }
                if (!MapExtensionIslandArt.TryEnsure(ArtworkLand(physicalLand)))
                {
                    MapIconLog.Once("ship-art-" + physicalLand,
                        "detail ship init skipped land=" + physicalLand + ": shore art unavailable; native fallback kept");
                    return DetailShipInit.Unavailable;
                }
                Sprite shore = MapExtensionIslandArt.ShoreFor(ArtworkLand(physicalLand));
                float aspect = SpriteAspect(shore);
                if (!(aspect > 0f) ||
                    !MapExtensionShapePlan.TryPlanDetailBox(MapExtensionShapePlan.DetailPageHalfWidth,
                        MapExtensionShapePlan.DetailLegendRight, MapExtensionShapePlan.DetailWaterGap,
                        MapExtensionShapePlan.DetailMaxWidth, aspect, MapExtensionShapePlan.DetailCenterY,
                        out frame, out _))
                {
                    MapIconLog.Once("ship-frame-" + physicalLand,
                        "detail ship init skipped land=" + physicalLand + ": final detail frame unavailable");
                    return DetailShipInit.Unavailable;
                }
                if (!TryMeasureShipFootprint(landRect, ship, out before))
                {
                    MapIconLog.Once("ship-measure-" + physicalLand,
                        "detail ship init skipped land=" + physicalLand + ": ship drawing footprint unreadable");
                    return DetailShipInit.Unavailable;
                }
                landSize = landRect.rect;
                if (!IsFiniteRect(landSize))
                {
                    MapIconLog.Once("ship-measure-" + physicalLand,
                        "detail ship init skipped land=" + physicalLand + ": land rect unreadable");
                    return DetailShipInit.Unavailable;
                }
                float halfWidth = before.Width * 0.5f;
                float halfHeight = before.Height * 0.5f;
                centerX = (before.X0 + before.X1) * 0.5f - landSize.width * 0.5f;
                float centerY = (before.Y0 + before.Y1) * 0.5f - landSize.height * 0.5f;
                if (!MapExtensionShapePlan.TryPlanDetailShip(MapExtensionShapePlan.DetailPageHalfWidth,
                        MapExtensionShapePlan.DetailPageHalfHeight, frame.Y1, MapExtensionShapePlan.DetailWaterGap,
                        halfWidth, halfHeight, centerX, out targetY))
                {
                    MapIconLog.Once("ship-infeasible-" + physicalLand,
                        "detail ship init skipped land=" + physicalLand + ": footprint w=" + before.Width.ToString("0.#") +
                        " h=" + before.Height.ToString("0.#") + " cannot sit above shore inside page");
                    return DetailShipInit.Unavailable;
                }
                originalLocal = ship.localPosition;
                originalScale = ship.localScale;
                originalRotation = ship.localRotation;
                if (!IsFiniteVector(originalLocal) || !IsFiniteVector(originalScale) ||
                    !IsFiniteQuaternion(originalRotation))
                {
                    MapIconLog.Once("ship-preflight-" + physicalLand,
                        "detail ship init skipped land=" + physicalLand + ": non-finite transform snapshot");
                    return DetailShipInit.Unavailable;
                }
                float deltaY = targetY - centerY;
                if (!float.IsFinite(deltaY)) return DetailShipInit.Unavailable;
                Vector3 worldDelta = landRect.TransformVector(new Vector3(0f, deltaY, 0f));
                if (!IsFiniteVector(worldDelta)) return DetailShipInit.Unavailable;
                parentDelta = ship.parent != null ? InverseTransformVectorSafe(ship.parent, worldDelta) : worldDelta;
                if (!IsFiniteVector(parentDelta)) return DetailShipInit.Unavailable;
            }
            catch (Exception e)
            {
                MapIconLog.Once("ship-preflight-" + physicalLand,
                    "detail ship init skipped land=" + physicalLand + ": preflight unreadable: " + e.GetType().Name);
                return DetailShipInit.Unavailable;
            }

            try
            {
                ship.localPosition = originalLocal + parentDelta;
            }
            catch (Exception e)
            {
                if (!TryRestoreShipLocalPosition(ship, originalLocal, originalScale, originalRotation))
                {
                    MapIconLog.Info("detail ship init failed land=" + physicalLand +
                        ": write threw and original localPosition could not be verified (" + e.GetType().Name + ")");
                    return DetailShipInit.Failed;
                }
                MapIconLog.Once("ship-write-" + physicalLand,
                    "detail ship init skipped land=" + physicalLand + ": write failed, original transform restored: " + e.GetType().Name);
                return DetailShipInit.Unavailable;
            }

            string reason;
            if (!VerifyDetailShip(landRect, ship, before, frame.Y1, centerX, targetY,
                    originalScale, originalRotation, out reason))
            {
                if (!TryRestoreShipLocalPosition(ship, originalLocal, originalScale, originalRotation))
                {
                    MapIconLog.Info("detail ship init failed land=" + physicalLand +
                        ": postcondition " + reason + " and original localPosition could not be verified");
                    return DetailShipInit.Failed;
                }
                MapIconLog.Once("ship-verify-" + physicalLand,
                    "detail ship init skipped land=" + physicalLand + ": postcondition " + reason +
                    "; original transform restored, native fallback kept");
                return DetailShipInit.Unavailable;
            }
            MapIconLog.Once("ship-init-" + physicalLand,
                "detail ship placed land=" + physicalLand + " pageY=" + targetY.ToString("0.###") +
                " shoreTop=" + frame.Y1.ToString("0.###") + " footprint=" + before.Width.ToString("0.#") +
                "x" + before.Height.ToString("0.#") + " (native x/size/scale/rotation kept)");
            return DetailShipInit.Applied;
        }

        /// <summary>船 root + 原生绘图子树（有界、含 inactive 涟漪）在 landRect 本地空间的并集 bbox；
        /// 每节点逐角 finite，root 用 native pointer SameInstance 识别。</summary>
        private static bool TryMeasureShipFootprint(RectTransform space, RectTransform ship, out MapIconBox box)
        {
            box = default;
            if (space == null || ship == null) return false;
            try
            {
                RectTransform[] rects = ship.GetComponentsInChildren<RectTransform>(true);
                if (rects == null || rects.Length == 0 || rects.Length > ShipFootprintMaxRects) return false;
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                bool any = false;
                for (int i = 0; i < rects.Length; i++)
                {
                    RectTransform rect = rects[i];
                    if (rect == null) continue;
                    bool drawing = SameInstance(rect, ship);
                    if (!drawing && rect.gameObject.GetComponent<Graphic>() == null) continue;
                    if (!TryFiniteLocalBox(space, rect, out MapIconBox part)) return false;
                    if (!IsFiniteBox(part)) return false;
                    if (part.X0 < x0) x0 = part.X0;
                    if (part.Y0 < y0) y0 = part.Y0;
                    if (part.X1 > x1) x1 = part.X1;
                    if (part.Y1 > y1) y1 = part.Y1;
                    any = true;
                }
                if (!any) return false;
                box = new MapIconBox(x0, y0, x1, y1);
                return IsFiniteBox(box) && box.Width > 0.5f && box.Height > 0.5f;
            }
            catch (Exception) { return false; }
        }

        /// <summary>只恢复 localPosition；读回必须有限且与快照相等，scale/rotation 只核验不重写。</summary>
        private static bool TryRestoreShipLocalPosition(RectTransform ship, Vector3 localPosition, Vector3 scale,
            Quaternion rotation)
        {
            try
            {
                ship.localPosition = localPosition;
                Vector3 read = ship.localPosition;
                if (!IsFiniteVector(read) || !SameVector(read, localPosition)) return false;
                Vector3 readScale = ship.localScale;
                Quaternion readRotation = ship.localRotation;
                return IsFiniteVector(readScale) && IsFiniteQuaternion(readRotation) &&
                    SameVector(readScale, scale) && readRotation.Equals(rotation);
            }
            catch (Exception) { return false; }
        }

        /// <summary>写后不变量：page 内、岸线 bbox 之外、footprint 尺寸/x 中心与写前一致、scale/rotation 未变。</summary>
        private static bool VerifyDetailShip(RectTransform landRect, RectTransform ship, in MapIconBox before,
            float shoreTop, float centerX, float targetCenterY, Vector3 scale, Quaternion rotation, out string reason)
        {
            reason = "readback";
            if (!TryMeasureShipFootprint(landRect, ship, out MapIconBox after)) return false;
            try
            {
                Vector3 readScale = ship.localScale;
                Quaternion readRotation = ship.localRotation;
                if (!IsFiniteVector(readScale) || !IsFiniteQuaternion(readRotation) ||
                    !SameVector(readScale, scale) || !readRotation.Equals(rotation))
                {
                    reason = "transform-changed";
                    return false;
                }
                Rect size = landRect.rect;
                if (!IsFiniteRect(size)) { reason = "readback"; return false; }
                float dx = Mathf.Abs(after.Width - before.Width);
                float dy = Mathf.Abs(after.Height - before.Height);
                if (dx > 0.05f || dy > 0.05f)
                {
                    reason = "footprint-size";
                    return false;
                }
                float actualX = (after.X0 + after.X1) * 0.5f - size.width * 0.5f;
                float actualY = (after.Y0 + after.Y1) * 0.5f - size.height * 0.5f;
                if (!float.IsFinite(actualX) || !float.IsFinite(actualY) ||
                    Mathf.Abs(actualX - centerX) > 0.05f || Mathf.Abs(actualY - targetCenterY) > 0.05f)
                {
                    reason = "center-drift";
                    return false;
                }
                float x0 = after.X0 - size.width * 0.5f;
                float x1 = after.X1 - size.width * 0.5f;
                float y0 = after.Y0 - size.height * 0.5f;
                float y1 = after.Y1 - size.height * 0.5f;
                if (!float.IsFinite(x0) || !float.IsFinite(x1) || !float.IsFinite(y0) || !float.IsFinite(y1))
                {
                    reason = "readback";
                    return false;
                }
                if (y0 < shoreTop + MapExtensionShapePlan.DetailWaterGap - 0.05f)
                {
                    reason = "shore-overlap";
                    return false;
                }
                if (x0 < -MapExtensionShapePlan.DetailPageHalfWidth - 0.05f ||
                    x1 > MapExtensionShapePlan.DetailPageHalfWidth + 0.05f ||
                    y0 < -MapExtensionShapePlan.DetailPageHalfHeight - 0.05f ||
                    y1 > MapExtensionShapePlan.DetailPageHalfHeight + 0.05f)
                {
                    reason = "page-overflow";
                    return false;
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// 最小详情诊断：仅普通 OnLandUpdated/Rebuild 事件；固定 physical 11/13/14 + 固定 reason 的
        /// MapIconLog.Once（全生命周期每 key 一次，key 不含 count/pointer/exception 文本）。
        /// 只读当次事实；读取失败写 unknown，绝不以 false/0 冒充未知。不扫描 parent/Canvas/Mask/UI 树。
        /// </summary>
        private static void DiagnoseDetail(MapTimelineMenuGreece menu, UILand land, int physical, int incomingUi,
            string reason, CampaignSaveData.ReignInfo reign, MapMountIconView view,
            LandReadStatus status, int steed, int hermit, int statue, int requests, int sources, int dataCount)
        {
            try
            {
                if (menu == null || reason == null) return;
                if (SlotIndexOfLand(physical) < 0) return;
                string data;
                if (status == LandReadStatus.Success || status == LandReadStatus.SuccessEmpty)
                {
                    data = "data=" + status + " dataCount=" + dataCount +
                        " counts=" + steed + "/" + hermit + "/" + statue +
                        " requests=" + requests + " sources=" + sources;
                }
                else
                {
                    data = "data=" + status + " dataCount=" + (dataCount >= 0 ? dataCount.ToString() : "unknown") +
                        " counts=unknown requests=unknown sources=unknown";
                }
                string focusLand = "unknown", focusReign = "unknown", state = "unknown", reignFact = "unknown";
                try { focusLand = menu.focusedLand.ToString(); } catch (Exception) { }
                try { focusReign = menu.focusedReign.ToString(); } catch (Exception) { }
                try { state = ((int)menu._openWorldMapState).ToString(); } catch (Exception) { }
#if MONO
                reignFact = "landCount=" + (reign.landData?.Count ?? 0);
#else
                try { reignFact = reign == null ? "null" : "ptr=" + reign.Pointer; } catch (Exception) { }
#endif
                string viewFact = view == null ? "view=absent" : "view=present";
                string holderFact = "holder=unknown", holderActive = "active=unknown",
                    holderHierarchy = "inHierarchy=unknown", hiddenGate = "hiddenGate=unknown";
                if (view != null)
                {
                    try { hiddenGate = "hiddenGate=" + (view.HiddenByNativeGate ? "true" : "false"); }
                    catch (Exception) { }
                    GameObject holder = null;
                    try { holder = view.Holder; } catch (Exception) { }
                    if (holder != null)
                    {
                        holderFact = "holder=present";
                        try { holderActive = "active=" + (holder.activeSelf ? "true" : "false"); }
                        catch (Exception) { }
                        try { holderHierarchy = "inHierarchy=" + (holder.activeInHierarchy ? "true" : "false"); }
                        catch (Exception) { }
                    }
                    else holderFact = "holder=absent";
                }
                MapIconLog.Once("detail-" + physical + "-" + reason,
                    "detail diag physical=" + physical + " incoming=" +
                    (incomingUi >= 0 ? incomingUi.ToString() : "unknown") +
                    " reason=" + reason + " focusLand=" + focusLand + " focusReign=" + focusReign +
                    " state=" + state + " reign[" + reignFact + "] " + data + " " + viewFact + " " +
                    holderFact + " " + holderActive + " " + holderHierarchy + " " + hiddenGate);
            }
            catch (Exception) { }
        }

        /// <summary>固定 reason 映射（不二次读取 reign；Unknown 只表示未读/失败原因未分类）。</summary>
        private static string ReadStatusReason(LandReadStatus status)
        {
            switch (status)
            {
                case LandReadStatus.NullReign: return "no-reign";
                case LandReadStatus.NullLandData: return "no-land-data";
                case LandReadStatus.LandOutOfRange: return "land-out-of-range";
                case LandReadStatus.NullEntry: return "no-entry";
                case LandReadStatus.ReadFault: return "read-fault";
                default: return "read-unknown";
            }
        }

        /// <summary>
        /// 扩展接管期的动态槽 Rect 排除 helper（issue-156 收窄）：本模块接管的 Steed/Hermit/Statue host
        /// 其自身 Image 是锚点占位而不是绘制内容——必须进 excluded，避免占位图挡住扩展资源图标。
        /// 只做排除收集，不再承担槽位承接/bbox/数组下标责任（原生 0..9 已零接管、不经过本函数）。
        /// </summary>
        private static void CollectSuppressedSlotRects(UILand land, List<RectTransform> excluded)
        {
            if (excluded == null) return;
            Il2CppReferenceArray<UIDynamicMapIcon> hosts = null;
            try { hosts = land != null ? land._dynamicMapIcons : null; } catch (Exception) { }
            if (hosts == null) return;
            for (int i = 0; i < hosts.Length; i++)
            {
                UIDynamicMapIcon host = hosts[i];
                if (host == null) continue;
                try
                {
                    int dyn = (int)host._type;
                    bool isSteed = dyn == DynSteed;
                    if (!isSteed && dyn != DynHermit && dyn != DynStatue) continue;
                    if (isSteed && host._steedNum - 1 < 0) continue;   // _steedNum=0 是原生越界值，不参与
                    RectTransform slotRect = host.transform as RectTransform;
                    if (slotRect == null) continue;
                    if (!excluded.Contains(slotRect)) excluded.Add(slotRect);
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// exact extension detail 的图标规划（与 world 同算法/同 mask）：用**真正绘制的 shore RectTransform box**
        /// （Sprite.rect 228×84 同比 scale）作为 icon area（∩ page 282×196），native 图形（排除自有 shore/outline）
        /// 作 blockers，`MapExtensionIslandLayout` 自由错落 + 逐像素**顶面 PlacementMask**终检；scale 下限 = PreferScale(0.6)。
        /// 失败 → false（调用方整体 fallback，绝不部分展示/绝不退回 generic）。
        /// </summary>
        /// <summary>detail 分页几何上下文（岸线框/可用区/真实 blockers；构造一次供多页 planning 复用）。</summary>
        private sealed class DetailPageContext
        {
            internal MapIconBox ShoreBox;
            internal MapIconBox Area;
            internal List<MapIconBox> Blockers;
            internal MapShoreMask Mask;
            internal MapIconAnchorSet Anchors;
        }

        /// <summary>
        /// 从当次实际 detail 几何构造分页上下文（与 PlanExtensionDetailIsland 同口径：shore box 内缩 ∩
        /// page 282×196，真实 native blockers）。不命中登记/几何缺失返回 false。
        /// </summary>
        private static bool TryBuildDetailPageContext(UILand land, out DetailPageContext context)
        {
            context = null;
            try
            {
                if (land == null || !TryGetRegisteredExtensionIndex(land, out int physicalLand)) return false;
                int slot = SlotIndexOfLand(physicalLand);
                if (slot < 0 || !SameInstance(_detailShapeLands[slot], land) ||
                    !ExtensionIslandMap.TryGetDetailTokenForLand(physicalLand, out object token) || token == null ||
                    !ReferenceEquals(_detailShapeTokens[slot], token)) return false;
                MapTimelineMenuGreece menu = _detailMenus[slot];
                if (menu == null || !ExtensionIslandMap.TryGetLiveTuple(token, land, menu, menu._mainMap, out _))
                    return false;

                RectTransform landRect = land.gameObject.GetComponent<RectTransform>();
                RectTransform art = FindArtTransform(land);
                RectTransform outline = FindNamedDescendant(land.transform, "Land Outline", 4);
                if (landRect == null || art == null || outline == null) return false;
                Image artImage = art.GetComponent<Image>();
                Image outlineImage = outline.GetComponent<Image>();
                Sprite shore = MapExtensionIslandArt.ShoreFor(ArtworkLand(physicalLand));
                Sprite outlineSprite = MapExtensionIslandArt.OutlineFor(ArtworkLand(physicalLand));
                if (shore == null || outlineSprite == null || artImage == null || outlineImage == null ||
                    !SameInstance(_detailShapeOutlineImages[slot], outlineImage) ||
                    !MapExtensionIslandArt.IsApplied(artImage, shore) ||
                    !MapExtensionIslandArt.IsApplied(outlineImage, outlineSprite) ||
                    !DetailGeometryApplied(art, shore.rect.width, shore.rect.height) ||
                    !DetailGeometryApplied(outline, shore.rect.width, shore.rect.height)) return false;
                if (!TryLocalBox(landRect, art, out MapIconBox shoreBox)) return false;
                if (shoreBox.Width <= 1f || shoreBox.Height <= 1f ||
                    !TryGetPlacementMask(physicalLand, out MapShoreMask mask)) return false;
                float inset = MapExtensionShapePlan.Margin;
                float centerX = landRect.rect.width * 0.5f;
                float centerY = landRect.rect.height * 0.5f;
                var page = new MapIconBox(centerX - MapExtensionShapePlan.DetailPageHalfWidth,
                    centerY - MapExtensionShapePlan.DetailPageHalfHeight,
                    centerX + MapExtensionShapePlan.DetailPageHalfWidth,
                    centerY + MapExtensionShapePlan.DetailPageHalfHeight);
                var area = new MapIconBox(
                    Math.Max(shoreBox.X0 + inset, page.X0), Math.Max(shoreBox.Y0 + inset, page.Y0),
                    Math.Min(shoreBox.X1 - inset, page.X1), Math.Min(shoreBox.Y1 - inset, page.Y1));
                var excluded = new List<RectTransform>(4) { art, outline };
                CollectSuppressedSlotRects(land, excluded);
                var blockers = new List<MapIconBox>(24);
                CollectNativeBoxes(landRect, land.transform, blockers, true, excluded);
                context = new DetailPageContext
                {
                    ShoreBox = shoreBox, Area = area, Blockers = blockers, Mask = mask,
                    Anchors = MapExtensionIslandArtVariant.AnchorsFor(ArtworkLand(physicalLand))
                };
                return true;
            }
            catch (Exception e)
            {
                MapIconLog.Once("detail-page-ctx-" + e.GetType().Name, "detail page context failed: " + e.Message);
                return false;
            }
        }

        /// <summary>用已有上下文 plan 一个请求子集（全量语义；失败清空并且 failed=count）。</summary>
        private static bool TryPlanDetailSubset(DetailPageContext context, List<MapIconRequest> requests,
            List<MapIconPlacement> placements, out float scale, out int failed)
        {
            scale = 0f;
            placements.Clear();
            failed = requests == null ? 0 : requests.Count;
            if (context == null || requests == null || requests.Count == 0) return requests != null;
            try
            {
                if (!MapExtensionIslandLayout.TryPlan(context.Area, requests, context.Blockers, context.ShoreBox,
                        context.Mask, placements, out scale, out failed, MapExtensionIslandLayout.PreferScale, context.Anchors))
                {
                    placements.Clear();
                    failed = requests.Count;
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                placements.Clear();
                failed = requests.Count;
                MapIconLog.Once("detail-page-plan-" + e.GetType().Name, "detail page plan failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 有限枚举页容量（cap 从 n 递减，现实 ≤16）：每个 candidate 的**每一页**都先用真实 planner 预验
        /// 全量可放（placements.Count == pageLength）才 commit；无任何可行容量返回 0（调用方整体 fallback）。
        /// 无副作用、非周期 retry、不改 paper/scale。
        /// </summary>
        private static int FindUniformDetailCapacity(DetailPageContext context, List<MapIconRequest> requests)
        {
            if (context == null || requests == null || requests.Count == 0) return 0;
            var page = new List<MapIconRequest>(requests.Count);
            var placements = new List<MapIconPlacement>(requests.Count);
            bool PageFits(int offset, int length)
            {
                if (length <= 0) return false;
                page.Clear();
                for (int i = offset; i < requests.Count && page.Count < length; i++) page.Add(requests[i]);
                if (page.Count != length) return false;
                return TryPlanDetailSubset(context, page, placements, out _, out int failed)
                    && failed == 0 && placements.Count == length;
            }
            return MountIslandDetailPagePlan.TryFindUniformPageCapacity(requests.Count, requests.Count,
                PageFits, out int capacity) ? capacity : 0;
        }

        private static bool PlanExtensionDetailIsland(UILand land, List<MapIconRequest> requests,
            List<MapIconPlacement> placements, out float scale, out int failed)
        {
            placements.Clear();
            scale = 0f;
            failed = requests == null ? 0 : requests.Count;
            if (land == null || requests == null || requests.Count == 0) return requests != null;
            return TryBuildDetailPageContext(land, out DetailPageContext context) &&
                TryPlanDetailSubset(context, requests, placements, out scale, out failed);
        }

        private static void Rebuild(MapMountIconView view, UILand land, int landIndex, bool overview,
            MapTimelineMenuGreece menu, CampaignSaveData.ReignInfo reign,
            List<MapIconRequest> requests, List<UIMapIcon> sources, int fingerprint,
            LandReadStatus readStatus, int steedCount, int hermitCount, int statueCount, int dataCount)
        {
            DestroyHolder(view);

            RectTransform paper = overview && menu != null && menu._mainMap != null
                ? menu._mainMap.gameObject.GetComponent<RectTransform>()
                : null;
            RectTransform space = overview ? paper : land.gameObject.GetComponent<RectTransform>();
            if (space == null) return;

            List<MapIconPlacement> placements = new List<MapIconPlacement>(requests.Count);
            float scale = 0f;
            int failed = requests == null ? 0 : requests.Count;
            int detailPageIndex = 0;
            int detailPageCount = 1;
            int detailPageOffset = 0;
            int detailPageCapacity = 0;

            if (overview)
            {
                PlanOverviewIsland(paper, landIndex, requests, placements, out scale, out failed);
            }
            else
            {
                // 扩展 detail 资源路径（issue-156：只有登记扩展会到此）：必须已有绑定的自有岸线
                // （EnsureDetailShape 成功），并与 world 同一自由错落算法（真正绘制的 shore box + 同一顶面
                // PlacementMask + page 282×196 + native sidebar/Boat blockers，min scale = PreferScale）
                // 全量放下；否则整体 fallback（绝不部分展示、绝不岛外兜底、绝不退回 native 重排）。
                int rebuildDetailSlot = TryGetRegisteredExtensionIndex(land, out int rebuildPhysical)
                    ? SlotIndexOfLand(rebuildPhysical) : -1;
                bool shoreReady = rebuildDetailSlot >= 0 && SameInstance(_detailShapeLands[rebuildDetailSlot], land)
                    && _detailShapeTokens[rebuildDetailSlot] != null;
                bool detailPlanned = false;
                if (shoreReady)
                {
                    detailPlanned = PlanExtensionDetailIsland(land, requests, placements, out scale, out failed);
                    if (!detailPlanned && TryBuildDetailPageContext(land, out DetailPageContext pageContext))
                    {
                        // 先正常完整 fit；放不下 → 有限枚举页容量（对**每个连续页**用真实 planner 预验全齐；
                        // 首个所有页可放下的容量才 commit，否则全量 fallback）——actual 请求集，legacy 15/16 全可达。
                        detailPageCapacity = FindUniformDetailCapacity(pageContext, requests);
                        detailPageCount = MountIslandDetailPagePlan.PageCount(requests.Count, detailPageCapacity, 1);
                        if (detailPageCapacity >= 1 && detailPageCount > 1)
                        {
                            detailPageIndex = Mathf.Clamp(view.PageIndex, 0, detailPageCount - 1);
                            detailPageOffset = detailPageIndex * detailPageCapacity;
                            var subset = new List<MapIconRequest>(detailPageCapacity);
                            for (int i = detailPageOffset; i < requests.Count && subset.Count < detailPageCapacity; i++)
                            {
                                subset.Add(requests[i]);
                            }
                            detailPlanned = TryPlanDetailSubset(pageContext, subset, placements, out scale, out failed);
                            failed = detailPlanned ? 0 : requests.Count;
                            if (detailPlanned)
                            {
                                MapIconLog.Info("extension detail paged land=" + landIndex + " page=" +
                                    (detailPageIndex + 1) + "/" + detailPageCount + " capacity=" + detailPageCapacity +
                                    " total=" + requests.Count);
                            }
                        }
                    }
                }
                if (!detailPlanned)
                {
                    placements.Clear();
                    detailPageCount = 1;
                    detailPageIndex = 0;
                    detailPageOffset = 0;
                    detailPageCapacity = 0;
                    failed = requests == null ? 0 : requests.Count;
                    MapIconLog.Warn("extension detail plan failed (shore binding/alpha/page/blockers); " +
                        "whole fallback land=" + landIndex + " requests=" + failed);
                }
            }

            // 只接受全量（分页时“全量”= 该页应有条目数）；部分结果一律丢弃并记录（绝不部分贴图当成功）。
            int expectedReady = overview ? (requests == null ? 0 : requests.Count)
                : (detailPageCount > 1 ? placements.Count : (requests == null ? 0 : requests.Count));
            if (failed > 0 || placements.Count != expectedReady)
            {
                MapIconLog.Warn("icon plan incomplete land=" + landIndex + " overview=" + overview +
                    " placed=" + placements.Count + "/" + requests.Count + " scale=" + scale.ToString("0.00") +
                    "; display suppressed (no partial)");
                if (!overview)
                {
                    DiagnoseDetail(menu, land, landIndex, -1, "plan-fail", reign, view,
                        readStatus, steedCount, hermitCount, statueCount, requests.Count, sources.Count, dataCount);
                }
                view.Fingerprint = int.MinValue;
                view.FailedFingerprint = fingerprint;
                view.LayoutVersion = _overviewGeometryVersion;
                // 超容量 fallback（root 已裁决，不再请求用户）：归还被接管的原生动态槽，扩展岛保持原生可用；
                // 完整真实资源列表由详情页提供（详情容量已按 15/16 最坏集覆盖）。
                RestoreSuppressed(view);
                MapIconLog.Info("suppressed native slots restored land=" + landIndex + " overview=" + overview +
                    "; full list stays available in detail");
                return;
            }
            if (placements.Count == 0) return;

            GameObject holder = new GameObject("KEM_MapResourceIcons");
            holder.SetActive(false);
            RectTransform holderRect = holder.AddComponent<RectTransform>();
            holderRect.SetParent(space, false);
            holderRect.anchorMin = new Vector2(0f, 0f);
            holderRect.anchorMax = new Vector2(0f, 0f);
            holderRect.pivot = new Vector2(0f, 0f);
            holderRect.localScale = Vector3.one;
            holderRect.localRotation = Quaternion.identity;
            if (overview)
            {
                // 总览：一个岛的图标可能分布在多个自由区域（均为 paper 坐标），根直接铺满 paper。
                holderRect.anchoredPosition = new Vector2(0f, 0f);
                holderRect.sizeDelta = new Vector2(space.rect.width, space.rect.height);
            }
            else
            {
                holderRect.anchoredPosition = new Vector2(0f, 0f);
                holderRect.sizeDelta = new Vector2(space.rect.width, space.rect.height);
            }
            view.Holder = holder;

            view.Icons.Clear();
            view.IconCustomTypes.Clear();
            for (int i = 0; i < placements.Count; i++)
            {
                MapIconPlacement placement = placements[i];
                int sourceIndex = placement.RequestIndex + detailPageOffset;
                UIMapIcon source = sourceIndex >= 0 && sourceIndex < sources.Count ? sources[sourceIndex] : null;
                UIMapIcon clone = SpawnIcon(source, holderRect, placement);
                if (clone == null) continue;
                view.Icons.Add(clone);
                view.IconCustomTypes.Add(CustomIconType(placement.Request));
            }
            if (view.Icons.Count != placements.Count)
            {
                // spawn 失败（异常/空源）同样不作为成功：整体丢弃，下一次刷新重试。
                // 完整性按**当页** placements（分页时只 spawn 该页；非分页两者相等，语义不变）。
                MapIconLog.Warn("icon spawn incomplete land=" + landIndex +
                    " spawned=" + view.Icons.Count + "/" + placements.Count + "; display suppressed");
                if (!overview)
                {
                    DiagnoseDetail(menu, land, landIndex, -1, "spawn-fail", reign, view,
                        readStatus, steedCount, hermitCount, statueCount, requests.Count, sources.Count, dataCount);
                }
                DestroyHolder(view);
                view.Fingerprint = int.MinValue;
                view.FailedFingerprint = fingerprint;
                view.LayoutVersion = _overviewGeometryVersion;
                RestoreSuppressed(view);
                return;
            }

            holder.SetActive(!view.HiddenByNativeGate);
            Repaint(view, landIndex, reign);
            int effectiveFingerprint = detailPageCount > 1 ? fingerprint * 31 + detailPageIndex + 1 : fingerprint;
            view.Fingerprint = effectiveFingerprint;
            view.PageIndex = detailPageIndex;
            view.FailedFingerprint = int.MinValue;
            view.LayoutVersion = _overviewGeometryVersion;
            if (detailPageCount > 1)
            {
                if (!CreateDetailPager(view, land, landIndex, menu, requests, sources, requests.Count,
                        detailPageIndex, detailPageCount, detailPageCapacity, fingerprint, effectiveFingerprint))
                {
                    // 无原生 Button/Text 样式可克隆 → 不造 GUILabel/字体，诚实整体 fallback（无部分态）。
                    MapIconLog.Warn("detail pager unavailable; whole fallback land=" + landIndex);
                    if (!overview)
                    {
                        DiagnoseDetail(menu, land, landIndex, -1, "pager-fail", reign, view,
                            readStatus, steedCount, hermitCount, statueCount, requests.Count, sources.Count, dataCount);
                    }
                    DestroyHolder(view);
                    view.Fingerprint = int.MinValue;
                    view.FailedFingerprint = fingerprint;
                    RestoreSuppressed(view);
                    return;
                }
            }
            if (!overview)
            {
                DiagnoseDetail(menu, land, landIndex, -1, "built", reign, view,
                    readStatus, steedCount, hermitCount, statueCount, requests.Count, sources.Count, dataCount);
            }
            MapIconLog.Info("icons built land=" + landIndex + " overview=" + overview +
                " count=" + view.Icons.Count + " scale=" + scale.ToString("0.00") +
                (detailPageCount > 1 ? " page=" + (detailPageIndex + 1) + "/" + detailPageCount : ""));
        }

        /// <summary>
        /// 总览资源排版（issue-156：只服务登记扩展簇）：banner 专属 planner（PlanExtensionIsland，顶面
        /// PlacementMask + 真实 native 图形避障）。原生 0..9 的总览剪影完全由游戏原生生成/定位/显隐，
        /// 本模块不为它们规划、换算 paper 倍率或补画（旧 native mesh/paper-scale 路径已删除）。
        /// 找不到扩展 entry（身份异常）→ failed=全量，调用方整体 fallback，绝不部分展示。
        /// </summary>
        private static void PlanOverviewIsland(RectTransform paper, int landIndex,
            List<MapIconRequest> requests, List<MapIconPlacement> placements, out float usedScale, out int failed)
        {
            usedScale = 0f;
            failed = requests == null ? 0 : requests.Count;
            if (paper == null || requests == null || requests.Count == 0) return;
            OverviewEntry entry = FindOverviewEntry(landIndex);
            if (entry == null || !entry.IsExtension) return;
            PlanExtensionIsland(paper, entry, requests, placements, out usedScale, out failed);
        }

        /// <summary>按canonical land索引（原生 ui0..9 / 登记扩展 physical11）取布局条目；不再用数组位置反查。</summary>
        private static OverviewEntry FindOverviewEntry(int landIndex)
        {
            for (int i = 0; i < Overview.Count; i++)
            {
                OverviewEntry entry = Overview[i];
                if (entry == null || entry.Rect == null) continue;
                if (entry.LandIndex == landIndex) return entry;
            }
            return null;
        }

        private static UIMapIcon SpawnIcon(UIMapIcon source, RectTransform holder, in MapIconPlacement placement)
        {
            if (source == null) return null;
            try
            {
                UIMapIcon clone = UnityEngine.Object.Instantiate(source, holder, false);
                if (clone == null) return null;

                RectTransform sourceRect = source.gameObject.GetComponent<RectTransform>();
                RectTransform rect = clone.gameObject.GetComponent<RectTransform>();
                if (rect == null) return null;

                Vector3 baseScale = sourceRect != null ? sourceRect.localScale : Vector3.one;
                float s = placement.Scale;
                rect.SetParent(holder, false);
                rect.anchorMin = new Vector2(0f, 0f);
                rect.anchorMax = new Vector2(0f, 0f);
                rect.pivot = new Vector2(0f, 0f);
                rect.anchoredPosition = new Vector2(placement.X, placement.Y);
                rect.localScale = new Vector3(baseScale.x * s, baseScale.y * s, baseScale.z <= 0f ? 1f : baseScale.z);
                rect.localRotation = Quaternion.identity;

                // 资源图标只作显示：清掉 raycast，绝不能拦截原生岛 Button 的选岛点击。
                try
                {
                    Image image = clone.icon;
                    if (image != null) image.raycastTarget = false;
                }
                catch (Exception) { }
                try
                {
                    Text text = clone.text;
                    if (text != null) text.raycastTarget = false;
                }
                catch (Exception) { }

                clone.gameObject.SetActive(true);
                return clone;
            }
            catch (Exception e)
            {
                MapIconLog.Once("spawn-" + e.GetType().Name, "spawn icon failed: " + e.Message);
                return null;
            }
        }

        private static int CustomIconType(in MapIconRequest request)
            => request.Kind == MapIconKind.Hermit && request.TypeId == NorseBerserkerHermitIconTypeId
                ? NorseBerserkerHermitIconTypeId : -1;

        private static void Repaint(MapMountIconView view, int landIndex, CampaignSaveData.ReignInfo reign)
        {
            for (int i = 0; i < view.Icons.Count; i++)
            {
                UIMapIcon icon = view.Icons[i];
                if (icon == null) continue;
                try
                {
                    if (i < view.IconCustomTypes.Count && view.IconCustomTypes[i] == NorseBerserkerHermitIconTypeId)
                        RepaintLand13BerserkerHermitIcon?.Invoke(icon, reign, landIndex);
                    else
                    {
#if KTC_GAME_248 || KTC_GAME_250
                        if ((int)icon.iconType == TypeSteed && icon.typeSelection == (int)SteedType.TheChariotDay
                            && CrossWorldMountSavePersistencePolicy.IsEgyptGreekMountIsland(ExtensionIslandRuntime.CurrentBiomeIndex, landIndex)
                            && reign.steedStatuses != null && reign.steedStatuses.Length > (int)SteedType.TheChariotNight
                            && CrossWorldMountSavePersistencePolicy.UseNightChariot(
                                (int)reign.steedStatuses[(int)SteedType.TheChariotDay].position,
                                (int)reign.steedStatuses[(int)SteedType.TheChariotNight].position))
                        {
                            icon.typeSelection = (int)SteedType.TheChariotNight;
                            try { icon.UpdateIcon(reign, landIndex); }
                            finally { icon.typeSelection = (int)SteedType.TheChariotDay; }
                            continue;
                        }
#endif
                        icon.UpdateIcon(reign, landIndex);
#if KTC_GAME_248 || KTC_GAME_250
                        // The embedded icon frames are high-resolution atlas crops. The native
                        // Egypt sizing step must not turn those pixel counts into UI dimensions.
                        if (ExtensionIslandRuntime.CurrentBiomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex
                            && MapIconSources.TryGetOwnedSteedSize(icon, out float w, out float h)
                            && icon.GetComponent<RectTransform>() is RectTransform rect)
                            rect.sizeDelta = new Vector2(w, h);
#endif
                    }
                }
                catch (Exception e)
                {
                    MapIconLog.Once("repaint-" + e.GetType().Name, "icon repaint failed: " + e.Message);
                }
            }
        }

        // ------------------------------------------------------------------ geometry

        private static bool IsClusterUnlocked(UILand land)
        {
            try
            {
                UIMainMapLand cluster = land.gameObject.GetComponent<UIMainMapLand>();
                if (cluster == null) return true;   // 详情 land（无岛簇门）按原生全显
                return cluster.IsUnlocked;
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static T FindAncestor<T>(Transform start) where T : Component
        {
            Transform cursor = start != null ? start.parent : null;
            for (int depth = 0; cursor != null && depth < 12; depth++, cursor = cursor.parent)
            {
                T found = cursor.GetComponent<T>();
                if (found != null) return found;
            }
            return null;
        }

        private static RectTransform FindAncestorByName(Transform start, string name)
        {
            Transform cursor = start != null ? start.parent : null;
            for (int depth = 0; cursor != null && depth < 8; depth++, cursor = cursor.parent)
            {
                if (cursor.name == name) return cursor.GetComponent<RectTransform>();
            }
            return null;
        }

        private static RectTransform FindArtTransform(UILand land)
        {
            Transform t = land.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform child = t.GetChild(i);
                if (child == null) continue;
                if (child.name.StartsWith("Land Button", StringComparison.Ordinal))
                    return child.GetComponent<RectTransform>();
            }
            for (int i = 0; i < t.childCount; i++)
            {
                Transform child = t.GetChild(i);
                if (child == null) continue;
                if (child.name.StartsWith("Land Image", StringComparison.Ordinal))
                    return child.GetComponent<RectTransform>();
            }
            return null;
        }

        /// <summary>target 的轴对齐包围盒（space 的矩形坐标；原点=space.rect 左下角，含缩放/翻转）。</summary>
        private static bool TryLocalBox(RectTransform space, RectTransform target, out MapIconBox box)
        {
            box = default;
            if (space == null || target == null) return false;
            try
            {
                Rect r = target.rect;
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                for (int i = 0; i < 4; i++)
                {
                    float x = (i & 1) == 0 ? r.xMin : r.xMax;
                    float y = (i & 2) == 0 ? r.yMin : r.yMax;
                    Vector3 local = space.InverseTransformPoint(target.TransformPoint(new Vector3(x, y, 0f)));
                    if (local.x < minX) minX = local.x;
                    if (local.x > maxX) maxX = local.x;
                    if (local.y < minY) minY = local.y;
                    if (local.y > maxY) maxY = local.y;
                }
                Rect sr = space.rect;
                box = new MapIconBox(minX - sr.xMin, minY - sr.yMin, maxX - sr.xMin, maxY - sr.yMin);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 可见性判定（r4）：沿父链收集 activeSelf 直到 view 根（**不含**根本身），逐级必须为 true。
        /// 根及其祖先的 inactive 来自分页/菜单隐藏（root 事实：SetFocusToLand 只 SetActive 当前详情岛，
        /// UpdateLands/UpdateLandIcons 仍逐岛调用 UpdateLand），不能当作"该岛没有原生遮挡"。
        /// 根之下原生明确隐藏的单个装饰/资源仍会被尊重。
        /// </summary>
        private static bool VisibleUnderRoot(Transform root, Transform node)
        {
            if (root == null || node == null) return false;
            BoolChain.Clear();
            Transform cursor = node;
            for (int depth = 0; cursor != null && depth < 24; depth++)
            {
                if (cursor == root) return MapIconVisibility.Visible(BoolChain);
                BoolChain.Add(cursor.gameObject.activeSelf);
                cursor = cursor.parent;
            }
            return MapIconVisibility.Visible(BoolChain);
        }

        private static readonly MapIconPlanBoolChain BoolChain = new MapIconPlanBoolChain(16);

        private static void CollectNativeBoxes(RectTransform space, Transform root, List<MapIconBox> into, bool excludeOwn)
            => CollectNativeBoxes(space, root, into, excludeOwn, null);

        private static void CollectNativeBoxes(RectTransform space, Transform root, List<MapIconBox> into,
            bool excludeOwn, List<RectTransform> excluded)
        {
            if (root == null) return;
            try
            {
                RectTransform[] rects = root.GetComponentsInChildren<RectTransform>(true);
                if (rects == null) return;
                for (int i = 0; i < rects.Length; i++)
                {
                    RectTransform rect = rects[i];
                    if (rect == null) continue;
                    if (excludeOwn && IsUnderOwnHolder(rect.transform)) continue;
                    if (excluded != null && excluded.Contains(rect)) continue;   // r15：扩展自己的 banner 背景不算障碍
                    if (!VisibleUnderRoot(root, rect.transform)) continue;
                    Graphic graphic = rect.gameObject.GetComponent<Graphic>();
                    if (graphic == null || !graphic.enabled) continue;
                    if (TryLocalBox(space, rect, out MapIconBox box)) into.Add(box);
                }
            }
            catch (Exception e)
            {
                MapIconLog.Once("collect-" + e.GetType().Name, "collect native boxes failed: " + e.Message);
            }
        }

        private static bool IsUnderOwnHolder(Transform transform)
        {
            Transform cursor = transform;
            for (int depth = 0; cursor != null && depth < 12; depth++, cursor = cursor.parent)
            {
                if (ExtensionIslandMapPlan.IsSelfGeneratedNode(cursor.name)) return true;
            }
            return false;
        }

        private static int Fingerprint(int landIndex, bool overview, List<MapIconRequest> requests)
            => MapIconPlanFingerprint.Compute(landIndex, overview, requests);

        // ------------------------------------------------------------------ overview layout

        /// <summary>
        /// 总览布局入口（r11）：**回调只请求有界视口周期，不提交布局**。真实提交点在
        /// `MapTimelineMenu.Update` tick（两个不同 frame 的一致测量后）——同帧 11 个 UILand 回调不能
        /// 充当稳定证据。已提交且环境匹配时保持（视口变化由 tick 的 stamp 检测）。
        /// </summary>
        private static void EnsureOverviewLayout(UIMainMap map, MapTimelineMenuGreece menu)
        {
            try
            {
                RectTransform paper = map != null ? map.gameObject.GetComponent<RectTransform>() : null;
                if (paper == null) return;
                if (OverviewLayoutCommitted(map, paper)) return;
                if (_worldSuspended) return;   // r15：single1/挂起期间数据回调不请求/不重建 world 布局
                RequestViewportCycle(map, paper, menu);
            }
            catch (Exception e)
            {
                MapIconLog.Once("overview-" + e.GetType().Name, "overview layout request failed: " + e.Message);
            }
        }

        /// <summary>已提交布局且环境匹配：land 数 / 登记扩展实例身份 / 同一 paper / 对象存活。</summary>
        private static bool OverviewLayoutCommitted(UIMainMap map, RectTransform paper)
        {
            if (map == null || paper == null) return false;
            if (!_overviewApplied || _overviewPaper != paper) return false;
            if (!OverviewAlive() || Overview.Count == 0) return false;
            Il2CppReferenceArray<UILand> lands = map._lands;
            int landCount = lands == null ? 0 : lands.Length;
            return _overviewLandCount == landCount && _overviewExtensionLand == FindRegisteredExtension(map);
        }

        private sealed class ViewportCycle
        {
            internal UIMainMap Map;
            internal RectTransform Paper;
            internal int RequestedLandCount = -1;
            internal UILand RequestedExtension;
            internal int Attempts;
            internal int PendingFrame = -1;
            internal long PendingSignature = long.MinValue;
            internal bool Running;
            internal bool FailureLogged;
            internal bool PreparedExpansion;
            internal long Stamp = long.MinValue;
            internal int LastTickFrame = -1;
        }

        private static void RequestViewportCycle(UIMainMap map, RectTransform paper, MapTimelineMenuGreece menu)
        {
            ViewportCycle cycle = _viewportCycle;
            bool created = cycle == null || cycle.Map != map || cycle.Paper != paper;
            if (created)
            {
                cycle = new ViewportCycle { Map = map, Paper = paper };
                _viewportCycle = cycle;
                _worldPhysicalPaper = null;
                CollectMaskRects(paper);
            }
            Il2CppReferenceArray<UILand> lands = map._lands;
            int landCount = lands == null ? 0 : lands.Length;
            UILand extension = FindRegisteredExtension(map);
            bool environmentChanged = cycle.RequestedLandCount != landCount ||
                cycle.RequestedExtension != extension;
            if (!created && !environmentChanged) return;   // 同环境重复请求不重置有界周期
            cycle.RequestedLandCount = landCount;
            cycle.RequestedExtension = extension;
            ResetViewportCycle(cycle, ViewportStamp(paper, menu));
        }

        private static void ResetViewportCycle(ViewportCycle cycle, long stamp)
        {
            cycle.Attempts = 0;
            cycle.PendingFrame = -1;
            cycle.PendingSignature = long.MinValue;
            cycle.Running = true;
            cycle.FailureLogged = false;
            cycle.PreparedExpansion = false;
            cycle.Stamp = stamp;
        }

        /// <summary>
        /// world pending 显示门（**OnMenuTick 内部调用，无独立 Harmony 注入点**）：exact 当前 owner +
        /// ShowingWorld + 需要扩展几何（icons ON 或 registered/available）且**没有**已提交的有效布局时，
        /// 隐藏 exact 当前 _mainMap 子树（同帧 Update 内、渲染前 CanvasGroup.alpha=0），避免 native spring 把
        /// 未就绪的原始 world 滚入可见区一帧。已有提交布局 / single / 无需几何 / 非本 owner：不遮
        /// （迟到旧 sender 不动新 owner 的门）。自有有界超时：pending 从首次 hide 起计 WorldGateMaxFrames 帧，
        /// 超时 fail-open 还原并记录该失败 tuple（同 owner/map/campaign+viewport 不再 hide/retry 热循环）。
        /// </summary>
        private static void TickWorldPendingGate(MapTimelineMenuGreece greek)
        {
            try
            {
                if (greek == null) return;
                int state = -1;
                bool stateFault = false;
                try { state = (int)greek._openWorldMapState; } catch (Exception) { stateFault = true; }
                if (stateFault || state != MapOverviewPresentationPolicy.ShowingWorld)
                {
                    ReleaseWorldGate(greek);   // single/未知：详情与纸必须可见
                    return;
                }
                UIMainMap map = greek._mainMap;
                if (map == null || map.gameObject == null) { ReleaseWorldGate(greek); return; }
                RectTransform paper = map.gameObject.GetComponent<RectTransform>();
                if (paper == null) { ReleaseWorldGate(greek); return; }

                bool iconsEnabled = FeatureEnabled();
                bool registered = FindRegisteredExtension(map) != null;
                bool available = registered && IsExtensionAccessAvailable();
                if (!iconsEnabled && !(registered && available))
                {
                    ReleaseWorldGate(greek);   // 不需要扩展几何：不干预原生
                    return;
                }

                object token = ExtensionIslandMap.TryGetVisualOwnerToken();
                long stamp = ViewportStamp(paper, greek);
                // P1：canonical 换代检测必须在预算/超时**之前**——旧 scope 的计时器不得给新 scope 判超时。
                // token/menu/map/campaign 任一变化 ⇒ 旧门中性退休（只还原/销毁旧 scope 自有组）+ 新 scope 独立预算。
                if (_worldGateMenu != null &&
                    (!SameInstance(_worldGateMenu, greek) || !SameInstance(_worldGateMap, map) ||
                     !ReferenceEquals(_worldGateOwnerToken, token) ||
                     _worldGateCampaign != CampaignPointerOf()))
                {
                    RetireWorldGate();
                }
                if (OverviewLayoutCommitted(map, paper))
                {
                    // 已有有效已提交布局：native 滚动看到的也是 Mod 布局 → 不遮（并清失败 memo）
                    _worldGateStamp = stamp;
                    _worldGateFailed = null;
                    ReleaseWorldGate(greek);
                    return;
                }
                if (SameGateTuple(_worldGateFailed, token, greek, map, stamp))
                {
                    return;   // 同 owner/map/campaign + 同 viewport 已达失败界限：不再 hide/retry 热循环
                }
                int frame = Time.frameCount;
                // 自有有界超时：从**首次 pending** 起计（不等 measurement 的 Attempts），hidden 期间同样计时。
                if (_worldGateStartFrame < 0) _worldGateStartFrame = frame;
                if (frame - _worldGateStartFrame > WorldGateMaxFrames)
                {
                    _worldGateFailed = CaptureGateMemo(token, greek, map, stamp);
                    _worldGateStartFrame = -1;
                    ReleaseWorldGate(greek);
                    MapIconLog.Info("world pending gate timed out; native world restored (no permanent blank; " +
                        "retry only after owner/viewport change)");
                    return;
                }
                // 目标对象/组换代或组丢失：HideWorldGate 内部先把旧宿主归还中性并销毁自有组，再按新对象
                // 重建（这里 sender 是 exact 当前 owner，属合法接管）；同一对象复用则幂等复用/接管 owner。
                // 迟到旧 sender 的显式释放路径仍被 ReleaseWorldGate 的 owner 门挡住（不撤新组）。
                HideWorldGate(greek, map);
                _worldGateOwnerToken = token;
                _worldGateCampaign = CampaignPointerOf();
                _worldGateStamp = stamp;
            }
            catch (Exception e)
            {
                MapIconLog.Once("world-gate-" + e.GetType().Name, "world gate failed: " + e.Message);
                try { ReleaseWorldGate(greek); } catch (Exception) { }
            }
        }

        /// <summary>
        /// 自有 CanvasGroup alpha 门（宿主 = exact mainMap GameObject；**绝不** SetActive、**绝不**用/改
        /// 既有 foreign CanvasGroup）。组只在首次隐藏时 AddComponent 创建；任何读/建/写失败一律拒绝本门
        /// （保持原生可见，fail-open，不 partial）。
        /// </summary>
        private static void HideWorldGate(MapTimelineMenuGreece greek, UIMainMap map)
        {
            if (map == null || map.gameObject == null) return;
            GameObject go = map.gameObject;
            if (_worldGateGo != go)
            {
                ReleaseWorldGate(null);          // 旧宿主（若仍在）先归还中性；null = 本模块自己的换代路径
                DestroyOwnGateGroup();
                _worldGateGo = go;
            }
            if (_worldGateGroup == null)
            {
                _worldGateHidden = false;    // 组丢失（外部销毁/换代清理）：不是"已隐藏"状态，必须重建
                CanvasGroup existing = null;
                try { existing = go.GetComponent<CanvasGroup>(); }
                catch (Exception e)
                {
                    MapIconLog.Once("world-gate-read-" + e.GetType().Name,
                        "world gate skipped: mainMap CanvasGroup read failed: " + e.Message);
                    return;
                }
                if (existing != null)
                {
                    MapIconLog.Once("world-gate-foreign",
                        "world gate skipped: mainMap already has a foreign CanvasGroup (never borrowed/modified)");
                    return;
                }
                try
                {
                    _worldGateGroup = go.AddComponent<CanvasGroup>();
                }
                catch (Exception e)
                {
                    MapIconLog.Once("world-gate-create-" + e.GetType().Name,
                        "world gate skipped: own CanvasGroup create failed: " + e.Message);
                    _worldGateGroup = null;
                    return;
                }
                if (_worldGateGroup == null) return;
            }
            _worldGateMap = map;
            _worldGateMenu = greek;
            bool needsPress = !_worldGateHidden;
            if (!needsPress)
            {
                try { needsPress = _worldGateGroup.alpha != 0f; }   // native/外部把 alpha 写回：本帧再压制
                catch (Exception) { needsPress = false; }
            }
            if (needsPress)
            {
                try
                {
                    _worldGateGroup.alpha = 0f;
                    _worldGateGroup.interactable = false;
                    _worldGateGroup.blocksRaycasts = false;
                }
                catch (Exception e)
                {
                    MapIconLog.Once("world-gate-write-" + e.GetType().Name,
                        "world gate write failed: " + e.Message);
                    DestroyOwnGateGroup();
                    return;
                }
                _worldGateHidden = true;
            }
        }

        /// <summary>
        /// 还原（alpha=1 中性；绝不沿用 0）。sender 非 null 时必须与门 owner 身份一致（迟到/外部 sender
        /// 不撤新 owner 的门）；sender 为 null 仅限本模块自己的换代路径（旧宿主归还）。
        /// 不销毁组（组销毁只在 DestroyOwnGateGroup：OnDisable/Clear/宿主换代）。
        /// </summary>
        private static void ReleaseWorldGate(MapTimelineMenuGreece sender)
        {
            if (_worldGateGroup == null && !_worldGateHidden)
            {
                _worldGateStartFrame = -1;
                return;
            }
            if (sender != null && _worldGateMenu != null && !SameInstance(_worldGateMenu, sender))
            {
                return;   // 迟到/外部 sender：不撤当前 owner 的门
            }
            CanvasGroup group = _worldGateGroup;
            if (group != null)
            {
                try
                {
                    group.alpha = 1f;
                    group.interactable = true;
                    group.blocksRaycasts = true;
                }
                catch (Exception) { }
            }
            _worldGateHidden = false;
            _worldGateStartFrame = -1;
        }

        /// <summary>scope 换代（新 canonical token/menu/map/campaign）：旧门中性归还（alpha=1）并销毁
        /// **旧 scope 自有**组，清预算与 memo 绑定，让新 scope 从其首帧起拥有独立 pending 预算。
        /// 只可能由 TickWorldPendingGate（exact 当前 owner）调用。</summary>
        private static void RetireWorldGate()
        {
            if (_worldGateGroup != null)
            {
                try
                {
                    _worldGateGroup.alpha = 1f;
                    _worldGateGroup.interactable = true;
                    _worldGateGroup.blocksRaycasts = true;
                }
                catch (Exception) { }
            }
            DestroyOwnGateGroup();
        }

        /// <summary>exact owner 说再见（OnDisable/ClearLands/换代）：归还 alpha **并销毁自有组**（清的只有本模块
        /// 自己 AddComponent 的组）；迟到/外部 sender 绝不销毁新 owner 的组。</summary>
        private static void TeardownWorldGateFor(MapTimelineMenuGreece sender)
        {
            if (_worldGateGroup != null && _worldGateMenu != null && sender != null &&
                !SameInstance(_worldGateMenu, sender))
            {
                return;   // 迟到旧 sender：不撤新 owner 的门
            }
            ReleaseWorldGate(sender);
            DestroyOwnGateGroup();
        }

        /// <summary>销毁自有组（只可能是本模块 AddComponent 的）并清门状态；宿主已销毁时只清状态。</summary>
        private static void DestroyOwnGateGroup()
        {
            CanvasGroup group = _worldGateGroup;
            if (group != null)
            {
                try { UnityEngine.Object.Destroy(group); } catch (Exception) { }
            }
            _worldGateGroup = null;
            _worldGateGo = null;
            _worldGateMenu = null;
            _worldGateMap = null;
            _worldGateOwnerToken = null;
            _worldGateCampaign = IntPtr.Zero;
            _worldGateHidden = false;
            _worldGateStartFrame = -1;
        }

        /// <summary>门失败 memo：按 canonical owner token / menu / map / campaign 指针 + viewport stamp 绑定
        /// （不是全局 stamp）。同一 tuple 达到失败界限后不再 hide/retry；新 owner（新登记代际）或 viewport
        /// 变化即重新允许准备（A 超时不拖累同尺寸新 B）。</summary>
        private sealed class WorldGateMemo
        {
            internal object OwnerToken;
            internal IntPtr MenuPointer;
            internal IntPtr MapPointer;
            internal IntPtr CampaignPointer;
            internal long Stamp;
        }

        private static WorldGateMemo CaptureGateMemo(object token, MapTimelineMenuGreece menu, UIMainMap map,
            long stamp)
            => new WorldGateMemo
            {
                OwnerToken = token,
                MenuPointer = PointerOf(menu),
                MapPointer = PointerOf(map),
                CampaignPointer = CampaignPointerOf(),
                Stamp = stamp,
            };

        private static bool SameGateTuple(WorldGateMemo memo, object token, MapTimelineMenuGreece menu,
            UIMainMap map, long stamp)
        {
            if (memo == null) return false;
            return ReferenceEquals(memo.OwnerToken, token) &&
                memo.MenuPointer == PointerOf(menu) &&
                memo.MapPointer == PointerOf(map) &&
                memo.CampaignPointer == CampaignPointerOf() &&
                memo.Stamp == stamp;
        }

        private static IntPtr PointerOf(UnityEngine.Object obj)
        {
            try { return obj != null ? obj.Pointer : IntPtr.Zero; }
            catch (Exception) { return IntPtr.Zero; }
        }

        private static IntPtr CampaignPointerOf()
        {
            try
            {
                CampaignSaveData campaign = CampaignSaveData.current;
                return campaign != null ? campaign.Pointer : IntPtr.Zero;
            }
            catch (Exception) { return IntPtr.Zero; }
        }

        /// <summary>
        /// MapTimelineMenu.Update postfix（唯一新增入口）：真实跨帧 tick。
        /// - 每 Time.frameCount 至多推进一次（同帧多岛/多次调用不能推进稳定计数）；
        /// - exact Greek + 本 owned map + ShowingWorld。按展开并停止滚动后的坐标测量，
        ///   要求两个不同 frame 的一致测量才提交；
        /// - 稳定后只读 O(1) stamp（Screen/safeArea/canvas/paper/缓存 mask），变化才开新有界周期；
        /// - 首次也绝不提前成功。
        /// </summary>
        internal static void OnMenuTick(MapTimelineMenu menu)
        {
            try
            {
                if (menu == null) return;
                MapTimelineMenuGreece greek = menu.TryCast<MapTimelineMenuGreece>();
                if (greek == null) return;
                // r14：展示维护必须在所有 world 稳定/布局门之前（state1 应本帧恢复可见）。
                SyncOverviewPresentation(greek);

                // r15：world 几何维护（准备/版本/缓存/撤销）必须先过 exact 当前 ActiveMap caller 门。
                // 迟到/外部 sender：R14 Sync 已按 captured owner 自行处理；此处绝不撤新 owner 的 world 几何。
                MapTimelineMenu activeMap = null;
                bool activeFault = false;
                try
                {
                    Menu menuInst = Menu.Inst;
                    if (menuInst != null) activeMap = menuInst.ActiveMap;
                }
                catch (Exception) { activeFault = true; }
                if (activeFault || activeMap != greek) return;

                bool iconsEnabled = FeatureEnabled();
                if (!iconsEnabled)
                {
                    DestroyOverviewLandmarks(greek);
                    DestroyOverviewSeaDecors(greek);
                }

                // world pending 显示门（无独立注入点）：未提交布局前，同帧（渲染前）压制 native world 子树。
                TickWorldPendingGate(greek);
                if (_deferredReleases.Count > 0) DrainDeferredReleases(null);   // 只收菜单已死的遗留责任（有界）
                // fail-closed 保留身份的自愈：捕获的 exact menu 已死（确证 native death 语义）→ 有界重试归还，
                // 成功即解除接管门；存活 owner 仍等它自己的 exact 回调（A 的身份不被 B 顶掉）。
                for (int shoreSlot = 0; shoreSlot < ExtensionIslandMapPlan.SlotCount; shoreSlot++)
                {
                    MapTimelineMenuGreece capturedShoreMenu = _shoreMenus[shoreSlot];
                    if (_shoreTokens[shoreSlot] != null && capturedShoreMenu != null && capturedShoreMenu.gameObject == null)
                    {
                        ReleaseShoreState();
                        break;
                    }
                }

                int callerState = -1;
                bool callerStateFault = false;
                try { callerState = (int)greek._openWorldMapState; }
                catch (Exception) { callerStateFault = true; }
                if (callerStateFault || callerState != MapOverviewPresentationPolicy.ShowingWorld)
                {
                    // state1/未知：同帧撤 world override（仅 overview 几何/槽/提交标记；详情与 R14 组不动）。
                    // R4：必须传 exact 当前 greek，只回收属于它的 overview 槽/几何，绝不无差别全量 clear。
                    SuspendWorldGeometry(greek);
                    return;
                }

                UIMainMap map = greek._mainMap;
                if (map == null) return;
                RectTransform paper = map.gameObject.GetComponent<RectTransform>();
                if (paper == null) return;

                int frame = Time.frameCount;
                ViewportCycle cycle = _viewportCycle;
                if (cycle != null)
                {
                    if (cycle.LastTickFrame == frame) return;               // 同帧去重
                    if (cycle.Map != map || cycle.Paper != paper) cycle = null;   // 换 map/paper：丢弃旧周期
                }

                // 几何是否需要（与 r9 决策一致）：icons ON；或 OFF 但 exact 注册 + 可用（恢复/返航）。
                bool registered = FindRegisteredExtension(map) != null;
                bool available = registered && IsExtensionAccessAvailable();
                if (!iconsEnabled && !(registered && available))
                {
                    if (_overviewApplied) Teardown(greek);
                    if (cycle != null) { cycle.Running = false; cycle.LastTickFrame = frame; }
                    return;   // 关闭且不需要：不创建周期（避免常驻空转/分配）
                }

                if (cycle == null)
                {
                    RequestViewportCycle(map, paper, greek);
                    cycle = _viewportCycle;
                    if (cycle == null) return;
                }
                cycle.LastTickFrame = frame;

                bool committed = OverviewLayoutCommitted(map, paper);
                long stamp = ViewportStamp(paper, greek);
                if (committed)
                {
                    if (cycle.Running) { /* 变化后的复测周期进行中 */ }
                    else if (stamp != cycle.Stamp)
                    {
                        ResetViewportCycle(cycle, stamp);   // 视口变化 → 新有界周期
                    }
                    else
                    {
                        return;                              // 稳定：O(1) 后无操作
                    }
                }
                else
                {
                    if (!cycle.Running)
                    {
                        bool sameStamp = cycle.Stamp == stamp;
                        if (cycle.Attempts > 0 && sameStamp) return;   // 有界失败后放弃，直到 stamp 变化
                        ResetViewportCycle(cycle, stamp);
                    }
                }
                if (!cycle.Running) return;
                AdvanceViewportCycle(cycle, map, greek, paper);
            }
            catch (Exception e)
            {
                MapIconLog.Once("tick-" + e.GetType().Name, "menu tick failed: " + e.Message);
            }
        }

        /// <summary>推进一次（每帧至多一次）：准备扩张（首测前）→ 测量 → 跨帧一致才提交；失败有界。</summary>
        private static void AdvanceViewportCycle(ViewportCycle cycle, UIMainMap map, MapTimelineMenuGreece menu,
            RectTransform paper)
        {
            if (!cycle.PreparedExpansion)
            {
                if (!OverviewLayoutCommitted(map, paper))
                {
                    // 测量与应用必须同一坐标系：先做可逆扩张准备（无已提交布局时才做），再测量。
                    RestoreExpansion();
                    RestoreOverview();
                    ExpandPaper(paper, IsMenuAnimating(menu));
                }
                cycle.PreparedExpansion = true;
            }

            if (cycle.Attempts >= MapViewportPolicy.MaxProbeFrames)
            {
                cycle.Running = false;
                if (!cycle.FailureLogged)
                {
                    cycle.FailureLogged = true;
                    MapIconLog.Info("viewport cycle stopped after " + cycle.Attempts + " attempts; keeping " +
                        (_overviewApplied ? "verified layout" : "native geometry") + " (retry on viewport change)");
                }
                if (!_overviewApplied)
                {
                    RestoreExpansion();
                    RestoreOverview();
                }
                return;
            }

            cycle.Attempts++;
            RectTransform measureReference = ResolvePhysicalPaper(paper);
            VisibleMeasurement measurement = MeasureVisiblePaper(paper, measureReference, menu);
            if (!measurement.Success)
            {
                if (!cycle.FailureLogged)
                {
                    cycle.FailureLogged = true;
                    MapIconLog.Info("viewport measure pending reason=" + measurement.Reason +
                        " attempt=" + cycle.Attempts + " applied=" + _overviewApplied +
                        "; previous layout kept (no full-paper fallback)");
                }
                return;
            }

            long signature = ViewportSignature(measurement.Rect, paper.rect.width, paper.rect.height);
            MapOverviewCache.Action action = MapOverviewCache.Decide(_overviewApplied, signature,
                _overviewAppliedSignature, cycle.PendingSignature, Time.frameCount, cycle.PendingFrame);
            if (action == MapOverviewCache.Action.Keep)
            {
                cycle.Running = false;
                return;
            }
            if (action == MapOverviewCache.Action.Defer)
            {
                cycle.PendingFrame = Time.frameCount;
                cycle.PendingSignature = signature;
                return;
            }
            bool committed = CommitOverviewLayout(map, menu, paper, measurement.Rect, signature);
            if (committed)
            {
                cycle.Stamp = ViewportStamp(paper, menu);
                cycle.Running = false;
            }
            else
            {
                // 失败：保持 Running（有界 attemptLimit 或新 stamp 变化才关），下一次尝试重新准备/测量；
                // 不刷 native/不写成功签名。上限到达时由本函数顶部的 fail-closed 归还准备几何。
                cycle.PreparedExpansion = false;
            }
        }

        private static void InvalidateOverviewViews()
        {
            // 反向遍历：legacy 账目在清账后直接移除（不再属于本功能 scope）；已捕获扩展 view 保留，
            // 由随后的 native focused-reign 刷新在其上重建（R3 合同）。
            for (int i = Views.Count - 1; i >= 0; i--)
            {
                MapMountIconView view = Views[i];
                if (view == null || !view.Overview) continue;
                view.Fingerprint = int.MinValue;
                view.FailedFingerprint = int.MinValue;
                view.LayoutVersion = -1;
                DestroyHolder(view);
                ReturnSuppression(view);   // R2-3/issue-156：提交时只归还已捕获扩展的原生槽，legacy 只清账
                if (!view.CapturedExtension) Views.RemoveAt(i);
            }
        }

        /// <summary>
        /// 几何提交后的**一次有界 native overview 刷新**（R3 合同）：按此刻 exact menu.focusedReign 取当前
        /// 浏览 reign（0=currentReign；&gt;0=previousReigns[Count-focus]；&lt;0/越界/null 拒绝，绝不回退
        /// currentReign），复查 owner/campaign/focus 未换代后当次同步 `map.UpdateLandIcons(reign)`，复用既有
        /// OnLandUpdated/Rebuild 全量重建。重入门 + 每几何至多一次（失败不无限重试）；不缓存 ReignInfo 代理；
        /// 异常/无效 focus 记录准确原因并保留原生 fallback。
        /// </summary>
        private static void TryNativeRefreshOverview(UIMainMap map, MapTimelineMenuGreece menu)
        {
            if (_nativeRefreshActive) return;   // 同步重入（11 个 UILand 回调期间）只允许一次
            if (_nativeRefreshAttemptedVersion == _overviewGeometryVersion) return;   // 每几何一次，不无限重试
            _nativeRefreshAttemptedVersion = _overviewGeometryVersion;
            _nativeRefreshActive = true;        // 消费标记在调用前（防 postfix 再触发刷新）
            try
            {
                if (map == null || menu == null || menu._mainMap != map)
                {
                    MapIconLog.Info("native overview refresh skipped: owner/map mismatch");
                    return;
                }
                int focus = menu.focusedReign;
                CampaignSaveData campaign = CampaignSaveData.current;
                if (campaign == null || focus < 0)
                {
                    MapIconLog.Info("native overview refresh skipped: campaign/focus invalid focus=" + focus +
                        " (no currentReign fallback)");
                    return;
                }
                CampaignSaveData.ReignInfo reign;
                if (focus == 0)
                {
                    reign = campaign.currentReign;
                }
                else
                {
                    Il2CppSystem.Collections.Generic.List<CampaignSaveData.ReignInfo> previous = null;
                    try { previous = campaign.previousReigns; } catch (Exception) { }
                    if (previous == null)
                    {
                        MapIconLog.Info("native overview refresh skipped: no previousReigns for focus=" + focus);
                        return;
                    }
                    int previousCount = 0;
                    try { previousCount = previous.Count; } catch (Exception) { }
                    if (!MapOverviewRefresh.TryResolvePreviousIndex(focus, previousCount, out int previousIndex) ||
                        previousIndex == MapOverviewRefresh.CurrentReign)
                    {
                        MapIconLog.Info("native overview refresh skipped: focus=" + focus +
                            " out of previousReigns count=" + previousCount + " (no fallback)");
                        return;
                    }
                    reign = previous[previousIndex];
                }
#if !MONO
                if (reign == null)
                {
                    MapIconLog.Info("native overview refresh skipped: null reign focus=" + focus);
                    return;
                }
#endif
                // 当次复查：owner/campaign/focus 未换代，然后同步立即调用；ReignInfo 用完即弃。
                if (menu._mainMap != map || !SameIl2CppObject(CampaignSaveData.current, campaign) ||
                    menu.focusedReign != focus)
                {
                    MapIconLog.Info("native overview refresh skipped: context changed before call");
                    return;
                }
                Il2CppReferenceArray<UILand> lands = map._lands;
                Il2CppReferenceArray<UIMainMapLand> mainMapLands = map._mainMapLands;
                if (lands == null || mainMapLands == null || lands.Length < mainMapLands.Length)
                {
                    MapIconLog.Info("native overview refresh skipped: land arrays incomplete");
                    return;
                }
                map.UpdateLandIcons(reign);
                MapIconLog.Info("native overview refresh ok focus=" + focus + " lands=" + mainMapLands.Length);
            }
            catch (Exception e)
            {
                MapIconLog.Info("native overview refresh failed: " + e.GetType().Name + " " + e.Message +
                    " (native fallback kept, no retry for this geometry)");
            }
            finally
            {
                _nativeRefreshActive = false;
            }
        }

        /// <summary>il2cpp 对象同一性（wrapper 可能每次重建；按 pointer 比较）。</summary>
        private static bool SameIl2CppObject(Il2CppObjectBase a, Il2CppObjectBase b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            try { return a.Pointer == b.Pointer; } catch (Exception) { return false; }
        }

        /// <summary>
        /// 几何提交（仅在 tick 的两个跨帧一致测量后调用）：RestoreExpansion/RestoreOverview → ExpandPaper →
        /// 扩张后签名自检 → 从冻结原始值绝对重算（统一倍率 + 整体平移装入已验证有效矩形 + 底部扩展带）→
        /// 使全部 overview view 失效（销毁旧 holder 并**归还原生槽**）→ **一次**有界 native focused-reign 刷新
        /// （`TryNativeRefreshOverview`）重建；detail 不受影响。
        /// </summary>
        /// <summary>
        /// 双扩展岛统一 frame 规划：以当次 native 普通 cluster 的**实际测量 art 尺寸**为参考比例，
        /// 扩展岛共用同一 scale、互不重叠且都在 band（paper/mask 可视域）内；返回值按下标对应 tuple
        /// （0=A physical11、1=B physical13）。放不下直接 false（不扩 reserve/paper、不 clamp、不 retry）；
        /// 单扩展岛保持原居中 band 规划（兼容路径）。
        /// </summary>
        private static bool TryGetExtensionAspect(List<OverviewEntry> entries, out float aspect)
        {
            aspect = 0f;
            float width = 0f, height = 0f;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!MapExtensionIslandArt.TryEnsure(ArtworkLand(entries[i].LandIndex))) return false;
                Sprite shore = MapExtensionIslandArt.ShoreFor(ArtworkLand(entries[i].LandIndex));
                if (shore == null) return false;
                if (i == 0) { width = shore.rect.width; height = shore.rect.height; }
                else if (shore.rect.width != width || shore.rect.height != height) return false;
            }
            if (!(width > 0f) || !(height > 0f)) return false;
            aspect = width / height;
            return true;
        }

        private static bool TryPlanExtensionFrames(List<OverviewEntry> extensionEntries, in MapIconBox band,
            float appliedScale, out MapIconBox[] frames)
        {
            frames = new MapIconBox[ExtensionIslandMapPlan.SlotCount];
            if (extensionEntries.Count == 0) return true;
            if (!TryGetExtensionAspect(extensionEntries, out float aspect)) return false;
            if (!(appliedScale > 0f)) return false;   // native 未成功 fit：不猜比例（fail-closed）
            // 参考尺寸：native 普通 cluster 的 1x art × 自身原始 scale × **共同 uniformScale** = fit 后实际
            // paper 呈现 bbox（不是 raw prefab 尺寸；否则 normal 缩 0.6 时扩展岛会反而大 67%）。
            float nativeWidth = 0f;
            float nativeHeight = 0f;
            for (int i = 0; i < Overview.Count; i++)
            {
                OverviewEntry entry = Overview[i];
                if (entry == null || entry.IsExtension) continue;
                float w = MountIslandOverviewLayout.NormalizeBaseSize(entry.Input.ArtW1 * Mathf.Abs(entry.Input.OrigScaleX), appliedScale);
                float h = MountIslandOverviewLayout.NormalizeBaseSize(entry.Input.ArtH1 * Mathf.Abs(entry.Input.OrigScaleY), appliedScale);
                if (w > nativeWidth) nativeWidth = w;
                if (h > nativeHeight) nativeHeight = h;
            }
            if (!(nativeWidth > 0f) || !(nativeHeight > 0f)) return false;   // 参考读不到：fail-closed，不猜尺寸
            if (!MountIslandOverviewLayout.TryBaseInAspect(nativeWidth, nativeHeight, aspect,
                    out float baseWidth, out float baseHeight))
            {
                return false;
            }
            var row = new MountIslandFrame[ExtensionIslandMapPlan.SlotCount];
            if (!MountIslandOverviewLayout.TryPlanRowFrames(CompactFrame(band), baseWidth, baseHeight,
                    ExtensionIslandMapPlan.SlotCount, row, out _)) return false;

            // 固定按物理岛号留槽，隐藏的岛不改变其他岛的位置和比例。
            for (int i = 0; i < extensionEntries.Count; i++)
            {
                int slot = SlotIndexOfLand(extensionEntries[i].LandIndex);
                if (slot < 0) return false;
                frames[slot] = IconFrame(row[slot]);
            }
            return true;
        }

        private static MountIslandFrame CompactFrame(in MapIconBox box)
            => new MountIslandFrame(box.X0, box.Y0, box.X1, box.Y1);

        private static MapIconBox IconFrame(in MountIslandFrame box)
            => new MapIconBox(box.X0, box.Y0, box.X1, box.Y1);

        private static bool CompactFinite(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool CompactValid(in MountIslandFrame box)
            => CompactFinite(box.X0) && CompactFinite(box.Y0) && CompactFinite(box.X1)
                && CompactFinite(box.Y1) && box.IsValid;

        private static void AddCompactBox(ref MountIslandFrame union, ref bool any, in MountIslandFrame box)
        {
            union = any ? new MountIslandFrame(Math.Min(union.X0, box.X0), Math.Min(union.Y0, box.Y0),
                Math.Max(union.X1, box.X1), Math.Max(union.Y1, box.Y1)) : box;
            any = true;
        }

        // Unlike resource collision collection, this includes inactive/disabled potential state.
        // A failed read never becomes a partially populated successful union.
        private static bool TryCompactGraphics(RectTransform paper, Transform root,
            List<RectTransform> excluded, Transform excludedBranch,
            out MountIslandFrame union, out bool any)
        {
            union = default; any = false;
            try
            {
                if (paper == null || root == null) return false;
                RectTransform[] rects = root.GetComponentsInChildren<RectTransform>(true);
                if (rects == null || rects.Length > 512) return false;
                for (int i = 0; i < rects.Length; i++)
                {
                    RectTransform rect = rects[i];
                    if (rect == null) return false;
                    if (IsUnderOwnHolder(rect.transform) || (excluded != null && excluded.Contains(rect))) continue;
                    if (excludedBranch != null)
                    {
                        Ancestry relation = CheckAncestry(rect.transform, excludedBranch, 24);
                        if (relation == Ancestry.Unknown) return false;
                        if (relation == Ancestry.Under) continue;
                    }
                    if (rect.GetComponent<Graphic>() == null) continue;
                    if (!TryLocalBox(paper, rect, out MapIconBox measured)) return false;
                    MountIslandFrame box = CompactFrame(measured);
                    if (!CompactValid(box)) return false;
                    AddCompactBox(ref union, ref any, box);
                }
                return true;
            }
            catch (Exception) { union = default; any = false; return false; }
        }

        private static bool CompactCenteredRoot(RectTransform root, RectTransform paper, bool centeredPivot = true)
        {
            if (root == null || paper == null || root.parent != paper.transform) return false;
            Vector2 a = root.anchorMin, b = root.anchorMax, p = root.pivot;
            Vector3 s = root.localScale;
            Vector2 pos = root.anchoredPosition;
            return Math.Abs(a.x - 0.5f) < 0.001f && Math.Abs(a.y - 0.5f) < 0.001f
                && Math.Abs(b.x - 0.5f) < 0.001f && Math.Abs(b.y - 0.5f) < 0.001f
                && CompactFinite(p.x) && CompactFinite(p.y)
                && (!centeredPivot || (Math.Abs(p.x - 0.5f) < 0.001f && Math.Abs(p.y - 0.5f) < 0.001f))
                && CompactFinite(s.x) && CompactFinite(s.y) && CompactFinite(s.z)
                && s.x > 0f && s.y > 0f && CompactFinite(pos.x) && CompactFinite(pos.y);
        }

        private static bool CompactAnimationFree(Transform root)
        {
            // Opaque controllers are not assumed to animate only sprites. New decoration writes
            // are refused; existing native land animation remains under its original root.
            Animator[] animators = root.GetComponentsInChildren<Animator>(true);
            Animation[] animations = root.GetComponentsInChildren<Animation>(true);
            return animators != null && animations != null && animators.Length == 0 && animations.Length == 0;
        }

        private static bool TryCompactState(RectTransform paper, OverviewEntry entry,
            out MountIslandFrame state, out bool any)
            => TryCompactState(paper, entry, out state, out any, out _);

        private static bool TryCompactState(RectTransform paper, OverviewEntry entry,
            out MountIslandFrame state, out bool any, out MountIslandFrame absolute)
        {
            state = default; any = false; absolute = default;
            try
            {
                if (entry == null || !CompactCenteredRoot(entry.Rect, paper)) return false;
                RectTransform art = FindArtTransform(entry.Cluster);
                RectTransform outline = FindNamedDescendant(entry.Cluster.transform, "Land Outline", 4);
                RectTransform button = FindOverviewButtonRect(entry.Cluster);
                if (art == null || outline == null) return false;
                var excluded = new List<RectTransform>(3) { art, outline };
                if (button != null) excluded.Add(button);
                Transform bespoke = entry.Cluster.transform.Find("Map Icons/Bespoke");
                if (!TryCompactGraphics(paper, entry.Cluster.transform, excluded, bespoke,
                        out absolute, out any)) return false;
                if (!any) return true;
                if (!TryLocalBox(paper, entry.Rect, out MapIconBox rootBox)) return false;
                float cx = (rootBox.X0 + rootBox.X1) * 0.5f;
                float cy = (rootBox.Y0 + rootBox.Y1) * 0.5f;
                state = new MountIslandFrame(absolute.X0 - cx, absolute.Y0 - cy, absolute.X1 - cx, absolute.Y1 - cy);
                return CompactValid(state); // fixed paper dimensions/offset; no division by scale
            }
            catch (Exception) { state = default; any = false; absolute = default; return false; }
        }

        private static CompactAdmission PrepareCompact(UIMainMap map, RectTransform paper,
            List<OverviewEntry> natives, List<OverviewEntry> extensions,
            in MapIconBox visible, float buttonBand, out CompactGeometry result)
        {
            result = null;
            if (extensions.Count == 0) return CompactAdmission.Legacy;
            string reason = "native-shape";
            bool abort = false;
            try
            {
                if (natives.Count != NativeUiCount()) return CompactAdmission.Legacy;
                var candidate = new CompactGeometry();
                bool nativeAny = false;
                float width = 0f, height = 0f;
                for (int i = 0; i < natives.Count; i++)
                {
                    OverviewEntry entry = natives[i];
                    reason = "native-root-" + entry.LandIndex;
                    if (!CompactCenteredRoot(entry.Rect, paper)
                        || !TryCompactGraphics(paper, entry.Rect, null, null, out var bounds, out bool found)
                        || !found) return CompactAdmission.Legacy;
                    candidate.Roots.Add(new CompactRoot { Rect = entry.Rect, Land = entry,
                        Scale = entry.LocalScale, Position = entry.AnchoredPosition, Graphics = bounds });
                    AddCompactBox(ref candidate.Native, ref nativeAny, bounds);
                    width = Math.Max(width, entry.Input.ArtW1 * Math.Abs(entry.Input.OrigScaleX));
                    height = Math.Max(height, entry.Input.ArtH1 * Math.Abs(entry.Input.OrigScaleY));
                }
                reason = "map-animation";
                if (paper.GetComponent<Animator>() != null || paper.GetComponent<Animation>() != null)
                    return CompactAdmission.Legacy;
                string[] names = ExtensionIslandRuntime.CurrentBiomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex
                    ? Array.Empty<string>()
                    : new[] { "map_icon_whale_tail_greece", "map_icon_tentacles_greece",
                        "map_icon_rocks_greece", "map_icon_mermaid_tail_greece" };
                for (int i = 0; i < names.Length; i++)
                {
                    reason = "deco-" + names[i];
                    Transform child = paper.transform.Find(names[i]);
                    RectTransform rect = child != null ? child.GetComponent<RectTransform>() : null;
                    // Native decorations have centered anchors but a bottom pivot (.5,0).
                    // AnchoredPosition denotes that pivot; the same affine applies without editing it.
                    if (!CompactCenteredRoot(rect, paper, false) || !CompactAnimationFree(rect)
                        || !TryCompactGraphics(paper, rect, null, null, out var bounds, out bool found)
                        || !found) return CompactAdmission.Legacy;
                    candidate.Roots.Add(new CompactRoot { Rect = rect, Scale = rect.localScale,
                        Position = rect.anchoredPosition, Graphics = bounds });
                    AddCompactBox(ref candidate.Native, ref nativeAny, bounds);
                }
                bool hasState = false;
                MountIslandFrame state = default;
                abort = true;
                for (int i = 0; i < extensions.Count; i++)
                {
                    int slot = SlotIndexOfLand(extensions[i].LandIndex);
                    reason = "state-" + extensions[i].LandIndex;
                    if (slot < 0 || !TryCompactState(paper, extensions[i], out var one, out bool found))
                        return CompactAdmission.Abort;
                    candidate.States[slot] = one;
                    candidate.HasState[slot] = found;
                    if (found) AddCompactBox(ref state, ref hasState, one);
                }
                abort = false;
                reason = "numeric-plan";
                if (!TryGetExtensionAspect(extensions, out float aspect)) return CompactAdmission.Abort;
                if (ExtensionIslandRuntime.CurrentBiomeIndex == MountIslandSplitPolicy.EgyptBiomeIndex)
                {
                    Span<MountIslandFrame> nativeBoxes = stackalloc MountIslandFrame[natives.Count];
                    for (int i = 0; i < nativeBoxes.Length; i++) nativeBoxes[i] = candidate.Roots[i].Graphics;
                    if (!MountIslandCompactLayout.TryPlanEgyptArc(CompactFrame(visible), buttonBand, nativeBoxes,
                        candidate.Native, width, aspect, hasState, state, out candidate.Upper, out candidate.Band,
                        candidate.Frames, out candidate.Scale)) return CompactAdmission.Legacy;
                }
                else if (!MountIslandOverviewLayout.TryBaseInAspect(width, height, aspect,
                        out float baseWidth, out float baseHeight)
                    || !MountIslandCompactLayout.TryPlanRow(CompactFrame(visible), buttonBand, candidate.Native,
                        baseWidth, baseHeight, hasState, state, ExtensionIslandMapPlan.SlotCount,
                        out candidate.Upper, out candidate.Band, candidate.Frames, out candidate.Scale))
                    return CompactAdmission.Legacy;
                result = candidate;
                return CompactAdmission.Ready;
            }
            catch (Exception e)
            {
                reason += "-" + e.GetType().Name;
                return abort ? CompactAdmission.Abort : CompactAdmission.Legacy;
            }
            finally
            {
                if (result == null)
                    MapIconLog.Once("compact-" + map.Pointer + "-" + reason,
                        "compact overview not admitted: " + reason +
                        (abort ? "; whole commit aborted (state unknown)" : "; retaining complete legacy layout"));
            }
        }

        private static bool ApplyCompactRoots(CompactGeometry geometry, RectTransform paper)
        {
            try
            {
                for (int i = 0; i < geometry.Roots.Count; i++)
                {
                    CompactRoot root = geometry.Roots[i];
                    if (!CompactCenteredRoot(root.Rect, paper, root.Land != null)
                        || !MountIslandCompactLayout.TryTransformPoint(geometry.Native, geometry.Upper,
                            geometry.Scale, root.Position.x + paper.rect.width * 0.5f,
                            root.Position.y + paper.rect.height * 0.5f, out float x, out float y)) return false;
                    var target = new MapOverviewClusterTarget(x - paper.rect.width * 0.5f,
                        y - paper.rect.height * 0.5f, root.Scale.x * geometry.Scale,
                        root.Scale.y * geometry.Scale, root.Scale.z);
                    if (root.Land != null) ApplyTarget(root.Land, target);
                    else
                    {
                        Snapshot(root.Rect); // same Expanded restore responsibility; never an OverviewEntry
                        root.Rect.anchoredPosition = new Vector2(target.X, target.Y);
                        root.Rect.localScale = new Vector3(target.ScaleX, target.ScaleY, target.ScaleZ);
                    }
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        private static bool CompactNear(in MountIslandFrame a, in MountIslandFrame b)
            => Math.Abs(a.X0 - b.X0) < 0.03f && Math.Abs(a.Y0 - b.Y0) < 0.03f
                && Math.Abs(a.X1 - b.X1) < 0.03f && Math.Abs(a.Y1 - b.Y1) < 0.03f;

        private static bool CompactElementMatches(RectTransform paper, RectTransform element,
            in MountIslandFrame expected, in MountIslandFrame band)
            => element != null && TryLocalBox(paper, element, out MapIconBox box)
                && CompactNear(CompactFrame(box), expected) && CompactFrame(box).IsInside(band);

        private static bool VerifyCompact(CompactGeometry geometry, RectTransform paper,
            List<OverviewEntry> extensions)
        {
            try
            {
                for (int i = 0; i < geometry.Roots.Count; i++)
                {
                    CompactRoot root = geometry.Roots[i];
                    if (!CompactCenteredRoot(root.Rect, paper, root.Land != null)
                        || !TryCompactGraphics(paper, root.Rect, null, null, out var actual, out bool found)
                        || !found || !MountIslandCompactLayout.TryTransformFrame(geometry.Native, geometry.Upper,
                            geometry.Scale, root.Graphics, out var expected)
                        || !CompactNear(actual, expected) || !actual.IsInside(geometry.Upper)) return false;
                }
                var envelopes = new MountIslandFrame[ExtensionIslandMapPlan.SlotCount];
                var seen = new bool[ExtensionIslandMapPlan.SlotCount];
                for (int i = 0; i < extensions.Count; i++)
                {
                    OverviewEntry entry = extensions[i];
                    int slot = SlotIndexOfLand(entry.LandIndex);
                    if (slot < 0 || seen[slot]) return false;
                    MountIslandFrame expected = geometry.Frames[slot];
                    MountIslandFrame actual = CompactFrame(entry.TargetArtBox);
                    RectTransform art = FindArtTransform(entry.Cluster);
                    RectTransform outline = FindNamedDescendant(entry.Cluster.transform, "Land Outline", 4);
                    RectTransform button = FindOverviewButtonRect(entry.Cluster);
                    if (button != null && CheckAncestry(button, art, 8) == Ancestry.Under) button = null;
                    if (!CompactElementMatches(paper, art, expected, geometry.Band)
                        || !CompactElementMatches(paper, outline, expected, geometry.Band)
                        || (button != null && !CompactElementMatches(paper, button, expected, geometry.Band))
                        || !TryLocalBox(paper, entry.Rect, out MapIconBox rootBox)
                        || Math.Abs((rootBox.X0 + rootBox.X1 - expected.X0 - expected.X1) * 0.5f) >= 0.03f
                        || Math.Abs((rootBox.Y0 + rootBox.Y1 - expected.Y0 - expected.Y1) * 0.5f) >= 0.03f)
                        return false;
                    if (!CompactNear(actual, expected) || !actual.IsInside(geometry.Band)
                        || !TryCompactState(paper, entry, out var state, out bool found, out var absoluteState)
                        || found != geometry.HasState[slot]
                        || (found && !CompactNear(state, geometry.States[slot]))) return false;
                    bool any = true;
                    if (found)
                        AddCompactBox(ref actual, ref any, absoluteState);
                    if (!actual.IsInside(geometry.Band)) return false;
                    envelopes[slot] = actual; seen[slot] = true;
                }
                int previous = -1;
                for (int slot = 0; slot < seen.Length; slot++)
                {
                    if (!seen[slot]) continue;
                    if (previous >= 0 && envelopes[slot].X0 - envelopes[previous].X1
                        < MountIslandCompactLayout.PairGap - 0.03f) return false;
                    previous = slot;
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        private static bool CommitOverviewLayout(UIMainMap map, MapTimelineMenuGreece menu, RectTransform paper,
            in MapIconBox verifiedRect, long verifiedSignature)
        {
            try
            {
                Il2CppReferenceArray<UILand> lands = map._lands;
                int landCount = lands == null ? 0 : lands.Length;
                UILand recognizedExtension = FindRegisteredExtension(map);

                RestoreExpansion();
                RestoreOverview();

                ExpandPaper(paper, IsMenuAnimating(menu));
                if (landCount == 0) return false;

                float paperW = paper.rect.width;
                float paperH = paper.rect.height;
                float buttonBand = OverviewButtonBandPx;
                // V1：提交前自检——扩张后的坐标系必须与测量时一致（同签名 + UI 阈值），否则不提交，
                // 由有界周期下一帧按新状态重测（不把失败写成"已应用全纸"）。
                long postSignature = ViewportSignature(verifiedRect, paperW, paperH);
                if (postSignature != verifiedSignature || !MapViewportPolicy.AcceptPaperRect(verifiedRect))
                {
                    MapIconLog.Info("viewport commit skipped: post-expansion signature mismatch");
                    return false;
                }
                MapIconBox visiblePaper = verifiedRect;

                var nativeInputs = new List<MapOverviewClusterInput>(MapOverviewLayout.NativeUiClusterCount);
                var nativeEntries = new List<OverviewEntry>(MapOverviewLayout.NativeUiClusterCount);
                var extensionInputs = new List<MapOverviewClusterInput>(ExtensionIslandMapPlan.SlotCount);
                var extensionEntries = new List<OverviewEntry>(ExtensionIslandMapPlan.SlotCount);

                for (int i = 0; i < landCount; i++)
                {
                    UILand cluster = lands[i];
                    if (cluster == null) continue;
                    // 只有登记桥确证的扩展实例才进底部带；未登记 extra 完全不参与布局/绘制（不猜、不画 fake）。
                    if (!TryResolveClusterLandIndex(cluster, i, out int clusterLandIndex)) continue;
                    bool isExtension = TryGetRegisteredExtensionIndex(cluster, out _);
                    RectTransform rect = cluster.gameObject.GetComponent<RectTransform>();
                    if (rect == null) continue;
                    RectTransform art = FindArtTransform(cluster);
                    if (art == null) continue;
                    if (!TryLocalBox(paper, art, out MapIconBox artBox)) continue;

                    float absScale = Mathf.Abs(rect.localScale.x);
                    if (absScale <= 0.0001f) absScale = 1f;
                    Vector2 clusterPos = new Vector2(rect.anchoredPosition.x + paperW * 0.5f,
                                                     rect.anchoredPosition.y + paperH * 0.5f);
                    Vector2 artCenter = new Vector2((artBox.X0 + artBox.X1) * 0.5f, (artBox.Y0 + artBox.Y1) * 0.5f);
                    float artW1 = artBox.Width / absScale;
                    float artH1 = artBox.Height / absScale;
                    float offX1 = (artCenter.x - clusterPos.x) / absScale;
                    float offY1 = (artCenter.y - clusterPos.y) / absScale;

                    var entry = new OverviewEntry
                    {
                        Cluster = cluster,
                        Rect = rect,
                        AnchoredPosition = rect.anchoredPosition,
                        LocalScale = rect.localScale,
                        LandIndex = clusterLandIndex,
                        IsExtension = isExtension,
                        Input = new MapOverviewClusterInput(rect.anchoredPosition.x, rect.anchoredPosition.y,
                            rect.localScale.x, rect.localScale.y, rect.localScale.z,
                            artW1, artH1, offX1, offY1),
                    };
                    if (entry.IsExtension) { extensionEntries.Add(entry); extensionInputs.Add(entry.Input); }
                    else { nativeEntries.Add(entry); nativeInputs.Add(entry.Input); }
                    Overview.Add(entry);
                }
                if (Overview.Count == 0) return false;

                // Compact uses complete graphic/state envelopes, not the old large-shore reserve.
                // Unknown native decoration ownership retains the complete legacy path; unknown
                // extension state aborts the transaction rather than becoming an empty envelope.
                CompactAdmission admission = PrepareCompact(map, paper, nativeEntries, extensionEntries,
                    visiblePaper, buttonBand, out CompactGeometry compact);
                if (admission == CompactAdmission.Abort)
                {
                    FailExtensionCommit();
                    return false;
                }
                bool useCompact = admission == CompactAdmission.Ready;
                MapIconBox upperArea, bandArea;
                float uniformScale = 1f;
                var targets = new List<MapOverviewClusterTarget>(nativeInputs.Count);
                bool planned;
                if (useCompact)
                {
                    upperArea = IconFrame(compact.Upper);
                    bandArea = IconFrame(compact.Band);
                    uniformScale = compact.Scale;
                    if (!ApplyCompactRoots(compact, paper))
                    {
                        FailExtensionCommit();
                        MapIconLog.Once("compact-root-write-" + map.Pointer,
                            "compact overview root write failed; complete transaction restored");
                        return false;
                    }
                    planned = true;
                }
                else
                {
                    float reserve = extensionEntries.Count > 0 ? MapWorldLayout.DefaultExtensionReserve : 0f;
                    if (!MapWorldLayout.ComposeDomains(visiblePaper, buttonBand, reserve, out upperArea, out bandArea))
                    {
                        FailExtensionCommit();
                        MapIconLog.Warn("world domains invalid; islands keep native geometry (no commit)");
                        return false;
                    }
                    planned = MapWorldLayout.TryFitNatives(nativeInputs, paperW, paperH, upperArea, targets,
                        out uniformScale);
                    if (planned)
                    {
                        for (int i = 0; i < nativeEntries.Count && i < targets.Count; i++)
                            ApplyTarget(nativeEntries[i], targets[i]);
                    }
                    else MapIconLog.Warn("overview native layout plan failed; islands keep native geometry");
                }
                _worldDomain = visiblePaper;
                _worldUpperArea = upperArea;
                _worldBandArea = bandArea;

                // 扩展簇：新岸线（实际 Sprite.rect 等比 + 自有 shore/outline 绑定；子 rect 快照可逆）；
                // 不动原 10 的目标，不把整簇子图标一起横向拉伸。
                // 四 Image + geometry 同一准备态：任一 terrain/outline 绑定或几何失败 → **整次提交**回滚
                //（诚实整体 fallback；绝不出现 world 原 Oracle / detail 新 shape 的混合可见态）。
                // 扩展岛共用同一行规划；每 tuple 用自己的 frame 调 banner。
                MapIconBox[] extensionFrames;
                bool extensionBannersOk;
                if (useCompact)
                {
                    extensionFrames = new MapIconBox[ExtensionIslandMapPlan.SlotCount];
                    for (int slot = 0; slot < extensionFrames.Length; slot++)
                        extensionFrames[slot] = IconFrame(compact.Frames[slot]);
                    extensionBannersOk = true;
                }
                else extensionBannersOk = TryPlanExtensionFrames(extensionEntries, bandArea,
                    planned ? uniformScale : 0f, out extensionFrames);
                for (int i = 0; extensionBannersOk && i < extensionEntries.Count; i++)
                {
                    int frameSlot = SlotIndexOfLand(extensionEntries[i].LandIndex);
                    if (frameSlot < 0
                        || !ApplyExtensionBanner(extensionEntries[i], extensionFrames[frameSlot], paper, menu,
                            extensionEntries[i].LandIndex, out MapIconBox bannerArtBox))
                    {
                        extensionBannersOk = false;
                        break;
                    }
                    extensionEntries[i].TargetArtBox = bannerArtBox;
                    extensionEntries[i].BannerArea = extensionFrames[frameSlot];
                }
                if (!extensionBannersOk)
                {
                    FailExtensionCommit();
                    MapIconLog.Warn("extension shore binding failed; whole world commit aborted " +
                        "(native restored, no partial reveal)");
                    return false;
                }

                // 精确礁石锚点（exact mainMap 直属装饰）：按新 shore bbox 侧上方留水道；只动这一个 rect。
                // Compact keeps rocks in the common native affine frame, never tied to one slot.
                if (!useCompact) ApplyRocksAnchor(paper, menu, visiblePaper, extensionEntries);
                if (useCompact && !VerifyCompact(compact, paper, extensionEntries))
                {
                    FailExtensionCommit();
                    MapIconLog.Once("compact-readback-" + map.Pointer,
                        "compact overview complete graphic/state readback failed; transaction restored");
                    return false;
                }
                if (useCompact)
                    MapIconLog.Info("compact overview complete graphics fit scale=" + uniformScale.ToString("0.000")
                        + " rowHeight=" + compact.Band.Height.ToString("0.#") + " roots=" + compact.Roots.Count);

                // 每岛图标面（issue-152 岛内契约）：native 在 Rebuild 时按 exact sprite 形状/绘制盒现场测量，
                // 扩展簇用 banner 专属 surface（背景不算障碍，Rebuild 时规划）。不再预计算"最近岛自由区域"。
                MapIconBox bandRegion = bandArea;
                MapIconBox contentRegion = upperArea;

                // r15 post-final-geometry：从**实际最终** paper/masks/投影重新测量并 roundtrip；
                // 旧 verifiedRect 的 hash 不算（合同）。不一致 → 回滚快照、不提交/不刷图标/不写签名。
                RectTransform postReference = ResolvePhysicalPaper(paper);
                VisibleMeasurement postMeasure = MeasureVisiblePaper(paper, postReference, menu);
                if (!postMeasure.Success ||
                    !MapWorldLayout.DomainsEquivalent(verifiedRect, postMeasure.Rect, 1f) ||
                    !ContainsBox(postMeasure.Rect, upperArea, 0.5f) ||
                    (extensionEntries.Count > 0 && !ContainsBox(postMeasure.Rect, bandArea, 0.5f)))
                {
                    MapIconLog.Info("world post-geometry validation failed (" + postMeasure.Reason +
                        " pre=[" + Fmt(verifiedRect) + "] post=[" + Fmt(postMeasure.Rect) +
                        "]); rolling back to native geometry (bounded retry)");
                    // 同准备态：本次提交已写入的 banner 子 rect/Image 一并回滚（不给半提交可见态）。
                    FailExtensionCommit();
                    return false;        // 不刷 native/不写成功签名；周期保留有界重试
                }
                // 成功签名 = 当次**实际新测**的最终 rect（不是旧 verifiedRect 的 hash）。
                long finalSignature = ViewportSignature(postMeasure.Rect, paper.rect.width, paper.rect.height);
                MapIconLog.Info("world layout: domain=[" + Fmt(visiblePaper) + "] upper=[" + Fmt(upperArea) +
                    "] band=[" + Fmt(bandArea) + "] scale=" + uniformScale.ToString("0.###") +
                    " maskFit=" + _worldMasksFitCount + " extensions=" + extensionEntries.Count +
                    (extensionEntries.Count > 0 ? " banner=[" + Fmt(extensionEntries[0].TargetArtBox) + "]" : ""));

                // 四 Image + geometry 同一准备态：detail 岸线绑定必须在写 applied/开 reveal 之前完成；
                // 任一 detail terrain/outline 绑定或几何失败 → 整次提交回滚（不允许 world/detail 不同源）。
                if (!EnsureRegisteredDetailShape(menu))
                {
                    FailExtensionCommit();
                    MapIconLog.Warn("detail shore binding failed; whole world commit aborted " +
                        "(no partial world/detail view)");
                    return false;
                }

                _worldSuspended = false;   // 新的 world0 提交生效
                _overviewApplied = true;
                _overviewLandCount = landCount;
                _overviewExtensionLand = recognizedExtension;
                _overviewExtensionCount = extensionEntries.Count;
                _overviewAppliedSignature = finalSignature;
                _overviewPaper = paper;
                CollectMaskRects(paper);
                _overviewGeometryVersion++;
                MapIconLog.Info("overview native-geography applied natives=" + nativeEntries.Count +
                    " extensions=" + extensionEntries.Count +
                    " uniformScale=" + uniformScale.ToString("0.000") +
                    " visible=[" + visiblePaper.X0.ToString("0.#") + "," + visiblePaper.Y0.ToString("0.#") + "," +
                    visiblePaper.X1.ToString("0.#") + "," + visiblePaper.Y1.ToString("0.#") + "]" +
                    " band=[" + bandRegion.X0.ToString("0.#") + "," + bandRegion.Y0.ToString("0.#") + "," +
                    bandRegion.X1.ToString("0.#") + "," + bandRegion.Y1.ToString("0.#") + "]" +
                    " paper=" + paperW.ToString("0") + "x" + paperH.ToString("0"));
                LogViewportDiagnostics(paper, map, visiblePaper, bandRegion, contentRegion, uniformScale,
                    postSignature, extensionEntries);
                // R3/V2：几何提交后立即使全部 overview view 失效并归还原生槽，然后做**一次**有界的 native
                // overview 刷新（当前浏览 reign）→ 原生 UpdateLandIcons → 既有 OnLandUpdated/Rebuild 按新
                // 图标 view 全量重建（tick 提交时没有新的资源回调，不能等外部回调）。
                InvalidateOverviewViews();
                TryNativeRefreshOverview(map, menu);
                ReleaseWorldGate(menu);   // 几何提交 + 真实 focused-reign 刷新成功 → 同帧 reveal（消闪门关闭）
                return true;   // R4：成功提交必须显式返回 true（此前落入 try 尾而返回 false）

            }
            catch (Exception e)
            {
                FailExtensionCommit();
                MapIconLog.Once("commit-" + e.GetType().Name, "overview commit failed: " + e.Message);
            }
            return false;
        }

        private static bool OverviewAlive()
        {
            for (int i = 0; i < Overview.Count; i++)
            {
                if (Overview[i].Cluster == null || Overview[i].Rect == null) return false;
            }
            return true;
        }

        /// <summary>应用冻结快照 + 纯函数算出的绝对目标（位置/缩放均为绝对值，重复调用幂等）。</summary>
        private static void ApplyTarget(OverviewEntry entry, in MapOverviewClusterTarget target)
        {
            if (entry == null || entry.Rect == null) return;
            entry.Rect.anchoredPosition = new Vector2(target.X, target.Y);
            entry.Rect.localScale = new Vector3(target.ScaleX, target.ScaleY, target.ScaleZ);
        }

        // ------------------------------------------------------------------ r11 viewport measure

        /// <summary>测量结果：显式成功/失败 + 失败原因；失败绝不生成"有效全纸"、绝不推进 applied 签名。</summary>
        private struct VisibleMeasurement
        {
            internal bool Success;
            internal MapIconBox Rect;
            internal string Reason;
        }

        private static long ViewportSignature(in MapIconBox visiblePaper, float paperW, float paperH)
        {
            int screenW = 0, screenH = 0;
            try { screenW = Screen.width; screenH = Screen.height; } catch (Exception) { }
            return MapOverviewCache.Signature(visiblePaper, paperW, paperH, screenW, screenH);
        }

        /// <summary>O(1)/常数规模视口 stamp（稳定态每 tick 只读缓存引用）；变化才启动新的有界周期。</summary>
        private static long ViewportStamp(RectTransform paper, MapTimelineMenuGreece menu)
        {
            unchecked
            {
                long h = 19L;
                try { h = h * 31 + Screen.width; h = h * 31 + Screen.height; } catch (Exception) { }
                try
                {
                    Rect safe = Screen.safeArea;
                    h = h * 31 + (long)Math.Round(safe.x * 4f) + (long)Math.Round(safe.y * 4f) * 7;
                    h = h * 31 + (long)Math.Round(safe.width * 4f) + (long)Math.Round(safe.height * 4f) * 7;
                }
                catch (Exception) { }
                Canvas canvas = FindCanvas(paper);
                if (canvas != null)
                {
                    try
                    {
                        h = h * 31 + (long)Math.Round(canvas.scaleFactor * 1000f);
                        Rect pixel = CanvasPixelRectSafe(canvas);
                        h = h * 31 + (long)Math.Round(pixel.width * 4f) + (long)Math.Round(pixel.height * 4f) * 7;
                    }
                    catch (Exception) { }
                }
                if (paper != null)
                {
                    Rect r = paper.rect;
                    h = h * 31 + (long)Math.Round(r.width * 4f) + (long)Math.Round(r.height * 4f) * 7;
                    h = h * 31 + (long)Math.Round(paper.anchoredPosition.x * 4f) +
                        (long)Math.Round(paper.anchoredPosition.y * 4f) * 7;
                }
                Camera camera = ResolveCanvasCamera(paper);
                bool midUnroll = false;
                try
                {
                    RectTransform physical = ResolvePhysicalPaper(paper);
                    if (physical != null)
                    {
                        Rect paperScreen = ResolveExpectedPhysicalScreenRect(paper, physical, camera,
                            IsMenuAnimating(menu), out midUnroll);
                        h = h * 31 + (long)Math.Round(paperScreen.xMin * 4f) + (long)Math.Round(paperScreen.yMin * 4f) * 7;
                        h = h * 31 + (long)Math.Round(paperScreen.xMax * 4f) + (long)Math.Round(paperScreen.yMax * 4f) * 7;
                    }
                }
                catch (Exception) { }
                for (int i = 0; _viewportCycle?.Paper == paper && i < _overviewMasks.Count; i++)
                {
                    RectTransform mask = _overviewMasks[i];
                    if (mask == null) continue;
                    try
                    {
                        Rect maskScreen = ScreenRectOf(mask, camera);
                        if (midUnroll && IsUnrollingMask(mask))
                        {
                            h = h * 31 + (long)Math.Round(maskScreen.yMin * 4f);
                            h = h * 31 + (long)Math.Round(maskScreen.yMax * 4f);
                            continue;
                        }
                        h = h * 31 + (long)Math.Round(mask.sizeDelta.x * 4f) +
                            (long)Math.Round(mask.sizeDelta.y * 4f) * 7;
                        h = h * 31 + (long)Math.Round(maskScreen.xMin * 4f) + (long)Math.Round(maskScreen.yMin * 4f) * 7;
                        h = h * 31 + (long)Math.Round(maskScreen.xMax * 4f) + (long)Math.Round(maskScreen.yMax * 4f) * 7;
                    }
                    catch (Exception) { }
                }
                try
                {
                    Canvas stampCanvas = FindCanvas(paper);
                    Camera stampCamera = stampCanvas != null ? stampCanvas.worldCamera : null;
                    h = h * 31 + (stampCamera != null ? (long)stampCamera.Pointer : 0L);
                }
                catch (Exception) { }
                return h;
            }
        }

        /// <summary>缓存当前 paper 链上的真实 RectMask2D（≤12，常数规模；供测量与 stamp 复用）。</summary>
        private static void CollectMaskRects(RectTransform paper)
        {
            _overviewMasks.Clear();
            try
            {
                Transform cursor = paper != null ? paper.parent : null;
                for (int depth = 0; cursor != null && depth < 12; depth++, cursor = cursor.parent)
                {
                    if (cursor.GetComponent<RectMask2D>() == null) continue;
                    RectTransform rect = cursor.TryCast<RectTransform>();
                    if (rect != null) _overviewMasks.Add(rect);
                }
            }
            catch (Exception) { }
        }

        /// <summary>
        /// 实际可见 paper 矩形测量（paper 本地、左下原点）。失败分支显式 Success=false：
        /// 屏幕低于像素阈值 / 无交集 / 交集低于像素阈值 / 逆投影 false / paper 本地矩形低于 UI 阈值 /
        /// round-trip 失败 / 异常。**失败不回退全纸**——由调用方保留上一份已验证布局并安排有界复测。
        /// </summary>
        private static VisibleMeasurement MeasureVisiblePaper(RectTransform paper, RectTransform referenceRect,
            MapTimelineMenuGreece menu)
        {
            var result = new VisibleMeasurement { Success = false, Reason = "invalid" };
            try
            {
                if (paper == null) { result.Reason = "no-paper"; return result; }
                float paperW = paper.rect.width;
                float paperH = paper.rect.height;
                if (paperW <= 1f || paperH <= 1f) { result.Reason = "paper-degenerate"; return result; }

                Camera camera = ResolveCanvasCamera(paper);
                Rect screen = new Rect(0f, 0f, Screen.width, Screen.height);
                try
                {
                    Rect safe = Screen.safeArea;
                    if (safe.width > 0f && safe.height > 0f) screen = IntersectRect(screen, safe);
                }
                catch (Exception) { }
                Canvas canvas = FindCanvas(paper);
                if (canvas != null)
                {
                    try
                    {
                        Rect pixel = CanvasPixelRectSafe(canvas);
                        if (pixel.width > 0f && pixel.height > 0f) screen = IntersectRect(screen, pixel);
                    }
                    catch (Exception) { }
                }
                if (camera != null)
                {
                    try
                    {
                        Rect pixel = camera.pixelRect;
                        if (pixel.width > 0f && pixel.height > 0f) screen = IntersectRect(screen, pixel);
                    }
                    catch (Exception) { }
                }
                if (!MapViewportPolicy.AcceptScreenIntersection(screen.width, screen.height))
                {
                    result.Reason = "screen-thin";
                    return result;
                }

                CollectMaskRects(paper);
                bool midUnroll = false;
                Rect worldReference = referenceRect != null
                    ? ResolveExpectedPhysicalScreenRect(paper, referenceRect, camera,
                        IsMenuAnimating(menu), out midUnroll)
                    : ScreenRectOf(paper, camera);
                Rect visible = IntersectRect(worldReference, screen);
                for (int i = 0; i < _overviewMasks.Count; i++)
                {
                    RectTransform mask = _overviewMasks[i];
                    if (mask == null) continue;
                    Rect maskScreen = ScreenRectOf(mask, camera);
                    if (midUnroll && IsUnrollingMask(mask))
                        maskScreen = new Rect(visible.xMin, maskScreen.yMin, visible.width, maskScreen.height);
                    visible = IntersectRect(visible, maskScreen);
                }
                if (visible.width <= 0f || visible.height <= 0f)
                {
                    result.Reason = "intersection-empty";
                    return result;
                }
                if (!MapViewportPolicy.AcceptScreenIntersection(visible.width, visible.height))
                {
                    result.Reason = "intersection-thin";
                    return result;
                }

                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(paper,
                        new Vector2(visible.xMin, visible.yMin), camera, out Vector2 localMin))
                {
                    result.Reason = "projection-min";
                    return result;
                }
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(paper,
                        new Vector2(visible.xMax, visible.yMax), camera, out Vector2 localMax))
                {
                    result.Reason = "projection-max";
                    return result;
                }
                float scrollShiftX = ResolveWorldScrollShiftX(paper, menu);
                localMin.x += scrollShiftX;
                localMax.x += scrollShiftX;
                Rect local = paper.rect;
                var box = new MapIconBox(localMin.x - local.xMin, localMin.y - local.yMin,
                    localMax.x - local.xMin, localMax.y - local.yMin);
                if (!MapViewportPolicy.AcceptPaperRect(box)) { result.Reason = "paper-thin-ui"; return result; }
                if (!RoundTripInside(box, visible, paper, camera, local, scrollShiftX)) { result.Reason = "roundtrip"; return result; }
                result.Success = true;
                result.Rect = box;
                result.Reason = "ok";
                return result;
            }
            catch (Exception e)
            {
                result.Reason = "exception-" + e.GetType().Name;
                MapIconLog.Once("viewport-" + e.GetType().Name, "viewport measure failed: " + e.Message);
                return result;
            }
        }

        /// <summary>把有效矩形角点投影回屏幕，必须仍落在测得的 visible 内（±1px），否则测量不可信。</summary>
        private static bool RoundTripInside(in MapIconBox box, in Rect visible, RectTransform paper, Camera camera,
            in Rect local, float scrollShiftX)
        {
            try
            {
                Vector3 world = paper.TransformPoint(new Vector3(box.X0 - scrollShiftX + local.xMin, box.Y0 + local.yMin, 0f));
                Vector2 cornerMin = RectTransformUtility.WorldToScreenPoint(camera, world);
                world = paper.TransformPoint(new Vector3(box.X1 - scrollShiftX + local.xMin, box.Y1 + local.yMin, 0f));
                Vector2 cornerMax = RectTransformUtility.WorldToScreenPoint(camera, world);
                const float tol = 1f;
                return cornerMin.x >= visible.xMin - tol && cornerMin.x <= visible.xMax + tol &&
                       cornerMin.y >= visible.yMin - tol && cornerMin.y <= visible.yMax + tol &&
                       cornerMax.x >= visible.xMin - tol && cornerMax.x <= visible.xMax + tol &&
                       cornerMax.y >= visible.yMin - tol && cornerMax.y <= visible.yMax + tol;
            }
            catch (Exception) { return false; }
        }

        private static bool IsUnrollingMask(RectTransform mask)
            => mask.name == "Content Area" || mask.name == "Lands Container";

        private static bool IsMenuAnimating(MapTimelineMenuGreece menu)
        {
            if (menu == null) return false;
            try { return menu.isAnimating; }
            catch (Exception) { return false; }
        }

        private static Rect ResolveExpectedPhysicalScreenRect(RectTransform paper, RectTransform physicalPaper,
            Camera camera, bool animating, out bool midUnroll)
        {
            midUnroll = false;
            if (paper == null || physicalPaper == null) return default;
            Rect r = physicalPaper.rect;
            float paperWidth = paper.rect.width;
            if (!animating)
            {
                if (r.width >= paperWidth - 0.5f)
                {
                    _observedPhysicalPaper = physicalPaper;
                    _observedFullPhysicalWidth = r.width;
                }
                return ScreenRectOf(physicalPaper, camera, r);
            }

            float expectedFullW = Math.Max(paperWidth, r.width);
            if (_observedPhysicalPaper == physicalPaper && _observedFullPhysicalWidth >= paperWidth - 0.5f)
            {
                expectedFullW = _observedFullPhysicalWidth;
            }
            else
            {
                Transform scroller = paper.parent;
                Transform holderTf = scroller != null ? scroller.Find("LandsHolder") : null;
                RectTransform holder = holderTf != null ? holderTf.TryCast<RectTransform>() : null;
                RectTransform content = FindAncestorByName(paper, "Content Area");
                if (holder != null && holder.rect.width > 0f && content != null)
                {
                    float originalContentDeltaX = content.sizeDelta.x;
                    for (int i = 0; i < Expanded.Count; i++)
                    {
                        if (Expanded[i].Rect != content) continue;
                        originalContentDeltaX = Expanded[i].SizeDelta.x;
                        break;
                    }
                    float derivedFullW = holder.rect.width + (physicalPaper.sizeDelta.x - originalContentDeltaX);
                    if (derivedFullW > expectedFullW) expectedFullW = derivedFullW;
                }
            }

            if (r.width > 1f && r.width < expectedFullW - 0.5f)
            {
                // Map Area is left-pivoted. Its parchment grows to the right.
                midUnroll = true;
                r = new Rect(r.xMin, r.yMin, expectedFullW, r.height);
            }
            return ScreenRectOf(physicalPaper, camera, r);
        }

        private static float ResolveWorldScrollShiftX(RectTransform paper, MapTimelineMenuGreece menu)
        {
            if (menu == null || menu.landScroller == null || paper == null) return 0f;
            float scrollerX = menu.landScroller.anchoredPosition.x;
            if (Math.Abs(scrollerX) <= 0.001f) return 0f;
            float scaleX = paper.localScale.x;
            if (Math.Abs(scaleX) <= 0.0001f) scaleX = 1f;
            return scrollerX / scaleX;
        }

        /// <summary>RectTransform 四角在屏幕空间的 AABB（相机可为 null = overlay）。</summary>
        private static Rect ScreenRectOf(RectTransform rect, Camera camera)
            => ScreenRectOf(rect, camera, rect.rect);

        private static Rect ScreenRectOf(RectTransform rect, Camera camera, in Rect r)
        {
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                float x = (i & 1) == 0 ? r.xMin : r.xMax;
                float y = (i & 2) == 0 ? r.yMin : r.yMax;
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(camera,
                    rect.TransformPoint(new Vector3(x, y, 0f)));
                if (screen.x < minX) minX = screen.x;
                if (screen.x > maxX) maxX = screen.x;
                if (screen.y < minY) minY = screen.y;
                if (screen.y > maxY) maxY = screen.y;
            }
            return new Rect(minX, minY, maxX - minX, maxY - minY);
        }

        private static Rect IntersectRect(in Rect a, in Rect b)
        {
            float x0 = Mathf.Max(a.xMin, b.xMin);
            float y0 = Mathf.Max(a.yMin, b.yMin);
            float x1 = Mathf.Min(a.xMax, b.xMax);
            float y1 = Mathf.Min(a.yMax, b.yMax);
            if (x1 <= x0 || y1 <= y0) return new Rect(x0, y0, 0f, 0f);
            return new Rect(x0, y0, x1 - x0, y1 - y0);
        }

        /// <summary>投影相机：最近 Canvas 的 renderMode 决定（overlay → null）；否则用非 overlay 链上的
        /// worldCamera；再退回 rootCanvas 的 worldCamera。日志分别报 nearest/root。</summary>
        private static Camera ResolveCanvasCamera(RectTransform start)
        {
            try
            {
                Transform cursor = start;
                for (int depth = 0; cursor != null && depth < 8; depth++, cursor = cursor.parent)
                {
                    Canvas canvas = cursor.GetComponent<Canvas>();
                    if (canvas == null) continue;
                    if (canvas.renderMode == RenderMode.ScreenSpaceOverlay) return null;
                    if (canvas.worldCamera != null) return canvas.worldCamera;
                }
                Canvas root = FindRootCanvas(start);
                if (root != null && root.renderMode != RenderMode.ScreenSpaceOverlay && root.worldCamera != null)
                {
                    return root.worldCamera;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static Canvas FindCanvas(RectTransform start)
        {
            try
            {
                Transform cursor = start;
                for (int depth = 0; cursor != null && depth < 8; depth++, cursor = cursor.parent)
                {
                    Canvas canvas = cursor.GetComponent<Canvas>();
                    if (canvas != null) return canvas;
                }
            }
            catch (Exception) { }
            return null;
        }

        private static Canvas FindRootCanvas(RectTransform start)
        {
            try
            {
                Canvas canvas = FindCanvas(start);
                return canvas != null ? canvas.rootCanvas : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// 有界只读诊断（每个成功提交的视口签名一次）：Screen/safeArea/nearest+rootCanvas/render camera/
        /// masks/paper/visible/content/band/scale + extra art/outline 读回；不逐帧输出。
        /// </summary>
        private static void LogViewportDiagnostics(RectTransform paper, UIMainMap map, in MapIconBox visiblePaper,
            in MapIconBox bandRegion, in MapIconBox contentRegion, float uniformScale, long signature,
            List<OverviewEntry> extensionEntries)
        {
            if (signature == _overviewDiagnosedViewport) return;
            _overviewDiagnosedViewport = signature;
            try
            {
                string message = "[viewport] screen=" + Screen.width + "x" + Screen.height;
                try
                {
                    Rect safe = Screen.safeArea;
                    message += " safe=(" + safe.xMin.ToString("0.#") + "," + safe.yMin.ToString("0.#") + "," +
                        safe.width.ToString("0.#") + "," + safe.height.ToString("0.#") + ")";
                }
                catch (Exception) { }
                Canvas canvas = FindCanvas(paper);
                Canvas root = FindRootCanvas(paper);
                if (canvas != null)
                {
                    string pixel = "?";
                    try
                    {
                        Rect pr = CanvasPixelRectSafe(canvas);
                        pixel = pr.width.ToString("0.#") + "x" + pr.height.ToString("0.#") + "@" +
                            pr.xMin.ToString("0.#") + "," + pr.yMin.ToString("0.#");
                    }
                    catch (Exception) { }
                    message += " canvas=" + canvas.name + " mode=" + canvas.renderMode + " scale=" +
                        canvas.scaleFactor.ToString("0.###") + " pixel=" + pixel;
                }
                if (root != null && root != canvas)
                {
                    message += " rootCanvas=" + root.name + " mode=" + root.renderMode + " scale=" +
                        root.scaleFactor.ToString("0.###");
                }
                Camera camera = ResolveCanvasCamera(paper);
                if (camera != null)
                {
                    string pixel = "?";
                    try
                    {
                        Rect pr = camera.pixelRect;
                        pixel = pr.width.ToString("0.#") + "x" + pr.height.ToString("0.#") + "@" +
                            pr.xMin.ToString("0.#") + "," + pr.yMin.ToString("0.#");
                    }
                    catch (Exception) { }
                    message += " camera=" + camera.name + " pixel=" + pixel;
                }
                message += " paper=" + paper.rect.width.ToString("0.#") + "x" + paper.rect.height.ToString("0.#") +
                    "@" + paper.anchoredPosition.x.ToString("0.#") + "," + paper.anchoredPosition.y.ToString("0.#");
                for (int i = 0; i < _overviewMasks.Count; i++)
                {
                    RectTransform mask = _overviewMasks[i];
                    if (mask == null) continue;
                    MapIconBox maskBox = TryLocalBox(paper, mask, out MapIconBox mb) ? mb : default;
                    message += " mask[" + mask.name + "=(" + maskBox.X0.ToString("0.#") + "," +
                        maskBox.Y0.ToString("0.#") + "," + maskBox.X1.ToString("0.#") + "," +
                        maskBox.Y1.ToString("0.#") + ")]";
                }
                message += " visible=[" + visiblePaper.X0.ToString("0.#") + "," + visiblePaper.Y0.ToString("0.#") +
                    "," + visiblePaper.X1.ToString("0.#") + "," + visiblePaper.Y1.ToString("0.#") + "]";
                message += " content=[" + contentRegion.X0.ToString("0.#") + "," + contentRegion.Y0.ToString("0.#") +
                    "," + contentRegion.X1.ToString("0.#") + "," + contentRegion.Y1.ToString("0.#") + "]";
                message += " band=[" + bandRegion.X0.ToString("0.#") + "," + bandRegion.Y0.ToString("0.#") + "," +
                    bandRegion.X1.ToString("0.#") + "," + bandRegion.Y1.ToString("0.#") + "]";
                message += " scale=" + uniformScale.ToString("0.000");
                for (int i = 0; i < extensionEntries.Count; i++)
                {
                    UILand cluster = extensionEntries[i].Cluster;
                    if (cluster == null) continue;
                    MapIconBox art = TryLocalBox(paper, FindArtTransform(cluster), out MapIconBox artBox)
                        ? artBox : default;
                    message += " extra[" + extensionEntries[i].LandIndex + "] art=(" + art.X0.ToString("0.#") + "," +
                        art.Y0.ToString("0.#") + "," + art.X1.ToString("0.#") + "," + art.Y1.ToString("0.#") + ")";
                    Transform outline = null;
                    try
                    {
                        Transform t = cluster.transform;
                        for (int c = 0; c < t.childCount; c++)
                        {
                            if (t.GetChild(c) != null && t.GetChild(c).name == "Land Outline Highlight")
                            {
                                outline = t.GetChild(c);
                                break;
                            }
                        }
                    }
                    catch (Exception) { }
                    if (outline != null && TryLocalBox(paper, outline as RectTransform, out MapIconBox outlineBox))
                    {
                        message += " outline=(" + outlineBox.X0.ToString("0.#") + "," + outlineBox.Y0.ToString("0.#") +
                            "," + outlineBox.X1.ToString("0.#") + "," + outlineBox.Y1.ToString("0.#") + ")";
                    }
                }
                MapIconLog.Info(message);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// 显式布局链：命名节点 Content Area / Lands Container / paper 一起扩到 min(MapArea-8, cap)；
        /// 只受真正带 RectMask2D 的祖先约束（单次夹取，R2 不再对任意零宽 LayoutGroup 祖先做多轮回退）；
        /// 每次修改前快照（sizeDelta+anchoredPosition），teardown 全量还原。
        /// </summary>
        private static void ExpandPaper(RectTransform paper, bool animating)
        {
            // r15：不再扩大 mainMap 根/物理纸本身（避免与 HorizontalLayoutGroup 分页竞争、避免把物理纸放大到超屏）；
            // 只把两个确证 RectMask2D（Content Area / Lands Container）**可逆 fit** 到物理纸 safe 内框，
            // 从而让 world 域 = 整张实际可见物理纸（其余真实 ancestor mask 仍参与交集）。

            // r5：**真实原生画卷底纸本身**（Map Area/Background Objects/Image，Tiled Image，
            // sprite=scroll_map_bg 185×146，sizeDelta(-10,-22) ⇒ MapArea 322×216 下实际约 312×194）
            // 必须一起扩大：mask 扩到 314×208 后四边（左 4 / 右 4 / 下 5 / 上 3）会露在底纸之外。
            // 目标 = MapArea 实寸 322×216 并对齐 MapArea 真实中心 ⇒ 底纸最终 = MapArea 矩形。
            // sprite / material / Image 类型 / Tiled 参数 / Scroll Left-Right 卷轴一律不动（只动 Rect）。
            RectTransform physicalPaper = ResolvePhysicalPaper(paper);
            // r15：物理纸保持原生（只读参考）；world 域由它也参与的交集定义。

            // r15：world-only mask viewport fit（exact 两个确证 RectMask2D；保存 rect 字段，state1/off/owner 换代原样恢复）。
            FitWorldMasks(paper, physicalPaper, animating);

            // r15：不再移动 mainMap 根 rect（world 域允许超出根 rect；分页/HorizontalLayoutGroup 不动）。

            MapIconLog.Info("world geometry: root=" + paper.rect.width.ToString("0") + "x" +
                paper.rect.height.ToString("0") + " @(" + paper.anchoredPosition.x.ToString("0.##") + "," +
                paper.anchoredPosition.y.ToString("0.##") + ") physical=" +
                (physicalPaper != null ? physicalPaper.rect.width.ToString("0") + "x" +
                    physicalPaper.rect.height.ToString("0") : "none") + " masksFit=" + _worldMasksFitCount);
        }

        /// <summary>
        /// r15：把 exact 两个确证 RectMask2D（Content Area / Lands Container）可逆 fit 到物理纸 safe 内框
        /// （世界屏幕域 ∩ Screen/safeArea/canvas/camera ∩ 物理纸）。保存自身 rect 字段到同一快照列表；
        /// 不禁用/删除 mask、不 reparent、不动分页与 root；其余 ancestor mask 仍参与交集。
        /// 任一步失败 → 该 mask 原样（fail-closed）。
        /// </summary>
        private static void FitWorldMasks(RectTransform paper, RectTransform physicalPaper, bool animating)
        {
            _worldMasksFitCount = 0;
            if (paper == null || physicalPaper == null) return;
            Camera camera = ResolveCanvasCamera(paper);
            Rect screen = ScreenDomain(paper);
            if (!MapViewportPolicy.AcceptScreenIntersection(screen.width, screen.height)) return;
            Rect target = IntersectRect(ScreenRectOf(physicalPaper, camera), screen);
            if (animating
                ? target.width <= 1f || target.height < MapViewportPolicy.MinVisiblePixels
                : !MapViewportPolicy.AcceptScreenIntersection(target.width, target.height)) return;
            RectTransform contentArea = FindAncestorByName(paper.transform, "Content Area");
            RectTransform landsContainer = FindAncestorByName(paper.transform, "Lands Container");
            if (FitMaskToScreen(target, camera, contentArea)) _worldMasksFitCount++;
            if (FitMaskToScreen(target, camera, landsContainer)) _worldMasksFitCount++;
        }

        /// <summary>Screen ∩ safeArea ∩ canvas.pixelRect ∩ camera.pixelRect（world 域的屏幕上界）。</summary>
        private static Rect ScreenDomain(RectTransform paper)
        {
            Rect screen = new Rect(0f, 0f, Screen.width, Screen.height);
            try
            {
                Rect safe = Screen.safeArea;
                if (safe.width > 0f && safe.height > 0f) screen = IntersectRect(screen, safe);
            }
            catch (Exception) { }
            Canvas canvas = FindCanvas(paper);
            if (canvas != null)
            {
                try
                {
                    Rect pixel = CanvasPixelRectSafe(canvas);
                    if (pixel.width > 0f && pixel.height > 0f) screen = IntersectRect(screen, pixel);
                }
                catch (Exception) { }
            }
            return screen;
        }

        private static Vector3 InverseTransformVectorSafe(Transform parent, Vector3 worldVector)
        {
#if ANDROID
            return parent.InverseTransformPoint(parent.position + worldVector);
#else
            return parent.InverseTransformVector(worldVector);
#endif
        }

        private static Rect CanvasPixelRectSafe(Canvas canvas)
        {
#if ANDROID
            if (canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                Camera cam = canvas.worldCamera;
                if (cam != null)
                {
                    Rect camRect = cam.pixelRect;
                    if (camRect.width > 0f && camRect.height > 0f) return camRect;
                }
            }
            Vector2 display = canvas.renderingDisplaySize;
            if (display.x > 0f && display.y > 0f) return new Rect(0f, 0f, display.x, display.y);
            return new Rect(0f, 0f, Screen.width, Screen.height);
#else
            return canvas.pixelRect;
#endif
        }

        /// <summary>单 mask fit：把 mask 的 rect 扩到覆盖 targetScreen（父坐标投影），并原样校验；失败恢复原字段。</summary>
        private static bool FitMaskToScreen(in Rect targetScreen, Camera camera, RectTransform mask)
        {
            if (mask == null) return false;
            try
            {
                if (mask.gameObject.GetComponent<RectMask2D>() == null) return false;
                Rect current = ScreenRectOf(mask, camera);
                if (current.width >= targetScreen.width - 0.5f && current.height >= targetScreen.height - 0.5f &&
                    current.xMin <= targetScreen.xMin + 0.5f && current.xMax >= targetScreen.xMax - 0.5f &&
                    current.yMin <= targetScreen.yMin + 0.5f && current.yMax >= targetScreen.yMax - 0.5f)
                {
                    return false;   // 已覆盖：不改（不产生快照）
                }
                RectTransform parent = mask.parent as RectTransform;
                if (parent == null) return false;
                if (!TryParentBoxOfScreen(parent, camera, targetScreen, out MapIconBox need)) return false;
                Snapshot(mask);
                int snapshotIndex = Expanded.Count - 1;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (!TryLocalBox(parent, mask, out MapIconBox before)) { RestoreSnapshotAt(snapshotIndex); return false; }
                    float dw = need.Width - before.Width;
                    float dh = need.Height - before.Height;
                    Vector2 size = mask.sizeDelta;
                    if (Math.Abs(dw) > 0.05f || Math.Abs(dh) > 0.05f) mask.sizeDelta = new Vector2(size.x + dw, size.y + dh);
                    if (!TryLocalBox(parent, mask, out MapIconBox after)) { RestoreSnapshotAt(snapshotIndex); return false; }
                    float centerDx = (need.X0 + need.X1) * 0.5f - (after.X0 + after.X1) * 0.5f;
                    float centerDy = (need.Y0 + need.Y1) * 0.5f - (after.Y0 + after.Y1) * 0.5f;
                    if (Math.Abs(centerDx) > 0.05f || Math.Abs(centerDy) > 0.05f)
                    {
                        Vector2 pos = mask.anchoredPosition;
                        mask.anchoredPosition = new Vector2(pos.x + centerDx, pos.y + centerDy);
                    }
                }
                if (!TryLocalBox(parent, mask, out MapIconBox fitted) ||
                    fitted.X0 > need.X0 + 0.5f || fitted.X1 < need.X1 - 0.5f ||
                    fitted.Y0 > need.Y0 + 0.5f || fitted.Y1 < need.Y1 - 0.5f)
                {
                    RestoreSnapshotAt(snapshotIndex);
                    MapIconLog.Once("world-mask-fit-" + mask.name,
                        "world mask fit rejected (verify failed): " + mask.name);
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                MapIconLog.Once("world-mask-" + e.GetType().Name, "world mask fit failed: " + e.Message);
                return false;
            }
        }

        private static void RestoreSnapshotAt(int index)
        {
            if (index < 0 || index >= Expanded.Count) return;
            RectSnapshot snapshot = Expanded[index];
            if (snapshot != null && snapshot.Rect != null)
            {
                try
                {
                    snapshot.Rect.sizeDelta = snapshot.SizeDelta;
                    snapshot.Rect.anchoredPosition = snapshot.AnchoredPosition;
                    if (snapshot.LocalScale.x > 0f && snapshot.LocalScale.y > 0f)
                    {
                        snapshot.Rect.localScale = snapshot.LocalScale;
                    }
                }
                catch (Exception) { }
            }
            Expanded.RemoveAt(index);
        }

        /// <summary>targetScreen 四角投影回 parent 的 rect 坐标系（与 TryLocalBox 同口径）。</summary>
        private static bool TryParentBoxOfScreen(RectTransform parent, Camera camera, in Rect targetScreen,
            out MapIconBox box)
        {
            box = default;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                float sx = (i & 1) == 0 ? targetScreen.xMin : targetScreen.xMax;
                float sy = (i & 2) == 0 ? targetScreen.yMin : targetScreen.yMax;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, new Vector2(sx, sy), camera,
                        out Vector2 local)) return false;
                if (local.x < minX) minX = local.x;
                if (local.x > maxX) maxX = local.x;
                if (local.y < minY) minY = local.y;
                if (local.y > maxY) maxY = local.y;
            }
            Rect rect = parent.rect;
            box = new MapIconBox(minX - rect.xMin, minY - rect.yMin, maxX - rect.xMin, maxY - rect.yMin);
            return box.Width > 0f && box.Height > 0f;
        }

        private static bool BoxesIntersect(in MapIconBox a, in MapIconBox b, float eps)
            => a.X0 < b.X1 - eps && b.X0 < a.X1 - eps && a.Y0 < b.Y1 - eps && b.Y0 < a.Y1 - eps;

        /// <summary>outer 是否覆盖 inner（±eps）——post-final-geometry 校验用。</summary>
        private static bool ContainsBox(in MapIconBox outer, in MapIconBox inner, float eps)
            => outer.X0 <= inner.X0 + eps && outer.X1 >= inner.X1 - eps &&
               outer.Y0 <= inner.Y0 + eps && outer.Y1 >= inner.Y1 - eps;

        private static string Fmt(in MapIconBox box)
            => "(" + box.X0.ToString("0.#") + "," + box.Y0.ToString("0.#") + "," +
               box.X1.ToString("0.#") + "," + box.Y1.ToString("0.#") + ")";

        /// <summary>
        /// 新岸线（KEM_MapExtensionIsland）：解析 exact 扩展簇 terrain/outline → 绑定自有 shore/outline
        /// （owner = ExtensionIslandMap canonical token；world/detail 共享同一代际）→ 按实际 Sprite.rect
        /// 等比同框放置（terrain/outline/Button；子 rect 快照可逆）。
        /// 事务式：任一步失败回滚本函数已写入的 sprite/rect——不留下“新 terrain + 旧 outline”半成功；
        /// 保持上一状态或诚实 fail-closed；外部替换的值绝不被旧快照覆盖。
        /// </summary>
        private static bool ApplyExtensionBanner(OverviewEntry entry, in MapIconBox banner, RectTransform paper,
            MapTimelineMenuGreece menu, int physicalLand, out MapIconBox artBox)
        {
            artBox = default;
            _bannerExcludedRects.Clear();
            if (entry == null || entry.Cluster == null || paper == null || menu == null ||
                banner.Width <= 1f || banner.Height <= 1f)
            {
                DestroyOverviewLandmark(FindOverviewLandmark(entry?.Cluster));
                DestroyOverviewSeaDecorsForLand(entry?.Cluster);
                return false;
            }
            entry.BannerExcluded.Clear();
            var touched = new List<RectTransform>(4);
            Image artImage = null;
            Image outlineImage = null;
            bool succeeded = false;
            try
            {
                int slotIndex = SlotIndexOfLand(physicalLand);
                if (slotIndex < 0 ||
                    !ExtensionIslandMap.TryGetVisualOwnerTokenForLand(physicalLand, out object token) || token == null)
                    return false;
                RectTransform art = FindArtTransform(entry.Cluster);
                if (art == null) return false;
                artImage = art.GetComponent<Image>();
                if (artImage == null) return false;
                if (!MapExtensionIslandArt.TryEnsure(ArtworkLand(physicalLand))) return false;
                Sprite shore = MapExtensionIslandArt.ShoreFor(ArtworkLand(physicalLand));
                Sprite outlineSprite = MapExtensionIslandArt.OutlineFor(ArtworkLand(physicalLand));
                if (shore == null || outlineSprite == null) return false;
                // fail-closed：旧 exact owner 仍有未归还责任（队列满被保留）→ 拒绝新 owner 接管（native 保持）。
                if (ShoreTakeoverBlocked(token))
                {
                    MapIconLog.Once("shore-takeover-blocked",
                        "new owner takeover refused: previous exact owner still has outstanding lease(s)");
                    return false;
                }
                float aspect = SpriteAspect(shore);
                if (!(aspect > 0f)) return false;
                MapIconBox frame = banner;   // frame 由固定槽位规划给出（同 scale、互不重叠、paper 内）
                // 规划 frame 的宽高比必须与实际 Sprite.rect 一致（不一致=规划错误，诚实失败，不拉伸）。
                if (Mathf.Abs(frame.Width / frame.Height - aspect) > 0.02f * aspect + 0.001f)
                {
                    MapIconLog.Once("banner-aspect-mismatch-" + physicalLand,
                        "extension banner frame aspect mismatch land=" + physicalLand +
                        " frame=" + Fmt(frame) + " aspect=" + aspect.ToString("0.###"));
                    return false;
                }

                // 先解析全部元素（不写）。四图事务必需参与者：注册 extension cluster 的 outline 必须存在
                // （actual 证据 `/Main_Map_Land_Oracle_Greece/Land Outline Highlight` 存在；缺失/嵌套异常 = 事务失败）。
                RectTransform outline = FindNamedDescendant(entry.Cluster.transform, "Land Outline", 4);
                if (outline == null || CheckAncestry(outline, art, 8) == Ancestry.Under) return false;
                outlineImage = outline.GetComponent<Image>();
                if (outlineImage == null) return false;
                RectTransform buttonRect = FindOverviewButtonRect(entry.Cluster);
                if (buttonRect != null && CheckAncestry(buttonRect, art, 8) == Ancestry.Under) buttonRect = null;
                RectTransform clusterRoot = entry.Cluster.transform as RectTransform;

                // 绑定（先于几何）：outline 存在但绑定失败 → 整体失败（回滚 art，不半成功）
                if (MapExtensionIslandArt.TryBorrow(artImage, shore, token) == null &&
                    !MapExtensionIslandArt.IsApplied(artImage, shore))
                {
                    return false;
                }
                if (MapExtensionIslandArt.TryBorrow(outlineImage, outlineSprite, token) == null &&
                    !MapExtensionIslandArt.IsApplied(outlineImage, outlineSprite))
                {
                    MapExtensionIslandArt.ReleaseBorrowed(artImage);
                    return false;
                }
                _shoreTokens[slotIndex] = token;
                _shoreMenus[slotIndex] = menu;

                Snapshot(art);
                touched.Add(art);
                _bannerExcludedRects.Add(art);
                entry.BannerExcluded.Add(art);
                Snapshot(outline); touched.Add(outline); _bannerExcludedRects.Add(outline);
                entry.BannerExcluded.Add(outline);
                if (buttonRect != null && buttonRect != art)
                {
                    Snapshot(buttonRect);
                    touched.Add(buttonRect);
                    _bannerExcludedRects.Add(buttonRect);
                    entry.BannerExcluded.Add(buttonRect);
                }
                if (clusterRoot != null && clusterRoot != art)
                {
                    Snapshot(clusterRoot);
                    touched.Add(clusterRoot);
                }

                // R4/V2：整簇根刚性平移到 banner 锚点。哪些节点随 root / 哪些按 ratio：
                // - native 状态标记（船标等小 state icon）挂在簇根下，**随 root 刚性平移**：尺寸不变，
                //   不参与 art 的 ratio 缩放（不拉成整岛 bbox）；
                // - terrain/outline/click hitbox 由 PlaceSpriteFrameInSpace 按实际 Sprite.rect 同一 frame 写入（ratio）。
                // 真实验证（非 mock）：平移必须刚性（宽高不变）且簇根中心落在规划 frame 锚点上，否则整笔失败回滚。
                float rootBeforeW = 0f;
                float rootBeforeH = 0f;
                MapIconBox rootBefore = default;
                bool rootBeforeOk = clusterRoot != null && TryLocalBox(paper, clusterRoot, out rootBefore);
                if (rootBeforeOk)
                {
                    rootBeforeW = rootBefore.Width;
                    rootBeforeH = rootBefore.Height;
                }
                if (clusterRoot != null) TranslateClusterToBox(clusterRoot, paper, banner);
                if (rootBeforeOk)
                {
                    bool rigid = TryLocalBox(paper, clusterRoot, out MapIconBox rootAfter)
                        && Mathf.Abs(rootAfter.Width - rootBeforeW) <= rootBeforeW * 0.005f + 0.05f
                        && Mathf.Abs(rootAfter.Height - rootBeforeH) <= rootBeforeH * 0.005f + 0.05f;
                    bool anchored = rigid && MountIslandOverviewLayout.SameAnchorPoint(
                        (rootAfter.X0 + rootAfter.X1) * 0.5f, (rootAfter.Y0 + rootAfter.Y1) * 0.5f,
                        (banner.X0 + banner.X1) * 0.5f, (banner.Y0 + banner.Y1) * 0.5f, 2f);
                    if (!anchored)
                    {
                        RollbackSnapshots(touched);
                        MapExtensionIslandArt.ReleaseBorrowed(artImage);
                        if (outlineImage != null) MapExtensionIslandArt.ReleaseBorrowed(outlineImage);
                        _bannerExcludedRects.Clear();
                        MapIconLog.Once("banner-root-" + entry.LandIndex,
                            "cluster root transform not rigid/anchored; banner aborted (state icons keep native root transform)");
                        return false;
                    }
                }
                // 子 art/outline/Button 同框：sizeDelta = 实际 Sprite.rect（228×84），只乘一个 uniform scale
                bool placed = PlaceSpriteFrameInSpace(art, paper, frame, shore.rect.width, shore.rect.height);
                if (placed && outline != null)
                {
                    placed = PlaceSpriteFrameInSpace(outline, paper, frame, shore.rect.width, shore.rect.height);
                }
                if (placed && buttonRect != null && buttonRect != art)
                {
                    placed = PlaceSpriteFrameInSpace(buttonRect, paper, frame, shore.rect.width, shore.rect.height);
                }
                if (!placed)
                {
                    RollbackSnapshots(touched);
                    MapExtensionIslandArt.ReleaseBorrowed(artImage);
                    if (outlineImage != null) MapExtensionIslandArt.ReleaseBorrowed(outlineImage);
                    _bannerExcludedRects.Clear();
                    return false;
                }
                succeeded = TryLocalBox(paper, art, out artBox) && artBox.Width > 1f && artBox.Height > 1f;
                if (succeeded)
                {
                    SyncOverviewLandmark(entry.Cluster, physicalLand);
                    SyncOverviewSeaDecor(entry.Cluster, physicalLand);
                }
                return succeeded;
            }
            catch (Exception e)
            {
                RollbackSnapshots(touched);
                if (artImage != null) MapExtensionIslandArt.ReleaseBorrowed(artImage);
                if (outlineImage != null) MapExtensionIslandArt.ReleaseBorrowed(outlineImage);
                _bannerExcludedRects.Clear();
                MapIconLog.Once("ext-shape-" + e.GetType().Name, "extension shore binding failed: " + e.Message);
                return false;
            }
            finally
            {
                if (!succeeded)
                {
                    DestroyOverviewLandmark(FindOverviewLandmark(entry.Cluster));
                    DestroyOverviewSeaDecorsForLand(entry.Cluster);
                }
            }
        }

        private sealed class OverviewLandmark
        {
            internal UILand Land;
            internal MapTimelineMenuGreece Menu;
            internal GameObject Node;
            internal Image Image;
        }

        private static OverviewLandmark FindOverviewLandmark(UILand land)
        {
            foreach (OverviewLandmark landmark in OverviewLandmarks)
                if (SameInstance(landmark.Land, land)) return landmark;
            return null;
        }

        private static void SyncOverviewLandmark(UILand land, int physicalLand)
        {
            OverviewLandmark landmark = FindOverviewLandmark(land);
            try
            {
                if (!FeatureEnabled() ||
                    !TryGetRegisteredExtensionIndex(land, out int registered) || registered != physicalLand ||
                    !TryGetOwnedMenu(land, out MapTimelineMenuGreece menu, out bool overview) || !overview ||
                    !MapOverviewLandmarkAssets.TryGetSpec(physicalLand, out _, out _, out _, out float x, out float y))
                {
                    DestroyOverviewLandmark(landmark);
                    return;
                }

                RectTransform art = FindArtTransform(land);
                Image terrain = art != null ? art.GetComponent<Image>() : null;
                float factor = art != null ? Mathf.Abs(art.localScale.x) : 0f;
                if (!MapExtensionIslandArt.IsApplied(terrain, MapExtensionIslandArt.ShoreFor(ArtworkLand(physicalLand))) ||
                    !(factor > 0.0001f) || !float.IsFinite(factor) || !MapOverviewLandmarkAssets.TryEnsure(physicalLand))
                {
                    DestroyOverviewLandmark(landmark);
                    return;
                }

                if (landmark == null || landmark.Node == null)
                {
                    DestroyOverviewLandmark(landmark);
                    landmark = new OverviewLandmark { Land = land, Menu = menu,
                        Node = new GameObject(MapOverviewLandmarkAssets.NodeName) };
                    OverviewLandmarks.Add(landmark);
                    landmark.Node.AddComponent<RectTransform>();
                    landmark.Image = landmark.Node.AddComponent<Image>();
                }

                Sprite sprite = MapOverviewLandmarkAssets.SpriteFor(physicalLand);
                RectTransform rect = landmark.Node.GetComponent<RectTransform>();
                Transform root = land.transform;
                Transform parent = root.Find("Map Icons");
                RectTransform parentRect = parent != null ? parent.GetComponent<RectTransform>() : null;
                if (parent == null || !IsUnitScale(parent.localScale) ||
                    (parentRect != null && (parentRect.anchoredPosition.x != 0f || parentRect.anchoredPosition.y != 0f)))
                    parent = root;
                if (rect.parent != parent) rect.SetParent(parent, false);
                if (parent == root) PlaceLandmarkSibling(rect, root);
                landmark.Menu = menu;
                landmark.Node.layer = parent.gameObject.layer;

                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(sprite.rect.width, sprite.rect.height);
                rect.localRotation = Quaternion.identity;
                rect.localScale = new Vector3(factor, factor, 1f);
                rect.anchoredPosition = art.anchoredPosition + new Vector2(x * factor, y * factor);
                landmark.Image.sprite = sprite;
                landmark.Image.raycastTarget = false;
                landmark.Image.color = new Color(1f, 1f, 1f, Mathf.Clamp01(terrain.color.a));
                landmark.Node.SetActive(IsClusterUnlocked(land));
            }
            catch (Exception e)
            {
                DestroyOverviewLandmark(landmark);
                MapIconLog.Once("overview-landmark-" + e.GetType().Name, "overview landmark failed: " + e.Message);
            }
        }

        private static bool IsUnitScale(Vector3 scale) => scale.x == 1f && scale.y == 1f && scale.z == 1f;

        private static void PlaceLandmarkSibling(RectTransform rect, Transform root)
        {
            int index = rect.GetSiblingIndex();
            Transform outline = root.Find("Land Outline Highlight");
            int target = outline != null ? outline.GetSiblingIndex() + 1 : root.childCount;
            for (int i = 0; i < target; i++)
            {
                if (!root.GetChild(i).name.StartsWith("map_cloud", StringComparison.Ordinal)) continue;
                target = i;
                break;
            }
            if (index < target) target--;
            if (index != target) rect.SetSiblingIndex(target);
        }

        private static void DestroyOverviewLandmark(OverviewLandmark landmark)
        {
            if (landmark == null) return;
            OverviewLandmarks.Remove(landmark);
            if (landmark.Node == null) return;
            // Unity defers destruction. Clear the sprite and remove the node from the cluster now.
            try { landmark.Node.SetActive(false); } catch (Exception) { }
            try { if (landmark.Image != null) landmark.Image.sprite = null; } catch (Exception) { }
            try { landmark.Node.transform.SetParent(null, false); } catch (Exception) { }
            DestroyQuiet(landmark.Node);
        }

        private static void DestroyOverviewLandmarks(MapTimelineMenuGreece owner = null)
        {
            for (int i = OverviewLandmarks.Count - 1; i >= 0; i--)
            {
                OverviewLandmark landmark = OverviewLandmarks[i];
                if (owner == null || SameInstance(landmark.Menu, owner)) DestroyOverviewLandmark(landmark);
            }
            if (OverviewLandmarks.Count == 0) MapOverviewLandmarkAssets.Reset();
        }

        private sealed class OverviewSeaDecor
        {
            internal UILand Land;
            internal MapTimelineMenuGreece Menu;
            internal int Slot;
            internal GameObject Node;
            internal Image Image;
        }

        private static OverviewSeaDecor FindOverviewSeaDecor(UILand land, int slot)
        {
            foreach (OverviewSeaDecor decor in OverviewSeaDecors)
                if (decor.Slot == slot && SameInstance(decor.Land, land)) return decor;
            return null;
        }

        private static void SyncOverviewSeaDecor(UILand land, int physicalLand)
        {
            try
            {
                if (!FeatureEnabled() ||
                    !TryGetRegisteredExtensionIndex(land, out int registered) || registered != physicalLand ||
                    !TryGetOwnedMenu(land, out MapTimelineMenuGreece menu, out bool overview) || !overview)
                {
                    DestroyOverviewSeaDecorsForLand(land);
                    return;
                }

                RectTransform art = FindArtTransform(land);
                Image terrain = art != null ? art.GetComponent<Image>() : null;
                float factor = art != null ? Mathf.Abs(art.localScale.x) : 0f;
                if (!MapExtensionIslandArt.IsApplied(terrain, MapExtensionIslandArt.ShoreFor(ArtworkLand(physicalLand))) ||
                    !(factor > 0.0001f) || !float.IsFinite(factor))
                {
                    DestroyOverviewSeaDecorsForLand(land);
                    return;
                }

                Transform root = land.transform;
                RectTransform paper = menu._mainMap != null ? menu._mainMap.GetComponent<RectTransform>() : null;
                bool hasPaper = paper != null && CompactValid(CompactFrame(_worldDomain));
                const float margin = MountIslandCompactLayout.SafeMargin;
                var usable = new MapIconBox(_worldDomain.X0 + margin, _worldDomain.Y0 + margin,
                    _worldDomain.X1 - margin, _worldDomain.Y1 - OverviewButtonBandPx - margin);
                bool unlocked = IsClusterUnlocked(land);

                for (int slot = 0; slot < MapOverviewSeaDecorAssets.SlotsPerLand; slot++)
                {
                    OverviewSeaDecor decor = FindOverviewSeaDecor(land, slot);
                    if (decor != null && decor.Node == null)
                    {
                        DestroyOverviewSeaDecor(decor);
                        decor = null;
                    }
                    if (!MapOverviewSeaDecorAssets.TryGetSpec(physicalLand, slot, out var spec) ||
                        !MapOverviewSeaDecorAssets.TryEnsure(physicalLand, slot))
                    {
                        DestroyOverviewSeaDecor(decor);
                        continue;
                    }

                    if (decor == null)
                    {
                        decor = new OverviewSeaDecor { Land = land, Menu = menu, Slot = slot,
                            Node = new GameObject(MapOverviewSeaDecorAssets.NodeName) };
                        OverviewSeaDecors.Add(decor);
                        decor.Node.SetActive(false);
                        decor.Node.AddComponent<RectTransform>();
                        decor.Image = decor.Node.AddComponent<Image>();
                    }

                    RectTransform rect = decor.Node.GetComponent<RectTransform>();
                    if (rect.parent != root)
                    {
                        rect.SetParent(root, false);
                        rect.SetSiblingIndex(0);
                    }
                    else if (rect.GetSiblingIndex() >= art.GetSiblingIndex()) rect.SetSiblingIndex(0);

                    decor.Menu = menu;
                    decor.Node.layer = root.gameObject.layer;
                    rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                    rect.sizeDelta = new Vector2(spec.Width, spec.Height);
                    rect.localRotation = Quaternion.identity;
                    float scale = factor * spec.ScaleMult;
                    rect.localScale = new Vector3(scale, scale, 1f);
                    rect.anchoredPosition = art.anchoredPosition + new Vector2(spec.OffsetX * factor, spec.OffsetY * factor);
                    decor.Image.sprite = MapOverviewSeaDecorAssets.SpriteFor(physicalLand, slot);
                    decor.Image.raycastTarget = false;
                    decor.Image.color = new Color(1f, 1f, 1f, Mathf.Clamp01(terrain.color.a));

                    bool insideUsable = hasPaper && TryLocalBox(paper, rect, out MapIconBox box) &&
                        CompactValid(CompactFrame(box)) && ContainsBox(usable, box, 0f);
                    decor.Node.SetActive(unlocked && insideUsable);
                }
            }
            catch (Exception e)
            {
                DestroyOverviewSeaDecorsForLand(land);
                MapIconLog.Once("overview-sea-decor-" + e.GetType().Name, "overview sea decor failed: " + e.Message);
            }
        }

        private static void DestroyOverviewSeaDecor(OverviewSeaDecor decor)
        {
            if (decor == null) return;
            OverviewSeaDecors.Remove(decor);
            if (decor.Node != null)
            {
                try { decor.Node.SetActive(false); } catch (Exception) { }
                try { if (decor.Image != null) decor.Image.sprite = null; } catch (Exception) { }
                try { decor.Node.transform.SetParent(null, false); } catch (Exception) { }
                DestroyQuiet(decor.Node);
            }
            if (OverviewSeaDecors.Count == 0) MapOverviewSeaDecorAssets.Reset();
        }

        private static void DestroyOverviewSeaDecorsForLand(UILand land)
        {
            for (int i = OverviewSeaDecors.Count - 1; i >= 0; i--)
                if (SameInstance(OverviewSeaDecors[i].Land, land)) DestroyOverviewSeaDecor(OverviewSeaDecors[i]);
        }

        private static void DestroyOverviewSeaDecors(MapTimelineMenuGreece owner = null)
        {
            for (int i = OverviewSeaDecors.Count - 1; i >= 0; i--)
                if (owner == null || SameInstance(OverviewSeaDecors[i].Menu, owner)) DestroyOverviewSeaDecor(OverviewSeaDecors[i]);
            if (OverviewSeaDecors.Count == 0) MapOverviewSeaDecorAssets.Reset();
        }

        /// <summary>
        /// 扩展几何提交事务失败的统一回滚：本次提交写入的 world 变换/子 rect 快照归还
        /// （RestoreExpansion + RestoreOverview）→ 释放本模块全部 shore/detail 绑定（borrowedImage 恢复
        /// native、保留只读缓存、detail 几何快照归还）。之后不写 applied、不开 reveal：
        /// world 与 detail 都不出现"半新半旧"的混合可见态（诚实整体 fallback，下个周期有界重试）。
        /// </summary>
        private static void FailExtensionCommit()
        {
            try { RestoreExpansion(); } catch (Exception) { }
            try { RestoreOverview(); } catch (Exception) { }
            try { ReleaseShoreState(); } catch (Exception) { }
            _bannerExcludedRects.Clear();
        }

        /// <summary>
        /// 精确礁石锚点：exact 当前 _mainMap 的**直属**装饰 `map_icon_rocks_greece`（sprite 8952，32×28@.5）
        /// 不在 UILand 数组/extension 子树上——按新 shore bbox 的**侧上方**放置并留明确水道；
        /// 只动这一个 rect（Snapshot 快照可逆，world suspend/off/owner 换代原样归还），
        /// paper 同坐标核 viewport / 原 10 art / boat/lightouse / extension 图标区无碰撞；
        /// 无合理水道时诚实 fallback（保持 native 位置、不乱挤、不搬原 10）。
        /// </summary>
        private static void ApplyRocksAnchor(RectTransform paper, MapTimelineMenuGreece menu,
            in MapIconBox domain, List<OverviewEntry> extensions)
        {
            try
            {
                if (paper == null || menu == null || extensions == null || extensions.Count == 0) return;
                RectTransform rocks = FindRocksRect(menu);
                if (rocks == null) return;
                // 有多个扩展岛时，直属 mainMap 的礁石保留原生共享坐标。
                if (extensions.Count > 1)
                {
                    MapIconLog.Once("rocks-common-reference",
                        "rocks anchor skipped with multiple extension islands: shared native decoration keeps common reference");
                    return;
                }
                MapIconBox shore = extensions[0].TargetArtBox;
                if (shore.Width <= 1f || shore.Height <= 1f) return;
                if (!TryLocalBox(paper, rocks, out MapIconBox current) || current.Width <= 1f || current.Height <= 1f)
                {
                    return;
                }
                float w = current.Width;
                float h = current.Height;
                const float gap = 4f;

                // 障碍：全部 native 图形（含原 10 art、Boat/Lighthouse 标记）；排除自有 shore/outline/button 与 rocks 自身。
                var excluded = new List<RectTransform>(_bannerExcludedRects.Count + 1);
                for (int i = 0; i < _bannerExcludedRects.Count; i++) excluded.Add(_bannerExcludedRects[i]);
                excluded.Add(rocks);
                var obstacles = new List<MapIconBox>(64);
                CollectNativeBoxes(paper, paper, obstacles, true, excluded);

                // 侧上方候选（偏侧、明确水道；宽行朝中间时礁石在两侧留出水道）
                float inset = Math.Max(2f, shore.Width * 0.16f);
                float centerX = (shore.X0 + shore.X1) * 0.5f;
                var candidates = new List<MapIconBox>(5)
                {
                    new MapIconBox(shore.X0 + inset, shore.Y1 + gap, shore.X0 + inset + w, shore.Y1 + gap + h),
                    new MapIconBox(shore.X1 - inset - w, shore.Y1 + gap, shore.X1 - inset, shore.Y1 + gap + h),
                    new MapIconBox(centerX - w * 0.5f, shore.Y1 + gap, centerX + w * 0.5f, shore.Y1 + gap + h),
                    new MapIconBox(shore.X0 - w - gap * 0.5f, shore.Y1 - h * 0.5f, shore.X0 - gap * 0.5f, shore.Y1 + h * 0.5f),
                    new MapIconBox(shore.X1 + gap * 0.5f, shore.Y1 - h * 0.5f, shore.X1 + gap * 0.5f + w, shore.Y1 + h * 0.5f),
                };
                for (int c = 0; c < candidates.Count; c++)
                {
                    MapIconBox candidate = candidates[c];
                    if (candidate.Width <= 0f || candidate.Height <= 0f) continue;
                    if (candidate.X0 < domain.X0 || candidate.X1 > domain.X1 ||
                        candidate.Y0 < domain.Y0 || candidate.Y1 > domain.Y1)
                    {
                        continue;   // 不出世界可见域
                    }
                    if (candidate.Intersects(shore, 2f)) continue;   // 与海岸线留明确水道
                    bool clash = false;
                    for (int i = 0; i < obstacles.Count && !clash; i++)
                    {
                        if (candidate.Intersects(obstacles[i], 1.5f)) clash = true;
                    }
                    if (clash) continue;
                    if (TranslateClusterToBox(rocks, paper, candidate))
                    {
                        MapIconLog.Info("rocks anchored above shore: " + Fmt(candidate) +
                            " rocks@(" + rocks.anchoredPosition.x.ToString("0.#") + "," +
                            rocks.anchoredPosition.y.ToString("0.#") + ")");
                        return;
                    }
                }
                MapIconLog.Once("rocks-fallback",
                    "rocks anchor: no clear water candidate; keeping native position (no squeeze)");
            }
            catch (Exception e)
            {
                MapIconLog.Once("rocks-" + e.GetType().Name, "rocks anchor failed: " + e.Message);
            }
        }

        /// <summary>exact 当前 _mainMap 的直属 `map_icon_rocks_greece`（只认直接子节点与精确名）。</summary>
        private static RectTransform FindRocksRect(MapTimelineMenuGreece menu)
        {
            try
            {
                UIMainMap map = menu != null ? menu._mainMap : null;
                Transform root = map != null && map.gameObject != null ? map.gameObject.transform : null;
                if (root == null) return null;
                for (int i = 0; i < root.childCount; i++)
                {
                    Transform child = root.GetChild(i);
                    if (child != null && child.name == "map_icon_rocks_greece") return child as RectTransform;
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>实际 Sprite.rect 的宽高比（含透明 padding）；读不到返回 0（调用方 fail-closed）。</summary>
        private static float SpriteAspect(Sprite sprite)
        {
            if (sprite == null) return 0f;
            try
            {
                Rect rect = sprite.rect;
                if (rect.width > 0.5f && rect.height > 0.5f) return rect.width / rect.height;
            }
            catch (Exception) { }
            return 0f;
        }

        /// <summary>
        /// 把 rect 的显示几何设为“sprite 像素尺寸 × 单一 uniform scale”，并把中心对齐到 space 内的 target 盒。
        /// 比例保证 = 实际 Sprite.rect（sizeDelta 直接取 sprite 尺寸，只乘一个标量）；绝不 sx/sy 各自拉伸。
        /// 经同一 Snapshot 列表可逆。space 与 target 用与旧 PlaceVisualToBox 相同的世界中心换算。
        /// </summary>
        private static bool PlaceSpriteFrameInSpace(RectTransform rect, RectTransform space, in MapIconBox target,
            float spriteWidth, float spriteHeight)
        {
            if (rect == null || space == null || spriteWidth <= 1f || spriteHeight <= 1f) return false;
            if (target.Width <= 0.01f || target.Height <= 0.01f) return false;
            float factor = target.Width / spriteWidth;
            if (!(factor > 0f)) return false;
            if (Math.Abs(target.Height - spriteHeight * factor) > Math.Max(0.5f, target.Height * 0.02f)) return false;
            Vector3 original = rect.localScale;
            rect.sizeDelta = new Vector2(spriteWidth, spriteHeight);
            rect.localScale = new Vector3(
                original.x < 0f ? -factor : factor,
                original.y < 0f ? -factor : factor,
                original.z <= 0f ? 1f : original.z);
            Rect spaceRect = space.rect;
            Vector3 targetWorld = space.TransformPoint(new Vector3(
                (target.X0 + target.X1) * 0.5f + spaceRect.xMin,
                (target.Y0 + target.Y1) * 0.5f + spaceRect.yMin, 0f));
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!TryLocalBox(space, rect, out MapIconBox after)) return false;
                Vector3 currentWorld = space.TransformPoint(new Vector3(
                    (after.X0 + after.X1) * 0.5f + spaceRect.xMin,
                    (after.Y0 + after.Y1) * 0.5f + spaceRect.yMin, 0f));
                Vector3 delta = targetWorld - currentWorld;
                if (delta.sqrMagnitude < 0.0025f) return true;
                Transform parent = rect.parent;
                if (parent != null) delta = InverseTransformVectorSafe(parent, delta);
                Vector2 position = rect.anchoredPosition;
                rect.anchoredPosition = new Vector2(position.x + delta.x, position.y + delta.y);
            }
            return TryLocalBox(space, rect, out _);
        }

        /// <summary>
        /// R4：把 exact 扩展簇**根**整簇刚性平移到 target（banner 锚点）——保持原 scale，只同步根世界位移；
        /// native 标记（Boat/Lighthouse 等）是根的兄弟子树，随根同量移动、尺寸不变。经同一 Snapshot 列表可逆。
        /// 供 ApplyExtensionBanner 与入口探针共同调用（真实方法体，非测试替身）。
        /// </summary>
        internal static bool TranslateClusterToBox(RectTransform clusterRoot, RectTransform paper, in MapIconBox target)
        {
            if (clusterRoot == null || paper == null || target.Width <= 1f || target.Height <= 1f) return false;
            try
            {
                if (!TryLocalBox(paper, clusterRoot, out MapIconBox rootBox) ||
                    rootBox.Width <= 0.5f || rootBox.Height <= 0.5f)
                {
                    return false;
                }
                Snapshot(clusterRoot);
                Rect paperRect = paper.rect;
                Vector3 targetWorld = paper.TransformPoint(new Vector3(
                    (target.X0 + target.X1) * 0.5f + paperRect.xMin,
                    (target.Y0 + target.Y1) * 0.5f + paperRect.yMin, 0f));
                bool moved = false;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (!TryLocalBox(paper, clusterRoot, out MapIconBox after)) break;
                    Vector3 rootWorld = paper.TransformPoint(new Vector3(
                        (after.X0 + after.X1) * 0.5f + paperRect.xMin,
                        (after.Y0 + after.Y1) * 0.5f + paperRect.yMin, 0f));
                    Vector3 delta = targetWorld - rootWorld;
                    if (delta.sqrMagnitude < 0.0025f) { moved = true; break; }
                    Transform parent = clusterRoot.parent;
                    if (parent != null) delta = InverseTransformVectorSafe(parent, delta);
                    Vector2 pos = clusterRoot.anchoredPosition;
                    clusterRoot.anchoredPosition = new Vector2(pos.x + delta.x, pos.y + delta.y);
                    moved = true;
                }
                return moved;
            }
            catch (Exception e)
            {
                MapIconLog.Once("root-translate-" + e.GetType().Name, "cluster root translate failed: " + e.Message);
                return false;
            }
        }

        private static RectTransform FindNamedDescendant(Transform root, string prefix, int maxDepth)
        {
            try
            {
                Transform cursor = root;
                for (int depth = 0; cursor != null && depth <= maxDepth; depth++)
                {
                    for (int i = 0; i < cursor.childCount; i++)
                    {
                        Transform child = cursor.GetChild(i);
                        if (child == null) continue;
                        if (child.name != null && child.name.StartsWith(prefix)) return child.GetComponent<RectTransform>();
                    }
                    cursor = cursor.childCount > 0 ? cursor.GetChild(0) : null;
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>UIMainMapLand 的原生 Button rect（typed；缺失返回 null）。</summary>
        private static RectTransform FindOverviewButtonRect(UILand land)
        {
            try
            {
                UIMainMapLand button = land != null ? land.gameObject.GetComponent<UIMainMapLand>() : null;
                if (button == null || button._button == null) return null;
                return button._button.gameObject.GetComponent<RectTransform>();
            }
            catch (Exception) { return null; }
        }

        /// <summary>为当前视口周期缓存 exact 物理纸引用。</summary>
        private static RectTransform ResolvePhysicalPaper(RectTransform paper)
        {
            bool currentPaper = _viewportCycle?.Paper == paper;
            if (currentPaper && _worldPhysicalPaper != null) return _worldPhysicalPaper;
            RectTransform mapArea = FindAncestorByName(paper != null ? paper.transform : null, "Map Area");
            RectTransform physicalPaper = FindPhysicalPaperImage(mapArea);
            if (currentPaper) _worldPhysicalPaper = physicalPaper;
            return physicalPaper;
        }

        /// <summary>
        /// 定位**真实原生画卷底纸**：Map Area/Background Objects/Image（Tiled Image，
        /// sprite=scroll_map_bg）。带 sprite 名守卫，避免误扩别的 Image；找不到就跳过（不改布局）。
        /// </summary>
        private static RectTransform FindPhysicalPaperImage(RectTransform mapArea)
        {
            if (mapArea == null) return null;
            try
            {
                Transform backdrop = null;
                for (int i = 0; i < mapArea.childCount; i++)
                {
                    Transform child = mapArea.GetChild(i);
                    if (child != null && child.name == "Background Objects") { backdrop = child; break; }
                }
                if (backdrop == null) return null;
                for (int i = 0; i < backdrop.childCount; i++)
                {
                    Transform child = backdrop.GetChild(i);
                    if (child == null || child.name != "Image") continue;
                    RectTransform rect = child.GetComponent<RectTransform>();
                    if (rect == null) return null;
                    try
                    {
                        Image graphic = child.GetComponent<Image>();
                        if (graphic != null && graphic.sprite != null)
                        {
                            string name = graphic.sprite.name;
                            if (!string.IsNullOrEmpty(name) &&
                                name.IndexOf("scroll_map_bg", StringComparison.Ordinal) < 0)
                            {
                                // 不是画卷底纸（biome 变体命名也含 scroll_map_bg 前缀）：不碰。
                                return null;
                            }
                        }
                    }
                    catch (Exception) { }
                    return rect;
                }
            }
            catch (Exception e)
            {
                MapIconLog.Once("paper-image-" + e.GetType().Name, "physical paper lookup failed: " + e.Message);
            }
            return null;
        }

        /// <summary>
        /// rect 中心对齐 mask/地图区中心：用真实 world 中心差换算到父级本地单位后平移
        /// （快照可逆）。不依赖任何硬编码偏移；父级无 mask 也不影响本换算。
        /// paper 与真实底纸共用同一实现（r3 = paper，r5 = 底纸）。
        /// </summary>
        private static void AlignPaperToViewportCenter(RectTransform paper, RectTransform viewport)
        {
            if (paper == null || viewport == null) return;
            RectTransform parent = paper.parent as RectTransform;
            if (parent == null) return;
            try
            {
                Vector3 paperCenter = paper.TransformPoint(paper.rect.center);
                Vector3 viewCenter = viewport.TransformPoint(viewport.rect.center);
                Vector3 delta = InverseTransformVectorSafe(parent, viewCenter - paperCenter);
                if (delta.sqrMagnitude < 0.0001f) return;
                Snapshot(paper);
                paper.anchoredPosition = paper.anchoredPosition + new Vector2(delta.x, delta.y);
                MapIconLog.Info("paper center aligned to viewport: delta=(" + delta.x.ToString("0.##") + "," +
                    delta.y.ToString("0.##") + ")");
            }
            catch (Exception e)
            {
                MapIconLog.Once("align-" + e.GetType().Name, "paper align failed: " + e.Message);
            }
        }

        /// <summary>
        /// 可逆收缩/扩张（r10）：与 GrowTo 同一中心保持与快照语义，但允许缩小（mask clamp 专用）。
        /// GrowTo 继续只承担"扩大"职责，不用它执行收缩。
        /// </summary>
        private static void ResizeExact(RectTransform rect, float width, float height)
        {
            if (rect == null || width <= 0f || height <= 0f) return;
            if (Mathf.Abs(rect.rect.width - width) < 0.01f && Mathf.Abs(rect.rect.height - height) < 0.01f) return;

            RectTransform parent = rect.parent as RectTransform;
            bool hasCenter = false;
            Vector2 centerBefore = Vector2.zero;
            if (parent != null && TryLocalBox(parent, rect, out MapIconBox before))
            {
                centerBefore = new Vector2((before.X0 + before.X1) * 0.5f, (before.Y0 + before.Y1) * 0.5f);
                hasCenter = true;
            }

            Snapshot(rect);
            rect.sizeDelta = new Vector2(rect.sizeDelta.x + (width - rect.rect.width),
                rect.sizeDelta.y + (height - rect.rect.height));

            if (hasCenter && TryLocalBox(parent, rect, out MapIconBox after))
            {
                Vector2 centerAfter = new Vector2((after.X0 + after.X1) * 0.5f, (after.Y0 + after.Y1) * 0.5f);
                rect.anchoredPosition = rect.anchoredPosition + (centerBefore - centerAfter);
            }
        }

        /// <summary>只增不减；扩到目标尺寸并保持中心不动（快照可逆）。</summary>
        private static void GrowTo(RectTransform rect, float width, float height)
        {
            if (rect == null) return;
            if (rect.rect.width >= width - 0.01f && rect.rect.height >= height - 0.01f) return;

            RectTransform parent = rect.parent as RectTransform;
            bool hasCenter = false;
            Vector2 centerBefore = Vector2.zero;
            if (parent != null && TryLocalBox(parent, rect, out MapIconBox before))
            {
                centerBefore = new Vector2((before.X0 + before.X1) * 0.5f, (before.Y0 + before.Y1) * 0.5f);
                hasCenter = true;
            }

            Snapshot(rect);
            float dw = width - rect.rect.width;
            float dh = height - rect.rect.height;
            if (dw > 0f) rect.sizeDelta = new Vector2(rect.sizeDelta.x + dw, rect.sizeDelta.y);
            if (dh > 0f) rect.sizeDelta = new Vector2(rect.sizeDelta.x, rect.sizeDelta.y + dh);

            if (hasCenter && TryLocalBox(parent, rect, out MapIconBox after))
            {
                Vector2 centerAfter = new Vector2((after.X0 + after.X1) * 0.5f, (after.Y0 + after.Y1) * 0.5f);
                rect.anchoredPosition = rect.anchoredPosition + (centerBefore - centerAfter);
            }
        }

        private static void Snapshot(RectTransform rect)
        {
            for (int i = 0; i < Expanded.Count; i++)
            {
                if (Expanded[i].Rect == rect) return;
            }
            Expanded.Add(new RectSnapshot
            {
                Rect = rect,
                SizeDelta = rect.sizeDelta,
                AnchoredPosition = rect.anchoredPosition,
                LocalScale = rect.localScale,
            });
        }

        /// <summary>detail 专属快照队列（与 world Expanded 分离）：SuspendWorldGeometry/RestoreExpansion 不碰它。</summary>
        private static void SnapshotDetail(RectTransform rect)
        {
            for (int i = 0; i < _detailSnapshots.Count; i++)
            {
                if (_detailSnapshots[i].Rect == rect) return;
            }
            _detailSnapshots.Add(new RectSnapshot
            {
                Rect = rect,
                SizeDelta = rect.sizeDelta,
                AnchoredPosition = rect.anchoredPosition,
                LocalScale = rect.localScale,
            });
        }

        /// <summary>恢复 detail 快照（owner 收尾 / detail 换代）：把自有 detail 几何原样归还。</summary>
        private static void RestoreDetailSnapshots()
        {
            for (int i = 0; i < _detailSnapshots.Count; i++)
            {
                RestoreSnapshot(_detailSnapshots[i]);
            }
            _detailSnapshots.Clear();
        }

        /// <summary>回滚本函数刚写入的 detail rect（只碰 touched 中的 rect；从 detail 队列移除）。</summary>
        private static void RollbackDetailSnapshots(List<RectTransform> touched)
        {
            if (touched == null || touched.Count == 0) return;
            for (int i = _detailSnapshots.Count - 1; i >= 0; i--)
            {
                RectSnapshot snapshot = _detailSnapshots[i];
                if (snapshot.Rect == null) { _detailSnapshots.RemoveAt(i); continue; }
                bool ours = false;
                for (int t = 0; t < touched.Count; t++)
                {
                    if (ReferenceEquals(touched[t], snapshot.Rect)) { ours = true; break; }
                }
                if (!ours) continue;
                RestoreSnapshot(snapshot);
                _detailSnapshots.RemoveAt(i);
            }
        }

        /// <summary>回滚本函数刚写入的 world rect（只碰 touched 中的 rect；从 Expanded 队列移除）。</summary>
        private static void RollbackSnapshots(List<RectTransform> touched)
        {
            if (touched == null || touched.Count == 0) return;
            for (int i = Expanded.Count - 1; i >= 0; i--)
            {
                RectSnapshot snapshot = Expanded[i];
                if (snapshot.Rect == null) { Expanded.RemoveAt(i); continue; }
                bool ours = false;
                for (int t = 0; t < touched.Count; t++)
                {
                    if (ReferenceEquals(touched[t], snapshot.Rect)) { ours = true; break; }
                }
                if (!ours) continue;
                RestoreSnapshot(snapshot);
                Expanded.RemoveAt(i);
            }
        }

        private static void RestoreSnapshot(RectSnapshot snapshot)
        {
            if (snapshot.Rect == null) return;
            try
            {
                snapshot.Rect.sizeDelta = snapshot.SizeDelta;
                snapshot.Rect.anchoredPosition = snapshot.AnchoredPosition;
                if (snapshot.LocalScale.x > 0f && snapshot.LocalScale.y > 0f)
                {
                    snapshot.Rect.localScale = snapshot.LocalScale;
                }
            }
            catch (Exception) { }
        }

        /// <summary>detail 几何是否仍在本模块的目标态（sizeDelta = 实际 Sprite.rect + uniform scale）。</summary>
        private static bool DetailGeometryApplied(RectTransform art, float spriteWidth, float spriteHeight)
        {
            if (art == null || spriteWidth <= 1f || spriteHeight <= 1f) return false;
            Vector2 size = art.sizeDelta;
            if (Math.Abs(size.x - spriteWidth) > 0.5f || Math.Abs(size.y - spriteHeight) > 0.5f) return false;
            Vector3 scale = art.localScale;
            float sx = Math.Abs(scale.x);
            float sy = Math.Abs(scale.y);
            return sx > 0.0001f && Math.Abs(sx - sy) <= 0.002f;
        }

        private static void RestoreExpansion()
        {
            for (int i = 0; i < Expanded.Count; i++)
            {
                RectSnapshot snapshot = Expanded[i];
                if (snapshot.Rect == null) continue;
                try
                {
                    snapshot.Rect.sizeDelta = snapshot.SizeDelta;
                    snapshot.Rect.anchoredPosition = snapshot.AnchoredPosition;
                    if (snapshot.LocalScale.x > 0f && snapshot.LocalScale.y > 0f)
                    {
                        snapshot.Rect.localScale = snapshot.LocalScale;
                    }
                }
                catch (Exception) { }
            }
            Expanded.Clear();
        }

        private static void RestoreOverview(MapTimelineMenuGreece owner = null)
        {
            DestroyOverviewLandmarks(owner);
            DestroyOverviewSeaDecors(owner);
            for (int i = 0; i < Overview.Count; i++)
            {
                OverviewEntry entry = Overview[i];
                if (entry.Rect == null) continue;
                try
                {
                    entry.Rect.anchoredPosition = entry.AnchoredPosition;
                    entry.Rect.localScale = entry.LocalScale;
                }
                catch (Exception) { }
            }
            Overview.Clear();
            _overviewApplied = false;
            _overviewLandCount = -1;
            _overviewExtensionLand = null;
            _overviewAppliedSignature = long.MinValue;
            _overviewPaper = null;
            _overviewMasks.Clear();
        }

        // ------------------------------------------------------------------ views

        /// <summary>
        /// 取/建 view（仅登记扩展资源路径调用，issue-156）：ON+owned 期间即便当次数组为空或数据不可用
        /// 也要有 view——它是「该 land 原生资源槽已被本功能接管」的唯一凭据（R1 缺陷 3 修复点）。
        /// 创建即写入 CapturedExtension：统一归还处（DropView/prune/Invalidate）据此判定
        /// 「还原原生槽 vs 只清账」；清理资格绝不依赖当前 registry 是否仍登记
        /// （ClearLands 会先清登记，真实 captured 责任仍须归还）。
        /// </summary>
        private static MapMountIconView EnsureView(MapMountIconView view, UILand land, int landIndex, bool overview)
        {
            if (view != null) return view;
            view = new MapMountIconView
            {
                Land = land,
                Overview = overview,
                LandIndex = landIndex,
                CapturedExtension = true,
            };
            Views.Add(view);
            return view;
        }

        private static MapMountIconView FindView(UILand land, bool prune)
        {
            for (int i = Views.Count - 1; i >= 0; i--)
            {
                MapMountIconView view = Views[i];
                if (view == null) { Views.RemoveAt(i); continue; }
                if (view.Land == land) return view;
                if (prune && view.Land == null)
                {
                    ReturnSuppression(view);
                    Views.RemoveAt(i);
                }
            }
            return null;
        }

        /// <summary>只销毁绑定该 view 的 detail pager（overview 刷新不影响 detail 页；两 slot 互不牵连）。</summary>
        private static void DestroyDetailPagerFor(MapMountIconView view)
        {
            for (int i = 0; i < _detailPagers.Length; i++)
            {
                DetailPager pager = _detailPagers[i];
                if (pager == null) continue;
                if (view != null && !ReferenceEquals(pager.View, view)) continue;
                DestroyDetailPagerAt(i);
            }
        }

        /// <summary>整代撤销（OnDisable/Teardown/WithdrawIcons）：销毁全部 tuple 的 pager。</summary>
        private static void DestroyDetailPager()
        {
            for (int i = 0; i < _detailPagers.Length; i++) DestroyDetailPagerAt(i);
        }

        /// <summary>销毁单个 tuple slot 的 pager（回调清空 + root 安静销毁）。</summary>
        private static void DestroyDetailPagerAt(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _detailPagers.Length) return;
            DetailPager pager = _detailPagers[slotIndex];
            _detailPagers[slotIndex] = null;
            if (pager == null) return;
            try { if (pager.Prev != null) pager.Prev.onClick = new Button.ButtonClickedEvent(); } catch (Exception) { }
            try { if (pager.Next != null) pager.Next.onClick = new Button.ButtonClickedEvent(); } catch (Exception) { }
            DestroyQuiet(pager.Root);
        }

        /// <summary>pager 仍是本 tuple slot 的当前 pager（被替换/已销毁的旧回调无权）。</summary>
        private static bool IsCurrentDetailPager(DetailPager pager)
        {
            if (pager == null) return false;
            int slot = SlotIndexOfLand(pager.PhysicalLand);
            return slot >= 0 && ReferenceEquals(_detailPagers[slot], pager);
        }

        /// <summary>实际请求列表 signature：fingerprint(kind/type/arrayIndex/order) ⊕ source 名与自身尺寸。</summary>
        private static int DetailRequestSignature(int landIndex, List<MapIconRequest> requests, List<UIMapIcon> sources)
        {
            unchecked
            {
                int hash = MapIconPlanFingerprint.Compute(landIndex, false, requests);
                if (sources != null)
                {
                    for (int i = 0; i < sources.Count; i++)
                    {
                        UIMapIcon source = sources[i];
                        string name = null;
                        try { name = source != null ? source.name : null; } catch (Exception) { name = null; }
                        hash = hash * 31 + (name != null ? name.GetHashCode() : 0);
                        hash = hash * 31 + (TryIconSize(source, out float w, out float h)
                            ? (int)(w * 100f) * 397 + (int)(h * 100f) : 0);
                    }
                }
                return hash;
            }
        }

        private static int ReadFocusedLandUi(MapTimelineMenuGreece menu)
        {
            try { return menu != null ? menu.focusedLand : int.MinValue; }
            catch (Exception) { return int.MinValue; }
        }

        private static int ReadOpenWorldState(MapTimelineMenuGreece menu)
        {
            try { return menu != null ? (int)menu._openWorldMapState : int.MinValue; }
            catch (Exception) { return int.MinValue; }
        }

        private static int ReadFocusedReignIndex(MapTimelineMenuGreece menu)
        {
            try { return menu != null ? menu.focusedReign : -1; }
            catch (Exception) { return -1; }
        }

        /// <summary>浏览 reign 解析（与 TryNativeRefreshOverview 同口径）：0=currentReign；
        /// &gt;0=previousReigns[Count-focus]；越界/null/unknown 拒绝，绝不回退 currentReign。</summary>
        private static bool TryResolveFocusedReign(int focus, out CampaignSaveData.ReignInfo reign)
        {
#if MONO
            reign = default;
#else
            reign = null;
#endif
            try
            {
                CampaignSaveData campaign = CampaignSaveData.current;
                if (campaign == null || focus < 0) return false;
                if (focus == 0)
                {
                    reign = campaign.currentReign;
#if MONO
                    return true;
#else
                    return reign != null;
#endif
                }
                Il2CppSystem.Collections.Generic.List<CampaignSaveData.ReignInfo> previous = null;
                try { previous = campaign.previousReigns; } catch (Exception) { }
                if (previous == null) return false;
                int previousCount = 0;
                try { previousCount = previous.Count; } catch (Exception) { }
                if (!MapOverviewRefresh.TryResolvePreviousIndex(focus, previousCount, out int previousIndex)
                    || previousIndex == MapOverviewRefresh.CurrentReign)
                {
                    return false;
                }
#if MONO
                reign = previous[previousIndex];
                return true;
#else
                reign = previous[previousIndex];
                return reign != null;
#endif
            }
#if MONO
            catch (Exception) { reign = default; return false; }
#else
            catch (Exception) { reign = null; return false; }
#endif
        }

        private static int ReadReignIndex()
        {
            try
            {
                CampaignSaveData campaign = CampaignSaveData.current;
                return campaign != null ? campaign.reign : -1;
            }
            catch (Exception) { return -1; }
        }

        private static CampaignSaveData.ReignInfo ReadFreshReign()
        {
            try
            {
                CampaignSaveData campaign = CampaignSaveData.current;
#if MONO
                return campaign != null ? campaign.currentReign : default;
#else
                return campaign != null ? campaign.currentReign : null;
#endif
            }
            catch (Exception) { return default; }
        }

        private static Text FindPagerTextSource(GameObject styleSource, MapTimelineMenuGreece menu)
        {
            Text template = SelectText(styleSource.GetComponentsInChildren<Text>(true));
            if (template != null) return template;
            template = SelectText(menu.GetComponentsInChildren<Text>(true));
            if (template != null) return template;

            Transform root = menu.transform;
            while (root.parent != null) root = root.parent;
            return SelectText(root.GetComponentsInChildren<Text>(true));

            Text SelectText(IEnumerable<Text> candidates)
            {
                if (candidates == null) return null;
#if BIE || ANDROID
                Text best = null;
                int bestScore = -1;
#endif
                foreach (Text candidate in candidates)
                {
                    if (candidate == null || candidate.gameObject == null || IsUnderOwnHolder(candidate.transform)) continue;
#if BIE || ANDROID
                    bool localized = false;
                    bool hasLayout = false;
                    foreach (Component component in candidate.GetComponents<Component>())
                    {
                        string name = PagerComponentTypeName(component);
                        if (name == "LocalizedText") localized = true;
                        if (name == "ContentSizeFitter" || name == "LayoutElement") hasLayout = true;
                    }
                    int score = (localized ? 0 : 4) + (hasLayout ? 0 : 2);
                    Font font = candidate.font;
                    if (font != null)
                    {
                        score++;
                        if (font.dynamic && font.name != "stgotic") score += 2;
                    }
                    if (score <= bestScore) continue;
                    best = candidate;
                    bestScore = score;
#else
                    return candidate;
#endif
                }
#if BIE || ANDROID
                return best;
#else
                return null;
#endif
            }
        }

#if BIE || ANDROID
        private static string PagerComponentTypeName(Component component)
        {
            if (component == null) return null;
#if MONO
            return component.GetType().Name;
#else
            return component.GetIl2CppType()?.Name;
#endif
        }
#endif

        /// <summary>克隆原生按钮样式（保游戏字体/style），立即清掉克隆体上的旧 listener。</summary>
        private static Button ClonePagerButton(GameObject styleSource, RectTransform parent, float x, string label)
        {
            GameObject clone = null;
            try
            {
                clone = UnityEngine.Object.Instantiate(styleSource, parent, false);
                clone.name = "KEM_DetailPagerButton";
                RectTransform rect = clone.GetComponent<RectTransform>();
                if (rect != null)
                {
                    rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                    rect.anchoredPosition = new Vector2(x, 0f);
                }
                Button button = clone.GetComponent<Button>();
                if (button == null)
                {
                    var buttons = clone.GetComponentsInChildren<Button>(true);
                    if (buttons != null && buttons.Length > 0) button = buttons[0];
                }
                if (button == null)
                {
                    DestroyQuiet(clone);
                    return null;
                }
                button.interactable = true;
                button.onClick = new Button.ButtonClickedEvent();   // 旧回调（原岛导航）立即丢弃
#if BIE || ANDROID
                Navigation nav = button.navigation;
                nav.mode = Navigation.Mode.None;
                button.navigation = nav;
#endif
                var texts = clone.GetComponentsInChildren<Text>(true);
                if (texts != null && texts.Length > 0) texts[0].text = label;
                else if (rect != null)
                {
                    Vector3 scale = rect.localScale;
                    float sx = Mathf.Abs(scale.x) > 0.01f ? Mathf.Abs(scale.x) : 1f;
                    float sy = Mathf.Abs(scale.y) > 0.01f ? Mathf.Abs(scale.y) : 1f;
                    float sz = Mathf.Abs(scale.z) > 0.01f ? Mathf.Abs(scale.z) : 1f;
                    rect.localScale = new Vector3(x > 0f ? -sx : sx, sy, sz);
                }
                clone.SetActive(true);
                return button;
            }
            catch (Exception)
            {
                DestroyQuiet(clone);
                return null;
            }
        }

        /// <summary>页标签：克隆原生 Text 节点自身（不带按钮行为），保字体/style。</summary>
        private static Text ClonePagerLabel(Text template, RectTransform parent)
        {
            if (template == null || template.gameObject == null) return null;
            GameObject clone = null;
            try
            {
                clone = UnityEngine.Object.Instantiate(template.gameObject, parent, false);
                clone.name = "KEM_DetailPagerLabel";
                Text text = clone.GetComponent<Text>();
                if (text == null)
                {
                    DestroyQuiet(clone);
                    return null;
                }
#if BIE || ANDROID
                foreach (Component component in clone.GetComponents<Component>())
                {
                    string name = PagerComponentTypeName(component);
                    if (name != "LocalizedText" && name != "ContentSizeFitter" && name != "LayoutElement") continue;
                    Behaviour behaviour = component.TryCast<Behaviour>();
                    if (behaviour != null) behaviour.enabled = false;
                    UnityEngine.Object.Destroy(component);
                }
#endif
                RectTransform rect = clone.GetComponent<RectTransform>();
                if (rect != null)
                {
                    rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                    rect.anchoredPosition = Vector2.zero;
                    rect.localScale = Vector3.one;
                    rect.sizeDelta = new Vector2(48f, 20f);
                }
                text.text = string.Empty;
                text.raycastTarget = false;
                text.color = new Color(0.22f, 0.17f, 0.12f, 1f);
#if BIE || ANDROID
                text.alignment = TextAnchor.MiddleCenter;
                text.fontSize = 8;
                text.resizeTextForBestFit = false;
                text.horizontalOverflow = HorizontalWrapMode.Overflow;
                text.verticalOverflow = VerticalWrapMode.Overflow;
#endif
                clone.SetActive(true);
                return text;
            }
            catch (Exception)
            {
                DestroyQuiet(clone);
                return null;
            }
        }

        private static void UpdatePagerLabel(DetailPager pager)
        {
            if (pager == null) return;
            try
            {
                if (pager.Label != null) pager.Label.text = (pager.PageIndex + 1) + "/" + pager.Pages;
                if (pager.Prev != null) pager.Prev.interactable = pager.PageIndex > 0;
                if (pager.Next != null) pager.Next.interactable = pager.PageIndex < pager.Pages - 1;
            }
            catch (Exception) { }
        }

        /// <summary>
        /// 私有 owned 分页器：prev/next 与页标签均为原生 Button/Text **克隆**（保游戏字体/style），
        /// onClick 全部替换为自有事件；不借用/不修改原生 left/right 岛导航按钮 callback。
        /// </summary>
        private static bool CreateDetailPager(MapMountIconView view, UILand land, int landIndex,
            MapTimelineMenuGreece menu, List<MapIconRequest> requests, List<UIMapIcon> sources, int requestCount,
            int pageIndex, int pages, int perPage, int baseFingerprint, int effectiveFingerprint)
        {
            GameObject root = null;
            try
            {
                if (view == null || view.Holder == null || land == null || menu == null) return false;
                int pagerSlot = SlotIndexOfLand(landIndex);
                if (pagerSlot < 0) return false;
                if (!ExtensionIslandMap.TryGetDetailTokenForLand(landIndex, out object ownerToken) || ownerToken == null)
                {
                    return false;
                }
                GameObject styleSource = null;
                try
                {
                    Button nativeButton = menu.leftButton != null ? menu.leftButton : menu.confirmButton;
                    styleSource = nativeButton != null ? nativeButton.gameObject : null;
                }
                catch (Exception) { styleSource = null; }
                if (styleSource == null) return false;   // 无原生样式：不造 GUILabel/字体（诚实放弃）
                RectTransform holderRect = view.Holder.GetComponent<RectTransform>();
                if (holderRect == null) return false;
                // 稳定宿主：exact owned detail UILand 的 RectTransform（与 holder 同坐标系，但**独立于每页 holder**）——
                // 翻页销毁旧 holder 不会连带销毁 pager 按钮/标签（first Next 之后页仍可达）。
                RectTransform stableHost = null;
                try
                {
                    stableHost = land != null && land.gameObject != null
                        ? land.gameObject.GetComponent<RectTransform>() : null;
                }
                catch (Exception) { stableHost = null; }
                if (stableHost == null) return false;
                Text template = FindPagerTextSource(styleSource, menu);
                if (template == null) return false;

                var pager = new DetailPager
                {
                    PageIndex = pageIndex,
                    Pages = pages,
                    PerPage = perPage,
                    RequestCount = requestCount,
                    Fingerprint = effectiveFingerprint,
                    BaseFingerprint = baseFingerprint,
                    RequestSignature = DetailRequestSignature(landIndex, requests, sources),
                    FocusIndex = ReadFocusedReignIndex(menu),
                    // 交互契约（非 observed）：本 tuple 的 UI 焦点与单岛态——world 预建期 actual 焦点是
                    // 原生 UI9/state0，点击时才要求 actual 达到契约值（expected 不冒称当前观测）。
                    ExpectedFocusedLandUi = ExtensionIslandMapPlan.TryGetSlotUi(ExtensionIslandRuntime.CurrentBiomeIndex, landIndex, out int expectedUi)
                        ? expectedUi : -1,
                    ExpectedOpenWorldState = MapOverviewPresentationPolicy.ShowingSingleIsland,
                    View = view,
                    Menu = menu,
                    Map = menu != null ? menu._mainMap : null,
                    Land = land,
                    PhysicalLand = landIndex,
                    OwnerToken = ownerToken,
                    ReignIndex = ReadReignIndex(),
                };
                root = new GameObject("KEM_DetailPager");
                root.SetActive(false);
                RectTransform rootRect = root.AddComponent<RectTransform>();
                rootRect.SetParent(stableHost, false);
                rootRect.anchorMin = new Vector2(0.5f, 0f);
                rootRect.anchorMax = new Vector2(0.5f, 0f);
                rootRect.pivot = new Vector2(0.5f, 0f);
                rootRect.sizeDelta = new Vector2(120f, 24f);
                rootRect.anchoredPosition = new Vector2(0f, 4f);
                rootRect.localScale = Vector3.one;

                pager.Root = root;
                pager.Prev = ClonePagerButton(styleSource, rootRect, -36f, "◀");
                pager.Next = ClonePagerButton(styleSource, rootRect, 36f, "▶");
                pager.Label = ClonePagerLabel(template, rootRect);
                if (pager.Prev == null || pager.Next == null || pager.Label == null)
                {
                    DestroyQuiet(root);
                    return false;
                }
#if MONO
                pager.Prev.onClick.AddListener(() => OnDetailPageStep(pager, -1));
#else
                pager.Prev.onClick.AddListener((UnityAction)(System.Action)(() => OnDetailPageStep(pager, -1)));
#endif
#if MONO
                pager.Next.onClick.AddListener(() => OnDetailPageStep(pager, 1));
#else
                pager.Next.onClick.AddListener((UnityAction)(System.Action)(() => OnDetailPageStep(pager, 1)));
#endif
                UpdatePagerLabel(pager);
                DestroyDetailPagerAt(pagerSlot);   // exact-slot 替换：旧 pager 回调清空，不占本 tuple 槽位
                root.SetActive(true);
                _detailPagers[pagerSlot] = pager;
                return true;
            }
            catch (Exception e)
            {
                DestroyQuiet(root);
                MapIconLog.Once("detail-pager-create-" + e.GetType().Name, "detail pager create failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 翻页点击：hard stale（pager 仍是本 slot 当前、view 代次/fingerprint、浏览 reign、owner menu、
        /// reign int、注册 token、派发桥 live）任一失效即 no-op 并清本 slot pager；通过后 actual
        /// focus/state 未达本 tuple 交互契约只**拒绝本次动作**、保留 per-slot 缓存（迟到点击不清 pager）。
        /// </summary>
        private static void OnDetailPageStep(DetailPager pager, int delta)
        {
            try
            {
                if (!IsCurrentDetailPager(pager)) return;   // 旧回调/被替换 pager 无权
                MapMountIconView view = FindView(pager.Land, false);
                if (view == null || view.Holder == null || view.Overview)
                {
                    DestroyDetailPagerAt(SlotIndexOfLand(pager.PhysicalLand));
                    return;
                }
                // hard stale 先行清理（代次/浏览 reign/owner/reign int/注册 token/派发桥任一失效即清本 slot）。
                if (view.Fingerprint != pager.Fingerprint) { DestroyDetailPagerFor(view); return; }
                if (ReadFocusedReignIndex(pager.Menu) != pager.FocusIndex) { DestroyDetailPagerFor(view); return; }
                if (!ExtensionIslandMap.IsActiveMenu(pager.Menu)) { DestroyDetailPagerFor(view); return; }
                if (ReadReignIndex() != pager.ReignIndex) { DestroyDetailPagerFor(view); return; }
                if (!ExtensionIslandMap.TryGetDetailTokenForLand(pager.PhysicalLand, out object token)
                    || !ReferenceEquals(token, pager.OwnerToken))
                {
                    DestroyDetailPagerFor(view);
                    return;
                }
                // exact 派发桥（不用 aggregate）：token 必须是本 tuple 当前登记的 detail token（撤销即置 null），
                // capture 的 menu/map/land 与登记一致、ActiveMap 仍是该 menu、tuple 仍 Available。
                if (!ExtensionIslandMap.TryGetLiveTuple(pager.OwnerToken, pager.Land, pager.Menu, pager.Map, out _))
                {
                    DestroyDetailPagerFor(view);
                    return;
                }
                // 软交互契约门（P2/r3）：actual 焦点/状态未到本 tuple 的 expected（UI10/11 + 单岛态）只是
                // **本次不具交互资格**——per-slot 缓存仍有效（用户看 B/world 时 A 是合法缓存），迟到点击
                // 仅拒绝本次动作、保留 pager；无 UpdateLand 回 A 后仍可翻页。放在 hard stale 之后，
                // 不因 focus 不匹配而放过上面的清理。
                if (ReadFocusedLandUi(pager.Menu) != pager.ExpectedFocusedLandUi) return;
                if (ReadOpenWorldState(pager.Menu) != pager.ExpectedOpenWorldState) return;
                int next = pager.PageIndex + delta;
                if (next < 0 || next >= pager.Pages) return;
                DetailPageRebuildOutcome outcome = RebuildDetailPageIcons(view, pager, next);
                if (outcome == DetailPageRebuildOutcome.RolledBack)
                {
                    // 事务已回滚且上下文仍有效：保旧页/fingerprint/pageIndex/pager，用户可继续操作（无自动 retry）。
                    return;
                }
                if (outcome == DetailPageRebuildOutcome.Stale)
                {
                    // 上下文/内容/几何已变：显式 invalidate，让正常数据回调全量重建（不留"仅首页无按钮"缓存）。
                    view.Fingerprint = int.MinValue;
                    view.FailedFingerprint = int.MinValue;
                    DestroyDetailPagerFor(view);
                }
            }
            catch (Exception e)
            {
                MapIconLog.Once("detail-pager-step-" + e.GetType().Name, "detail pager step failed: " + e.Message);
            }
        }

        /// <summary>同页重建结果：RolledBack = 上下文仍有效但事务回滚（保旧页/pager/fingerprint/pageindex）；
        /// Stale = 上下文/内容/几何已变（销 pager 并显式 invalidate fingerprint）。</summary>
        private enum DetailPageRebuildOutcome
        {
            Committed,
            RolledBack,
            Stale
        }

        /// <summary>同页重建：只重排该页 icons（当次实际请求集/真实 blockers；放不下则不部分展示）。</summary>
        private static DetailPageRebuildOutcome RebuildDetailPageIcons(MapMountIconView view, DetailPager pager, int pageIndex)
        {
            try
            {
                // 浏览 reign：以 pager 捕获的 focus 解析（0=current，>0=previousReigns[Count-focus]，越界/null 拒绝，
                // 绝不回退 currentReign）；不缓存 boxed ReignInfo proxy。
                if (!TryResolveFocusedReign(pager.FocusIndex, out CampaignSaveData.ReignInfo reign)) return DetailPageRebuildOutcome.Stale;
                if (!TryResolveDetailResources(pager.Land, pager.PhysicalLand, reign, pager.FocusIndex == 0,
                        out int steedCount, out int hermitCount, out int statueCount, out _, out _))
                {
                    return DetailPageRebuildOutcome.Stale;
                }
                BuildRequests(pager.Land, pager.PhysicalLand, steedCount, hermitCount, statueCount,
                    out List<MapIconRequest> requests, out List<UIMapIcon> sources);
                AppendExtensionHermitRequests(pager.Land, pager.PhysicalLand, requests, sources);
                if (requests.Count != pager.RequestCount) return DetailPageRebuildOutcome.Stale;   // 内容变化：交回正常刷新路径
                // 实际列表 signature（kind/type/arrayIndex/order + source 名与尺寸）必须与建 pager 时一致。
                if (DetailRequestSignature(pager.PhysicalLand, requests, sources) != pager.RequestSignature) return DetailPageRebuildOutcome.Stale;
                if (!TryBuildDetailPageContext(pager.Land, out DetailPageContext context)) return DetailPageRebuildOutcome.Stale;
                int offset = pageIndex * pager.PerPage;
                var subset = new List<MapIconRequest>(pager.PerPage);
                for (int i = offset; i < requests.Count && subset.Count < pager.PerPage; i++) subset.Add(requests[i]);
                var placements = new List<MapIconPlacement>(subset.Count);
                if (!TryPlanDetailSubset(context, subset, placements, out _, out int failed)
                    || failed > 0 || placements.Count != subset.Count)
                {
                    return DetailPageRebuildOutcome.Stale;   // 该页放不下：保持当前页，不部分展示
                }
                RectTransform holderRect = view.Holder != null ? view.Holder.GetComponent<RectTransform>() : null;
                if (holderRect == null) return DetailPageRebuildOutcome.Stale;
                // 新页先建到**临时 inactive holder**（同 space/同 rect）：全部 SpawnIcon 完成且身份未变才切换；
                // 失败只销毁临时 clone，旧页/pager 原样保留（无半页、不提前 destroy 旧 icons）。
                var tempGo = new GameObject("KEM_MapResourceIcons_page");
                tempGo.SetActive(false);
                RectTransform tempRect = tempGo.AddComponent<RectTransform>();
                tempRect.SetParent(holderRect.parent, false);
                tempRect.anchorMin = holderRect.anchorMin;
                tempRect.anchorMax = holderRect.anchorMax;
                tempRect.pivot = holderRect.pivot;
                tempRect.sizeDelta = holderRect.sizeDelta;
                tempRect.anchoredPosition = holderRect.anchoredPosition;
                tempRect.localScale = Vector3.one;
                var tempIcons = new List<UIMapIcon>(placements.Count);
                var tempCustomTypes = new List<int>(placements.Count);
                for (int i = 0; i < placements.Count; i++)
                {
                    MapIconPlacement placement = placements[i];
                    int sourceIndex = placement.RequestIndex + offset;
                    UIMapIcon source = sourceIndex >= 0 && sourceIndex < sources.Count ? sources[sourceIndex] : null;
                    UIMapIcon clone = SpawnIcon(source, tempRect, placement);
                    if (clone == null) continue;
                    tempIcons.Add(clone);
                    tempCustomTypes.Add(CustomIconType(placement.Request));
                }
                if (tempIcons.Count != placements.Count)
                {
                    for (int i = 0; i < tempIcons.Count; i++) { if (tempIcons[i] != null) DestroyQuiet(tempIcons[i].gameObject); }
                    DestroyQuiet(tempGo);
                    return DetailPageRebuildOutcome.Stale;
                }
                // CAS：pager/view/holder 仍是当次身份才切换（旧回调/换代 view 不得改新代次）。
                if (!IsCurrentDetailPager(pager) || view.Holder == null
                    || !SameInstance(holderRect.gameObject, view.Holder))
                {
                    for (int i = 0; i < tempIcons.Count; i++) { if (tempIcons[i] != null) DestroyQuiet(tempIcons[i].gameObject); }
                    DestroyQuiet(tempGo);
                    return DetailPageRebuildOutcome.Stale;
                }
                // 整个新页 group（tempGo + tempIcons）已在旧页仍活时构造/变换完成；切换 = 引用交换 + activate，
                // 旧 group 保留到交换全部成功后才销毁（任何中间失败 → 销 temp、旧页/pager/租约原样）。
                List<UIMapIcon> oldIcons = view.Icons;
                List<int> oldCustomTypes = view.IconCustomTypes;
                GameObject oldHolder = view.Holder;
                try
                {
                    view.Icons = tempIcons;
                    view.IconCustomTypes = tempCustomTypes;
                    Repaint(view, pager.PhysicalLand, reign);   // 数据态先在新页就绪（temp 仍 inactive 不可见）
                }
                catch (Exception e)
                {
                    view.Icons = oldIcons;
                    view.IconCustomTypes = oldCustomTypes;
                    for (int i = 0; i < tempIcons.Count; i++) { if (tempIcons[i] != null) DestroyQuiet(tempIcons[i].gameObject); }
                    DestroyQuiet(tempGo);
                    MapIconLog.Once("detail-page-repaint-" + e.GetType().Name, "detail page repaint failed: " + e.Message);
                    return DetailPageRebuildOutcome.Stale;
                }
                // CAS 复核（含 repaint 期间可能发生的换代）
                if (!IsCurrentDetailPager(pager) || view.Holder == null
                    || !SameInstance(holderRect.gameObject, oldHolder))
                {
                    view.Icons = oldIcons;
                    view.IconCustomTypes = oldCustomTypes;
                    for (int i = 0; i < tempIcons.Count; i++) { if (tempIcons[i] != null) DestroyQuiet(tempIcons[i].gameObject); }
                    DestroyQuiet(tempGo);
                    return DetailPageRebuildOutcome.Stale;
                }
                // 事务（production helper，与 tests 同源）：swapRefs → activate → destroyOld；
                // activate 异常 → 回滚 view refs、销 temp、旧页保持 active、pager 保留（不吞为成功）。
                bool committed = MountIslandPageHolderTransaction.TryRunPageSwap(
                    () => { view.Holder = tempGo; },
                    () => { tempGo.SetActive(true); },
                    () =>
                    {
                        for (int i = 0; i < oldIcons.Count; i++)
                        {
                            UIMapIcon icon = oldIcons[i];
                            if (icon != null) DestroyQuiet(icon.gameObject);
                        }
                        if (oldHolder != null && !SameInstance(oldHolder, tempGo)) DestroyQuiet(oldHolder);
                    },
                    () =>
                    {
                        view.Holder = oldHolder;
                        view.Icons = oldIcons;
                        view.IconCustomTypes = oldCustomTypes;
                        for (int i = 0; i < tempIcons.Count; i++) { if (tempIcons[i] != null) DestroyQuiet(tempIcons[i].gameObject); }
                        DestroyQuiet(tempGo);
                    });
                if (!committed)
                {
                    MapIconLog.Once("detail-page-swap-" + pager.PhysicalLand,
                        "detail page swap rolled back; old page + pager retained (context still valid)");
                    return DetailPageRebuildOutcome.RolledBack;
                }
                pager.PageIndex = pageIndex;
                view.PageIndex = pageIndex;
                pager.Fingerprint = view.Fingerprint = pager.BaseFingerprint * 31 + pageIndex + 1;
                UpdatePagerLabel(pager);
                return DetailPageRebuildOutcome.Committed;
            }
            catch (Exception e)
            {
                MapIconLog.Once("detail-pager-rebuild-" + e.GetType().Name, "detail page rebuild failed: " + e.Message);
                return DetailPageRebuildOutcome.Stale;
            }
        }

        /// <summary>安静销毁自有对象（异常不外抛；null/已销毁安全）。</summary>
        private static void DestroyQuiet(GameObject go)
        {
            if (go == null) return;
            try { go.SetActive(false); } catch (Exception) { }
            try { go.transform.SetParent(null, false); } catch (Exception) { }
            try { UnityEngine.Object.Destroy(go); } catch (Exception) { }
        }

        private static void DestroyHolder(MapMountIconView view)
        {
            DestroyDetailPagerFor(view);   // 只清本 view 绑定的 detail pager；overview 刷新不影响 detail 页
            if (view == null) return;
            DestroyQuiet(view.Holder);
            view.Holder = null;
            view.Fingerprint = int.MinValue;
            view.Icons.Clear();
            view.IconCustomTypes.Clear();
        }

        /// <summary>丢下某 land 的自有显示；restoreNative=true 时只归还已捕获扩展的原生动态槽
        /// （issue-156：legacy/native 账目仅销毁自有 holder 并清账，绝不按旧 OriginalActive 改写原生当次值）。</summary>
        private static void DropView(MapMountIconView view, bool restoreNative)
        {
            if (view == null) return;
            DestroyHolder(view);
            if (restoreNative) ReturnSuppression(view);
        }

        /// <summary>统一归还处的资源责任限定（issue-156）：只有经登记桥捕获的扩展 view 才持有原生槽压制责任
        /// （RestoreSuppressed）；否则只清 Icons/Fingerprint/Suppressed 账，不写原生 activeSelf。
        /// 清理资格只认 view 上的捕获标记，不查当前 registry（Clear 先清登记的真实 captured 责任仍须归还）。</summary>
        private static void ReturnSuppression(MapMountIconView view)
        {
            if (view == null) return;
            if (view.CapturedExtension)
            {
                RestoreSuppressed(view);
                return;
            }
            view.Suppressed.Clear();
        }

        private static class MapIconLog
        {
            private static readonly HashSet<string> Keys = new HashSet<string>(StringComparer.Ordinal);

            internal static void Once(string key, string message)
            {
                try
                {
                    if (!Keys.Add(key)) return;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[MapIcons] " + message);
                }
                catch (Exception) { }
            }

            internal static void Info(string message)
            {
                try { KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[MapIcons] " + message); }
                catch (Exception) { }
            }

            internal static void Warn(string message)
            {
                try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[MapIcons] " + message); }
                catch (Exception) { }
            }
        }
    }

    [HarmonyPatch(typeof(UILand), "Awake")]
    internal static class MapMountIcons_LandAwake_Patch
    {
        [HarmonyPostfix]
        private static void Postfix(UILand __instance)
        {
            MapMountIcons.OnLandAwake(__instance);
        }
    }

    [HarmonyPatch(typeof(UILand), nameof(UILand.UpdateLand))]
    internal static class MapMountIcons_UpdateLand_Patch
    {
        [HarmonyPostfix]
        private static void Postfix(UILand __instance, CampaignSaveData.ReignInfo __0, int __1)
        {
            MapMountIcons.OnLandUpdated(__instance, __1, __0);
        }
    }

    [HarmonyPatch(typeof(UIMainMapLand), nameof(UIMainMapLand.OnEnable))]
    internal static class MapMountIcons_ClusterEnable_Patch
    {
        [HarmonyPostfix]
        private static void Postfix(UIMainMapLand __instance)
        {
            MapMountIcons.OnClusterEnabled(__instance);
        }
    }

    [HarmonyPatch(typeof(MapTimelineMenuGreece), nameof(MapTimelineMenuGreece.OnDisable))]
    internal static class MapMountIcons_MenuDisable_Patch
    {
        [HarmonyPostfix]
        private static void Postfix(MapTimelineMenuGreece __instance)
        {
            MapMountIcons.OnMenuDisabled(__instance);
        }
    }

    /// <summary>
    /// 唯一新增入口（r11/V3）：MapTimelineMenu.Update（protected void，无参；Greek 继承且无自己的 Update）
    /// postfix，提供真实跨帧 tick；入口内做 exact Greek/owned map 过滤与状态/帧去重。
    /// </summary>
    [HarmonyPatch(typeof(MapTimelineMenu), "Update")]
    internal static class MapMountIcons_MenuTick_Patch
    {
        [HarmonyPostfix]
        private static void Postfix(MapTimelineMenu __instance)
        {
            MapMountIcons.OnMenuTick(__instance);
        }
    }
}

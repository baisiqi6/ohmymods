// 火铳手·自有视觉（runtime slice）。
//
// 资源：embedded PNG `KingdomEnhancedMod.MusketeerAtlas.png`（12 列 × 6 行、单格 56x32、
//       整图 672x192、66 有效帧、PPU 32、单帧 pivot 像素 (31,2) = 脚点）。经
//       UnityEngine.ImageConversion.LoadImage 解码；Point / Clamp / 无 MipMap；只加载一次；
//       尺寸或内容校验失败 → 整块 fail-closed（保持原版外观，绝不留半个对象）。
//
// 挂点：自有 SpriteRenderer 挂在**原生 renderer 的 Transform 之下**，localPosition 零 /
//       localRotation identity / localScale = (MusketeerAtlas.AppearanceScale, …, 1)（绝对值赋值）——
//       位置、朝向（父链 localScale.x 符号）自然继承；0.9 外观缩放（人物与手持枪同帧一起缩小）
//       以既有脚点 pivot 为锚、Z 保持 1 不动深度、绝不逐次自乘递减；
//       枪口偏移（MusketeerCombat.TryComputeMuzzle）乘同一常量，所见与出膛一致；
//       绝不复制一次性的世界坐标、不改父链任何 local 值。
//
// 原生隐藏：PC 原路径为 native.forceRenderingOff = true（CAS：凭据 HidNative，只写我们写过的
//       true，归还只写 false）；Android 2.4 没有该 ICall，隐藏原语改为共享 Renderer.enabled
//       （AndroidUnityCompat.Hide/Show，写后读回确认，凭据纪律不变：先记 HidNative 再写、
//       只归还自己写下的隐藏、失败保留凭据）。任何一步失败整组回滚（销毁自有子物体 + 归还原生渲染）。
//       原生本来不可见（enabled=false / 第三方隐藏，PC 为 forceRenderingOff）→ 不接管。
//
// 帧选择：每帧读原生 Animator 当前 state（shortNameHash + unwrapped normalizedTime + clip 长度）
//       喂 <see cref="MusketeerAnimationState"/>：locomotion 用 "(nt × clip 长度) mod authored"，
//       枪械表现由真实射击事件 + runtime 的 nextEligibleShotTime 驱动；暂停/相位冻结时整机冻结；
//       未绘制/不可读状态（Ghost Die/Spawn/其它世界名）→ 挂起自有渲染并归还原生，
//       绝不把"身体显示不出来"当成身份丢失、也绝不猜动作。
//
// 生命周期：Apply / Remove / Sync / NotifyShot / Clear，全部异常隔离；表按 GameObject
//       InstanceID 索引（≤ MaxUnits），无场景扫描、无协程、无逐帧分配。

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>未显示自有帧的原因（诊断；同时决定是否归还原生渲染隐藏）。</summary>
internal enum MusketeerVisualFallback
{
    None = 0,
    NoAnimator = 1,
    UnknownState = 2,
    Unreadable = 3,
    NativeHidden = 4,
    SpriteUnavailable = 5,
    NotArmed = 6,
    /// <summary>原生 inert/grabbed（被抓起、免疫等）：自有表现让位，归还原生。</summary>
    InertOrGrabbed = 7,
}

internal static class MusketeerVisuals
{
    internal static Action<Archer> RoleScaleChanged = null;
    internal static Func<Archer, bool> IsSamuraiVisualUnitHook;
    internal static Func<SamuraiAtlasView> LoadSamuraiAtlasHook;

    internal interface ISamuraiAnimation
    {
        void SetMotion(MusketeerMotion motion, double now, double normalizedTime, double clipLength, float delta);
        void SetAiming(bool aiming, double now);
        void NotifyShot(double now, double nextEligibleShotTime);
        int FrameAt(double now);
    }

    internal sealed record SamuraiAtlasView(Sprite[] Sprites, float Scale, bool DefaultFacingRight,
        Vector2 MuzzleLocal, Func<ISamuraiAnimation> CreateAnimation);

    private static SamuraiAtlasView _samuraiAtlas;
    private static AtlasState _samuraiAtlasState;


    private const string ResourceName = "KingdomEnhancedMod.MusketeerAtlas.png";
    private const string LeisureResourceName = "KingdomEnhancedMod.MusketeerLeisure.png";
    private const int AtlasWidth = MusketeerAtlas.Columns * MusketeerAtlas.CellWidth;    // 672
    private const int AtlasHeight = MusketeerAtlas.Rows * MusketeerAtlas.CellHeight;     // 192

    private enum AtlasState
    {
        Unknown = 0,
        Ready = 1,
        Unavailable = 2,
    }

    private sealed class VisualState
    {
        internal Archer Ref;
        internal IntPtr Pointer;
        internal int GoId;
        internal GameObject Root;
        internal SpriteRenderer Own;
        internal SpriteRenderer Native;
#if IL2CPP && !ANDROID
        internal GameObject NativeObject;
        internal Transform OwnTransform;
#endif
        internal bool HidNative;
        internal float AppliedScaleY, AppliedScaleX;
        internal bool IsSamuraiVisual;
        internal ISamuraiAnimation SamuraiAnimation;
        internal int LastFrame = -1;
        internal int LastLeisureFrame = -1;
        internal int LeisureFrame = -1;
        internal CharacterLeisureClock Leisure;
        internal MusketeerAction LastAction = MusketeerAction.Idle;
        internal int NativeStateHash;
        internal float NativeNormalizedTime;
        internal MusketeerVisualFallback LastFallback;
        internal readonly MusketeerAnimationState Animation = new MusketeerAnimationState();
        /// <summary>池复用后旧 life 的表现已退场：它不是"当前 life 的视觉"，也绝不代表当前 life 隐藏原生。</summary>
        internal bool Detached;
#if !ANDROID
        /// <summary>strict 登船降级路径登记的待退回执：ProcessDeferred 必须分流到
        /// ReleaseNativeHideStrict（读回确认/未知不清账），绝不让 legacy ReleaseNativeHide 代清。</summary>
        internal bool StrictPending;
#endif
    }

    private static readonly Dictionary<int, VisualState> Visuals = new Dictionary<int, VisualState>(8);
    private static readonly List<int> Scratch = new List<int>(8);
    /// <summary>BeforeReuse 里归还 native 渲染隐藏失败的状态（回调里不能重试/销毁）：保留凭据。</summary>
    private static readonly List<VisualState> PendingReleases = new List<VisualState>(4);
    /// <summary>BeforeReuse 里只能先摘下的自有根（回调里绝不 Destroy）：下一次 Sync 收尾销毁。</summary>
    private static readonly List<GameObject> PendingRetireRoots = new List<GameObject>(4);
    private const int MaxPendingReleases = 16;
#if ANDROID
    // Android 2.4 没有 Renderer 的 Internal_Get/SetPropertyBlock ICall，因此不创建每实例 block
    // 用于复制；只在首次跳过时记录一次 info。
    private static bool _loggedPropertyBlockSkip;
#else
    private static readonly MaterialPropertyBlock PropertyBlock = new MaterialPropertyBlock();
#endif

    private static AtlasState _atlasState = AtlasState.Unknown;
    private static Texture2D _atlas;
    private static Sprite[] _sprites;
    private static Texture2D _leisureAtlas;
    private static Sprite[] _leisureSprites;
    private static bool _leisureTried;
    private static int _lastSyncedFrame = int.MinValue;
    private static bool _loggedUnavailable;
    private static bool _loggedFailure;
    private static bool _loggedReleaseBacklog;

    // 原生控制器状态名（与 hero native-follow 研究同一批名字；表外一律 Unknown）。
    private static readonly int HashStand = Animator.StringToHash("Stand");
    private static readonly int HashWalk = Animator.StringToHash("Walk");
    private static readonly int HashRun = Animator.StringToHash("Run");
    private static readonly int HashIdle = Animator.StringToHash("Idle");
    private static readonly int HashPrepare = Animator.StringToHash("Prepare");
    private static readonly int HashShoot = Animator.StringToHash("Shoot");

    /// <summary>当前有自有视觉的火铳手数。</summary>
    internal static int Count => Visuals.Count;

    /// <summary>该火铳手是否已有**当前 life** 的自有视觉（runtime 补挂载用；已退场的旧 life 状态不算）。</summary>
    internal static bool HasVisual(Archer archer)
    {
        try
        {
            int goId = SafeGoId(archer);
            return goId != 0 && Visuals.TryGetValue(goId, out VisualState state) && SafePointer(archer) == state.Pointer
                && !state.Detached && Live(state.Own) && Live(state.Root);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 池复用/OnEnable 回调安全的重置点（runtime 的 `Archer.OnEnable` prefix 调用；**可能位于物理回调里**）：
    /// 无论新 life 是否仍是火铳手，都先让旧 life 的自有表现彻底退场——
    /// 1) 清掉动作/射击时钟（Fire/Reload/idle 相位绝不跨 life，`Animation.Reset()`）；
    /// 2) 隐藏自有 renderer（只写 enabled，不 Destroy）；
    /// 3) 让出 GameObject 槽位（`Detached`）——`HasVisual`/`Sync` 因此绝不再把它当成当前 life 的视觉，
    ///    也绝不让它替当前 life 隐藏原生；
    /// 4) 归还原生渲染隐藏（PC forceRenderingOff / Android 共享 enabled）；失败保留凭据（PendingReleases）由下一次 Sync 重试，
    ///    自有根同样交给下一次 Sync 销毁（回调里绝不 Destroy）。
    /// O(1) 查表，不扫世界、不逐帧调用。
    /// </summary>
    internal static void BeforeReuse(Archer archer)
    {
        try
        {
            if (archer == null || archer.gameObject == null) return;
            int goId = SafeGoId(archer);
            if (goId == 0) return;
            if (!Visuals.TryGetValue(goId, out VisualState state)) return;
            DetachState(state);   // 同一对象也照样退场（绝不沿用旧 life 的时钟/遮蔽责任）
        }
        catch (Exception e)
        {
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Log("before-reuse failed: " + e.GetType().Name);
            }
        }
    }

    /// <summary>
    /// 回调安全的退场（BeforeReuse 的实际动作）：复位时钟 → 隐藏自有 renderer → 置 Detached 并让出槽位 →
    /// 归还原生隐藏（失败保留凭据供 Sync 重试）→ 自有根延迟到 Sync 销毁（回调里绝不 Destroy）。
    /// </summary>
    private static void DetachState(VisualState state)
    {
        if (state == null) return;
        state.Animation.Reset();     // 时钟绝不跨 life
        state.LastFrame = -1;
        HideOwn(state);              // 立即不可见（回调里只置 enabled）
        state.Detached = true;
        Visuals.Remove(state.GoId);  // 让出槽位：新 life 可以有自己的视觉

        if (ReleaseNativeHide(state))
        {
            GameObject root = state.Root;
            state.Root = null;
            state.Own = null;
            state.Native = null;
            state.Ref = null;
            RetireRootDeferred(root);
        }
        else
        {
            // 归还 native 隐藏责任失败：保留凭据（含 Native/Ref）继续重试，绝不把它当成新 life 的。
            if (PendingReleases.Count >= MaxPendingReleases && !_loggedReleaseBacklog)
            {
                _loggedReleaseBacklog = true;
                Log("pending native-hide releases piling up; receipts are kept for retry");
            }
            if (!PendingReleases.Contains(state)) PendingReleases.Add(state);
        }
    }

    /// <summary>回调里只能先摘下的自有根：交给下一次 Sync（LateUpdate，非物理回调）销毁。</summary>
    private static void RetireRootDeferred(GameObject root)
    {
        if (root == null) return;
        if (!PendingRetireRoots.Contains(root)) PendingRetireRoots.Add(root);
    }

    private static void HideOwn(VisualState state)
    {
        try
        {
            if (state.Own != null) state.Own.enabled = false;
        }
        catch (Exception)
        {
        }
    }

    /// <summary>延迟收尾（Sync 的安全点）：销毁待销毁的自有根 + 重试失败的原生隐藏归还。</summary>
    private static void ProcessDeferred()
    {
        for (int i = PendingRetireRoots.Count - 1; i >= 0; i--)
        {
            GameObject root = PendingRetireRoots[i];
            if (root == null)
            {
                PendingRetireRoots.RemoveAt(i);
                continue;
            }
            try
            {
                UnityEngine.Object.Destroy(root);
                PendingRetireRoots.RemoveAt(i);
            }
            catch (Exception)
            {
                // 保留凭据，下次再试。
            }
        }

        for (int i = PendingReleases.Count - 1; i >= 0; i--)
        {
            VisualState state = PendingReleases[i];
            if (state == null)
            {
                PendingReleases.RemoveAt(i);
                continue;
            }
#if !ANDROID
            if (state.StrictPending)
            {
                // strict 债务：只有读回确认恢复 / 明确无债 / renderer 真销毁才销账；未知保留重试。
                if (!HideOwnStrict(state)) continue;
                if (!ReleaseNativeHideStrict(state)) continue;
                PendingReleases.RemoveAt(i);
                GameObject strictRoot = state.Root;
                state.Root = null;
                state.Own = null;
                state.Native = null;
                state.Ref = null;
                state.StrictPending = false;
                DestroyOwnRoot(strictRoot);             // Sync 是安全点
                continue;
            }
#endif
            if (!ReleaseNativeHide(state)) continue;   // 成功才销账
            PendingReleases.RemoveAt(i);
            GameObject root = state.Root;
            state.Root = null;
            state.Own = null;
            state.Native = null;
            state.Ref = null;
            DestroyOwnRoot(root);                      // Sync 是安全点：延迟下来的自有根在这里真正销毁
        }
    }

    /// <summary>销毁自有根（安全点用）；失败则转延迟收尾继续持有引用。</summary>
    private static void DestroyOwnRoot(GameObject root)
    {
        if (root == null) return;
        try
        {
            UnityEngine.Object.Destroy(root);
        }
        catch (Exception)
        {
            RetireRootDeferred(root);
        }
    }

    /// <summary>该 GameObject 是否还有旧 life 未完成的原生隐藏归还（有则先不装新视觉，原生保持可见）。</summary>
    private static bool HasPendingRelease(int goId)
    {
        for (int i = 0; i < PendingReleases.Count; i++)
        {
            VisualState state = PendingReleases[i];
            if (state != null && state.GoId == goId) return true;
        }
        return false;
    }

    /// <summary>测试钩子：注入整套帧精灵（测试程序集没有嵌入图集）；null = 回到"未加载"。</summary>
    internal static void SetAtlasForTests(Sprite[] sprites)
    {
        _sprites = sprites;
        _atlasState = sprites != null && sprites.Length >= MusketeerAtlas.FrameCount
            ? AtlasState.Ready
            : AtlasState.Unknown;
        if (_atlasState == AtlasState.Unknown)
        {
            _loggedUnavailable = false;
            _loggedFailure = false;
        }
    }

    internal static void SetSamuraiAtlasForTests(Sprite[] sprites, SamuraiAtlasView layout = null)
    {
        _samuraiAtlas = layout == null || sprites == null ? null : layout with { Sprites = sprites };
        _samuraiAtlasState = _samuraiAtlas == null ? AtlasState.Unavailable : AtlasState.Ready;
    }

    private static bool EnsureSamuraiAtlas()
    {
        if (_samuraiAtlasState == AtlasState.Unknown)
        {
            _samuraiAtlasState = AtlasState.Unavailable;
            _samuraiAtlas = LoadSamuraiAtlasHook?.Invoke();
            if (_samuraiAtlas != null) _samuraiAtlasState = AtlasState.Ready;
        }
        return _samuraiAtlasState == AtlasState.Ready;
    }

    private static bool WantsSamurai(Archer archer)
    {
#if BIE || (ANDROID && IL2CPP)
        if (MusketeerNetwork.IsOnlineClient) return MusketeerNetwork.IsClientSamuraiMusketeer(archer);
#endif
        return IsSamuraiVisualUnitHook?.Invoke(archer) == true;
    }

    private static void UpdateVariant(VisualState state)
    {
        bool samurai = WantsSamurai(state.Ref) && EnsureSamuraiAtlas();
        if (samurai == state.IsSamuraiVisual) return;
        state.IsSamuraiVisual = samurai;
        state.SamuraiAnimation = samurai ? _samuraiAtlas.CreateAnimation() : null;
        state.Animation.SetMotion(MusketeerMotion.Unknown, NowSeconds(), 0d, 0d, 0f);
        state.Leisure?.Cancel();
        state.LeisureFrame = state.LastFrame = state.LastLeisureFrame = -1;
    }

    internal static bool TryComputeSamuraiMuzzle(Archer archer, out Vector2 origin, out float facing)
    {
        origin = default;
        facing = 0f;
        if (!EnsureSamuraiAtlas()) return false;
        SpriteRenderer native = FindNativeRenderer(archer);
        if (native == null) return false;
        Transform anchor = native.transform;
        if (anchor == null) return false;
        float sign = native.flipX ? -1f : 1f;
        Vector2 muzzle = _samuraiAtlas.MuzzleLocal;
        float roleScale = MusketeerAtlas.CurrentAppearanceScaleY / MusketeerAtlas.AppearanceScale;
        Vector3 world = anchor.TransformPoint(new Vector3(muzzle.x * sign * _samuraiAtlas.Scale,
            muzzle.y * roleScale * _samuraiAtlas.Scale, 0f));
        float scaleX = anchor.lossyScale.x;
        if (!float.IsFinite(world.x) || !float.IsFinite(world.y) || !float.IsFinite(scaleX) || Math.Abs(scaleX) < 1e-6f)
            return false;
        origin = new Vector2(world.x, world.y);
        facing = (scaleX < 0f ? -1f : 1f) * sign;
        return true;
    }

    /// <summary>为火铳手建立自有视觉（幂等）。全部步骤"先就绪、后隐藏"：任一步失败原版外观保持。</summary>
    internal static void Apply(Archer archer)
    {
        ApplyCore(archer);
        RoleScaleChanged?.Invoke(archer);
    }

    private static void ApplyCore(Archer archer)
    {
        if (archer == null || archer.gameObject == null) return;
        int goId = SafeGoId(archer);
        if (goId == 0) return;
        if (HasPendingRelease(goId)) return;   // 旧 life 的隐藏归还还没成功：先不装（原生可见 = 安全）
        if (Visuals.TryGetValue(goId, out VisualState existing))
        {
            if (SameObject(existing, archer) && !existing.Detached) return;
            RemoveByKey(goId);
            if (Visuals.ContainsKey(goId)) return;
        }

        SpriteRenderer native = FindNativeRenderer(archer);
        if (native == null) return;
        try
        {
            // PC 原式：native.enabled && !native.forceRenderingOff（原生已隐藏 → 不接管）。
            // Android 2.4 没有 forceRenderingOff，WouldRender 只读共享 enabled 字段。
            if (!AndroidUnityCompat.WouldRender(native)) return;
        }
        catch (Exception)
        {
            return;
        }
        bool hasSamurai = WantsSamurai(archer) && EnsureSamuraiAtlas();
        if (!hasSamurai && !EnsureAtlas()) return;
        if (!hasSamurai) EnsureLeisureAtlas();

        Transform anchor;
        try
        {
            anchor = native.transform;
            if (anchor == null) return;
        }
        catch (Exception)
        {
            return;
        }

        VisualState state = new VisualState
        {
            Ref = archer,
            Pointer = SafePointer(archer),
            GoId = goId,
            Native = native,
            Leisure = new CharacterLeisureClock(goId),
        };
        try
        {
            state.Root = new GameObject("KEM_MusketeerSprite");
            state.Own = state.Root.AddComponent<SpriteRenderer>();
            if (state.Own == null) throw new InvalidOperationException("sprite renderer missing");

#if IL2CPP && !ANDROID
            state.NativeObject = native.gameObject;
            state.OwnTransform = state.Root.transform;
#endif
            state.Root.transform.SetParent(anchor, false);
            state.Root.transform.localPosition = Vector3.zero;
            state.Root.transform.localRotation = Quaternion.identity;
            // 自有外观宽度固定，角色倍率只作用于高度。
            UpdateVariant(state);
            state.AppliedScaleX = hasSamurai ? _samuraiAtlas.Scale : MusketeerAtlas.AppearanceScale;
            state.AppliedScaleY = MusketeerAtlas.CurrentAppearanceScaleY * state.AppliedScaleX / MusketeerAtlas.AppearanceScale;
            state.Root.transform.localScale = new Vector3(state.AppliedScaleX, state.AppliedScaleY, 1f);

            CopyRendererLook(state);
            Visuals[goId] = state;
            ApplyFrame(state, -1, MusketeerVisualFallback.NotArmed);   // 首帧前先挂起（下一帧 Sync 接管）
        }
        catch (Exception e)
        {
            Rollback(state);
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Log("apply failed: " + e.GetType().Name);
            }
        }
    }

    /// <summary>移除自有视觉：CAS 归还原生渲染隐藏 + 销毁自有子物体。</summary>
    internal static void Remove(Archer archer)
    {
        try
        {
            if (archer == null || archer.gameObject == null) return;
            int goId = SafeGoId(archer);
            if (goId == 0) return;
            if (!Visuals.TryGetValue(goId, out VisualState state)) return;
            if (!SameObject(state, archer)) return;
            RemoveByKey(goId);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>ModPanel.LateUpdate 接线（必须在原生 Animator 产出本帧结果之后）；同帧多入口只跑一次。</summary>
    internal static void Sync()
    {
        try
        {
            ProcessDeferred();   // 回调里不能销毁/需要重试的收尾：这里才是安全点（即使当前没有视觉也要跑）
            int frame = FrameCount();
            if (frame == _lastSyncedFrame) return;
            _lastSyncedFrame = frame;
#if BIE || (ANDROID && IL2CPP)
            if (MusketeerNetwork.IsOnlineClient) MusketeerNetwork.SyncClientUnitVisuals();
#endif
            if (Visuals.Count == 0) return;

            float scaleY = MusketeerAtlas.CurrentAppearanceScaleY;
            double now = NowSeconds();
            float delta = DeltaSeconds(), leisureDelta = LeisureDelta(delta);
            Scratch.Clear();
            foreach (KeyValuePair<int, VisualState> pair in Visuals) Scratch.Add(pair.Key);
            for (int i = 0; i < Scratch.Count; i++)
            {
                if (!Visuals.TryGetValue(Scratch[i], out VisualState state)) continue;
                if (!Valid(state)) { RemoveByKey(state.GoId); continue; }
                UpdateVariant(state);
                if (!state.IsSamuraiVisual && _atlasState == AtlasState.Unknown) EnsureAtlas();
                if (!state.IsSamuraiVisual) EnsureLeisureAtlas();
                float width = state.IsSamuraiVisual ? _samuraiAtlas.Scale : MusketeerAtlas.AppearanceScale;
                float height = scaleY * width / MusketeerAtlas.AppearanceScale;
                if (state.AppliedScaleX != width || state.AppliedScaleY != height)
                {
#if IL2CPP && !ANDROID
                    Il2CppFastRead.TransformSetLocalScale(state.OwnTransform, new Vector3(width, height, 1f));
#else
                    state.Root.transform.localScale = new Vector3(width, height, 1f);
#endif
                    state.AppliedScaleX = width;
                    state.AppliedScaleY = height;
                }
                CopyRendererLook(state);
                ApplyNativePose(state, now, delta, leisureDelta);
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>真实射击事件（子弹出膛那一帧）：锚定 Fire 窗口与 Reload 窗口。</summary>
    internal static void NotifyShot(Archer archer, float nextEligibleShotTime)
    {
        try
        {
            if (archer == null || archer.gameObject == null) return;
            int goId = SafeGoId(archer);
            if (goId == 0 || !Visuals.TryGetValue(goId, out VisualState state)) return;
            if (!SameObject(state, archer)) return;
            double now = NowSeconds();
            UpdateVariant(state);
            state.Leisure?.Cancel();
            if (state.SamuraiAnimation != null)
            {
                state.SamuraiAnimation.NotifyShot(now, nextEligibleShotTime);
                return;
            }
            state.Animation.NotifyShot(now, nextEligibleShotTime);
            if (state.LastLeisureFrame >= 0 && state.Own != null
                && _sprites != null && _sprites.Length > MusketeerAtlas.FireFirstFrame)
            {
                state.Own.sprite = _sprites[MusketeerAtlas.FireFirstFrame];
                state.LastFrame = MusketeerAtlas.FireFirstFrame;
                state.LastLeisureFrame = -1;
                state.LeisureFrame = -1;
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// 整体清理（功能关/卸载）：归还原生 + 销毁自有对象。**只移除成功归还的条目**——
    /// `RemoveByKey` 归还失败（瞬时异常）时保留回执，由后续 Sync/Clear 继续重试，绝不丢责任。
    /// </summary>
    internal static void Clear()
    {
        ProcessDeferred();   // 先收尾回调里留下的收尾（销毁自有根/重试归还）
        Scratch.Clear();
        foreach (KeyValuePair<int, VisualState> pair in Visuals) Scratch.Add(pair.Key);
        for (int i = 0; i < Scratch.Count; i++) RemoveByKey(Scratch[i]);
        Scratch.Clear();
    }

    // ============================================================
    // 原生采样与接管决策
    // ============================================================

    private static void ApplyNativePose(VisualState state, double now, float delta, float leisureDelta)
    {
        SpriteRenderer native = state.Native;
        SpriteRenderer own = state.Own;
        if (!Live(native) || !Live(own)) return;

        bool nativeEnabled;
        bool nativeForceOff;
        try
        {
            nativeEnabled = RenderEnabled(native);
            // PC 原式：native.forceRenderingOff。Android 2.4 无该成员，IsHidden 读共享 enabled。
            nativeForceOff = AndroidUnityCompat.IsHidden(native);
        }
        catch (Exception)
        {
            return;   // 原生不可读：本帧完全不动（保留上次状态），下一帧重试
        }

        MusketeerMotion motion = MusketeerMotion.Unknown;
        bool aiming = false;
        bool readable = false;
        bool hasAnimator = false;
        try
        {
            Animator animator = Live(state.Ref) ? state.Ref._animator : null;
#if IL2CPP && !ANDROID
            hasAnimator = Live(animator) && Il2CppFastRead.BehaviourActiveAndEnabled(animator);
#else
            hasAnimator = animator != null && animator.isActiveAndEnabled;
#endif
            if (hasAnimator)
            {
#if IL2CPP && !ANDROID
                Il2CppFastRead.TryGetCurrentAnimatorStateInfo(animator, 0, out AnimatorStateInfo info);
                int hash = info.m_Name;
                float normalizedTime = info.m_NormalizedTime;
                float clipLength = info.m_Length;
#else
                AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
                int hash = info.shortNameHash;
                float normalizedTime = info.normalizedTime;
                float clipLength = info.length;
#endif
                motion = ClassifyNativeState(hash);
                state.NativeStateHash = hash;
                state.NativeNormalizedTime = normalizedTime;
                if (state.SamuraiAnimation != null) state.SamuraiAnimation.SetMotion(motion, now, normalizedTime, clipLength, delta);
                else state.Animation.SetMotion(motion, now, normalizedTime, clipLength, delta);
                readable = motion != MusketeerMotion.Unknown;
            }
            else
            {
                SuspendMotion(state, now, delta);
            }

            aiming = motion == MusketeerMotion.Gun || HasGroundTarget(state.Ref);
            if (state.SamuraiAnimation != null) state.SamuraiAnimation.SetAiming(aiming, now);
            else state.Animation.SetAiming(aiming, now);
        }
        catch (Exception)
        {
            SuspendMotion(state, now, delta);
        }

        int frame = state.SamuraiAnimation?.FrameAt(now) ?? state.Animation.Tick(now);
        MusketeerVisualFallback reason = MusketeerVisualFallback.None;
        if (!readable && motion != MusketeerMotion.Gun)
            reason = hasAnimator ? MusketeerVisualFallback.UnknownState : MusketeerVisualFallback.NoAnimator;
        if (frame < 0 && reason == MusketeerVisualFallback.None) reason = MusketeerVisualFallback.UnknownState;

        // 「原生不可见」= renderer 被关，或被**第三方**隐藏；我们自己写下的隐藏不算。
        bool nativeHidden = NativeHidden(state, nativeEnabled, nativeForceOff);
        if (nativeHidden && reason == MusketeerVisualFallback.None) reason = MusketeerVisualFallback.NativeHidden;
        if (!NormalCharacter(state) && reason == MusketeerVisualFallback.None)
            reason = MusketeerVisualFallback.InertOrGrabbed;
        bool show = frame >= 0 && !nativeHidden && reason == MusketeerVisualFallback.None;

        state.LeisureFrame = state.Leisure != null
            ? state.Leisure.Tick(leisureDelta, !state.IsSamuraiVisual && _leisureSprites != null && show
                && motion == MusketeerMotion.Idle && state.Animation.CurrentAction == MusketeerAction.Idle
                && !aiming && LeisureEligible(state.Ref)) : -1;

        ApplyFrame(state, show ? frame : -1, reason);
    }

    private static void SuspendMotion(VisualState state, double now, float delta)
    {
        if (state.SamuraiAnimation != null) state.SamuraiAnimation.SetMotion(MusketeerMotion.Unknown, now, 0d, 0d, delta);
        else state.Animation.SetMotion(MusketeerMotion.Unknown, now, 0d, 0d, delta);
    }

    /// <summary>
    /// PC original: <c>!nativeEnabled || (nativeForceOff &amp;&amp; !state.HidNative)</c>。
    /// Android 2.4：我们自己的隐藏写在共享 <c>Renderer.enabled</c> 上，因此只有未被我们记录
    /// （<c>HidNative == false</c>）的隐藏才算原生/第三方隐藏；游戏自己写 enabled=false 与我们的
    /// 隐藏在该 player 上不可区分（HidNative 时视为可见）。
    /// </summary>
    private static bool NativeHidden(VisualState state, bool nativeEnabled, bool nativeForceOff)
    {
#if ANDROID
        return !nativeEnabled && !state.HidNative;
#else
        return !nativeEnabled || (nativeForceOff && !state.HidNative);
#endif
    }

    /// <summary>原生 Character 处于可接管状态（非 inert/grabbed）时为 true；读不到 = false（fail-closed）。</summary>
    private static bool NormalCharacter(VisualState state)
    {
        try
        {
            Character character = Live(state.Ref) ? state.Ref._character : null;
            if (!Live(character)) return false;      // 读不到：不接管
#if IL2CPP && !ANDROID
            return !Il2CppFastRead.CharacterInert(character) && !Il2CppFastRead.CharacterGrabbed(character);
#else
            return !character.inert && !character.grabbed;
#endif
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void ApplyFrame(VisualState state, int frame, MusketeerVisualFallback reason)
    {
        SpriteRenderer own = state.Own;
        SpriteRenderer native = state.Native;
        if (!Live(own)) return;

        bool show = frame >= 0;
        if (show)
        {
            Sprite[] sprites = state.IsSamuraiVisual ? _samuraiAtlas.Sprites : _sprites;
            Sprite sprite = sprites != null && frame < sprites.Length ? sprites[frame] : null;
            if (!Live(sprite))
            {
                show = false;
                reason = MusketeerVisualFallback.SpriteUnavailable;
            }
            else
            {
                try
                {
                    if (state.LastFrame != frame || state.LastLeisureFrame != state.LeisureFrame)
                    {
                        own.sprite = state.LeisureFrame >= 0 ? _leisureSprites[state.LeisureFrame] : sprite;
                        state.LastFrame = frame;
                        state.LastLeisureFrame = state.LeisureFrame;
                    }
                }
                catch (Exception)
                {
                    show = false;
                    reason = MusketeerVisualFallback.Unreadable;
                }
            }
        }

        if (show && !state.HidNative)
        {
            try
            {
                state.HidNative = true;   // 先记责任再写 setter（写一半抛异常也能归还）
                // PC 原式：native.forceRenderingOff = true。
                // Android 2.4：写共享 enabled 字段并读回确认，未生效抛异常走上面的回滚。
                AndroidUnityCompat.Hide(native);
            }
            catch (Exception)
            {
                show = false;
                reason = MusketeerVisualFallback.Unreadable;
            }
        }

        if (show)
        {
            try { SetRenderEnabled(own, true); }
            catch (Exception)
            {
                show = false;
                reason = MusketeerVisualFallback.Unreadable;
            }
        }

        if (!show)
        {
            try { SetRenderEnabled(own, false); } catch (Exception) { }
            // 原生本就不可见（NativeHidden）时保留隐藏凭据，避免原生短暂不可见期间来回抢/放。
            if (reason != MusketeerVisualFallback.NativeHidden) ReleaseNativeHide(state);
        }
        state.LastAction = state.Animation.CurrentAction;
        state.LastFallback = reason;
    }

    /// <summary>原生 state shortNameHash → 火铳手归类（表外 = Unknown → 挂起自有渲染）。</summary>
    private static MusketeerMotion ClassifyNativeState(int hash)
    {
        if (hash == 0) return MusketeerMotion.Unknown;
        if (hash == HashStand || hash == HashIdle) return MusketeerMotion.Idle;
        if (hash == HashWalk) return MusketeerMotion.Walk;
        if (hash == HashRun) return MusketeerMotion.Run;
        if (hash == HashPrepare || hash == HashShoot) return MusketeerMotion.Gun;
        return MusketeerMotion.Unknown;
    }

    /// <summary>本帧是否处于"举枪姿态"：原生射击状态，或当前瞄准的是合法敌人／白天可猎鹿。</summary>
    private static bool HasGroundTarget(Archer archer)
    {
        try
        {
            if (!Live(archer)) return false;
            GameObject target = archer._shootingTarget;
            return Live(target) && MusketeerFoeFilter.IsValidShotTarget(archer, target);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // ============================================================
    // 渲染器所有权 / 表管理
    // ============================================================

    private static void CopyRendererLook(VisualState state)
    {
        SpriteRenderer native = state.Native;
        SpriteRenderer own = state.Own;
#if IL2CPP && !ANDROID
        if (!Il2CppFastRead.IsLive(native) || !Il2CppFastRead.IsLive(own)) return;
#else
        if (native == null || own == null) return;
#endif
        try
        {
#if IL2CPP && !ANDROID
            bool enabled = state.HidNative || Il2CppFastRead.RendererEnabled(native);
            if (Il2CppFastRead.RendererEnabled(own) != enabled) Il2CppFastRead.RendererSetEnabled(own, enabled);
            int sortingLayer = Il2CppFastRead.RendererSortingLayerID(native);
            if (Il2CppFastRead.RendererSortingLayerID(own) != sortingLayer)
                Il2CppFastRead.RendererSetSortingLayerID(own, sortingLayer);
            int order = Il2CppFastRead.RendererSortingOrder(native);
            if (Il2CppFastRead.RendererSortingOrder(own) != order) Il2CppFastRead.RendererSetSortingOrder(own, order);
            bool flipX = Il2CppFastRead.SpriteFlipX(native) ^ (state.IsSamuraiVisual && !_samuraiAtlas.DefaultFacingRight);
            if (Il2CppFastRead.SpriteFlipX(own) != flipX) Il2CppFastRead.SpriteSetFlipX(own, flipX);
            bool flipY = Il2CppFastRead.SpriteFlipY(native);
            if (Il2CppFastRead.SpriteFlipY(own) != flipY) Il2CppFastRead.SpriteSetFlipY(own, flipY);
            Color color = Il2CppFastRead.SpriteColor(native);
            Color current = Il2CppFastRead.SpriteColor(own);
            if (current.r != color.r || current.g != color.g || current.b != color.b || current.a != color.a)
                Il2CppFastRead.SpriteSetColor(own, color);
            GameObject ownObject = state.Root;
            GameObject nativeObject = state.NativeObject;
            if (Il2CppFastRead.IsLive(ownObject) && Il2CppFastRead.IsLive(nativeObject))
            {
                int layer = Il2CppFastRead.GameObjectLayer(nativeObject);
                if (Il2CppFastRead.GameObjectLayer(ownObject) != layer)
                    Il2CppFastRead.GameObjectSetLayer(ownObject, layer);
            }
#else
            // PC 原式：own.enabled = native.enabled（原生隐藏时跟随，恢复时跟着恢复）。
            // Android 2.4：我们的隐藏写在共享 enabled 上，原生 enabled=false 可能正是我们刚写下的
            // 隐藏，不能因此关掉自有 renderer；HidNative 表示隐藏是我们写的。PC 下 HidNative 时
            // 同一帧随后的 ApplyNativePose 会按原生可见性重新设置 own.enabled，最终观感不变。
            own.enabled = state.HidNative || native.enabled;
            own.sortingLayerID = native.sortingLayerID;
            own.sortingOrder = native.sortingOrder;
            own.flipX = native.flipX ^ (state.IsSamuraiVisual && !_samuraiAtlas.DefaultFacingRight);
#if ANDROID
            // Android 2.4 的 UnityEngine.SpriteRenderer 没有 flipY getter（缺失 ICall）；
            // 自有新 sprite 初始为未翻转，跳过这一个读取，其余同 try 内的颜色/层与后续材质完整复制。
#else
            own.flipY = native.flipY;
#endif
            own.color = native.color;          // 命中闪白/染色/石化色一起继承（原始调色以原生为准）
            GameObject ownObject = own.gameObject;
            GameObject nativeObject = native.gameObject;
            if (ownObject != null && nativeObject != null && ownObject.layer != nativeObject.layer)
                ownObject.layer = nativeObject.layer;
#endif
        }
        catch (Exception)
        {
            return;
        }
        try
        {
#if IL2CPP && !ANDROID
            Il2CppFastRead.CopySharedMaterialIfChanged(native, own);
#else
            Material shared = native.sharedMaterial;
            if (shared != null) own.sharedMaterial = shared;
#endif
        }
        catch (Exception)
        {
        }
#if ANDROID
        // Android 2.4 没有 UnityEngine.Renderer 的 Internal_GetPropertyBlock / Internal_SetPropertyBlock
        // ICall（metadata 无方法定义，libil2cpp.so 无对应名称串），无法复制每实例 MaterialPropertyBlock
        // 属性。这里显式跳过而不是假装复制成功；只在首次跳过时记一次 info，之后静默避免刷屏。
        // 颜色/层/排序/材质仍按上面的原路径复制。
        if (!_loggedPropertyBlockSkip)
        {
            _loggedPropertyBlockSkip = true;
            try
            {
                KingdomEnhancedPlugin.Instance?.LogSource?.LogInfo(
                    "[MusketeerVisual] android: per-instance MaterialPropertyBlock not copied"
                    + " (Renderer Get/SetPropertyBlock ICall missing)");
            }
            catch { }
        }
#else
        try
        {
#if IL2CPP
            Il2CppFastRead.CopyPropertyBlock(native, own, PropertyBlock);
#else
            native.GetPropertyBlock(PropertyBlock);
            own.SetPropertyBlock(PropertyBlock);
#endif
        }
        catch (Exception)
        {
        }
#endif
    }

    private static bool Valid(VisualState state)
    {
        try
        {
            if (state.Detached) return false;   // 旧 life 已退场：绝不代表当前 life
            Archer archer = state.Ref;
            if (SafeGoId(archer) != state.GoId) return false;
            if (SafePointer(archer) != state.Pointer) return false;
#if BIE || (ANDROID && IL2CPP)
            if (MusketeerNetwork.IsOnlineClient)
                return MusketeerNetwork.IsClientMusketeer(archer) && Live(state.Native) && Live(state.Own) && Live(state.Root);
#endif
            if (!MusketeerRuntime.IsMusketeer(archer)
#if IL2CPP && !ANDROID
                || !MusketeerRuntime.IsArmedMusketeer(archer, state.GoId)
#else
                || !MusketeerRuntime.IsArmedMusketeer(archer)
#endif
                ) return false;
            return Live(state.Native) && Live(state.Own) && Live(state.Root);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool SameObject(VisualState state, Archer archer)
    {
        try
        {
            return SafeGoId(archer) == state.GoId && SafePointer(archer) == state.Pointer;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void RemoveByKey(int goId)
    {
        if (!Visuals.TryGetValue(goId, out VisualState state)) return;
        if (!ReleaseNativeHide(state)) return;   // 归还失败：保留凭据下一帧重试（绝不丢责任）
        Visuals.Remove(goId);
        state.Animation.Reset();
        if (state.Root != null)
        {
            DestroyQuietly(state.Root);
            state.Root = null;
        }
        state.Own = null;
        state.Native = null;
        state.Ref = null;
    }

    /// <summary>只归还「我们写过的」原生渲染隐藏（CAS：凭据 HidNative，PC 只写回 false）。</summary>
    private static bool ReleaseNativeHide(VisualState state)
    {
        if (!state.HidNative || !Live(state.Native))
        {
            state.HidNative = false;
            return true;
        }
        bool reachable;
        try
        {
            Archer archer = state.Ref;
            reachable = SafeGoId(archer) == state.GoId && SafePointer(archer) == state.Pointer;
        }
        catch (Exception)
        {
            return false;
        }
        if (reachable)
        {
            try
            {
                // PC 原式：if (native.forceRenderingOff) native.forceRenderingOff = false。
                // Android 2.4：IsHidden 读共享 enabled；只归还我们写下的隐藏，Show 写后读回确认。
                if (AndroidUnityCompat.IsHidden(state.Native)) AndroidUnityCompat.Show(state.Native);
            }
            catch (Exception)
            {
                return false;
            }
        }
        state.HidNative = false;
        return true;
    }

    private static void Rollback(VisualState state)
    {
        if (state == null) return;
        if (!ReleaseNativeHide(state)) { Visuals[state.GoId] = state; return; }
        if (Visuals.TryGetValue(state.GoId, out VisualState current) && ReferenceEquals(current, state))
            Visuals.Remove(state.GoId);
        if (state.Root != null)
        {
            DestroyQuietly(state.Root);
            state.Root = null;
        }
        state.Own = null;
        state.Native = null;
        state.Ref = null;
    }

    private static SpriteRenderer FindNativeRenderer(Archer archer)
    {
        try
        {
            SpriteRenderer renderer = archer.gameObject.GetComponent<SpriteRenderer>();
            if (renderer != null) return renderer;
            return archer.GetComponentInChildren<SpriteRenderer>();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>惰性解码 embedded atlas（只一次）；尺寸/内容校验失败即整块不可用。</summary>
    private static void EnsureLeisureAtlas()
    {
        if (_leisureTried) return;
        _leisureTried = true;
        if (!CharacterLeisureAtlas.TryLoad(LeisureResourceName, MusketeerAtlas.CellWidth, MusketeerAtlas.CellHeight,
            out _leisureAtlas, out _leisureSprites))
            Log("leisure atlas unavailable: " + LeisureResourceName);
    }

    private static bool LeisureEligible(Archer archer)
    {
        try
        {
#if BIE || (ANDROID && IL2CPP)
            bool client = MusketeerNetwork.IsOnlineClient;
#else
            const bool client = false;
#endif
#if IL2CPP && !ANDROID
            if (!Live(archer) || !Il2CppFastRead.ComponentActiveInHierarchy(archer)
                || (!client && !Il2CppFastRead.BehaviourEnabled(archer)) || archer.harmless) return false;
#else
            if (archer == null || archer.gameObject == null || !archer.gameObject.activeInHierarchy
                || (!client && !archer.enabled) || archer.harmless) return false;
#endif
#if BIE || (ANDROID && IL2CPP)
            if (client)
            {
                if (!MusketeerNetwork.IsClientMusketeer(archer)) return false;
            }
            else
#endif
            if (!MusketeerRuntime.IsMusketeer(archer) || !MusketeerRuntime.IsArmedMusketeer(archer)) return false;
#if IL2CPP && !ANDROID
            var kingdom = Il2CppFastRead.ManagersInst()?.kingdom;
            if (!Live(kingdom) || !Il2CppFastRead.KingdomIsDaytime(kingdom)) return false;
            if (Live(archer._shootingTarget) || Live(archer._huntingTarget)) return false;
            if (Live(archer._knight) || Live(archer.GetFormation())
                || Live(archer._guardSlot) || Il2CppFastRead.ArcherInGuardSlot(archer)) return false;
#else
            if (Managers.Inst?.kingdom?.isDaytime != true) return false;
            if (archer._shootingTarget != null || archer._huntingTarget != null) return false;
            if (archer._knight != null || archer.GetFormation() != null
                || archer._guardSlot != null || archer.inGuardSlot) return false;
#endif
            if (archer.ShouldPlayerControl()) return false;
            Character character = archer._character;
#if IL2CPP && !ANDROID
            if (!Live(character) || Il2CppFastRead.CharacterInert(character) || Il2CppFastRead.CharacterGrabbed(character)
                || Il2CppFastRead.CharacterStationary(character)) return false;
            Damageable damageable = archer._damageable;
            if (!Live(damageable) || Il2CppFastRead.DamageableIsDead(damageable)) return false;
            Embarkee embarkee = archer._embarkee;
            if (Live(embarkee) && (Il2CppFastRead.EmbarkeeIsEmbarked(embarkee) || Live(embarkee.EmbarkableTarget))) return false;
#else
            if (character == null || character.inert || character.grabbed || character.isStationary) return false;
            Damageable damageable = archer._damageable;
            if (damageable == null || damageable.isDead) return false;
            Embarkee embarkee = archer._embarkee;
            if (embarkee != null && (embarkee.IsEmbarked || embarkee.EmbarkableTarget != null)) return false;
#endif
            return true;
        }
        catch (Exception) { return false; }
    }

    private static float LeisureDelta(float delta)
    {
        try
        {
#if IL2CPP && !ANDROID
            var game = Il2CppFastRead.ManagersInst()?.game;
            if (Il2CppFastRead.TimeScale() <= 0f || Il2CppFastRead.IsSavingGame()
                || !Live(game)) return 0f;
            Game.State state = Il2CppFastRead.GameState(game);
#else
            if (Time.timeScale <= 0f || IslandSaveData.isSavingGame) return 0f;
            Game.State? state = Managers.Inst?.game?.state;
#endif
            if (state == Game.State.Playing) return delta;
#if BIE || (ANDROID && IL2CPP)
            if (state == Game.State.NetworkClientPlaying) return delta;
#endif
            return 0f;
        }
        catch (Exception) { return 0f; }
    }

    private static bool EnsureAtlas()
    {
        if (_atlasState == AtlasState.Ready) return true;
        if (_atlasState == AtlasState.Unavailable) return false;
        _atlasState = AtlasState.Unavailable;   // 先置失败：任何异常都保持原版外观
        try
        {
            Assembly assembly = typeof(MusketeerVisuals).Assembly;
            using (System.IO.Stream stream = assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null)
                {
                    LogOnceUnavailable("atlas resource missing: " + ResourceName);
                    return false;
                }
                long length = stream.Length;
                if (length <= 0 || length > 4L * 1024L * 1024L)
                {
                    LogOnceUnavailable("atlas size rejected: " + length + " bytes");
                    return false;
                }
                byte[] bytes = new byte[(int)length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int step = stream.Read(bytes, read, bytes.Length - read);
                    if (step <= 0) break;
                    read += step;
                }
                if (read != bytes.Length)
                {
                    LogOnceUnavailable("atlas truncated: " + read + "/" + bytes.Length);
                    return false;
                }
                return DecodeAtlas(bytes);
            }
        }
        catch (Exception e)
        {
            LogOnceUnavailable("atlas load failed: " + e.GetType().Name);
            return false;
        }
    }

    private static bool DecodeAtlas(byte[] bytes)
    {
        Texture2D texture = null;
        try
        {
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false))
            {
                LogOnceUnavailable("ImageConversion.LoadImage returned false");
                DestroyQuietly(texture);
                return false;
            }
            if (texture.width != AtlasWidth || texture.height != AtlasHeight)
            {
                LogOnceUnavailable("atlas dimensions " + texture.width + "x" + texture.height
                    + " != " + AtlasWidth + "x" + AtlasHeight);
                DestroyQuietly(texture);
                return false;
            }

#if ANDROID
            Color32[] pixels = AndroidTexturePixels.ReadOwnedPng(texture, texture.width, texture.height);
#else
            Color32[] pixels = texture.GetPixels32();
#endif
            if (pixels == null || pixels.Length != AtlasWidth * AtlasHeight)
            {
                LogOnceUnavailable("atlas pixel read failed");
                DestroyQuietly(texture);
                return false;
            }
            bool anyVisible = false;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].a != 0) { anyVisible = true; break; }
            }
            if (!anyVisible)
            {
                LogOnceUnavailable("atlas fully transparent");
                DestroyQuietly(texture);
                return false;
            }

            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.anisoLevel = 0;
            texture.Apply(false, true);

            Sprite[] sprites = new Sprite[MusketeerAtlas.FrameCount];
            Vector2 pivot = new Vector2(MusketeerAtlas.PivotPixelX / MusketeerAtlas.CellWidth,
                MusketeerAtlas.PivotPixelY / MusketeerAtlas.CellHeight);
            for (int frame = 0; frame < sprites.Length; frame++)
            {
                if (!MusketeerAtlas.FrameToCell(frame, out int column, out int row)) continue;
                // Unity 纹理原点在左下：atlas 行 0 在最上 → y 从底部倒算。
                float y = (MusketeerAtlas.Rows - 1 - row) * MusketeerAtlas.CellHeight;
                Rect rect = new Rect(column * MusketeerAtlas.CellWidth, y,
                    MusketeerAtlas.CellWidth, MusketeerAtlas.CellHeight);
                sprites[frame] = Sprite.Create(texture, rect, pivot, MusketeerAtlas.PixelsPerUnit,
                    0u, SpriteMeshType.FullRect);
            }

            _atlas = texture;
            _sprites = sprites;
            _atlasState = AtlasState.Ready;
            return true;
        }
        catch (Exception e)
        {
            LogOnceUnavailable("atlas decode failed: " + e.GetType().Name);
            if (texture != null) DestroyQuietly(texture);
            return false;
        }
    }

    private static void DestroyQuietly(UnityEngine.Object target)
    {
        try
        {
            if (target != null) UnityEngine.Object.Destroy(target);
        }
        catch (Exception)
        {
        }
    }

#if IL2CPP && !ANDROID
    private static bool Live(UnityEngine.Object value) => Il2CppFastRead.IsLive(value);
    private static bool RenderEnabled(Renderer value) => Il2CppFastRead.RendererEnabled(value);
    private static void SetRenderEnabled(Renderer value, bool enabled)
    {
        if (RenderEnabled(value) != enabled) Il2CppFastRead.RendererSetEnabled(value, enabled);
    }
#else
    private static bool Live(UnityEngine.Object value) => value != null;
    private static bool RenderEnabled(Renderer value) => value.enabled;
    private static void SetRenderEnabled(Renderer value, bool enabled) => value.enabled = enabled;
#endif

    private static int SafeGoId(Archer archer)
    {
        try
        {
#if IL2CPP && !ANDROID
            return Live(archer) ? Il2CppFastRead.ComponentGameObjectInstanceId(archer) : 0;
#else
            return archer != null && archer.gameObject != null ? archer.gameObject.GetInstanceID() : 0;
#endif
        }
        catch (Exception) { return 0; }
    }

    private static IntPtr SafePointer(Archer archer)
    {
        try { return archer.Pointer; }
        catch (Exception) { return IntPtr.Zero; }
    }

    private static double NowSeconds()
    {
#if IL2CPP && !ANDROID
        try { return Il2CppFastRead.TimeNow(); }
#else
        try { return Time.time; }
#endif
        catch (Exception) { return 0d; }
    }

    private static float DeltaSeconds()
    {
#if IL2CPP && !ANDROID
        try { return Il2CppFastRead.DeltaTime(); }
#else
        try { return Time.deltaTime; }
#endif
        catch (Exception) { return 0f; }
    }

    private static int FrameCount()
    {
#if IL2CPP && !ANDROID
        try { return Il2CppFastRead.FrameCount(); }
#else
        try { return Time.frameCount; }
#endif
        catch (Exception) { return int.MinValue; }
    }

    private static void LogOnceUnavailable(string message)
    {
        if (_loggedUnavailable) return;
        _loggedUnavailable = true;
        Log(message);
    }

    private static void Log(string message)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[MusketeerVisuals] " + message); }
        catch (Exception) { }
    }

    // ============================================================
    // 登船降级退场（Issue281 PC-only；与 void BeforeReuse 并存，不改其生命周期语义）
    // ============================================================

#if !ANDROID
    /// <summary>
    /// 登船降级的**视觉侧**准备（<see cref="MusketeerRuntime.TryPrepareBoardingDemotion"/> 先行调用，
    /// 身份键由 Runtime **一次成功读取后直传**——本方法绝不再次读身份，杜绝
    /// SameObject/SafeGoId 把"读异常"折叠成"无视觉/不可达"的 legacy safe-false）：
    /// 1) 活动视觉按**捕获键直比**（state.Pointer 为主证据、GoId 由字典键承载）匹配；
    /// 2) 自有 renderer 隐藏必须**写 + 读回证明**（异常/读回仍可见 = false）；
    /// 3) strict 退场（<see cref="DetachStateStrict"/>）：native-hide 债务只在
    ///    <see cref="ReleaseNativeHideStrict"/> **读回确认恢复 / 明确无债 / renderer 真销毁**时结清；
    ///    未知（读/写异常）→ StrictPending 回执保留，重复调用仍 false；
    /// 4) 本 actor（精确 Pointer+GoId）既有 pending 债务（含 legacy 登记）同样 strict 结清。
    /// 不调用 legacy <see cref="ReleaseNativeHide"/>（其 SafeGoId 失败会被当 gone 清 HidNative）；
    /// 不 Destroy（root 销毁延后到 Sync）；其它 actor 的待退状态绝不混入。
    /// </summary>
    internal static bool TryPrepareBoardingDemotion(Archer archer, IntPtr pointer, int goId)
    {
        try
        {
            if (archer == null || archer.gameObject == null) return false;
            if (goId == 0 || pointer == IntPtr.Zero) return false;

            if (Visuals.TryGetValue(goId, out VisualState state) && state.Pointer == pointer)
            {
                if (!HideOwnStrict(state)) return false;
                if (!DetachStateStrict(state)) return false;   // 债务未结清：视觉已让位但责任仍在
            }
            return SettlePendingReleaseStrict(pointer, goId);
        }
        catch (Exception)
        {
            return false;   // 未知状态一律不放行（fail-closed）
        }
    }

    /// <summary>
    /// strict 退场动作：与 legacy <see cref="DetachState"/> 同样的退场顺序（时钟复位/隐藏自有/让出槽位），
    /// 但 native-hide 归还走 <see cref="ReleaseNativeHideStrict"/>（读回确认；未知不清账）。
    /// 失败 → 以 <see cref="VisualState.StrictPending"/> 登记（ProcessDeferred 分流到 strict 结算，
    /// 绝不让 legacy ReleaseNativeHide 代清）。
    /// </summary>
    private static bool DetachStateStrict(VisualState state)
    {
        state.Animation.Reset();
        state.LastFrame = -1;
        // The caller already proved the own renderer hidden; do not repeat a fallible legacy write.
        state.Detached = true;
        Visuals.Remove(state.GoId);

        if (ReleaseNativeHideStrict(state))
        {
            GameObject root = state.Root;
            state.Root = null;
            state.Own = null;
            state.Native = null;
            state.Ref = null;
            RetireRootDeferred(root);   // root 销毁延后（下一次 Sync 收尾）
            return true;
        }
        state.StrictPending = true;
        if (!PendingReleases.Contains(state)) PendingReleases.Add(state);
        if (PendingReleases.Count >= MaxPendingReleases && !_loggedReleaseBacklog)
        {
            _loggedReleaseBacklog = true;
            Log("pending native-hide releases piling up; receipts are kept for retry");
        }
        return false;
    }

    private static bool HideOwnStrict(VisualState state)
    {
        try
        {
            SpriteRenderer own = state.Own;
            if (own == null) return true;
            if (own.enabled) own.enabled = false;
            return !own.enabled;
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// strict native-hide 归还：只有「明确无债 / renderer 真销毁（Unity null 语义；读异常不算销毁）/
    /// 写 false 后**读回确认**已恢复」才清 HidNative；任何读/写异常 = 未知 → 保留债务返回 false。
    /// 绝不复用 legacy ReleaseNativeHide（其 reachable 判定把身份读异常当 gone 并误清 HidNative）。
    /// </summary>
    private static bool ReleaseNativeHideStrict(VisualState state)
    {
        try
        {
            if (!state.HidNative) return true;                      // 明确无债
            SpriteRenderer native = state.Native;
            if (native == null)                                      // renderer 真销毁：债务终止（不得无限重试）
            {
                state.HidNative = false;
                return true;
            }
            if (native.forceRenderingOff) native.forceRenderingOff = false;
            if (native.forceRenderingOff) return false;              // 读回仍隐藏：未确认，保留债务
            state.HidNative = false;
            return true;
        }
        catch (Exception)
        {
            return false;                                            // 未知：绝不清账
        }
    }

    /// <summary>strict 结清本 actor（精确 Pointer+GoId）的全部 pending native-hide 债务；未知保留。</summary>
    private static bool SettlePendingReleaseStrict(IntPtr pointer, int goId)
    {
        for (int i = 0; i < PendingReleases.Count; i++)
        {
            VisualState pending = PendingReleases[i];
            if (pending == null || pending.GoId != goId || pending.Pointer != pointer) continue;
            // Adopt legacy receipts before any fallible operation; later Sync must stay strict too.
            pending.StrictPending = true;
            if (!HideOwnStrict(pending)) return false;
            if (!ReleaseNativeHideStrict(pending)) return false;     // 债务未清：保留回执（含 StrictPending）
            PendingReleases.RemoveAt(i);
            GameObject root = pending.Root;
            pending.Root = null;
            pending.Own = null;
            pending.Native = null;
            pending.Ref = null;
            pending.StrictPending = false;
            RetireRootDeferred(root);   // helper 上下文非安全点：root 销毁延后
            i--;                        // 同键可能有多条：继续扫
        }
        return true;
    }
#endif
}

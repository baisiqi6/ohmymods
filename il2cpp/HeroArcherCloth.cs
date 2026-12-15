// 英雄弓箭手·红双飘带表现（自有对象 + 一次共享材质；由 HeroArcherVisuals 的 LateUpdate 驱动）。
//
// 契约（operator 2026-09-14）：
//   internal static HeroArcherCloth {
//       internal sealed class Handle;
//       static Handle Create(Transform parent, SpriteRenderer reference);
//       static void Tick(Handle, float dt, float localVelocity, bool visible);
//       static void Destroy(Handle);
//       static void SetWind(Handle, float signedNormalized);   // 原生世界风：视觉方向/强度，-1..1
//   }
//
// 资源/呈现：
// - 肩部 root：父母节点 = 原生/自有 renderer 的父节点，localPosition = reference.localPosition
//   + (-5/32, 14/32, 0)（肩高 14px）；sprite 默认朝右，朝向由父 root scale.x 负责
//   （本模块只额外镜像 flipX）；地面 = 肩部 local y = -14/32，链长 24/22px 会折叠在身后，
//   绝不穿地；两条链锚点错开（后 1px、上 3px）避免加宽后合成单片；
// - 两条自有链（长 24px / 22px），每条一个自有 GameObject + MeshFilter + MeshRenderer(Mesh)：
//   8 节点 / 7 段 × 2 个平涂面，主体 3–4px / 尾部 2–3px，固定红色折面，无发光；
// - 材质只建一次（静态共享；shader = reference 共享材质的 shader ?? Sprites/Default ?? Unlit/Texture，
//   mainTexture = 自有 1x1 白纹理，绝不采样图集/不产生柔边光晕）；只用 sharedMaterial，
//   从不读写原生 renderer 的 material/propertyBlock；逐帧 alpha 走自有 MaterialPropertyBlock；
// - Android 2.4（#if ANDROID）：Renderer.Get/SetPropertyBlock ICall 缺失 → 不实例化 block，alpha 改为
//   烘进 cloth 网格已有的 vertex colors alpha 通道（rgb 仍为 BuildColors 像素色，与 PC 的
//   _Color/_RendererColor=(1,1,1,alpha) 在 Sprites/Default 下等价）；只在 alpha 变化时原地写 alpha
//   并重新提交同一数组（零分配），PC 分支保留 PropertyBlock 逐字不变；
// - 排序在身体后：sortingLayerID = reference.sortingLayerID、sortingOrder = reference.sortingOrder - 1；
// - 最终每面栅格成 1/32 格的稀疏像素行段（模拟状态不量化）；复用 Il2CppStructArray，
//   零逐帧托管分配；无坐标扫描（两条链各 8 点）、无协程、无 Unity 物理组件、无碰撞；
// - reference 只读（enabled/color.a/sorting/flip/layer），绝不读也绝不写 forceRenderingOff；
//   可见性由 caller 显式传入 visible（reference 被本模组隐藏时不会被误伤）。
//
// 调用方（HeroArcherVisuals）建议接线：
//   var cloth = HeroArcherCloth.Create(own.transform.parent, own);            // own = 自有 SpriteRenderer
//   float worldVx = (own.transform.position.x - state.LastWorldX) / dt;
//   float localVx = HeroArcherClothMath.LocalVelocityXFromWorld(worldVx, own.transform.parent.lossyScale.x);
//   HeroArcherCloth.Tick(cloth, dt, localVx, own.enabled);
//   HeroArcherCloth.SetWind(cloth, smoothedWind);   // World.WindSpeedCapped 采样后（operator 4Hz）平滑成 -1..1
//   // SetWind 只描述「视觉方向/强度」，不是物理 m/s；本类不引用任何游戏 World。
//   // Tick 必须**每帧恰好一次**（由 LateUpdate 驱动，全局 visual Sync 一帧至多一次），
//   // 不得从 OnShot 等事件里额外调用：固定步的 catch-up 账目按「每帧一次」设计。
//   // 移除/换场/池复用：HeroArcherCloth.Destroy(cloth);

using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class HeroArcherCloth
{
    internal const int ChainCount = 2;
    private const int FaceCount = (HeroArcherClothChain.NodeCount - 1) * HeroArcherScarfGeometry.FacesPerSegment;
    private const int RasterCapacity = FaceCount * HeroArcherScarfGeometry.RowsPerFace;

    /// <summary>肩部相对 sprite pivot 的偏移（像素；pivot 在脚，肩高 14px、中轴后 5px）。</summary>
    private const float ShoulderOffsetPixelsX = -5f;
    private const float ShoulderOffsetPixelsY = HeroArcherClothMath.ShoulderHeightPixels;

    private const float PrimaryLengthPixels = 24f;
    private const float SecondaryLengthPixels = 22f;

    /// <summary>两条链的锚点错开（后 1px、上 3px），加宽后仍保留两个尾部轮廓。</summary>
    private const float PrimaryAnchorPixelsX = 0f;
    private const float PrimaryAnchorPixelsY = 0f;
    private const float SecondaryAnchorPixelsX = -1f;
    private const float SecondaryAnchorPixelsY = 3f;

    /// <summary>两条链的风相位/拖曳比例不同 → 不会齐刷刷同一条线。</summary>
    private const float PrimaryPhase = 0f;
    private const float SecondaryPhase = 1.1f;
    private const float PrimaryDragScale = 1f;
    private const float SecondaryDragScale = 0.9f;
    private const float PrimaryWindScale = 1f;
    private const float SecondaryWindScale = 1.15f;

    /// <summary>cloth 画在身体后（同 sortingLayer 内）：主链 -1、副链 -2，顺序确定不打架。</summary>
    private const int PrimarySortingOffset = 1;
    private const int SecondarySortingOffset = 2;

    private const string RootName = "KEM_HeroArcherCloth";
    private const string ChainName = "KEM_HeroArcherClothChain";
    private const string MeshName = "KEM_HeroArcherClothMesh";

#if ANDROID
    // Android 2.4 没有 Renderer.Internal_GetPropertyBlock / Internal_SetPropertyBlock ICall：
    // alpha 走 cloth 网格已有的 vertex colors alpha 通道，不实例化 MaterialPropertyBlock。
#else
    private static readonly int ColorProperty = Shader.PropertyToID("_Color");
    private static readonly int RendererColorProperty = Shader.PropertyToID("_RendererColor");
    private static readonly MaterialPropertyBlock Tint = new MaterialPropertyBlock();
#endif

    private static Material _material;
    private static Texture2D _whiteTexture;
    private static bool _materialFailed;
    private static bool _warnedMaterial;
    private static bool _warnedBuild;
    private static bool _warnedTick;

    /// <summary>一名英雄的红双飘带（自有 root + 2 条链渲染器 + 2 条链状态）。</summary>
    internal sealed class Handle
    {
        internal GameObject Root;
        internal Transform RootTransform;
        internal SpriteRenderer Reference;
        internal GameObject ReferenceObject;
        internal Transform ReferenceTransform;
        internal HeroArcherClothChain[] Chains = new HeroArcherClothChain[ChainCount];
        internal Mesh[] Meshes = new Mesh[ChainCount];
        internal MeshFilter[] Filters = new MeshFilter[ChainCount];
        internal MeshRenderer[] Renderers = new MeshRenderer[ChainCount];
        internal GameObject[] ChainObjects = new GameObject[ChainCount];
        internal Il2CppStructArray<Vector3>[] Vertices = new Il2CppStructArray<Vector3>[ChainCount];
#if ANDROID
        /// <summary>建 chain 时的基准顶点色（rgb=调色板像素色、alpha=1）；alpha 变化只原地写 alpha 通道。</summary>
        internal Il2CppStructArray<Color>[] Colors = new Il2CppStructArray<Color>[ChainCount];
#endif
        internal int[][] RasterRows = new int[ChainCount][];
        internal int[][] RasterLeft = new int[ChainCount][];
        internal int[][] RasterRight = new int[ChainCount][];
        internal int[][] RasterCounts = new int[ChainCount][];
#if IL2CPP || MONO
        internal int[][] PrevRows = new int[ChainCount][];
        internal int[][] PrevLeft = new int[ChainCount][];
        internal int[][] PrevRight = new int[ChainCount][];
        internal int[][] PrevCounts = new int[ChainCount][];
        internal bool[] HasUploadedMesh = new bool[ChainCount];
#endif
        internal float WindClock;
        internal float LastOrientation;
        internal bool AppliedSecondarySortingOrder;
        internal bool AppliedVisible;
        internal float AppliedAlpha = float.NaN;
        internal int AppliedSortingLayer = int.MinValue;
        internal int AppliedSortingOrder = int.MinValue;
        internal int AppliedGoLayer = int.MinValue;
        internal bool AppliedFlipX;
    }

    /// <summary>
    /// 为一名英雄建立自有红双飘带。任一步失败 → 清掉已建的自有对象并返回 null（fail-closed，绝不露出半成品）。
    /// 幂等性由 caller 保证（每名英雄一次）；池复用/换场请先 Destroy 再 Create。
    /// </summary>
    internal static Handle Create(Transform parent, SpriteRenderer reference)
    {
        try
        {
            if (!IsLive(parent) || !IsLive(reference)) return null;

            Transform referenceTransform;
            GameObject referenceObject;
            Vector3 referenceLocal;
            int sortingLayer;
            int sortingOrder;
            int goLayer;
            bool flipX;
            Color referenceColor;
            try
            {
                referenceTransform = reference.transform;
                referenceObject = reference.gameObject;
                if (!IsLive(referenceTransform) || !IsLive(referenceObject)) return null;
#if IL2CPP && (BIE || ANDROID)
                referenceLocal = Il2CppFastRead.LocalPosition(referenceTransform);
#else
                referenceLocal = referenceTransform.localPosition;
#endif
                ReadReference(reference, referenceObject, out referenceColor, out sortingLayer, out sortingOrder, out goLayer, out flipX);
            }
            catch (Exception)
            {
                return null;
            }

            Material material = ResolveMaterial(reference);
            if (material == null)
            {
                WarnOnce(ref _warnedMaterial, "cloth unavailable: no usable sprite shader");
                return null;
            }

            Handle handle = new Handle();
            handle.Reference = reference;
            handle.ReferenceObject = referenceObject;
            handle.ReferenceTransform = referenceTransform;
            // 地面在肩部 local -14/32；各链减去自身锚点偏移得到链 local 地面。
            handle.Chains[0] = new HeroArcherClothChain(
                PrimaryLengthPixels / HeroArcherClothMath.PixelsPerUnit, PrimaryPhase, PrimaryDragScale, PrimaryWindScale,
                GroundYForAnchor(PrimaryAnchorPixelsY));
            handle.Chains[1] = new HeroArcherClothChain(
                SecondaryLengthPixels / HeroArcherClothMath.PixelsPerUnit, SecondaryPhase, SecondaryDragScale, SecondaryWindScale,
                GroundYForAnchor(SecondaryAnchorPixelsY));

            try
            {
                GameObject root = new GameObject(RootName);
                handle.Root = root;
                Transform rootTransform = root.transform;
                handle.RootTransform = rootTransform;
                rootTransform.SetParent(parent, false);
                rootTransform.localPosition = new Vector3(
                    referenceLocal.x + (flipX ? -ShoulderOffsetPixelsX : ShoulderOffsetPixelsX) / HeroArcherClothMath.PixelsPerUnit,
                    referenceLocal.y + ShoulderOffsetPixelsY / HeroArcherClothMath.PixelsPerUnit,
                    referenceLocal.z);
                rootTransform.localRotation = Quaternion.identity;
                rootTransform.localScale = flipX ? new Vector3(-1f, 1f, 1f) : Vector3.one;
                root.layer = goLayer;

                for (int c = 0; c < ChainCount; c++)
                {
                    float anchorPixelsX = c == 0 ? PrimaryAnchorPixelsX : SecondaryAnchorPixelsX;
                    float anchorPixelsY = c == 0 ? PrimaryAnchorPixelsY : SecondaryAnchorPixelsY;
                    int sortingOffset = c == 0 ? PrimarySortingOffset : SecondarySortingOffset;

                    GameObject chainObject = new GameObject(ChainName);
                    handle.ChainObjects[c] = chainObject;
                    Transform chainTransform = chainObject.transform;
                    chainTransform.SetParent(rootTransform, false);
                    chainTransform.localPosition = new Vector3(
                        anchorPixelsX / HeroArcherClothMath.PixelsPerUnit,
                        anchorPixelsY / HeroArcherClothMath.PixelsPerUnit,
                        0f);
                    chainTransform.localRotation = Quaternion.identity;
                    chainTransform.localScale = Vector3.one;
                    chainObject.layer = goLayer;

                    MeshFilter filter = chainObject.AddComponent<MeshFilter>();
                    MeshRenderer renderer = chainObject.AddComponent<MeshRenderer>();
                    Mesh mesh = new Mesh();
                    handle.Meshes[c] = mesh; // Own immediately, including partial initialization failures.
                    mesh.name = MeshName;
                    mesh.MarkDynamic();

                    Il2CppStructArray<Vector3> vertices = new Il2CppStructArray<Vector3>(HeroArcherScarfGeometry.VertexCount);
                    handle.Vertices[c] = vertices;
                    handle.RasterRows[c] = new int[RasterCapacity];
                    handle.RasterLeft[c] = new int[RasterCapacity];
                    handle.RasterRight[c] = new int[RasterCapacity];
                    handle.RasterCounts[c] = new int[FaceCount];
#if IL2CPP || MONO
                    handle.PrevRows[c] = new int[RasterCapacity];
                    handle.PrevLeft[c] = new int[RasterCapacity];
                    handle.PrevRight[c] = new int[RasterCapacity];
                    handle.PrevCounts[c] = new int[FaceCount];
#endif
                    mesh.vertices = vertices; // 空网格会拒绝 colors/triangles：先喂顶点
#if ANDROID
                    // 保留基准顶点色数组（rgb=调色板像素色、alpha=1）；ApplyAlpha 只在 alpha 变化时
                    // 原地写 alpha 通道并重新提交同一数组，不重建 rgb、不产生逐帧分配。
                    Il2CppStructArray<Color> colors = BuildColors(c);
                    handle.Colors[c] = colors;
                    mesh.colors = colors;
#else
                    mesh.colors = BuildColors(c);
#endif
                    mesh.triangles = BuildTriangles();
                    SetBounds(mesh, new Bounds(new Vector3(0f, -0.4f, 0f), new Vector3(3f, 3f, 1f)));

                    filter.sharedMesh = mesh;
                    renderer.sharedMaterial = material;
                    renderer.sortingLayerID = sortingLayer;
                    renderer.sortingOrder = sortingOrder - sortingOffset;
                    renderer.enabled = false;

                    handle.Meshes[c] = mesh;
                    handle.Filters[c] = filter;
                    handle.Renderers[c] = renderer;
                    if (!WriteMesh(handle, c)) throw new InvalidOperationException("initial scarf raster invalid");
                }
            }
            catch (Exception e)
            {
                WarnOnce(ref _warnedBuild, "cloth build failed: " + e.GetType().Name);
                Destroy(handle);
                return null;
            }

            handle.AppliedSortingLayer = sortingLayer;
            handle.AppliedSortingOrder = sortingOrder - PrimarySortingOffset;
            handle.AppliedGoLayer = goLayer;
            handle.AppliedFlipX = flipX;
            ApplyAlpha(handle, referenceColor.a);
            return handle;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 每帧同步（由 HeroArcherVisuals 的 LateUpdate 调用）：
    /// 推进两条链 → 重量化后的顶点 → 照搬 reference 的 enabled/alpha/sorting/layer/flip。
    /// </summary>
    /// <param name="dt">自上次 Tick 的秒数（非法值只在纯逻辑里被忽略；风钟也只在合法时推进）。</param>
    /// <param name="localVelocity">角色实际速度在父 local 的 X 分量（见 HeroArcherClothMath.LocalVelocityXFromWorld）。</param>
    /// <param name="visible">caller 明确给出的可见性（例如自有 SpriteRenderer.enabled）。</param>
    internal static void Tick(Handle handle, float dt, float localVelocity, bool visible)
    {
        if (handle == null) return;
        try
        {
            SpriteRenderer reference = handle.Reference;
            if (!IsLive(handle.Root) || !IsLive(reference) || !IsLive(handle.ReferenceObject))
            {
                Destroy(handle);
                return;
            }

            if (!visible)
            {
                SetVisible(handle, false);
                return; // 隐藏期间冻结：不推进、不写原生字段
            }

            Color color;
            int sortingLayer;
            int referenceOrder;
            int goLayer;
            bool flipX;
            try
            {
                ReadReference(reference, handle.ReferenceObject, out color, out sortingLayer, out referenceOrder, out goLayer, out flipX);
            }
            catch (Exception)
            {
                Destroy(handle);
                return;
            }

            if (HeroArcherClothMath.IsFinite(dt) && dt > 0f)
            {
                float step = dt > HeroArcherClothChain.MaxTickDelta ? HeroArcherClothChain.MaxTickDelta : dt;
                handle.WindClock += step;
                if (!HeroArcherClothMath.IsFinite(handle.WindClock)) handle.WindClock = 0f;
            }

            HeroArcherClothChain primary = handle.Chains[0];
            HeroArcherClothChain secondary = handle.Chains[1];
            if (primary == null || secondary == null)
            {
                Destroy(handle);
                return;
            }
            float simulationVelocity = flipX ? -localVelocity : localVelocity;
            primary.Step(dt, simulationVelocity, handle.WindClock);
            secondary.Step(dt, simulationVelocity, handle.WindClock);

            bool meshesValid = WriteMesh(handle, 0) & WriteMesh(handle, 1);
            ApplyAlpha(handle, color.a);
            ApplySorting(handle, sortingLayer, referenceOrder - PrimarySortingOffset, referenceOrder - SecondarySortingOffset);
            ApplyLayer(handle, goLayer);
            ApplyFlip(handle, flipX);
            SetVisible(handle, meshesValid);
        }
        catch (Exception e)
        {
            WarnOnce(ref _warnedTick, "cloth tick failed: " + e.GetType().Name);
            Destroy(handle);
        }
    }

    /// <summary>
    /// 原生世界风输入（视觉方向/强度，不是物理速度）：转发给两条链，signedNormalized ∈ [-1,1]
    /// （正/负 = 吹向父 local +x/−x）。NaN/±Inf 忽略；链内部再平滑，不产生跳变或爆炸。
    /// </summary>
    internal static void Reorient(Handle handle, float parentScaleX)
    {
        if (handle == null || !HeroArcherClothMath.IsFinite(parentScaleX) || Math.Abs(parentScaleX)<1e-5f || !IsLive(handle.Reference)) return;
#if IL2CPP && (BIE || ANDROID)
        bool flip=Il2CppFastRead.SpriteFlipX(handle.Reference);
#else
        bool flip=handle.Reference.flipX;
#endif
        float orientation=parentScaleX*(flip?-1f:1f);
        float old=handle.LastOrientation;
        if (old!=0f && old*orientation<0f)
        {
            float ratio=old/orientation;
            for (int i=0;i<ChainCount;i++)
            {
                float anchorX=(ShoulderOffsetPixelsX+(i==0?PrimaryAnchorPixelsX:SecondaryAnchorPixelsX))/32f;
                handle.Chains[i]?.Rebase(ratio,(ratio-1f)*anchorX);
            }
        }
        handle.LastOrientation=orientation;
        ApplyFlip(handle,flip);
    }

    internal static void SetWind(Handle handle, float signedNormalized)
    {
        if (handle == null) return;
        try
        {
            HeroArcherClothChain primary = handle.Chains[0];
            HeroArcherClothChain secondary = handle.Chains[1];
            if (primary != null) primary.SetWind(signedNormalized);
            if (secondary != null) secondary.SetWind(signedNormalized);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>销毁自有对象（root + 两条自有 mesh；共享材质/白纹理保留给其余英雄）。</summary>
    internal static void Destroy(Handle handle)
    {
        if (handle == null) return;
        try
        {
            GameObject root = handle.Root;
            handle.Root = null;
            handle.RootTransform = null;
            handle.Reference = null;
            handle.ReferenceObject = null;
            handle.ReferenceTransform = null;
            for (int c = 0; c < ChainCount; c++)
            {
                Mesh mesh = handle.Meshes[c];
                handle.Meshes[c] = null;
                handle.Filters[c] = null;
                handle.Renderers[c] = null;
                handle.ChainObjects[c] = null;
                handle.Vertices[c] = null;
                handle.RasterRows[c] = null;
                handle.RasterLeft[c] = null;
                handle.RasterRight[c] = null;
                handle.RasterCounts[c] = null;
#if IL2CPP || MONO
                handle.PrevRows[c] = null;
                handle.PrevLeft[c] = null;
                handle.PrevRight[c] = null;
                handle.PrevCounts[c] = null;
                handle.HasUploadedMesh[c] = false;
#endif
#if ANDROID
                handle.Colors[c] = null;
#endif
                handle.Chains[c] = null;
                DestroyOwn(mesh); // new Mesh() 不随 GameObject 释放
            }
            DestroyOwn(root);
        }
        catch (Exception)
        {
        }
    }

    // ============================================================
    // 顶点写入（每帧：只写量化后的呈现坐标）
    // ============================================================

    /// <summary>Seven segments, two flat-color faces each; every row occupies one fixed slot.</summary>
    private static bool WriteMesh(Handle handle, int index)
    {
        HeroArcherClothChain chain = handle.Chains[index];
        Il2CppStructArray<Vector3> vertices = handle.Vertices[index];
        int[] rows = handle.RasterRows[index], left = handle.RasterLeft[index], right = handle.RasterRight[index];
        int[] counts = handle.RasterCounts[index];
        if (chain == null || vertices == null || rows == null || left == null || right == null || counts == null) return false;
#if IL2CPP || MONO
        int[] prevRows = handle.PrevRows[index], prevLeft = handle.PrevLeft[index], prevRight = handle.PrevRight[index];
        int[] prevCounts = handle.PrevCounts[index];
        bool dirty = !handle.HasUploadedMesh[index];
#endif
        for (int segment = 0; segment < HeroArcherClothChain.NodeCount - 1; segment++)
        {
            if (!HeroArcherScarfGeometry.TrySegment(chain.PointsX, chain.PointsY, segment, index, handle.WindClock, out var band,
                attachmentBridge: index == 1))
                return ClearInvalidMesh(handle, index);
            for (int face = 0; face < HeroArcherScarfGeometry.FacesPerSegment; face++)
            {
                int faceIndex = segment * HeroArcherScarfGeometry.FacesPerSegment + face;
                int slot = faceIndex * HeroArcherScarfGeometry.RowsPerFace;
                if (!HeroArcherScarfGeometry.TryRasterFace(band, face, rows, left, right, slot, out int count))
                    return ClearInvalidMesh(handle, index);
                counts[faceIndex] = count;
#if IL2CPP || MONO
                // Fixed slots past count are not part of the silhouette; they are always zero in the mesh.
                if (!dirty)
                    dirty = count != prevCounts[faceIndex]
                        || !rows.AsSpan(slot, count).SequenceEqual(prevRows.AsSpan(slot, count))
                        || !left.AsSpan(slot, count).SequenceEqual(prevLeft.AsSpan(slot, count))
                        || !right.AsSpan(slot, count).SequenceEqual(prevRight.AsSpan(slot, count));
#endif
            }
        }

#if IL2CPP || MONO
        if (!dirty) return true;
#endif
#if IL2CPP
        Span<Vector3> output = vertices.AsSpan();
        output.Clear();
#elif MONO
        Span<Vector3> output = ((Vector3[])vertices).AsSpan();
        output.Clear();
#else
        // Managed fixtures link this file against an indexer-only array double.
        var output = vertices;
        ClearVertices(vertices);
#endif
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
        float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        for (int face = 0; face < FaceCount; face++)
        {
            int slot = face * HeroArcherScarfGeometry.RowsPerFace;
            for (int run = 0; run < counts[face]; run++)
            {
                int cell = slot + run;
                float x0 = left[cell] / HeroArcherClothMath.PixelsPerUnit;
                float x1 = right[cell] / HeroArcherClothMath.PixelsPerUnit;
                float y0 = rows[cell] / HeroArcherClothMath.PixelsPerUnit;
                float y1 = (rows[cell] + 1) / HeroArcherClothMath.PixelsPerUnit;
                int start = cell * 4;
                output[start] = new Vector3(x0, y0, 0f);
                output[start + 1] = new Vector3(x1, y0, 0f);
                output[start + 2] = new Vector3(x0, y1, 0f);
                output[start + 3] = new Vector3(x1, y1, 0f);
                if (x0 < minX) minX = x0;
                if (x1 > maxX) maxX = x1;
                if (y0 < minY) minY = y0;
                if (y1 > maxY) maxY = y1;
            }
        }
        Mesh mesh = handle.Meshes[index];
#if IL2CPP && (BIE || ANDROID)
        Il2CppFastRead.MeshSetVertices(mesh, vertices);
#else
        mesh.vertices = vertices;
#endif
        SetBounds(mesh, new Bounds(new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, 0f),
            new Vector3(maxX - minX, maxY - minY, 1f)));
#if IL2CPP || MONO
        rows.AsSpan().CopyTo(prevRows);
        left.AsSpan().CopyTo(prevLeft);
        right.AsSpan().CopyTo(prevRight);
        counts.AsSpan().CopyTo(prevCounts);
        handle.HasUploadedMesh[index] = true;
#endif
        return true;
    }

    private static bool ClearInvalidMesh(Handle handle, int index)
    {
#if IL2CPP || MONO
        handle.HasUploadedMesh[index] = false;
#endif
        var mesh = handle.Meshes[index];
        var vertices = handle.Vertices[index];
        ClearVertices(vertices);
        if (IsLive(mesh))
        {
#if IL2CPP && (BIE || ANDROID)
            Il2CppFastRead.MeshSetVertices(mesh, vertices);
#else
            mesh.vertices = vertices;
#endif
        }
        return false;
    }

    private static void SetBounds(Mesh mesh, Bounds bounds)
    {
#if IL2CPP && (BIE || ANDROID)
        Il2CppFastRead.MeshSetBounds(mesh, bounds);
#else
        mesh.bounds = bounds;
#endif
    }

    private static void ClearVertices(Il2CppStructArray<Vector3> vertices)
    {
#if IL2CPP
        vertices.AsSpan().Clear();
        GC.KeepAlive(vertices); // The borrowed span does not own the IL2CPP array handle.
#elif MONO
        ((Vector3[])vertices).AsSpan().Clear();
#else
        // Managed fixtures link this file against an indexer-only array double.
        for (int i = 0; i < vertices.Length; i++) vertices[i] = Vector3.zero;
#endif
    }

    private static Il2CppStructArray<Color> BuildColors(int index)
    {
        var colors = new Il2CppStructArray<Color>(HeroArcherScarfGeometry.VertexCount);
        for (int segment = 0; segment < HeroArcherClothChain.NodeCount - 1; segment++)
        {
            for (int face = 0; face < HeroArcherScarfGeometry.FacesPerSegment; face++)
            {
                int rgb = HeroArcherScarfGeometry.FaceRgb(index, segment, face);
                Color color = new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
                int start = segment * HeroArcherScarfGeometry.VerticesPerSegment
                    + face * HeroArcherScarfGeometry.VerticesPerFace;
                for (int cell = 0; cell < HeroArcherScarfGeometry.RowsPerFace; cell++)
                    for (int corner = 0; corner < 4; corner++) colors[start + cell * 4 + corner] = color;
            }
        }
        return colors;
    }

    private static Il2CppStructArray<int> BuildTriangles()
    {
        int cells = (HeroArcherClothChain.NodeCount - 1) * HeroArcherScarfGeometry.FacesPerSegment
            * HeroArcherScarfGeometry.RowsPerFace;
        var triangles = new Il2CppStructArray<int>(cells * 6);
        for (int cell = 0; cell < cells; cell++)
        {
            int a = cell * 4, index = cell * 6;
            triangles[index] = a;
            triangles[index + 1] = a + 1;
            triangles[index + 2] = a + 2;
            triangles[index + 3] = a + 2;
            triangles[index + 4] = a + 1;
            triangles[index + 5] = a + 3;
        }
        return triangles;
    }

    // ============================================================
    // reference 同步（只读原生，只在变化时写自有对象）
    // ============================================================

    private static bool IsLive(UnityEngine.Object obj)
    {
#if IL2CPP && (BIE || ANDROID)
        return Il2CppFastRead.IsLive(obj);
#else
        return obj != null;
#endif
    }

    private static void ReadReference(SpriteRenderer reference, GameObject root, out Color color, out int sortingLayer,
        out int sortingOrder, out int goLayer, out bool flipX)
    {
#if IL2CPP && (BIE || ANDROID)
        color = Il2CppFastRead.SpriteColor(reference);
        sortingLayer = Il2CppFastRead.RendererSortingLayerID(reference);
        sortingOrder = Il2CppFastRead.RendererSortingOrder(reference);
        goLayer = Il2CppFastRead.GameObjectLayer(root);
        flipX = Il2CppFastRead.SpriteFlipX(reference);
#else
        color = reference.color;
        sortingLayer = reference.sortingLayerID;
        sortingOrder = reference.sortingOrder;
        goLayer = root.layer;
        flipX = reference.flipX;
#endif
    }

    private static void ApplyAlpha(Handle handle, float alpha)
    {
        if (!HeroArcherClothMath.IsFinite(alpha)) return;
        if (handle.AppliedAlpha == alpha) return;
        handle.AppliedAlpha = alpha;
#if ANDROID
        // Android 2.4 无 Renderer.Get/SetPropertyBlock ICall：PC 的 _Color/_RendererColor block tint
        // 在这里改为把 alpha 烘进 cloth 网格已有的 vertex colors alpha 通道。rgb 保持 BuildColors 的
        // 固定像素色（PC block 的 rgb 恰为 1,1,1，Sprites/Default 下两者最终颜色等价）；只在 alpha
        // 变化时原地写同一数组并重新提交，不逐帧分配、不重建整个数组。
        for (int c = 0; c < ChainCount; c++)
        {
            Il2CppStructArray<Color> colors = handle.Colors[c];
            Mesh mesh = handle.Meshes[c];
            if (colors == null || !IsLive(mesh)) continue;
            for (int i = 0; i < colors.Length; i++)
            {
                Color color = colors[i];
                color.a = alpha;
                colors[i] = color;
            }
            Il2CppFastRead.MeshSetColors(mesh, colors);
        }
#else
        var tint = new Color(1f, 1f, 1f, alpha);
#if IL2CPP && BIE
        Il2CppFastRead.PropertyBlockSetColor(Tint, ColorProperty, tint);
        Il2CppFastRead.PropertyBlockSetColor(Tint, RendererColorProperty, tint);
#else
        Tint.SetColor(ColorProperty, tint);
        Tint.SetColor(RendererColorProperty, tint);
#endif
        for (int c = 0; c < ChainCount; c++)
        {
            MeshRenderer renderer = handle.Renderers[c];
            if (!IsLive(renderer)) continue;
#if IL2CPP && BIE
            Il2CppFastRead.RendererSetPropertyBlock(renderer, Tint);
#else
            renderer.SetPropertyBlock(Tint);
#endif
        }
#endif
    }

    private static void ApplySorting(Handle handle, int sortingLayer, int primarySortingOrder, int secondarySortingOrder)
    {
        if (handle.AppliedSortingLayer == sortingLayer && handle.AppliedSortingOrder == primarySortingOrder
            && handle.AppliedSecondarySortingOrder == (secondarySortingOrder == primarySortingOrder - 1)) return;
        handle.AppliedSortingLayer = sortingLayer;
        handle.AppliedSortingOrder = primarySortingOrder;
        handle.AppliedSecondarySortingOrder = secondarySortingOrder == primarySortingOrder - 1;
        for (int c = 0; c < ChainCount; c++)
        {
            MeshRenderer renderer = handle.Renderers[c];
            if (!IsLive(renderer)) continue;
#if IL2CPP && (BIE || ANDROID)
            Il2CppFastRead.RendererSetSortingLayerID(renderer, sortingLayer);
            Il2CppFastRead.RendererSetSortingOrder(renderer, c == 0 ? primarySortingOrder : secondarySortingOrder);
#else
            renderer.sortingLayerID = sortingLayer;
            renderer.sortingOrder = c == 0 ? primarySortingOrder : secondarySortingOrder;
#endif
        }
    }

    private static void ApplyLayer(Handle handle, int goLayer)
    {
        if (handle.AppliedGoLayer == goLayer) return;
        handle.AppliedGoLayer = goLayer;
        GameObject root = handle.Root;
        if (IsLive(root)) SetLayer(root, goLayer);
        for (int c = 0; c < ChainCount; c++)
        {
            MeshRenderer renderer = handle.Renderers[c];
            if (!IsLive(renderer)) continue;
            var go = handle.ChainObjects[c]; // An owned renderer cannot move to a different GameObject.
            if (IsLive(go)) SetLayer(go, goLayer);
        }
    }

    private static void SetLayer(GameObject go, int layer)
    {
#if IL2CPP && (BIE || ANDROID)
        Il2CppFastRead.GameObjectSetLayer(go, layer);
#else
        go.layer = layer;
#endif
    }

    private static void ApplyFlip(Handle handle, bool flipX)
    {
        if (handle.AppliedFlipX == flipX) return;
        handle.AppliedFlipX = flipX;
        Transform rootTransform = handle.RootTransform;
        if (IsLive(rootTransform))
        {
#if IL2CPP && (BIE || ANDROID)
            Il2CppFastRead.TransformSetLocalScale(rootTransform, flipX ? new Vector3(-1f, 1f, 1f) : Vector3.one);
            Vector3 origin = Il2CppFastRead.LocalPosition(handle.ReferenceTransform);
            Il2CppFastRead.TransformSetLocalPosition(rootTransform,
                new Vector3(origin.x + (flipX ? -ShoulderOffsetPixelsX : ShoulderOffsetPixelsX) / 32f, origin.y + ShoulderOffsetPixelsY / 32f, origin.z));
#else
            rootTransform.localScale = flipX ? new Vector3(-1f, 1f, 1f) : Vector3.one;
            Vector3 origin = handle.ReferenceTransform.localPosition;
            rootTransform.localPosition = new Vector3(origin.x + (flipX ? -ShoulderOffsetPixelsX : ShoulderOffsetPixelsX) / 32f, origin.y + ShoulderOffsetPixelsY / 32f, origin.z);
#endif
        }
    }

    private static void SetVisible(Handle handle, bool visible)
    {
        if (handle.AppliedVisible == visible) return;
        handle.AppliedVisible = visible;
        for (int c = 0; c < ChainCount; c++)
        {
            MeshRenderer renderer = handle.Renderers[c];
            if (!IsLive(renderer)) continue;
#if IL2CPP && (BIE || ANDROID)
            Il2CppFastRead.RendererSetEnabled(renderer, visible);
#else
            renderer.enabled = visible;
#endif
        }
    }

    // ============================================================
    // 共享资源（一次构建，所有英雄共用；绝不借用/修改原生材质与纹理）
    // ============================================================

    private static Material ResolveMaterial(SpriteRenderer reference)
    {
        Material material = _material;
        if (material != null) return material;
        if (_materialFailed) return null;
        try
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                _materialFailed = true;
                return null;
            }

            Texture2D white = ResolveWhiteTexture();
            if (white == null)
            {
                _materialFailed = true;
                return null;
            }

            material = new Material(shader);
            // Publish only after every required property is initialized.
            material.name = "KEM_HeroArcherClothMaterial";
            material.mainTexture = white; // 严禁采样英雄图集：1x1 白纹理 + 顶点色
            material.color = Color.white;
            material.renderQueue = 3000; // 与 sprite 同队列，靠 sortingOrder 落在身体后
            _material = material;
            return material;
        }
        catch (Exception)
        {
            _materialFailed = true;
            DestroyOwn(material);
            return null;
        }
    }

    private static Texture2D ResolveWhiteTexture()
    {
        Texture2D texture = _whiteTexture;
        if (texture != null) return texture;
        try
        {
            texture = new Texture2D(1, 1);
            // Publish only after initialization.
            texture.name = "KEM_HeroArcherClothWhite";
            texture.SetPixel(0, 0, Color.white);
            texture.Apply();
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            _whiteTexture = texture;
            return texture;
        }
        catch (Exception)
        {
            DestroyOwn(texture);
            return null;
        }
    }

    /// <summary>链 local 地面 Y：肩部 local -14/32 减去该链锚点相对肩部的 y 偏移。</summary>
    private static float GroundYForAnchor(float anchorPixelsY)
    {
        return (-HeroArcherClothMath.ShoulderHeightPixels - anchorPixelsY) / HeroArcherClothMath.PixelsPerUnit;
    }

    private static void DestroyOwn(UnityEngine.Object target)
    {
        if (!IsLive(target)) return;
        try
        {
            UnityEngine.Object.Destroy(target);
        }
        catch (Exception)
        {
        }
    }

    private static void WarnOnce(ref bool warned, string message)
    {
        if (warned) return;
        warned = true;
        try
        {
            Debug.LogWarning("[KEM] " + message);
        }
        catch (Exception)
        {
        }
    }
}

using System;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>
/// 银行增强的唯一世界 scope：Banker hooks、共享金库、银行助手、税收小队与自动补货
/// 都从这里判定当前世界是否就绪。判定只看当前 BiomeHolder，绝不依据角色/对象的来源世界。
///
/// 三态语义：
/// - Active：ModEnabled 且 BiomeHolder 返回有效的非负编号；
/// - Inactive：总开关关闭；
/// - Unknown：配置未初始化 / BiomeHolder 未就绪 / 读取异常 / 负数编号。
///   Unknown 与 Inactive 都不新增任何增强，但调用方必须区别对待：Unknown 暂缓并
///   保留已改参数的 restore receipt，Inactive 才归还本补丁写过的值。
///
/// 经济写入（账本、入账、扣款）在 scope 之外还要过 <see cref="IsAuthorityBanker"/>：
/// world auth + 当前 gameLayer/scene + 本体身份。真实读档时 kingdom.banker 可能为
/// null（fixedID903 银行家不会被 Castle 重新赋引用），此时当前层的 banker 仍须工作，
/// 因此只在 native 非 null 且指向他人时拒绝。纯本地视觉只依赖 IsActive，
/// 不因客户端无主机权限而关闭。
/// </summary>
internal static class GreekBankScope
{
    internal enum Scope { Unknown, Inactive, Active }

    private static bool _loggedFailure;

    internal static Scope Current()
    {
        try
        {
            var enabled = ModConfig.Enabled;
            if (enabled == null) return Scope.Unknown;
            // 关闭优先于世界判定：关掉总开关必须能立刻归还本补丁写过的参数，
            // 不能因为此刻正在加载而把 receipt 留到下一个世界。
            if (!enabled.Value) return Scope.Inactive;
            if (ReadBiomeIndex() < 0) return Scope.Unknown;
            return Scope.Active;
        }
        catch (Exception e)
        {
            ReportFailure(e);
            return Scope.Unknown;
        }
    }

    /// <summary>当前世界是否就绪且模组开启（纯本地增强与本地视觉的闸门）。</summary>
    internal static bool IsActive => Current() == Scope.Active;

    internal static bool IsEgyptActive
    {
        get
        {
            try { return ModConfig.Enabled?.Value == true && ReadBiomeIndex() == 6; }
            catch (Exception e) { ReportFailure(e); return false; }
        }
    }

    private static int ReadBiomeIndex()
    {
#if IL2CPP
        return Il2CppFastRead.BiomeIndex();
#else
        BiomeHolder holder = BiomeHolder.Inst;
        return holder == null ? -1 : holder.BiomeIndex;
#endif
    }

    /// <summary>总开关状态（不含世界判定），供 owned 收尾（落盘/归还）使用。</summary>
    internal static bool IsModEnabled
    {
        get
        {
            try
            {
                var enabled = ModConfig.Enabled;
                return enabled != null && enabled.Value;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// 纯本地身份闸门：有效世界 scope + 传入 banker 是当前 gameLayer/scene 里的活本体。
    /// 不要求主机权限——本地行为/视觉在客机上照常生效。
    /// </summary>
    internal static bool IsCurrentBanker(Banker banker, GameObject owner = null, Transform transform = null)
    {
        try
        {
            if (!Live(banker) || !IsActive) return false;
#if IL2CPP
            if (ReferenceEquals(owner, null) && ReferenceEquals(transform, null))
            {
                if (!Il2CppFastRead.ComponentActiveInHierarchy(banker) || !IsInCurrentLayer(banker)) return false;
            }
            else
            {
                owner ??= banker.gameObject;
                if (!Live(owner) || !ActiveInHierarchy(owner) || !IsInCurrentLayer(owner, transform ?? banker.transform))
                    return false;
            }
#else
            owner ??= banker.gameObject;
            if (!Live(owner) || !ActiveInHierarchy(owner)) return false;
            if (!IsInCurrentLayer(owner, transform ?? banker.transform)) return false;
#endif
            Managers managers = ReadManagers();
            Kingdom kingdom = Live(managers) ? managers.kingdom : null;
            if (!Live(kingdom)) return false;
            Banker native = kingdom.banker;
            return !Live(native) || native.Pointer == banker.Pointer;
        }
        catch (Exception e)
        {
            ReportFailure(e);
            return false;
        }
    }

    /// <summary>
    /// 经济写入闸门：<see cref="IsCurrentBanker"/> 之外还要 world auth。
    /// <paramref name="banker"/> 为 null、在异层/旧场景、非活动对象，或 kingdom.banker
    /// 指向别的实例时一律拒绝。
    /// </summary>
    internal static bool IsAuthorityBanker(Banker banker, GameObject owner = null, Transform transform = null)
    {
        try
        {
#if IL2CPP
            return Il2CppFastRead.HasWorldAuth() && IsCurrentBanker(banker, owner, transform);
#else
            return NetworkBigBoss.HasWorldAuth && IsCurrentBanker(banker, owner, transform);
#endif
        }
        catch (Exception e)
        {
            ReportFailure(e);
            return false;
        }
    }

    /// <summary>
    /// 对象是否仍属于当前 world 的 gameLayer 与同一 scene。用于在换岛/卸载/切世界后
    /// 区分“还活着的本世界对象”（可做原生回滚）与“旧场景残留”（只丢本地引用，
    /// 绝不发 RPC、绝不触碰原生对象）。读取异常一律按不是当前层处理。
    /// </summary>
    internal static bool IsInCurrentLayer(Component component)
    {
        if (!Live(component)) return false;
#if IL2CPP
        try
        {
            return Il2CppFastRead.ComponentGameObjectPtr(component) != IntPtr.Zero
                && TryActiveLayer(out var layer, out var root)
                && Il2CppFastRead.ComponentIsInLayer(component, layer)
                && Il2CppFastRead.ComponentSceneHandle(component) == LayerSceneHandle(root);
        }
#else
        try { return InLayer(component.gameObject, component.transform); }
#endif
        catch (Exception e) { ReportFailure(e); return false; }
    }

    internal static bool IsInCurrentLayer(GameObject gameObject)
    {
        if (!Live(gameObject)) return false;
#if IL2CPP
        try
        {
            return TryActiveLayer(out var layer, out var root)
                && Il2CppFastRead.GameObjectIsInLayer(gameObject, layer)
                && Il2CppFastRead.SceneHandle(gameObject) == LayerSceneHandle(root);
        }
#else
        try { return InLayer(gameObject, gameObject.transform); }
#endif
        catch (Exception e) { ReportFailure(e); return false; }
    }

    internal static bool IsInCurrentLayer(GameObject owner, Transform self)
    {
        try { return InLayer(owner, self); }
        catch (Exception e) { ReportFailure(e); return false; }
    }

    private static bool InLayer(GameObject owner, Transform self)
    {
        if (!Live(owner) || !Live(self)) return false;
#if IL2CPP
        return TryActiveLayer(out var layer, out var layerObject)
            && Il2CppFastRead.TransformIsInLayer(self, layer)
            && Il2CppFastRead.SceneHandle(owner) == LayerSceneHandle(layerObject);
#else
        Managers managers = ReadManagers();
        World world = Live(managers) ? managers.world : null;
        Transform layer = Live(world) ? world.gameLayer : null;
        if (!Live(layer) || !Live(layer.gameObject) || !layer.gameObject.activeInHierarchy) return false;
        if (!self.IsChildOf(layer)) return false;
        return owner.scene.handle == layer.gameObject.scene.handle;
#endif
    }

    private static Managers ReadManagers()
    {
#if IL2CPP
        return Il2CppFastRead.ManagersInst();
#else
        return Managers.Inst;
#endif
    }

    internal static GameObject LayerRoot(Transform layer)
    {
#if BIE && IL2CPP && !ANDROID
        return FrameWorldContext.LiveLayerRoot(layer);
#else
        return Live(layer) ? layer.gameObject : null;
#endif
    }

#if IL2CPP
    private static bool TryActiveLayer(out Transform layer, out GameObject root)
    {
        Managers managers = ReadManagers();
        World world = Live(managers) ? managers.world : null;
        layer = Live(world) ? world.gameLayer : null;
        root = LayerRoot(layer);
        return Live(root) && ActiveInHierarchy(root);
    }

    private static int _layerFrame, _layerScene;
    private static (IntPtr Wrapper, IntPtr Engine) _layerObject;
    private static int LayerSceneHandle(GameObject layer)
    {
        int frame = Il2CppFastRead.FrameCount();
        var key = (layer.Pointer, layer.m_CachedPtr);
        if (frame > 0 && frame == _layerFrame && key == _layerObject) return _layerScene;
        int handle = Il2CppFastRead.SceneHandle(layer);
        if (frame > 0)
        {
            _layerFrame = frame;
            _layerObject = key;
            _layerScene = handle;
        }
        return handle;
    }
#endif

    private static bool Live(UnityEngine.Object obj)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(obj);
#else
        return obj != null;
#endif
    }

    private static bool ActiveInHierarchy(GameObject obj)
    {
#if IL2CPP
        return Il2CppFastRead.ActiveInHierarchy(obj);
#else
        return obj.activeInHierarchy;
#endif
    }

    private static void ReportFailure(Exception error)
    {
        if (_loggedFailure) return;
        _loggedFailure = true;
        KingdomEnhancedPlugin.Instance?.LogSource.LogWarning(
            "[BankScope] World read fault; treating scope as unknown this frame: "
            + error.GetType().Name);
    }
}

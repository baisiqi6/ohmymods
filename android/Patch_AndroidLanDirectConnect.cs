#if ANDROID
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using KingdomEnhancedMod;
using MelonLoader;
using UnityEngine;
using Menu = Il2Cpp.Menu;
using NetworkingSearchMode = Il2Cpp.NetworkingSearchMode;
using UNetRouter = Il2Cpp.UNetRouter;
using LanInterfaceCandidate = OhMyMods.AndroidProbe.AndroidLanDirectConnectPolicy.LanInterfaceCandidate;

namespace OhMyMods.AndroidProbe;

internal static class AndroidLanDirectConnect
{
    private const int DefaultPort = AndroidLanDirectConnectPolicy.DefaultPort;
    private static readonly string[] RouteProbeAddresses = { "192.168.1.1", "10.0.0.1" };
    private static MenuNode[] originalMenuNodes;
    private static NetworkBigBoss originalBoss;
    private static bool originalNetworking;
    private static NetworkingSearchMode originalModes;
    private static Menu originalMenu;
    private static bool disconnecting;
    private static string lanIp;
    private static string lastNotice;
    private static long nextIpRefresh;
    private static (string Ip, bool Online, bool HostAuth, bool ClientPresent, string Notice) summaryState;
    private static string cachedSummary;

    private static bool IsEnabled => disconnecting || ModConfig.LanDirectConnectEnabled?.Value == true;

    internal static string StatusHelp => "两台设备需在同一局域网，并使用同一版本的 Android 游戏。"
        + "主机在暂停→多人模式允许在线加入，客机输入主机显示的 IPv4。";

    internal static string StatusSummary
    {
        get
        {
            if (!IsEnabled)
                return "已关闭（默认）";

            RefreshLanIp();
            bool online = NetworkBigBoss.Instance != null && NetworkBigBoss.IsOnline;
            var state = (Ip: lanIp, Online: online, HostAuth: online && NetworkBigBoss.HasWorldAuth,
                ClientPresent: online && NetworkBigBoss.IsClientPresent, Notice: lastNotice);
            if (cachedSummary == null || state != summaryState)
            {
                summaryState = state;
                cachedSummary = AndroidLanDirectConnectPolicy.FormatStatusSummary(true, state.Ip, state.Online,
                    state.HostAuth, state.ClientPresent, state.Notice);
            }
            return cachedSummary;
        }
    }

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var bossStart = RequireMethod(typeof(NetworkBigBoss), nameof(NetworkBigBoss.Start));
        var setupMenu = RequireMethod(typeof(Menu), nameof(Menu.SetupMultiplayerUI),
            typeof(bool), typeof(NetworkingSearchMode), typeof(bool), typeof(bool), typeof(bool));
        var updateMenu = RequireMethod(typeof(Menu), nameof(Menu.UpdateMenuStatus));
        var startHosting = RequireMethod(typeof(UNetRouter), nameof(UNetRouter.StartHostingCore));
        var directConnect = RequireMethod(typeof(Menu), nameof(Menu.OnButtonDirectConnect));
        var disconnect = RequireMethod(typeof(UNetRouter), nameof(UNetRouter.Disconnect), typeof(Il2CppSystem.Action), typeof(bool));
        var getUsername = RequireMethod(typeof(Il2Cpp.AndroidManager), nameof(Il2Cpp.AndroidManager.GetUsername));

        harmony.Patch(bossStart, prefix: Handler(nameof(BossStartPrefix)));
        harmony.Patch(setupMenu, postfix: Handler(nameof(MenuPostfix)));
        harmony.Patch(updateMenu, postfix: Handler(nameof(MenuPostfix)));
        harmony.Patch(startHosting, prefix: Handler(nameof(StartHostingPrefix)), postfix: Handler(nameof(StartHostingPostfix)));
        harmony.Patch(directConnect, prefix: Handler(nameof(DirectConnectPrefix)));
        harmony.Patch(disconnect, postfix: Handler(nameof(DisconnectPostfix)));
        harmony.Patch(getUsername, finalizer: Handler(nameof(GetUsernameFinalizer)));
        MelonLogger.Msg("ANDROID_LAN_DIRECT_CONNECT_REGISTERED");
    }

    private static MethodInfo RequireMethod(Type type, string name, params Type[] parameters)
        => AccessTools.Method(type, name, parameters) ?? throw new MissingMethodException(type.FullName, name);

    private static HarmonyMethod Handler(string name)
        => new(AccessTools.Method(typeof(AndroidLanDirectConnect), name));

    private static void BossStartPrefix(NetworkBigBoss __instance)
    {
        if (IsEnabled)
            EnableDirectConnect(__instance);
    }

    private static void MenuPostfix(Menu __instance)
    {
        if (IsEnabled)
            ApplyMenuUiState(__instance, true, refreshStatus: false);
    }

    private static void StartHostingPrefix()
    {
        if (!IsEnabled)
            return;

        // ConnectToIP leaves the remote address here. A null address binds AnyIpv4.
        UNetRouter.networkAddress = null;
        UNetRouter.networkPort = DefaultPort;
        RefreshLanIp();
        MelonLogger.Msg($"ANDROID_LAN_HOST_START port={DefaultPort} ip={lanIp ?? "unknown"}");
    }

    private static void StartHostingPostfix(bool __result)
    {
        if (!IsEnabled)
            return;

        lastNotice = __result ? null : "开房绑定 UDP 37200 失败";
        bool hasBoss = NetworkBigBoss.Instance != null;
        MelonLogger.Msg($"ANDROID_LAN_HOST_STARTED ok={__result} online={hasBoss && NetworkBigBoss.IsOnline} hostAuth={hasBoss && NetworkBigBoss.HasWorldAuth}");
    }

    private static bool DirectConnectPrefix(Menu __instance)
    {
        if (!IsEnabled)
            return true;

        EnsureRouterReady();
        var input = __instance.rootNetConnectUI_ConnectIP;
        if (!AndroidLanDirectConnectPolicy.TryNormalizeIpv4(input != null ? input.text : null, out string address))
        {
            lastNotice = "IP 格式无效，请输入如 192.168.1.10";
            MelonLogger.Msg("ANDROID_LAN_INVALID_IP");
            return false;
        }

        input.text = address;
        lastNotice = null;
        MelonLogger.Msg($"ANDROID_LAN_CONNECT_REQUEST ip={address} port={DefaultPort}");
        return true;
    }

    private static void DisconnectPostfix()
    {
        if (!IsEnabled)
            return;

        UNetRouter.networkAddress = null;
        MelonLogger.Msg("ANDROID_LAN_DISCONNECT");
    }

    private static Exception GetUsernameFinalizer(Exception __exception, ref string __result)
    {
        if (!IsEnabled)
            return __exception;

        // Google Play sign-in can be absent even when the base APK reports userSignedIn=true.
        if (__exception != null || string.IsNullOrEmpty(__result))
            __result = "Player";
        return null;
    }

    internal static void OnToggleChanged(bool enabled)
    {
        if (enabled)
        {
            EnsureRouterReady();
            RefreshLanIp();
            if (Menu.InstExists)
                ApplyMenuUiState(Menu.Inst, true, refreshStatus: true);
            return;
        }

        try
        {
            // The saved preference is already off, but the current session still needs disconnect cleanup.
            disconnecting = true;
            var boss = NetworkBigBoss.Instance;
            if (boss != null && NetworkBigBoss.IsOnline)
                boss.Disconnect(null);
        }
        catch (Exception error)
        {
            MelonLogger.Warning("ANDROID_LAN_DISCONNECT failed: " + error.Message);
        }
        finally
        {
            disconnecting = false;
        }

        if (originalBoss != null)
        {
            originalBoss.enableNetworking = originalNetworking;
            originalBoss.enabledModes = originalModes;
        }
        originalBoss = null;
        if (originalMenu != null)
            ApplyMenuUiState(originalMenu, false, refreshStatus: true);
        originalMenu = null;
        originalMenuNodes = null;
        lastNotice = null;
        cachedSummary = null;
    }

    private static void EnableDirectConnect(NetworkBigBoss boss)
    {
        if (originalBoss != boss)
        {
            originalBoss = boss;
            originalNetworking = boss.enableNetworking;
            originalModes = boss.enabledModes;
        }
        boss.enableNetworking = true;
        boss.enabledModes = (NetworkingSearchMode)AndroidLanDirectConnectPolicy.ComputeDirectConnectModes((int)boss.enabledModes);
    }

    private static void EnsureRouterReady()
    {
        var boss = NetworkBigBoss.Instance;
        if (boss == null)
            return;

        EnableDirectConnect(boss);
        if (boss._unetRouter == null)
        {
            var router = boss.gameObject.AddComponent<UNetRouter>();
            router.Setup(boss);
            boss._unetRouter = router;
            boss._activeNetRouter = router;
        }
        else if (boss._activeNetRouter == null)
        {
            boss._activeNetRouter = boss._unetRouter;
        }
    }

    private static void ApplyMenuUiState(Menu menu, bool enabled, bool refreshStatus)
    {
        if (!enabled)
        {
            if (originalMenu != menu || originalMenuNodes == null)
                return;
            if (refreshStatus)
                menu.UpdateMenuStatus();
            foreach (var node in originalMenuNodes)
                node.SetActive(node.WasActive);
            return;
        }

        if (originalMenu != menu || originalMenuNodes == null)
        {
            originalMenuNodes = new[]
            {
                CaptureMenuNode(menu.multiplayerButton, true),
                CaptureMenuNode(menu.rootNetConnectUI_Root, true),
                CaptureMenuNode(menu.rootNetConnectUI_OnlineCoopSection, true),
                CaptureMenuNode(menu.rootNetConnectUI_AllowJoin, true),
                CaptureMenuNode(menu.rootNetConnectUI_JoinAllowed, true),
                CaptureMenuNode(menu.rootNetConnectUI_Direct, true),
                CaptureMenuNode(menu.rootNetConnectUI_Divider, true, localCoopOnly: true),
                CaptureMenuNode(menu.rootNetConnectUI_Invite, false),
                CaptureMenuNode(menu.rootNetConnectUI_Proximity, false),
                CaptureMenuNode(menu.rootNetConnectUI_OpenFriends, false)
            };
            originalMenu = menu;
        }
        var localCoop = menu.rootNetConnectUI_LocalCoopSection;
        bool localCoopVisible = localCoop != null && localCoop.activeSelf;
        foreach (var node in originalMenuNodes)
            node.SetActive(node.LocalCoopOnly ? localCoopVisible : node.VisibleWhenEnabled);

        if (refreshStatus)
            menu.UpdateMenuStatus();
    }

    private static MenuNode CaptureMenuNode(Component component, bool visible)
        => CaptureMenuNode(component != null ? component.gameObject : null, visible);

    private static MenuNode CaptureMenuNode(GameObject node, bool visible, bool localCoopOnly = false)
        => new(node, node != null && node.activeSelf, visible, localCoopOnly);

    private readonly record struct MenuNode(GameObject Node, bool WasActive, bool VisibleWhenEnabled, bool LocalCoopOnly)
    {
        internal void SetActive(bool active)
        {
            if (Node != null && Node.activeSelf != active)
                Node.SetActive(active);
        }
    }

    private static void RefreshLanIp()
    {
        long now = Environment.TickCount64;
        if (now < nextIpRefresh)
            return;
        nextIpRefresh = now + 3000;

        try
        {
            var candidates = new List<LanInterfaceCandidate>();
            foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
            {
                bool isUp = network.OperationalStatus == OperationalStatus.Up;
                var type = network.NetworkInterfaceType;
                bool isLan = type is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet;
                foreach (var unicast in network.GetIPProperties().UnicastAddresses)
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                        candidates.Add(new(network.Name, unicast.Address.ToString(), isUp, type == NetworkInterfaceType.Loopback, isLan));
            }
            lanIp = AndroidLanDirectConnectPolicy.SelectBestLanIpv4(candidates);
        }
        catch (Exception)
        {
            // Android may restrict interface enumeration.
            lanIp = null;
        }
        if (lanIp != null)
            return;

        foreach (string destination in RouteProbeAddresses)
        {
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                // UDP Connect selects a local route without sending a datagram.
                socket.Connect(IPAddress.Parse(destination), DefaultPort);
                if (socket.LocalEndPoint is not IPEndPoint local)
                    continue;
                lanIp = AndroidLanDirectConnectPolicy.SelectBestLanIpv4(
                    new[] { new LanInterfaceCandidate(null, local.Address.ToString(), true, false, true) });
                if (lanIp != null)
                    return;
            }
            catch (Exception)
            {
                // Try the next private subnet if this route is unavailable.
            }
        }
    }
}
#endif

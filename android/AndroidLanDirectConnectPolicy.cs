using System;
using System.Collections.Generic;
using System.Globalization;

namespace OhMyMods.AndroidProbe;

public static class AndroidLanDirectConnectPolicy
{
    public const int DefaultPort = 37200;
    public const int PlatformInviteFlag = 1;
    public const int ProximitySearchFlag = 2;
    public const int DirectConnectFlag = 4;

    public readonly record struct LanInterfaceCandidate(
        string Name, string Address, bool IsUp, bool IsLoopback, bool IsWirelessOrLan);

    public static bool TryNormalizeIpv4(string raw, out string normalized)
    {
        normalized = null;
        var segments = raw?.Trim().Split('.');
        if (segments == null || segments.Length != 4)
            return false;

        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (segment.Length < 1 || segment.Length > 3)
                return false;
            foreach (char digit in segment)
                if (digit < '0' || digit > '9')
                    return false;
            if (!byte.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out byte value))
                return false;
            segments[i] = value.ToString(CultureInfo.InvariantCulture);
        }

        string address = string.Join(".", segments);
        if (address is "0.0.0.0" or "255.255.255.255")
            return false;
        normalized = address;
        return true;
    }

    public static int ComputeDirectConnectModes(int existingModes)
        => (existingModes | DirectConnectFlag) & ~ProximitySearchFlag & ~PlatformInviteFlag;

    public static string SelectBestLanIpv4(IEnumerable<LanInterfaceCandidate> candidates)
    {
        string bestAddress = null;
        int bestRank = int.MaxValue;
        foreach (var candidate in candidates)
        {
            if (!candidate.IsUp || candidate.IsLoopback || !TryNormalizeIpv4(candidate.Address, out string address)
                || HasPrefix(address, "127.") || HasPrefix(address, "169.254."))
                continue;

            string name = candidate.Name ?? "";
            bool wireless = HasPrefix(name, "wlan") || HasPrefix(name, "wifi")
                || HasPrefix(name, "ap") || HasPrefix(name, "swlan");
            bool lan = candidate.IsWirelessOrLan || HasPrefix(name, "eth")
                || HasPrefix(name, "en") || HasPrefix(name, "rndis");
            bool cellularOrTunnel = HasPrefix(name, "rmnet") || HasPrefix(name, "ccmni")
                || HasPrefix(name, "pdp") || HasPrefix(name, "tun");
            bool privateAddress = IsPrivateIpv4(address);
            int rank;
            if (privateAddress && wireless)
                rank = 0;
            else if (privateAddress && lan && !cellularOrTunnel)
                rank = 1;
            else if (privateAddress)
                rank = 2;
            else
                rank = cellularOrTunnel ? 4 : 3;

            if (rank < bestRank)
            {
                bestRank = rank;
                bestAddress = address;
            }
        }
        return bestAddress;
    }

    private static bool IsPrivateIpv4(string address)
    {
        if (HasPrefix(address, "10.") || HasPrefix(address, "192.168."))
            return true;
        if (!HasPrefix(address, "172."))
            return false;

        var secondOctet = address.AsSpan(4);
        int second = int.Parse(secondOctet[..secondOctet.IndexOf('.')], NumberStyles.None, CultureInfo.InvariantCulture);
        return second is >= 16 and <= 31;
    }

    private static bool HasPrefix(string value, string prefix)
        => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    public static string FormatStatusSummary(bool enabled, string lanIp, bool isOnline, bool hasWorldAuth,
        bool isClientPresent, string lastNotice)
    {
        string summary;
        if (!enabled)
            summary = "已关闭（默认）";
        else
        {
            string local = string.IsNullOrEmpty(lanIp) ? "本机 IPv4 未检测到" : "本机 " + lanIp;
            string endpoint = string.IsNullOrEmpty(lanIp) ? local + "（UDP " + DefaultPort + "）" : local + ":" + DefaultPort;
            if (!isOnline)
                summary = endpoint + " · 待命（在暂停→多人模式开启）";
            else if (!hasWorldAuth)
                summary = local + " · 客户端已连接";
            else
                summary = endpoint + (isClientPresent ? " · 主机已连接 P2" : " · 主机监听中（等待加入）");
        }
        return string.IsNullOrEmpty(lastNotice) ? summary : summary + " · " + lastNotice;
    }
}

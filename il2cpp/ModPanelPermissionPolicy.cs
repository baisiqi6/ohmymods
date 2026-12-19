namespace KingdomEnhancedMod;

internal static class ModPanelPermissionPolicy
{
    internal const string HostReadOnlyBadge = "主机同步 · 只读";
    internal const string HostReadOnlyBanner = "联机客机 · 全局玩法参数由主机同步（只读）；本机 HUD / 舆图 / 物理多线程 / 缩放仍可调节。";

    internal static bool IsOnlineClientReadOnly(bool hasHostOverride, bool isOnline, bool hasWorldAuth, bool isClient)
        => hasHostOverride || (isOnline && !hasWorldAuth) || isClient;

    internal static bool IsControlBlocked(bool biomeBlocked, bool onlineClientReadOnly, bool localOnly)
        => biomeBlocked || (!localOnly && onlineClientReadOnly);

    internal static string ResolveBlockedBadge(bool biomeBlocked, string biomeBadge, bool onlineClientReadOnly,
        bool localOnly, string defaultBadge = null)
    {
        if (biomeBlocked) return biomeBadge ?? HostReadOnlyBadge;
        return !localOnly && onlineClientReadOnly ? HostReadOnlyBadge : defaultBadge;
    }

    internal static string FormatSubtitle(string baseSubtitle, bool hasHostOverride, bool onlineClientReadOnly)
        => onlineClientReadOnly && !hasHostOverride
            ? (baseSubtitle ?? string.Empty) + "（等待主机同步 · 只读）"
            : baseSubtitle;

    internal static bool ShouldShowBanner(bool onlineClientReadOnly, bool isLocalVisualCategory)
        => onlineClientReadOnly && !isLocalVisualCategory;
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using static KingdomEnhancedMod.ModPanelPermissionPolicy;

try
{
    CheckPolicy();
    CheckPanelWiring(ReadPanelSource());
    Console.WriteLine("PASS coop-panel-parity: permission matrix and ModPanel wiring");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FAIL coop-panel-parity: {ex.Message}");
    return 1;
}

static void CheckPolicy()
{
    const string hostBadge = "主机同步 · 只读";
    const string biomeBadge = "仅希腊可用";
    const string restockBadge = "双倍金库付款";
    const string subtitle = "当前世界配置：希腊";
    const string waiting = "（等待主机同步 · 只读）";

    Equal(hostBadge, HostReadOnlyBadge, "host badge text");
    Equal("联机客机 · 全局玩法参数由主机同步（只读）；本机 HUD / 舆图 / 物理多线程 / 缩放仍可调节。",
        HostReadOnlyBanner, "host banner text");

    (string Name, bool Override, bool Online, bool Authority, bool Client, bool ReadOnly, bool Waiting)[] sessions =
    {
        ("offline host", false, false, true, false, false, false),
        ("offline without world authority", false, false, false, false, false, false),
        ("online host", false, true, true, false, false, false),
        ("joining guest before snapshot", false, true, false, false, true, true),
        ("online guest after HostOverride", true, true, false, true, true, false),
        ("HostOverride alone", true, false, true, false, true, false),
        ("disconnect fade with client flag", false, false, true, true, true, true),
    };
    foreach (var session in sessions)
    {
        bool readOnly = IsOnlineClientReadOnly(session.Override, session.Online, session.Authority, session.Client);
        Equal(session.ReadOnly, readOnly, $"{session.Name} read-only state");
        Equal(session.ReadOnly, IsControlBlocked(false, readOnly, localOnly: false), $"{session.Name} gameplay control");
        Equal(false, IsControlBlocked(false, readOnly, localOnly: true), $"{session.Name} local control");
        Equal(session.Waiting ? subtitle + waiting : subtitle,
            FormatSubtitle(subtitle, session.Override, readOnly), $"{session.Name} subtitle");
        Equal(session.ReadOnly, ShouldShowBanner(readOnly, isLocalVisualCategory: false), $"{session.Name} gameplay banner");
        Equal(false, ShouldShowBanner(readOnly, isLocalVisualCategory: true), $"{session.Name} RoleScales banner");
    }
    Equal(waiting, FormatSubtitle(null, hasHostOverride: false, onlineClientReadOnly: true), "empty waiting subtitle");
    Equal<string>(null, FormatSubtitle(null, hasHostOverride: false, onlineClientReadOnly: false), "empty offline subtitle");

    (bool BiomeBlocked, bool ReadOnly, bool LocalOnly, bool Blocked, string Badge)[] controls =
    {
        (false, false, false, false, restockBadge),
        (false, false, true,  false, restockBadge),
        (false, true,  false, true,  hostBadge),
        (false, true,  true,  false, restockBadge),
        (true,  false, false, true,  biomeBadge),
        (true,  false, true,  true,  biomeBadge),
        (true,  true,  false, true,  biomeBadge),
        (true,  true,  true,  true,  biomeBadge),
    };
    foreach (var control in controls)
    {
        string context = $"biomeBlocked={control.BiomeBlocked}, guest={control.ReadOnly}, localOnly={control.LocalOnly}";
        Equal(control.Blocked, IsControlBlocked(control.BiomeBlocked, control.ReadOnly, control.LocalOnly), context);
        Equal(control.Badge, ResolveBlockedBadge(control.BiomeBlocked, biomeBadge, control.ReadOnly,
            control.LocalOnly, defaultBadge: restockBadge), $"badge with restock default for {context}");
    }
    Equal(hostBadge, ResolveBlockedBadge(true, null, false, true), "missing biome badge fallback");
    Equal<string>(null, ResolveBlockedBadge(false, biomeBadge, true, true), "local guest control without a badge");
}

static void CheckPanelWiring(string source)
{
    const string optOut = @"\blocalOnly\s*:\s*true\b";
    string[] localSettings =
    {
        "Physics2DMultithreadingEnabled", "ShowPopulationHud", "IslandMapEnabled", "ShowCalendarHud",
    };
    Equal(localSettings.Length, Regex.Matches(source, optOut).Count, "number of local-only opt-outs");
    // The physics toggle has separate help strings under #if MONO and #else.
    const string localToggle =
        @"\bToggle\(\s*ref y,\s*width,\s*""[^""]*"",\s*ModConfig\.(?<setting>\w+),\s*" +
        @"(?:(?:#(?:if|else|endif)\b[^\r\n]*|""[^""]*""\s*,)\s*)*" + optOut + @"\s*\);";
    var settingsWithOptOut = new HashSet<string>(StringComparer.Ordinal);
    foreach (Match match in Regex.Matches(source, localToggle))
        settingsWithOptOut.Add(match.Groups["setting"].Value);
    foreach (string setting in localSettings)
        Equal(true, settingsWithOptOut.Contains(setting), $"local-only toggle for ModConfig.{setting}");

    Equal(false, Regex.IsMatch(Category(source, "Combat"), optOut), "CategoryCombat local-only opt-out");

    string archers = Category(source, "Archers");
    Match archerGuard = Regex.Match(archers,
        @"\bif\s*\(\s*!archerReadOnly\s*\)\s*\{(?<body>[^{}]*)\}");
    Equal(true, archers.Contains("bool archerReadOnly = IsOnlineClientReadOnly();"), "CategoryArchers guest check");
    Equal(true, archerGuard.Success, "CategoryArchers write guard");
    foreach (string setting in new[] { "ArcherVolleyCount", "ArcherRateMultiplier" })
    {
        string assignment = $@"\bModConfig\.{setting}\.Value\s*=(?!=)";
        Equal(1, Regex.Matches(archers, assignment).Count, $"CategoryArchers assignment count for {setting}");
        Equal(1, Regex.Matches(archerGuard.Groups["body"].Value, assignment).Count, $"guarded assignment for {setting}");
    }

    foreach (string control in new[]
    {
        "Toggle", "IntegerSlider", "FloatSlider", "SecondsSlider", "CrossbowRatioSlider", "SpeedMultiplierSlider",
        "ArcherControl", "DenseThicketControl", "RestockControl", "SidedRestockControl", "DrawHermesPurseRefill",
    })
    {
        string method = Method(source, control);
        Equal(true, method.Contains("IsOnlineClientReadOnly()"), $"{control} guest check");
        Equal(true, method.Contains("ModPanelPermissionPolicy."), $"{control} policy wiring");
    }
    foreach (string control in new[] { "Toggle", "IntegerSlider", "FloatSlider" })
        Equal(true, Regex.IsMatch(Method(source, control), @"\bbool localOnly\s*=\s*false\b"), $"{control} opt-out default");

    string controls = Method(source, "DrawControls", "void");
    int banner = controls.IndexOf("ModPanelPermissionPolicy.ShouldShowBanner", StringComparison.Ordinal);
    int categorySwitch = controls.IndexOf("switch (_category)", StringComparison.Ordinal);
    Equal(true, banner >= 0 && banner < categorySwitch, "permission banner before category switch");
    Equal(true, controls.Contains("_category == CategoryRoleScales"), "banner RoleScales exemption");
    Equal(true, Method(source, "DrawPanel").Contains("ModPanelPermissionPolicy.FormatSubtitle"), "subtitle policy wiring");
}

static string Category(string source, string name)
{
    Match match = Regex.Match(source, $@"(?ms)^\s*case Category{name}:(.*?)(?=^\s*case Category|\z)");
    Equal(true, match.Success, $"Category{name} source found");
    return match.Groups[1].Value;
}

static string Method(string source, string name, string returnType = @"\w+")
{
    Match match = Regex.Match(source, $@"(?ms)^    private static {returnType} {name}\(.*?^    \}}");
    Equal(true, match.Success, $"{name} source found");
    return match.Value;
}

static string ReadPanelSource()
{
    for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
    {
        string path = Path.Combine(directory.FullName, "il2cpp", "ModPanel.cs");
        if (File.Exists(path))
            return File.ReadAllText(path);
    }
    throw new FileNotFoundException("Could not locate the production il2cpp/ModPanel.cs from the test output directory.");
}

static void Equal<T>(T expected, T actual, string context)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{context}: expected '{expected}', got '{actual}'");
}

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;

#if !KEM_LOCAL_SAVE_PURE_TEST
using System.Threading;
using HarmonyLib;
#if MONO
using System.Reflection;
#else
using Il2CppInterop.Runtime.InteropTypes;
#endif
#endif

namespace KingdomEnhancedMod;

internal static class LocalSaveRedirectPolicy
{
    internal const string MarkerFileName = "ohmymods-local-saves.txt";
    internal const string DefaultFolderName = "UserSaves";

    internal sealed record Resolution(string? TargetFolder, string? Warning = null)
    {
        internal bool Enabled => TargetFolder != null;
        internal bool UsedFallback => Warning != null;
    }

    internal static Resolution Resolve(string? gameRoot, Func<string, IEnumerable<string>>? readMarker = null)
    {
        if (string.IsNullOrWhiteSpace(gameRoot) || !Path.IsPathFullyQualified(gameRoot))
            return new Resolution(null);

        string root;
        try { root = Normalize(gameRoot); }
        catch (Exception e) when (IsPathFailure(e)) { return new Resolution(null); }
        if (root.Length == 0) return new Resolution(null);

        string rootPrefix = root + Path.DirectorySeparatorChar;
        string marker = Path.Combine(rootPrefix, MarkerFileName);
        string defaultTarget = Normalize(Path.Combine(rootPrefix, DefaultFolderName));
        string? setting;
        try { setting = ReadFirstSetting((readMarker ?? File.ReadLines)(marker)); }
        catch (FileNotFoundException) { return new Resolution(null); }
        catch (DirectoryNotFoundException) { return new Resolution(null); }
        catch (Exception e)
        {
            return new Resolution(defaultTarget, $"Could not read {MarkerFileName} ({e.GetType().Name}). Using '{defaultTarget}'.");
        }

        if (setting == null) return new Resolution(defaultTarget);
        if (TryResolveSubdirectory(rootPrefix, setting, out string? target)) return new Resolution(target);
        return new Resolution(defaultTarget,
            $"Invalid path in {MarkerFileName}. Expected a relative subdirectory of the game root. Using '{defaultTarget}'.");
    }

    internal static void EnsureDirectory(Resolution resolution)
    {
        if (resolution.TargetFolder is string target) Directory.CreateDirectory(target);
    }

    private static string? ReadFirstSetting(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            string setting = line.Trim();
            if (setting.Length > 0 && setting[0] != '#') return setting;
        }
        return null;
    }

    private static bool TryResolveSubdirectory(string rootPrefix, string setting, out string? target)
    {
        target = null;
        // Accept either separator, but use one portable path syntax for the marker.
        string relative = setting.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(relative)) return false;
        foreach (char c in relative)
        {
            if (c < ' ' || "<>:\"|?*".Contains(c)) return false;
        }

        foreach (string segment in relative.Split(Path.DirectorySeparatorChar))
        {
            if (segment is "." or "..") continue;
            if (segment.EndsWith(' ') || segment.EndsWith('.') || IsReservedDeviceName(segment)) return false;
        }

        string candidate;
        try { candidate = Normalize(Path.Combine(rootPrefix, relative)); }
        catch (Exception e) when (IsPathFailure(e)) { return false; }

        if (!candidate.StartsWith(rootPrefix, StringComparison.Ordinal) || !IsOrdinarySubdirectory(rootPrefix, candidate))
            return false;
        target = candidate;
        return true;
    }

    private static bool IsReservedDeviceName(string segment)
    {
        int extension = segment.IndexOf('.');
        string name = (extension < 0 ? segment : segment[..extension]).TrimEnd(' ').ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal))
                && "123456789¹²³".Contains(name[3]));
    }

    private static bool IsOrdinarySubdirectory(string rootPrefix, string candidate)
    {
        string current = rootPrefix;
        try
        {
            foreach (string segment in candidate[rootPrefix.Length..].Split(Path.DirectorySeparatorChar))
            {
                current = Path.Combine(current, segment);
                const FileAttributes relevant = FileAttributes.Directory | FileAttributes.ReparsePoint;
                if ((File.GetAttributes(current) & relevant) != FileAttributes.Directory) return false;
            }
            return true;
        }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception e) when (IsPathFailure(e)) { return false; }
    }

    private static string Normalize(string raw) =>
        Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool IsPathFailure(Exception e) =>
        e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException;
}

#if !KEM_LOCAL_SAVE_PURE_TEST
internal static class Patch_LocalSaveRedirect
{
    private static readonly object Gate = new();
    private static LocalSaveRedirectPolicy.Resolution? _resolution;
    private static int _loggedRedirect;

    private static LocalSaveRedirectPolicy.Resolution GetResolution()
    {
        lock (Gate)
        {
            if (_resolution != null) return _resolution;

            var resolution = LocalSaveRedirectPolicy.Resolve(BepInEx.Paths.GameRootPath);
            _resolution = resolution;
            if (!resolution.Enabled) return resolution;

            try { LocalSaveRedirectPolicy.EnsureDirectory(resolution); }
            catch (Exception e)
            {
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(
                    $"[LocalSaveRedirect] Could not create '{resolution.TargetFolder}'. Keeping the redirect. {e}");
            }
            if (resolution.Warning != null)
                KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[LocalSaveRedirect] {resolution.Warning}");
            return resolution;
        }
    }

    [HarmonyPatch(typeof(Filer), nameof(Filer.folder), MethodType.Getter)]
    private static class FilerFolder
    {
        [HarmonyPrefix]
        private static bool Prefix(ref string __result)
        {
            if (GetResolution().TargetFolder is not string target) return true;
            __result = target;
            return false;
        }
    }

    // The native DotNetAgent.Init inlines Filer.folder and takes a generic Routine.Return<bool>
    // value-type parameter that HarmonyX/Il2CppInterop cannot detour safely on Windows x64.
    // Hook the zero-argument Filer._Init state machine MoveNext instead so agent.folder is rewritten
    // before Filer.Init finishes and before GlobalSaveData touches disk.
#if MONO
    [HarmonyPatch]
#else
    [HarmonyPatch(typeof(Filer.__Init_d__38), nameof(Filer.__Init_d__38.MoveNext))]
#endif
    private static class FilerInitMoveNext
    {
#if MONO
        private static MethodBase TargetMethod() => MonoStateMachineHelper.ResolveMoveNextByMethod(typeof(Filer), "_Init");
#endif

        [HarmonyPostfix]
        private static void Postfix()
        {
            if (GetResolution().TargetFolder is not string target) return;
#if MONO
            if (Filer.agent is not Filer.DotNetAgent agent) return;
#else
            if (Filer.agent is not Il2CppObjectBase rawAgent || rawAgent.Pointer == IntPtr.Zero) return;
            var agent = rawAgent.TryCast<Filer.DotNetAgent>();
            if (agent == null) return;
#endif
            if (!string.Equals(agent.folder, target, StringComparison.Ordinal))
            {
                agent.folder = target;
                if (Interlocked.Exchange(ref _loggedRedirect, 1) == 0)
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo($"[LocalSaveRedirect] Redirecting local saves to '{target}'.");
            }
        }
    }
}
#endif

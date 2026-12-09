using System;
using System.IO;
using KingdomEnhancedMod;

int passed = 0;
int failed = 0;
string root = Path.Combine(Path.GetTempPath(), "ohmymods-local-save-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
string marker = Path.Combine(root, LocalSaveRedirectPolicy.MarkerFileName);
string defaultTarget = Target("UserSaves");

try
{
    Run("absent marker stays disabled and does not create UserSaves", () =>
    {
        var result = LocalSaveRedirectPolicy.Resolve(root);
        CheckDisabled(result);
        LocalSaveRedirectPolicy.EnsureDirectory(result);
        Require(!Directory.Exists(defaultTarget), "absent marker created UserSaves");
    });

    Run("unreadable marker probe (UnauthorizedAccessException without File.Exists) stays isolated", () =>
    {
        var result = LocalSaveRedirectPolicy.Resolve(root, path =>
        {
            Require(path == marker, $"unexpected marker path {path}");
            throw new UnauthorizedAccessException("simulated access denied");
        });
        CheckTarget(result, defaultTarget, fallback: true);
        Require(result.Warning?.Contains("UnauthorizedAccessException", StringComparison.Ordinal) == true, "access error reason missing");
    });

    Run("empty marker selects UserSaves", () => CheckTarget(ResolveMarker(""), defaultTarget));
    Run("whitespace and comments select UserSaves",
        () => CheckTarget(ResolveMarker("  \n\t # ignore me\r\n\t\n"), defaultTarget));
    Run("first useful line wins and trailing slash is trimmed", () =>
        CheckTarget(ResolveMarker("\n # comment\n  profiles/greek/  \n../ignore-me"), Target("profiles/greek")));
    Run("backslashes work as separators and are trimmed", () =>
        CheckTarget(ResolveMarker("  profiles\\egypt\\  "), Target("profiles/egypt")));
    Run("game root with trailing separator is normalized", () =>
        CheckTarget(ResolveMarker("profiles/egypt", root + Path.DirectorySeparatorChar), Target("profiles/egypt")));

    foreach (string invalid in new[]
    {
        "../outside", "UserSaves/../../outside", "..\\outside", "/tmp/evil", @"C:\evil",
        "C:evil", @"\\server\share\evil", ".", "profiles/..", "bad\0path", "bad?path",
        "profiles/NUL", "profiles/con.txt", "profiles/COM1.txt",
    })
    {
        string display = invalid.Replace("\0", "\\0");
        Run($"rejected target {display} falls back to UserSaves",
            () => CheckTarget(ResolveMarker(invalid + "\nignored"), defaultTarget, fallback: true));
    }

    if (!OperatingSystem.IsWindows())
    {
        Run("symbolic link to a directory outside the game root falls back to UserSaves", () =>
        {
            Directory.CreateSymbolicLink(Path.Combine(root, "linked"), Path.GetDirectoryName(root)!);
            CheckTarget(ResolveMarker("linked/profile"), defaultTarget, fallback: true);
        });
    }

    Run("marker read failure keeps isolation", () =>
    {
        var result = LocalSaveRedirectPolicy.Resolve(root, path =>
        {
            Require(path == marker, $"unexpected marker path {path}");
            throw new IOException("simulated read failure");
        });
        CheckTarget(result, defaultTarget, fallback: true);
        Require(result.Warning?.Contains("IOException", StringComparison.Ordinal) == true, "read error reason missing");
    });

    foreach (string? invalidRoot in new[] { null, "", "  ", "relative", root + "\0" })
    {
        string display = invalidRoot == null ? "<null>" : invalidRoot.Replace("\0", "\\0");
        Run($"invalid game root '{display}' stays disabled",
            () => CheckDisabled(LocalSaveRedirectPolicy.Resolve(invalidRoot)));
    }

    Run("EnsureDirectory creates UserSaves and is idempotent", () =>
    {
        var result = ResolveMarker("");
        Require(!Directory.Exists(defaultTarget), "resolution created UserSaves");
        LocalSaveRedirectPolicy.EnsureDirectory(result);
        Require(Directory.Exists(defaultTarget), "UserSaves was not created");
        string save = Path.Combine(defaultTarget, "existing-save");
        File.WriteAllText(save, "unchanged");
        LocalSaveRedirectPolicy.EnsureDirectory(result);
        Require(File.ReadAllText(save) == "unchanged", "second directory creation disturbed an existing file");
    });
}
finally
{
    Directory.Delete(root, recursive: true);
}

Console.WriteLine($"{passed} PASS, {failed} FAIL ({passed + failed} tests)");
return failed == 0 ? 0 : 1;

string Target(string relative) =>
    Path.GetFullPath(Path.Combine(root, relative)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

LocalSaveRedirectPolicy.Resolution ResolveMarker(string contents, string? gameRoot = null)
{
    File.WriteAllText(marker, contents);
    return LocalSaveRedirectPolicy.Resolve(gameRoot ?? root);
}

void Run(string name, Action test)
{
    try
    {
        test();
        passed++;
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception e)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {name} - {e.Message}");
    }
}

static void CheckDisabled(LocalSaveRedirectPolicy.Resolution result)
{
    Require(!result.Enabled && result.TargetFolder == null, "disabled result has a target");
    Require(!result.UsedFallback && result.Warning == null, "disabled result has a warning");
}

static void CheckTarget(LocalSaveRedirectPolicy.Resolution result, string target, bool fallback = false)
{
    Require(result.Enabled, "expected isolation to stay enabled");
    Require(result.TargetFolder == target, $"expected '{target}', got '{result.TargetFolder}'");
    Require(result.UsedFallback == fallback, $"expected UsedFallback={fallback}");
    Require(fallback ? !string.IsNullOrWhiteSpace(result.Warning) : result.Warning == null,
        "unexpected warning state");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

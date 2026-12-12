using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace OhMyMods.AndroidProbe;

internal sealed class DiagnosticZipInputs
{
    internal string DeviceInfo { get; init; }
    internal string SaveDiagnostics { get; init; }
    internal string LatestLog { get; init; }
    internal string LogsDirectory { get; init; }
    internal string Preferences { get; init; }
    internal string CrashDirectory { get; init; }
}

internal sealed class MobileDiagnosticsCore
{
    private const int KiB = 1024;
    private const int MiB = 1024 * KiB;
    private const int SaveFileListLimit = 256;
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private readonly Queue<string> breadcrumbs = new(64);
    private readonly Queue<string> saveEvents = new(64);

    internal void RecordBreadcrumb(string category, string detail) => Record(breadcrumbs, category, detail);
    internal void RecordSaveEvent(string source, string detail) => Record(saveEvents, source, detail);

    private static string SingleLine(string value, int limit)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.Substring(0, Math.Min(value.Length, limit)).Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
    }

    private static void Record(Queue<string> buffer, string category, string detail)
    {
        string entry = $"{DateTime.UtcNow:O} [{SingleLine(category, 80)}] {SingleLine(detail, 512)}";
        lock (buffer)
        {
            if (buffer.Count == 64) buffer.Dequeue();
            buffer.Enqueue(entry);
        }
    }

    private static void AppendEvents(StringBuilder text, string heading, Queue<string> buffer)
    {
        string[] snapshot;
        lock (buffer) snapshot = buffer.ToArray();
        text.AppendLine(heading);
        foreach (string entry in snapshot) text.AppendLine(entry);
    }

    internal void AppendRecentEvents(StringBuilder text)
    {
        AppendEvents(text, "[Breadcrumbs]", breadcrumbs);
        AppendEvents(text, "[Save events]", saveEvents);
    }

    internal string BuildSaveDiagnosticsText(string nativeDirectory, string modSaveDirectory,
        long? availableBytes, IEnumerable<string> health)
    {
        var text = new StringBuilder();
        text.AppendLine($"utc={DateTime.UtcNow:O}");
        text.AppendLine("available_bytes=" + (availableBytes?.ToString(CultureInfo.InvariantCulture) ?? "unknown"));
        AppendDirectory(text, "Filer.folder / Release", nativeDirectory);
        AppendDirectory(text, "ModSave", modSaveDirectory);
        text.AppendLine("[Health]");
        foreach (string line in health) text.AppendLine(line);
        AppendEvents(text, "[Save events]", saveEvents);
        return text.ToString();
    }

    private static void AppendDirectory(StringBuilder text, string label, string directory)
    {
        text.AppendLine($"[{label}] {SingleLine(directory, 512)}");
        if (!Directory.Exists(directory))
        {
            text.AppendLine("unavailable");
            return;
        }
        try
        {
            int count = 0;
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles())
            {
                if (count++ == SaveFileListLimit)
                {
                    text.AppendLine($"file_list_truncated limit={SaveFileListLimit}");
                    break;
                }
                try
                {
                    text.AppendLine($"{SingleLine(file.Name, 255)}\tbytes={file.Length}\tmodified_utc={file.LastWriteTimeUtc:O}");
                }
                catch (IOException) { text.AppendLine(SingleLine(file.Name, 255) + "\tmetadata-unavailable"); }
            }
        }
        catch (IOException e) { text.AppendLine(e.GetType().Name); }
        catch (UnauthorizedAccessException e) { text.AppendLine(e.GetType().Name); }
    }

    internal static long? TryDriveAvailableBytes(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; }
        catch (Exception) { return null; }
    }

    internal static void WriteDiagnosticZip(Stream output, DiagnosticZipInputs inputs)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        WriteText(zip, "device_info.txt", inputs.DeviceInfo);
        WriteText(zip, "save_diagnostics.txt", inputs.SaveDiagnostics);
        using var latest = TryOpenRead(inputs.LatestLog);
        if (latest != null) CopyEntry(zip, latest, "Latest.log", 4 * MiB, tail: true);

        int historyCount = 0;
        foreach (var file in RecentFiles(inputs.LogsDirectory, "*.log"))
        {
            if (inputs.LatestLog != null &&
                string.Equals(file.FullName, Path.GetFullPath(inputs.LatestLog), StringComparison.Ordinal)) continue;
            using var history = TryOpenRead(file.FullName);
            if (history == null || (latest != null && SameContents(latest, history))) continue;
            CopyEntry(zip, history, "Logs/" + file.Name, 2 * MiB, tail: true);
            if (++historyCount == 2) break;
        }

        using (var preferences = TryOpenRead(inputs.Preferences))
            if (preferences != null) CopyEntry(zip, preferences, "MelonPreferences.cfg", 512 * KiB, tail: false);

        long remaining = 4 * MiB;
        foreach (var file in RecentFiles(inputs.CrashDirectory, "*.txt"))
        {
            if (!file.Name.StartsWith("freeze_", StringComparison.Ordinal)
                && !file.Name.StartsWith("unhandled_", StringComparison.Ordinal)
                && !file.Name.StartsWith("exit_", StringComparison.Ordinal)) continue;
            using var report = TryOpenRead(file.FullName);
            if (report == null || report.Length > remaining) continue;
            remaining -= CopyEntry(zip, report, "CrashReports/" + file.Name, remaining, tail: false);
            if (remaining == 0) break;
        }
    }

    private static void WriteText(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), Utf8);
        writer.Write(text);
    }

    private static long CopyEntry(ZipArchive zip, FileStream source, string name, long limit, bool tail)
    {
        long length = source.Length;
        long count = Math.Min(length, limit);
        source.Position = tail ? length - count : 0;
        using var entry = zip.CreateEntry(name).Open();
        var buffer = new byte[32 * KiB];
        long remaining = count;
        while (remaining > 0)
        {
            int read = source.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (read == 0) break;
            entry.Write(buffer, 0, read);
            remaining -= read;
        }
        return count - remaining;
    }

    private static bool SameContents(FileStream first, FileStream second)
    {
        long length = first.Length;
        if (length != second.Length) return false;
        first.Position = second.Position = 0;
        var left = new byte[32 * KiB];
        var right = new byte[left.Length];
        for (long remaining = length; remaining > 0;)
        {
            int size = (int)Math.Min(remaining, left.Length);
            int read = ReadUpTo(first, left, size);
            if (read != size || ReadUpTo(second, right, size) != size
                || !left.AsSpan(0, size).SequenceEqual(right.AsSpan(0, size))) return false;
            remaining -= size;
        }
        return first.Length == length && second.Length == length;
    }

    private static int ReadUpTo(Stream source, byte[] output, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int read = source.Read(output, offset, count - offset);
            if (read == 0) break;
            offset += read;
        }
        return offset;
    }

    internal static string ReadLogTail(string path)
    {
        using var file = TryOpenRead(path);
        if (file == null) return "(unavailable)";
        int count = (int)Math.Min(file.Length, 16 * KiB);
        file.Seek(-count, SeekOrigin.End);
        var data = new byte[count];
        return Utf8.GetString(data, 0, ReadUpTo(file, data, count));
    }

    private static FileStream TryOpenRead(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try { return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static FileInfo[] RecentFiles(string directory, string filter)
    {
        if (!Directory.Exists(directory)) return Array.Empty<FileInfo>();
        try
        {
            return new DirectoryInfo(directory).EnumerateFiles(filter)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ThenByDescending(file => file.Name, StringComparer.Ordinal).ToArray();
        }
        catch (IOException) { return Array.Empty<FileInfo>(); }
        catch (UnauthorizedAccessException) { return Array.Empty<FileInfo>(); }
    }

    internal static void TrimReports(string directory, string prefix)
    {
        foreach (var file in RecentFiles(directory, prefix + "_*.txt").Skip(10))
        {
            try { file.Delete(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // Stage in the target directory so publishing the complete file requires one rename.
    internal static bool WriteAtomic(string path, Action<Stream> write, DateTime? modifiedUtc = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            if (modifiedUtc.HasValue) File.SetLastWriteTimeUtc(temp, modifiedUtc.Value);
            try { File.Move(temp, path); }
            catch (IOException) when (File.Exists(path)) { return false; }
            return true;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static bool WriteReport(string path, string text, DateTime? modifiedUtc = null) => WriteAtomic(path, stream =>
    {
        using var writer = new StreamWriter(stream, Utf8, 1024, leaveOpen: true);
        writer.Write(text);
    }, modifiedUtc);
}

internal sealed class MobileWatchdog : IDisposable
{
    private readonly MobileDiagnosticsCore core;
    private readonly string crashDirectory;
    private readonly string latestLog;
    private readonly int thresholdMs;
    private readonly int intervalMs;
    private readonly Stopwatch uptime = Stopwatch.StartNew();
    private readonly long initialProcessAgeMs = GetProcessAgeMs();
    private readonly ManualResetEventSlim stop = new(false);
    private readonly Thread worker;
    private readonly object heartbeat = new();
    private readonly object reportLock = new();
    private long lastBeatTicks;
    private volatile string stateSummary = "(awaiting first update)";
    private bool armed;
    private bool backgrounded;
    private bool freezeReported;
    private int disposed;

    internal MobileWatchdog(MobileDiagnosticsCore core, string crashDirectory, string latestLog,
        int thresholdMs = 5000, int intervalMs = 1000)
    {
        if (thresholdMs <= 0) throw new ArgumentOutOfRangeException(nameof(thresholdMs));
        if (intervalMs <= 0) throw new ArgumentOutOfRangeException(nameof(intervalMs));
        this.core = core;
        this.crashDirectory = crashDirectory;
        this.latestLog = latestLog;
        this.thresholdMs = thresholdMs;
        this.intervalMs = intervalMs;
        lastBeatTicks = Stopwatch.GetTimestamp();
        worker = new Thread(Poll) { IsBackground = true, Name = "OhMyMods-Watchdog" };
        worker.Start();
    }

    internal void Beat(string summary)
    {
        lock (heartbeat)
        {
            stateSummary = summary;
            Interlocked.Exchange(ref lastBeatTicks, Stopwatch.GetTimestamp());
            armed = true;
            freezeReported = false;
        }
    }

    internal void SetBackgrounded(bool backgrounded)
    {
        lock (heartbeat)
        {
            if (this.backgrounded == backgrounded) return;
            if (!backgrounded)
            {
                Interlocked.Exchange(ref lastBeatTicks, Stopwatch.GetTimestamp());
                freezeReported = false;
            }
            this.backgrounded = backgrounded;
        }
    }

    private void Poll()
    {
        while (!stop.Wait(intervalMs))
        {
            double elapsedMs;
            string summary;
            lock (heartbeat)
            {
                if (!armed || backgrounded || freezeReported) continue;
                elapsedMs = (Stopwatch.GetTimestamp() - Interlocked.Read(ref lastBeatTicks)) * 1000.0 / Stopwatch.Frequency;
                if (elapsedMs <= thresholdMs) continue;
                freezeReported = true;
                summary = stateSummary;
            }
            Report("freeze", "freeze_ms=" + ((long)elapsedMs).ToString(CultureInfo.InvariantCulture), summary);
        }
    }

    internal void RecordUnhandledException(string kind, Exception ex)
        => Report("unhandled", "kind=" + kind + Environment.NewLine + ex, stateSummary);

    private void Report(string prefix, string detail, string summary)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            var text = new StringBuilder()
                .AppendLine($"utc={now:O}")
                .AppendLine($"uptime_ms={initialProcessAgeMs + uptime.ElapsedMilliseconds}")
                .AppendLine($"managed_heap_bytes={GC.GetTotalMemory(false)}")
                .AppendLine(detail);
            AppendProcStatus(text);
            text.AppendLine("[Last state]").AppendLine(summary);
            core.AppendRecentEvents(text);
            text.AppendLine("[Latest.log tail]");
            try { text.AppendLine(MobileDiagnosticsCore.ReadLogTail(latestLog)); }
            catch (IOException) { text.AppendLine("(unavailable)"); }

            lock (reportLock)
            {
                string stem = Path.Combine(crashDirectory, prefix + "_" + now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture));
                string report = text.ToString();
                if (!MobileDiagnosticsCore.WriteReport(stem + ".txt", report))
                    MobileDiagnosticsCore.WriteReport(stem + "_" + Guid.NewGuid().ToString("N") + ".txt", report);
                MobileDiagnosticsCore.TrimReports(crashDirectory, prefix);
            }
        }
        catch (Exception e)
        {
            // Report failures cannot escape the watchdog or an unhandled-exception callback.
            core.RecordBreadcrumb("report-write", e.GetType().Name);
        }
    }

    private static void AppendProcStatus(StringBuilder text)
    {
        try
        {
            foreach (string line in File.ReadLines("/proc/self/status"))
                if (line.StartsWith("VmRSS:", StringComparison.Ordinal) || line.StartsWith("VmSize:", StringComparison.Ordinal)
                    || line.StartsWith("Threads:", StringComparison.Ordinal)) text.AppendLine(line);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static long GetProcessAgeMs()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return Math.Max(0, (long)(DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalMilliseconds);
        }
        catch (Exception) { return 0; }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Set();
        worker.Join();
        stop.Dispose();
    }
}

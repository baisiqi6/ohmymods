#if ANDROID
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using KingdomEnhancedMod;
using MelonLoader;
using MelonLoader.Logging;
using MelonLoader.Utils;
using UnityEngine;

namespace OhMyMods.AndroidProbe;

internal static class MobileDiagnostics
{
    internal const string ExportHelp = "包含设备信息、存档状态及近期日志。导出后可从系统下载目录分享。";
    internal static string ButtonLabel => exportTask != null ? "导出中…" : "导出";
    internal static string StatusSummary => exportStatus ?? ("退出记录：" + exitStatus);

    private static MobileDiagnosticsCore core;
    private static MobileWatchdog watchdog;
    private static string crashDirectory;
    private static string exitStatus = "待采集";
    private static bool harvestPending;
    private static bool watchdogReady;
    private static string exportStatus;
    private static string sceneName = "-";
    private static string heartbeatState = "scene=-";
    private static Task<byte[]> exportTask;
    private static string exportFileName;

    internal static void Initialize()
    {
        if (core != null) return;
        try
        {
            crashDirectory = Path.Combine(MelonEnvironment.UserDataDirectory, "CrashReports");
            Volatile.Write(ref core, new MobileDiagnosticsCore());
            Volatile.Write(ref watchdog, new MobileWatchdog(core, crashDirectory, LatestLogPath()));
            SharedBankNative.OnAndroidDiagnosticEvent += RecordSaveEvent;
            HeroNativeRights.OnAndroidDiagnosticEvent += RecordSaveEvent;
            MusketeerNativeSave.OnAndroidDiagnosticEvent += RecordSaveEvent;
            MelonLogger.MsgDrawingCallbackHandler += ObserveInfo;
            MelonLogger.ErrorCallbackHandler += ObserveErrorOrWarning;
            MelonLogger.WarningCallbackHandler += ObserveErrorOrWarning;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            core.RecordBreadcrumb("lifecycle", "initialize");
            harvestPending = true;
            watchdogReady = false;
            exitStatus = "待采集";
            exportStatus = null;
            UpdateHeartbeatState();
        }
        catch (Exception e)
        {
            Shutdown();
            exitStatus = "初始化失败 (" + e.GetType().Name + ")";
        }
    }

    internal static void OnUpdate()
    {
        MobileWatchdog active = Volatile.Read(ref watchdog);
        if (active == null) return;
        if (harvestPending)
        {
            harvestPending = false;
            MobileDiagnosticsJni.HarvestHistoricalExitReasons(crashDirectory, out _, out exitStatus);
            core.RecordBreadcrumb("process-exits", exitStatus);
            UpdateHeartbeatState();
        }
        if (watchdogReady) active.Beat(heartbeatState);
        if (exportTask?.IsCompleted == true) FinishExport();
    }

    internal static void OnSceneLoaded(string name)
    {
        sceneName = name;
        if (!IsStartupScene(name)) watchdogReady = true;
        Volatile.Read(ref core)?.RecordBreadcrumb("scene-loaded", name);
        UpdateHeartbeatState();
    }

    private static bool IsStartupScene(string name)
        => string.IsNullOrEmpty(name) || name == "-"
            || string.Equals(name, "preloader", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "loader", StringComparison.OrdinalIgnoreCase);

    internal static void SetBackgrounded(bool backgrounded)
    {
        Volatile.Read(ref watchdog)?.SetBackgrounded(backgrounded);
        Volatile.Read(ref core)?.RecordBreadcrumb("lifecycle", backgrounded ? "background" : "foreground");
    }

    internal static void Shutdown()
    {
        harvestPending = false;
        watchdogReady = false;
        SharedBankNative.OnAndroidDiagnosticEvent -= RecordSaveEvent;
        HeroNativeRights.OnAndroidDiagnosticEvent -= RecordSaveEvent;
        MusketeerNativeSave.OnAndroidDiagnosticEvent -= RecordSaveEvent;
        MelonLogger.MsgDrawingCallbackHandler -= ObserveInfo;
        MelonLogger.ErrorCallbackHandler -= ObserveErrorOrWarning;
        MelonLogger.WarningCallbackHandler -= ObserveErrorOrWarning;
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
        Interlocked.Exchange(ref watchdog, null)?.Dispose();
        Volatile.Write(ref core, null);
        exportTask = null;
        exportFileName = null;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        MobileWatchdog active = Volatile.Read(ref watchdog);
        if (active != null)
            active.RecordUnhandledException(args.IsTerminating ? "CLR terminating" : "CLR",
                args.ExceptionObject as Exception ?? new Exception("Non-Exception object from CLR"));
    }

    private static void RecordSaveEvent(string source, string detail)
        => Volatile.Read(ref core)?.RecordSaveEvent(source, detail);

    private static void ObserveInfo(ColorARGB sourceColor, ColorARGB textColor, string name, string message)
        => ObserveLoadLog(message);

    private static void ObserveErrorOrWarning(string name, string message)
    {
        ObserveLoadLog(message);
        if (message?.StartsWith("[ShopV2Art] ", StringComparison.Ordinal) == true)
            Volatile.Read(ref core)?.RecordBreadcrumb("shop-art", message);
    }

    private static void ObserveLoadLog(string message)
    {
        // Reuse the existing native TryLoad observer's entry, terminal and abort messages.
        const string prefix = "[MountIslandFresh] ";
        if (message?.StartsWith(prefix, StringComparison.Ordinal) != true) return;
        string detail = message.Substring(prefix.Length);
        if (detail.StartsWith("state 0 envelope", StringComparison.Ordinal)
            || detail.StartsWith("state 1 data entry", StringComparison.Ordinal)
            || detail.StartsWith("terminal ", StringComparison.Ordinal)
            || detail.StartsWith("advance Abort", StringComparison.Ordinal)
            || detail.StartsWith("TryLoad MoveNext threw", StringComparison.Ordinal)
            || detail.StartsWith("native missing-record fresh candidate captured", StringComparison.Ordinal))
            RecordSaveEvent("TryLoad", detail);
    }

    private static string LatestLogPath()
    {
        string path = Path.Combine(MelonEnvironment.MelonLoaderDirectory, "Latest.log");
        if (File.Exists(path)) return path;
        string atGameRoot = Path.Combine(MelonEnvironment.GameRootDirectory, "Latest.log");
        if (File.Exists(atGameRoot)) return atGameRoot;
        string atLogs = Path.Combine(MelonEnvironment.MelonLoaderLogsDirectory, "Latest.log");
        return File.Exists(atLogs) ? atLogs : path;
    }

    internal static void RequestExport()
    {
        MobileDiagnosticsCore active = Volatile.Read(ref core);
        if (active == null || exportTask != null) return;
        try
        {
            string userData = MelonEnvironment.UserDataDirectory;
            string nativeDirectory = ReadDiagnosticValue(() => Filer.folder, fallback: null);
            if (string.IsNullOrWhiteSpace(nativeDirectory))
                nativeDirectory = Path.Combine(Application.persistentDataPath, "Release");
            string modSave = Path.Combine(userData, "KingdomEnhancedMod", "ModSave");
            string diskPath = Directory.Exists(nativeDirectory) ? nativeDirectory : MelonEnvironment.GameRootDirectory;
            long? freeBytes = MobileDiagnosticsJni.TryGetAvailableBytes(diskPath);
            string[] health =
            {
                ReadDiagnosticValue(SharedBankNative.GetAndroidDiagnosticSummary),
                ReadDiagnosticValue(HeroNativeRights.GetAndroidDiagnosticSummary),
                ReadDiagnosticValue(MusketeerNativeSave.GetAndroidDiagnosticSummary),
                ReadDiagnosticValue(HeavyShieldPersistence.GetAndroidDiagnosticSummary),
                ReadDiagnosticValue(CoinCourierPersistence.GetAndroidDiagnosticSummary),
                ReadDiagnosticValue(MountIslandGemRewards.GetAndroidDiagnosticSummary),
                ReadDiagnosticValue(ShopV2Art.GetAndroidDiagnosticSummary)
            };
            string deviceInfo = BuildDeviceInfo();
            string latestLog = LatestLogPath();
            string logs = MelonEnvironment.MelonLoaderLogsDirectory;
            string prefs = Path.Combine(userData, "MelonPreferences.cfg");
            string reports = crashDirectory;
            exportFileName = "OhMyMods-Diag-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".zip";
            active.RecordBreadcrumb("diagnostic-export", "requested");
            exportStatus = "正在打包…";
            UpdateHeartbeatState();
            // Snapshot every game/JNI source above. The thread pool only streams managed files.
            exportTask = Task.Run(() =>
            {
                var inputs = new DiagnosticZipInputs
                {
                    DeviceInfo = deviceInfo,
                    SaveDiagnostics = active.BuildSaveDiagnosticsText(nativeDirectory, modSave, freeBytes, health),
                    LatestLog = latestLog,
                    LogsDirectory = logs,
                    Preferences = prefs,
                    CrashDirectory = reports
                };
                using var zip = new MemoryStream();
                MobileDiagnosticsCore.WriteDiagnosticZip(zip, inputs);
                return zip.ToArray();
            });
        }
        catch (Exception e) { UpdateExportStatus("导出失败：" + e.Message); }
    }

    private static string BuildDeviceInfo() => string.Join("\n", new[]
    {
        $"utc={DateTime.UtcNow:O}",
        $"app={ReadDiagnosticValue(() => Application.identifier)}",
        $"game_version={ReadDiagnosticValue(() => Application.version)}",
        $"unity_version={ReadDiagnosticValue(() => Application.unityVersion)}",
        $"probe_version={typeof(Probe).Assembly.GetName().Version}",
        $"android_sdk={MobileDiagnosticsJni.TryGetAndroidSdkInt()?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}",
        $"supported_abis={MobileDiagnosticsJni.TryGetSupportedAbis()}",
        $"process_architecture={RuntimeInformation.ProcessArchitecture}",
        $"os={ReadDiagnosticValue(() => SystemInfo.operatingSystem)}",
        $"device={ReadDiagnosticValue(() => SystemInfo.deviceModel)}",
        $"gpu={ReadDiagnosticValue(() => SystemInfo.graphicsDeviceName)}",
        $"exit_history={exitStatus}",
        ""
    });

    private static string ReadDiagnosticValue(Func<string> read, string fallback = "unavailable")
    {
        try { return read(); }
        catch (Exception) { return fallback; }
    }

    private static void FinishExport()
    {
        try
        {
            byte[] data = exportTask.GetAwaiter().GetResult();
            if (MobileDiagnosticsJni.TryExportZipToMediaStoreDownloads(exportFileName, data, out string path, out string error))
            {
                UpdateExportStatus("已导出：" + path);
                return;
            }
            core.RecordBreadcrumb("media-store", error);
            path = Path.Combine(MelonEnvironment.UserDataDirectory, exportFileName);
            if (!MobileDiagnosticsCore.WriteAtomic(path, stream => stream.Write(data, 0, data.Length)))
                throw new IOException("诊断包文件已存在");
            UpdateExportStatus("已导出：" + path);
        }
        catch (Exception e) { UpdateExportStatus("导出失败：" + e.Message); }
        finally
        {
            exportTask = null;
            exportFileName = null;
        }
    }

    private static void UpdateExportStatus(string status)
    {
        exportStatus = status;
        Volatile.Read(ref core)?.RecordBreadcrumb("diagnostic-export", status);
        UpdateHeartbeatState();
    }

    private static void UpdateHeartbeatState() => heartbeatState = $"scene={sceneName} exit_history={exitStatus} export={exportStatus ?? "-"}";
}
#endif

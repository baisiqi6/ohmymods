#if ANDROID
using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace OhMyMods.AndroidProbe;

// All entry points are called on Unity's attached thread. JNI handles are local to a frame.
internal static unsafe class MobileDiagnosticsJni
{
    private const string ContextClass = "android/content/Context";
    private const string ContentValuesClass = "android/content/ContentValues";
    private const string DownloadsDirectory = "Download/OhMyMods";
    private const int ExitLimit = 10;
    private const int TraceLimit = 512 * 1024;

    private readonly struct LocalFrame : IDisposable
    {
        internal LocalFrame(int capacity)
        {
            int status = Checked(AndroidJNI.PushLocalFrame(capacity), "PushLocalFrame");
            if (status != 0) throw new IOException("JNI PushLocalFrame returned " + status);
        }

        public void Dispose()
        {
            AndroidJNI.PopLocalFrame(IntPtr.Zero);
            ClearPendingException();
        }
    }

    private static bool ClearPendingException()
    {
        IntPtr exception = AndroidJNI.ExceptionOccurred();
        if (exception == IntPtr.Zero) return false;
        AndroidJNI.ExceptionClear();
        AndroidJNI.DeleteLocalRef(exception);
        return true;
    }

    private static void Check(string operation)
    {
        if (ClearPendingException()) throw new IOException("Java exception in " + operation);
    }

    private static T Checked<T>(T result, string operation)
    {
        Check(operation);
        return result;
    }

    private static IntPtr Required(IntPtr handle, string name)
        => handle != IntPtr.Zero ? handle : throw new IOException(name + " returned null");

    private static IntPtr Class(string name) => Required(Checked(AndroidJNI.FindClass(name), name), name);
    private static IntPtr Method(IntPtr type, string name, string signature)
        => Required(Checked(AndroidJNI.GetMethodID(type, name, signature), name), name);
    private static IntPtr StaticMethod(IntPtr type, string name, string signature)
        => Required(Checked(AndroidJNI.GetStaticMethodID(type, name, signature), name), name);
    private static IntPtr StaticField(IntPtr type, string name, string signature)
        => Required(Checked(AndroidJNI.GetStaticFieldID(type, name, signature), name), name);
    private static IntPtr String(string value) => Required(Checked(AndroidJNI.NewStringUTF(value), "NewStringUTF"), "NewStringUTF");

    private static void DeleteLocal(IntPtr handle)
    {
        if (handle != IntPtr.Zero) AndroidJNI.DeleteLocalRef(handle);
    }

    private static IntPtr Activity()
    {
        IntPtr player = Class("com/unity3d/player/UnityPlayer");
        return Required(Checked(AndroidJNI.GetStaticObjectField(player,
            StaticField(player, "currentActivity", "Landroid/app/Activity;")), "currentActivity"), "currentActivity");
    }

    private static int SdkInt()
    {
        IntPtr version = Class("android/os/Build$VERSION");
        return Checked(AndroidJNI.GetStaticIntField(version, StaticField(version, "SDK_INT", "I")), "SDK_INT");
    }

    internal static int? TryGetAndroidSdkInt()
    {
        try
        {
            using var frame = new LocalFrame(8);
            return SdkInt();
        }
        catch (Exception) { return null; }
    }

    internal static string TryGetSupportedAbis()
    {
        try
        {
            using var frame = new LocalFrame(16);
            IntPtr build = Class("android/os/Build");
            IntPtr array = Required(Checked(AndroidJNI.GetStaticObjectField(build,
                StaticField(build, "SUPPORTED_ABIS", "[Ljava/lang/String;")), "SUPPORTED_ABIS"), "SUPPORTED_ABIS");
            int count = Checked(AndroidJNI.GetArrayLength(array), "GetArrayLength");
            var values = new string[count];
            for (int i = 0; i < count; i++)
            {
                IntPtr value = Checked(AndroidJNI.GetObjectArrayElement(array, i), "GetObjectArrayElement");
                if (value == IntPtr.Zero) continue;
                try { values[i] = Checked(AndroidJNI.GetStringUTFChars(value), "GetStringUTFChars"); }
                finally { DeleteLocal(value); }
            }
            return string.Join(", ", values);
        }
        catch (Exception) { return "unknown"; }
    }

    internal static long? TryGetAvailableBytes(string path)
    {
        try
        {
            using var frame = new LocalFrame(8);
            IntPtr statFsType = Class("android/os/StatFs");
            jvalue pathArg = new() { l = String(path) };
            IntPtr statFs = Required(Checked(AndroidJNI.NewObjectA(statFsType,
                Method(statFsType, "<init>", "(Ljava/lang/String;)V"), &pathArg), "StatFs"), "StatFs");
            return Checked(AndroidJNI.CallLongMethodUnsafe(statFs,
                Method(statFsType, "getAvailableBytes", "()J"), null), "getAvailableBytes");
        }
        catch (Exception) { return MobileDiagnosticsCore.TryDriveAvailableBytes(path); }
    }

    internal static void HarvestHistoricalExitReasons(string crashReportsDir, out int savedNewCount, out string summary)
    {
        savedNewCount = 0;
        try
        {
            using var frame = new LocalFrame(24);
            if (SdkInt() < 30)
            {
                summary = "SDK<30 skipped";
                return;
            }

            IntPtr activity = Activity();
            IntPtr context = Class(ContextClass);
            string packageName = Checked(AndroidJNI.CallStringMethodUnsafe(activity,
                Method(context, "getPackageName", "()Ljava/lang/String;"), null), "getPackageName");
            jvalue serviceArg = new() { l = String("activity") };
            IntPtr manager = Required(Checked(AndroidJNI.CallObjectMethodUnsafe(activity,
                Method(context, "getSystemService", "(Ljava/lang/String;)Ljava/lang/Object;"), &serviceArg),
                "getSystemService"), "activity service");
            jvalue* exitArgs = stackalloc jvalue[]
            {
                new() { l = String(packageName) }, new() { i = 0 }, new() { i = ExitLimit }
            };
            IntPtr entries = Required(Checked(AndroidJNI.CallObjectMethodUnsafe(manager,
                Method(Class("android/app/ActivityManager"), "getHistoricalProcessExitReasons",
                    "(Ljava/lang/String;II)Ljava/util/List;"), exitArgs),
                "getHistoricalProcessExitReasons"), "historical exit list");

            IntPtr list = Class("java/util/List");
            int count = Math.Min(ExitLimit, Checked(AndroidJNI.CallIntMethodUnsafe(entries,
                Method(list, "size", "()I"), null), "List.size"));
            IntPtr getEntry = Method(list, "get", "(I)Ljava/lang/Object;");
            IntPtr exitType = Class("android/app/ApplicationExitInfo");
            int failed = 0;
            string lastError = null;
            for (int i = 0; i < count; i++)
            {
                try
                {
                    using var entryFrame = new LocalFrame(16);
                    jvalue index = new() { i = i };
                    IntPtr entry = Required(Checked(AndroidJNI.CallObjectMethodUnsafe(entries, getEntry, &index),
                        "List.get"), "exit entry");
                    if (SaveExitReason(crashReportsDir, exitType, entry)) savedNewCount++;
                }
                catch (Exception e)
                {
                    failed++;
                    lastError = e.Message;
                }
            }
            MobileDiagnosticsCore.TrimReports(crashReportsDir, "exit");
            summary = $"history={count} new={savedNewCount} failed={failed}" + (lastError == null ? "" : " lastError=" + lastError);
        }
        catch (Exception e) { summary = "history unavailable: " + e.Message; }
    }

    private static bool SaveExitReason(string directory, IntPtr type, IntPtr entry)
    {
        int IntField(string method) => Checked(AndroidJNI.CallIntMethodUnsafe(entry, Method(type, method, "()I"), null), method);
        long LongField(string method) => Checked(AndroidJNI.CallLongMethodUnsafe(entry, Method(type, method, "()J"), null), method);
        string TextField(string method) => Checked(AndroidJNI.CallStringMethodUnsafe(entry,
            Method(type, method, "()Ljava/lang/String;"), null), method);

        long timestamp = LongField("getTimestamp");
        int pid = IntField("getPid");
        int reason = IntField("getReason");
        DateTimeOffset exitedAt = DateTimeOffset.FromUnixTimeMilliseconds(timestamp);
        string path = Path.Combine(directory, FormattableString.Invariant($"exit_{timestamp}_pid{pid}_r{reason}.txt"));
        if (File.Exists(path)) return false;
        string reasonName = reason switch
        {
            1 => "EXIT_SELF",
            2 => "SIGNALED",
            3 => "LOW_MEMORY",
            4 => "CRASH",
            5 => "CRASH_NATIVE",
            6 => "ANR",
            7 => "INITIALIZATION_FAILURE",
            8 => "PERMISSION_CHANGE",
            9 => "EXCESSIVE_RESOURCE_USAGE",
            10 => "USER_REQUESTED",
            11 => "USER_STOPPED",
            12 => "DEPENDENCY_DIED",
            13 => "OTHER",
            14 => "FREEZER",
            15 => "PACKAGE_STATE_CHANGE",
            16 => "PACKAGE_UPDATED",
            _ => "UNKNOWN"
        };
        var text = new StringBuilder()
            .AppendLine($"timestamp_ms={timestamp}")
            .AppendLine($"utc={exitedAt:O}")
            .AppendLine($"pid={pid}")
            .AppendLine($"reason={reason} ({reasonName})")
            .AppendLine($"importance={IntField("getImportance")}")
            .AppendLine($"pss_kb={LongField("getPss")}")
            .AppendLine($"rss_kb={LongField("getRss")}")
            .AppendLine($"status={IntField("getStatus")}")
            .AppendLine("description=" + TextField("getDescription"))
            .AppendLine("toString=" + TextField("toString"));

        try
        {
            IntPtr inputType = Class("java/io/InputStream");
            IntPtr close = Method(inputType, "close", "()V");
            IntPtr trace = Checked(AndroidJNI.CallObjectMethodUnsafe(entry,
                Method(type, "getTraceInputStream", "()Ljava/io/InputStream;"), null), "getTraceInputStream");
            if (trace != IntPtr.Zero) ReadTrace(text, trace, inputType, close, reason == 5);
            else if (reason == 6) text.AppendLine("trace=unavailable");
        }
        catch (Exception e) { text.AppendLine("trace_error=" + e.Message); }

        // Android returns newest first. Use exit time for retention and ZIP ordering.
        return MobileDiagnosticsCore.WriteReport(path, text.ToString(), exitedAt.UtcDateTime);
    }

    private static void ReadTrace(StringBuilder text, IntPtr trace, IntPtr inputType, IntPtr close, bool nativeCrash)
    {
        bool primaryFailed = true;
        try
        {
            const int block = 8 * 1024;
            IntPtr buffer = Required(Checked(AndroidJNI.NewSByteArray(block), "NewSByteArray"), "trace buffer");
            IntPtr read = Method(inputType, "read", "([BII)I");
            using var output = new MemoryStream();
            jvalue* args = stackalloc jvalue[] { new() { l = buffer }, new() { i = 0 }, new() { i = block } };
            while (output.Length < TraceLimit)
            {
                args[2].i = Math.Min(block, TraceLimit - (int)output.Length);
                int count = Checked(AndroidJNI.CallIntMethodUnsafe(trace, read, args), "trace.read");
                if (count <= 0) break;
                var signed = Checked(AndroidJNI.FromSByteArray(buffer), "FromSByteArray");
                if (signed == null || count > args[2].i || count > signed.Length) throw new IOException("invalid trace byte count");
                output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(signed.AsSpan().Slice(0, count)));
                GC.KeepAlive(signed);
            }
            if (output.Length == TraceLimit) text.AppendLine("trace_capped_bytes=" + TraceLimit);
            // API 31+ native tombstones can be binary protobufs. Preserve their bytes.
            if (nativeCrash)
                text.AppendLine("[Trace base64]").AppendLine(Convert.ToBase64String(output.GetBuffer(), 0, (int)output.Length));
            else
                text.AppendLine("[Trace]").AppendLine(Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length));
            primaryFailed = false;
        }
        finally { CloseStream(trace, close, "trace.close", primaryFailed); }
    }

    internal static bool TryExportZipToMediaStoreDownloads(string fileName, byte[] zipBytes, out string exportedPath, out string error)
    {
        exportedPath = null;
        error = null;
        try
        {
            using var frame = new LocalFrame(48);
            if (SdkInt() < 29) throw new IOException("SDK<29");
            IntPtr activity = Activity();
            IntPtr resolver = Required(Checked(AndroidJNI.CallObjectMethodUnsafe(activity,
                Method(Class(ContextClass), "getContentResolver", "()Landroid/content/ContentResolver;"), null),
                "getContentResolver"), "content resolver");
            IntPtr resolverType = Class("android/content/ContentResolver");
            IntPtr downloads = Class("android/provider/MediaStore$Downloads");
            jvalue volume = new() { l = String("external_primary") };
            IntPtr collection = Required(Checked(AndroidJNI.CallStaticObjectMethodUnsafe(downloads,
                StaticMethod(downloads, "getContentUri", "(Ljava/lang/String;)Landroid/net/Uri;"), &volume),
                "Downloads.getContentUri"), "Downloads URI");

            IntPtr valuesType = Class(ContentValuesClass);
            IntPtr valuesCtor = Method(valuesType, "<init>", "()V");
            IntPtr values = NewValues(valuesType, valuesCtor);
            IntPtr putString = Method(valuesType, "put", "(Ljava/lang/String;Ljava/lang/String;)V");
            IntPtr putInteger = Method(valuesType, "put", "(Ljava/lang/String;Ljava/lang/Integer;)V");
            IntPtr integerType = Class("java/lang/Integer");
            IntPtr boxInt = StaticMethod(integerType, "valueOf", "(I)Ljava/lang/Integer;");
            IntPtr pendingKey = String("is_pending");

            PutString(values, putString, "_display_name", fileName);
            PutString(values, putString, "mime_type", "application/zip");
            PutString(values, putString, "relative_path", DownloadsDirectory);
            PutInt(values, putInteger, integerType, boxInt, pendingKey, 1);
            IntPtr update = Method(resolverType, "update",
                "(Landroid/net/Uri;Landroid/content/ContentValues;Ljava/lang/String;[Ljava/lang/String;)I");
            IntPtr delete = Method(resolverType, "delete", "(Landroid/net/Uri;Ljava/lang/String;[Ljava/lang/String;)I");
            IntPtr insert = Method(resolverType, "insert",
                "(Landroid/net/Uri;Landroid/content/ContentValues;)Landroid/net/Uri;");
            jvalue* insertArgs = stackalloc jvalue[] { new() { l = collection }, new() { l = values } };
            jvalue* deleteArgs = stackalloc jvalue[] { default, default, default };
            IntPtr uri = IntPtr.Zero;
            bool published = false;
            try
            {
                uri = AndroidJNI.CallObjectMethodUnsafe(resolver, insert, insertArgs);
                Check("Downloads.insert");
                Required(uri, "Downloads.insert");
                WriteZip(resolver, resolverType, uri, zipBytes);
                IntPtr completed = NewValues(valuesType, valuesCtor);
                PutInt(completed, putInteger, integerType, boxInt, pendingKey, 0);
                jvalue* updateArgs = stackalloc jvalue[] { new() { l = uri }, new() { l = completed }, default, default };
                if (Checked(AndroidJNI.CallIntMethodUnsafe(resolver, update, updateArgs), "Downloads.update") != 1)
                    throw new IOException("Downloads.update did not publish the ZIP");
                published = true;
            }
            finally
            {
                if (uri != IntPtr.Zero && !published)
                {
                    try
                    {
                        deleteArgs[0].l = uri;
                        if (Checked(AndroidJNI.CallIntMethodUnsafe(resolver, delete, deleteArgs), "Downloads.delete") != 1)
                            error = "pending URI cleanup did not delete a row";
                    }
                    catch (Exception e) { error = "pending URI cleanup: " + e.Message; }
                }
            }
            exportedPath = DownloadsDirectory + "/" + fileName;
            return true;
        }
        catch (Exception e)
        {
            error = error == null ? e.Message : e.Message + " / " + error;
            return false;
        }
    }

    private static IntPtr NewValues(IntPtr type, IntPtr ctor)
        => Required(Checked(AndroidJNI.NewObjectA(type, ctor, null), "ContentValues"), "ContentValues");

    private static void PutString(IntPtr values, IntPtr put, string key, string value)
    {
        jvalue* args = stackalloc jvalue[] { new() { l = String(key) }, new() { l = String(value) } };
        CallVoid(values, put, args, "ContentValues.put " + key);
    }

    private static void PutInt(IntPtr values, IntPtr put, IntPtr type, IntPtr box, IntPtr key, int value)
    {
        jvalue number = new() { i = value };
        IntPtr boxed = Required(Checked(AndroidJNI.CallStaticObjectMethodUnsafe(type, box, &number), "Integer.valueOf"), "Integer");
        jvalue* args = stackalloc jvalue[] { new() { l = key }, new() { l = boxed } };
        CallVoid(values, put, args, "ContentValues.put integer");
    }

    private static void WriteZip(IntPtr resolver, IntPtr resolverType, IntPtr uri, byte[] bytes)
    {
        IntPtr outputType = Class("java/io/OutputStream");
        IntPtr write = Method(outputType, "write", "([BII)V");
        IntPtr flush = Method(outputType, "flush", "()V");
        IntPtr close = Method(outputType, "close", "()V");
        jvalue uriArg = new() { l = uri };
        IntPtr stream = Required(Checked(AndroidJNI.CallObjectMethodUnsafe(resolver,
            Method(resolverType, "openOutputStream", "(Landroid/net/Uri;)Ljava/io/OutputStream;"), &uriArg),
            "openOutputStream"), "Downloads output stream");
        bool primaryFailed = true;
        try
        {
            const int block = 32 * 1024;
            jvalue* args = stackalloc jvalue[3];
            args[1] = default;
            fixed (byte* data = bytes)
            {
                for (int offset = 0; offset < bytes.Length; offset += block)
                {
                    int count = Math.Min(block, bytes.Length - offset);
                    IntPtr array = Required(Checked(AndroidJNI.ToSByteArray((sbyte*)(data + offset), count),
                        "ToSByteArray"), "ZIP write buffer");
                    try
                    {
                        args[0] = new jvalue { l = array };
                        args[2] = new jvalue { i = count };
                        CallVoid(stream, write, args, "ZIP.write");
                    }
                    finally { DeleteLocal(array); }
                }
            }
            CallVoid(stream, flush, null, "ZIP.flush");
            primaryFailed = false;
        }
        finally { CloseStream(stream, close, "ZIP.close", primaryFailed); }
    }

    private static void CloseStream(IntPtr stream, IntPtr close, string operation, bool primaryFailed)
    {
        try { CallVoid(stream, close, null, operation); }
        catch (Exception) when (primaryFailed)
        {
            // CallVoid clears pending Java exceptions before reporting them.
        }
    }

    internal static bool TrySetSurfaceFrameRate(int fps, out int updatedSurfaces, out string note)
    {
        updatedSurfaces = 0;
        note = "none";
        try
        {
            using var frame = new LocalFrame(128);
            int sdk = SdkInt();
            if (sdk < 30)
            {
                note = "sdk<30";
                return false;
            }
            IntPtr activity = Activity();
            IntPtr window = Checked(AndroidJNI.CallObjectMethodUnsafe(activity,
                Method(Class("android/app/Activity"), "getWindow", "()Landroid/view/Window;"), null), "getWindow");
            if (window == IntPtr.Zero) { note = "no-window"; return false; }
            IntPtr decor = Checked(AndroidJNI.CallObjectMethodUnsafe(window,
                Method(Class("android/view/Window"), "peekDecorView", "()Landroid/view/View;"), null), "peekDecorView");
            if (decor == IntPtr.Zero) { note = "no-decor"; return false; }

            IntPtr viewGroupClass = Class("android/view/ViewGroup");
            IntPtr getChildCount = Method(viewGroupClass, "getChildCount", "()I");
            IntPtr getChildAt = Method(viewGroupClass, "getChildAt", "(I)Landroid/view/View;");
            IntPtr surfaceViewClass = Class("android/view/SurfaceView");
            IntPtr getHolder = Method(surfaceViewClass, "getHolder", "()Landroid/view/SurfaceHolder;");
            IntPtr getSurface = Method(Class("android/view/SurfaceHolder"), "getSurface", "()Landroid/view/Surface;");
            IntPtr surfaceClass = Class("android/view/Surface");
            IntPtr isValid = Method(surfaceClass, "isValid", "()Z");
            IntPtr setFrameRate = sdk >= 31
                ? Method(surfaceClass, "setFrameRate", "(FII)V")
                : Method(surfaceClass, "setFrameRate", "(FI)V");

            var stack = new System.Collections.Generic.Stack<IntPtr>(16);
            stack.Push(decor);
            jvalue* args = stackalloc jvalue[3];
            int visited = 0;
            while (stack.Count > 0 && visited < 64)
            {
                IntPtr view = stack.Pop();
                visited++;
                if (view == IntPtr.Zero) continue;
                if (AndroidJNI.IsInstanceOf(view, surfaceViewClass))
                {
                    IntPtr holder = Checked(AndroidJNI.CallObjectMethodUnsafe(view, getHolder, null), "getHolder");
                    if (holder != IntPtr.Zero)
                    {
                        IntPtr surface = Checked(AndroidJNI.CallObjectMethodUnsafe(holder, getSurface, null), "getSurface");
                        if (surface != IntPtr.Zero && Checked(AndroidJNI.CallBooleanMethodUnsafe(surface, isValid, null), "surface.isValid"))
                        {
                            // FRAME_RATE_COMPATIBILITY_FIXED_SOURCE = 1; CHANGE_FRAME_RATE_ALWAYS = 1 (API 31+).
                            args[0] = new jvalue { f = fps };
                            args[1] = new jvalue { i = 1 };
                            args[2] = new jvalue { i = 1 };
                            CallVoid(surface, setFrameRate, args, sdk >= 31 ? "Surface.setFrameRate31" : "Surface.setFrameRate30");
                            updatedSurfaces++;
                        }
                        DeleteLocal(surface);
                    }
                    DeleteLocal(holder);
                }
                else if (AndroidJNI.IsInstanceOf(view, viewGroupClass))
                {
                    int count = Checked(AndroidJNI.CallIntMethodUnsafe(view, getChildCount, null), "getChildCount");
                    for (int i = 0; i < count && stack.Count < 64; i++)
                    {
                        jvalue idx = new() { i = i };
                        IntPtr child = Checked(AndroidJNI.CallObjectMethodUnsafe(view, getChildAt, &idx), "getChildAt");
                        if (child != IntPtr.Zero) stack.Push(child);
                    }
                }
                if (view != decor) DeleteLocal(view);
            }
            note = updatedSurfaces > 0 ? "ok" : "no-valid-surface";
            return updatedSurfaces > 0;
        }
        catch (Exception e)
        {
            ClearPendingException();
            note = e.GetType().Name + ":" + e.Message;
            return false;
        }
    }

    private static void CallVoid(IntPtr obj, IntPtr method, jvalue* args, string operation)
    {
        AndroidJNI.CallVoidMethodUnsafe(obj, method, args);
        Check(operation);
    }
}
#endif

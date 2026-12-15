using System;
using System.Collections.Generic;
using System.IO;
using KingdomEnhancedMod;

namespace KnightStylePanelTests
{
    internal static class Check
    {
        internal static void True(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        internal static void False(bool condition, string message)
        {
            if (condition) throw new Exception(message);
        }

        internal static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception(message + " [expected=" + expected + " actual=" + actual + "]");
            }
        }

        internal static void NotEqual<T>(T unexpected, T actual, string message)
        {
            if (EqualityComparer<T>.Default.Equals(unexpected, actual))
            {
                throw new Exception(message + " [unexpected=" + unexpected + "]");
            }
        }

        internal static void Same(Guid expected, Guid actual, string message)
        {
            if (expected != actual) throw new Exception(message + " [expected=" + expected + " actual=" + actual + "]");
        }

        internal static void SequenceEqual<T>(IReadOnlyList<T> expected, IReadOnlyList<T> actual, string message)
        {
            if (expected.Count != actual.Count) throw new Exception(message + " [count " + expected.Count + " vs " + actual.Count + "]");
            for (int i = 0; i < expected.Count; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(expected[i], actual[i]))
                    throw new Exception(message + " [index " + i + ": " + expected[i] + " vs " + actual[i] + "]");
            }
        }
    }

    internal static class Case
    {
        internal static int Passed;
        internal static int Failed;
        internal static readonly List<string> Failures = new List<string>();

        internal static void Run(string name, Action body)
        {
            try
            {
                body();
                Passed++;
                Console.WriteLine("  PASS  " + name);
            }
            catch (Exception e)
            {
                Failed++;
                Failures.Add(name + " -> " + e.Message);
                Console.WriteLine("  FAIL  " + name);
                Console.WriteLine("        " + e.Message);
            }
        }
    }

    /// <summary>worker 目录内的临时目录：只删自己这一棵，绝不扫别的目录。</summary>
    internal sealed class TempDir : IDisposable
    {
        internal readonly string Path;

        internal TempDir()
        {
            Path = System.IO.Path.Combine(AppContext.BaseDirectory, "ksp-tmp", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, true);
            }
            catch (IOException)
            {
            }
            try
            {
                Directory.Delete(System.IO.Path.GetDirectoryName(Path));
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>一条用例的 host + sidecar 环境（逐例隔离，串行）。</summary>
    internal sealed class Fixture : IDisposable
    {
        internal readonly TempDir Temp = new TempDir();

        internal Fixture(string filename = "campaign-slot-1.save", int campaign = 0, int challenge = 0, int world = 0x7777)
        {
            NativeSim.ResetAll();
            BepInEx.Paths.ConfigPath = Temp.Path;
            GlobalSaveData.filename = filename;
            GlobalSaveData.loaded = new GlobalSaveData { currentCampaign = campaign, currentChallenge = challenge };
            NativeSim.ResetWorld(world);
            CampaignSaveData.current = new CampaignSaveData();
            // 默认建立已解析的上下文绑定（面板 ReadContext 需要 CurrentIsland+binding 才能通过
            // Mac 静态复核收口的"无 binding 禁用应用"门）；需要无绑定场景的测试自行清空。
            CampaignSaveData.current.CurrentIsland = new IslandSaveData { land = 1 };
            string key = KnightIdentityArchive.ContextKey(filename, campaign, challenge, 1);
            KnightIdentityContexts.RememberBinding(key, "fixture-resolved", false, false, "exact");
        }

        internal string SidecarPath
        {
            get { return System.IO.Path.Combine(Temp.Path, "KingdomEnhancedMod", "ModSave", "knight-identities.v1.json"); }
        }

        internal bool SidecarExists
        {
            get { return File.Exists(SidecarPath); }
        }

        public void Dispose()
        {
            Temp.Dispose();
        }
    }

    internal static class Styles
    {
        internal static readonly IReadOnlyList<int> All = new List<int> { 0, 1, 2, 3, 4, 5 };

        internal static IReadOnlyList<int> Of(params int[] values)
        {
            return values;
        }
    }

    /// <summary>稳定上下文/epoch 测试 helper：按生产配方读 sidecar，测试不复制生产解析逻辑。</summary>
    internal static class Sidecar
    {
        internal static string ContextKey(int land, int campaign = 0, int challenge = 0)
        {
            return KnightIdentityArchive.ContextKey(GlobalSaveData.filename, campaign, challenge, land);
        }

        internal static KnightIdentityArchive Load(string path)
        {
            KnightIdentityArchiveStore.LoadResult loaded = KnightIdentityArchiveStore.Load(path);
            return loaded.Status == KnightIdentityArchiveStatus.Valid ? loaded.Archive : null;
        }

        internal static string ActiveEpoch(string path, int land, int campaign = 0, int challenge = 0)
        {
            KnightIdentityArchive archive = Load(path);
            if (archive == null || !archive.TryGetContext(ContextKey(land, campaign, challenge), out KnightIdentityContext context)) return null;
            return context.Active;
        }

        internal static bool Owns(string path, int land, string scope, int campaign = 0, int challenge = 0)
        {
            KnightIdentityArchive archive = Load(path);
            return archive != null && archive.TryGetContext(ContextKey(land, campaign, challenge), out KnightIdentityContext context) && context.Owns(scope);
        }
    }

    internal static class Log
    {
        internal static bool Saw(string fragment)
        {
            List<string> messages = KingdomEnhancedPlugin.Instance != null ? KingdomEnhancedPlugin.Instance.LogSource.Messages : null;
            if (messages == null) return false;
            for (int i = 0; i < messages.Count; i++)
            {
                if (messages[i].IndexOf(fragment, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        internal static string Dump()
        {
            List<string> messages = KingdomEnhancedPlugin.Instance != null ? KingdomEnhancedPlugin.Instance.LogSource.Messages : null;
            return messages == null ? "<no log>" : string.Join(" | ", messages);
        }
    }

    internal static class Knights
    {
        internal static Knight[] ArrayOf(IList<KnightUnit> units)
        {
            Knight[] knights = new Knight[units.Count];
            for (int i = 0; i < units.Count; i++) knights[i] = units[i].Knight;
            return knights;
        }

        internal static List<KnightUnit> Loaded(int firstInstanceId, int count)
        {
            List<KnightUnit> units = new List<KnightUnit>(count);
            for (int i = 0; i < count; i++)
            {
                KnightUnit unit = NativeSim.NewKnight(firstInstanceId + i);
                KnightIdentityRuntime.OnEnable(unit.Knight);
                units.Add(unit);
            }
            return units;
        }

        internal static List<KnightUnit> Loaded(int firstInstanceId, params Side[] sides)
        {
            var units = Loaded(firstInstanceId, sides.Length);
            for (int i = 0; i < units.Count; i++) units[i].Side = sides[i];
            return units;
        }

        /// <summary>各风格计数（无收据计入 missing）。</summary>
        internal static int[] CountStyles(IList<KnightUnit> units, out int missing)
        {
            int[] counts = new int[KnightIdentityReceipt.StyleCount];
            missing = 0;
            for (int i = 0; i < units.Count; i++)
            {
                if (KnightIdentityRuntime.TryGetReceipt(units[i].Knight, out KnightIdentityReceipt receipt)
                    && receipt.IsValid && (uint)receipt.Style < counts.Length) counts[receipt.Style]++;
                else missing++;
            }
            return counts;
        }

        internal static int[] CountStyles(int[] styles)
        {
            int[] counts = new int[KnightIdentityReceipt.StyleCount];
            for (int i = 0; i < styles.Length; i++)
            {
                if ((uint)styles[i] < counts.Length) counts[styles[i]]++;
            }
            return counts;
        }

        internal static int Spread(int[] counts)
        {
            int min = int.MaxValue, max = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] < min) min = counts[i];
                if (counts[i] > max) max = counts[i];
            }
            return max - min;
        }

        internal static int Distinct(int[] counts)
        {
            int distinct = 0;
            for (int i = 0; i < counts.Length; i++) if (counts[i] > 0) distinct++;
            return distinct;
        }

        /// <summary>确定性测试熵源（避免依赖 Guid）；与生产同型：Func&lt;uint&gt;。</summary>
        internal static Func<uint> Entropy(uint seed)
        {
            uint state = seed;
            return () =>
            {
                state = unchecked(state * 1664525u + 1013904223u);
                return state;
            };
        }
    }
}

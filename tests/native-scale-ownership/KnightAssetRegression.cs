using System.Collections;
using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;

static partial class Tests
{
    private static readonly Type KnightPatch = typeof(PatchRoles_KnightStyle);
    private static RuntimeAnimatorController[] KnightAssets => (RuntimeAnimatorController[])Field(KnightPatch, "KnightControllers");
    private static RuntimeAnimatorController[] SoldierAssets => (RuntimeAnimatorController[])Field(KnightPatch, "SoldierControllers");
    private static IDictionary KnightStates => (IDictionary)Field(KnightPatch, "States");

    private static object CallKnightPatch(string name, params object[] args)
        => KnightPatch.GetMethod(name, Static).Invoke(null, args);

    private static void ResetKnightAssets()
    {
        Array.Clear(KnightAssets);
        ((IList)Field(KnightPatch, "AvailableStyles")).Clear();
        KnightPatch.GetField("_poolBuilt", Static).SetValue(null, false);
        KnightPatch.GetField("_nextAssetRetryAt", Static).SetValue(null, 0f);
        KnightPatch.GetField("_supervisorWorld", Static).SetValue(null, IntPtr.Zero);
        KnightPatch.GetField("_followerDiagHasBaseline", Static).SetValue(null, false);
        KnightPatch.GetField("_nextFollowerDiagAt", Static).SetValue(null, 0f);
        ((HashSet<IntPtr>)Field(KnightPatch, "StyledFollowers")).Clear();
        Resources.Loaded.Clear();
        Resources.Assets.Clear();
        Resources.ExactLoads.Clear();
        Resources.FindCalls = 0;
        UnitScanCache.Archers = Array.Empty<Archer>();
        Managers.Inst = new();
        KnightIdentityRuntime.ReceiptStyle = 0;
        PatchRoles_Crossbowman.BaseSoldierAnimator = new() { name = "native-soldier" };
        KingdomEnhancedPlugin.Instance.LogSource.Info.Clear();
    }

    private static void ResolveCompleteKnightPool()
    {
        Array.Clear(SoldierAssets);
        foreach (string name in (string[])Field(KnightPatch, "KnightControllerNames"))
            Resources.Loaded.Add(new RuntimeAnimatorController { name = name });
        foreach (string name in (string[])Field(KnightPatch, "SoldierControllerNames"))
            Resources.Loaded.Add(new RuntimeAnimatorController { name = name });
        CallKnightPatch("EnsureStyleAssets");
        True(Enumerable.Range(0, 6).All(PatchRoles_KnightStyle.IsStyleAvailable), "all styles initially live");
    }

    private static RuntimeAnimatorController ReplaceController(RuntimeAnimatorController old)
    {
        UnityEngine.Object.Destroy(old);
        True(old == null && !ReferenceEquals(old, null), "unloaded Unity wrapper stays managed");
        var replacement = new RuntimeAnimatorController { name = old.name };
        Resources.Loaded.Add(replacement);
        return replacement;
    }

    private static void RunKnightAssetTests()
    {
        Case("Knight style reloads fake-null assets from a nonempty inactive biome preload", () =>
        {
            ResolveCompleteKnightPool();
            var knightBase = new RuntimeAnimatorController { name = "knight" };
            var soldierBase = new RuntimeAnimatorController { name = "archer_soldier" };
            var deadKnight = new RuntimeAnimatorController { name = "knight_deadlands" };
            var deadSoldier = new RuntimeAnimatorController { name = "archer_soldier_deadlands" };
            var preload = new BiomeSwapData();
            preload.animatorSwapPool.Add(new() { original = knightBase, swap = KnightAssets[1] });
            preload.animatorSwapPool.Add(new() { original = soldierBase, swap = SoldierAssets[1] });
            var full = new BiomeSwapData();
            full.animatorSwapPool.Add(new() { original = knightBase, swap = deadKnight });
            full.animatorSwapPool.Add(new() { original = soldierBase, swap = deadSoldier });
            const string path = "Biomes/Deadlands";
            BiomeHolder.Inst.biomePathStrings = new string[7];
            BiomeHolder.Inst.biomePathStrings[2] = path;
            BiomeHolder.Inst.Preloads[2] = preload;
            Resources.Assets[path] = new BiomeData { swapData = full };
            foreach (int style in new[] { 0, 1 })
            {
                UnityEngine.Object.Destroy(KnightAssets[style]);
                UnityEngine.Object.Destroy(SoldierAssets[style]);
                True(!PatchRoles_KnightStyle.IsStyleAvailable(style), "dead pair is immediately unavailable");
            }
            Time.time = 1f;
            CallKnightPatch("EnsureStyleAssets");

            True(Resources.ExactLoads.SequenceEqual(new[] { path }), "reload falls back to full BiomeData once");
            True(ReferenceEquals(knightBase, KnightAssets[0]) && ReferenceEquals(soldierBase, SoldierAssets[0]),
                "live swap originals repopulate Slot 0");
            True(ReferenceEquals(deadKnight, KnightAssets[1]) && ReferenceEquals(deadSoldier, SoldierAssets[1]),
                "live full-biome swaps replace unloaded assets without waiting for cooldown");
            True(PatchRoles_KnightStyle.IsStyleAvailable(1), "recovered pair is available");
            CallKnightPatch("EnsureStyleAssets");
            Equal(2, Resources.FindCalls, "complete live cache skips another scan");
        });

        Case("Knight style reload falls back to Holder and the native soldier controller for Slot 0", () =>
        {
            ResolveCompleteKnightPool();
            var knightPrefab = new GameObject("Knight");
            var character = knightPrefab.AddComponent<Character>();
            var nativeKnight = new RuntimeAnimatorController { name = "knight" };
            knightPrefab.AddComponent<Animator>().runtimeAnimatorController = nativeKnight;
            Managers.Inst.holder = new GameObject().AddComponent<Holder>();
            Managers.Inst.holder.tagCharacterPairs["Knight"] = character;
            var nativeSoldier = new RuntimeAnimatorController { name = "archer_soldier" };
            PatchRoles_Crossbowman.BaseSoldierAnimator = nativeSoldier;
            UnityEngine.Object.Destroy(KnightAssets[0]);
            UnityEngine.Object.Destroy(SoldierAssets[0]);
            CallKnightPatch("EnsureStyleAssets");
            True(ReferenceEquals(nativeKnight, KnightAssets[0]) && ReferenceEquals(nativeSoldier, SoldierAssets[0]),
                "Slot 0 repopulates even while biome data is unavailable");
        });

        Case("Knight style backs off after a failed recovery but resets at world initialization", () =>
        {
            ResolveCompleteKnightPool();
            for (int i = 0; i < KnightAssets.Length; i++) UnityEngine.Object.Destroy(KnightAssets[i]);
            True(!PatchRoles_KnightStyle.HasStylePool(), "all-dead cached pool is unusable");
            Time.time = 1f;
            CallKnightPatch("EnsureStyleAssets");
            Equal(2, Resources.FindCalls, "first unload attempt bypasses cooldown");
            var baseKnight = new RuntimeAnimatorController { name = "knight" };
            Resources.Loaded.Add(baseKnight);
            Time.time = 2f;
            CallKnightPatch("EnsureStyleAssets");
            Equal(2, Resources.FindCalls, "failed reload does not scan on every call");
            var world = new GameObject().AddComponent<World>();
            var supervisor = PatchRoles_KnightStyle.SupervisorRoutine(world);
            True(supervisor.MoveNext() && supervisor.Current is WaitForSeconds, "supervisor reached the initial wait");
            Equal(3, Resources.FindCalls, "world entry re-resolves before waiting");
            True(ReferenceEquals(baseKnight, KnightAssets[0]), "asset recovered despite old-world retry deadline");
        });

        Case("Knight style defers a missing animator or target and retries the same receipt", () =>
        {
            ResolveCompleteKnightPool();
            var knight = new GameObject().AddComponent<Knight>();
            int id = knight.gameObject.Id;
            PatchRoles_KnightStyle.ApplyPanelRestyle(knight);
            True(!KnightStates.Contains(id), "missing Animator does not create applied state");

            knight._animator = knight.gameObject.AddComponent<Animator>();
            var native = new RuntimeAnimatorController { name = "knight_greece" };
            knight._animator.runtimeAnimatorController = native;
            var lostKnight = KnightAssets[0];
            UnityEngine.Object.Destroy(lostKnight);
            PatchRoles_KnightStyle.ApplyPanelRestyle(knight);
            True(!KnightStates.Contains(id), "missing target does not create applied state");
            True(!KingdomEnhancedPlugin.Instance.LogSource.Info.Any(line => line.Contains("knight styled as")),
                "failed applications emit no success log");
            True(ReferenceEquals(native, knight._animator.runtimeAnimatorController), "native Animator stays intact");

            Time.time = 31f;
            var target = new RuntimeAnimatorController { name = "knight" };
            Resources.Loaded.Add(target);
            PatchRoles_KnightStyle.ApplyPanelRestyle(knight);
            object state = KnightStates[id];
            var needsRederive = state.GetType().GetField("NeedsRederive", Instance);
            var hasStyle = state.GetType().GetField("HasStyle", Instance);
            True((bool)hasStyle.GetValue(state) && ReferenceEquals(target, knight._animator.runtimeAnimatorController),
                "the original receipt applies after recovery");

            UnityEngine.Object.Destroy(target);
            knight._animator.runtimeAnimatorController = native;
            var archer = new GameObject("Archer") { tag = "Archer" }.AddComponent<Archer>();
            archer._knight = knight;
            archer._animator = archer.gameObject.AddComponent<Animator>();
            archer._animator.runtimeAnimatorController = new RuntimeAnimatorController { name = "archer_soldier_greece" };
            CallKnightPatch("ReassertKnight", knight, state);
            True((bool)hasStyle.GetValue(state) && !(bool)needsRederive.GetValue(state),
                "reassert preserves established gameplay state during controller loss");
            True(PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int resolvedDuringLoss) && resolvedDuringLoss == 0,
                "resolved gameplay style stays intact while visual controller recovers");
            True(PatchRoles_KnightStyle.ApplyFollowerSkinTo(archer), "follower eligibility stays consistent during knight controller loss");
            True(ReferenceEquals(native, knight._animator.runtimeAnimatorController), "reassert leaves the native controller");

            PatchRoles_KnightStyle.ApplyPanelRestyle(knight);
            True((bool)hasStyle.GetValue(state) && !(bool)needsRederive.GetValue(state),
                "unavailable asset never invalidates an already-established style");

            Time.time = 62f;
            var recovered = new RuntimeAnimatorController { name = "knight" };
            Resources.Loaded.Add(recovered);
            CallKnightPatch("ReassertKnight", knight, state);
            True((bool)hasStyle.GetValue(state) && !(bool)needsRederive.GetValue(state)
                && ReferenceEquals(recovered, knight._animator.runtimeAnimatorController),
                "reassert restores appearance without requiring reassignment");

            var immediate = ReplaceController(recovered);
            CallKnightPatch("ReassertKnight", knight, state);
            True(ReferenceEquals(immediate, knight._animator.runtimeAnimatorController),
                "reassert installs a replacement immediately when available");
        });

        Case("Follower event and lookup restore a controller unloaded mid-world", () =>
        {
            ResolveCompleteKnightPool();
            var archer = Follower(1);
            archer._animator.runtimeAnimatorController = SoldierAssets[1];
            var next = ReplaceController(SoldierAssets[1]);
            True(PatchRoles_KnightStyle.ApplyFollowerSkinTo(archer), "follower event re-resolves the skin");
            True(ReferenceEquals(next, archer._animator.runtimeAnimatorController), "event installs the recovered skin");

            var recovered = ReplaceController(next);
            UnitScanCache.Archers = new[] { archer };
            CallKnightPatch("StyleFollowersByLookup", (object)new[] { archer._knight });
            True(ReferenceEquals(recovered, archer._animator.runtimeAnimatorController), "patrol uses the recovered skin");
            True(ReferenceEquals(recovered, archer.soldierAnimator), "native ConvertToSoldier receives the live asset");
        });

        Case("Follower lookup skips untouched archers and still restores detached followers", () =>
        {
            ResolveCompleteKnightPool();
            var follower = Follower(0, .8f);
            var owner = follower._knight;
            var ordinary = Follower(0);
            ordinary._knight = null;
            ordinary._animator.runtimeAnimatorController = SoldierAssets[1];
            True(PatchRoles_KnightStyle.ApplyFollowerSkinTo(follower), "event records styling ownership");
            follower._knight = null;
            UnitScanCache.Archers = new[] { follower, ordinary };
            CallKnightPatch("StyleFollowersByLookup", (object)new[] { owner });
            True(ReferenceEquals(SoldierAssets[1], ordinary._animator.runtimeAnimatorController), "untouched archer skips visual repair");
            True(ReferenceEquals(PatchRoles_Crossbowman.BaseSoldierAnimator, follower._animator.runtimeAnimatorController), "detached follower restores its skin");
            Equal(.8f, follower.transform.localScale.y, "detached follower restores its scale");
        });

        Case("Follower diagnostics stop allocating within the log interval", () =>
        {
            ResolveCompleteKnightPool();
            var ordinary = Follower(0);
            ordinary._knight = null;
            UnitScanCache.Archers = new[] { ordinary };
            var lookup = (Action<Knight[]>)KnightPatch.GetMethod("StyleFollowersByLookup", Static).CreateDelegate(typeof(Action<Knight[]>));
            var knights = Array.Empty<Knight>();
            lookup(knights);
            lookup(knights);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1_000; i++) lookup(knights);
            Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before, "no scratch diagnostics on throttled passes");
            Time.time = 61f;
            lookup(knights);
            Equal(1, KingdomEnhancedPlugin.Instance.LogSource.Info.Count(line => line.Contains("follower diag:")),
                "expired throttle still requires changed counters");
        });

        Case("Supervisor uses bounded batches and rechecks followers after yielding", () =>
        {
            ResolveCompleteKnightPool();
            var world = new GameObject().AddComponent<World>();
            var supervisor = PatchRoles_KnightStyle.SupervisorRoutine(world);
            True(supervisor.MoveNext() && supervisor.Current is WaitForSeconds, "initial wait");
            var archers = Enumerable.Range(0, 34).Select(_ => Follower(0)).ToArray();
            UnitScanCache.Archers = archers;
            bool Styled(Archer archer) => ReferenceEquals(archer._animator.runtimeAnimatorController, SoldierAssets[0]);
            True(supervisor.MoveNext() && supervisor.Current == null, "first batch yields a frame");
            Equal(16, archers.Count(Styled), "first batch bound");
            archers[16]._knight = null;
            UnityEngine.Object.Destroy(archers[17]);
            True(supervisor.MoveNext() && supervisor.Current == null, "second batch yields a frame");
            Equal(30, archers.Count(Styled), "departed and destroyed archers were skipped");
            True(supervisor.MoveNext() && supervisor.Current is WaitForSeconds, "last batch reaches the regular interval");
            Equal(32, archers.Count(Styled), "each remaining follower was processed");
        });
    }
}

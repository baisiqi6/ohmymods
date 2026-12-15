using System;
using System.Collections.Generic;
using System.IO;
using KingdomEnhancedMod;
using UnityEngine;

namespace KnightStylePanelTests
{
    internal static class SideScopeTests
    {
        internal static void Run()
        {
            ScopedAssignment(KnightStyleScope.Left, Side.Left, "left");
            ScopedAssignment(KnightStyleScope.Right, Side.Right, "right");
            ScopedRevisionRoundTrip();
            LegacyPendingNeedsIslandBaseline();
            ScopedRebaselineRoundTrip();
            ScopedRebaselineRejectsRecruitBeforeSave();
            RosterChange("loss", units => units[0].DestroyForTests());
            RosterChange("recruitment", units => units.Add(Knights.Loaded(26550, Side.Left)[0]));
            RosterChange("same_count_side_swap", units =>
            {
                units[0].Side = Side.Right;
                units[2].Side = Side.Left;
            });
            RosterChange("unverified_other_side", units =>
            {
                var detached = NativeSim.NewDetachedKnight(26551);
                detached.Side = Side.Right;
                KnightIdentityRuntime.OnEnable(detached.Knight);
                units.Add(detached);
            });
            RosterChangeAfterPoolReuse();
            ScopeSwitchingAndLayout();
        }

        private static void ScopedAssignment(KnightStyleScope scope, Side side, string logScope)
        {
            Case.Run("panel_scope_" + logScope + "_isolates_pool_receipts_and_appearance", () =>
            {
                using var f = new Fixture();
                Side other = side == Side.Left ? Side.Right : Side.Left;
                var units = Knights.Loaded(26000, side, side, other, (Side)0);
                SeedStyle(units[0], 0);
                SeedStyle(units[2], 1);
                SeedStyle(units[3], 2);
                var original = new[] { Receipt(units[0]), Receipt(units[2]), Receipt(units[3]) };
                foreach (int i in new[] { 0, 2, 3 }) PatchRoles_KnightStyle.ApplyPanelRestyle(units[i].Knight);
                PatchRoles_KnightStyle.Restyled.Clear();

                UnitScanCache.TestKnights = Knights.ArrayOf(units);
                KnightStylePanel.Refresh();
                Check.Equal(4, KnightStylePanel.Session.Knights, "all includes the unclassified knight");
                Check.Equal(2, KnightStylePanel.Session.Confirmed(2) + KnightStylePanel.Session.Confirmed(1),
                    "all includes both out-of-scope receipts");
                KnightStylePanel.SetScope(scope);
                Check.Equal(4, KnightStylePanel.AllCount, "island count");
                Check.Equal(side == Side.Left ? 2 : 1, KnightStylePanel.LeftCount, "left count");
                Check.Equal(side == Side.Right ? 2 : 1, KnightStylePanel.RightCount, "right count");
                Check.SequenceEqual(new[] { 1, 0, 0, 0, 0, 0 }, KnightStylePanel.Session.CopyTargets(), "only scoped confirmed styles");
                Check.Equal(1, KnightStylePanel.Session.Pool, "only the unconfirmed target knight enters the pool");
                SetAllTargets(4);

                Array.Reverse(UnitScanCache.TestKnights);
                KnightStylePanel.Apply();
                Check.Equal(4, Receipt(units[0]).Style, "confirmed target restyled");
                Check.Same(original[0].Id, Receipt(units[0]).Id, "confirmed target GUID kept");
                Check.Equal(4, Receipt(units[1]).Style, "unconfirmed target assigned");
                AssertReceipt(original[1], units[2]);
                AssertReceipt(original[2], units[3]);
                Check.SequenceEqual(new[] { units[1].Knight, units[0].Knight }, PatchRoles_KnightStyle.Restyled, "only target knights reached restyle");
                AssertAppearance(units[0], 4);
                AssertAppearance(units[1], 4);
                AssertAppearance(units[2], 1);
                AssertAppearance(units[3], 2);
                Check.Equal(0, KnightStylePanel.Session.Pool, "applied pool emptied");
                Check.SequenceEqual(new[] { side, side, other, (Side)0 },
                    units.ConvertAll(unit => unit.Side), "native side values preserved");
                Check.True(Log.Saw("revision=armed scope=" + logScope), "scope appended after existing log fields");
                Check.True(KnightStylePanel.Status.Contains("另一侧不受影响") && KnightStylePanel.Status.Contains("下一次原生保存"),
                    "side status explains isolation and deferred persistence");
            });
        }

        private static void ScopedRevisionRoundTrip()
        {
            Case.Run("panel_scope_left_then_right_save_one_full_island_revision", () =>
            {
                using var f = new Fixture();
                var units = Knights.Loaded(26100, Side.Left, Side.Right, Side.Left, Side.Right);
                for (int i = 0; i < units.Count; i++) SeedStyle(units[i], i);
                var initial = units.ConvertAll(Receipt);
                var island = new IslandSaveData { land = 4 };
                NativeSim.RunSave(island, 0, 4, 0, units);
                string epoch = Sidecar.ActiveEpoch(f.SidecarPath, 4);
                units = Reload(ref island, units);
                AssertBinding("exact");

                KnightStylePanel.SetScope(KnightStyleScope.Left);
                SetAllTargets(4);
                KnightStylePanel.Apply();
                Check.True(KnightIdentityRuntime.PanelRevisionArmed, "left apply armed a revision");
                AssertReceipt(initial[1], units[1]);
                AssertReceipt(initial[3], units[3]);
                KnightStylePanel.SetScope(KnightStyleScope.Right);
                SetAllTargets(5);
                KnightStylePanel.Apply();
                Check.True(KnightIdentityRuntime.PanelRevisionArmed, "right apply kept the revision pending");
                Check.SequenceEqual(new[] { units[0].Knight, units[2].Knight, units[1].Knight, units[3].Knight },
                    PatchRoles_KnightStyle.Restyled, "each apply restyled only its scope");

                NativeSim.RunSave(island, 0, 4, 0, units);
                Check.False(KnightIdentityRuntime.PanelRevisionArmed, "full save consumed the pending");
                Check.Equal(epoch, Sidecar.ActiveEpoch(f.SidecarPath, 4), "revision keeps the original epoch");
                int[] styles = { 4, 5, 4, 5 };
                AssertFullSnapshot(f, island, initial, styles);
                units = Reload(ref island, units);
                AssertBinding("revision");
                for (int i = 0; i < units.Count; i++) AssertReceipt(new KnightIdentityReceipt(initial[i].Id, styles[i]), units[i]);
            });
        }

        private static void LegacyPendingNeedsIslandBaseline()
        {
            Case.Run("panel_scope_legacy_pending_requires_all_island_application", () =>
            {
                using var f = new Fixture();
                var units = Knights.Loaded(26200, Side.Left, Side.Right);
                const string legacyScope = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
                var entry = new KnightIdentitySnapshotEntry("old-unique-id", new KnightIdentityReceipt(Guid.NewGuid(), 2));
                Check.True(KnightIdentitySnapshot.TryCreate(KnightIdentityFingerprint.KindLegacy,
                    KnightIdentityFingerprint.Sha256("older native island json", legacyScope), DateTimeOffset.UtcNow,
                    new[] { entry }, out var snapshot, out var error), "legacy snapshot: " + error);
                var archive = KnightIdentityArchive.CreateEmpty();
                Check.Equal(KnightIdentityArchive.MutationStatus.Applied, archive.RecordSnapshot(legacyScope, snapshot), "legacy history recorded");
                Check.True(KnightIdentityArchiveStore.Save(f.SidecarPath, archive).Ok, "legacy history written");
                byte[] before = File.ReadAllBytes(f.SidecarPath);
                var island = new IslandSaveData { land = 4, objects = new Il2CppSystem.Collections.Generic.List<IslandSaveData.ObjectData>() };
                foreach (var unit in units) island.objects.Add(unit.ToRecord());
                units = Reload(ref island, units);
                AssertBinding("legacy-pending");

                KnightStylePanel.SetScope(KnightStyleScope.Left);
                Check.True(KnightStylePanel.Refreshed, "side roster can be edited");
                SetAllTargets(2);
                var pending = KnightStylePanel.Session.CopyTargets();
                KnightStylePanel.Apply();
                Check.True(KnightStylePanel.Status.Contains("请先切到「全岛」应用一次以建立基线"), "guidance for missing opposite receipt");
                AssertNoApply();
                Check.SequenceEqual(pending, KnightStylePanel.Session.CopyTargets(), "failed apply preserves pending edits");
                Check.SequenceEqual(before, File.ReadAllBytes(f.SidecarPath), "legacy bytes preserved");
                foreach (var unit in units)
                    Check.False(KnightIdentityRuntime.TryGetReceipt(unit.Knight, out _), "no receipt minted by the rejected side apply");

                KnightStylePanel.SetScope(KnightStyleScope.All);
                KnightStylePanel.Apply();
                Check.True(KnightIdentityRuntime.PanelRebaselineArmed, "all-island apply can establish the baseline");
                Check.Equal(2, PatchRoles_KnightStyle.Restyled.Count, "the explicit all-island apply reaches both knights");
            });
        }

        private static void ScopedRebaselineRoundTrip()
        {
            Case.Run("panel_scope_known_mismatch_with_full_receipts_saves_a_full_rebaseline", () =>
            {
                using var f = new Fixture();
                var units = Knights.Loaded(26300, Side.Left, Side.Right);
                SeedStyle(units[0], 0);
                SeedStyle(units[1], 1);
                var island = new IslandSaveData { land = 4 };
                NativeSim.RunSave(island, 0, 4, 0, units);
                string originalEpoch = Sidecar.ActiveEpoch(f.SidecarPath, 4);
                island.biome++;
                units = Reload(ref island, units);
                AssertBinding("known-mismatch");

                Check.True(KnightIdentityRuntime.TryPanelAssignAll(Knights.ArrayOf(units), new[] { 0, 1 }, out _),
                    "seed complete runtime receipts while preserving the unresolved binding");
                var initial = units.ConvertAll(Receipt);
                KnightStylePanel.SetScope(KnightStyleScope.Right);
                Check.True(KnightStylePanel.ContextUnresolved, "scope sees the unresolved binding");
                SetAllTargets(5);
                KnightStylePanel.Apply();
                Check.True(KnightIdentityRuntime.PanelRebaselineArmed, "side apply armed Design C");
                Check.False(KnightIdentityRuntime.PanelRevisionArmed, "resolved-island path is idle");
                AssertReceipt(initial[0], units[0]);
                Check.SequenceEqual(new[] { units[1].Knight }, PatchRoles_KnightStyle.Restyled, "only right restyled");

                NativeSim.RunSave(island, 0, 4, 0, units);
                Check.False(KnightIdentityRuntime.PanelRebaselineArmed, "save consumed the pending");
                Check.NotEqual(originalEpoch, Sidecar.ActiveEpoch(f.SidecarPath, 4), "rebaseline created a new epoch");
                int[] styles = { 0, 5 };
                AssertFullSnapshot(f, island, initial, styles);
                units = Reload(ref island, units);
                AssertBinding("exact");
                for (int i = 0; i < units.Count; i++) AssertReceipt(new KnightIdentityReceipt(initial[i].Id, styles[i]), units[i]);
            });
        }

        private static void ScopedRebaselineRejectsRecruitBeforeSave()
        {
            Case.Run("panel_scope_rebaseline_rejects_opposite_side_recruit_until_all_island_apply", () =>
            {
                using var f = new Fixture();
                var units = Knights.Loaded(26400, Side.Left, Side.Right);
                SeedStyle(units[0], 0);
                SeedStyle(units[1], 1);
                var island = new IslandSaveData { land = 4 };
                NativeSim.RunSave(island, 0, 4, 0, units);
                byte[] before = File.ReadAllBytes(f.SidecarPath);
                string originalEpoch = Sidecar.ActiveEpoch(f.SidecarPath, 4);
                island.biome++;
                units = Reload(ref island, units);
                AssertBinding("known-mismatch");
                Check.True(KnightIdentityRuntime.TryPanelAssignAll(Knights.ArrayOf(units), new[] { 0, 1 }, out _),
                    "seed complete runtime receipts while preserving the unresolved binding");
                var initial = units.ConvertAll(Receipt);

                KnightStylePanel.SetScope(KnightStyleScope.Right);
                SetAllTargets(5);
                KnightStylePanel.Apply();
                Check.True(KnightIdentityRuntime.PanelRebaselineArmed, "right apply armed Design C");

                var recruit = Knights.Loaded(26402, Side.Left)[0];
                KnightIdentityRuntime.MarkPromoted(recruit.Knight);
                Check.False(KnightIdentityRuntime.TryResolve(recruit.Knight, -1, 0u, Styles.All, out _),
                    "unresolved island blocks automatic assignment to the recruit");
                Check.False(KnightIdentityRuntime.TryGetReceipt(recruit.Knight, out _), "recruit has no receipt");
                units.Add(recruit);
                UnitScanCache.TestKnights = Knights.ArrayOf(units);
                NativeSim.RunSave(island, 0, 4, 0, units);

                Check.SequenceEqual(before, File.ReadAllBytes(f.SidecarPath), "incomplete roster leaves the sidecar untouched");
                Check.True(Log.Saw("user-anchored rebaseline incomplete"), "incomplete design C save was logged");
                Check.True(KnightIdentityContexts.TryGetBinding(Sidecar.ContextKey(4), out _, out bool unresolved, out _) && unresolved,
                    "binding stays unresolved");
                Check.True(KnightIdentityRuntime.PanelRebaselineArmed, "incomplete save leaves Design C pending");

                KnightStylePanel.SetScope(KnightStyleScope.All);
                Check.True(KnightStylePanel.Session.Add(4), "assign the recruit on the whole-island panel");
                KnightStylePanel.Apply();
                initial.Add(Receipt(recruit));
                NativeSim.RunSave(island, 0, 4, 0, units);
                Check.False(KnightIdentityRuntime.PanelRebaselineArmed, "complete save consumed the pending");
                Check.NotEqual(originalEpoch, Sidecar.ActiveEpoch(f.SidecarPath, 4), "complete save created a new epoch");
                int[] styles = { 0, 5, 4 };
                AssertFullSnapshot(f, island, initial, styles);
                units = Reload(ref island, units);
                AssertBinding("exact");
                for (int i = 0; i < units.Count; i++) AssertReceipt(new KnightIdentityReceipt(initial[i].Id, styles[i]), units[i]);
            });
        }

        private static void RosterChange(string change, Action<List<KnightUnit>> mutate)
        {
            Case.Run("panel_scope_rejects_" + change + "_without_side_effects", () =>
            {
                using var f = new Fixture();
                var units = Knights.Loaded(26500, Side.Left, Side.Left, Side.Right, Side.Right);
                for (int i = 0; i < units.Count; i++) SeedStyle(units[i], i);
                var initial = units.ConvertAll(Receipt);
                UnitScanCache.TestKnights = Knights.ArrayOf(units);
                KnightStylePanel.SetScope(KnightStyleScope.Left);
                Check.True(KnightStylePanel.Refreshed, "scope ready before the change");
                SetAllTargets(5);
                var pending = KnightStylePanel.Session.CopyTargets();

                mutate(units);
                UnitScanCache.TestKnights = Knights.ArrayOf(units);
                KnightStylePanel.Apply();
                Check.True(KnightStylePanel.Status.Contains("名单已变化") && KnightStylePanel.Status.Contains("刷新"), "stale roster explains recovery");
                Check.SequenceEqual(pending, KnightStylePanel.Session.CopyTargets(), "no changes to pending targets");
                AssertNoApply();
                Check.False(f.SidecarExists, "no sidecar written");
                for (int i = 0; i < initial.Count; i++)
                    if (!units[i].Destroyed) AssertReceipt(initial[i], units[i]);
                for (int i = initial.Count; i < units.Count; i++)
                    Check.False(KnightIdentityRuntime.TryGetReceipt(units[i].Knight, out _), "new unit received no receipt");
            });
        }

        private static void RosterChangeAfterPoolReuse()
        {
            Case.Run("panel_scope_rejects_same_object_with_new_lifetime_without_side_effects", () =>
            {
                using var f = new Fixture();
                var units = Knights.Loaded(26560, Side.Left, Side.Left, Side.Right, Side.Right);
                for (int i = 0; i < units.Count; i++) SeedStyle(units[i], i);
                var initial = units.ConvertAll(Receipt);
                UnitScanCache.TestKnights = Knights.ArrayOf(units);
                KnightStylePanel.SetScope(KnightStyleScope.Left);
                Check.True(KnightStylePanel.Refreshed, "left roster ready before pool reuse");
                SetAllTargets(5);

                long lifetime = KnightIdentityRuntime.GetLifetime(units[0].Knight);
                KnightIdentityRuntime.OnEnable(units[0].Knight);
                Check.True(KnightIdentityRuntime.GetLifetime(units[0].Knight) > lifetime, "same object began a new lifetime");
                KnightStylePanel.Apply();

                Check.True(KnightStylePanel.Status.Contains("名单已变化") && KnightStylePanel.Status.Contains("刷新"), "stale roster explains recovery");
                AssertNoApply();
                Check.False(KnightIdentityRuntime.TryGetReceipt(units[0].Knight, out _), "reused knight received no receipt");
                for (int i = 1; i < units.Count; i++) AssertReceipt(initial[i], units[i]);
            });
        }

        private static void ScopeSwitchingAndLayout()
        {
            Case.Run("panel_scope_tabs_reset_pending_edits_and_allow_leaving_an_empty_side", () =>
            {
                using var f = new Fixture();
                var units = Knights.Loaded(26600, Side.Left, Side.Left);
                SeedStyle(units[0], 0);
                UnitScanCache.TestKnights = Knights.ArrayOf(units);
                KnightStylePanel.Refresh();
                Check.True(KnightStylePanel.Session.Add(2), "edit the island targets");
                ClickTab("左侧 (2)");
                Check.Equal(KnightStyleScope.Left, KnightStylePanel.Scope, "left tab selected");
                Check.Equal(0, KnightStylePanel.Session.Target(2), "switch discarded island edits");
                Check.True(KnightStylePanel.Session.Add(3), "edit the left targets");
                KnightStylePanel.SetScope(KnightStyleScope.Left);
                Check.Equal(1, KnightStylePanel.Session.Target(3), "setting the same scope is a no-op");

                GUI.Click = (_, text) => text == "全部重洗：关";
                Draw(460f);
                Check.True(KnightStylePanel.AllReroll, "left reroll can be enabled before switching");
                ClickTab("右侧 (0)");
                Check.Equal(KnightStyleScope.Right, KnightStylePanel.Scope, "right tab selected");
                Check.False(KnightStylePanel.AllReroll, "switch discarded the pending reroll");
                Check.False(KnightStylePanel.Refreshed, "empty right side is not ready");
                Check.Equal(0, KnightStylePanel.Session.Knights, "empty targets");
                Check.True(KnightStylePanel.Blocked.Contains("右侧"), "empty side reason");
                GUI.enabled = false;
                try
                {
                    ClickTab("全岛 (2)");
                    Check.False(GUI.enabled, "tab restores its parent's GUI.enabled");
                    Check.Equal(KnightStyleScope.All, KnightStylePanel.Scope, "all tab usable even from a disabled parent and empty side");
                    Check.True(KnightStylePanel.Refreshed, "all side ready again");
                    Check.Equal(0, KnightStylePanel.Session.Target(3), "left edits did not transfer");
                }
                finally { GUI.enabled = true; }

                float wide = Draw(900f);
                var tabs = new List<Rect>();
                GUI.Click = (rect, name) =>
                {
                    if (name == "全岛 (2)" || name == "左侧 (2)" || name == "右侧 (0)") tabs.Add(rect);
                    return false;
                };
                float narrow = Draw(460f);
                GUI.Click = null;
                Check.True(wide >= 436f && narrow > wide, "wrapped subtitle advances the cursor at 460 px");
                Check.Equal(narrow, Draw(460f), "panel height is stable across repeated draws");
                Check.Equal(3, tabs.Count, "three enabled tabs at the narrow width");
                for (int i = 0; i < tabs.Count; i++)
                {
                    Check.Equal(30f, tabs[i].height, "tab height");
                    Check.True(tabs[i].x >= 16f && tabs[i].x + tabs[i].width <= 444.01f, "tab stays inside the panel");
                    if (i > 0) Check.True(tabs[i - 1].x + tabs[i - 1].width < tabs[i].x, "tabs are separated");
                }

                UnitScanCache.TestKnights = Array.Empty<Knight>();
                KnightStylePanel.Refresh();
                Check.True(KnightStylePanel.Blocked.Contains("当前岛"), "empty island reason");
                KnightStylePanel.SetScope(KnightStyleScope.Right);
                KnightStylePanel.ResetForTests();
                Check.Equal(KnightStyleScope.All, KnightStylePanel.Scope, "reset returns to all scope");
                Check.Equal(0, KnightStylePanel.AllCount + KnightStylePanel.LeftCount + KnightStylePanel.RightCount, "reset clears counts");
                AssertNoApply();
            });
        }

        private static void ClickTab(string caption)
        {
            GUI.Click = (_, text) => text == caption;
            try { Draw(460f); }
            finally { GUI.Click = null; }
        }

        private static float Draw(float width)
        {
            var style = new GUIStyle();
            float y = 0f;
            KnightStylePanel.DrawSection(ref y, width, style, style, style, style, style, new GUIStyle());
            return y;
        }

        private static void SetAllTargets(int style)
        {
            var session = KnightStylePanel.Session;
            for (int s = 0; s < KnightStylePanelCore.StyleCount; s++)
                while (session.CanRemove(s)) session.Remove(s);
            while (session.CanAdd(style)) session.Add(style);
        }

        private static void SeedStyle(KnightUnit unit, int style)
        {
            Check.True(KnightIdentityRuntime.TryResolve(unit.Knight, style, 0u, Styles.All, out int resolved), "seed a receipt");
            Check.Equal(style, resolved, "seeded style");
        }

        private static KnightIdentityReceipt Receipt(KnightUnit unit)
        {
            Check.True(KnightIdentityRuntime.TryGetReceipt(unit.Knight, out var receipt), "receipt for " + unit.InstanceId);
            return receipt;
        }

        private static void AssertReceipt(KnightIdentityReceipt expected, KnightUnit unit)
        {
            var actual = Receipt(unit);
            Check.Same(expected.Id, actual.Id, "GUID for " + unit.InstanceId);
            Check.Equal(expected.Style, actual.Style, "style for " + unit.InstanceId);
        }

        private static void AssertAppearance(KnightUnit unit, int style)
        {
            Check.True(PatchRoles_KnightStyle.TryGetResolvedStyleIndex(unit.Knight, out int actual), "appearance tracked");
            Check.Equal(style, actual, "appearance for " + unit.InstanceId);
        }

        private static void AssertNoApply()
        {
            Check.Equal(0, PatchRoles_KnightStyle.Restyled.Count, "zero restyles");
            Check.False(KnightIdentityRuntime.PanelRebaselineArmed, "no rebaseline scheduled");
            Check.False(KnightIdentityRuntime.PanelRevisionArmed, "no revision scheduled");
            Check.False(Log.Saw("apply: knights="), "no successful apply log");
        }

        private static List<KnightUnit> Reload(ref IslandSaveData island, List<KnightUnit> prior)
        {
            KnightIdentityRuntime.ResetForTests();
            KnightStylePanel.ResetForTests();
            island = NativeSim.CloneIsland(island);
            CampaignSaveData.current.CurrentIsland = island;
            var units = prior.ConvertAll(unit => new KnightUnit(unit.InstanceId, unit.Go.name, "Knight", unit.Go.Pointer, true) { Side = unit.Side });
            NativeSim.RunLoad(island, (index, _) => units[index]);
            UnitScanCache.TestKnights = Knights.ArrayOf(units);
            return units;
        }

        private static void AssertBinding(string expected)
        {
            Check.True(KnightIdentityContexts.TryGetBindingKind(Sidecar.ContextKey(4), out string kind), "binding available");
            Check.Equal(expected, kind, "binding kind");
        }

        private static void AssertFullSnapshot(Fixture f, IslandSaveData island, IReadOnlyList<KnightIdentityReceipt> initial, int[] styles)
        {
            string epoch = Sidecar.ActiveEpoch(f.SidecarPath, 4);
            var archive = Sidecar.Load(f.SidecarPath);
            string hash = KnightIdentityFingerprint.Normalized(island.Json(), epoch);
            Check.True(archive.TryGetSnapshot(epoch, hash, 1, out var snapshot), "revision 1 exists");
            Check.Equal(initial.Count, snapshot.Count, "revision contains the whole island");
            for (int i = 0; i < initial.Count; i++)
            {
                Check.True(snapshot.TryGet(island.objects[i].uniqueID, out var receipt), "snapshot includes knight " + i);
                Check.Same(initial[i].Id, receipt.Id, "persisted GUID " + i);
                Check.Equal(styles[i], receipt.Style, "persisted style " + i);
            }
            Check.False(Log.Saw("save-member-no-receipt"), "complete revision does not hit the missing receipt gate");
        }
    }
}

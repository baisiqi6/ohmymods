using System;
using System.Collections.Generic;
using System.Linq;
using Harness;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingdomEnhancedMod;
using UnitType = Formation.UnitTypes;

internal static class AdditiveBannerTests
{
    internal static void Run()
    {
        Case.Run("all seven rear seats compact on both sides in Greece and land-only formations", Geometry);
        Case.Run("bad fleet numbers close the unchecked boat seat and keep all land rows", InvalidFleetNumbers);
        Case.Run("paid banner seat survives combat eligibility changing inside native recruitment", CombatStateDuringJoin);
        Case.Run("an already suspended paid archer can join its own banner, not the vanilla bow line", CombatStateBeforeJoin);
        Case.Run("only the exact same-life hero on the banner side can bypass native exclusion", HeroGuard);
        Case.Run("fallback spacing tries pikemen and then knights", FallbackSpacing);
        Case.Run("no usable land spacing leaves native bow seats and geometry intact", InvalidSpacing);
        Case.Run("hero seat caps at one and refills after the hero feature toggles", HeroSeatLimit);
        Case.Run("hero promoted while seated moves from the native bow seat to the hero row", HeroPromotedWhileSeated);
#if KTC_GAME_250
        Case.Run("native banner disband clears registered buffs on all three rear rows", RearBuffDisband);
        Case.Run("rear units get the current Egypt buffs and early hero dismissal removes them", EarlyBuffDismissal);
        Case.Run("dismissal and deferred rebuild skip inapplicable buff cleanup", InapplicableBuffs);
        Case.Run("a rear recruit without a Buffable gets no raw buffs", MissingBuffable);
        Case.Run("fresh native arrays, buffs and existing occupants survive sync and delayed reloads", Reload);
        Case.Run("native reload failure releases survivors and preserves the original exception", ReloadFailure);
        Case.Run("direct StartRecruiting returns reserved boats and retries seatless archer debt", DirectRebuild);
        Case.Run("direct StartRecruiting removes outgoing buffs before applying the new ones", DirectBuffSwap);
        Case.Run("rebuild releases a half-registered same-life soldier", HalfRegisteredReload);
        Case.Run("native reload preserves a new-life bow member until native teardown", ReusedLifeReload);
        Case.Run("furl cancels delayed recruitment and restores the prior baseline", FurlDuringDelay);
        Case.Run("direct rebuild defers boat release across pause and a native unregister failure", DeferredBoatRelease);
        Case.Run("disabled or online rebuild uses the native layout and buffs", NativeOnly);
        Case.Run("online host recruits Greek boats but keeps land-only banners native", OnlineHostFleet);
#endif
    }

    private static void InvalidFleetNumbers()
    {
        foreach (int badNumber in new[] { 1, 0, 5 })
        {
            Fixture.Reset();
            CrossbowmanLifecycle.IdentityEnabled = true;
            var valid = Fixture.AddBoat(1, Side.Right);
            var invalid = Fixture.AddBoat(badNumber, Side.Right);
            var guns = Enumerable.Range(0, 4).Select(i => Fixture.AddMusketeer(i)).ToArray();
            var bows = Enumerable.Range(0, 4).Select(i => Fixture.AddCrossbowman(i)).ToArray();
            var hero = Fixture.AddHero(1f, Side.Right);
            var otherHero = Fixture.AddHero(2f, Side.Right);
            Fixture.Player.ActivateFormation();
            var banner = Fixture.Formation;
            Check.Equal(Fixture.Baseline24.Length + 7, banner.units.Length, "only the land rows expand");
            Check.Equal(UnitType.Gap, banner.unitTypes[0], "no unchecked native boat placement");
            Check.True(valid.GetFormation() == null && invalid.GetFormation() == null,
                "no directed recruitment from a partial invalid snapshot");
            Check.Equal(3, guns.Count(a => a.GetFormation() == banner), "three musketeers");
            Check.Equal(3, bows.Count(a => a.GetFormation() == banner), "three crossbows");
            Check.True(hero.GetFormation() == banner && otherHero.GetFormation() == null, "one closest hero");
            Check.True(Fixture.AddArcher(0f).TryRecruit(banner), "native archer still recruits");
            Fixture.Furl();
            Check.Equal(UnitType.FleetBoat, banner.unitTypes[0], "furl restores the authored boat seat");
        }
    }

    private static void CombatStateDuringJoin()
    {
        Fixture.Reset();
        SetLayout(new[] { UnitType.Archer });
        var hero = Fixture.AddHero(1f, Side.Right);
        hero.OnConvertedToSoldierCallback = a => a.CombatSuspended = true;
        Fixture.Player.ActivateFormation();
        Check.True(hero.GetFormation() == Fixture.Formation && HeroArcherRuntime.SideKeyOf(hero) == (int)Side.Right,
            "temporary combat suspension is not loss of row identity");
        Fixture.Tick();
        Check.Equal(0, hero.OnLeaveCalls, "maintenance retains the paid member");
        Check.True(ReferenceEquals(Fixture.Formation.units[0], hero), "hero remains in the directed seat");
        hero.CombatSuspended = false;
        Check.True(HeroArcherRuntime.IsHero(hero), "combat resumes without reseating");
    }

    private static void CombatStateBeforeJoin()
    {
        Fixture.Reset();
        SetLayout(new[] { UnitType.Archer });
        var hero = Fixture.AddHero(1f, Side.Right);
        hero.CombatSuspended = true;
        Check.True(PatchMusketeerFormation.ShouldBlockNativeRecruit(hero, Fixture.Formation),
            "the temporary combat state must not send the hero through the native bow path");
        Fixture.Player.ActivateFormation();
        Check.True(ReferenceEquals(Fixture.Formation.units[0], hero), "paid archer joins the reserved hero seat");
        Check.True(Fixture.AddArcher(0f).TryRecruit(Fixture.Formation), "the normal bow seat is still free");
    }

    private static void Geometry()
    {
        var noBow = new[] { UnitType.Pikemen, UnitType.Pikemen, UnitType.Pikemen, UnitType.Pikemen };
        var landBaselines = new[]
        {
            new[] { UnitType.Archer }.Concat(noBow).ToArray(),
            noBow,
#if KTC_GAME_250
            Enumerable.Repeat(UnitType.JavelinThrower, 4).Concat(noBow).ToArray()
#endif
        };

        foreach (Side side in new[] { Side.Left, Side.Right })
        {
            foreach (UnitType[] baseline in landBaselines)
                AssertGeometry(side, baseline, -1);
            for (int boats = 0; boats <= 4; boats++)
                AssertGeometry(side, Fixture.Baseline24, boats);
        }
    }

    private static void AssertGeometry(Side side, UnitType[] baseline, int boats)
    {
        Fixture.Reset((int)side * 10f);
        Formation banner = Fixture.Formation;
        if (boats < 0) SetLayout(baseline);
        banner.startOffset = 2f;
        int rear = boats < 0 ? 0 : Math.Max(boats, 1) + 2;
        for (int i = 1; i <= boats; i++) Fixture.AddBoat(i, side);
        Archer foreign = Fixture.AddHero(0f, side == Side.Left ? Side.Right : Side.Left);
        HeroArcherRuntime.Enabled = true;
        CrossbowmanLifecycle.IdentityEnabled = true;
        Fixture.Player.ActivateFormation();

        Check.Equal(baseline.Length + Math.Max(0, boats - 1) + 7, banner.units.Length, "slot count");
        for (int i = 0; i < 7; i++) Check.Equal(UnitType.Squire, banner.unitTypes[rear + i], "reserved seat");
        Check.False(foreign.TryRecruit(banner), "opposite-side hero cannot use a vanilla seat");
        Check.True(foreign.GetFormation() == null, "opposite-side hero stays unbound");
        var nativePositions = new float[banner.units.Length - rear - 7];
        if (Array.IndexOf(baseline, UnitType.Archer) >= 0)
            Check.True(Fixture.AddArcher(0f).TryRecruit(banner), "ordinary archer can claim the native seat");
        for (int i = 0; i < nativePositions.Length; i++)
            nativePositions[i] = banner.GetXPosForIndex(rear + 7 + i);
        var shooters = new List<Archer>();

        for (int i = 0; i < 7; i++)
        {
            Archer shooter = i < 3 ? Fixture.AddMusketeer(i)
                : i < 6 ? Fixture.AddCrossbowman(i) : Fixture.AddHero(i, side);
            shooters.Add(shooter);
            Fixture.Tick();
            Check.True(shooter.IsSoldier, "native recruit changed to soldier");
            Check.Equal(1, shooter.ConvertToSoldierCalls, "exactly one native join");
            shooter.OnFormationUpdate();
            Check.Equal(1, shooter.FormationUpdates, "native formation update");
            AssertAnchored(banner, rear, nativePositions, i + 1);
        }

        for (int i = 0; i < 7; i++)
            Check.True(ReferenceEquals(shooters[6 - i], banner.units[rear + i]), "hero, crossbows, musketeers in array order");

        for (int i = 0; i < shooters.Count; i++)
        {
            Archer shooter = shooters[i];
            shooter._damageable.isDead = true;
            banner.UnregisterUnit(shooter);
            Check.False(shooter.IsSoldier, "native leave changed to hunter");
            Check.Equal(1, shooter.OnLeaveCalls, "exactly one native leave");
            AssertAnchored(banner, rear, nativePositions, 6 - i);
        }
        Fixture.Furl();
        Check.Equal(2f, banner.startOffset, "authored offset restored");
        Check.Equal(baseline.Length, banner.unitTypes.Length, "authored length restored");
        for (int i = 0; i < baseline.Length; i++) Check.Equal(baseline[i], banner.unitTypes[i], "authored slot restored");
    }

    private static void AssertAnchored(Formation banner, int rear, float[] nativePositions, int count)
    {
        const float step = 0.21875f;
        Check.Equal(2f - count * step, banner.startOffset, "occupied slots only shift the origin");
        for (int i = 0; i < nativePositions.Length; i++)
            Check.Equal(nativePositions[i], banner.GetXPosForIndex(rear + 7 + i), "native coordinate preserved");
        int occupied = 0;
        for (int i = rear + 6; i >= rear; i--)
        {
            if (banner.units[i] == null) continue;
            float distance = (nativePositions[0] - banner.GetXPosForIndex(i)) * (int)banner.side;
            Check.Equal(++occupied * step, distance, "occupied rear seats consume exactly one step");
        }
        Check.Equal(count, occupied, "occupied seat count");
    }

    private static void HeroGuard()
    {
        Fixture.Reset();
        Formation banner = Fixture.Formation;
        banner.side = Side.Right;
        Archer hero = Fixture.AddHero(1f, Side.Right);
        Check.True(PatchMusketeerFormation.ShouldBlockNativeRecruit(hero, banner), "exclusion works before expansion");
        Check.True(PatchHeroBannerFormation.IsEligible(hero, banner.side), "eligible on matching side");
        const int family = PatchMusketeerFormation.DirectedHeroFamily;
        long life = HeroArcherRuntime.FormationLife(hero);
        PatchMusketeerFormation.BeginDirected(hero, banner, family, life);
        try
        {
            Check.False(PatchMusketeerFormation.ShouldBlockNativeRecruit(hero, banner), "directed hero passes");
            HeroArcherRuntime.Enabled = false;
            Check.False(PatchMusketeerFormation.IsDirected(hero, banner), "feature toggle suspends scope");
            HeroArcherRuntime.Enabled = true;
            Check.True(PatchMusketeerFormation.IsDirected(hero, banner), "same life can resume");
            banner.side = Side.Left;
            Check.False(PatchMusketeerFormation.IsDirected(hero, banner), "side change invalidates scope");
            banner.side = Side.Right;
            MusketeerIdentity.Units.Add(hero);
            Check.False(PatchHeroBannerFormation.IsEligible(hero, banner.side), "musketeer excluded from hero row");
            Check.False(PatchMusketeerFormation.IsDirected(hero, banner), "musketeer invalidates hero scope");
            MusketeerIdentity.Units.Remove(hero);
            CrossbowmanLifecycle.IdentityEnabled = true;
            CrossbowmanLifecycle.Crossbowmen.Add(hero);
            Check.False(PatchHeroBannerFormation.IsEligible(hero, banner.side), "crossbowman excluded from hero row");
            Check.False(PatchMusketeerFormation.IsDirected(hero, banner), "crossbowman invalidates hero scope");
            CrossbowmanLifecycle.Crossbowmen.Remove(hero);
            HeroArcherRuntime.Lives[hero] = life + 1;
            Check.False(PatchMusketeerFormation.IsDirected(hero, banner), "pool reuse invalidates old scope");
            Check.True(PatchMusketeerFormation.ShouldBlockNativeRecruit(hero, banner), "new life still cannot use a native slot");
        }
        finally { PatchMusketeerFormation.EndDirected(); }
    }

    private static void FallbackSpacing()
    {
        foreach (bool usePikeman in new[] { true, false })
        {
            Fixture.Reset();
            SetLayout(new[] { UnitType.Knight });
            Formation banner = Fixture.Formation;
            banner.UnitSpacing[(int)UnitType.Archer] = 0f;
            banner.UnitSpacing[(int)UnitType.Pikemen] = usePikeman ? 0.375f : float.NaN;
            banner.UnitSpacing[(int)UnitType.Knight] = 0.5f;
            Fixture.AddHero(1f, Side.Right);
            Fixture.Player.ActivateFormation();
            float expected = usePikeman ? 0.375f : 0.5f;
            Check.Equal(expected, banner.UnitSpacing[(int)UnitType.Squire], "first valid fallback wins");
            Check.Equal(-expected, banner.startOffset, "one occupied seat uses the selected fallback");
        }
    }

    private static void InvalidSpacing()
    {
        Fixture.Reset();
        SetLayout(new[] { UnitType.Archer, UnitType.Pikemen });
        Formation banner = Fixture.Formation;
        banner.UnitSpacing[(int)UnitType.Archer] = float.NaN;
        banner.UnitSpacing[(int)UnitType.Pikemen] = float.PositiveInfinity;
        banner.UnitSpacing[(int)UnitType.Knight] = -1f;
        banner.startOffset = 2f;
        Archer hero = Fixture.AddHero(1f, Side.Right);
        Fixture.Player.ActivateFormation();
        Check.Equal(2, banner.units.Length, "native shape preserved");
        Check.Equal(2f, banner.startOffset, "offset stays finite and unchanged");
        Check.False(hero.TryRecruit(banner), "hero excluded even without a reserved row");
        Check.True(Fixture.AddArcher(0f).TryRecruit(banner), "native archer still allowed");
    }

    private static void HeroSeatLimit()
    {
        Fixture.Reset();
        SetLayout(new[] { UnitType.Archer });
        Formation banner = Fixture.Formation;
        Archer farther = Fixture.AddHero(5f, Side.Right);
        Archer closer = Fixture.AddHero(1f, Side.Right);
        Fixture.Player.ActivateFormation();

        Check.True(ReferenceEquals(closer, banner.units[0]), "closest matching hero joins");
        Check.False(farther.TryRecruit(banner), "extra hero cannot take the native slot");
        HeroArcherRuntime.Enabled = false;
        Fixture.Tick();
        Check.True(closer.GetFormation() == null, "switch off returns the hero through native leave");
        Check.Equal(0f, banner.startOffset, "empty hero seat compacts");
        HeroArcherRuntime.Enabled = true;
        Fixture.Tick();
        Check.True(ReferenceEquals(closer, banner.units[0]), "existing reservation fills after switch on");
        Check.Equal(-0.21875f, banner.startOffset, "one occupied hero adds one step");
    }

    private static void SetLayout(UnitType[] types)
    {
        Formation banner = Fixture.Formation;
        banner.unitTypes = new Il2CppStructArray<UnitType>(types.Length);
        banner.units = new Il2CppReferenceArray<Formation.IFormationUnit>(types.Length);
        for (int i = 0; i < types.Length; i++) banner.unitTypes[i] = types[i];
#if KTC_GAME_250
        banner.originalUnitTypes = banner.unitTypes;
#endif
    }

    private static void HeroPromotedWhileSeated()
    {
        Fixture.Reset();
        var native = new[] { UnitType.Archer };
        SetLayout(native);
        Formation banner = Fixture.Formation;
        HeroArcherRuntime.Enabled = true;
        Archer archer = Fixture.AddArcher(1f);
#if KTC_GAME_250
        banner.NativeFormation = () => (native, Buffs(BuffType.Weapon));
        banner.PopulateNativeUnits = () => Check.True(archer.TryRecruit(banner), "ordinary archer recruits natively");
#endif
        Fixture.Player.ActivateFormation();
#if !KTC_GAME_250
        Check.True(archer.TryRecruit(banner), "ordinary archer recruits natively");
#endif
        int bowSlot = banner.units.Length - 1;
        Check.True(ReferenceEquals(archer, banner.units[bowSlot]), "ordinary archer occupies the native bow slot");
        HeroArcherRuntime.Heroes.Add(archer);
        HeroArcherRuntime.Sides.Add(archer, banner.side);
        HeroArcherRuntime.Lives.Add(archer, 1L);
        archer.CombatSuspended = true;
        Fixture.Tick();
        Check.Equal(1, archer.OnLeaveCalls, "promotion releases the vanilla membership through native leave");
        Check.True(ReferenceEquals(archer, banner.units[0]) && archer.GetFormation() == banner, "hero is bound in the hero seat");
        Check.True(banner.units[bowSlot] == null, "vanilla bow slot is free");
        Archer ordinary = Fixture.AddArcher(2f);
        Check.True(ordinary.TryRecruit(banner) && ReferenceEquals(ordinary, banner.units[bowSlot]), "ordinary archer can reclaim the bow seat");
#if KTC_GAME_250
        AssertBuffs(archer, BuffType.Weapon);
#endif
    }

#if KTC_GAME_250
    private static List<BuffData> Buffs(params BuffType[] types)
        => types.Select(type => new BuffData { BuffType = type }).ToList();

    private static void AssertBuffs(Archer archer, params BuffType[] expected)
        => Check.True(archer.ActiveBuffs.SequenceEqual(expected),
            "active buffs [expected=" + string.Join(", ", expected) + " actual=" + string.Join(", ", archer.ActiveBuffs) + "]");

    private static void RearBuffDisband()
    {
        Fixture.Reset();
        Formation banner = Fixture.Formation;
        banner.NativeFormation = () => (new[] { UnitType.Archer }, Buffs(BuffType.MountSpeed));
        CrossbowmanLifecycle.IdentityEnabled = true;
        Archer[] rear = { Fixture.AddHero(1f, Side.Right), Fixture.AddMusketeer(2f), Fixture.AddCrossbowman(3f) };
        Fixture.Player.ActivateFormation();
        foreach (Archer archer in rear)
        {
            Check.True(archer.GetFormation() == banner, "rear unit recruited");
            AssertBuffs(archer, BuffType.MountSpeed);
        }

        Fixture.Furl();
        foreach (Archer archer in rear)
        {
            AssertBuffs(archer);
            Check.False(archer.Buffable.IsBuffActive(BuffType.MountSpeed), "native teardown cleared registration");
            Check.Equal(0, archer.Buffable.UnregisteredDeactivateErrors, "native teardown found each buff registered");
        }
    }

    private static void InapplicableBuffs()
    {
        foreach (var (deferred, furlAfterDismissal) in new[] { (false, false), (false, true), (true, false) })
        {
            Fixture.Reset();
            Formation banner = Fixture.Formation;
            var native = new[] { UnitType.Archer };
            banner.NativeFormation = () => (native, Buffs(BuffType.MountSpeed, BuffType.ExtraJavelin));
            Archer hero = Fixture.AddHero(1f, Side.Right);
            hero.Buffable.ApplicableBuffs = new HashSet<BuffType> { BuffType.MountSpeed };
            Fixture.Player.ActivateFormation();
            Check.True(hero.GetFormation() == banner, "hero recruited");
            AssertBuffs(hero, BuffType.MountSpeed);
            Check.False(hero.Buffable.IsBuffActive(BuffType.ExtraJavelin), "inapplicable buff never registered");

            if (deferred)
            {
                // Force the old row's buff cleanup through the deferred rebuild receipt.
                hero.ThrowOnLeave = 1;
                banner.NativeFormation = () => (native, Buffs(BuffType.MountSpeed));
                banner.StartRecruiting();
                Check.Equal(2, hero.ConvertToSoldierCalls, "hero rejoined after deferred cleanup");
                AssertBuffs(hero, BuffType.MountSpeed);
            }
            else
            {
                HeroArcherRuntime.Enabled = false;
                Fixture.Tick();
                Check.True(hero.GetFormation() == null, "early dismissal released the hero");
                AssertBuffs(hero);
                if (furlAfterDismissal)
                {
                    Fixture.Furl();
                    Check.Equal(0, hero.Buffable.UnregisteredDeactivateErrors, "furl leaves the dismissed hero alone");
                    continue;
                }
                banner.NativeFormation = () => (native, Buffs(BuffType.MountSpeed));
                HeroArcherRuntime.Enabled = true;
            }

            // Reload the current banner, then disband the next one with the applicable buff.
            banner.ReloadFormation();
            Check.True(hero.GetFormation() == banner, "hero rejoined the reloaded banner");
            AssertBuffs(hero, BuffType.MountSpeed);
            Fixture.Furl();
            AssertBuffs(hero);
            Check.Equal(0, hero.Buffable.UnregisteredDeactivateErrors, "cleanup never deactivated the ignored buff");
        }
    }

    private static void MissingBuffable()
    {
        Fixture.Reset();
        Formation banner = Fixture.Formation;
        banner.NativeFormation = () => (new[] { UnitType.Archer }, Buffs(BuffType.MountSpeed));
        Archer hero = Fixture.AddHero(1f, Side.Right);
        hero._buffable = null;
        Fixture.Player.ActivateFormation();
        Check.True(hero.GetFormation() == banner, "hero recruited without a Buffable");
        AssertBuffs(hero);
        Fixture.Furl();
        AssertBuffs(hero);
    }

    private static void EarlyBuffDismissal()
    {
        Fixture.Reset();
        Formation banner = Fixture.Formation;
        var buffs = Buffs(BuffType.MountSpeed, BuffType.Weapon);
        buffs.Insert(1, null);
        banner.NativeFormation = () => (new[] { UnitType.Archer }, buffs);
        Archer hero = Fixture.AddHero(1f, Side.Right);
        Archer musketeer = Fixture.AddMusketeer(2f);
        Fixture.Player.ActivateFormation();
        AssertBuffs(hero, BuffType.MountSpeed, BuffType.Weapon);
        AssertBuffs(musketeer, BuffType.MountSpeed, BuffType.Weapon);

        HeroArcherRuntime.Enabled = false;
        Fixture.Tick();
        Check.Equal(1, hero.OnLeaveCalls, "feature-off dismissal uses native leave");
        AssertBuffs(hero);
        AssertBuffs(musketeer, BuffType.MountSpeed, BuffType.Weapon);
        Check.Equal(3, buffs.Count, "dismissal does not mutate the formation buff list");
    }

    private static void Reload()
    {
        Fixture.Reset();
        SetLayout(new[] { UnitType.Pikemen });
        Formation banner = Fixture.Formation;
        var authored = banner.originalUnitTypes;
        var native = new[] { UnitType.JavelinThrower, UnitType.JavelinThrower, UnitType.Pikemen, UnitType.Archer };
        var buffs = Buffs(BuffType.MountSpeed, BuffType.ExtraJavelin);
        banner.NativeFormation = () => (native, buffs);
        banner.startOffset = 2f;
        banner.UnitSpacing[(int)UnitType.Archer] = float.NaN;
        banner.UnitSpacing[(int)UnitType.JavelinThrower] = 0.3125f;
        Archer nativeArcher = Fixture.AddArcher(0f);
        banner.PopulateNativeUnits = () => Check.True(nativeArcher.TryRecruit(banner), "native recruitment runs before expansion");
        Archer hero = Fixture.AddHero(1f, Side.Right);
        Archer musketeer = Fixture.AddMusketeer(2f);
        Archer crossbow = Fixture.AddCrossbowman(3f);
        CrossbowmanLifecycle.IdentityEnabled = true;
        Fixture.Player.ActivateFormation();
        AssertExpanded(3);

        int releases = 0;
        banner.BeforeNativeReload = () =>
        {
            Check.Equal(releases++, hero.OnLeaveCalls, "native reload has not released the hero yet");
            Check.True(hero.GetFormation() == banner && musketeer.GetFormation() == banner
                && crossbow.GetFormation() == banner, "all rear occupants left for native buff teardown");
            Check.True(nativeArcher.GetFormation() == banner, "native occupant left for vanilla teardown");
            Check.Equal(2f - 3 * 0.3125f, banner.startOffset, "expanded offset retained until native teardown");
            Check.True(banner.currentFormationBuffs.Count > 0, "native buff teardown has yet to run");
        };

        List<BuffData> oldBuffs = buffs;
        buffs = Buffs(BuffType.Weapon);
        native = new[] { UnitType.JavelinThrower, UnitType.Pikemen, UnitType.Archer };
        banner.ReloadFormation();
        Check.Equal(0, oldBuffs.Count, "old native buffs cleared by reload");
        AssertExpanded(3);

        banner.DelayReload = true;
        oldBuffs = buffs;
        buffs = Buffs(BuffType.Steed, BuffType.MountSpeed);
        native = new[] { UnitType.JavelinThrower, UnitType.Pikemen, UnitType.Pikemen, UnitType.Archer };
        banner.ReloadFormation();
        Fixture.Tick();
        Check.True(hero.GetFormation() == null, "no top-up while native recruiting is delayed");
        Check.Equal(2f, banner.startOffset, "baseline held between native calls");
        Check.Equal(0, oldBuffs.Count, "buff teardown stays native");
        foreach (Archer archer in new[] { nativeArcher, hero, musketeer, crossbow }) AssertBuffs(archer);
        banner.ResumeRecruitment();
        AssertExpanded(3);
        Fixture.Furl();
        Check.Equal(3, hero.OnLeaveCalls, "one hero release per reload and one at furl");
        Check.Equal(native.Length, banner.unitTypes.Length, "latest generated native types restored");
        Check.Equal(2f, banner.startOffset, "furl restores authored anchor");
        Check.Equal(0.25f, banner.UnitSpacing[(int)UnitType.Squire], "furl restores spacing");
        Check.Equal(0, buffs.Count, "native furl clears its own buffs");
        foreach (Archer archer in new[] { nativeArcher, hero, musketeer, crossbow }) AssertBuffs(archer);

        void AssertExpanded(int occupied)
        {
            Check.True(ReferenceEquals(authored, banner.originalUnitTypes), "original types untouched");
            Check.True(ReferenceEquals(native, banner.GetUnitTypesAndBuff().Types), "preview gets unchanged native result");
            Check.True(ReferenceEquals(buffs, banner.currentFormationBuffs), "native buff list retained by identity");
            Check.Equal(7 + native.Length, banner.units.Length, "exactly one rear block");
            for (int i = 0; i < native.Length; i++) Check.Equal(native[i], banner.unitTypes[7 + i], "fresh native slot preserved");
            Check.True(ReferenceEquals(nativeArcher, banner.units[banner.units.Length - 1]), "prepopulated unit remapped");
            Check.Equal(0.3125f, banner.UnitSpacing[(int)UnitType.Squire], "javelin spacing wins fallback");
            Check.Equal(2f - occupied * 0.3125f, banner.startOffset, "anchor applied exactly once");
            Check.True(ReferenceEquals(hero, banner.units[0]), "hero reattached");
            Check.True(ReferenceEquals(crossbow, banner.units[3]), "crossbow reattached");
            Check.True(ReferenceEquals(musketeer, banner.units[6]), "musketeer reattached");
            BuffType[] expected = buffs.Select(buff => buff.BuffType).ToArray();
            foreach (Archer archer in new[] { nativeArcher, hero, musketeer, crossbow }) AssertBuffs(archer, expected);
        }
    }

    private static void ReloadFailure()
    {
        Fixture.Reset();
        Formation banner = Fixture.Formation;
        FleetBoat boat = Fixture.AddBoat(1, Side.Right);
        Archer hero = Fixture.AddHero(1f, Side.Right);
        banner.NativeFormation = () => (Fixture.Baseline24, Buffs(BuffType.Weapon));
        Fixture.Player.ActivateFormation();
        banner.BeforeNativeReload = () => Check.True(boat.HasFormation, "bound boats stay for native reload");
        banner.ThrowOnUnregister = 1;
        Exception failure = null;
        try { banner.ReloadFormation(); }
        catch (InvalidOperationException e) { failure = e; }

        Check.Equal("scripted UnregisterUnit failure", failure?.Message, "native reload error is not swallowed");
        Check.False(boat.HasFormation, "finalizer returns the boat that survived native teardown");
        Check.Equal(1, hero.OnLeaveCalls, "finalizer releases the surviving hero once");
        AssertBuffs(hero);
        Fixture.Tick();
        Check.True(hero.GetFormation() == null, "retired profile cannot top up after an exception");
        Check.Equal(0f, banner.startOffset, "finalizer restores the baseline anchor");
    }

    private static void DirectRebuild()
    {
        Fixture.Reset();
        Formation banner = Fixture.Formation;
        FleetBoat boat = Fixture.AddBoat(1, Side.Right);
        Archer hero = Fixture.AddHero(1f, Side.Right);
        Fixture.Player.ActivateFormation();
        Check.True(boat.HasFormation, "boat seated on activation");

        hero.ThrowOnLeave = 1;
        banner.NativeFormation = () =>
        {
            Check.False(boat.HasFormation, "boat leaves before native replaces the old arrays");
            return (Fixture.Baseline24, new List<BuffData>());
        };
        banner.StartRecruiting();
        Check.True(boat.HasFormation, "eligible boat can rejoin the rebuilt banner");
        Check.Equal(1, hero.OnLeaveCalls, "seatless hero debt retried through native leave");
        Check.Equal(2, hero.ConvertToSoldierCalls, "hero joined again after debt cleared");
        Check.True(hero.GetFormation() == banner, "hero bound to fresh layout");
        Check.False(PatchWorld_FleetBoatFormation.HasDirtyRowTypes(banner), "fresh arrays have no stale type receipts");
    }

    private static void HalfRegisteredReload()
    {
        foreach (bool retry in new[] { false, true })
        {
            Fixture.Reset();
            Formation banner = Fixture.Formation;
            Archer hero = Fixture.AddHero(1f, Side.Right);
            hero.ThrowOnConvertToSoldier = true;
            banner.ThrowOnUnregister = 1;
            Fixture.Player.ActivateFormation();
            Check.True(hero.IsSoldier && hero.GetFormation() == null, "partial native join awaits rollback");

            HeroArcherRuntime.Enabled = false;
            banner.ThrowOnUnregister = retry ? 1 : 0;
            banner.BeforeNativeReload = () =>
            {
                for (int i = 0; i < banner.units.Length; i++)
                    Check.False(ReferenceEquals(hero, banner.units[i]), "native reload never sees an unbound half-join");
            };
            banner.ReloadFormation();
            Check.Equal(1, hero.OnLeaveCalls, "rebuild completes the exact-life pending leave");
            Check.False(hero.IsSoldier, "partial soldier converted back to hunter");
        }
    }

    private static void DirectBuffSwap()
    {
        foreach (bool retry in new[] { false, true })
        {
            Fixture.Reset();
            Formation banner = Fixture.Formation;
            Archer hero = Fixture.AddHero(1f, Side.Right);
            banner.NativeFormation = () => (Fixture.Baseline24, Buffs(BuffType.Weapon));
            Fixture.Player.ActivateFormation();
            hero.ThrowOnLeave = retry ? 1 : 0;
            banner.NativeFormation = () =>
            {
                if (!retry)
                {
                    Check.True(hero.GetFormation() == null, "direct recruit releases the old rear member");
                    AssertBuffs(hero);
                }
                return (Fixture.Baseline24, Buffs(BuffType.Steed));
            };
            banner.StartRecruiting();
            Check.True(hero.GetFormation() == banner, "hero rejoins the rebuilt row");
            AssertBuffs(hero, BuffType.Steed);
        }
    }

    private static void ReusedLifeReload()
    {
        foreach (bool halfJoined in new[] { true, false })
        {
            Fixture.Reset();
            var native = new[] { UnitType.Archer };
            SetLayout(native);
            Formation banner = Fixture.Formation;
            var buffs = Buffs(BuffType.Weapon);
            banner.NativeFormation = () => (native, buffs);
            Archer hero = Fixture.AddHero(1f, Side.Right);
            hero.ThrowOnConvertToSoldier = halfJoined;
            banner.ThrowOnUnregister = halfJoined ? 1 : 0;
            Fixture.Player.ActivateFormation();

            HeroArcherRuntime.Lives[hero]++;
            HeroArcherRuntime.Heroes.Remove(hero);
            hero.ThrowOnConvertToSoldier = false;
            hero.BindForTests(null);
            hero.ActiveBuffs.Clear();
            hero._buffable = new Buffable(hero);
            Check.True(hero.TryRecruit(banner), "same root recycled into a native bow seat");
            hero.Buffable.ActivateBuff(buffs[0]);
            banner.BeforeNativeReload = () =>
            {
                Check.True(hero.GetFormation() == banner && hero.IsSoldier, "reload prefix leaves the new life bound");
                Check.True(banner.units[0] == null, "only the stale rear reference was removed");
                Check.True(ReferenceEquals(hero, banner.units[banner.units.Length - 1]), "native seat kept");
                AssertBuffs(hero, BuffType.Weapon);
            };
            banner.ReloadFormation();
            Check.Equal(1, hero.OnLeaveCalls, "only native teardown released the new life");
            AssertBuffs(hero);
        }
    }

    private static void FurlDuringDelay()
    {
        Fixture.Reset();
        SetLayout(new[] { UnitType.Archer });
        Formation banner = Fixture.Formation;
        Archer hero = Fixture.AddHero(1f, Side.Right);
        banner.NativeFormation = () => (new[] { UnitType.Archer }, Buffs(BuffType.Steed));
        Fixture.Player.ActivateFormation();
        banner.DelayReload = true;
        banner.ReloadFormation();
        Fixture.Furl();
        banner.ResumeRecruitment();
        Check.False(banner.enabled, "banner remains furled");
        Check.Equal(1, banner.units.Length, "furl restores the native layout during a pending rebuild");
        Check.Equal(0f, banner.startOffset, "furl restores the native anchor");
        Check.Equal(1, hero.OnLeaveCalls, "exactly one release across reload and furl");
        AssertBuffs(hero);
    }

    private static void DeferredBoatRelease()
    {
        foreach (bool paused in new[] { true, false })
        {
            Fixture.Reset();
            FleetBoat boat = Fixture.AddBoat(1, Side.Right);
            Fixture.Player.ActivateFormation();
            Check.True(boat.HasFormation, "boat initially bound");

            // Avoid intentional re-recruit so the old formation binding is observable.
            boat.nativeCanJoin = false;
            UnityEngine.Time.timeScale = paused ? 0f : 1f;
            Fixture.Formation.ThrowOnUnregister = paused ? 0 : 1;
            Fixture.Formation.StartRecruiting();
            if (paused)
            {
                Check.True(boat.HasFormation, "pause defers native leave");
                Fixture.Furl();
                Check.False(Fixture.Formation.enabled, "native furl still completes while paused");
            }
            UnityEngine.Time.timeScale = 1f;
            Fixture.Tick();
            Check.False(boat.HasFormation, "same boat no longer owes a native leave");
        }
    }

    private static void NativeOnly()
    {
        foreach (bool online in new[] { false, true })
        {
            Fixture.Reset();
            SetLayout(new[] { UnitType.Archer });
            Formation banner = Fixture.Formation;
            Fixture.AddHero(1f, Side.Right);
            Fixture.Player.ActivateFormation();

            ModConfig.Enabled.Value = online;
            NetworkBigBoss.IsOnline = online;
            var buffs = Buffs(BuffType.Steed);
            banner.NativeFormation = () => (new[] { UnitType.JavelinThrower, UnitType.Pikemen }, buffs);
            banner.ReloadFormation();
            Check.Equal(2, banner.unitTypes.Length, "native rebuild stays unexpanded");
            Check.True(ReferenceEquals(buffs, banner.currentFormationBuffs), "native buffs kept");
            Fixture.Furl();
            Check.Equal(UnitType.JavelinThrower, banner.unitTypes[0], "furl keeps the new native layout");
        }
    }

    private static void OnlineHostFleet()
    {
        foreach (bool greece in new[] { true, false })
        foreach (float timeScale in new[] { 1f, 0f })
        {
            Fixture.Reset();
            if (!greece) SetLayout(new[] { UnitType.Archer });
            Formation banner = Fixture.Formation;
            Fixture.AddHero(1f, Side.Right);
            FleetBoat first = Fixture.AddBoat(1, Side.Right);
            FleetBoat second = Fixture.AddBoat(2, Side.Right);
            NetworkBigBoss.IsOnline = true;
            NetworkBigBoss.HasWorldAuth = true;
            UnityEngine.Time.timeScale = timeScale;

            Fixture.Player.ActivateFormation();
            Check.Equal(greece ? Fixture.Baseline24.Length + 1 : 1, banner.units.Length, "only Greece expands, and only for boats");
            Check.Equal(greece, first.HasFormation, "first boat recruited only in Greece");
            Check.Equal(greece, second.HasFormation, "second boat recruited only in Greece");
            if (greece)
            {
                Check.Equal(UnitType.FleetBoat, banner.unitTypes[0], "first fleet slot");
                Check.Equal(UnitType.FleetBoat, banner.unitTypes[1], "second fleet slot");
                if (timeScale > 0f)
                {
                    banner.ThrowOnUnregister = 1;
                    banner.StartRecruiting();
                    Check.True(ReferenceEquals(first, banner.units[0]), "first boat occupies the rebuilt slot");
                    Check.True(ReferenceEquals(second, banner.units[1]), "second boat occupies the rebuilt slot");
                }
                else
                {
                    banner.NativeFormation = () => (new[] { UnitType.Archer }, Buffs());
                    banner.StartRecruiting();
                    Check.Equal(1, banner.units.Length, "rebuild into a land layout stays native");
                    UnityEngine.Time.timeScale = 1f;
                    Fixture.Tick();
                    Check.False(first.HasFormation || second.HasFormation, "land layout clears deferred fleet bindings after pause");
                }
            }
            else Check.Equal(UnitType.Archer, banner.unitTypes[0], "land-only native bow slot");
        }
    }
#endif
}

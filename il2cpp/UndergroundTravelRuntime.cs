#if BIE6 && !ANDROID
using System;
using System.Threading;
using Coatsink.Common;
using HarmonyLib;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class UndergroundTravelRuntime
{
    private enum Phase { SourceSave, GlobalSave, ReadyReload, Reload }
    private sealed class Trip
    {
        internal Phase Stage;
        internal Game Game;
        internal CampaignSaveData Campaign;
        internal GlobalSaveData Global;
        internal Player Player, P1, P2;
        internal int From, To, Paid;
        internal string Guid, PreviousRecord;
        internal bool SourceSaveStarted, HoldsSaveGate, RestoreP1Collect, RestoreP2Collect;
        internal CampaignSaveData.CarryForward PreviousCarry;
        internal int Result;
        internal float RequestedAt;
#if IL2CPP
        internal Il2CppSystem.Action<SaveLoadResult> Callback;
#else
        internal Action<SaveLoadResult> Callback;
#endif
    }

    private static bool _installed;
    private static Trip _trip;
    private static IntPtr _inputLayer;
    private static int _inputLand = -1;
    private static int _releasedPlayers;
    private static IntPtr _surfaceLayer;
    private static int _surfaceLand = -1;
    private static bool _recoverSurfaceArrival;
    private static string _feedback;
    private static float _feedbackUntil;
    internal static bool SuppressCarryForwardVoyage { get; private set; }

    internal static void InstallOnce(Harmony harmony)
    {
        if (_installed) return;
        // 2.5.3/2.5.5 include the third usingTouch parameter.
        var pay = AccessTools.Method(typeof(Player), "UpdatePayState", new[] { typeof(bool), typeof(bool), typeof(bool) })
            ?? AccessTools.Method(typeof(Player), "UpdatePayState", new[] { typeof(bool), typeof(bool) });
        harmony.Patch(pay, prefix: new HarmonyMethod(typeof(UndergroundTravelRuntime), nameof(BeforePay))
            { priority = Priority.First });
        harmony.Patch(AccessTools.Method(typeof(GlobalSaveData), "SaveAsync"),
            prefix: new HarmonyMethod(typeof(UndergroundTravelRuntime), nameof(SourceSaveStarted)));
        harmony.Patch(AccessTools.Method(typeof(Game), "HandleAsyncSaveCompleted"),
            prefix: new HarmonyMethod(typeof(UndergroundTravelRuntime), nameof(SourceSaveCompleted)));
        // A metro transfer has no physical sailing boat/wreck on Land 15. Preserve the source island's boat.
        harmony.Patch(AccessTools.Method(typeof(CampaignSaveData), "ApplyBoat"),
            prefix: new HarmonyMethod(typeof(UndergroundTravelRuntime), nameof(BeforeApplyBoat)));
        harmony.Patch(AccessTools.Method(typeof(CampaignSaveData), "ApplyStartPosition"),
            prefix: new HarmonyMethod(typeof(UndergroundTravelRuntime), nameof(BeforeApplyStartPosition)));
        harmony.Patch(AccessTools.Method(typeof(CampaignSaveData), "ApplyFleetBoats"),
            prefix: new HarmonyMethod(typeof(UndergroundTravelRuntime), nameof(BeforeApplyBoat)));
        harmony.Patch(AccessTools.Method(typeof(CampaignSaveData), "TryApplyDog"),
            prefix: new HarmonyMethod(typeof(UndergroundTravelRuntime), nameof(BeforeApplyDog)));
        _installed = true;
    }

    private static bool MetroArrival()
    {
        if (UndergroundLandRuntime.IsCurrentLandUnderground()) return true;
        if (!UndergroundLandRuntime.TryHostScope(out var campaign) || !campaign.carryForward.present) return false;
        if (_trip != null && _trip.Stage == Phase.Reload && _trip.From == UndergroundMetroPolicy.LandIndex
            && campaign.CurrentLand == _trip.To) return true;
        // A successful return selection may survive a process exit before Reload.
        // The open trip and native carry payload identify that arrival on cold load.
        if (!TryRead(out string guid, out var doc, out _)) return false;
        var record = doc.GetOrDefault(guid);
        return record.InUnderground && record.SourceLand == campaign.CurrentLand;
    }

    private static bool BeforeApplyBoat() => !MetroArrival();

    private static bool BeforeApplyStartPosition(Player __0, Player __1)
    {
        if (!MetroArrival()) return true;
        if (UndergroundLandRuntime.IsCurrentLandUnderground() && CampaignSaveData.current.carryForward.present)
        {
            MoveTo(__0, 0f);
            MoveTo(__1, 0f);
        }
        return !CampaignSaveData.current.carryForward.present;
    }

    private static void BeforeApplyDog(CampaignSaveData __instance, ref Dog.DogStatus __0, int __1)
    {
        if (!MetroArrival()) return;
        bool suppress = __instance.CurrentLand == UndergroundMetroPolicy.LandIndex || __0.land != __instance.CurrentLand;
        var dogs = Managers.Inst?.kingdom?.dogs;
        if (!suppress && dogs != null)
            foreach (var dog in dogs)
                if (dog != null && dog.dogId == __1) { suppress = true; break; }
        if (!suppress) return;
        // DogRecall's postfix also runs when the original is skipped. Pass a neutral
        // value to both handlers, leaving the campaign's actual dog status on its island.
        var ignored = new Dog.DogStatus();
        ignored.land = __instance.CurrentLand;
        ignored.position = Dog.DogPosition.Locked;
        __0 = ignored;
    }

    private static bool HasPassenger(CampaignSaveData campaign, Kingdom kingdom)
    {
        if (kingdom.playerOne?.passenger != null || (Managers.IsP2Active && kingdom.playerTwo?.passenger != null))
            return true;
        for (int i = 0; i < (int)Hermit.HermitType.Total; i++)
            if (campaign.GetHermitStatus((Hermit.HermitType)i).position == Hermit.HermitPosition.Passenger) return true;
        return false;
    }

    internal static bool Frozen => !Enabled || _trip != null || Time.timeScale == 0 || IslandSaveData.isSavingGame
        || Managers.Inst?.game?.state != Game.State.Playing;

    private static bool Enabled => ModConfig.Enabled?.Value == true && ModConfig.MetroOutpostEnabled?.Value == true;

    private static bool TryRead(out string guid, out UndergroundTripStoreDocument doc, out string raw)
    {
        guid = null; doc = null; raw = null;
        if (!UndergroundLandRuntime.TryHostScope(out var campaign)) return false;
        var global = GlobalSaveData.loaded;
        if (!PalaceLand12Runtime.TryReadSavedCampaignBinding(global, campaign, out guid, out _, out _)) return false;
        raw = global.prefs.GetString(UndergroundTripStoreDocument.Key, "");
        if (string.IsNullOrEmpty(raw))
        {
            doc = new UndergroundTripStoreDocument();
            return true;
        }
        return UndergroundTripStoreDocument.TryDecode(raw, out doc);
    }

    internal static int GetDisplaySourceLand()
        => TryRead(out string guid, out var doc, out _) ? doc.GetOrDefault(guid).SourceLand : 0;

    private static void ObserveInputScene(Game game)
    {
        var layer = Managers.Inst?.world?.gameLayer;
        IntPtr pointer = layer == null ? IntPtr.Zero : layer.Pointer;
        if (_inputLayer == pointer && _inputLand == game.currentLand) return;
        _inputLayer = pointer;
        _inputLand = game.currentLand;
        _releasedPlayers = 0;
    }

    private static bool BeforePay(Player __instance, bool __0, bool __1)
    {
        if (!Enabled || __instance == null || !__instance.hasLocalAuthority
            || !UndergroundLandRuntime.TryHostScope(out var campaign)) return true;
        var managers = Managers.Inst;
        var game = managers.game;
        var kingdom = managers.kingdom;
        if (game.state != Game.State.Playing || kingdom == null
            || (kingdom.playerOne?.Pointer != __instance.Pointer && kingdom.playerTwo?.Pointer != __instance.Pointer)) return true;
        ObserveInputScene(game);
        if (_trip != null) return !(__0 || __1);
        if (__instance.playerId < 0 || __instance.playerId > 1) return true;
        int playerBit = 1 << __instance.playerId;
        if (!(__0 || __1)) { _releasedPlayers |= playerBit; return true; }
        if (__instance._payState != Player.PayState.None || __instance._floatingCurrency == null
            || __instance._floatingCurrency.Count != 0 || __instance.selectedPayable != null) return true;
        float x = __instance.transform.position.x;
        bool returning = game.currentLand == UndergroundMetroPolicy.LandIndex;
        bool near = returning ? UndergroundMetroPolicy.IsNearReturnDoor(x)
            : UndergroundMetroPolicy.IsSurfaceLand(game.currentLand)
                && PatchWorld_MetroOutpost.TryGetBreachedOutpostX(out float doorX)
                && UndergroundMetroPolicy.IsNearSurfaceDoor(x, doorX);
        bool interaction = returning && !near && UndergroundGameplayVisuals.HasInteraction(x);
        if (!near && !interaction) return true;
        if ((_releasedPlayers & playerBit) == 0 || !__1) return false;
        _releasedPlayers &= ~playerBit;
        if (interaction) return !UndergroundGameplayVisuals.TryInteract(__instance, x);
        BeginTravel(__instance, returning, campaign, game, kingdom);
        return false;
    }

    internal static bool RequestEmergencyReturn()
    {
        if (!Enabled || Frozen || !UndergroundLandRuntime.TryHostScope(out var campaign)) return false;
        var managers = Managers.Inst;
        if (managers.game.currentLand != UndergroundMetroPolicy.LandIndex || managers.kingdom?.playerOne == null) return false;
        return BeginTravel(managers.kingdom.playerOne, true, campaign, managers.game, managers.kingdom);
    }

    private static bool BeginTravel(Player player, bool returning, CampaignSaveData campaign, Game game, Kingdom kingdom)
    {
        if (Frozen || player == null || player.wallet == null) return false;
        if (!returning && HasPassenger(campaign, kingdom))
        { Feedback("请先卸下坐骑上的隐士再下潜"); return false; }

        if (campaign.CurrentLand != game.currentLand || !game.CanSave || IslandSaveData.isSavingGame
            || !ExtensionIslandRuntime.EnsureFileCapacity() || IslandSaveData.MAX_BIOME_ISLANDS < UndergroundMetroPolicy.RequiredFileCapacity
            || !ExtensionIslandProgressionGuard.EnsureInstalled()
            || !TryRead(out string guid, out var doc, out string raw)
            || returning && !UndergroundGameplayVisuals.Flush(GlobalSaveData.loaded))
        { Feedback("地下通道暂未就绪"); return false; }

        var old = doc.GetOrDefault(guid);
        int cost = !returning && !old.Unlocked ? UndergroundMetroPolicy.FirstDiveCost : 0;
        int balance = player.wallet.Coins;
        if (balance < cost) { Feedback("金币不足（首次需 12 币）"); return false; }
        var global = GlobalSaveData.loaded;
        int from = game.currentLand;
        int source = returning ? old.SourceLand : from;
        int target = returning ? source : UndergroundMetroPolicy.LandIndex;
        try
        {
            // Keep the trip open until the ruler actually reaches the surface hatch.
            // This also identifies an interrupted return when the selected land is cold-loaded.
            doc.Set(guid, new UndergroundTrip(source, true, true));
            if (cost > 0)
            {
                player.wallet.RemoveCurrency(CurrencyType.Coins, cost);
                if (player.wallet.Coins != balance - cost) throw new InvalidOperationException("Debit mismatch");
            }
            string encoded = doc.Encode();
            global.prefs.SetString(UndergroundTripStoreDocument.Key, encoded);
            if (global.prefs.GetString(UndergroundTripStoreDocument.Key, "") != encoded)
                throw new InvalidOperationException("Trip write mismatch");
            _trip = new Trip { Game = game, Campaign = campaign, Global = global, Player = player,
                From = from, To = target, Guid = guid, Paid = cost, PreviousRecord = raw,
                PreviousCarry = campaign.carryForward, Stage = Phase.SourceSave, RequestedAt = Time.realtimeSinceStartup };
            FreezeWalletCollect(_trip, kingdom);
            game.TriggerSave();
            Feedback(returning ? "正在返回地表…" : "正在下潜…");
            return true;
        }
        catch (Exception error)
        {
            var failed = _trip;
            _trip = null;
            if (failed != null) RestoreWalletCollect(failed);
            if (cost > 0)
            {
                int missing = balance - player.wallet.Coins;
                if (missing > 0) player.wallet.AddCurrency(CurrencyType.Coins, missing);
            }
            global.prefs.SetString(UndergroundTripStoreDocument.Key, raw);
            Feedback("地下通道暂未就绪");
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(error);
        }
        return false;
    }

    private static void SourceSaveStarted(GlobalSaveData __instance)
    {
        try
        {
            if (!UndergroundGameplayVisuals.Flush(__instance))
                KingdomEnhancedPlugin.Instance?.LogSource.LogError("Underground checkpoint flush failed before global save");
        }
        catch (Exception error) { KingdomEnhancedPlugin.Instance?.LogSource.LogError(error); }
        var trip = _trip;
        if (trip != null && trip.Stage == Phase.SourceSave && __instance.Pointer == trip.Global.Pointer)
            trip.SourceSaveStarted = true;
    }

    private static void SourceSaveCompleted(Game __instance, ref SaveLoadResult __0)
    {
        var trip = _trip;
        if (trip != null && trip.Stage == Phase.SourceSave && trip.SourceSaveStarted && __instance.Pointer == trip.Game.Pointer)
            Volatile.Write(ref trip.Result, (int)__0);
    }

    internal static void Tick()
    {
        var m = Managers.Inst;
        var game = m?.game;
        if (_trip == null)
        {
            try { RecoverSurfaceArrival(m, game); }
            catch (Exception error)
            {
                _recoverSurfaceArrival = false;
                KingdomEnhancedPlugin.Instance?.LogSource.LogError(error);
            }
            return;
        }
        var trip = _trip;
        if (game == null)
        {
            if (trip.Stage == Phase.Reload) ReleaseSaveGate(trip);
            return;
        }
        try
        {
            if (trip.Stage == Phase.Reload)
            {
                if (game.Pointer != trip.Game.Pointer || game.state != Game.State.Playing) ReleaseSaveGate(trip);
                if (game.state != Game.State.Playing || m.world?.gameLayer == null) return;
                if (game.currentLand != trip.To)
                {
                    if (game.Pointer != trip.Game.Pointer || CampaignSaveData.current?.Pointer != trip.Campaign.Pointer)
                    { ReleaseSaveGate(trip); _trip = null; }
                    return;
                }
                if (!TryRead(out string guid, out _, out _) || guid != trip.Guid) { ReleaseSaveGate(trip); _trip = null; return; }
                ReleaseSaveGate(trip);
                ObserveInputScene(game);
                if (trip.To != UndergroundMetroPolicy.LandIndex)
                {
                    if (!PatchWorld_MetroOutpost.TryGetBreachedOutpostX(out float x)) return;
                    FinishSurfaceArrival(m, game, x);
                }
                _trip = null;
                return;
            }

            if (game.Pointer != trip.Game.Pointer || GlobalSaveData.loaded?.Pointer != trip.Global.Pointer
                || CampaignSaveData.current?.Pointer != trip.Campaign.Pointer) { ReleaseSaveGate(trip); _trip = null; return; }
            int selected = trip.Stage == Phase.SourceSave ? trip.From : trip.To;
            if (game.currentLand != trip.From || trip.Campaign.CurrentLand != selected)
            { ReleaseSaveGate(trip); _trip = null; return; }
            if (trip.Stage == Phase.SourceSave && !trip.SourceSaveStarted && Time.realtimeSinceStartup - trip.RequestedAt > 8f)
            { Rollback(trip); return; }
            if (trip.Stage == Phase.ReadyReload)
            {
                trip.Stage = Phase.Reload;
                _releasedPlayers = 0;
                game.Reload();
                return;
            }
            int result = Volatile.Read(ref trip.Result);
            if (result == 0 || IslandSaveData.isSavingGame) return;
            if (result != 72) { Rollback(trip); return; }
            if (trip.Stage == Phase.SourceSave)
            {
                SuppressCarryForwardVoyage = true;
                try
                {
                    trip.Campaign.PopulateCarryForward(SailAwayGroup.Boats);
                    ClearUnits(trip.Campaign);
                }
                finally { SuppressCarryForwardVoyage = false; }
                if (!UndergroundLandRuntime.EnsureLandSlots(trip.Campaign)) { Rollback(trip); return; }
                // Native autosaves still reference the old scene until Reload enters its quit state.
                // Pause those saves while the selected campaign land points at the destination.
                Game.SavingEnabled = false;
                trip.HoldsSaveGate = true;
                trip.Campaign.CurrentLand = trip.To;
                trip.Stage = Phase.GlobalSave;
                Volatile.Write(ref trip.Result, 0);
                Action<SaveLoadResult> receive = value => Volatile.Write(ref trip.Result, (int)value);
#if IL2CPP
                trip.Callback = (Il2CppSystem.Action<SaveLoadResult>)receive;
#else
                trip.Callback = receive;
#endif
                trip.Global.SaveAsync(trip.Callback);
                return;
            }

            // The successful callback is observed on this frame; Reload is issued on the next Tick.
            trip.Stage = Phase.ReadyReload;
        }
        catch (Exception error)
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogError(error);
            if (trip.Stage != Phase.Reload) Rollback(trip);
            else { ReleaseSaveGate(trip); _trip = null; }
        }
    }

    private static void RecoverSurfaceArrival(Managers managers, Game game)
    {
        var layer = managers?.world?.gameLayer;
        if (game == null || game.state != Game.State.Playing || layer == null
            || !UndergroundMetroPolicy.IsSurfaceLand(game.currentLand))
        {
            _surfaceLayer = IntPtr.Zero;
            _surfaceLand = -1;
            _recoverSurfaceArrival = false;
            return;
        }
        if (_surfaceLayer != layer.Pointer || _surfaceLand != game.currentLand)
        {
            _surfaceLayer = layer.Pointer;
            _surfaceLand = game.currentLand;
            _recoverSurfaceArrival = TryRead(out string guid, out var doc, out _)
                && doc.GetOrDefault(guid).InUnderground && doc.GetOrDefault(guid).SourceLand == game.currentLand;
        }
        if (_recoverSurfaceArrival && PatchWorld_MetroOutpost.TryGetBreachedOutpostX(out float x))
            FinishSurfaceArrival(managers, game, x);
    }

    private static void FinishSurfaceArrival(Managers managers, Game game, float x)
    {
        _surfaceLayer = managers.world.gameLayer.Pointer;
        _surfaceLand = game.currentLand;
        _recoverSurfaceArrival = false;
        MoveTo(managers.kingdom.playerOne, x);
        if (Managers.IsP2Active) MoveTo(managers.kingdom.playerTwo, x);
        if (TryRead(out string guid, out var doc, out _))
        {
            doc.Set(guid, new UndergroundTrip(game.currentLand, true, false));
            GlobalSaveData.loaded.prefs.SetString(UndergroundTripStoreDocument.Key, doc.Encode());
            if (game.CanSave) game.TriggerSave();
        }
    }

    private static void FreezeWalletCollect(Trip trip, Kingdom kingdom)
    {
        if (kingdom?.playerOne?.wallet != null && kingdom.playerOne.wallet.AllowCollect)
        {
            trip.P1 = kingdom.playerOne;
            trip.RestoreP1Collect = true;
            kingdom.playerOne.wallet.AllowCollect = false;
        }
        if (Managers.IsP2Active && kingdom?.playerTwo?.wallet != null && kingdom.playerTwo.wallet.AllowCollect)
        {
            trip.P2 = kingdom.playerTwo;
            trip.RestoreP2Collect = true;
            kingdom.playerTwo.wallet.AllowCollect = false;
        }
    }

    private static void RestoreWalletCollect(Trip trip)
    {
        if (trip.RestoreP1Collect && trip.P1 != null && trip.P1.wallet != null)
            trip.P1.wallet.AllowCollect = true;
        if (trip.RestoreP2Collect && trip.P2 != null && trip.P2.wallet != null)
            trip.P2.wallet.AllowCollect = true;
        trip.RestoreP1Collect = trip.RestoreP2Collect = false;
        trip.P1 = trip.P2 = null;
    }

    private static void ReleaseSaveGate(Trip trip)
    {
        RestoreWalletCollect(trip);
        if (!trip.HoldsSaveGate) return;
        trip.HoldsSaveGate = false;
        Game.SavingEnabled = true;
    }

    private static void ClearUnits(CampaignSaveData campaign)
    {
        var carry = campaign.carryForward;
        carry.numArchers?.Clear();
        carry.numWorkers?.Clear();
        carry.numWorkersPapyrus?.Clear();
        carry.knightCoinCounts?.Clear();
        carry.squireCoinCounts?.Clear();
        carry.numFarmers = carry.numFarmersPapyrus = carry.numPikeman = carry.numJavelinThrowers = carry.numFleetBoats = 0;
        campaign.carryForward = carry;
        // Hermits and dogs use world statuses, not CarryForward. Leave their source-land status intact.
    }

    private static void Rollback(Trip trip)
    {
        _trip = null;
        ReleaseSaveGate(trip);
        trip.Campaign.CurrentLand = trip.From;
        trip.Campaign.carryForward = trip.PreviousCarry;
        if (trip.Paid > 0) trip.Player.wallet.AddCurrency(CurrencyType.Coins, trip.Paid);
        trip.Global.prefs.SetString(UndergroundTripStoreDocument.Key, trip.PreviousRecord);
        if (trip.Game.CanSave) trip.Game.TriggerSave();
        Feedback("地下通道存档失败");
    }

    private static void MoveTo(Player player, float x)
    {
        if (player == null || !player.hasLocalAuthority) return;
        var p = player.transform.position;
        player.transform.position = new Vector3(x, p.y, p.z);
    }

    internal static void Feedback(string text)
    {
        _feedback = text;
        _feedbackUntil = Time.realtimeSinceStartup + 4f;
    }

    internal static void DrawPrompt()
    {
        if (!Enabled || !UndergroundLandRuntime.TryHostScope(out _)) return;
        var m = Managers.Inst;
        if (m.game.state != Game.State.Playing) return;
        string text = Time.realtimeSinceStartup < _feedbackUntil ? _feedback : null;
        var kingdom = m.kingdom;
        if (text == null && kingdom != null)
        {
            bool Near(Player player, float door, bool underground) => player != null && player.hasLocalAuthority
                && (underground ? UndergroundMetroPolicy.IsNearReturnDoor(player.transform.position.x)
                    : UndergroundMetroPolicy.IsNearSurfaceDoor(player.transform.position.x, door));
            if (m.game.currentLand == UndergroundMetroPolicy.LandIndex
                && (Near(kingdom.playerOne, 0f, true) || (Managers.IsP2Active && Near(kingdom.playerTwo, 0f, true))))
                text = "中央供电站 · 升井电梯｜按 ↓ 免费返回地表";
            else if (UndergroundMetroPolicy.IsSurfaceLand(m.game.currentLand)
                && PatchWorld_MetroOutpost.TryGetBreachedOutpostX(out float doorX)
                && (Near(kingdom.playerOne, doorX, false) || (Managers.IsP2Active && Near(kingdom.playerTwo, doorX, false))))
                text = TryRead(out var guid, out var doc, out _) && doc.GetOrDefault(guid).Unlocked
                    ? "地铁深井入口｜按 ↓ 免费下潜地下世界" : "地铁深井入口｜按 ↓ 下潜地下世界（首次 12 币）";
        }
        if (m.game.currentLand == UndergroundMetroPolicy.LandIndex)
        {
            if (text == null && kingdom != null)
            {
                if (kingdom.playerOne != null && kingdom.playerOne.hasLocalAuthority)
                    text = UndergroundGameplayVisuals.Prompt(kingdom.playerOne.transform.position.x);
                if (text == null && Managers.IsP2Active && kingdom.playerTwo != null && kingdom.playerTwo.hasLocalAuthority)
                    text = UndergroundGameplayVisuals.Prompt(kingdom.playerTwo.transform.position.x);
            }
            float hudWidth = Mathf.Min(780f, Screen.width - 24f);
            GUI.Box(new Rect((Screen.width - hudWidth) * .5f, Screen.height - 120f, hudWidth, 34f), UndergroundGameplayVisuals.Status);
        }
        if (text == null) return;
        float width = Mathf.Min(560f, Screen.width - 24f);
        GUI.Box(new Rect((Screen.width - width) * .5f, Screen.height - 85f, width, 34f), text);
    }
}
#endif

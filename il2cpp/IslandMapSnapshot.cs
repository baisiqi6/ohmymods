#if BIE && !ANDROID
using System;
using System.Collections.Generic;
using UnityEngine;
#if IL2CPP
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif
using static KingdomEnhancedMod.IslandMapIcon;

namespace KingdomEnhancedMod;

internal sealed class IslandMapSnapshot
{
    internal enum Track { Kingdom, Wild, Crown }
    internal enum ReadingStyle { Symbol, Number, Slots, Damage }

    internal readonly struct Reading
    {
        internal readonly IslandMapIcon Icon;
        internal readonly ReadingStyle Style;
        internal readonly int Value, Total;

        internal Reading(IslandMapIcon icon, ReadingStyle style = ReadingStyle.Symbol, int value = 0, int total = 0)
        {
            Icon = icon;
            Style = style;
            Value = value;
            Total = total;
        }
    }

    internal sealed class Landmark
    {
        internal float X;
        internal IslandMapIcon Icon;
        internal Track Track;
        internal bool DetailedOnly, IsPlayerMarker;
        internal int Level;
        internal Sprite NativeSprite;
        internal int PlayerIndex, Corner = -1, FarmFeatures;
        internal Reading? First, Second;
        internal float Progress = -1f;
    }

    internal readonly World World;
    internal readonly Transform Layer;
    internal readonly int Land, Biome;
    internal readonly IntPtr IslandIdentity;
    internal readonly float Minimum, Campfire, Maximum, SafeLeft, SafeRight;
    internal readonly List<Landmark> Landmarks;
    internal readonly List<(double Start, double End)> Forests;
    internal readonly float LocalPlayerX;

    private IslandMapSnapshot(World world, Transform layer, int land, int biome, IntPtr islandIdentity,
        float minimum, float campfire, float maximum, float safeLeft, float safeRight, List<Landmark> landmarks,
        List<(double Start, double End)> forests, float localPlayerX)
    {
        World = world;
        Layer = layer;
        Land = land;
        Biome = biome;
        IslandIdentity = islandIdentity;
        Minimum = minimum;
        Campfire = campfire;
        Maximum = maximum;
        SafeLeft = safeLeft;
        SafeRight = safeRight;
        Landmarks = landmarks;
        Forests = forests;
        LocalPlayerX = localPlayerX;
    }

    internal static IslandMapSnapshot Capture(Managers managers, bool detailed)
    {
        var world = managers.world;
        var kingdom = managers.kingdom;
        if (world == null || kingdom == null || world.gameLayer == null) return null;
        var layer = world.gameLayer;
        var bounds = world.worldBoundsStrict;
        if (!layer.gameObject.activeInHierarchy || bounds == null) return null;
        float minimum = bounds.left, maximum = bounds.right, campfire = kingdom.campfirePosition;
        if (!float.IsFinite(minimum) || !float.IsFinite(maximum) || !float.IsFinite(campfire) || minimum >= maximum)
            return null;

        var pins = new List<Landmark>();
        var forests = new List<(double Start, double End)>();
        if (detailed && world.forests is { } liveForests)
            foreach (var forest in liveForests)
                if (forest != null && forest.isActiveAndEnabled)
                {
                    var region = forest.GetRegion();
                    forests.Add((region.xMin, region.xMax));
                }
        var nativeIcons = new NativeIcons(managers.game.currentLand);
        var objects = new Dictionary<int, Landmark>();
        var farms = new List<Landmark>();
        var farmFeatures = new List<(GameObject Obj, float X, IslandMapIcon ReadingIcon, int Corner, int Flag)>();
        var farmerCounts = new Dictionary<int, int>();
        var builds = layer.GetComponentsInChildren<ConstructionBuildingComponent>(false);
        float safeLeft = campfire, safeRight = campfire;

        // Installation and Mono builds share the same active-layer source. Record
        // each scene object once even if it also appears in a native registry.
        Landmark Add(GameObject obj, IslandMapIcon icon, Track track, Reading? first = null,
            int corner = -1, Reading? second = null, int level = 0, bool detailedOnly = false)
        {
            if (obj == null || !obj.activeInHierarchy) return null;
            int id = obj.GetInstanceID();
            if (objects.ContainsKey(id)) return null;
            float x = obj.transform.position.x;
            if (!float.IsFinite(x)) return null;
            var pin = new Landmark
            {
                X = x, Icon = icon, Track = track, First = first, Second = second, Corner = corner,
                Level = level, DetailedOnly = detailedOnly
            };
            objects.Add(id, pin);
            pins.Add(pin);
            return pin;
        }

        var castle = kingdom.castle;
        if (castle != null && kingdom.castleBuilt)
            Add(castle.gameObject, IslandMapIcon.Castle, Track.Kingdom, Number(MiniTowerRoof, (int)castle.level + 1),
                level: Math.Min((int)castle.level + 1, 6));
        else
            pins.Add(new Landmark { X = campfire, Icon = IslandMapIcon.Campfire, Track = Track.Kingdom });

        float localPlayerX = campfire;
        bool hasLocalPlayer = false;
        AddCrown(kingdom.GetPlayer(0), kingdom.droppedP1Crown, CrownP1, 0);
        AddCrown(Managers.IsP2Active ? kingdom.GetPlayer(1) : null, kingdom.droppedP2Crown, CrownP2, 1);

        void AddCrown(Player player, Crown dropped, IslandMapIcon icon, int playerIndex)
        {
            if (player != null && player.isActiveAndEnabled)
            {
                var marker = Add(player.gameObject, icon, Track.Crown);
                if (marker != null)
                {
                    marker.IsPlayerMarker = true;
                    marker.PlayerIndex = playerIndex;
                    if (!hasLocalPlayer && player.hasLocalAuthority)
                    {
                        hasLocalPlayer = true;
                        localPlayerX = marker.X;
                    }
                }
            }
            if (dropped != null && (player == null || !player.hasCrown))
                Add(dropped.gameObject, icon, Track.Crown, new Reading(MiniCrack), 5);
        }

        if (kingdom.Walls is { } walls)
            foreach (var wall in CopyRoster(walls))
            {
                if (wall == null || !wall.gameObject.activeInHierarchy) continue;
                var health = wall.GetComponent<Damageable>();
                int hp = health != null ? health.hitPoints : 0;
                int total = health != null ? Math.Max(hp, wall.GetTotalMaxHitPoints()) : 0;
                bool building = wall._workableBuilding != null && wall._workableBuilding.UnderConstruction;
                bool damaged = !building && total > hp;
                int level = Math.Clamp(wall.level, 1, 5);
                IslandMapIcon icon = level switch
                {
                    2 => WallBronze, 3 => WallStone, 4 => WallSilver, 5 => WallIron, _ => WallWood
                };
                var pin = Add(wall.gameObject, icon, Track.Kingdom, Number(wall.isHornUpgrade ? HornUpgrade : MiniShield, level),
                    damaged ? 1 : -1, !building && total > 0 ? new Reading(MiniCrack, ReadingStyle.Damage, hp, total) : null,
                    level, detailedOnly: true);
                if (pin == null || !wall.isIntact) continue;
                safeLeft = Math.Min(safeLeft, pin.X);
                safeRight = Math.Max(safeRight, pin.X);
            }

        if (kingdom.Towers is { } towers)
            foreach (var tower in CopyRoster(towers))
                if (tower != null)
                    AddTower(tower.gameObject, tower.level);

        AddTowers<FireTower>();
        AddTowers<OilFireArcherTower>();
        AddTowers<Ballista>();
        AddTowers<Baker>();
        AddTowers<TowerKnight>();

        void AddTowers<T>() where T : Component
        {
            foreach (var tower in layer.GetComponentsInChildren<T>(false))
            {
                var obj = tower.gameObject;
                if (!objects.ContainsKey(obj.GetInstanceID()))
                    AddTower(obj, obj.GetComponent<Tower>()?.level ?? 6);
            }
        }

        void AddTower(GameObject tower, int level)
        {
            if (level <= 0) return;
            int tier = Math.Clamp(level, 1, 6);
            Add(tower, TowerIcon(tower), Track.Kingdom, Number(MiniTowerRoof, tier), level: tier, detailedOnly: true);
        }

        if (kingdom.BeggarCamps is { } camps)
            foreach (var camp in camps)
            {
                if (camp == null) continue;
                int count = 0;
                if (camp._beggars is { } beggars)
                    foreach (var beggar in beggars)
                        if (beggar != null && beggar.gameObject.activeInHierarchy) count++;
                Add(camp.gameObject, IslandMapIcon.BeggarCamp, Track.Wild, Number(MiniPerson, count), 8 + Math.Min(9, count));
            }

        foreach (var farmer in layer.GetComponentsInChildren<Farmer>(false))
        {
            var farm = farmer.target?.farmhouse;
            if (farm == null) continue;
            int id = farm.GetInstanceID();
            farmerCounts.TryGetValue(id, out int count);
            farmerCounts[id] = count + 1;
        }

        foreach (var farm in layer.GetComponentsInChildren<Farmhouse>(false))
        {
            farmerCounts.TryGetValue(farm.GetInstanceID(), out int count);
            bool hasMuNiu = ZhugeMuNiuRuntime.HasMuNiuOnFarm(farm);
            var pin = Add(farm.gameObject, IslandMapIcon.Farmhouse, Track.Wild, Number(MiniPerson, count + (hasMuNiu ? 1 : 0)),
                second: Number(MiniWheat, farm.farmlands?.Count ?? 0), level: Math.Clamp(farm.level, 1, 2));
            if (pin != null)
            {
                if (hasMuNiu) pin.FarmFeatures |= 1;
                farms.Add(pin);
            }
        }

        var campaign = CampaignSaveData.current;
        foreach (var cabin in layer.GetComponentsInChildren<Cabin>(false))
        {
            string name = cabin.gameObject.name;
            int type = (int)cabin.hermitType;
            bool demolisher = (type == 7 && type < (int)Hermit.HermitType.Total)
                || name.StartsWith("KEM_EgyptDemolisherCabin", StringComparison.Ordinal);
            bool berserker = name.StartsWith("KEM_NorseBerserkerCabin", StringComparison.Ordinal);
            var icon = berserker ? HermitBerserker : demolisher ? HermitDemolisher : HermitNative;
            var pin = Add(cabin.gameObject, icon, Track.Wild, new Reading(MiniPerson));
            if (pin != null && !berserker && !demolisher)
            {
                bool unlocked = NetworkBigBoss.HasWorldAuth
                    ? campaign != null && (int)campaign.GetHermitStatus(cabin.hermitType).position is not (0 or 1)
                    : !cabin.clientsideCanPay;
                pin.NativeSprite = nativeIcons.Resolve(UIMapIcon.MapIconType.Hermit, type, unlocked ? 0 : 1);
            }
        }

        // Mod-owned GameObjects have precedence over any native payable on the same root.
        foreach (var node in layer.GetComponentsInChildren<Transform>(false))
        {
            var obj = node.gameObject;
            string name = obj.name;
            if (name.EndsWith("(Clone)", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 7);
            switch (name)
            {
                case "KEM_HeroShop": Add(obj, ShopHero, Track.Kingdom); break;
                case "KEM_MusketeerShop":
                    Add(obj, ShopMusketeer, Track.Kingdom,
                        new Reading(MiniToolBox, ReadingStyle.Slots, ReadMusketeerStock(), MusketeerShopRules.RackCapacity));
                    break;
                case "KEM_HeavyShieldShop": Add(obj, ShopHeavyShield, Track.Kingdom); break;
                case "KEM_CoinCourierShop": Add(obj, ShopCoinCourier, Track.Kingdom); break;
                case "KEM_FarmMailbox": Add(obj, FarmMailbox, Track.Kingdom); break;
                case "KEM_ZhugeCottage":
                    Add(obj, ZhugeCottage, Track.Wild, new Reading(MiniPerson, ReadingStyle.Slots, ZhugeRuntime.MapVisitCount, 3));
                    break;
                case "KEM_ZhugePavilion":
                case "KEM_ZhugeAltar":
                {
                    bool eastWind = ZhugeEastWindRuntime.EastWindActive;
                    Add(obj, ZhugeAltar, Track.Kingdom,
                        new Reading(MiniEastWind), eastWind ? 4 : -1, new Reading(eastWind ? MiniCheck : MiniLock));
                    break;
                }
                case "KEM_FarmSpecialist_MuNiu":
                    // The bound farmhouse carries the icon even when the operator shelters elsewhere.
                    break;
                case "KEM_ZhugeMuNiu":
                    farmFeatures.Add((obj, node.position.x, MiniOx, 2, 1));
                    break;
                case "KEM_FarmPasture":
                    farmFeatures.Add((obj, node.position.x, MiniPasture, 3, 2));
                    break;
                case "KEM_PalaceVisibleEntry":
                case "PalaceVisibleEntry":
                    Add(obj, PalaceEntrance, Track.Kingdom);
                    break;
                default:
                    string tag = name is "Quarry" or "IronMine" or "WallWreck" ? name : obj.tag;
                    switch (tag)
                    {
                        case "Quarry":
                        case "IronMine":
                        {
                            bool quarry = tag == "Quarry";
                            var site = Add(obj, quarry ? Quarry : IronMine, Track.Wild);
                            if (site != null)
                            {
                                var tech = campaign != null ? campaign.furthestUnlockedTech : TechnologyAge.None;
                                bool unlocked = quarry ? tech >= TechnologyAge.Stone : tech >= TechnologyAge.Iron;
                                site.NativeSprite = nativeIcons.Resolve(
                                    quarry ? UIMapIcon.MapIconType.Quarry : UIMapIcon.MapIconType.Mine,
                                    variant: unlocked ? 0 : 1, matchSelection: false);
                            }
                            break;
                        }
                        case "WallWreck": Add(obj, WallWreck, Track.Kingdom, new Reading(MiniCrack), 1, detailedOnly: true); break;
                    }
                    break;
            }
        }

        const float maxFarmFeatureDistance = 16f;
        foreach (var feature in farmFeatures)
        {
            Landmark nearest = null;
            float distance = float.PositiveInfinity;
            foreach (var farm in farms)
            {
                float candidate = Math.Abs(farm.X - feature.X);
                if (candidate <= maxFarmFeatureDistance && candidate < distance)
                {
                    distance = candidate;
                    nearest = farm;
                }
            }
            if (nearest != null) nearest.FarmFeatures |= feature.Flag;
            else Add(feature.Obj, IslandMapIcon.Farmhouse, Track.Wild, new Reading(feature.ReadingIcon), feature.Corner);
        }

        foreach (var shop in layer.GetComponentsInChildren<PayableShop>(false))
        {
            if (objects.ContainsKey(shop.gameObject.GetInstanceID())) continue;
            var shopTag = shop.GetComponent<ShopTag>();
            int type = shopTag != null ? (int)shopTag.type : -1;
            var icon = ShopIcon(type < (int)PayableShop.ShopType.Total ? type : -1, shop.gameObject.tag);
            Add(shop.gameObject, icon, Track.Kingdom,
                new Reading(MiniToolBox, ReadingStyle.Slots, ReadShopStock(shop), Math.Max(shop.maxItems, 0)));
        }
        foreach (var forge in layer.GetComponentsInChildren<HephaestusForge>(false))
            Add(forge.gameObject, IslandMapIcon.HephaestusForge, Track.Kingdom);
        foreach (var chest in layer.GetComponentsInChildren<Chest>(false))
        {
            bool gems = (int)chest.currencyType == 1;
            bool opened = chest._wasTriggered || chest.currencyAmount <= 0;
            Add(chest.gameObject, gems ? ChestGem : ChestCoin, Track.Wild,
                opened ? new Reading(MiniCheck) : Number(gems ? MiniGem : MiniCoin, chest.currencyAmount), opened ? 7 : -1);
        }
        foreach (var chest in layer.GetComponentsInChildren<PayableGemChest>(false))
            Add(chest.gameObject, ChestGem, Track.Kingdom, Number(MiniGem, chest.gemsStored));
        foreach (var statue in layer.GetComponentsInChildren<Statue>(false))
        {
            IslandMapIcon icon = (int)statue.deity switch
            {
                0 => StatueArcher, 1 => StatueWorker, 2 => StatueKnight, 3 => StatueFarmer, _ => StatueSpecial
            };
            bool active = (int)statue.deityStatus == 2;
            var pin = Add(statue.gameObject, icon, Track.Wild, new Reading(active ? MiniCheck : MiniLock), active ? 4 : 7);
            if (pin != null)
                pin.NativeSprite = nativeIcons.Resolve(UIMapIcon.MapIconType.Statue, (int)statue.deity, active ? 0 : 1);
        }
        foreach (var unlock in layer.GetComponentsInChildren<UnlockNewRulerStatue>(false))
        {
            int ruler = (int)unlock.rulerToUnlock;
            var lockState = NetworkBigBoss.HasWorldAuth
                ? (campaign != null && ruler is > 0 and < 32
                    ? campaign.GetRulerStatus(unlock.rulerToUnlock).lockState
                    : Player.LockState.Locked)
                : (campaign != null && campaign.currentReign.rulerStatuses is { } statuses && ruler >= 0 && ruler < statuses.Length
                    ? statuses[ruler].lockState
                    : Player.LockState.Locked);
            bool unlocked = (int)unlock.status == 3 || lockState == Player.LockState.Unlocked;
            var pin = Add(unlock.gameObject, UnlockRuler, Track.Wild, new Reading(unlocked ? MiniCheck : MiniLock));
            if (pin != null)
                pin.NativeSprite = nativeIcons.Resolve(UIMapIcon.MapIconType.Ruler, ruler, unlocked ? 0 : 1);
        }

        foreach (var teleporter in layer.GetComponentsInChildren<PayableTeleporter>(false))
        {
            bool active = teleporter.gotRift || teleporter.linkedTo != null;
            Add(teleporter.gameObject, PortalTeleporter, Track.Wild,
                new Reading(active ? MiniCheck : MiniLock), active ? 6 : -1);
        }
        if (kingdom.AllPortals is { } portals)
            foreach (var portal in portals)
            {
                if (portal == null) continue;
                int state = (int)portal.state;
                bool cliff = (int)portal.type == 1;
                bool destroyed = state == 5;
                bool ruins = cliff ? state is 2 or 3 : state is 2 or 3 or 5;
                var icon = (int)portal.type switch
                {
                    1 => destroyed ? PortalSealed : PortalCliff,
                    2 => ruins ? PortalRuins : PortalDock,
                    _ => ruins ? PortalRuins : PortalPurple
                };
                var reading = cliff && destroyed ? MiniCheck : ruins ? MiniCrack : MiniPortalEye;
                int corner = state == 3 ? 0 : cliff && destroyed ? 4 : ruins ? 7 : 5;
                var pin = Add(portal.gameObject, icon, Track.Wild, new Reading(reading), corner);
                if (pin != null && cliff)
                    pin.NativeSprite = nativeIcons.Resolve(UIMapIcon.MapIconType.Cave, variant: destroyed ? 0 : 1, matchSelection: false);
            }

        foreach (var house in layer.GetComponentsInChildren<CitizenHousePayable>(false))
            Add(house.gameObject, CitizenHouse, Track.Wild, Number(MiniPerson, house._numberOfAvailableCitizens));
        foreach (var steed in layer.GetComponentsInChildren<SteedSpawn>(false))
        {
            bool spawned = steed.HasSpawned;
            var pin = Add(steed.gameObject, IslandMapIcon.SteedSpawn, Track.Wild, new Reading(spawned ? MiniCheck : MiniLock));
            if (pin != null && steed.steeds is { Length: > 0 } steeds && steeds[0] != null)
                pin.NativeSprite = nativeIcons.Resolve(UIMapIcon.MapIconType.Steed, (int)steeds[0].steedType, spawned ? 0 : 1);
        }
        foreach (var merchant in layer.GetComponentsInChildren<MerchantSpawner>(false))
            Add(merchant.gameObject, IslandMapIcon.Merchant, Track.Wild, new Reading(MiniCoin));
        foreach (var cage in layer.GetComponentsInChildren<DogSpawn>(false))
        {
            var pin = Add(cage.gameObject, DogCage, Track.Wild);
            if (pin != null)
            {
                bool rescued = campaign?.currentReign != null && (int)campaign.currentReign.dogStatus.position != 0;
                pin.NativeSprite = nativeIcons.Resolve(UIMapIcon.MapIconType.Dog, variant: rescued ? 0 : 1, matchSelection: false);
            }
        }

        Add(kingdom.wreckPlaceholder?.gameObject, BoatWreck, Track.Wild);
        Add(kingdom.boatSailPosition?.gameObject, BoatWharf, Track.Wild);
        Add(kingdom.boat?.gameObject, BoatReady, Track.Wild,
            new Reading(kingdom.boat != null && (int)kingdom.boat.state != 0 ? MiniCheck : MiniArrow));
        var lighthousePin = Add(kingdom.lighthouse?.gameObject, IslandMapIcon.Lighthouse, Track.Wild);
        if (lighthousePin != null && kingdom.lighthouse != null)
            lighthousePin.NativeSprite = nativeIcons.Resolve(UIMapIcon.MapIconType.LighthouseTech,
                variant: Math.Max(0, (int)kingdom.lighthouse.techAge), matchSelection: false);

        foreach (var build in builds)
        {
            if (build == null || !build.NeedsMoreWork || build._buildPoints <= 0) continue;
            if (!objects.TryGetValue(build.gameObject.GetInstanceID(), out var pin))
                pin = Add(build.gameObject, Construction, Track.Kingdom);
            if (pin == null) continue;
            pin.Progress = Math.Clamp(build._currentBuildPoints / build._buildPoints, 0f, 1f);
            pin.Corner = 0;
        }

        int biome = BiomeHolder.Inst?.BiomeIndex ?? 0;
        var island = FrameWorldContext.TryGetSave(out var save) ? save.Stamp.Island : IntPtr.Zero;
        return new IslandMapSnapshot(world, layer, managers.game.currentLand, biome, island,
            minimum, campfire, maximum, safeLeft, safeRight, pins, forests, localPlayerX);
    }

    private sealed class NativeIcons
    {
        private readonly Dictionary<(UIMapIcon.MapIconType Type, int Selection, int Variant), Sprite> _sprites = new();
        private readonly Dictionary<(UIMapIcon.MapIconType Type, int Variant), Sprite> _byType = new();

        internal NativeIcons(int land)
        {
            try
            {
                var prefabs = CampaignData.Inst?.mapLandPrefabs;
                if (prefabs == null) return;
                if (land >= 0 && land < prefabs.Length) Harvest(prefabs[land]);
                for (int i = 0; i < prefabs.Length; i++)
                    if (i != land) Harvest(prefabs[i]);
            }
            catch (Exception) { } // Native campaign art is optional.
        }

        private void Harvest(GameObject prefab)
        {
            if (prefab == null) return;
            foreach (var icon in prefab.GetComponentsInChildren<UIMapIcon>(true)) Add(icon);
            foreach (var host in prefab.GetComponentsInChildren<UIDynamicMapIcon>(true))
                if (host != null && host._mapIcons is { } catalog)
                    foreach (var icon in catalog) Add(icon);
        }

        private void Add(UIMapIcon icon)
        {
            if (icon == null) return;
            var sprites = icon.sprites;
            int count = sprites?.Length ?? 0;
            for (int i = 0; i < Math.Max(1, count); i++)
            {
                var sprite = ReadSprite(icon, i);
                if (sprite == null) continue;
                _sprites.TryAdd((icon.iconType, icon.typeSelection, i), sprite);
                _byType.TryAdd((icon.iconType, i), sprite);
            }
        }

        internal Sprite Resolve(UIMapIcon.MapIconType type, int selection = 0, int variant = 0, bool matchSelection = true)
        {
            if (matchSelection)
            {
                var key = (type, selection, variant);
                if (_sprites.TryGetValue(key, out var sprite)) return sprite;
                try { sprite = ReadSprite(MapIconSources.ResolveNativeOnly((int)type, selection), variant); }
                catch (Exception) { } // The atlas covers an absent or unusable native sprite.
                _sprites[key] = sprite;
                return sprite;
            }
            var typeKey = (type, variant);
            if (_byType.TryGetValue(typeKey, out var byType)) return byType;
            try { byType = ReadSprite(MapIconSources.ResolveNativeByTypeOnly((int)type), variant); }
            catch (Exception) { } // The atlas covers an absent or unusable native sprite.
            _byType[typeKey] = byType;
            return byType;
        }

        private static Sprite ReadSprite(UIMapIcon icon, int variant)
        {
            if (icon == null) return null;
            var sprites = icon.sprites;
            var candidate = sprites != null && sprites.Length != 0
                ? sprites[Math.Min(variant, sprites.Length - 1)] : icon.icon?.sprite;
            if (candidate == null) return null;
            var sprite = BiomeData.GetAssetSwap(candidate);
            return sprite != null && (sprite.name.StartsWith("map_icon_", StringComparison.OrdinalIgnoreCase)
                || sprite.name.StartsWith("icon_", StringComparison.OrdinalIgnoreCase)) ? sprite : null;
        }
    }

#if IL2CPP
    private static Il2CppReferenceArray<T> CopyRoster<T>(Il2CppSystem.Collections.Generic.ICollection<T> roster) where T : Component
    {
        var copy = new Il2CppReferenceArray<T>(roster.Count);
        if (copy.Length != 0) roster.CopyTo(copy, 0);
        return copy;
    }
#else
    private static ICollection<T> CopyRoster<T>(ICollection<T> roster) => roster;
#endif

    private static Reading Number(IslandMapIcon icon, int value) => new(icon, ReadingStyle.Number, Math.Max(0, value));

    private static IslandMapIcon TowerIcon(GameObject tower)
    {
        string name = tower.name;
        if (name.IndexOf("Berzerk", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Berserk", StringComparison.OrdinalIgnoreCase) >= 0) return TowerBerserker;
        if (tower.GetComponent<OilFireArcherTower>() != null) return OilFireTower;
        if (tower.GetComponent<FireTower>() != null) return TowerFire;
        if (tower.GetComponent<Ballista>() != null) return TowerBallista;
        if (tower.GetComponent<Baker>() != null) return TowerBakery;
        return tower.GetComponent<TowerKnight>() != null ? IslandMapIcon.TowerKnight : TowerNormal;
    }

    private static IslandMapIcon ShopIcon(int type, string tag)
    {
        // Some upgrades and fixed sites never register with ShopPlanner. Their
        // native tags identify the same shop types without reading tail enum names.
        return type switch
        {
            0 => ShopBow, 1 => ShopHammer, 2 => ShopScythe, 3 or 6 => ShopWorkshop,
            4 or 9 or 10 => ShopPike, 5 => ShopForge, 7 or 8 => ShopNinja, 11 or 14 => ShopChange,
            12 or 13 => ShopShield, 15 => ShopArtisan, 16 => ShopJavelin,
            _ => ShopIconForTag(tag)
        };
    }

    private static IslandMapIcon ShopIconForTag(string tag)
        => tag switch
        {
            "ShopBow" => ShopBow, "ShopHammer" => ShopHammer, "ShopScythe" => ShopScythe,
            "LeftWorkshop" or "RightWorkshop" => ShopWorkshop,
            "ShopPike" or "ShopPikeLeft" or "ShopPikeRight" => ShopPike,
            "ShopForge" => ShopForge, "ShopNinjaLeft" or "ShopNinjaRight" => ShopNinja,
            "LeftShieldShop" or "RightShieldShop" => ShopShield,
            "ShopChangeRuler" or "ChangeItemShop" => ShopChange,
            "ShopArtisan" => ShopArtisan, "ShopJavelin" => ShopJavelin,
            _ => ShopWorkshop
        };

    private static int ReadShopStock(PayableShop shop)
    {
        // GetItemCount and GetItems can clear entries. Read the actual slots without
        // invoking either method, including while the native menu owns the pause.
        int count = 0;
        if (shop._items is { } items)
            foreach (var item in items)
                if (item != null && !item.pickedUp && item.gameObject.activeInHierarchy
                    && Math.Abs(item.transform.position.x - shop.transform.position.x) <= 3f) count++;
        return count;
    }

    private static int ReadMusketeerStock()
    {
        int mask = 0;
        if (MusketeerIdentity.Current is { } island)
            foreach (var career in island.Careers)
                if (career?.Kind == MusketeerCareer.KindGun && MusketeerShopRules.ValidSlot(career.StockSlot)
                    && MusketeerIdentity.StockClaimProven(career)) mask |= 1 << career.StockSlot;
        return (mask & 1) + ((mask >> 1) & 1) + ((mask >> 2) & 1);
    }
}
#endif

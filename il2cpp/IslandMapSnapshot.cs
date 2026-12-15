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
    internal enum Badge { Friendly, Defense, Economy, Building, Neutral, Danger, Teleporter, Empty, Hover, Special }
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
        internal Badge Badge;
        internal int Corner = -1, FarmFeatures;
        internal Reading? First, Second;
        internal float Progress = -1f;
    }

    internal readonly World World;
    internal readonly Transform Layer;
    internal readonly int Land, Biome;
    internal readonly IntPtr IslandIdentity;
    internal readonly float Minimum, Campfire, Maximum, SafeLeft, SafeRight;
    internal readonly List<Landmark> Landmarks;

    private IslandMapSnapshot(World world, Transform layer, int land, int biome, IntPtr islandIdentity,
        float minimum, float campfire, float maximum, float safeLeft, float safeRight, List<Landmark> landmarks)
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
    }

    internal static IslandMapSnapshot Capture(Managers managers)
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
        var objects = new Dictionary<int, Landmark>();
        var farms = new List<Landmark>();
        var farmFeatures = new List<(float X, int Flag)>();
        var farmerCounts = new Dictionary<int, int>();
        var builds = layer.GetComponentsInChildren<ConstructionBuildingComponent>(false);
        float safeLeft = campfire, safeRight = campfire;

        // Installation and Mono builds share the same active-layer source. Record
        // each scene object once even if it also appears in a native registry.
        Landmark Add(GameObject obj, IslandMapIcon icon, Track track, Badge badge, Reading? first = null,
            int corner = -1, Reading? second = null)
        {
            if (obj == null || !obj.activeInHierarchy) return null;
            int id = obj.GetInstanceID();
            if (objects.ContainsKey(id)) return null;
            float x = obj.transform.position.x;
            if (!float.IsFinite(x)) return null;
            var pin = new Landmark { X = x, Icon = icon, Track = track, Badge = badge, First = first, Second = second, Corner = corner };
            objects.Add(id, pin);
            pins.Add(pin);
            return pin;
        }

        var castle = kingdom.castle;
        if (castle != null && kingdom.castleBuilt)
            Add(castle.gameObject, IslandMapIcon.Castle, Track.Kingdom, Badge.Friendly, Number(MiniTowerRoof, (int)castle.level + 1));
        else
            pins.Add(new Landmark { X = campfire, Icon = IslandMapIcon.Campfire, Track = Track.Kingdom, Badge = Badge.Friendly });

        AddCrown(kingdom.GetPlayer(0), kingdom.droppedP1Crown, CrownP1);
        AddCrown(kingdom.GetPlayer(1), kingdom.droppedP2Crown, CrownP2);

        void AddCrown(Player player, Crown dropped, IslandMapIcon icon)
        {
            if (player != null && player.hasCrown)
                Add(player.gameObject, icon, Track.Crown, Badge.Friendly);
            else if (dropped != null)
                Add(dropped.gameObject, icon, Track.Crown, Badge.Neutral, new Reading(MiniCrack), 5);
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
                IslandMapIcon icon = (int)wall.wallEraLevel switch { 3 => WallIron, 2 => WallStone, _ => WallWood };
                var pin = Add(wall.gameObject, wall.isHornUpgrade ? HornUpgrade : icon, Track.Kingdom, Badge.Defense,
                    Number(MiniShield, wall.level), damaged ? 1 : -1,
                    !building && total > 0 ? new Reading(MiniCrack, ReadingStyle.Damage, hp, total) : null);
                if (pin == null || !wall.isIntact) continue;
                safeLeft = Math.Min(safeLeft, pin.X);
                safeRight = Math.Max(safeRight, pin.X);
            }

        if (kingdom.Towers is { } towers)
            foreach (var tower in CopyRoster(towers))
                if (tower != null)
                    Add(tower.gameObject, TowerIcon(tower.gameObject), Track.Kingdom, Badge.Defense, Number(MiniTowerRoof, tower.level));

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
                    Add(obj, TowerIcon(obj), Track.Kingdom, Badge.Defense);
            }
        }

        if (kingdom.BeggarCamps is { } camps)
            foreach (var camp in camps)
            {
                if (camp == null) continue;
                int count = 0;
                if (camp._beggars is { } beggars)
                    foreach (var beggar in beggars)
                        if (beggar != null && beggar.gameObject.activeInHierarchy) count++;
                Add(camp.gameObject, IslandMapIcon.BeggarCamp, Track.Wild, Badge.Neutral, Number(MiniPerson, count), 8 + Math.Min(9, count));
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
            var pin = Add(farm.gameObject, IslandMapIcon.Farmhouse, Track.Kingdom, Badge.Economy, Number(MiniPerson, count),
                second: Number(MiniWheat, farm.farmlands?.Count ?? 0));
            if (pin != null) farms.Add(pin);
        }

        foreach (var cabin in layer.GetComponentsInChildren<Cabin>(false))
        {
            string name = cabin.gameObject.name;
            int type = (int)cabin.hermitType;
            bool demolisher = (type == 7 && type < (int)Hermit.HermitType.Total)
                || name.StartsWith("KEM_EgyptDemolisherCabin", StringComparison.Ordinal);
            var icon = name.StartsWith("KEM_NorseBerserkerCabin", StringComparison.Ordinal) ? HermitBerserker
                : demolisher ? HermitDemolisher : HermitNative;
            Add(cabin.gameObject, icon, Track.Wild, Badge.Neutral, new Reading(MiniPerson));
        }

        // Mod-owned GameObjects have precedence over any native payable on the same root.
        foreach (var node in layer.GetComponentsInChildren<Transform>(false))
        {
            var obj = node.gameObject;
            string name = obj.name;
            if (name.EndsWith("(Clone)", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 7);
            switch (name)
            {
                case "KEM_HeroShop": Add(obj, ShopHero, Track.Kingdom, Badge.Special); break;
                case "KEM_MusketeerShop":
                    Add(obj, ShopMusketeer, Track.Kingdom, Badge.Special,
                        new Reading(MiniToolBox, ReadingStyle.Slots, ReadMusketeerStock(), MusketeerShopRules.RackCapacity));
                    break;
                case "KEM_HeavyShieldShop": Add(obj, ShopHeavyShield, Track.Kingdom, Badge.Special); break;
                case "KEM_CoinCourierShop": Add(obj, ShopCoinCourier, Track.Kingdom, Badge.Economy); break;
                case "KEM_FarmMailbox": Add(obj, FarmMailbox, Track.Kingdom, Badge.Economy); break;
                case "KEM_ZhugeCottage":
                    Add(obj, ZhugeCottage, Track.Wild, Badge.Special, new Reading(MiniPerson, ReadingStyle.Slots, ZhugeRuntime.MapVisitCount, 3));
                    break;
                case "KEM_ZhugeAltar":
                {
                    bool eastWind = ZhugeEastWindRuntime.EastWindActive;
                    Add(obj, ZhugeAltar, Track.Kingdom, Badge.Special,
                        new Reading(MiniEastWind), eastWind ? 4 : -1, new Reading(eastWind ? MiniCheck : MiniLock));
                    break;
                }
                case "KEM_ZhugeMuNiu":
                    Add(obj, IslandMapIcon.Farmhouse, Track.Kingdom, Badge.Economy, new Reading(MiniOx), 2);
                    farmFeatures.Add((node.position.x, 1));
                    break;
                case "KEM_FarmPasture":
                    Add(obj, IslandMapIcon.Farmhouse, Track.Kingdom, Badge.Economy, new Reading(MiniPasture), 3);
                    farmFeatures.Add((node.position.x, 2));
                    break;
                case "KEM_PalaceVisibleEntry":
                case "PalaceVisibleEntry":
                    Add(obj, PalaceEntrance, Track.Kingdom, Badge.Special);
                    break;
                default:
                    string tag = name is "Quarry" or "IronMine" or "WallWreck" ? name : obj.tag;
                    switch (tag)
                    {
                        case "Quarry": Add(obj, Quarry, Track.Wild, Badge.Neutral); break;
                        case "IronMine": Add(obj, IronMine, Track.Wild, Badge.Neutral); break;
                        case "WallWreck": Add(obj, WallWreck, Track.Kingdom, Badge.Empty, new Reading(MiniCrack), 1); break;
                    }
                    break;
            }
        }

        foreach (var feature in farmFeatures)
        {
            Landmark nearest = null;
            float distance = float.PositiveInfinity;
            foreach (var farm in farms)
            {
                float candidate = Math.Abs(farm.X - feature.X);
                if (candidate >= distance) continue;
                distance = candidate;
                nearest = farm;
            }
            if (nearest != null) nearest.FarmFeatures |= feature.Flag;
        }

        foreach (var shop in layer.GetComponentsInChildren<PayableShop>(false))
        {
            if (objects.ContainsKey(shop.gameObject.GetInstanceID())) continue;
            var shopTag = shop.GetComponent<ShopTag>();
            int type = shopTag != null ? (int)shopTag.type : -1;
            var icon = ShopIcon(type < (int)PayableShop.ShopType.Total ? type : -1, shop.gameObject.tag);
            Add(shop.gameObject, icon, Track.Kingdom, Badge.Economy,
                new Reading(MiniToolBox, ReadingStyle.Slots, ReadShopStock(shop), Math.Max(shop.maxItems, 0)));
        }
        foreach (var forge in layer.GetComponentsInChildren<HephaestusForge>(false))
            Add(forge.gameObject, IslandMapIcon.HephaestusForge, Track.Kingdom, Badge.Special);
        foreach (var chest in layer.GetComponentsInChildren<Chest>(false))
        {
            bool gems = (int)chest.currencyType == 1;
            bool opened = chest._wasTriggered || chest.currencyAmount <= 0;
            Add(chest.gameObject, gems ? ChestGem : ChestCoin, Track.Wild, opened ? Badge.Empty : Badge.Neutral,
                opened ? new Reading(MiniCheck) : Number(gems ? MiniGem : MiniCoin, chest.currencyAmount), opened ? 7 : -1);
        }
        foreach (var chest in layer.GetComponentsInChildren<PayableGemChest>(false))
            Add(chest.gameObject, ChestGem, Track.Kingdom, Badge.Friendly, Number(MiniGem, chest.gemsStored));
        foreach (var statue in layer.GetComponentsInChildren<Statue>(false))
        {
            IslandMapIcon icon = (int)statue.deity switch
            {
                0 => StatueArcher, 1 => StatueWorker, 2 => StatueKnight, 3 => StatueFarmer, _ => StatueSpecial
            };
            bool active = (int)statue.deityStatus == 2;
            Add(statue.gameObject, icon, Track.Wild, Badge.Neutral, new Reading(active ? MiniCheck : MiniLock), active ? 4 : 7);
        }
        foreach (var unlock in layer.GetComponentsInChildren<UnlockNewRulerStatue>(false))
        {
            bool locked = (int)unlock.status < 2;
            Add(unlock.gameObject, UnlockRuler, Track.Wild, Badge.Special, new Reading(locked ? MiniLock : MiniCheck));
        }

        foreach (var teleporter in layer.GetComponentsInChildren<PayableTeleporter>(false))
        {
            bool active = teleporter.gotRift || teleporter.linkedTo != null;
            Add(teleporter.gameObject, PortalTeleporter, Track.Wild, active ? Badge.Teleporter : Badge.Neutral,
                new Reading(active ? MiniCheck : MiniLock), active ? 6 : -1);
        }
        if (kingdom.AllPortals is { } portals)
            foreach (var portal in portals)
            {
                if (portal == null) continue;
                int state = (int)portal.state;
                bool ruins = state is 2 or 3 or 5;
                var icon = (int)portal.type switch
                {
                    1 => state is 4 or 5 ? PortalSealed : PortalCliff,
                    2 => ruins ? PortalRuins : PortalDock,
                    _ => ruins ? PortalRuins : PortalPurple
                };
                Add(portal.gameObject, icon, Track.Wild, state == 3 ? Badge.Building : ruins || state == 4 ? Badge.Empty : Badge.Danger,
                    new Reading(ruins ? MiniCrack : state == 4 ? MiniCheck : MiniPortalEye), state == 3 ? 0 : ruins ? 7 : 5);
            }

        foreach (var house in layer.GetComponentsInChildren<CitizenHousePayable>(false))
            Add(house.gameObject, CitizenHouse, Track.Wild, Badge.Neutral, Number(MiniPerson, house._numberOfAvailableCitizens));
        foreach (var steed in layer.GetComponentsInChildren<SteedSpawn>(false))
            Add(steed.gameObject, IslandMapIcon.SteedSpawn, Track.Wild, Badge.Neutral, new Reading(steed.HasSpawned ? MiniCheck : MiniLock));
        foreach (var merchant in layer.GetComponentsInChildren<MerchantSpawner>(false))
            Add(merchant.gameObject, IslandMapIcon.Merchant, Track.Wild, Badge.Neutral, new Reading(MiniCoin));
        foreach (var cage in layer.GetComponentsInChildren<DogSpawn>(false))
            Add(cage.gameObject, DogCage, Track.Wild, Badge.Neutral);

        Add(kingdom.wreckPlaceholder?.gameObject, BoatWreck, Track.Wild, Badge.Empty);
        Add(kingdom.boatSailPosition?.gameObject, BoatWharf, Track.Wild, Badge.Neutral);
        Add(kingdom.boat?.gameObject, BoatReady, Track.Wild, Badge.Neutral,
            new Reading(kingdom.boat != null && (int)kingdom.boat.state != 0 ? MiniCheck : MiniArrow));
        Add(kingdom.lighthouse?.gameObject, IslandMapIcon.Lighthouse, Track.Wild, Badge.Neutral);

        foreach (var build in builds)
        {
            if (build == null || !build.NeedsMoreWork || build._buildPoints <= 0) continue;
            if (!objects.TryGetValue(build.gameObject.GetInstanceID(), out var pin))
                pin = Add(build.gameObject, Construction, Track.Kingdom, Badge.Building);
            if (pin == null) continue;
            pin.Progress = Math.Clamp(build._currentBuildPoints / build._buildPoints, 0f, 1f);
            pin.Corner = 0;
        }

        int biome = BiomeHolder.Inst?.BiomeIndex ?? 0;
        var island = FrameWorldContext.TryGetSave(out var save) ? save.Stamp.Island : IntPtr.Zero;
        return new IslandMapSnapshot(world, layer, managers.game.currentLand, biome, island,
            minimum, campfire, maximum, safeLeft, safeRight, pins);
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

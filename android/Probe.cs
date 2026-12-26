using System;
using MelonLoader;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
[assembly: MelonInfo(typeof(OhMyMods.AndroidProbe.Probe), "OhMyMods Android Probe", OhMyMods.AndroidProbe.ProbeBuildInfo.Version, "OhMyMods")]
namespace OhMyMods.AndroidProbe;
public sealed class Probe : MelonMod
{
 private static bool nativeDetoursInitialized;
 internal static volatile bool MelonActive;
 private bool setupAttempted;
#if KTC_GAME_248 || KTC_GAME_250
 private int fastReadObjState;
 private int fastReadCompState;
 private byte fastReadStateLogs;
#endif
 public override void OnInitializeMelon()
 {
  MobileDiagnostics.Initialize();
  KingdomEnhancedMod.HeavyShieldNativeKeyReader.BindMainThread();
  KingdomEnhancedMod.KingdomEnhancedPlugin.Initialize();
  KingdomEnhancedMod.ModConfig.Initialize();
  KingdomEnhancedMod.ModConfig.SetTargetFrameRateCallback(ApplyTargetFrameRate);
  ApplyTargetFrameRate(KingdomEnhancedMod.ModConfig.TargetFrameRate.Value);
  try { Il2Cpp.Wallet.InfiniteMoney = false; } catch { }
  KingdomEnhancedMod.RoleScaleRuntime.Initialize();
  KingdomEnhancedMod.GiantificationRuntime.Initialize();
  KingdomEnhancedMod.ModConfig.SetArtefactCallbacks(
#if KTC_GAME_248 || KTC_GAME_250
   static () => KingdomEnhancedMod.PatchDivine_AnubisFlail.OnSettingsChanged(null, EventArgs.Empty),
#else
   null,
#endif
   static () => KingdomEnhancedMod.PatchDivine_OtherArtefactCooldown.OnCooldownSettingsChanged(null, EventArgs.Empty));
  KingdomEnhancedMod.ModConfig.SetArtefactBoostCallback(
   static () => KingdomEnhancedMod.PatchDivine_ArtefactBoost.OnSettingsChanged(null, EventArgs.Empty));
  KingdomEnhancedMod.ModConfig.SetHermesHeadwearCallback(KingdomEnhancedMod.PatchDivine_HermesHeadwear.OnSettingsChanged);
  KingdomEnhancedMod.ModConfig.SetWorkerSpeedCallbacks(
   KingdomEnhancedMod.PatchRoles_WorkerSpeedCombat.RefreshAllWorkerSpeeds,
   KingdomEnhancedMod.PatchRoles_WorkerSpeedCombat.RefreshAllPeasantSpeeds);
  KingdomEnhancedMod.WorldEntityRegistry.Install();
  KingdomEnhancedMod.PatchEconomy_TaxCollection.Install();
  KingdomEnhancedMod.ZhugeRuntime.Install();
  KingdomEnhancedMod.CombatTargetLife.Initialize();
  try { KingdomEnhancedMod.SamuraiChoreoMotion.TryWarmDriverRegistration(); } catch (Exception) { }
  try { KingdomEnhancedMod.SamuraiDashVisuals.TryWarmDriverRegistration(); } catch (Exception) { }
  KingdomEnhancedMod.PatchArcher_Options.PrepareWindowObserver = KingdomEnhancedMod.HeroArcherVisuals.RecordPrepareWindow;
  KingdomEnhancedMod.WorldConfigProfiles.Initialize();
  KingdomEnhancedMod.EntityUpdateDispatch.Initialize(HarmonyInstance);
  KingdomEnhancedMod.ModConfig.SetLanDirectConnectCallback(AndroidLanDirectConnect.OnToggleChanged);
  AndroidLanDirectConnect.Install(HarmonyInstance);
  // Paid save/life protection stays installed independently of career toggles and panel visibility.
  // Resolve every exact owner before starting the first class processor; no assembly-wide PatchAll.
  var professionOwners = KingdomEnhancedMod.AndroidProfessionCombatHooks.ResolveOwners();
  foreach (var owner in professionOwners)
  {
   var patched = HarmonyInstance.CreateClassProcessor(owner.Owner).Patch();
   if (patched == null || patched.Count != owner.ExpectedTargets)
    throw new InvalidOperationException("Expected " + owner.ExpectedTargets + " targets for " + owner.Owner.FullName);
  }
  LoggerInstance.Msg("ANDROID_PROFESSION_COMBAT_REGISTERED owners="+professionOwners.Length+" sharedSource=true");
  if (!nativeDetoursInitialized)
  {
   nativeDetoursInitialized = true;
   KingdomEnhancedMod.NativeDetourHelper.ResolveTargets(
    KingdomEnhancedMod.EntityUpdateDispatch.MoverTarget, KingdomEnhancedMod.EntityUpdateDispatch.ArcherTarget,
    KingdomEnhancedMod.PatchCombatChaseGuard.ScannerTarget, KingdomEnhancedMod.PatchDivine_FriendlyTroll.ChargeTarget,
    KingdomEnhancedMod.PatchWorld_DuskSafeAutosave.CanSaveTarget);
   KingdomEnhancedMod.EntityUpdateDispatch.InstallNativeDetours();
   KingdomEnhancedMod.PatchCombatChaseGuard.InstallNativeDetours();
   KingdomEnhancedMod.PatchDivine_FriendlyTroll.InstallNativeDetours();
   KingdomEnhancedMod.PatchWorld_DuskSafeAutosave.InstallNativeDetours();
  }
  LoggerInstance.Msg("OHMYMODS_ANDROID_PROBE_LOADED version=" + ProbeBuildInfo.Version + " gameplay_features=optional_player_qol,hold_purchase,enemy_parameters,farm_cats,fast_build,steed_cooldown,boat_capacity,map_width,staff_base_cooldown,fast_forest_recede,deer_population,dense_thickets,night_departure,camp_population,pet_protection,combat_parameters,existing_role_scale,wall_engineers,world_layout,divine_parameters,economy_core,auto_restock,banner_rear_rows,fleet_boat,currency_bag,merchant_speed,gem_chest_bonus,farm_mailbox,auto_tax,coin_courier,friendly_troll,hermes_headwear,serpent_leash,grass_spread,defense_spacing,shieldwall_totem,ballista_bolt,special_tower_rebuild,wall_scatter_resume,musketeer_boarding,cross_biome_roles_shops,deadlands_powers,medieval_norse_powers,samurai_powers,cerberus_ghost_squads,cross_world_mounts,extension_island,mount_island,map_custom_icons,pet_dog_recall,static_bestfit_font,heavy_shield_banner,worker_shield_pickup,population_hud,sided_restock,entity_update_dispatch,heavy_shield_native_key,raw_native_detours,knight_style_panel,world_config_profiles,norse_berserker_hermit"
#if KTC_GAME_248 || KTC_GAME_250
   + ",egypt_javelin,egypt_knight_squad,egypt_demolisher_hermit,egypt_mount_islands"
#endif
#if KTC_GAME_248 && !KTC_GAME_250
   + ",map_land_unlock_245"
#endif
   + ",role_scale_panel,worker_speed_combat,catapult_barrel_relocate,purse_counter,barren_grass_reseed,greece_fire_hermit_cabin,greece_hermit_quota,dusk_safe_autosave"
  );
  LoggerInstance.Msg("ANDROID_REGISTRATION autoPatchDisabled="+MelonAssembly.HarmonyDontPatchAll);
  if(!MelonAssembly.HarmonyDontPatchAll)throw new InvalidOperationException("Android assembly must disable automatic patch scanning");
  var crownAwake=AccessTools.Method(typeof(Il2Cpp.CrownStealer),"Awake",Type.EmptyTypes)??throw new MissingMethodException("CrownStealer.Awake()");
  HarmonyInstance.Patch(crownAwake,prefix:new HarmonyMethod(typeof(KingdomEnhancedMod.PatchRoles_CrownStealer),"Awake_Prefix"));
  LogHookCounts(crownAwake);
  var knightRecruit=AccessTools.Method(typeof(Il2Cpp.Kingdom),"FetchArchersForJob",new[]{typeof(GameObject),typeof(int),typeof(float),typeof(Il2CppSystem.Func<float,bool>)})??throw new MissingMethodException("Kingdom.FetchArchersForJob(GameObject,int,float,Func<float,bool>)");
  var knightRecruitPrefix=new HarmonyMethod(typeof(KingdomEnhancedMod.PatchRoles_KnightRecruitRange.Kingdom_FetchArchersForJob_RecruitRange_Patch),"Prefix"){priority=HarmonyLib.Priority.High};
  HarmonyInstance.Patch(knightRecruit,prefix:knightRecruitPrefix);
  LogHookCounts(knightRecruit);
  LoggerInstance.Msg("ANDROID_COMBAT_PARAMETER_HOOKS_INSTALLED sharedSource=true crownAwakeOnly=true nativeRecruitment=true");
  // The saved choice is consumed only at load. UI changes apply on the next launch;
  // the existing GreekScaleScope Tick/LateUpdate remains the sole shared driver.
  if(KingdomEnhancedMod.ModConfig.RoleScaleEnabled.Value)
  {
   var roleTargets=new[]{
    (typeof(Il2Cpp.Ninja),"OnStyleSwap",new[]{typeof(int)},typeof(KingdomEnhancedMod.NinjaStyleScale_Patch),"OnStyleSwap_Postfix"),
    (typeof(Il2Cpp.Ninja),"SetAnimation",new[]{typeof(int)},typeof(KingdomEnhancedMod.NinjaStyleScale_Patch),"SetAnimation_Postfix"),
    (typeof(Il2Cpp.Ninja),"Persistent_IBehaviour_ApplyData",new[]{typeof(Il2CppSystem.Object)},typeof(KingdomEnhancedMod.NinjaStyleScale_Patch),"ApplyData_Postfix"),
    (typeof(Il2Cpp.Ninja),"DeserializeFromData",Type.EmptyTypes,typeof(KingdomEnhancedMod.NinjaStyleScale_Patch),"DeserializeFromData_Postfix"),
    (typeof(Il2Cpp.Banker),"OnEnable",Type.EmptyTypes,typeof(KingdomEnhancedMod.GreeceBankerScale_Patch),"OnEnable_Postfix"),
    (typeof(Il2Cpp.Hermit),"OnEnable",Type.EmptyTypes,typeof(KingdomEnhancedMod.HermitScale_Patch),"OnEnable_Postfix"),
    (typeof(Il2Cpp.Dog),"OnEnable",Type.EmptyTypes,typeof(KingdomEnhancedMod.DogScale_Patch),"OnEnable_Postfix")};
   foreach(var entry in roleTargets)
   {
    var target=AccessTools.Method(entry.Item1,entry.Item2,entry.Item3)??throw new MissingMethodException(entry.Item1.Name+"."+entry.Item2);
    HarmonyInstance.Patch(target,postfix:new HarmonyMethod(entry.Item4,entry.Item5));
    LogHookCounts(target);
   }
   // Private pooled Hermit.OnDestroy is deliberately not detoured; confirmed dead
   // identities are already removed by GreekScaleScope.Tick.
   LoggerInstance.Msg("ANDROID_ROLE_SCALE_HOOKS_INSTALLED sharedSource=true targets=7 nextLaunchOnly=true");
  }
  else LoggerInstance.Msg("ANDROID_ROLE_SCALE_HOOKS_DISABLED targets=0 nextLaunchOnly=true");
  var droppableEnable=AccessTools.Method(typeof(Il2Cpp.Droppable),"OnEnable",Type.EmptyTypes)??throw new MissingMethodException("Droppable.OnEnable()");
  var droppableDisable=AccessTools.Method(typeof(Il2Cpp.Droppable),"OnDisable",Type.EmptyTypes)??throw new MissingMethodException("Droppable.OnDisable()");
  var petProtection=typeof(KingdomEnhancedMod.AndroidPetProtectionHooks);
  HarmonyInstance.Patch(droppableEnable,postfix:new HarmonyMethod(petProtection,"OnEnablePostfix"));
  HarmonyInstance.Patch(droppableDisable,prefix:new HarmonyMethod(petProtection,"OnDisablePrefix"));
  LogHookCounts(droppableEnable);
  LogHookCounts(droppableDisable);
  LoggerInstance.Msg("ANDROID_PET_PROTECTION_HOOKS_INSTALLED sharedSource=true recovery=true enabled="+KingdomEnhancedMod.ModConfig.PetGuardEnabled.Value);
  var populationApply=AccessTools.Method(typeof(Il2Cpp.CampaignSaveData),"ApplyToScene",Type.EmptyTypes) ?? throw new MissingMethodException("CampaignSaveData.ApplyToScene()");
  HarmonyInstance.Patch(populationApply,postfix:new HarmonyMethod(typeof(KingdomEnhancedMod.PopulationPerformanceApplyPatch),"Postfix"));
  // This shared target is reported once after all its handlers are installed.
  // Keep every load/return boundary active when the real feature choice is OFF.
  var wallTargets=new[]{
   (typeof(Il2Cpp.IslandSaveData),"TryPopObjectsToScene",Type.EmptyTypes,typeof(KingdomEnhancedMod.WallEngineersPatches.LoadScopePatch),"Before",(string)null,"Finally",HarmonyLib.Priority.First),
   (typeof(Il2Cpp.CampaignSaveData),"ApplyToScene",Type.EmptyTypes,typeof(KingdomEnhancedMod.WallEngineersPatches.ApplyToScenePatch),(string)null,"After","Finally",HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Kingdom),"AddWorker",new[]{typeof(Il2Cpp.Worker)},typeof(KingdomEnhancedMod.WallEngineersPatches.AddWorkerPatch),(string)null,"After",(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Kingdom),"RemoveWorker",new[]{typeof(Il2Cpp.Worker)},typeof(KingdomEnhancedMod.WallEngineersPatches.RemoveWorkerPatch),(string)null,"After",(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Kingdom),"AddWall",new[]{typeof(Il2Cpp.Wall)},typeof(KingdomEnhancedMod.WallEngineersPatches.AddWallPatch),(string)null,"After",(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Kingdom),"DestroyWall",new[]{typeof(Il2Cpp.Wall)},typeof(KingdomEnhancedMod.WallEngineersPatches.DestroyWallPatch),(string)null,"After",(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Kingdom),"ReplaceWall",new[]{typeof(Il2Cpp.Wall)},typeof(KingdomEnhancedMod.WallEngineersPatches.ReplaceWallPatch),"Before","After",(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Wall),"OnDisable",Type.EmptyTypes,typeof(KingdomEnhancedMod.WallEngineersPatches.WallDisablePatch),"Before",(string)null,(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Wall),"HandleOnBecameUnSafe",Type.EmptyTypes,typeof(KingdomEnhancedMod.WallEngineersPatches.WallUnsafePatch),"Before",(string)null,(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Wall),"HandleOnReceiveDamage",new[]{typeof(int),typeof(GameObject),typeof(Il2Cpp.DamageSource)},typeof(KingdomEnhancedMod.WallEngineersPatches.WallDamagePatch),(string)null,"After",(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Kingdom),"OnDisable",Type.EmptyTypes,typeof(KingdomEnhancedMod.WallEngineersPatches.KingdomDisablePatch),"Before",(string)null,(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Worker),"ShouldFlee",Type.EmptyTypes,typeof(KingdomEnhancedMod.WallEngineersPatches.ShouldFleePatch),(string)null,"After",(string)null,HarmonyLib.Priority.Normal),
   (typeof(Il2Cpp.Worker),"OnDisable",Type.EmptyTypes,typeof(KingdomEnhancedMod.WallEngineersPatches.WorkerDisablePatch),(string)null,"After",(string)null,HarmonyLib.Priority.Normal)};
  foreach(var entry in wallTargets)
  {
   var target=AccessTools.Method(entry.Item1,entry.Item2,entry.Item3)??throw new MissingMethodException(entry.Item1.Name+"."+entry.Item2);
   var prefix=entry.Item5==null?null:new HarmonyMethod(entry.Item4,entry.Item5){priority=entry.Item8};
   HarmonyInstance.Patch(target,prefix:prefix,postfix:entry.Item6==null?null:new HarmonyMethod(entry.Item4,entry.Item6),finalizer:entry.Item7==null?null:new HarmonyMethod(entry.Item4,entry.Item7));
   LogHookCounts(target);
  }
  LoggerInstance.Msg("ANDROID_WALL_ENGINEER_HOOKS_INSTALLED sharedSource=true targets=13 addedUniqueTargets=12 hotToggle=true");
  var campAwake=AccessTools.Method(typeof(Il2Cpp.BeggarCamp),"Awake",Type.EmptyTypes) ?? throw new MissingMethodException("BeggarCamp.Awake()");
  var campPatch=typeof(KingdomEnhancedMod.BeggarCamp_Awake_Patch);
  HarmonyInstance.Patch(campAwake,prefix:new HarmonyMethod(campPatch,"Awake_Prefix"),postfix:new HarmonyMethod(campPatch,"Awake_Postfix"));
  LogHookCounts(campAwake);
  var campDestroy=AccessTools.Method(typeof(Il2Cpp.BeggarCamp),"OnDestroy",Type.EmptyTypes) ?? throw new MissingMethodException("BeggarCamp.OnDestroy()");
  HarmonyInstance.Patch(campDestroy,prefix:new HarmonyMethod(campPatch,"OnDestroy_Prefix"));
  LogHookCounts(campDestroy);
  var beggarEnable=AccessTools.Method(typeof(Il2Cpp.Beggar),"OnEnable",Type.EmptyTypes) ?? throw new MissingMethodException("Beggar.OnEnable()");
  var beggarDisable=AccessTools.Method(typeof(Il2Cpp.Beggar),"OnDisable",Type.EmptyTypes) ?? throw new MissingMethodException("Beggar.OnDisable()");
  var beggarLifecycle=typeof(KingdomEnhancedMod.Beggar_PopulationLifecycle_Patch);
  HarmonyInstance.Patch(beggarEnable,prefix:new HarmonyMethod(beggarLifecycle,"OnEnable_Prefix"));
  HarmonyInstance.Patch(beggarDisable,prefix:new HarmonyMethod(beggarLifecycle,"OnDisable_Prefix"));
  LogHookCounts(beggarEnable);
  LogHookCounts(beggarDisable);
  LoggerInstance.Msg("ANDROID_CAMP_POPULATION_HOOKS_INSTALLED sharedSource=true nativeSpawn=true");
  var touch = AccessTools.Method(typeof(Il2Cpp.InputHelper), "GetTouches")
    ?? throw new MissingMethodException("InputHelper.GetTouches");
  HarmonyInstance.Patch(touch, postfix: new HarmonyMethod(typeof(Probe), nameof(InputHelper_GetTouches_Postfix)));
  var playerTouch=AccessTools.Method(typeof(Il2Cpp.TouchPlayerHandler),"InputUpdate");
  HarmonyInstance.Patch(playerTouch,prefix:new HarmonyMethod(typeof(Probe),nameof(TouchPlayerHandler_InputUpdate_Prefix)));
  LoggerInstance.Msg("OHMYMODS_FLOAT_INPUT_GUARD_INSTALLED");
  foreach(string name in new[]{"AddCharacter","RemoveCharacter"})
  {
   var method=AccessTools.Method(typeof(Il2Cpp.Kingdom),name,new[]{typeof(Il2Cpp.Character)}) ?? throw new MissingMethodException(name);
   HarmonyInstance.Patch(method,postfix:new HarmonyMethod(typeof(MobilePopulation),nameof(MobilePopulation.RosterChanged)));
  }
  LoggerInstance.Msg("ANDROID_POPULATION_ROSTER_HOOKS_INSTALLED");
  var speedType=typeof(KingdomEnhancedMod.PatchWorld_Mover);
  var setSpeed=AccessTools.Method(typeof(Il2Cpp.Mover),nameof(Il2Cpp.Mover.SetSpeed),new[]{typeof(float)})
   ??throw new MissingMethodException("Mover.SetSpeed(float)");
  HarmonyInstance.Patch(setSpeed,prefix:new HarmonyMethod(speedType,nameof(KingdomEnhancedMod.PatchWorld_Mover.SetSpeed_Prefix)));
  LogHookCounts(setSpeed);
  var setSpeedDir=AccessTools.Method(typeof(Il2Cpp.Mover),nameof(Il2Cpp.Mover.SetSpeed),new[]{typeof(float),typeof(int)})
   ??throw new MissingMethodException("Mover.SetSpeed(float, int)");
  HarmonyInstance.Patch(setSpeedDir,prefix:new HarmonyMethod(speedType,nameof(KingdomEnhancedMod.PatchWorld_Mover.SetSpeedDir_Prefix)),
   finalizer:new HarmonyMethod(speedType,nameof(KingdomEnhancedMod.PatchWorld_Mover.SetSpeedDir_Finalizer)));
  LogHookCounts(setSpeedDir);
  // Register cooldown before stamina reports the final shared-target counts.
  var cooldownType=typeof(KingdomEnhancedMod.PatchRide_SteedCooldown);
  var cooldownTargets=new[]{
   (typeof(Il2Cpp.SteedAbility),"Activate","BasePrefix"),
   (typeof(Il2Cpp.BuffUnitsSteedAbility),"Activate","BuffPrefix"),
   (typeof(Il2Cpp.GlideMovementSteedAbility),"Activate","GlidePrefix"),
   (typeof(Il2Cpp.SpeedBoostSteedAbility),"Deactivate","SpeedPrefix")};
  foreach(var entry in cooldownTargets)
  {
   var target=AccessTools.Method(entry.Item1,entry.Item2,Type.EmptyTypes)??throw new MissingMethodException(entry.Item1.Name+"."+entry.Item2+"()");
   HarmonyInstance.Patch(target,prefix:new HarmonyMethod(cooldownType,entry.Item3),finalizer:new HarmonyMethod(cooldownType,"Finalizer"));
   // Base and Glide are reported once by the existing stamina registrations below.
   if(entry.Item1==typeof(Il2Cpp.BuffUnitsSteedAbility)||entry.Item1==typeof(Il2Cpp.SpeedBoostSteedAbility))LogHookCounts(target);
  }
  LoggerInstance.Msg("ANDROID_STEED_COOLDOWN_HOOKS_INSTALLED consumers=4 currentFieldRelative=true");
  var staffCooldownType=typeof(KingdomEnhancedMod.PatchDivine_StaffCooldown);
  var staffRoutine=AccessTools.Method(typeof(Il2Cpp.HermesStaff._StartAbilityRoutine_d__17),"MoveNext",Type.EmptyTypes)??throw new MissingMethodException("HermesStaff._StartAbilityRoutine_d__17.MoveNext()");
  var staffCanCancel=AccessTools.Method(typeof(Il2Cpp.ItemOfPower),"CanCancel",Type.EmptyTypes)??throw new MissingMethodException("ItemOfPower.CanCancel()");
  HarmonyInstance.Patch(staffRoutine,prefix:new HarmonyMethod(staffCooldownType,"RoutinePrefix"),finalizer:new HarmonyMethod(staffCooldownType,"Finalizer"));
  HarmonyInstance.Patch(staffCanCancel,prefix:new HarmonyMethod(staffCooldownType,"CanCancelPrefix"),finalizer:new HarmonyMethod(staffCooldownType,"Finalizer"));
  LogHookCounts(staffCanCancel);
  LoggerInstance.Msg("ANDROID_STAFF_BASE_COOLDOWN_HOOKS_INSTALLED consumers=2 currentFieldRelative=true additiveTimeNative=true");
  if(KingdomEnhancedMod.ModConfig.DivineParametersEnabled.Value)
  {
   var divineStaff=typeof(KingdomEnhancedMod.PatchDivine_HermesStaff);
   HarmonyInstance.Patch(staffRoutine,prefix:new HarmonyMethod(divineStaff,"RoutinePrefix"),finalizer:new HarmonyMethod(divineStaff,"Finalizer"));
   var revert=AccessTools.Method(typeof(Il2Cpp.FriendlyTroll),"ShouldRevertToTroll",Type.EmptyTypes)??throw new MissingMethodException("FriendlyTroll.ShouldRevertToTroll()");
   HarmonyInstance.Patch(revert,prefix:new HarmonyMethod(divineStaff,"FriendlyTroll_ShouldRevertToTroll_Prefix"));
   var affected=AccessTools.Method(typeof(Il2Cpp.ArtemisArrow),"DamageAffectedEnemies",new[]{typeof(GameObject)})??throw new MissingMethodException("ArtemisArrow.DamageAffectedEnemies(GameObject)");
   var divineArrow=typeof(KingdomEnhancedMod.PatchDivine_Artemis);
   HarmonyInstance.Patch(affected,prefix:new HarmonyMethod(divineArrow,"DamageAffectedEnemies_Prefix"),finalizer:new HarmonyMethod(divineArrow,"Finalizer"));
   LogHookCounts(revert);
   LogHookCounts(affected);
   LoggerInstance.Msg("ANDROID_DIVINE_PARAMETERS_HOOKS_INSTALLED targets=3 addedUniqueTargets=2 fieldBorrow=true cooldownOwnerUnchanged=true");
  }
  else LoggerInstance.Msg("ANDROID_DIVINE_PARAMETERS_HOOKS_DISABLED targets=0");
  // One final count after both independent field borrowers on the shared target.
  LogHookCounts(staffRoutine);
  PatchStamina(typeof(Il2Cpp.Player),"UpdateActionState",typeof(KingdomEnhancedMod.PatchRide_InfiniteStamina),"UpdateActionState_Prefix","UpdateActionState_Postfix","UpdateActionState_Finalizer");
  PatchStamina(typeof(Il2Cpp.SteedAbility),"Activate",typeof(KingdomEnhancedMod.PatchRide_InfiniteStaminaAbility),"Prefix","Postfix");
  PatchStamina(typeof(Il2Cpp.GlideMovementSteedAbility),"Activate",typeof(KingdomEnhancedMod.PatchRide_InfiniteStaminaGlide),"Prefix","Postfix");
  PatchStamina(typeof(Il2Cpp.RunningAttackSteedAbility),"OnPushedObjects",typeof(KingdomEnhancedMod.PatchRide_InfiniteStaminaRunningAttack),"Prefix","Postfix");
  LoggerInstance.Msg($"ANDROID_PLAYER_QOL_HOOKS_INSTALLED speed={KingdomEnhancedMod.ModConfig.SpeedMultiplier.Value} stamina={KingdomEnhancedMod.ModConfig.InfiniteSteedStamina.Value}");
  var payState=AccessTools.Method(typeof(Il2Cpp.Player),"UpdatePayState",new[]{typeof(bool),typeof(bool),typeof(bool)})??throw new MissingMethodException("Player.UpdatePayState(bool,bool,bool)");
  var holdType=typeof(KingdomEnhancedMod.PatchPlayer_HoldPurchase);
  HarmonyInstance.Patch(payState,prefix:new HarmonyMethod(holdType,"UpdatePayState_Prefix"),postfix:new HarmonyMethod(holdType,"UpdatePayState_Postfix"),finalizer:new HarmonyMethod(holdType,"UpdatePayState_Finalizer"));
  var performPay=AccessTools.Method(typeof(Il2Cpp.Payable),"PerformPay",Type.EmptyTypes)??throw new MissingMethodException("Payable.PerformPay()");
  HarmonyInstance.Patch(performPay,postfix:new HarmonyMethod(holdType,"PerformPay_Postfix"));
  LogHookCounts(payState);
  LogHookCounts(performPay);
  LoggerInstance.Msg("ANDROID_HOLD_PURCHASE_HOOKS_INSTALLED enabled="+KingdomEnhancedMod.ModConfig.HoldPurchaseEnabled.Value+" sharedSource=true");
  var enemyPatchType=typeof(KingdomEnhancedMod.PatchWorld_EnemyManager);
  var addEnemies=AccessTools.Method(typeof(Il2Cpp.EnemyManager),"AddEnemies",new[]{typeof(Il2Cpp.EnemyType),typeof(AnimationCurve),typeof(int),typeof(float),typeof(Il2CppSystem.Collections.Generic.List<Il2Cpp.EnemyBlueprint>),typeof(string).MakeByRefType()})??throw new MissingMethodException("EnemyManager.AddEnemies(EnemyType,AnimationCurve,int,float,List<EnemyBlueprint>,ref string)");
  var getEnemies=AccessTools.Method(typeof(Il2Cpp.EnemyManager),"GetEnemies",new[]{typeof(Il2Cpp.Wave),typeof(int),typeof(int),typeof(int),typeof(bool)})??throw new MissingMethodException("EnemyManager.GetEnemies(Wave,int,int,int,bool)");
  HarmonyInstance.Patch(addEnemies,prefix:new HarmonyMethod(enemyPatchType,"AddEnemies_Prefix"));
  HarmonyInstance.Patch(getEnemies,prefix:new HarmonyMethod(enemyPatchType,"GetEnemies_Prefix"));
  LogHookCounts(addEnemies);
  LogHookCounts(getEnemies);
  LoggerInstance.Msg("ANDROID_ENEMY_PARAMETER_HOOKS_INSTALLED sharedSource=true");
  var initializeBuild=AccessTools.Method(typeof(Il2Cpp.ConstructionBuildingComponent),"InitializeBuild",Type.EmptyTypes)??throw new MissingMethodException("ConstructionBuildingComponent.InitializeBuild()");
  HarmonyInstance.Patch(initializeBuild,prefix:new HarmonyMethod(typeof(KingdomEnhancedMod.PatchWorld_Construction),nameof(KingdomEnhancedMod.PatchWorld_Construction.Prefix)));
  LogHookCounts(initializeBuild);
  LoggerInstance.Msg("ANDROID_FAST_BUILD_HOOK_INSTALLED sharedSource=true perInitializeBuildCall=true");
  var boatOnEnable=AccessTools.Method(typeof(Il2Cpp.Boat),"OnEnable",Type.EmptyTypes)??throw new MissingMethodException("Boat.OnEnable()");
  var boatPatchType=typeof(KingdomEnhancedMod.PatchWorld_BoatCapacity);
  HarmonyInstance.Patch(boatOnEnable,prefix:new HarmonyMethod(boatPatchType,"Prefix"),finalizer:new HarmonyMethod(boatPatchType,"Finalizer"));
  LogHookCounts(boatOnEnable);
  LoggerInstance.Msg("ANDROID_BOAT_CAPACITY_HOOK_INSTALLED sharedPolicy=true nativeSlotInitialization=true");
  var generateInternal=AccessTools.Method(typeof(Il2Cpp.Level),"GenerateInternal",new[]{typeof(Il2Cpp.LevelConfig),typeof(int)})??throw new MissingMethodException("Level.GenerateInternal(LevelConfig,int)");
  var mapPatchType=typeof(KingdomEnhancedMod.PatchWorld_Level);
  HarmonyInstance.Patch(generateInternal,prefix:new HarmonyMethod(mapPatchType,"Prefix"),postfix:new HarmonyMethod(mapPatchType,"Postfix"),finalizer:new HarmonyMethod(mapPatchType,"Finalizer"));
  LogHookCounts(generateInternal);
  var getBlocks=AccessTools.Method(typeof(Il2Cpp.LevelLayout),"GetBlocks",Type.EmptyTypes)??throw new MissingMethodException("LevelLayout.GetBlocks()");
  HarmonyInstance.Patch(getBlocks,postfix:new HarmonyMethod(typeof(KingdomEnhancedMod.PatchWorld_Level_GetBlocks),"Postfix"));
  LogHookCounts(getBlocks);
  LoggerInstance.Msg("ANDROID_MAP_WIDTH_HOOKS_INSTALLED sharedSource=true newIslandGeneration=true");
  var forestFadeAndRemove=AccessTools.Method(typeof(Il2Cpp.ForestItem),"FadeAndRemove",new[]{typeof(float)})??throw new MissingMethodException("ForestItem.FadeAndRemove(float)");
  HarmonyInstance.Patch(forestFadeAndRemove,prefix:new HarmonyMethod(typeof(KingdomEnhancedMod.ForestItem_FadeAndRemove_OptionalVegetation_Patch),"Prefix"));
  LogHookCounts(forestFadeAndRemove);
  LoggerInstance.Msg("ANDROID_FAST_FOREST_RECEDE_HOOK_INSTALLED sharedSource=true nativeEffects=true");
  var deerUpdate=AccessTools.Method(typeof(Il2Cpp.PopulationController),"Update",Type.EmptyTypes)??throw new MissingMethodException("PopulationController.Update()");
  var deerPatchType=typeof(KingdomEnhancedMod.PopulationController_Update_DeerPopulation_Patch);
  HarmonyInstance.Patch(deerUpdate,prefix:new HarmonyMethod(deerPatchType,"Prefix"),postfix:new HarmonyMethod(deerPatchType,"Postfix"),finalizer:new HarmonyMethod(deerPatchType,"Finalizer"));
  LogHookCounts(deerUpdate);
  LoggerInstance.Msg("ANDROID_DEER_POPULATION_HOOK_INSTALLED sharedSource=true nativeSpawn=true enabled="+KingdomEnhancedMod.ModConfig.DeerPopulationEnabled.Value);
  var thicketCanSpawn=AccessTools.Method(typeof(Il2Cpp.World),"CanSpawnThicket",new[]{typeof(Il2Cpp.Grass)})??throw new MissingMethodException("World.CanSpawnThicket(Grass)");
  var thicketCanSpawnPatch=typeof(KingdomEnhancedMod.World_CanSpawnThicket_OptionalVegetation_Patch);
  HarmonyInstance.Patch(thicketCanSpawn,prefix:new HarmonyMethod(thicketCanSpawnPatch,"Prefix"),postfix:new HarmonyMethod(thicketCanSpawnPatch,"Postfix"),finalizer:new HarmonyMethod(thicketCanSpawnPatch,"Finalizer"));
  LogHookCounts(thicketCanSpawn);
  var thicketAdded=AccessTools.Method(typeof(Il2Cpp.World),"AddThicket",new[]{typeof(Il2Cpp.Grass)})??throw new MissingMethodException("World.AddThicket(Grass)");
  HarmonyInstance.Patch(thicketAdded,postfix:new HarmonyMethod(typeof(KingdomEnhancedMod.World_AddThicket_OptionalVegetation_Patch),"Postfix"));
  LogHookCounts(thicketAdded);
  var thicketRemove=AccessTools.Method(typeof(Il2Cpp.Grass),"RemoveThicket",Type.EmptyTypes)??throw new MissingMethodException("Grass.RemoveThicket()");
  var thicketRemovePatch=typeof(KingdomEnhancedMod.Grass_RemoveThicket_OptionalVegetation_Patch);
  HarmonyInstance.Patch(thicketRemove,prefix:new HarmonyMethod(thicketRemovePatch,"Prefix"),postfix:new HarmonyMethod(thicketRemovePatch,"Postfix"));
  LogHookCounts(thicketRemove);
  LoggerInstance.Msg("ANDROID_DENSE_THICKETS_HOOKS_INSTALLED sharedSource=true nativeSpawn=true nativeRemove=true enabled="+KingdomEnhancedMod.ModConfig.DenseThicketsEnabled.Value);
  var nightSchedule=AccessTools.Method(typeof(Il2Cpp.Director),"ScheduleWaveToday",new[]{typeof(Il2Cpp.Wave),typeof(Il2Cpp.Side),typeof(float)})??throw new MissingMethodException("Director.ScheduleWaveToday(Wave,Side,float)");
  var nightSchedulePatch=typeof(KingdomEnhancedMod.PatchWorld_NightDeparture);
  HarmonyInstance.Patch(nightSchedule,prefix:new HarmonyMethod(nightSchedulePatch,"ScheduleWaveToday_Prefix"),finalizer:new HarmonyMethod(nightSchedulePatch,"ScheduleWaveToday_Finalizer"));
  LogHookCounts(nightSchedule);
  var nightTravel=AccessTools.Method(typeof(Il2Cpp.EnemyManager),"GetWaveTravelTime",new[]{typeof(Il2Cpp.Wave),typeof(float),typeof(int)})??throw new MissingMethodException("EnemyManager.GetWaveTravelTime(Wave,float,int)");
  HarmonyInstance.Patch(nightTravel,postfix:new HarmonyMethod(typeof(KingdomEnhancedMod.PatchWorld_NightDepartureTravel),"GetWaveTravelTime_Postfix"));
  LogHookCounts(nightTravel);
  LoggerInstance.Msg("ANDROID_NIGHT_DEPARTURE_HOOKS_INSTALLED sharedSource=true nativeSchedule=true enabled="+KingdomEnhancedMod.ModConfig.NightDepartureEnabled.Value);
  var worldLoaded=AccessTools.Method(typeof(Il2Cpp.World),"OnLevelLoaded",Type.EmptyTypes)??throw new MissingMethodException("World.OnLevelLoaded()");
  HarmonyInstance.Patch(worldLoaded,postfix:new HarmonyMethod(typeof(Probe),nameof(FarmCatsWorldLoaded)));
  if(KingdomEnhancedMod.ModConfig.WorldLayoutEnabled.Value)
  {
   // Component queries in the shared cleanup require the real injected marker type too.
   ClassInjector.RegisterTypeInIl2Cpp<KingdomEnhancedMod.SpecialTowerRebuildMarker>();
   HarmonyInstance.Patch(worldLoaded,postfix:new HarmonyMethod(typeof(KingdomEnhancedMod.World_TowerSpots_Expand_Host_Patch),"Postfix"));
   HarmonyInstance.Patch(worldLoaded,postfix:new HarmonyMethod(typeof(KingdomEnhancedMod.World_WallSpots_Expand_Host_Patch),"Postfix"));
   var distributeTowerArchers=AccessTools.Method(typeof(Il2Cpp.Kingdom),"DistributeTowerArchers",Type.EmptyTypes)??throw new MissingMethodException("Kingdom.DistributeTowerArchers()");
   HarmonyInstance.Patch(distributeTowerArchers,prefix:new HarmonyMethod(typeof(KingdomEnhancedMod.Kingdom_DistributeTowerArchers_CleanupScopePatch),"Prefix"));
   LogHookCounts(distributeTowerArchers);
   LoggerInstance.Msg("ANDROID_WORLD_LAYOUT_HOOKS_INSTALLED sharedSource=true handlers=3 nativeTargets=2 nextLaunchOnly=true");
  }
  else LoggerInstance.Msg("ANDROID_WORLD_LAYOUT_HOOKS_DISABLED handlers=0 nextLaunchOnly=true");
  // Farm cats and both layout postfixes share this target; report its final counts once.
  LogHookCounts(worldLoaded);
  foreach(var entry in new[]{("OnEnable","Cat_OnEnable_FarmMovement_Patch",true), ("OnDisable","Cat_OnDisable_FarmMovement_Patch",false), ("Update","Cat_Update_FarmMovement_Patch",true)})
  {
   var target=AccessTools.Method(typeof(Il2Cpp.Cat),entry.Item1,Type.EmptyTypes)??throw new MissingMethodException("Cat."+entry.Item1);
   var patchType=typeof(KingdomEnhancedMod.FarmCatMovement).Assembly.GetType("KingdomEnhancedMod."+entry.Item2,true);
   var handler=new HarmonyMethod(patchType,entry.Item3?"Postfix":"Prefix");
   HarmonyInstance.Patch(target,prefix:entry.Item3?null:handler,postfix:entry.Item3?handler:null);
   LogHookCounts(target);
  }
  LoggerInstance.Msg("ANDROID_FARM_CATS_HOOKS_INSTALLED modernOwner=true");
  try { LoggerInstance.Msg($"OHMYMODS_GRAPHICS api={SystemInfo.graphicsDeviceType} device={SystemInfo.graphicsDeviceName} maxTexture={SystemInfo.maxTextureSize}"); }
  catch(Exception ex) { LoggerInstance.Warning("Graphics info unavailable: "+ex.Message); }
  KingdomEnhancedMod.NativeDetourHelper.AndroidCallbacksEnabled = true;
  MelonActive = true;
 }
 private static void FarmCatsWorldLoaded(Il2Cpp.World __instance)
 {
  KingdomEnhancedMod.KnightStylePanel.SetSectionVisible(false);
  KingdomEnhancedMod.FleetGreekSquads.Clear();
  if(KingdomEnhancedMod.ModConfig.Enabled.Value&&KingdomEnhancedMod.ModConfig.FarmCatsEnabled.Value&&__instance!=null)
   KingdomEnhancedMod.PatchWorld_FarmCats.Schedule(__instance);
 }
 public override void OnLateUpdate()
 {
  KingdomEnhancedMod.GiantificationVisuals.SyncLate();
  KingdomEnhancedMod.GreekScaleScope.MaintainRegisteredY();
  KingdomEnhancedMod.HeroArcherVisuals.Sync("android-late");
  KingdomEnhancedMod.MusketeerVisuals.Sync();
  KingdomEnhancedMod.MusketeerGunVisuals.Sync();
  try { KingdomEnhancedMod.PatchRoles_WorkerSpeedCombat.TickLate(); } catch { }
  try { KingdomEnhancedMod.PatchEconomy_PurseCounter.TickLate(ProbeTicker.Layout.Expanded); } catch { }
 }
 private static void InputHelper_GetTouches_Postfix(ref Il2CppSystem.Collections.Generic.List<Touch> __result)
 {
  FloatInput.FilterTouchesResult(ref __result);
  MobileArtefactOrbitHud.FilterTouches(ref __result);
 }
 private static void TouchPlayerHandler_InputUpdate_Prefix(ref Il2CppSystem.Collections.Generic.List<Touch> __0)
 {
  FloatInput.FilterPlayerTouches(ref __0);
  MobileArtefactOrbitHud.FilterTouches(ref __0);
 }
 public override void OnDeinitializeMelon()
 {
  KingdomEnhancedMod.ModConfig.SetTargetFrameRateCallback(null);
  surfaceFrameRateApplied = 0;
  surfaceFrameRateUnsupported = false;
  MobileArtefactOrbitHud.Reset();
  MelonActive = false;
  try { MobileCalendar.Release(); } catch { }
  MobileDiagnostics.Shutdown();
  KingdomEnhancedMod.WorldConfigProfiles.OnDeinitialize();
  KingdomEnhancedMod.KnightStylePanel.SetSectionVisible(false);
  KingdomEnhancedMod.NativeDetourHelper.AndroidCallbacksEnabled = false;
  try { KingdomEnhancedMod.RoleScaleRuntime.OnDeinitialize(); } catch { }
  KingdomEnhancedMod.EntityUpdateDispatch.ResetForDeinitialize();
  try { KingdomEnhancedMod.HeavyShieldNativeKeyReader.ReleaseNativeResources(); } catch { }
  // Clear platform callbacks, roster caches and transient fleet/mailbox/tax state.
  KingdomEnhancedMod.ModConfig.SetHermesHeadwearCallback(null);
  KingdomEnhancedMod.ModConfig.SetGiantificationCallback(null);
  try { KingdomEnhancedMod.GiantificationRuntime.Clear("deinitialize"); } catch (Exception error) { KingdomEnhancedMod.GiantificationPersistence.Warn(error); }
  KingdomEnhancedMod.ModConfig.SetLanDirectConnectCallback(null);
  KingdomEnhancedMod.ModConfig.SetWorkerSpeedCallbacks(null, null);
  try { KingdomEnhancedMod.HermesHeadwearVisuals.ClearAll(); } catch { }
  try { KingdomEnhancedMod.SamuraiDashVisuals.ClearAll(); } catch { }
  try { KingdomEnhancedMod.PixelFxPlayer.Shutdown(); } catch { }
  KingdomEnhancedMod.PatchArcher_Options.PrepareWindowObserver = null;
  KingdomEnhancedMod.PatchRoles_PetGuard.IgnoreNativeHermitFilter = null;
  KingdomEnhancedMod.PatchRoles_PetGuard.TryRecallExtraHermits = null;
  KingdomEnhancedMod.NorseBerserkerHermitPersistence.OnBeforeIslandSave = null;
  try { KingdomEnhancedMod.PatchRoles_GreeceFireHermitCabin.ClearForDeinitialize(); } catch { }
#if KTC_GAME_248 || KTC_GAME_250
  try { KingdomEnhancedMod.PatchRoles_EgyptDemolisherHermit.ClearForDeinitialize(); } catch { }
  try { KingdomEnhancedMod.PatchWorld_EgyptFleetBoats.ClearForDeinitialize(); } catch { }
  try { KingdomEnhancedMod.PatchWorld_EgyptBannerBoost.ClearForDeinitialize(); } catch { }
#endif
  KingdomEnhancedMod.NorseBerserkerHermitRuntime.ClearMapIcons();
  try { KingdomEnhancedMod.PatchWorld_BarrenGrassReseed.ResetForDeinitialize(); } catch { }
  try { KingdomEnhancedMod.PatchWorld_DuskSafeAutosave.ResetForDeinitialize(); } catch { }
  KingdomEnhancedMod.PatchEconomy_TaxCollection.Uninstall();
  KingdomEnhancedMod.PopulationCounts.Reset();
  KingdomEnhancedMod.WorldEntityRegistry.ResetForWorldChange();
  KingdomEnhancedMod.FleetGreekSquads.Clear();
  KingdomEnhancedMod.CrossWorldArtefactsRuntime.Clear();
  KingdomEnhancedMod.FarmMailboxRuntime.Clear("deinitialize");
  try { KingdomEnhancedMod.ZhugeRuntime.Clear("deinitialize"); } catch { }
  KingdomEnhancedMod.FarmPastureRuntime.Clear("deinitialize");
  try { KingdomEnhancedMod.CoinCourierShop.Clear("deinitialize"); } catch { }
  try { KingdomEnhancedMod.MountIslandGemRewards.Clear(); } catch { }
  try { KingdomEnhancedMod.PerIslandGemSupply.Clear(); } catch { }
  try { KingdomEnhancedMod.PatchEconomy_PurseCounter.Destroy(); } catch { }
 }
 private void PatchStamina(Type targetType,string name,Type patchType,string before,string after,string finish=null)
 {
  var target=AccessTools.Method(targetType,name)??throw new MissingMethodException(name);
  HarmonyInstance.Patch(target,prefix:new HarmonyMethod(patchType,before),postfix:new HarmonyMethod(patchType,after),finalizer:finish==null?null:new HarmonyMethod(patchType,finish));
  LogHookCounts(target);
 }
 private void LogHookCounts(System.Reflection.MethodBase target)
 {
  var info=HarmonyLib.Harmony.GetPatchInfo(target);
  var owner=target.DeclaringType;
  var typeName=owner.IsNested?owner.DeclaringType.Name+"."+owner.Name:owner.Name;
  LoggerInstance.Msg($"ANDROID_HOOK_COUNTS {typeName}.{target.Name} parameters={target.GetParameters().Length} prefixes={info.Prefixes.Count} postfixes={info.Postfixes.Count} finalizers={info.Finalizers.Count}");
 }
 public override void OnUpdate()
 {
  MobileDiagnostics.OnUpdate();
  try { KingdomEnhancedMod.WorldConfigProfiles.Tick(); } catch { }
  try { KingdomEnhancedMod.PatchWorld_BarrenGrassReseed.Tick(); } catch { }
  try { KingdomEnhancedMod.MountIslandGemRewards.Tick(); } catch { }
  try { KingdomEnhancedMod.PatchDivine_HermesHeadwear.Tick(); } catch { }
  try { KingdomEnhancedMod.CrossWorldArtefactsRuntime.Tick(); } catch (Exception e) { MelonLogger.Error(e.ToString()); }
  KingdomEnhancedMod.GreekScaleScope.Tick();
  try { KingdomEnhancedMod.RoleScaleRuntime.Tick(); } catch { }
  try { KingdomEnhancedMod.GiantificationRuntime.Tick(); KingdomEnhancedMod.GiantificationShrine.Tick(); }
  catch (Exception error) { KingdomEnhancedMod.GiantificationPersistence.Warn(error); }
  // Shared coordinator remains the only AutoRestock.Tick driver.
  KingdomEnhancedMod.PatchEconomy_Banker.TickOwnedProfiles();
  KingdomEnhancedMod.BankAssistantCoordinator.TickPendingCleanup();
  try { KingdomEnhancedMod.CoinCourierPersistence.Tick(); KingdomEnhancedMod.CoinCourierRuntime.Tick(); } catch { }
  KingdomEnhancedMod.CoinCourierTeleportFx.Tick(Time.deltaTime);
  KingdomEnhancedMod.FarmMailboxRuntime.Tick();
  try { KingdomEnhancedMod.ZhugeRuntime.Tick(); } catch { }
  KingdomEnhancedMod.FarmPastureRuntime.Tick();
  KingdomEnhancedMod.WallEngineerRuntime.Tick(Il2Cpp.Managers.Inst,Time.time);
  MobileCalendar.Tick();
  MobilePopulation.Tick();
  KingdomEnhancedMod.PatchPlayer_HoldPurchase.Tick();
  KingdomEnhancedMod.PatchWorld_OptionalVegetation.Tick();
  KingdomEnhancedMod.PatchRoles_Hermit.Tick();
  KingdomEnhancedMod.PatchRoles_PetGuard.Tick();
  // Shared career lifetimes run while the floating panel is hidden too.
  KingdomEnhancedMod.MusketeerIdentity.Tick();
  KingdomEnhancedMod.MusketeerRuntime.Tick();
  KingdomEnhancedMod.MusketeerShop.Tick();
  KingdomEnhancedMod.HeroRecruitment.Tick();
  KingdomEnhancedMod.HeroArcherRuntime.Tick();
  KingdomEnhancedMod.HeroShop.Tick();
  KingdomEnhancedMod.HeroArcherArrowVisuals.Tick();
  KingdomEnhancedMod.PatchArcher_Options.Tick();
  KingdomEnhancedMod.PatchArcher_GreekImpact.Tick();
  KingdomEnhancedMod.PatchArcher_Impact.Tick();
  KingdomEnhancedMod.HeavyShieldIntegration.Tick();
  KingdomEnhancedMod.PatchRoles_Crossbowman.Tick();
  KingdomEnhancedMod.ShopCleanupQueue.TickPendingCleanup();
#if KTC_GAME_248 || KTC_GAME_250
  if (fastReadStateLogs < 3)
  {
   int objState = KingdomEnhancedMod.Il2CppFastRead.ObjectLinksReadyState;
   int compState = KingdomEnhancedMod.Il2CppFastRead.ComponentLookupReadyState;
   if (objState != fastReadObjState || compState != fastReadCompState)
   {
    fastReadObjState = objState;
    fastReadCompState = compState;
    fastReadStateLogs++;
    LoggerInstance.Msg($"ANDROID_FASTREAD_STATE instanceId={KingdomEnhancedMod.Il2CppFastRead.InstanceIdOffsetState} objectLinks={objState} componentLookup={compState}");
   }
  }
#endif
  if (setupAttempted) return;
  setupAttempted = true;
  try
  {
   ClassInjector.RegisterTypeInIl2Cpp<ProbeTicker>();
   var go = new GameObject("OhMyMods.AndroidProbe");
   UnityEngine.Object.DontDestroyOnLoad(go);
   go.AddComponent<ProbeTicker>();
   LoggerInstance.Msg("OHMYMODS_ANDROID_COMPONENT_CREATED");
  }
  catch (Exception ex) { LoggerInstance.Error("OHMYMODS_ANDROID_COMPONENT_FAILED " + ex); }
 }
 private static int surfaceFrameRateApplied;
 private static bool surfaceFrameRateUnsupported;

 internal static void ApplyTargetFrameRate(int fps)
 {
  try
  {
   int safeFps = KingdomEnhancedMod.ModConfig.SanitizeTargetFrameRate(fps);
   Application.targetFrameRate = safeFps;
   if (surfaceFrameRateUnsupported)
   {
    surfaceFrameRateApplied = safeFps;
    MelonLogger.Msg("ANDROID_TARGET_FRAME_RATE_APPLIED requested=" + fps + " actual=" + Application.targetFrameRate
     + " surfaces=0 surfaceNote=sdk<30");
    return;
   }
   bool surfaceOk = MobileDiagnosticsJni.TrySetSurfaceFrameRate(safeFps, out int surfaces, out string note);
   if (note == "sdk<30")
   {
    surfaceFrameRateUnsupported = true;
    surfaceFrameRateApplied = safeFps;
   }
   else if (surfaceOk) surfaceFrameRateApplied = safeFps;
   MelonLogger.Msg("ANDROID_TARGET_FRAME_RATE_APPLIED requested=" + fps + " actual=" + Application.targetFrameRate
    + " surfaces=" + surfaces + " surfaceNote=" + note);
  }
  catch (Exception error) { MelonLogger.Warning("ANDROID_TARGET_FRAME_RATE apply failed: " + error.Message); }
 }

 internal static void InvalidateSurfaceFrameRate()
 {
  if (!surfaceFrameRateUnsupported) surfaceFrameRateApplied = 0;
 }

 internal static void RecheckTargetFrameRate()
 {
  try
  {
   var setting = KingdomEnhancedMod.ModConfig.TargetFrameRate;
   if (setting != null && (Application.targetFrameRate != setting.Value || surfaceFrameRateApplied != setting.Value))
    ApplyTargetFrameRate(setting.Value);
  }
  catch (Exception error) { MelonLogger.Warning("ANDROID_TARGET_FRAME_RATE check failed: " + error.Message); }
 }

 public override void OnSceneWasLoaded(int index, string name)
 {
  RecheckTargetFrameRate();
  MobileDiagnostics.OnSceneLoaded(name);
  LoggerInstance.Msg("OHMYMODS_ANDROID_SCENE " + index + " " + name);
 }
}
public sealed class ProbeTicker : MonoBehaviour
{
 private readonly MobileUiInputSurface inputSurface = new();
 private readonly MobileModPanel panel = new();
 private bool guiLogged;
 private int actionLogs;
 private int ownControlId;
 private bool renderFailed;
 private bool paused;
 private bool focused = true;
 private bool mailboxPopupFailed;
 private Texture2D orb;
 private GUIContent orbContent;
 private GUIStyle orbStyle;
 internal static bool UiReady;
 internal static readonly FloatLayout Layout = new();
 public ProbeTicker(IntPtr ptr) : base(ptr) { }
 public void OnDisable() { CancelGesture(); }
 public void OnDestroy() { KingdomEnhancedMod.WallEngineerRuntime.Reset(); try { MobileCalendar.Release(); } catch { } MobileArtefactOrbitHud.Reset(); try { KingdomEnhancedMod.HeavyShieldNativeKeyReader.ReleaseNativeResources(); } catch { } CancelGesture(); panel.Dispose(); inputSurface.Dispose(); KingdomEnhancedMod.CrossWorldArtefactsRuntime.Clear(); KingdomEnhancedMod.FarmMailboxRuntime.Clear("destroy"); try { KingdomEnhancedMod.ZhugeRuntime.Clear("destroy"); } catch { } KingdomEnhancedMod.FarmPastureRuntime.Clear("destroy"); try { KingdomEnhancedMod.CoinCourierShop.Clear("destroy"); } catch { } try { KingdomEnhancedMod.MountIslandGemRewards.Clear(); } catch { } try { KingdomEnhancedMod.PixelFxPlayer.Shutdown(); } catch { } try { KingdomEnhancedMod.PerIslandGemSupply.Clear(); } catch { } }
 public void OnApplicationFocus(bool focused)
 {
  this.focused = focused;
  MobileDiagnostics.SetBackgrounded(paused || !focused);
  if (!focused)
  {
   Probe.InvalidateSurfaceFrameRate();
   CancelGesture();
  }
  else if (Probe.MelonActive) Probe.RecheckTargetFrameRate();
 }
 public void OnApplicationPause(bool paused)
 {
  this.paused = paused;
  MobileDiagnostics.SetBackgrounded(paused || !focused);
  if (paused)
  {
   Probe.InvalidateSurfaceFrameRate();
   CancelGesture();
  }
  else if (Probe.MelonActive) Probe.RecheckTargetFrameRate();
 }
 private void CancelGesture() { panel.CancelGesture(); UiReady=false; FloatInput.Reset(); if (ownControlId!=0 && GUIUtility.hotControl==ownControlId) GUIUtility.hotControl=0; Layout.Cancel(); inputSurface.Hide(); }
 public void OnGUI()
 {
  if (renderFailed) return;
  if (!Probe.MelonActive || Il2Cpp.ProgramDirector.state!=Il2Cpp.ProgramDirector.State.RunningGame) { KingdomEnhancedMod.KnightStylePanel.SetSectionVisible(false); CancelGesture(); return; }
  string stage="color"; Color oldColor=Color.white; var oldMatrix=GUI.matrix;
  var oldSkin=GUI.skin; var oldBackground=GUI.backgroundColor; var oldContent=GUI.contentColor;
  bool oldEnabled=GUI.enabled,oldChanged=GUI.changed;
  try
  {
   oldColor=GUI.color; GUI.matrix=Matrix4x4.identity; stage="layout";
   var safe=Screen.safeArea;
   Layout.Resize(Screen.width,Screen.height,safe.xMin,Screen.height-safe.yMax,safe.xMax,Screen.height-safe.yMin);
   if (!Layout.Captured && ownControlId!=0 && GUIUtility.hotControl==ownControlId) GUIUtility.hotControl=0;
   if (!guiLogged) { guiLogged=true; MelonLogger.Msg($"OHMYMODS_FLOAT_GUI size={Screen.width}x{Screen.height} diameter={Layout.Diameter}"); }
   stage="texture"; if (orb == null) CreateOrb();
   stage="control";
   int id=GUIUtility.GetControlID(0,FocusType.Passive,new Rect(Layout.X-Layout.TouchSize/2,Layout.Y-Layout.TouchSize/2,Layout.TouchSize,Layout.TouchSize)); ownControlId=id;
   stage="events"; var e=Event.current;
   if (e.type == EventType.MouseDown && e.button==0 && Layout.Begin(e.mousePosition.x,e.mousePosition.y))
   { GUIUtility.hotControl=id; e.Use(); }
   else if (GUIUtility.hotControl==id && Layout.Captured && e.type==EventType.MouseDrag)
   { Layout.Move(e.mousePosition.x,e.mousePosition.y); e.Use(); }
   else if (GUIUtility.hotControl==id && Layout.Captured && e.type==EventType.MouseUp)
   {
    bool clicked=Layout.End(e.mousePosition.x,e.mousePosition.y); GUIUtility.hotControl=0;
    if(clicked) panel.CancelGesture();
    if (actionLogs++ < 10) MelonLogger.Msg($"OHMYMODS_FLOAT_{(clicked ? "TOGGLE" : "DRAG")} open={Layout.Expanded} x={Layout.X:0.0} y={Layout.Y:0.0}");
    e.Use();
   }
   stage="draw"; GUI.color=new Color(1,1,1,Layout.Expanded || Layout.Captured ? .95f : .62f);
   GUI.Label(new Rect(Layout.X-Layout.Diameter/2,Layout.Y-Layout.Diameter/2,Layout.Diameter,Layout.Diameter),orbContent,orbStyle);
   MobileCalendar.Draw(Layout);
   MobilePopulation.DrawHud(Layout);
   try { KingdomEnhancedMod.FarmMailboxRuntime.DrawPopups(); }
   catch (Exception ex)
   {
    if (!mailboxPopupFailed)
    {
     mailboxPopupFailed=true;
     MelonLogger.Warning("ANDROID_MAILBOX_POPUP_FAILED " + ex.Message);
    }
   }
   UiReady=true;
   MobileArtefactOrbitHud.Draw(Layout);
   GUI.color=oldColor;
   if (Layout.Expanded)
   {
    GUI.color=GUI.backgroundColor=GUI.contentColor=Color.white;
    GUI.enabled=true;
   }
   panel.Draw(Layout);
   stage="input surface"; inputSurface.Sync(gameObject,Layout,UiReady);
  }
  catch (Exception ex) { renderFailed=true; UiReady=false; CancelGesture(); MelonLogger.Error("OHMYMODS_FLOAT_RENDER_FAILED stage="+stage+" "+ex); }
  finally
  {
   if (stage!="color") GUI.color=oldColor;
   GUI.skin=oldSkin; GUI.backgroundColor=oldBackground; GUI.contentColor=oldContent;
   GUI.matrix=oldMatrix; GUI.enabled=oldEnabled; GUI.changed=oldChanged;
  }
 }
 private void CreateOrb()
 {
  orb=new Texture2D(48,48,TextureFormat.RGBA32,false);
  orb.filterMode=FilterMode.Bilinear;
  for(int y=0;y<48;y++) for(int x=0;x<48;x++)
  {
   float dx=x-23.5f,dy=y-23.5f,dist=(float)Math.Sqrt(dx*dx+dy*dy);
   Color c=dist>23 ? new Color(0,0,0,0) : dist>20 ? new Color(.78f,.63f,.29f,Math.Min(1,24-dist)) : new Color(.10f,.12f,.14f,1);
   bool crown=(y>=14&&y<=18&&x>=12&&x<=35) || (y>=19&&y<=30&&x>=13&&x<=34&&((x<=17)||(x>=30)||(x>=21&&x<=26)||(y<=24)));
   if(crown) c=new Color(.95f,.83f,.48f,1);
   orb.SetPixel(x,y,c);
  }
  orb.Apply(false,false);
  orbStyle=new GUIStyle(); orbContent=new GUIContent(""); orbContent.image=orb;
 }
}

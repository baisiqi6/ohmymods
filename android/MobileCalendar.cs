using System;
using System.Globalization;
using MelonLoader;
using UnityEngine;
using KingdomEnhancedMod;
namespace OhMyMods.AndroidProbe;
internal static class MobileCalendar
{
 internal static bool Enabled => ModConfig.CalendarEnabled.Value;
 internal static string PanelText => Enabled ? (renderBlocked ? "日历显示不可用" : valid ? "日期与季节已连接" : "等待游戏数据") : "日期与季节显示";
 internal readonly record struct Display(string Day, string Hour, string Season, string Next,
     string Bank, string Gems, string Wall, bool ShowBank, Il2Cpp.Season CurrentSeason, bool HasNextSeason, float Progress);

 static bool valid, logged, renderBlocked;static int faults;static float next;static IntPtr worldId, sceneId;
 static Display display;
 internal static void Toggle(){ModConfig.CalendarEnabled.Value=!ModConfig.CalendarEnabled.Value;renderBlocked=false;Clear();MelonLogger.Msg("ANDROID_CALENDAR_TOGGLE enabled="+Enabled);ModConfig.Save();}
 static void Clear(){PatchUI_CalendarGems.Clear();valid=false;worldId=sceneId=IntPtr.Zero;next=0;display=default;}

 internal static void Release()
 {
  Clear();
  renderBlocked=false;
  PatchUI_MobileCalendarHud.Release();
 }
 internal static void Tick()
 {
  if(!Enabled){if(valid)Clear();return;}
  try
  {
   var m=Il2Cpp.Managers.Inst;var world=m?.world;var game=m?.game;var director=m?.director;var scene=world?.gameLayer;
   if(world==null || scene==null || game==null || director==null){Clear();return;}
   bool same=worldId==world.Pointer && sceneId==scene.Pointer;
   if(game.state!=Il2Cpp.Game.State.Playing && game.state!=Il2Cpp.Game.State.NetworkClientPlaying){if(game.state==Il2Cpp.Game.State.Menu && same && valid)return;Clear();return;}
   if(!same){Clear();worldId=world.Pointer;sceneId=scene.Pointer;}
   if(Time.unscaledTime<next)return;next=Time.unscaledTime+.5f;
   valid=CalendarReader.TryRead(director,out var data);
   if(!valid){display=default;PatchUI_CalendarGems.Clear();return;}
   bool showBank=(Il2Cpp.BiomeHolder.Inst?.BiomeIndex ?? -1)>=0;
   int stashed=showBank ? BankAssistantCoordinator.GetStashedCoinsForPanel() : -1;
   string bankText=stashed<0 ? "—" : stashed.ToString("N0", CultureInfo.InvariantCulture);
   string wallText;
   try { wallText=WallEngineerStatusText.Format(WallEngineerRuntime.Status); }
   catch { wallText="未生效"; }
   string nextText=data.HasNextSeason ? $"{SeasonName(data.NextSeason)} 第 {data.NextSeasonDay} 天开始" : "下一季未定";
   // 钻石交接点包含 kingdom 实参求值；故障只清钻石，日期仍有效。
   try{PatchUI_CalendarGems.Refresh(m.kingdom,scene);}
   catch(Exception e){PatchUI_CalendarGems.Clear();if(faults++<3)MelonLogger.Warning("ANDROID_CALENDAR_GEMS_UNAVAILABLE "+e.GetType().Name);}
   display=new Display($"第 {data.TotalDay} 天", $"{data.Hour} 点",
       $"{SeasonName(data.CurrentSeason)} 第 {data.SeasonDay} 天", nextText,
       bankText, PatchUI_CalendarGems.ValueText, wallText, showBank, data.CurrentSeason, data.HasNextSeason, data.Progress);
   if(!logged){logged=true;MelonLogger.Msg($"ANDROID_CALENDAR_READY day={data.TotalDay} hour={data.Hour} season={data.CurrentSeason} seasonDay={data.SeasonDay} nextSeason={data.NextSeason} nextDay={data.NextSeasonDay} nativeTotalDay={director.TotalDaysInReign} nativeSeasonDay={director.CurrentSeasonDay} nativeTime={director.currentTime} gemsValue={PatchUI_CalendarGems.ValueText} gemsCaption={PatchUI_CalendarGems.CaptionText}");}
  }catch(Exception e){Clear();next=Time.unscaledTime+1;if(faults++<3)MelonLogger.Warning("ANDROID_CALENDAR_UNAVAILABLE "+e.GetType().Name);}
 }
 internal static void Draw(FloatLayout layout)
 {
  if(!Enabled || !valid || renderBlocked || Event.current.type!=EventType.Repaint)return;
  try{PatchUI_MobileCalendarHud.Draw(layout,in display);}
  catch(Exception e){renderBlocked=true;MelonLogger.Warning("ANDROID_CALENDAR_DRAW_BLOCKED "+e.Message);}
 }
 // 与 PC CalendarHud.SeasonName 相同的四段中文名（仅展示层；其余 clockdriver 不动）。
 private static string SeasonName(Il2Cpp.Season season)
 {
  switch(season)
  {
   case Il2Cpp.Season.Spring: return "春";
   case Il2Cpp.Season.Summer: return "夏";
   case Il2Cpp.Season.Autumn: return "秋";
   case Il2Cpp.Season.Winter: return "冬";
   default: return "季";
  }
 }
}

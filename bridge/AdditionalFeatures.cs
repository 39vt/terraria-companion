using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using TMain=Terraria.Main;

internal static class AdditionalFeatures
{
    static int RevealX=40,RevealY=40;
    static bool Revealing;
    static object RevealWorld;
    static Dictionary<string,Dictionary<string,Waypoint>> Waypoints;
    internal static bool CursorArmed;
    internal static string TaskText {get{return CursorArmed?"CLICK A DESTINATION / INSERT CANCELS":Revealing?"Revealing map / "+(int)(100.0*RevealX/Math.Max(1,TMain.maxTilesX))+"%":"";}}
    internal static object State {get{return new {map_revealing=Revealing,map_progress=Revealing?(double)(RevealX*TMain.maxTilesY+RevealY)/(TMain.maxTilesX*(double)TMain.maxTilesY):1,cursor_armed=CursorArmed,waypoints=WorldWaypoints().Select(p=>new {slot=p.Key,x=p.Value.X,y=p.Value.Y}).ToArray()};}}
    public class Waypoint {public float X;public float Y;}
    static string WaypointPath {get{return Path.Combine(Path.GetDirectoryName(Launcher.Runtime),"waypoints.json");}}
    static Dictionary<string,Waypoint> WorldWaypoints()
    {
        if(Waypoints==null)
        {
            Waypoints=new Dictionary<string,Dictionary<string,Waypoint>>();
            if(File.Exists(WaypointPath))try{Waypoints=new JavaScriptSerializer().Deserialize<Dictionary<string,Dictionary<string,Waypoint>>>(File.ReadAllText(WaypointPath));}catch{ }
        }
        string world=TMain.ActiveWorldFileData==null?"none":TMain.ActiveWorldFileData.UniqueId.ToString();
        Dictionary<string,Waypoint> points;if(!Waypoints.TryGetValue(world,out points)){points=new Dictionary<string,Waypoint>();Waypoints[world]=points;}return points;
    }
    internal static void Update()
    {
        if(!Revealing)return;
        if(TMain.gameMenu||!ReferenceEquals(RevealWorld,TMain.ActiveWorldFileData)||TMain.netMode!=0){Revealing=false;return;}
        Stopwatch budget=Stopwatch.StartNew();int cells=0;
        while(RevealX<TMain.maxTilesX-40&&cells++<12000&&budget.Elapsed.TotalMilliseconds<2)
        {
            TMain.Map.Update(RevealX,RevealY,255);
            if(++RevealY>=TMain.maxTilesY-40){RevealY=40;RevealX++;}
        }
        if(RevealX>=TMain.maxTilesX-40){Revealing=false;TMain.refreshMap=true;OverlayMenu.NotifyUser("Map reveal complete",false);}
    }
    internal static void Stop(){Revealing=false;CursorArmed=false;}
    internal static bool FreezeTimePrefix(){return !(!TMain.gameMenu&&TMain.netMode==0&&Companion.FeatureOn("freeze_time"));}
    internal static void ApplyPlayer(Player p)
    {
        if(Companion.FeatureOn("no_knockback"))p.noKnockback=true;
        if(Companion.FeatureOn("fire_walk"))p.fireWalk=true;
        if(Companion.FeatureOn("ice_skate"))p.iceSkate=true;
        if(Companion.FeatureOn("climb_walls"))p.spikedBoots=2;
        if(Companion.FeatureOn("flipper"))p.accFlipper=true;
    }
    internal static void SetRain(float strength)
    {
        TMain.raining=strength>0;TMain.maxRaining=strength;TMain.cloudAlpha=strength;TMain.rainTime=strength>0?36000:0;
    }
    internal static bool Handle(string key,object value,Player p)
    {
        if(key.StartsWith("save_waypoint_",StringComparison.Ordinal))
        {
            string slot=key.Substring("save_waypoint_".Length);WorldWaypoints()[slot]=new Waypoint {X=p.position.X,Y=p.position.Y};
            File.WriteAllText(WaypointPath,new JavaScriptSerializer().Serialize(Waypoints));return true;
        }
        if(key.StartsWith("goto_waypoint_",StringComparison.Ordinal))
        {
            string slot=key.Substring("goto_waypoint_".Length);Waypoint point;
            if(!WorldWaypoints().TryGetValue(slot,out point))throw new Exception("Save waypoint "+slot+" in this world first");
            Teleport(p,new Vector2(point.X,point.Y));return true;
        }
        switch(key)
        {
            case "reveal_map":RevealX=40;RevealY=40;RevealWorld=TMain.ActiveWorldFileData;Revealing=true;return true;
            case "cursor_teleport":OverlayMenu.ArmCursor();OverlayMenu.NotifyUser("Click an open destination / Insert cancels",false);return true;
            case "blood_moon_start":TMain.dayTime=false;TMain.time=0;TMain.bloodMoon=true;return true;
            case "blood_moon_stop":TMain.bloodMoon=false;return true;
            case "eclipse_start":TMain.dayTime=true;TMain.time=13500;TMain.eclipse=true;return true;
            case "eclipse_stop":TMain.eclipse=false;return true;
            case "slime_rain_start":TMain.StartSlimeRain(false);return true;
            case "slime_rain_stop":TMain.StopSlimeRain(false);return true;
            case "refill_held_stack":
                Item held=p.inventory[p.selectedItem];if(held.IsAir)throw new Exception("Select an item in the hotbar first");held.stack=held.maxStack;return true;
            case "reforge_legendary":case "reforge_unreal":case "reforge_mythical":
                Item original=p.inventory[p.selectedItem];int prefix=key=="reforge_legendary"?PrefixID.Legendary:key=="reforge_unreal"?PrefixID.Unreal:PrefixID.Mythical;
                if(original.IsAir||!original.CanRollPrefix(prefix))throw new Exception("The selected item cannot use this prefix");
                Item candidate=original.Clone();candidate.ResetPrefix();if(!candidate.Prefix(prefix))throw new Exception("Terraria rejected this prefix");p.inventory[p.selectedItem]=candidate;return true;
            case "apply_buff":case "remove_buff":
                var buff=(Dictionary<string,object>)value;int buffId=Convert.ToInt32(buff["id"]);
                if(buffId<=0||buffId>=BuffID.Count)throw new Exception("Invalid buff ID");
                if(key=="remove_buff") {for(int i=p.buffType.Length-1;i>=0;i--)if(p.buffType[i]==buffId)p.DelBuff(i);return true;}
                int seconds=Convert.ToInt32(buff["seconds"]);if(seconds<1||seconds>3600)throw new Exception("Duration must be 1 to 3600 seconds");
                if(p.buffImmune[buffId])throw new Exception("The player is immune to this buff");
                p.AddBuff(buffId,seconds*60,false);if(!p.buffType.Contains(buffId))throw new Exception("Terraria did not add this buff");return true;
            case "spawn_npc":
                var npc=(Dictionary<string,object>)value;int id=Convert.ToInt32(npc["id"]),count=Convert.ToInt32(npc["count"]);
                if(id<=0||id>=NPCID.Count||count<1||count>10)throw new Exception("Choose a valid NPC and a count from 1 to 10");
                for(int n=0;n<count;n++)
                {
                    int index=NPC.NewNPC(new EntitySource_DebugCommand(),(int)p.Center.X+p.direction*(160+n*28),(int)p.position.Y,id);
                    if(index>=TMain.npc.Length||!TMain.npc[index].active)throw new Exception("No NPC slot available");
                }
                return true;
        }
        return false;
    }
    internal static void Teleport(Player p,Vector2 target)
    {
        if(float.IsNaN(target.X)||float.IsNaN(target.Y)||float.IsInfinity(target.X)||float.IsInfinity(target.Y)||target.X<32||target.Y<32||target.X>TMain.maxTilesX*16-64||target.Y>TMain.maxTilesY*16-64)throw new Exception("Destination is outside the world");
        if(Collision.SolidCollision(target,p.width,p.height))throw new Exception("Destination is inside solid tiles");
        p.Teleport(target,0,0);
    }
}

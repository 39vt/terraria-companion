using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using TMain=Terraria.Main;

internal static class LiveDiagnostics
{
    static Player Owner;
    static Item[] Inventory, Armor;
    static int[] BuffTypes,BuffTimes;
    static Vector2 Position,Velocity;
    static int Health,Mana,Breath;
    static bool AutoReuse,AutoSave,Day,Raining,BloodMoon,Eclipse;
    static double Time;
    static float Rain,Cloud,Wind,CurrentWind;
    static int RainTime;
    static string Probe;
    static bool Armed;
    static readonly List<int> FixtureItems=new List<int>();
    static int FixtureNPC=-1;
    internal static object Before,After;
    internal static bool Active {get{return Owner!=null;}}

    internal static object Command(Dictionary<string,object> value)
    {
        string action=Convert.ToString(value["action"]);
        if(action=="begin")
        {
            if(Active)throw new Exception("A live test session is already active");
            if(TMain.gameMenu||TMain.netMode!=0)throw new Exception("A live single-player world is required");
            Player p=TMain.player[TMain.myPlayer];
            Owner=p;Inventory=p.inventory.Select(i=>i.Clone()).ToArray();Armor=p.armor.Select(i=>i.Clone()).ToArray();
            BuffTypes=(int[])p.buffType.Clone();BuffTimes=(int[])p.buffTime.Clone();Position=p.position;Velocity=p.velocity;
            Health=p.statLife;Mana=p.statMana;Breath=p.breath;AutoReuse=p.autoReuseAllWeapons;
            AutoSave=TMain.autoSave;Day=TMain.dayTime;Time=TMain.time;Raining=TMain.raining;RainTime=TMain.rainTime;Rain=TMain.maxRaining;Cloud=TMain.cloudAlpha;Wind=TMain.windSpeedTarget;CurrentWind=TMain.windSpeedCurrent;BloodMoon=TMain.bloodMoon;Eclipse=TMain.eclipse;
            TMain.autoSave=false;
            string backups=Path.Combine(Launcher.Workspace,"analysis","test-backups",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));Directory.CreateDirectory(backups);
            foreach(string file in new [] {TMain.ActivePlayerFileData.Path,TMain.ActiveWorldFileData.Path})
                if(File.Exists(file)) File.Copy(file,Path.Combine(backups,Path.GetFileName(file)),false);
            return new {ok=true,phase="begin",backup=backups,baseline=Inspect()};
        }
        if(action=="end") {Restore();return new {ok=true,phase="restored",state=Inspect()};}
        if(!Active||!ReferenceEquals(Owner,TMain.player[TMain.myPlayer]))throw new Exception("Begin a test session first");
        if(action=="prepare")
        {
            Probe=Convert.ToString(value["feature"]);Armed=true;Before=null;After=null;
            if(Probe=="infinite_flight") Owner.armor[3].SetDefaults(Terraria.ID.ItemID.AngelWings);
            if(Probe=="item_esp"||Probe=="esp_range")
            {
                int distance=Probe=="esp_range"?600:180;
                int created=Item.NewItem(new EntitySource_DebugCommand(),Owner.Center+new Vector2(distance,-20),Terraria.ID.ItemID.Wood,1,0,NewItemOwnership.None,null,null,true);
                FixtureItems.Add(created);
            }
            if(Probe=="npc_esp" && !TMain.npc.Any(n=>n.active && Vector2.Distance(n.Center,Owner.Center)<300))
                FixtureNPC=NPC.NewNPC(new EntitySource_DebugCommand(),(int)Owner.position.X+100,(int)Owner.position.Y,Terraria.ID.NPCID.Bunny);
            if(Probe=="clear_debuffs") Owner.AddBuff(Terraria.ID.BuffID.Poisoned,300,false);
            if(Probe=="heal") Owner.statLife=Math.Max(1,Owner.statLifeMax2-20);
            if(Probe=="restore_mana") Owner.statMana=0;
            return new {ok=true,phase="prepared",feature=Probe};
        }
        if(action=="damage_probe")
        {
            int before=Owner.statLife;
            double damage=Owner.Hurt(PlayerDeathReason.ByCustomReason("Companion live test"),10,0,false,true,false,-1,false);
            return new {ok=true,health_before=before,health_after=Owner.statLife,damage=damage};
        }
        throw new Exception("Unknown test action");
    }

    internal static void PreApply(Player p)
    {
        if(!Armed||!ReferenceEquals(p,Owner))return;
        if(Probe=="infinite_flight"&&p.wingTimeMax<=0)return;
        switch(Probe)
        {
            case "god_mode":p.immune=false;p.immuneTime=0;p.statLife=Math.Max(1,p.statLifeMax2-20);break;
            case "infinite_health":p.statLife=Math.Max(1,p.statLifeMax2-20);break;
            case "infinite_mana":p.statMana=0;break;
            case "infinite_breath":p.breath=1;break;
            case "infinite_flight":p.wingTime=0;p.rocketTime=0;break;
        }
        Before=PlayerState(p);
    }
    internal static void PostApply(Player p)
    {
        if(!Armed||!ReferenceEquals(p,Owner)||Before==null)return;
        After=PlayerState(p);Armed=false;
    }
    static object PlayerState(Player p)
    {
        return new {
            health=p.statLife,max_health=p.statLifeMax2,mana=p.statMana,max_mana=p.statManaMax2,breath=p.breath,max_breath=p.breathMax,
            immune=p.immune,immune_time=p.immuneTime,wing_time=p.wingTime,wing_max=p.wingTimeMax,rocket_time=p.rocketTime,rocket_max=p.rocketTimeMax,
            no_fall_damage=p.noFallDmg,auto_reuse=p.autoReuseAllWeapons,run_speed=p.maxRunSpeed,acc_run_speed=p.accRunSpeed,reach=p.blockRange,
            x=p.position.X,y=p.position.Y,dead=p.dead,
            selected_item=p.selectedItem,chat_open=TMain.drawingPlayerChat,inventory_open=TMain.playerInventory,
            control_left=p.controlLeft,control_right=p.controlRight,control_jump=p.controlJump,control_use_item=p.controlUseItem,
            find_treasure=p.findTreasure,detect_creature=p.detectCreature,danger_sense=p.dangerSense,night_vision=p.nightVision,invisible=p.invis,gills=p.gills,water_walk=p.waterWalk,lava_immune=p.lavaImmune,slow_fall=p.slowFall,
            mining_speed=p.pickSpeed,tile_speed=p.tileSpeed,wall_speed=p.wallSpeed,move_speed=p.moveSpeed,
            compass=p.accCompass,depth=p.accDepthMeter,watch=p.accWatch,ore_finder=p.accOreFinder,critter_guide=p.accCritterGuide,third_eye=p.accThirdEye,
            buffs=p.buffType.Select((id,index)=>new {id=id,time=p.buffTime[index]}).Where(b=>b.id!=0).ToArray(),
            inventory=p.inventory.Select(i=>new {id=i.type,stack=i.stack}).ToArray()
        };
    }
    internal static object Inspect()
    {
        bool world=!TMain.gameMenu&&TMain.myPlayer>=0&&TMain.myPlayer<TMain.player.Length&&TMain.player[TMain.myPlayer]!=null;
        return new {ok=true,in_world=world,player=world?PlayerState(TMain.player[TMain.myPlayer]):null,
            world=new {day=TMain.dayTime,time=TMain.time,raining=TMain.raining,rain_strength=TMain.maxRaining,rain_time=TMain.rainTime,wind=TMain.windSpeedTarget,wind_current=TMain.windSpeedCurrent,spawn_x=TMain.spawnTileX*16,spawn_y=TMain.spawnTileY*16,auto_save=TMain.autoSave,paused=TMain.gamePaused,game_active=TMain.instance!=null&&TMain.instance.IsActive,update_count=TMain.GameUpdateCount},
            probe=new {feature=Probe,before=Before,after=After,armed=Armed},
            render=Companion.RenderCounters(),
            entities=new {npcs=TMain.npc.Count(n=>n.active),items=TMain.item.Count(i=>i.active)},
            test_active=Active};
    }
    internal static void Restore()
    {
        if(!Active)return;
        Player p=Owner;Armed=false;
        if(ReferenceEquals(p,TMain.player[TMain.myPlayer]))
        {
            for(int i=0;i<Inventory.Length;i++)p.inventory[i]=Inventory[i];
            for(int i=0;i<Armor.Length;i++)p.armor[i]=Armor[i];
            Array.Copy(BuffTypes,p.buffType,BuffTypes.Length);Array.Copy(BuffTimes,p.buffTime,BuffTimes.Length);
            p.position=Position;p.velocity=Velocity;p.statLife=Health;p.statMana=Mana;p.breath=Breath;p.autoReuseAllWeapons=AutoReuse;
            foreach(int index in FixtureItems)if(index>=0&&index<TMain.item.Length&&TMain.item[index].type==Terraria.ID.ItemID.Wood)TMain.item[index].inner.TurnToAir();
            if(FixtureNPC>=0&&FixtureNPC<TMain.npc.Length&&TMain.npc[FixtureNPC].type==Terraria.ID.NPCID.Bunny)TMain.npc[FixtureNPC].active=false;
            TMain.dayTime=Day;TMain.time=Time;TMain.raining=Raining;TMain.rainTime=RainTime;TMain.maxRaining=Rain;TMain.cloudAlpha=Cloud;TMain.windSpeedTarget=Wind;TMain.windSpeedCurrent=CurrentWind;TMain.bloodMoon=BloodMoon;TMain.eclipse=Eclipse;
        }
        TMain.autoSave=AutoSave;Owner=null;FixtureItems.Clear();FixtureNPC=-1;
    }
}

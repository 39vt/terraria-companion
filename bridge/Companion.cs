using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameInput;
using HarmonyLib;
using TMain = Terraria.Main;

internal static class Companion
{
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static readonly Dictionary<string, object> Settings = new Dictionary<string, object>();
    static readonly ConcurrentQueue<Pending> Queue = new ConcurrentQueue<Pending>();
    static Dictionary<string, object>[] Features;
    static string Status = "{}", LastError = "";
    static int SnapshotCounter;
    static bool Attached, DetachRequested;
    static DateTime LastContact=DateTime.UtcNow;
    static readonly object Lifecycle=new object();
    static SpriteBatch Batch;
    static Texture2D Pixel;
    static TcpListener Listener;
    static Harmony Patches;
    static Player SelfTestPlayer;
    static int HookCalls;
    static readonly Dictionary<Player,bool> OriginalAutoReuse=new Dictionary<Player,bool>();
    static int DrawFrames,PlayerBoxes,NPCBoxes,ItemBoxes,NamesDrawn,HealthBars;
    internal static object RenderCounters() {return new {frames=DrawFrames,players=PlayerBoxes,npcs=NPCBoxes,items=ItemBoxes,names=NamesDrawn,health_bars=HealthBars,error=LastError};}
    static readonly Dictionary<string, int> Buffs = new Dictionary<string, int> {
        {"spelunker",9},{"hunter",17},{"dangersense",111},{"night_owl",12},
        {"shine",11},{"invisibility",10},{"gills",4},{"water_walking",15},
        {"obsidian_skin",1},{"featherfall",8},{"swiftness",3},{"mining",104},{"builder",107},
        {"regeneration",2},{"ironskin",5},{"endurance",114},{"lifeforce",113},{"wrath",117},{"rage",115},{"thorns",14},{"heartreach",105}
    };
    class Pending { public Dictionary<string, object> Request; public string Response; public int State; public ManualResetEvent Done = new ManualResetEvent(false); }
    static bool On(string key) { object v; return Settings.TryGetValue(key,out v) && Convert.ToBoolean(v); }
    internal static bool FeatureOn(string key){return On(key);}
    static float Number(string key) { object v; return Settings.TryGetValue(key,out v) ? Convert.ToSingle(v) : 0; }
    internal static IEnumerable<Dictionary<string,object>> MenuFeatures {get{return Features;}}
    internal static object MenuValue(string key){return Settings[key];}
    internal static void ResetFromMenu(){ResetControls();}
    internal static void MenuChange(string key,object value)
    {
        if(!InWorld()||TMain.netMode!=0)throw new Exception("Enter a single-player world first");
        var f=Features.FirstOrDefault(feature=>(string)feature["key"]==key);
        if(f==null)throw new Exception("Unknown control");
        string kind=(string)f["kind"];
        if(kind=="action"){Action(key,value,TMain.player[TMain.myPlayer]);return;}
        if(kind=="bool") {if(!(value is bool))throw new Exception("Expected a boolean");}
        else {
            double n=Convert.ToDouble(value);
            if(double.IsNaN(n)||double.IsInfinity(n)||n<Convert.ToDouble(f["min"])||n>Convert.ToDouble(f["max"]))throw new Exception("Value outside supported range");
            value=kind=="int"?(object)Convert.ToInt32(n):n;
        }
        Settings[key]=value;if(key=="wind")TMain.windSpeedTarget=Convert.ToSingle(value);
        if(key=="rain_strength")AdditionalFeatures.SetRain(Convert.ToSingle(value));
    }
    static string Reply(object data) { return new JavaScriptSerializer().Serialize(data); }

    internal static void ConfigureContentPath()
    {

        Type location=typeof(Vector2).Assembly.GetType("Microsoft.Xna.Framework.TitleLocation",true);
        FieldInfo field=location.GetField("_titleLocation",BindingFlags.Static|BindingFlags.NonPublic);
        if(field==null) throw new MissingFieldException("Unsupported XNA TitleLocation implementation");
        field.SetValue(null,Launcher.Install);
    }

    internal static void Validate()
    {

        foreach (Type t in new [] {typeof(TMain),typeof(Player),typeof(Item),typeof(NPC),typeof(SpriteBatch),typeof(EntitySource_DebugCommand)})
            Console.WriteLine(t.FullName + " | " + t.Assembly.GetName().Version);
        foreach (string name in new [] {"OnTickForThirdPartySoftwareOnly","OnPostDraw"})
            if (typeof(TMain).GetEvent(name) == null) throw new MissingMemberException(name);
        using(Stream asset=TitleContainer.OpenStream("Content/PixelShader.xnb"))
            if(asset.ReadByte()!='X'||asset.ReadByte()!='N'||asset.ReadByte()!='B') throw new IOException("XNA asset path test failed");
        Console.WriteLine("Exact binary SHA-256, dependencies and update/draw hooks validated.");
    }

    internal static void Run()
    {
        LoadCatalog();
        OverlayMenu.Initialize();
        InstallPatches();
        TMain.OnTickForThirdPartySoftwareOnly += Tick;
        TMain.OnPostDraw += Draw;
        StartServer();
        try { Launcher.Game.EntryPoint.Invoke(null, new object[] { new string[0] }); }
        finally { Listener.Stop(); Patches.UnpatchAll("local.terraria.python-companion"); }
    }

    internal static void ScheduleAttach()
    {
        lock(Lifecycle)
        {
            if(Attached) return;
            TMain.OnTickForThirdPartySoftwareOnly-=AttachOnTick;
            TMain.OnTickForThirdPartySoftwareOnly+=AttachOnTick;
        }
    }
    static void AttachOnTick()
    {
        TMain.OnTickForThirdPartySoftwareOnly-=AttachOnTick;
        try
        {
            if(Attached) return;
            LoadCatalog(); StartServer(0); OverlayMenu.Initialize(); InstallPatches();
            DetachRequested=false;Attached=true;LastContact=DateTime.UtcNow;
            TMain.OnTickForThirdPartySoftwareOnly+=Tick;
            TMain.OnPostDraw+=Draw;
            File.WriteAllText(Path.Combine(Launcher.Runtime,"attached-pid.txt"),System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
        }
        catch(Exception ex)
        {
            if(Listener!=null) Listener.Stop();
            if(Patches!=null)Patches.UnpatchAll("local.terraria.python-companion");
            File.WriteAllText(Path.Combine(Launcher.Runtime,"attach-error.txt"),ex.ToString());
        }
    }
    static void ResetControls()
    {
        foreach(var pair in OriginalAutoReuse.ToArray()) pair.Key.autoReuseAllWeapons=pair.Value;
        OriginalAutoReuse.Clear();
        foreach(var f in Features) if((string)f["kind"]!="action") Settings[(string)f["key"]]=f["default"];
        LastError="";
        AdditionalFeatures.Stop();
    }
    static void DetachOnTick()
    {
        ResetControls();
        TMain.OnTickForThirdPartySoftwareOnly-=Tick;
        TMain.OnPostDraw-=Draw;
        OverlayMenu.Dispose();
        if(Patches!=null)Patches.UnpatchAll("local.terraria.python-companion");
        LiveDiagnostics.Restore();
        if(Batch!=null){Batch.Dispose();Batch=null;}
        if(Pixel!=null){Pixel.Dispose();Pixel=null;}
        Attached=false;DetachRequested=false;

        TcpListener oldListener=Listener;
        ThreadPool.QueueUserWorkItem(delegate {Thread.Sleep(200);if(oldListener!=null)oldListener.Stop();});
    }

    static void LoadCatalog()
    {
        string catalog = Path.Combine(Launcher.Workspace,"companion","features.json");
        Features = Json.Deserialize<Dictionary<string,object>[]>(File.ReadAllText(catalog));
        Settings.Clear();
        foreach (var f in Features) if ((string)f["kind"] != "action") Settings[(string)f["key"]] = f["default"];
    }

    static void StartServer(int port=18777)
    {
        Listener = new TcpListener(IPAddress.Loopback, port);
        Listener.Start(8);
        File.WriteAllText(Path.Combine(Launcher.Runtime,"bridge-token.txt"),Launcher.Token);
        File.WriteAllText(Path.Combine(Launcher.Runtime,"bridge-port.txt"),((IPEndPoint)Listener.LocalEndpoint).Port.ToString());
        var thread = new Thread(Serve); thread.IsBackground = true; thread.Start();
    }

    internal static void TransportTest()
    {
        LoadCatalog(); StartServer(0);
        try { for(int i=0;i<800;i++) { Tick(); Thread.Sleep(20); } }
        finally { Listener.Stop(); }
    }

    internal static void SelfTest()
    {
        Validate(); LoadCatalog();
        var p=new Player();
        p.statLife=1;p.statLifeMax2=400;p.statMana=1;p.statManaMax2=200;
        p.breath=1;p.breathMax=200;p.wingTime=0;p.wingTimeMax=120;p.rocketTime=0;p.rocketTimeMax=7;
        foreach(string key in new [] {"god_mode","infinite_health","infinite_mana","infinite_breath","infinite_flight","no_fall_damage","auto_reuse","info_accessories"}) Settings[key]=true;
        Settings["run_speed"]=12; Settings["reach"]=20;
        Apply(p);
        if(p.statLife!=400||p.statMana!=200||p.breath!=200||p.wingTime!=120||p.rocketTime!=7||!p.immune||p.immuneTime<30||!p.noFallDmg||!p.autoReuseAllWeapons||p.maxRunSpeed!=12||p.blockRange!=20||!p.accOreFinder) throw new Exception("Player control test failed");
        InstallPatches();SelfTestPlayer=p;
        p.ResetEffects();
        if(HookCalls==0||!p.noFallDmg||p.blockRange!=20||!p.accOreFinder) throw new Exception("ResetEffects postfix did not restore enabled controls");
        Settings["no_fall_damage"]=false;Settings["auto_reuse"]=false;p.ResetEffects();
        if(p.noFallDmg||p.autoReuseAllWeapons) throw new Exception("Disabled effects did not restore baseline");
        OverlayMenu.TestTextInput();
        Console.WriteLine("PASS: patched IME search routing, backspace, replace, numeric fields, gameplay keyboard isolation and release on close.");
        SelfTestPlayer=null;Patches.UnpatchAll("local.terraria.python-companion");
        p.statLife=5;Action("heal",null,p);if(p.statLife!=p.statLifeMax2)throw new Exception("Heal test failed");
        p.statMana=5;Action("restore_mana",null,p);if(p.statMana!=p.statManaMax2)throw new Exception("Mana test failed");
        foreach(var buff in Buffs) { p.AddBuff(buff.Value,120,false); if(!p.buffType.Contains(buff.Value)) throw new Exception("Buff test failed: "+buff.Key); }
        foreach(string key in new [] {"no_knockback","fire_walk","ice_skate","climb_walls","flipper"})Settings[key]=true;
        Apply(p);if(!p.noKnockback||!p.fireWalk||!p.iceSkate||p.spikedBoots!=2||!p.accFlipper)throw new Exception("Additional ability control test failed");
        AdditionalFeatures.Handle("apply_buff",new Dictionary<string,object>{{"id",5},{"seconds",30}},p);
        if(!p.buffType.Contains(5))throw new Exception("Buff picker failed to apply");
        AdditionalFeatures.Handle("remove_buff",new Dictionary<string,object>{{"id",5}},p);
        if(p.buffType.Contains(5))throw new Exception("Buff picker failed to remove");
        bool rejected=false;
        try {Action("spawn_item",new Dictionary<string,object>{{"id",0},{"stack",1}},p);}catch(Exception){rejected=true;}
        if(!rejected) throw new Exception("Invalid item accepted");
        rejected=false;
        try {Action("teleport",new Dictionary<string,object>{{"x",-1},{"y",-1}},p);}catch(Exception){rejected=true;}
        if(!rejected) throw new Exception("Invalid coordinates accepted");
        rejected=false;try{AdditionalFeatures.Handle("spawn_npc",new Dictionary<string,object>{{"id",-1},{"count",1}},p);}catch{rejected=true;}if(!rejected)throw new Exception("Invalid NPC accepted");
        Console.WriteLine("PASS: real Player effects and patched ResetEffects, heal/mana, "+Buffs.Count+" buff toggles, five extra abilities, buff picker apply/remove and invalid item/NPC/coordinate rejection. No world loaded or saved.");
    }

    static void InstallPatches()
    {
        Patches=new Harmony("local.terraria.python-companion");
        var hook=new HarmonyMethod(typeof(Companion).GetMethod("AfterPlayerEffects",BindingFlags.Static|BindingFlags.NonPublic));
        Patches.Patch(typeof(Player).GetMethod("ResetEffects"),postfix:hook);
        Patches.Patch(typeof(Player).GetMethod("UpdateEquips"),postfix:hook);
        Patches.Patch(typeof(PlayerInput).GetMethod("UpdateInput"),postfix:new HarmonyMethod(typeof(OverlayMenu).GetMethod("SuppressInput",BindingFlags.Static|BindingFlags.NonPublic)));
        Patches.Patch(typeof(ReLogic.Localization.IME.PlatformIme).GetMethod("OnKeyPress",BindingFlags.Instance|BindingFlags.NonPublic),prefix:new HarmonyMethod(typeof(OverlayMenu).GetMethod("TextInputPrefix",BindingFlags.Static|BindingFlags.NonPublic)));
        Patches.Patch(typeof(ReLogic.Localization.IME.PlatformIme).Assembly.GetType("ReLogic.Localization.IME.WindowsIme",true).GetMethod("PreFilterMessage"),prefix:new HarmonyMethod(typeof(OverlayMenu).GetMethod("ImeMessagePrefix",BindingFlags.Static|BindingFlags.NonPublic)));
        Patches.Patch(typeof(PlayerInput).GetMethod("KeyboardInput",BindingFlags.Static|BindingFlags.NonPublic),prefix:new HarmonyMethod(typeof(OverlayMenu).GetMethod("KeyboardInputPrefix",BindingFlags.Static|BindingFlags.NonPublic)));
        Patches.Patch(typeof(TMain).GetMethod("DoUpdate_HandleInput",BindingFlags.Instance|BindingFlags.NonPublic),postfix:new HarmonyMethod(typeof(OverlayMenu).GetMethod("ClearGameKeyboard",BindingFlags.Static|BindingFlags.NonPublic)));
        Patches.Patch(typeof(TMain).GetMethod("HandleIME"),postfix:new HarmonyMethod(typeof(OverlayMenu).GetMethod("EnsureTextService",BindingFlags.Static|BindingFlags.NonPublic)));
        Patches.Patch(typeof(TMain).GetMethod("CanPauseGame",BindingFlags.Static|BindingFlags.NonPublic),prefix:new HarmonyMethod(typeof(OverlayMenu).GetMethod("CanPausePrefix",BindingFlags.Static|BindingFlags.NonPublic)));
        Patches.Patch(typeof(Player).GetMethod("ItemCheck",Type.EmptyTypes),prefix:new HarmonyMethod(typeof(OverlayMenu).GetMethod("ItemCheckPrefix",BindingFlags.Static|BindingFlags.NonPublic)));
        Patches.Patch(typeof(TMain).GetMethod("UpdateTime",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic),prefix:new HarmonyMethod(typeof(AdditionalFeatures).GetMethod("FreezeTimePrefix",BindingFlags.Static|BindingFlags.NonPublic)));
    }

    static void AfterPlayerEffects(Player __instance)
    {
        HookCalls++;
        OverlayMenu.SuppressInput();
        if(ReferenceEquals(__instance,SelfTestPlayer) || (InWorld()&&TMain.netMode==0&&ReferenceEquals(__instance,TMain.player[TMain.myPlayer])&&!__instance.dead))
        {
            try { Apply(__instance); } catch(Exception ex) {LastError="Player effects: "+ex.Message;}
        }
    }

    static void Serve()
    {
        while (true)
        {
            try
            {
                using (TcpClient client = Listener.AcceptTcpClient())
                {
                    client.ReceiveTimeout=2000; client.SendTimeout=2000;
                    using (var stream=client.GetStream())
                    using (var reader=new StreamReader(stream,Encoding.UTF8,false,1024,true))
                    using (var writer=new StreamWriter(stream,new UTF8Encoding(false),1024,true))
                    {
                        string line=ReadBounded(reader);
                        string response;
                        try
                        {
                            var req=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(line);
                            if (!req.ContainsKey("token") || (string)req["token"] != Launcher.Token) throw new Exception("Authentication failed");
                            LastContact=DateTime.UtcNow;
                            string op=(string)req["op"];
                            if (op=="features") response=Reply(new {ok=true,features=Features});
                            else if (op=="status") response=Status;
                            else
                            {
                                var pending=new Pending {Request=req}; Queue.Enqueue(pending);
                                if (!pending.Done.WaitOne(1500))
                                {
                                    if (Interlocked.CompareExchange(ref pending.State,2,0)==0)
                                        throw new Exception("Game update paused; command cancelled. Focus Terraria and retry.");

                                    if (!pending.Done.WaitOne(1500)) throw new Exception("Command executing; result not yet available. Check game status before retrying.");
                                }
                                response=pending.Response;
                            }
                        }
                        catch (Exception ex) {response=Reply(new {ok=false,error=ex.Message});}
                        writer.WriteLine(response); writer.Flush();
                    }
                }
            }
            catch (SocketException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (Exception ex) { LastError=ex.Message; }
        }
    }

    static string ReadBounded(StreamReader reader)
    {
        var b=new StringBuilder(); int c;
        while ((c=reader.Read())>=0 && c!='\n') { if(b.Length>=16384) throw new IOException("Request too large"); b.Append((char)c); }
        return b.ToString();
    }

    static bool InWorld() { return !TMain.gameMenu && TMain.myPlayer>=0 && TMain.myPlayer<TMain.player.Length && TMain.player[TMain.myPlayer]!=null && TMain.player[TMain.myPlayer].active; }
    static void Tick()
    {
        if(DetachRequested) {DetachOnTick();return;}
        OverlayMenu.Update();
        AdditionalFeatures.Update();
        if(!OverlayMenu.OwnsSession&&(DateTime.UtcNow-LastContact).TotalSeconds>10) {ResetControls();LiveDiagnostics.Restore();LastContact=DateTime.UtcNow;}
        Pending pending;
        int commands=0;
        while(commands++<16 && Queue.TryDequeue(out pending))
        {
            if (Interlocked.CompareExchange(ref pending.State,1,0)!=0) continue;
            try
            {
                string operation=Convert.ToString(pending.Request["op"]);
                if(operation=="menu") {OverlayMenu.SetOpen(Convert.ToBoolean(pending.Request["value"]));pending.Response=Reply(new {ok=true,overlay=OverlayMenu.State});continue;}
                if(operation=="inspect") {pending.Response=Reply(LiveDiagnostics.Inspect());continue;}
                if(operation=="test") {pending.Response=Reply(LiveDiagnostics.Command((Dictionary<string,object>)pending.Request["value"]));continue;}
                if(operation=="reset"||operation=="detach")
                {
                    ResetControls();if(operation=="detach")DetachRequested=true;
                    pending.Response=Reply(new {ok=true,operation=operation});continue;
                }
                if(!InWorld()) throw new Exception("Enter a world before applying controls.");
                if(TMain.netMode!=0) throw new Exception("This bridge supports single-player worlds only.");
                var req=pending.Request; string key=Convert.ToString(req["key"]);
                object value=req.ContainsKey("value")?req["value"]:null;
                var feature=Features.FirstOrDefault(f=>(string)f["key"]==key);
                if(feature==null) throw new Exception("Unknown feature: "+key);
                string kind=(string)feature["kind"];
                if((string)req["op"]=="set" && kind!="action")
                {
                    if(kind=="bool") { if(!(value is bool)) throw new Exception("Expected boolean"); }
                    else {
                        double n=Convert.ToDouble(value);
                        if(double.IsNaN(n)||double.IsInfinity(n)||n<Convert.ToDouble(feature["min"])||n>Convert.ToDouble(feature["max"])) throw new Exception("Value outside supported range");
                        value=kind=="int"?(object)Convert.ToInt32(n):n;
                    }
                    Settings[key]=value;
                    if(key=="wind") TMain.windSpeedTarget=Convert.ToSingle(value);
                    if(key=="rain_strength")AdditionalFeatures.SetRain(Convert.ToSingle(value));
                }
                else if((string)req["op"]=="action" && kind=="action") Action(key,value,TMain.player[TMain.myPlayer]);
                else throw new Exception("Operation does not match feature type");
                pending.Response=Reply(new {ok=true,key=key,value=value});
            }
            catch(Exception ex) {pending.Response=Reply(new {ok=false,error=ex.Message});}
            finally {pending.Done.Set();}
        }
        try
        {
            bool world=InWorld(); Player p=world?TMain.player[TMain.myPlayer]:null;
            if(world && TMain.netMode==0 && !p.dead) Apply(p);
            if(++SnapshotCounter%12!=0) return;
            if(world)Settings["wind"]=TMain.windSpeedTarget;
            Status=Reply(new {ok=true,connected=true,in_world=world,net_mode=TMain.netMode,paused=TMain.gamePaused,active=TMain.instance!=null&&TMain.instance.IsActive,pid=System.Diagnostics.Process.GetCurrentProcess().Id,version="1.4.6.2",generation=typeof(Companion).Assembly.GetName().Name,
                player=p==null?null:new {name=p.name,health=p.statLife,max_health=p.statLifeMax2,mana=p.statMana,max_mana=p.statManaMax2,x=p.position.X,y=p.position.Y},
                settings=Settings,features=Features,overlay=OverlayMenu.State,additional=AdditionalFeatures.State,error=LastError});
        }
        catch(Exception ex) {LastError=ex.Message; Status=Reply(new {ok=false,error=LastError});}
    }

    static void Apply(Player p)
    {
        LiveDiagnostics.PreApply(p);
        foreach(var pair in Buffs) if(On(pair.Key)) p.AddBuff(pair.Value,120,false);
        if(On("god_mode")) {p.immune=true;p.immuneTime=Math.Max(p.immuneTime,30);p.statLife=p.statLifeMax2;}
        if(On("infinite_health")) p.statLife=p.statLifeMax2;
        if(On("infinite_mana")) {p.statMana=p.statManaMax2;p.manaRegenDelay=0;}
        if(On("infinite_breath")) p.breath=p.breathMax;
        if(On("infinite_flight")) {p.wingTime=p.wingTimeMax;p.rocketTime=p.rocketTimeMax;}
        if(On("no_fall_damage")) p.noFallDmg=true;
        if(On("auto_reuse"))
        {
            if(!OriginalAutoReuse.ContainsKey(p)) OriginalAutoReuse[p]=p.autoReuseAllWeapons;
            p.autoReuseAllWeapons=true;
        }
        else if(OriginalAutoReuse.ContainsKey(p))
        {
            p.autoReuseAllWeapons=OriginalAutoReuse[p];OriginalAutoReuse.Remove(p);
        }
        if(On("info_accessories")) {p.accCompass=1;p.accDepthMeter=1;p.accWatch=3;p.accWeatherRadio=true;p.accJarOfSouls=true;p.accCalendar=true;p.accThirdEye=true;p.accStopwatch=true;p.accOreFinder=true;p.accCritterGuide=true;p.accDreamCatcher=true;}
        if(Number("run_speed")>0) {p.maxRunSpeed=Number("run_speed");p.accRunSpeed=Number("run_speed");}
        if(Number("reach")>0) p.blockRange=(int)Number("reach");
        AdditionalFeatures.ApplyPlayer(p);
        LiveDiagnostics.PostApply(p);
    }

    static void Action(string key,object value,Player p)
    {
        if(p.dead) throw new Exception("Player is dead; respawn first.");
        if(AdditionalFeatures.Handle(key,value,p))return;
        switch(key)
        {
            case "heal": p.statLife=p.statLifeMax2; break;
            case "restore_mana": p.statMana=p.statManaMax2; break;
            case "clear_debuffs": for(int i=p.buffType.Length-1;i>=0;i--) if(p.buffType[i]>0 && TMain.debuff[p.buffType[i]]) p.DelBuff(i); break;
            case "teleport_spawn": p.Teleport(new Vector2(TMain.spawnTileX*16,TMain.spawnTileY*16-p.height),0,0); break;
            case "teleport":
                var pos=(Dictionary<string,object>)value; float x=Convert.ToSingle(pos["x"]),y=Convert.ToSingle(pos["y"]);
                if(float.IsNaN(x)||float.IsNaN(y)||float.IsInfinity(x)||float.IsInfinity(y)||x<32||y<32||x>TMain.maxTilesX*16-64||y>TMain.maxTilesY*16-64) throw new Exception("Pixel coordinates must be inside world bounds.");
                p.Teleport(new Vector2(x,y),0,0); break;
            case "spawn_item":
                var item=(Dictionary<string,object>)value; int id=Convert.ToInt32(item["id"]),stack=Convert.ToInt32(item["stack"]);
                if(id<=0||id>=Terraria.ID.ItemID.Count) throw new Exception("Invalid item ID");
                var sample=new Item();sample.SetDefaults(id);
                if(stack<1||stack>sample.maxStack) throw new Exception("Stack must be between 1 and "+sample.maxStack);
                p.QuickSpawnItem(new EntitySource_DebugCommand(),id,stack);break;
            case "dawn": TMain.dayTime=true;TMain.time=0;break;
            case "noon": TMain.dayTime=true;TMain.time=27000;break;
            case "dusk": TMain.dayTime=false;TMain.time=0;break;
            case "midnight": TMain.dayTime=false;TMain.time=16200;break;
            case "rain_start": TMain.StartRain(true,null,false);break;
            case "rain_stop": TMain.StopRain(true);break;
            default: throw new Exception("Action not implemented");
        }
    }

    static void Draw(GameTime time)
    {
        DrawFrames++;PlayerBoxes=0;NPCBoxes=0;ItemBoxes=0;NamesDrawn=0;HealthBars=0;
        if(!InWorld()||TMain.netMode!=0)return;
        bool begun=false;
        try
        {
            if(Batch==null) Batch=new SpriteBatch(TMain.instance.GraphicsDevice);
            if(Pixel==null) {Pixel=new Texture2D(TMain.instance.GraphicsDevice,1,1);Pixel.SetData(new [] {Color.White});}
            Batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.PointClamp,DepthStencilState.None,RasterizerState.CullNone,null,TMain.GameViewMatrix.TransformationMatrix); begun=true;
            Player local=TMain.player[TMain.myPlayer];float range=Number("esp_range");
            if(On("player_esp")) foreach(Player p in TMain.player) if(p.active && !p.dead && Vector2.Distance(p.Center,local.Center)<range) {Box(p,p.name,p.statLife,p.statLifeMax2,Color.LightSkyBlue);PlayerBoxes++;}
            if(On("npc_esp")) foreach(NPC n in TMain.npc) if(n.active && Vector2.Distance(n.Center,local.Center)<range) {Box(n,n.FullName,n.life,n.lifeMax,n.friendly?Color.LightGreen:Color.Salmon);NPCBoxes++;}
            if(On("item_esp")) foreach(WorldItem i in TMain.item) if(i.active && Vector2.Distance(i.Center,local.Center)<range) {Box(i,i.Name+" x"+i.stack,0,0,Color.Gold);ItemBoxes++;}
        }
        catch(Exception ex) {LastError="Overlay: "+ex.Message;}
        finally {if(begun)try{Batch.End();}catch(Exception ex){LastError="Overlay end: "+ex.Message;}}
        try{OverlayMenu.Draw(time);}catch(Exception ex){LastError="Menu: "+ex.ToString();}
    }
    static void Box(Entity entity,string name,int life,int maxLife,Color color)
    {
        Vector2 pos=entity.position-TMain.screenPosition;
        int x=(int)pos.X,y=(int)pos.Y,w=Math.Max(entity.width,8),h=Math.Max(entity.height,8);
        var pixel=Pixel;
        Batch.Draw(pixel,new Rectangle(x,y,w,1),color);Batch.Draw(pixel,new Rectangle(x,y+h,w,1),color);
        Batch.Draw(pixel,new Rectangle(x,y,1,h),color);Batch.Draw(pixel,new Rectangle(x+w,y,1,h),color);
        if(On("esp_names")) {Utils.DrawBorderString(Batch,name,new Vector2(x,y-18),color,0.65f,0,0,-1);NamesDrawn++;}
        if(On("esp_health") && maxLife>0) {Batch.Draw(pixel,new Rectangle(x,y+h+3,w,3),Color.DarkRed);Batch.Draw(pixel,new Rectangle(x,y+h+3,(int)(w*MathHelper.Clamp((float)life/maxLife,0,1)),3),Color.LimeGreen);HealthBars++;}
    }
}

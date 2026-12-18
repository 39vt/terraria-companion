using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using ReLogic.OS;
using ReLogic.Localization.IME;
using TMain=Terraria.Main;
using Drawing=System.Drawing;

internal static class OverlayMenu
{
    static readonly string[] Tabs={"Quick","Visuals","Player","World","Library"};
    static readonly HashSet<string> Favorites=new HashSet<string>{"heal","spelunker","cursor_teleport","teleport_spawn","god_mode","spawn_item"};
    static readonly HashSet<string> Collapsed=new HashSet<string>();
    static string GlobalFilter="",Help="";
    static bool SelectAll,PreviousRawMouse,CursorReady,LayoutDirty,ToastError,DrawingContent;
    static double SaveAfter;
    static int LibraryMode;
    static string LoadedLibrary="";
    static readonly Dictionary<string,float> Motion=new Dictionary<string,float>();
    static readonly Stopwatch Clock=Stopwatch.StartNew();
    static SpriteBatch Batch;
    static Texture2D Pixel;
    static AtlasFont Font,TitleFont;
    static RasterizerState ClipState;
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    static bool PreviousInsert;
    static readonly HashSet<Keys> PreviousTextDown=new HashSet<Keys>();
    static string PreviousFocus="";
    static readonly Keys[] TextKeys=Enumerable.Range(8,247).Select(k=>(Keys)k).Where(k=>k==Keys.Back||k==Keys.Tab||k==Keys.Enter||k==Keys.Escape||k==Keys.Space||(k>=Keys.D0&&k<=Keys.Z)||(k>=Keys.NumPad0&&k<=Keys.Divide)||(k>=Keys.OemSemicolon&&k<=Keys.OemQuotes)||k==Keys.LeftShift||k==Keys.RightShift).ToArray();
    static readonly ConcurrentQueue<char> Characters=new ConcurrentQueue<char>();
    static bool SavedIme,SavedWriting;
    static MouseState PreviousMouse;
    static bool Open,Click,MouseDown,Dragging,SavedBlock,BlockOwned,BlockBase;
    static float Reveal,TabFade=1,Indicator,Scroll,MaxScroll;
    static double LastDraw,ToastUntil;
    static string Toast="",Focus="",Slider="",Dialog="",Search="",ItemId="9",Stack="1",TargetX="",TargetY="";
    static Vector2 MousePoint,DragOffset,Position=new Vector2(36,140);
    static Rectangle Panel,Content;
    static int Tab,Wheel,ItemOffset;
    static int MenuFrames,ToggleCount,ClicksHandled;
    static double RepeatAt;
    static Keys RepeatKey;
    static string FilterText=null;
    static List<ItemRow> Items,Filtered=new List<ItemRow>();
    static float Opacity;
    static readonly Color BG=new Color(15,20,29),Card=new Color(23,30,42),Edge=new Color(43,55,72),Ink=new Color(226,234,246),Muted=new Color(132,151,174),Blue=new Color(94,167,255),Green=new Color(95,216,174);
    internal static bool IsOpen {get{return Open;}}
    internal static bool OwnsSession {get;private set;}
    internal static object State {get{return new {open=Open,visible=Reveal>0.01f,reveal=Reveal,tab=Tabs[Tab],width=Panel.Width,height=Panel.Height,x=Panel.X,y=Panel.Y,frames=MenuFrames,toggles=ToggleCount,clicks=ClicksHandled,focus=Focus,scroll=Scroll,message=Toast,search=GlobalFilter,favorites=Favorites.ToArray(),library=LibraryMode,owns_session=OwnsSession};}}

    internal static void Initialize() {OwnsSession=true;PreviousInsert=(GetAsyncKeyState(0x2d)&0x8000)!=0;PreviousMouse=Mouse.GetState();LoadLayout();}
    internal static void SetOpen(bool value)
    {
        if(Open==value)return;
        Open=value;OwnsSession=true;ToggleCount++;Focus="";Dialog="";Slider="";
        ClearCharacters();TMain.clrInput();PreviousTextDown.Clear();PreviousFocus="";SelectAll=false;
        if(value){Click=false;PreviousRawMouse=(GetAsyncKeyState(1)&0x8000)!=0;SavedBlock=TMain.blockInput;BlockOwned=true;TMain.blockInput=true;SavedWriting=PlayerInput.WritingText;SavedIme=Platform.Get<IImeService>().IsEnabled;EnsureTextService();}
        else {ReleaseInput();PlayerInput.WritingText=SavedWriting;if(!SavedIme)Platform.Get<IImeService>().Disable();SaveLayout();}
    }
    static void ReleaseInput(){if(BlockOwned){TMain.blockInput=SavedBlock;BlockOwned=false;}Dragging=false;}
    internal static void Dispose()
    {
        SetOpen(false);ReleaseInput();OwnsSession=false;
        if(Batch!=null){Batch.Dispose();Batch=null;}if(Pixel!=null){Pixel.Dispose();Pixel=null;}
        if(Font!=null){Font.Dispose();Font=null;}if(TitleFont!=null){TitleFont.Dispose();TitleFont=null;}
        if(ClipState!=null){ClipState.Dispose();ClipState=null;}
    }
    internal static void Update()
    {
        MouseState mouse=Mouse.GetState();short insert=GetAsyncKeyState(0x2d);bool insertDown=(insert&0x8000)!=0;
        bool active=TMain.instance!=null&&TMain.instance.IsActive;
        if(active&&((insertDown&&!PreviousInsert)||(insert&1)!=0)){if(AdditionalFeatures.CursorArmed){AdditionalFeatures.CursorArmed=false;CursorReady=false;}else SetOpen(!Open);}
        PreviousInsert=insertDown;
        if(LayoutDirty&&Clock.Elapsed.TotalSeconds>SaveAfter){LayoutDirty=false;SaveLayout();}
        if((TMain.gameMenu||TMain.netMode!=0)&&Open)SetOpen(false);
        if((Open||AdditionalFeatures.CursorArmed)&&active)
        {
            if(Open)TMain.blockInput=true;
            int clientW=Math.Max(1,TMain.instance.Window.ClientBounds.Width),clientH=Math.Max(1,TMain.instance.Window.ClientBounds.Height);
            MousePoint=new Vector2(mouse.X*(float)TMain.screenWidth/clientW,mouse.Y*(float)TMain.screenHeight/clientH);
            short left=GetAsyncKeyState(1);MouseDown=(left&0x8000)!=0;
            bool mousePressed=(left&1)!=0||(MouseDown&&!PreviousRawMouse);
            if(AdditionalFeatures.CursorArmed&&!Open)
            {
                if(!MouseDown)CursorReady=true;
                if(CursorReady&&mousePressed)
                {
                    try{Player p=TMain.player[TMain.myPlayer];AdditionalFeatures.Teleport(p,TMain.MouseWorld-p.Size*.5f);AdditionalFeatures.CursorArmed=false;CursorReady=false;Notify("Teleported to cursor");}
                    catch(Exception ex){NotifyUser(ex.Message,true);}
                }
                PreviousRawMouse=MouseDown;PreviousMouse=mouse;return;
            }
            Click|=mousePressed;PreviousRawMouse=MouseDown;
            Wheel+=mouse.ScrollWheelValue-PreviousMouse.ScrollWheelValue;
            if(!MouseDown){Dragging=false;Slider="";}
            if(Dragging){Position=MousePoint-DragOffset;MarkLayoutDirty();}
            bool control=(GetAsyncKeyState(0x11)&0x8001)!=0;
            if(control&&(GetAsyncKeyState((int)Keys.F)&1)!=0){Focus="filter";SelectAll=true;}
            if(Focus.Length>0)
            {
                if(Focus!=PreviousFocus)
                {
                    PreviousTextDown.Clear();
                    foreach(Keys key in TextKeys)if((GetAsyncKeyState((int)key)&0x8000)!=0)PreviousTextDown.Add(key);
                    PreviousFocus=Focus;
                }
                var down=new List<Keys>();var pressed=new HashSet<Keys>();
                foreach(Keys key in TextKeys){short state=GetAsyncKeyState((int)key);if((state&0x8000)!=0)down.Add(key);if((state&1)!=0)pressed.Add(key);}
                KeyboardState keys=new KeyboardState(down.ToArray());
                foreach(Keys key in TextKeys)
                {
                    bool first=pressed.Contains(key)||(down.Contains(key)&&!PreviousTextDown.Contains(key));
                    bool repeat=(down.Contains(key)&&key==RepeatKey&&Clock.Elapsed.TotalSeconds>=RepeatAt);
                    if(!first&&!repeat)continue;
                    if(control&&key==Keys.F)continue;
                    if(control&&key==Keys.A){SelectAll=true;continue;}
                    if(control&&key==Keys.V){try{InsertText(System.Windows.Forms.Clipboard.GetText());}catch(Exception ex){NotifyUser(ex.Message,true);}continue;}
                    if(control)continue;
                    if(first){RepeatKey=key;RepeatAt=Clock.Elapsed.TotalSeconds+.4;}else RepeatAt=Clock.Elapsed.TotalSeconds+.045;
                    HandleKey(key,keys);
                }
                PreviousTextDown.Clear();foreach(Keys key in down)PreviousTextDown.Add(key);
            }
            else PreviousFocus="";
            char character;while(Characters.TryDequeue(out character))if(Focus.Length>0&&!char.IsControl(character))InsertText(character.ToString());
            SuppressInput();
        }
        PreviousMouse=mouse;
    }
    internal static void SuppressInput()
    {
        if((!Open&&!AdditionalFeatures.CursorArmed)||TMain.instance==null||!TMain.instance.IsActive)return;
        if(!Open){TMain.mouseLeft=false;return;}
        TMain.blockInput=true;
        PlayerInput.WritingText=true;
        TMain.clrInput();
        EnsureTextService();
        foreach(var set in new [] {PlayerInput.Triggers.Current,PlayerInput.Triggers.JustPressed})
            foreach(string key in set.KeyStatus.Keys.ToArray())set.KeyStatus[key]=false;
        TMain.mouseLeft=false;TMain.mouseRight=false;
        if(!TMain.gameMenu&&TMain.myPlayer>=0&&TMain.myPlayer<TMain.player.Length)
        {
            Player p=TMain.player[TMain.myPlayer];if(p!=null){p.mouseInterface=true;p.controlUseItem=false;p.controlUseTile=false;}
        }
    }
    static void ClearCharacters(){char ignored;while(Characters.TryDequeue(out ignored)){} }

    internal static bool TextInputPrefix(char character)
    {
        if(!Open)return true;

        if(Focus.Length>0&&character>127&&!char.IsControl(character))Characters.Enqueue(character);
        return false;
    }
    internal static bool ImeMessagePrefix(ref System.Windows.Forms.Message message,ref bool __result)
    {
        if(!Open||message.Msg!=0x0102)return true;
        TextInputPrefix((char)message.WParam.ToInt32());
        __result=true;return false;
    }
    internal static void EnsureTextService(){if(Open)Platform.Get<IImeService>().Enable();}
    internal static bool KeyboardInputPrefix(ref bool __result)
    {
        if(!Open)return true;
        __result=false;return false;
    }
    internal static void ClearGameKeyboard()
    {
        if(!Open)return;
        TMain.keyState=new KeyboardState();TMain.oldKeyState=new KeyboardState();
        SuppressInput();
    }
    internal static void TestTextInput()
    {
        var ime=new TestIme();int gameCharacters=0;ime.AddKeyListener(c=>gameCharacters++);
        try
        {
            Open=false;ime.Send('a');if(gameCharacters!=1)throw new Exception("Closed menu swallowed game text");
            Open=true;Focus="filter";GlobalFilter="";
            HandleKey(Keys.T,new KeyboardState(Keys.LeftShift));
            foreach(Keys key in new[]{Keys.O,Keys.R,Keys.C,Keys.H,Keys.Space,Keys.D4,Keys.D2})HandleKey(key,new KeyboardState());
            char character;while(Characters.TryDequeue(out character))InsertText(character.ToString());
            if(GlobalFilter!="Torch 42"||gameCharacters!=1)throw new Exception("Overlay search routing failed");
            var message=System.Windows.Forms.Message.Create(IntPtr.Zero,0x0102,new IntPtr('x'),IntPtr.Zero);bool handled=false;
            if(ImeMessagePrefix(ref message,ref handled)||!handled)throw new Exception("Window character interception failed");
            while(Characters.TryDequeue(out character))InsertText(character.ToString());
            if(GlobalFilter!="Torch 42")throw new Exception("Duplicate ASCII text was accepted");
            HandleKey(Keys.Back,new KeyboardState());if(GlobalFilter!="Torch 4")throw new Exception("Search backspace failed");
            SelectAll=true;InsertText("iron");if(GlobalFilter!="iron")throw new Exception("Search replace failed");
            Focus="stack";Stack="";HandleKey(Keys.X,new KeyboardState());HandleKey(Keys.D7,new KeyboardState());while(Characters.TryDequeue(out character))InsertText(character.ToString());
            if(Stack!="7")throw new Exception("Numeric field routing failed");
            Focus="";ime.Send('z');if(!Characters.IsEmpty||gameCharacters!=1)throw new Exception("Unfocused overlay leaked text");
            var keyboard=typeof(PlayerInput).GetMethod("KeyboardInput",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            if((bool)keyboard.Invoke(null,null))throw new Exception("Overlay keyboard isolation failed");
            Open=false;ime.Send('b');if(gameCharacters!=2)throw new Exception("Closing did not release text input");
        }
        finally{Open=false;Focus="";GlobalFilter="";Stack="1";SelectAll=false;ClearCharacters();ime.Dispose();}
    }
    sealed class TestIme:PlatformIme
    {
        public override string CompositionString{get{return "";}}
        public override bool IsCandidateListVisible{get{return false;}}
        public override uint? SelectedCandidate{get{return null;}}
        public override uint CandidateCount{get{return 0;}}
        public override string GetCandidate(uint index){return "";}
        internal void Send(char character){OnKeyPress(character);}
    }
    internal static bool CanPausePrefix(ref bool __result)
    {
        if(Open&&TMain.instance!=null&&TMain.instance.IsActive&&!TMain.gameMenu&&TMain.netMode==0){__result=false;return false;}
        return true;
    }
    internal static bool ItemCheckPrefix(Player __instance)
    {
        return (!Open&&!AdditionalFeatures.CursorArmed)||TMain.gameMenu||__instance.whoAmI!=TMain.myPlayer;
    }
    static string ReadField(){switch(Focus){case "filter":return GlobalFilter;case "search":return Search;case "id":return ItemId;case "stack":return Stack;case "x":return TargetX;case "y":return TargetY;default:return "";}}
    static void InsertText(string text)
    {
        string current=SelectAll?"":ReadField();SelectAll=false;
        foreach(char c in text)
        {
            if(char.IsControl(c))continue;
            if(Focus!="filter"&&Focus!="search"&&!char.IsDigit(c)&&!((Focus=="x"||Focus=="y")&&(c=='.'||c=='-')))continue;
            if(current.Length<48)current+=c;
        }
        WriteField(current);
    }
    static void WriteField(string text)
    {
        if(text.Length>48)return;
        switch(Focus){case "filter":GlobalFilter=text;Scroll=0;break;case "search":Search=text;ItemOffset=0;break;case "id":ItemId=text;break;case "stack":Stack=text;break;case "x":TargetX=text;break;case "y":TargetY=text;break;}
    }
    static void HandleKey(Keys key,KeyboardState keys)
    {
        if(key==Keys.Escape){Focus="";Dialog="";return;}
        if(key==Keys.Enter)
        {
            if(Focus=="filter"){Focus="";return;}if(Dialog=="teleport")Teleport();else if(Focus=="search"){RefreshItems();if(Filtered.Count>0)ItemId=Filtered[0].Id.ToString();Focus="stack";}else SpawnItem();return;
        }
        if(key==Keys.Tab){Focus=Dialog=="teleport"?(Focus=="x"?"y":"x"):(Focus=="search"?"id":Focus=="id"?"stack":"search");return;}
        string value=ReadField();
        if(key==Keys.Back){if(SelectAll){WriteField("");SelectAll=false;}else if(value.Length>0)WriteField(value.Substring(0,value.Length-1));return;}
        if(key==Keys.LeftShift||key==Keys.RightShift)return;
        if(SelectAll){value="";WriteField("");SelectAll=false;}
        bool shift=keys.IsKeyDown(Keys.LeftShift)||keys.IsKeyDown(Keys.RightShift);
        if(key>=Keys.A&&key<=Keys.Z&&(Focus=="search"||Focus=="filter"))WriteField(value+(char)((shift?'A':'a')+(key-Keys.A)));
        else if(key>=Keys.D0&&key<=Keys.D9)WriteField(value+(char)('0'+(key-Keys.D0)));
        else if(key>=Keys.NumPad0&&key<=Keys.NumPad9)WriteField(value+(char)('0'+(key-Keys.NumPad0)));
        else if(key==Keys.Space&&(Focus=="search"||Focus=="filter"))WriteField(value+" ");
        else if((key==Keys.OemPeriod||key==Keys.Decimal)&&(Focus=="x"||Focus=="y"))WriteField(value+".");
        else if((key==Keys.OemMinus||key==Keys.Subtract)&&(Focus=="x"||Focus=="y"))WriteField(value+"-");
    }

    internal static void Draw(GameTime time)
    {
        double now=Clock.Elapsed.TotalSeconds;float dt=(float)Math.Min(.05,now-LastDraw);LastDraw=now;
        Reveal=Approach(Reveal,Open?1:0,dt*17);TabFade=Approach(TabFade,1,dt*18);
        if(Reveal<.005f){Reveal=0;Click=false;Wheel=0;DrawTaskHint();return;}
        if(TMain.gameMenu)return;
        EnsureGraphics();MenuFrames++;Opacity=Reveal;
        Help="";
        int width=Math.Min(600,TMain.screenWidth-32),height=Math.Min(438,TMain.screenHeight-64);
        Position.X=MathHelper.Clamp(Position.X,16,Math.Max(16,TMain.screenWidth-width-16));
        Position.Y=MathHelper.Clamp(Position.Y,16,Math.Max(16,TMain.screenHeight-height-16));
        Panel=new Rectangle((int)Position.X,(int)(Position.Y+14*(1-Reveal)),width,height);
        Content=new Rectangle(Panel.X+14,Panel.Y+94,Panel.Width-28,Panel.Height-132);
        Batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.LinearClamp,DepthStencilState.None,RasterizerState.CullNone);
        Round(new Rectangle(Panel.X-5,Panel.Y+4,Panel.Width+10,Panel.Height+8),16,Color.Black*.45f);
        Round(Panel,12,BG);Line(Panel.X+18,Panel.Y+1,Panel.Width-36,1,Edge*.7f);
        Text("COMPANION",Panel.X+20,Panel.Y+15,Ink,true);
        Round(new Rectangle(Panel.X+154,Panel.Y+20,5,5),2,Green);
        Text("LIVE",Panel.X+166,Panel.Y+15,Muted);
        Input("filter","Search controls",new Rectangle(Panel.X+212,Panel.Y+10,Panel.Width-322,27),GlobalFilter.Length==0&&Focus!="filter"?"Search / Ctrl+F":GlobalFilter);
        Text("INSERT",Panel.Right-100,Panel.Y+18,Muted);
        Rectangle close=new Rectangle(Panel.Right-35,Panel.Y+10,24,27);
        if(Hit(close))Round(close,6,Edge);
        Text("x",close.X+8,close.Y+4,Hit(close)?Ink:Muted);
        if(Pressed(close))SetOpen(false);
        Rectangle drag=new Rectangle(Panel.X,Panel.Y,Panel.Width-116,45);
        if(Pressed(drag)){Dragging=true;DragOffset=MousePoint-Position;Focus="";}
        float tabW=(Panel.Width-28)/(float)Tabs.Length;
        for(int i=0;i<Tabs.Length;i++)
        {
            Rectangle area=new Rectangle(Panel.X+14+(int)(i*tabW),Panel.Y+51,(int)tabW-4,31);
            float hover=Animate("tab"+i,Hit(area)?1:0,dt);
            if(i==Tab||hover>.01)Round(area,7,new Color(32,45,64)*(i==Tab?1:hover*.7f));
            Text(Tabs[i],area.X+13,area.Y+7,i==Tab?Blue:Muted);
            if(Pressed(area)){Tab=i;Scroll=0;ItemOffset=0;TabFade=0;Focus="";Dialog="";GlobalFilter="";MarkLayoutDirty();}
        }
        Indicator=Approach(Indicator,Tab*tabW,dt*18);
        Line(Panel.X+27+(int)Indicator,Panel.Y+84,(int)tabW-28,2,Blue);
        Batch.End();
        Rectangle saved=TMain.instance.GraphicsDevice.ScissorRectangle;
        TMain.instance.GraphicsDevice.ScissorRectangle=Content;
        Batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.LinearClamp,DepthStencilState.None,ClipState);
        float oldOpacity=Opacity;Opacity*=.4f+.6f*TabFade;
        BlockBase=Dialog.Length>0;
        DrawingContent=true;
        if(GlobalFilter.Length>0)DrawCatalog(dt);else if(Tab==0)DrawQuick(dt);else if(Tab==4)DrawItems();else DrawCatalog(dt);
        BlockBase=false;
        if(Dialog=="teleport")DrawTeleport();
        DrawingContent=false;
        Opacity=oldOpacity;Batch.End();TMain.instance.GraphicsDevice.ScissorRectangle=saved;
        Batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.LinearClamp,DepthStencilState.None,RasterizerState.CullNone);
        Line(Panel.X+16,Panel.Bottom-33,Panel.Width-32,1,Edge*.6f);
        string footer=Clock.Elapsed.TotalSeconds<ToastUntil?Toast:Help.Length>0?Help:AdditionalFeatures.TaskText.Length>0?AdditionalFeatures.TaskText:"* Pin favorites   /   Ctrl+F search   /   Insert hide";
        Text(footer,Panel.X+19,Panel.Bottom-24,Clock.Elapsed.TotalSeconds<ToastUntil?(ToastError?new Color(244,142,142):Green):Muted,false,Panel.Width-110);
        Rectangle reset=new Rectangle(Panel.Right-76,Panel.Bottom-28,58,22);
        if(Hit(reset))Round(reset,5,Edge*.6f);Text("Reset",reset.X+12,reset.Y+3,Muted);
        if(Pressed(reset)){Companion.ResetFromMenu();Notify("Controls reset");}
        if(MaxScroll>Content.Height&&Tab!=4)
        {
            float ratio=Content.Height/MaxScroll;
            Round(new Rectangle(Panel.Right-7,Content.Y,2,Content.Height),1,Edge);
            Round(new Rectangle(Panel.Right-7,Content.Y+(int)(Scroll/MaxScroll*Content.Height),2,Math.Max(18,(int)(Content.Height*ratio))),1,Blue*.65f);
        }

        if(Open){for(int row=0;row<13;row++)Line((int)MousePoint.X+1,(int)MousePoint.Y+row+1,Math.Max(1,(int)(row*.62f)),1,BG);for(int row=0;row<11;row++)Line((int)MousePoint.X,(int)MousePoint.Y+row,Math.Max(1,(int)(row*.6f)),1,Ink);}
        Batch.End();Click=false;Wheel=0;
    }

    static void DrawCatalog(float dt)
    {
        if(Wheel!=0&&Content.Contains((int)MousePoint.X,(int)MousePoint.Y))Scroll=MathHelper.Clamp(Scroll-Wheel*.32f,0,Math.Max(0,MaxScroll-Content.Height));
        int gap=12,colWidth=(Content.Width-gap)/2;float[] heights={0,0};
        string query=GlobalFilter.Trim();
        var groups=Companion.MenuFeatures.Where(f=>query.Length>0?((string)f["label"]).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||((string)f["key"]).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0:(string)f["tab"]==Tabs[Tab]).GroupBy(f=>query.Length>0?(string)f["tab"]+" / "+(string)f["group"]:(string)f["group"]);
        foreach(var group in groups)
        {
            string groupId=Tabs[Tab]+"/"+group.Key;bool collapsed=query.Length==0&&Collapsed.Contains(groupId);
            int column=heights[0]<=heights[1]?0:1;float total=30;
            if(!collapsed)foreach(var f in group)total+=((string)f["kind"]=="int"||(string)f["kind"]=="float")?48:32;
            int x=Content.X+column*(colWidth+gap),y=Content.Y+(int)heights[column]-(int)Scroll;
            Round(new Rectangle(x,y,colWidth,(int)total+7),8,Card);
            Text((collapsed?"> ":"- ")+group.Key.ToUpperInvariant(),x+12,y+10,Muted,false,colWidth-24);int row=y+32;
            if(Pressed(new Rectangle(x,y,colWidth,28))){if(collapsed)Collapsed.Remove(groupId);else Collapsed.Add(groupId);MarkLayoutDirty();}
            if(!collapsed)foreach(var feature in group)
            {
                DrawFeature(feature,new Rectangle(x+9,row,colWidth-18,30),dt);
                row+=((string)feature["kind"]=="int"||(string)feature["kind"]=="float")?48:32;
            }
            heights[column]+=total+19;
        }
        MaxScroll=Math.Max(heights[0],heights[1]);Scroll=MathHelper.Clamp(Scroll,0,Math.Max(0,MaxScroll-Content.Height));
    }
    static void DrawFeature(Dictionary<string,object> f,Rectangle row,float dt)
    {
        string key=(string)f["key"],kind=(string)f["kind"],label=(string)f["label"];
        Rectangle pin=new Rectangle(row.X,row.Y+2,18,25);
        Text("*",pin.X+4,pin.Y+4,Favorites.Contains(key)?new Color(244,196,100):Edge);
        if(Pressed(pin)){if(!Favorites.Add(key))Favorites.Remove(key);MarkLayoutDirty();}
        row=new Rectangle(row.X+20,row.Y,row.Width-20,row.Height);
        if(Hit(row))Help=Description(key,label);
        float hover=Animate("hover"+key,Hit(row)?1:0,dt);
        if(hover>.01)Round(row,5,Edge*(hover*.35f));
        if(kind=="bool")
        {
            bool enabled=Convert.ToBoolean(Companion.MenuValue(key));float value=Animate("value"+key,enabled?1:0,dt);
            Text(label,row.X+4,row.Y+6,enabled?Ink:Muted,false,row.Width-49);
            Rectangle toggle=new Rectangle(row.Right-35,row.Y+7,31,16);
            Round(toggle,8,Color.Lerp(new Color(48,61,78),Blue,value));
            Round(new Rectangle(toggle.X+3+(int)(value*14),toggle.Y+3,10,10),5,Color.Lerp(Muted,Color.White,value));
            if(Pressed(row))Execute(key,!enabled);
        }
        else if(kind=="action")
        {
            Rectangle button=new Rectangle(row.X+2,row.Y+1,row.Width-4,27);Round(button,6,Color.Lerp(new Color(35,47,64),new Color(43,68,99),hover));
            Text(label,button.X+10,button.Y+6,Ink,false,button.Width-28);Text(">",button.Right-18,button.Y+5,Blue);
            if(Pressed(row))
            {
                if(key=="teleport") {Dialog="teleport";TargetX=TMain.player[TMain.myPlayer].position.X.ToString("0",CultureInfo.InvariantCulture);TargetY=TMain.player[TMain.myPlayer].position.Y.ToString("0",CultureInfo.InvariantCulture);Focus="x";}
                else if(key=="spawn_item"||key=="spawn_npc"||key=="apply_buff"||key=="remove_buff")OpenLibrary(key=="spawn_item"?0:key=="spawn_npc"?1:2);
                else Execute(key,null);
            }
        }
        else
        {
            double value=Convert.ToDouble(Companion.MenuValue(key)),min=Convert.ToDouble(f["min"]),max=Convert.ToDouble(f["max"]);
            Text(label,row.X+4,row.Y+2,Muted,false,row.Width-43);Text(value.ToString("0.##",CultureInfo.InvariantCulture),row.Right-42,row.Y+2,Blue);
            Rectangle track=new Rectangle(row.X+5,row.Y+28,row.Width-10,4);
            Rectangle touch=new Rectangle(track.X-3,track.Y-9,track.Width+6,22);
            if(Pressed(touch))Slider=key;
            if(Slider==key&&MouseDown)
            {
                double n=min+MathHelper.Clamp((MousePoint.X-track.X)/track.Width,0,1)*(max-min);
                object change=kind=="int"?(object)(int)Math.Round(n):Math.Round(n,2);Execute(key,change,false);value=Convert.ToDouble(change);
            }
            float fraction=(float)((value-min)/(max-min));Round(track,2,Edge);Round(new Rectangle(track.X,track.Y,(int)(track.Width*fraction),4),2,Blue);
            Round(new Rectangle(track.X+(int)(track.Width*fraction)-4,track.Y-3,10,10),5,Ink);
        }
    }
    static void EnsureItems()
    {
        string library=LibraryMode==0?"items.json":LibraryMode==1?"npcs.json":"buffs.json";
        if(Items!=null&&LoadedLibrary==library)return;
        var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>[]>(File.ReadAllText(Path.Combine(Launcher.Workspace,"companion",library)));
        Items=data.Select(d=>new ItemRow {Id=Convert.ToInt32(d["id"]),Name=Convert.ToString(d["name"])}).ToList();
        LoadedLibrary=library;FilterText=null;
    }
    static void RefreshItems()
    {
        EnsureItems();if(FilterText==Search)return;FilterText=Search;
        string query=Search.Replace(" ","");
        Filtered=Items.Where(i=>i.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||i.Id.ToString()==query).ToList();ItemOffset=0;
    }
    static void DrawItems()
    {
        RefreshItems();int x=Content.X,y=Content.Y,w=Content.Width;
        for(int mode=0;mode<3;mode++)
        {
            Rectangle chip=new Rectangle(x+mode*92,y,86,23);Round(chip,5,mode==LibraryMode?new Color(37,67,104):Card);Text(mode==0?"Items":mode==1?"NPCs":"Buffs",chip.X+12,chip.Y+4,mode==LibraryMode?Blue:Muted);
            if(Pressed(chip)){LibraryMode=mode;Items=null;Search="";ItemId="1";Stack=mode==2?"60":"1";Focus="";ItemOffset=0;TabFade=0;}
        }
        Text(Filtered.Count+" matches",x+w-100,y+3,Muted);
        Input("search","Search library",new Rectangle(x,y+29,w,30),Search.Length==0&&Focus!="search"?"Search by name or ID...":Search);
        int listY=y+65,listHeight=Content.Height-123,rows=Math.Max(1,listHeight/26);
        if(Wheel!=0&&Content.Contains((int)MousePoint.X,(int)MousePoint.Y))ItemOffset=Math.Max(0,Math.Min(Math.Max(0,Filtered.Count-rows),ItemOffset-Wheel/120*3));
        for(int index=0;index<rows&&index+ItemOffset<Filtered.Count;index++)
        {
            ItemRow item=Filtered[index+ItemOffset];Rectangle row=new Rectangle(x,listY+index*26,w,24);
            if(ItemId==item.Id.ToString()||Hit(row))Round(row,5,ItemId==item.Id.ToString()?new Color(30,58,88):Card);
            Text(item.Id.ToString(),x+10,row.Y+4,Blue);Text(item.Name,x+65,row.Y+4,Ink,false,w-90);
            if(Pressed(row)){ItemId=item.Id.ToString();Focus="";}
        }
        int bottom=Content.Bottom-43;
        Input("id","ID",new Rectangle(x,bottom,110,32),ItemId);Input("stack",LibraryMode==2?"Seconds":"Count",new Rectangle(x+122,bottom,100,32),Stack);
        Text("ID",x+6,bottom-15,Muted);Text(LibraryMode==0?"Stack":LibraryMode==1?"Count":"Seconds",x+128,bottom-15,Muted);
        Rectangle give=new Rectangle(x+236,bottom,w-236,32);Round(give,7,Hit(give)?new Color(66,136,220):new Color(45,103,180));
        Text(LibraryMode==0?"Give item":LibraryMode==1?"Spawn NPC":"Apply buff",give.X+20,give.Y+8,Color.White);
        if(LibraryMode==2){give.Width-=80;Round(new Rectangle(give.Right+8,bottom,72,32),6,Edge);Text("Remove",give.Right+15,bottom+8,Ink);if(Pressed(new Rectangle(give.Right+8,bottom,72,32)))RemoveBuff();}
        if(Pressed(give))SpawnItem();MaxScroll=0;
    }
    static void DrawTeleport()
    {
        Rectangle box=new Rectangle(Content.X+35,Content.Y+30,Content.Width-70,166);
        Round(new Rectangle(box.X-3,box.Y+5,box.Width+6,box.Height+4),11,Color.Black*.6f);Round(box,9,new Color(28,39,55));
        Text("Teleport",box.X+16,box.Y+14,Ink,true);Text("World pixel coordinates",box.X+16,box.Y+43,Muted);
        Input("x","X",new Rectangle(box.X+16,box.Y+68,(box.Width-45)/2,32),TargetX);
        Input("y","Y",new Rectangle(box.X+29+(box.Width-45)/2,box.Y+68,(box.Width-45)/2,32),TargetY);
        Rectangle go=new Rectangle(box.X+16,box.Y+118,box.Width-110,30),cancel=new Rectangle(box.Right-80,box.Y+118,64,30);
        Round(go,6,new Color(45,103,180));Text("Teleport",go.X+12,go.Y+7,Ink);Round(cancel,6,Edge);Text("Cancel",cancel.X+9,cancel.Y+7,Ink);
        if(Pressed(go))Teleport();if(Pressed(cancel)){Dialog="";Focus="";}
    }
    static void Input(string key,string hint,Rectangle area,string value)
    {
        Round(area,6,new Color(19,27,39));if(Focus==key)Line(area.X+7,area.Bottom-1,area.Width-14,2,Blue);
        string shown=value;if(Focus==key&&(Clock.Elapsed.TotalSeconds%1)<.5)shown+="|";
        Text(shown,area.X+10,area.Y+8,Focus==key?Ink:Muted,false,area.Width-20);
        if(Pressed(area))Focus=key;
    }
    static void SpawnItem(){int id,count;if(!int.TryParse(ItemId,out id)||!int.TryParse(Stack,out count)){NotifyUser("Enter a valid ID and amount",true);return;}Execute(LibraryMode==0?"spawn_item":LibraryMode==1?"spawn_npc":"apply_buff",new Dictionary<string,object>{{"id",id},{LibraryMode==0?"stack":LibraryMode==1?"count":"seconds",count}});}
    static void RemoveBuff(){int id;if(int.TryParse(ItemId,out id))Execute("remove_buff",new Dictionary<string,object>{{"id",id}});else NotifyUser("Enter a valid buff ID",true);}
    static void OpenLibrary(int mode){Tab=4;LibraryMode=mode;Search="";GlobalFilter="";Items=null;ItemId="1";Stack=mode==2?"60":"1";Scroll=0;TabFade=0;Focus="search";}
    static void Teleport(){float x,y;if(!float.TryParse(TargetX,NumberStyles.Float,CultureInfo.InvariantCulture,out x)||!float.TryParse(TargetY,NumberStyles.Float,CultureInfo.InvariantCulture,out y)){Notify("Enter valid pixel coordinates");return;}if(Execute("teleport",new Dictionary<string,object>{{"x",x},{"y",y}})){Dialog="";Focus="";}}
    static bool Execute(string key,object value,bool notify=true)
    {
        try{Companion.MenuChange(key,value);ClicksHandled++;if(notify)Notify("Applied / "+key.Replace('_',' '));return true;}
        catch(Exception ex){NotifyUser(ex.Message,true);return false;}
    }
    static void Notify(string message){NotifyUser(message,false);}
    internal static void NotifyUser(string message,bool error){Toast=message;ToastError=error;ToastUntil=Clock.Elapsed.TotalSeconds+3;}
    internal static void ArmCursor(){CursorReady=false;AdditionalFeatures.CursorArmed=true;SetOpen(false);}
    static string Description(string key,string label)
    {
        if(key=="reveal_map")return "Progressive map reveal; leaves world tiles untouched.";
        if(key=="cursor_teleport")return "Hides menu; click an open destination. Insert cancels.";
        if(key.Contains("waypoint"))return "Waypoints are saved separately for each world.";
        if(key=="freeze_time")return "Stops world clock updates until switched off.";
        if(key.StartsWith("reforge_"))return "Changes the held weapon only if that prefix is valid.";
        if(key=="infinite_flight")return "Refills equipped wings and rockets; equipment required.";
        if(key=="rain_strength")return "0 stops rain; 1 sets maximum rain intensity.";
        return label;
    }
    static void DrawQuick(float dt)
    {
        if(Wheel!=0&&Content.Contains((int)MousePoint.X,(int)MousePoint.Y))Scroll=MathHelper.Clamp(Scroll-Wheel*.32f,0,Math.Max(0,MaxScroll-Content.Height));
        Player p=TMain.player[TMain.myPlayer];int x=Content.X,y=Content.Y-(int)Scroll,w=Content.Width;
        Round(new Rectangle(x,y,w,63),8,Card);Text(p.name,x+13,y+10,Ink,true,w/2);
        Text("HP "+p.statLife+" / "+p.statLifeMax2,x+13,y+37,Muted);Text("Mana "+p.statMana+" / "+p.statManaMax2,x+w/2,y+37,Muted);
        int barW=w/2-28;float hp=Animate("hp",MathHelper.Clamp((float)p.statLife/Math.Max(1,p.statLifeMax2),0,1),dt),mana=Animate("mana",MathHelper.Clamp((float)p.statMana/Math.Max(1,p.statManaMax2),0,1),dt);
        Line(x+13,y+57,barW,2,Edge);Line(x+13,y+57,(int)(barW*hp),2,Green);Line(x+w/2,y+57,barW,2,Edge);Line(x+w/2,y+57,(int)(barW*mana),2,Blue);
        var pinned=Companion.MenuFeatures.Where(f=>Favorites.Contains((string)f["key"])).ToArray();int colWidth=(w-12)/2;
        for(int i=0;i<pinned.Length;i++)
        {
            Rectangle card=new Rectangle(x+(i%2)*(colWidth+12),y+76+(i/2)*62,colWidth,54);Round(card,7,Card);
            DrawFeature(pinned[i],new Rectangle(card.X+7,card.Y+5,card.Width-14,30),dt);
        }
        if(pinned.Length==0)Text("Pin controls with * to build your quick panel.",x+10,y+91,Muted);
        MaxScroll=76+((pinned.Length+1)/2)*62;Scroll=MathHelper.Clamp(Scroll,0,Math.Max(0,MaxScroll-Content.Height));
    }
    static void DrawTaskHint()
    {
        string message=AdditionalFeatures.TaskText;if(message.Length==0)return;
        EnsureGraphics();Opacity=1;int width=360,x=(TMain.screenWidth-width)/2;
        Batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.LinearClamp,DepthStencilState.None,RasterizerState.CullNone);
        Round(new Rectangle(x,98,width,35),8,BG*.94f);Text(message,x+15,109,Blue,false,width-30);Batch.End();
    }
    static string LayoutPath {get{return Path.Combine(Path.GetDirectoryName(Launcher.Runtime),"overlay-layout.json");}}
    static void MarkLayoutDirty(){LayoutDirty=true;SaveAfter=Clock.Elapsed.TotalSeconds+.5;}
    static void LoadLayout()
    {
        if(!File.Exists(LayoutPath))return;
        try
        {
            var config=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(LayoutPath));
            object value;
            if(config.TryGetValue("x",out value))Position.X=Convert.ToSingle(value);
            if(config.TryGetValue("y",out value))Position.Y=Convert.ToSingle(value);
            if(config.TryGetValue("tab",out value)){int index=Array.IndexOf(Tabs,Convert.ToString(value));if(index>=0)Tab=index;}
            if(config.TryGetValue("favorites",out value)){Favorites.Clear();foreach(object key in (System.Collections.IEnumerable)value)Favorites.Add(Convert.ToString(key));}
            if(config.TryGetValue("collapsed",out value)){Collapsed.Clear();foreach(object key in (System.Collections.IEnumerable)value)Collapsed.Add(Convert.ToString(key));}
        }
        catch(Exception ex){NotifyUser("Could not read UI layout: "+ex.Message,true);}
    }
    static void SaveLayout()
    {
        try{File.WriteAllText(LayoutPath,new JavaScriptSerializer().Serialize(new {x=Position.X,y=Position.Y,tab=Tabs[Tab],favorites=Favorites.ToArray(),collapsed=Collapsed.ToArray()}));}
        catch(Exception ex){NotifyUser("Could not save UI layout: "+ex.Message,true);}
    }
    static bool Hit(Rectangle rectangle){return Open&&(!DrawingContent||Content.Contains((int)MousePoint.X,(int)MousePoint.Y))&&rectangle.Contains((int)MousePoint.X,(int)MousePoint.Y);}
    static bool Pressed(Rectangle rectangle)
    {
        if(BlockBase||!Click||!Hit(rectangle))return false;

        if(rectangle.Y>=Content.Y&&rectangle.Y<Panel.Bottom-33&&!Content.Contains((int)MousePoint.X,(int)MousePoint.Y))return false;
        Click=false;return true;
    }
    static float Approach(float value,float target,float rate){return value+(target-value)*(1-(float)Math.Exp(-Math.Max(0,rate)));}
    static float Animate(string key,float target,float dt){float value;Motion.TryGetValue(key,out value);value=Approach(value,target,dt*18);Motion[key]=value;return value;}
    static void EnsureGraphics()
    {
        if(Batch!=null)return;
        GraphicsDevice device=TMain.instance.GraphicsDevice;Batch=new SpriteBatch(device);Pixel=new Texture2D(device,1,1);Pixel.SetData(new [] {Color.White});
        Font=new AtlasFont(device,13,false);TitleFont=new AtlasFont(device,17,true);ClipState=new RasterizerState {ScissorTestEnable=true,CullMode=CullMode.None};
    }
    static void Text(string text,float x,float y,Color color,bool title=false,int maxWidth=1000){(title?TitleFont:Font).Draw(Batch,text,(int)x,(int)y,color*Opacity,maxWidth);}
    static void Line(int x,int y,int w,int h,Color color){if(w>0&&h>0)Batch.Draw(Pixel,new Rectangle(x,y,w,h),color*Opacity);}
    static void Round(Rectangle area,int radius,Color color)
    {
        if(area.Width<=0||area.Height<=0)return;int r=Math.Min(radius,Math.Min(area.Width,area.Height)/2);
        Line(area.X+r,area.Y,area.Width-r*2,area.Height,color);Line(area.X,area.Y+r,r,area.Height-r*2,color);Line(area.Right-r,area.Y+r,r,area.Height-r*2,color);
        for(int y=0;y<r;y++){int inset=r-(int)Math.Sqrt(r*r-(r-y-1)*(r-y-1));Line(area.X+inset,area.Y+y,r-inset,1,color);Line(area.Right-r,area.Y+y,r-inset,1,color);Line(area.X+inset,area.Bottom-y-1,r-inset,1,color);Line(area.Right-r,area.Bottom-y-1,r-inset,1,color);}
    }
    class ItemRow {internal int Id;internal string Name;}
    class AtlasFont : IDisposable
    {
        readonly Texture2D Texture;readonly float[] Advance=new float[95];readonly int Cell=26;
        internal AtlasFont(GraphicsDevice device,float size,bool bold)
        {
            const int width=520,height=130;byte[] pixels;
            using(var bitmap=new Drawing.Bitmap(width,height,Drawing.Imaging.PixelFormat.Format32bppArgb))
            using(var graphics=Drawing.Graphics.FromImage(bitmap))
            using(var font=new Drawing.Font("Segoe UI",size,bold?Drawing.FontStyle.Bold:Drawing.FontStyle.Regular,Drawing.GraphicsUnit.Pixel))
            {
                graphics.Clear(Drawing.Color.Transparent);graphics.TextRenderingHint=Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                for(int i=0;i<95;i++){string c=((char)(i+32)).ToString();Advance[i]=c==" "?size*.34f:graphics.MeasureString(c,font,new Drawing.PointF(),Drawing.StringFormat.GenericTypographic).Width;graphics.DrawString(c,font,Drawing.Brushes.White,(i%20)*Cell+2,(i/20)*Cell+2,Drawing.StringFormat.GenericTypographic);}
                var bits=bitmap.LockBits(new Drawing.Rectangle(0,0,width,height),Drawing.Imaging.ImageLockMode.ReadOnly,Drawing.Imaging.PixelFormat.Format32bppArgb);
                pixels=new byte[width*height*4];Marshal.Copy(bits.Scan0,pixels,0,pixels.Length);bitmap.UnlockBits(bits);
            }
            Color[] data=new Color[width*height];for(int i=0;i<data.Length;i++){byte a=pixels[i*4+3];data[i]=new Color(a,a,a,a);}
            Texture=new Texture2D(device,width,height);Texture.SetData(data);
        }
        internal void Draw(SpriteBatch batch,string text,int x,int y,Color color,int maxWidth)
        {
            float offset=0;foreach(char c in text){int index=(c>=32&&c<=126?c:'?')-32;if(offset+Advance[index]>maxWidth)break;batch.Draw(Texture,new Vector2(x+offset-2,y-2),new Rectangle((index%20)*Cell,(index/20)*Cell,Cell,Cell),color);offset+=Advance[index];}
        }
        public void Dispose(){Texture.Dispose();}
    }
}

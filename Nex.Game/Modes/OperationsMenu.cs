#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

internal sealed class MainMenuScene
{
    private enum Page { Home, Labs, Preferences, About, Exit, Keys }
    private readonly OrbitalConsole orbit=new(ConsoleProfile.Active);
    internal bool LoadingMaps {get;set;}
    internal MenuAction Preparing=>orbit.Transferring && orbit.Selected is 0 or 1
        ? Home[orbit.Selected].Action : MenuAction.None;
    internal CommandGlobe.SurfacePick? CampaignPoint=>orbit.CampaignPoint;
    internal void CancelTransition()=>orbit.Reset();
    private readonly MenuLabels labels=new();
    private bool prepared;
    private bool relief=ConsoleProfile.Active.StartInRelief;
    private float reveal;
    private bool Orbital=>!LabPage && !relief && setup==null;
    private Page page;
    private readonly OpsKeys keys=new();
    // 图钉和文字共用一套入口。首页保留实验室原来的北部山口图钉。
    private readonly record struct Entry(string Label,string Subtitle,int Pin,MenuAction Action=MenuAction.None,char Shortcut=default);
    private static readonly Entry[] Home=[
        new("直接作战","SKIRMISH",0,MenuAction.OpenSkirmish),
        new("战役行动","CAMPAIGN ARCHIVE",1,MenuAction.OpenCampaign),
        new("实验室","LABORATORY",2)
    ];
    private static readonly string[] Labels=Array.ConvertAll(Home,e=>e.Label);
    private static readonly string[] Codes=Array.ConvertAll(Home,e=>e.Subtitle);
    private static readonly Entry[] Lab=[
        new(WeatherLabMap.DisplayName,"PROVING GROUND",0,MenuAction.OpenProvingGround,'4'),
        new("性能测试","STRESS TEST",1,MenuAction.OpenPerfTest),
        new(FrontierMap.DisplayName,"FIELD TEST    /    100 × 100",3,MenuAction.OpenFrontier,'6'),
        new(FrontierVolcano.Name,"FRONTIER    /    VOLCANO",4,MenuAction.OpenFrontierVolcano,'7'),
        new("返回","COMMAND CENTER",2)
    ];
    private Entry[] Entries => LabPage ? Lab : Home;
    private static readonly string[] Bottom=["游戏设置","关于项目","退出游戏"];
    private static readonly (float x,float y)[] Sites=[(.464f,.539f),(.708f,.393f),(.34f,.283f),(.535f,.746f),(.766f,.548f)];
    private static readonly string[] Locations=["西港码头","中央城区","北部山口",FrontierMap.DisplayName,FrontierVolcano.Name];
    private int selected,lastX=-1,lastY=-1;
    private float clock,highlight;
    private bool LabPage=>page==Page.Labs;
    public Faction SelectedFaction { get;set; }=Faction.Allied;
    public AiDifficulty SelectedDifficulty { get;set; }=AiDifficulty.Normal;
    public string? Status { get;set; }
    public void SuppressEscape(){ keys.Suppress(Key.Escape);keys.Suppress(13); }
    internal static string DifficultyName(AiDifficulty d)=>d switch{AiDifficulty.Easy=>"简单",AiDifficulty.Hard=>"困难",AiDifficulty.Nightmare=>"噩梦",_=>"中等"};
    private float ListTop(OpsCanvas g)=>g.H*.5f-(LabPage?(Lab.Length-1)*RowStep*.5f:119);
    private int RowStep=>LabPage?71:88;
    private readonly ReliefCamera camera=new();
    private (float x,float y) Site(OpsCanvas g,int i)=>camera.Pin(g,Sites[Entries[i].Pin]);
    private int Hit(OpsCanvas g)
    {
        for(int i=0;i<Entries.Length;i++)
        {
            var (x,y)=Site(g,i);
            if(g.Hit(74,ListTop(g)+i*RowStep,338,RowStep)||g.Hit(x-26,y-58,52,83))return i;
        }
        for(int i=0;i<Bottom.Length;i++)if(g.Hit(70+136*i,g.H-83,124,47))return Entries.Length+i;
        return -1;
    }
    private FrontierSetup? setup;
    internal FrontierOptions? ReadyFrontier {get;private set;}
    internal void OpenFrontierSetup(bool personal,MenuAction action=MenuAction.OpenFrontier)
    {
        Status=null;
        ReadyFrontier=null;
        try {setup=new FrontierSetup(Ra2Game.ReadFrontierOptions(personal,action));}
        catch(Exception e) when(e is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException)
        {Status="无法读取测试图配置，"+e.Message;}
    }
    internal void ReleaseFrontierSetup()
    {
        setup?.Dispose();
        setup=null;
        ReadyFrontier=null;
    }

    internal void OpenSettings() => Open(Page.Preferences);
    private void Open(Page p)
    {
        if(p==Page.Preferences) Ra2Game.RefreshGraphicsSettings();
        if(p==Page.Keys) CommandSettings.Editor=new KeyboardEditor(KeyBindings.Current);
        if(page==Page.Labs && p==Page.Home) reveal=0;
        page=p;selected=0;highlight=0;Status=null;
    }
    public MenuAction Update(InputState input,float delta,int width,int height)
    {
        keys.Update(input);
        if(CommandSettings.Motion) clock+=delta;
        var g=new OpsCanvas(input,width,height);
        if(prepared && page==Page.Home && Orbital && !orbit.Transferring && !orbit.Expanded && !LoadingMaps &&
            !input.LeftPressed&&!input.RightDown&&!input.LeftDown)
            labels.Step(g);
        if(LoadingMaps)
        {
            if(keys[Key.Escape]||input.LeftPressed&&g.Hit(g.W/2-92,g.H/2+28,184,44))
            { LoadingMaps=false;Status=null;CancelTransition(); }
            return MenuAction.None;
        }
        if(setup!=null)
        {
            var result=setup.Update(g,input,keys);
            if(result==FrontierSetup.Result.Editing)return MenuAction.None;
            var draft=setup.Options;
            ReleaseFrontierSetup();
            if(result==FrontierSetup.Result.Back)return MenuAction.None;
            ReadyFrontier=draft;
            return draft.Action;
        }
        if(reveal>0)reveal=Math.Max(0,reveal-delta);
        if(!Orbital)camera.Update(g,input,delta,clock,page is Page.Home or Page.Labs,true);
        if(page==Page.Keys)
        {
            if(CommandSettings.Editor==null||CommandSettings.Editor.Update(g,input))
            {
                CommandSettings.Editor=null;
                Open(Page.Home);
            }
            return MenuAction.None;
        }
        bool click=input.LeftPressed,esc=keys[Key.Escape],enter=keys[13];
        if(page==Page.Preferences)
        {
            if(CommandSettings.Update(g,input,keys))Open(Page.Home);
            return MenuAction.None;
        }
        if(page is Page.About or Page.Exit)
        {
            if(page==Page.Exit && (enter||click&&g.Hit(g.W/2+12,g.H/2+57,235,54)))return MenuAction.Quit;
            if(esc||enter||click&&g.Hit(g.W/2-247,g.H/2+57,235,54))Open(Page.Home);
            return MenuAction.None;
        }
        if(!orbit.Transferring)
        {
            if(keys['1'])return MenuAction.OpenSkirmish;
            if(keys['2'])return MenuAction.OpenCampaign;
            foreach(var entry in Lab)
                if(entry.Shortcut!=0 && keys[entry.Shortcut])return entry.Action;
        }
        if(Orbital)
        {
            int target=orbit.Update(g,input,keys,delta,CommandSettings.Motion);
            if(target<0)return MenuAction.None;
            if(target<Home.Length)
            {
                var destination=Home[target].Action;
                if(destination!=MenuAction.None)return destination;
                Open(Page.Labs);
                reveal=ConsoleProfile.Active.Transfer*.52f;
            }
            else switch(target)
            {
                case OrbitalConsole.Table:relief=true;Open(Page.Home);reveal=ConsoleProfile.Active.Transfer*.52f;break;
                case OrbitalConsole.Settings:Open(Page.Preferences);break;
                case OrbitalConsole.Keyboard:Open(Page.Keys);break;
                case OrbitalConsole.About:Open(Page.About);break;
                case OrbitalConsole.Exit:Open(Page.Exit);break;
            }
            return MenuAction.None;
        }
        if(esc || click && g.Hit(g.W-239,94,181,44))
        {
            if(!LabPage || !esc)relief=false;
            Open(Page.Home);
            orbit.Reset();
            return MenuAction.None;
        }
        int hit=Hit(g);
        if(hit>=0&&(click||lastX!=-1&&(input.MouseX!=lastX||input.MouseY!=lastY)))selected=hit;
        lastX=input.MouseX;lastY=input.MouseY;
        int count=Entries.Length+Bottom.Length;
        if(keys[Key.Up]||keys[Key.Left])selected=(selected+count-1)%count;
        if(keys[Key.Down]||keys[Key.Right])selected=(selected+1)%count;
        if(selected<Entries.Length)highlight+= (selected-highlight)*(CommandSettings.Motion?1-MathF.Exp(-delta*17):1);
        if(!enter&&!(click&&hit>=0))return MenuAction.None;
        CommandSettings.Signal();
        if(selected>=Entries.Length)
        {
            Open((selected-Entries.Length) switch{0=>Page.Preferences,1=>Page.About,_=>Page.Exit});
            return MenuAction.None;
        }
        var action=Entries[selected].Action;
        if(action==MenuAction.None)Open(LabPage?Page.Home:Page.Labs);
        return action;
    }
    public void Draw(SpriteRenderer renderer,InputState input,int width,int height)
    {
        var g=new OpsCanvas(input,width,height,renderer);
        if(!prepared)
        {
            prepared=true;
            OperationsTerrain.Prepare();
            CommandSettings.PrepareAudio();
        }
        if(Orbital)orbit.Draw(g,clock,Labels,Codes);
        else DrawTable(g);
        if(setup!=null)return;
        if(page==Page.Keys){CommandSettings.Editor?.Draw(g);return;}
        if(!string.IsNullOrEmpty(Status))
        {
            g.Box(68,g.H-138,g.W-136,37,Night,.96f);
            g.Text(Status,74,g.H-133,17,Red,max:g.W-150);
        }
        DrawPopup(g);
        if(LoadingMaps)
        {
            g.Box(0,0,g.W,g.H,Night,.72f);
            g.Text("正在读取地图",g.W/2,g.H/2-44,23,Snow,1,.5f);
            g.Option("取消    ESC",g.W/2-92,g.H/2+28,184,44,false,Ice);
        }
        if(reveal>0 && CommandSettings.Motion)
            OrbitalArt.Transfer(g,1-reveal/(ConsoleProfile.Active.Transfer*.52f),true);
    }
    // Use the real layout, without changing the player's current menu or camera.
    internal static void CollectLab(OpsCanvas layout)
    {
        var lab=new MainMenuScene {page=Page.Labs};
        lab.DrawTable(layout);
    }
    private void DrawTable(OpsCanvas g)
    {
        if(g.Labels==null)OperationsArt.Background(g,camera,clock,setup!=null);
        if(setup!=null){setup.Draw(g);return;}
        var c=LabPage?Ice:CommandSettings.Accent;
        int focus=selected<Entries.Length?selected:0;
        var (x,y)=Site(g,focus);
        for(int i=0;i<Entries.Length;i++)
        {
            var (u,v)=Site(g,i);
            if(i==focus)continue;
            g.Arc(u,v,x,y,Math.Min(g.H*.17f,65+Math.Abs(x-u)*.26f),Entries[i].Pin is 1 or 2?Red:Ice,clock+i*1.1f);
            g.Beacon(u,v,Entries[i].Pin==1?Red:Ice,clock+i);
        }
        g.Beacon(x,y,c,clock,true,49);
        g.Ring(x,y,92,44,c,.42f,110,true);
        g.Line(x+15,y-53,x+50,y-88,Snow,.74f);
        g.Line(x+50,y-88,x+170,y-88,c);
        g.Box(x+50,y-135,120,46,Night,.86f);
        g.Text($"LOC  /  0{focus+1}",x+58,y-132,11,c);
        g.Text(Locations[Entries[focus].Pin],x+57,y-116,16,Snow);
        g.Frame(LabPage?"实验室":"作战指挥部","TACTICAL LINK    /    ONLINE",c);
        float top=ListTop(g);
        g.Text(LabPage?"TEST   /   02":"OPERATIONS   /   01",74,top-121,14,c);
        g.Text(LabPage?"模拟推演":"作战行动",70,top-99,51,Snow);
        for(int i=0;i<Entries.Length;i++)
        {
            float ty=top+i*RowStep;
            bool on=i==selected;
            g.Line(76,ty,404,ty,Mist,.42f);
            if(!LabPage)g.Text($"0{i+1}",86,ty+19,28,on?c:Mist);
            else if(Entries[i].Shortcut!=0)g.Text(Entries[i].Shortcut.ToString(),95,ty+18,28,on?c:Mist);
            else if(Entries[i].Action==MenuAction.None)g.Text("ESC",86,ty+24,15,on?c:Mist);
            else g.Line(93,ty+34,113,ty+34,on?c:Mist,.70f);
            g.Text(Entries[i].Label,154,ty+9,32,on?Snow:Mist);
            g.Text(Entries[i].Subtitle,156,ty+(LabPage?51:56),12,on?c:Mist,.93f);
            if(on)
            {
                g.Glow(398,ty+43,17,c,.46f);g.Dot(398,ty+43,3,c);
                float dest=Math.Min(x-36,Math.Max(439,x-Math.Abs(y-ty-43)));
                g.Line(398,ty+43,dest,ty+43,c,.56f);
                g.Line(dest,ty+43,x-14,y,c,.56f);
            }
        }
        g.Line(76,top+Entries.Length*RowStep,404,top+Entries.Length*RowStep,Mist,.42f);
        if(selected<Entries.Length)g.Box(73,top+highlight*RowStep+13,3,LabPage?51:61,c);
        for(int i=0;i<Bottom.Length;i++)
        {
            float u=70+i*136;
            g.Text(Bottom[i],u+6,g.H-72,17,selected==Entries.Length+i?c:Snow);
            if(i<2)g.Line(u+107,g.H-67,u+107,g.H-50,Mist,.5f);
        }
        if(CommandSettings.Motion)
            g.Text("右键拖动   转动沙盘       滚轮   缩放       T   地形扫描",g.W-60,g.H-96,13,Mist,1,1);
        g.Text("4   "+WeatherLabMap.DisplayName+"     6   "+FrontierMap.DisplayName+"     7   "+FrontierVolcano.Name+"     ↑ ↓   选择     ENTER   确认     ESC   返回",g.W-60,g.H-69,14,Mist,1,1);
        g.Option("返回指挥部",g.W-239,94,181,44,false,Ice,16);
    }
    private void DrawPopup(OpsCanvas g)
    {
        var c=CommandSettings.Accent;
        if(page==Page.Preferences)CommandSettings.Draw(g);
        if(page is Page.Exit or Page.About)
        {
            bool quit=page==Page.Exit;
            float u=g.W/2,v=g.H/2;
            g.Box(0,0,g.W,g.H,Night,.7f);g.Box(u-280,v-145,560,290,Night,.98f);
            g.Corners(u-280,v-145,560,290,c,20);
            g.Text(quit?"END SESSION":"NEX ENGINE   /   BETA",u-248,v-114,14,c);
            g.Text(quit?"退出游戏？":"关于项目",u-250,v-85,32,Snow);
            g.Text(quit?"按 Enter 结束本次会话，或按 Esc 返回。":$"NEX Engine  β  {BuildChannel.Version}     /     C#   ·   Direct3D 12",u-248,v-22,16,Mist);
            if(!quit)g.Text("作战地图与单位素材来自本机游戏目录。",u-248,v+6,15,Mist);
            g.Option("返回    ESC",u-247,v+57,235,54,false,c);
            if(quit)g.Primary("确认退出",u+12,v+57,235,Red);
        }
    }
}
#endif

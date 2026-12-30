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
    internal PanelStyle Style {get;set;}=(PanelStyle)ConsoleProfile.Active.InitialStyle;
    internal MenuAction Preparing=>orbit.Transferring && orbit.Selected is 0 or 1
        ? Home[orbit.Selected].Action : MenuAction.None;
    internal CommandGlobe.SurfacePick? CampaignPoint=>orbit.CampaignPoint;
    internal OrbitPose? FlightPose=>Orbital&&orbit.InFlight?orbit.CurrentPose(clock):null;
    internal void CancelTransition()=>orbit.CancelFlight();
    internal void FlyHome(OrbitPose pose)
    {
        if(!Orbital)return;
        clock=pose.Time;
        orbit.FlyHome(pose);
    }
    private readonly MenuLabels labels=new();
    private bool prepared;
    private float reveal;
    private bool Orbital=>!LabPage && setup==null;
    private Page page;
    private readonly OpsKeys keys=new();
    private readonly record struct Entry(string Label,string Subtitle,MenuAction Action=MenuAction.None,char Shortcut=default);
    private static readonly Entry[] Home=[
        new("直接作战","SKIRMISH",MenuAction.OpenSkirmish),
        new("战役行动","CAMPAIGN ARCHIVE",MenuAction.OpenCampaign),
        new("实验室","LABORATORY")
    ];
    private static readonly string[] Labels=Array.ConvertAll(Home,e=>e.Label);
    private static readonly string[] Codes=Array.ConvertAll(Home,e=>e.Subtitle);
    private static readonly Entry[] Lab=[
        new(WeatherLabMap.DisplayName,"PROVING GROUND",MenuAction.OpenProvingGround,'4'),
        new("性能测试","STRESS TEST",MenuAction.OpenPerfTest),
        new(FrontierMap.DisplayName,"FIELD TEST    /    100 × 100",MenuAction.OpenFrontier,'6'),
        new(FrontierVolcano.Name,"FRONTIER    /    VOLCANO",MenuAction.OpenFrontierVolcano,'7'),
        new("返回","COMMAND CENTER")
    ];
    private static readonly string[] Bottom=["游戏设置","关于项目","退出游戏"];
    private int selected,lastX=-1,lastY=-1;
    private float clock,highlight;
    private bool LabPage=>page==Page.Labs;
    public Faction SelectedFaction { get;set; }=Faction.Allied;
    public AiDifficulty SelectedDifficulty { get;set; }=AiDifficulty.Normal;
    public string? Status { get;set; }
    public void SuppressEscape(){ keys.Suppress(Key.Escape);keys.Suppress(13); }
    internal static string DifficultyName(AiDifficulty d)=>d switch{AiDifficulty.Easy=>"简单",AiDifficulty.Hard=>"困难",AiDifficulty.Nightmare=>"噩梦",_=>"中等"};
    private const int RowStep=83;
    private static float ListTop(OpsCanvas g)=>g.H*.5f-180;
    private static int Hit(OpsCanvas g)
    {
        for(int i=0;i<Lab.Length;i++)
            if(g.Hit(85,ListTop(g)+i*RowStep,482,RowStep-6))return i;
        for(int i=0;i<Bottom.Length;i++)if(g.Hit(70+136*i,g.H-83,124,47))return Lab.Length+i;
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
        if(page==Page.Labs && p==Page.Home){reveal=0;orbit.Reset();}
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
            if(keys[Key.Escape]||input.LeftPressed&&CancelButton(g).Hit(g))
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
            if(!Orbital&&keys['1'])return MenuAction.OpenSkirmish;
            if(!Orbital&&keys['2'])return MenuAction.OpenCampaign;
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
                case OrbitalConsole.Settings:Open(Page.Preferences);break;
                case OrbitalConsole.Keyboard:Open(Page.Keys);break;
                case OrbitalConsole.About:Open(Page.About);break;
                case OrbitalConsole.Exit:Open(Page.Exit);break;
            }
            return MenuAction.None;
        }
        if(esc)
        {
            Open(Page.Home);
            orbit.Reset();
            return MenuAction.None;
        }
        int hit=Hit(g);
        if(hit>=0&&(click||lastX!=-1&&(input.MouseX!=lastX||input.MouseY!=lastY)))selected=hit;
        lastX=input.MouseX;lastY=input.MouseY;
        int count=Lab.Length+Bottom.Length;
        if(keys[Key.Up]||keys[Key.Left])selected=(selected+count-1)%count;
        if(keys[Key.Down]||keys[Key.Right])selected=(selected+1)%count;
        if(selected<Lab.Length)highlight+= (selected-highlight)*(CommandSettings.Motion?1-MathF.Exp(-delta*17):1);
        if(!enter&&!(click&&hit>=0))return MenuAction.None;
        CommandSettings.Signal();
        if(selected>=Lab.Length)
        {
            Open((selected-Lab.Length) switch{0=>Page.Preferences,1=>Page.About,_=>Page.Exit});
            return MenuAction.None;
        }
        var action=Lab[selected].Action;
        if(action==MenuAction.None)Open(Page.Home);
        return action;
    }
    private OrbitalConsole.Cell CancelButton(OpsCanvas g)=>orbit.InFlight?
        new(g.W-202,g.H-81,158,44):new(g.W/2-92,g.H/2+28,184,44);
    public void Draw(SpriteRenderer renderer,InputState input,int width,int height)
    {
        var g=new OpsCanvas(input,width,height,renderer);
        if(!prepared)
        {
            prepared=true;
            CommandSettings.PrepareAudio();
        }
        if(Orbital)orbit.Draw(g,clock,Labels,Codes);
        else DrawLab(g);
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
            var cancel=CancelButton(g);
            if(!orbit.InFlight)g.Box(0,0,g.W,g.H,Night,.72f);
            g.Text("正在读取地图",cancel.Mid,cancel.Y-(orbit.InFlight?41:72),orbit.InFlight?16:23,Snow,1,.5f);
            g.Option("取消    ESC",cancel.X,cancel.Y,cancel.W,cancel.H,false,Ice);
        }
        if(reveal>0 && CommandSettings.Motion)
            OrbitalArt.FadePage(g,1-reveal/(ConsoleProfile.Active.Transfer*.52f),true);
    }
    // Use the real layout, without changing the player's current menu or camera.
    internal static void CollectLab(OpsCanvas layout)
    {
        var lab=new MainMenuScene {page=Page.Labs};
        lab.DrawLab(layout);
    }
    private void DrawLab(OpsCanvas g)
    {
        if(g.Labels==null)OperationsArt.Background(g,clock,setup!=null);
        if(setup!=null){setup.Draw(g);return;}
        g=g with {FineText=true};
        var c=OrbitalArt.Aqua;
        g.Frame("实验室","LABORATORY",c);
        float top=ListTop(g);
        g.Text("模拟推演",83,top-84,37,Snow);
        if(g.Labels==null)
        {
            float x=g.W*.69f,y=g.H*.5f,r=Math.Min(g.W*.158f,g.H*.268f);
            g.Glow(x,y,r*1.64f,c,.13f);
            g.Ring(x,y,r,r,c,.34f,112);
            OrbitalArt.Scale(g,x,y,r+10,144,c,.55f,clock*.04f);
            new CommandSymbol(g,x,y,r*.79f,.94f,c,clock*.32f,.84f+.15f*MathF.Sin(clock)).Reactor(clock);
        }
        for(int i=0;i<Lab.Length;i++)
        {
            bool on=selected==i;
            float y=top+RowStep*i;
            g.Box(85,y,482,RowStep-6,on?c:Steel,on?.15f:.53f);
            g.Line(85,y+RowStep-6,567,y+RowStep-6,on?c:Mist,on?.76f:.25f);
            var item=Lab[i];
            string key=item.Shortcut!=0?item.Shortcut.ToString():item.Action==MenuAction.None?"ESC":"";
            g.Text(key,121,y+23,19,on?c:Mist,1,.5f);
            g.Text(item.Label,168,y+8,23,on?Snow:Mist);
            g.Text(item.Subtitle,169,y+47,13,on?c:Mist);
            if(on)g.Text("›",524,y+13,30,c);
        }
        if(selected<Lab.Length)g.Box(85,top+highlight*RowStep+7,3,RowStep-20,c);
        for(int i=0;i<Bottom.Length;i++)g.Option(Bottom[i],70+136*i,g.H-83,124,47,selected==Lab.Length+i,c);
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

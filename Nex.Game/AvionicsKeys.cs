using System;
using Nex.Core;
using System.IO;
using System.Linq;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private int Tab => (int)_tabs.Current;
    private float ToolY => ToolbarTop + 6*SidebarScale;
    private float TabsY => ToolbarTop + 39*SidebarScale;
    private float TabX(int i) => SidebarLeft + (26+29*i)*SidebarScale;
    private float BranchTop => ToolbarTop/SidebarScale+69;
    private static readonly string[] BranchNames={"海军","陆军","空军"};
    private bool SplitBranches => _playerFaction==Faction.Allied && DeckRules.VehicleTabs;
    private static int BranchFor(BuildItem item) => item.FactoryType switch
    { BuildingCatalog.NavalYard=>0,BuildingCatalog.Airfield=>2,_=>1 };

    private int ToolAt() => Input.MouseY < ToolY || Input.MouseY >= ToolY+31*SidebarScale ||
        Input.MouseX < SidebarLeft+21*SidebarScale || Input.MouseX >= SidebarLeft+149*SidebarScale
        ? -1 : Input.MouseX < SidebarLeft+85*SidebarScale ? 0 : 1;

    private int TabAt()
    {
        if(Input.MouseY>=TabsY && Input.MouseY<TabsY+27*SidebarScale)
            for(int i=0;i<BuildTabCatalog.TabCount;i++)
                if(Input.MouseX>=TabX(i) && Input.MouseX<TabX(i)+28*SidebarScale)return i;
        return -1;
    }

    private int CommandBranchAt()
    {
        if(!SplitBranches||Tab!=(int)BuildTab.Vehicles)return -1;
        float x=(Input.MouseX-SidebarLeft)/SidebarScale-21,y=Input.MouseY/SidebarScale-BranchTop;
        return x>=0&&x<126&&y>=0&&y<27?(int)(x/42):-1;
    }

#if NEX_BETA
    private string ToolBinding(int i)=>Bindings.Label(i==0?"ToggleRepair":"ToggleSell");
    private string TabBinding(int i)=>Bindings.Label(TabCommands[i]);
#else
    private static AlliedConsoleRules DeckRules=>AlliedConsoleRules.Active;
    private int _branch=-1;
    private int ActiveBranch => _branch<0 ? DeckRules.ArmyDefault : _branch;
    private float KeyTravel => DeckRules.DeviceEffects ? DeckRules.TravelPx : 0;
    private int DeckLayers => DeckRules.DeviceEffects ? 1 : 0;
    private static readonly (byte,byte,byte) AvPale=(181,210,226),AvBlue=(125,210,248);
    private static string ToolBinding(int i)
    {
        int key=i==0?DeckRules.RepairKey:DeckRules.SellKey;
        return key is >=48 and <=57 or >=65 and <=90 ? ((char)key).ToString() : "";
    }
    private static string TabBinding(int i)=>((char)BuildTabCatalog.Hotkeys[i]).ToString();

    // One filtered list for drawing, ordering and refunding. No per-frame allocations.
    private static readonly BuildItem[][] VehiclesByBranch=Enumerable.Range(0,3)
        .Select(i=>BuildTabCatalog.Items(BuildTab.Vehicles).Where(item=>BranchFor(item)==i).ToArray()).ToArray();
    private BuildItem[] SidebarItems => SplitBranches && _tabs.Current==BuildTab.Vehicles
        ? VehiclesByBranch[ActiveBranch] : BuildTabCatalog.Items(_tabs.Current,_playerFaction);

    private bool _heldRepair,_heldSell;
    private void ToggleTool(int tool)
    {
        _repairMode=tool==0&&!_repairMode;
        _sellMode=tool==1&&!_sellMode;
        if(_repairMode||_sellMode)BuildType=null;
    }
    private void UpdateToolHotkeys()
    {
        bool repair=DeckRules.RepairKey!=0&&Input.IsKeyDown(DeckRules.RepairKey);
        bool sell=DeckRules.SellKey!=0&&Input.IsKeyDown(DeckRules.SellKey);
        if(repair&&!_heldRepair)ToggleTool(0);
        else if(sell&&!_heldSell)ToggleTool(1);
        _heldRepair=repair;_heldSell=sell;
    }
    private void OnSidebarTab(BuildTab previous)
    {
        if(SplitBranches&&previous==BuildTab.Vehicles&&_tabs.Current==previous)
            _branch=(ActiveBranch+1)%3;
        _repairMode=_sellMode=false;
    }
#endif

    // Each 132 x 96 bank is baked at 3x. Lettering comes from the current bindings.
    private const int KeyDensity=3, KeyBankHeight=96;
    private Texture? _avKeySheet;
    private bool _avKeySheetChecked;

    private Texture? AvKeySheet()
    {
        if(_avKeySheetChecked)return _avKeySheet;
        _avKeySheetChecked=true;
        using var resource=typeof(Ra2Game).Assembly.GetManifestResourceStream("AlliedCommandKeys.png");
        if(resource==null)return null;
        var bytes=new byte[resource.Length];
        resource.ReadExactly(bytes);
        var image=PngDecoder.Decode(bytes);
        if(image.Width!=132*KeyDensity||image.Height!=4*KeyBankHeight*KeyDensity)return null;
        return _avKeySheet=Texture.FromLinearPixels(image.Width,image.Height,image.Rgba);
    }

    private void DrawAvKeys(OpsCanvas g,float x)
    {
        g=g with {FineText=true};
        float s=g.S;
        var sheet=AvKeySheet();
        float bankTop=ToolbarTop/s;
        g.Box(x+19,bankTop+1,130,SidebarCameoTop/s-bankTop-2,(14,25,36));
        int tool=ToolAt(),tab=TabAt();
        void Cap(int u,int v,float left,float top,int w,int h,bool on,bool hot,
                 string label,string shortcut="",bool selling=false)
        {
            if(sheet==null)
            {
                string text=label.Length==0?shortcut:shortcut.Length==0?label:label+" "+shortcut;
                g.Box(left,top,w,h,on?(selling?((byte)100,(byte)62,(byte)27):((byte)36,(byte)76,(byte)104)):Steel);
                if(on||hot)g.Line(left,top,left+w,top,selling?Amber:AvBlue);
                g.Text(text,left+w/2,top+5,11,Snow,1,.5f,w-2);
                return;
            }
            var accent=selling?Amber:AvBlue;
            int bank=(on?1:0)+(hot?2:0);
            float dy=hot&&Input.LeftDown?KeyTravel:0;
            float y=top+dy;
            g.Box(left-.5f,top-.5f,w+1,h+1,Night);
            Renderer.DrawRegion(sheet,(1+u)*KeyDensity,(1+v+bank*KeyBankHeight)*KeyDensity,
                w*KeyDensity,h*KeyDensity,left*s,y*s,w*s,h*s);
            if(on&&DeckLayers>0)g.Glow(left+w*.5f,y+h-2.6f,w*.23f,accent,.12f);
            bool wide=w>50;
            if(wide)g.Text(label,left+36,y+6,11,hot||on?Snow:AvPale,1,.5f,31);
            if(shortcut.Length==0)return;
            // Multi-key chords stay in the normal tooltip when too long for the corner.
            float font=Math.Max(8,8/s);
            // Fine text includes two physical pixels of padding on either side.
            if(shortcut.Length>1 && UiText.Measure(shortcut,font*s,true).Width-4>(wide?12:7)*s)return;
            g.Text(shortcut,left+(wide?w-2:4.85f),y+.65f,font,on?accent:hot?Snow:AvPale,1,wide?1:.5f);
        }

        Cap(0,0,x+21,ToolY/s,63,29,_repairMode,tool==0,"维修",ToolBinding(0));
        Cap(66,0,x+85,ToolY/s,63,29,_sellMode,tool==1,"出售",ToolBinding(1),true);
        for(int i=0;i<4;i++)
        {
            float a=TabX(i)/s;
            Cap(i*33,33,a,TabsY/s,28,26,Tab==i,tab==i,"",TabBinding(i));
#if NEX_BETA
            bool ready=_flashUntil[i]>_elapsed||i==1&&_choices[1].Any(c=>c.Weapon?.IsSuperWeaponReady==true);
            if(ready)g.Dot(a+23,TabsY/s+5,2,Amber);
#endif
        }
        if(!SplitBranches||Tab!=3)return;
        int branch=CommandBranchAt();
#if NEX_BETA
        int selected=_branch;
#else
        int selected=ActiveBranch;
#endif
        for(int i=0;i<3;i++)
            Cap(i*44,64,x+21+i*42,BranchTop+1,41,24,selected==i,branch==i,BranchNames[i]);
    }
}

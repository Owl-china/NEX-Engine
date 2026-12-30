#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using Cell = Nex.App.OrbitalConsole.Cell;
using Ink = (byte R, byte G, byte B);

namespace Nex.App;

internal sealed class MapSelectScene
{
    private const int Rows=6;
    private readonly bool campaign;
    private readonly IReadOnlyList<MapEntry> source;
    private readonly List<int> visible=new();
    private readonly OpsKeys keys=new();
    private readonly string[] titles;
    private readonly string[] codes;
    private int first,index,filter;
    private bool expansion,training;
    private string? clientStatus;
    private float statusTime;
    private string search="";
    private bool editing;
    private float clock;
    private MapEntry? survey;
    private MapCatalog.Bounds bounds;
    private static readonly string[] Filters=["全部","温带","雪地","城镇","其他"];
    private readonly CampaignArchive? archive;
    internal void CloseArchive()=>archive?.Dispose();
    private static readonly string[] Prefix=["苍鹰","雷霆","零点","利刃","风暴","赤焰","极光","晨星","长弓","暗影","铁幕","猎隼","深蓝","烽火","银翼","孤狼"];
    private static readonly string[] Suffix=["前哨","防线","交锋","走廊","封锁","突袭","据点","边境","警戒","哨站","阵地","战线"];
    private readonly CampaignOrbit? orbit;
    private static readonly string[] Levels=["简单","中等","困难","噩梦"];
    public Faction SelectedFaction { get;set; }
    public AiDifficulty SelectedDifficulty { get;set; }
    public MapEntry? SelectedMap=>visible.Count==0?null:source[visible[index]];
    public int MapCount=>source.Count;
    public MapCatalog? Catalog { get;set; }
    private Ink Accent=>SelectedFaction==Faction.Allied?Ice:Red;
    private static int Group(MapEntry m)=>m.Volcano!=null?4:m.Theater.ToUpperInvariant() switch{"TEMPERATE"=>1,"SNOW"=>2,"URBAN" or "NEWURBAN"=>3,_=>4};
    private static string Terrain(MapEntry m)=>m.Volcano!=null?"火山":m.Theater.ToUpperInvariant() switch{"LUNAR"=>"月面","DESERT"=>"沙漠",_=>Filters[Group(m)]};
    public MapSelectScene(MapCatalog catalog,MapSelectMode mode,Faction faction,AiDifficulty difficulty)
    {
        Catalog=catalog;campaign=mode==MapSelectMode.Campaign;
        source=campaign?catalog.CampaignMaps:catalog.SkirmishMaps;
        SelectedFaction=faction;SelectedDifficulty=difficulty;
        if(campaign)
        {
            orbit=new CampaignOrbit(source,ConsoleProfile.Active);
            expansion=!ContainsEdition(false)&&ContainsEdition(true);
            SelectedFaction=Faction.Allied;
        }
        if(campaign && catalog.CampaignLibrary is {} library)archive=new CampaignArchive(library);
        var seen = new Dictionary<string,int>(StringComparer.Ordinal);
        titles=new string[source.Count];codes=new string[source.Count];
        for(int i=0;i<source.Count;i++)
        {
            codes[i]=source[i].Mission?.Code??(campaign?"OP":"SK")+$"{i+1:D3}";
            titles[i]=source[i].Volcano!=null?FrontierVolcano.Name:
                campaign ? source[i].Mission?.ShortTitle??source[i].Label :
                Prefix[i%Prefix.Length]+Suffix[(i*5+i/Prefix.Length)%Suffix.Length];
            string title=titles[i];
            int occurrence=seen[title]=seen.GetValueOrDefault(title)+1;
            if(occurrence>1) titles[i]+=" "+occurrence;
            source[i].BriefingName=codes[i]+"  "+titles[i];
        }
        Refilter();
    }
    public void OnOpen(InputState input)=>keys.Update(input);
    internal void OpenFrom(CommandGlobe.SurfacePick point)
    {
        if(orbit?.Nearest(point,visible) is int next && next>=0)Select(next);
    }
    private static bool Expansion(MapEntry entry)=>entry.Mission?.Edition.Expansion
        ??entry.Source.Contains("md",StringComparison.OrdinalIgnoreCase);
    private bool ContainsEdition(bool yr)
    {
        foreach(var entry in source)if(Expansion(entry)==yr)return true;
        return false;
    }
    private int Branch=>training?2:SelectedFaction==Faction.Soviet?1:0;
    private int BranchCount=>expansion?2:3;
    private void ChooseCampaign(bool yr,int branch)
    {
        if(!ContainsEdition(yr))return;
        expansion=yr;
        training=!yr&&branch==2;
        SelectedFaction=branch==1?Faction.Soviet:Faction.Allied;
        clientStatus=null;
        search="";editing=false;
        Refilter();
        CommandSettings.Signal();
    }
    // Share layout cells between input and drawing, including the narrower campaign directory.
    private static Cell Column(Cell row,int i,int count)
    {
        float step=(row.W+4)/count;
        return new(row.X+step*i,row.Y,step-4,row.H);
    }
    private static Cell EditionCell(DeploymentLayout layout,int i)=>Column(layout.Search,i,2);
    private Cell BranchCell(DeploymentLayout layout,int i)=>
        Column(layout.Filter(0) with {W=layout.ListWidth},i,BranchCount);
    private static Cell ClientCell(DeploymentLayout layout)=>
        layout.Faction(0) with {X=layout.Right,W=layout.Inner};
    private static Cell SearchCell(DeploymentLayout layout)=>layout.Campaign
        ? new(layout.Left,layout.Directory.Y+6,layout.ListWidth,32) : layout.Search;
    private static Cell SearchButton(DeploymentLayout layout)=>
        new(layout.Left+86,layout.Directory.Y+9,62,27);
    private void Refilter()
    {
        first=index=0;visible.Clear();
        for(int i=0;i<source.Count;i++)
        {
            var entry=source[i];
            if(campaign)
            {
                if(Expansion(entry)!=expansion)continue;
                if(entry.Mission is {} op)
                {
                    if(op.Scenario[0]!=(training?'T':SelectedFaction==Faction.Soviet?'S':'A'))continue;
                }
                else if(training)continue;
            }
            else if(filter!=0 && filter!=Group(entry))continue;
            bool matches=campaign ? titles[i].Contains(search,StringComparison.OrdinalIgnoreCase)
                : entry.Volcano!=null ? "VOLCANO".Contains(search) || "EMBER".Contains(search)
                : entry.Theater.Contains(search,StringComparison.OrdinalIgnoreCase);
            if(!matches && !codes[i].Contains(search) && entry.Mission?.Scenario.Contains(search)!=true)continue;
            if(entry.Volcano!=null)visible.Insert(0,i);
            else visible.Add(i);
        }
        if(campaign)visible.Sort((a,b)=>StringComparer.Ordinal.Compare(codes[a],codes[b]));
        if(visible.Count>0)orbit?.Focus(visible[0]);
        if(campaign)briefing.Show(SelectedMap);
    }
    private void Select(int next)
    {
        index=Math.Clamp(next,0,Math.Max(0,visible.Count-1));
        first=index/Rows*Rows;
        if(visible.Count>0)orbit?.Focus(visible[index]);
        if(campaign)briefing.Show(SelectedMap);
    }
    private readonly MissionText briefing=new();
    private readonly ReliefCamera camera=new();
    public MapSelectAction Update(InputState input,float delta,int width,int height)
    {
        keys.Update(input);if(CommandSettings.Motion)clock+=delta;
        var g=new OpsCanvas(input,width,height);
        if(archive?.Active==true)return archive.Update(g,input,keys);
        if(clientStatus!=null && (statusTime-=delta)<=0)clientStatus=null;
        if(orbit!=null)orbit.Update(g,input,delta,CommandSettings.Motion,editing);
        else camera.Update(g,input,delta,clock,false,false);
        var layout=new DeploymentLayout(g,campaign);
        bool click=input.LeftPressed;
        if(keys[Key.Escape])
        {
            if(editing||search.Length>0){search="";editing=false;Refilter();return MapSelectAction.None;}
            CloseArchive();return MapSelectAction.Back;
        }
        if(click&&layout.Back.Hit(g)){CloseArchive();return MapSelectAction.Back;}
        if(click)editing=campaign&&!editing&&search.Length==0
            ? SearchButton(layout).Hit(g) : SearchCell(layout).Hit(g);
        if(keys[191])editing=true;
        if(editing)
        {
            string old=search;
            for(int k=48;k<=90&&search.Length<12;k++)if((k<=57||k>=65)&&keys[k])search+=(char)k;
            for(int k=96;k<=105&&search.Length<12;k++)if(keys[k])search+=(char)('0'+k-96);
            if(keys[8]&&search.Length>0)search=search[..^1];
            if(old!=search)Refilter();
            if(keys[13])editing=false;
            return MapSelectAction.None;
        }
        if(campaign && layout.Narrative.Hit(g))
        {
            if(input.WheelDelta!=0)briefing.Move(-Math.Sign(input.WheelDelta));
            else if(click && layout.TextPage(false).Hit(g))briefing.Move(-1);
            else if(click && layout.TextPage(true).Hit(g))briefing.Move(1);
        }
        bool listWheel=!campaign||layout.Directory.Hit(g);
        if(keys[Key.Up]||listWheel&&input.WheelDelta>0)Select(index-1);
        if(keys[Key.Down]||listWheel&&input.WheelDelta<0)Select(index+1);
        if(keys[33]||click&&visible.Count>Rows&&layout.Page(false).Hit(g))Select(index-Rows);
        if(keys[34]||click&&visible.Count>Rows&&layout.Page(true).Hit(g))Select(index+Rows);
        if(click)
        {
            if(campaign)
            {
                for(int i=0;i<2;i++)if(EditionCell(layout,i).Hit(g))ChooseCampaign(i==1,Branch);
                for(int i=0;i<BranchCount;i++)if(BranchCell(layout,i).Hit(g))ChooseCampaign(expansion,i);
                if(SelectedMap!=null && ClientCell(layout).Hit(g))
                {
                    clientStatus=Catalog?.CampaignLibrary?.StartInstalledClient(expansion)??"未配置本机游戏目录";
                    statusTime=6;
                    return MapSelectAction.None;
                }
            }
            else for(int i=0;i<Filters.Length;i++)if(layout.Filter(i).Hit(g)){filter=i;Refilter();}
            for(int i=0;i<Rows&&first+i<visible.Count;i++)
            {
                if(layout.Row(i).Hit(g))
                {Select(first+i);CommandSettings.Signal();break;}
            }
            if(orbit?.Pick(g,visible) is int id && id>=0){Select(id);CommandSettings.Signal();}
            if(!campaign)for(int i=0;i<2;i++)
                if(layout.Faction(i).Hit(g)){SelectedFaction=i==0?Faction.Allied:Faction.Soviet;CommandSettings.Signal();}
            if(SelectedMap!=null)for(int i=0;i<Levels.Length;i++)
                if(layout.Difficulty(i).Hit(g)){SelectedDifficulty=(AiDifficulty)i;CommandSettings.Signal();}
        }
        if(campaign)
        {
            if(keys['1']||keys['2'])ChooseCampaign(keys['2'],Branch);
            if(keys[Key.Left]||keys[Key.Right])
                ChooseCampaign(expansion,(Branch+(keys[Key.Right]?1:BranchCount-1))%BranchCount);
        }
        else if(keys[Key.Left]||keys[Key.Right])SelectedFaction=SelectedFaction==Faction.Allied?Faction.Soviet:Faction.Allied;
        if(keys[9])SelectedDifficulty=(AiDifficulty)(((int)SelectedDifficulty+1)%Levels.Length);
        if(archive!=null && SelectedMap?.Mission is {} mission &&
            (keys['B'] || click&&layout.Archive.Hit(g)))
        {
            archive.Open(mission);
            return MapSelectAction.None;
        }
        if(SelectedMap!=null&&(keys[13]||click&&layout.Deploy.Hit(g)))
        {
            if(SelectedMap.Mission is {} operation && archive?.Deploy(operation)==true)return MapSelectAction.None;
            CloseArchive();CommandSettings.Signal();return MapSelectAction.Start;
        }
        return MapSelectAction.None;
    }

    public void Draw(SpriteRenderer renderer,InputState input,int width,int height)
    {
        var g=new OpsCanvas(input,width,height,renderer);
        if(archive?.Active==true){archive.Draw(g with {FineText=true});return;}
        DrawDeployment(g);
        if(CommandSettings.Motion)OrbitalArt.Transfer(g,clock/(ConsoleProfile.Active.Transfer*.52f),true);
    }
    private static void Button(OpsCanvas g,OrbitalConsole.Cell area,string label,bool on,Ink color,float size=16)
        =>g.Option(label,area.X,area.Y,area.W,area.H,on,color,size);

    internal void DrawDeployment(OpsCanvas g)
    {
        var layout=new DeploymentLayout(g,campaign);
        if(orbit!=null)
        {
            g=g with {FineText=true};
            orbit.Draw(g,clock,visible,index,codes);
            var left=layout.Directory;
            g.Box(left.X,left.Y,left.W,left.H,Night,.88f);
            g.Line(left.X+left.W,left.Y,left.X+left.W,left.Y+left.H,Mist,.36f);
        }
        else if(g.Labels==null){OperationsArt.Background(g,camera,clock,true);g.Shade(g.W,-g.W*.43f,1);}
        var side=layout.Brief;
        g.Box(side.X,side.Y,side.W,side.H,Night,campaign?.88f:.78f);
        g.Line(side.X,side.Y+2,side.X,side.Y+side.H-2,Mist,.36f);
        g.Frame(campaign?"战役行动":"直接作战",campaign?"CAMPAIGN   /   MISSIONS":"SKIRMISH   /   1 VS 1",Accent);
        DrawDirectory(g,layout);
        Button(g,layout.Back,"ESC    返回",false,Accent);
        if(campaign)
        {
            g.Text("右键旋转     /     滚轮缩放     /     单击标记选区",layout.Center.X,g.H-70,14,Mist,1,.5f);
            g.Text("1 / 2  版本    ← →  阵营    ↑ ↓  任务    B  简报    TAB  难度    ENTER  开始",g.W-49,g.H-70,14,Mist,1,1);
        }
        else g.Text("↑ ↓   选择地图        ← →   切换阵营        TAB   难度        ENTER   部署",g.W-56,g.H-70,14,Mist,1,1);
        if(SelectedMap is not {} map)
        {
            float mid=campaign?side.Mid:g.W/2;
            g.Text("没有匹配的地图",mid,g.H/2-30,24,Snow,1,.5f);
            g.Text(source.Count==0?"未读取到地图包":campaign?"切换版本、阵营或按 Esc 清除搜索":"切换地形或按 Esc 清除搜索",mid,g.H/2+20,16,Mist,1,.5f);
            return;
        }
        int selected=visible[index];
        if(campaign)DrawBrief(g,layout,map,selected);
        else
        {
            DrawSkirmish(g,layout,map,selected);
            Button(g,layout.Faction(0),"盟军",SelectedFaction==Faction.Allied,Ice);
            Button(g,layout.Faction(1),"苏军",SelectedFaction==Faction.Soviet,Red);
        }
        for(int i=0;i<Levels.Length;i++)
            Button(g,layout.Difficulty(i),Levels[i],(int)SelectedDifficulty==i,Accent,campaign?15:16);
        var deploy=layout.Deploy;
        g.Primary((campaign?"NEX 战役试玩   /   ":"部署部队    /    ")+codes[selected],deploy.X,deploy.Y,deploy.W,Accent);
    }

    private void DrawDirectory(OpsCanvas g,DeploymentLayout layout)
    {
        float left=layout.Left,right=left+layout.ListWidth;
        float heading=campaign?layout.Directory.Y+10:layout.RowY-140;
        if(!campaign || !editing&&search.Length==0)
        {
            g.Text(campaign?"关卡目录":"选择战场",left-1,heading,campaign?19:21,Snow);
            if(campaign)Button(g,SearchButton(layout),"搜索  /",false,Accent,13);
            g.Text($"{visible.Count:D2}  /  {source.Count:D2}",right,heading+5,13,Mist,1,1);
        }
        if(!campaign || editing || search.Length!=0)
        {
            var box=SearchCell(layout);
            g.Box(left,box.Y,box.W,box.H,Steel,.88f);
            float cy=box.Y+box.H*.5f-2;
            g.Ring(left+17,cy,6,6,Mist,1);g.Line(left+21,cy+4,left+27,cy+10,Mist,1,2);
            g.Text(search.Length==0&&!editing?"搜索编号或地形英文名    /":search+(editing?"_":""),
                left+36,cy-9,campaign?14:15,editing?Snow:Mist,max:box.W-39);
            g.Line(left,box.Y+box.H,right,box.Y+box.H,editing?Accent:Mist,.62f);
        }
        if(campaign)
        {
            Button(g,EditionCell(layout,0),"红警 2 原版",!expansion,Accent,15);
            Button(g,EditionCell(layout,1),"尤里的复仇",expansion,Accent,15);
            Button(g,BranchCell(layout,0),"盟军",Branch==0,Ice,14);
            Button(g,BranchCell(layout,1),"苏军",Branch==1,Red,14);
            if(!expansion)Button(g,BranchCell(layout,2),"训练",Branch==2,Amber,14);
        }
        else for(int i=0;i<Filters.Length;i++)Button(g,layout.Filter(i),Filters[i],filter==i,Accent,14);
        for(int i=0;i<Rows&&first+i<visible.Count;i++)
        {
            int id=visible[first+i];var m=source[id];
            var row=layout.Row(i);
            bool active=index==first+i;
            if(active||row.Hit(g))g.Box(row.X,row.Y,row.W,row.H,Accent,active?.15f:.075f);
            if(active)g.Box(row.X,row.Y,3,row.H,Accent);
            float tx=row.X+(campaign?10:14);
            g.Text(titles[id],tx,row.Y+8,campaign?18:21,active?Snow:Mist,max:campaign?row.W-17:216);
            if(campaign)
            {
                string loc=m.Mission is {Location.Length:>0} mission?mission.Location:orbit!.Region(id);
                g.Text(codes[id]+"   /   "+loc,tx,row.Y+38,13,active?Accent:Mist,max:row.W-17);
            }
            else
            {
                g.Text(codes[id],right-14,row.Y+13,14,active?Accent:Mist,1,1);
                g.Text($"{Terrain(m)}     /     {m.Width} × {m.Height}",tx+1,row.Y+41,14,Mist,max:274);
            }
            g.Line(row.X,row.Y+row.H,row.X+row.W,row.Y+row.H,Mist,.29f);
        }
        if(visible.Count<=Rows)return;
        Button(g,layout.Page(false),"上一页",false,Accent,14);
        Button(g,layout.Page(true),"下一页",false,Accent,14);
        string count=campaign?$"{first/Rows+1}   /   {(visible.Count+Rows-1)/Rows}":$"第 {index+1} / {visible.Count} 张";
        g.Text(count,(left+right)/2,layout.Page(false).Y+8,14,Mist,1,.5f);
    }

    private void DrawBrief(OpsCanvas g,DeploymentLayout layout,MapEntry map,int selected)
    {
        var preview=layout.Preview;
        Preview(g,map,preview.X,preview.Y,preview.W,preview.H,false);
        if(clientStatus!=null)
        {
            float top=preview.Y+preview.H-32;
            g.Box(preview.X,top,preview.W,32,Night,.94f);
            g.Text(clientStatus,preview.Mid,top+6,14,Snow,1,.5f,preview.W-12);
        }
        float x=layout.Right,y=layout.Brief.Y,w=layout.Inner;
        string group=map.Mission?.Group??codes[selected];
        g.Text(group,x,y+210,14,Accent,max:w-98);
        g.Text($"{map.Width} × {map.Height}",x+w,y+210,14,Mist,1,1);
        g.Text(titles[selected],x-1,y+230,25,Snow,max:w);
        var text=layout.Narrative;
        g.Text("任务描述",x,text.Y+5,15,Accent);
        if(briefing.Pages>1)
        {
            var prev=layout.TextPage(false);var next=layout.TextPage(true);
            Button(g,prev,"‹",false,Accent,19);
            Button(g,next,"›",false,Accent,19);
            g.Text($"{briefing.Page+1}/{briefing.Pages}",(prev.Mid+next.Mid)*.5f,text.Y+6,13,Mist,1,.5f);
        }
        if(map.Mission!=null && archive!=null)Button(g,layout.Archive,"完整简报    B",false,Accent,14);
        for(int i=0;i<MissionText.Lines;i++)
            g.Text(briefing.Line(i),x,text.Y+39+i*23,16,Snow);
        g.Line(x,y+437,x+w,y+437,Mist,.36f);
        Button(g,ClientCell(layout),expansion?"独立启动《尤里的复仇》客户端":"独立启动《红警 2》客户端",false,Accent,15);
        g.Text("难度",x,layout.Difficulty(0).Y+8,15,Mist);
    }

    private void DrawSkirmish(OpsCanvas g,DeploymentLayout layout,MapEntry map,int selected)
    {
        float x=layout.Right,top=g.H/2-297;
        {
            float w=g.W-849;
            g.Text("战场侦察    /    TERRAIN SURVEY",404,top+5,15,Accent);
            Preview(g,map,404,top+52,w,475,true);
            g.Dot(416,top+565,4,Accent);g.Text(!map.Parsed?"读取我方位置":map.Map.Waypoints.ContainsKey(0)?"我方参考点":"我方自动选址",428,top+552,16,Snow);
            g.Dot(567,top+565,4,Accent==Red?Ice:Red);g.Text(!map.Parsed?"读取敌方位置":map.Map.Waypoints.ContainsKey(1)?"敌方参考点":"敌方自动选址",579,top+552,16,Snow);
            if(map.Volcano!=null)
            {
                g.Dot(416,top+599,4,Amber);g.Text("金矿",428,top+586,15,Snow);
                g.Dot(567,top+599,4,(193,133,255));g.Text("宝石",579,top+586,15,Snow);
            }
            else if(!map.Parsed)g.Text("正在读取部署信息",404,top+586,14,Mist);
            else if(map.Map.Waypoints.TryGetValue(0,out var friendly) && map.Map.Waypoints.TryGetValue(1,out var other))
            {
                float dx=friendly.X-other.X,dy=friendly.Y-other.Y;
                float cells=MathF.Sqrt(dx*dx+dy*dy);
                bool near=cells<=PlayerExperience.Active.NearStartCells;
                g.Text($"参考间距 {cells:0.#} 格   ·   "+(near?"近距，优先防守矿区":"落点随地形调整"),404,top+586,14,near?Amber:Mist,max:w);
            }
            else g.Text("以预设基地和实际可部署位置为准",404,top+586,14,Mist,max:w);
            g.Text("作战编组",x,top+2,23,Snow);
            g.Text("01   /   指挥官",x,top+54,17,Accent);
            g.Text(SelectedFaction==Faction.Allied?"盟军":"苏军",x+315,top+54,17,Snow,1,1);
            g.Line(x,top+89,x+315,top+89,Mist,.33f);
            g.Text("02   /   电脑",x,top+103,17,Accent==Red?Ice:Red);
            g.Text(SelectedFaction==Faction.Allied?"苏军":"盟军",x+315,top+103,17,Snow,1,1);
        }
        g.Text(codes[selected]+"   /   "+Terrain(map),x,top+151,14,Accent,max:317);
        g.Text(titles[selected],x-2,top+175,32,Snow,max:317);
        string start=map.Volcano!=null ? "双方各 1 辆基地车" : !map.Parsed?"读取部署信息":MapScenario.OpeningLabel(map.Map,SelectedFaction);
        g.Text($"{map.Width} × {map.Height}   /   {start}",x,top+231,15,Mist,max:317);
        if(map.Volcano!=null)
        {
            g.Text("争夺两翼矿区，经西峡或东门越过熔河。",x,top+260,15,Snow);
            g.Text("陆战   ·   岩浆与崖壁无法通行",x,top+285,14,Mist);
        }
        else g.Text(GameWorld.BaseObjective,x,top+268,15,Snow,max:317);
        g.Line(x,top+311,x+317,top+311,Mist,.36f);
        g.Text("阵营   /   FACTION",x,top+335,14,Mist);
        g.Text("敌军难度   /   AI",x,top+427,14,Mist);
    }

    private void Preview(OpsCanvas g,MapEntry map,float x,float y,float w,float h,bool pins)
    {
        g.Box(x,y,w,h,Night,.64f);
        if(g.Labels==null && Catalog?.Thumbnail(map) is {} tex)
        {
            float k=Math.Min(w/tex.Width,h/tex.Height),a=tex.Width*k,b=tex.Height*k;
            float left=x+(w-a)/2,top=y+(h-b)/2;
            g.R.Draw(tex,left*g.S,top*g.S,a*g.S,b*g.S);
            for(int i=1;i<8;i++)
            {
                g.Line(x+i*w/8,y,x+i*w/8,y+h,Snow,.1f);
                g.Line(x,y+i*h/8,x+w,y+i*h/8,Snow,.1f);
            }
            if(CommandSettings.Motion)
            {
                float v=y+h*(clock*.17f%1);
                g.Line(x,v,x+w,v,Accent,.44f);
                for(int j=1;j<=15&&v-j>y;j++)g.Box(x,v-j,w,1,Accent,(16-j)*.006f);
            }
            if(pins&&survey!=map){bounds=MapCatalog.Bounds.From(map.Map);survey=map;}
            if(pins)for(int i=0;i<2;i++)
            {
                if(!map.Map.Waypoints.TryGetValue(i,out var pt))continue;
                float u=left+a*(pt.X-pt.Y-bounds.West+1)/bounds.Span,v=top+b*(pt.X+pt.Y-bounds.North+1)/bounds.Rows;
                if(u<x||u>x+w||v<y||v>y+h)continue;
                var c=i==0?Accent:Accent==Red?Ice:Red;
                g.Beacon(u,v,c,clock,true);
                g.Dot(u,v,12,Night);g.Text((i+1).ToString(),u,v-10,14,c,1,.5f);
            }
        }
        else g.Text(Catalog?.Pending(map)==true?"正在生成地形预览":"无可用地形影像",x+w*.5f,y+h*.5f,15,Mist,1,.5f);
        g.Corners(x,y,w,h,Accent);
    }
}
#endif

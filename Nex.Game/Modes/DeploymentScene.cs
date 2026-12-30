#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using Ink = (byte R, byte G, byte B);

namespace Nex.App;

internal sealed partial class MapSelectScene
{
    private const int Rows=6;
    private readonly bool campaign;
    private readonly IReadOnlyList<MapEntry> source;
    private readonly List<int> visible=new();
    private readonly OpsKeys keys=new();
    private readonly string[] titles;
    private readonly string[] codes;
    private int first,index,filter;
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
    public Faction SelectedFaction {get;private set;}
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
        if(campaign)orbit=new CampaignOrbit(source,ConsoleProfile.Active);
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
        if(campaign)routes=new CampaignRoutes(source,codes,ConsoleProfile.Active);
        Refilter();
    }
    public void OnOpen(InputState input)=>keys.Update(input);
    internal void OpenFrom(CommandGlobe.SurfacePick point)
    {
        if(orbit?.Nearest(point,visible) is int next && next>=0)Select(next);
    }
    private void Refilter()
    {
        first=index=0;visible.Clear();
        if(routes!=null)
        {
            routes.Populate(SelectedFaction,visible);
            Select(remembered[(int)SelectedFaction]);
            return;
        }
        for(int i=0;i<source.Count;i++)
        {
            var entry=source[i];
            if(filter!=0 && filter!=Group(entry))continue;
            bool matches=entry.Volcano!=null ? "VOLCANO".Contains(search) || "EMBER".Contains(search)
                : entry.Theater.Contains(search,StringComparison.OrdinalIgnoreCase);
            if(!matches && !codes[i].Contains(search) && entry.Mission?.Scenario.Contains(search)!=true)continue;
            if(entry.Volcano!=null)visible.Insert(0,i);
            else visible.Add(i);
        }
    }
    private void Select(int next)
    {
        index=Math.Clamp(next,0,Math.Max(0,visible.Count-1));
        first=index/Rows*Rows;
        if(visible.Count>0)orbit?.Focus(visible[index]);
        if(campaign)
        {
            remembered[(int)SelectedFaction]=index;
            if(briefing.Show(SelectedMap)){mapZoom=0;zoomTarget=0;clientStatus=null;}
        }
    }
    private readonly MissionText briefing=new();
    public MapSelectAction Update(InputState input,float delta,int width,int height)
    {
        keys.Update(input);if(CommandSettings.Motion)clock+=delta;
        var g=new OpsCanvas(input,width,height);
        if(archive?.Active==true)return archive.Update(g,input,keys);
        if(campaign)return UpdateCampaign(g,input,delta);
        var layout=new DeploymentLayout(g,campaign);
        bool click=input.LeftPressed;
        if(keys[Key.Escape])
        {
            if(editing||search.Length>0){search="";editing=false;Refilter();return MapSelectAction.None;}
            CloseArchive();return MapSelectAction.Back;
        }
        if(click&&layout.Back.Hit(g)){CloseArchive();return MapSelectAction.Back;}
        if(click)editing=layout.Search.Hit(g);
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
        if(keys[Key.Up]||input.WheelDelta>0)Select(index-1);
        if(keys[Key.Down]||input.WheelDelta<0)Select(index+1);
        if(keys[33]||click&&visible.Count>Rows&&layout.Page(false).Hit(g))Select(index-Rows);
        if(keys[34]||click&&visible.Count>Rows&&layout.Page(true).Hit(g))Select(index+Rows);
        if(click)
        {
            for(int i=0;i<Filters.Length;i++)if(layout.Filter(i).Hit(g)){filter=i;Refilter();}
            for(int i=0;i<Rows&&first+i<visible.Count;i++)
            {
                if(layout.Row(i).Hit(g))
                {Select(first+i);CommandSettings.Signal();break;}
            }
            for(int i=0;i<2;i++)
                if(layout.Faction(i).Hit(g)){SelectedFaction=i==0?Faction.Allied:Faction.Soviet;CommandSettings.Signal();}
            for(int i=0;i<Levels.Length;i++)
                if(layout.Difficulty(i).Hit(g)){SelectedDifficulty=(AiDifficulty)i;CommandSettings.Signal();}
        }
        if(keys[Key.Left]||keys[Key.Right])SelectedFaction=SelectedFaction==Faction.Allied?Faction.Soviet:Faction.Allied;
        if(keys[9])SelectedDifficulty=(AiDifficulty)(((int)SelectedDifficulty+1)%Levels.Length);
        return keys[13]||click&&layout.Deploy.Hit(g)?Deploy():MapSelectAction.None;
    }

    private MapSelectAction Deploy()
    {
        if(SelectedMap==null)return MapSelectAction.None;
        if(campaign && routes?.Side(visible[index]) is {} required)SelectedFaction=required;
        if(SelectedMap.Mission is {} operation && archive?.Deploy(operation)==true)return MapSelectAction.None;
        CloseArchive();CommandSettings.Signal();return MapSelectAction.Start;
    }
    public void Draw(SpriteRenderer renderer,InputState input,int width,int height)
    {
        var g=new OpsCanvas(input,width,height,renderer);
        if(archive?.Active==true){archive.Draw(g with {FineText=true});return;}
        DrawDeployment(g);
        if(!campaign&&CommandSettings.Motion)OrbitalArt.FadePage(g,clock/(ConsoleProfile.Active.Transfer*.52f),true);
    }
    private static void Button(OpsCanvas g,OrbitalConsole.Cell area,string label,bool on,Ink color,float size=16)
        =>g.Option(label,area.X,area.Y,area.W,area.H,on,color,size);

    internal void DrawDeployment(OpsCanvas g)
    {
        if(campaign){DrawCampaign(g with {FineText=true});return;}
        var layout=new DeploymentLayout(g,false);
        if(g.Labels==null){OperationsArt.Background(g,clock,true);g.Shade(g.W,-g.W*.43f,1);}
        var side=layout.Brief;
        g.Box(side.X,side.Y,side.W,side.H,Night,.78f);
        g.Line(side.X,side.Y+2,side.X,side.Y+side.H-2,Mist,.36f);
        g.Frame("直接作战","SKIRMISH   /   1 VS 1",Accent);
        DrawDirectory(g,layout);
        Button(g,layout.Back,"ESC    返回",false,Accent);
        g.Text("↑ ↓   选择地图        ← →   切换阵营        TAB   难度        ENTER   部署",g.W-56,g.H-70,14,Mist,1,1);
        if(SelectedMap is not {} map)
        {
            float mid=g.W/2;
            g.Text("没有匹配的地图",mid,g.H/2-30,24,Snow,1,.5f);
            g.Text(source.Count==0?"未读取到地图包":"切换地形或按 Esc 清除搜索",mid,g.H/2+20,16,Mist,1,.5f);
            return;
        }
        int selected=visible[index];
        DrawSkirmish(g,layout,map,selected);
        Button(g,layout.Faction(0),"盟军",SelectedFaction==Faction.Allied,Ice);
        Button(g,layout.Faction(1),"苏军",SelectedFaction==Faction.Soviet,Red);
        for(int i=0;i<Levels.Length;i++)
            Button(g,layout.Difficulty(i),Levels[i],(int)SelectedDifficulty==i,Accent);
        var deploy=layout.Deploy;
        g.Primary("部署部队    /    "+codes[selected],deploy.X,deploy.Y,deploy.W,Accent);
    }

    private void DrawDirectory(OpsCanvas g,DeploymentLayout layout)
    {
        float left=layout.Left,right=left+layout.ListWidth;
        float heading=layout.RowY-140;
        g.Text("选择战场",left-1,heading,21,Snow);
        g.Text($"{visible.Count:D2}  /  {source.Count:D2}",right,heading+5,13,Mist,1,1);
        var box=layout.Search;
        g.Box(left,box.Y,box.W,box.H,Steel,.88f);
        float cy=box.Y+box.H*.5f-2;
        g.Ring(left+17,cy,6,6,Mist,1);g.Line(left+21,cy+4,left+27,cy+10,Mist,1,2);
        const string hint="搜索编号或地形英文名    /";
        g.Text(search.Length==0&&!editing?hint:search+(editing?"_":""),left+36,cy-9,15,editing?Snow:Mist,max:box.W-39);
        g.Line(left,box.Y+box.H,right,box.Y+box.H,editing?Accent:Mist,.62f);
        for(int i=0;i<Filters.Length;i++)Button(g,layout.Filter(i),Filters[i],filter==i,Accent,14);
        for(int i=0;i<Rows&&first+i<visible.Count;i++)
        {
            int id=visible[first+i];var m=source[id];
            var row=layout.Row(i);
            bool active=index==first+i;
            if(active||row.Hit(g))g.Box(row.X,row.Y,row.W,row.H,Accent,active?.15f:.075f);
            if(active)g.Box(row.X,row.Y,3,row.H,Accent);
            float tx=row.X+14;
            g.Text(titles[id],tx,row.Y+8,21,active?Snow:Mist,max:216);
            g.Text(codes[id],right-14,row.Y+13,14,active?Accent:Mist,1,1);
            g.Text($"{Terrain(m)}     /     {m.Width} × {m.Height}",tx+1,row.Y+41,14,Mist,max:274);
            g.Line(row.X,row.Y+row.H,row.X+row.W,row.Y+row.H,Mist,.29f);
        }
        if(visible.Count<=Rows)return;
        Button(g,layout.Page(false),"上一页",false,Accent,14);
        Button(g,layout.Page(true),"下一页",false,Accent,14);
        string count=$"第 {index+1} / {visible.Count} 张";
        g.Text(count,(left+right)/2,layout.Page(false).Y+8,14,Mist,1,.5f);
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
            if(campaign && mapZoom>.001f)
            {
                float f=1+mapZoom*(Math.Max(w/tex.Width,h/tex.Height)/k*1.24f-1);
                float sw=Math.Min(tex.Width,w/(k*f)),sh=Math.Min(tex.Height,h/(k*f));
                a=sw*k*f;b=sh*k*f;left=x+(w-a)*.5f;top=y+(h-b)*.5f;
                g.R.DrawRegion(tex,(tex.Width-sw)*lookX,(tex.Height-sh)*lookY,sw,sh,
                    left*g.S,top*g.S,a*g.S,b*g.S,g.Opacity);
            }
            else g.R.Draw(tex,left*g.S,top*g.S,a*g.S,b*g.S,g.Opacity);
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

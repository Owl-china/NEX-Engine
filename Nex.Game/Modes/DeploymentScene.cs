#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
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
    private string search="";
    private bool editing;
    private float clock;
    private MapEntry? survey;
    private MapCatalog.Bounds bounds;
    private static readonly string[] Filters=["全部","温带","雪地","城镇","其他"];
    private static readonly string[] Missions=["月背回声","冻土防线","白夜封锁","沙海之眼","无声街区","钢铁走廊","远城破晓","灼热边界","林海伏击","断电时刻","静默突围","暮色长街","狭路交锋","终局信号"];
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
        if(campaign)orbit=new CampaignOrbit(source,ConsoleProfile.Active);
        var seen = new Dictionary<string,int>(StringComparer.Ordinal);
        titles=new string[source.Count];codes=new string[source.Count];
        for(int i=0;i<source.Count;i++)
        {
            codes[i]=(campaign?"OP":"SK")+$"{i+1:D3}";
            titles[i]=source[i].Volcano!=null?FrontierVolcano.Name:
                campaign&&i<Missions.Length?Missions[i]:Prefix[i%Prefix.Length]+Suffix[(i*5+i/Prefix.Length)%Suffix.Length];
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
    private void Refilter()
    {
        first=index=0;visible.Clear();
        for(int i=0;i<source.Count;i++)
        {
            var entry=source[i];
            if(filter!=0 && filter!=Group(entry))continue;
            bool matches=entry.Volcano!=null ? "VOLCANO".Contains(search) || "EMBER".Contains(search)
                : entry.Theater.Contains(search,StringComparison.OrdinalIgnoreCase);
            if(!matches && !codes[i].Contains(search))continue;
            if(entry.Volcano!=null)visible.Insert(0,i);
            else visible.Add(i);
        }
        if(visible.Count>0)orbit?.Focus(visible[0]);
    }
    private void Select(int next)
    {
        index=Math.Clamp(next,0,Math.Max(0,visible.Count-1));
        first=index/Rows*Rows;
        if(visible.Count>0)orbit?.Focus(visible[index]);
    }
    private static float ListY(OpsCanvas g)=>g.H/2-178;
    private readonly ReliefCamera camera=new();
    public MapSelectAction Update(InputState input,float delta,int width,int height)
    {
        keys.Update(input);if(CommandSettings.Motion)clock+=delta;
        var g=new OpsCanvas(input,width,height);
        if(orbit!=null)orbit.Update(g,input,delta,CommandSettings.Motion,editing);
        else camera.Update(g,input,delta,clock,false,false);
        float y=ListY(g),x=g.W-374,top=g.H/2-297;
        bool click=input.LeftPressed;
        if(keys[Key.Escape])
        {
            if(editing||search.Length>0){search="";editing=false;Refilter();return MapSelectAction.None;}
            return MapSelectAction.Back;
        }
        if(click&&g.Hit(49,g.H-81,166,46))return MapSelectAction.Back;
        if(click)editing=g.Hit(56,y-103,304,41);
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
        bool listWheel=!campaign||!CampaignOrbit.Over(g);
        if(keys[Key.Up]||listWheel&&input.WheelDelta>0)Select(index-1);
        if(keys[Key.Down]||listWheel&&input.WheelDelta<0)Select(index+1);
        if(keys[33]||click&&g.Hit(56,y+435,88,39))Select(index-Rows);
        if(keys[34]||click&&g.Hit(272,y+435,88,39))Select(index+Rows);
        if(click)
        {
            for(int i=0;i<5;i++)if(g.Hit(56+i*61,y-50,58,33)){filter=i;Refilter();}
            for(int i=0;i<Rows&&first+i<visible.Count;i++)
            {
                if(g.Hit(56,y+i*71,302,71))
                {Select(first+i);CommandSettings.Signal();break;}
            }
            if(orbit?.Pick(g,visible) is int id && id>=0){Select(id);CommandSettings.Signal();}
            for(int i=0;i<2;i++)
                if(g.Hit(x+i*160,top+370,156,44)){SelectedFaction=i==0?Faction.Allied:Faction.Soviet;CommandSettings.Signal();}
            for(int i=0;i<Levels.Length;i++)
                if(g.Hit(x+i*80,top+458,77,44)){SelectedDifficulty=(AiDifficulty)i;CommandSettings.Signal();}
        }
        if(keys[Key.Left]||keys[Key.Right])SelectedFaction=SelectedFaction==Faction.Allied?Faction.Soviet:Faction.Allied;
        if(keys[9])SelectedDifficulty=(AiDifficulty)(((int)SelectedDifficulty+1)%Levels.Length);
        if(SelectedMap!=null&&(keys[13]||click&&g.Hit(x,top+545,317,54)))
        {CommandSettings.Signal();return MapSelectAction.Start;}
        return MapSelectAction.None;
    }

    public void Draw(SpriteRenderer renderer,InputState input,int width,int height)
    {
        var g=new OpsCanvas(input,width,height,renderer);
        DrawDeployment(g);
        if(CommandSettings.Motion)OrbitalArt.Transfer(g,clock/(ConsoleProfile.Active.Transfer*.52f),true);
    }
    private void DrawDeployment(OpsCanvas g)
    {
        if(orbit!=null)
        {
            g=g with {FineText=true};
            orbit.Draw(g,clock,visible,index,codes);
        }
        else {OperationsArt.Background(g,camera,clock,true);g.Shade(g.W,-g.W*.43f,1);}
        g.Box(g.W-402,94,371,g.H-186,Night,.78f);
        g.Line(g.W-402,96,g.W-402,g.H-94,Mist,.36f);
        g.Frame(campaign?"战役地图推演":"直接作战",campaign?"CAMPAIGN   /   ARCHIVE":"SKIRMISH   /   1 VS 1",Accent);
        float y=ListY(g),x=g.W-374,top=g.H/2-297;
        g.Text(campaign?"行动档案":"选择战场",55,y-140,21,Snow);
        g.Text($"{visible.Count:D3}  /  {source.Count:D3}",359,y-134,13,Mist,1,1);
        g.Box(56,y-103,304,41,Steel,.88f);
        g.Ring(75,y-85,6,6,Mist,1);g.Line(79,y-81,85,y-75,Mist,1,2);
        g.Text(search.Length==0&&!editing?"搜索编号或地形英文名    /":search+(editing?"_":""),94,y-94,15,editing?Snow:Mist);
        g.Line(56,y-62,360,y-62,editing?Accent:Mist,.62f);
        for(int i=0;i<5;i++)g.Option(Filters[i],56+i*61,y-50,58,33,i==filter,Accent,14);
        for(int i=0;i<Rows&&first+i<visible.Count;i++)
        {
            int id=visible[first+i];var m=source[id];
            float ty=y+i*71;bool active=index==first+i;
            if(active||g.Hit(56,ty,302,71))g.Box(56,ty,302,71,Accent,active?.13f:.075f);
            if(active)g.Box(56,ty,3,71,Accent);
            g.Text(titles[id],70,ty+8,21,active?Snow:Mist);
            g.Text(codes[id],346,ty+13,14,active?Accent:Mist,1,1);
            g.Text(orbit!=null?$"{orbit.Region(id)}    /    {Terrain(m)}":$"{Terrain(m)}     /     {m.Width} × {m.Height}",71,ty+41,14,Mist,max:274);
            g.Line(56,ty+71,358,ty+71,Mist,.29f);
        }
        if(visible.Count>Rows)
        {
            g.Option("上一页",56,y+435,88,39,false,Accent,14);
            g.Option("下一页",272,y+435,88,39,false,Accent,14);
            g.Text($"第 {index+1} / {visible.Count} 张",207,y+444,14,Mist,1,.5f);
        }
        g.Option("ESC    返回",49,g.H-81,166,46,false,Accent);
        g.Text("↑ ↓   选择地图        ← →   切换阵营        TAB   难度        ENTER   部署",g.W-56,g.H-70,14,Mist,1,1);
        if(SelectedMap is not {} map)
        {
            g.Text("没有匹配的地图",g.W/2,g.H/2-30,26,Snow,1,.5f);
            g.Text(source.Count==0?"未读取到地图包":"切换地形或按 Esc 清除搜索",g.W/2,g.H/2+20,16,Mist,1,.5f);
            return;
        }
        int selected=visible[index];
        if(campaign)
        {
            Preview(g,map,x,top,317,135,false);
        }
        else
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
        g.Text(codes[selected]+"   /   "+(orbit==null?"":orbit.Region(selected)+"   /   ")+Terrain(map),x,top+151,14,Accent);
        g.Text(titles[selected],x-2,top+175,32,Snow);
        string start=map.Volcano!=null ? "双方各 1 辆基地车" : !map.Parsed?"读取部署信息":MapScenario.OpeningLabel(map.Map,SelectedFaction);
        g.Text($"{map.Width} × {map.Height}   /   {start}",x,top+231,15,Mist,max:317);
        if(campaign)
        {
            g.Text(Group(map) switch
            {
                1=>"侦察矿区，在基地外围架设防线。",
                2=>"优先保护补给线，分兵侦察两翼。",
                3=>"封锁城区路口，防范步兵渗透。",
                _=>map.Theater=="LUNAR"?"控制开阔地带，集火敌方前锋。":"保持机动，绕开敌方正面火力。"
            },x,top+259,16,Snow);
            g.Text("战役地图推演   ·   标准遭遇战规则",x,top+285,15,Amber,max:317);
        }
        else if(map.Volcano!=null)
        {
            g.Text("争夺两翼矿区，经西峡或东门越过熔河。",x,top+260,15,Snow);
            g.Text("陆战   ·   岩浆与崖壁无法通行",x,top+285,14,Mist);
        }
        else g.Text(GameWorld.BaseObjective,x,top+268,15,Snow,max:317);
        g.Line(x,top+311,x+317,top+311,Mist,.36f);
        g.Text("阵营   /   FACTION",x,top+335,14,Mist);
        g.Option("盟军",x,top+370,156,44,SelectedFaction==Faction.Allied,Ice);
        g.Option("苏军",x+160,top+370,156,44,SelectedFaction==Faction.Soviet,Red);
        g.Text("敌军难度   /   AI",x,top+427,14,Mist);
        for(int i=0;i<Levels.Length;i++)g.Option(Levels[i],x+i*80,top+458,77,44,(int)SelectedDifficulty==i,Accent);
        g.Primary("部署部队    /    "+codes[selected],x,top+545,317,Accent);
    }

    private void Preview(OpsCanvas g,MapEntry map,float x,float y,float w,float h,bool pins)
    {
        g.Box(x,y,w,h,Night,.64f);
        if(Catalog?.Thumbnail(map) is {} tex)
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
#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using static Nex.App.OrbitalArt;
using static System.MathF;
using Ink=(byte R,byte G,byte B);
using Cell=Nex.App.OrbitalConsole.Cell;

namespace Nex.App;

internal sealed partial class MapSelectScene
{
    private readonly record struct ChartPoint(int Order,Vector2 UV);
    private readonly List<ChartPoint> points=new();
    private MapEntry? markersFor;
    private int chartPage;
    private Cell chartImage;
    private Vector2 chartOrigin;
    private bool movedOnChart;
    internal int Markers=>points.Count;
    internal void ProjectOrders(MapEntry map)
    {
        // Do not force the lazy scenario or compete with the thumbnail worker.
        if(markersFor==map||!map.Parsed)return;
        points.Clear();
        var terrain=map.Map;
        var bounds=MapCatalog.Bounds.From(terrain);
        for(int i=0;i<briefing.Tasks.Count;i++)
        {
            var order=briefing.Tasks[i];
            if(order.Types.Length==0)continue;
            void Add(IReadOnlyList<Nex.Engine.Formats.MapPlacement> set)
            {
                foreach(var p in set)
                {
                    if(!order.Matches(p))continue;
                    float u=(p.X-p.Y-bounds.West+1)/(float)bounds.Span;
                    float v=(p.X+p.Y-bounds.North+1)/(float)bounds.Rows;
                    if(u>=0&&u<=1&&v>=0&&v<=1)points.Add(new(i,new(u,v)));
                }
            }
            Add(terrain.Units);Add(terrain.Infantry);Add(terrain.Structures);
        }
        markersFor=map;
    }
    private static Vector2 Locate(Cell box,ChartPoint p)=>new(box.X+p.UV.X*box.W,box.Y+p.UV.Y*box.H);
    private int ChartCount=>Math.Min(MissionText.PerPage,briefing.Tasks.Count-chartPage*MissionText.PerPage);
    private int ChartPages=>Math.Max(1,(briefing.Tasks.Count+MissionText.PerPage-1)/MissionText.PerPage);
    private int ChartHit(OpsCanvas g,DeploymentLayout l)
    {
        for(int i=0;i<ChartCount;i++)
            if(l.Legend(i,ChartCount).Hit(g))return chartPage*MissionText.PerPage+i;
        int hit=-1;
        float distance=17;
        if(chartImage.W<=0)return -1;
        foreach(var p in points)
        {
            float d=Vector2.Distance(Locate(chartImage,p),new(g.X,g.Y));
            if(d<distance||d==distance&&p.Order==expanded){distance=d;hit=p.Order;}
        }
        return hit;
    }
    private void InspectChart(OpsCanvas g,DeploymentLayout l,InputState input)
    {
        bool click=input.LeftPressed;
        if(keys[Key.Escape]||input.RightPressed||input.WheelDelta<0||
            click&&(l.Deploy.Hit(g)||l.Dismiss.Hit(g)||!l.Brief.Hit(g)))
        {zoomTarget=0;return;}
        if(!click||zoomTarget==0)return;
        int hit=ChartHit(g,l);
        if(hit<0)
        {
            if(ChartPages>1&&NextLegend(l).Hit(g))chartPage=(chartPage+1)%ChartPages;
            else if(l.Chart.Hit(g))zoomTarget=0;
            return;
        }
        ReadPanel(true);
        chartPage=hit/MissionText.PerPage;
        PagePanel(chartPage-briefing.Page);
        expanded=hit;
    }
    private static Cell NextLegend(DeploymentLayout l)=>new(l.Right+l.Inner-132,l.Brief.Y+10,84,42);
    private static Cell Between(Cell a,Cell b,float t)=>new(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t,
        a.W+(b.W-a.W)*t,a.H+(b.H-a.H)*t);
    private Ink MarkColor(int i)=>briefing.Tasks[i].Kind switch
    {
        "protect"=>Amber,"contact"=>Ice,"secondary"=>Pale,_=>Red
    };
    private bool CoveredBy(int order,Vector2 uv)
    {
        foreach(var other in points)
            if(other.Order==order&&other.UV==uv)return true;
        return false;
    }
    private void DrawChart(OpsCanvas g,DeploymentLayout l,MapEntry map)
    {
        float t=Smooth(mapZoom);
        var row=l.Atlas;
        bool hot=row.Hit(g)&&t==0;
        g.Box(row.X,row.Y,row.W,1,Mist,.3f);
        g.Box(row.X,row.Y+row.H,row.W,1,Mist,.3f);
        int selected=briefing.Objectives?expanded:-1;
        var target=selected>=0?briefing.Tasks[selected]:null;
        g.Text(target?.Label??orbit!.Region(visible[index]),row.X+68,row.Y+12,16,hot?Accent:Snow,max:row.W-109);
        g.Text(target==null?"展开战术地图":target.Role+"  /  展开地图",row.X+68,row.Y+39,13,Mist);
        float x=row.X+row.W-22,y=row.Y+34;
        g.Ring(x,y,8,8,hot?Accent:Snow,1,24);
        g.Line(x+6,y+6,x+13,y+13,Snow,1,2);
        g.Line(x-4,y,x+4,y,Snow);g.Line(x,y-4,x,y+4,Snow);
        if(g.Labels!=null)return;
        var b=l.Brief;
        int hover=t>.95f&&movedOnChart?ChartHit(g,l):-1;
        int active=hover>=0?hover:selected;
        if(t>0)
        {
            var c=g with {Opacity=g.Opacity*t};
            c.Box(b.X,b.Y,b.W,b.H,Night);
            c.Box(b.X,b.Y,b.W,2,Accent);
            c.Text(orbit!.Region(visible[index])+"  /  战术地图",l.Right,b.Y+22,16,Snow,max:ChartPages>1?195:270);
            if(ChartPages>1)Button(c,NextLegend(l),$"{chartPage+1} / {ChartPages}  ›",false,Accent,14);
            var close=l.Dismiss;
            for(int k=-1;k<=1;k+=2)c.Line(close.Mid-6,close.Y+21-6*k,close.Mid+6,close.Y+21+6*k,close.Hit(g)?Accent:Pale,1,2);
            for(int i=0;i<ChartCount;i++)
            {
                int id=chartPage*MissionText.PerPage+i;
                var cell=l.Legend(i,ChartCount);
                var color=MarkColor(id);
                bool on=id==active;
                c.Box(cell.X,cell.Y,cell.W-3,cell.H,on?color:Steel,on?.16f:.7f);
                c.Box(cell.X,cell.Y+cell.H-2,cell.W-3,2,color,on?1:.33f);
                c.Text($"{id+1:00}  {briefing.Tasks[id].Role}",cell.Mid,cell.Y+9,14,color,1,.5f);
            }
            int info=hover>=0?hover:selected>=0&&selected/MissionText.PerPage==chartPage?selected:ChartCount>0?chartPage*MissionText.PerPage:-1;
            if(info>=0)
            {
                var task=briefing.Tasks[info];
                for(int i=0;i<task.Head.Length;i++)c.Text(task.Head[i],l.Right,b.Y+552+i*19,14,MarkColor(info));
                bool placed=false;
                foreach(var p in points)if(p.Order==info){placed=true;break;}
                c.Text(placed?task.Label+"  /  初始位置":"未标注固定位置",l.Right,b.Y+597,13,Pale,max:l.Inner);
            }
            else c.Text(titles[visible[index]],l.Right,b.Y+560,17,Pale,max:l.Inner);
            Button(c,l.Deploy,"返回任务",true,Accent);
        }
        var frame=Between(l.Miniature,l.Chart,t);
        g.Box(frame.X,frame.Y,frame.W,frame.H,Steel,.66f);
        if(Catalog?.Thumbnail(map) is not {} tex)
        {
            chartImage=default;
            bool pending=Catalog?.Pending(map)==true;
            g.Text(t>.7f?pending?"正在生成地形预览":"无可用地形影像":pending?"···":"—",frame.Mid,frame.Y+frame.H/2-9,14,Mist,1,.5f);
            return;
        }
        ProjectOrders(map);
        float scale=Min(frame.W/tex.Width,frame.H/tex.Height);
        float w=tex.Width*scale,h=tex.Height*scale;
        var image=new Cell(frame.Mid-w*.5f,frame.Y+(frame.H-h)*.5f,w,h);
        chartImage=image;
        g.R.Draw(tex,image.X*g.S,image.Y*g.S,w*g.S,h*g.S,g.Opacity);
        g.Corners(image.X,image.Y,w,h,Accent,4+8*t,.7f);
        float phase=clock%Panel.MapPeriod;
        float sweep=CommandSettings.Motion&&CommandSettings.Scan&&phase<Panel.MapSweep?phase/Panel.MapSweep:-1;
        if(sweep>=0)
        {
            float v=image.Y+h*sweep;
            for(int j=0;j<=8&&v-j>=image.Y;j++)g.Box(image.X,v-j,w,1.3f,Accent,j==0?.87f:(9-j)*.023f);
        }
        for(int j=0;j<points.Count;j++)
        {
            var p=points[j];
            bool on=p.Order==active;
            if(!on&&active>=0&&CoveredBy(active,p.UV))continue;
            var pt=Locate(image,p);
            if(t<.5f)
            {
                bool overlap=false;
                for(int previous=0;previous<j;previous++)
                    if(points[previous].Order==p.Order&&Vector2.DistanceSquared(pt,Locate(image,points[previous]))<64)
                    {overlap=true;break;}
                if(overlap)continue;
            }
            var col=MarkColor(p.Order);
            float r=2+3.5f*t;
            if(sweep>=0&&Abs(p.UV.Y-sweep)<.05f)g.Glow(pt.X,pt.Y,r*4,col,.85f);
            g.Dot(pt.X,pt.Y,r+1.7f,Night);
            switch(briefing.Tasks[p.Order].Kind)
            {
                case "contact":g.Box(pt.X-r,pt.Y-r,2*r,2*r,col);break;
                case "protect":g.Dot(pt.X,pt.Y,r,col);break;
                default:CampaignPictures.Diamond(g,pt.X,pt.Y,r+1,col,1,true);break;
            }
            if(on)g.Ring(pt.X,pt.Y,r*2.2f,r*2.2f,col,1,28);
        }
    }
}
#endif

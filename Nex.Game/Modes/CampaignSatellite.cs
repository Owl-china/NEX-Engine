#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Engine;
using static System.MathF;
using static Nex.App.OpsCanvas;
using Cell=Nex.App.OrbitalConsole.Cell;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

internal sealed class MissionGallery
{
    internal int Page {get;private set;}
    internal int Previous {get;private set;}
    internal float Blend {get;private set;}=1;
    private float timer;
    internal float Progress(ConsoleProfile config)=>config.PhotoTime>0?Math.Clamp(timer/config.PhotoTime,0,1):0;
    internal void Reset(){Page=Previous=0;timer=0;Finish();}
    internal void Finish()=>Blend=1;
    internal void Show(int page,int count,bool fade)
    {
        if(count<=0)return;
        timer=0;
        int next=((page%count)+count)%count;
        if(next==Page)return;
        Previous=Page;Page=next;Blend=fade?0:1;
    }
    internal void Tick(float dt,ConsoleProfile config,bool play,int count)
    {
        Blend=config.PhotoFade>0?Min(1,Blend+dt/config.PhotoFade):1;
        if(!play||count<2||config.PhotoTime==0)return;
        timer+=dt;
        if(timer>=config.PhotoTime)Show(Page+1,count,config.PhotoFade>0);
    }
}

internal sealed partial class CampaignOrbit
{
    private readonly int[] tiles;
    internal int Tile(int id)=>tiles[id];
    private int selected=-1;
    private bool cardVisible=true,enlarged;
    private readonly MissionGallery gallery=new();
    internal MissionGallery Gallery=>gallery;
    internal bool Enlarged=>enlarged;
    private float trailClock=-1,scanClock;
    internal float TrailClock=>trailClock;
    private Vector2 parallax;
    internal void ToggleCard(){cardVisible=!cardVisible;enlarged=false;}
    private static Cell Tab(Cell box,int i,int count)=>new(box.X+i*box.W/count,box.Y+box.H-17,box.W/count,17);
    internal bool HandleGallery(OpsCanvas g,InputState input,bool click)
    {
        if(Card(g) is not {} box||!box.Hit(g))return false;
        int count=CampaignPictures.Count(tiles[selected]);
        if(input.WheelDelta!=0)
        {
            gallery.Show(gallery.Page-Math.Sign(input.WheelDelta),count,CommandSettings.Motion);
            return true;
        }
        if(!click)return false;
        if(count>1)for(int i=0;i<count;i++)
            if(Tab(box,i,count).Hit(g))
            {
                gallery.Show(i,count,CommandSettings.Motion);
                return true;
            }
        enlarged=!enlarged;
        return true;
    }
    internal bool Shrink()
    {
        if(!enlarged)return false;
        enlarged=false;
        return true;
    }
    internal int? LegAt(OpsCanvas g,int index)=>Over(g)&&!OverCard(g)?flights.Hit(g,index):null;
    internal bool OverCard(OpsCanvas g)=>Card(g) is {} frame&&frame.Hit(g);
    private Cell? Card(OpsCanvas g)
    {
        if(!cardVisible||selected<0||tiles[selected]<0)return null;
        var view=new DeploymentLayout(g).View;
        float w=enlarged?Min(448,view.W*.76f):185,h=w*.75f+68;
        if(enlarged)return new(view.Mid-w/2,view.Y+(view.H-h)/2,w,h);
        if(sites[selected]==null)return new(view.Mid-w/2,view.Y+58,w,h);
        if(Marker(g,selected) is not {} p)return null;
        float x=p.X+88+w<view.X+view.W-8?p.X+88:p.X-w-88;
        float y=p.Y>view.Y+h+42?p.Y-h-32:p.Y+42;
        return new(Math.Clamp(x,view.X+8,view.X+view.W-w-8),Math.Clamp(y,view.Y+8,view.Y+view.H-h-8),w,h);
    }
    internal void DrawScan(OpsCanvas g,Cell image,Ink ink)
    {
        float phase=config.ScanProgress(scanClock);
        if(!CommandSettings.Motion||!CommandSettings.Scan||phase<0)return;
        float v=image.Y+image.H*phase,a=Sin(PI*phase);
        g.Box(image.X,v,image.W,1.4f,ink,a*.75f);
        for(int j=1;j<=8&&v-2*j>=image.Y;j++)g.Box(image.X,v-2*j,image.W,2,ink,a*(9-j)*.018f);
    }

    private void DrawGallery(OpsCanvas g,DeploymentLayout area,IReadOnlyList<int> visible,int index,int hot,
        string[] titles,Ink ink)
    {
        if(index<0||index>=visible.Count)return;
        int id=visible[index];
        if(Card(g) is {} frame)
        {
            float x=frame.X,y=frame.Y,w=frame.W,h=frame.H-68;
            if(!enlarged&&Marker(g,id) is {} p)
            {
                float to=frame.Mid>p.X?x:x+w;
                float lineY=y>p.Y?y+12:y+h+24;
                float elbow=p.X+Math.Sign(to-p.X)*Min(42,Abs(to-p.X)*.6f);
                g.Line(p.X,p.Y,elbow,lineY,ink,.84f);
                g.Line(elbow,lineY,to,lineY,ink,.84f);
            }
            g.Box(x-3,y-3,w+6,frame.H+6,Night,.92f);
            g.Box(x,y+h,w,68,(6,19,30));
            var image=new Cell(x,y,w,h);
            if(gallery.Blend<1)CampaignPictures.Draw(g,tiles[id],image,page:gallery.Previous);
            bool loaded=CampaignPictures.Draw(g,tiles[id],image,alpha:OrbitalArt.Smooth(gallery.Blend),page:gallery.Page);
            if(!loaded)g.Text(Region(id),frame.Mid,y+h/2-10,14,Mist,1,.5f,w-12);
            int count=CampaignPictures.Count(tiles[id]);
            if(count>1)for(int i=0;i<count;i++)
            {
                var tab=Tab(frame,i,count);
                bool active=i==gallery.Page;
                g.Box(tab.X+3,tab.Y+7,tab.W-6,active?3:2,tab.Hit(g)?Snow:ink,active||tab.Hit(g)?1:.32f);
            }
            g.Corners(x-1,y-1,w+2,frame.H+2,ink,12,frame.Hit(g)?1:.68f);
            g.Text(titles[id],x+9,y+h+5,15,Snow,1,0,w-32);
            string caption=sites[id] switch
            {
                null=>"区域参考影像",
                {Moon:true}=>"月面参考影像",
                {} s=>FormattableString.Invariant($"{Abs(s.Latitude):0.0}°{(s.Latitude<0?"S":"N")}   {Abs(s.Longitude):0.0}°{(s.Longitude<0?"W":"E")}")
            };
            g.Text(caption,x+9,y+h+27,12,ink);
            g.Box(x+w-20,y+h+31,12,1,ink);
            if(!enlarged)g.Box(x+w-14.5f,y+h+25.5f,1,12,ink);
        }
        if(enlarged||g.Passive)return;
        var view=area.View;
        void Badge(string label,float x,float y,float width)
        {
            x=Math.Clamp(x,view.X+4,view.X+view.W-width-4);
            y=Math.Clamp(y,view.Y+4,view.Y+view.H-32);
            g.Box(x,y,width,28,Night,.96f);
            g.Box(x,y,2,28,ink);
            g.Text(label,x+8,y+4,14,Snow,1,0,width-13);
        }
        if(hot>=0&&hot<visible.Count&&hot!=index&&Marker(g,visible[hot]) is {} mark)
        {
            g.Ring(mark.X,mark.Y,12,12,ink,1);
            Badge(titles[visible[hot]],mark.X+15,mark.Y-33,154);
        }
        else if(hot<0&&LegAt(g,index) is int pos&&pos>=0&&pos<visible.Count)
        {
            int other=visible[pos];
            string distance=sites[id] is {Moon:false} a&&sites[other] is {Moon:false} b
                ?$"  ·  {CampaignFlights.Distance(a,b):N0} km":"";
            Badge((pos<index?"上一关  ":"下一关  ")+titles[other]+distance,g.X-116,g.Y-39,246);
        }
        else if(tiles[id]<0&&Marker(g,id) is {} pin)Badge(titles[id],pin.X+15,pin.Y-33,154);
    }
}
#endif

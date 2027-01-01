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
    private static ConsoleProfile Panel=>ConsoleProfile.Active;
    private float departure=-1,reading=1,tabOffset,difficultyX=-1;
    private int expanded=-1;
    private readonly float[] folds=new float[MissionText.PerPage];
    private bool paused,panelReady;
    private Vector2 tilt;
    private string? pinned;
    private readonly List<(Cell Area,string Text)> intelHits=new();
    private readonly Dictionary<string,List<string>> noteLines=new(StringComparer.Ordinal);
    private static float Phase(float time,float span)=>span<=0?1:Math.Clamp(time/span,0,1);
    private float Flight=>departure<Panel.ReadyTime?0:Phase(departure-Panel.ReadyTime,Panel.FlyTime);
    internal float ReadingProgress=>reading;
    internal bool ChartOpen=>zoomTarget>0;
    internal int OpenOrder=>expanded;
    private void ResetFieldPanel()
    {
        mapZoom=zoomTarget=0;tilt=default;
        markersFor=null;points.Clear();chartPage=0;
        ResetOrders();
        reading=panelReady&&CommandSettings.Motion?0:1;
        panelReady=true;tabOffset=0;
    }
    private void ResetOrders()
    {
        pinned=null;intelHits.Clear();
        expanded=briefing.HasObjectives?briefing.Page*MissionText.PerPage:-1;
        Array.Clear(folds);folds[0]=1;
    }
    private void ReadPanel(bool goals)
    {
        if(!briefing.Read(goals))return;
        ResetOrders();reading=CommandSettings.Motion?0:1;
    }
    private void PagePanel(int delta)
    {
        int page=briefing.Page;
        briefing.Move(delta);
        if(page!=briefing.Page)ResetOrders();
    }
    private int PhotoCount=>visible.Count>0?CampaignPictures.Count(orbit!.Tile(visible[index])):0;
    private void TickPanel(OpsCanvas g,DeploymentLayout l,float dt,bool motion)
    {
        float Ease(float from,float to)=>motion?Approach(from,to,dt,Panel.Hover):to;
        reading=motion?Min(1,reading+Phase(dt,Panel.BriefFade)):1;
        tabOffset=Ease(tabOffset,briefing.Objectives?1:0);
        difficultyX=difficultyX<0?(int)SelectedDifficulty:Ease(difficultyX,(int)SelectedDifficulty);
        for(int j=0;j<folds.Length;j++)
            folds[j]=Ease(folds[j],expanded==briefing.Page*folds.Length+j?1:0);
        if(motion)orbit!.Gallery.Tick(dt,Panel,!paused&&!orbit.Enlarged&&mapZoom<=0,PhotoCount);
        else orbit!.Gallery.Finish();
        var h=l.Hero;
        var target=motion&&h.Hit(g)&&zoomTarget==0
            ?new Vector2((g.X-h.Mid)*2/h.W,(g.Y-h.Y)*2/h.H-1)*Panel.PhotoShift:default;
        tilt=new(Ease(tilt.X,target.X),Ease(tilt.Y,target.Y));
        float step=motion?Phase(dt,Panel.MapOpen):1;
        mapZoom=Math.Clamp(mapZoom+Math.Sign(zoomTarget-mapZoom)*step,0,1);
        if(zoomTarget>0&&Vector2.DistanceSquared(chartOrigin,new(g.X,g.Y))>9)movedOnChart=true;
    }
    private bool HandleFieldPanel(OpsCanvas g,DeploymentLayout l,InputState input)
    {
        bool click=input.LeftPressed;
        string? prior=pinned;
        if(click)pinned=null;
        if(l.Hero.Hit(g)&&PhotoCount>1)
        {
            int n=PhotoCount;
            var gallery=orbit!.Gallery;
            if(input.WheelDelta!=0)gallery.Show(gallery.Page-Math.Sign(input.WheelDelta),n,CommandSettings.Motion);
            if(click)
            {
                if(l.PhotoPause.Hit(g)&&CommandSettings.Motion&&Panel.PhotoTime>0)paused=!paused;
                for(int i=0;i<n;i++)if(l.PhotoButton(i,n).Hit(g))gallery.Show(i,n,CommandSettings.Motion);
            }
        }
        if(l.Atlas.Hit(g)&&(click||input.WheelDelta>0))
        {
            zoomTarget=1;
            chartOrigin=new(g.X,g.Y);movedOnChart=false;
            chartPage=Math.Max(0,expanded)/MissionText.PerPage;
            return true;
        }
        if(l.Narrative.Hit(g))
        {
            if(input.WheelDelta!=0)PagePanel(-Math.Sign(input.WheelDelta));
            if(click)
            {
                if(l.Tab(0).Hit(g))ReadPanel(false);
                else if(l.Tab(1).Hit(g))ReadPanel(true);
                else if(briefing.Pages>1&&l.TextPage(false).Hit(g))PagePanel(-1);
                else if(briefing.Pages>1&&l.TextPage(true).Hit(g))PagePanel(1);
                else if(briefing.Objectives)
                {
                    for(int j=0;j<folds.Length;j++)
                    {
                        int i=briefing.Page*folds.Length+j;
                        if(i<briefing.Tasks.Count&&OrderCell(l,j).Hit(g))
                            expanded=expanded==i?-1:i;
                    }
                }
                else foreach(var hit in intelHits)if(hit.Area.Hit(g)&&prior!=hit.Text)pinned=hit.Text;
                return true;
            }
        }
        return false;
    }
    private MapSelectAction AdvanceFlight(OpsCanvas g,InputState input,float dt,bool motion)
    {
        if(keys[Key.Escape]){departure=-1;return MapSelectAction.None;}
        orbit!.Update(g,input,dt,motion,true);
        departure+=dt;
        if(motion&&departure<Panel.ReadyTime+Panel.FlyTime)return MapSelectAction.None;
        departure=-1;
        return Deploy();
    }
    private static void ShadowEdge(OpsCanvas g,Cell band)
    {
        if(g.Labels!=null)return;
        float x=band.X*g.S,y=band.Y*g.S,u=x+band.W*g.S,v=y+band.H*g.S;
        uint rgb=(uint)(Night.R|Night.G<<8|Night.B<<16);
        g.R.DrawGradientQuad(null,0,0,0,0,new(x,y),new(u,y),new(u,v),new(x,v),
            rgb,rgb|((uint)(255*g.Opacity)<<24));
    }
    private void DrawApproach(OpsCanvas g)
    {
        float t=Smooth((Flight-.28f)/.65f);
        if(t<=0||visible.Count==0)return;
        var a=g with {Opacity=g.Opacity*t};
        a.Box(0,0,g.W,g.H,Night,.97f);
        CampaignPictures.Draw(a,orbit!.Tile(visible[index]),new(0,0,g.W,g.H),true,.85f,magnification:1+.25f*t);
        float x=g.W/2,y=g.H*.5f,r=120-65*t;
        a.Ring(x,y,r,r,Accent,.86f,72);
        a.Line(x-r-16,y,x+r+16,y,Accent,.9f);
        a.Line(x,y-r-16,x,y+r+16,Accent,.9f);
        ShadowEdge(a,new(0,g.H-288,g.W,288));
        a.Text(titles[visible[index]],x,g.H-157,32,Snow,1,.5f);
        a.Text(orbit.Region(visible[index])+"  /  "+Levels[(int)SelectedDifficulty],x,g.H-100,16,Pale,1,.5f);
    }

    private void DrawMissionTitle(OpsCanvas g,DeploymentLayout l,int pos)
    {
        int id=visible[pos];
        var m=source[id].Mission;
        string tag=m==null?routes!.Groups[routes.GroupAt(pos)].Title:
            (m.Scenario[0] switch {'A'=>"ALLIED",'S'=>"SOVIET",_=>"TRAINING"})+"   /   "+m.Scenario.Substring(3,2);
        var h=l.Hero;
        float x=l.Right,top=h.Y+14;
        g.Box(x,top,120,28,Night,.88f);
        g.Text(tag,x+9,top+5,13,Accent,max:104);
        g.Box(x+l.Inner-128,top,128,28,Night,.8f);
        g.Text(orbit!.Region(id),x+l.Inner-64,top+4,14,Snow,1,.5f,119);
        string caption=Panel.OperationNames?.ReadString(codes[id])??m?.Group??"";
        g.Text(caption,x,l.TitleY-24,13,Amber,max:l.Inner);
        float space=l.Inner-(PhotoCount>1?PhotoCount*24+34:0);
        float font=Math.Clamp((space-5)/Math.Max(1,titles[id].Length),16,32);
        g.Text(titles[id],x,l.TitleY+(32-font)*.55f,font,Snow,max:space);
    }
    private void DrawHero(OpsCanvas g,DeploymentLayout l)
    {
        var h=l.Hero;
        var gallery=orbit!.Gallery;
        int tile=orbit.Tile(visible[index]);
        float t=gallery.Progress(Panel);
        float crop=CommandSettings.Motion?1+2*Panel.PhotoShift/h.H:1;
        // The pin keeps the landmark. Start the panel on the next local photograph.
        int count=PhotoCount;
        bool Picture(int page,float time,float alpha)=>CampaignPictures.Draw(g,tile,h,page:count>1?(page+1)%count:0,alpha:alpha,
            magnification:crop+(CommandSettings.Motion?Panel.PhotoPush*Smooth(time):0),shiftX:tilt.X,shiftY:tilt.Y);
        if(gallery.Blend<1)Picture(gallery.Previous,1,1);
        if(!Picture(gallery.Page,t,Smooth(gallery.Blend)))
            g.Text(orbit.Region(visible[index]),h.Mid,h.Y+78,22,Pale,1,.5f,h.W-36);
        ShadowEdge(g,new(h.X,h.Y+h.H-142,h.W,142));
        DrawMissionTitle(g,l,index);
        if(count<2)return;
        for(int i=0;i<count;i++)
        {
            var b=l.PhotoButton(i,count);
            g.Box(b.X+2,b.Y+17,b.W-4,3,Snow,b.Hit(g)?.78f:.33f);
            if(i==gallery.Page)
                g.Box(b.X+2,b.Y+17,(b.W-4)*(CommandSettings.Motion&&Panel.PhotoTime>0?Max(.08f,t):1),3,Accent);
        }
        if(!CommandSettings.Motion||Panel.PhotoTime<=0)return;
        var pause=l.PhotoPause;
        var ink=pause.Hit(g)?Accent:Snow;
        float x=pause.Mid,y=pause.Y+18;
        if(paused){g.Line(x-3,y-6,x+5,y,ink);g.Line(x+5,y,x-3,y+6,ink);g.Line(x-3,y-6,x-3,y+6,ink);}
        else for(int i=-1;i<=1;i+=2)g.Box(x+i*3,y-5,2,11,ink);
    }
    private void DrawMission(OpsCanvas g,DeploymentLayout l,MapEntry map)
    {
        var b=l.Brief;
        g.Box(b.X,b.Y,b.W,b.H,Night,.97f);
        g.Line(b.X,b.Y,b.X,b.Y+b.H,Accent,.4f);
        var canvas=g with {Passive=g.Passive||zoomTarget>0||departure>=0};
        DrawHero(canvas,l);
        DrawNarrative(canvas,l,briefing);
        var d=l.Difficulty(0);
        g.Text("难度",l.Right,d.Y+9,15,Pale);
        for(int i=0;i<Levels.Length;i++)
        {
            var f=l.Difficulty(i);
            g.Box(f.X,f.Y,f.W,f.H,Steel,f.Hit(canvas)?.98f:.66f);
        }
        float left=d.X+(l.Difficulty(1).X-d.X)*(difficultyX<0?(int)SelectedDifficulty:difficultyX);
        g.Box(left,d.Y,d.W,d.H,Accent,.13f);
        g.Box(left,d.Y+d.H-2,d.W,2,Accent);
        for(int i=0;i<Levels.Length;i++)g.Text(Levels[i],l.Difficulty(i).Mid,d.Y+9,15,i==(int)SelectedDifficulty?Accent:Pale,1,.5f);
        g.Text(Panel.DifficultyHints[(int)SelectedDifficulty],l.Right,d.Y+47,13,Mist,max:l.Inner);
        var launch=l.Deploy;
        g.Box(launch.X,launch.Y,launch.W,launch.H,launch.Hit(canvas)?Accent:Snow);
        if(departure>=0)g.Box(launch.X,launch.Y,launch.W*Phase(departure,Panel.ReadyTime),launch.H,Accent);
        g.Text(departure<0?"进入战役":"正在部署",launch.X+16,launch.Y+11,21,Night);
        g.Text("NEX 战役试玩",launch.X+launch.W-50,launch.Y+17,13,Night,1,1);
        for(int i=0;i<2;i++)
        {
            float x=launch.X+launch.W-32+i*9;
            for(int k=-1;k<=1;k+=2)g.Line(x,launch.Y+27+k*7,x+7,launch.Y+27,Night,1,2);
        }
        DrawChart(g,l,map);
        if(pinned!=null&&mapZoom==0&&!briefing.Objectives)DrawNote(g,l,pinned);
    }
}
#endif

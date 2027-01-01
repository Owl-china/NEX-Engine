#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
using static Nex.App.OpsCanvas;
using static Nex.App.OrbitalArt;
using Cell=Nex.App.OrbitalConsole.Cell;
using Chapter=Nex.App.CampaignRoutes.Chapter;
using Group=Nex.App.CampaignRoutes.Group;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

internal sealed partial class MapSelectScene
{
    private readonly List<Chapter> editions=new();
    private readonly Dictionary<Chapter,Faction> lastSide=new();
    private readonly Dictionary<(Chapter,Faction),int> lastRow=new();
    private CampaignStars stars=null!;
    private float[] header=[],photo=[],hover=[],oldHeader=[],oldPhoto=[];
    private float progress=1;
    private bool overview;
    private int peek=-1,activeId=-1;
    internal int PreviewPosition=>peek;
    private Group ChapterNow=>visible.Count==0?default:routes!.Groups[ActiveGroup];

    private void InitDeck()
    {
        CampaignPictures.Warm();
        stars=new();
        foreach(var kind in Enum.GetValues<Chapter>())
            if(routes!.Available(kind))editions.Add(kind);
        int n=source.Count;
        header=new float[n];photo=new float[n];hover=new float[n];
        oldHeader=new float[n];oldPhoto=new float[n];
        if(editions.Count>0&&!routes!.Available(editions[0],SelectedFaction))
            SelectedFaction=SelectedFaction==Faction.Allied?Faction.Soviet:Faction.Allied;
    }

    private void RememberSelection()
    {
        if(visible.Count==0)return;
        var group=ChapterNow;
        lastSide[group.Kind]=SelectedFaction;
        lastRow[(group.Kind,SelectedFaction)]=index-group.Start;
        if(activeId==visible[index])return;
        bool reset=activeId<0||!group.Contains(visible.IndexOf(activeId));
        activeId=visible[index];
        if(reset)Array.Clear(hover);
        BeginFold(reset);
    }

    private void OpenChapter(Chapter kind,Faction? side=null)
    {
        if(!routes!.Available(kind))return;
        var target=side??lastSide.GetValueOrDefault(kind,SelectedFaction);
        if(!routes.Available(kind,target))
        {
            if(side!=null)return;
            target=routes.Available(kind,Faction.Allied)?Faction.Allied:Faction.Soviet;
        }
        if(target!=SelectedFaction)
        {
            SelectedFaction=target;
            labelCursor=0;
            routes.Populate(target,visible);
            activeId=-1;
        }
        foreach(var group in routes.Groups)if(group.Kind==kind)
        {
            Select(group.Start+Math.Min(group.Count-1,lastRow.GetValueOrDefault((kind,target))));
            break;
        }
    }

    // The same interpolated heights drive hit testing and painting. A rapid
    // reversal starts from the visible frame, including a partially folded photo.
    private void BeginFold(bool snap=false)
    {
        header.CopyTo(oldHeader,0);photo.CopyTo(oldPhoto,0);
        progress=snap||overview||!CommandSettings.Motion?1:0;
        if(snap)Array.Clear(oldPhoto);
        FoldRows(0);
    }
    private void FoldRows(float dt)
    {
        var group=ChapterNow;
        if(group.Count==0)return;
        int start=Math.Clamp(index-group.Start-2,0,Math.Max(0,group.Count-5));
        progress=CommandSettings.Motion?Min(1,progress+dt/ConsoleProfile.Active.Fold):1;
        float t=Smooth(progress);
        float compact=DeploymentLayout.CompactHeight(group.Count);
        for(int j=0;j<group.Count;j++)
        {
            float h=overview?compact:j>=start&&j<start+5?52:0;
            float p=!overview&&index==group.Start+j?216:0;
            header[j]=oldHeader[j]+(h-oldHeader[j])*t;
            photo[j]=oldPhoto[j]+(p-oldPhoto[j])*t;
        }
    }
    private static Cell StarBox(Cell row)=>new(row.X+row.W-30,row.Y,30,row.H);
    private void UpdateDeck(OpsCanvas g,DeploymentLayout l,InputState input,float dt)
    {
        hotMission=peek=-1;
        if(editions.Count==0)return;
        bool click=input.LeftPressed;
        if(keys['1'])OpenChapter(Chapter.Base,SelectedFaction);
        if(keys['2'])OpenChapter(Chapter.Expansion,SelectedFaction);
        if(keys[33]||keys[34])
            OpenChapter(editions[(editions.IndexOf(ChapterNow.Kind)+editions.Count+(keys[33]?-1:1))%editions.Count]);
        if(keys[Key.Left])OpenChapter(ChapterNow.Kind,Faction.Allied);
        if(keys[Key.Right])OpenChapter(ChapterNow.Kind,Faction.Soviet);
        if(click)
        {
            for(int i=0;i<editions.Count;i++)
                if(l.Edition(i,editions.Count).Hit(g)){OpenChapter(editions[i]);return;}
            for(int i=0;i<2;i++)
                if(l.Side(i).Hit(g)){OpenChapter(ChapterNow.Kind,i==0?Faction.Allied:Faction.Soviet);return;}
            if(l.Overview.Hit(g)){overview=!overview;BeginFold();return;}
        }
        var group=ChapterNow;
        if(group.Count==0)return;
        int delta=keys[Key.Up]?-1:keys[Key.Down]?1:l.RowsArea.Hit(g)?-Math.Sign(input.WheelDelta):0;
        if(delta!=0&&group.Contains(index+delta))Select(index+delta);
        FoldRows(dt);
        float y=l.RowsArea.Y;
        for(int j=0;j<group.Count;j++)
        {
            int pos=group.Start+j;
            var row=new Cell(l.RowsArea.X,y,l.RowsArea.W,header[j]);
            y+=row.H+photo[j];
            bool hit=row.H>=20&&row.Hit(g);
            hover[j]=CommandSettings.Motion?Approach(hover[j],hit?1:0,dt,ConsoleProfile.Active.Hover):hit?1:0;
            if(hit)
            {
                hotMission=pos;
                if(click)
                {
                    if(StarBox(row).Hit(g))stars.Toggle(codes[visible[pos]]);
                    else
                    {
                        Select(pos);
                        if(overview){overview=false;BeginFold();}
                    }
                    return;
                }
            }
        }
        // This strip is read-only, even with a button held or pressed.
        if(l.Timeline.Hit(g))
        {
            int j=Math.Clamp((int)((g.X-l.Timeline.X)*group.Count/l.Timeline.W),0,group.Count-1);
            hotMission=peek=group.Start+j;
            return;
        }
        if(click&&CampaignOrbit.Over(g))
        {
            int next=orbit!.PickNext(g,visible,index,group);
            if(next==index)orbit.ToggleCard();
            else if(next>=0)Select(next);
            else if(orbit.LegAt(g,index) is int leg&&group.Contains(leg))Select(leg);
        }
    }

    private static void Star(OpsCanvas g,Cell box,bool marked,Ink accent)
    {
        if(g.Labels!=null)return;
        float x=box.Mid,y=box.Y+box.H/2;
        Ink c=marked?Amber:box.Hit(g)?accent:Mist;
        float u=x,v=y-8;
        for(int j=1;j<=10;j++)
        {
            float a=j*PI/5,r=j%2==0?8:3.9f;
            float px=x+Sin(a)*r,py=y-Cos(a)*r;
            if(marked)Tri(g,x,y,u,v,px,py,c);
            g.Line(u,v,px,py,c,marked||box.Hit(g)?1:.74f,1.15f);
            u=px;v=py;
        }
    }

    private void DrawDeck(OpsCanvas g,DeploymentLayout l)
    {
        var b=l.Directory;
        g.Box(b.X-8,b.Y,b.W+16,b.H,Night,.83f);
        var group=ChapterNow;
        for(int i=0;i<editions.Count;i++)
        {
            var tab=l.Edition(i,editions.Count);
            bool on=group.Kind==editions[i];
            var color=on?Accent:tab.Hit(g)?Snow:Mist;
            g.Text(new Group(editions[i],0,0).Title,tab.Mid,tab.Y+10,14,color,1,.5f,tab.W-3);
            g.Box(tab.X,tab.Y+40,tab.W,on?2:1,color,on?1:.28f);
            if(on)g.Glow(tab.Mid,tab.Y+40,21,color,.11f);
        }
        for(int i=0;i<2;i++)
        {
            var side=i==0?Faction.Allied:Faction.Soviet;
            var box=l.Side(i);
            bool enabled=routes!.Available(group.Kind,side),on=SelectedFaction==side;
            var ink=on?Accent:enabled&&box.Hit(g)?Snow:Mist;
            var layer=enabled?g:g with {Opacity=g.Opacity*.32f};
            layer.Box(box.X,box.Y,box.W,box.H,on?Accent:Steel,on?.14f:.21f);
            layer.Box(box.X,box.Y+box.H-1,box.W,1,ink,on?1:.31f);
            Insignia(layer,box.X+22,box.Y+28,13,i==0,ink);
            layer.Text(i==0?"盟军战役":"苏军战役",box.X+44,box.Y+8,16,ink);
            layer.Text(i==0?"A L L I E D":"S O V I E T",box.X+45,box.Y+32,10,ink);
        }
        if(group.Count==0)return;
        float x=b.X,y=l.RowsArea.Y,axis=x+37;
        for(int j=0;j<group.Count;j++)
        {
            int pos=group.Start+j,id=visible[pos];
            bool on=index==pos,marked=stars.Has(codes[id]);
            float h=header[j],height=photo[j],mid=y+h*.5f;
            if(h>=1)
            {
                var row=new Cell(x,y,b.W,h);
                float a=Sat(h/34),hot=hover[j];
                if(!on)CampaignPictures.Draw(g,orbit!.Tile(id),new(x+77,y,b.W-77,h-1),true,.12f+.25f*hot);
                g.Box(x,y,b.W,h-1,on?Accent:Night,on?.16f:.14f);
                if(!on)for(int k=0;k<10;k++)g.Box(x+77+k*11,y,11,h-1,Night,.9f-.09f*k);
                if(on||hot>.01f)
                {
                    g.Box(x,y,2,h-1,Accent,on?1:hot);
                    g.Glow(x+4,mid,19,Accent,(on?.32f:.2f*hot)*a);
                }
                g.Line(axis,j==0?mid:y,axis,j==group.Count-1?mid:y+h,Accent,pos<=index?.62f:.24f);
                if(h>23)
                {
                    float beat=CommandSettings.Motion?.5f+.5f*Sin(clock*3.3f):.5f;
                    g.Dot(axis,mid,9,Night);
                    if(on)
                    {
                        g.Glow(axis,mid,17,Accent,.18f+.28f*beat);
                        CampaignPictures.Diamond(g,axis,mid,9+2*beat,Accent,.56f+.4f*beat,false);
                    }
                    CampaignPictures.Diamond(g,axis,mid,on?5:3+hot, pos<=index||hot>.1f?Accent:Mist,a,true);
                    var ink=on?Snow:Mix(Pale,Snow,hot);
                    g.Text((j+1).ToString("D2"),x+15,mid-10,15,on?Accent:ink,a,.5f);
                    g.Text(titles[id],x+54+hot*3,mid-11,16,ink,a,0,b.W-86);
                    if(on||marked||row.Hit(g))Star(g,StarBox(row),marked,Accent);
                }
            }
            y+=h;
            if(height>=1)
            {
                var frame=new Cell(x+49,y,b.W-49,height);
                if(CampaignPictures.Draw(g,orbit!.Tile(id),frame,true,1,216))
                {
                    if(on&&height>=215)orbit.DrawScan(g,frame,Accent);
                }
                else if(height>42)
                    g.Text(orbit!.Region(id),frame.Mid,y+height*.5f-11,15,Mist,1,.5f,frame.W);
                g.Line(axis,y,axis,y+height,Accent,.34f);
                for(int k=6;k<height;k+=9)g.Line(axis-(k%45==6?10:5),y+k,axis,y+k,Accent,.41f);
            }
            y+=height;
        }
        DrawTimeline(g,l,group);
    }

    private void DrawTimeline(OpsCanvas g,DeploymentLayout l,Group group)
    {
        var bar=l.Overview;
        g.Box(bar.X,bar.Y,bar.W,bar.H,Accent,bar.Hit(g)?.17f:.055f);
        for(int k=0;k<3;k++)g.Box(bar.X+5,bar.Y+17+k*5,10,1,Accent);
        g.Text(overview?"收起列表":"全部关卡",bar.X+19,bar.Y+13,13,bar.Hit(g)?Snow:Pale);
        for(int j=0;j<group.Count;j++)
        {
            var seg=l.Segment(j,group.Count);
            int pos=group.Start+j;
            bool on=pos==index;
            var ink=pos==peek?Snow:pos<=index?Accent:Mist;
            g.Box(seg.X+1,seg.Y+21,Max(1,seg.W-2),on?4:3,ink,on||pos==peek?1:.46f);
            if(on)g.Glow(seg.Mid,seg.Y+23,10,Accent,.4f);
            if(stars.Has(codes[visible[pos]]))CampaignPictures.Diamond(g,seg.Mid,seg.Y+14,3,Amber,1,true);
        }
        g.Text($"{index-group.Start+1:D2} / {group.Count:D2}",bar.X+252,bar.Y+13,13,Pale,1,1,52);
        if(!group.Contains(peek)||g.Passive)return;
        int id=visible[peek];
        float anchor=l.Segment(peek-group.Start,group.Count).Mid;
        var frame=new Cell(Math.Clamp(anchor-83,bar.X,bar.X+86),bar.Y-154,166,122);
        g.Box(frame.X-3,frame.Y-3,172,155,Night,.99f);
        CampaignPictures.Draw(g,orbit!.Tile(id),frame,true);
        g.Box(frame.X,frame.Y+122,166,1,Accent);
        g.Text(titles[id],frame.Mid,frame.Y+126,14,Snow,1,.5f,158);
    }
}
#endif

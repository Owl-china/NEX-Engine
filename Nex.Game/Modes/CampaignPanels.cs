#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using static Nex.App.OrbitalArt;
using static System.MathF;
using Ink = (byte R,byte G,byte B);
using Cell = Nex.App.OrbitalConsole.Cell;

namespace Nex.App;

internal sealed partial class MapSelectScene
{
    private readonly CampaignRoutes? routes;
    private readonly int[] remembered=new int[2];
    private MainMenuScene? parent;
    private bool leaving;
    private float panels=1,skyStart,mapZoom,zoomTarget,lookX=.5f,lookY=.5f;
    private int hotMission=-1;
    internal int RouteSize=>visible.Count;
    internal OrbitPose? Camera=>orbit?.Pose(skyStart+clock);
    internal void AttachMenu(MainMenuScene? menu)=>parent=menu;
    internal void Synchronize(OrbitPose? pose)
    {
        if(orbit==null || pose is not {} start)return;
        skyStart=start.Time;
        orbit.Synchronize(start);
        if(SelectedMap!=null)orbit.Focus(visible[index]);
        panels=CommandSettings.Motion?0:1;
    }
    private void ChangeSide(Faction next)
    {
        if(SelectedFaction==next)return;
        SelectedFaction=next;
        labelCursor=0;
        hotMission=-1;
        Refilter();
    }

    private float Slide=>Smooth(panels);
    private int ActiveGroup=>routes!.GroupAt(index);
    private void MoveChapter(int step)
    {
        var groups=routes!.Groups;
        if(groups.Count>0)Select(groups[(ActiveGroup+groups.Count+step)%groups.Count].Start);
    }

    private void ChooseEdition(bool expansion)
    {
        for(int i=0;i<visible.Count;i++)
            if(CampaignRoutes.Expansion(source[visible[i]])==expansion){Select(i);return;}
    }

    private MapSelectAction UpdateCampaign(OpsCanvas g,InputState input,float dt)
    {
        bool motion=CommandSettings.Motion;
        var config=ConsoleProfile.Active;
        panels=motion?Math.Clamp(panels+(leaving?-1:1)*dt/(config.Transfer*.37f),0,1):leaving?0:1;
        if(leaving)
        {
            if(panels>0)return MapSelectAction.None;
            parent?.FlyHome(orbit!.Pose(skyStart+clock));
            CloseArchive();
            return MapSelectAction.Back;
        }
        var l=new DeploymentLayout(g,true,Slide);
        bool click=input.LeftPressed;
        if(keys[Key.Escape]||click&&l.Back.Hit(g))
        {
            if(keys[Key.Escape]&&zoomTarget>0){zoomTarget=0;return MapSelectAction.None;}
            if(motion&&parent!=null){leaving=true;return MapSelectAction.None;}
            CloseArchive();return MapSelectAction.Back;
        }

        orbit!.Update(g,input,dt,motion,false);
        bool overMap=l.Preview.Hit(g);
        if(overMap)
        {
            lookX=Math.Clamp((g.X-l.Preview.X)/l.Preview.W,0,1);
            lookY=Math.Clamp((g.Y-l.Preview.Y)/l.Preview.H,0,1);
            if(click)zoomTarget=zoomTarget>0?0:1;
            else if(input.WheelDelta!=0)zoomTarget=input.WheelDelta>0?1:0;
        }
        mapZoom=motion?Approach(mapZoom,zoomTarget,dt,config.Hover):zoomTarget;
        if(l.Narrative.Hit(g))
        {
            if(input.WheelDelta!=0)briefing.Move(-Math.Sign(input.WheelDelta));
            if(click)
            {
                if(l.Tab(0).Hit(g))briefing.Read(false);
                else if(l.Tab(1).Hit(g))briefing.Read(true);
                else if(l.TextPage(false).Hit(g))briefing.Move(-1);
                else if(l.TextPage(true).Hit(g))briefing.Move(1);
            }
        }
        if(keys['1']||keys['2'])ChooseEdition(keys['2']);
        if(keys[Key.Left])ChangeSide(Faction.Allied);
        if(keys[Key.Right])ChangeSide(Faction.Soviet);
        if(keys[Key.Up]||l.Directory.Hit(g)&&input.WheelDelta>0)Select(index-1);
        if(keys[Key.Down]||l.Directory.Hit(g)&&input.WheelDelta<0)Select(index+1);
        if(keys[33])MoveChapter(-1);
        if(keys[34])MoveChapter(1);
        if(keys[9])SelectedDifficulty=(AiDifficulty)(((int)SelectedDifficulty+1)%Levels.Length);
        var lanes=l.Routes(routes!.Groups);
        hotMission=lanes.Hit(g);
        if(click)
        {
            for(int i=0;i<3;i++)
            {
                if(l.Lens(i).Hit(g))
                {
                    if(i==1)orbit.CenterOn(visible.Count==0?-1:visible[index]);
                    else orbit.Zoom(i-1);
                    return MapSelectAction.None;
                }
            }
            for(int i=0;i<2;i++)
                if(l.Side(i).Hit(g))
                {
                    ChangeSide(i==0?Faction.Allied:Faction.Soviet);
                    return MapSelectAction.None;
                }
            var chapters=routes!.Groups;
            for(int i=0;i<chapters.Count;i++)
                if(lanes.Chapter(i).Hit(g))
                {
                    Select(chapters[i].Start);
                    return MapSelectAction.None;
                }
            if(hotMission>=0)Select(hotMission);
            else if(l.Step(false).Hit(g))Select(index-1);
            else if(l.Step(true).Hit(g))Select(index+1);
            else if(l.RouteCaption.Hit(g)&&visible.Count>0)orbit.CenterOn(visible[index]);
            else if(CampaignOrbit.Over(g))
            {
                int next=orbit.PickNext(g,visible,index);
                if(next>=0)Select(next);
            }
            for(int i=0;i<Levels.Length;i++)if(l.Difficulty(i).Hit(g))SelectedDifficulty=(AiDifficulty)i;
        }
        return keys[13]||click&&l.Deploy.Hit(g)?Deploy():MapSelectAction.None;
    }

    private readonly MenuLabels routeLabels=new();
    private readonly MissionText nextBrief=new();
    private float labelScale;
    private int labelCursor;

    // Compile the first page of one mission at a time. Queue chapter starts first,
    // and keep just one outstanding worker. Neither selection nor map I/O is touched.
    private void PrepareRouteLabels(OpsCanvas g,DeploymentLayout layout)
    {
        if(!routeLabels.Finish())return;
        if(g.S!=labelScale){labelScale=g.S;labelCursor=0;}
        var groups=routes!.Groups;
        if(labelCursor>=visible.Count+groups.Count)return;
        int step=labelCursor++;
        int pos=step<groups.Count?groups[step].Start:step-groups.Count;
        if(pos==index || step>=groups.Count && groups[routes.GroupAt(pos)].Start==pos)return;
        int id=visible[pos];
        nextBrief.Show(source[id]);
        routeLabels.Begin(g,canvas=>
        {
            DrawCaption(canvas,layout.RouteCaption,id);
            DrawMissionTitle(canvas,layout,pos);
            DrawNarrative(canvas,layout,nextBrief);
        });
    }

    private void DrawCampaign(OpsCanvas g)
    {
        bool collecting=g.Labels!=null;
        float fade=collecting?1:Slide;
        var profile=ConsoleProfile.Active;
        var color=SelectedFaction==Faction.Allied?profile.AlliedArrow:profile.SovietArrow;
        orbit!.Draw(g,skyStart+clock,visible,index,codes,fade,hotMission,routes!.Groups,color);
        if(fade<=0&&!collecting)return;
        var l=new DeploymentLayout(g,true,fade);
        g=g with {Opacity=fade};
        if(!collecting && !leaving && fade>=1 && visible.Count>0)
            PrepareRouteLabels(g,l);
        DrawViewButtons(g,l);
        DrawRoutes(g,l);
        if(SelectedMap is {} map)DrawMission(g,l,map);
        else g.Text("没有可用的战役关卡",l.Brief.Mid,g.H*.5f-18,20,Mist,1,.5f);
    }

    private void DrawViewButtons(OpsCanvas g,DeploymentLayout l)
    {
        for(int i=0;i<3;i++)
        {
            var lens=l.Lens(i);
            float x=lens.Mid,y=lens.Y+20;
            var c=lens.Hit(g)?Accent:Pale;
            g.Box(lens.X,lens.Y,lens.W,lens.H,Steel,lens.Hit(g)?.92f:.52f);
            if(i==1)
            {
                g.Ring(x,y,7,7,c,1,30);
                g.Dot(x,y,1.6f,c);
                for(int s=-1;s<=1;s+=2){g.Line(x+s*6,y,x+s*11,y,c);g.Line(x,y+s*6,x,y+s*11,c);}
            }
            else
            {
                g.Line(x-8,y,x+8,y,c,1,1.6f);
                if(i==2)g.Line(x,y-8,x,y+8,c,1,1.6f);
            }
        }
        var back=l.Back;
        var ink=back.Hit(g)?Accent:Pale;
        float u=back.X+21,v=back.Y+20;
        g.Box(back.X,back.Y,back.W,back.H,Steel,back.Hit(g)?.8f:.32f);
        g.Line(u,v,u+19,v,ink,1,1.6f);g.Line(u,v,u+6,v-6,ink,1,1.6f);g.Line(u,v,u+6,v+6,ink,1,1.6f);
        g.Text("返回",u+32,back.Y+9,16,ink);
    }

    private static void Insignia(OpsCanvas g,float x,float y,float r,bool allied,Ink ink)
    {
        void Edge(float a,float b,float u,float v,float w=1.6f)=>g.Line(x+a*r,y+b*r,x+u*r,y+v*r,ink,.99f,w);
        if(allied)
        {
            for(int s=-1;s<=1;s+=2)
            {
                Edge(0,-.51f,s*.29f,.02f,2);Edge(s*.29f,.02f,0,.68f,2);
                for(int i=0;i<3;i++)
                {
                    float top=-.54f+i*.31f;
                    Edge(s*(.25f-i*.012f),top+.23f,s*(1.04f-.14f*i),top,2.2f);
                    Edge(s*(1.04f-.14f*i),top,s*(.86f-.14f*i),top+.19f,2.2f);
                }
            }
            Edge(0,-.1f,0,.28f,2);
        }
        else
        {
            float px=0,py=-1;
            for(int i=1;i<=10;i++)
            {
                float a=MathF.PI*i/5,sz=(i&1)==0?1:.46f;
                float u=sz*Sin(a),v=-sz*Cos(a);
                Edge(px,py,u,v,2.1f);
                if(i%2==0)Edge(u,v,0,0,1);
                px=u;py=v;
            }
            OrbitalArt.Sweep(g,x,y,1.08f*r,.46f,2.22f,ink,.77f,1.4f);
        }
    }

    private void DrawSides(OpsCanvas g,DeploymentLayout l)
    {
        for(int i=0;i<2;i++)
        {
            var b=l.Side(i);
            bool allied=i==0,active=allied==(SelectedFaction==Faction.Allied),hot=b.Hit(g);
            var c=allied?Ice:Red;
            var ink=active||hot?c:Mix(Mist,c,.34f);
            var label=allied?"盟军战役":"苏军战役";
            float x=b.X,y=b.Y;
            g.Box(x,y,b.W,b.H,Steel,.70f);
            if(active||hot)g.Box(x,y,b.W,b.H,c,active?.13f:.065f);
            g.Box(x,y,3,b.H,c,active?1:.2f);
            g.Line(x,y+b.H,x+b.W,y+b.H,c,active?.87f:.29f);
            if(active)g.Glow(x+44,y+38,49,c,.19f);
            Insignia(g,x+42,y+38,21,allied,ink);
            g.Text(label,x+79,y+10,21,active?Snow:ink);
            g.Text(allied?"ALLIED":"SOVIET",x+80,y+43,12,ink);
            for(int j=0;j<3;j++)g.Line(x+211+6*j,y+57,x+218+6*j,y+43,ink,active?.9f:.2f,1.7f);
        }
    }

    // Six vertices per station. Adjacent stations share a chevron profile
    // with a narrow gutter. The first and last faces finish flush at the rail.
    private readonly float[] stationXY=new float[12];
    private readonly uint[] stationTint=new uint[6];
    private static readonly int[] stationFaces=[5,0,1,5,1,2,5,2,3,5,3,4];
    private static readonly string[] stationNumbers=BuildNumbers();
    private static string[] BuildNumbers()
    {
        var labels=new string[99];
        for(int i=0;i<labels.Length;i++)labels[i]=(i+1).ToString("D2");
        return labels;
    }
    private void DrawStation(OpsCanvas g,OrbitalConsole.Cell cell,bool first,bool last,
        bool on,bool hot,bool active,int j)
    {
        float x=cell.X+(first?0:2),right=cell.X+cell.W-(last?0:2);
        float y=cell.Y,bottom=cell.Y+cell.H,mid=(y+bottom)*.5f;
        float tip=DeploymentLayout.CampaignLanes.Tip(cell);
        float start=first?x:x-tip*.5f,end=last?right:right-tip*.5f;
        float notch=first?x:x+tip*.5f,nose=last?right:right+tip*.5f;
        var accent=Accent;
        if(g.Labels==null)
        {
            void Vertex(int i,float u,float v,(byte R,byte G,byte B) c,float a)
            {
                stationXY[i*2]=u*g.S;stationXY[i*2+1]=v*g.S;
                stationTint[i]=(uint)(c.R|(c.G<<8)|(c.B<<16))|((uint)(255*g.Opacity*a)<<24);
            }
            var top=on?Mix(accent,Snow,.22f):hot?Mix(Steel,accent,.3f):active?Mix(Steel,accent,.068f):Steel;
            var bottomColor=on?accent:hot?Mix(Steel,accent,.14f):active?Steel:Mix(Steel,Night,.43f);
            var middle=Mix(top,bottomColor,.5f);
            float strength=on||hot?1:active?.95f:.82f;
            Vertex(0,start,y,top,strength);Vertex(1,end,y,top,strength);
            Vertex(2,nose,mid,middle,strength);Vertex(3,end,bottom,bottomColor,strength);
            Vertex(4,start,bottom,bottomColor,strength);Vertex(5,notch,mid,middle,strength);
            g.R.DrawColoredMesh(stationXY,stationTint,stationFaces,stationFaces.Length);
            if(!on)
            {
                var rim=hot||active?accent:Pale;
                g.Line(start,y,end,y,rim,hot?.98f:active?.32f:.16f);
                if(!last)
                {
                    g.Line(end,y,nose,mid,rim,hot?.95f:active?.55f:.25f,1.25f);
                    g.Line(nose,mid,end,bottom,rim,hot?.95f:active?.55f:.25f,1.25f);
                }
                if(hot)g.Line(start,bottom,end,bottom,accent,.95f,1.5f);
            }
            else
            {
                g.Line(start+2,y+1,end-3,y+1,Snow,.7f,1.5f);
                g.Line(start+2,bottom-1,end-3,bottom-1,accent,.98f,1.5f);
            }
        }
        float size=MathF.Min(17,MathF.Min(15+(cell.H-35)*.13f,cell.H*.58f));
        string text=j<stationNumbers.Length?stationNumbers[j]:(j+1).ToString("D2");
        g.Text(text,cell.Mid,mid-.68f*size,size,on?Night:hot?Snow:active?Pale:Mist,1,.5f);
    }

    private void DrawChapters(OpsCanvas g,DeploymentLayout l)
    {
        var groups=routes!.Groups;
        var lanes=l.Routes(groups);
        int current=ActiveGroup;
        for(int k=0;k<groups.Count;k++)
        {
            var group=groups[k];
            var b=lanes.Chapter(k);
            bool active=k==current;
            bool hover=b.Hit(g)||group.Contains(hotMission);
            var color=active||hover?Accent:Mist;
            float y=b.Y+b.H*.44f;
            if(b.Hit(g))g.Box(b.X,b.Y,b.W,b.H-3,Accent,.085f);
            g.Box(b.X,y-7,3,14,color,active?1:.6f);
            g.Text(group.Title,b.X+12,y-11.5f,17,active?Snow:color,max:b.W-75);
            float ruleX=b.X+(group.Kind==CampaignRoutes.Chapter.Training?94:113);
            g.Line(ruleX,y,b.X+b.W-20,y,color,active?.63f:.28f);
            for(int n=0;n<2;n++)
            {
                float q=b.X+b.W-14+n*7;
                g.Line(q,y+4,q+5,y-4,color,active?.93f:.54f,1.65f);
            }
            for(int j=0;j<group.Count;j++)
            {
                int pos=group.Start+j;
                DrawStation(g,lanes.Slot(k,j),DeploymentLayout.CampaignLanes.First(j),
                    DeploymentLayout.CampaignLanes.Last(j,group.Count),pos==index,pos==hotMission,active,j);
            }
        }
    }

    private void DrawRoutes(OpsCanvas g,DeploymentLayout l)
    {
        var left=l.Directory;
        g.Box(left.X-9,left.Y-9,left.W+18,left.H+18,Night,.72f);
        DrawSides(g,l);
        if(visible.Count==0)return;
        DrawChapters(g,l);
        int item=hotMission>=0?hotMission:index;
        int id=visible[item];
        for(int i=0;i<2;i++)
        {
            var b=l.Step(i==1);
            bool enabled=i==0?index>0:index+1<visible.Count;
            float x=b.Mid,y=b.Y+b.H*.5f,s=i==0?-1:1;
            if(b.Hit(g)&&enabled)g.Box(b.X,b.Y,b.W,b.H,Accent,.11f);
            for(int k=-1;k<=1;k+=2)g.Line(x+4*s,y,x-4*s,y+9*k,enabled?Accent:Mist,enabled?1:.28f,2);
        }
        DrawCaption(g,l.RouteCaption,id);
    }

    private void DrawCaption(OpsCanvas g,Cell caption,int id)
    {
        g.Text(titles[id],caption.Mid,caption.Y+5,17,caption.Hit(g)?Accent:Snow,1,.5f,caption.W-4);
        string location=source[id].Mission is {Location.Length:>0} mission?mission.Location:orbit!.Region(id);
        g.Text(location,caption.Mid,caption.Y+35,13,Mist,1,.5f,caption.W-4);
    }

    private void DrawMissionTitle(OpsCanvas g,DeploymentLayout l,int pos)
    {
        int id=visible[pos];
        float x=l.Right,y=l.TitleY,w=l.Inner;
        g.Text(source[id].Mission?.Group??routes!.Groups[routes.GroupAt(pos)].Title,x,y,14,Accent,max:w-96);
        g.Text(codes[id],x+w,y,14,Pale,1,1,93);
        g.Text(titles[id],x-1,y+23,30,Snow,max:w);
    }

    private void DrawMission(OpsCanvas g,DeploymentLayout l,MapEntry map)
    {
        var b=l.Brief;
        g.Box(b.X,b.Y,b.W,b.H,Night,.85f);
        g.Line(b.X,b.Y+1,b.X,b.Y+b.H-1,Accent,.36f);
        g.Box(b.X,l.TitleY+3,3,65,Accent,.96f);
        float x=l.Right,w=l.Inner;
        DrawMissionTitle(g,l,index);
        var photo=l.Preview;
        Preview(g,map,photo.X,photo.Y,photo.W,photo.H,false);
        float u=photo.X+photo.W-26,v=photo.Y+22;
        var ink=photo.Hit(g)||zoomTarget>0?Accent:Snow;
        g.Box(u-14,v-14,32,32,Night,.84f);
        g.Ring(u,v,8,8,ink,1,32);
        g.Line(u+5,v+5,u+12,v+12,ink,1,2);
        g.Line(u-4,v,u+4,v,ink,1,1.4f);
        if(zoomTarget==0)g.Line(u,v-4,u,v+4,ink,1,1.4f);

        if(photo.Hit(g))
        {
            float top=photo.Y+photo.H-31;
            g.Box(photo.X+5,top,103,26,Night,.87f);
            g.Text($"{map.Width} × {map.Height}",photo.X+56,top+3,14,Pale,1,.5f,96);
        }
        DrawNarrative(g,l,briefing);
        g.Text("难度",x,l.Difficulty(0).Y+9,16,Pale);
        for(int i=0;i<Levels.Length;i++)Button(g,l.Difficulty(i),Levels[i],(int)SelectedDifficulty==i,Accent,15);
        var launch=l.Deploy;
        g.Primary("NEX 战役试玩",x,launch.Y,w,Accent);
    }

    private void DrawNarrative(OpsCanvas g,DeploymentLayout l,MissionText briefing)
    {
        var area=l.Narrative;
        Button(g,l.Tab(0),"简报",!briefing.Objectives,Accent,15);
        if(briefing.HasObjectives)Button(g,l.Tab(1),"目标",briefing.Objectives,Accent,15);
        if(briefing.Pages>1)
        {
            var prev=l.TextPage(false);
            var next=l.TextPage(true);
            g.Text($"{briefing.Page+1} / {briefing.Pages}",(prev.Mid+next.Mid)*.5f,area.Y+6,14,Pale,1,.5f);
            for(int s=-1;s<=1;s+=2)
            {
                var b=s<0?prev:next;
                bool enabled=s<0?briefing.Page>0:briefing.Page+1<briefing.Pages;
                if(enabled&&b.Hit(g))g.Box(b.X,b.Y,b.W,b.H,Accent,.13f);
                for(int k=-1;k<=1;k+=2)
                    g.Line(b.Mid+3*s,b.Y+16,b.Mid-3*s,b.Y+16+k*6,enabled?Accent:Mist,enabled?1:.3f,1.7f);
            }
        }
        for(int i=0;i<MissionText.Lines;i++)
            g.Text(briefing.Line(i),area.X,area.Y+44+i*24,16,Pale,max:area.W);
    }
}
#endif

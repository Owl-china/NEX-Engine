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

    private MainMenuScene? parent;
    private bool leaving;
    private float panels=1,skyStart,mapZoom,zoomTarget;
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
    private float Slide=>Smooth(panels);
    private int ActiveGroup=>routes!.GroupAt(index);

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
        if(departure>=0)return AdvanceFlight(g,input,dt,motion);
        TickPanel(g,l,dt,motion);
        if(mapZoom>0||zoomTarget>0)
        {
            InspectChart(g,l,input);
            return MapSelectAction.None;
        }
        if(keys[Key.Escape]||click&&l.Back.Hit(g))
        {
            if(keys[Key.Escape]&&pinned!=null){pinned=null;return MapSelectAction.None;}
            if(keys[Key.Escape]&&orbit!.Shrink())return MapSelectAction.None;
            if(motion&&parent!=null){leaving=true;return MapSelectAction.None;}
            CloseArchive();return MapSelectAction.Back;
        }
        bool card=orbit!.OverCard(g);
        orbit.Update(g,input,dt,motion,card);
        if(card&&orbit.HandleGallery(g,input,click))return MapSelectAction.None;
        if(SelectedMap!=null&&HandleFieldPanel(g,l,input))return MapSelectAction.None;
        UpdateDeck(g,l,input,dt);
        if(keys[9])SelectedDifficulty=(AiDifficulty)(((int)SelectedDifficulty+1)%Levels.Length);
        if(click)
        {
            for(int i=0;i<3;i++)if(l.Lens(i).Hit(g))
            {
                if(i==1)orbit.CenterOn(visible.Count==0?-1:visible[index]);
                else orbit.Zoom(i-1);
            }
            for(int i=0;i<Levels.Length;i++)if(l.Difficulty(i).Hit(g))SelectedDifficulty=(AiDifficulty)i;
        }
        if(SelectedMap==null||!(keys[13]||click&&l.Deploy.Hit(g)))return MapSelectAction.None;
        if(!motion||config.ReadyTime+config.FlyTime<=0)return Deploy();
        departure=0;
        orbit.Focus(visible[index]);
        return MapSelectAction.None;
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
            canvas.Text(titles[id],0,0,16,Snow);
            DrawMissionTitle(canvas,layout,pos);
            DrawNarrative(canvas,layout,nextBrief);
        });
    }

    private void DrawCampaign(OpsCanvas g)
    {
        bool collecting=g.Labels!=null;
        if(!collecting)CampaignPictures.UploadReady();
        float fade=collecting?1:Slide*(1-Smooth(Flight*2.2f));
        var profile=ConsoleProfile.Active;
        var color=SelectedFaction==Faction.Allied?profile.AlliedArrow:profile.SovietArrow;
        orbit!.Draw(g,skyStart+clock,visible,index,titles,fade,hotMission,routes!.Groups,color,Flight);
        if(!collecting&&Flight>0)DrawApproach(g);
        if(fade<=0&&!collecting)return;
        var l=new DeploymentLayout(g,true,fade);
        g=g with {Opacity=fade};
        if(!collecting && !leaving && fade>=1 && visible.Count>0)
            PrepareRouteLabels(g,l);
        DrawViewButtons(g,l);
        DrawDeck(g,l);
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

}
#endif

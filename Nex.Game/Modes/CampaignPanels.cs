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
    private static readonly string[] Styles=["航线","矩阵","极简"];
    private readonly CampaignRoutes? routes;
    private readonly int[] remembered=new int[2];
    private MainMenuScene? parent;
    private PanelStyle style=(PanelStyle)ConsoleProfile.Active.InitialStyle;
    private bool leaving;
    private string? clientStatus;
    private float statusTime;
    private float panels=1,skyStart,mapZoom,zoomTarget,lookX=.5f,lookY=.5f,styleAge=1;
    private int hotMission=-1;
    internal PanelStyle Style=>style;
    internal int RouteSize=>visible.Count;
    internal OrbitPose? Camera=>orbit?.Pose(skyStart+clock);
    internal void AttachMenu(MainMenuScene? menu)
    {
        parent=menu;
        if(menu!=null)style=menu.Style;
    }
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
    private float PanelAlpha=>Slide*(.56f+.44f*Smooth(styleAge));
    private int ActiveGroup=>routes!.GroupAt(index);
    private bool GroupVisible(int group)=>style==PanelStyle.Route||group==ActiveGroup;
    private int HitMission(OpsCanvas g,DeploymentLayout l)
    {
        var groups=routes!.Groups;
        for(int gi=0;gi<groups.Count;gi++)
        {
            if(!GroupVisible(gi))continue;
            var group=groups[gi];
            for(int i=0;i<group.Count;i++)
                if(l.Slot(gi,i,group.Count).Hit(g))return group.Start+i;
        }
        return -1;
    }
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
        if(clientStatus!=null && (statusTime-=dt)<=0)clientStatus=null;
        bool motion=CommandSettings.Motion;
        var config=ConsoleProfile.Active;
        panels=motion?Math.Clamp(panels+(leaving?-1:1)*dt/(config.Transfer*.37f),0,1):leaving?0:1;
        styleAge=motion?Min(1,styleAge+dt/config.Hover):1;
        if(leaving)
        {
            if(panels>0)return MapSelectAction.None;
            parent?.FlyHome(orbit!.Pose(skyStart+clock));
            CloseArchive();
            return MapSelectAction.Back;
        }
        var l=new DeploymentLayout(g,true,style,Slide);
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
        hotMission=HitMission(g,l);
        if(click)
        {
            for(int i=0;i<Styles.Length;i++)
            {
                if(l.StyleButton(i).Hit(g))
                {
                    if((int)style!=i)
                    {
                        style=(PanelStyle)i;styleAge=motion?0:1;hotMission=-1;
                        if(parent!=null)parent.Style=style;
                    }
                    return MapSelectAction.None;
                }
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
                if(l.Chapter(i,chapters.Count).Hit(g))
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
        if(click && l.Client.Hit(g) && SelectedMap is {} selected)
        {
            clientStatus=Catalog?.CampaignLibrary?.StartInstalledClient(CampaignRoutes.Expansion(selected))??"未配置本机游戏目录";
            statusTime=6;
            return MapSelectAction.None;
        }
        if(archive!=null && SelectedMap?.Mission is {} mission && (keys['B']||click&&l.Archive.Hit(g)))
        {
            archive.Open(mission);
            return MapSelectAction.None;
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
        orbit!.Draw(g,skyStart+clock,visible,index,codes,fade,hotMission);
        if(fade<=0&&!collecting)return;
        var l=new DeploymentLayout(g,true,style,fade);
        g=g with {Opacity=fade};
        if(!collecting && !leaving && fade>=1 && styleAge>=1 && visible.Count>0)
            PrepareRouteLabels(g,l);
        DrawViewButtons(g,l);
        g=g with {Opacity=collecting?1:PanelAlpha};
        DrawRoutes(g,l);
        if(SelectedMap is {} map)DrawMission(g,l,map);
        else g.Text("没有可用的战役关卡",l.Brief.Mid,g.H*.5f-18,20,Mist,1,.5f);
    }

    private void DrawViewButtons(OpsCanvas g,DeploymentLayout l)
    {
        for(int i=0;i<Styles.Length;i++)
        {
            var b=l.StyleButton(i);
            bool active=(int)style==i,hot=b.Hit(g);
            var c=active?Accent:hot?Snow:Mist;
            g.Box(b.X,b.Y,b.W,b.H,active?Accent:Steel,active?.14f:hot?.75f:.38f);
            if(active)g.Line(b.X+3,b.Y+b.H,b.X+b.W-3,b.Y+b.H,c,.98f,2);
            float x=b.X+17,y=b.Y+13;
            if(i==0)
            {
                g.Line(x,y+13,x+8,y+4,c);g.Line(x+8,y+4,x+16,y+9,c);
                g.Dot(x,y+13,2,c);g.Dot(x+8,y+4,2,c);g.Dot(x+16,y+9,2,c);
            }
            else if(i==1)for(int j=0;j<4;j++)g.Box(x+9*(j%2),y+j/2*9,6,6,c);
            else {g.Line(x,y+4,x+17,y+4,c,1,2);g.Line(x,y+12,x+11,y+12,c,1,2);}
            g.Text(Styles[i],b.X+47,b.Y+9,15,c);
            var lens=l.Lens(i);x=lens.Mid;y=lens.Y+20;
            c=lens.Hit(g)?Accent:Pale;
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
            if(style==PanelStyle.Grid)
            {
                g.Box(x,y,b.W,b.H,c,active?.143f:hot?.094f:.033f);
                g.Corners(x,y,b.W,b.H,ink,12,active?1:.42f);
                g.Ring(b.Mid,y+55,38,38,ink,.42f,66);
                Scale(g,b.Mid,y+55,37,36,ink,.60f,clock*.07f);
                if(active)g.Glow(b.Mid,y+55,53,c,.25f);
                Insignia(g,b.Mid,y+55,24,allied,ink);
                g.Text(label,b.Mid,y+105,18,active?Snow:ink,1,.5f);
            }
            else if(style==PanelStyle.Route)
            {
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
            else
            {
                if(active)g.Line(x+2,y+5,x+2,y+b.H-5,c,1,3);
                Insignia(g,x+40,y+37,22,allied,ink);
                g.Text(label,x+79+(hot?3:0),y+17,active?26:23,active?Snow:ink);
                g.Line(x+79,y+59,x+(active?231:156),y+59,ink,active?.94f:.46f);
            }
        }
    }

    private void DrawRoutes(OpsCanvas g,DeploymentLayout l)
    {
        var left=l.Directory;
        if(style!=PanelStyle.Minimal)g.Box(left.X-9,left.Y-9,left.W+18,left.H+18,Night,.72f);
        DrawSides(g,l);
        if(visible.Count==0)return;
        var groups=routes!.Groups;
        int activeGroup=ActiveGroup;
        for(int k=0;k<groups.Count;k++)
        {
            var group=groups[k];
            var b=l.Chapter(k,groups.Count);
            bool active=k==activeGroup;
            var color=active||b.Hit(g)?Accent:Mist;
            if(style==PanelStyle.Route)
            {
                g.Text(group.Title,b.X,b.Y,16,color);
                g.Line(b.X+106,b.Y+12,b.X+b.W-7,b.Y+12,color,.38f);
                g.Dot(b.X+b.W-6,b.Y+12,2.2f,color);
            }
            else
            {
                string tab=group.Kind switch{CampaignRoutes.Chapter.Base=>"原版",CampaignRoutes.Chapter.Expansion=>"资料片",
                    CampaignRoutes.Chapter.Training=>"训练",_=>"其他"};
                Button(g,b,tab,active,Accent,15);
            }
            if(!GroupVisible(k))continue;
            for(int j=0;j<group.Count;j++)
            {
                int n=group.Start+j;
                bool on=n==index,hot=n==hotMission;
                var cell=l.Slot(k,j,group.Count);
                float x=cell.Mid,y=cell.Y+cell.H*.5f;
                var ink=on?Accent:hot?Snow:Mist;
                if(style==PanelStyle.Route)
                {
                    if(j>0)
                    {
                        var last=l.Slot(k,j-1,group.Count);
                        g.Line(last.Mid,last.Y+last.H*.5f,x,y,color,.54f);
                    }
                    g.Dot(x,y,16,Steel);
                    if(on||hot)g.Glow(x,y,22,ink,.28f);
                    g.Ring(x,y,on||hot?17:15,on||hot?17:15,ink,on||hot?1:.54f,32,false);
                    if(on)g.Dot(x,y,14,Accent,.94f);
                    g.Text($"{j+1:D2}",x,y-9,13,on?Night:hot?Snow:Pale,1,.5f);
                }
                else if(style==PanelStyle.Grid)
                {
                    g.Box(cell.X,cell.Y,cell.W,cell.H,on?Accent:Steel,on?.93f:hot?.98f:.52f);
                    if(!on)g.Corners(cell.X,cell.Y,cell.W,cell.H,ink,6,hot?.92f:.30f);
                    g.Text($"{j+1:D2}",x,y-16,20,on?Night:hot?Snow:Pale,1,.5f);
                    g.Line(x-6,y+16,x+6,y+16,on?Night:ink,.72f,1.5f);
                }
                else
                {
                    float height=on?23:hot?17:9;
                    g.Box(cell.X+2,y-height*.5f,Math.Max(2,cell.W-4),height,ink,on?1:.57f);
                }
            }
        }
        int item=hotMission>=0?hotMission:index;
        int id=visible[item];
        var groupInfo=groups[routes.GroupAt(item)];
        if(style==PanelStyle.Minimal)
        {
            float x=left.Mid,y=left.Y+379;
            g.Ring(x,y,82,82,Accent,.27f,100);
            Scale(g,x,y,80,60,Accent,.62f);
            Sweep(g,x,y,83,-PI*.5f,Tau*(item-groupInfo.Start+1)/groupInfo.Count,Accent,.96f,2.3f);
            g.Text($"{item-groupInfo.Start+1:D2}",x,y-50,55,Snow,1,.5f);
            g.Text(groupInfo.Title,x,y+27,14,Accent,1,.5f);
        }
        if(style==PanelStyle.Grid)
        {
            g.Line(left.X,left.Y+512,left.X+left.W,left.Y+512,Mist,.35f);
            g.Text(groupInfo.Title,left.X+3,left.Y+525,16,Accent);
            g.Text(codes[id],left.X+left.W-3,left.Y+526,14,Pale,1,1);
        }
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
        g.Text(titles[id],x-1,y+23,l.Style==PanelStyle.Minimal?34:30,Snow,max:w);
    }

    private void DrawMission(OpsCanvas g,DeploymentLayout l,MapEntry map)
    {
        var b=l.Brief;
        if(style!=PanelStyle.Minimal)
        {
            g.Box(b.X,b.Y,b.W,b.H,Night,.85f);
            if(style==PanelStyle.Grid)
            {
                g.Corners(b.X,b.Y,b.W,b.H,Accent,18,.85f);
                g.Box(b.X,b.Y+18,3,63,Accent,.94f);
                g.Line(l.Right,b.Y+87,l.Right+l.Inner,b.Y+87,Accent,.35f);
            }
            else
            {
                g.Line(b.X,b.Y+1,b.X,b.Y+b.H-1,Accent,.36f);
                g.Box(b.X,l.TitleY+3,3,65,Accent,.96f);
            }
        }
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

        if(clientStatus!=null)
        {
            float top=photo.Y+photo.H-32;
            g.Box(photo.X,top,photo.W,32,Night,.94f);
            g.Text(clientStatus,photo.Mid,top+6,14,Snow,1,.5f,photo.W-12);
        }
        else if(photo.Hit(g))
        {
            float top=photo.Y+photo.H-31;
            g.Box(photo.X+5,top,103,26,Night,.87f);
            g.Text($"{map.Width} × {map.Height}",photo.X+56,top+3,14,Pale,1,.5f,96);
        }
        DrawNarrative(g,l,briefing);
        if(archive!=null && map.Mission!=null)Button(g,l.Archive,"完整简报",false,Accent,15);
        var external=l.Client;
        bool expansion=CampaignRoutes.Expansion(map);
        Button(g,external,expansion?"启动《尤里的复仇》客户端":"启动《红警 2》客户端",false,Accent,14);
        g.Text("难度",x,l.Difficulty(0).Y+9,16,Pale);
        for(int i=0;i<Levels.Length;i++)Button(g,l.Difficulty(i),Levels[i],(int)SelectedDifficulty==i,Accent,15);
        var launch=l.Deploy;
        if(style==PanelStyle.Route)g.Primary("NEX 战役试玩",x,launch.Y,w,Accent);
        else
        {
            bool solid=style==PanelStyle.Grid||launch.Hit(g);
            g.Box(x,launch.Y,w,launch.H,launch.Hit(g)?Snow:Accent,solid?1:.13f);
            g.Line(x,launch.Y+launch.H,x+w,launch.Y+launch.H,Accent,1,2);
            g.Text("NEX 战役试玩",launch.Mid,launch.Y+13,19,solid?Night:Accent,1,.5f);
            for(int i=-1;i<=1;i+=2)
                g.Line(x+w-24,launch.Y+27,x+w-32,launch.Y+27+i*8,solid?Night:Accent,1,2);
        }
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

#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using static Nex.App.OrbitalArt;
using static Nex.App.OpsCanvas;
using static System.MathF;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

internal sealed class OrbitalConsole
{
    private static readonly string[] Tools=["游戏设置","快捷键","关于项目"];
    private static readonly string[] Codes=["SETTINGS","KEY BINDINGS","ABOUT NEX"];
    private static readonly string[] Description=["选择地图，部署作战部队","","进入试验场，检验作战系统"];
    private readonly float[] weights=[1,0,0];
    private readonly ConsoleProfile config;
    private const int Campaign=1;
    internal CommandGlobe.SurfacePick? CampaignPoint {get;private set;}
    private readonly CommandGlobe globe=CommandGlobe.Shared;
    private bool landed;
    private float returning,arrivalZoom=1,orbitTime;
    private float OutTime=>config.Transfer*(focus==Campaign?1:.48f);
    internal bool InFlight=>focus==Campaign&&(travel>0 || landed || returning>0);
    internal OrbitPose CurrentPose(float time)=>new(earth.Longitude,earth.Latitude,time);
    internal void FlyHome(OrbitPose from)
    {
        Select(Campaign);
        Reset();
        earth.Orient(from.Lon,from.Lat);
        arrivalZoom=from.Zoom;orbitTime=from.Time;
        returning=CommandSettings.Motion?1:0;
    }
    internal void CancelFlight()
    {
        if(InFlight)
        {
            returning=landed?1:Sat(travel/OutTime);
            landed=false;travel=0;CampaignPoint=null;
        }
        else Reset();
    }
    private const int Strips=16;
    private readonly float[] washVertices=new float[(Strips+1)*4];
    private readonly uint[] washColors=new uint[(Strips+1)*2];
    private readonly int[] washFaces=new int[Strips*6];
    private readonly OrbitCamera earth,moon;
    internal bool Lunar {get;private set;}
    private OrbitCamera view=>Lunar?moon:earth;
    private float lon=>view.Longitude;
    private float lat=>view.Latitude;
    private float lastX=-1,lastY=-1,engage,travel,focusTime;
    private int focus;
    private int shownSecond=-1;
    private string clockText="",geoText="";
    private (int Longitude,int Latitude,bool West,bool South)? shownPosition;
    private string Coordinates()
    {
        var key=(Longitude:(int)Round(Abs(lon)),Latitude:(int)Round(Abs(lat)),West:lon<0,South:lat<0);
        if(shownPosition!=key)
        {
            shownPosition=key;
            geoText=$"{key.Longitude:000}° {(key.West?"W":"E")}    {key.Latitude:00}° {(key.South?"S":"N")}";
        }
        return geoText;
    }
    internal const int Settings=3,Keyboard=4,About=5,Exit=6,Back=7,Planet=8,Moon=9;
    internal bool Expanded {get;private set;}
    internal int Selected {get;private set;}
    internal bool Transferring=>travel>0;
    internal OrbitalConsole(ConsoleProfile config)
    {
        this.config=config;
        earth=new(config);
        moon=new(config,0,2);
        for(int i=0;i<Strips;i++)
        {
            int p=i*2,j=i*6;
            washFaces[j]=p;washFaces[j+1]=p+1;washFaces[j+2]=p+2;
            washFaces[j+3]=p+1;washFaces[j+4]=p+3;washFaces[j+5]=p+2;
        }
    }
    private static float Split(OpsCanvas g)=>Math.Max(g.W*.535f,g.W-886);
    private static float Top(OpsCanvas g)=>g.H*.5f-Math.Min(311,g.H*.356f);
    private static float Height(OpsCanvas g)=>(g.H*.5f-Top(g))*2-12;
    private static float Foot(OpsCanvas g)=>Top(g)+Height(g)+20;
    private static float CoreY(OpsCanvas g)=>g.H*.5f+44;
    private static float CoreX(OpsCanvas g)=>Split(g)*.5f;
    internal readonly record struct Cell(float X,float Y,float W,float H)
    {
        internal bool Hit(OpsCanvas g)=>g.Hit(X,Y,W,H);
        internal float Mid=>X+W*.5f;
    }
    internal Cell Card(OpsCanvas g,int i)
    {
        if(i==Campaign)return default;
        float left=Split(g),height=Height(g)-12;
        float first=height*(.5f+.066f*(weights[0]-weights[2]));
        float inset=18*(1-weights[i]);
        return new(left+inset,Top(g)+(i==0?0:first+12),g.W-left-55-inset,i==0?first:height-first);
    }
    private static Cell Tool(OpsCanvas g,int i)
    {
        float width=(g.W-Split(g)-55-20)/3;
        return new(Split(g)+i*(width+10),Foot(g),width,62);
    }
    internal static float SphereSize(OpsCanvas g)=>Min(Split(g)*.374f,(g.H-94)*.389f);
    private static Cell ReturnButton(OpsCanvas g)=>new(49,Foot(g)+8,58,48);
    private static Cell Close(OpsCanvas g)=>new(g.W-159,27,108,51);
    internal static float MoonSize(OpsCanvas g)=>Min(84,SphereSize(g)*.282f);
    internal static OrbitFrame HomeFrame(OpsCanvas g,float seconds=0,ConsoleProfile? settings=null)=>
        OrbitMotion.Satellite(new(CoreX(g),CoreY(g)),SphereSize(g),MoonSize(g),Split(g),g.H,
            seconds,settings??ConsoleProfile.Active);
    internal int Hit(OpsCanvas g)
    {
        if(Close(g).Hit(g))return Exit;
        if(Expanded&&ReturnButton(g).Hit(g))return Back;
        if(Expanded||engage>.1f)return -1;
        for(int i=0;i<3;i++)
        {
            if(i!=Campaign&&Card(g,i).Hit(g))return i;
            if(Tool(g,i).Hit(g))return Settings+i;
        }
        return BodyAt(g,new(g.X,g.Y));
    }
    private int BodyAt(OpsCanvas g,Vector2 pointer)
    {
        var frame=HomeFrame(g,orbitTime,config);
        bool onMoon=Vector2.DistanceSquared(pointer,frame.Moon)<=frame.LunarRadius*frame.LunarRadius;
        float r=frame.Radius*earth.Zoom;
        bool onEarth=Vector2.DistanceSquared(pointer,frame.Earth)<=r*r;
        // A far-side moon cannot steal a campaign click through the Earth.
        if(onMoon&&(frame.Depth>=0||!onEarth))return Moon;
        return onEarth?Planet:-1;
    }

    internal void Reset()
    {
        landed=false;returning=0;arrivalZoom=1;
        Expanded=false;travel=0;CampaignPoint=null;
        earth.Reframe(true);moon.Reframe(true);Lunar=false;engage=0;
        lastX=lastY=-1;
    }
    private void Select(int index)
    {
        Selected=index;
        if(index>=0 && index<3 && index!=focus){focus=index;focusTime=0;}
    }
    internal int Update(OpsCanvas g,InputState input,OpsKeys keys,float dt,bool motion,float time=0)
    {
        orbitTime=motion?time:0;
        if(returning>0)
        {
            returning=motion?Max(0,returning-dt/config.Transfer):0;
            if(returning==0)arrivalZoom=1;
            return -1;
        }
        if(Transferring)
        {
            if(keys[Key.Escape]){CancelFlight();return -1;}
            travel+=dt;
            if(travel<OutTime)return -1;
            travel=0;landed=true;return focus;
        }
        landed=false;
        CampaignPoint=null;
        int hit=Hit(g);
        bool moved=lastX>=0 && (g.X!=lastX||g.Y!=lastY);
        if(!Expanded&&engage<.01f)Lunar=false;
        bool enter=input.LeftPressed&&(hit==Moon||hit==Planet&&input.IsKeyDown(config.InspectModifier));
        if(input.LeftPressed&&hit==Planet&&!enter)
            CampaignPoint=CommandGlobe.Unproject(g.X-CoreX(g),g.Y-CoreY(g),SphereSize(g)*earth.Zoom,
                earth.Longitude,earth.Latitude);
        if(enter)Lunar=hit==Moon;
        Vector2? grab=null;
        if(!Lunar&&input.RightPressed&&input.PointerEdge(BattleButton.RightDown) is {} down)
        {
            var start=new Vector2(down.X/g.S,down.Y/g.S);
            if(Expanded||BodyAt(g,start)==Planet)grab=start;
        }
        earth.Update(g,input,dt,motion,!Lunar&&(Expanded||hit==Planet),Expanded?config.InspectZoom:1.12f,!Lunar,grab:grab);
        if(Lunar)moon.Update(g,input,dt,motion,Expanded,config.InspectZoom,false);
        if(hit==Planet&&!enter)hit=Campaign;
        if(!Expanded && !input.RightDown && !input.RightReleased && (moved||input.LeftPressed) && hit is >=0 and <=Exit)Select(hit);
        lastX=g.X;lastY=g.Y;
        bool toggle=keys[Key.Escape]&&Expanded || enter ||
            Expanded && input.LeftPressed&&hit==Back;
        if(toggle){Expanded=!Expanded;view.Reframe(false);}
        engage=motion?Approach(engage,Expanded?1:0,dt,.62f):Expanded?1:0;
        if(Expanded || toggle)
        {
            if(input.LeftPressed && hit==Exit)return Exit;
            return -1;
        }
        if(keys[Key.Escape])return Exit;
        if(keys[Key.Left]||keys[Key.Up])Select((Selected+Exit)%(Exit+1));
        if(keys[Key.Right]||keys[Key.Down])Select((Selected+1)%(Exit+1));
        int trigger=keys[13]?Selected:input.LeftPressed && hit>=0?hit:-1;
        if(keys['1'])trigger=0;
        if(keys['2'])trigger=Campaign;
        if(keys['3'])trigger=2;
        if(trigger is >=0 and <3)Select(trigger);
        focusTime+=dt;
        for(int i=0;i<3;i++)weights[i]=motion?Approach(weights[i],focus==i?1:0,dt,config.Hover):focus==i?1:0;
        if(trigger>=0)CommandSettings.Signal();
        if(trigger is >=0 and <3 && motion)
        {
            travel=.0001f;
            return -1;
        }
        return trigger;
    }
    internal void Draw(OpsCanvas g,float time,ReadOnlySpan<string> titles,ReadOnlySpan<string> subs)
    {
        g=g with { FineText=true };
        float phase=CommandSettings.Motion?time:0;
        var home=HomeFrame(g,phase,config);
        float cx=home.Earth.X,cy=home.Earth.Y,step=Smooth(engage);
        float mx=home.Moon.X,my=home.Moon.Y,mr=home.LunarRadius;
        if(Lunar)
        {
            cx-=Split(g)*step;
            mx+=(g.W*.5f-mx)*step;my+=(g.H*.5f-my)*step;
            mr+=(SphereSize(g)*1.55f*moon.Zoom-mr)*step;
        }
        else
        {
            cx+=(g.W*.5f-cx)*step;cy+=(g.H*.5f-cy)*step;
            mx+=(g.W-mx+mr+8)*step;
        }
        float progress=returning>0?returning:landed?1:Sat(travel/OutTime);
        float fly=InFlight?progress:0;
        float radius=home.Radius*earth.Zoom*(1+(Lunar?0:step*.55f));
        var attitude=home.Attitude;
        if(Lunar&&step>0)
        {
            var inspection=Quaternion.CreateFromRotationMatrix(CommandGlobe.Basis(moon.Longitude,moon.Latitude));
            attitude=Quaternion.Slerp(attitude,inspection,step);
        }
        if(fly>0)
        {
            var start=home with {Earth=new(cx,cy),Radius=radius,Moon=new(mx,my),LunarRadius=mr};
            var frame=start.Travel(new DeploymentLayout(g),fly,arrivalZoom);
            cx=frame.Earth.X;cy=frame.Earth.Y;radius=frame.Radius;
            mx=frame.Moon.X;my=frame.Moon.Y;mr=frame.LunarRadius;attitude=frame.Attitude;
        }
        OrbitSky.Draw(g,new(cx,cy),phase);
        var star=OrbitMotion.Sun(g.W,g.H,home.Earth,phase,config);
        float retreat=Smooth(fly*1.58f);
        float sunFade=(1-retreat)*(1-step);
        OrbitMotion.DrawSun(g,star,sunFade,phase);
        var shadow=OrbitMotion.Eclipse(home,star,g.W,(1-Smooth(fly))*(1-step),config.EclipseDistance);
        var light=Vector3.Normalize(Vector3.Lerp(star.Light,OrbitMotion.MapLight,Smooth(fly)));
        var window=fly>0?new GlobeWindow(new DeploymentLayout(g).View):default;
        if(fly>0)
        {
            float k=Smooth(fly);
            window=new(window.Left*k,window.Top*k,g.W-(g.W-window.Right)*k,g.H-(g.H-window.Bottom)*k);
        }
        if(fly>0 && retreat<1)Header(g with {Opacity=1-retreat,Passive=true},time);
        float detail=Smooth((earth.Zoom-1)/(Max(1.01f,config.InspectZoom)-1));
        detail+=(OrbitCamera.Detail(arrivalZoom,config.MaxZoom)-detail)*Smooth(fly);
        bool rear=home.Depth<0 && !Lunar;
        if(rear&&mx-mr<g.W)globe.Draw(g,mx,my,mr,0,0,phase,true,light,attitude:attitude,shadow:shadow);
        if(cx+radius>0)globe.Draw(g,cx,cy,radius,earth.Longitude,earth.Latitude,phase,false,light,
            window,detail);
        if(!rear&&mx-mr<g.W)globe.Draw(g,mx,my,mr,0,0,phase,true,light,attitude:attitude,shadow:shadow);
        CelestialTextures.DrawScatter(g,star,sunFade,new(cx,cy),radius,new(mx,my),mr);
        if(retreat>=1)return;
        if(retreat>0)g=g with {Opacity=1-retreat,Passive=true};
        if(engage<.998f)
        {
            float shift=(g.W-Split(g)+60)*step+265*retreat;
            for(int i=0;i<3;i++)
            {
                if(i!=Campaign)
                {
                    var region=Card(g,i);
                    var bounds=region with {X=region.X+shift};
                    if(bounds.X<g.W)DrawCard(g,bounds,i,phase,titles[i],subs[i],star);
                }
                var button=Tool(g,i);
                DrawTool(g,button with {X=button.X+shift},i,Selected==Settings+i);
            }
        }
        if(fly<=0)Header(g,time);
        float fy=Foot(g);
        if(!Expanded && engage<.08f)
        {
            g.Text("02    /    CAMPAIGN",51,Top(g)+2,12,Amber);
            g.Text(titles[Campaign],50,Top(g)+24,26,Snow);
        }
        if(Expanded && step>.89f)
        {
            var back=ReturnButton(g);
            var ink=back.Hit(g)?Cyan:Pale;
            g.Box(back.X,back.Y,back.W,back.H,Slate,.84f);
            g.Corners(back.X,back.Y,back.W,back.H,ink,6);
            g.Line(back.Mid-12,back.Y+24,back.Mid+12,back.Y+24,ink,1,2);
            g.Line(back.Mid-12,back.Y+24,back.Mid-3,back.Y+15,ink,1,2);
            g.Line(back.Mid-12,back.Y+24,back.Mid-3,back.Y+33,ink,1,2);
            g.Text(Lunar?"月球轨道":"地球轨道",57,Top(g),26,Snow);
            g.Text(Lunar?"LUNAR   VIEW":"ORBITAL   VIEW",58,Top(g)+40,13,Cyan);
            g.Text(Coordinates(),g.W-57,fy+19,16,Cyan,1,1);
        }
        if(!InFlight&&progress>0)FadePage(g,progress,false);
    }

    private void Header(OpsCanvas g,float time)
    {
        var accent=CommandSettings.Accent;
        g.Box(0,0,g.W,93,Black,.89f);
        g.Line(51,93,g.W-52,93,Axis,.47f);
        g.Line(51,93,207,93,accent,.97f,2);
        for(int i=0;i<3;i++)g.Line(221+i*7,89,217+i*7,97,Axis,.8f,2);
        // NEX's forward-leaning N, with the same 3:1 slant carried through E and X.
        void Stroke(float x,float y,float u,float v,Ink c)=>g.Line(58+x+(31-y)*.27f,35+y,58+u+(31-v)*.27f,35+v,c,1,6.4f);
        Stroke(0,32,0,0,Cyan);Stroke(0,1,28,31,Cyan);Stroke(28,32,28,0,Cyan);
        Stroke(41,0,69,0,Snow);Stroke(41,16,64,16,Snow);Stroke(41,31,69,31,Snow);
        Stroke(78,0,110,31,Snow);Stroke(78,31,110,0,Snow);
        g.Line(202,31,202,71,Axis,.64f);
        g.Text("作战指挥部",224,25,22,Snow);
        g.Text("COMMAND   CENTER",225,55,11,Axis);
        for(int i=-15;i<=15;i++)
        {
            float x=g.W*.5f+8*i;
            g.Line(x,92,x,92-(i%5==0?9:4),i==0?accent:Axis,i%5==0?.85f:.4f);
        }
        float u=g.W-202;
        g.Text($"BETA    /    {BuildChannel.Version}",u-216,41,14,Mist,1,1);
        g.Line(u-187,39,u-187,62,Axis,.52f);
        var now=DateTime.Now;
        int second=(now.Hour*60+now.Minute)*60+now.Second;
        if(second!=shownSecond){shownSecond=second;clockText=now.ToString("HH:mm:ss");}
        g.Text(clockText,u-27,36,20,Pale,1,1);
        for(int i=0;i<4;i++)g.Box(u-156+i*5,59-i*4,3,4+i*4,Aqua,.7f+.25f*Sin(time*2+i));
        var exit=Close(g);
        bool on=exit.Hit(g)||Selected==Exit;
        g.Line(exit.X,38,exit.X,64,Axis,.52f);
        Sweep(g,exit.X+32,51,9,-1.03f,5.2f,on?Red:Snow,.98f,1.65f);
        g.Line(exit.X+32,38,exit.X+32,51,on?Red:Snow,1,1.8f);
        g.Text("退出",exit.X+55,38,17,on?Red:Snow);
    }
    private void DrawCard(OpsCanvas g,Cell b,int id,float t,string title,string code,OrbitMotion.Solar star)
    {
        float w=weights[id],x=b.X,y=b.Y,h=b.H,r=b.W,right=x+r,bottom=y+h;
        var color=id==2?Aqua:Cyan;
        float receive=CommandSettings.Motion?Smooth(focusTime/config.Hover):1;
        float mid=x+Math.Min(134,r*.207f)+6*w,cy=y+h*.5f;
        float dial=Math.Min(h*.372f,r*.152f);
        float label=x-18*(1-w)+Math.Min(266,(g.W-Split(g))*.393f);
        float transit=star.Visible&&id==0?Smooth((star.Center.X-x+170)/190)*Smooth((right+190-star.Center.X)/210):0;
        g.Box(x,y,r,h,Slate,.81f-.24f*transit);
        uint rgb=(uint)color.R|((uint)color.G<<8)|((uint)color.B<<16);
        for(int j=0;j<=Strips;j++)
        {
            float f=j/(float)Strips;
            float glow=Exp(-(f-.42f)*(f-.42f)*12);
            float shade=.024f*glow+w*(.11f*(1-f)+.05f*glow+.06f*Exp(-f*30));
            washVertices[j*4]=x*g.S;washVertices[j*4+2]=right*g.S;
            washVertices[j*4+1]=washVertices[j*4+3]=(y+h*f)*g.S;
            washColors[j*2]=washColors[j*2+1]=rgb|((uint)(shade*255*g.Opacity)<<24);
        }
        g.R.DrawColoredMesh(washVertices,washColors,washFaces,washFaces.Length);
        for(int i=0;i<21;i++)
        for(int j=0;j<12;j++)
        {
            float u=x+15+i*22.5f,v=y+19+(j+(i%2)*.5f)*25.98f;
            if(u+15>right||v+15>bottom)continue;
            float k=Sat(1-Abs(u-mid)/(.52f*r));
            if((i*19+j*31)%23<6)
            {
                g.Line(u-3,v,u+3,v,color,(.08f+.12f*w)*k);
                g.Line(u,v-3,u,v+3,color,(.08f+.12f*w)*k);
            }
            else g.Box(u,v,1.2f,1.2f,color,(.13f+.33f*w)*k);
        }
        Flare(g,mid,cy,Math.Min(138,mid-x),h*.5f,color,.06f+.175f*w);
        float border=.24f+.54f*w;
        g.Line(x,y,x,bottom,color,border*.51f);
        g.Line(right,y,right,bottom,color,border*.51f);
        g.Line(x,y,right,y,color,border);
        g.Line(x,bottom,right,bottom,color,border);
        float len=13+15*w;
        g.Line(x,y,x+len,y,color,.6f+.4f*w,2);
        g.Line(x,y,x,y+len,color,.6f+.4f*w,2);
        g.Line(right,bottom,right-len,bottom,color,.6f+.4f*w,2);
        g.Line(right,bottom,right,bottom-len,color,.6f+.4f*w,2);
        g.Line(x+1,cy-h*.25f,x+1,cy+h*.25f,color,.21f+w*.78f,2+2*w);
        g.Text("0"+(id+1),right-57,y+18,16,color,.72f+.28f*w,1);
        for(int i=0;i<5;i++)g.Line(x+12+i*5,bottom-11,x+16+i*5,bottom-19,color,.24f+w*.44f,1.55f);
        for(int i=0;i<3;i++)g.Line(right-37+i*6,y+37,right-32+i*6,y+27,color,.3f+.55f*w,2);
        if(w>.008f)
        {
            g.Line(x,y,right,y,color,.63f*w,2.5f);
            Flare(g,b.Mid,y+1,r*.49f,4,color,.70f*w);
            Flare(g,b.Mid,bottom-2,r*.49f,6,color,.54f*w);
            float scan=CommandSettings.Motion?Sat(focusTime/(config.Hover*1.8f)):1;
            if(CommandSettings.Scan && id==focus && scan<1)
            {
                float v=y+h*scan;
                g.Line(x+1,v,right-1,v,color,.83f*(1-scan));
                Flare(g,b.Mid,v,r*.49f,10,color,.64f*(1-scan));
            }
        }
        var ink=Mix((80,136,155),color,.31f+w*.69f);
        float a=.76f+.24f*w;
        g.Ring(mid,cy,dial,dial,ink,.22f+.24f*w,96);
        Scale(g,mid,cy,dial+4,80,ink,.37f+.47f*w,t*.05f);
        for(int i=0;i<4;i++)
        {
            float theta=i*PI*.5f+t*(.13f+id*.034f);
            Sweep(g,mid,cy,dial-4,theta,.36f,ink,.42f+.55f*w,1.8f);
            Sweep(g,mid,cy,dial+14,theta-.32f,.61f,ink,.37f*w);
        }
        g.Ring(mid,cy+dial*.55f,dial*.61f,dial*.18f,ink,.17f+.25f*w,61);
        Flare(g,mid,cy+dial*.55f,dial*.62f,dial*.106f,ink,.11f+.29f*w);
        float size=dial*.778f;
        float bob=Sin(t*1.8f+id)*3;
        if(id==0)new CommandSymbol(g,mid,cy+bob,size,a,ink,.50f+.30f*Sin(t*.58f),.54f+.15f*Cos(t)).Fighter();
        if(id==2)new CommandSymbol(g,mid,cy+bob,size,a,ink,t*.42f,.84f+.17f*Sin(t*.7f)).Reactor(t);
        float baseline=cy-39-w*17;
        g.Line(label-23,cy-28,label-23,cy+28,color,.28f+.23f*w);
        g.Text(code,label+2,baseline,13,color,.83f+.17f*w);
        g.Text(title,label,baseline+22,32,Snow,.86f+.14f*w);
        g.Text(Description[id],label+2,cy+41,15,Pale,.58f+.42f*w*receive,0,right-label-64);
        float arrow=right-34;
        g.Line(arrow-19-15*w,cy,arrow,cy,color,.48f+.52f*w,1.75f);
        g.Line(arrow-9,cy-9,arrow,cy,color,.48f+.52f*w,1.75f);
        g.Line(arrow-9,cy+9,arrow,cy,color,.48f+.52f*w,1.75f);
    }
    private static void DrawTool(OpsCanvas g,Cell b,int i,bool selected)
    {
        float x=b.X,y=b.Y,cx=x+36,cy=y+31;
        bool hover=selected||b.Hit(g);
        var col=hover?Cyan:Mist;
        g.Box(x,y,b.W,b.H,hover?(Ink)(17,51,63):Slate,.85f);
        g.Line(x,y+b.H,x+b.W,y+b.H,col,hover?.93f:.26f);
        if(i==0)
        {
            for(int k=0;k<3;k++)
            {
                float u=cx-8+k*8;
                g.Line(u,cy-10,u,cy+10,col,1,1.55f);
                g.Box(u-2.7f,cy-6+(k==1?9:0),5.4f,4,col);
            }
        }
        else if(i==1)
        {
            g.Corners(cx-13,cy-9,26,18,col,10,.95f);
            for(int j=-2;j<=2;j++)g.Box(cx+j*4-1,cy-4,2,3,col);
            g.Line(cx-7,cy+4,cx+7,cy+4,col,1,1.6f);
        }
        else
        {
            g.Ring(cx,cy,11,11,col,.96f,30);
            g.Dot(cx,cy-5,1.5f,col);
            g.Box(cx-1,cy-1,2,7,col);
        }
        g.Text(Tools[i],x+63,y+7,17,hover?Cyan:Snow);
        g.Text(Codes[i],x+64,y+34,11,col);
    }
}
#endif

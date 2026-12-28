#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

// The enhanced Allied skin shares the original sidebar's 168-unit coordinate
// system. Buttons still use the game's SHP states, queues and selection logic.
public sealed partial class Ra2Game
{
    private Texture? _alliedMetal,_alliedSocket;
    private static readonly Ink Frost=(169,221,255),BlueSteel=(24,53,85),Lens=(3,13,29);

    // Bake the stationary brushed metal and recessed sockets once, at 2x density.
    // A pair of narrow specular bands runs down the raised side rails.
    private static Texture ConsoleMaterial(bool socket)
    {
        int width=socket?120:336,height=socket?96:200;
        var pixels=new byte[width*height*4];
        static float Band(float d,float mid,float radius)
        {
            float v=(d-mid)/radius;
            return MathF.Exp(-v*v);
        }
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            float u=x*.5f,v=y*.5f;
            float d=Math.Min(x,width-1-x)*.5f;
            float grain=((x*29+y*71+x*y*7)%17-8)*.65f+MathF.Sin(y*2.65f)*3;
            float light;
            if(socket)
            {
                float edge=Math.Min(d,Math.Min(y,height-1-y)*.5f);
                light=11+v*.17f+grain*.22f+Band(u+v*1.24f,25,20)*8;
                if(edge<1.5f)light=y>height-4||x>width-4?55:4;
                if((x+y)%12<2)light+=3;
            }
            else
            {
                light=33+grain+7*MathF.Sin(u*.064f)+3*MathF.Cos(v*MathF.Tau/100);
                if(d<21)
                {
                    light=54+grain+142*Band(d,3,2)-38*Band(d,7,1.6f)+48*Band(d,12,5)
                        +78*Band(d,18,1.4f)-43*Band(d,20,1);
                    if(d<1)light=14;
                }
                if(d>21&&d<23)light=110;
                if(d>80)light=60+62*Band(d,82,.76f);
            }
            int p=(y*width+x)*4;
            pixels[p]=(byte)Math.Clamp(light*.87f,0,255);
            pixels[p+1]=(byte)Math.Clamp(light+5,0,255);
            pixels[p+2]=(byte)Math.Clamp(light*1.08f+15,0,255);
            pixels[p+3]=255;
        }
        return Texture.FromPixels(width,height,pixels);
    }

    private void DrawAlliedConsole()
    {
        _alliedMetal??=ConsoleMaterial(false);
        _alliedSocket??=ConsoleMaterial(true);
        float s=SidebarScale,x=SidebarLeft/s;
        var g=new OpsCanvas(Input,Width,Height,Renderer,s);
        for(float y=0;y<g.H;y+=100)
            Renderer.Draw(_alliedMetal,SidebarLeft,y*s,SidebarWidth,100*s);
        // Credit counter and winged blue enamel crest
        g.Box(x+5,0,158,20,Lens);
        g.Line(x+6,19,x+162,19,Frost,.9f);
        g.Text("$",x+14,.2f,13,Ice);
        g.Text((DeckOn?_displayCredits:_world.Credits).ToString("N0"),x+84,-1,15,Snow,1,.5f);
        for(int i=0;i<3;i++)
        {
            float u=x+140+i*5;
            g.Box(u,8,2.5f,4,Ice,.45f+.22f*i);
        }
        g.Box(x+6,20,156,26,BlueSteel);
        for(int i=0;i<25;i++)
            g.Box(x+6,20+i,156,1,(9,116,243),.65f*MathF.Exp(-i*.14f));
        g.Line(x+6,21,x+162,21,Ice,.94f);
        g.Line(x+6,45,x+162,45,Lens,1,2);
        g.Glow(x+84,30,46,(24,150,255),.38f);
        DrawAlliedWings(g,x+84,32);
        // Radar housing keeps the original boot and power-down sequences.
        if(_sidebarRadarFrames.Length>0)
            Renderer.Draw(_sidebarRadarFrames[_radarPower.FrameIndex(_sidebarRadarFrames.Length)],
                SidebarLeft,SidebarRadarTop,SidebarWidth,SidebarRadarHeight);
        g.Box(x+8,48,152,4,BlueSteel);g.Box(x+8,151,152,6,BlueSteel);
        g.Line(x+10,48,x+157,48,Frost,.96f);
        g.Line(x+10,156,x+157,156,Frost,.85f);
        // Keep the curved tool buttons and backlit category icons in their familiar slots.
        Renderer.Draw(_sidebarTabs,SidebarLeft,ToolbarTop,SidebarWidth,69*s);
        int hover=ToolAt();
        Renderer.Draw(_repairMode||hover==0?_repairLit:_sidebarRepairButton,SidebarLeft+21*s,ToolY+(DeckOn&&Input.LeftDown&&hover==0?KeyTravel*s:0),64*s,31*s);
        Renderer.Draw(_sellMode||hover==1?_sellLit:_sidebarSellButton,SidebarLeft+85*s,ToolY+(DeckOn&&Input.LeftDown&&hover==1?KeyTravel*s:0),64*s,31*s);
        for(int i=0;i<4;i++)
        {
            var frames=_sidebarTabFrames[i];
            if(frames.Length==0)continue;
            bool ready=_flashUntil[i]>_elapsed;
            if(i==1)
                foreach(var entry in _choices[1])
                    if(entry.Weapon?.IsSuperWeaponReady==true){ready=true;break;}
            bool blink=ready&&(!CommandSettings.Motion||(int)(_elapsed*4)%2==0);
            int frame=i==Tab||blink?1:TabAt()==i?4:0;
            Renderer.Draw(frames[Math.Min(frame,frames.Length-1)],TabX(i),TabsY,28*s,27*s,
                _choices[i].Count==0?.52f:1);
            if(i==Tab||ready)
            {
                float tx=TabX(i)/s;
                g.Box(tx+3,TabsY/s+25,22,1.4f,ready?Amber:Ice);
                g.Glow(tx+14,TabsY/s+25,12,ready?Amber:Ice,.25f);
            }
        }
        float bottom=SidebarFooterTop/s;
        float end=SidebarCameoTop/s+50*SidebarCameoRows;
        if(bottom-end>2)
        {
            g.Box(x+21,end,125,bottom-end,Lens,.91f);
            if(bottom-end>=14)
                for(int i=-5;i<=5;i++)g.Line(x+80+i*7,end+4,x+84+i*7,bottom-4,Frost,.22f,1.25f);
        }
        for(int i=0;i<SidebarCameoRows*2;i++)
        {
            var (bx,by,w,h)=BuildButtonRect(i);
            if(First+i>=Choices.Count)
            {
                Renderer.Draw(_alliedSocket,bx,by,w,h);
                float cx=(bx+w*.5f)/s,cy=(by+h*.5f)/s;
                g.Line(cx-3,cy,cx+3,cy,Frost,.2f);g.Line(cx,cy-3,cx,cy+3,Frost,.2f);
            }
            g.Line(bx/s,by/s-.5f,(bx+w)/s,by/s-.5f,Lens);
            g.Line(bx/s,(by+h)/s,(bx+w)/s,(by+h)/s,Frost,.51f);
        }
        int supply=_world.PowerOutputFor(PlayerOwner),load=_world.PowerUsageFor(PlayerOwner);
        float top=SidebarCameoTop/s+5,span=Math.Max(1,bottom-top-5);
        if(DeckOn)DrawBranches(g,x);
        float capacity=Math.Max(500,(Math.Max(supply,load)/500+1)*500);
        var power=load>supply?Red:load>supply*.8f?Amber:((byte)69,(byte)248,(byte)165);
        g.Box(x+5,top-2,12,span+4,Lens);
        for(int i=0;i<span/4-1;i++)
        {
            float y=bottom-9-i*4;
            bool lit=i*4<span*supply/capacity;
            g.Box(x+7,y,8,3,lit?power:BlueSteel);
            if(lit)g.Box(x+8,y,2,3,Snow,.54f);
        }
        if(load>0)
        {
            float y=bottom-6-span*load/capacity;
            g.Line(x+4,y,x+18,y,Snow,1,1.5f);
            Renderer.FillTriangle((x+14)*s,y*s,(x+20)*s,(y-3)*s,(x+20)*s,(y+3)*s,1,1,1,1);
        }
        if(DeckOn) DrawProjectedLoad(g,x,top,span,capacity,supply,load);
        // Separate the scroll rail from the power meter.
        g.Box(x+150,top,6,span,Lens,.85f);
        float step=span/Math.Max(1,MaxScroll+SidebarCameoRows);
        g.Box(x+151,top+step*_firstRow[Tab],4,step*SidebarCameoRows,MaxScroll==0?BlueSteel:Ice,.85f);
        for(int y=235;y<bottom-4;y+=50)
        {
            g.Dot(x+161,y,2.1f,Lens);
            g.Dot(x+161,y,1.45f,Frost,.75f);
            g.Line(x+160,y+1,x+162,y-1,Lens);
        }
        Renderer.Draw(_sidebarBottom,SidebarLeft,SidebarFooterTop,SidebarWidth,26*s);
        if(MaxScroll>0)
        {
            DrawArrow(_upArrow,-1,First>0);
            DrawArrow(_downArrow,1,_firstRow[Tab]<MaxScroll);
        }
        else
        {
            g.Box(x+22,bottom+3,124,19,Lens,.97f);
            g.Text($"电力   {load} / {supply}",x+84,bottom+4,11,load>supply?Red:Frost,1,.5f,120);
        }
    }

    private static void DrawAlliedWings(OpsCanvas g,float x,float y)
    {
        for(int side=-1;side<=1;side+=2)
        {
            for(int i=0;i<3;i++)
            {
                float u=x+side*(10-i),v=y-4+i*4;
                float end=x+side*(49-i*10);
                g.Line(u,v,end,v-3,BlueSteel,1,4);
                g.Line(u,v,end,v-3,i==0?Snow:Frost,.96f,2);
                g.Line(end,v-3,end-side*5,v,Ice,.87f,1.3f);
            }
        }
        g.Ring(x,y,9,9,Frost,.85f,32);g.Dot(x,y,7,(9,57,137));
        for(int i=0;i<5;i++)
        {
            float a=i*MathF.Tau/5-MathF.PI*.5f;
            float b=a+MathF.Tau*.4f;
            g.Line(x+6*MathF.Cos(a),y+6*MathF.Sin(a),x+6*MathF.Cos(b),y+6*MathF.Sin(b),Snow,1,1.5f);
        }
    }

    private void DrawAlliedScope()
    {
        if(UseAlliedSignal)return;
        float s=SidebarScale,x=MinimapLeft/s,y=MinimapTop/s,w=MinimapWidth/s,h=MinimapHeight/s;
        var g=new OpsCanvas(Input,Width,Height,Renderer,s);
        g.Corners(x-1,y-1,w+2,h+2,Frost,8);
        if(!_radarPower.IsMapReady(_sidebarRadarFrames.Length))return;
        for(int i=1;i<4;i++)
        {
            g.Line(x+w*i/4,y,x+w*i/4,y+h,Frost,.09f);
            g.Line(x,y+h*i/4,x+w,y+h*i/4,Frost,.09f);
        }
        if(CommandSettings.Scan&&DeckMotion && (!FlightUI||DeckLayers>=2))
        {
            float t=(_elapsed*(DeckOn?1000f/DeckRules.SweepMs:.24f))%1;
            g.Line(x,y+t*h,x+w,y+t*h,Ice,.34f);
            for(int i=1;i<12&&i<t*h;i++)g.Box(x,y+t*h-i,w,1,Ice,(12-i)*.004f);
        }
    }
}
#endif

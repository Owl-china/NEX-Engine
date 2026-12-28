#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

internal sealed partial class UrbanSurface
{
    static Vector3 PublicGround(HarborAtlas atlas,int site,float a,float b,float u,float v,float wear,
        float grain,float aa,int mip)
    {
        if(site==11)return Diamond(atlas,(a-b+51)*.7071068f,(223-a-b)*.7071068f,u,v,wear,grain,aa,mip);
        if(site==7)return RecreationField(atlas,a-60,b-105,u,v,wear,grain,aa,mip);
        if(site==8)return Baths(atlas,a-60,b-105,u,v,wear,grain,aa,mip);
        // A plaza is two half-discs. Their shared diameter is the long edge of
        // each 7x4 or 4x7 template, independent of which half was placed first.
        var (x,y)=PlazaOrigin(site,a,b);
        float r=Sqrt(x*x+y*y);
        // A half-disc may terminate an ordinary brick walk. Carry its bond right
        // across the straight side, with no hub or line that would be cut in half.
        var floor=HarborPaving(atlas,u,v,wear,0,grain,aa,mip,r<100);
        if(r>105.6f || r<94.4f)return floor;
        float chip=Noise(u*.69f,v*.64f)+grain*.022f;
        float run=Atan2(y,x)*(88f/Tau);
        float theta=Abs(Wrap(run,1))*7.15f;
        float dist=Abs(r-100)+.07f*chip;
        var curb=atlas.Flags.At(u,v,mip)+new Vector3(grain*.59f+wear*17+chip*11);
        int section=((int)Floor(run+.5f)+88)%88;
        curb+=new Vector3(Hash(section,16)*9-Stripe(theta,.14f,aa)*43);
        var basal=atlas.Coursing.At(u,v,mip)*new Vector3(.77f,.78f,.81f)+new Vector3(wear*15+grain*.55f);
        floor=Vector3.Lerp(floor,basal,Stripe(dist,4.85f,aa));
        floor=Vector3.Lerp(floor,curb,Stripe(dist,2.34f,aa));
        floor-=new Vector3(Stripe(dist-2.37f,.15f,aa)*31+Stripe(dist-4.87f,.17f,aa)*27);
        return floor+new Vector3(Stripe(dist-1.97f,.15f,aa)*17);
    }

    static (float X,float Y) PlazaOrigin(int site,float a,float b)
        =>(site<=5?a-105:site==9?a-120:a,site>5?b-105:site==4?b:b-120);

    // Give the shared edging pass the true surface on the diameter.
    static Kind SquareEdge(int site,byte phase,float x,float y)
    {
        if(site is 7 or 11)return Kind.Field;
        if(site==8)return Kind.Paving;
        var (s,t)=PlazaOrigin(site,SectionPosition(x*.5f+y,phase&15),SectionPosition(y-x*.5f,phase>>4));
        return s*s+t*t<11025 ? Kind.Brick:Kind.Paving;
    }

    static float Bar(float x,float y,float ax,float ay,float bx,float by,float width,float aa)
    {
        float u=bx-ax,v=by-ay;
        float d=Sat(((x-ax)*u+(y-ay)*v)/Max(.00001f,u*u+v*v));
        float dx=x-ax-d*u,dy=y-ay-d*v;
        return Stripe(Sqrt(dx*dx+dy*dy),width,aa);
    }

    static Vector3 Diamond(HarborAtlas atlas,float x,float y,float u,float v,float wear,float grain,
        float aa,int mip)
    {
        const float side=74.25f;
        float chip=Noise(u*.47f,v*.65f)+grain*.022f;
        float shade=Noise(u/48,v/34);
        var grass=atlas.Sward.At(v,u,mip)*.52f+atlas.Pasture.At(u,-v,mip)*.48f;
        grass*=new Vector3(.99f,1.07f,1.02f);
        grass+=new Vector3(grain*.44f+wear*18+shade*11+Stripe(Wrap(x-3,29),7,aa+1)*4);
        var clay=atlas.Shingle.At(v,u,mip)*.57f+atlas.Soil.At(u,v,mip)*.43f;
        clay+=new Vector3(21,3,-6)+new Vector3(grain*.36f+wear*9+shade*11);
        float r=Sqrt(x*x+y*y),cx=x-side*.5f,cy=y-side*.5f;
        float lane=Abs(Max(Abs(cx),Abs(cy))-side*.5f);
        float first=Min(Abs(x),Abs(y));
        float run=Max(x,y);
        float diamond=Max(-Min(x,y),r-113);
        float behind=Max(diamond,side-run);
        float mound=Sqrt(cx*cx+cy*cy);
        float dirt=Min(Min(lane-4.3f,behind),Min(r-8.4f,mound-8.2f));
        dirt=Min(dirt,Max(first-1.36f,Max(run-113,-Min(x,y))));
        float baseX=Min(Abs(x),Abs(x-side)),baseY=Min(Abs(y),Abs(y-side));
        dirt=Min(dirt,Sqrt(baseX*baseX+baseY*baseY)-6.4f);
        float exposed=Smooth(1.2f,-1.1f,dirt+chip+.51f*wear);
        var c=Vector3.Lerp(grass,clay,exposed);
        float paint=Max(Stripe(lane,.44f,aa),Stripe(first,.38f,aa)*Smooth(113,111,run)*Smooth(-1,0,Min(x,y)));
        float bag=Max(Stripe(Max(baseX,baseY),1.77f,aa),Stripe(cx,1.7f,aa)*Stripe(cy,.67f,aa));
        c-=new Vector3(Stripe(Max(baseX,baseY),2.21f,aa)*29);
        return Vector3.Lerp(c,new Vector3(220,212,187)+new Vector3(grain),Max(paint*(.68f+chip*.16f),bag));
    }

    static Vector3 RecreationField(HarborAtlas atlas,float x,float y,float u,float v,float wear,
        float grain,float aa,int mip)
    {
        float ax=Abs(x),ay=Abs(y),r=Sqrt(x*x+y*y);
        float scuff=Noise(u*.44f,v*.41f)+grain*.037f;
        float mow=Smooth(4.6f,3.95f,Abs(Wrap(y,16.4f)));
        float erosion=Smooth(13,2,ax)*Smooth(13,1,Abs(ay-79))+.58f*Smooth(10,2,r);
        var c=atlas.Sward.At(u+3,v,mip)*.64f+atlas.Pasture.At(v,-u,mip)*.36f;
        c=c*new Vector3(.97f,1.1f,.99f)+new Vector3(mow*7+wear*17+grain*.39f+scuff*5);
        float chalk=Noise(u*.113f,v*.097f)+grain*.019f;
        float flank=Smooth(6.3f,.51f,Abs(ax-51)+scuff)*Smooth(.02f,.49f,wear+chalk);
        float boots=Smooth(6.2f,.65f,Sqrt(x*x+(ay-65)*(ay-65))+scuff*2.75f);
        float bare=Sat((erosion+.71f*boots+.52f*flank)*(.68f+scuff*.51f+wear*.18f+chalk*.17f));
        if(bare>0)c=Vector3.Lerp(c,atlas.Soil.At(u,v,mip),bare);
        float fringe=Smooth(-3.33f,12,Max(ax-51,ay-82)+chalk*3.27f);
        if(fringe>0)c=Vector3.Lerp(c,atlas.Leaves.At(u+.3f,v+2,mip),fringe*.71f);
        float dl=Min(Abs(y),Abs(r-14.4f));
        dl=Min(dl,Abs(Max(ax-51,ay-82)));
        float area=Abs(Max(ax-31,56-ay)),keeper=Abs(Max(ax-14,73-ay));
        if(ay>37)
        {
            dl=Min(dl,Min(area,keeper));
            float mark=Sqrt(x*x+(ay-65)*(ay-65));
            if(ay<=56)dl=Min(dl,Abs(mark-14.4f));
            dl=Min(dl,mark*.49f);
            float corner=Sqrt((ax-51)*(ax-51)+(ay-82)*(ay-82));
            dl=Min(dl,Abs(corner-2.3f));
        }
        float paint=Max(Stripe(dl,.41f,aa),Stripe(r,.89f,aa))*Sat(.69f+wear*.21f+scuff*.31f+chalk*.22f-.41f*bare);
        if(ax<=51.6f && ay<=82.6f)c=Vector3.Lerp(c,new Vector3(211,210,187)+new Vector3(grain),paint);
        if(ax>22||ay<70||ay>100)return c;
        // Goal posts are projected into this ground tile. Each upright projects
        // equally along -u and -v, keeping both goals vertical on screen.
        float z=y>0?1:-1,t=y-82*z;
        float span=7.5f;
        float shadow=Bar(x,t,-span+5,1,span+5,1,.44f,aa);
        float rail=Bar(x,t,-span-6,-6,span-6,-6,.41f,aa);
        float back=Bar(x,t,-span,6*z,span,6*z,.22f,aa);
        for(int n=-1;n<=1;n+=2)
        {
            float f=span*n;
            rail=Max(rail,Bar(x,t,f,0,f-6,-6,.39f,aa));
            back=Max(back,Max(Bar(x,t,f,0,f,6*z,.26f,aa),Bar(x,t,f-6,-6,f,6*z,.27f,aa)));
            shadow=Max(shadow,Bar(x,t,f,0,f+5,1,.46f,aa));
        }
        c*=1-.34f*shadow;
        float net=z>0?Sat((t+6)/12):Sat((x+span+6)/6);
        float veil=z>0?Min(6-Abs(t),span-Abs(x+(1-net)*6)):
            Min(2.3f-Abs(t+6),span+2-Abs(x+2));
        float mesh=Max(Stripe(Wrap(x+t*.49f,1.33f),.081f,aa),Stripe(Wrap(t,1.42f),.083f,aa));
        c=Vector3.Lerp(c,new Vector3(176,172,153),Sat(.5f+veil/aa)*(.12f+.44f*mesh));
        c=Vector3.Lerp(c,new Vector3(164,163,152),back*.91f);
        return Vector3.Lerp(c,new Vector3(226,224,207),rail);
    }


    static Vector3 Baths(HarborAtlas atlas,float x,float y,float u,float v,float wear,
        float grain,float aa,int mip)
    {
        float ax=Abs(x),ay=Abs(y),d=Max(ax-31,ay-74);
        float chip=Noise(u*.73f,v*.58f)+grain*.012f;
        var c=atlas.Lime.At(u,v,mip)+new Vector3(wear*16+grain*.59f+5);
        float run=ax-31>ay-74?v:u;
        if(d>-.6f)
        {
            var stain=atlas.Patina.At(v,-u,mip);
            float spray=Noise(u*.12f,v*.15f)+chip*.41f+.02f*(stain.Y-90);
            float wet=Smooth(14,1,d-spray*4)*Smooth(-.14f,.41f,spray);
            c-=new Vector3(27,23,17)*wet;
            c+=new Vector3((stain.Y-90)*.48f);
            float fringe=Smooth(19.2f,27.7f,d+chip);
            if(fringe>0)c=Vector3.Lerp(c,HarborPaving(atlas,u,v,wear,0,grain,aa,mip,false),fringe);
        }
        if(d<7)
        {
            var coping=new Vector3(178,176,157)+new Vector3(grain+chip*15+wear*16
                -Stripe(Wrap(run,5),.11f,aa)*44-Stripe(d-2.37f,.14f,aa)*36);
            c-=new Vector3(Stripe(d-3.25f,.4f,aa)*47+Stripe(d-2.6f,.23f,aa)*25);
            c=Vector3.Lerp(c,coping,Sat(.5f+(2.45f-d)/aa));
            c+=new Vector3(Stripe(d-.35f,.17f,aa)*28);
        }
        if(d<.6f)
        {
            float swell=Noise((u+wear)/5,(v-.43f*u)/2.7f);
            float rip=Noise(u*.82f+swell*.73f,v*.63f)+swell*.45f;
            float line=Wrap(x+1.15f*swell+.46f*rip,10.2f);
            float lane=Max(Stripe(line,.62f,aa+.29f)*Smooth(69,67,ay),
                Stripe(ay-67.53f+chip*.24f,.56f,aa+.25f)*Stripe(line,2.33f,aa));
            float deep=Smooth(-67,45,y);
            float caustics=Smooth(.12f,.48f,rip)*Smooth(-.08f,.41f,swell);
            float reflected=Smooth(.063f,.013f,Abs(swell*.7f+rip*.4f))*Smooth(-.16f,.22f,rip);
            var water=Vector3.Lerp(new Vector3(74,131,132),new Vector3(43,94,105),deep);
            float under=Min(Abs(Wrap(x+.30f*rip,4.25f)),Abs(Wrap(y+.43f*swell,4.25f)));
            water-=new Vector3(Stripe(under,.094f,aa+.29f)*11*(1-deep*.66f));
            water=Vector3.Lerp(water,new Vector3(19,50,65),lane*(.53f-deep*.1f));
            water+=new Vector3(chip*4+grain*.36f+caustics*23+reflected*18+swell*16+rip*8);
            float shade=Max(Smooth(8,.03f,x+31),Smooth(8,.03f,y+74));
            water*=1-shade*.48f;
            water+=new Vector3(Stripe(d+1.25f,.53f,aa)*13-Stripe(d+.42f,.45f,aa)*38);
            c=Vector3.Lerp(c,water,Sat(.5f-d/aa));
        }
        else if(ax>35 && ax<55 && ay<73)
        {
            float sign=x<0?-1:1;
            float z=Wrap(y+sign*13,28);
            float drift=Hash((int)Floor((y+sign*13+14)/28),x<0?3:4);
            if(drift>-.18f)
            {
                float a=ax-44-drift*3,f=z-drift*6+a*drift*.38f;
                float dist=Max(Abs(a)-6.21f,Abs(f)-2.42f);
                float shade=Max(Abs(a-2*sign)-6.7f,Abs(f)-2.9f);
                c*=1-.36f*Smooth(1.3f,-.49f,shade);
                var canvas=drift>.19f?new Vector3(62,106,111):new Vector3(144,108,70);
                canvas+=new Vector3(grain*.53f+Stripe(Wrap(f,1.29f),.25f,aa)*31+Smooth(2.8f,4.4f,a)*16);
                c=Vector3.Lerp(c,new Vector3(201,197,175),Sat(.5f-(dist-.4f)/aa));
                c=Vector3.Lerp(c,canvas,Sat(.5f-dist/aa));
            }
        }
        if(ax>24 && ax<36 && Abs(ay-62)<5)
        {
            float o=ax-31,h=ay-62;
            float rail=Max(Bar(o,h,-3.4f,-2,2.9f,-2,.24f,aa),Bar(o,h,-3.4f,2,2.9f,2,.24f,aa));
            float rung=Max(Bar(o,h,-2.1f,-2,-2.1f,2,.17f,aa),Bar(o,h,-.8f,-2,-.8f,2,.17f,aa));
            c=Vector3.Lerp(c,new Vector3(195,193,181),Max(rail,.83f*rung));
        }
        return c;
    }
}
#endif

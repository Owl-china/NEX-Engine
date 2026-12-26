#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    void Coping(float x,float y,float z,float w,float h,float rise,int trim)
    {
        float r=Min(.86f,Min(w,h)*.083f);
        for(int k=0;k<2;k++)
        {
            float a=x+k*(w-r),b=y+k*(h-r);
            Box(a,y,z,r,h,rise,trim,Stone);
            Box(x,b,z,w,r,rise,trim,Stone);
            int flashing=Shade(trim,.94f);
            Box(a-.095f,y-.08f,z+rise,r+.19f,h+.16f,.17f,flashing,Metal);
            Box(x-.08f,b-.095f,z+rise,w+.16f,r+.19f,.17f,flashing,Metal);
        }
    }

    void RoofPlant(float x,float y,float z,float w,float d,float height,bool fans)
    {
        int body=Pick([0xacaea8,0x8b928e,0xadb1a8,0x8c8981,0xb1afa4]);
        int lid=Shade(body,1.087f);
        Box(x-.5f,y-.5f,z,w+1,d+1,.26f,0x3c3d39,Membrane);
        Box(x+.34f,y+.24f,z+.26f,w-.68f,d-.48f,.47f,0x514d45,Metal);
        z+=.73f;
        Box(x,y,z,w,d,height,body,CladdingMetal,lid);
        for(int side=0;side<2;side++)
        {
            float span=side==0?w:d;
            float amount=span*(side==0?.66f:.88f);
            if(side==0)Box(x+.5f,y+d,z+.33f,amount,.11f,height-.66f,0x4e5453,Ribbed);
            else Box(x+w,y+.45f,z+.33f,.12f,amount,height-.66f,0x5b605e,Ribbed);
            for(float i=.7f;i<height-.39f;i+=.56f)
            {
                if(side==0)Box(x+.5f,y+d+.11f,z+i,amount,.21f,.114f,Steel,Metal);
                else Box(x+w+.12f,y+.45f,z+i,.21f,amount,.114f,Steel,Metal);
            }
        }
        if(fans)
        {
            int count=Math.Clamp((int)Round(w/d),1,4);
            float rad=Min(w/count,d)*.385f;
            for(int i=0;i<count;i++)
            {
                float a=x+(i+.5f)*w/count,b=y+d*.5f;
                Tube(a,b,z+height,rad+.24f,rad+.24f,.21f,Steel,20);
                Tube(a,b,z+height+.21f,rad,rad,.12f,0x282b29,20);
                for(int k=0;k<4;k++)
                {
                    float t=PI*k/4;
                    V center=new(a,b,z+height+.36f),arm=new(Cos(t)*rad,Sin(t)*rad,0);
                    Beam(center-arm,center+arm,.096f,0x7d817c);
                }
                Tube(a,b,z+height+.29f,rad*.24f,rad*.24f,.24f,0x767d7b,10);
            }
        }
        else
        {
            for(float i=1;i<w-2;i+=3.7f)Box(x+i,y,z+height,.14f,d,.18f,Concrete,Metal);
            Box(x+w-2.1f,y+d,z,.97f,.63f,Max(.1f,height-.63f),0x777569,Metal);
        }
    }

    void Flue(float x,float y,float z,float r,float height,int color)
    {
        Tube(x,y,z,r*1.72f,r*1.61f,.28f,Dark,10);
        Tube(x,y,z+.26f,r*1.14f,r,height,color,12);
        Tube(x,y,z+height,r*1.07f,r*1.16f,.3f,Shade(color,1.15f),12);
        Tube(x,y,z+height+.31f,r*.84f,r*.84f,.08f,0x2c2c28,12);
    }

    void Skylights(float x,float y,float z,float w,float h,int count)
    {
        float gap=w/count;
        for(int i=0;i<count;i++)
        {
            float a=x+i*gap,b=gap*.77f,s=Min(2.43f,b*.36f);
            Box(a-.27f,y-.23f,z,b+.54f,h+.46f,1.21f,0x615f56,Metal);
            V p=new(a,y,z+1.22f),q=new(a+b*.5f,y,z+1.22f+s),t=new(a+b,y,z+1.22f),d=new(0,h,0);
            Poly(p,p+d,q+d,q,0x899ca1,Skylight);
            Poly(t,q,q+d,t+d,0x73898d,Skylight);
            faces.Add(new(p+d,q+d,t+d,0x9a978e,Metal));
            Beam(q,q+d,.21f,Concrete);
            for(float offset=0;offset<=h+.2f;offset+=3.15f)
            {
                V v=new(0,offset,0);
                Beam(p+v,q+v,.131f,0x575d5c);Beam(t+v,q+v,.131f,0x575d5c);
            }
        }
    }

    void WoodTank(float x,float y,float z,float r)
    {
        int patina=0x6b5b4b;
        for(int i=0;i<4;i++)
        {
            V p=new(x+((i&1)-.5f)*r*1.28f,y+((i>>1)-.5f)*r*1.28f,z);
            Beam(p,p+V.UnitZ*r*1.16f,.41f,0x43403b);
            Beam(p,new V(2*x-p.X,p.Y,z+r*1.14f),.19f,0x5e5247);
        }
        z+=r*1.12f;
        Tube(x,y,z,r*1.09f,r*1.09f,.68f,Dark,24);
        Tube(x,y,z+.58f,r,r,2*r,0x906e50,24,Timber);
        for(int i=0;i<5;i++)Tube(x,y,z+1+r*i*.44f,r+.17f,r+.17f,.28f,0x4d4841,24);
        Tube(x,y,z+2*r+.57f,r*1.09f,.66f,r*.63f,patina,24,Metal);
        Ladder(x+r+.59f,y-1.6f,z-r*1.16f,3.17f*r,true);
    }

    void Ladder(float x,float y,float z,float height,bool side)
    {
        V o=new(x,y,z),dir=side?V.UnitY:V.UnitX;
        for(int k=0;k<2;k++)Beam(o+dir*(2.1f*k),o+dir*(2.1f*k)+V.UnitZ*height,.116f,0x484a45);
        for(float t=.5f;t<height;t+=1.25f)
            Beam(o+V.UnitZ*t,o+dir*2.1f+V.UnitZ*t,.104f,0x6a6b61);
    }

    void Terrace(float x,float y,float z,float w,float h,int trim,bool occupied=false)
    {
        int tar=Pick([0x87857f,0x96958d,0x777875,0xa7a397,0x6e6b61,0x999187,0x7a776d]);
        if(style=="Riad")tar=0xc3ad8f;
        Box(x,y,z-.59f,w,h,.98f,tar,Membrane);
        z+=.39f;
        int lip=style is "Tower" or "Twins"?Shade(trim,1.14f):Shade(trim,.93f);
        Coping(x,y,z,w,h,1.38f+R()*1.08f,lip);
        if(w<14 || h<14)return;
        for(int i=0;i<(occupied?2:5);i++)
        {
            float a=1.4f+R()*(w-8),b=1.44f+R()*(h-8);
            Box(x+a,y+b,z,Min(w-a-1,2.9f+R()*10.67f),Min(h-b-1,1.96f+R()*5),.045f,
                Shade(tar,.72f+R()*.46f),Membrane);
        }
        if(occupied)return;
        float inset=3.21f;
        x+=inset;y+=inset;w-=inset*2;h-=inset*2;
        if(w<10 || h<10)return;
        int pattern=(variant+random.Next(5))%6;
        if(style=="Loft" && plan.Storeys>=6 && w>38)
            pattern=patina switch{1=>4,2=>1,_=>pattern};
        bool industrial=style is "Works" or "Warehouse" or "Hospital";
        bool glass=style is "Tower" or "Twins" or "Terminal";
        bool tiny=w<23 || h<19;
        int roofWall=style is "Loft" or "Arcade"?wall:Shade(Concrete,.79f+R()*.19f);
        if(tiny)
        {
            RoofPlant(x+1,y+1,z,Min(8,w-2),Min(6,h-2),2.7f,true);return;
        }
        // Roof service cores, separate lift overruns and pipe routes. Layout depends on
        // the depth available on this terrace rather than always starting at one corner.
        float cw=Min(w*.38f,Max(9,Min(24,w*(.2f+R()*.14f))));
        float ch=Min(h*.42f,Max(8,Min(19,h*(.18f+R()*.15f))));
        float coreX=x+(w-cw)*(pattern switch{0=>.13f,1=>.5f,2=>.82f,3=>.67f,4=>.31f,_=>.77f});
        float coreY=y+(h-ch)*(pattern switch{0=>.22f,1=>.43f,2=>.15f,3=>.79f,4=>.14f,_=>.6f});
        float tall=(glass?9.51f:6.1f)+4.8f*R();
        bool core=(w>27 && h>22 && (plan.Storeys>2 || industrial || pattern<=1));
        if(core)
        {
            Box(coreX-.71f,coreY-.68f,z,cw+1.42f,ch+1.36f,.41f,Dark,Membrane);
            Box(coreX,coreY,z+.39f,cw,ch,tall,roofWall,style=="Loft"?Brick:ConcretePanel);
            Box(coreX-.48f,coreY-.47f,z+tall+.23f,cw+.96f,ch+.94f,.56f,Shade(tar,1.16f),Membrane);
            Box(coreX+.64f,coreY+ch,z+.51f,3.52f,.23f,Min(tall-1,6.9f),0x53554f,Metal);
            Box(coreX+.28f,coreY+ch,z+Min(tall-1,6.9f)+.42f,4.27f,.91f,.26f,Steel,Metal);
            Box(coreX+cw,coreY+.97f,z+2,.28f,ch*.53f,tall*.54f,0x434947,Ribbed);
            if(cw>13 && variant%3==1)RoofPlant(coreX+cw*.49f,coreY+ch*.23f,z+tall+.75f,cw*.4f,ch*.51f,2.71f,true);
            if(tall>8.5f)Ladder(coreX+cw+.52f,coreY+ch-3.51f,z,tall+1.62f,true);
            if(glass || variant%4==0)
            {
                float a=coreX+cw*.21f,b=coreY+ch*.23f,baseZ=z+tall+.72f;
                float mast=7+R()*17;
                Tube(a,b,baseZ,.38f,.14f,mast,Steel,7);
                for(int j=0;j<3;j++)Box(a-.71f,b-.22f,baseZ+mast*.54f+j*1.57f,1.42f,.39f,.31f,Concrete,Metal);
            }
        }
        bool left=coreX>x+w*.39f;
        float usable=core?(left?coreX-x-2:x+w-coreX-cw-2):w*.82f;
        float start=left?x+.53f:x+w-usable;
        float run=Min(usable-1,industrial?24:17);
        float unitY=y+(pattern==4?.61f:pattern==3?.25f:pattern==0?.38f:.13f)*h;
        int rows=industrial?3:glass?2:1+variant%2;
        if((style is "Loft" or "Arcade" or "Deco") && pattern==2 && usable>=14 && w>44)
            WoodTank(start+usable*.51f,y+h*.39f,z,Min(7.1f,usable*.4f));
        else if(!glass && pattern==4 && usable>16 && h>25)
            Skylights(start+.45f,y+h*.22f,z,usable-1,h*.51f,Math.Max(1,(int)(usable/9.5f)));
        else if(run>5)
        {
            float unitD=Min(7.5f,h*.23f);
            float ax=start+Max(0,(usable-run)*R()*.58f);
            for(int k=0;k<rows;k++)
            {
                float b=unitY+k*(unitD+1.4f);
                if(b+unitD>y+h)break;
                RoofPlant(ax,b,z,run,unitD,2.31f+R()*2.76f,k%2==0 || industrial);
            }
            if(core)for(int k=0;k<2;k++)
            {
                V a=new(ax+run*.53f+k*.93f,unitY+unitD*.56f,z+.39f);
                V turn=new(a.X,coreY+ch*.69f+k*1.24f,a.Z);
                Beam(a,turn,.32f,0xb5b3a8);
                Beam(turn,new(coreX+cw*.52f,turn.Y,turn.Z),.32f,0xadab9f);
            }
        }
        if(w>25 && h>22)
        {
            float fx=x+R()*w*.38f,fy=y+h-1.9f;
            int count=1+variant%4;
            for(int k=0;k<count;k++)Flue(fx+k*2.81f,fy,z,.51f+R()*.57f,1.26f+R()*3.4f,Steel);
        }
        if(h>32 && w>47 && (industrial || style=="Hospital" || pattern==1))
        {
            int count=Math.Clamp((int)(w/16),2,7);
            for(int k=0;k<count;k++)RoofPlant(x+2+k*7.44f,y+.58f,z,5.55f,4.86f,2.36f,true);
        }
    }


    void Hip(float x,float y,float z,float w,float h,float rise,int c,bool gable=false,byte finish=Roof)
    {
        float rim=Min(1.07f,Min(h,w)*.12f);
        x-=rim;y-=rim;w+=2*rim;h+=2*rim;
        float l=gable?0:Min(w*.42f,h*.36f);
        V a=new(x,y,z),b=new(x+w,y,z),d=new(x+w,y+h,z),e=new(x,y+h,z);
        V p=new(x+l,y+h*.5f,z+rise),q=new(x+w-l,y+h*.5f,z+rise);
        Poly(a,b,q,p,c,finish);Poly(d,e,p,q,c,finish);
        byte gmat=gable?(style is "Works" or "Warehouse"?Brick:Plaster):finish;
        faces.Add(new(b,d,q,gable?wall:c,gmat));faces.Add(new(e,a,p,gable?wall:c,gmat));
        Beam(p,q,.49f,Shade(c,1.19f));Beam(d,q,.32f,Shade(c,1.22f));Beam(e,p,.33f,Shade(c,1.15f));
        if(gable)Beam(b,q,.36f,Shade(c,1.24f));
        Box(x,y,z-.69f,w,h,.65f,Shade(c,.66f),Metal);
        Beam(d,e,.23f,0x77756a);
        if(gable && rise>4)
        {
            float length=Min(h*.19f,rise*.57f);
            Box(x+w,y+h*.5f-length*.5f,z+rise*.29f,.19f,length,length*.69f,0x444442,Ribbed);
            Box(x+w,y+h*.5f-length*.58f,z+rise*.29f+length*.69f,.42f,length*1.16f,.28f,Concrete,Metal);
        }
    }

    void Chimney(float x,float y,float z,float height,int pots)
    {
        float w=pots*1.46f+1.41f;
        Box(x,y,z,w,2.89f,height,0x925c47,Brick);
        Box(x-.29f,y-.27f,z+height-.91f,w+.58f,3.43f,.72f,0xb6957e,Stone);
        Box(x-.25f,y-.25f,z+height,w+.5f,3.39f,.38f,0x777166,Stone);
        for(int k=0;k<pots;k++)
            Flue(x+1.36f+k*1.46f,y+1.37f,z+height+.36f,.48f,1.46f+R()*.72f,0x9f6247);
    }

    void Mansard(float x,float y,float z,float w,float d,float height)
    {
        float dx=Min(4.59f,w*.16f),dy=Min(4.85f,d*.17f);
        int slate=Pick([0x64696c,0x696d6a,0x747a7b,0x535b62,0x898881]);
        V a=new(x,y,z),b=new(x+w,y,z),c=new(x+w,y+d,z),e=new(x,y+d,z);
        V p=new(x+dx,y+dy,z+height),q=new(x+w-dx,y+dy,z+height);
        V r=new(x+w-dx,y+d-dy,z+height),s=new(x+dx,y+d-dy,z+height);
        Poly(a,b,q,p,slate,Roof);Poly(b,c,r,q,slate,Roof);
        Poly(c,e,s,r,slate,Roof);Poly(e,a,p,s,slate,Roof);
        Box(x-.96f,y-.96f,z-.7f,w+1.92f,d+1.92f,.83f,Trim,Stone);
        Beam(c,r,.35f,0x979895);Beam(e,s,.35f,Steel);Beam(b,q,.35f,Steel);
        float length=w-2*dx,depth=d-2*dy;
        Box(x+dx,y+dy,z+height-.25f,length,depth,.43f,Shade(slate,1.24f),Ribbed);
        for(int side=0;side<2;side++)
        {
            float span=side==0?length:depth;
            int bays=Math.Max(1,(int)(span/9.45f));
            for(int i=0;i<bays;i++)
            {
                float t=(i+.5f)*span/bays;
                float sx=side==0?x+dx+t-2.11f:x+w-dx;
                float sy=side==0?y+d-dy:y+dy+t-2.11f;
                float sw=side==0?4.22f:dx-.29f,sh=side==0?dy-.29f:4.22f;
                float high=height*.57f;
                Box(sx,sy,z+1,sw,sh,high,Shade(Trim,.88f),Stone);
                if(side==0)Sheet(new(sx+.42f,sy+sh+.04f,z+1.29f),V.UnitX*3.38f,V.UnitZ*(high-.78f),Dark,Curtain);
                else Sheet(new(sx+sw+.04f,sy+.42f,z+1.29f),V.UnitY*3.38f,V.UnitZ*(high-.78f),Dark,Curtain);
                Box(sx-.28f,sy-.26f,z+high+.98f,sw+.56f,sh+.52f,.59f,0x919087,Metal);
            }
        }
        if(length>15 && depth>13)
        {
            for(int k=0;k<Math.Max(1,Math.Min(4,(int)(w/24)));k++)
                Chimney(x+dx+length*.09f+k*17.6f,y+dy+depth*.15f,z+height,3.86f+R()*2.2f,2+k%2);
            Skylights(x+dx+.34f*length,y+dy+.51f*depth,z+height+.17f,length*.33f,depth*.26f,
                Math.Max(1,(int)(length/23)));
        }
    }
}
#endif

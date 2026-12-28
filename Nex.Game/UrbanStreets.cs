#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed partial class UrbanSurface
{
    // R distinguishes surface tags from street sections, G is the source palette entry,
    // B carries the projected position of the section's first cell in half-cell units.
    // Eight cells exceed the longest module, including both antialiasing margins.
    internal const byte RouteTag=64;
    const int NarrowU=22,NarrowV=23,CarParkU=24,CarParkV=25,CarParkGate=26;
    const int ZebraU=27,ZebraV=28,Median=30,LocalJunction=42,LocalCorner=48,
        Diagonal=72,DiagonalOther=76,SkewCross=77,SlipRoad=82,DiagonalEdge=83;

    // Phase is also needed for the numbered public-space pieces. All fit
    // inside the same eight-cell period as the larger parking lots.
    const int PublicSpace=108;
    internal static ushort RoadPhase(string family,int index,MapTileEntry tile)
    {
        int n=index+1,sub=tile.SubTileIndex;
        (int shape,int columns)=(family,n) switch
        {
            ("proad",1)=>(1,1),
            ("proad",>=2 and <=9 or 13 or 14)=>(n,3),
            ("proad",10 or 11 or 16 or 17 or 18 or 20)=>(n,4),
            ("proad",19 or 21)=>(n,5),
            ("proadc",13)=>(ZebraU,1),
            ("proadc",14)=>(ZebraV,3),
            ("proadc",>=1 and <=12)=>(Median+n-1,1),
            ("droadj",>=1 and <=5)=>(LocalJunction+n-1,2),
            ("droadj",>=6 and <=10)=>(SkewCross+n-6,3),
            ("droadj",11)=>(SlipRoad,4),
            ("droadc",2 or 3 or 4 or 5 or 8 or 9 or 10 or 14 or 15 or 16 or 18 or 19 or 21 or 22)=>(LocalCorner+n,2),
            ("droadc",6 or 11)=>(LocalCorner+n,3),
            // The transition tiles contain the outside half of the same diagonal.
            // Their source art uses an irregular kerb. Reconstruct the common cross-section
            // in the corner of this single cell so that the adjacent line cannot break.
            ("pavefx",>=1 and <=8)=>(DiagonalEdge+n-1,1),
            ("pavfxb",>=1 and <=8)=>(DiagonalEdge+n+7,1),
            ("pavfxc",>=1 and <=4)=>(DiagonalEdge+n+15,1),
            ("droads",>=1 and <=3)=>(Diagonal+2,4),
            ("droads",5)=>(Diagonal+1,3),
            ("droads",6 or 7)=>(Diagonal,2),
            ("droads",>=34 and <=37)=>(DiagonalOther,4),
            ("droads",38)=>(DiagonalOther,3),
            ("droads",39 or 40)=>(DiagonalOther,2),
            ("droads",>=17 and <=20)=>(NarrowU,4),
            ("droads",21)=>(NarrowU,3),
            ("droads",22)=>(NarrowU,2),
            ("droads",23 or 24)=>(NarrowU,1),
            ("droads",>=50 and <=57)=>(NarrowV,2),
            ("rough",1 or 2)=>(CarParkGate,7),
            ("rough",3)=>(CarParkU,7),
            ("rough",6)=>(CarParkV,4),
            ("baseb",1)=>(PublicSpace+11,6),
            ("rough",4 or 5)=>(PublicSpace+n,7),
            ("rough",7 or 8 or 9 or 10)=>(PublicSpace+n,4),
            _=>(0,1)
        };
        if(shape==0)return 0;
        int sx=tile.X-sub%columns,sy=tile.Y-sub/columns;
        return (ushort)((shape<<8)|((sx*2-tile.Level)&15)|(((sy*2-tile.Level)&15)<<4));
    }

    internal static float SectionPosition(float coordinate,int firstCell)
        =>Wrap(coordinate-15*firstCell-90,240)+105;

    // Each triangular insert joins two different surfaces. Only its tapered road
    // end uses the street cross-section. Resolve the other half before the shared
    // border pass so that a straight lawn is not fringed by 30-pixel sawteeth.
    internal static byte[] TransitionTags(byte[] data,int width,int left,int top)
    {
        byte[]? resolved=null;
        for(int k=0;k<data.Length;k+=4)
        {
            int tag=data[k]-RouteTag-DiagonalEdge;
            if((uint)tag>=20)continue;
            int phase=data[k+2],index=k/4;
            float x=left+index%width+.5f,y=top+index/width+.5f;
            float a=SectionPosition(x*.5f+y,phase&15),b=SectionPosition(y-x*.5f,phase>>4);
            int corner=tag%4;
            bool far=(corner switch{0=>a+b,1=>30-a+b,2=>60-a-b,_=>30+a-b})>=30;
            bool brick=tag is >=8 and <16;
            byte material=far?(byte)(brick?Kind.Brick:Kind.Lawn):
                tag>=16?(byte)Kind.Brick:tag%8>=4?(byte)Kind.Paving:(byte)(RouteTag+DiagonalEdge+corner);
            if(material!=data[k])(resolved??=(byte[])data.Clone())[k]=material;
        }
        return resolved??data;
    }

    static Vector3 ServiceLid(Vector3 bed,float u,float v,float wear,float grain,float aa)
    {
        // The access lid belongs to a district utility grid, never a render chunk.
        float x=Wrap(u-9,48),y=Wrap(v-4,48);
        if(Abs(x)>3.4f||Abs(y)>3.4f)return bed;
        float seed=Hash((int)Floor((u+15)/48),(int)Floor((v+20)/48));
        if(seed<.19f)return bed;
        float r=Sqrt(x*x+y*y);
        float grid=Max(Stripe(Wrap(x+y,.78f),.12f,aa),Stripe(Wrap(x-y,.78f),.12f,aa));
        var metal=new Vector3(65,65,61)+new Vector3(grain+wear*17+grid*21
            +Stripe(r-2.18f,.12f,aa)*48-Stripe(r-2.46f,.13f,aa)*40);
        return Vector3.Lerp(bed,metal,Stripe(r,2.63f,aa));
    }

    static Vector3 Drain(Vector3 c,float transverse,float along,float grain,float aa)
    {
        float x=Wrap(along-18,99);
        if(Abs(x)>4.5f || transverse>3.25f)return c;
        float d=Max(Abs(x)-3.13f,Abs(transverse-1.27f)-1.03f);
        float iron=Stripe(Wrap(x,.82f),.121f,aa);
        var grate=new Vector3(34,35,33)+new Vector3(iron*44+grain+Stripe(d+.09f,.13f,aa)*46);
        return Vector3.Lerp(c,grate,Sat(.5f-d/aa));
    }

    Vector3 Kerb(CivicMaterials mat,Vector3 c,float delta,float along,float u,float v,
        float wear,float grain,float aa,int mip,bool uniform,bool drain,float facing=0)
    {
        if(Port is { } atlas)return HarborKerb(atlas,c,delta,along,u,v,wear,grain,aa,mip,drain,facing);
        if(delta< -4)return c;
        c-=new Vector3(Smooth(-3,0,delta)*21);
        if(drain && delta<.05f)c=Drain(c,-delta,along,grain,aa);
        if(delta< -aa)return c;
        var path=Paving(mat,u,v,wear,1-Smooth(0,4,delta),grain,aa,mip,false);
        float bevel=Stripe(delta-.68f,.655f,aa);
        float cut=Stripe(Wrap(along,6.75f),.078f,aa);
        var stone=new Vector3(153,145,130)+new Vector3(12*wear+grain-42*cut
            +Stripe(delta-.21f,.14f,aa)*21-Stripe(delta-1.31f,.18f,aa)*41);
        path=Vector3.Lerp(path,stone,bevel*.95f);
        if(uniform && Design==UrbanDesign.Garden)
            path=GardenVerge(path,delta+36.75f,along,u,v,grain,wear,aa);
        if(uniform && Design==UrbanDesign.Stone)
            path-=new Vector3(41,39,36)*Stripe(delta-4.65f,.51f,aa);
        return Vector3.Lerp(c,path,Sat(delta/aa+.5f));
    }

    Vector3 CarPark(CivicMaterials mat,int shape,float a,float b,float u,float v,
        float wear,float grain,float aa,int mip)
    {
        if(shape==CarParkV)(a,b)=(b,a);
        var c=Asphalt(mat,u,v,wear,0,grain,aa,mip,true);
        bool gate=shape==CarParkGate;
        float entrance=Abs(a-90);
        float across=gate?Abs(b-60):Abs(Wrap(b,60));
        float row=gate?Min(across,Abs(44-across)):across;
        float divisor=gate?12.6f:13.125f;
        float place=Wrap(a-(gate?14.4f:0),divisor);
        float bay=Smooth(20.6f,19.9f,row)*Stripe(place,.47f,aa);
        float baseLine=Stripe(row-1.25f,.41f,aa);
        float gateZone=gate?Smooth(15.5f,18.1f,entrance):1;
        if(gate && (b<38 || Abs(a-105)>87))baseLine*=gateZone;
        if(gate && b<38)bay*=gateZone;
        float scuff=Noise(u*.37f,v*.29f);
        float paint=Port!=null?OldPaint(u,v,wear,grain,aa,.93f):Sat(.65f+grain*.019f+wear*.31f+scuff*.46f);
        float wheel=Smooth(3.4f,.63f,Abs(Abs(place)-3.95f))*Smooth(21,9,row);
        if(Port is { } atlas)
        {
            float offset=gate?b-60-(across>22?Sign(b-60)*44:0):Wrap(b,60);
            float axis=shape==CarParkV?v:u,other=shape==CarParkV?u:v;
            float mid=Wrap(place+divisor*.5f,divisor);
            int col=(int)Round((axis-mid)*2),line=(int)Round(other-offset)+Sign(offset)*7;
            float usage=Hash(col,line);
            float placeAge=Smooth(-.48f,.17f,usage)*(gate && b<38?gateZone:1);
            c=BayWear(atlas,c,u,v,mid,row,gate?entrance:90,grain,wear,mip,
                placeAge,Hash(line+5,col-17),Hash(col+43,line));
        }
        else c-=new Vector3(wheel*7+Smooth(10,3,row)*Smooth(3.6f,0,Abs(place))*9);
        c=Port!=null ? RecoveredPaint(c,0,Max(bay,baseLine),paint,grain) :
            Vector3.Lerp(c,new Vector3(205,202,190)+new Vector3(grain),paint*Max(bay,baseLine));
        if(gate)
        {
            float boundary=Max(Abs(a-105)-90,Max(b-105,Min(15-b,entrance-15)));
            float line=Stripe(entrance,.48f,aa)*Smooth(16,12,b);
            c=Vector3.Lerp(c,new Vector3(209,164,80),line*paint);
            return Kerb(mat,c,boundary,Abs(a-105)>89?b:a,u,v,wear,grain,aa,mip,false,false);
        }
        return c;
    }


    Vector3 BoulevardIsland(CivicMaterials mat,int n,float a,float b,float u,float v,
        float wear,float grain,float aa,int mip)
    {
        bool crossing=n>=6;
        bool vertical=n%6>=3;
        float x=vertical?b:a,y=(vertical?a:b)-15;
        int end=vertical?2-n%3:n%3;
        float cap=end==0?Max(0,6-x):end==2?Max(0,x-24):0;
        float d=Sqrt(cap*cap+y*y)-4.72f;
        var c=Asphalt(mat,u,v,wear,Smooth(2,0,d),grain,aa,mip,false);
        c-=new Vector3(19*Smooth(3,-1,d));
        if(crossing)
        {
            var walk=Paving(mat,u,v,wear,0,grain,aa,mip,false);
            return Vector3.Lerp(c,walk,Stripe(x-15,8,aa));
        }
        var soil=new Vector3(69,68,48)+new Vector3(wear*33+grain);
        var canopy=Port is { } atlas ? atlas.Leaves.At(u*.6f,v*.6f,mip)*.94f : Leaves(u,v,grain,wear);
        var crown=Vector3.Lerp(canopy,soil,Smooth(2.1f,.19f,Sqrt(y*y+(x-15)*(x-15))));
        crown+=new Vector3(9,6,1);
        var stone=new Vector3(148,143,125)+new Vector3(grain+wear*19-Stripe(Wrap(x,6),.12f,aa)*29);
        c=Vector3.Lerp(c,stone,Sat(.5f-d/aa));
        return Vector3.Lerp(c,crown,Sat(.5f-(d+.87f)/aa));
    }

    // Short-radius bends, diagonal streets and small T junctions use the same paving profile.
    Vector3 LocalStreet(CivicMaterials mat,int shape,float a,float b,float u,float v,
        float wear,float grain,float aa,int mip)
    {
        const float edge=15.12f;
        float d,along,stripe;
        float facing=0;
        float white=0;
        if(shape>=DiagonalEdge)
        {
            int corner=shape-DiagonalEdge;
            d=(corner switch{0=>a+b,1=>30-a+b,2=>60-a-b,_=>30+a-b})*.7071068f;
            along=(corner%2==0?u-v:u+v)*.7071068f;
            stripe=0;
        }
        else if(shape>=SkewCross)
        {
            // Rotate the same local crossing through 45 degrees in world coordinates.
            int n=shape-SkewCross;
            float x=(a+b-90)*.7071068f,y=(b-a)*.7071068f;
            if(n is 1 or 3)(x,y)=(y,x);
            if(n==5){x=b-90;y=(a+b-120)*.7071068f;}
            bool arm=n==4 || (n<2?x>0:x<0);
            along=n==5?u:(n%2==0?u-v:u+v)*.7071068f;
            float p=Max(0,20-Abs(x)),q=Max(0,20-Abs(y));
            d=arm?20-Sqrt(p*p+q*q):Abs(x);
            stripe=Stripe(x,.53f,aa)*Smooth(n==5?17:15,20,Abs(y));
            if(arm)
            {
                stripe=Max(stripe,Stripe(y,.53f,aa)*Smooth(18,21,Abs(x)));
                white=Stripe(Abs(x)-19,.48f,aa)*Smooth(12.6f,11.2f,Abs(y))*.86f;
            }
        }
        else if(shape>=Diagonal)
        {
            bool other=shape==DiagonalOther;
            float centre=other?a-b:a+b-(shape-Diagonal+2)*30;
            d=Abs(centre)*.7071068f;
            along=other?(u+v)*.7071068f:(u-v)*.7071068f;
            facing=Sign(centre)*(other?.655f:.327f);
            stripe=Stripe(d,.53f,aa);
        }
        else if(shape>=LocalCorner)
        {
            int n=shape-LocalCorner;
            if(n is 2 or 5 or 14 or 21)
            {
                float x=n is 2 or 14?60-a:a;
                float y=n is 2 or 5?b:60-b;
                d=Abs(Sqrt(x*x+y*y)-30);
                along=Atan2(x,y)*30;
            }
            else if(n is 8 or 18)
            {
                float x=n==8?90-a:a-30,y=n==8?b-30:90-b;
                d=Abs(Sqrt(x*x+y*y)-42.42641f);
                along=Atan2(y,x)*42.42641f;
            }
            else if(n==11)
            {
                // The top left of the arch is supplied by the adjacent diagonal module.
                float x=a-45;
                d=b>=Abs(x)?Abs(Sqrt(x*x+b*b)-31.819805f):Abs(45-Abs(x)-b)*.7071068f;
                along=Atan2(x,b)*31.819805f;
            }
            else if(n==6)
            {
                float x=a,y=b;
                const float lead=2.05888f;
                float px=x-36,py=y-lead;
                d=py<0?Abs(x-60):py>=-px?Abs(Sqrt(px*px+py*py)-24):Abs(x-y)*.7071068f;
                along=Atan2(py,px)*24;
            }
            else
            {
                float x=n switch{3 or 9=>a,4 or 22=>60-a,10 or 16=>60-b,_=>b};
                float y=n switch{3 or 4=>b,9 or 22=>60-b,15 or 16=>60-a,_=>a};
                // Tangent segment, 45 degree arc, then the diagonal to the far corner.
                const float tangent=20.0589f;
                float px=54-x,py=y-tangent;
                d=py<0?Abs(x-30):py<=px?Abs(Sqrt(px*px+py*py)-24):Abs(x-y)*.7071068f;
                along=y;
            }
            stripe=Stripe(d,.53f,aa);
        }
        else
        {
            int n=shape-LocalJunction+1;
            bool vertical=n is 1 or 3;
            float x=(vertical?a:b)-30,y=(vertical?b:a)-30;
            bool arm=n==5 || (n is 1 or 2?x>0:x<0);
            along=vertical?v:u;
            float p=Max(0,20-Abs(x)),q=Max(0,20-Abs(y));
            d=arm?20-Sqrt(p*p+q*q):Abs(x);
            stripe=Stripe(x,.53f,aa)*Smooth(15,18,Abs(y));
            if(arm)
            {
                stripe=Max(stripe,Stripe(y,.53f,aa)*Smooth(19,22,Abs(x)));
                white=Stripe(Abs(x)-19,.49f,aa)*Smooth(13,12,Abs(y))*.88f;
            }
        }
        if(Port!=null && d>edge+1)
            return Kerb(mat,default,d-edge,along,u,v,wear,grain,aa,mip,false,false,facing);
        var c=Asphalt(mat,u,v,wear,Smooth(edge-4,edge,d),grain,aa,mip,false);
        if(Port is { } surface)
        {
            float pale=Max(white,Stripe(d-edge+2.22f,.26f,aa)*.61f);
            bool arc=shape is >=LocalCorner and <Diagonal;
            if(arc || shape is >=Diagonal and <SkewCross)
                c=WheelPath(surface,c,u,v,along,d,true,arc,.82f,wear,grain,mip);
            if(pale+stripe>0)c=RecoveredPaint(c,stripe,pale,OldPaint(u,v,wear,grain,aa,1),grain);
            return Kerb(mat,c,d-edge,along,u,v,wear,grain,aa,mip,false,false,facing);
        }
        float fade=Sat(.71f+grain*.018f+wear*.27f);
        c=Vector3.Lerp(c,new Vector3(216,171,80)+new Vector3(grain),stripe*fade);
        c=Vector3.Lerp(c,new Vector3(220,217,207)+new Vector3(grain),
            Max(white,Stripe(d-edge+2.11f,.32f,aa)*.68f)*fade);
        return Kerb(mat,c,d-edge,along,u,v,wear,grain,aa,mip,false,false);
    }

    Vector3 Avenue(CivicMaterials mat,int shape,byte phase,float u,float v,float wear,
        float grain,float aa,int mip)
    {
        float a=SectionPosition(u,phase&15),b=SectionPosition(v,phase>>4);
        if(shape>PublicSpace && Port is { } atlas)
            return PublicGround(atlas,shape-PublicSpace,a,b,u,v,wear,grain,aa,mip);
        if(shape>=LocalJunction)return LocalStreet(mat,shape,a,b,u,v,wear,grain,aa,mip);
        if(shape>=Median)return BoulevardIsland(mat,shape-Median,a,b,u,v,wear,grain,aa,mip);
        if(shape is >=CarParkU and <=CarParkGate)return CarPark(mat,shape,a,b,u,v,wear,grain,aa,mip);

        const float boulevard=36.75f,sideStreet=15.12f;
        bool vertical=shape is 2 or 4 or 7 or 9 or 19 or 20 or 21 or NarrowV or ZebraV;
        bool narrow=shape is NarrowU or NarrowV;
        bool bend=shape is 10 or 11 or 13 or 14;
        bool slip=shape is 16 or 19;
        bool mixed=shape is >=16 and <=21;
        bool junction=shape is >=3 and <=9 || mixed;
        float along=vertical?v:u;
        float edge=narrow?sideStreet:boulevard;
        float main=(vertical?a:b)-(narrow?30:slip?vertical?105:45:mixed && shape!=20?75:45);
        float side=slip?(a+b-(vertical?120:150))*.7071068f:(vertical?b:a)-(mixed?60:45);
        float d=Abs(main),t=Abs(side);
        bool hasSide=true;
        float facing=Sign(main)*(vertical?.694f:-.232f);
        if(bend)
        {
            // Four orientations of a 45-unit quarter circle with one 30-unit lead-in.
            float x=shape switch{10=>90-a,11=>a-30,13=>b-30,_=>90-b};
            float y=shape switch{10=>b,11=>90-b,13=>a,_=>90-a};
            float r=Sqrt(Max(x,0)*Max(x,0)+y*y);
            d=Abs(r-45);
            if(x>0)
            {
                float radial=Sign(r-45)/Max(r,.01f);
                facing=radial*(shape switch
                {
                    10=>-.694f*x-.232f*y,11=>.694f*x+.232f*y,
                    13=>-.232f*x+.694f*y,_=>.232f*x-.694f*y
                });
            }
            along=x<0?x:Atan2(x,y)*45;
        }
        else if(junction)
        {
            hasSide=shape switch
            {
                6 or 16 or 20=>main>=0,7 or 8 or 17 or 19=>main<=0,9=>main>=0,_=>true
            };
            if(hasSide)
            {
                float arm=mixed?sideStreet:boulevard;
                const float radius=6.6f;
                float ax=Max(0,arm+radius-t),ay=Max(0,boulevard+radius-d);
                d=boulevard+radius-Sqrt(ax*ax+ay*ay);
                if(ax>0)facing=(ay*facing+ax*Sign(side)*(vertical?-.232f:.694f))/Max(.001f,boulevard+radius-d);
            }
        }
        var port=Port;
        if(port!=null && d>edge+1)
            return Kerb(mat,default,d-edge,along,u,v,wear,grain,aa,mip,!junction,false,facing);
        float gutter=Smooth(edge-5,edge,d);
        var c=Asphalt(mat,u,v,wear,gutter,grain,aa,mip,false);
        float fade=Sat((Design==UrbanDesign.Quay?.72f:.94f)+wear*.25f+grain*.015f);
        float ochre=0,white=0;
        if(!junction || mixed)
        {
            float track=Abs(Wrap(d-(narrow?7.4f:9.12f),narrow?14.9f:18.25f));
            float rut=Smooth(2.65f,.1f,Abs(track-4.2f));
            if(port!=null)c=WheelPath(port,c,u,v,along,d,narrow,bend,
                mixed && hasSide?Smooth(10,26,t):1,wear,grain,mip);
            else c-=new Vector3(rut*(5+wear*5)+4*Smooth(8,0,track));
            float cross=mixed && hasSide?Smooth(17,22,t):1;
            float rim=Stripe(d-edge+2.11f,.32f,aa)*.68f*cross;
            float paintD=mixed?Abs(main):d;
            ochre=narrow?Stripe(d,.55f,aa):Stripe(paintD-.84f,.421f,aa);
            float lane=narrow?0:Stripe(paintD-18.25f,.47f,aa)*Stripe(Wrap(along,15),4.15f,aa);
            white=Max(lane,rim);
            if(shape is ZebraU or ZebraV)
            {
                float x=(vertical?b:a)-15;
                float pass=Stripe(x,6.1f,aa)*Smooth(34,32,d);
                ochre*=1-pass;
                float stripe=Stripe(Wrap(d,5.45f),1.42f,aa)*pass;
                white=Max(white*(1-pass),stripe*Sat(.87f+wear*.54f+grain*.026f));
                white=Max(white,Stripe(Abs(x)-8.5f,.48f,aa)*Smooth(33,31,d)*.89f);
            }
            if(mixed && hasSide && Abs(main)>36)
            {
                float transverse=Stripe(Wrap(side,3.75f),.82f,aa)*Stripe(Abs(main)-40,2.73f,aa);
                white=Max(white,transverse*Smooth(14,13,t));
                ochre=Max(ochre,Stripe(t,.55f,aa)*Smooth(43,45,Abs(main)));
            }
        }
        else
        {
            float transverse=Abs(main);
            bool onSide=transverse>t;
            float x=Max(transverse,t),z=Min(transverse,t);
            if(!onSide || hasSide)
            {
                // The authored crosswalk is in the adjacent proadc section.
                float guide=Stripe(z-18.25f,.42f,aa)*Stripe(Wrap(x,12),2.1f,aa);
                bool approach=vertical?main*side<0:main*side>0;
                float stop=Stripe(x-43.32f,.49f,aa)*Smooth(34.5f,32.5f,z)*(approach?1:0);
                white=Max(.43f*guide,stop*.89f);
            }
            if(shape!=3)
                ochre=Stripe(transverse-.84f,.421f,aa)*.85f;
            if(!hasSide)
                white=Max(white,Stripe(transverse-34.64f,.32f,aa)*.68f);
        }
        if(port!=null)
        {
            if(junction && !mixed)
            {
                float lane=Max(Abs(main),t),dist=Min(Abs(main),t);
                if(!hasSide)dist=Abs(main);
                c=WheelPath(port,c,u,v,along,dist,false,false,hasSide?Smooth(17,39,lane):.91f,wear,grain,mip);
            }
            if(ochre>0 || white>0)
                c=RecoveredPaint(c,ochre,white,OldPaint(u,v,wear,grain,aa,1),grain);
            return Kerb(mat,c,d-edge,along,u,v,wear,grain,aa,mip,!junction,!junction && !bend,facing);
        }
        if(ochre>0)c=Vector3.Lerp(c,new Vector3(227,177,75)+new Vector3(grain*1.7f),ochre*fade);
        if(white>0)c=Vector3.Lerp(c,new Vector3(221,219,207)+new Vector3(grain*1.4f),white*fade);
        return Kerb(mat,c,d-edge,along,u,v,wear,grain,aa,mip,!junction,!junction && !bend);
    }
}
#endif

#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine.Rendering;
using Kind=Nex.App.UrbanSurface.Kind;
using static System.MathF;
namespace Nex.App;

internal sealed partial class CliffSurface
{
    // A raised diagonal TMP occupies the same map cell as a triangular section
    // of water four levels below. The sloped margin depends on projector direction.
    static readonly Shoreline.Point[] rightApron=SlopingWater(true),leftApron=SlopingWater(false);
    internal static Shoreline.Point[] Apron(int slope)=>slope>0?rightApron:leftApron;
    static Shoreline.Point[] SlopingWater(bool right)
    {
        const int n=Shoreline.N;
        var result=new Shoreline.Point[(n+1)*(n+1)];
        for(int j=0;j<=n;j++)
        for(int i=0;i<=n;i++)
        {
            int step=(right?2*j-i:2*i-j)-n;
            float open=Sat(.42f+.41f*step);
            result[j*(n+1)+i]=new Shoreline.Point(open*1.32f-.56f,0,0,255,B(open*255));
        }
        return result;
    }

    // Non-road pixels can store a template base level in the third palette byte
    // through the very same Z test as the colour, including on multi-storey quays.
    internal static byte EncodeMask(CliffTag family,int datum)=>
        (family&CliffTag.Material)==CliffTag.Wall?
        (byte)(128|((family&CliffTag.Bank)!=0?64:0)|((family&CliffTag.Ramp)!=0?32:0)|(datum&31)):(byte)family;
    internal static CliffTag DecodeMask(byte stamp)=>stamp<128?(CliffTag)stamp:
        CliffTag.Wall|((stamp&64)!=0?CliffTag.Bank:0)|((stamp&32)!=0?CliffTag.Ramp:0);

    // Steep 2x3 and 3x2 retaining walls cross two TMP depth planes. Their z-data
    // describes overlap, not a continuous slab. Only repair the transient material
    // mask after the Z test; the map renderer and collision surface are untouched.
    internal static int Slant(string family,int number)=>(family,number) switch
    {
        ("cliff" or "wcliff",3 or 4) or ("cliffa",5) or ("wclifa",10 or 23)=>1,
        ("cliff" or "wcliff",19 or 20) or ("cliffa",10) or ("wclifa",5 or 19)=>-1,
        _=>0
    };
    internal static void AlignSlant(IsoTileSurface mask,int x,int y,int datum,int slant,int top)
    {
        int w=mask.Width,h=mask.Height;
        if(slant<0)x+=30;
        int y0=Math.Max(0,y-15*datum-45),y1=Math.Min(h,y-15*datum+60);
        for(int i=Math.Max(0,x);i<Math.Min(w,x+30);i++)
        {
            int u=slant>0?i-x:29-(i-x);
            int projected=top+y+15+(3*u+1)/2-14;
            for(int j=y0;j<y1;j++)
            {
                int k=j*w+i,stamp=mask.Pixels[4*k+2];
                if(mask.Pixels[4*k]<UrbanSurface.RouteTag && (stamp&159)==(128|datum))mask.ZBuffer[k]=(short)projected;
            }
        }
    }

    internal static void RestoreWalls(IsoTileSurface mask,int top)
    {
        var raw=mask.Pixels;
        for(int k=0;k<mask.Width*mask.Height;k++)
        {
            int stamp=raw[4*k+2];
            // In the natural urban set a few blue mineral pixels are tagged as open sea.
            // Only repair them on the raised solid face, leaving the actual waterline open.
            if(raw[4*k]==(byte)Kind.Open && mask.TileLabels is {} labels &&
                ((CliffTag)labels[k]&CliffTag.Material)==CliffTag.Rock && (labels[k]&(int)CliffTag.Cascade)==0)
            {
                int datum=Datum(labels[k]);
                int above=mask.ZBuffer[k]+14-top-k/mask.Width-15*datum;
                if(((CliffTag)labels[k]&CliffTag.Bank)==0 || above is >0 and <FaceRise)raw[4*k]=(byte)Kind.Rock;
            }
            if(stamp<128 || raw[4*k]>=UrbanSurface.RouteTag || raw[4*k+3]==0)continue;
            int rise=mask.ZBuffer[k]+14-top-k/mask.Width-15*(stamp&31);
            bool ramp=(stamp&32)!=0,bank=(stamp&64)!=0;
            var id=(Kind)raw[4*k];
            if(id==Kind.Coping && rise>=56)continue;
            if(bank && rise<4 && id==Kind.Open)continue;
            if(!ramp)
            {
                if(rise is >0 and <60)id=Kind.Wall;
                else if(id==Kind.Wall || !bank || rise>=56)id=Kind.Paving;
            }
            else if(id!=Kind.Open)
            {
                bool vertical=Upright(mask,k);
                id=vertical && rise>0?Kind.Wall:Kind.Paving;
            }
            raw[4*k]=(byte)id;
        }
    }

    // Back-facing walls only show their coping. Never extrude another facade
    // through the pavement, nor add an outline where two high cells join.
    internal static void Coping(IsoTileSurface mask,byte[] pixels,int left,int f,int pad,CliffKit kit)
    {
        int w=mask.Width,h=mask.Height;
        var raw=mask.Pixels;
        int Distance(int k)
        {
            int plane=mask.ZBuffer[k];
            for(int a=1;a<=9;a++)
            {
                int p=k-a*w;
                if(raw[4*p+3]==0 || mask.ZBuffer[p]+a<plane-7)return a;
            }
            return 10;
        }
        for(int j=pad;j<h-pad;j++)
        for(int i=pad;i<w-pad;i++)
        {
            int k=j*w+i;
            if((Kind)raw[k*4]!=Kind.Coping)continue;
            int gap=Distance(k);
            if(gap>9)continue;
            int l=Distance(k-1),r=Distance(k+1);
            float pitch=Math.Clamp(.5f*(r-l),-1.5f,1.5f);
            float d0=gap-.5f+Math.Clamp((l+r-gap*2)*.25f,-.38f,.38f);
            for(int b=0;b<f;b++)
            for(int a=0;a<f;a++)
            {
                int off=(((j-pad)*f+b)*(w-2*pad)*f+(i-pad)*f+a)*4;
                float u=(a+.5f)/f;
                float x=left+i-pad+u;
                float d=d0+(b+.5f)/f-.5f+pitch*(u-.5f);
                var road=Read(pixels,off);
                var tone=kit.Style switch {
                    'A'=>new Vector3(166,154,132),'B'=>new Vector3(175,166,145),
                    'C'=>new Vector3(87,102,110),_=>new Vector3(118,87,68)
                };
                float joint=Abs(Frac(x/(kit.Style=='A'?15:30)+.5f)-.5f);
                float split=S(.051f,.018f,joint);
                float grain=N(x*.56f,d*.92f,193)*10+N(x*.1f,d*.3f,670)*7;
                float highlight=S(1.2f,.21f,Abs(d-1.45f));
                float face=S(3,4,d)*(1-S(4.6f,5.3f,d));
                var block=(tone+new Vector3(grain))*(1+.21f*highlight-.45f*face-.29f*split-.28f*S(1,0,d));
                if(kit.Style=='C' && joint<.081f && d<3.2f)block=new(211,154,62);
                var c=Mix(road*(1-.22f*kit.Shade*S(8.8f,4.1f,d)),block,S(5.5f,4.7f,d));
                pixels[off]=B(c.X);pixels[off+1]=B(c.Y);pixels[off+2]=B(c.Z);
            }
        }
    }

    // Vertical joints are fixed in the isometric grid. V is reconstructed from
    // the source Z-buffer so the courses wrap around a corner without shearing.
    Vector3 BuiltFace(int k,float x,float y,float du,float dv,float heightAbove,float side,float dist,
        Vector3 floor,CliffTag tag,Vector4 shade,float chips,float grit,float macro,out float opacity)
    {
        float shadow=shade.Z,occlusion=shade.W;
        bool coast=(tag&CliffTag.Bank)!=0;
        float below=S(16,2,heightAbove);
        float z=heightAbove+.5f*side*du-dv+.5f;
        side=Math.Clamp(side,-1,1);
        float lip=60-z,baseY=z;
        float sun=.52f+.32f*side;
        float wet=coast?.82f:.18f;
        float seal=art.Margins*S(-10,.65f,dist+chips*.62f+macro*.32f);
        // Dirt against a foundation respects the current paving and sidewalk.
        floor*=Max(.45f,1-.35f*shadow-.35f*occlusion-seal*(.09f+.19f*below));
        if(dist< -1.8f){opacity=0;return floor;}
        float u=x+.6f+chips*.036f,v=z+.055f*chips;
        float shadeSide=.65f+.39f*sun-.18f*shadow-.13f*occlusion;
        float aa=.54f/f+.08f;
        static float Mirror(float a,float n)=>Abs(Frac(a/n+.5f)-.5f)*n;
        float Strip(float center,float val,float half)=>1-S(half-aa,half+aa,Abs(val-center));
        float Edge(float val,float half)=>1-S(half-aa,half+aa,val);
        float grain=grit*7+chips*6+macro*9;
        float form=castStone==null?grit:wallTex.At(x/80,(y+.6f*v)/85).W;
        float stains=N(x*.21f,y*.017f,674)+.44f*N(x*.46f,y*.072f,639);
        float streak=S(.26f,.78f,stains+chips*.29f);
        float tide=S(15,0,baseY+1.7f*chips+1.2f*macro);
        float floorAO=S(9,0,baseY);
        float edgeWet=tide*wet;
        var gray=new Vector3(146,146,137)+new Vector3(grain+form*16-17*streak);
        var metal=new Vector3(79,87,90)+new Vector3(grain+10*form);
        Vector3 body;
        if(style=='A')
        {
            float row=Floor(v/7.5f);
            float track=u+row*8.4f+N(row,5,307)*3.8f;
            float px=Frac(track/16.8f)*16.8f,py=Frac(v/7.5f)*7.5f;
            float block=N(Floor(track/16.8f),row,238);
            float distance=Min(Min(px,16.8f-px),Min(py,7.5f-py))+.13f*chips;
            float mortar=Edge(distance,.47f);
            float bevel=Strip(.82f,px,.26f)+Strip(6.56f,py,.27f);
            body=new Vector3(153,141,118)+new Vector3(grain+23*block+16*form+15*bevel-17*streak);
            body=Mix(body,new Vector3(59,58,54)+new Vector3(grain),mortar*.86f);
            float brace=Mirror(u,60);
            body=Mix(body,gray*(1+.22f*Strip(2.75f,brace,.48f)),Edge(brace,3.2f));
            body*=1-.23f*Strip(4.2f,brace,.97f);
        }
        else if(style=='B')
        {
            float seam=Mirror(v,15),joint=Mirror(u,30);
            float slab=N(Floor(u/30),Floor(v/15),729);
            body=new Vector3(176,163,140)+new Vector3(grain*.75f+18*form+9*slab-22*streak);
            body*=1-.38f*Edge(joint,.31f)-.29f*Edge(seam,.53f);
            float ledge=Frac(v/15)*15;
            body*=1+.18f*Strip(13.83f,ledge,.61f)-.19f*Strip(11.9f,ledge,1.15f);
            float holes=Max(Mirror(u-3.5f,7.5f),Mirror(v-3.75f,7.5f));
            body*=1-.46f*Edge(holes,.56f);
            float drain=Max(Mirror(u+15,30),.83f*Abs(baseY-7.2f));
            body=Mix(body,metal,Edge(drain,2.24f));
            body*=1-.66f*Edge(drain,1.65f);
        }
        else
        {
            float span=style=='C'?15:30;
            float axis=Frac(u/span)*span;
            float post=Mirror(u,span);
            if(style=='C')
            {
                float seam=Frac(u/3.75f)*3.75f;
                body=metal*new Vector3(.91f,1.03f,1.10f)*
                    (.99f+.16f*Strip(.92f,seam,.38f)-.26f*Strip(2.96f,seam,.53f));
                float band=Mirror(v-3.5f,21);
                body*=1-.39f*Edge(band,2.93f);
                body=Mix(body,gray*.84f,Edge(band,1.36f));
            }
            else
            {
                body=gray*new Vector3(.91f,.89f,.84f);
                body*=1-.29f*Edge(Mirror(v,7.5f),.27f);
                float yy=Frac((v-4)/26)*26,xx=axis*26/span;
                float diag=Min(Abs(yy-xx),Abs(yy+xx-26))*.7071f;
                body*=1-.38f*Edge(diag,2.63f);
                var rust=new Vector3(109,72,50)+new Vector3(grain+17*form);
                body=Mix(body,rust*(.8f+.6f*Strip(1.06f,diag,.28f)),Edge(diag,1.49f));
                float cross=Mirror(v-4,26);
                body=Mix(body,metal,Edge(cross,1.68f));
            }
            float pillar=Frac((u+span*.5f)/span)*span-span*.5f;
            body*=1-.52f*Strip(3.24f,pillar,1.71f);
            body=Mix(body,metal*(.88f+.40f*Strip(-1.79f,pillar,.5f)-.35f*Strip(1.67f,pillar,.41f)),Edge(post,2.4f));
            float rivet=Max(post,Mirror(v-2.1f,8.5f));
            body=Mix(body,new Vector3(182,176,156),Edge(rivet,.56f));
            if(style=='C')
            {
                float mark=Edge(post,1.82f)*Strip(11.5f,lip,3.27f);
                body=Mix(body,Frac((u+v)/5)<.51f?new(211,149,55):new(46,49,48),mark*.91f);
            }
        }
        float cap=Max(S(6,4.9f,lip),S(1.48f,0,dist)*(1-below));
        body*=1-.33f*Strip(7.4f,lip,1.45f);
        var concrete=gray*(1.04f+.22f*Strip(1.86f,lip,.77f)-.47f*Strip(4.79f,lip,.65f));
        concrete*=1-.32f*Edge(Mirror(x,15),.43f);
        body=Mix(body,concrete,cap);
        body=Mix(body,gray*.69f,Edge(baseY,3.95f));
        body*=shadeSide*(1-.26f*floorAO-.34f*edgeWet);
        float patina=wet*Sat(tide*(.56f+.46f*macro+.39f*chips+.33f*grit));
        body=Mix(body,body*new Vector3(.58f,.85f,.57f)+new Vector3(6,10,7),patina);
        body+=new Vector3(4,7,10)*(1-sun);
        opacity=S(-.88f,.47f,dist+.04f*grit);
        return Mix(floor,body,opacity);
    }
}
#endif

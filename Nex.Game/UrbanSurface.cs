#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
using static Nex.App.CivicMaterials.Finish;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.App;

// Render a material ID and the original palette index through the normal TMP depth test.
// Water pixels leave the shoreline / ocean renderer visible through this pass.
internal sealed partial class UrbanSurface(Palette source, bool modern,TemperateHd? parks=null,CliffKit? cliffs=null)
{
    internal enum Kind : byte { Open, Detail, Paving, Brick, Lawn, Scrub, Soil, Sand, Road, Lot, Wall, Field, Pool, Slope, Dirt, Rubble, Span, Rock, Falls, Coping, GrassRamp, Beach, Strand, Bank }
    private readonly Dictionary<(string,int,ushort,int),Palette> masks=new();
    public Palette Mask(string family,int index,ushort route=0,int datum=0)
    {
        bool harbor=Port!=null;
        if(!harbor && route>>8>PublicSpace)route=0;
        if(masks.TryGetValue((family,index,route,datum),out var mask))return mask;
        var colors=new (byte,byte,byte)[256];
        var face=cliffs?.Family(family)??CliffTag.Skip;
        for(int i=0;i<256;i++)
        {
            var (r,g,b)=source.GetColor(i);
            byte tag=route==0?(byte)Identify(family,index+1,modern,r,g,b):(byte)(RouteTag+(route>>8));
            if(harbor && family=="shore" && route==0)tag=(byte)Kind.Strand;
            if(harbor && modern && route==0)
            {
                // The brown dry tufts and pebbles in a natural ramp are part of
                // the same incline. Only slpex carries the paved city ramp.
                if(family is "slope" or "rmpfx")tag=(byte)Kind.GrassRamp;
                if(family is "sandy" or "dlat")tag=(byte)Kind.Scrub;
                if(family is "green" or "glat")tag=(byte)Kind.Beach;
            }
            if(face==CliffTag.Wall && tag!=(byte)Kind.Open &&
                (family=="cliff" && index>=22 || family=="cliffc" && index>0))tag=(byte)Kind.Coping;
            // Route pixels own the phase byte even when they intersect a quay.
            colors[i]=(tag,(byte)i,route!=0?(byte)route:CliffSurface.EncodeMask(face,datum));
        }
        return masks[(family,index,route,datum)]=source.Remap(0,colors);
    }

    internal static Kind Identify(string name,int num,bool ubn,int r,int g,int b)
    {
        bool green=g>b+27 && g>=r-10;
        bool rust=r>g+29 && r>b+45;
        bool blue=b>r+12 && b>=g;
        switch(name)
        {
            case "water": case "shore": return Kind.Open;
            case "clear":return ubn?Kind.Lawn:Kind.Paving;
            case "clerx":return Kind.Paving;
            case "green": case "glat":return ubn ? (r>g+22?Kind.Sand:Kind.Lawn):g>b+32 && r<g+15?Kind.Lawn:Kind.Paving;
            case "ruff":case "clat":return ubn ? Kind.Scrub:Kind.Soil;
            case "sandy":case "dlat":return ubn ? (r>g+9?Kind.Soil:Kind.Scrub):Kind.Paving;
            case "plat":return r>g+22 || g<123 ? Kind.Brick : Kind.Paving;
            case "pvclr":return Kind.Brick;
            case "pave":return Kind.Paving;
            case "rough":
                if(num==7)return Kind.Field;
                if(num==8)return Kind.Pool;
                if(num is 4 or 5 or 9 or 10)return r>g+21 || g<122 ? Kind.Brick:Kind.Paving;
                return Kind.Lot;
            case "slope":case "rmpfx":case "slpex":case "mslpx":return ubn && green?Kind.Scrub:Kind.Slope;
            case "droads" when num is 4 or 14 or 15 or 16 or 27 or 31 or 32 or 33 or 47 or 48 or 49 or 64 or 65 or 66:
                return Kind.Dirt;
            case "proad" when num is 12 or 15:return Kind.Rock;
            case "droads":case "droadj":case "droadc":case "drslpe":
            case "proad":case "proadc":case "p_end":case "prslpe":
                return green && (g>r+4 || r<g+20 && g>b+52) && (g>87 || name=="proadc") ? Kind.Lawn:Kind.Road;
            case "pavefx":case "grfix":case "rbfix":case "gbfix":case "pavfxb":case "pavfxc":
                return green?Kind.Lawn:rust?Kind.Brick:g<95?Kind.Road:Kind.Paving;
            case "cliff":case "cliffa":case "cliffc":case "ramp":case "dcliff":
            case "wcliff":case "wclifa":case "wclifb":case "wclifc":
            case "pshore":case "pshora":case "breakr":
                return blue?Kind.Open:g>150 && r-b<55?Kind.Paving:Kind.Wall;
            case "cliffx":case "wclifx":case "rampx":case "mclifx":case "mwclfx":case "mramx":
                return green && g>r ? Kind.Scrub:blue?Kind.Open:Kind.Rock;
            case "w-a-":case "w-b-":case "w-c-":case "w-d-":return Kind.Falls;
            case "ovrps":case "ovrpsb":case "wbrdge":case "tunnel":case "tunnex":case "dtunn":
            case "baracd":case "libbas":case "wash":return blue && b>g+12 ? Kind.Open:Kind.Span;
            case "warub":case "warubb":case "chig":case "euro":case "house":case "miami":
            case "newy":case "paris":case "russ":case "stl":case "texs":case "stdmrb":return Kind.Rubble;
            case "baseb":return Kind.Field;
            default:return Kind.Detail;
        }
    }

    // Encode dry distance in the unused route byte of an inland shore. Run
    // after the ordinary TMP depth test, once per cached terrain chunk. No
    // street, quay, span, other height, or water pixel is reclassified here.
    internal static void ParkBank(IsoTileSurface mask,int sx,int sy,int level,Shoreline.Point[]? bank)
    {
        int z=level*15;
        sy-=z;
        for(int y=Math.Max(0,sy);y<Math.Min(mask.Height,sy+30);y++)
        for(int x=Math.Max(0,sx);x<Math.Min(mask.Width,sx+60);x++)
        {
            int k=y*mask.Width+x;
            if(mask.HeightBuffer[k]!=z)continue;
            // TMP rows contain 4,8,...,60,56,...,4,0 pixels. The centre
            // of the footprint is y+1. Half-centres leave a dotted border.
            float dx=(x+.5f-sx-30)/60,dy=(y+1f-sy)/30;
            float a=dy+dx,b=dy-dx;
            if(a<0 || b<0 || a>=1 || b>=1) continue;
            if(bank==null)
            {
                // The outer grass transition can contain the same yellow
                // shoreline palette. Restore the park material on that part only.
                if((Kind)mask.Pixels[4*k] is Kind.Sand or Kind.Beach)
                    mask.Pixels[4*k]=(byte)Kind.Lawn;
                continue;
            }
            // Harbor03 marks coastal pixels for sand dune blending. A pond has
            // a grass margin, including the channel side of a clipped tile.
            if(mask.Pixels[4*k]==(byte)Kind.Strand)mask.Pixels[4*k]=(byte)Kind.Open;
            if(mask.Pixels[4*k]!=(byte)Kind.Open) continue;
            float d=Shoreline.Sample(bank,a,b).Distance;
            if(d>=.05f)continue;
            mask.Pixels[4*k]=(byte)Kind.Bank;
            mask.Pixels[4*k+2]=Byte(4-145*d);
        }
    }

    internal const int Pad=10;
    static float Sat(float t)=>Math.Clamp(t,0f,1f);
    static float Frac(float t)=>t-MathF.Floor(t);
    static float Edge(float t)=>MathF.Abs(Frac(t+.5f)-.5f);
    static float Hash(int x,int y)
    {
        uint h=unchecked((uint)x*0x9e3779b9u+(uint)y*0x85ebca6bu);
        h=(h^(h>>16))*0x7feb352du;
        h=(h^(h>>15))*0x846ca68bu;
        return ((h^(h>>16))&65535)*(1f/65535)-.5f;
    }
    static float Noise(float x,float y)
    {
        int i=(int)MathF.Floor(x),j=(int)MathF.Floor(y);
        float u=x-i,v=y-j;
        u*=u*(3-2*u);v*=v*(3-2*v);
        return float.Lerp(float.Lerp(Hash(i,j),Hash(i+1,j),u),float.Lerp(Hash(i,j+1),Hash(i+1,j+1),u),v);
    }
    static byte Byte(float x)=>(byte)Math.Clamp((int)(x+.5f),0,255);


    static float Smooth(float low,float high,float t)
    {
        float a=Sat((t-low)/(high-low));
        return a*a*(3-2*a);
    }
    static float Stripe(float distance,float radius,float aa)=>Sat(.5f+(radius-Abs(distance))/aa);
    static float Wrap(float x,float width)=>x-width*Floor(x/width+.5f);
    static Vector3 Neutral(Vector3 rgb,float saturation)
        =>Vector3.Lerp(new Vector3(rgb.X*.26f+rgb.Y*.61f+rgb.Z*.13f),rgb,saturation);

    // Pavements use true plan coordinates. Grouped repairs vary more than adjoining slabs,
    // and the joint is a narrow weathered recess rather than a dark outline.
    Vector3 Paving(CivicMaterials mat,float u,float v,float wear,float grime,float grain,
        float aa,int mip,bool brick)
    {
        if(Port is { } atlas)return HarborPaving(atlas,u,v,wear,grime,grain,aa,mip,brick);
        float patch=Noise(u*.024f,v*.029f);
        float twist=Noise(v*.062f,u*.043f)*.84f;
        if(Design!=UrbanDesign.Original)
            return Promenade(mat,u,v,wear,grime,grain,aa,mip,brick,patch,twist);
        if(brick)
        {
            var block=mat.Read(Pavers,(u+.19f*twist)/54,(v+.16f*patch)/54,mip+1,new(146,111,89));
            var c=Vector3.Lerp(block,new Vector3(146,120,103),.2f);
            float patina=Smooth(.045f,.48f,wear+patch*.45f);
            c=Neutral(c,.84f-patina*.37f);
            c+=new Vector3(2+wear*29+patch*10+grain-grime*19);
            float joint=Max(Stripe(Wrap(u,90),.25f,aa),Stripe(Wrap(v,90),.25f,aa));
            return c-new Vector3(joint*13);
        }
        var stone=mat.Read(Concrete,(u+.7f*twist)/114+.205f,(v+patch*.8f)/114,mip,new(168,161,149));
        float a=u*.10416667f,b=v*.10416667f;
        int i=(int)Floor(a),j=(int)Floor(b);
        float edge=Min(Edge(a),Edge(b))*9.6f;
        float division=Min(Abs(Wrap(u,48)),Abs(Wrap(v,48)));
        float inset=.083f+.10f*Sat(1.5f*patch+.2f)+.10f*Smooth(.64f,.13f,division);
        float seam=Stripe(edge,inset,aa);
        float lip=Stripe(edge-.27f,.135f,aa);
        float cinder=Hash(i,j),year=Hash((int)Floor(a/5),(int)Floor(b/5));
        float old=Smooth(.05f,.50f,year+patch*.62f);
        var baseColor=stone*.91f+new Vector3(2,5,7);
        float s=year*13+cinder*9+wear*31+patch*19+grain-grime*23;
        baseColor+=new Vector3(s-seam*(37+32*old)+lip*9);
        baseColor+=new Vector3(2,-.5f,-5)*old;
        // Small cast-iron service lids are tied to a slab, never to a chunk.
        if(cinder>.478f && year<.32f)
        {
            float x=(Frac(a)-.54f)*9.6f,y=(Frac(b)-.56f)*9.6f;
            float rad=Sqrt(x*x+y*y);
            if(rad<2.7f)
            {
                float rib=Stripe(Wrap(x-y,.65f),.12f,aa);
                var metal=new Vector3(81,77,68)+new Vector3(grain+rib*19+wear*25
                    +Stripe(rad-1.73f,.14f,aa)*56-Stripe(rad-1.97f,.13f,aa)*45);
                baseColor=Vector3.Lerp(baseColor,metal,Stripe(rad,2.1f,aa));
            }
        }
        return baseColor;
    }

    Vector3 Asphalt(CivicMaterials mat,float u,float v,float wear,float dust,float grain,
        float aa,int mip,bool lot)
    {
        if(Port is { } atlas)return HarborAsphalt(atlas,u,v,wear,dust,grain,aa,mip,lot);
        float fault=Noise(u*.059f,v*.066f);
        float aging=Noise(u*.012f+12,v*.011f-10);
        float x=(u+.55f*fault)/158,y=(v+.85f*fault)/158;
        var stone=mat.Read(AsphaltFinish,x+.3f,y+.61f,mip,new(96,94,94));
        var oil=mat.Read(Felt,(v+.38f*u)*.0041f,(u-.38f*v)*.0041f,mip,new(102,101,97));
        var c=stone*.53f+oil*.21f+new Vector3(1,3,5);
        float crack=Sat(1-Abs(fault)*59)*Smooth(-.09f,.24f,aging-wear*.42f);
        float stain=Smooth(-.14f,-.44f,wear+aging*.53f);
        float charcoal=aging*24+wear*22+grain*.76f-crack*19-stain*11+(lot?2:0);
        // Saw-cut trench patches with oily seams and offset aggregates.
        float row=Floor(v/59),col=Floor(u/98);
        float k=Hash((int)row,(int)col);
        if(k>.15f)
        {
            float s=Abs((u-col*98)-55+12*k)-7-18*k+fault*.6f;
            float t=Abs((v-row*59)-22-18*k)-2.9f-5*k+fault*.43f;
            float dist=Max(s,t);
            charcoal+=Smooth(.36f,-.42f,dist)*(k>.37f?-10:8)-Stripe(dist,.27f,aa)*15;
        }
        c+=new Vector3(charcoal)+new Vector3(13,11,6)*dust;
        if(Design==UrbanDesign.Original)return c;
        var blacktop=mat.Read(Blacktop,x*.79f+.06f,y*.82f,mip,new(64,65,65));
        return Design switch
        {
            UrbanDesign.Stone=>Vector3.Lerp(c,blacktop,.79f)+new Vector3(6,9,11)+new Vector3(aging*13+wear*9),
            UrbanDesign.Quay=>c*new Vector3(.77f,.75f,.72f)+new Vector3(3+grain*.13f+aging*13+wear*10),
            UrbanDesign.Shower=>Wet(Vector3.Lerp(c,blacktop,.31f)*new Vector3(.55f,.64f,.75f),u,v,wear,dust,grain,true),
            _=>Vector3.Lerp(c,blacktop,.59f)*new Vector3(.87f,.97f,1.01f)+new Vector3(5+grain*.17f+wear*9)
        };
    }
    const CivicMaterials.Finish AsphaltFinish=CivicMaterials.Finish.Asphalt;

    Vector3 RoadDetail(CivicMaterials mat,Vector3 src,Vector3 avg,float u,float v,float wear,
        float grain,float aa,int mip,bool lot)
    {
        float light=src.Y,mean=avg.Y;
        float amber=Sat((Min(src.X,src.Y)-src.Z-18)*.041f)*Sat((light-65)*.032f)*Sat((src.X-src.Y+2)*.15f);
        float white=Smooth(92,190,light);
        float stone=Smooth(89,lot?150:142,mean-amber*11);
        var c=Asphalt(mat,u,v,wear,stone,grain,aa,mip,lot);
        if(lot)
        {
            white=Max(white,Smooth(74,124,light)*Smooth(109,78,mean));
            stone=Smooth(108,151,mean);
        }
        c+=new Vector3((Min(86,light)-62)*.24f);
        float fade=Port!=null ? OldPaint(u,v,wear,grain,aa,1) : Sat(.94f+grain*.018f+wear*.18f);
        c=Vector3.Lerp(c,new Vector3(225,221,209)+new Vector3(grain),white*fade);
        c=Vector3.Lerp(c,new Vector3(227,177,75)+new Vector3(grain),amber*fade);
        if(stone>0)
        {
            var sidewalk=Paving(mat,u,v,wear,1-stone,grain,aa,mip,false);
            float lip=Sat((light-177)*.034f)*Smooth(176,115,mean);
            c=Vector3.Lerp(c,sidewalk+new Vector3((light-169)*.17f+lip*27),stone);
            c-=new Vector3(stone*(1-stone)*69);
            if(!lot && Design==UrbanDesign.Garden && stone>.46f)
                c=Vector3.Lerp(c,Leaves(u,v,grain,wear),Smooth(119,163,mean)*Smooth(151,181,light)*.96f);

        }
        return c;
    }

    Vector3 Commons(TemperateHd.ParkSampler bank,Kind id,int x,int y,float u,float v,
        Vector3 local,Vector3 src,float wear,float edge,float grain,float aa)
    {
        float patch=(u+v)*.00291f+(u-v)*.00172f+wear*.72f;
        if(id is Kind.Soil or Kind.Sand)
        {
            var baseSoil=bank.At(id==Kind.Sand?3:2,x,y,patch,id==Kind.Sand?new(189,161,119):new(125,101,72));
            var grit=bank.At(5,x,y,patch,new(118,112,93));
            return Vector3.Lerp(baseSoil,grit,.12f+Smooth(.12f,.45f,wear)*.28f)+new Vector3(grain+wear*23-edge*20);
        }
        float aridity=Noise(u/137+8,v/149-4)*.92f+wear*.72f;
        var meadow=bank.At(0,x,y,patch,new(89,99,58));
        var tall=bank.At(1,x,y,patch,new(68,85,48));
        var green=Vector3.Lerp(meadow,tall,Sat(.23f-aridity+(id==Kind.Scrub?.39f:0)));
        float footpath=Smooth(.15f,.52f,aridity+.005f*grain)*.48f;
        float dry=Sat(footpath+.16f*edge+Smooth(.22f,.48f,wear+edge*.35f)*edge*.39f);
        if(id==Kind.Dirt)dry=Max(dry,Sat((local.X-local.Y+14)*.031f));
        if(dry>.02f)
        {
            var soil=bank.At(id==Kind.Dirt?4:2,x,y,patch,new(142,112,85));
            green=Vector3.Lerp(green,soil,dry);
        }
        if(id==Kind.Field)
        {
            green=Vector3.Lerp(green,new(90,110,60),.32f);
            green+=new Vector3(((int)Floor(u/21)&1)*5);
            float paint=Smooth(92,175,src.Z)*Smooth(15,65,src.Y-100);
            green=Vector3.Lerp(green,src*.86f+new Vector3(6,5,4),paint);
            if(src.Y-src.X<3 && src.Z<100)green=Vector3.Lerp(green,src,.47f);
        }
        green+=new Vector3(3,3,1)+new Vector3(grain*.86f+wear*15-edge*18);
        if(id is Kind.Lawn or Kind.Scrub or Kind.Field)
        {
            float lawn=Noise(u/88,v/92);
            var grass=Vector3.Lerp(meadow,tall,.43f)+new Vector3(grain+wear*17);
            switch(Design)
            {
                case UrbanDesign.Stone:
                    green=Vector3.Lerp(green,grass,.66f)*new Vector3(1.02f,1.23f,1.05f)
                        +new Vector3(10,11,8)+new Vector3(Stripe(Wrap(u+v*.12f,32),7.9f,aa*2)*6);break;
                case UrbanDesign.Quay:
                    green=Vector3.Lerp(green,grass,.23f)*new Vector3(1.04f,1.02f,.98f)
                        +new Vector3(17,9,1)*Smooth(-.22f,.3f,lawn+wear*.71f);break;
                case UrbanDesign.Shower:
                    green=Vector3.Lerp(green,grass,.74f)*new Vector3(.68f,.94f,.89f)+new Vector3(0,5,7);break;
                case UrbanDesign.Garden:
                    green=Vector3.Lerp(green,grass,.78f)*new Vector3(.94f,1.35f,1.09f)+new Vector3(4,7,1);
                    if(id!=Kind.Field)
                    {
                        float detailed=Smooth(.18f,.41f,lawn+.7f*wear+edge*.47f);
                        green=Vector3.Lerp(green,Leaves(u,v,grain,wear),detailed*.89f);
                    }
                    break;
            }
        }
        return green;
    }

    Vector3 Structure(CivicMaterials mat,TemperateHd.ParkSampler bank,Kind id,int x,int y,
        Vector3 src,Vector3 mean,float u,float v,float wear,float grain,float aa,int mip)
    {
        var stone=mat.Read(Concrete,u*.011f+.73f,v*.011f,mip,new(166,159,151));
        var aggregate=bank.At(5,x,y,wear,new(118,112,93));
        var l=src.Y;
        var grey=src.X*.26f+l*.61f+src.Z*.13f;
        var detail=src-mean;
        var wall=mat.Read(Stucco,(u-v)*.012f,(u+v)*.0079f,mip,new(164,151,134));
        switch(id)
        {
            case Kind.Slope:
            {
                var ramp=Paving(mat,u,v,wear,0,grain,aa,mip,false);
                return ramp*Sat((mean.Y+27)/194f)+new Vector3(detail.Y*.38f+Max(0,mean.Y-167)*.63f);
            }
            case Kind.Wall:
            {
                var c=Vector3.Lerp(stone,wall,.65f);
                c=c*(.13f+.00427f*mean.Y)+new Vector3(detail.Y*.67f);
                return Vector3.Lerp(c,Neutral(src,.56f),.24f)+new Vector3(1,4,7)+new Vector3(grain*.72f+wear*17);
            }
            case Kind.Rock:
                return Neutral(src,.44f)*new Vector3(.62f,.58f,.55f)
                    +aggregate*.33f+new Vector3(grain+wear*14)+detail*.17f;
            case Kind.Rubble:
            {
                var broken=mat.Read(Brick,u*.034f,v*.034f,mip+1,new(121,79,60));
                var c=Vector3.Lerp(aggregate,broken,Smooth(4,37,src.X-l)*.61f);
                return Neutral(src,.64f)*.68f+c*(.14f+mean.Y*.0016f)+detail*.084f+new Vector3(grain+wear*19);
            }
            case Kind.Pool:
            {
                if(src.Z>src.X+11 && src.Y>src.X+12)
                {
                    float ripples=Noise(u*.26f+wear*.65f,v*.67f)*.63f+Noise(u*.13f,v*.28f)*.71f;
                    float spec=Smooth(.21f,.51f,ripples);
                    var c=src*new Vector3(.48f,.88f,.97f)+new Vector3(7,4,9);
                    return c+new Vector3(grain*.48f+wear*15+spec*29+ripples*22);
                }
                return Vector3.Lerp(Neutral(src,.72f),stone,.36f)+new Vector3(grain);
            }
            case Kind.Falls:return Neutral(src,.65f)*.95f+new Vector3(grain+wear*9);
            case Kind.Span:
            {
                var painted=Neutral(src,.63f)*.76f+wall*(.00125f*grey)+new Vector3(grain*.7f+wear*13);
                return painted+new Vector3(2,4,6);
            }
            default:return Neutral(src,.78f)*.91f+new Vector3(grain*.63f+wear*11+3);
        }
    }

    public byte[] Render(IsoTileSurface mask,int left,int top,int factor,GraphicsQuality quality,byte[]? output=null,int pad=Pad,byte[]? faces=null)
    {
        int w=mask.Width,h=mask.Height,width=w-2*pad,height=h-2*pad;
        var pixels=output??new byte[width*height*factor*factor*4];
        if(cliffs?.Lunar==true)
        {
            Array.Clear(pixels);
            CliffSurface.Special(mask,pixels,left,top,factor,pad,source,cliffs,faces);
            return pixels;
        }
        if(pad==CliffKit.Border && cliffs?.City==true)CliffSurface.RestoreWalls(mask,top-pad);
        var raw=TransitionTags(mask.Pixels,w,left-pad,top-pad);
        var table=source.RgbaTable;
        var mat=CivicMaterials.Shared;
        var park=new TemperateHd.ParkSampler(parks,factor);
        float step=1f/factor;
        bool fine=quality.FieldDetail;
        int mip=factor==1?2:factor==2?1:0;
        Vector3 Read(int k)
        {
            int c=4*raw[4*k+1];
            return new(table[c],table[c+1],table[c+2]);
        }
        Kind Initial(int k)=>raw[4*k]>=RouteTag?Kind.Road:
            (Kind)raw[4*k]==Kind.Strand?Kind.Open:(Kind)raw[4*k]==Kind.Coping?Kind.Paving:(Kind)raw[4*k];
        // Remove isolated palette outliers while leaving coastline and object silhouettes intact.
        var types=new Kind[w*h];
        for(int k=0;k<types.Length;k++)types[k]=Initial(k);
        for(int k=w+1;k<types.Length-w-1;k++)
        {
            var a=Initial(k);
            if(a is not (Kind.Wall or Kind.Road or Kind.Brick or Kind.Lawn or Kind.Paving or Kind.Rock or Kind.Scrub))continue;
            if(raw[4*k]>=RouteTag)continue;
            int p=0,b=0,g=0,r=0,m=0,s=0,q=0;
            for(int y=-w;y<=w;y+=w)for(int x=-1;x<=1;x++)
            {
                switch(Initial(k+x+y))
                {
                    case Kind.Paving:p++;break;
                    case Kind.Brick:b++;break;
                    case Kind.Lawn:g++;break;
                    case Kind.Road:r++;break;
                    case Kind.Wall:m++;break;
                    case Kind.Scrub:s++;break;
                    case Kind.Rock:q++;break;
                }
            }
            types[k]=p>=6?Kind.Paving:b>=6?Kind.Brick:g>=6?Kind.Lawn:r>=6?Kind.Road:
                m>=5?Kind.Wall:s>=6?Kind.Scrub:q>=5?Kind.Rock:a;
        }
        var harbor=Port;
        bool shore=false;
        if(harbor!=null)
        {
            for(int k=0;k<types.Length;k++)
            {
                shore|=raw[4*k]==(byte)Kind.Strand;
                int site=raw[4*k]-RouteTag-PublicSpace;
                if(site>0)types[k]=SquareEdge(site,raw[4*k+2],left-pad+k%w+.5f,top-pad+k/w+.5f);
            }
        }
        var beach=shore?BeachDistance(raw,w):null;
        var land=harbor!=null ? LandWeights(types,raw,table,w) : null;
        var borders=Design==UrbanDesign.Quay?Edges(types,raw,w):null;
        for(int j=0;j<height;j++)
        for(int i=0;i<width;i++)
        {
            int k=(j+pad)*w+i+pad;
            var id=types[k];
            int route=Math.Max(0,raw[k*4]-RouteTag);
            int sx=left+i,sy=top+j;
            var center=Read(k);
            var l=Read(k-1);var r=Read(k+1);var t=Read(k-w);var b=Read(k+w);
            Vector3 avg=(center*4+l+r+t+b+Read(k-2)+Read(k+2)+Read(k-w-1)+Read(k+w+1)+Read(k-w+1)+Read(k+w-1))*(1f/14);
            if(route==0 && id==Kind.Road && avg.Y>147 && avg.X-avg.Z>8 && avg.X-avg.Y<23)id=Kind.Paving;
            if(id==Kind.Wall && avg.Y>166 && avg.X-avg.Z<48)id=Kind.Paving;
            float wear=Noise(sx/94f,sy/49f)*.88f+Noise(sx/33f,sy/18f)*.58f+Noise(sx/10f,sy/5f)*.29f;
            float edge=0;float grassEdge=0;
            if(id is Kind.Paving or Kind.Lawn or Kind.Scrub or Kind.Brick or Kind.Soil or Kind.Sand)
            {
                bool Diff(int p)=>types[p]!=id && raw[4*p]<RouteTag &&
                    (harbor==null || !Natural(id) || !Natural(types[p]));
                if(Diff(k-2)||Diff(k-w))edge+=.40f;
                if(Diff(k+2)||Diff(k+w))edge+=.24f;
                if(Diff(k-5)||Diff(k-2*w)||Diff(k+5)||Diff(k+2*w))edge+=.21f;
                if(Diff(k-8)||Diff(k-4*w)||Diff(k+8)||Diff(k+4*w))edge+=.15f;
            }
            if(id is Kind.Paving or Kind.Brick && (Design==UrbanDesign.Garden ||
                harbor!=null && route==0 && borders![k]<Reach))
            {
                bool Turf(int p)=>types[p] is Kind.Lawn or Kind.Scrub || harbor!=null &&
                    types[p] is Kind.GrassRamp or Kind.Dirt or Kind.Soil;
                if(Turf(k-8)||Turf(k+8)||Turf(k-4*w)||Turf(k+4*w))grassEdge=.33f;
                if(Turf(k-4)||Turf(k+4)||Turf(k-2*w)||Turf(k+2*w))grassEdge=.68f;
                if(Turf(k-2)||Turf(k+2)||Turf(k-w)||Turf(k+w))grassEdge=1;
            }
            float verge=Reach,normalX=0,normalY=0;
            bool cut=false;
            if(borders!=null && route==0 && borders[k]<Reach &&
                (id is Kind.Paving or Kind.Brick or Kind.Lawn or Kind.Scrub || harbor!=null && Natural(id)))
            {
                float Signed(int p)=>types[p]==id?borders[p]:-borders[k];
                float west=Signed(k-1),east=Signed(k+1),north=Signed(k-w),south=Signed(k+w);
                verge=(4*borders[k]+west+east+north+south)*.125f;
                normalX=(east-west)*.5f;normalY=(south-north)*.5f;
                if(harbor!=null && borders[k]<2.2f)
                    cut=CutLine(types,k,w,id,ref verge,ref normalX,ref normalY);
            }
            bool fringe=beach!=null && beach[k]<6 && route==0 && Natural(id);
            bool road=route==0 && id is Kind.Road or Kind.Lot;
            float a1=0,a2=0;
            if(road)
            {
                var nw=Read(k-2-w);var se=Read(k+2+w);var sw=Read(k-2+w);var ne=Read(k+2-w);
                a1=Abs(nw.Y-center.Y)+Abs(se.Y-center.Y);
                a2=Abs(sw.Y-center.Y)+Abs(ne.Y-center.Y);
                if(center.Y>115 && avg.Y<140)
                {
                    var tangent=(a1<a2?nw+se:sw+ne)*.5f;
                    center=Vector3.Lerp(center,tangent.Y<90?avg:tangent,tangent.Y<90?.61f:.28f);
                }
            }
            for(int a=0;a<factor;a++)
            for(int d=0;d<factor;d++)
            {
                int q=4*((j*factor+a)*width*factor+i*factor+d);
                if(id==Kind.Open){pixels[q]=pixels[q+1]=pixels[q+2]=pixels[q+3]=0;continue;}
                int X=sx*factor+d,Y=sy*factor+a;
                float dx=(d+.5f)*step-.5f,dy=(a+.5f)*step-.5f;
                float x=sx+dx+.5f,y=sy+dy+.5f;
                float u=x*.5f+y,v=y-x*.5f;
                float grain=Hash(X,Y)*(fine?13.4f:9)+Noise(x*.67f,y*1.23f)*9;
                var original=Vector3.Lerp(Vector3.Lerp(center,dx<0?l:r,Abs(dx)),dy<0?t:b,Abs(dy)*.78f);
                if(road && factor>1)
                {
                    float off=dy+(a1<a2?-.5f:.5f)*dx;
                    var smooth=Vector3.Lerp(center,off<0?t:b,Abs(off));
                    original=Vector3.Lerp(original,smooth,Sat((Abs(a1-a2)-10)*.02f));
                }
                var local=Vector3.Lerp(avg,original,.26f);
                Vector3 c;
                if(route!=0)c=Avenue(mat,route,raw[k*4+2],u,v,wear,grain,step,mip);
                else switch(id)
                {
                    case Kind.Road:case Kind.Lot:
                        c=RoadDetail(mat,original,avg,u,v,wear,grain,step,mip,id==Kind.Lot);break;
                    case Kind.Paving:case Kind.Brick:
                        c=Paving(mat,u,v,wear,edge,grain,step,mip,id==Kind.Brick);
                        if(harbor==null && grassEdge>0)
                            c=Vector3.Lerp(c,Leaves(u,v,grain,wear),Smooth(.32f,.78f,grassEdge+.023f*grain+wear*.47f));
                        c+=new Vector3((local.Y-(id==Kind.Brick?100:178))*.055f);
                        break;
                    case Kind.Bank:
                        float bankDistance=(raw[4*k+2]-4)*(1f/145);
                        float outside=bankDistance+.32f*wear+.007f*grain+.11f*Noise(.11f*u,.11f*v);
                        var turf=Commons(park,Kind.Lawn,X,Y,u,v,local,original,wear,0,grain,step);
                        var earth=Commons(park,Kind.Soil,X,Y,u,v,local,original,wear,0,grain,step);
                        earth*=.59f+.42f*Smooth(-.05f,.58f,outside);
                        c=Vector3.Lerp(earth,turf,Smooth(.32f,1.12f,outside));
                        break;
                    case Kind.GrassRamp:case Kind.Beach:
                    case Kind.Lawn:case Kind.Scrub:case Kind.Dirt:case Kind.Field:case Kind.Soil:case Kind.Sand:
                        c=harbor!=null ? HarborCommons(harbor,park,id,X,Y,u,v,original,wear,edge,grain,step,LandAt(land,k,w,dx,dy))
                            : Commons(park,id,X,Y,u,v,local,original,wear,edge,grain,step);break;
                    default:
                        c=Structure(mat,park,id,X,Y,original,avg,u,v,wear,grain,step,mip);break;
                }
                if(verge<Reach)
                {
                    float distance=verge+dx*normalX+dy*normalY;
                    float course=normalX*normalY<0?u:v;
                    c=harbor!=null ? HarborEdge(harbor,c,id,distance,course,wear,grain,step,u,v,mip,cut,grassEdge)
                        : QuayEdge(c,id,distance,course,wear,grain,step,u,v);
                }
                if(fringe)
                {
                    int shift=dy<0?-w:w,col=dx<0?-1:1;
                    float inland=float.Lerp(float.Lerp(beach![k],beach[k+col],Abs(dx)),
                        float.Lerp(beach[k+shift],beach[k+shift+col],Abs(dx)),Abs(dy));
                    c=Dune(harbor!,c,inland,u,v,grain,wear,mip);
                }
                pixels[q]=Byte(c.X);pixels[q+1]=Byte(c.Y);pixels[q+2]=Byte(c.Z);pixels[q+3]=255;
            }
        }
        if(pad==CliffKit.Border && cliffs!=null)
        {
            CliffSurface.Special(mask,pixels,left,top,factor,pad,source,cliffs,faces);
            CliffSurface.Coping(mask,pixels,left,factor,pad,cliffs);
        }
        return pixels;
    }
}
#endif

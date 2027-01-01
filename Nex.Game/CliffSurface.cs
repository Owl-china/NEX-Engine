#if NEX_BETA
using System;
using System.Buffers;
using System.Numerics;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;
using static System.MathF;
using static Nex.App.TemperateHd.Chunk;

namespace Nex.App;

// Signed distance to the filtered TMP silhouette, in projected native pixels.
// All neighbourhoods fit the 56-pixel registration border. This also applies when
// a cliff body is outside the visible chunk but its shadow or talus is inside.
internal sealed partial class CliffSurface
{
    readonly int w,h,left,top,pad,f,width,height;
    readonly CliffTag[] tags;
    readonly byte[] target;
    readonly CliffKit art;
    readonly IsoTileSurface src;
    readonly Palette? remap;
    readonly SkirmishMountains? mountains;
    readonly WeatherLabSurface? lab;
    readonly float cast;
    float terraceWeight=1;
    readonly Vector4[] field,light,coords;
    readonly int[] nearest;
    readonly int count;
    readonly CliffStone? stone,ice,castStone;
    readonly CliffStone.Plane rockTex,iceTex,wallTex;
    readonly bool urban,lunar;
    readonly char style;
    readonly float scrollX,scrollY;
    static float Sat(float t)=>Math.Clamp(t,0,1);
    static float S(float a,float b,float t){t=Sat((t-a)/(b-a));return t*t*(3-2*t);}
    static float Frac(float t)=>t-Floor(t);
    static Vector3 Mix(Vector3 a,Vector3 b,float t)=>Vector3.Lerp(a,b,Sat(t));
    static byte B(float v)=>(byte)Math.Clamp((int)(v+.5f),0,255);
    static float N(float x,float y,int seed)=>Noise3(x,y,seed);
    static Vector3 RGB(Vector4 p)=>new(p.X,p.Y,p.Z);
    static float Luma(Vector3 c)=>.26f*c.X+.63f*c.Y+.11f*c.Z;
    static Vector3 Read(byte[] bytes,int offset)=>new(bytes[offset],bytes[offset+1],bytes[offset+2]);
    void Put(int offset,Vector3 c)
    {
        target[offset]=B(c.X);target[offset+1]=B(c.Y);target[offset+2]=B(c.Z);
    }
    Vector4 At(Vector4[] v,int p,float dx,float dy) =>
        Vector4.Lerp(Vector4.Lerp(v[p],v[p+1],dx),Vector4.Lerp(v[p+w],v[p+w+1],dx),dy);
    Vector3 Original(int k)=>remap!=null ? Read(remap.RgbaTable,4*src.Pixels[4*k+1]):Read(src.Pixels,4*k);

    internal static void Special(IsoTileSurface mask,byte[] pixels,int x,int y,int factor,int pad,Palette pal,CliffKit kit,byte[]? faces=null)
    {
        int w=mask.Width,h=mask.Height;
        var raw=mask.Pixels;
        var colors=pal.RgbaTable;
        var labels=ArrayPool<CliffTag>.Shared.Rent(w*h);
        try
        {
            for(int k=0;k<w*h;k++)
            {
                var family=raw[4*k]>=UrbanSurface.RouteTag ? CliffTag.Skip : DecodeMask(raw[4*k+2]);
                var kind=(UrbanSurface.Kind)raw[4*k];
                var t=CliffTag.Skip;
                if(raw[4*k+3]!=0)
                {
                    if(family!=0)
                    {
                        int p=4*raw[4*k+1];
                        t=kit.Classify(family,colors[p],colors[p+1],colors[p+2]);
                        if((family&CliffTag.Material)==CliffTag.Wall)
                            t=kind==UrbanSurface.Kind.Open?CliffTag.Skip:
                                kind==UrbanSurface.Kind.Wall?family:CliffTag.Soil;
                    }
                    else if(!kit.Lunar && kind is UrbanSurface.Kind.Lawn or UrbanSurface.Kind.Paving or
                        UrbanSurface.Kind.Scrub or UrbanSurface.Kind.Brick or UrbanSurface.Kind.Sand or UrbanSurface.Kind.Soil)
                        t=CliffTag.Soil;
                    else if(kit.Lunar && kind!=UrbanSurface.Kind.Open)t=CliffTag.Soil;
                }
                labels[k]=t;
            }
            Paint(mask,labels,pixels,x,y,factor,pad,kit,1,null,null,pal,faces:faces);
        }
        finally { ArrayPool<CliffTag>.Shared.Return(labels); }
    }

    internal static void Paint(IsoTileSurface src,CliffTag[] labels,byte[] pixels,int x,int y,int factor,
        int pad,CliffKit kit,float cast,SkirmishMountains? mountains,WeatherLabSurface? lab,Palette? palette=null,byte[]? levels=null,byte[]? cover=null,bool generated=false,byte[]? faces=null,float[]? slopeLift=null)
    {
        CliffTag found=0;
        bool rock=false,ice=false,wall=false;
        for(int k=0;k<src.Width*src.Height;k++)
        {
            if(!CliffKit.Face(labels[k]))continue;
            var type=labels[k]&CliffTag.Material;
            found|=type;
            if(type==CliffTag.Wall)wall=true;
            else if(type==CliffTag.Ice)ice=true;
            else rock=true;
        }
        bool contours=faces!=null && faces.Length==CliffPixels.BytesPerPixel*(src.Width-2*pad)*(src.Height-2*pad);
        if(found==0 && !contours)return;
        var pass=new CliffSurface(src,labels,pixels,x,y,factor,pad,kit,cast,mountains,lab,palette,rock,ice,wall);
        try
        {
            pass.Edges();
            if(contours)
            {
                pass.Contours(faces!,levels,slopeLift);
                if(found==0)return;
                faces=null; // Composite writes only the legacy material mask.
            }
            if(levels!=null && pad>=CliffKit.Border && pass.HasSection)pass.CrossSection(levels);
            // On generated terrain the section already owns the lip. A second
            // terrace inferred from projected depth would outline the tile grid.
            if(generated && pass.temperate!=null)
                pass.terraceWeight=1-Sat(kit.Temperate*kit.ModelStrength);
            if(rock && kit.Climate=="tem" && lab==null && pass.terraceWeight>0 &&
                kit.Margins>0 && pad>=CliffKit.Border)pass.Terraces();
            pass.Geology();
            pass.Illuminate();
            pass.Composite(factor==1?cover:null,faces);
            if(!kit.Lunar && kit.Debris>0 && (ice||rock))pass.Talus();
        }
        finally
        {
            var pool=ArrayPool<Vector4>.Shared;
            if(pass.sectionField!=null)pool.Return(pass.sectionField);
            if(pass.terraces!=null)pool.Return(pass.terraces);
            pool.Return(pass.field);pool.Return(pass.light);pool.Return(pass.coords);
            ArrayPool<int>.Shared.Return(pass.nearest);
        }
    }

    CliffSurface(IsoTileSurface src,CliffTag[] labels,byte[] pixels,int x,int y,int factor,int pad,CliffKit kit,
        float opacity,SkirmishMountains? mountains,WeatherLabSurface? lab,Palette? palette,bool useRock,bool useIce,bool useWall)
    {
        w=src.Width;h=src.Height;count=w*h;this.src=src;
        tags=labels;target=pixels;art=kit;style=kit.Style;
        left=x-pad;top=y-pad;this.pad=pad;f=factor;width=(w-2*pad)*f;height=(h-2*pad)*f;
        this.mountains=mountains;this.lab=lab;remap=palette;
        cast=Sat(opacity*kit.Shade);
        urban=kit.City;lunar=kit.Lunar;
        if(useRock && kit.Temperate>0 && (kit.Climate=="tem" || lab?.IsEarth==true))temperate=kit.Projection(3);
        if(useRock && kit.Sandstone>0 && (kit.Sand || lab?.IsEarth==true))sandstone=kit.Projection(0);
        if(useRock && kit.SnowLedges>0 && (kit.Snow || lab?.IsEarth==true))alpine=kit.Projection(1);
        if(useIce && kit.Glacier>0)serac=kit.Projection(2);
        if(useRock)stone=kit.Stone(CliffTag.Rock);
        if(useIce)ice=kit.Stone(CliffTag.Ice);
        if(useWall)castStone=kit.Stone(CliffTag.Wall);
        rockTex=stone?.Layer(f)??default;iceTex=ice?.Layer(f)??default;wallTex=castStone?.Layer(f)??default;
        (scrollX,scrollY)=style switch { 'B'=>(203f,113f),'C'=>(226f,207f),'D'=>(186f,151f),_=>(162f,142f) };
        var pool=ArrayPool<Vector4>.Shared;
        field=pool.Rent(count);light=pool.Rent(count);coords=pool.Rent(count);
        nearest=ArrayPool<int>.Shared.Rent(count);
    }

    // field = signed distance, original luminance, projected surface depth, density.
    // Do not sample the contaminated colour of a neighbouring road or bridge.
    void Edges()
    {
        for(int j=0,k=0;j<h;j++)
        for(int i=0;i<w;i++,k++)
        {
            bool face=CliffKit.Face(tags[k]);
            float dz=src.ZBuffer[k]-(top+j)+14;
            nearest[k]=face?k:-1;
            if(face)
            {
                var original=Original(k);
                // Filter the embedded water separately from depth. A high rock
                // next to the cave must never bleed its Z value into the pool.
                bool cave=(tags[k]&(CliffTag.Bank|CliffTag.Fissure))==(CliffTag.Bank|CliffTag.Fissure);
                float pool=cave && original.Z>original.X+11 && original.Z>=original.Y ? 1:0;
                field[k]=new(1,Luma(original),Math.Clamp(dz,-300,500),pool);
            }
            else field[k]=default;
            light[k]=coords[k]=default;
        }
        for(int j=0;j<h;j++)
        for(int i=2;i<w-2;i++)
        {
            int k=j*w+i;
            light[k]=field[k-2]+field[k-1]+field[k]+field[k+1]+field[k+2];
        }
        for(int j=2;j<h-2;j++)
        for(int i=2;i<w-2;i++)
        {
            int k=j*w+i;
            Vector4 v=(light[k-2*w]+light[k-w]+light[k]+light[k+w]+light[k+2*w])*.04f;
            float cap=Max(.01f,v.X);
            bool solid=v.X>=.40f;
            float d=solid?32:-32;
            if(v.X>.015f && v.X<.985f)d=(v.X-.40f)*5;
            field[k]=new(d,v.Y/cap,v.Z/cap,v.X);
            coords[k].X=v.W;
        }
        for(int k=0;k<count;k++)
        {
            if(field[k].X==0 && field[k].W==0)field[k].X=-32;
            if(field[k].W==0 || nearest[k]>=0)continue;
            // A bright pixel inside a dark wall is generally a snow fleck or a vein.
            int best=20;
            for(int dy=-2;dy<=2;dy++)
            for(int dx=-2;dx<=2;dx++)
            {
                int m=k+dy*w+dx;
                int dist=dy*dy+dx*dx;
                if(dist>=best || !CliffKit.Face(tags[m]))continue;
                best=dist;nearest[k]=m;
            }
        }
        void Visit(int k,int n,float cost)
        {
            float a=field[k].X,b=field[n].X;
            float t=Abs(b)+cost;
            if(Abs(a)<=t)return;
            field[k].X=a>0?t:-t;
            if(field[k].W==0)
            {
                nearest[k]=nearest[n];
                field[k].Y=field[n].Y;
                field[k].Z=field[n].Z;
            }
        }
        for(int j=3;j<h-3;j++)
        for(int i=3;i<w-3;i++)
        {
            int k=j*w+i;
            Visit(k,k-1,1);Visit(k,k-w,1);Visit(k,k-w-1,1.414214f);Visit(k,k-w+1,1.414214f);
        }
        for(int j=h-4;j>=3;j--)
        for(int i=w-4;i>=3;i--)
        {
            int k=j*w+i;
            Visit(k,k+1,1);Visit(k,k+w,1);Visit(k,k+w+1,1.414214f);Visit(k,k+w-1,1.414214f);
        }
    }

    // World positions, not per-tile texture coordinates. Bedding follows the original
    // 2:1 TMP face at a corner. A projecting stack has a different section from slate.
    internal static float Section(char style,float x,float y,float bend,float detail,out float crack)
    {
        float u,v;
        switch(style)
        {
            case 'B':u=(x+.16f*y+2.3f*bend)/48;v=(y+.028f*x+1.46f*bend+.38f*detail)/11.8f;break;
            case 'C':u=(x+.045f*y+1.37f*bend+.21f*detail)/15;v=(y-.073f*x+2*bend)/68;break;
            case 'D':u=(x+.72f*y+1.18f*bend+.4f*detail)/12;v=(y-.62f*x+1.9f*bend)/43;break;
            default:u=(x+.29f*y+2.82f*bend+.74f*detail)/26;v=(y-.12f*x+2.6f*bend+.45f*detail)/28;break;
        }
        float body=Fracture(u,v,903+style,out float gap,out float mineral);
        crack=1-S(.004f,.098f,gap);
        float level=body-.65f+.42f*(mineral-.5f);
        if(style=='B')
        {
            float band=Frac(v*.88f+.065f*bend);
            level=level*.53f+.52f*S(0,.19f,band)*(1-S(.53f,1,band))-.18f;
        }
        return level;
    }

    // Native-scale displacement and low-frequency shading are shared across LODs.
    // coords = texture u/v, outward height, fault darkness; light is reused below.
    void Geology()
    {
        Array.Clear(light,0,count);
        for(int j=6;j<h-6;j++)
        for(int i=6;i<w-6;i++)
        {
            int k=j*w+i;
            field[k].W=coords[k].X;
            if(nearest[k]<0 || field[k].X< -29)continue;
            var tag=tags[nearest[k]];var type=tag&CliffTag.Material;
            float x=left+i+.5f,y=top+j+.5f;
            if(type==CliffTag.Wall)
            {
                float z=field[k].Z;
                coords[k]=new(x/84f,y/84f,8*S(-1,2,field[k].X),z);
                continue;
            }
            float bend=N(x*.027f,y*.019f,81)+.45f*N(x*.059f,y*.045f,731);
            float chip=N(x*.145f,y*.14f,128);
            float fold=N(x*.008f,y*.013f,1027);
            float xx=x+4.8f*bend+.94f*chip+12*fold;
            float yy=y+3.28f*bend+.60f*chip-9.6f*fold;
            float section=Section(style,x,y,bend,chip,out float crack);
            // Use projected Z only on real upright faces. Flat crevasse templates and
            // low patches still need vertical coordinates when the depth is constant.
            float depth=field[k].Z;
            float drift=(tag&CliffTag.Fissure)!=0 ? 0:style=='B'?.64f:style=='D'?.13f:.22f;
            float u=(xx+.67f*section)/scrollX;
            if(lunar)yy+=(style=='B'?.36f*x:0)+1.36f*bend+.46f*chip-1.02f*Min(9,Max(0,field[k].X));
            float v=(yy-drift*(y+depth)+.86f*section)/scrollY;
            bool frozen=type==CliffTag.Ice;
            if(frozen || art.Sand || art.Snow || lab?.IsEarth==true)
                WeatherFace(tag,x,y,depth,bend,chip,fold,ref section,ref crack,ref u,ref v);
            var mat=frozen?ice:stone;
            float relief=mat?.Body.At(u,v).W??0;
            float density=S(-5,9,field[k].X);
            float orient=(field[k].Y-(frozen?158:art.Snow?141:116))/90;
            float rise=8.3f+art.Relief*(3.1f*section+1.18f*relief+1.58f*bend+.32f*chip+1.24f*orient);
            if(art.ModelStrength>0 && (tag&(CliffTag.Fissure|CliffTag.Cascade))==0 &&
                (art.Sand || art.Snow || frozen || lab?.IsEarth==true || temperate!=null))
            {
                float sand=art.Sand?1:0,snow=art.Snow?1:0;
                if(lab?.IsEarth==true)
                {
                    var zone=lab.Climate(x,y);sand=zone.X;snow=zone.Y;
                }
                int kind=frozen?2:sand>snow?0:1;
                if(!frozen && (sandstone!=null || alpine!=null))
                    kind=sand*art.Sandstone>snow*art.SnowLedges?0:1;
                float amount=frozen?art.Glacier:Max(sand*art.Sandstone,snow*art.SnowLedges);
                if(tag==CliffTag.Rock && temperate!=null && sectionField!=null &&
                    (1-sand-snow)*art.Temperate>amount)
                {
                    amount=(1-sand-snow)*art.Temperate;
                    kind=3;
                }
                if(amount>0)
                {
                    float depthSample=ModelDepth(kind,x,y,N(x*.022f,y*.034f,2404),N(x*.071f,y*.089f,479),
                        N(x*.33f,y*.45f,37),0);
                    if(sectionField!=null && LandSection(tag))
                    {
                        // Hold back the broad halo on horizontal pieces of rear-facing ground.
                        var cut=sectionField[k];
                        density*=1-.41f*RearFace(cut)*amount*art.ModelStrength;
                    }
                    rise=float.Lerp(rise,8.3f+art.Relief*(depthSample-6.2f+.42f*chip+.45f*relief),
                        amount*art.ModelStrength*.78f);
                }
            }
            float z0=Max(0,rise)*density;
            if(lunar && (tag&CliffTag.Fissure)!=0)
            {
                // The rim receives direct light while the far side falls below the datum.
                float d=field[k].X;
                float apron=S(-7,-.5f,d);
                float cavity=S(-.6f,6.8f,d)*S(143,23,field[k].Y);
                float rib=1.86f*section+.89f*relief+.47f*bend+.19f*chip;
                z0=art.Relief*apron*(1.26f*(1-S(-.6f,3.2f,d))-9.8f*cavity+rib);
            }
            else if((tag&CliffTag.Fissure)!=0)z0*=.54f;
            coords[k]=new(u,v,z0,crack);
        }
    }

    // The sun comes from upper left, as in the ground, tree and plateau passes.
    // A distant blocker casts a softer edge. No extra screen or unit draw call.
    void Illuminate()
    {
        int step=art.Quality.MountainShadows?2:4;
        for(int j=pad-3;j<h-pad+3;j++)
        for(int i=pad-3;i<w-pad+3;i++)
        {
            int k=j*w+i;
            if(field[k].X< -26 || nearest[k]<0)continue;
            float z=coords[k].Z;
            float dx=(coords[k+1].Z-coords[k-1].Z)*.5f;
            float dy=(coords[k+w].Z-coords[k-w].Z)*.5f;
            float shadow=0,ao=0;
            for(int d=1;d<=23;d+=d<4?1:step)
            {
                int m=k-d-(int)(.53f*d+.5f)*w;
                shadow=Max(shadow,Sat((coords[m].Z-z-.49f*d)/(.83f+.163f*d)));
            }
            for(int d=1;d<=9;d*=3)
            {
                float s=coords[k-d].Z+coords[k+d].Z+coords[k-w*d].Z+coords[k+w*d].Z-4*z;
                ao+=Sat(s/(.75f+4*d))*.21f;
            }
            float l=1/Sqrt(1+dx*dx+dy*dy);
            float direct=Sat((.74f*dx+.53f*dy+.44f)*l);
            float up=Sat((dy+.18f)*l);
            light[k]=new(direct,up,shadow*cast,ao*art.Shade);
        }
    }
}
#endif

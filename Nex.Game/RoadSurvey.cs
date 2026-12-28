#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

// Derive a smooth centre from the authored TMP road paint. One sample per 4x2
// projection pixels. Store only cells touched by dirt roads, frozen after map
// registration. Neither paths nor any other game state are written.
internal sealed class RoadSurvey
{
    readonly Dictionary<(int,int),float> ink=new();
    const int Radius=15;
    const float Sigma=5.9f;
    static readonly float[] weights=Kernel();

    static float[] Kernel()
    {
        float[] w=new float[Radius*2+1];
        float sum=0;
        for(int i=-Radius;i<=Radius;i++)sum+=w[i+Radius]=MathF.Exp(-.5f*i*i/(Sigma*Sigma));
        for(int i=0;i<w.Length;i++)w[i]/=sum;
        return w;
    }

    internal static bool Dirt(string family) => family is "droadc" or "droadj" or "droads" or "drslpe";

    internal static float Pressure(float r,float g,bool snow,bool desert) => Math.Clamp(
        snow ? (226-g)/105 : desert ? (r-g-39)/17 : (r-g-5)/32,0,1);

    internal void Add(int left,int top,TmpImage image,Palette palette,bool winter,bool desert,
        byte[]? guide,Palette? guidePalette)
    {
        if(image.IsEmpty || image.TileData.Length!=900)return;
        var colors=palette.RgbaTable;
        var alt=guidePalette?.RgbaTable;
        int k=0;
        for(int j=0;j<29;j++)
        {
            int half=30-Math.Abs(14-j)*2;
            for(int i=30-half;i<30+half;i++,k++)
            {
                if(image.TileData[k]==0)continue;
                bool other=alt!=null && guide!=null && guide[k]!=0;
                int p=4*(other?guide![k]:image.TileData[k]);
                var c=other?alt!:colors;
                float value=Pressure(c[p],c[p+1],!other && winter,!other && desert);
                if(value<=0)continue;
                var key=((left+i)>>2,(top+j)>>1);
                ref float sample=ref CollectionsMarshal.GetValueRefOrAddDefault(ink,key,out _);
                sample+=value*.125f;
            }
        }
    }

    static float Smooth(float a,float b,float x)
    {
        float t=Math.Clamp((x-a)/(b-a),0,1);
        return t*t*(3-2*t);
    }

    // Separable Gaussian moments give the local principal direction without
    // tracing or joining polylines. Faint stubs, fork centres and crossings use
    // the original two-dimensional bed as the fit loses confidence.
    internal void Fit(int x0,int y0,int cols,int rows,Vector2[] result)
    {
        int span=cols+2*Radius;
        Span<float> line=stackalloc float[span];
        Span<Vector3> history=stackalloc Vector3[cols*(Radius*2+1)];
        for(int y=-Radius;y<rows+Radius;y++)
        {
            int head=(y+Radius)%(Radius*2+1);
            bool active=false;
            for(int x=-Radius;x<cols+Radius;x++)
            {
                ink.TryGetValue((x0+x,y0+y),out float grade);
                float q=Math.Clamp((grade-.11f)*1.25f,0,1);
                line[x+Radius]=q;
                active |= q>0;
            }
            for(int x=0;x<cols;x++)
            {
                Vector3 u=default;
                if(active)
                for(int i=0;i<weights.Length;i++)
                {
                    float a=weights[i]*line[x+i], b=a*(i-Radius);
                    u+=new Vector3(a,b,b*(i-Radius));
                }
                history[head*cols+x]=u;
            }
            if(y<Radius)continue;
            for(int x=0;x<cols;x++)
            {
                Vector3 m=default,t=default;
                int row=(head+1)%weights.Length;
                for(int j=0;j<weights.Length;j++)
                {
                    var a=history[row*cols+x]*weights[j];
                    m+=a;
                    float y1=a.X*(j-Radius);
                    t+=new Vector3(y1,a.Y*(j-Radius),y1*(j-Radius));
                    if(++row==weights.Length)row=0;
                }
                result[(y-Radius)*cols+x]=Moment(m,t);
            }
        }
    }

    static Vector2 Moment(Vector3 m,Vector3 t)
    {
        float density=m.X;
        if(density<=.045f)return new(8,0);
        m/=density;t/=density;
        float dx=m.Y,dy=t.X;
        float xx=m.Z-dx*dx,xy=t.Y-dx*dy,yy=t.Z-dy*dy;
        float delta=MathF.Sqrt((xx-yy)*(xx-yy)+4*xy*xy)+.00001f;
        float small=.5f*(xx+yy-delta);
        float projection=.5f*(dx*dx+dy*dy-((xx-yy)*(dx*dx-dy*dy)+4*xy*dx*dy)/delta);
        float dist=MathF.Sqrt(Math.Max(0,projection))/Math.Max(.57f,1-small/(Sigma*Sigma));
        float trust=Smooth(.075f,.31f,delta/(Sigma*Sigma))*Smooth(.07f,.23f,density);
        return new(Math.Min(8,dist),trust);
    }
}

internal sealed partial class TemperateView
{
    RoadSurvey? survey;
    void RecordLine(Tile t,string family,TmpFile tmp,TmpImage image)
    {
        if(!TemperatePack.Fourth || !RoadSurvey.Dirt(family) || _atlas==null || LabSurface!=null)return;
        var guide=trackPalette!=null && tracks.TryGetValue(tmp,out var g) ? g.Images[t.Sub].TileData : null;
        (survey??=new()).Add(t.X,t.Y-15*t.Level,image,_palette,_atlas.Frozen,_atlas.Arid,guide,trackPalette);
    }
}

internal sealed partial class TemperateHd
{
    internal bool Arid=>desert;
    public sealed partial class Chunk
    {
        internal RoadSurvey? Survey;
        Vector2[]? alignment;
        int courseX,courseY,courseWidth;
        void AlignRoad()
        {
            courseWidth=0;
            if(Survey==null || !hasDirt)return;
            courseX=(left>>2)-1; courseY=(top>>1)-1;
            courseWidth=(w+3)/4+4;
            int rows=(h+1)/2+4;
            alignment??=new Vector2[rows*courseWidth];
            Survey.Fit(courseX,courseY,courseWidth,rows,alignment);
        }

        Vector2 Alignment(float x,float y)
        {
            if(courseWidth==0)return default;
            float u=x*.25f-courseX-.5f,v=y*.25f-courseY-.5f;
            int i=(int)u,j=(int)v;
            int k=i+j*courseWidth;
            return Vector2.Lerp(Vector2.Lerp(alignment![k],alignment[k+1],u-i),
                Vector2.Lerp(alignment[k+courseWidth],alignment[k+courseWidth+1],u-i),v-j);
        }
    }
}
#endif

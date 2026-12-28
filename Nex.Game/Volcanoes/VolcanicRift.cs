#if NEX_BETA
using System;
using System.IO;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static Nex.App.TemperateHd.Chunk;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    internal static VolcanicRules VolcanicView(VolcanicRules basis,int view)
    {
        if(view is not (5 or 6 or 7 or 8))return basis;
        string path=VPath("cinder-rift.ini");
        try
        {
            var sections=UnitRules.ParseSections(File.ReadAllText(path));
            if(sections.TryGetValue("VolcanicTerrain",out var profile) &&
               VolcanicTerrain.ReadContours(profile.GetValueOrDefault("Contours",""))!=null)
                return basis.Apply(sections) with { Title="烬脊裂谷" };
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Rift preview unavailable: {e.Message}");
        }
        return basis;
    }
}

internal sealed partial class VolcanicTerrain
{
    readonly record struct Alcove(int X,int Bank,int Radius,int HalfWidth,int Lip);
    readonly List<Alcove> alcoves=new();

    // The INI supplies approximate sites. Find the actual front of the rock
    // after the coast was displaced. Do not open a wall on unsupported ground.
    void FindAlcoves()
    {
        if(string.IsNullOrWhiteSpace(Rules.Alcoves))return;
        foreach(string line in Rules.Alcoves.Split('|',StringSplitOptions.RemoveEmptyEntries))
        {
            string[] p=line.Split(',',StringSplitOptions.TrimEntries);
            if(p.Length!=4 || !int.TryParse(p[0],out int x) || !int.TryParse(p[1],out int y) ||
               !int.TryParse(p[2],out int r) || !int.TryParse(p[3],out int w) ||
               x<120-HalfSpan || x>HalfSpan-120 || y<135-HalfSpan/2 || y>HalfSpan/2-135 || r is < 22 or > 72 ||
               w<0 || w>r/2 || alcoves.Exists(q=>Abs(x-q.X)<r+q.Radius && Abs(y-q.Bank)<rise+80))continue;
            int best=65,bank=0;
            for(int v=y-64;v<=y+64;v++)
            {
                if(Math.Abs(v-y)>=best || Distance(x,v)<0 || Distance(x,v+1)>=0 ||
                   Distance(x,v-14)<1 || Distance(x,v+24)>-6)continue;
                bank=v;
                best=Math.Abs(v-y);
            }
            if(best<65)alcoves.Add(new(x,bank,r,w,bank-(int)(rise*(w==0?.48f:.44f+.008f*w))));
            if(alcoves.Count>=32)break;
        }
    }

    // Only low-frequency flow information. The exact silhouette, occlusion
    // and emissive edge come from the same rock bake at every zoom level.
    void MarkCascades(byte[] data)
    {
        const int side=LavaSeaAtlas.Width;
        float pitch=HalfSpan*2f/(side-1);
        foreach(var a in alcoves)
        {
            if(a.HalfWidth==0)continue;
            for(int j=0;j<side;j++)
            {
                float y=(j*pitch-HalfSpan)*.5f;
                if(y<a.Lip-22 || y>a.Bank+66)continue;
                for(int i=0;i<side;i++)
                {
                    float dx=Abs(i*pitch-HalfSpan-a.X);
                    float v=y-a.Bank-17;
                    float stream=Sat((a.HalfWidth+21-dx)/14)*Sat((y-a.Lip+18)/11)*Sat((11-v)/16);
                    float pool=Sat(1-(dx*dx+4*v*v)/Square(2*a.HalfWidth+17));
                    int k=4*((LavaSeaAtlas.Coast+j)*side+i);
                    data[k+2]=Pack(255*stream);
                    data[k+3]=Pack(255*pool*pool);
                }
            }
        }
        static float Square(float x)=>x*x;
    }

    void BakeAlcoves(byte[] rgba,int left,int top,int size,int factor)
    {
        int side=size*factor;
        float light=Rules.Glow*.01f;
        foreach(var a in alcoves)
        {
            int r=a.Radius,w=a.HalfWidth;
            int l=Math.Max(0,(a.X-r-18-left)*factor),right=Math.Min(side,(a.X+r+18-left)*factor);
            int t=Math.Max(0,(a.Lip-r-5-top)*factor),bottom=Math.Min(side,(a.Bank+32-top)*factor);
            if(l>=right || t>=bottom)continue;
            for(int j=t;j<bottom;j++)
            for(int i=l;i<right;i++)
            {
                int k=4*(j*side+i);
                float x=left+(i+.5f)/factor-a.X, y=top+(j+.5f)/factor-a.Lip;
                float grain=Noise3(x*1.21f,y*1.33f,a.X);
                float chips=Noise3(x*.31f,y*.29f,a.X+11);
                float cut=Noise3(x*.107f,y*.08f,a.X+32);
                float edge=Noise3(x*.059f,y*.12f,a.X+118);
                float u=(x+3*cut+1.32f*chips)/r;
                float wall=1-u*u;
                float roof=-r*(.64f*Min(1,wall*1.23f)+.15f*edge)-2.7f*chips;
                float shelf=r*(.17f-.18f*u*u)+2.8f*cut+chips;
                float ledge=shelf-r*.26f*Sat(wall)+.9f*cut;
                float depth=Min(y-roof,Min(shelf-y,wall*r*.69f));
                var c=new Vector3(rgba[k],rgba[k+1],rgba[k+2]);
                bool solid=rgba[k+3]==255;
                if(solid && wall>0)
                {
                    // Overhanging roof, scalloped columns, rough sill and
                    // a darker face below the ledge. This is not an entrance.
                    float chip=Fracture((x+2*cut)/12,(y+chips)/16,921,out float crack,out float facet);
                    float shade=.76f+.16f*grain+.22f*chips+.31f*chip-.43f*Sat(1-crack*18);
                    if(depth>0)
                    {
                        float inset=Sat((y-roof+2.3f*cut)/Max(5,r*.24f));
                        float inner=Sat((wall-.12f*edge)*2.48f);
                        var roofRock=c*(.35f+.2f*cut)+new Vector3(19,13,10);
                        var back=new Vector3(14,11,16)*shade;
                        var lip=new Vector3(96,74,65)*shade*(.88f+.30f*facet);
                        float topFace=Sat((y-ledge+1.5f*edge-3*facet)*1.3f);
                        c=Vector3.Lerp(Vector3.Lerp(roofRock,back,inset*inner),lip,topFace);
                        if(w>0)c+=new Vector3(92,18,1)*light*shade*Sat(1-Abs(u)*1.36f)*Sat(1+(y-ledge)*.072f);
                    }
                    else if(y>=shelf && y<shelf+wall*14)
                    {
                        float block=Sat((shelf+wall*(6+5*facet)-y+1.8f*cut)*1.6f);
                        c=Vector3.Lerp(c*(.7f+.3f*Sat((y-shelf)*.074f)),new Vector3(47,33,32)*shade,block);
                    }
                    else if(y<roof)c*=1-.44f*Sat(1-(roof-y)/5)*Sat(wall*3);
                }
                if(w>0)
                {
                    float drop=a.Bank-a.Lip+17;
                    float run=Sat(y/drop);
                    float center=2.8f*Sin(run*4+a.X)+2.1f*cut+.85f*chips;
                    float width=w*(1-.34f*Sin(run*2.93f)+.09f*edge)+.56f*grain;
                    width*=.59f+.41f*Sat((y+9)*.11f);
                    float d=Abs(x-center)-width;
                    float topLine=-r*.205f+1.35f*chips+2.2f*edge;
                    float fringe=Max(d,topLine-y);
                    float glow=Sat(1-Max(0,fringe)/(r*.56f))*Sat((drop+9-y)*.1f)*(.18f+.82f*Sat((y+12)*.082f));
                    if(solid)c+=new Vector3(155,45,6)*light*glow*glow*(.91f+.17f*cut);
                    // The falling sheet and impact pool are drawn by LavaPS.
                    // Leave slivers of basalt between the main fall and the rills.
                    float split=Abs(x-center+width*(w<18?-.28f:.61f))+.53f*chips;
                    float rib=Sat(((w<18?2.15f:1.17f)-split)*1.4f)*Sat((run-.035f)*9)*Sat((.92f-run)*8);
                    float hole=Sat(.65f-fringe*factor)*(1-rib)*Sat((drop+7-y)*.23f);
                    if(hole>0)
                    {
                        float shade=Sat((topLine+10-y)*.1f);
                        c=Vector3.Lerp(c,new Vector3(163,32,3),shade*hole);
                        rgba[k+3]=Pack(rgba[k+3]*(1-hole*(1-.87f*shade)));
                    }
                }
                if(!solid)continue;
                rgba[k]=Pack(c.X);rgba[k+1]=Pack(c.Y);rgba[k+2]=Pack(c.Z);
            }
        }
    }

    void CascadeGlow(SpriteRenderer renderer,float x,float y,float zoom,float t,float glow,int count)
    {
        foreach(var a in alcoves)
        {
            if(a.HalfWidth==0)continue;
            float u=x+a.X*zoom,v=y+(Origin+a.Bank+17)*zoom,r=a.HalfWidth*zoom;
            float pulse=.78f+.1f*Sin(6*t+a.X)+.09f*Sin(10*t-a.X);
            renderer.FillGlow(u,v,r*2.35f,r*1.1f,1,.33f,.03f,glow*pulse*.32f);
            renderer.FillGlow(u,v,r*1.12f,r*.42f,1,.76f,.21f,glow*pulse*.58f);
            for(int i=0;i<count*6;i++)
            {
                float seed=a.X+17.18f*i;
                float age=seed+t*(1.22f+.41f*Cos(seed));
                age-=Floor(age);
                float dx=Sin(81*seed)*(.61f+1.02f*age);
                float dy=4*age*(1-age)*(.62f+.58f*Cos(seed*153));
                float power=glow*age*(1-age)*3.5f;
                float px=u+dx*r,py=v-r*(dy+.27f*Cos(seed*19));
                renderer.FillGlow(px,py,1.73f*zoom,2.01f*zoom,1,.34f,.02f,power*.66f);
                renderer.FillGlow(px,py,.77f*zoom,1.04f*zoom,1,.91f,.39f,power);
            }
        }
    }
}
#endif

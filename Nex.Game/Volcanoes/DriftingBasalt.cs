#if NEX_BETA
using System;
using System.Numerics;
using System.Collections.Generic;
using Nex.Engine;
using static System.MathF;
using P=System.Numerics.Vector3;
using V=System.Numerics.Vector2;

namespace Nex.App;

// Each cobble follows a checked stretch of current. Roll and heave are
// applied in 3D before clipping the facets to the instantaneous liquid plane.
internal sealed class DriftingBasalt:IDisposable
{
    internal readonly record struct Track(V A,V B,float Radius,int Key);
    internal readonly record struct Pose(V Center,float Angle,float Lift,float Tilt);
    internal readonly List<Track> Paths=new();
    readonly float[] xy=new float[2*9*6*4],uv=new float[2*9*6*4];
    Texture? clinker;
    public void Dispose()
    {
        clinker?.Dispose();
        clinker=null;
        Paths.Clear();
    }

    // Neutral albedo cut from the same fractured strip as the current.
    // Mapping is in the stone's local coordinates so rotation carries it.
    static Texture Albedo()
    {
        const int side=256;
        var skin=Ra2Game.BasaltSkin;
        var pixels=new byte[4*side*side];
        for(int i=0;i<side*side;i++)
        {
            int p=i*4,q=p+side*734*4;
            float tone=118+.28f*skin[q]+.22f*skin[q+2]-.21f*skin[q+1]+(Hash(i+77)-.5f)*61;
            byte value=(byte)Math.Clamp(tone,61,255);
            pixels[p]=pixels[p+1]=pixels[p+2]=value;pixels[p+3]=255;
        }
        return Texture.FromLinearPixels(side,side,pixels);
    }
    readonly uint[] colors=new uint[9*6*4];
    readonly int[] indices=new int[9*6*6];
    static float Hash(int n)
    {
        uint h=unchecked((uint)n*0x9e3779b9u);
        h=unchecked((h^(h>>16))*0x7feb352du);
        return ((h^(h>>15))&65535)/65536f;
    }

    internal static Pose At(Track track,float time)
    {
        int key=track.Key;
        float t=time/(9+10*Hash(key+8))+Hash(key+13);
        float life=t-Floor(t);
        float height=Min(1,Min(life*5,(1-life)*4));
        float lift=-1.32f+1.34f*height+.11f*Sin(t*29);
        return new(V.Lerp(track.A,track.B,life),key%83+t*(Hash(key+31)-.45f)*9,
            lift,.14f*Cos(19*t)+.1f*Sin(12*t));
    }

    static uint Color(P color)
    {
        static uint Byte(float f)=>(uint)Math.Clamp(f,0,255);
        return Byte(color.X)|(Byte(color.Y)<<8)|(Byte(color.Z)<<16)|0xff000000;
    }

    internal void Draw(SpriteRenderer r,V origin,float zoom,int width,int height,float time,float level,float glow)
    {
        foreach(var path in Paths)
        {
            var pose=At(path,time);
            float size=path.Radius*zoom;
            V p=origin+new V(pose.Center.X,pose.Center.Y-level)*zoom;
            if(p.X< -size*2 || p.X>width+size*2 || p.Y< -size*2 || p.Y>height+size*2)continue;
            Stone(r,p,size,pose,path.Key,glow);
        }
    }
    void Stone(SpriteRenderer r,V p,float size,Pose pose,int key,float glow)
    {
        int n=6+(int)((uint)key%3),nv=0,nt=0;
        if(pose.Lift<=-.81f)return;
        Span<P> root=stackalloc P[8],skirt=stackalloc P[8],top=stackalloc P[8];
        var spin=Matrix4x4.CreateRotationX(pose.Tilt)*Matrix4x4.CreateRotationZ(pose.Angle);
        var inverse=Matrix4x4.Transpose(spin);
        var shift=new P(0,0,pose.Lift);
        var center=new V(Hash(key+315),Hash(key-570))*.44f+new V(.28f);
        P Turn(P v)=>P.Transform(v,spin)+shift;
        for(int i=0;i<n;i++)
        {
            float angle=Tau*(i+Hash(key+i)*.31f)/n;
            var (sn,cs)=SinCos(angle);
            P side=new P(cs,sn*(.57f+.36f*Hash(key+31)),0)*(.66f+.54f*Hash(key+31*i));
            root[i]=Turn(side*1.14f-new P(0,0,.46f));
            skirt[i]=Turn(side+new P(0,0,.13f+.14f*Hash(key+i*23)));
            top[i]=Turn(side*.69f+new P(.05f,0,.31f+.36f*Hash(key+i*83)));
        }
        var cap=Turn(new P(.12f,.08f,.77f));
        float exposed=Math.Clamp((.78f+pose.Lift)*1.42f,0,1);
        r.FillGlow(p.X,p.Y,size*1.53f,size*.83f,1,.24f,.014f,.83f*glow*exposed,15);
        r.FillGlow(p.X+size*.27f,p.Y+size*.01f,size*1.17f,size*.53f,.22f,.03f,.01f,.94f*exposed,13);
        for(int i=0;i<n;i++)
        {
            int j=(i+1)%n;
            Face(root[i],root[j],skirt[i]);Face(skirt[i],root[j],skirt[j]);
            Face(skirt[i],skirt[j],top[i]);Face(top[i],skirt[j],top[j]);
            Face(top[i],top[j],cap);
        }
        if(nt>0)r.DrawColoredMesh(xy,colors,indices,nt,clinker??=Albedo(),uv);

        void Face(P a,P b,P c)
        {
            var normal=P.Cross(b-a,c-a);
            if(normal.Y+.5f*normal.Z<=.00001f)return;
            normal=P.Normalize(normal);
            float lit=.42f+.79f*Max(0,P.Dot(normal,new P(-.64f,-.21f,.73f)))+.19f*normal.Z;
            var solid=new P(78,68,73)*lit+new P(18,4,1);
            Span<P> poly=stackalloc P[3]{a,b,c};
            int start=nv;
            P prev=c;
            foreach(var q in poly)
            {
                if((q.Z>0)!=(prev.Z>0))Vertex(P.Lerp(prev,q,-prev.Z/(q.Z-prev.Z)));
                if(q.Z>0)Vertex(q);
                prev=q;
            }
            for(int i=start+2;i<nv;i++)
            {
                indices[nt++]=start;indices[nt++]=i-1;indices[nt++]=i;
            }
            void Vertex(P q)
            {
                xy[2*nv]=p.X+size*q.X;xy[2*nv+1]=p.Y+size*(.5f*q.Y-q.Z);
                P local=P.Transform(q-shift,inverse);
                uv[2*nv]=center.X+.185f*local.X+.09f*local.Z;
                uv[2*nv+1]=center.Y+.198f*local.Y+.156f*local.Z;
                float hot=Math.Clamp(1-q.Z*5.5f,0,1);
                colors[nv++]=Color(solid+new P(229,83,4)*hot*glow);
            }
        }
    }
}

internal sealed partial class VolcanicTerrain
{
    DriftingBasalt? oceanRafts;
    void DrawOceanRafts(SpriteRenderer renderer,V origin,float zoom,int width,int height,float time)
    {
        if(oceanRafts==null)
        {
            oceanRafts=new();
            int seed=Rules.Seed*13;
            var drift=Rules.Drift;
            var direction=drift.LengthSquared()>.001f?V.Normalize(drift):V.Zero;
            int count=geology.Rafts*8;
            for(int i=0;i<count*16 && oceanRafts.Paths.Count<count;i++)
            {
                int s=seed+i*1511;
                V a=new((HalfSpan-145)*(2*Rand(s+1)-1),(HalfSpan/2-120)*(2*Rand(s+2)-1));
                V b=a+direction*new V(1,.5f)*(40+Rand(s+8)*92);
                float r=6+15*Rand(s+9);
                bool valid=true;
                for(int j=0;j<=6 && valid;j++)
                {
                    var p=V.Lerp(a,b,j/6f);
                    valid=Distance(p.X,p.Y)< -r-28 && Distance(p.X,p.Y+rise)< -r-18;
                }
                if(valid)oceanRafts.Paths.Add(new(a,b,r,s));
            }
        }
        oceanRafts.Draw(renderer,origin,zoom,width,height,time*geology.Drift,geology.Level(time)*.45f,Luminosity);
    }
}
#endif

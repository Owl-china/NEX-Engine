#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Buffers;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

// Orthographic CPU baker. Geometry uses 30 units per grid side, the map's 2:1 projection,
// and positive Z up. Only straight-alpha pixels go to the scene texture cache.
internal sealed partial class CivicMesh
{
    internal sealed record Sprite(int X,int Y,int W,int H,int Scale,byte[] Pixels,byte[] Shadow,int ShadowW,int ShadowH);
    readonly record struct Face(V A,V B,V C,int Color,byte Surface,int UV=-1);
    readonly record struct Mapping(V Origin,V U,V V);
    readonly List<Mapping> maps=new();
    readonly List<Face> faces=new(2048);
    const byte Plaster=0,Brick=1,Metal=2,Glass=3,Roof=4,Light=5,Leaves=6,
        Membrane=7,Stone=8,CladdingMetal=9,Timber=10,Curtain=11,Industrial=12,Ribbed=13,
        ShopGlass=14,Canvas=15,Siding=16,Rusted=17,Copper=18,ConcretePanel=19,Water=20,
        Clay=21,Skylight=22,Spandrel=23,Asphalt=24;
    internal enum Climate { Temperate, Arid, Snow }
    Climate season;
    float buildingHeight;
    static V Col(int c)=>new((c>>16)&255,(c>>8)&255,c&255);
    static int Clamp(float c)=>Math.Clamp((int)(c+.5f),0,255);
    static int Shade(int c,float f)=>Clamp(((c>>16)&255)*f)*65536+Clamp(((c>>8)&255)*f)*256+Clamp((c&255)*f);
    void Poly(V a,V b,V c,V d,int color,byte mat=Plaster)
    {
        faces.Add(new(a,b,c,color,mat));faces.Add(new(c,d,a,color,mat));
    }
    void Box(float x,float y,float z,float w,float h,float t,int c,byte mat=Plaster,int top=-1)
    {
        if(w<=0 || h<=0 || t<=0)return;
        V a=new(x,y,z+t),b=new(x+w,y,z+t),d=new(x,y+h,z+t),e=new(x+w,y+h,z+t);
        V up=new(0,0,t);
        // The sun sees the opposite gable. Close the volumes so cast shadows have no holes.
        Poly(a-up,d-up,d,a,c,mat);
        Poly(b-up,e-up,e,b,c,mat);
        Poly(e-up,d-up,d,e,c,mat);
        Poly(a,b,e,d,top<0?c:top,mat is Glass or Curtain or Industrial or ShopGlass?Metal:mat);
    }
    void Tube(float x,float y,float z,float r,float r2,float height,int color,int sides=16,byte mat=Metal)
    {
        V center=new(x,y,z+height);
        for(int i=0;i<sides;i++){
            float a=Tau*i/sides,b=Tau*(i+1)/sides;
            V v=new(Cos(a),Sin(a),0),u=new(Cos(b),Sin(b),0),p=new(x,y,z);
            Poly(p+v*r,p+u*r,center+u*r2,center+v*r2,color,mat);
            if(r2>0)faces.Add(new(center,center+v*r2,center+u*r2,color,mat));
        }
    }
    void Beam(V a,V b,float radius,int color)
    {
        if(V.DistanceSquared(b,a)<.00001f || radius<.001f)return;
        V n=V.Normalize(b-a),s=V.Normalize(V.Cross(n,Abs(n.Z)>.8f?V.UnitX:V.UnitZ))*radius,t=V.Cross(n,s);
        for(int i=0;i<4;i++){
            Poly(a-s-t,a+s-t,b+s-t,b-s-t,color,Metal);
            (s,t)=(t,-s);
        }
    }
    void Sheet(V origin,V right,V up,int c,byte surface)
    {
        if(right.LengthSquared()<.0001f || up.LengthSquared()<.0001f)return;
        int uv=maps.Count;
        maps.Add(new(origin,right/right.LengthSquared(),up/up.LengthSquared()));
        faces.Add(new(origin,origin+right,origin+right+up,c,surface,uv));
        faces.Add(new(origin,origin+right+up,origin+up,c,surface,uv));
    }

    static float Rand(int x,int y)
    {
        uint h=unchecked((uint)x*0x9E3779B9u+(uint)y*0x7139AB47u);
        h=(h^(h>>16))*0x7feb352du;h=(h^(h>>15))*0x846ca68bu;
        return ((h^(h>>16))&65535)/65535f;
    }
    static float F(float x)=>x-Floor(x);
    static float Dist(float x)=>Abs(F(x+.5f)-.5f);
    static V Screen(V p)=>new(p.X-p.Y,(p.X+p.Y)*.5f-p.Z,p.X+p.Y+p.Z);
    // Same image-space direction as the standing props, with a grazing warm key on the south facade.
    const float SunX=.694f,SunY=-.232f;
    static V Sun(V p)=>new(p.X+SunX*p.Z,p.Y+SunY*p.Z,p.Z);
    static readonly V Lamp=V.Normalize(new(-SunX,-SunY,1));
    static readonly V Camera=V.Normalize(new(1,1,1));
    static V Min3(V a,V b,V c)=>V.Min(a,V.Min(b,c));
    static V Max3(V a,V b,V c)=>V.Max(a,V.Max(b,c));


    // Deferred visibility. Shade only the closest surface, regardless of overlapping infill,
    // trim and plant detail. Positions come from the exact inverse of Screen(), in world units.
    Sprite Raster(int scale,bool shadows,bool fine)
    {
        V low=new(1e6f),high=new(-1e6f),sl=low,sh=high;
        foreach(var f in faces)
        {
            void Include(V v)
            {
                var p=Screen(v);low=V.Min(low,p);high=V.Max(high,p);
                var q=Sun(v);sl=V.Min(sl,q);sh=V.Max(sh,q);
            }
            Include(f.A);Include(f.B);Include(f.C);
        }
        buildingHeight=Max(1,sh.Z);
        int ox=(int)Floor(low.X)-2,oy=(int)Floor(low.Y)-2;
        int w=(int)Ceiling(high.X)-ox+2,h=(int)Ceiling(high.Y)-oy+2;
        int sampling=Math.Min(4,scale*2),ss=fine?3:2;
        int ww=w*sampling,hh=h*sampling;
        int sw=(int)Ceiling((sh.X-sl.X+8)*ss),sy=(int)Ceiling((sh.Y-sl.Y+8)*ss);
        V o=new(ox,oy,0),so=new(sl.X-4,sl.Y-4,0);
        var rgba=new byte[w*h*scale*scale*4];
        var depth=ArrayPool<float>.Shared.Rent(ww*hh);
        var faceAt=ArrayPool<int>.Shared.Rent(ww*hh);
        var shadow=ArrayPool<float>.Shared.Rent(sw*sy);
        var normals=ArrayPool<V>.Shared.Rent(faces.Count);
        try
        {
            Array.Fill(depth,float.NegativeInfinity,0,ww*hh);
            Array.Clear(shadow,0,sw*sy);
            V SunPos(V p)=>(Sun(p)-so)*new V(ss,ss,1);
            V CamPos(V p)=>(Screen(p)-o)*new V(sampling,sampling,1);
            for(int i=0;i<faces.Count;i++)
            {
                var f=faces[i];var normal=V.Cross(f.B-f.A,f.C-f.A);
                if(normal.LengthSquared()<1e-10f)continue;
                normal=V.Normalize(normal);
                if(V.Dot(normal,Camera)<0)normal=-normal;
                normals[i]=normal;
                Fill(SunPos(f.A),SunPos(f.B),SunPos(f.C),shadow,sw,sy,i,false);
                Fill(CamPos(f.A),CamPos(f.B),CamPos(f.C),depth,ww,hh,i,true);
            }
            void Fill(V a,V b,V c,float[] target,int stride,int rows,int index,bool camera)
            {
                V ab=b-a,ac=c-a;
                float det=ab.X*ac.Y-ab.Y*ac.X;
                if(Abs(det)<.00001f)return;
                V min=Min3(a,b,c),max=Max3(a,b,c);
                int x1=Math.Max(0,(int)min.X),x2=Math.Min(stride-1,(int)max.X);
                int y1=Math.Max(0,(int)min.Y),y2=Math.Min(rows-1,(int)max.Y);
                float inv=1/det;
                for(int y=y1;y<=y2;y++)
                {
                    float vy=y+.5f-a.Y;
                    for(int x=x1;x<=x2;x++)
                    {
                        float vx=x+.5f-a.X;
                        float u=(vx*ac.Y-vy*ac.X)*inv;
                        float v=(vy*ab.X-vx*ab.Y)*inv;
                        if(u<-.0001f || v<-.0001f || u+v>1.0001f)continue;
                        int k=y*stride+x;
                        float d=a.Z+ab.Z*u+ac.Z*v;
                        if(d<target[k]-.0002f)continue;
                        target[k]=d;
                        if(camera)faceAt[k]=index;
                    }
                }
            }
            // Plane-aware shadow test. Offset the receiver along its own plane so the
            // irregular masonry and nearly grazing sun do not produce striped self-shadow.
            float Sunlight(V p,V n)
            {
                V q=SunPos(p);
                int a=(int)q.X,b=(int)q.Y;
                float den=n.Z-SunX*n.X-SunY*n.Y;
                if(den<=.008f)return 0;
                float slope=1/(ss*den),sx=n.X*slope,fy=n.Y*slope;
                float z=q.Z+(q.X-a-.5f)*sx+(q.Y-b-.5f)*fy+.19f;
                int k=b*sw+a;
                float lit=0;
                for(int r=-1;r<=1;r++)
                {
                    float sample=z-r*fy;
                    int offset=k+r*sw;
                    float row=(shadow[offset-1]<sample+sx?1:0)+(shadow[offset]<sample?2:0)
                        +(shadow[offset+1]<sample-sx?1:0);
                    lit+=row*(r==0?2:1);
                }
                return lit*(1f/16);
            }

            float invScale=1f/sampling;
            // Reject distant occluders at silhouettes. Convert the depth delta to a 3D vector
            // before taking its cosine so a flat wall never darkens just because it is oblique.
            float Ambient(int x,int y,int k,V n)
            {
                float sum=0;
                void Tap(int dx,int dy,float weight)
                {
                    if((uint)(x+dx)>=ww || (uint)(y+dy)>=hh)return;
                    float dd=depth[k+dx+dy*ww]-depth[k];
                    if(dd is <=-18 or >=28)return;
                    float a=dx*invScale*.5f,b=dy*invScale,c=(dd-2*b)/3;
                    V delta=new(b+c+a,b+c-a,c);
                    float along=V.Dot(delta,n)-.065f;
                    if(along<=0)return;
                    float r=V.Dot(delta,delta);
                    sum+=weight*along/(Sqrt(.054f+r)*(1+r*.025f));
                }
                int a=Math.Max(1,sampling/2);
                Tap(a,0,1);Tap(0,a,1);Tap(-a,0,1);Tap(0,-a,1);
                int b=sampling;
                Tap(b,b,.86f);Tap(-b,b,.86f);Tap(-b,-b,.86f);Tap(b,-b,.86f);
                if(fine)
                {
                    int d=sampling*3;
                    Tap(d,0,.85f);Tap(0,d,.85f);Tap(-d,0,.85f);Tap(0,-d,.85f);
                    int e=sampling*5;
                    Tap(e,e,.87f);Tap(-e,e,.87f);Tap(-e,-e,.87f);Tap(e,-e,.87f);
                }
                return Max(.46f,1-sum*(fine?.132f:.174f));
            }
            var materials=CivicMaterials.Shared;
            int stride=sampling/scale;
            for(int j=0;j<hh;j+=stride)
            for(int i=0;i<ww;i+=stride)
            {
                int n=0;
                V rgb=default;
                for(int b=0;b<stride;b++)
                for(int a=0;a<stride;a++)
                {
                    int x=i+a,y=j+b,k=y*ww+x;
                    float d=depth[k];if(float.IsNegativeInfinity(d))continue;
                    float u=(ox+(x+.5f)*invScale)*.5f,v=oy+(y+.5f)*invScale;
                    float z=(d-2*v)/3;
                    V pos=new(v+z+u,v+z-u,z);
                    int idx=faceAt[k];
                    V normal=normals[idx];
                    float ao=Ambient(x,y,k,normal);
                    float key=Max(0,V.Dot(normal,Lamp));
                    float visibility=key>0?Sunlight(pos,normal):0;
                    rgb+=MaterialColor(faces[idx],materials,pos,normal,ao,key,visibility,fine);
                    n++;
                }
                if(n==0)continue;
                rgb/=n;
                int at=4*((j/stride)*w*scale+i/stride);
                rgba[at]=(byte)Clamp(rgb.X);rgba[at+1]=(byte)Clamp(rgb.Y);rgba[at+2]=(byte)Clamp(rgb.Z);
                rgba[at+3]=(byte)((n*255+stride*stride/2)/(stride*stride));
            }
            int rw=w+(int)Ceiling(buildingHeight*(SunX-SunY))+14;
            int rh=h+(int)Ceiling(buildingHeight*(SunX+SunY)*.5f)+14;
            byte[] shade=shadows?new byte[rw*rh*4]:Array.Empty<byte>();
            if(shadows) CastGround(shade,rw,rh,ox,oy,shadow,sw,sy,so,ss);
            return new(ox,oy,w,h,scale,rgba,shade,rw,rh);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(depth);
            ArrayPool<int>.Shared.Return(faceAt);
            ArrayPool<float>.Shared.Return(shadow);
            ArrayPool<V>.Shared.Return(normals);
        }
    }

    void CastGround(byte[] shade,int rw,int rh,int ox,int oy,float[] sun,int sw,int sh,V origin,int ss)
    {
        // Base contact is independent of the height of the caster. Blur the actual footprint,
        // without filling gaps between columns, under canopies or inside courtyards.
        var contact=ArrayPool<float>.Shared.Rent(rw*rh);
        Array.Clear(contact,0,rw*rh);
        foreach(var f in faces)
        {
            void Foot(V a,V b)
            {
                if(a.Z>1.3f || b.Z>1.3f)return;
                var p=Screen(a);var q=Screen(b);
                int size=Math.Max(1,(int)Ceiling(V.Distance(p,q)));
                for(int t=0;t<=size;t++)
                {
                    var point=V.Lerp(p,q,t/(float)size);
                    int cx=(int)Round(point.X-ox)+6,cy=(int)Round(point.Y-oy)+6;
                    for(int y=-3;y<=3;y++)for(int x=-5;x<=5;x++)
                    {
                        int tx=cx+x,ty=cy+y;
                        if((uint)tx>=rw || (uint)ty>=rh)continue;
                        float dst=x*x*.032f+y*y*.097f;
                        if(dst>=1)continue;
                        float opacity=98*(1-dst)*(1-dst);
                        int p0=ty*rw+tx;
                        contact[p0]=Max(contact[p0],opacity);
                    }
                }
            }
            if(Min(f.A.Z,Min(f.B.Z,f.C.Z))>1.3f)continue;
            Foot(f.A,f.B);Foot(f.B,f.C);Foot(f.C,f.A);
        }
        for(int j=0;j<rh;j++)for(int i=0;i<rw;i++)
        {
            float x=i+ox-5.5f,y=j+oy-5.5f;
            float u=(y+x*.5f-origin.X)*ss,v=(y-x*.5f-origin.Y)*ss;
            int a=(int)u,b=(int)v;
            int index=j*rw+i;
            float alpha=contact[index];
            if(a>=ss*2 && b>=ss*2 && a+ss*2<sw && b+ss*2<sh)
            {
                int k=a+b*sw;float hits=0;
                for(int dy=-2;dy<=2;dy++)for(int dx=-2;dx<=2;dx++)
                {
                    float height=sun[k+ss*(dy*sw+dx)];
                    if(height<.12f)continue;
                    hits+=(3-Abs(dx))*(3-Abs(dy))*Max(.72f,1-height*.0018f);
                }
                alpha+=(1-alpha/255)*hits*(130f/81);
            }
            if(alpha<.5f)continue;
            int p=4*index;
            shade[p]=17;shade[p+1]=24;shade[p+2]=34;shade[p+3]=(byte)Clamp(alpha);
        }
        ArrayPool<float>.Shared.Return(contact);
    }
}
#endif

#if NEX_BETA
using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using Nex.Engine;
using Nex.Engine.Rendering;
using static System.MathF;

namespace Nex.App;

// 两级近景纹理。以地表坐标生成微地貌，分块边缘多采一圈，移动镜头时纹理不游动。
internal sealed partial class LunarDetail(int width,int height,float[] z,int pad,int originX,int originY) : IDisposable
{
    private const int Span=144, Border=2;
    internal readonly byte[][] Flux=new byte[3][];
    internal readonly LunarSurfaceAccess Access=new();
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float H(int x,int y)
    {
        uint v=unchecked((uint)x*0x5bd1e995u+(uint)y*0xb5297a4du);
        v=unchecked((v^(v>>16))*0x7feb352du);
        v=unchecked((v^(v>>15))*0x846ca68bu);
        return ((v^(v>>16))>>8)*(2f/16777216f)-1;
    }
    private static float N(float x,float y)
    {
        int i=(int)Floor(x),j=(int)Floor(y);
        float a=x-i,b=y-j;
        return float.Lerp(float.Lerp(H(i,j),H(i+1,j),a),float.Lerp(H(i,j+1),H(i+1,j+1),a),b);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> H(Vector<int> x,Vector<int> y)
    {
        var v=Vector.AsVectorUInt32(x)*0x5bd1e995u+Vector.AsVectorUInt32(y)*0xb5297a4du;
        v=(v^(v>>16))*0x7feb352du;
        v=(v^(v>>15))*0x846ca68bu;
        return Vector.ConvertToSingle(Vector.AsVectorInt32((v^(v>>16))>>8))*(2f/16777216f)-Vector<float>.One;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> N(Vector<float> x,Vector<float> y)
    {
        var a=Vector.Floor(x);
        var b=Vector.Floor(y);
        var i=Vector.ConvertToInt32(a);
        var j=Vector.ConvertToInt32(b);
        var next=i+Vector<int>.One;
        var down=j+Vector<int>.One;
        return Vector.Lerp(Vector.Lerp(H(i,j),H(next,j),x-a),
            Vector.Lerp(H(i,down),H(next,down),x-a),y-b);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Cubic(float a,float b,float c,float d,float t)
        => b+.5f*t*(c-a+t*(2*a-5*b+4*c-d+t*(3*(b-c)+d-a)));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Row(byte[] a,int k,float t) => Cubic(a[k-1],a[k],a[k+1],a[k+2],t);
    private static float Sat(float x) => Math.Clamp(x,0,1);

    // 细粒、小坑及棱角碎石使用同一张局部高度场，阴影方向与大地形一致。
    internal byte[]? Tile(int left,int top,int scale,int sun,int revision,Box? patch=null)
    {
        if(revision!=Access.Revision)return null;
        int side=Side(scale),pitch=side+16;
        var rect=patch??new Box(0,0,side-1,side-1);
        var pool=ArrayPool<float>.Shared;
        float[] micro=pool.Rent(pitch*pitch),finer=pool.Rent(side*side);
        try
        {
            Micro(left,top,scale,pitch,micro,rect);
            if(!Access.TryRead(revision))return null;
            try
            {
                if(!Project(left,top,scale,sun,revision,side,finer,rect))return null;
            }
            finally { Access.EndRead(); }
            if(revision!=Access.Revision)return null;
            var data=ArrayPool<byte>.Shared.Rent(rect.Width*rect.Height*4);
            Color(left,top,scale,sun,side,pitch,micro,finer,data,rect);
            return data;
        }
        finally { pool.Return(finer);pool.Return(micro); }
    }

    private static void Micro(int left,int top,int scale,int pitch,float[] micro,Box rect)
    {
        int sx=left*scale-Border-8,sy=top*scale-Border-8;
        float unit=1f/scale;
        // 仍用完整地块的坐标和步长。高度差和阴影最多读取横向两列、纵向一行邻居。
        int x0=rect.X0+6,x1=rect.X1+10,y0=rect.Y0+7,y1=rect.Y1+9;
        for(int y=y0;y<=y1;y++)
        {
            int x=x0;
            float v=(sy+y+.5f)*unit;
            // 保持同一组坐标、整数散列和插值次序，尾列和无 SIMD 的机器沿用标量计算。
            if(Vector.IsHardwareAccelerated)
            {
                var row=new Vector<float>(v);
                for(;x<=x1+1-Vector<float>.Count;x+=Vector<float>.Count)
                {
                    var ix=Vector<int>.Indices+new Vector<int>(sx+x);
                    var u=(Vector.ConvertToSingle(ix)+new Vector<float>(.5f))*unit;
                    var p=N(.55f*u+.25f*row,1.1f*row-.12f*u);
                    var q=N(u*1.48f-row*.55f,row*2.17f+u*.4f);
                    (.057f*p+.029f*q+.012f*H(ix,new Vector<int>(y+sy))).CopyTo(micro,y*pitch+x);
                }
            }
            for(;x<=x1;x++)
            {
                float u=(sx+x+.5f)*unit;
                float p=N(.55f*u+.25f*v,1.1f*v-.12f*u);
                float q=N(u*1.48f-v*.55f,v*2.17f+u*.4f);
                micro[y*pitch+x]=.057f*p+.029f*q+.012f*H(x+sx,y+sy);
            }
        }
        for(int cy=top-12;cy<top+Span+12;cy+=4)
        for(int cx=left-12;cx<left+Span+12;cx+=4)
        {
            float h=H(cx+1389,cy-19);
            if(h<.13f-.4f*N(cx*.055f,cy*.08f))continue;
            float u=(cx+2+H(cx,cy)*2)*scale-sx,v=(cy+2+H(cy,cx+7381)*2)*scale-sy;
            bool pit=H(cx+7,cy)>.88f;
            float size=Abs(H(cx,cy+22));
            float radius=(pit?.48f+1.07f*size:.21f+.72f*size*size)*scale;
            int reach=(int)Ceiling(radius*1.5f);
            for(int b=Math.Max(y0,(int)v-reach);b<=Math.Min(y1,(int)v+reach);b++)
            for(int a=Math.Max(x0,(int)u-reach);a<=Math.Min(x1,(int)u+reach);a++)
            {
                float dx=(a+.5f-u)/radius,dy=(b+.5f-v)*1.62f/radius;
                float d=dx*dx+dy*dy+.105f*H(a+sx,b+sy);
                if(d>1.65f)continue;
                float lift=pit? .11f*Sat(1-Abs(d-.93f)*1.95f)-.38f*Sat(1-d):
                    .68f*Sat(1-Abs(dx+.18f*dy)*.75f-Abs(dy)*.72f);
                micro[b*pitch+a]+=radius*unit*lift;
            }
        }
    }

    // 双向三次插值每轴的绝对权重和不超过 1.25，负权重总量小于 0.282。
    // 在可见性估算中为过冲和浮点舍入留余量，实际像素仍按原曲线计算。
    internal (float Min,float Max) ReliefBounds(int x0,int y0,int x1,int y1,
        float lo=float.PositiveInfinity,float hi=float.NegativeInfinity)
    {
        x0=Math.Max(0,x0);x1=Math.Min(width-1,x1);
        y0=Math.Max(0,y0);y1=Math.Min((height+pad)*2-1,y1);
        var low=new Vector<float>(lo);
        var high=new Vector<float>(hi);
        for(int y=y0;y<=y1;y++)
        {
            int i=y*width+x0,last=y*width+x1;
            for(;i<=last-Vector<float>.Count+1;i+=Vector<float>.Count)
            {
                var a=new Vector<float>(z,i);
                low=Vector.Min(low,a);
                high=Vector.Max(high,a);
            }
            for(;i<=last;i++){lo=Min(lo,z[i]);hi=Max(hi,z[i]);}
        }
        for(int i=0;i<Vector<float>.Count;i++){lo=Min(lo,low[i]);hi=Max(hi,high[i]);}
        float guard=(hi-lo)*.29f+1;
        return (lo-guard,hi+guard);
    }

    private bool Project(int left,int top,int scale,int sun,int revision,int side,float[] finer,Box rect)
    {
        var pool=ArrayPool<float>.Shared;
        var src=Flux[sun];
        int dir=sun==1?-1:1;
        float unit=1f/scale;
        // 逐条扫描线重投影：横向按目标倍数重建高度曲线，纵向每半像素采样，
        // 再从相邻高程计算法线。陡壁截面采用前景覆盖，避免放大原图像素方块。
        float slope=sun==1?.79f:sun==2?3.45f:1.22f;
        int stride=side+2, rows=(height+pad)*2;
        float[] strip=pool.Rent(stride*10);
        int x0=Math.Max(0,rect.X0-2),x1=Math.Min(side-1,rect.X1+2);
        int y0=Math.Max(0,rect.Y0-2),y1=Math.Min(side-1,rect.Y1+2);
        Array.Clear(finer,y0*side,(y1-y0+1)*side);
        var previous=pool.Rent(side*2);
        Array.Clear(previous,0,side*2);
        try
        {
            Span<int> columns=stackalloc int[stride];
            Span<float> blend=stackalloc float[stride];
            for(int x=x0;x<=x1+2;x++)
            {
                float pos=Math.Clamp(left+(x-Border-.5f)*unit-.5f,1,width-2.01f);
                columns[x]=(int)pos;
                blend[x]=pos-columns[x];
            }
            int begin=Math.Max(1,2*top-212+pad),end=Math.Min(rows-3,2*(top+Span)+pad+366);
            var bounds=ReliefBounds(columns[x0]-1,begin,columns[x1+2]+2,end);
            // 排除无论如何都不会投影进该块的扫描线。前后保留插值、重投影和锐化邻域。
            begin=Math.Max(begin,pad+2*top+(int)Floor(2*y0*unit+1.52f*bounds.Min)-16);
            end=Math.Min(end,pad+2*top+(int)Ceiling(2*y1*unit+1.52f*bounds.Max)+16);
            for(int j=begin;j<=end;j++)
            {
                if((j&7)==0 && revision!=Access.Revision)return false;
                int p=(j%5)*stride;
                for(int x=x0;x<=x1+2;x++)
                {
                    int k=j*width+columns[x];
                    float f=blend[x];
                    strip[p+x]=Cubic(z[k-1],z[k],z[k+1],z[k+2],f);
                    strip[p+x+stride*5]=Row(src,k,f);
                }
                if(j<begin+3)continue;
                int n=((j-2)%5)*stride+1, up=((j-3)%5)*stride+1,down=((j-1)%5)*stride+1;
                for(int sub=0;sub<2;sub++)
                for(int x=x0;x<=x1;x++)
                {
                    int k=n+x, a=up+x,b=down+x,c=p+1+x;
                    float mid=strip[k],lo=strip[a],hi=strip[b];
                    float level=sub==0?mid:.5625f*(mid+hi)-.0625f*(lo+strip[c]);
                    float projected=(.5f*(j-2+.5f*sub-pad)-.76f*level-top+.25f)*scale+Border-.5f;
                    float last=previous[x];
                    previous[x]=projected;
                    if(projected< -1 || last>=side || (j==begin+3 && sub==0))continue;
                    float dx=(strip[k+1]-strip[k-1])*.5f*scale;
                    float dy=(hi-lo)*.5f;
                    float flux=strip[k+stride*5];
                    if(sub!=0)
                    {
                        dx=.5f*dx+.25f*scale*(strip[b+1]-strip[b-1]);
                        dy=(hi-mid)*1.25f-.125f*(strip[c]-lo);
                        flux=.5f*(flux+strip[b+stride*5]);
                    }
                    float rock=Sat((Abs(dx)+Abs(dy))*.94f);
                    float rough=H(left*scale+x,2*j+sub);
                    float incidence=Max(0,(1+(2*dir*dx+dy)/slope)/Sqrt(1+dx*dx+dy*dy));
                    float value=14+flux*(.123f+.82f*Pow(incidence,.72f))*(1-.20f*Sat((lo+hi-2*mid)*.5f));
                    value+=Sat(flux*.016f)*rough*(6+rock*15);
                    if(value>198)value=198+56*(1-Exp((198-value)/56));
                    for(int y=Math.Max(y0,(int)Ceiling(last));y<Math.Min(y1+1,(int)Ceiling(projected));y++)
                        finer[y*side+x]=float.Lerp(previous[x+side],value,(y-last)/(projected-last));
                    previous[x+side]=value;
                }
            }
            return true;
        }
        finally { pool.Return(previous);pool.Return(strip); }
    }

    private static void Color(int left,int top,int scale,int sun,int side,int pitch,float[] micro,float[] finer,byte[] data,Box rect)
    {
        int dir=sun==1?-1:1;
        float power=sun==2?.55f:sun==1?1.25f:1;
        int sx=left*scale-Border-8,sy=top*scale-Border-8;
        for(int y=rect.Y0;y<=rect.Y1;y++)
        for(int x=rect.X0;x<=rect.X1;x++)
        {
            int index=(y+8)*pitch+x+8;
            float a=micro[index], dx=(micro[index+1]-micro[index-1])*.5f*scale;
            float dy=(micro[index+pitch]-micro[index-pitch])*.31f*scale;
            float cast=Max(micro[index-2*dir-pitch]-.15f,micro[index-dir]-.085f)-a;
            int center=y*side+x;
            float baseTone=finer[center];
            float low=x>1 && x<side-2 && y>1 && y<side-2
                ?.25f*(finer[center-2]+finer[center+2]+finer[center-2*side]+finer[center+2*side]):baseTone;
            float edge=Min(1,Abs(baseTone-low)*.022f);
            float lit=Sat((baseTone-10)*.012f);
            float grain=H(sx+8+x,sy+8+y);
            float relief=Math.Clamp((115*dx*dir+56*dy-240*Max(0,cast))*power,-98,76);
            float detail=(relief*(.80f+.70f*edge)+grain*9+32*a);
            float m=baseTone+Math.Clamp(.285f*(baseTone-low),-12,12)+(.09f+.91f*lit)*detail;
            int o=((y-rect.Y0)*rect.Width+x-rect.X0)*4;
            data[o]=(byte)Math.Clamp(m-3+1.6f*Sat(m/145),0,255);
            data[o+1]=(byte)Math.Clamp(m,0,255);
            data[o+2]=(byte)Math.Clamp(m+4+6*Sat(m/90)-9*Sat((m-130)/105),0,255);
            data[o+3]=255;
        }
    }
}
#endif

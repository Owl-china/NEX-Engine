#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Nex.Engine;
using Nex.Engine.Rendering;
using static System.MathF;

namespace Nex.App;

// 两级近景纹理。以地表坐标生成微地貌，分块边缘多采一圈，移动镜头时纹理不游动。
internal sealed class LunarDetail(int width,int height,float[] z,int pad) : IDisposable
{
    private const int Span=144, Border=2;
    internal readonly byte[][] Flux=new byte[3][];
    private readonly Dictionary<Key,Cached> cache=new();
    private readonly record struct Key(int X,int Y,int Scale,int Sun);
    private sealed class Cached(Texture texture,int stamp)
    {
        public readonly Texture Texture=texture;
        public int Stamp=stamp;
    }
    private int frame;
    private long bytes;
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
    private static float Cubic(float a,float b,float c,float d,float t)
        => b+.5f*t*(c-a+t*(2*a-5*b+4*c-d+t*(3*(b-c)+d-a)));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Row(byte[] a,int k,float t) => Cubic(a[k-1],a[k],a[k+1],a[k+2],t);
    private static float Sat(float x) => Math.Clamp(x,0,1);

    // 细粒、小坑及棱角碎石使用同一张局部高度场，阴影方向与大地形一致。
    internal byte[] Tile(int left,int top,int scale,int sun)
    {
        int side=Span*scale+2*Border,pitch=side+16;
        var data=new byte[side*side*4];
        var src=Flux[sun];
        var pool=System.Buffers.ArrayPool<float>.Shared;
        var micro=pool.Rent(pitch*pitch);
        int sx=left*scale-Border-8,sy=top*scale-Border-8;
        float unit=1f/scale;
        for(int y=0;y<pitch;y++)
        for(int x=0;x<pitch;x++)
        {
            float u=(sx+x+.5f)*unit,v=(sy+y+.5f)*unit;
            float p=N(.55f*u+.25f*v,1.1f*v-.12f*u);
            float q=N(u*1.48f-v*.55f,v*2.17f+u*.4f);
            micro[y*pitch+x]=.057f*p+.029f*q+.012f*H(x+sx,y+sy);
        }
        int dir=sun==1?-1:1;
        float power=sun==2?.55f:sun==1?1.25f:1;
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
            for(int b=Math.Max(0,(int)v-reach);b<=Math.Min(pitch-1,(int)v+reach);b++)
            for(int a=Math.Max(0,(int)u-reach);a<=Math.Min(pitch-1,(int)u+reach);a++)
            {
                float dx=(a+.5f-u)/radius,dy=(b+.5f-v)*1.62f/radius;
                float d=dx*dx+dy*dy+.105f*H(a+sx,b+sy);
                if(d>1.65f)continue;
                float lift=pit? .11f*Sat(1-Abs(d-.93f)*1.95f)-.38f*Sat(1-d):
                    .68f*Sat(1-Abs(dx+.18f*dy)*.75f-Abs(dy)*.72f);
                micro[b*pitch+a]+=radius*unit*lift;
            }
        }
        // 逐条扫描线重投影：横向按目标倍数重建高度曲线，纵向每半像素采样，
        // 再从相邻高程计算法线。陡壁截面采用前景覆盖，避免放大原图像素方块。
        float slope=sun==1?.79f:sun==2?3.45f:1.22f;
        int stride=side+2, rows=(height+pad)*2;
        float[] strip=pool.Rent(stride*10);
        var finer=pool.Rent(side*side);
        Array.Clear(finer,0,side*side);
        var previous=pool.Rent(side*2);
        Array.Clear(previous,0,side*2);
        int begin=Math.Max(1,2*top-212+pad),end=Math.Min(rows-3,2*(top+Span)+pad+366);
        for(int j=begin;j<=end;j++)
        {
            int p=(j%5)*stride;
            for(int x=0;x<stride;x++)
            {
                float pos=Math.Clamp(left+(x-Border-.5f)*unit-.5f,1,width-2.01f);
                int k=j*width+(int)pos;
                float f=pos-(int)pos;
                strip[p+x]=Cubic(z[k-1],z[k],z[k+1],z[k+2],f);
                strip[p+x+stride*5]=Row(src,k,f);
            }
            if(j<begin+3)continue;
            int n=((j-2)%5)*stride+1, up=((j-3)%5)*stride+1,down=((j-1)%5)*stride+1;
            for(int sub=0;sub<2;sub++)
            for(int x=0;x<side;x++)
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
                for(int y=Math.Max(0,(int)Ceiling(last));y<Math.Min(side,(int)Ceiling(projected));y++)
                    finer[y*side+x]=float.Lerp(previous[x+side],value,(y-last)/(projected-last));
                previous[x+side]=value;
            }
        }
        pool.Return(previous);pool.Return(strip);
        for(int y=0;y<side;y++)
        for(int x=0;x<side;x++)
        {
            int index=(y+8)*pitch+x+8;            float a=micro[index], dx=(micro[index+1]-micro[index-1])*.5f*scale;
            float dy=(micro[index+pitch]-micro[index-pitch])*.31f*scale;
            float cast=Max(micro[index-2*dir-pitch]-.15f,micro[index-dir]-.085f)-a;
            int center=y*side+x;
            float baseTone=finer[center];
            float low=x>1 && x<side-2 && y>1 && y<side-2
                ?.25f*(finer[center-2]+finer[center+2]+finer[center-2*side]+finer[center+2*side]):baseTone;
            float edge=Min(1,Abs(baseTone-low)*.022f);            float lit=Sat((baseTone-10)*.012f);
            float grain=H(sx+8+x,sy+8+y);
            float relief=Math.Clamp((115*dx*dir+56*dy-240*Max(0,cast))*power,-98,76);
            float detail=(relief*(.80f+.70f*edge)+grain*9+32*a);
            float m=baseTone+Math.Clamp(.285f*(baseTone-low),-12,12)+(.09f+.91f*lit)*detail;
            int o=(y*side+x)*4;
            data[o]=(byte)Math.Clamp(m-3+1.6f*Sat(m/145),0,255);
            data[o+1]=(byte)Math.Clamp(m,0,255);
            data[o+2]=(byte)Math.Clamp(m+4+6*Sat(m/90)-9*Sat((m-130)/105),0,255);
            data[o+3]=255;
        }
        pool.Return(finer);pool.Return(micro);
        return data;
    }

    private readonly List<Key> visible=new(),missing=new(),expired=new();
    private readonly HashSet<(int,int)> changed=new();
    public void Dirty(int x,int y,int radius)
    {
        for(int j=Math.Max(0,(y-radius)/Span);j<=(y+radius)/Span;j++)
        for(int i=Math.Max(0,(x-radius)/Span);i<=(x+radius)/Span;i++){
            changed.Add((i,j));
            foreach(int scale in new[]{1,2,4})
            for(int sun=0;sun<3;sun++)
                if(cache.Remove(new Key(i,j,scale,sun),out var item)){
                    bytes-=4L*item.Texture.Width*item.Texture.Height;item.Texture.Dispose();
                }
        }
    }
    public void Draw(SpriteRenderer renderer,float left,float top,float zoom,int vw,int vh,int sun)
    {
        if(zoom<.91f && changed.Count==0)return;
        frame++;
        visible.Clear();missing.Clear();expired.Clear();
        int scale=zoom>=1.95f?4:zoom<.91f?1:2,side=Span*scale+Border*2;
        float step=zoom*Span;
        int x0=Math.Max(0,(int)Floor(-left/step)), y0=Math.Max(0,(int)Floor(-top/step));
        for(int j=y0;j*Span<height && top+j*step<vh;j++)
        for(int i=x0;i*Span<width && left+i*step<vw;i++)
        {
            if(scale==1&&!changed.Contains((i,j)))continue;
            var key=new Key(i,j,scale,sun);
            visible.Add(key);
            if(cache.TryGetValue(key,out var item))item.Stamp=frame;
            else missing.Add(key);
        }
        if(missing.Count>0)
        {
            var tiles=new byte[missing.Count][];
            Parallel.For(0,missing.Count,new ParallelOptions{MaxDegreeOfParallelism=6},i=>
            {
                var key=missing[i];
                tiles[i]=Tile(key.X*Span,key.Y*Span,key.Scale,key.Sun);
            });
            for(int i=0;i<missing.Count;i++)
            {
                cache.Add(missing[i],new Cached(Texture.FromGround(side,side,tiles[i]),frame));
                bytes+=tiles[i].Length;
            }
        }
        foreach(var k in visible)
            renderer.DrawRegion(cache[k].Texture,Border,Border,Span*scale,Span*scale,
                left+k.X*step,top+k.Y*step,step,step,changed.Contains((k.X,k.Y))?1:Sat((zoom-.91f)*6));
        if(bytes>132L*1024*1024)
        {
            foreach(var pair in cache)if(pair.Value.Stamp<frame)expired.Add(pair.Key);
            expired.Sort((a,b)=>cache[a].Stamp.CompareTo(cache[b].Stamp));
            foreach(var key in expired)
            {
                var texture=cache[key].Texture;
                bytes-=4L*texture.Width*texture.Height;
                texture.Dispose();
                cache.Remove(key);
                if(bytes<=100L*1024*1024)break;
            }
        }
    }
    public void Dispose()
    {
        foreach(var item in cache.Values)item.Texture.Dispose();
        cache.Clear();bytes=0;
    }
}
#endif


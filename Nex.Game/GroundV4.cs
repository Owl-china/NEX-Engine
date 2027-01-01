#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Engine;

namespace Nex.App;

// 以 512×256 世界像素为一个采样周期。每一族沿连续地貌场交叉淡化，相邻缓存块共用相位。
public static class GroundV4Layout
{
    public static ReadOnlySpan<int> Counts => [12,8,8,8,6,8,6,6,8];
    public static (int A,int B,float Blend) Pair(int family,float coordinate)
    {
        int count=Counts[family];
        int cell=(int)MathF.Floor(coordinate);
        int index=(cell%count+count)%count;
        float f=Math.Clamp((coordinate-cell-.18f)/.64f,0,1);
        return (index,(index+1)%count,f*f*(3-2*f));
    }

    // 分别为砾岸、基岩、淤泥和草岸，剩余权重留给沙滩。
    public static Vector4 Bank(float hardness,float vegetation,float drift)
    {
        static float S(float f) { f=Math.Clamp(f,0,1); return f*f*(3-2*f); }
        float ledge=S((hardness-.36f)*2.1f);
        float gravel=S((hardness+.12f)*2.8f)*(1-ledge);
        float left=1-ledge-gravel;
        float plants=left*S((vegetation+.16f)*2.1f);
        return new(gravel,ledge,(left-plants)*S((-drift-.10f)*2.6f),plants);
    }
}

internal sealed partial class TemperateHd
{
    internal bool Frozen => snow;
    private readonly V4Atlas? detailSet;
    private sealed class V4Atlas
    {
        static readonly string[] Names=["meadow","lush","earth","sand","dirt","shingle","mud","crack","rock"];
        readonly DetailPlane[][] fine=new DetailPlane[9][];
        readonly DetailPlane[][] coarse=new DetailPlane[9][];
        public readonly float Ice, Arid;
        public V4Atlas(string path,string climate)
        {
            Ice=climate=="sno"?1:0; Arid=climate=="des"?1:0;
            var files=new System.Collections.Generic.List<(int Group,int Index,string File)>();
            for(int i=0;i<Names.Length;i++)
            {
                int count=GroundV4Layout.Counts[i];
                fine[i]=new DetailPlane[count];coarse[i]=new DetailPlane[count];
                for(int j=0;j<count;j++)
                    files.Add((i,j,Path.Combine(path,climate,Names[i]+j.ToString("D2")+".dds")));
            }
            Parallel.ForEach(files,new ParallelOptions {MaxDegreeOfParallelism=5},job=>{
                var material=new Material(job.File,1024);
                fine[job.Group][job.Index]=material.Plane(0);
                coarse[job.Group][job.Index]=material.Plane(1);
            });
            Console.WriteLine($"GroundV4 {climate} BC7 {files.Count}/{files.Count}");
        }
        public Vector3 Read(int family,int offset,float coord,bool high)
        {
            var (a,b,t)=GroundV4Layout.Pair(family,coord+family*1.73f);
            var row=(high?fine:coarse)[family];
            if(t>=1)return row[b].Pixel(offset);
            var c=row[a].Pixel(offset);
            return t<=0?c:Vector3.Lerp(c,row[b].Pixel(offset),t);
        }
    }

    public sealed partial class Chunk
    {
        V4Atlas? local,adjacent;
        float patch,ice,arid;
        int sample4;
        enum Feature:byte { None, Asphalt, Slabs, Farm, Structure, Rubble, BankRock, Falls, Ford }
        Feature[]? features;

        void SetPatch(int x,int y,Vector4 z,Transition? zones,byte[][]? west,byte[][]? mid,byte[][]? east)
        {
            local=source.detailSet; adjacent=null;
            if(zones!=null)
            {
                if(atlas==mid)local=zones.Meadow.detailSet;
                else if(atlas==west)local=zones.Desert.detailSet;
                else if(atlas==east)local=zones.Snow.detailSet;
                if(blendB!=null)adjacent=blendB==mid?zones.Meadow.detailSet:
                    blendB==west?zones.Desert.detailSet:zones.Snow.detailSet;
            }
            ice=local!.Ice;arid=local.Arid;
            if(adjacent!=null)
            {
                ice=float.Lerp(ice,adjacent.Ice,blendWeight);
                arid=float.Lerp(arid,adjacent.Arid,blendWeight);
            }
            int shift=factor==4?1:0, size=factor==1?512:1024;
            sample4=4*(((x>>shift)&(size-1))+size*((y>>shift)&(size/2-1)));
            patch=(.00185f*x+.00318f*y)/factor+z.Y*1.25f+z.X*.28f;
        }
        Vector3 Layer(int family)
        {
            var a=local!.Read(family,sample4,patch,factor!=1);
            if(adjacent==null || blendWeight<=0)return a;
            return Vector3.Lerp(a,adjacent.Read(family,sample4,patch,factor!=1),blendWeight);
        }
        Vector3 Soil(Vector3 c,Vector4 z,Vector3 n,Vector4 surface,Vector4 profile)
        {
            float open=Clamp(1-surface.Y*.95f-surface.X*.74f-profile.Y);
            float cut=z.X*.57f-z.Y*.32f+z.Z*.17f+n.X*.14f;
            float dry=Smooth(.23f,.77f,cut+.24f*arid)*open;
            float wet=Smooth(.24f,.66f,-cut-.27f*arid-profile.Z*.2f)*open;
            if(dry>.005f)c=Mix(c,Layer(7),dry*(.19f+.38f*surface.Z+.15f*arid));
            if(wet>.005f)c=Mix(c,Layer(6),wet*(.18f+.34f*surface.Z));
            float outcrop=Smooth(.58f,.93f,z.Y*.65f+z.X*.41f+n.Z*.17f);
            if(outcrop>0)c=Mix(c,Layer(8),outcrop*.31f*open);
            return c;
        }
        Vector3 DriftLine(Vector3 c,float x,float y,Vector4 style,float d,float drift,float band)
        {
            // 两层粒径，方向各异。按世界平面散布，边缘留空防止相邻散布单元被截断。
            float density=Clamp(.075f+.28f*style.X+.41f*style.Y+.21f*band+.16f*drift);
            for(int j=0;j<2;j++)
            {
                float size=j==0 ? 11 : 27;
                float u=(.8f*x+.6f*y)/size,v=(.8f*y-.6f*x)/size;
                int a=(int)MathF.Floor(u),b=(int)MathF.Floor(v);
                uint seed=unchecked((uint)(a*73856093 ^ b*19349663 ^ j*7423));
                seed=unchecked((seed^(seed>>16))*0x7feb352du);seed^=seed>>15;
                if((seed&255)>255*density*(j==0?1:.63f))continue;
                u-=a+.32f+.36f*((seed>>8)&255)/255;
                v-=b+.32f+.36f*((seed>>16)&255)/255;
                float radius=.092f+.146f*((seed>>24)&255)/255;
                float sx=(u*.8f-v*.6f)/radius,sy=(u*.6f+v*.8f)/radius;
                float q=sx*sx+sy*sy*1.35f+.21f*drift;
                if(q>2.9f)continue;
                float ao=Smooth(1.7f,.42f,(sx-.27f)*(sx-.27f)+(sy-.26f)*(sy-.26f)*1.2f);
                c*=1-.43f*ao;
                if(q>1.16f)continue;
                float f=.85f-.16f*sx-.21f*sy+.11f*drift;
                var stone=Layer(8)*f;
                if(ice>0)stone=Mix(stone,new Vector3(185,197,210),ice*Smooth(.2f,-.55f,sy));
                c=Mix(c,stone,Smooth(1.14f,.67f,q));
            }
            if(style.W>.025f && d<-.15f)
            {
                float mask=style.W*Smooth(-.15f,-.51f,d)*Smooth(.01f,.47f,drift);
                var grass=Mix(new Vector3(55,76,38),new Vector3(135,111,61),arid);
                grass=Mix(grass,new Vector3(132,140,139),ice);
                c=Mix(c,grass*(.82f+.6f*drift),mask*.78f);
            }
            return c;
        }

        Vector3 Intertidal(Vector3 c,float distance,Vector3 n,Vector4 z,Vector3 sand,Vector3 gravel,float x,float y)
        {
            float drift=.46f*n.X+.37f*n.Y+.17f*n.Z;
            float d=distance+.088f*drift+.044f*z.Z;
            var floor=Mix(gravel,sand,.3f+.28f*z.Y)*.57f+new Vector3(8,24,29);
            if(d>=.55f && d+.068f*drift>=-.51f)return floor;
            var style=GroundV4Layout.Bank(z.Y+.24f*z.X+.16f*drift,
                .71f*z.X+.19f*n.X-.30f*arid-.21f*ice,z.Z+.4f*z.Y);
            float scour=Smooth(-.69f,-.08f,d);
            var beach=sand*(1-style.X-style.Y-style.Z-style.W)+gravel*style.X;
            if(style.Y>0)beach+=Mix(gravel,Layer(8),.81f)*style.Y;
            if(style.Z>0)beach+=Layer(6)*style.Z;
            if(style.W>0)beach+=Mix(gravel,Layer(1),Smooth(.04f,.73f,-d+drift*.25f))*style.W;
            float strand=Smooth(.17f,.015f,MathF.Abs(d+.41f+.06f*z.X));
            beach=Mix(beach,gravel*.84f,Clamp(strand*(.53f+.39f*drift)+scour*.29f));
            // 退水带深，湿岸不镜面反光。冰壳和潮线使用同一带状遮罩。
            beach=Mix(beach,sand,.31f-.15f*style.Y);
            beach=DriftLine(beach,x,y,style,d,drift,strand);
            beach*=1-.24f*scour-.068f*strand+.046f*n.Y;
            beach+=new Vector3(0,5,8)*scour;
            if(ice>0)beach=Mix(beach,new Vector3(154,175,191)+n*10,
                ice*Smooth(-.32f,.19f,d)*Smooth(.41f,.14f,d)*Clamp(.64f+.72f*drift+.43f*z.X));
            beach=Mix(beach,floor,Smooth(.02f,.55f,d));
            return Mix(c,beach,Smooth(-.94f,-.51f,d+.068f*drift));
        }

        static Feature Category(string name)=>name switch
        {
            "proad" or "proadc" or "p_end" or "prslpe"=>Feature.Asphalt,
            "pave" or "plat" or "pvclr"=>Feature.Slabs,
            "rough"=>Feature.Farm,
            "wbrdge"=>Feature.Ford,
            "ovrps" or "ovrpsb" or "tunnel" or "tunnex" or "dtunn"=>Feature.Structure,
            "plane" or "ariz" or "mex" or "mobil" or "farm"=>Feature.Rubble,
            "wcliff" or "dcliff" or "wcave" or "ramp"=>Feature.BankRock,
            "w-a-" or "w-b-" or "w-c-" or "w-d-"=>Feature.Falls,
            _=>Feature.None
        };
        // 仅在 TMP 实际写入的不透明像素内做处理，保留桥洞、标线和构件的遮挡。
        Vector3 Finish(Feature f,Vector3 orig,Vector3 n,Vector4 z,float x,float y)
        {
            float l=Vector3.Dot(orig,new(.29f,.59f,.12f));
            float grit=n.X*.47f+n.Y*.34f+n.Z*.19f;
            var baseColor=orig*(1+.037f*grit+.043f*z.Y);
            switch(f)
            {
                case Feature.Asphalt:
                case Feature.Slabs:
                    float paint=Math.Max(Smooth(130,193,l),Smooth(25,57,orig.X-orig.Z));
                    float marks=Smooth(.3f,.76f,grit+.39f*z.X);
                    float crack=Smooth(.042f,.001f,Math.Abs(z.Z+z.X*.57f+n.Y*.043f));
                    float concrete=f==Feature.Slabs?1:0;
                    var pavement=Mix(orig,new Vector3(l-5,l-3,l-1),.59f-.19f*concrete);
                    pavement+=new Vector3(11*grit-18*crack+8*z.Y-7*(1-concrete));
                    return Mix(pavement,orig,paint*(1-.36f*marks));
                case Feature.Farm:
                    float ridge=MathF.Sin((x+2*y)*.68f+z.X*.6f+.13f*grit);
                    var crop=Mix(Layer(2)*.88f,Layer(1),Smooth(-.66f,.41f,ridge+grit*.39f));
                    return Mix(baseColor,crop*(1+.12f*ridge),.53f-.2f*ice);
                case Feature.Structure:
                    float soot=Smooth(.35f,.76f,z.X*.62f+grit*.52f);
                    return baseColor*(.95f-.14f*soot)+new Vector3(4,5,6)+new Vector3(grit*5);
                case Feature.Rubble:
                    return Mix(baseColor,Layer(5),.14f+Smooth(.04f,.65f,grit)*.34f);
                case Feature.Falls:
                    return Mix(baseColor,new Vector3(146,169,182)+n*15,Smooth(92,170,l)*.34f);
                default:
                    if(orig.Z>orig.X+22 && l<95)return orig;
                    return Mix(baseColor,Layer(8)*(.62f+l*.0036f),.43f);
            }
        }
    }
}

// 水帘从瀑布模板的水色列提取。只存连续水段，整幅悬崖和树木不会随时间漂移。
internal sealed partial class TemperateView
{
    readonly System.Collections.Generic.List<(float X,float Y,float Length,float Phase,float Travel)> falls=new();
    void RegisterFalls(Tile tile, Nex.Engine.Formats.TmpImage image)
    {
        var rgba=_palette.RgbaTable;
        bool Flow(byte index)
        {
            int p=index*4;
            return index!=0 && rgba[p+2]-rgba[p]>=(_atlas?.Frozen==true?40:11) && rgba[p+1]>38;
        }
        void Span(int x,int start,int count)
        {
            if(count<4)return;
            x+=tile.X;
            start+=tile.Y-15*tile.Level;
            float seed=(unchecked(x*73856093 ^ start*19349663)&1023)/1024f;
            falls.Add((x+.5f,start,count,seed,0));
        }
        void Columns(int width,int height,byte[] pixels,int dx,int dy,bool diamond)
        {
            for(int x=0;x<width;x+=2)
            {
                int len=0,offset=0;
                for(int y=0;y<height;y++)
                {
                    int half=diamond?30-2*Math.Abs(14-y):width;
                    int col=diamond?x-30+half:x;
                    int step=diamond?2*half:width;
                    if(col>=0 && col<step && Flow(pixels[offset+col]))len++;
                    else
                    {
                        Span(x+dx,y+dy-len,len);
                        len=0;
                    }
                    offset+=step;
                }
                Span(x+dx,height+dy-len,len);
            }
        }
        if(image.TileData.Length>=900)Columns(60,29,image.TileData,0,0,true);
        if(image.ExtraData is {} pixels && pixels.Length>0)
            Columns(Math.Abs(image.ExtraWidth),Math.Abs(image.ExtraHeight),pixels,
                image.ExtraX-image.X,image.ExtraY-image.Y,false);
    }

    public void DrawFalls(SpriteRenderer r,float ox,float oy,float zoom,int width,int height,float time)
    {
        if(falls.Count==0||failed)return;
        r.BeginLineBatch();
        foreach(var f in falls)
        {
            float x=ox+f.X*zoom,y=oy+f.Y*zoom,h=f.Length*zoom;
            if(x<0||x>width||y>height||y+h<0)continue;
            float a=time*(1.1f+f.Phase*.6f)+f.Phase;
            float t=a-MathF.Floor(a);
            x+=f.Travel*zoom*t*(.71f+.29f*t);
            float v=y+h*t*t;
            r.AddLine(x,v,x+f.Travel*zoom*.045f,Math.Min(y+h,v+zoom*5),Math.Max(.7f,zoom*1.3f),
                .65f,.83f,.94f,.52f*(1-t*t));
            if(f.Length<9)continue;
            float spread=(f.Phase-.5f)*13*zoom*t;
            float lift=12*t*(1-t)*zoom;
            x+=f.Travel*zoom*(1-t*(.71f+.29f*t));
            r.AddLine(x+spread,y+h-lift,x+spread+zoom,y+h-lift+.6f*zoom,
                zoom,.77f,.87f,.93f,.54f*(1-t));
        }
        r.EndLineBatch();
        foreach(var f in falls)
        {
            if(f.Length<11||f.Phase>.16f)continue;
            float x=ox+(f.X+f.Travel)*zoom,y=oy+(f.Y+f.Length)*zoom;
            if(x<0||x>width||y<0||y>height)continue;
            float t=MathF.Sin(time*2+f.Phase*36);
            r.FillGlow(x,y-zoom*(2+t),zoom*(10+t),zoom*5,.74f,.85f,.91f,.13f);
        }
    }
}

#endif

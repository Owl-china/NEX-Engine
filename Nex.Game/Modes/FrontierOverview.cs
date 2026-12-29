#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using static System.MathF;
using static Nex.App.OpsCanvas;
using Noise = Nex.App.TemperateHd.Chunk;

namespace Nex.App;

// 进场前的战术图不创建世界、读剧场或消耗对局随机数。图面与图钉共用前哨的 u、v 投影轴。
internal sealed class FrontierOverview : IDisposable
{
    private Texture? _map;
    private const float Span=2*FrontierMap.Size;
    // 深度图须等开局完成海滩定宽才存在。此处仅标注默认海湾的实测船位。
    private static readonly (int X,int Y)[] Sea=[(70,71),(79,47),(45,77)];
    private static int Count=>FrontierMap.LandViews.Length+Sea.Length;

    private static Vector2 Project((int X,int Y) p)=>new(p.X-p.Y,p.X+p.Y-2*FrontierMap.Center);

    private static Vector2 Pin(float left,float top,float w,float h,int index,out Vector2 site)
    {
        int n=FrontierMap.LandViews.Length;
        var point=index<n ? (FrontierMap.LandViews[index].X,FrontierMap.LandViews[index].Y) : Sea[index-n];
        site=new Vector2(left,top)+(Project(point)/Span+new Vector2(.5f))*new Vector2(w,h);
        // 让开山顶、火口和街心，避免图钉挡住测试地标。
        return index switch
        {
            2 or 5=>site+new Vector2(43,-21),
            3 or 4=>site+new Vector2(-44,24),
            _=>site
        };
    }

    internal static int Hit(OpsCanvas g,float left,float top,float w,float h)
    {
        if(!g.Hit(left,top,w,h))return -1;
        for(int i=0;i<Count;i++)
        {
            var p=Pin(left,top,w,h,i,out var site);
            var mouse=new Vector2(g.X,g.Y);
            if(Vector2.DistanceSquared(p,mouse)<=18*18 || Vector2.DistanceSquared(site,mouse)<=12*12)return i;
        }
        return -1;
    }

    internal void Draw(OpsCanvas g,float left,float top,float w,float h,int selected,int hover)
    {
        _map??=Bake();
        g.R.Draw(_map,left*g.S,top*g.S,w*g.S,h*g.S);
        for(int i=1;i<8;i++)
            g.Line(left+w*i/8,top,left+w*i/8,top+h,Snow,.11f);
        for(int j=1;j<4;j++)
            g.Line(left,top+h*j/4,left+w,top+h*j/4,Snow,.11f);
        g.Corners(left,top,w,h,Ice,13,.93f);
        for(int i=0;i<Count;i++)
        {
            var p=Pin(left,top,w,h,i,out var site);
            bool on=selected==i,hot=hover==i;
            var ink=on?Amber:hot?Snow:Ice;
            if(p!=site)
            {
                g.Line(site.X,site.Y,p.X,p.Y,Night,.85f,3);
                g.Line(site.X,site.Y,p.X,p.Y,ink,.93f,1.3f);
                g.Dot(site.X,site.Y,3,Night);
                g.Dot(site.X,site.Y,1.8f,ink);
            }
            if(on||hot)
            {
                g.Glow(p.X,p.Y,25,ink,.42f);
                g.Ring(p.X,p.Y,18,18,ink,.96f,40);
            }
            g.Dot(p.X,p.Y,14,Night,.96f);
            g.Dot(p.X,p.Y,12.6f,ink);
            if(!on&&!hot)g.Dot(p.X,p.Y,11,Night);
            g.Text(i.ToString(),p.X,p.Y-10.5f,15,on||hot?Night:Snow,1,.5f);
        }
    }

    private static float Blend(float a,float b,float v)
    {
        float t=Math.Clamp((v-a)/(b-a),0,1);
        return t*t*(3-2*t);
    }

    private static Texture Bake()
    {
        const int w=828,h=444;
        var pixels=new byte[w*h*4];
        var volcano=Project(FrontierMap.Volcano);
        var mountain=Project(FrontierMap.Mountain);
        var city=Project(FrontierMap.City);
        var cliff=Project(FrontierMap.Plateau);
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            float u=((x+.5f)/w-.5f)*Span,v=((y+.5f)/h-.5f)*Span;
            var p=new Vector2(u,v);
            float shore=(float)FrontierMap.Shore(u,v);
            float broad=Noise.Noise3(u*.086f,v*.086f,41);
            float rock=Noise.Noise3(u*.34f,v*.34f,163);
            float grit=Noise.Noise3(x,y,751);
            Vector3 color;
            if(shore<0)
            {
                float d=-shore;
                color=Vector3.Lerp(new(41,150,153),new(16,79,111),Blend(0,13,d));
                color=Vector3.Lerp(color,new(8,33,61),Blend(11,37,d));
                float ripple=Noise.Noise3(u*.39f,v*1.75f,523);
                color+=new Vector3(6*broad+3*grit+6*ripple);
                color+=new Vector3(51,65,56)*(1-Blend(.12f,1.3f,d));
            }
            else
            {
                float z=u+5*broad+2*rock;
                var grass=Vector3.Lerp(new(37,72,66),new(107,132,81),Blend(-.69f,.75f,broad+.59f*rock));
                int zone=FrontierMap.Zone((int)Round(z),0);
                if(zone==0 || z<FrontierMap.West+7)
                    color=Vector3.Lerp(new Vector3(184,135,77),grass,Blend(-7,7,z-FrontierMap.West));
                else if(zone==2 || z>FrontierMap.East-7)
                    color=Vector3.Lerp(grass,new(159,184,191),Blend(-7,7,z-FrontierMap.East));
                else color=grass;
                color+=new Vector3(15*broad+13*rock+10*grit);
                color=Vector3.Lerp(color,zone==2?new(210,223,218):new(201,180,129),1-Blend(0,5+rock,shore));
                Vector2 a=p-volcano,b=p-mountain;
                bool cone=a.LengthSquared()<b.LengthSquared();
                var delta=cone?a:b;
                float r=delta.Length(),edge=r+3*broad+1.8f*rock;
                if(edge<30)
                {
                    float angle=Atan2(delta.Y,delta.X);
                    float ridge=Sin(angle*15+2*rock+1.5f*broad);
                    float sun=-(delta.X+delta.Y)/Max(1,r)*.27f+.52f;
                    float light=Math.Clamp(sun+.18f*ridge+.23f*rock+.07f*grit,0,1);
                    var relief=cone ? Vector3.Lerp(new(44,33,38),new(146,101,77),light)
                        : Vector3.Lerp(new(42,71,97),new(235,249,252),light);
                    color=Vector3.Lerp(color,relief,1-Blend(13,29,edge));
                    if(cone)
                    {
                        float heat=Max(1-Blend(3,6,r+rock),Blend(.83f,.99f,ridge)*(1-Blend(4,17,edge)));
                        color=Vector3.Lerp(color,new(255,107+63*grit,31),heat);
                    }
                }
                Vector2 s=Vector2.Abs(p-cliff);
                float rim=s.X+s.Y+rock;
                if(rim<18)color*=.58f+.53f*Blend(16,12,rim)+.18f*Blend(12,15,rim);
                var block=Vector2.Abs(p-city);
                if(block.X+block.Y<=2*FrontierCity.Radius)
                {
                    float dx=(p.X+p.Y-city.X-city.Y)*.5f,dy=(p.Y-p.X-city.Y+city.X)*.5f;
                    float road=Min(Abs(dx),Abs(dy));
                    var lot=new Vector2(Floor(dx/4),Floor(dy/4));
                    float roof=Noise.Noise3(lot.X,lot.Y,913);
                    if(road<1.5f)color=road<.16f?new(214,188,121):new(42,52,60);
                    else if(road<2)color=new(185,191,180);
                    else if(roof>-.55f)
                        color=new Vector3(112,126,134)+new Vector3(33*roof+6*grit+
                            (Min(dx-4*lot.X,dy-4*lot.Y)<.45f?-34:12));
                }
            }
            float shade=1-.22f*Blend(78,101,Max(Abs(u),Abs(v)));
            var rgb=Vector3.Clamp(color*shade,Vector3.Zero,new(255));
            int k=(y*w+x)*4;
            pixels[k]=(byte)rgb.X;pixels[k+1]=(byte)rgb.Y;pixels[k+2]=(byte)rgb.Z;pixels[k+3]=255;
        }
        return Texture.FromLinearGround(w,h,pixels);
    }

    public void Dispose(){_map?.Dispose();_map=null;}
}
#endif

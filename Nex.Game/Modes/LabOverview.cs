#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
using static Nex.App.OpsCanvas;
using Noise = Nex.App.TemperateHd.Chunk;

namespace Nex.App;

// 设置页只读取地貌函数、布局轮廓及镜头。无需创建世界或加载剧场资源。
internal sealed class LabOverview(FrontierOptions options) : IDisposable
{
    private Texture? _map;
    private bool Stress=>options.Action==MenuAction.OpenPerfTest;
    private int Count=>options.ViewCount;
    private static Vector2 Project(int x,int y)=>new(x-y,x+y-2*WeatherLabMap.Center);

    private Vector2 Pin(float left,float top,float w,float h,int index,out Vector2 site)
    {
        var origin=new Vector2(left+w/2,top+h/2);
        if(options.Volcano is {} layout)
        {
            // 全图没有特定焦点。单列在左上，避开中心的熔河镜头。
            if(index==0)return site=new(left+27,top+26);
            var look=layout.Looks[index];
            site=origin+new Vector2(w*look.X*.5f,h*look.Y)/FrontierVolcano.Radius;
        }
        else
        {
            var (_,x,y)=WeatherLabMap.Sites[index];
            // 盟军基地车的确切落点须进场后查找，预览取 FindTestPad 的沙漠搜索中心。
            bool desert=index==0 && options.Faction==Faction.Allied && options["Base"]!=0;
            var point=desert ? new Vector2(-304,158) : Project(x,y);
            site=origin+point*new Vector2(w,h)/(2*WeatherLabMap.Size);
            if(desert)return site+new Vector2(45,-21);
        }
        // 峰顶、营地和三处相邻的沙漠地标保留引线。
        var offset=(options.Action,index) switch
        {
            (MenuAction.OpenFrontierVolcano,4)=>new Vector2(-37,-21),
            (MenuAction.OpenFrontierVolcano,5)=>new Vector2(34,20),
            (MenuAction.OpenProvingGround,3)=>new Vector2(-24,-28),
            (MenuAction.OpenProvingGround,8)=>new Vector2(37,20),
            (MenuAction.OpenProvingGround,9)=>new Vector2(-26,22),
            _=>Vector2.Zero
        };
        return Vector2.Clamp(site+offset,new(left+19,top+19),new(left+w-19,top+h-19));
    }

    internal int Hit(OpsCanvas g,float left,float top,float w,float h)
    {
        if(!g.Hit(left,top,w,h))return -1;
        var mouse=new Vector2(g.X,g.Y);
        int anchor=-1;
        for(int i=0;i<Count;i++)
        {
            var pin=Pin(left,top,w,h,i,out var site);
            if(Vector2.DistanceSquared(mouse,pin)<=18*18)return i;
            if(Vector2.DistanceSquared(mouse,site)<=10*10)anchor=i;
        }
        return anchor;
    }

    internal void Draw(OpsCanvas g,float left,float top,float w,float h,int selected,int hover)
    {
        if(Stress)g.Box(left,top,w,h,Night);
        else
        {
            _map??=Bake(options.Volcano);
            g.R.Draw(_map,left*g.S,top*g.S,w*g.S,h*g.S);
        }
        for(int i=1;i<8;i++)g.Line(left+w*i/8,top,left+w*i/8,top+h,Snow,.11f);
        for(int j=1;j<4;j++)g.Line(left,top+h*j/4,left+w,top+h*j/4,Snow,.11f);
        g.Corners(left,top,w,h,Ice,13,.93f);
        if(Stress)DrawFormation(g,left+w/2,top+h/2,w,h,options["StressPerSide"]);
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

    // 两军在相邻列逐对展开。大规模时抽样显示，避免把压力提前引入设置页。
    private static void DrawFormation(OpsCanvas g,float x,float y,float w,float h,int perSide)
    {
        g.Ring(x,y,w*.45f,h*.45f,Ice,.23f,96,true);
        g.Ring(x,y,w*.30f,h*.30f,Ice,.18f,72,true);
        if(perSide<=0)return;
        var grid=Ra2Game.PerfFormation(perSide);
        int stride=Math.Max(1,(Math.Max(grid.Rows,grid.Columns)+19)/20);
        int rows=(grid.Rows+stride-1)/stride,columns=(grid.Columns+stride-1)/stride;
        float step=Min(30,Min(w*.76f/(columns*2),h*.72f/rows)),r=Min(5,step*.32f);
        for(int col=0;col<columns;col++)
        for(int row=0;row<rows;row++)
        {
            if((col*grid.Rows+row)*stride>=perSide)break;
            float u=x+(2*col-columns+1)*step-step*.5f,v=y+(row-(rows-1)*.5f)*step;
            g.Box(u-r,v-r,2*r,2*r,Ice,.95f);
            g.Box(u+step-r,v-r,2*r,2*r,Red,.95f);
        }
    }

    private static float Ramp(float a,float b,float v)
    {
        float t=Math.Clamp((v-a)/(b-a),0,1);
        return t*t*(3-2*t);
    }

    // 对布局中的闭合海岸逐行求并集。只生成预览分辨率的陆台蒙版。
    private static bool[] Islands(FrontierVolcano layout,int w,int h)
    {
        var land=new bool[w*h];
        int longest=0;
        foreach(var loop in layout.Coast)longest=Math.Max(longest,loop.Length);
        var cuts=new float[longest];
        for(int y=0;y<h;y++)
        {
            float v=((y+.5f)/h-.5f)*FrontierVolcano.Radius;
            foreach(var loop in layout.Coast)
            {
                int n=0;
                var a=loop[^1];
                foreach(var b in loop)
                {
                    if((a.Y>v)!=(b.Y>v))cuts[n++]=a.X+(b.X-a.X)*(v-a.Y)/(b.Y-a.Y);
                    a=b;
                }
                Array.Sort(cuts,0,n);
                int Pixel(float u)=>(int)Round(w*(.5f+u/(2*FrontierVolcano.Radius)));
                for(int i=1;i<n;i+=2)
                {
                    int start=Pixel(cuts[i-1]);
                    Array.Fill(land,true,y*w+start,Pixel(cuts[i])-start);
                }
            }
        }
        return land;
    }

    private static Texture Bake(FrontierVolcano? layout)
    {
        const int w=828,h=444;
        var pixels=new byte[w*h*4];
        var land=layout==null?null:Islands(layout,w,h);
        var peaks=new Vector2[layout==null?LabRanges.Count:0];
        for(int i=0;i<peaks.Length;i++)
        {
            var (x,y)=LabRanges.Center(i);
            peaks[i]=Project(x,y);
        }
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            float u=(x+.5f)/w-.5f,v=(y+.5f)/h-.5f;
            float broad=Noise.Noise3(x*.032f,y*.055f,41),rock=Noise.Noise3(x*.16f,y*.27f,163);
            float grit=Noise.Noise3(x,y,751);
            var p=new Vector2(u,v);
            Vector3 color;
            if(layout!=null && land!=null)
            {
                int k=y*w+x;
                bool dry=land[k];
                bool edge=x>0 && x<w-1 && y>0 && y<h-1 &&
                    (land[k-1]!=dry || land[k+1]!=dry || land[k-w]!=dry || land[k+w]!=dry);
                if(dry)
                {
                    color=Vector3.Lerp(new(47,39,45),new(149,128,107),Ramp(-1,1,broad+.6f*rock));
                    var delta=p*(2*FrontierVolcano.Radius)-layout.Summit*new Vector2(1,2);
                    color=Peak(color,delta/18f,true,broad,rock);
                }
                else
                {
                    float heat=1-Ramp(.03f,.55f,Abs(broad+.35f*rock+.11f*grit));
                    color=Vector3.Lerp(new(70,25,37),new(244,86,35),heat)+new Vector3(21,76,13)*heat*heat*heat;
                }
                if(edge)color=dry?new(37,27,31):new(255,164,55);
            }
            else color=ProvingGround(p*(2*WeatherLabMap.Size),peaks,broad,rock);
            float vignette=1-.22f*Ramp(.38f,.52f,Max(Abs(u),Abs(v)));
            var rgb=Vector3.Clamp((color+new Vector3(10*grit+8*rock))*vignette,Vector3.Zero,new(255));
            int i=(y*w+x)*4;
            pixels[i]=(byte)rgb.X;pixels[i+1]=(byte)rgb.Y;pixels[i+2]=(byte)rgb.Z;pixels[i+3]=255;
        }
        return Texture.FromLinearGround(w,h,pixels);
    }

    private static Vector3 ProvingGround(Vector2 p,Vector2[] peaks,float broad,float rock)
    {
        float d=(float)WeatherLabMap.Ground(p.X,p.Y);
        if(d<0)
        {
            var water=Vector3.Lerp(new(42,151,153),new(15,77,110),Ramp(0,17,-d));
            // Ground 在远洋带和群岛带切换距离函数。海水颜色在远离岸线时收敛到相同底色。
            float depth=Ramp(12,22,-d);
            water=Vector3.Lerp(water,Vector3.Lerp(new(11,54,88),new(7,30,60),
                Ramp(40,260,-p.Y+18*broad)),depth);
            return water+new Vector3(8*broad+43*(1-Ramp(0,1.35f,-d)));
        }
        float z=p.X+13*broad+6*rock;
        var grass=Vector3.Lerp(new(32,67,60),new(121,143,85),Ramp(-.78f,.85f,broad+.54f*rock));
        var color=Vector3.Lerp(new(184,135,77),grass,Ramp(-24,24,z-WeatherLabMap.West));
        color=Vector3.Lerp(color,new(165,192,203),Ramp(-24,24,z-WeatherLabMap.East));
        color+=new Vector3(17*broad+7*rock);
        color=Vector3.Lerp(z>WeatherLabMap.East?new(218,231,233):new(220,194,142),color,Ramp(0,5,d));
        for(int i=0;i<peaks.Length;i++)
        {
            var delta=p-peaks[i];
            if(delta.LengthSquared()<36*36)color=Peak(color,delta,i>=12,broad,rock);
        }
        return color;
    }

    private static Vector3 Peak(Vector3 ground,Vector2 p,bool volcano,float broad,float rock)
    {
        float r=p.Length(),edge=r+3*broad+2*rock;
        if(edge>=34)return ground;
        float ridge=Sin(Atan2(p.Y,p.X)*13+1.8f*broad+rock);
        float light=Math.Clamp(.53f-.27f*(p.X+p.Y)/Max(r,1)+.22f*ridge+.18f*rock,0,1);
        var stone=volcano?Vector3.Lerp(new(41,31,42),new(171,121,91),light)
            :Vector3.Lerp(new(42,67,89),new(235,247,252),light);
        if(volcano)
        {
            float heat=Max(1-Ramp(3,6,r+rock),Ramp(.82f,.99f,ridge)*(1-Ramp(4,24,edge)));
            stone=Vector3.Lerp(stone,new(255,119+52*rock,27),heat);
        }
        return Vector3.Lerp(stone,ground,Ramp(14,34,edge));
    }

    public void Dispose(){_map?.Dispose();_map=null;}
}
#endif

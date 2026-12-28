#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Engine;
using static Nex.App.CalderaLandscape;

namespace Nex.Tests;

internal static class CalderaTests
{
    static CalderaLandscape Site(QualityLevel level,CalderaRules rules)
        =>new(rules,GraphicsQuality.Resolve(level,0,1920,1080),new FrontierRules().Seed,new(0,0,1),1);

    internal static void CheckBank(TestRunner t,VolcanicTerrain coast)
    {
        var cfg=CalderaRules.Load();
        var expected=coast.Rules.Title=="烬脊裂谷"?cfg.Rift:cfg.Islands;
        t.Check(!cfg.Enabled || expected.Scale<=0 || coast.SecondarySite==expected,
            "已配置的次生火口完整落在陆台 "+coast.Rules.Title);
        if(coast.Rules.Contours.Length!=0)return;
        const int n=170,plane=n*n*4;
        var colors=coast.Bake(42,71,n,1);
        var dual=new byte[plane*2];
        Array.Fill(dual,(byte)77);
        coast.Bake(42,71,n,1,dual);
        int valid=0;
        for(int k=plane;k<dual.Length;k+=4)
            if(dual[k+3]==255 && dual[k]<60 && dual[k+1]>0)valid++;
        t.Check(valid>20 && dual.AsSpan(0,plane).SequenceEqual(colors),
            "双层岩岸缓存保留原始颜色和水线高程");
        coast.Bake(1770,750,12,1,dual=new byte[12*12*8]);
        t.Check(!dual.AsSpan(12*12*4).ContainsAnyExcept((byte)0),"远海没有残留的岩壁反光");
    }

    internal static void Run(TestRunner t)
    {
        t.Check(WeatherOverlay.CloudBorder(0,51,430,170,.1f)==0 &&
            WeatherOverlay.CloudBorder(3,56,430,170,.1f) is >0 and <1 &&
            WeatherOverlay.CloudBorder(13,55,430,170,.1f)==1 &&
            WeatherOverlay.CloudBorder(28,169,430,170,.1f)==0,
            "火山近景跳转时云影旧缓存仅在视口外的边缘渐隐");
        if(OperatingSystem.IsWindows())
        {
            var dry=Nex.Engine.Native.DxShaders.LavaShader(false);
            var wind=Nex.Engine.Native.DxShaders.LavaShader(true);
            t.Check(dry.Length>0 && wind.Length>0 && !dry.AsSpan().SequenceEqual(wind),
                "岩浆与岸壁的普通和风场双目标着色器都能编译");
        }
        var s=CalderaRules.Parse("");
        t.Check(s==new CalderaRules() && s.Enabled && s.Rafts==16 && s.Patrol==1 && s.Cycle,
            "火山区缺配置时恢复七类地貌和正常流动");
        var muted=CalderaRules.Parse("""
            [Geology]
            Enabled=0
            Arch=0
            Caldera=0
            Columns=0
            Shelf=0
            Cascades=0
            Obsidian=0
            Sulphur=0
            Detail=500
            [Melt]
            Crust=-8
            FreezeSeconds=0
            Rafts=80
            Drift=0
            Tide=0
            TideSeconds=77
            Range=4
            Bounce=0
            Scars=400
            [Placement]
            Patrol=12
            Islands=off
            Rift=3300,-800,0
            Frontier=0
            Verge=0
            Cycle=0
            """);
        t.Check(!muted.Enabled && !muted.Caldera && !muted.Arch && !muted.Cascades &&
            !muted.Columns && !muted.Shelf && !muted.Obsidian && !muted.Sulphur && muted.Detail==1.5f,
            "火山七类地貌独立关闭，碎石量不越界");
        t.Check(muted.Crust==0 && muted.FreezeSeconds==4 && muted.Rafts==36 && muted.Drift==0 &&
            muted.Level(1.8f)==0 && muted.TideSeconds==60 && muted.Range==30 && muted.Scars==1.6f,
            "关闭液位浮动、漂流和结壳，时长及照明半径受限");
        t.Check(!muted.Frontier && muted.Patrol==2 && muted.Verge==0 && !muted.Cycle &&
            muted.Islands==default && muted.Rift==new CalderaRules.Site(1500,-750,.25f),
            "次生火口支持关闭，前哨调防人数和火口位置受限");
        float low=100,high=-100;
        bool periodic=true;
        for(int k=0;k<240;k++)
        {
            float time=k*.05f,level=s.Level(time);
            periodic&=MathF.Abs(level-s.Level(time+s.TideSeconds))<.001f;
            low=MathF.Min(low,level);high=MathF.Max(high,level);
        }
        t.Check(periodic && low>=0 && high<=s.Tide && high-low>s.Tide*.7f,"潮位在配置区间内平滑涨落并按时回到原位");
        using var land=Site(QualityLevel.VeryLow,s);
        using var detail=Site(QualityLevel.Ultra,s);
        bool same=true;
        for(int y=-100;y<500;y+=15)
        for(int x=-750;x<751;x+=30)
            same &= land.Blocks(x,y)==detail.Blocks(x,y) && land.InApron(x,y)==detail.InApron(x,y);
        t.Check(same && land.Factor==1 && detail.Factor==3 && land.Blocks(Cone.X,Cone.Y)
            && land.Blocks(Bridge.X,Bridge.Y) && land.Blocks(383,83) && land.Blocks(78,234) &&
            !land.Blocks(90,315) && !land.Blocks(748,434) && land.InApron(-627,40),
            "极低和超高共用占地，火口、岩桥和熔池禁行，观察位保持通行");
        t.Check(land.Visible(100,170,1,1300,700) && !land.Visible(-1810,30,1,1300,700)
            && land.Visible(100,170,1,1300,700),"五境前哨移出和折返时同一火口可见，边缘裁剪保守");
        var pose=new UnitLight(Vector3.UnitZ,.7f,Vector3.UnitZ,Vector3.Zero);
        var a=land.Illuminate(pose,90,315,0);
        var b=land.Illuminate(pose,90,315,1);
        using var dark=Site(QualityLevel.Low,muted);
        t.Check(a.Sun==pose.Sun && a.Direct==pose.Direct && a.Radiance.X>a.Radiance.Y*3 &&
            a.Radiance!=b.Radiance && a.Melt.X>0 && a.Melt.Y!=b.Melt.Y && a.LocalDirection.Z>0 && land.Illuminate(pose,690,480,1)==pose
            && dark.Illuminate(pose,90,315,0)==pose,"车体熔岩反光随位置和时间变化，保留日光，远处和关闭时不受影响");
        Relief map=land.Bake(Ra2Game.WaveTrain.DefaultCrustShare);
        int Area(int x0,int x1,int y0,int y1)
        {
            int count=0;
            for(int y=y0;y<y1;y++)
            for(int x=x0;x<x1;x++)if(map.Water[(y-Top)*Width+x-Left]!=0)count++;
            return count;
        }
        t.Check(map.RockAtlas.Length==8*map.W*map.H && map.MagmaAtlas.Length==4*LavaSeaAtlas.Width*LavaSeaAtlas.Height &&
            Area(-191,-91,138,165)<180 && Area(-170,-94,207,261)>1000 && Area(-530,-300,-31,64)>2700,
            "岩拱上缘不透明，桥洞和环形湖有独立可见的液面");
        t.Check(Area(113,220,-66,-12)>200 && Area(118,250,5,52)>280 && Area(156,282,75,124)>400 && Area(228,256,135,169)>560,
            "三段落差的熔流各有独立表面");
        // Walk the visible liquid at the lowest level. Bloom and high tide
        // must never be needed to hide a break in the lowest spillway.
        var seen=new bool[map.Water.Length];
        var queue=new System.Collections.Generic.Queue<int>();
        void Visit(int x,int y)
        {
            if(x<110 || x>315 || y< -75 || y>206)return;
            int k=(y-Top)*Width+x-Left;
            if(!seen[k] && map.Water[k]!=0){seen[k]=true;queue.Enqueue(k);}
        }
        for(int x=142;x<=187;x++)Visit(x,-54);
        bool linked=false;
        while(queue.TryDequeue(out int index))
        {
            int x=index%Width+Left,y=index/Width+Top;
            if(y>=200){linked=true;break;}
            Visit(x-1,y);Visit(x+1,y);Visit(x,y-1);Visit(x,y+1);
        }
        t.Check(linked,"最低潮时三段瀑布和主熔池之间有连续的可见岩浆");
        bool mask=true;int sheets=0;
        for(int j=0;j<map.H;j++)
        for(int i=0;i<map.W;i++)
        {
            int k=j*map.W+i;
            if(map.Water[k]==0)continue;
            int row=(int)((j+.5f)*255/map.H+.5f),col=(int)((i+.5f)*255/map.W+.5f);
            int p=4*((LavaSeaAtlas.Coast+row)*256+col);
            mask &= map.MagmaAtlas[p+1]==255 && map.RockAtlas[4*k+3]==0;
            if(map.MagmaAtlas[p+2]!=0)sheets++;
        }
        t.Check(mask && sheets>250,"熔池边界和瀑布纹理完整，岩面不填满熔流");
        var rafts=land.PlaceRafts(map.Water);
        var paths=rafts.Paths.ToArray();
        bool drift=paths.Length>=12 && paths.Length<=s.Rafts;
        foreach(var path in paths)
        {
            float min=2,max=-2;
            for(int k=0;k<210;k++)
            {
                var step=DriftingBasalt.At(path,k*.1f);
                int i=(int)MathF.Floor(step.Center.X)-Left,j=(int)MathF.Floor(step.Center.Y)-Top;
                drift &= map.Water[j*Width+i]!=0 && float.IsFinite(step.Angle);
                min=MathF.Min(min,step.Lift);max=MathF.Max(max,step.Lift);
            }
            drift &= min<-.8f && max>0;
        }
        t.Check(drift && paths.SequenceEqual(land.PlaceRafts(map.Water).Paths),
            "浮岩沿水道运动并完整下沉，折返复用确定性路径");
    }
}
#endif

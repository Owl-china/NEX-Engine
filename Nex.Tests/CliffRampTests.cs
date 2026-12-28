#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;
using Gate = Nex.App.CliffPlateau.Gate;
using RampSurface = Nex.App.TemperateHd.Chunk.RampSurface;

namespace Nex.Tests;

internal static class CliffRampTests
{
    internal static void Run(TestRunner t,TileSetCatalog[] sets)
    {
        t.Check(CliffTerrainRules.Active.CliffSets!=null,"默认坡肩规则首次读取即可使用");
        CheckTemplates(t,sets[1]);
        var saved=CliffRampRules.Loaded;
        var layer=new CliffRampRules().Apply(UnitRules.ParseSections(
            "[CliffRamps]\nProvingGround=downLEFT\nWorld=DownRight, Closed, UpRight, UpLeft, DownLeft"));
        t.Check(layer.ProvingGround==Gate.DownLeft && layer.At(0)==Gate.DownRight && layer.At(1)==Gate.Closed &&
            layer.At(2)==Gate.UpRight && layer.At(3)==Gate.UpLeft && layer.At(4)==Gate.DownLeft &&
            layer.At(5)==Gate.DownRight,"四向坡口 INI 逐层读取并按台地循环");
        foreach(string invalid in new[]{"Up","Down","Left","Right","5","1","UpLeft,UpRight",""})
        {
            var v=layer.Apply(UnitRules.ParseSections($"[CliffRamps]\nProvingGround={invalid}\nWorld=UpLeft,{invalid},DownRight"));
            t.Check(v.ProvingGround==Gate.DownLeft && (invalid=="UpLeft,UpRight" || v.At(0)==Gate.DownRight),
                "无效坡向不得创建新方向 "+invalid);
        }
        var flat=new byte[66,66];
        var discarded=new List<CliffPlateau>();
        var invalidTerrain=new MixedTerrain(flat,sets,discarded,7351);
        t.Check(!invalidTerrain.Plateau(32,32,8,7,(Gate)5,(_,_)=>1) && discarded.Count==0 &&
            flat.Cast<byte>().All(v=>v==0),"拒绝非直坡且不写入半座台地");
        try
        {
            // 与 TMP 高边和地面投影独立核对。dx/dy 是从上端往坡脚走的地图坐标。
            foreach(var (gate,dx,dy,mask) in new[]{
                (Gate.UpLeft,1,0,9),(Gate.DownLeft,0,-1,3),(Gate.UpRight,0,1,12),(Gate.DownRight,-1,0,6)})
            {
                CliffRampRules.Loaded=layer.Apply(UnitRules.ParseSections($"[CliffRamps]\nProvingGround={gate}"));
                var sites=new List<CliffPlateau>();
                var map=WeatherLabMap.Generate(sets[0],sets[1],sets[2],out var h,sites);
                if(sites.Count!=2 || sites[0].Opening!=gate || sites[1].Opening!=Gate.Closed)
                {
                    t.Fail("综合试验场未按配置生成完整台地 "+gate);
                    continue;
                }
                var site=sites[0];
                var ramp=site.Ramp;
                CheckSurface(t,gate,new CliffRamp(9,14,dx,dy,4,6));
                var wall=sites[1];
                t.Check(ramp.DX==dx && ramp.DY==dy && !wall.OnRamp(wall.X,wall.Y) && !wall.Ramp.Open,
                    "坡脚方向与封闭台地 "+gate);
                const int mid=16,n=2*mid+1;
                var world=new GameWorld(n,n);
                var heights=new byte[n*n];
                world.SetTileLevels(heights);
                int marked=0;
                bool valid=true,projection=true;
                for(int y=0;y<n;y++)
                for(int x=0;x<n;x++)
                {
                    int i=site.X+x-mid,j=site.Y+y-mid;
                    var tile=map.Tiles[(i+j-WeatherLabMap.Center)/2*WeatherLabMap.WorldSize+i-j+WeatherLabMap.Center];
                    heights[y*n+x]=tile.Level;
                    var cat=sets[WeatherLabMap.Zone(i,j)];
                    if(!cat.TryResolveTile(tile.TileIndex,out var set,out var id)){valid=false;continue;}
                    if(set==cat.CliffSet)world.FillTerrain(x,y,1,1,TerrainType.Rock);
                    if(!site.OnRamp(i,j))continue;
                    marked++;
                    int run=(i-ramp.X)*dx+(j-ramp.Y)*dy;
                    int lane=(i-ramp.X)*Math.Abs(dy)+(j-ramp.Y)*Math.Abs(dx);
                    var s=WeatherLabSlope.At(h,i,j);
                    valid &= run is >=0 and <4 && lane is >=0 and <4 && ramp.Cell(run,lane)==(i,j) &&
                        tile.Level==3-run && s.Mask==mask && s.Level==tile.Level &&
                        set==cat.RampBase && cat.GetTileVariant(set,id,0)?.Images[0].RampType==(int)gate;
                    foreach(float a in new[]{.125f,.5f,.875f})
                    foreach(float b in new[]{.125f,.5f,.875f})
                    {
                        float u=i+a-ramp.TopX,v=j+b-ramp.TopY;
                        var g=ramp.FromGround(i+a,j+b);
                        var p=ramp.FromScreen(u-v,u+v+TerrainHeight.CliffRise-s.Height(a,b));
                        projection &= g==p && g.Run>=run && g.Run<run+1 && g.Lane>=lane && g.Lane<lane+1;
                    }
                }
                t.Check(valid && marked==16,"四条车道逐格同向、原版坡形与高度无缺格 "+gate);
                t.Check(projection,"地表、坡肩和阴影共用坡面，不发生镜像偏移 "+gate);
                var finder=new Pathfinder(world);
                int ex=mid+12*dx,ey=mid+12*dy;
                bool Via(int x0,int y0,int x1,int y1) =>
                    finder.FindPath(x0,y0,x1,y1,clearance:1) is {} path &&
                    path.Any(p=>site.OnRamp(site.X+p.X-mid,site.Y+p.Y-mid));
                t.Check(Via(mid,mid,ex,ey) && Via(ex,ey,mid,mid),"宽车可以经指定坡口上下崖 "+gate);
                for(int lane=0;lane<4;lane++)
                {
                    var (x,y)=ramp.Cell(1,lane);
                    world.FillTerrain(x-site.X+mid,y-site.Y+mid,1,1,TerrainType.Rock);
                }
                t.Check(finder.FindPath(mid,mid,ex,ey)==null && finder.FindPath(ex,ey,mid,mid)==null,
                    "封住坡口两肩均不能侧穿 "+gate);
                Console.WriteLine($"崖坡 {gate}  通道 {marked} 格  TMP {(int)gate}  角点掩码 {mask}");
            }
        }
        finally { CliffRampRules.Loaded=saved; }
    }


    // Reconstruct level approaches independently of the inverse projection. Force a
    // missing stone sheet so the grade must read correctly even at 1x without assets.
    static void CheckSurface(TestRunner t,Gate gate,CliffRamp r)
    {
        const int levels=TerrainHeight.CliffRise,length=TerrainHeight.SlopesPerCliff;
        int ox=(r.TopX-r.TopY)*30,oy=(r.TopX+r.TopY-1-r.Datum-levels)*15;
        System.Numerics.Vector2 Screen(float run,float lane)
        {
            float x=run*r.DX+lane*r.AcrossX,y=run*r.DY+lane*r.AcrossY;
            float drop=Math.Clamp(run,0,length)*TerrainHeight.SlopeRise;
            return new(ox+30*(x-y),oy+15*(x+y+drop));
        }
        var soil=new System.Numerics.Vector3(94,102,62);
        string missing=System.IO.Path.Combine(AppContext.BaseDirectory,"cliff-test-without-assets");
        foreach(var tier in new[]{QualityLevel.VeryLow,QualityLevel.Low,QualityLevel.Medium,QualityLevel.High,QualityLevel.Ultra})
        {
            var q=GraphicsQuality.Resolve(tier,0,1920,1080);
            int f=q.TerrainFactor;
            var art=new CliffKit(new CliffArt(),q,"tem",missing);
            var surface=new RampSurface(r,art,f,true);
            // A shaded return is already part of the wall. Overlaying the synthetic
            // shoulder again outside the passage used to leave detached rock bars.
            var synthetic=new RampSurface(r,art,f,true,fromTemplate:false);
            int touched=0,original=0,probes=0;
            for(int i=2;i<30;i++)
            foreach(float lane in new[]{-.14f,-.28f,-.43f,r.Lanes+.14f,r.Lanes+.28f,r.Lanes+.43f})
            {
                var at=Screen(i/8f,lane);
                int px=(int)MathF.Floor(at.X*f),py=(int)MathF.Floor(at.Y*f);
                var map=surface.Sample(px,py,soil,default);
                var lab=synthetic.Sample(px,py,soil,default);
                probes++;
                if(map!=soil)touched++;
                if(lab==map)original++;
            }
            t.Check(r.ScreenY==0?touched==0 && original<probes:original==probes,
                $"背坡不再重画崖外岩肩，正坡及试验场沿用原投影 {gate} {tier}");
            bool projected=true;
            for(int i=-8;i<=length*8+8;i++)
            for(int j=-1;j<=r.Lanes*2+1;j++)
            {
                float u=i/8f,v=j*.5f;
                var point=Screen(u,v);
                var at=surface.Project(point.X,point.Y,out _);
                projected&=Math.Abs(at.Run-u)<.0001f && Math.Abs(at.Lane-v)<.0001f;
            }
            t.Check(projected,$"坡顶、坡脚和平地投影一致 {gate} {tier}");
            float Mean(float run)
            {
                float sum=0;
                for(int i=0;i<36;i++)
                {
                    var p=Screen(run+(i%3-1)*.052f,.74f+(r.Lanes-1.48f)*(i/3+.5f)/12);
                    var c=surface.Sample((int)MathF.Floor(p.X*f),(int)MathF.Floor(p.Y*f),soil,default);
                    sum+=c.X*.27f+c.Y*.63f+c.Z*.10f;
                }
                return sum/36;
            }
            float high=Mean(.05f),low=Mean(length-.18f),middle=Mean(length*.5f);
            t.Check(high>middle+6 && middle>low+5,$"无增强图仍可区分坡顶、坡面和坡脚 {gate} {tier} {high:F0}/{middle:F0}/{low:F0}");
            // Compare an unclipped reference with the clipped samples in four uneven
            // neighbouring blocks. Vary the cut relative to the peak and use negative X.
            var center=Screen(length*.5f,r.Lanes*.5f);
            int sx=(int)center.X-17,sy=(int)center.Y+7;
            bool stable=true;
            var clear=new CliffKit(new CliffArt{Relief=0,Shade=0,Margins=0,Debris=0},q,"tem",missing);
            var off=new RampSurface(r,clear,f,true);
            for(int ay=-1;ay<=0;ay++)
            for(int ax=-1;ax<=0;ax++)
            {
                int x=(sx+ax*297)*f,y=(sy+ay*188)*f;
                var clip=RampSurface.Bounds(r,x,y,297*f,188*f,f);
                var part=new RampSurface(r,art,f,true);
                for(int j=0;j<188*f;j+=5*f+1)
                for(int i=0;i<297*f;i+=5*f+1)
                {
                    var actual=i>=clip.X0 && i<clip.X1 && j>=clip.Y0 && j<clip.Y1
                        ?part.Sample(x+i,y+j,soil,default):soil;
                    stable &= actual==surface.Sample(x+i,y+j,soil,default) && off.Sample(x+i,y+j,soil,default)==soil;
                }
            }
            t.Check(stable,$"四块拼接与完整坡面一致，关闭各项后保持原地色 {gate} {tier}");
        }
    }

    // 取本地 TMP 按原图相对坐标拼装，特意覆盖背坡两块中的一排通道。
    // 修补格不能变成新的方向，纯收头不能独立构成坡口。
    private static void CheckTemplates(TestRunner t,TileSetCatalog catalog)
    {
        const int n=32,datum=6;
        var terrain=new CliffTerrainRules();
        var disabled=terrain.Apply(UnitRules.ParseSections("[CliffTerrain]\nSpecialCliffs=0"));
        var family=catalog.GetSet(catalog.SlopeSetPieces)?.FileName;
        foreach(var (gate,x,y,dx,dy,parts) in new[]{
            (Gate.UpLeft,10,12,1,0,new[]{(4,10,10),(3,10,15)}),
            (Gate.UpRight,12,10,0,1,new[]{(1,10,10),(2,15,10)}),
            (Gate.DownLeft,12,13,0,-1,new[]{(5,10,10),(6,15,10),(7,16,12)}),
            (Gate.DownRight,13,12,-1,0,new[]{(8,10,10),(9,10,15),(10,12,16)})})
        {
            var world=new GameWorld(n,n);
            var z=new byte[n*n];
            world.SetTileLevels(z);
            var expected=new CliffRamp(x,y,dx,dy,4,datum);
            for(int run=-1;run<=4;run++)
            for(int lane=0;lane<4;lane++)
            {
                var (i,j)=expected.Cell(run,lane);
                z[j*n+i]=(byte)(datum+Math.Clamp(3-run,0,4));
            }
            var active=new CliffRampTemplates();
            var single=new CliffRampTemplates();
            int shoulder=0;
            bool correct=true;
            foreach(var (id,a,b) in parts)
            {
                var tmp=catalog.GetTileVariant(catalog.SlopeSetPieces,id-1,0)!;
                for(int k=tmp.Images.Count-1;k>=0;k--)
                {
                    var im=tmp.Images[k];
                    if(im.IsEmpty)continue;
                    int i=a+k%tmp.Width,j=b+k/tmp.Width;
                    if((id==6 || id==9) && expected.Contains(i,j))continue;
                    var tile=new MapTileEntry{X=(short)i,Y=(short)j,Level=(byte)(datum+im.Height),SubTileIndex=(byte)k};
                    z[j*n+i]=tile.Level;
                    active.Register(tmp,tile);
                    bool rock=im.TerrainType==15 && terrain.IsCliffSet(family);
                    if(id==parts[0].Item1)single.Register(tmp,tile);
                    correct &= rock==(im.TerrainType==15) && !disabled.IsCliffSet(family);
                    if(rock){world.FillTerrain(i,j,1,1,TerrainType.Rock);shoulder++;}
                }
            }
            t.Check(shoulder>0 && correct,"坡肩按现有岩地规则切换 "+gate);
            t.Check(active.Resolve(world).SequenceEqual(new[]{expected}) && single.Resolve(world).Length==0,
                "原版坡口配对及残缺图块回退 "+gate);
            var finder=new Pathfinder(world);
            bool direct=true;
            for(int lane=0;lane<4;lane++)
            {
                var (ax,ay)=expected.Cell(-1,lane);
                var (bx,by)=expected.Cell(4,lane);
                direct &= finder.FindPath(ax,ay,bx,by)?.Count==5 && finder.FindPath(bx,by,ax,ay)?.Count==5;
            }
            t.Check(direct,"原版四车道逐条双向可达 "+gate);
            var (mx,my)=expected.Cell(2,1);
            z[my*n+mx]++;
            t.Check(active.Resolve(world).Length==0,"中间断级时不跨越地形绘制直坡 "+gate);
        }
    }
}
#endif

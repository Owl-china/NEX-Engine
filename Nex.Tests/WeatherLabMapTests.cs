#if NEX_BETA
using System;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class WeatherLabMapTests
{
    private static void CheckIceMotion(TestRunner t,WaterDepthMap sea,PolarSea ice)
    {
        var floe=ice.Pieces.First(p=>!p.Berg && !p.Attached && MathF.Abs(p.Radius-2.12f)<.001f);
        var start=new Vector2(floe.X,floe.Y);
        var water=new WakeField();
        var profile=new HullProfile(1.27f,.30f,1.2f);
        IceDrift NewDrift()=>new(sea,[floe]);
        var all=new IceDrift(sea,ice.Pieces);
        t.Check(all.Bodies.Count==ice.Pieces.Count(p=>!p.Attached&&!p.Berg),"浮冰模拟不包含岸冰与冰山");
        var d=NewDrift();
        var contact=new IceDrift.Hull(start-new Vector2(2.67f,0),0,profile,2.65f,37);
        var other=contact with{Id=51};
        foreach(var first in new[]{contact,other})
        {
            var ordered=NewDrift();
            var second=first.Id==contact.Id?other:contact;
            var away=contact with{Center=start-new Vector2(20,0)};
            ordered.Advance(1f/60,[away,away,away],water);
            ordered.Advance(0,[first,second],water);
            ordered.Advance(1f/60,[],water);
            t.Check(ordered.Hits.Count==0 && ordered.Fractures==0 && ordered.Bodies[0].Position==start,
                "暂停和空船队不产生接触");
            ordered.Advance(1f/60,[first,second],water);
            t.Check(ordered.Fractures==1 && ordered.Hits.Count==1 && ordered.Hits[0].Id==first.Id,
                $"缩小船队并调整顺序后，先碰撞的舰船 {first.Id} 获得破冰反馈");
            ordered.Advance(1f/60,[away],water);
            t.Check(ordered.Hits.Count==0 && ordered.Fractures==1,
                "船只离开后不复用上一步的碰撞数据");
        }
        d.Advance(0,[contact],water);
        t.Check(d.Contacts==0 && d.Bodies[0].Position==start,"暂停时不施加破冰冲量");
        d.Advance(1f/30,[contact],water);
        t.Check(d.Fractures==1 && d.Bodies.Count==4 && d.Bodies.Select(b=>b.Part).Distinct().Count()==4 &&
            d.Hits.Count==1 && d.Hits[0].Id==37 && d.Chips.Count>0,"高速正撞沿原冰面分裂并只反馈给撞击舰船");
        var impact=d.Hits[0];
        t.Check(d.Bodies.Any(b=>b.Velocity.Y<0)&&d.Bodies.Any(b=>b.Velocity.Y>0),"破冰后冰块分向两舷");
        for(int j=0;j<150;j++)d.Advance(1f/30,[],water);
        t.Check(d.Hits.Count==0 && d.Chips.Count==0 && d.Bodies.All(b=>b.Velocity.Length()<.02f &&
            sea.DepthAt(b.Position.X,b.Position.Y)>0 && !ice.Blocked((int)b.Position.X,(int)b.Position.Y)),
            "散落碎冰消退，主体停留水中");
        var slow=NewDrift();
        slow.Advance(.08f,[contact with{Speed=.6f}],water);
        t.Check(slow.Fractures==0 && slow.Bodies.Count==1 && slow.Bodies[0].Position!=start,"低速只推冰");
        var graze=NewDrift();
        graze.Advance(.08f,[contact with{Center=start-new Vector2(.81f,1.79f)}],water);
        t.Check(graze.Fractures==0 && graze.Bodies[0].Position.Y>start.Y && graze.Bodies[0].Spin>0,"高速擦舷偏转不破裂");
        var small=new IceDrift(sea,[floe with{Radius=.3f}]);
        small.Advance(.06f,[contact with{Center=start-new Vector2(1.31f,0)}],water);
        t.Check(small.Contacts==1 && small.Fractures==0 && small.Bodies.Count==1,"小块浮冰不会反复分裂");
        water.Begin(0,sea);
        water.IceImpact(impact,0);
        water.Begin(.24f,sea);
        t.Check(water.TileCount>0,"冰板破裂后余波继续传播");
        water.Reset();
        var wakeOnly=NewDrift();
        water.Begin(0,sea);
        water.Displace(start-new Vector2(profile.Length+.07f,.16f),0,profile,2.7f,0,0,false);
        wakeOnly.Advance(.1f,[],water);
        t.Check(wakeOnly.Contacts==0 && wakeOnly.Bodies[0].Velocity.Length()>.001f,"无直接碰撞时浮冰仍受波峰影响");
    }

    private static void CheckTrenches(TestRunner t, GameWorld world, bool[] valid)
    {
        int n=world.Width;
        static bool Temperate(int x,int y)=>WeatherLabMap.Zone(x,y)==1;
        var baseline=new WaterDepthMap(world,valid,warmAt:Temperate,sites:WeatherLabMap.DeepSites);
        var lab=new WaterDepthMap(world,valid,warmAt:Temperate,trenchDistance:WeatherLabMap.TrenchDistance,sites:WeatherLabMap.DeepSites);
        var ocean=WeatherOceanSite.Sites;
        t.Check(ocean.Count==25 && ocean.Count(s=>s.Stage>=28)==5,
            "综合试验场有二十处海底地形和五处不同时期的沉船");
        t.Check(ocean.Select((site,i)=>site.Stage==8+i && site.Number==3+i).All(x=>x),
            "综合试验场图鉴编号与海床贴图一致");
        var connected=OuterShelf.ConnectedSea(lab);
        bool Open(int u,int v)=>connected[WeatherLabMap.Center+(u+v)/2+(WeatherLabMap.Center+(v-u)/2)*n];
        t.Check(Open(0,-388)&&Open(210,-250)&&Open(372,-396)&&!Open(-370,176)&&!Open(86,134)&&!Open(174,382),
            "连通海域保留陆架，绿洲和内陆湖独立显示湖底");
        var groups=OceanRegion.All;
        var prevShade=MarineShadow.At(0);
        bool gradual=true;
        for(int i=1;i<=100;i++){
            var shade=MarineShadow.At(i*.01f);
            gradual &= shade.Scale<prevShade.Scale && shade.Opacity<=prevShade.Opacity && shade.Opacity>=0 &&
                       shade.Offset>prevShade.Offset && shade.Softness>prevShade.Softness;
            prevShade=shade;
        }
        t.Check(gradual && MarineShadow.At(.01f).Opacity>.56f && MarineShadow.At(.75f).Opacity==0,
            "舰影贴近浅水船底，随水深缩小变淡，深渊无投影");
        for(int facing=0;facing<8;facing++){
            var (u,v)=OuterShelf.Views[facing];
            var nrm=OuterShelf.Normal(u,v);
            float turn=facing*MathF.PI/4;
            var direction=new Vector2(MathF.Sin(turn),-MathF.Cos(turn));
            var node=WeatherLabMap.Center;
            int zx=node+(u+v)/2,zy=node+(v-u)/2;
            var side=OuterShelf.Field(zx-zy,zx+zy+1-2*node)<0 ? WaterKind.Coastal : WaterKind.Ocean;
            t.Check(lab.KindAt(zx,zy)==side && Math.Abs(OuterShelf.Field(u,v))<2.3f &&
                Vector2.Dot(nrm,direction)>.922f && OuterShelf.Field(u+8*direction.X,v+8*direction.Y)>0 &&
                OuterShelf.Field(u-8*direction.X,v-8*direction.Y)<0,
                $"实景外缘 {OuterShelf.Names[facing]} ({u},{v}) 法线 {nrm}");
        }
        int oceanCells=0,edgeCells=0,interior=0;
        for(int u=-496;u<=496;u+=4)
        for(int v=-496;v<=496;v+=4){
            float d=OuterShelf.Field(u,v);
            if(d<7)continue;
            oceanCells++;
            if(v<=-342)edgeCells++;
            if(v>-325)interior++;
        }
        t.Check(interior==0 && edgeCells>oceanCells*.94f && edgeCells>5950,
            $"深海主要沿开放外缘分布 {edgeCells}/{oceanCells}，内陆误入 {interior}");
        int width=0,columns=0,nearShore=0,narrow=500,wide=0,sides=0;
        for(int u=-498;u<=498;u+=2){
            {
                int w=0;
                while(w<180 && OuterShelf.Field(u,-499+w)>0)w++;
                width+=w;columns++;
                narrow=Math.Min(narrow,w);wide=Math.Max(wide,w);
                if(Math.Abs(u)>=410)sides=Math.Max(sides,w);
            }
            for(int v=-498;v<=-300;v+=2){
                if(OuterShelf.Field(u,v)<-16)continue;
                // Search a 60 half-cell radius against actual islands, mainland and beach.
                for(int i=-60;i<=60;i+=4)for(int j=-60;j<=60;j+=4){
                    if(i*i+j*j>3600 || Math.Abs(u+i)>498 || v+j < -498)continue;
                    int x=WeatherLabMap.Center+(u+i+v+j)/2,y=WeatherLabMap.Center+(v+j-u-i)/2;
                    if(valid[y*n+x] && lab.KindAt(x,y) is WaterKind.None or WaterKind.Beach)nearShore++;
                }
            }
        }
        Console.WriteLine($"北侧深海平均宽 {width/(float)columns:F1} 半格，近岸冲突 {nearShore}");
        t.Check(nearShore==0 && width/(float)columns>104 && wide-narrow>80 && sides<95,"北侧深海加宽，两侧后退并保留不规则岬角");
        int floorLeaks=0,abyss=0;
        for(int k=0;k<valid.Length;k++){
            if(!valid[k])continue;
            int x=k%n,y=k/n;
            float d=OuterShelf.Field(x-y,x+y+1-2*WeatherLabMap.Center);
            if(d<0)continue;
            abyss++;
            if(lab[x,y].Bed!=Seabed.Sand || lab.OpeningAt(x,y)!=null || lab.KindAt(x,y)!=WaterKind.Ocean)floorLeaks++;
        }
        Console.WriteLine($"外海 {abyss} 格，崖外地貌 {floorLeaks} 格，宽度范围 {narrow}–{wide} 半格，两侧最宽 {sides}");
        t.Check(abyss>49000 && floorLeaks==0,"整张地图崖外不得存在海沟、海洞、深坑或生物群落");
        var patches=groups.SelectMany(r=>r.Parts).ToArray();
        t.Check(groups.Length==20 && groups.Select(r=>r.Profile).Order().SequenceEqual(Enumerable.Range(1,20))
            && groups.Select(r=>r.Shallow).Distinct().Count()==20 && groups.Select(r=>r.Middle).Distinct().Count()==20,
            "二十条航线各有一种浅海和中海地形");
        t.Check(groups.Count(r=>r.Parts.Length>=2)==9 && groups.Select(r=>r.Anchor).Distinct().Count()==20,
            "九组原有混合景观和十一组自然剖面互不覆盖");
        foreach(var route in groups){
            var center=ocean[route.Anchor-8];
            if(route.Profile is 2 or 3 or 15 or 19)
                t.Check(center.U-33>WeatherLabMap.West && center.U+33<WeatherLabMap.East,route.Name+" 暖水生态限常温区");
            t.Check(Enumerable.Range(-8,17).All(y=>route.Break(y)+3<route.Boundary(y)),route.Name+" 浅海过渡先于陆架");
        }
        t.Check(patches.Select(p=>p.Art).Order().SequenceEqual(Enumerable.Range(8,25)) &&
            patches.All(p=>p.Scale>=.29f && p.Scale<=.52f),"原有二十五种地形均缩小且无遗漏");
        t.Check(OceanRegion.Installed.Length==24 && OceanRegion.Extra.SelectMany(r=>r.Parts).Select(s=>s.Art).SequenceEqual(new[]{3,5,6,7}),"早期海底山脉、黑烟囱、火山弧和裂谷已合入");
        t.Check(ocean[29-8].Clear(lab),"黑涡眼避开陆地、海沟和海洞");
        var live=OceanRegion.Installed.Select(r=>ocean[r.Anchor-8]).ToArray();
        foreach(var r in groups)
        {
            t.Check(Enumerable.Range(-30,61).All(v=>float.IsFinite(r.Boundary(v))) &&
                r.Boundary(0)>-10 && r.Boundary(0)<19,r.Name+" 航线横跨大陆架边缘");
        }
        foreach(var site in live)
        {
            if(site.Thermal)t.Check(OuterShelf.Field(site.U,site.V) is <-34 and >-69 && site.V<=-300,
                site.Name+" 位于陆架内侧的中海火山区");
            t.Check(OuterShelf.Field(site.U,site.V)<-34,site.Name+" 中心避开外海陡坡");
            t.Check(site.Clear(lab),site.Name+" 位于深水区，避开海洞、断沟和浅水群落");
            t.Check(live.All(other=>site.Stage==other.Stage || Math.Abs(site.U-other.U)>66 ||
                Math.Abs(site.V-other.V)>66),site.Name+" 与其他观测区保持净距");
        }
        var coral=new int[3];
        var grass=new int[3];
        bool edges=true;
        for(int p=0;p<valid.Length;p++)
        {
            int x=p%n,y=p/n;
            var bed=lab[x,y].Bed;
            if(bed is not (Seabed.Coral or Seabed.Grass))continue;
            (bed==Seabed.Coral?coral:grass)[WeatherLabMap.Zone(x,y)]++;
            for(int j=y-1;j<=y+1;j++)
            for(int i=x-1;i<=x+1;i++)
                if((uint)i<n && (uint)j<n && valid[j*n+i])edges&=Temperate(i,j);
        }
        Console.WriteLine($"综合试验场（沙漠、常温、雪地）珊瑚礁 {string.Join("/",coral)}  海草床 {string.Join("/",grass)}");
        t.Check(coral[1]>0 && grass[1]>0 && edges,"珊瑚礁、海草床和插值范围只在常温带");
        var pending=new System.Collections.Generic.Stack<int>();
        var visited=new bool[valid.Length];
        (int Area,int Count,int Largest) Measure(WaterDepthMap sea)
        {
            Array.Clear(visited);
            int area=0,count=0,largest=0;
            for(int p=0;p<valid.Length;p++)
            {
                if(visited[p] || sea[p%n,p/n].Bed!=Seabed.Trench)continue;
                int size=0;
                count++;
                pending.Push(p);
                visited[p]=true;
                while(pending.TryPop(out int k))
                {
                    size++;
                    for(int dy=-1;dy<=1;dy++)
                    for(int dx=-1;dx<=1;dx++)
                    {
                        int x=k%n+dx,y=k/n+dy,i=y*n+x;
                        if((uint)x>=n || (uint)y>=n || visited[i] || sea[x,y].Bed!=Seabed.Trench)continue;
                        visited[i]=true;
                        pending.Push(i);
                    }
                }
                area+=size;
                largest=Math.Max(largest,size);
            }
            return (area,count,largest);
        }
        var before=Measure(baseline);
        var after=Measure(lab);
        Console.WriteLine($"综合试验场海沟（格数、段数、最大单段） {before} → {after}");
        t.Check(after.Count==11 && after.Count<before.Count,"实验室保留十一条短沟，支缝连续");
        t.Check(after.Area<before.Area/4 && after.Largest<before.Largest/4,"实验室海沟总面积及单段面积缩小");
        var (px,py)=WeatherLabMap.PitSite;
        t.Check(lab.Pit is {} pit && (int)pit.X==px && (int)pit.Y==py && lab[px,py].Bed==Seabed.Sinkhole,"海坑镜头对准坑心");
        bool same=true,open=true;
        int caves=0,remote=0,hole=0;
        for(int i=0;i<valid.Length;i++)
        {
            var a=baseline[i%n,i/n];
            var b=lab[i%n,i/n];
            int x=i%n,y=i/n;
            if(lab.OpeningAt(x,y) is {IsPit:false} c && x==(int)c.X && y==(int)c.Y)
            {
                caves++;
                if(Math.Abs(x-y+452)<18 && Math.Abs(x+y-648)<17)remote++;
                open&=b.Bed==Seabed.SeaCave;
            }
            if(lab.OpeningAt(x,y) is {} opening && x==(int)opening.X && y==(int)opening.Y)
            {
                int r=(int)opening.Radius+3;
                for(int j=-r;j<=r;j++)
                for(int k=-r;k<=r;k++)
                    if(j*j+k*k<=r*r)open&=lab[x+k,y+j].Bed!=Seabed.Trench;
            }
            if(b.Bed==Seabed.Sinkhole)
            {
                hole++;
                open&=b.Kind==WaterKind.Coastal && lab.OpeningAt(x,y)==lab.Pit &&
                    lab.Speed(x,y,MarineAccess.LargeShip)==1;
            }
            if(a.Bed is Seabed.Sinkhole or Seabed.SeaCave)a=a with {Bed=Seabed.Sand};
            if(b.Bed is Seabed.Sinkhole or Seabed.SeaCave)b=b with {Bed=Seabed.Sand};
            if(a.Bed==Seabed.Trench)a=a with {Bed=Seabed.Sand};
            if(b.Bed==Seabed.Trench)b=b with {Bed=Seabed.Sand};
            if(a!=b){same=false;break;}
        }
        t.Check(same,"调小海沟不影响其他海床及水深");
        Console.WriteLine($"综合试验场海底洞穴 {caves}  远洋镜头 {remote}  深海坑洞 {hole} 格");
        t.Check(caves>=3 && remote>=2 && hole>300 && open,"多处海洞和单个深水坑，保留舰艇通行");
    }

    private static void CheckMixedHeights(TestRunner t)
    {
        t.Check(TerrainHeight.SlopeRise==1 && TerrainHeight.CliffRise==4 &&
            TerrainHeight.CliffLevel(TerrainHeight.CliffLevel(0,true),true)==8,"两段悬崖累计八级");
        // 从二级平台出发，唯一通道为崖旁的四段连续坡。逐段检查接缝和格心采样。
        var world=new GameWorld(8,6);
        var levels=new byte[48];
        var kinds=new FoundationKind[48];
        world.FillTerrain(0,0,8,6,TerrainType.Rock);
        world.FillTerrain(1,2,6,1,TerrainType.Clear);
        world.FillTerrain(1,3,1,1,TerrainType.Clear);
        world.FillTerrain(6,3,1,1,TerrainType.Clear);
        levels[17]=levels[25]=TerrainHeight.CliffLevel(2,false);
        levels[22]=levels[30]=TerrainHeight.CliffLevel(2,true);
        levels[27]=2;
        levels[28]=6;
        for (int i=0; i<4; i++)
        {
            levels[18+i]=(byte)(2+i);
            kinds[18+i]=FoundationKind.Slope;
            var ramp=WeatherLabSlope.FromMask(2+i,6);
            t.Check(ramp.Height(0,.5f)==2+i && ramp.Height(.5f,.5f)==2.5f+i &&
                ramp.Height(1,.5f)==3+i,"四段坡的端点和格心连续 "+i);
        }
        world.SetTileLevels(levels,kinds);
        var finder=new Pathfinder(world);
        t.Check(world.LevelAt(6,2)==6 && !world.CanStep(3,3,4,3) && !world.CanStep(4,3,3,3),
            "二级台地的单段悬崖连接六级平台");
        t.Check(world.CanPlace(6,2,1,2) && !world.CanPlace(2,2,1,1) &&
            !world.CanPlace(4,3,1,1),"可在平台建造，普通斜坡与崖壁不可建造");
        t.Check(finder.FindPath(1,3,6,3) is {} up && finder.FindPath(6,3,1,3) is {} down &&
            Enumerable.Range(2,4).All(x=>up.Contains((x,2)) && down.Contains((x,2))),
            "四段坡道连接崖底崖顶，双向可达");
    }

    private static void CheckRampEdges(TestRunner t)
    {
        // 每个坡形与右下、左下所有可能的邻格共边，逐列验证不能漏一行或盖两遍。
        for (int mask=0; mask<16; mask++)
        {
            var ramp = new WeatherLabSlope(mask>>3,mask>>2&1,mask>>1&1,mask&1);
            if (mask is >0 and <15)
                t.Check(WeatherLabSlope.FromMask(0,WeatherLabSlope.MaskForRamp(WeatherLabSlope.Templates[mask]))==ramp,
                    $"原版与生成图的坡形一致 {mask}");
            // 正投影与反投影必须落在同一高度，尤其是背坡和两种鞍形。
            float error=0;
            for (int i=0;i<=16;i++)
            for (int j=0;j<=16;j++)
            {
                float u=i/16f,v=j/16f;
                float z=ramp.Height(u,v);
                float back=ramp.ProjectedHeight(30*(1+u-v),15*(u+v-z));
                error=Math.Max(error,Math.Abs(z-back));
                var raised=WeatherLabSlope.FromMask(4,mask);
                float lift=(z+4)*.5f;
                error=Math.Max(error,Math.Abs(lift-raised.RayLift(u-lift,v-lift)));
            }
            t.Check(error<.0001f, $"坡面纹理与物体落点一致 {mask}");
            int pixels=0;
            for (int x=0; x<60; x++)
            {
                var (top,end)=ramp.Column(x);
                if (end<top || top < -15 || end>30) { t.Fail($"坡面翻转 {mask}/{x}"); return; }
                pixels+=end-top;
                for (int free=0; free<4; free++)
                {
                    var next = x<30
                        ? new WeatherLabSlope(ramp.Left,ramp.Bottom,free>>1,free&1)
                        : new WeatherLabSlope(ramp.Right,free>>1,free&1,ramp.Bottom);
                    float along=(x%30+.5f)/30;
                    float here=x<30 ? ramp.Height(along,1) : ramp.Height(1,1-along);
                    float there=x<30 ? next.Height(along,0) : next.Height(0,1-along);
                    if (Math.Abs(here-there)>.0001f || end != 15+next.Column((x+30)%60).Start)
                    {
                        t.Fail($"坡面接缝 {mask}/{x}/{free}");
                        return;
                    }
                }
            }
            t.Check(pixels>0 && (mask is not (0 or 15) || pixels==900), $"坡面有效面积 {mask}");
        }
    }

    public static void Run(TestRunner t)
    {
        CheckRampEdges(t);
        CheckMixedHeights(t);
        // 没有显式角点的普通地图：横穿陡坡、岸边和地图外沿。
        var slopeWorld = new GameWorld(12,12);
        var heights = new byte[144];
        var valid = new bool[144];
        for(int y=0;y<12;y++)
        for(int x=0;x<12;x++)
        {
            valid[x+12*y]=x>0;
            heights[x+12*y]=(byte)(x==0 ? 15 : x<5 ? 0 : x<8 ? 1 : 7);
        }
        slopeWorld.SetTileLevels(heights);
        slopeWorld.FillTerrain(4,3,1,1,TerrainType.Water);
        var grid=WeatherSurfaceGrid.FromLevels(slopeWorld,valid);
        t.Check(grid[1,4]==0 && grid[5,3]==0 && grid[5,4]==0, "雪层忽略图外高度，水边与水面相接");
        t.Check(grid[5,7]==1 && grid[6,7]==1 && grid[4,7]==0, "升坡共用一条边，无半格露底");
        bool folded=false;
        for(int y=0;y<12;y++)
        for(int x=1;x<12;x++) folded |= grid[x+1,y+1]-grid[x,y]>=2;
        t.Check(!folded && slopeWorld.LevelAt(8,8)==7, "陡坡雪层不翻折，不改变逻辑高度");
        t.Equal(10, WeatherLabMap.Sites.Count, "综合试验场保留原镜头并追加环崖");
        // 在观测站、两条气候带边界和丘陵跨格采样，防止恢复为整格选一种材质。
        var surface = new WeatherLabSurface();
        foreach (int center in new[] { WeatherLabMap.West, 0, 126, WeatherLabMap.East })
        {
            int sandEdges = 0, soilEdges = 0;
            float jump = 0;
            for (int u=center-32; u<=center+32; u++)
            for (int v=40; v<=300; v+=3)
            {
                int px=u*30, py=(2*WeatherLabMap.Center+v)*15;
                var m = surface.At(px,py);
                if (m.W > 0) continue;
                if (m.X is > .15f and < .65f) sandEdges++;
                if (m.Z is > .15f and < .85f) soilEdges++;
                jump = Math.Max(jump, Vector4.Distance(surface.At(px-.01f,py),surface.At(px+.01f,py)));
                jump = Math.Max(jump, Vector4.Distance(surface.At(px,py-.01f),surface.At(px,py+.01f)));
            }
            t.Check(sandEdges > 100 && soilEdges > 100, $"草土沙混合带 u={center}");
            t.Check(jump < .002f, $"跨格地表连续 u={center}");
        }
        if (Ra2AssetLibrary.FindGameDirectory() is not { } path) return;
        using var library = Ra2AssetLibrary.Open(path);
        TileSetCatalog Load(string ini, string ext) =>
            TileSetCatalog.Load(library, ini, ext) ?? TileSetCatalog.Load(library, "temperat.ini", ext)!;
        TileSetCatalog[] sets = [Load("desert.ini", ".des"), Load("temperat.ini", ".tem"), Load("snow.ini", ".sno")];
        CliffRampTests.Run(t,sets);
        // 沙漠当前没有自然生成第十种坡形，仍需逐一校验三个剧场的全部方向。
        foreach (var catalog in sets)
        for (int mask=1; mask<=14; mask++)
        {
            int id = WeatherLabSlope.Templates[mask];
            var tile = catalog.GetTileVariant(catalog.RampBase,id-1,0);
            t.Check(tile is { Width:1, Height:1 } && !tile.Images[0].IsEmpty && tile.Images[0].RampType == id,
                $"{catalog.Extension} 坡形 {mask} 模板 {id}");
        }
        var plateaus=new System.Collections.Generic.List<CliffPlateau>();
        var map = WeatherLabMap.Generate(sets[0], sets[1], sets[2], out var corners,plateaus);
        t.Check(plateaus.Count==2 && plateaus.Count(p=>p.Opening==CliffPlateau.Gate.Closed)==1,"两种台地均已生成");
        t.Equal(500, map.Width, "宽");
        t.Equal(500, map.Height, "高");
        t.Equal(499500, map.Tiles.Count, "有效地块");
        const int n = WeatherLabMap.WorldSize, mid = WeatherLabMap.Center;
        t.Equal(n+1, corners.GetLength(0), "积雪顶点列数");
        t.Equal(n+1, corners.GetLength(1), "积雪顶点行数");
        t.Equal("综合试验场",map.Name,"综合试验场使用正式地图名");
        var terrain = new WeatherLabSurface(corners,map:map,desert:sets[0]) { Plateaus=plateaus.ToArray() };
        int desertSlopes=0, duneSlopes=0, rockySlopes=0;
        double duneArea=0;
        int[] light = new int[3], shadow = new int[3];
        var cells = new MapTileEntry?[n,n];
        var levels = new byte[n*n];
        var kinds = new FoundationKind[n*n];
        int water = 0, slopes = 0, cliffs = 0, lastRow = -1;
        var world = new GameWorld(n,n);
        world.FillTerrain(0,0,n,n,TerrainType.Rock);
        world.SetTileLevels(levels, kinds);
        foreach (var tile in map.Tiles)
        {
            int x = tile.X, y = tile.Y, row = (x+y-mid)/2;
            var catalog = sets[WeatherLabMap.Zone(x,y)];
            if (x+y < 499 || x+y > 1498 || Math.Abs(x-y)>499 || cells[x,y] != null || row < lastRow ||
                !catalog.TryResolveTile(tile.TileIndex, out var set, out var index) ||
                catalog.GetTileVariant(set,index,0) is not {} tmp ||
                (set!=catalog.CliffSet && tmp is not { Width:1, Height:1 }))
            {
                t.Fail($"坐标、渲染行序或瓦片非法 {x},{y}");
                return;
            }
            lastRow = row;
            cells[x,y] = tile;
            levels[y*n+x] = tile.Level;
            if (set==catalog.CliffSet)
            {
                cliffs++;
                world.FillTerrain(x,y,1,1,TerrainType.Rock);
                t.Check(tile.SubTileIndex<tmp.Images.Count && !tmp.Images[tile.SubTileIndex].IsEmpty && tile.Level==tmp.Images[tile.SubTileIndex].Height &&
                    !world.IsPassable(x,y) && !world.CanPlace(x,y,1,1),"崖块按模板落地且不可通行、建造");
                continue;
            }
            bool sea = set == catalog.WaterSet;
            world.FillTerrain(x,y,1,1,sea ? TerrainType.Water : TerrainType.Clear);
            // 与雪层相同的顶、右、底、左四角。上下投影间距必须为正，否则两个三角会反向重叠。
            int a = corners[x,y], b = corners[x+1,y], c = corners[x+1,y+1], d = corners[x,y+1];
            int lo = Math.Min(Math.Min(a,b), Math.Min(c,d)), hi = Math.Max(Math.Max(a,b), Math.Max(c,d));
            if (hi>WeatherLabMap.MaxLevel || lo != tile.Level || hi-lo > 1 || 2+a-c <= 0 || (sea && hi != 0) ||
                (hi > lo) != (set == catalog.RampBase))
            {
                t.Fail($"雪层与地形角点不一致 {x},{y}");
                return;
            }
            if (sea) water++;
            if (sea && tile.Level != 0) { t.Fail("水面高差"); return; }
            kinds[y*n+x] = terrain.FoundationAt(x, y, WeatherLabMap.Zone(x,y) == 0);
            if (set != catalog.RampBase && world.CanPlace(x,y,1,1) != !sea)
            {
                t.Fail($"水面或平台建造判定错误 {x},{y}");
                return;
            }
            if (set == catalog.RampBase)
            {
                var ramp = WeatherLabSlope.At(corners,x,y);
                int zone = WeatherLabMap.Zone(x,y);
                if (ramp.Mask is <1 or >14 || catalog.GetSet(set)?.FileName.ToLowerInvariant() != "slope" ||
                    catalog.GetTileVariant(set,index,0)!.Images[0].RampType != WeatherLabSlope.Templates[ramp.Mask])
                {
                    t.Fail($"坡形与剧场模板不匹配 {zone}/{index}/{ramp.Mask}");
                    return;
                }
                terrain.At((x-y)*30,(x+y-(a+c)*.5f)*15,out float shade);
                float cover=terrain.DuneCoverage((x-y)*30,(x+y-(a+c)*.5f)*15);
                if (world.CanPlace(x,y,1,1) != (zone==0 && cover>=.5f && !plateaus.Any(s=>s.OnRamp(x,y))))
                {
                    t.Fail($"普通坡与沙丘判定错误 {x},{y}");
                    return;
                }
                if (zone==0)
                {
                    desertSlopes++;
                    if (terrain.RockCoverage((x-y)*30,(x+y-(a+c)*.5f)*15)>=.5f) rockySlopes++;
                    if (cover>=.5f) duneSlopes++;
                    duneArea+=cover;
                }
                else if (cover!=0) { t.Fail("沙丘越过沙漠边界"); return; }
                if (shade>.04f) light[zone]++;
                if (shade<-.04f) shadow[zone]++;
                slopes++;
            }
        }
        for (int i=0; i<3; i++)
        {
            t.Check(light[i]>0 && shadow[i]>0, "双向坡面受光 "+sets[i].Extension);
        }
        t.Equal((int)MathF.Round(.3f*desertSlopes),duneSlopes,"沙漠坡格中三成为沙丘");
        t.Check(Math.Abs(duneArea/desertSlopes-.3)<.01,"计入柔化边缘后沙丘仍占约三成");
        t.Check(rockySlopes>0 && rockySlopes<=desertSlopes*.12,"沙漠只保留少量露岩坡");
        Console.WriteLine($"沙漠坡格 {desertSlopes}  岩区 {rockySlopes}  沙丘 {duneSlopes}  缓坡 {desertSlopes-rockySlopes-duneSlopes}");

        bool Continuous(MapTileEntry a, MapTileEntry b) => Math.Abs(a.Level-b.Level)<=1 ||
            world.TerrainAt(a.X,a.Y)==TerrainType.Rock || world.TerrainAt(b.X,b.Y)==TerrainType.Rock;
        t.Check(map.Tiles.All(c =>
            (c.X == 0 || cells[c.X-1,c.Y] is not {} a || Continuous(c,a)) &&
            (c.Y == 0 || cells[c.X,c.Y-1] is not {} b || Continuous(c,b))), "所有可通行坡面连续");
        Console.WriteLine($"综合试验场  崖壁 {cliffs} 格");
        t.Check(water > 200000 && water < 320000, "海陆比例");
        var validTiles=new bool[n*n];
        foreach(var tile in map.Tiles)validTiles[tile.Y*n+tile.X]=true;
        CheckTrenches(t,world,validTiles);
        t.Check(slopes > 0 && map.Tiles.Max(c=>c.Level) == 4, "高地与斜坡");
        LabRanges.Block(world);
        MountainFlightTests.Run(t, n);
        t.Equal(24,LabRanges.Count,"三种气候各四座山脉和四座火山");
        var mountainPaths=new Pathfinder(world);
        for(int i=0;i<LabRanges.Count;i++)
        {
            var (x,y)=LabRanges.Center(i);
            int zone=(i/4) switch {0 or 5=>2,1 or 3=>1,_=>0};
            t.Check(WeatherLabMap.Zone(x,y)==zone && world.TerrainAt(x,y)==TerrainType.Rock &&
                !world.IsPassable(x,y,true,true) && !world.CanPlace(x,y,1,1),"山体不可通行或建造 "+i);
            t.Check(mountainPaths.FindPath(x-15,y+15,x+15,y-15) is {} detour &&
                detour.All(p=>world.IsPassable(p.X,p.Y)) && detour.Any(p=>Math.Abs(p.X+p.Y-x-y)>3),
                "山脚两侧可绕行 "+i);
        }
        WeatherLabMap.Populate(world, Faction.Allied);
        t.Equal(3, world.Structures.Count, "观测站建筑");
        t.Check(world.Units.All(u => u.Owner == Scenario.PlayerOwner) && world.EnemyAi == null, "没有敌军");
        t.Check(world.Units.Where(u => !u.IsAircraft).All(u =>
            (world.TerrainAt((int)u.X,(int)u.Y) == TerrainType.Water) ==
            (u.Type is "lcrf" or "dest" or "carrier" or "aegis" or "sub")), "陆海单位位置");
        foreach (var (label,x,y) in WeatherLabMap.Sites)
            t.Check(cells[x,y] != null, label + " 镜头在图内");

        var finder = new Pathfinder(world);
        var (_,cx,cy)=WeatherLabMap.Sites[8];
        var (_,bx,by)=WeatherLabMap.Sites[9];
        t.Check(world.LevelAt(cx,cy)==4 && world.LevelAt(bx,by)==4 &&
            world.CanPlace(cx-2,cy-2,4,4) && world.CanPlace(bx-2,by-2,4,4),"两座台地均有可建造的四级平台");
        t.Check(world.IsPassable(bx+11,by) && finder.FindPath(bx,by,bx+11,by)==null,
            "封闭台地任何方向都不能穿过，包括斜角");
        var open=plateaus.Single(s=>s.Opening!=CliffPlateau.Gate.Closed);
        var gate=open.Ramp;
        int oppositeX=cx-12*gate.DX,oppositeY=cy-12*gate.DY;
        bool ViaGate(int a,int b,int c,int d) =>
            finder.FindPath(a,b,c,d) is {} path && path.All(p=>world.IsPassable(p.X,p.Y)) &&
            path.Any(p=>gate.Contains(p.X,p.Y) && gate.Run(p.X,p.Y)==1);
        t.Check(ViaGate(oppositeX,oppositeY,cx,cy) && ViaGate(cx,cy,oppositeX,oppositeY),"背面绕行只经指定坡口往返平台");
        for(int lane=0;lane<CliffPlateau.LaneCount;lane++)
        {
            t.Check(Enumerable.Range(0,TerrainHeight.SlopesPerCliff).All(i=>{
                var (x,y)=gate.Cell(i,lane);
                return world.LevelAt(x,y)==3-i && WeatherLabSlope.At(corners,x,y).Mask==WeatherLabSlope.MaskForRamp((int)open.Opening) &&
                    world.IsPassable(x,y) && !world.CanPlace(x,y,1,1);
            }),"坡口连续四级 "+lane);
        }
        void Seal(TerrainType kind)
        {
            for(int lane=0;lane<CliffPlateau.LaneCount;lane++)
            {
                var (x,y)=gate.Cell(1,lane);
                world.FillTerrain(x,y,1,1,kind);
            }
        }
        Seal(TerrainType.Rock);
        t.Check(finder.FindPath(cx,cy,cx+12*gate.DX,cy+12*gate.DY)==null,"封住坡口后没有侧面漏路");
        Seal(TerrainType.Clear);
        // 从一级平地起步，中途每格都是同向整坡，必须能直达高台再沿原路返回。
        foreach (int target in new[] {3,4})
        {
            int runs=0, nearby=0;
            foreach (var (dx,dy,mask) in new[] {(1,0,6),(-1,0,9),(0,1,3),(0,-1,12)})
            foreach (var tile in map.Tiles)
            {
                int x=tile.X,y=tile.Y,ex=x+target*dx,ey=y+target*dy;
                if (tile.Level!=1 || !world.IsInside(ex,ey) || cells[ex,ey]?.Level!=target ||
                    WeatherLabSlope.At(corners,x,y).Mask!=0 || WeatherLabSlope.At(corners,ex,ey).Mask!=0) continue;
                int step=1;
                for (;step<target;step++)
                {
                    int i=x+step*dx,j=y+step*dy;
                    if (cells[i,j]?.Level!=step || WeatherLabSlope.At(corners,i,j).Mask!=mask) break;
                }
                if (step!=target) continue;
                runs++;
                var (_,hx,hy)=WeatherLabMap.Sites[5];
                if (Math.Abs(x-hx)<12 && Math.Abs(y-hy)<12) nearby++;
                bool Direct(int a,int b,int c,int d) =>
                    finder.FindPath(a,b,c,d) is { } path && path.Count==target &&
                    path.All(p=>dx==0 ? p.X==a : p.Y==b);
                t.Check(Direct(x,y,ex,ey) && Direct(ex,ey,x,y),$"连续坡往返 1 至 {target} 级 ({x},{y})");
            }
            t.Check(nearby>=3,$"丘陵镜头内有 1 至 {target} 级的宽坡");
            Console.WriteLine($"一级直达{target}级  {runs} 条");
        }
        void Sail(string label, int u, int v)
        {
            var route = finder.FindPath(mid,mid-7,mid+(v+u)/2,mid+(v-u)/2,waterOnly:true,clearance:1);
            t.Check(route is { Count: >0 } && route.All(c => world.TerrainAt(c.X,c.Y) == TerrainType.Water),
                "港口通航至" + label);
        }
        Sail("远洋",-452,-350);
        Sail("群岛外海",110,-166);
        Sail("雪原峡湾",374,140);
        Sail("温带林河",-102,202);
        var winter=world.PrepareSea(validTiles,warmAt:(x,y)=>WeatherLabMap.Zone(x,y)==1,
            trenchDistance:WeatherLabMap.TrenchDistance,sites:WeatherLabMap.DeepSites);
        t.Check(winter.Ice==null,"原有模式不启用冰区");
        for(int style=1;style<=3;style++)
        {
            var outer=CurrentField.Sample(20,1,5,style,.5f,.3f);
            t.Check(outer.Drop==0 && outer.Shear==Vector2.Zero,"漩涡外侧连续接回现有海况");
            var core=CurrentField.Sample(0,0,0,style,.12f,.05f);
            t.Check(core.Drop>0 && core.Drop<2 && float.IsFinite(core.Local.X+core.Local.Y),"涡核位移有限");
            var a=CurrentField.Sample(3,-4,.8f,style,0,0);
            var b=CurrentField.Sample(3,-4,2.8f,style,0,0);
            t.Check(a.Local!=b.Local && a.Shear!=b.Shear,"水面位移与流向随潮流变化");
            foreach(float time in new[]{0f,511.75f,512f,3601f})
            {
                uint code=CurrentField.Pack(time,style);
                t.Check((code>>24)==0 && ((code>>16)&3)==style &&
                    (code&65535)/128f+(code>>18)*512==time,"着色器时间与模式编码一致");
            }
        }
        foreach(float time in new[]{0f,1.2f,3.7f,512.3f})
        {
            bool same=true;
            for(int i=-20;i<=20;i++)
            for(int j=-20;j<=20;j++)
                same &= CurrentField.Sample(i*.29f,j*.29f,time,2,.22f,-.31f)==
                    CurrentField.Sample(i*.29f,j*.29f,time,CurrentField.BlackEye,.22f,-.31f);
            t.Check(same,"黑色涡眼与 B 版具有相同的流场和水位");
            t.Check((CurrentField.Pack(time,2)^CurrentField.Pack(time,CurrentField.BlackEye))==(2u<<16),
                "黑色涡眼模式与时间编码互不干扰");
        }
        var ice=winter.PreviewIce((x,y)=>WeatherLabMap.Zone(x,y)==2,mid);
        var berg=ice.Pieces.First(p=>p.Berg && p.Variant==0);
        t.Check(ice.Pieces.Any(p=>p.Attached) && ice.Pieces.Where(p=>p.Attached).All(p=>!p.Berg && ice.Cold((int)p.X,(int)p.Y)),
            "碎岸冰只附着在雪地海岸");
        t.Check(ice.Pieces.All(p=>p.Variant>=0 && p.Variant<(p.Berg?3:PolarSea.FloeTypes)),
            "冰体样式索引均在贴图范围内");
        CheckIceMotion(t,winter,ice);
        int bergX=(int)berg.X,bergY=(int)berg.Y;
        t.Check(ice.Pieces.All(p=>WeatherLabMap.Zone((int)p.X,(int)p.Y)==2),"冰山和浮冰全部位于雪地");
        t.Check(ice.Pieces.All(p=>ice.Blocked((int)p.X,(int)p.Y)==p.Berg),"小块浮冰不阻止通行");
        t.Check(!world.CanPlace(bergX,bergY,1,1,true) && !world.IsPassable(bergX,bergY,waterOnly:true,canCrossWater:false,canCrushDecorations:false)
            && winter.Speed(bergX,bergY,MarineAccess.LargeShip)==0,"冰山内禁止通航及建造");
        var bergDetour=new Pathfinder(world).FindPath(bergX-8,bergY+8,bergX+8,bergY-8,waterOnly:true);
        t.Check(bergDetour is {Count:>0} && bergDetour.All(p=>!ice.Blocked(p.X,p.Y)),"舰船从冰山旁绕行");
        int total=0,leaks=0;
        for(int j=1;j<n;j++)
        for(int i=1;i<n;i++)
            if(ice.Cover(i,j)>0){total++;if(WeatherLabMap.Zone(i-1,j)!=2)leaks++;}
        t.Check(total>100 && leaks==0,"岸冰不扩展到常温海岸");
        var testShip=world.Spawn("dest",Scenario.PlayerOwner,bergX-7.5f,bergY+8.5f,2f);
        world.OrderMove(testShip,bergX+8.5f,bergY-7.5f);
        bool safe=true;
        for(int tick=0;tick<720;tick++)
        {
            world.Update(1f/30);
            if(ice.Blocked((int)testShip.X,(int)testShip.Y))safe=false;
            if((int)testShip.X==bergX+8 && (int)testShip.Y==bergY-8)break;
        }
        t.Check(safe && (int)testShip.X==bergX+8 && (int)testShip.Y==bergY-8,"驱逐舰实走避开冰山并抵达对侧");
        Console.WriteLine($"雪地一期：冰山 {ice.Pieces.Count(p=>p.Berg)}  浮冰 {ice.Pieces.Count(p=>!p.Berg && !p.Attached)}  岸冰碎片 {ice.Pieces.Count(p=>p.Attached)}  冰山绕行 {bergDetour?.Count} 步");
        Console.WriteLine($"{map.Name}  水域 {water:N0}  斜坡 {slopes:N0}  最高 {map.Tiles.Max(c=>c.Level)} 级");
    }
}
#endif

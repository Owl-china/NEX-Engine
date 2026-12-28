#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.App;
using Nex.Core;
using Nex.Engine;

namespace Nex.Tests;

internal static class VolcanicTerrainTests
{
    internal static void Run(TestRunner t)
    {
        var defaults = new VolcanicRules();
        t.Check(defaults.Relief == 4 && defaults.Flow == 100 && defaults.Seed == 7351 &&
                defaults.Apply(new()) == defaults, "火山地形无配表时保留默认高差、流速与种子");
        var sections = new Dictionary<string, Dictionary<string, string>>
        {
            ["VolcanicTerrain"] = new() { ["Relief"]="9", ["Flow"]="-2", ["Seed"]="301" }
        };
        var changed = defaults.Apply(sections);
        t.Check(changed.Relief == 6 && changed.Flow == 0 && changed.Seed == 301,
            "火山地形读取指定配置节，高差与流速截到上限和下限");
        sections["VolcanicTerrain"] = new() { ["Relief"]="1", ["Flow"]="350", ["Seed"]="bad" };
        var merged = changed.Apply(sections);
        t.Check(merged.Relief == 2 && merged.Flow == 300 && merged.Seed == 301,
            "火山配置二次覆盖保留上次有效种子，反向越界仍受限");
        t.Check(VolcanicTerrain.ReadContours("0,0 0,1 0,2")==null &&
            VolcanicTerrain.ReadContours("0,0 0,30 60,60 | 120,120 130,160 110,130")?.Length==2 &&
            VolcanicTerrain.ReadContours("1,2 0,0 0,0 22,2")==null,
            "自定义岩台支持多个轮廓，退化或重合的边回退到默认海岸");

        static GraphicsQuality Tier(QualityLevel q) => GraphicsQuality.Resolve(q, 0, 1920, 1080);
        var low = new VolcanicTerrain(defaults, Tier(QualityLevel.VeryLow));
        CalderaTests.CheckBank(t,low);
        var high = new VolcanicTerrain(defaults, Tier(QualityLevel.Ultra));
        var raised = new VolcanicTerrain(changed with { Seed = defaults.Seed }, Tier(QualityLevel.VeryLow));
        const int center = VolcanicTerrain.Center;
        var seen = new HashSet<(int,int)>();
        int ash = 0, cliff = 0, lava = 0;
        bool aligned = true, heights = true, passage = true, stable = true;
        var cells = low.Map.Tiles;
        t.Check(cells.Count == (2*center+1)*(center+1) && cells.Count == low.Map.CellCount &&
                cells.Count == high.Map.Tiles.Count && cells.Count == raised.Map.Tiles.Count,
            "火山地图按等距菱形行列生成完整地格");
        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            int x = c.X, y = c.Y;
            var kind = low.At(x, y);
            aligned &= seen.Add((x,y)) && c.TileIndex == (int)kind;
            switch (kind)
            {
                case VolcanicTile.Ash: ash++; heights &= c.Level == defaults.Relief; break;
                case VolcanicTile.Lava: lava++; heights &= c.Level == 0; break;
                case VolcanicTile.Cliff: cliff++; heights &= c.Level == 0 || c.Level == defaults.Relief; break;
                default: aligned = false; break;
            }
            passage &= low.TerrainAt(x,y) == (kind == VolcanicTile.Ash ? TerrainType.Clear : TerrainType.Rock);
            if (i >= high.Map.Tiles.Count || i >= raised.Map.Tiles.Count) continue;
            var fine = high.Map.Tiles[i];
            var higher = raised.Map.Tiles[i];
            stable &= fine.X == x && fine.Y == y && fine.Level == c.Level &&
                high.At(x,y) == kind && high.TerrainAt(x,y) == low.TerrainAt(x,y);
            heights &= higher.X == x && higher.Y == y && raised.At(x,y) == kind &&
                higher.Level == (c.Level == 0 ? 0 : changed.Relief);
        }
        t.Check(aligned && ash > 0 && cliff > 0 && lava > 0, "火山灰、崖壁、岩浆三类地格唯一且与地图索引一致");
        t.Check(heights, "火山地表高差随 INI 改变，海面保留零标高");
        t.Check(passage, "灰地可通行，岩浆和断崖均不可走且不算普通水面");
        t.Check(stable, "极低与超高档共享火山地图、通行和高度");
        var world=new GameWorld(VolcanicTerrain.Width,VolcanicTerrain.Width);
        world.FillTerrain(0,0,world.Width,world.Height,TerrainType.Rock);
        var levels=new byte[world.Width*world.Height];
        foreach(var c in cells)
        {
            levels[c.Y*world.Width+c.X]=c.Level;
            world.FillTerrain(c.X,c.Y,1,1,low.TerrainAt(c.X,c.Y));
        }
        world.SetTileLevels(levels);
        bool blocked=true;
        foreach(var c in cells)
            if(low.At(c.X,c.Y)!=VolcanicTile.Ash)
                blocked &= !world.IsPassable(c.X,c.Y,true,true,true) &&
                      !world.IsPassable(c.X,c.Y,true,true) && !world.IsPassable(c.X,c.Y,false,false,true);
        t.Check(blocked && world.IsPassable(63,65) && world.IsPassable(62,66),
            "演练载具出生格可走，悬浮、两栖与舰船均不能驶入熔岩");
        Material(t,high);

        byte[] land = low.Bake(-4, -64, 8, 1);
        byte[] sea = low.Bake(1780, 760, 8, 1);
        bool masks = land.Length == 256 && sea.Length == 256;
        for (int k = 3; masks && k < 256; k += 4) masks &= land[k] == 255 && sea[k] == 0;
        t.Check(masks, "最低档静态火山台地不透明，开阔海面留给岩浆着色");
        Stitch(t, low, 80, 130, 36, 1);
        Stitch(t, high, 80, 130, 24, 2);
        Stitch(t, high, 58, -52, 20, 4);
        Noise(t);
    }

    // 将同一窗口分成四块，逐行核对两个方向的边界。折返时复用已写入的缓冲区。
    private static void Stitch(TestRunner t, VolcanicTerrain terrain, int x, int y, int half, int factor)
    {
        int left = x-half, top = y-half, side = half*factor, stride = side*4;
        var full = terrain.Bake(left, top, half*2, factor);
        bool ok = full.Length == 4*side*stride;
        var scratch = new byte[side*stride];
        for (int j = 0; j < 2 && ok; j++)
        for (int i = 0; i < 2 && ok; i++)
        {
            var part = terrain.Bake(left+i*half, top+j*half, half, factor, scratch);
            ok &= part.Length == scratch.Length;
            for (int row = 0; row < side && ok; row++)
                ok &= part.AsSpan(row*stride, stride).SequenceEqual(
                    full.AsSpan(((row+j*side)*2+i)*stride, stride));
        }
        t.Check(ok, $"火山断崖与喷口横纵拼合逐像素相同 {factor}×");
        var reused = new byte[full.Length];
        Array.Fill(reused, (byte)137);
        t.Check(full.AsSpan().SequenceEqual(terrain.Bake(left, top, half*2, factor, reused)),
            $"火山地块折返与复用缓冲区不残留旧像素 {factor}×");
    }

    private static void Material(TestRunner t,VolcanicTerrain terrain)
    {
        const int w=LavaSeaAtlas.Width,sx=LavaSeaAtlas.SpanX,sy=LavaSeaAtlas.SpanY;
        var skin=Ra2Game.BasaltSkin.ToArray();
        var atlas=terrain.LavaPixels(skin,.30f);
        t.Check(atlas.Length==w*LavaSeaAtlas.Height*4 && skin.AsSpan().SequenceEqual(Ra2Game.BasaltSkin),
            "岩浆海使用原有火山材质，拼接和采样不会回写共享的熔池纹理");
        bool match=true;
        for(int j=LavaSeaAtlas.Overlap;j<sy;j++)
        {
            int a=(j*w+LavaSeaAtlas.Overlap)*4;
            match&=atlas.AsSpan(a,(sx-LavaSeaAtlas.Overlap)*4).SequenceEqual(skin.AsSpan(a,(sx-LavaSeaAtlas.Overlap)*4));
        }
        t.Check(match,"岩浆海整段内部的壳层、裂隙、岩脊及剪切通道与 basalt.dat 一致");
        void Edge(int x,int y,int width,int rows)
        {
            bool ok=true;
            for(int j=0;j<=rows;j++)
            {
                int k=((y+j)*w+x)*4;
                ok&=atlas.AsSpan(k,4).SequenceEqual(atlas.AsSpan(k+4*width,4));
            }
            int a=(y*w+x)*4;
            t.Check(ok && atlas.AsSpan(a,(width+1)*4).SequenceEqual(atlas.AsSpan(a+w*rows*4,(width+1)*4)),
                $"火山岩浆在 {width}×{rows} 采样层首尾相接，不读相邻纹理");
        }
        Edge(0,0,sx,sy);
        Edge(0,LavaSeaAtlas.Rows,sx/2,sy/2);
        Edge(w/2,LavaSeaAtlas.Rows,sx/4,sy/4);
        int ramp=LavaSeaAtlas.Tones*w*4;
        t.Check(atlas.AsSpan(LavaSeaAtlas.Flow*w*4,4*w).SequenceEqual(atlas.AsSpan((LavaSeaAtlas.Coast-1)*w*4,4*w)),
            "海面流场末行与首行相连");
        var hot=terrain.LavaPixels(skin,.10f);
        var cooled=terrain.LavaPixels(skin,.65f);
        int Dark(byte[] data)
        {
            int n=0;
            for(int k=0;k<256;k++)if(data[ramp+k*4]<128)n++;
            return n;
        }
        t.Check(hot.AsSpan(0,ramp).SequenceEqual(cooled.AsSpan(0,ramp)) &&
            Dark(hot)<Dark(atlas) && Dark(atlas)<Dark(cooled),
            "CrustShare 从 10% 到 65% 增加岩壳覆盖，流场、岸线和源纹理都保持不变");
        var fallback=VolcanicTerrain.BaseLava(atlas);
        int dark=0,bright=0;
        const int pixels=VolcanicTerrain.BaseWidth*VolcanicTerrain.BaseHeight;
        bool warm=fallback.Length==pixels*4;
        for(int i=0;i<fallback.Length;i+=4)
        {
            warm &= fallback[i]>fallback[i+2] && fallback[i+3]==255;
            if(fallback[i]<128)dark++;
            if(fallback[i+1]>145)bright++;
        }
        t.Check(warm && dark>pixels*.23 && dark<pixels*.37 && bright>pixels*.08,
            "缺少岩浆着色器时仍保留熔池色表、约三成暗壳、明亮裂隙和完整不透明度");
        var vent=terrain.Bake(54,-62,8,2);
        bool visible=true;
        for(int k=3;k<vent.Length;k+=4)visible&=vent[k]==0;
        t.Check(visible,"岩台喷口的凹陷液面显示同一层动态岩浆，几何遮挡由岩唇决定");
    }

    internal static void CheckShore(TestRunner t)
    {
        var defaults=TerrainActivityRules.Parse("");
        var limits=TerrainActivityRules.Parse("[Activity]\nEnabled=0\n[shore]\nAshWidth=300\nCrustWidth=-1\nScree=190");
        var off=TerrainActivityRules.Parse("[Shore]\nEnabled=0\nAshWidth=bad\nCrustWidth=70\nScree=-1");
        t.Check(defaults is { Shore:true, AshWidth:52, CrustWidth:19, Scree:1 } &&
            limits is { Enabled:false, Shore:true, AshWidth:80, CrustWidth:0, Scree:1.8f } &&
            off is { Enabled:true, Shore:false, AshWidth:52, CrustWidth:28, Scree:0 },
            "火山岸线独立于喷发，宽度和碎砾密度使用默认值与边界值");

        foreach(var level in new[]{ QualityLevel.VeryLow, QualityLevel.Low, QualityLevel.Medium,
                                    QualityLevel.High, QualityLevel.Ultra })
        {
            var quality=GraphicsQuality.Resolve(level,0,1920,1080);
            using var coast=new VolcanicTerrain(new(),quality);
            var settings=coast.Activity.Config;
            var middle=coast.Bake(-12,-72,24,1);
            var sea=coast.Bake(1770,750,24,1);
            byte[] Bank()=>coast.Bake(42,71,170,1);
            var decorated=Bank();
            settings.Scree=0;
            var bare=Bank();
            t.Check(decorated.AsSpan().SequenceEqual(bare)==(level==QualityLevel.VeryLow),
                $"碎砾从低档加入，极低保留原岩柱 {level}");
            settings.AshWidth=0;
            var dry=Bank();
            settings.CrustWidth=0;
            var hot=Bank();
            int lip=0,cold=0,thin=0;
            bool isolated=true;
            for(int p=0;p<hot.Length;p+=4)
            {
                if(!bare.AsSpan(p,4).SequenceEqual(dry.AsSpan(p,4)))
                {
                    lip++;
                    isolated&=bare[p+3]==255 && dry[p+3]==255;
                }
                if(hot[p+3]==0)
                {
                    if(dry[p+3]>150 && dry[p+3]<255)cold++;
                    if(dry[p+3]>0 && dry[p+3]<100)thin++;
                }
            }
            t.Check(lip>32 && isolated && cold>12 && thin>12,
                $"风化仅覆盖实地，近岸同时存在冷壳和透浆缝隙 {level}");
            settings.Shore=false;
            t.Check(middle.AsSpan().SequenceEqual(coast.Bake(-12,-72,24,1)) &&
                sea.AsSpan().SequenceEqual(coast.Bake(1770,750,24,1)),
                $"远处的开阔岩浆和内陆灰地逐像素不变 {level}");

            settings.Shore=true;
            settings.AshWidth=defaults.AshWidth;
            settings.CrustWidth=defaults.CrustWidth;
            settings.Scree=defaults.Scree;
            t.Check(decorated.AsSpan().SequenceEqual(Bank()),$"岸线开关及镜头折返不残留旧数据 {level}");
            settings.CrustWidth=28;
            settings.AshWidth=80;
            settings.Scree=1.8f;
            Stitch(t,coast,153,191,37,quality.TerrainFactor);
            Stitch(t,coast,-94,-180,33,quality.TerrainFactor);
        }
        using var rift=new VolcanicTerrain(Ra2Game.VolcanicView(new(),5),
            GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080));
        Stitch(t,rift,-147,-82,44,4);
    }

    internal static void CheckRift(TestRunner t)
    {
        var standard=new VolcanicRules();
        var normal=Ra2Game.VolcanicView(standard,1);
        var valley=Ra2Game.VolcanicView(standard,5);
        t.Check(normal==standard && valley.Title=="烬脊裂谷" && valley.Relief==6 &&
            VolcanicTerrain.ReadContours(valley.Contours)?.Length>=3 &&
            valley==Ra2Game.VolcanicView(standard,6) && valley==Ra2Game.VolcanicView(standard,7),
            "独立火山谷配置供三种镜头共用，原群岛配置不变");
        var clamped=valley.Apply(new() { ["VolcanicTerrain"] = new()
            { ["DriftX"] = "-200", ["DriftY"] = "407", ["Crags"] = "340" } });
        t.Check(normal.Drift.Y<0 && valley.Drift.Y>0 && clamped.Drift.X==-16 && clamped.Drift.Y==16 &&
            clamped.Crags==100 && clamped.Contours==valley.Contours,
            "裂谷的主流向东南，群岛保持原流向，越界流速和柱高自动限幅");
        var low=new VolcanicTerrain(valley,GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080));
        CalderaTests.CheckBank(t,low);
        var ultra=new VolcanicTerrain(valley,GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080));
        bool same=low.Map.Tiles.Count==ultra.Map.Tiles.Count;
        foreach(var c in low.Map.Tiles)
            same&=low.At(c.X,c.Y)==ultra.At(c.X,c.Y) && low.TerrainAt(c.X,c.Y)==ultra.TerrainAt(c.X,c.Y);
        t.Check(same,"极低和超高的谷底岩浆、谷缘禁行带和岩台一致");
        var atlas=low.LavaPixels();
        int column=0,splash=0;
        for(int k=LavaSeaAtlas.Coast*256*4;k<LavaSeaAtlas.Tones*256*4;k+=4)
        {
            if(atlas[k+2]>180)column++;
            if(atlas[k+3]>128)splash++;
        }
        t.Check(column>=20 && splash>=3,"烬脊裂谷含沿落差向下流动的岩浆及入潭的高温区");
        var noFalls=new VolcanicTerrain(valley with { Alcoves="bad | 1,2,3,4 | 310,90,55,-1" },
            GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080));
        var baseMap=noFalls.LavaPixels();
        bool dry=true;
        for(int k=LavaSeaAtlas.Coast*256*4;k<LavaSeaAtlas.Tones*256*4;k+=4)
            dry&=baseMap[k+2]==0 && baseMap[k+3]==0;
        t.Check(dry,"无效的岩龛和越界落流不会在海面留下热斑");
        Stitch(t,low,-147,-142,68,1);
        Stitch(t,ultra,-147,-145,48,2);
        Stitch(t,ultra,174,-199,26,4);
    }

    private static void Noise(TestRunner t)
    {
        const int n = 256;
        var data = SpriteRenderer.LavaNoise();
        t.Check(data.Length == n*n*4 && data.AsSpan().SequenceEqual(SpriteRenderer.LavaNoise()),
            "岩浆辅助纹理固定为 256² RGBA，重新生成一致");
        if (data.Length != n*n*4) return;
        for (int c = 0; c < 4; c++)
        {
            int edge = 0, inside = 0;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int k = 4*(y*n+x)+c;
                if (x == 0) edge += Math.Abs(data[k]-data[k+4*(n-1)]);
                else inside += Math.Abs(data[k]-data[k-4]);
                if (y == 0) edge += Math.Abs(data[k]-data[k+4*n*(n-1)]);
                else inside += Math.Abs(data[k]-data[k-4*n]);
            }
            t.Check(inside > 0 && edge*(n-1) < 3*inside, $"岩浆纹理通道 {c} 有变化且环绕边界无突跳");
        }
    }
}
#endif

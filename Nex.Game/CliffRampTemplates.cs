#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
using Nex.Engine.Formats;
using Gate = Nex.App.CliffPlateau.Gate;

namespace Nex.App;

// 仅处理剧场声明的 SlopeSetPieces / SlopeSetPieces2。原图允许普通坡或修补格
// 覆盖模板中间的通道，不能用单个子格的 RampType 或文件名后缀决定整段的朝向。
internal sealed class CliffRampTemplates
{
    private const int Passage=13;
    private readonly record struct Edge(CliffRamp Ramp,bool First);
    private readonly Dictionary<TmpFile,Edge?> profiles=new();
    private readonly HashSet<Edge> ends=new();

    private static Edge? Profile(TmpFile tmp)
    {
        for(int i=0;i<tmp.Images.Count;i++)
        {
            var im=tmp.Images[i];
            if(im.IsEmpty || im.TerrainType!=Passage || im.Height!=TerrainHeight.CliffRise-TerrainHeight.SlopeRise)
                continue;
            var (dx,dy)=CliffRamp.Downhill((Gate)im.RampType);
            var edge=new CliffRamp(i%tmp.Width,i/tmp.Width,dx,dy);
            if(!edge.Open)continue;
            int across=dx!=0 ? tmp.Height : tmp.Width;
            int lane=dx!=0 ? edge.Y : edge.X;
            if(across<2 || (lane!=0 && lane!=across-1))continue;
            int run=0;
            for(;run<TerrainHeight.SlopesPerCliff;run++)
            {
                var (x,y)=edge.Cell(run,0);
                if((uint)x>=tmp.Width || (uint)y>=tmp.Height)break;
                var part=tmp.Images[y*tmp.Width+x];
                if(part.IsEmpty || part.TerrainType!=Passage || part.RampType!=im.RampType ||
                    part.Height!=im.Height-run*TerrainHeight.SlopeRise)break;
            }
            if(run==TerrainHeight.SlopesPerCliff)return new(edge,lane==across-1);
        }
        return null; // 纯收头没有独立坡向
    }

    // A walkable landing or a side tile running across the four-step lane
    // can own a vertical extra image. The through lane itself never occludes.
    internal static bool HasReturn(TmpFile tmp,TmpImage part)
    {
        if(part.TerrainType!=Passage)return false;
        if(part.RampType==0)return part.Height==TerrainHeight.CliffRise;
        var (dx,dy)=CliffRamp.Downhill((Gate)part.RampType);
        return (dx!=0 || dy!=0) && Profile(tmp) is {} p && dx*p.Ramp.DX+dy*p.Ramp.DY==0;
    }

    // 地类和通行性由 CliffTerrainRules 统一判定。这里只记录模板在地图上的位置。
    internal void Register(TmpFile tmp,MapTileEntry tile)
    {
        int i=tile.SubTileIndex;
        if(i>=tmp.Images.Count || tmp.Images[i].IsEmpty)return;
        var im=tmp.Images[i];
        if(!profiles.TryGetValue(tmp,out var profile))profiles[tmp]=profile=Profile(tmp);
        if(profile is {} p && tile.Level>=im.Height)
        {
            var ramp=p.Ramp with {
                X=p.Ramp.X+tile.X-i%tmp.Width,Y=p.Ramp.Y+tile.Y-i/tmp.Width,
                Datum=tile.Level-im.Height
            };
            ends.Add(new(ramp,p.First));
        }
    }

    // 只接受同一格轴、同一基准高度、朝向相同的相邻两端。宽度由原图决定。
    internal CliffRamp[] Resolve(GameWorld world)
    {
        if(ends.Count==0)return [];
        var result=new List<CliffRamp>();
        foreach(var group in ends.GroupBy(e=>(e.Ramp.DX,e.Ramp.DY,e.Ramp.Datum,
            Axis:e.Ramp.DX!=0 ? e.Ramp.X : e.Ramp.Y)))
        {
            CliffRamp? start=null;
            foreach(var edge in group.OrderBy(e=>e.Ramp.DX!=0 ? e.Ramp.Y : e.Ramp.X))
            {
                if(edge.First){start=edge.Ramp;continue;}
                if(start is not {} first)continue;
                start=null;
                var ramp=first with { Lanes=first.Lane(edge.Ramp.X,edge.Ramp.Y)+1 };
                if(ramp.Lanes>=2 && Continuous(world,ramp))result.Add(ramp);
            }
        }
        return result.ToArray();
    }

    private static bool Continuous(GameWorld world,CliffRamp ramp)
    {
        for(int lane=0;lane<ramp.Lanes;lane++)
        for(int run=0;run<TerrainHeight.SlopesPerCliff;run++)
        {
            var (x,y)=ramp.Cell(run,lane);
            if(!world.IsInside(x,y) || world.TerrainAt(x,y)!=TerrainType.Clear ||
                world.LevelAt(x,y)!=ramp.Datum+TerrainHeight.CliffRise-(run+1)*TerrainHeight.SlopeRise)return false;
        }
        return true;
    }
}
#endif

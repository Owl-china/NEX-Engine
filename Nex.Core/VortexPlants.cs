#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Nex.Core;

public sealed partial class GameWorld
{
    // 地格 -> 场景对象。只登记树和可吹动的草木，不从 Decoration 猜测岩石的材质。
    private readonly Dictionary<int,(int Index,bool Obstacle)> _windTrees=new();
    private readonly Dictionary<int,int> _windBrush=new();
    private readonly HashSet<int> _strippedTrees=new(),_strippedBrush=new();

    public void RegisterWindPlant(int x,int y,int index,bool tree)
    {
        if (!IsInside(x,y))return;
        int key=y*Width+x;
        if(tree)_windTrees[key]=(index,TerrainAt(x,y)==TerrainType.Decoration);
        else _windBrush.TryAdd(key,index);
    }

    public bool WindPlantRemoved(int x,int y,bool cover) =>
        (cover?_strippedBrush:_strippedTrees).Contains(y*Width+x);

    private readonly record struct WindRoot(int Key,int Index,Vector2 Point,float Distance2,bool Obstacle);

    private void StepVortexPlants()
    {
        StripWindPlants(Vortex);
        if(SecondVortex.HasForce)StripWindPlants(SecondVortex);
    }
    private void StripWindPlants(VortexField v)
    {
        if(!v.HasForce || v.Profile is not {Impact:var f} || f.StripRadius<=0 || f.StripCount<=0 ||
            (v.Generation==v.StripGeneration && MatchSeconds<v.StripTime))return;
        v.StripGeneration=v.Generation;
        v.StripTime=MatchSeconds+f.StripInterval;
        float r=f.StripRadius*MathF.Sqrt(v.Strength);
        int x0=Math.Max(0,(int)MathF.Floor(v.Center.X-r)), x1=Math.Min(Width-1,(int)(v.Center.X+r));
        int y0=Math.Max(0,(int)MathF.Floor(v.Center.Y-r)), y1=Math.Min(Height-1,(int)(v.Center.Y+r));
        // 先处理有占格的树，再处理装饰草木。低画质少种的草不影响清障结果。
        Span<WindRoot> roots=stackalloc WindRoot[f.StripCount];
        for(int layer=0;layer<2 && !roots.IsEmpty;layer++)
        {
            bool tree=layer==0;
            if(tree?!f.UprootTrees:!f.LooseCover)continue;
            int count=0;
            var removed=tree ? _strippedTrees : _strippedBrush;
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++)
            {
                int key=y*Width+x;
                Vector2 root=new(x+(tree?.8f:.5f),y+(tree?.8f:.5f));
                float d2=Vector2.DistanceSquared(root,v.Center);
                if(d2>r*r || !v.OnMap(this,root) || removed.Contains(key))continue;
                if(count==roots.Length && (!f.StripNearest || d2>=roots[count-1].Distance2))continue;
                int index;
                bool obstacle=false;
                if(tree)
                {
                    if(!_windTrees.TryGetValue(key,out var obj) ||
                        obj.Obstacle && TerrainAt(x,y)!=TerrainType.Decoration)continue;
                    index=obj.Index;
                    obstacle=obj.Obstacle;
                }
                else if(!_windBrush.TryGetValue(key,out index))continue;

                // 只保留本次可处理的根部。同距时沿用地格顺序，未入选的植被留到下一次。
                int pos=count;
                while(f.StripNearest && pos>0 && d2<roots[pos-1].Distance2)
                {
                    if(pos<roots.Length)roots[pos]=roots[pos-1];
                    pos--;
                }
                roots[pos]=new(key,index,root,d2,obstacle);
                if(count<roots.Length)count++;
            }
            foreach(var obj in roots[..count])
            {
                removed.Add(obj.Key);
                if(obj.Obstacle)ClearDecoration(obj.Key%Width,obj.Key/Width);
                _vortexImpacts.Add(new(tree?VortexContact.Tree:VortexContact.Cover,v.Type,
                    obj.Point,v.Strength,0,obj.Index));
            }
            roots=roots[count..];
        }
    }
}
#endif

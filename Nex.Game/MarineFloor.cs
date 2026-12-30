#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    internal WaterDepthMap? Floor;
    private readonly record struct Bottom(Vector4 A,Vector4 B,Vector4 C,Vector4 D)
    {
        public bool Active => A!=default || B!=default || C!=default || D!=default;
        public Vector4 At(float u,float v)=>Vector4.Lerp(Vector4.Lerp(A,B,u),Vector4.Lerp(C,D,u),v);
        public float Shelf(float u,float v) => Saturate(-float.Lerp(
            float.Lerp(A.W,B.W,u),float.Lerp(C.W,D.W,u),v));
    }
    // RGB 是相对于当天光照的色差。W 正向表示礁盘的碎浪，负向表示可涉水的砂砾。
    private Vector4 Tint(int x,int y)
    {
        if(Floor==null || Floor.KindAt(x,y)==WaterKind.None)return default;
        var tile=Floor[x,y];
        if(tile.Kind==WaterKind.Beach)
        {
            Vector4 tint=tile.Bed switch {
                Seabed.Rock=>new(4,-17,-17,-.74f),
                Seabed.Gravel=>new(18,-6,-11,-.82f),
                Seabed.Mud=>new(31,-7,-22,-.88f),
                Seabed.Sandbar=>new(74,32,-6,-1.65f),
                _=>new(34,9,-7,-1)
            };
            // 外排多透出水色，保留内排的沙石色和共角插值。
            float outer=Math.Clamp((tile.BeachRow-1f)/(WaterDepthMap.BeachWidth-1),0,1);
            tint=Vector4.Lerp(tint,new Vector4(5,20,19,tint.W),outer*.82f);
            if(optics.Cold>0)
            {
                // Preserve the exact original depth component. Snowy shallows
                // show dark slate and pale silt instead of sunlit dune sand.
                float slate=.27f*tint.X+.56f*tint.Y+.17f*tint.Z;
                return new Vector4(.48f*slate-2,.58f*slate+1,.67f*slate+5,tint.W);
            }
            return tint;
        }
        return tile.Bed switch {
            Seabed.Grass => new(-10,2,-18,0),
            Seabed.Estuary => new(24,1,-17,0),
            Seabed.Reef => new(-10,-25,-30,1),
            Seabed.Coral => new(0,22,9,.48f),
            Seabed.Trench => new(-3,-5,3,0),
            _=>default
        };
    }
    private Bottom FloorPatch(int x,int y,WaterTile tile)
    {
        if(Floor==null)return default;
        // 相邻格以完全一致的加法顺序取四角，避免地貌变化处出现菱形边。
        var a=Tint(x-1,y-1);var b=Tint(x,y-1);var c=Tint(x+1,y-1);
        var d=Tint(x-1,y);var e=Tint(x,y);var f=Tint(x+1,y);
        var g=Tint(x-1,y+1);var h=Tint(x,y+1);var i=Tint(x+1,y+1);
        return new((a+b+d+e)*.25f,(b+c+e+f)*.25f,(d+e+g+h)*.25f,(e+f+h+i)*.25f);
    }
    private static uint BedColor(in Bottom bed,bool active,float u,float v,uint color,float depth,float grain,float ripple,ref float foam)
    {
        var r=(float)(color&255);
        var g=(float)((color>>8)&255);
        var b=(float)(color>>16);
        if(depth>4f)
        {
            float t=Saturate((depth-4f)/10f);
            r*=1f-.27f*t;g*=1f-.35f*t;b*=1f-.21f*t;
        }
        if(active)
        {
            var f=bed.At(u,v);
            float weight=Math.Clamp((g+48f)/165f,.32f,1.1f);
            float brightness=weight*(f.W<0?.86f:1f)*Math.Clamp(1f+.58f*grain+.13f*ripple,.46f,1.45f);
            float sparkle=0;
            if(f.W>0)
            {
                float rock=Saturate((grain+.1f)*3);
                sparkle=weight*f.W*(15-53*rock);
                foam=MathF.Max(foam,.46f*f.W*rock*Saturate(.36f+ripple*4));
            }
            else if(f.W<0)
                sparkle=-f.W*weight*(grain*23+MathF.Abs(grain)*9);
            r+=f.X*brightness+sparkle;g+=f.Y*brightness+sparkle;b+=f.Z*brightness+sparkle;
        }
        return Pack(r,g,b);
    }
}
#endif

#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public readonly record struct DeepWaterSites((int X,int Y) Pit,(int X,int Y)[] Caves)
{
    // 已有海底图集可传入自己的陆架边界。普通地图只使用本局的带宽。
    public Func<int,int,bool>? OnShelf {get;init;}
    public Func<int,int,bool>? AllowOpening {get;init;}
}

// Kind 0 为独立塌陷坑，1~3 为海底岩洞。Radius 是包含过渡带的外半径。
public readonly record struct DeepOpening(float X,float Y,float Radius,int Kind)
{
    public bool IsPit=>Kind==0;
    public static float Rim(float u,float v)
    {
        float a=MathF.Atan2(v,u);
        return .796f+.046f*MathF.Sin(3*a+.8f)+.031f*MathF.Cos(5*a+1.1f)
            +.022f*MathF.Sin(9*a-.7f)+.014f*MathF.Cos(17*a+1.7f)+.009f*MathF.Sin(31*a);
    }
}

public sealed partial class WaterDepthMap
{
    private readonly Dictionary<int,DeepOpening> _openings=new();
    public DeepOpening? Pit {get;private set;}
    public DeepOpening? OpeningAt(int x,int y)
        => KindAt(x,y)==WaterKind.Coastal && _openings.TryGetValue(y*_width+x,out var hole)?hole:null;

    private void PlaceOpenings(bool[]? valid,DeepWaterSites? sites)
    {
        int height=_tiles.Length/_width;
        bool Add(int x,int y,float radius,int variant)
        {
            // 含岩壁、折射边缘的整片都必须在中水区。更外一圈仅用于沟洞间距，不要求额外拓宽水带。
            float clearance=radius+3.5f;
            int r=(int)MathF.Ceiling(clearance);
            if(x<r || y<r || x+r>=_width || y+r>=height)return false;
            float range=(radius+.75f)*(radius+.75f);
            for(int j=-r;j<=r;j++)
            for(int i=-r;i<=r;i++)
            {
                if(i*i+j*j>clearance*clearance)continue;
                int k=(y+j)*_width+x+i;
                ref readonly var t=ref _tiles[k];
                if(t.Bed==Seabed.Trench || _openings.ContainsKey(k))return false;
                if(sites?.AllowOpening is {} allow && !allow(x+i,y+j))return false;
                if(i*i+j*j>range)continue;
                if((valid!=null && !valid[k]) || t.Kind!=WaterKind.Coastal || t.Bed!=Seabed.Sand)
                    return false;
            }
            var opening=new DeepOpening(x+.5f,y+.5f,radius,variant);
            if(variant==0)Pit=opening;
            for(int j=-r;j<=r;j++)
            for(int i=-r;i<=r;i++)
            {
                if(i*i+j*j>range)continue;
                int k=(y+j)*_width+x+i;
                _openings[k]=opening;
                if(variant==0 && MathF.Sqrt(i*i+j*j)<radius*DeepOpening.Rim(i-j,i+j))
                    _tiles[k]=_tiles[k] with {Bed=Seabed.Sinkhole};
                if(variant!=0 && i*i+j*j<=radius*radius*.32f)
                    _tiles[k]=_tiles[k] with {Bed=Seabed.SeaCave};
            }
            return true;
        }

        // 指定观测点也接受完整占地检查。没有足够空间时跳过大坑，绝不跨到深水。
        bool pitAllowed=Bands.Allows(WaterKind.Coastal,Seabed.Sinkhole);
        if(pitAllowed && sites is {} target)Add(target.Pit.X,target.Pit.Y,14.5f,0);
        if(pitAllowed && Pit==null)
        {
            int midX=_width/2,midY=height/2;
            for(int r=0;r<Math.Max(midX,midY) && Pit==null;r+=5)
            for(int j=-r;j<=r && Pit==null;j+=5)
            for(int i=-r;i<=r;i+=j==-r || j==r ? 5 : 2*r)
            {
                int x=midX+i,y=midY+j;
                if(KindAt(x,y)!=WaterKind.Coastal || this[x,y].Bed!=Seabed.Sand)continue;
                if(Add(x,y,10.5f,0))break;
            }
        }

        // 独立放置，不依赖沟轴。固定种子让重开和读档时海洞位置一致。
        if(!Bands.Allows(WaterKind.Coastal,Seabed.SeaCave))return;
        int placed=0;
        bool Cave(int x,int y)
        {
            int type=placed%3+1;
            if(!Add(x,y,type switch {1=>3.1f,2=>2.45f,_=>2.85f},type))return false;
            placed++;
            return true;
        }
        if(sites is {} fixedSites)
            foreach(var (x,y) in fixedSites.Caves)Cave(x,y);
        var random=new Random(133720);
        int span=_width<450?38:91;
        for(int y=0;y<height;y+=span)
        for(int x=0;x<_width;x+=span)
        for(int attempt=0;attempt<Bands.OpeningAttempts;attempt++)
        {
            int i=x+random.Next(span),j=y+random.Next(span);
            if(KindAt(i,j)==WaterKind.Coastal && Cave(i,j))break;
        }
    }
}
#endif

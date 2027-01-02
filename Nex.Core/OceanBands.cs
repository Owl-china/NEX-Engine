#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

/// <summary>同一局使用同一份海区宽度和地貌开关。两条带都至少保留一排。</summary>
public sealed record OceanBands
{
    public const int DefaultShallow=4, DefaultMiddle=10;
    public int ShallowRows { get; }
    public int MiddleRows { get; }
    public bool Trenches { get; }
    public bool Openings { get; }
    // 使用连续地质场的振幅百分比，避免各区重复抽随机数。
    public int CoralThreshold { get; init; }=60;
    public int GrassThreshold { get; init; }=54;
    public int ShallowRockThreshold { get; init; }=70;
    public int ShelfRockThreshold { get; init; }=67;
    public int OpeningAttempts { get; init; }=48;

    public OceanBands(int shallowRows=DefaultShallow,int middleRows=DefaultMiddle,bool trenches=true,bool openings=true)
    {
        ShallowRows=Math.Clamp(shallowRows,1,64);
        MiddleRows=Math.Clamp(middleRows,1,128);
        Trenches=trenches;
        Openings=openings;
    }
}

public sealed partial class WaterDepthMap
{
    public OceanBands Bands { get; }

    // 先冻结可涉水范围，再沿水格逐层扩张。共边和共角都只跨一排，不能跨越岛屿或地图空格。
    // Ocean 同时表示尚未访问的水格。没有岸线的水域，以及走完两条带后剩余的水域都是深水。
    private void GrowBands(Func<int,int,bool>? shelf)
    {
        var front=new Queue<int>();
        for(int k=0;k<_tiles.Length;k++)
        {
            ref var t=ref _tiles[k];
            if(t.Kind==WaterKind.Beach) front.Enqueue(k);
        }
        int count=front.Count;
        // 峭壁、桥脚与狭窄水道不能强造渡口。与真实陆地共角的水格从浅水第一排起算。
        for(int k=0;k<_tiles.Length;k++)
        {
            ref var t=ref _tiles[k];
            if(t.Kind!=WaterKind.Ocean || (t.Top>0 && t.Right>0 && t.Left>0 && t.Bottom>0))continue;
            t=t with {Kind=WaterKind.Shallow,BandRow=1};
            front.Enqueue(k);
        }
        // 指定陆架的图集也必须保留至少一排中水，其余宽度由真实陆架边界给出。
        int last=shelf==null ? Bands.ShallowRows+Bands.MiddleRows : int.MaxValue;
        for(int row=1;row<=last && front.Count>0;row++)
        {
            var kind=row<=Bands.ShallowRows ? WaterKind.Shallow : WaterKind.Coastal;
            int inBand=kind==WaterKind.Shallow ? row : row-Bands.ShallowRows;
            byte bandRow=(byte)Math.Min(inBand,byte.MaxValue);
            for(int i=0;i<count;i++)
            {
                int k=front.Dequeue(), x=k%_width, y=k/_width;
                for(int b=Math.Max(0,y-1);b<=Math.Min(y+1,_height-1);b++)
                for(int a=Math.Max(0,x-1);a<=Math.Min(x+1,_width-1);a++)
                {
                    int next=b*_width+a;
                    ref var t=ref _tiles[next];
                    if(t.Kind!=WaterKind.Ocean)continue;
                    if(shelf!=null && kind==WaterKind.Coastal && inBand>1 && !shelf(a,b))continue;
                    t=t with {Kind=kind,BandRow=bandRow};
                    front.Enqueue(next);
                }
            }
            count=front.Count;
        }
    }
}
#endif

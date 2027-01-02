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
    private readonly int beachBeds,shallowBeds,middleBeds;
    private readonly HashSet<int> blockedBasins=new();

    private static int Mask(string? setting)
    {
        if(setting==null)return -1;
        int mask=0;
        foreach(var name in setting.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
            if(Enum.TryParse<Seabed>(name,true,out var bed) && Enum.IsDefined(bed))mask|=1<<(int)bed;
        return mask;
    }

    // 配置只能缩小允许范围。沙质是基础材质，深水区没有可绘制的海床。
    public bool Allows(WaterKind band,Seabed bed)
    {
        if(bed==Seabed.Sand)return band is WaterKind.Beach or WaterKind.Shallow or WaterKind.Coastal;
        int mask=band switch {
            WaterKind.Beach when bed is Seabed.Mud or Seabed.Gravel or Seabed.Sandbar=>beachBeds,
            WaterKind.Shallow when bed is Seabed.Coral or Seabed.Reef or Seabed.Grass or Seabed.Rock or Seabed.Estuary=>shallowBeds,
            WaterKind.Coastal when bed==Seabed.Rock=>middleBeds,
            WaterKind.Coastal when bed==Seabed.Trench && Trenches=>middleBeds,
            WaterKind.Coastal when bed is Seabed.SeaCave or Seabed.Sinkhole && Openings=>middleBeds,
            _=>0
        };
        return (mask&(1<<(int)bed))!=0;
    }
    public bool AllowsBasin(int id)=>!blockedBasins.Contains(id);

    public OceanBands(int shallowRows=DefaultShallow,int middleRows=DefaultMiddle,bool trenches=true,bool openings=true,
        string? beachBeds=null,string? shallowBeds=null,string? middleBeds=null)
    {
        ShallowRows=Math.Clamp(shallowRows,1,64);
        MiddleRows=Math.Clamp(middleRows,1,128);
        this.beachBeds=Mask(beachBeds);
        this.shallowBeds=Mask(shallowBeds);
        this.middleBeds=Mask(middleBeds);
        Trenches=trenches && (this.middleBeds & (1<<(int)Seabed.Trench))!=0;
        Openings=openings && (this.middleBeds & ((1<<(int)Seabed.SeaCave)|(1<<(int)Seabed.Sinkhole)))!=0;
    }

    // 读一次公共规则。地图标识只用于排除名单，绝不作为地形、素材编号或坐标来源。
    public static OceanBands Read(IReadOnlyDictionary<string,string>? section,string mapKey)
    {
        if(section==null)return new();
        string? Value(string key)=>section.GetValueOrDefault(key);
        int Number(string key,int fallback,int max=100)=>
            int.TryParse(Value(key),out int n) ? Math.Clamp(n,0,max) : fallback;
        bool Disabled(string key)=>Value(key)?.ToLowerInvariant() is "no" or "false" or "0";
        string[] Names(string key)=>(Value(key)??"").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        bool Excluded(string key)=>mapKey.Length!=0 && Array.Exists(Names(key),name=>
            name.Equals(mapKey,StringComparison.OrdinalIgnoreCase) || name.Equals("SK"+mapKey,StringComparison.OrdinalIgnoreCase));
        var defaults=new OceanBands();
        var bands=new OceanBands(Number("ShallowRows",DefaultShallow,64),Number("MiddleRows",DefaultMiddle,128),
            !Excluded("NoTrenchesOn"),!Excluded("NoOpeningsOn"),Value("BeachBeds"),Value("ShallowBeds"),Value("MiddleBeds"))
        {
            CoralThreshold=Number("CoralThreshold",defaults.CoralThreshold),
            GrassThreshold=Number("GrassThreshold",defaults.GrassThreshold),
            ShallowRockThreshold=Number("ShallowRockThreshold",defaults.ShallowRockThreshold),
            ShelfRockThreshold=Number("ShelfRockThreshold",defaults.ShelfRockThreshold),
            OpeningAttempts=Number("OpeningAttempts",defaults.OpeningAttempts,256)
        };
        void Exclude(string key)
        {
            foreach(var name in Names(key))
                if(int.TryParse(name,out int id))bands.blockedBasins.Add(id);
        }
        if(!bands.Allows(WaterKind.Coastal,Seabed.Rock))Exclude("RockBasins");
        if(!bands.Trenches)Exclude("TrenchBasins");
        if(!bands.Allows(WaterKind.Coastal,Seabed.SeaCave))Exclude("CaveBasins");
        if(!bands.Allows(WaterKind.Coastal,Seabed.Sinkhole))Exclude("PitBasins");
        if(Disabled("MiddleVolcanoes"))Exclude("VolcanoBasins");
        return bands;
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

#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using Nex.App;
using Nex.Core;
namespace Nex.Tests;

internal static class SnowTrackTests
{
    internal static void Run(TestRunner t)
    {
        const string old="T:0.1,0,0/2:0,0|0,1|1,0";
        var model=ModelLayout.Parse(old);
        t.Check(model.SnowTracks==null&&model.Encode()==old,"旧版素材操作图按车体取宽，原记录无变化");
        model.SnowTracks=new(.83f,.17f);
        var saved=model.Encode();
        var copy=ModelLayout.Parse(saved);
        t.Check(copy.SnowTracks==model.SnowTracks&&copy.Encode()==saved,"总宽和单道宽与部件数据共同往返");
        copy.SnowTracks=null;
        t.Check(copy.Encode()==old,"恢复自动车宽保留挂点与分件");
        foreach(var raw in new[]{"0.1,0.1","1.7,0.2","1,0.49","1,0.04","NaN,0.2","1,Infinity","0.8","1,0.2/W:1,0.2"})
        {
            bool invalid=false;
            try{ModelLayout.Parse("W:"+raw);}catch(InvalidDataException){invalid=true;}
            t.Check(invalid,"拒绝无效车辙 "+raw);
        }
        var small=SnowImprints.Wheels.From(25,SnowTrackGauge.Auto);
        var large=SnowImprints.Wheels.From(50,SnowTrackGauge.Auto);
        t.Check(small.Outer==24.5f&&large.Outer==49f&&large.Tire==2*small.Tire,"不同车体尺寸与模型倍率对应外沿和单道宽");
        var (outer,tire,half)=new SnowTrackGauge(.8f,.25f).Measure(40);
        t.Check(outer==32&&tire==8&&half==12,"手动外宽与两侧中心距一致");
        var setup=new SnowTrackStyle().Apply(UnitRules.ParseSections(
            "[SnowTracks]\nBaseCover=0.77\nLifetime=3\nFootRadius=2.25\nStride=5\nPitch=4\nLimit=64\n"));
        var off=setup.Apply(UnitRules.ParseSections("[SnowTracks]\nEnabled=no\n"));
        t.Check(setup.Cover(true,0)==.77f&&setup.Cover(false,0)==0&&setup.Cover(false,.83f)==.83f&&
            off.Cover(true,1)==0&&setup.FootRadius==2.25f,"按地块和降雪确定覆盖，支持 INI 关闭与尺寸修改");
        var along=Vector2.UnitX;
        var side=SnowImprints.Lateral(-MathF.PI/4);
        var a=new SnowImprints(setup);
        var b=new SnowImprints(setup);
        for(int i=0;i<=20;i++)a.Record(1,i*along,side,small);
        b.Record(1,default,side,small);b.Record(1,20*along,side,small);
        bool same=a.Count==5&&a.Count==b.Count;
        for(int i=0;same&&i<a.Count;i++)same=a.At(i)==b.At(i);
        t.Check(same&&Vector2.Distance(side,Vector2.UnitY)<.0001f,"车辙按距离均匀采样，低帧率无空段");
        var slope=new SnowImprints(setup);
        slope.Record(1,default,side,small);
        slope.Record(1,20*along,side,small,12);
        t.Check(slope.Count==a.Count&&slope.At(0).B==new Vector2(20,-12),"坡地按水平距离采样，落点贴合高程");
        t.Check(slope.At(0).Lift==12 && Math.Abs(slope.At(4).Lift-2.4f)<.0001f,
            "升坡前留下的车辙保留各段接地高度，不随当前车身升高");
        var turn=Vector2.Normalize(new Vector2(-1,1));
        a.Record(1,new(24,4),turn,small);
        t.Check(a.Count==6&&a.At(0).A==a.At(1).B&&a.At(0).SideA==a.At(1).SideB&&
            Math.Abs(a.At(0).SideB.Length()-1)<.0001f,"转向两侧连续，轮距不收缩");
        var corner=a.At(0);
        t.Check(Vector2.Distance(corner.SideA,corner.SideB)*small.Outer*.5f<=setup.Pitch,
            "急转时外沿旋转位移不超过节距，内侧压痕不反折");
        a.Record(1,new(28,4),turn,large);
        t.Check(a.Count==6&&a.At(0).Size==small,"改宽后旧车辙保持原样，新段重新起笔");
        a.Record(1,new(33,4),turn,large);
        a.Record(1,new(98,4),turn,large);
        a.Advance(.4f,0);
        a.Record(1,new(104,4),turn,large);
        t.Check(a.Count==7&&a.At(0).Size==large,"中断或瞬移不连线");
        a.Advance(1,.07f);
        t.Check(a.Count==0,"新雪加快回填");
        var feet=new SnowImprints(setup);
        feet.Record(2,default,default,default);
        feet.Record(2,new(11,0),default,default);
        var trail=new SnowImprints(setup);
        trail.Record(2,default,default,default,15);
        trail.Record(2,10*along,default,default,0);
        t.Check(trail.At(0).Lift==0 && trail.At(1).Lift==7.5f,"步兵脚印独立保存坡上高度");
        t.Check(feet.Count==2&&feet.At(0).A==new Vector2(10,-setup.FootOffset)&&
            feet.At(1).A==new Vector2(5,setup.FootOffset)&&feet.At(0).Size==default,"左右脚按配置步距交替落圆点");
        for(int i=3;i<150;i++)feet.Record(2,new(i*5,0),default,default);
        t.Check(feet.Count==64,"环形缓存限制印记数量");
        feet.Advance(3,0);t.Check(feet.Count==0,"无雪时按配置时长淡出");
        var w=new GameWorld(FrontierMap.Width,FrontierMap.Width);
        w.FillTerrain(0,0,w.Width,w.Height,TerrainType.Clear);
        w.FillTerrain(136,85,1,1,TerrainType.Water);
        w.ConfigureClimates(WeatherClimate.Temperate,null,FrontierMap.Climate,71);
        var overlay=new WeatherOverlay();
        overlay.SetView(w,10,60,1,viewWidth:1280,viewHeight:720);
        var zone=w.Climates!.At(136,84);
        overlay.SetLocalSky(zone.Sky);
        var snow=overlay.SnowAt(136,84,80,90,3);
        t.Check(snow!=null&&overlay.SnowAt(99,99,80,90,8)==null&&overlay.SnowAt(136,85,80,90,8)==null,
            "五境前哨晴天雪区有车辙，邻区干地和水面没有");
        snow!.Record(3,default,side,small);snow.Record(3,new(13,0),side,small);
        int count=snow.Count;
        var point=overlay.TrackPoint(85,91);
        overlay.SetLocalSky(w.Climates.Default.Sky);
        overlay.SetView(w,-2300,310,2,viewWidth:1280,viewHeight:720);
        var projected=overlay.ProjectTrack(point);
        t.Check(projected==new Vector2(-2150,372)&&overlay.TrackPoint(projected.X,projected.Y)==point,
            "缩放和平移后投影仍在同一地面位置");
        overlay.SetView(w,10,60,1,viewWidth:1280,viewHeight:720);
        overlay.SetLocalSky(zone.Sky);
        t.Check(overlay.ProjectTrack(point)==new Vector2(85,91)&&count>0&&overlay.SnowAt(136,84,80,90,3)?.Count==count,
            "跨气候区折返保留原车辙");
        overlay.WaterProbe=(_,_)=>true;
        t.Check(overlay.SnowAt(136,84,80,90,3)==null,"涉水中断车辙");
        overlay.WaterProbe=null;
        overlay.SnowAt(136,84,80,90,3)!.Record(3,new(27,0),side,small);
        t.Check(snow.Count==count,"离水后不横跨水面连线");
    }
}
#endif

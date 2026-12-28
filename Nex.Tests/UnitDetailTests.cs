#if NEX_BETA
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class UnitDetailTests
{
    internal static void Run(TestRunner t)
    {
        var style=new UnitDetailStyle();
        var heli=new Unit(1,"shad",0,4,4,1);
        heli.ConfigureAircraft(3,20,0);
        heli.ConfigureTransport(false,5);
        var guest=new Unit(2,"gi",0,4,4,1);
        var other=new Unit(3,"ggi",0,4,4,1);
        heli.Cargo.Add(guest);
        guest.EnterTransport(heli);
        heli.Cargo.Add(other);
        other.EnterTransport(heli);
        t.Check(style.Host([heli],0)==heli && style.Host([heli],1)==null &&
            style.Host([heli,other],0)==null && style.Host([guest],0)==null,"仅己方单选开放乘员名单");
        t.Check(UnitDetailLayout.AtExit(heli,0)==other && UnitDetailLayout.AtExit(heli,1)==guest,
            "乘员名单按实际卸载顺序读取");
        t.Equal(heli.CargoUsed,heli.PassengerCargoCost(guest)+heli.PassengerCargoCost(other),"逐个占用与总舱容一致");
        var d=UnitDetailLayout.Place(heli,1652,1041,1.28f,8,style.PageSize);
        t.Check(d.Columns==5 && d.Pages(5)==1 && d.Pages(12)==3 && d.Pages(0)==1,"五人同屏，十二人分页");
        t.Check(d.Page(2,4)==0 && d.Page(-1,12)==0 && d.Page(5,12)==2,"卸人或越界时页码有效");
        t.Check(d.PageButton(d.X+d.W-22,d.Y+16)==1 && d.PageButton(d.X+d.W-88,d.Y+16)==-1 &&
            d.PageButton(d.X+d.W-22,d.Y+80)==0,"仅页首箭头响应翻页");
        foreach (float width in new[]{340,512,850,1652})
        {
            var r=UnitDetailLayout.Place(heli,width,600,1,8,8);
            t.Check((r.X+r.W)*r.Scale<=width-7.9f && r.Y>=0 && r.Columns>=1 &&
                r.Contains((r.X+10)*r.Scale,(r.Y+10)*r.Scale) && !r.Contains(width,599),"面板在可用视口内 "+width);
        }
        var off=style.Apply(UnitRules.ParseSections("[UnitDetails]\nEnabled=no\nPageSize=2"));
        var skip=off.Apply(UnitRules.ParseSections("[UnitDetails]\nEnabled=bad\nPageSize=bad"));
        var on=skip.Apply(UnitRules.ParseSections("[UnitDetails]\nEnabled=yes\nPageSize=100"));
        t.Check(off.Host([heli],0)==null && skip==off && off.PageSize==2 && on.Enabled && on.PageSize==8,
            "详情开关、分页数与分层覆盖");
        var full=style.Apply(UnitRules.ParseSections("[UnitDetails]\nScalePercent=100"));
        var compact=full.Apply(UnitRules.ParseSections("[UnitDetails]\nScalePercent=84"));
        t.Check(full==style && full.ScalePercent==100 && compact.ScalePercent==84 &&
            full.Apply(UnitRules.ParseSections("[UnitDetails]\nScalePercent=bad"))==full &&
            style.Apply(UnitRules.ParseSections("[UnitDetails]\nScalePercent=1")).ScalePercent==75 &&
            style.Apply(UnitRules.ParseSections("[UnitDetails]\nScalePercent=110"))==full,"面板比例按层覆盖及限幅");
        foreach (var u in new[]{heli,new Unit(22,"harv",0,6,6,1)})
        {
            UnitDetailLayout Panel(float scale,int percent) =>
                UnitDetailLayout.Place(u,1652,1041,scale,8,style.PageSize,style.AllowOrdering,percent);
            var old=Panel(1.28f,full.ScalePercent);
            var small=Panel(1.28f,compact.ScalePercent);
            t.Check(System.MathF.Abs(small.Scale/old.Scale-.84f)<.0001f && small.Columns==old.Columns &&
                System.MathF.Abs(small.X*small.Scale-8)<.01f && System.MathF.Abs((small.Y+small.H)*small.Scale-1033)<.01f,
                "紧凑面板左下固定，分页不变 "+u.Type);
            float x=(old.X+old.W)*old.Scale-2;
            t.Check(old.Contains(x,1020) && !small.Contains(x,1020) && small.Contains(12,1020) &&
                !small.Contains(12,small.Y*small.Scale-2),"缩小后右侧、上方归还战场 "+u.Type);
            t.Check(Panel(.7f,84)==Panel(.7f,100) && Panel(.9f,84).Scale==.8f,"窄屏面板文字保护 "+u.Type);
        }
        var stacked=style.Apply(UnitRules.ParseSections("[UnitDetails]\nBottomCenter=no"));
        t.Check(style.BottomCenter && !stacked.BottomCenter &&
            stacked.Apply(UnitRules.ParseSections("[UnitDetails]\nBottomCenter=bad"))==stacked,
            "底部停靠默认开启，非法配置不覆盖");
        foreach (var u in new[]{heli,new Unit(23,"harv",0,6,6,1)})
        {
            UnitDetailLayout Dock(float width,UnitDetailStyle options,bool flight=true) =>
                UnitDetailLayout.Place(u,width,900,1,16,options.PageSize,options.AllowOrdering,
                    options.ScalePercent,options.BottomCenter,flight);
            var center=Dock(1478,style);
            var prior=Dock(1478,stacked);
            t.Check(center.BesideCommands && center.W==prior.W && center.H==prior.H &&
                center.Scale==prior.Scale && center.Columns==5 && center.X+center.W/2==739 &&
                center.Y+center.H==884 && prior.X==16 && prior.Y+prior.H==766,
                "恢复原尺寸并与编队栏底部对齐 "+u.Type);
            t.Check(center.Contains(739,880) && !center.Contains(24,726) &&
                !center.Contains(739,center.Y-1),"战场与详情命中同步 "+u.Type);
            var tight=Dock(1150,style);
            t.Check(tight.BesideCommands && tight.X>=348 && tight.X+tight.W<=874 && tight.Y+tight.H==884,
                "较窄屏幕不覆盖两侧按钮 "+u.Type);
            t.Check(Dock(950,style)==Dock(950,stacked),"窄屏退回上下排列 "+u.Type);
            var classic=Dock(1478,style,false);
            t.Check(classic.X+classic.W/2==739 && classic.Y+classic.H==884,"普通界面底部居中 "+u.Type);
        }
        var instant=style.Apply(UnitRules.ParseSections("[UnitDetails]\nSlideMs=0"));
        t.Check(style.SlideMs==200 && instant.SlideMs==0 &&
            instant.Apply(UnitRules.ParseSections("[UnitDetails]\nSlideMs=x"))==instant &&
            style.Apply(UnitRules.ParseSections("[UnitDetails]\nSlideMs=-1"))==instant &&
            style.Apply(UnitRules.ParseSections("[UnitDetails]\nSlideMs=999")).SlideMs==500,"详情滑入时长配置");
        var slide=new HudSlide();
        var docked=UnitDetailLayout.Place(heli,1478,900,1,16,5,true,100,true,true);
        slide.Update(true,0,style.SlideMs,true);
        var start=slide.Position(docked,900);
        t.Check(start.Y==900 && !start.Contains(740,899),"首帧在屏幕下方，不拦截战场输入");
        slide.Update(true,.1f,style.SlideMs,true);
        var halfway=slide.Position(docked,900);
        t.Check(halfway.Y==738 && halfway.X==docked.X && halfway.Scale==docked.Scale &&
            !halfway.Contains(740,737) && halfway.Contains(740,739),"滑入时画面、悬停与点击共用位置");
        slide.Update(true,.2f,style.SlideMs,true);
        t.Check(slide.Position(docked,900)==docked,"按时准确停靠");
        slide.Update(true,.3f,style.SlideMs,true);
        t.Check(slide.Position(docked,900)==docked,"连续有详情时不重复播放");
        slide.Update(false,.4f,style.SlideMs,true);
        t.Check(slide.Retracting && slide.Position(docked,900)==docked,"收起首帧保留停靠位置");
        slide.Update(false,.5f,style.SlideMs,true);
        t.Check(slide.Position(docked,900)==halfway,"相同时长反向经过同一位置");
        slide.Update(false,.6f,style.SlideMs,true);
        t.Check(!slide.Retracting && slide.Position(docked,900)==start,"200 毫秒收起并释放面板");
        slide.Update(true,.7f,style.SlideMs,true);
        t.Check(slide.Position(docked,900)==start,"收起后重新滑入");
        slide.Update(true,.71f,style.SlideMs,false);
        t.Check(slide.Position(docked,900)==docked,"关闭动效立即停靠");
        slide.Update(false,.8f,style.SlideMs,false);
        t.Check(!slide.Retracting && slide.Position(docked,900)==start,"关闭动效立即收起");
        slide.Update(true,.9f,instant.SlideMs,true);
        t.Check(slide.Position(docked,900)==docked,"零时长直接显示");
        slide.Update(false,1,0,true);
        t.Check(!slide.Retracting && slide.Position(docked,900)==start,"零时长立即收起");
        slide.Update(true,2,200,true);
        slide.Update(true,2.1f,200,true);
        slide.Update(false,2.1f,200,true);
        t.Check(slide.Position(docked,900)==halfway,"滑入中途取消不跳位");
        slide.Update(false,2.15f,200,true);
        var reversal=slide.Position(docked,900);
        slide.Update(true,2.15f,200,true);
        t.Check(!slide.Retracting && slide.Position(docked,900)==reversal,"收起中途重新选中不跳位");
        slide.Update(true,2.2f,200,true);
        t.Check(slide.Position(docked,900)==halfway,"中途折返保留原速度");
        var world=new GameWorld(24,24);
        var miner=new Unit(21,"harv",0,6,6,1);
        t.Check(style.Host([miner],0)==miner && world.HarvestStatusOf(miner).Phase==null,
            "未分配矿车没有伪造采掘任务");
        world.OrderHarvest(miner,6,6);
        t.Check(world.HarvestStatusOf(miner) is {Phase:GameWorld.HarvestPhase.Approach,HasTarget:true,Interrupted:false},
            "显示当前采矿目标");
        world.CancelHarvest(miner);
        t.Check(world.HarvestStatusOf(miner).Interrupted,"手动打断后不沿用旧采矿状态");
        heli.TakeDamage(heli.MaxHp);
        t.Check(style.Host([heli],0)==null,"阵亡后关闭详情");
    }
}
#endif

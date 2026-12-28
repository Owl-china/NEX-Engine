#if NEX_BETA
using System.Numerics;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class FootWaveTests
{
    internal static void Run(TestRunner t)
    {
        var style=new WadingStyle();
        var off=style.Apply(UnitRules.ParseSections("[InfantryWading]\nEnabled=no\nStep=12\nSpeed=52"));
        var custom=off.Apply(UnitRules.ParseSections("[InfantryWading]\nEnabled=yes\nRadius=200\nLifetime=NaN"));
        t.Check(!off.Enabled && custom.Enabled && custom.Step==12 && custom.Speed==52 &&
            custom.Radius==26 && custom.Lifetime==style.Lifetime,"涉水 INI 覆盖、边界和非法值回退");
        var path=new FootWaves();
        Vector2 p=FootWaves.Plane(17.5f,22.25f);
        Vector2 delta=new(10,0);
        path.Contact(2,p,0,.55f,true,off);
        path.Contact(2,p+delta*2,.1f,.55f,true,off);
        t.Check(path.Trail.Count==0,"禁用后不产生水纹");
        path.Contact(2,p,0,.55f,true,custom);
        path.Contact(2,p+delta,.12f,.55f,true,custom);
        t.Check(path.Trail.Count==0,"INI 步距延后落脚");
        path.Clear();
        path.Contact(2,p,0,.55f,true,style);
        path.Contact(2,p+delta,.12f,.55f,true,style);
        path.Contact(2,p+2*delta,.30f,.55f,true,style);
        t.Check(path.Trail.Count==2 && path.Trail[0].Side == -path.Trail[1].Side &&
            path.Trail[0].Point.Y>p.Y && path.Trail[1].Point.Y<p.Y,"步兵移动左右脚交替排水");
        if(path.Trail.Count!=2) return;
        var first=path.Trail[0];
        foreach (int level in new[]{1,2,3,4,5})
        {
            var q=GraphicsQuality.Resolve((QualityLevel)level,0,1920,1080);
            t.Equal(6+6*level,q.FootWaveSegments,"涉水波峰分段 "+level);
            t.Check(q.ParticleCount(style.Droplets)==new[]{0,2,4,7,9}[level-1],"涉水水珠分级 "+level);
            var origin=new Vector2(840,510);
            var screen=(p-origin)*new Vector2(2,1);
            foreach(var pan in new[]{new Vector2(250,22),new Vector2(-45,123),Vector2.Zero})
            {
                var visible=screen-pan;
                var world=FootWaves.World((visible+pan)/new Vector2(2,1)+origin);
                path.Contact(2,FootWaves.Plane(world.X,world.Y)+2*delta,.35f,.55f,true,style);
            }
            t.Check(path.Trail.Count==2 && path.Trail[0]==first,"平移和折返不产生额外水花 "+level);
        }
        path.Contact(2,p+2*delta,.4f,.55f,false,style);
        path.Contact(2,p+delta,.48f,.55f,true,style);
        path.Contact(2,p+delta*8,.52f,.55f,true,style);
        path.Contact(2,p+delta*10,.86f,.55f,true,style);
        path.Contact(2,p+delta*11,.91f,0,true,style);
        t.Check(path.Trail.Count==2,"站立、重启、瞬移、断帧和干地不补画步迹");
        path.Age(1.05f,style);
        t.Check(path.Trail.Count==1,"先落脚的水纹先消失");
        path.Age(1.3f,style);
        t.Check(path.Trail.Count==0,"停步后水面恢复");
        var small=style with {Limit=16};
        for(int i=0;i<30;i++) path.Contact(11,p+i*delta,i*.1f,.42f,true,small);
        t.Check(path.Trail.Count==16,"多人涉水痕迹上限");
        path.Clear();
        t.Check(path.Trail.Count==0,"换图不残留水纹");
    }
}
#endif

#if NEX_BETA
using System;
using System.Linq;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.Tests;

internal static partial class StockParityTests
{
    private static void Launchers(TestRunner t,string type,int slots,int spacing,int rest,float damage)
    {
        var w=World(Faction.Soviet);
        if(type!="v3")w.FillTerrain(0,0,19,72,TerrainType.Water);
        var parent=w.Spawn(type,0,10,10,1);
        var target=w.Spawn("smcv",1,24,10,1,40000);
        w.OrderAttack(new[]{parent},target);
        var seen=new HashSet<Shell>();
        var events=new List<int>();
        int limit=2*(rest+160);
        for(int i=1;i<limit && events.Count<slots*2;i++)
        {
            w.Update(1f/30);
            foreach(var shot in w.Shells)
            {
                if(shot.Shooter!=parent || !seen.Add(shot))continue;
                events.Add(i);
                t.Check(shot.Damage==damage && shot.Target==target,type+" 发射真实弹头");
                t.Check(parent.SpawnRackEmpty==(events.Count%slots==0),type+" 空架状态与实际发射数同步");
            }
        }
        t.Check(parent.SpawnPool is {Missile:true} pool && pool.Slots==slots &&
            !w.Units.Any(u=>u.HomeCarrierId==parent.Id),type+" 导弹发射位不生成甲板飞机");
        t.Check(events.Count==slots*2 && events[0]>=40 && events.Zip(events.Skip(1)).Select((item,i)=>
            i==slots-1 ? item.Second-item.First>=rest*2 && item.Second-item.First<=(rest+10)*2 : item.Second-item.First==spacing*2).All(ok=>ok),
            type+" 分次发射并按准备和再生计时，30 Hz 发射帧 "+string.Join(",",events));
        t.Check(target.Hp<target.MaxHp,type+" 完成第一轮实际伤害");
    }

    private static void SpawnerChanges(TestRunner t)
    {
        Launchers(t,"v3",1,20,200,231);
        var w=World();
        var ship=w.Spawn("carrier",0,12,12,1);
        var aim=Put(w,"barracks",25,12,1);
        w.OrderAttack(new[]{ship},aim);
        Advance(w,3.1f);
        var planes=w.Units.Where(p=>p.IsStrikeCraft).ToArray();
        t.Check(planes.Length==2 && planes.All(u=>u.MaxHp==111 && u.WeaponName=="HornetBombE"),
            "母舰按子机合并后的武器与生命出动，修改 SpawnsNumber 只派两架");
    }
}
#endif

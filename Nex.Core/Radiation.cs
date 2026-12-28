#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    public sealed class RadiationField(int x,int y,int radius,float margin)
    {
        public int X {get;}=x;
        public int Y {get;}=y;
        public int Radius {get;}=radius;
        public float Level {get;internal set;}
        internal int Highest,Start,End,Steps;
        public float At(int cellX,int cellY)
        {
            int dx=cellX-X,dy=cellY-Y;
            if(Math.Abs(dx)>Radius || Math.Abs(dy)>Radius)return 0;
            float limit=Math.Max(.001f,Radius+margin);
            return Level*Math.Max(0,1-MathF.Sqrt(dx*dx+dy*dy)/limit);
        }
    }

    private readonly List<RadiationField> _radiation=new();
    public IReadOnlyList<RadiationField> RadiationFields => _radiation;
    private double _fieldClock;
    private int _nextDose;
    public float RadiationAt(float x,float y)
    {
        float result=0;
        foreach(var f in _radiation)result+=f.At((int)x,(int)y);
        return result;
    }

    partial void Contaminate(float x,float y,float radius,int level,int owner)
    {
        if(level<=0||BattleRules.Active is not {} rules||!rules.Special.Has("Radiation",true))return;
        var settings=rules.Radiation;
        RadiationField? field=null;
        foreach(var existing in _radiation)
            if(existing.X==(int)x && existing.Y==(int)y){field=existing;break;}
        if(field==null)
        {
            field=new((int)x,(int)y,Math.Clamp((int)radius,0,128),rules.Special.Value("RadiationCellMargin",.5f,0));
            _radiation.Add(field);
        }
        field.Highest=Math.Min(settings.Int("RadLevelMax",500,1,100000),level+(int)field.Level);
        field.Level=field.Highest;
        field.Start=(int)_fieldClock;
        int duration=field.Highest*settings.Int("RadDurationMultiple",1,1,1000);
        field.End=field.Start+duration;
        field.Steps=Math.Max(1,duration/settings.Int("RadLevelDelay",90,1));
    }

    private void UpdateFields(float dt,BattleRules rules)
    {
        var config=rules.Radiation;
        _fieldClock+=dt*WeaponTicks;
        int now=(int)_fieldClock;
        int decay=config.Int("RadLevelDelay",90,1);
        int apply=config.Int("RadApplicationDelay",16,1);
        for(int i=_radiation.Count-1;i>=0;i--)
        {
            var site=_radiation[i];
            if(now>=site.End){_radiation.RemoveAt(i);continue;}
            int elapsed=(now-site.Start)/decay;
            site.Level=site.Highest*Math.Max(0,site.Steps-elapsed)/(float)site.Steps;
        }
        if(_nextDose==0)_nextDose=apply;
        if(now<_nextDose)return;
        int ticks=1+(now-_nextDose)/apply;
        _nextDose+=ticks*apply;
        if(_radiation.Count==0 || WarheadRules.Get(config["RadSiteWarhead"]) is not {} head)return;
        float factor=config.Value("RadLevelFactor",.2f,0);
        foreach(var u in _units)
        {
            if(u.IsDead || u.IsLoaded || AirborneTarget(u) || rules.Actor(u.ProfileType).Has("ImmuneToRadiation"))continue;
            float level=RadiationAt(u.X,u.Y);
            if(level<=0)continue;
            float damage=(int)(level*factor)*u.DamageMultiplierFor(head);
            if(damage<=0)continue;
            DamageUnit(u,damage*ticks,null,new DamageOrigin(DeathCause.Splash,Warhead:head.Name));
        }
    }

    private void Radiate(Unit source,BattleRules rules)
    {
        if(source.NextEruption>MatchSeconds || !source.IsRadiationSource ||
            WeaponRules.Get(source.WeaponName) is not {Cooldown:{} delay} gun ||
            WarheadRules.Get(gun.Warhead) is not {} head)return;
        source.NextEruption=MatchSeconds+delay;
        Contaminate(source.X,source.Y,head.CellSpread,rules.Row(gun.Name).Int("RadLevel"),source.Owner);
        PushSound(Media.Report(gun.Name,null),(source.X,source.Y));
    }
}
#endif

#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class GameWorld
{
    public static float NukeTravelTime => BattleRules.Active is {SuperWeapons:true} db ?
        db.Support.Value("NuclearWarningSeconds",NuclearMissileWarningSeconds,.1f,60) : NuclearMissileWarningSeconds;
    public static float StormWarning => BattleRules.Active is {SuperWeapons:true} db ?
        db.General.Frames("LightningDeferment") : WeatherStormWarningSeconds;
    public static float CloudRadius => BattleRules.Active is {SuperWeapons:true} db ?
        db.General.Value("LightningCellSpread",10,0)/2 : WeatherStormRadius;

    private static float StormLength => BattleRules.Active is {SuperWeapons:true} db ?
        StormWarning+db.General.Frames("LightningStormDuration")+
        db.Support.Frames("CloudLifeFrames",30) : WeatherStormDurationSeconds;
    private static float StormDamage => BattleRules.Active is {SuperWeapons:true} db ?
        db.General.Value("LightningDamage",250,0) : WeatherStormStrikeDamage;

    private void StepStockStorm(WeatherStormState storm,BattleRules rules)
    {
        var general=rules.General;
        float frame=1f/UnitRules.LogicFramesPerSecond;
        float until=StormWarning+general.Frames("LightningStormDuration");
        float spacing=general.Value("LightningSeparation",3,0);
        float life=Math.Max(frame,rules.Support.Frames("CloudLifeFrames",30));
        float delay=Math.Min(life,Math.Max(frame,rules.Support.Frames("CloudHitFrames",15)));
        while(storm.NextStrike<until && storm.Elapsed>=storm.NextStrike)
        {
            storm.Clouds.Add((storm.X,storm.Y,storm.NextStrike));
            storm.NextStrike+=Math.Max(frame,general.Frames("LightningHitDelay",10));
        }
        while(storm.ScatterAt<until && storm.Elapsed>=storm.ScatterAt)
        {
            int attempts=rules.Support.Int("ScatterAttempts",10,1,100);
            for(int i=0;i<attempts;i++)
            {
                int r=(int)CloudRadius;
                float x=storm.X+storm.Scatter.Next(-r,r+1);
                float y=storm.Y+storm.Scatter.Next(-r,r+1);
                if(!IsInside(x,y))continue;
                bool clear=true;
                foreach(var cloud in storm.Clouds)
                {
                    float dx=cloud.X-x,dy=cloud.Y-y;
                    if(dx*dx+dy*dy<spacing*spacing){clear=false;break;}
                }
                if(!clear)continue;
                storm.Clouds.Add((x,y,storm.ScatterAt));
                break;
            }
            storm.ScatterAt+=Math.Max(frame,general.Frames("LightningScatterDelay",5));
        }
        for(int i=storm.Clouds.Count-1;i>=0;i--)
        {
            var cloud=storm.Clouds[i];
            if(storm.Elapsed>=cloud.At+delay && storm.Previous<cloud.At+delay)
            {
                _effects.Add(new Effect(EffectKind.Lightning,cloud.X,cloud.Y,1,.4f));
                if(!PresentLightning(cloud.X,cloud.Y,.8f))
                    _effects.Add(new Effect(EffectKind.Explosion,cloud.X,cloud.Y,.8f,.55f));
                if(WarheadRules.Get(general["LightningWarhead"]) is {} head)
                    DamageArea(storm.Owner,cloud.X,cloud.Y,StormDamage,null,head,DeathCause.Lightning,null,rules,
                        rules.Support.Has("BlastAllSides",true));
                WeatherStrikeVersion++;
            }
            if(storm.Elapsed>=cloud.At+life)storm.Clouds.RemoveAt(i);
        }
        storm.Previous=storm.Elapsed;
    }
}
#endif

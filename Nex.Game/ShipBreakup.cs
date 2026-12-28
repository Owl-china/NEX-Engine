#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Globalization;
using Nex.Core;
using static System.MathF;

namespace Nex.App;

internal readonly record struct BreakupProfile(int Variant,float Seconds,float Radius)
{
    internal int Pick(int sample) => Variant==0 ? 1+(int)((uint)sample%3) : Variant;
}

internal sealed class BreakupRules
{
    private readonly BreakupProfile[] _profiles=
        [default,new(0,1.85f,.80f),new(0,2.45f,1.18f),new(0,3.1f,1.62f)];
    public bool Enabled {get;private set;}=true;
    public int Limit {get;private set;}=24;
    public float SplashScale {get;private set;}=1;
    public float SplashDelay {get;private set;}=1;
    public BreakupProfile this[ShipClass tier]=>_profiles[(int)tier];
    public void Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("ShipBreakup",out var row)) return;
        float Read(string key,float fallback,float min,float max)=>
            float.TryParse(row.GetValueOrDefault(key),NumberStyles.Float,CultureInfo.InvariantCulture,out var value)
            && float.IsFinite(value)
                ? Math.Clamp(value,min,max) : fallback;
        Enabled=row.GetValueOrDefault(nameof(Enabled))?.Trim().ToLowerInvariant() switch
        {
            "yes" or "true" or "1"=>true, "no" or "false" or "0"=>false, _=>Enabled
        };
        Limit=(int)Read(nameof(Limit),Limit,0,64);
        SplashScale=Read(nameof(SplashScale),SplashScale,0,2);
        SplashDelay=Read(nameof(SplashDelay),SplashDelay,0,2);
        for(int i=1;i<_profiles.Length;i++)
        {
            string prefix=((ShipClass)i)+".";
            var p=_profiles[i];
            _profiles[i]=new((int)Read(prefix+"Variant",p.Variant,0,3),
                Read(prefix+"Seconds",p.Seconds,.4f,8),Read(prefix+"Radius",p.Radius,.25f,4));
        }
    }
}

// A pulse is defined in the lost ship's local frame. Delay is a fraction of its entire sequence.
// Heat controls the brief incandescent core, not the colour of the water or any combat damage.
internal readonly record struct BreakupPulse(float Delay,float Fore,float Port,float Power,float Heat,
    float Inclination=0,float Ring=0,float Height=1);

internal readonly record struct BottomBurst(int Id,bool Friendly,Vector2 Center,Vector2 Axis,
    float Depth,float Length,ShipClass Class,int Variant,float Radius,float Seconds,float Age=0)
{
    public int Style=>3*((int)Class-1)+Variant;
    public float Phase=>Math.Clamp(Age/Seconds,0,1);
    public Vector2 Side=>new(-Axis.Y,Axis.X);
    public SplashTier Splash=>Class switch
    {
        ShipClass.Small=>SplashTier.Shell, ShipClass.Medium=>SplashTier.Heavy, _=>SplashTier.Bomb
    };
    // Arrival and duration are always inside the same bounded lifetime as the underwater pulse.
    public float SurfaceDelay(float delay)=>Min(.32f,(.055f+.045f*Depth)*delay/Seconds);
    public float SprayPhase(BreakupPulse p,float delay)
    {
        float start=p.Delay+SurfaceDelay(delay);
        float length=Min(1-start,new WaterImpact(Splash,Variant-1).Duration*(.89f+.16f*p.Power)/Seconds);
        return (Phase-start)/length;
    }
    public int PulseCount=>Style switch { 2 or 4 or 6 or 9=>2, 5 or 7=>3, 8=>5, _=>1 };
    public BreakupPulse Pulse(int index)=>Style switch
    {
        // Small craft: one compact charge, a pair of collapsing pockets, or a sheared pressure jet.
        1=>new(0,0,0,1,.84f,0,.06f,.88f),
        2=>index==0 ? new(0,-.49f,-.19f,.74f,.22f,-.37f,.19f) : new(.105f,.52f,.21f,.69f,.13f,.45f,.32f),
        3=>new(0,.07f,-.11f,.9f,.65f,1.42f,0,1.34f),
        // Destroyers: separated fore and aft charges, a broadside row, or a rolling toroidal cavity.
        4=>index==0 ? new(0,.69f,0,.83f,.86f) : new(.136f,-.62f,0,.91f,.88f),
        5=>new(index*.048f,(index-1)*.56f,.23f,.77f, .53f, .83f+index*.29f,0,.84f),
        6=>index==0 ? new(0,0,0,1.07f,.12f,0,.78f,.91f) : new(.19f,0,0,.63f,.24f,0,.37f,1.27f),
        // Capital ships: magazine and two vents, a travelling keel failure, a deep secondary implosion.
        7=>index==0 ? new(0,.08f,0,1.1f,1,0,.08f,1.18f)
            : new(.064f+index*.043f,index==1?-.46f:.4f,index==1?.32f:-.32f,.68f,.78f,index==1?.56f:-.56f),
        8=>new(index*.054f,(index-2)*.405f,0,index==2?.85f:.63f,.77f,index%2==0?.17f:-.2f,.06f,.91f),
        _=>index==0 ? new(0,0,0,1.15f,.41f,0,.51f,.71f) : new(.231f,0,0,.93f,.89f,0,.15f,1.43f)
    };
    public Vector2 Origin(BreakupPulse p)=>Center+Axis*(p.Fore*Length)+Side*(p.Port*Radius);
    public static string Name(ShipClass tier,int variant)=>(tier,variant) switch
    {
        (ShipClass.Small,1)=>"闪爆气团", (ShipClass.Small,2)=>"双泡破裂", (ShipClass.Small,3)=>"斜向喷流",
        (ShipClass.Medium,1)=>"艏尾连爆", (ShipClass.Medium,2)=>"舷侧冲爆", (ShipClass.Medium,3)=>"涡环上涌",
        (ShipClass.Large,1)=>"弹舱殉爆", (ShipClass.Large,2)=>"龙骨连爆", (ShipClass.Large,3)=>"深水脉冲",
        _=>string.Empty
    };
}

// Fixed storage. No reference to a Unit, VXL art, deck, texture, or per-particle allocation.
internal sealed class BottomBursts
{
    private BreakupRules _rules=new();
    private BottomBurst[] _live=[];
    public int Count {get;private set;}
    public ReadOnlySpan<BottomBurst> Live=>_live.AsSpan(0,Count);
    public void Reset(BreakupRules rules)
    {
        Count=0;
        _rules=rules;
        int capacity=rules.Enabled?rules.Limit:0;
        if(_live.Length!=capacity) _live=new BottomBurst[capacity];
    }

    public void Emit(int id,bool friendly,Vector2 center,HullProfile hull,HullResponse motion,float bed,int sample)
    {
        var tier=motion.Loss.Class;
        if(_live.Length==0 || tier==ShipClass.None || motion.Loss.Deep || motion.Flooding<1) return;
        var profile=_rules[tier];
        var pose=motion.Current;
        // Oldest first, including two discharges in the same frame. No pending queue after overload.
        if(Count==_live.Length)
        {
            Array.Copy(_live,1,_live,0,Count-1);
            Count--;
        }
        float depth=Math.Clamp(-pose.Heave,.18f,Max(.18f,bed));
        _live[Count++]=new(id,friendly,center,new(pose.Cos,pose.Sin),depth,hull.Length,tier,
            profile.Pick(sample),profile.Radius,profile.Seconds);
    }
    public void Advance(float dt)
    {
        if(Count==0 || dt<=0) return;
        int keep=0;
        foreach(var b in Live)
            if(b.Age+dt<b.Seconds) _live[keep++]=b with {Age=b.Age+dt};
        Count=keep;
    }
}
#endif

#if NEX_BETA
using System;
using static System.MathF;

namespace Nex.Core;

/// <summary>Normalised flooding profile. Pitch, roll and spin are in hull space, never 2D sprite transforms.</summary>
public readonly record struct ShipLoss(ShipClass Class,int Variant,bool Whirlpool,bool Deep=false)
{
    public static ShipLoss For(Unit ship,NavalRules rules,int? sample=null)
    {
        var tier=ship.Ship.Class;
        return new(tier,rules.Variant(tier,sample??ship.Id),ship.LostInGyre);
    }

    public float Size => Class switch { ShipClass.Small=>.71f, ShipClass.Large=>1.32f, _=>1 };
    public float BreakAt => (Class,Variant) switch
    {
        (ShipClass.Small,1)=>.34f, (ShipClass.Small,2)=>.43f, (ShipClass.Small,3)=>.51f,
        (ShipClass.Medium,1)=>.46f, (ShipClass.Medium,2)=>.53f, (ShipClass.Medium,3)=>.39f,
        (ShipClass.Large,1)=>.55f, (ShipClass.Large,2)=>.61f, _=>.48f
    };
    public static float Ease(float start,float end,float t)
    {
        float x=Math.Clamp((t-start)/(end-start),0,1);
        return x*x*(3-2*x);
    }

    public const float FreeDepth=3.6f;
    public static float Dive(float t)=>Ease(.43f,1,t);

    public ShipMotion Apply(ShipMotion afloat,HullProfile shape,float t,float side,float deepDrop=5.2f)
    {
        if (t<=0) return afloat;
        // Angles start with the actual last damage list. A short counter-roll or arrested
        // descent between compartments lets the next section hit the water as a separate beat.
        float a=Ease(0,BreakAt,t), b=Ease(BreakAt-.1f,.81f,t), c=Ease(.58f,.92f,t);
        float rebound=Sin(PI*b);
        var (pitch,roll,yaw,drop)=(Class,Variant) switch
        {
            (ShipClass.Small,1)=>(-1.06f*a-.22f*b, .36f*a+.42f*b, .63f*a, .15f*a+.22f*b),
            (ShipClass.Small,2)=>(-.14f*a+.28f*b, 1.86f*a+.95f*b, -.36f*b, .07f*a+.14f*b),
            (ShipClass.Small,3)=>(.28f*a+.96f*b, -.64f*a+.53f*rebound, .19f*a-.73f*b, .19f*a+.17f*b),
            (ShipClass.Medium,1)=>(-.53f*a-.73f*b, -.24f*a+.43f*b, .18f*a+.23f*b, .12f*a+.3f*b),
            (ShipClass.Medium,2)=>(.18f*a-.48f*b, 1.08f*a-.52f*rebound+.83f*b, .38f*a, .11f*a+.28f*b),
            (ShipClass.Medium,3)=>(.72f*a-.43f*b+.47f*c, -.22f*a-1.21f*b, -.19f*a-.38f*b, .14f*a+.23f*b),
            (ShipClass.Large,1)=>(-.36f*a-.6f*b, .18f*a+.37f*b, .12f*a+.12f*b, .12f*a+.16f*b),
            (ShipClass.Large,2)=>(-.05f*a+.26f*b, .34f*a+1.78f*b, -.18f*b, .12f*a+.12f*b),
            _=>(.32f*a-.52f*b, -.19f*a+.28f*b, .08f*a-.15f*b, .24f*a+.38f*b)
        };
        float sign=side>0?-1:1;
        yaw*=sign;
        if (Whirlpool)
        {
            yaw+=Ease(0,.85f,t)*(Class==ShipClass.Small?3.5f:1.85f);
            roll+=sign*.46f*a;
            drop+=.11f*a;
        }
        var (s,cx)=SinCos(yaw);
        // The bow levels out before contact. Preserve the low side and the last yaw of each loss.
        if(!Deep) pitch*=1-Ease(.67f,1,t);
        float entry=drop*Size + .21f*Abs(Sin(pitch))*shape.Length;
        float z=Deep ? float.Lerp(afloat.Heave-entry,-deepDrop,Ease(.34f,1,t))
            : float.Lerp(afloat.Heave-entry,-FreeDepth,Dive(t));
        return afloat with
        {
            Heave=z, Pitch=afloat.Pitch+pitch, Roll=afloat.Roll+sign*roll,
            Cos=afloat.Cos*cx-afloat.Sin*s, Sin=afloat.Cos*s+afloat.Sin*cx
        };
    }
}
#endif

#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Follow the depression through the same spring integrator as ordinary swell. A heavy
    // hull spans the hole, so its centre of buoyancy descends less than the water at the keel.
    private ShipMotion GyreBuoyancy(Unit ship,Vector2 center,HullProfile hull,ShipMotion pose)
    {
        if (!ship.LostInGyre && _waterDepth.Gyre==null) return pose;
        var r=center-(ship.LostInGyre?ship.LossEye:_waterDepth.Gyre!.SurfaceCenter);
        float distance=r.Length();
        float load=ship.LostInGyre?1:ship.GyreStrength;
        float span=1/(1+hull.Length*.39f);
        float plunge=load*span/(1+distance*distance*.54f);
        var axis=new Vector2(pose.Cos,pose.Sin);
        var slope=r/Max(.7f,distance);
        float swing=Sin(_sea.Time*3.1f+ship.Id);
        return pose with
        {
            Heave=pose.Heave-1.05f*plunge+.045f*load*swing,
            Pitch=pose.Pitch+.25f*plunge*Vector2.Dot(slope,axis)+.041f*load*swing,
            Roll=pose.Roll+.35f*plunge*Vector2.Dot(slope,new(-axis.Y,axis.X))+.13f*span*load
        };
    }

    private Vector2 LossCenter(Voyage track)
    {
        var p=track.Position+new Vector2(.5f);
        if (!track.Motion.Loss.Whirlpool) return p;
        float t=ShipLoss.Ease(0,.78f,track.Motion.Flooding);
        return track.LossEye+Vector2.Transform((1-t)*(p-track.LossEye),Matrix3x2.CreateRotation(t*2.8f));
    }

}
#endif

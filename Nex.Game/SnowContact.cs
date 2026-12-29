#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class VoxelUnitArt
{
    // VXL frame 0 is the same reference pose used by the Studio layout editor.
    // Cache by the installed layout object. A hot reload replaces that object.
    private ModelLayout? _trackLayout;
    private (float Width,float CenterY,float Bottom,float Length) _trackHull;
    internal (float Width,float CenterY,float Bottom,float Length) TrackHull(ModelLayout? layout)
    {
        if(_trackHull.Width>0&&ReferenceEquals(_trackLayout,layout))return _trackHull;
        var body=Ra2Game.BodyPose(layout);
        Vector3 low=new(float.PositiveInfinity),high=new(float.NegativeInfinity);
        foreach(var part in SolidParts(0))
            part.Surface.IncludeSurfaceBounds(part.Placed(layout,ModelLayout.Body)*body,ref low,ref high);
        float width=high.Y-low.Y,bottom=low.Z;
        _trackLayout=layout;
        return _trackHull=width>0&&float.IsFinite(width+bottom)
            ?(width,(high.Y+low.Y)*.5f,bottom,high.X-low.X):default;
    }
}

public sealed partial class Ra2Game
{
    private void RecordSnowContact(Unit unit,float feetX,float feetY,int slot)
    {
        if(!SnowTrackStyle.Active.Enabled||unit.HasJetpack&&unit.Altitude>0||unit.RightingAfterVortex)return;
        var (x,y)=slot==0?unit.RenderPosition(_battleClock.Fraction):_unitRows[slot].Position;
        var tracks=_weatherOverlay.SnowAt((int)MathF.Floor(x),(int)MathF.Floor(y),feetX,feetY,unit.Id);
        if(tracks==null)return;
        // Measure stride on the flat map, then place each contact at its
        // interpolated elevation. A slope must not add distance to the odometer.
        var flat=FlatFeet(unit,x,y);
        float level=(flat.Y-feetY)/(TileHeight*Zoom*.5f);
        var point=_weatherOverlay.TrackPoint(feetX,flat.Y);
        if(!unit.IsVehicle)
        {
            tracks.Record(unit.Id,point,default,default,level*TileHeight);
            return;
        }

        // Use the hull's support plane, not its cell center, muzzle or turret.
        var layout=PartLayout(unit);
        var key=slot==0?ArtKeyOf(unit):_unitRows[slot].Key;
        var hull=_unitArts.TryGetValue(key,out var art)?art.TrackHull(layout):default;
        float scale=_studio?.ModelRatio(unit.Type)??1;
        float width=hull.Width>0?hull.Width*scale:unit.FootprintWidth*(TileWidth*.5f);
        if(hull.Width>0)
        {
            point.Y-=2*hull.Bottom*VoxelSurface.Vertical*scale;
            if(_maxTileLevel>0&&SnowTrackStyle.Active.SupportSpan>0)
            {
                // Average height along the contact patch. Preserve the center
                // of a linear ramp and suppress the single-cell sawtooth on snow.
                var (sin,cos)=MathF.SinCos(unit.BodyAngle);
                float span=hull.Length*scale/TileWidth*SnowTrackStyle.Active.SupportSpan;
                float Support(float offset)
                {
                    float px=x+cos*span*offset,py=y+sin*span*offset;
                    if(!_world.IsInside((int)px,(int)py)||_world.TerrainAt((int)px,(int)py) is TerrainType.Rock or TerrainType.Water)
                        return level;
                    return GroundLevel(px,py);
                }
                level=(Support(-1)+2*Support(-.5f)+2*level+2*Support(.5f)+Support(1))*.125f;
            }
        }
        var gauge=layout?.SnowTracks??ModelLayout.For(unit.Type)?.SnowTracks??SnowTrackGauge.Auto;
        var wheels=SnowImprints.Wheels.From(width*MathF.Sqrt(2),gauge);
        var side=SnowImprints.Lateral(unit.BodyAngle);
        point+=side*(hull.CenterY*scale*MathF.Sqrt(2));
        tracks.Record(unit.Id,point,side,wheels,level*TileHeight);
    }
}
#endif

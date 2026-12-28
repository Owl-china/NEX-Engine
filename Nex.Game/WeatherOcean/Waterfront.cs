#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Snapshot static map art only. A moving unit, a player structure or an
    // invisible enemy must never enter the map's environment lighting.
    private Waterfront? CaptureWaterfront(InlandField field)
    {
        if(_map is not {} map)return null;
        var picture=new Waterfront(map.Width,map.Height);
        var sites=new HashSet<(int,int)>();
        int Level(int x,int y) => _world.LevelAt(x,y);
        foreach(var b in map.Structures)
        {
            if(!MapScenario.IsNeutralOwner(b.Owner,_playerFaction) ||
                !b.Type.StartsWith("CA",StringComparison.OrdinalIgnoreCase) ||
                SceneryPlan(b.Type) is not {} plan)continue;
            sites.Add((b.X,b.Y));
            float foot=b.X+b.Y+plan.W+plan.H-Level(b.X,b.Y);
            picture.Facade(b.X-b.Y+.5f*(plan.W-plan.H),foot,.5f*(plan.W+plan.H),plan.Storeys);
        }
        foreach(var t in map.Overlays)
            if(t.Name.StartsWith("TREE",StringComparison.OrdinalIgnoreCase))
                picture.Crown(t.X-t.Y,t.X+t.Y+1-Level(t.X,t.Y));
        if(_shoreline!=null)
            foreach(var (x,y,_) in _waterCells)
                if(field.Get(x,y).Active && _shoreline.Patch(x,y) is {} patch)
                    picture.Bank(x-y,x+y-Level(x,y),patch);
        CollectRiverScenery(picture,field,sites);
        field.BankUV=picture.Transform;
        return picture;
    }
}

internal sealed partial class InlandField
{
    internal Vector4 BankUV { get; set; }
}

// Building mass, crowns and retaining walls, seen below the water line.
// Coordinates use the same (x-y,x+y-level) diagonals as TileToScreen. Only
// the resulting low-frequency light is stored, never a second scene image.
internal sealed partial class Waterfront
{
    internal Vector4 Transform { get; }
    private readonly record struct Shape(float X,float Y,float Half,float Length,float Light,bool Foliage);
    private readonly List<Shape> _shapes=new();
    internal Waterfront(int width,int height)
    {
        float sx=1f/(2*width+16),sy=1f/(2*height+48);
        Transform=new(sx,sy,.5f,(32-width)*sy);
    }

    internal void Facade(float x,float y,float half,int floors)
    {
        float extent=ClampHeight(floors);
        _shapes.Add(new(x,y-half*.64f,half,extent,.65f,false));
        _shapes.Add(new(x-half*.37f,y-half*.41f,half*.53f,extent*.91f,1,false));
        static float ClampHeight(int n) => Math.Clamp(1.9f+1.05f*n,3,21);
    }

    internal void Crown(float x,float y)
    {
        _shapes.Add(new(x,y,1.64f,5.4f,.93f,true));
        _shapes.Add(new(x+.82f,y+.58f,1.12f,3.76f,.82f,true));
    }

    internal void Bank(int x,int y,Shoreline.Point[] patch)
    {
        // Source the shadow from the dry side only. Stamping the entire
        // water mask would leave dark diamonds under bridge approaches.
        const int n=Shoreline.N,step=n/4;
        for(int j=step/2;j<n;j+=step)
        for(int i=step/2;i<n;i+=step)
        {
            var p=patch[i+j*(n+1)];
            bool stone=p.WallMask>64 && p.WaterMask<114;
            if(!stone && (p.WallMask>0 || p.Weight<.4f || p.Distance is >-.05f or <-.4f)) continue;
            _shapes.Add(new(x+(i-j)/(float)n,y+(i+j)/(float)n,.51f,stone?2.88f:1.63f,stone?.84f:.64f,!stone));
        }
    }

    // On city maps the same 512-square alluvium has no use for caustics
    // or whitewater. BA stores stone and trees, G the projected scenery, R the bed.
    internal void Bake(byte[] pixels)
    {
        const int side=Alluvium.Side;
        float u=Transform.X*side,v=Transform.Y*side;
        foreach(var s in _shapes)
        {
            float cx=s.X*u+Transform.Z*side-.5f,cy=s.Y*v+Transform.W*side-.5f;
            float w=Max(1,s.Half*u),h=Max(1,s.Length*v);
            int x0=Math.Max(0,(int)Floor(cx-w)),x1=Math.Min(side-1,(int)Ceiling(cx+w));
            int y0=Math.Max(0,(int)Floor(cy)),y1=Math.Min(side-1,(int)Ceiling(cy+h));
            for(int y=y0;y<=y1;y++)
            {
                float t=Math.Clamp((y-cy)/h,0,1);
                float falloff=s.Light*(1-ForestDrainage.Ease((t-.24f)/.76f));
                for(int x=x0;x<=x1;x++)
                {
                    float a=Abs(x-cx)/w;
                    float cover=s.Foliage ? 1-ForestDrainage.Ease((a*a+(t-.45f)*(t-.45f)*2-.35f)*1.55f) :
                        1-ForestDrainage.Ease((a-.74f)*3.85f);
                    int k=4*(x+y*side)+(s.Foliage?3:2);
                    pixels[k]=Math.Max(pixels[k],(byte)(255*cover*falloff+.5f));
                }
            }
        }
    }
}
#endif

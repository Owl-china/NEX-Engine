#if NEX_BETA
using System;
using System.Numerics;
using Cell=Nex.App.OrbitalConsole.Cell;

namespace Nex.App;

// The same clipping boundary is used for the sphere, flight paths, hit tests and labels.
internal readonly record struct GlobeWindow(float Left,float Top,float Right,float Bottom)
{
    internal GlobeWindow(Cell b):this(b.X,b.Y,b.X+b.W,b.Y+b.H){}
    internal GlobeWindow Scale(float s)=>new(Left*s,Top*s,Right*s,Bottom*s);
    internal bool Contains(Vector2 p,float inset=0)=>
        p.X>=Left+inset&&p.Y>=Top+inset&&p.X<=Right-inset&&p.Y<=Bottom-inset;

    internal int Sides(Vector2 p)=>(p.X<Left?1:p.X>Right?2:0)|(p.Y<Top?4:p.Y>Bottom?8:0);
    internal float Distance(Vector2 p,int plane)=>plane switch
    {
        1=>p.X-Left,2=>Right-p.X,4=>p.Y-Top,_=>Bottom-p.Y
    };
    internal Vector2 Intersect(Vector2 a,Vector2 b,float t,int plane)
    {
        // Pin the clipped component to the plane, including at shared corners.
        var p=a+(b-a)*t;
        if(plane<=2)p.X=plane==1?Left:Right;
        else p.Y=plane==4?Top:Bottom;
        return p;
    }
    internal bool Clip(ref Vector2 a,ref Vector2 b)
    {
        int mask=Sides(a)|Sides(b);
        for(int plane=1;plane<=mask;plane*=2)
        {
            if((mask&plane)==0)continue;
            float l=Distance(a,plane),r=Distance(b,plane);
            if(l<0&&r<0)return false;
            if(l<0)a=Intersect(a,b,l/(l-r),plane);
            else if(r<0)b=Intersect(a,b,l/(l-r),plane);
        }
        return true;
    }
}
#endif

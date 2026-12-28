#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

internal sealed partial class UrbanSurface
{
    // One short distance field per native chunk. The x/y costs are lengths on the
    // ground under 2:1 projection. The ten-pixel halo also covers the filter taps.
    const float Reach=4.5f;
    internal static float[] Edges(Kind[] kinds,byte[] raw,int w)
    {
        int count=kinds.Length;
        var distance=new float[count];
        Array.Fill(distance,Reach);
        int Group(int k)=>raw[4*k]>=RouteTag && raw[4*k]<=RouteTag+PublicSpace?1:kinds[k] switch
        {
            Kind.Paving or Kind.Road or Kind.Lot or Kind.Slope=>1,
            Kind.Brick=>2,
            Kind.Lawn or Kind.Scrub or Kind.Dirt or Kind.Soil or Kind.Sand or Kind.Field or Kind.GrassRamp or Kind.Beach or Kind.Bank=>3,
            Kind.Open or Kind.Wall or Kind.Span or Kind.Rock=>4,
            _=>0
        };
        // Grass meeting earth or rough ground is not a masonry boundary.
        const float x=.7071068f,y=1.414214f,diag=1.581139f;
        for(int i=w+1;i<count-w-1;i++)
        {
            int g=Group(i);
            if(g is 0 or 4)continue;
            float Step(int at,float cost)=>Group(at)==g?distance[at]+cost:cost*.5f;
            distance[i]=Min(Reach,Min(Min(Step(i-1,x),Step(i-w,y)),Min(Step(i-w-1,diag),Step(i-w+1,diag))));
        }
        for(int i=count-w-2;i>w;i--)
        {
            int g=Group(i);
            if(g is 0 or 4)continue;
            float Step(int at,float cost)=>Group(at)==g?distance[at]+cost:cost*.5f;
            distance[i]=Min(distance[i],Min(Min(Step(i+1,x),Step(i+w,y)),Min(Step(i+w-1,diag),Step(i+w+1,diag))));
        }
        return distance;
    }

    static Vector3 QuayEdge(Vector3 c,Kind id,float depth,float course,float wear,
        float grain,float aa,float u,float v)
    {
        if(depth>=3.7f)return c;
        if(id is Kind.Lawn or Kind.Scrub)
        {
            float patch=Noise(u*.35f,v*.35f);
            float shadow=Smooth(2.5f,0,depth);
            var turf=Leaves(u,v,grain,wear)*.87f;
            return Vector3.Lerp(c,turf,shadow*Smooth(-.24f,.35f,wear+patch+.018f*grain)*.78f)
                -new Vector3(9,10,8)*shadow;
        }
        if(id is not (Kind.Brick or Kind.Paving))return c;
        bool brick=id==Kind.Brick;
        float chip=Noise(u*.64f,v*.59f);
        float width=(brick?2.07f:1.68f)+chip*.24f;
        float seam=Stripe(Wrap(course,brick?3.6f:6.2f),.105f,aa);
        float soot=Smooth(3.6f,1.2f,depth);
        c-=new Vector3(10,10,9)*soot;
        var stone=brick?new Vector3(131,111,93):new Vector3(153,146,131);
        stone+=new Vector3(wear*30+grain*1.32f+chip*22-seam*36
            -Stripe(depth-.05f,.24f,aa)*48+Stripe(depth-.53f,.16f,aa)*27
            -Stripe(depth-width+.08f,.16f,aa)*42);
        return Vector3.Lerp(c,stone,Sat((width+.15f-depth)/aa+.5f)*.84f);
    }
}
#endif

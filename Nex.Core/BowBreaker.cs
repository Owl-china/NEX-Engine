#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

public sealed partial class WakeField
{
    // 一条从艏尖向左右弯折的浪脊。t 为横向距离，0 是艏尖。
    // 艏尖的切线垂直于航向，到艏肩时水流已主要沿船侧向外扩散。
    public readonly struct BowFront(Vector2 center, Vector2 ahead, HullProfile hull)
    {
        public readonly Vector2 Forward = ahead;
        public readonly Vector2 Right = new(-ahead.Y,ahead.X);
        public readonly Vector2 Stem = center + ahead * (1.10f*hull.Length);
        public readonly float Reach = Math.Clamp(.81f*hull.Length+.43f*hull.Beam,.66f,2.65f);
        public readonly float Radius = .10f+.30f*hull.Beam;
        public readonly float Slope = Math.Clamp(.61f*hull.Length/hull.Beam,1.35f,2.36f);
        public readonly float Width = .37f+.13f*hull.Beam;

        public float Recess(float t) => (MathF.Sqrt(t*t+Radius*Radius)-Radius)*Slope;
        public Vector2 Point(float t) => Stem - Forward*Recess(t) + Right*t;
        public Vector2 Normal(float t) => Vector2.Normalize(Forward + Right*(Slope*t/MathF.Sqrt(t*t+Radius*Radius)));
        public float Shoulder => MathF.Sqrt(Reach/Slope*(Reach/Slope+2*Radius));
    }

    // 在同一个世界网格中写入前推、分流、卷白及后随波谷。浮力采样仍只读 Height。
    public void BreakBow(BowFront front, float impact, float port, float starboard)
    {
        if (impact < .025f || _view is {} view && !view.Contains(front.Stem,front.Reach*2+3)) return;
        if (_water != null && (_water.WaveFactor(front.Stem.X,front.Stem.Y)<=0 ||
            _water.Ice?.Blocked((int)front.Stem.X,(int)front.Stem.Y)==true)) return;
        float reach=front.Reach, span=front.Shoulder, width=front.Width;
        var mid=front.Stem-front.Forward*(.5f*reach);
        var extent=Vector2.Abs(front.Forward)*(.5f*reach+1.53f*width*(1+.53f*front.Slope))+Vector2.Abs(front.Right)*span;
        int n=_steps;
        for (int y=(int)MathF.Floor(mid.Y-extent.Y); y<=mid.Y+extent.Y; y++)
        for (int x=(int)MathF.Floor(mid.X-extent.X); x<=mid.X+extent.X; x++)
        {
            if (_water?.KindAt(x,y)==WaterKind.None) continue;
            Patch? patch=null;
            for (int j=0;j<=n;j++)
            for (int i=0;i<=n;i++)
            {
                var p=new Vector2(x+i/(float)n,y+j/(float)n);
                var q=p-front.Stem;
                float t=Vector2.Dot(q,front.Right);
                if (MathF.Abs(t)>=span) continue;
                float root=MathF.Sqrt(t*t+front.Radius*front.Radius);
                float back=(root-front.Radius)*front.Slope;
                float slope=front.Slope*t/root;
                float along=Vector2.Dot(q,front.Forward)+back;
                float u=along/(width*(1+.53f*MathF.Abs(slope)));
                if (u<=-1.53f || u>=1.26f) continue;
                float edge=back/reach;
                float pressure=float.Lerp(impact,t<0 ? port : starboard,MathF.Min(1,edge*2.6f));
                float power=MathF.Min(1.4f,pressure)*(1-edge*edge);
                if (power<=.001f || _water?.Ice?.Blocked((int)p.X,(int)p.Y)==true) continue;

                // 水先在船头堆起。浪脊前坡宽缓，靠船的一侧陡降并带出一条暗色回流。
                float crest=MathF.Max(0,1-u*u*(u>0?.64f:1.22f));
                crest*=crest;
                float dip=MathF.Max(0,1-2.1f*(u+.84f)*(u+.84f));
                float z=power*((.345f-.115f*edge)*crest-.077f*dip*dip);
                var flow=(front.Forward+front.Right*slope)*(.068f*power*crest/MathF.Sqrt(1+slope*slope));
                patch??=GetPatch(x,y);
                ref var water=ref patch.Cells[j*Stride+i];
                if (MathF.Abs(z)>MathF.Abs(water.Bow.Z)) water.Bow=new Vector3(flow,z);
                float lip=MathF.Max(0,1-3.75f*(u-.04f)*(u-.04f));
                water.Foam=MathF.Max(water.Foam,1.53f*power*lip*lip);
                water.Bubbles=MathF.Max(water.Bubbles,power*(.90f*crest+.41f*dip));
            }
        }
    }

    public void ReleaseBow(BowFront front, int side, float energy, float time)
    {
        if (energy<.025f) return;
        float t=side*front.Shoulder*.65f;
        var origin=front.Point(t);
        if (_water?.WaveFactor(origin.X,origin.Y)<=0 || _water?.Ice?.Blocked((int)origin.X,(int)origin.Y)==true) return;
        var direction=Vector2.Normalize(front.Right*side+front.Forward*.19f);
        _shortWaves.Add(new(origin,direction,.49f*front.Reach,.47f*energy,time,
            .66f+.24f*energy,.64f*energy));
    }

    public void Reentry(Vector2 point, Vector2 normal, float energy, float time)
    {
        if (energy < .12f || _water?.WaveFactor(point.X,point.Y) <= 0) return;
        _shortWaves.Add(new(point, normal, .24f, .14f * energy, time, .42f, .36f * energy));
    }
}
#endif

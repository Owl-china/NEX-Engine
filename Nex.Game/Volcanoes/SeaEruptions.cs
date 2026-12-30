#if NEX_BETA
using System;
using System.Collections.Generic;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

internal sealed partial class VolcanicTerrain
{
    internal readonly record struct SeaBurst(SeaPlume Kind,SeaAtlas Atlas,V Root,float Width,bool Mirror,double Start)
    {
        internal V Landing=>Root+Atlas.Travel*new V(Mirror?-Width:Width,Width);
        internal float Left=>Root.X+Width*(Mirror?-Atlas.Footprint[1]:Atlas.Footprint[0]);
        internal float Right=>Root.X+Width*(Mirror?-Atlas.Footprint[0]:Atlas.Footprint[1]);
        internal float Bottom=>Root.Y+Width*Atlas.Footprint[2];
        internal V Center=>new((Left+Right)*.5f,Root.Y);
        internal int FrameAt(double time)=>Math.Clamp((int)((time-Start)*Atlas.Fps),0,Atlas.Frames.Length-1);
    }

    // Advance all regions in chronological order. The camera only culls draws;
    // it cannot resample the sea, consume game RNG or alter a later eruption.
    internal sealed class SeaEruptions
    {
        sealed class Source(List<V> sites,EffectChoices<(SeaPlume,SeaAtlas)> options)
        {
            internal readonly List<V> Sites=sites;
            internal readonly EffectChoices<(SeaPlume,SeaAtlas)> Options=options;
            internal int LastSite=-1;
        }

        readonly VolcanicTerrain land;
        readonly SeaEruptionRules rules;
        readonly EffectSchedule<Source> schedule;
        readonly Dictionary<SeaPlume,SeaAtlas?> sheets=new();
        internal SeaAtlas? Sheet(SeaPlume kind)=>sheets.GetValueOrDefault(kind);
        internal readonly List<SeaBurst> Active=new();
        internal double Time {get;private set;}

        internal SeaEruptions(VolcanicTerrain terrain,SeaEruptionRules settings,Func<SeaPlume,SeaAtlas?> load)
        {
            land=terrain;
            rules=settings;
            schedule=new(settings.LeadIn,Rand);
            if(!settings.Runs(land.Fx.Enabled,land.Rules.Flow) || land.Boils.Count==0)return;

            var regions=land.SeaRegions(settings.Region);
            foreach(var group in settings.Groups)
            {
                var choices=new EffectChoices<(SeaPlume,SeaAtlas)>();
                foreach(var (kind,weight) in group.Variants)
                {
                    if(!sheets.TryGetValue(kind,out var sheet))sheets[kind]=sheet=load(kind);
                    if(sheet!=null)choices.Add((kind,sheet),weight);
                }
                if(choices.Total==0)continue;
                for(int area=0;area<regions.Length;area++)
                {
                    if(regions[area] is not {Count:>0} sites)continue;
                    int key=unchecked(land.SeaSeed*16381+area*114067+(int)group.Id*73856093);
                    schedule.Add(new(sites,choices),group.Period,key);
                }
            }
        }

        void Expire(double now)
        {
            for(int i=Active.Count-1;i>=0;i--)
                if(now-Active[i].Start>=Active[i].Atlas.Duration)Active.RemoveAt(i);
        }

        internal void Advance(double now)
        {
            if(!double.IsFinite(now) || now<0)return;
            if(now<Time)
            {
                Active.Clear();
                schedule.Reset(static s=>s.LastSite=-1);
            }
            while(schedule.TryTake(now,out var tick))
            {
                // Expire at the trigger time, so skipping frames cannot free slots early.
                Expire(tick.Due);
                if(Active.Count<rules.Limit)Launch(tick.Source,tick.Due,tick.Seed);
            }
            Time=now;
            Expire(now);
        }

        void Launch(Source s,double time,int key)
        {
            var (kind,sheet)=s.Options.Pick(Rand(key+9));
            float width=sheet.PreviewWidth*rules.Scale.Pick(Rand(key+21));
            bool mirror=Rand(key+33)*100<rules.Mirror;
            int count=s.Sites.Count;
            var order=new SiteOrder(count,Rand(key+41),Rand(key+53));
            for(int j=0;j<Math.Min(count,rules.Attempts);j++)
            {
                int index=order[j];
                if(index==s.LastSite && count>1)continue;
                var burst=new SeaBurst(kind,sheet,s.Sites[index],width,mirror,time);
                if(!Separated(burst) || !OpenSea(burst))continue;
                s.LastSite=index;
                int at=Active.Count;
                while(at>0 && Active[at-1].Root.Y>burst.Root.Y)at--;
                Active.Insert(at,burst);
                return;
            }
        }

        bool Separated(SeaBurst b)
        {
            foreach(var a in Active)
            {
                float reach=rules.Separation+.5f*(a.Right-a.Left+b.Right-b.Left);
                if(RangeSq(a.Center,b.Center)<reach*reach)return false;
            }
            return true;
        }

        internal bool OpenSea(SeaBurst b)=>land.ClearSeaStrip(
            b.Left,b.Right,Min(b.Root.Y,b.Landing.Y),Max(b.Bottom,b.Landing.Y),rules.Clearance);
    }

    List<V>?[] SeaRegions(int width)
    {
        int half=HalfSpan,n=Math.Max(1,(int)Round(2f*half/width));
        var regions=new List<V>?[n*n];
        int Cell(float x)=>Math.Clamp((int)((x+half)*n/(2*half)),0,n-1);
        foreach(var s in Boils)
        {
            int i=Cell(s.Position.X)+n*Cell(2*s.Position.Y);
            (regions[i]??=new()).Add(s.Position);
        }
        return regions;
    }

    // Check the entire contact strip and the projected wall in front of it.
    internal bool ClearSeaStrip(float left,float right,float back,float bottom,float clearance)
    {
        if(left< -HalfSpan || right>HalfSpan || back< -HalfSpan*.5f || bottom>HalfSpan*.5f)return false;
        float front=bottom+rise;
        int cols=Math.Max(1,(int)Ceiling((right-left)/Step*.5f));
        int rows=Math.Max(1,(int)Ceiling((front-back)/Step));
        for(int j=0;j<=rows;j++)
        {
            float v=float.Lerp(back,front,(float)j/rows);
            for(int i=0;i<=cols;i++)
                if(Distance(float.Lerp(left,right,(float)i/cols),v)>-clearance)return false;
        }
        return true;
    }
}
#endif

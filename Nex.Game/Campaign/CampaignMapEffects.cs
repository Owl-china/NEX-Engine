#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed partial class CampaignSession
{
    private readonly Dictionary<string,MapWaypoint> bases=new(Names);
    private readonly Dictionary<string,int> quarries=new(Names),bridges=new(Names);
    private readonly Dictionary<CampaignObject,HashSet<string>> attackers=new();
    private readonly HashSet<string> brokenNow=new(Names);
    private readonly Dictionary<(int X,int Y),(string Fx,float End,float Next)> particles=new();
    private float tintUntil,radarUntil;
    internal Action? ClearMarks;
    internal bool RadarBlocked=>world.MatchSeconds<radarUntil;
    internal float Tint=>Math.Clamp(tintUntil-world.MatchSeconds,0,1)*Option("ChronoTintPercent",25,0,100)*.01f;
    internal (int X,int Y,int Width,int Height)? View {get;private set;}
    private float Frames(int n)=>Math.Max(0,n)/(float)Option("LogicFps",15,1,120);
    private void SetView(int x,int y,int w,int h)
    {
        if(options?.ReadBool("UseLocalSize",true)==false)return;
        if(x<0 || y<0 || w<2 || h<2 || x>map.Width-w || y>map.Height-h)
        {unsupported.Add("View:bounds");return;}
        View=(x,y,w,h);
    }
    private void Attacked(IDamageable target,IDamageable source)
    {
        CampaignObject? Lookup(IDamageable actor)=>actor switch
        {
            Unit u=>units.GetValueOrDefault(u),
            Structure s=>sites.GetValueOrDefault(s),
            _=>null
        };
        if(Lookup(target) is not {} o || o.Tag.Length==0 || Lookup(source) is not {} from)return;
        if(!attackers.TryGetValue(o,out var set))attackers[o]=set=new(Names);
        set.Add(from.House);
    }

    // Use resolved gameplay impacts only. Particle playback and rendering never generate events.
    private void Impact(int x,int y,float damage)
    {
        foreach(var shape in Opening.Scenery)
            if(!shape.IsDead && shape.Contains(x,y))shape.TakeDamage(damage);
        int r=Option("BridgeHitRadius",1,0,4),threshold=Option("BridgeHits",1,1,10000);
        foreach(var (tag,count) in bridges)
        {
            if(count>=threshold || !cells[tag].Any(p=>Math.Abs(p.X-x)<=r && Math.Abs(p.Y-y)<=r))continue;
            // Real crossings report destruction only once their load-bearing surface is gone.
            if(world.BridgeAt(x,y) is {} span)
            {
                if(span.Intact)continue;
                bridges[tag]=threshold;
                brokenNow.Add(tag);
                continue;
            }
            bridges[tag]=count+1;
            if(count+1>=threshold)brokenNow.Add(tag);
        }
    }
    private void UpdateMapEffects()
    {
        if(particles.Count==0)return;
        float now=world.MatchSeconds,delay=Option("ParticleIntervalMs",850,100,10000)*.001f;
        foreach(var (point,entry) in particles)
        {
            if(entry.End<=now){particles.Remove(point);continue;}
            if(entry.Next>now)continue;
            world.ShowCampaignEffect(point.X,point.Y,entry.Fx,delay);
            particles[point]=(entry.Fx,entry.End,now+delay);
        }
    }
}
#endif

#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

// Ground distances use unzoomed, unsquashed isometric pixels (30√2 per cell).
internal sealed record SnowTrackStyle(bool Enabled=true,float BaseCover=.84f,float Threshold=.04f,
    float Lifetime=10f,float Refill=32f,float Pitch=4.8f,float Stride=6f,float FootOffset=1.75f,
    float FootRadius=1.55f,float Opacity=1,float Gap=.25f,float Jump=26f,int Limit=1280,int Sources=64,float SupportSpan=1)
{
    internal static SnowTrackStyle Active {get;set;}=new();
    internal SnowTrackStyle Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("SnowTracks",out var row))return this;
        float Read(string key,float fallback,float min,float max)=>
            row.TryGetValue(key,out var raw)&&float.TryParse(raw,NumberStyles.Float,
                CultureInfo.InvariantCulture,out var value)&&float.IsFinite(value)
                ?Math.Clamp(value,min,max):fallback;
        bool enabled=row.GetValueOrDefault("Enabled")?.ToLowerInvariant() switch
        {
            "yes" or "true" or "1"=>true,"no" or "false" or "0"=>false,_=>Enabled
        };
        return new(enabled,Read("BaseCover",BaseCover,0,1),Read("Threshold",Threshold,.01f,1),
            Read("Lifetime",Lifetime,1,60),Read("Refill",Refill,0,100),Read("Pitch",Pitch,2,10),
            Read("Stride",Stride,3,18),Read("FootOffset",FootOffset,0,5),Read("FootRadius",FootRadius,.5f,4),
            Read("Opacity",Opacity,0,1.5f),Read("Gap",Gap,.08f,1),Read("Jump",Jump,18,80),
            (int)Read("Limit",Limit,64,4096),(int)Read("Sources",Sources,8,256),Read("SupportSpan",SupportSpan,0,2));
    }

    internal float Cover(bool snow,float deposit)=>Enabled&&Opacity>0?Math.Max(snow?BaseCover:0,deposit):0;
}

// Each regional snow surface ages independently. Marks are immutable after
// contact so a live layout edit never resizes tracks already in the snow.
internal sealed class SnowImprints(SnowTrackStyle style)
{
    internal static Vector2 Lateral(float angle)
    {
        var (sin,cos)=MathF.SinCos(angle);
        return new Vector2(-cos-sin,cos-sin)/MathF.Sqrt(2);
    }
    internal readonly record struct Wheels(float Outer,float Tire)
    {
        internal static Wheels From(float body,SnowTrackGauge gauge)
        {
            var (outer,tire,_)=gauge.Measure(body);
            return new(outer,tire);
        }
    }
    internal readonly record struct Mark(Vector2 A,Vector2 B,Vector2 SideA,Vector2 SideB,Wheels Size,float Born,float Lift);
    struct Contact
    {
        internal int Id;
        internal float Seen,Carry,Lift;
        internal Vector2 Last,LastSide,Start,StartSide;
        internal Wheels Size;
        internal int Foot;
    }
    readonly Contact[] moving=new Contact[style.Sources];
    readonly Mark[] marks=new Mark[style.Limit];
    int sources,next;
    float clock,age;
    internal int Count {get;private set;}
    internal ref readonly Mark At(int i)=>ref marks[(next+marks.Length-1-i)%marks.Length];
    internal float Fade(float born)=>Math.Clamp((1-(age-born)/style.Lifetime)*1.6f,0,1);
    internal bool Matches(SnowTrackStyle value)=>style==value;

    internal void Advance(float dt,float deposit)
    {
        clock+=dt;age+=dt*(1+style.Refill*deposit);
        while(Count>0&&age-At(Count-1).Born>=style.Lifetime)Count--;
    }

    internal void Break(int id)
    {
        for(int i=0;i<sources;i++)
            if(moving[i].Id==id){moving[i]=moving[--sources];return;}
    }

    // The body defines the transverse axis for a vehicle, even when reversing.
    // Carry the fractional step across render frames. This avoids both gaps at
    // low frame rates and tread density changes when zooming.
    internal void Record(int id,Vector2 point,Vector2 side,Wheels size,float lift=0)
    {
        bool foot=size==default;
        int index=0,oldest=0;
        for(;index<sources;index++)
        {
            if(moving[index].Id==id)break;
            if(moving[index].Seen<moving[oldest].Seen)oldest=index;
        }
        bool fresh=index==sources;
        if(fresh)
        {
            if(sources<moving.Length)sources++;
            else
            {
                if(clock==moving[oldest].Seen)return;
                index=oldest;
            }
        }
        ref var c=ref moving[index];
        var delta=point-c.Last;
        float length=delta.Length();
        if(fresh||c.Size!=size||clock-c.Seen>style.Gap||length>style.Jump||Math.Abs(lift-c.Lift)>style.Jump||
            (!foot&&Vector2.Dot(side,c.LastSide)<0))
        {
            c=new(){Id=id,Last=point,Start=point-Vector2.UnitY*lift,Lift=lift,Seen=clock,Size=size,Foot=1,StartSide=side,LastSide=side};
            return;
        }
        c.Seen=clock;
        if(length<.001f)return;
        float step=foot?style.Stride:style.Pitch;
        var dir=delta/length;
        float d=step-c.Carry;
        for(;d<=length;d+=step)
        {
            float contactLift=float.Lerp(c.Lift,lift,d/length);
            var end=c.Last+d*dir-Vector2.UnitY*contactLift;
            if(foot)
            {
                var stamp=end+new Vector2(-dir.Y,dir.X)*(c.Foot*style.FootOffset);
                marks[next]=new(stamp,stamp,default,default,default,age,contactLift);
                c.Foot=-c.Foot;
            }
            else
            {
                var edge=Vector2.Normalize(Vector2.Lerp(c.LastSide,side,d/length));
                // Tight turns can rotate the axle farther than the vehicle
                // travels between two stamps. Limit the arc at the outer edge
                // to that distance so the inside strip cannot fold backwards.
                float arc=step/(size.Outer*.5f);
                if(Vector2.DistanceSquared(c.StartSide,edge)>arc*arc)
                {
                    var tangent=new Vector2(-c.StartSide.Y,c.StartSide.X);
                    var (sine,cosine)=MathF.SinCos(MathF.CopySign(arc,Vector2.Dot(tangent,edge)));
                    edge=c.StartSide*cosine+tangent*sine;
                }
                marks[next]=new(c.Start,end,c.StartSide,edge,size,age,contactLift);
                c.Start=end;c.StartSide=edge;
            }
            next=(next+1)%marks.Length;
            if(Count<marks.Length)Count++;
        }
        c.Carry=Math.Clamp(length+step-d,0,step);
        c.Last=point;c.LastSide=side;c.Lift=lift;
    }
}
#endif

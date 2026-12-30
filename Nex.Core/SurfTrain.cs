#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.Core;

// Settings of the visible breaker. No time step, navigation depth or hull force depends on this.
public readonly record struct SurfProfile(float Period,float Variation,float Overlap,float Reach,float WetSeconds)
{
    public static SurfProfile Default => new(SeaWaves.SwashPeriod,1,1,1,14);
}

public sealed partial class SeaWaves
{
    // Sliding sums bound the change between consecutive arrivals without sorting.
    // The shared terms cancel: at most (2*.55 + 2*.36)/5.6 of one period.
    // The packet depends only on the wave index. A stationary camera owns no history.
    private readonly record struct Packet(float Offset,Vector2 Bend,float Energy,float Climb);
    private const int PacketCount=4096;
    private static readonly Packet[] Packets=BuildPackets();

    private static Packet[] BuildPackets()
    {
        static float Signed(int i,int salt)
        {
            unchecked
            {
                uint n=(uint)i*0x9e3779b1u+(uint)salt;
                n=(n^(n>>16))*0x85ebca6bu;
                n=(n^(n>>13))*0xc2b2ae35u;
                return (int)(n^(n>>16))*(1f/2147483648f);
            }
        }
        static Vector2 Direction(int i)=>MotionKinematics.Forward(MathF.PI*Signed(i,177),1);
        const int mask=PacketCount-1;
        var table=new Packet[PacketCount];
        for(int i=0;i<table.Length;i++)
        {
            int a=(i-1)&mask,b=(i-2)&mask;
            table[i]=new(.55f/SwashPeriod*(Signed(i,919)+Signed(a,919)),
                (.36f/SwashPeriod)*(Direction(i)+Direction(a)+Direction(b)),
                Signed(i,733),Signed(i,1249));
        }
        return table;
    }

    // Time is relative to the expected impact, in periods. Trig is shared by all
    // three moving fronts and the earlier wet marks. Both sides use world coordinates.
    internal readonly struct SurfTrain
    {
        private readonly Vector2 _phase;
        private readonly float _bend,_variation,_local;
        internal readonly int Center;

        internal SurfTrain(float x,float y,double seconds,in SurfProfile style)
        {
            double clock=seconds/style.Period+.038*x+.026*y-.485;
            Center=(int)Math.Floor(clock+.5);
            _local=(float)(clock-Center);
            _variation=style.Variation;
            var (s,c)=MathF.SinCos(.15f*x-.21f*y);
            _phase=new Vector2(s,c);
            _bend=.095f*MathF.Sin(.71f*x-.39f*y);
        }

        internal Front Sample(int relative)
        {
            ref readonly var p=ref Packets[(Center+relative)&(PacketCount-1)];
            float along=Vector2.Dot(_phase,p.Bend);
            float age=_local-relative-_variation*(p.Offset+along);
            return new(age, .91f+_variation*(.23f*p.Energy+.52f*along+_bend),
                .242f+_variation*(.037f*p.Climb+.053f*along));
        }
    }
    internal readonly record struct Front(float Age,float Power,float Climb);
}
#endif

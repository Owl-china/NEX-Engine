#if NEX_BETA
using System;

namespace Nex.Core;

public sealed partial class SeaWaves
{
    public readonly record struct Breaker(float Lift,float Foam,float Runup,float Return,float Spray);

    // 岸距向海为正。沿同一条等距线错开相位，浪脊由外向内推进，返流往海侧扩散。
    // 不借用镜头时间、地格编号或游戏随机数。与慢潮共用时钟，不改变实际浸水判定。
    public Breaker BreakAt(float x,float y,Swash water,float exposure,float wall,float open,float amount)
    {
        static float Fade(float k)
        {
            k=Math.Clamp(k,0,1);
            return k*k*(3-2*k);
        }
        static float Band(float d,float radius)
        {
            float q=d/radius;
            float h=MathF.Max(0,1-q*q);
            return h*h;
        }
        float weight=float.Lerp(water.Coverage*(.18f+.82f*exposure),Fade((open-.28f)*3),wall);
        float d=float.Lerp(water.Reach,open-.52f,wall);
        if(amount<=0 || weight<=0 || d<-.38f || d>1.8f)return default;
        float rough=Fade((Strength-.14f)*1.42f);
        float group=MathF.Sin(.71f*x-.39f*y+.49f*Time);
        float clock=Time/SwashPeriod+.038f*x+.026f*y+.078f*group;
        float phase=clock-MathF.Floor(clock);
        float energy=weight*amount*(.63f+.48f*rough)*(.84f+.16f*group);
        float arrival=Fade(phase*3.6f)*(1-Fade((phase-.46f)*6.4f));
        float impact=Band(phase-.485f,.165f);
        float sheet=Fade((phase-.40f)*8)*(1-Fade((phase-.56f)*3.1f));
        float center=1.08f-2.12f*phase;
        float ridge=arrival*Band(d-center,.27f+.095f*rough);
        float splash=impact*Band(d-.08f,.30f+.09f*rough);
        // 浪尖撞碎后，水舌向陆地铺开，带着残沫往海里收。减小高强度时的垂直折叠。
        float fan=sheet*Band(d+.095f,.27f+.10f*rough);
        float ebb=Band(phase-.735f,.247f)*Band(d-(phase-.53f)*1.85f,.21f);
        float lift=MathF.Min(energy,1.12f)*(.164f*ridge+(.13f+.14f*wall)*splash-.051f*ebb);
        float foam=energy*(1.09f*ridge+1.12f*splash+.88f*fan+.53f*ebb);
        float spray=energy*splash*(.93f+.32f*rough+.54f*wall);
        float runup=energy*sheet*(.23f+.10f*rough)*(1-wall)*Fade((d+.38f)*6);
        return new(lift,MathF.Min(1,foam),runup,energy*ebb,spray);
    }
}
#endif

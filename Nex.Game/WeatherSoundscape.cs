#if NEX_BETA
using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Engine.Audio;
using Nex.Engine.Formats;
using static Nex.Core.WeatherAudioPlan;

namespace Nex.App;

/// <summary>只在后台生成一次，主线程在采样就绪后淡入。设备采样率与 SoundOutput 一致。</summary>
public static class WeatherSoundscape
{
    private const int Rate = SoundOutput.SampleRate;
    private static readonly ConcurrentDictionary<string, Task<SoundClip>> Cache = new();
    public static Task<SoundClip> Prepare(string key) =>
        Cache.GetOrAdd(key, static k => Task.Run(() => Create(k)));

    public static SoundClip Create(string key)
    {
        switch (key)
        {
            case WindBreezeKey: return WindSoundSynth.CreateWind(WindKind.Breeze);
            case WindBlizzardKey: return WindSoundSynth.CreateWind(WindKind.Blizzard);
            case WindStormKey: return WindSoundSynth.CreateWind(WindKind.Storm);
            case WindSandKey: return WindSoundSynth.CreateWind(WindKind.Sand);
        }
        if (key.StartsWith("thunder", StringComparison.Ordinal)) return Thunder(key[^1]-'0');
        if (key.StartsWith("pulse", StringComparison.Ordinal)) return Pulse(key[^1]-'0');

        int seed=37;
        foreach(char c in key) seed=unchecked(seed*31+c);
        var rng = new Random(seed);
        int rain = key.StartsWith(RainKeyPrefix,StringComparison.Ordinal) ? key[^1]-'0' : -1;
        float seconds = 15.3f + rng.NextSingle() * 6;
        var data = new float[(int)(Rate * seconds)];
        float high=0, mid=0, low=0, bass=0, sub=0;
        float gain=1, goal=1;
        int next=0;
        // 相互独立的频段与缓慢漂移的增益构成远景，近处的点声另行叠加。
        for (int i=0; i<data.Length; i++)
        {
            if (i>=next)
            {
                next=i+(int)(Rate*(.36f+1.9f*rng.NextSingle()));
                goal=.66f+.65f*rng.NextSingle();
            }
            gain+=(goal-gain)*.000085f;
            float white=2*rng.NextSingle()-1;
            high+=.71f*(white-high);
            mid+=.28f*(white-mid);
            low+=.092f*(white-low);
            bass+=.034f*(white-bass);
            sub+=.008f*(white-sub);
            float air=high-mid, body=low-bass, rumble=bass-sub;
            float t=i/(float)Rate;
            float sample = rain>=0 ?
                (.115f+.055f*rain)*air+(.21f+.094f*rain)*(mid-low)
                    +(.27f+.27f*rain)*body+(.14f+.45f*rain)*rumble :
                key switch
                {
                    ClearKey => body*.38f+rumble+.042f*(mid-low)+.018f*air,
                    SmogKey => rumble+.11f*body+.009f*(mid-low),
                    SnowKey => rumble+.37f*body+.035f*(mid-low)+.006f*air,
                    HailKey => .48f*body+.56f*rumble+.18f*(mid-low),
                    DryKey => .56f*body+.64f*rumble+.16f*(mid-low)+.048f*air,
                    SandKey => .045f*air+.065f*(mid-low),
                    AcidKey => .08f*air+.04f*(mid-low),
                    AuroraKey => rumble+.5f*body+.05f*(mid-low)
                        +.029f*MathF.Sin(2*MathF.PI*82*t+1.3f*MathF.Sin(.84f*t))
                        +.011f*MathF.Sin(2*MathF.PI*164.7f*t+MathF.Sin(t*1.4f)),
                    CricketsKey => .014f*(mid-low),
                    _ => throw new ArgumentException(key)
                };
            data[i]=sample*gain;
        }
        float rms=.092f;
        if (rain>=0)
        {
            // 随机的叶片击打、地面细溅与水滴共鸣。强雨时单滴埋入连续雨幕。
            Scatter(data,rng,29+rain*74,1.02f+rain*.08f,0);
            Scatter(data,rng,10+rain*6,1.24f+rain*.07f,1);
            // 少量较近的落点有不同的共鸣与尾声，细雨时能分辨出间隔。
            Scatter(data,rng,3+rain*4,1.14f+rain*.20f,4);
        }
        if (key==HailKey)
        {
            Scatter(data,rng,75,1.34f,2);
            Scatter(data,rng,24,.77f,0);
        }
        if (key==AcidKey) Scatter(data,rng,12,.40f,3);
        if (key==SandKey) Scatter(data,rng,130,.20f,0);
        if (key==ClearKey || key==DryKey) Scatter(data,rng,7,.09f,0);
        if (key==CricketsKey)
        {
            // 两簇不同音高的短颤鸣，间隔和脉冲数均有变化。
            for(int voice=0; voice<2; voice++)
            {
                float at=.24f+voice*.73f;
                while(at<seconds-.6f)
                {
                    float pitch=(voice==0?3560:4270)+rng.NextSingle()*180;
                    int pulses=rng.Next(3,8);
                    float amp=(voice==0?.065f:.037f)*(.5f+.5f*rng.NextSingle());
                    for(int k=0;k<pulses;k++)
                    {
                        int pos=(int)(at*Rate);
                        int len=(int)((.019f+.013f*rng.NextSingle())*Rate);
                        for(int n=0;n<len && pos+n<data.Length;n++)
                        {
                            float u=n/(float)len;
                            float wave=MathF.Sin(MathF.PI*u);
                            data[pos+n]+=amp*wave*wave*MathF.Sin(MathF.Tau*n/Rate*(pitch-46*u));
                        }
                        at+=.041f+.018f*rng.NextSingle();
                    }
                    at+=.31f+1.05f*rng.NextSingle();
                }
            }
            rms=.037f;
        }
        return Finish(data,rms,false);
    }

    private static void Scatter(float[] dst,Random rng,float rate,float level,int kind)
    {
        int pos=0;
        while(true)
        {
            pos+=1+(int)(-MathF.Log(1-rng.NextSingle())*Rate/rate);
            if(pos>=dst.Length) return;
            float size=rng.NextSingle(), gain=level*(.08f+.92f*size*size*size);
            float dur=kind switch {1=>.039f,2=>.018f,3=>.115f,4=>.089f,_=>.012f};
            int length=(int)(Rate*dur*(.7f+.66f*rng.NextSingle()));
            float pitch=(kind==2?730:kind==4?450:1120)*(1.6f-size*.9f)+rng.NextSingle()*490;
            float filter=0, last=0;
            for(int j=0;j<length && pos+j<dst.Length;j++)
            {
                float u=j/(float)length;
                float env=MathF.Min(1,j/4f)*MathF.Exp(-6*u);
                float noise=rng.NextSingle()*2-1;
                filter+=(noise-filter)*(.38f+.31f*size);
                last+=(filter-last)*.15f;
                float tick=filter-last, phase=MathF.Tau*pitch*j/Rate;
                float v=kind switch
                {
                    1=>.64f*tick+.26f*MathF.Sin(phase*(1+.13f*u)),
                    2=>.88f*tick+.43f*MathF.Sin(phase)+.18f*MathF.Sin(phase*2.43f),
                    3=>.53f*(noise-filter)+.16f*MathF.Sin(phase*(1+.8f*u)),
                    4=>.4f*tick+.55f*last+.22f*MathF.Sin(phase*(1+.23f*u))*MathF.Exp(-5*u),
                    _=>tick
                };
                dst[pos+j]+=v*gain*env;
            }
        }
    }

    // 在同一条采样上混合，落雷和滚雷只占一个声道，避免两次起音。
    public static SoundClip BlendThunder(SoundClip roll, SoundClip? original, bool distant, bool opening)
    {
        if (original is null || original.SampleRate <= 0 || original.Samples.Length < 2)
            return roll;

        // 原版开场先有约 0.68 秒的蓄势。让主响和程序滚雷的前沿重合。
        double start = opening && original.Duration > 5 ? .62 * original.SampleRate : 0;
        double step = original.SampleRate / (double)roll.SampleRate;
        int count = Math.Min(roll.Samples.Length, (int)((original.Samples.Length - 1 - start) / step));
        if (count < 2) return roll;

        var pcm = (short[])roll.Samples.Clone();
        float low = 0, sub = 0;
        float gain = opening ? (distant ? .50f : .42f) : .59f;
        for (int i = 0; i < count; i++)
        {
            double pos = start + i * step;
            int j = (int)pos;
            float source = original.Samples[j] + (original.Samples[j+1] - original.Samples[j]) * (float)(pos - j);
            // 远处的高频衰减更快，低频给持续的滚雷留空间。
            low += (distant ? .25f : .68f) * (source - low);
            sub += .012f * (low - sub);
            float rise = MathF.Min(1, i / (roll.SampleRate * (distant ? .29f : .055f)));
            float fade = MathF.Min(1, (count - 1 - i) / (roll.SampleRate * .16f));
            float mix = rise * rise * (3 - 2 * rise) * fade;
            float sample = pcm[i] * (1 - .13f * mix) + (low - .65f * sub) * gain * mix;
            float excess = MathF.Abs(sample) - 24000;
            if (excess > 0) sample = MathF.CopySign(24000 + 8500 * excess / (8500 + excess), sample);
            pcm[i] = (short)sample;
        }
        return new SoundClip(pcm, roll.SampleRate);
    }

    private static SoundClip Thunder(int variant)
    {
        bool distant = variant >= 4;
        var rng = new Random(42717 + variant * 139);
        float seconds = (distant ? 6.6f : 5.6f) + 1.35f * rng.NextSingle();
        var data = new float[(int)(Rate * seconds)];

        // 雷道各段的声波陆续到达。只改变连续声场的包络，不给每段重新敲一次低音。
        var roll = new float[data.Length];
        for (int p = 0; p < 11; p++)
        {
            float center = .24f + rng.NextSingle() * seconds * .64f;
            float width = .22f + .58f * rng.NextSingle() + center * .12f;
            float strength = .18f + .48f * rng.NextSingle();
            int begin = Math.Max(0, (int)((center - width) * Rate));
            int end = Math.Min(data.Length, (int)((center + width) * Rate));
            for (int i = begin; i < end; i++)
            {
                float x = (i / (float)Rate - center) / width;
                roll[i] += strength * (1 - x*x) * (1 - x*x);
            }
        }

        // 近雷的撕裂声比低频先到。远雷滤掉锋利的高频，起音也更缓。
        float air = 0, grit = 0, mid = 0, low = 0, deep = 0, dc = 0;
        float attack = (distant ? .48f : .12f) + .15f * rng.NextSingle();
        float edge = distant ? .038f : .24f + .10f * rng.NextSingle();
        float lowPass = .019f + rng.NextSingle() * .011f;
        float ripple = 0, target = 0;
        int change = 0;
        int echo = (int)(Rate * (.18f + .15f * rng.NextSingle()));
        float reflection = 0;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)Rate, u = t / seconds;
            if (i == change)
            {
                target = rng.NextSingle();
                change += rng.Next(Rate/140, Rate/22);
            }
            ripple += .008f * (target - ripple);
            float noise = rng.NextSingle()*2 - 1;
            air += .52f * (noise - air);
            grit += .23f * (air - grit);
            mid += .073f * (grit - mid);
            low += lowPass * (mid - low);
            deep += .018f * (low - deep);
            dc += .007f * (deep - dc);

            float open = MathF.Min(1, t / attack);
            float rise = open * open * (3 - 2*open);
            float tail = (1 - u) * (1 - .78f*u);
            float body = (deep - dc) + (.68f - .32f*u) * (low - deep);
            float roar = (distant ? .20f : .30f) * (mid - low) * (1 - u);
            float rumble = (body + roar) * rise * (.68f + roll[i]) * tail;
            float tear = (.55f * (air - grit) + grit - mid) * edge * (.15f + ripple * ripple * 2.5f)
                * MathF.Min(1, t * (distant ? 4 : 160)) * MathF.Exp(-t*4.2f);
            // 反射声经过低通，逐渐融进尾音。
            if (i >= echo) reflection += .093f * (data[i - echo] - reflection);
            data[i] = rumble + tear + .32f * reflection;
        }
        return Finish(data, distant ? .124f : .119f, true);
    }

    private static SoundClip Pulse(int variant)
    {
        var rng=new Random(157+variant);
        float seconds=.72f+variant*.11f;
        var data=new float[(int)(seconds*Rate)];
        float phase=0,filtered=0;
        for(int i=0;i<data.Length;i++)
        {
            float u=i/(float)data.Length;
            phase+=MathF.Tau*(94+56*(1-u)*(1-u)+variant*8)/Rate;
            float n=rng.NextSingle()*2-1;
            filtered+=.36f*(n-filtered);
            float arc=(n-filtered)*MathF.Pow(MathF.Max(0,MathF.Sin(phase*.28f+2*MathF.Sin(41*u))),12);
            data[i]=MathF.Sin(MathF.PI*u)*(.31f*filtered+.124f*MathF.Sin(phase)
                +.038f*MathF.Sin(phase*2.03f)+.49f*arc);
        }
        return Finish(data,.092f,true);
    }

    private static SoundClip Finish(float[] data,float rms,bool transient)
    {
        double power=0;
        foreach(float x in data) power+=x*x;
        float gain=rms/MathF.Max(.00001f,(float)Math.Sqrt(power/data.Length));
        var pcm=new short[data.Length];
        for(int i=0;i<data.Length;i++)
        {
            float x=data[i]*gain;
            float taper=transient?MathF.Min(1,(data.Length-1-i)/(Rate*.065f)):1;
            pcm[i]=(short)(32767*taper*x/MathF.Sqrt(1+x*x));
        }
        return new SoundClip(pcm,Rate);
    }
}
#endif

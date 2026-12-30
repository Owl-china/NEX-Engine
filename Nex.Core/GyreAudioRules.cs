#if NEX_BETA
using System;
using System.Collections.Generic;
using Setting=Nex.Core.GyreSpawnRules.Setting;
using Kind=Nex.Core.GyreSpawnRules.Kind;

namespace Nex.Core;

// The editor and the game share this schema. Array access on the hot path, no per-frame INI lookup.
public sealed class GyreAudioRules
{
    public const string Section="GyreAudio";
    public static readonly Setting[] Settings=
    [
        new(nameof(Enabled),"启用漩涡音效","只控制漩涡自己的声音。关闭后仍会吸船，舰船沉没和爆炸各走原有音效。",1,0,1,Kind.Switch),
        new(nameof(Master),"漩涡总音量","总增益。0 静音，1 按下方各项原音量混合。",0.83,0,1),
        new(nameof(Surface),"水面旋流","表面泡沫、翻涌和浪头。水流强度越大，声音越近越清楚。",0.3,0,1),
        new(nameof(Undertow),"涡心水下低鸣","涡眼下方的深层吸流，随漩涡强度平滑起落。",0.22,0,1),
        new(nameof(MovingBoost),"漂移增量","按当前速度相对漂移上限，额外增加水面旋流的音量。",0.12,0,1),
        new(nameof(Open),"漩涡形成","新的涡眼出现时海水向内坍缩。",0.54,0,1),
        new(nameof(Surge),"起漂浪涌","每次开始漂移时的横向水声，两种采样交替。",0.4,0,1),
        new(nameof(Settle),"停留回浪","漂移结束恢复停留时的短回浪。",0.33,0,1),
        new(nameof(Close),"漩涡消退","涡眼衰减时的回吸与气泡尾音。",0.53,0,1),
        new(nameof(TouchSmall),"小船受流","小型舰艇首次受到明显吸力时的船侧拍水。",0.45,0,1),
        new(nameof(TouchMedium),"中船受流","中型舰艇横移时的船壳撞浪。",0.32,0,1),
        new(nameof(TouchLarge),"大船受流","大型舰艇受流时的低沉水压。",0.25,0,1),
        new(nameof(StrainSmall),"小船内圈受压","小型船体进入内圈的拉扯声。",0.45,0,1),
        new(nameof(StrainMedium),"中船内圈受压","中型船体承压变形的金属声。",0.39,0,1),
        new(nameof(StrainLarge),"大船内圈受压","大型船体被困时的重型钢板扭动声。",0.34,0,1),
        new(nameof(Swallow),"小船被卷入","涡眼吞没小船时的吸水声，后续进水和排气沿用舰船音效。",0.52,0,1),
        new(nameof(Plunge),"中大船被卷入","只有漩涡实际造成沉没时才播放。按默认规则大船只会受困。",0.41,0,1),
        new(nameof(Release),"脱离旋流","舰船脱离有效吸力后恢复航行的水花。",0.31,0,1),
        new(nameof(WreckBlend),"卷入时沉船撞击比例","被漩涡卷沉时，原船壳撞击与进水声保留比例。1 恢复普通沉船响度，排气和触底不受影响。",0.13,0,1),
        new(nameof(Submerged),"潜航音量系数","已经下潜的舰船按此比例减弱受流、受压和卷入声。",0.5,0,1),
        new(nameof(Contact),"受流阈值","吸力达到此值时触发一次，离开作用区后才会重新触发。",0.14,0.01,1),
        new(nameof(StrainSeconds),"持续受压间隔（秒）","仍在内圈时重复响起的最短间隔。0 只响一次。",6.5,0,60),
        new(nameof(RepeatSeconds),"同类短音间隔（秒）","限制同一类短音效的叠加，不影响连续水声。",0.45,0,5),
        new(nameof(MaxShots),"短音效并发上限","同时播放的漩涡短音效数量，不计两层循环。优先保留卷入声。0 只留持续水声。",4,0,10,Kind.Integer),
        new(nameof(FadeSeconds),"声道淡出（秒）","离开听距、静音、暂停或换图时的释放时长。",0.22,0.02,2)
    ];

    private enum Field
    {
        Enabled, Master, Surface, Undertow, MovingBoost, Open,
        Surge, Settle, Close, TouchSmall, TouchMedium, TouchLarge,
        StrainSmall, StrainMedium, StrainLarge, Swallow, Plunge, Release,
        WreckBlend, Submerged, Contact, StrainSeconds, RepeatSeconds, MaxShots, FadeSeconds
    }
    private static readonly Field[] Order=Array.ConvertAll(Settings,s=>Enum.Parse<Field>(s.Name));
    private readonly float[] _levels=new float[Settings.Length];
    public GyreAudioRules()
    {
        for(int i=0;i<Settings.Length;i++)_levels[(int)Order[i]]=(float)Settings[i].Default;
    }
    public bool Enabled=>_levels[(int)Field.Enabled]!=0;
    public float Master=>_levels[(int)Field.Master];
    public float Surface=>_levels[(int)Field.Surface];
    public float Undertow=>_levels[(int)Field.Undertow];
    public float MovingBoost=>_levels[(int)Field.MovingBoost];
    public float Open=>_levels[(int)Field.Open];
    public float Surge=>_levels[(int)Field.Surge];
    public float Settle=>_levels[(int)Field.Settle];
    public float Close=>_levels[(int)Field.Close];
    public float TouchSmall=>_levels[(int)Field.TouchSmall];
    public float TouchMedium=>_levels[(int)Field.TouchMedium];
    public float TouchLarge=>_levels[(int)Field.TouchLarge];
    public float StrainSmall=>_levels[(int)Field.StrainSmall];
    public float StrainMedium=>_levels[(int)Field.StrainMedium];
    public float StrainLarge=>_levels[(int)Field.StrainLarge];
    public float Swallow=>_levels[(int)Field.Swallow];
    public float Plunge=>_levels[(int)Field.Plunge];
    public float Release=>_levels[(int)Field.Release];
    public float WreckBlend=>_levels[(int)Field.WreckBlend];
    public float Submerged=>_levels[(int)Field.Submerged];
    public float Contact=>_levels[(int)Field.Contact];
    public float StrainSeconds=>_levels[(int)Field.StrainSeconds];
    public float RepeatSeconds=>_levels[(int)Field.RepeatSeconds];
    public int MaxShots=>(int)_levels[(int)Field.MaxShots];
    public float FadeSeconds=>_levels[(int)Field.FadeSeconds];

    internal void Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue(Section,out var row))return;
        for(int i=0;i<Settings.Length;i++)
        {
            int index=(int)Order[i];
            if(row.TryGetValue(Settings[i].Name,out var raw))_levels[index]=(float)Settings[i].Parse(raw,_levels[index]);
        }
    }
}
#endif

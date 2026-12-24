#if NEX_BETA
using System;

namespace Nex.Engine.Audio;

/// <summary>
/// 循环采样的接缝处理：把尾巴等功率交叉淡进开头，得到一段能首尾相接的缓冲。
///
/// 直接循环一段素材会在循环点听出两种毛病：
///   · 素材末尾没有归零、开头又接不上 → 每循环一次「嗒」一下；
///   · 程序合成的连续噪声首尾电平不同 → 每循环一次「呼」一下，听感像呼吸。
/// 这里把最后 crossfadeSeconds 秒叠到开头 crossfadeSeconds 秒上（cos / sin 等功率），
/// 输出比输入短 crossfadeSeconds 秒，循环点电平连续、功率不塌陷，接起来就是一条不断的声底。
/// 等功率叠加是为互不相关的噪声 / 环境声准备的：接缝处响度持平，不会出现听得出来的凹陷；
/// 如果素材首尾恰好完全同相（这种情况在噪声里几乎不会出现），接缝最多会高 3dB，混音层的软限幅兜着。
/// </summary>
public static class SoundLoop
{
    /// <summary>
    /// 生成可无缝循环的采样：长度 = 输入长度 - 交叉淡化长度。
    /// 素材过短（不足 4 倍淡化长度）时原样返回，避免把声音削没。
    /// </summary>
    public static short[] MakeSeamless(short[] source, int sampleRate, float crossfadeSeconds)
    {
        if (source.Length < 4 || sampleRate <= 0)
            return source;

        var fade = (int)MathF.Round(sampleRate * MathF.Max(0.01f, crossfadeSeconds));
        if (fade < 16 || fade * 4 > source.Length)
            return source;

        var length = source.Length - fade;
        var result = new short[length];
        Array.Copy(source, result, length);

        // 开头这一段是「尾巴淡出 + 开头淡入」：i=0 时几乎全是尾巴，到淡化末尾接回原来的开头。
        // 于是 result[^1] 后面紧跟 result[0] 是连续的，循环点既听不到接缝，也不会掉音量。
        for (var i = 0; i < fade; i++)
        {
            var angle = i / (float)fade * MathF.PI * 0.5f;
            var tail = source[source.Length - fade + i] * MathF.Cos(angle);
            var head = source[i] * MathF.Sin(angle);
            result[i] = (short)Math.Clamp(tail + head, short.MinValue, short.MaxValue);
        }

        return result;
    }
}
#endif

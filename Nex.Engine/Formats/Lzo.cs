using System;
using System.IO;

namespace Nex.Engine.Formats;

/// <summary>
/// LZO1X 解压器。
///
/// 原版 RA2/YR 地图把地形瓦片表 [IsoMapPack5] 用 LZO1X 压缩后再做 base64；
/// 这里实现的是解码一侧（lzo1x_decompress 的等价状态机），
/// 输出长度必须由调用方给出（地图的宽×高×11 字节）。
/// </summary>
public static class Lzo
{
    public static byte[] Decompress(byte[] input, int expectedLength)
    {
        if (input.Length < 3)
            throw new InvalidDataException("LZO 数据过短");

        var output = new byte[expectedLength];
        var ip = 0;
        var op = 0;
        var t = 0;

        int NextByte()
        {
            if (ip >= input.Length)
                throw new InvalidDataException("LZO 数据提前结束");
            return input[ip++];
        }

        void CopyLiterals(int count)
        {
            if (count < 0 || op + count > output.Length || ip + count > input.Length)
                throw new InvalidDataException("LZO 字面量越界");
            Buffer.BlockCopy(input, ip, output, op, count);
            ip += count;
            op += count;
        }

        void CopyMatch(int distance, int count)
        {
            var source = op - distance;
            if (source < 0)
                throw new InvalidDataException("LZO 回溯距离越界");
            if (op + count > output.Length)
                throw new InvalidDataException("LZO 输出越界");

            // 距离可能小于长度，必须逐字节复制（会自我重叠）
            for (var i = 0; i < count; i++)
            {
                output[op] = output[source];
                op++;
                source++;
            }
        }

        // 流首的特殊段：首字节 > 17 时，低 5 位 + 17 是开头字面量的个数
        var state = State.Main;
        if (input[0] > 17)
        {
            t = NextByte() - 17;
            CopyLiterals(t);
            state = State.FirstLiteralRun;
        }

        while (state != State.Done)
        {
            switch (state)
            {
                case State.Main:
                    if (ip >= input.Length)
                    {
                        state = State.Done;
                        break;
                    }

                    t = NextByte();
                    if (t >= 16)
                    {
                        state = State.Match;
                        break;
                    }

                    // 0x00~0x0F：长字面量段，t = 0 时用连续的 0 做扩展
                    if (t == 0)
                    {
                        while (true)
                        {
                            var next = NextByte();
                            if (next != 0)
                            {
                                t += 15 + next;
                                break;
                            }

                            t += 255;
                        }
                    }

                    CopyLiterals(t + 3);
                    state = State.FirstLiteralRun;
                    break;

                case State.FirstLiteralRun:
                    // 字面量段之后必然是匹配：token < 16 表示短距离的 3 字节匹配
                    t = NextByte();
                    if (t >= 16)
                    {
                        state = State.Match;
                        break;
                    }

                    CopyMatch(1 + 0x800 + (t >> 2) + (NextByte() << 2), 3);
                    state = State.MatchDone;
                    break;

                case State.Match:
                    if (t >= 64)
                    {
                        var distance = 1 + ((t >> 2) & 7) + (NextByte() << 3);
                        CopyMatch(distance, (t >> 5) + 1);
                    }
                    else if (t >= 32)
                    {
                        var length = t & 31;
                        if (length == 0)
                        {
                            while (true)
                            {
                                var next = NextByte();
                                if (next != 0)
                                {
                                    length += 31 + next;
                                    break;
                                }

                                length += 255;
                            }
                        }

                        var low = NextByte();
                        var high = NextByte();
                        CopyMatch(1 + (low >> 2) + (high << 6), length + 2);
                    }
                    else if (t >= 16)
                    {
                        // 长距离匹配；距离全 0 时是流的结束标记（11 00 00）
                        var highBits = (t & 8) << 11;
                        var length = t & 7;
                        if (length == 0)
                        {
                            while (true)
                            {
                                var next = NextByte();
                                if (next != 0)
                                {
                                    length += 7 + next;
                                    break;
                                }

                                length += 255;
                            }
                        }

                        var low = NextByte();
                        var high = NextByte();
                        var offset = highBits + (low >> 2) + (high << 6);
                        if (offset == 0)
                        {
                            state = State.Done;
                            break;
                        }

                        CopyMatch(offset + 0x4000, length + 2);
                    }
                    else
                    {
                        CopyMatch(1 + (t >> 2) + (NextByte() << 2), 2);
                    }

                    state = State.MatchDone;
                    break;

                case State.MatchDone:
                    // 匹配指令的低 2 位是紧随其后的字面量个数，位置取 ip-2 正好落在指令字节上
                    t = input[ip - 2] & 3;
                    if (t == 0)
                    {
                        state = State.Main;
                        break;
                    }

                    CopyLiterals(t);
                    state = State.Main;
                    break;
            }
        }

        if (op != expectedLength)
            throw new InvalidDataException($"LZO 解压长度不符：得到 {op}，期望 {expectedLength}");

        return output;
    }

    private enum State
    {
        Main,
        FirstLiteralRun,
        Match,
        MatchDone,
        Done,
    }
}

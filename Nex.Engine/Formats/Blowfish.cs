using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

namespace Nex.Engine.Formats;

/// <summary>
/// Blowfish 分组加密（ECB 模式，64 位分组）。
/// 用于解密 RA2 的 MIX 归档头部：归档头部可选加密，加密时先读取 80 字节的
/// RSA 加密密钥块，解出 56 字节 Blowfish 密钥后再解密头部数据。
/// </summary>
public sealed class Blowfish
{
    private readonly uint[] _p = new uint[18];
    private readonly uint[] _s = new uint[1024];

    public Blowfish(byte[] key)
    {
        if (key.Length == 0)
            throw new ArgumentException("Blowfish 密钥不能为空", nameof(key));

        Array.Copy(BlowfishTables.Data, 0, _p, 0, 18);
        Array.Copy(BlowfishTables.Data, 18, _s, 0, 1024);

        // 密钥按 32 位大端字循环异或进 P 数组
        var j = 0;
        for (var i = 0; i < 18; i++)
        {
            uint word = ((uint)key[j % key.Length] << 24)
                | ((uint)key[(j + 1) % key.Length] << 16)
                | ((uint)key[(j + 2) % key.Length] << 8)
                | key[(j + 3) % key.Length];
            j += 4;
            _p[i] ^= word;
        }

        // 用全零块反复加密，填充 P 与 S 盒
        uint left = 0, right = 0;
        for (var i = 0; i < 18; i += 2)
        {
            EncryptBlock(ref left, ref right);
            _p[i] = left;
            _p[i + 1] = right;
        }

        for (var box = 0; box < 4; box++)
        {
            for (var i = 0; i < 256; i += 2)
            {
                EncryptBlock(ref left, ref right);
                _s[box * 256 + i] = left;
                _s[box * 256 + i + 1] = right;
            }
        }
    }

    /// <summary>解密一个 8 字节分组，输入输出均为大端 32 位字。</summary>
    public void DecryptBlock(ReadOnlySpan<byte> input, Span<byte> output)
    {
        var left = ReadWord(input, 0);
        var right = ReadWord(input, 4);

        for (var i = 17; i >= 2; i--)
        {
            left ^= _p[i];
            right ^= F(left);
            (left, right) = (right, left);
        }

        (left, right) = (right, left);
        right ^= _p[1];
        left ^= _p[0];

        WriteWord(output, 0, left);
        WriteWord(output, 4, right);
    }

    private void EncryptBlock(ref uint left, ref uint right)
    {
        for (var i = 0; i < 16; i++)
        {
            left ^= _p[i];
            right ^= F(left);
            (left, right) = (right, left);
        }

        (left, right) = (right, left);
        right ^= _p[16];
        left ^= _p[17];
    }

    private uint F(uint x)
    {
        return ((_s[x >> 24] + _s[256 + ((x >> 16) & 0xFF)]) ^ _s[512 + ((x >> 8) & 0xFF)]) + _s[768 + (x & 0xFF)];
    }

    private static uint ReadWord(ReadOnlySpan<byte> data, int offset)
    {
        return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16)
            | ((uint)data[offset + 2] << 8) | data[offset + 3];
    }

    private static void WriteWord(Span<byte> data, int offset, uint value)
    {
        data[offset] = (byte)(value >> 24);
        data[offset + 1] = (byte)(value >> 16);
        data[offset + 2] = (byte)(value >> 8);
        data[offset + 3] = (byte)value;
    }
}

/// <summary>
/// 把 MIX 归档中的 80 字节密钥块换算成 Blowfish 密钥。
/// 密钥块是用固定 RSA 公钥加密的，公钥指数为 65537。
/// </summary>
public static class MixKeyProvider
{
    // 标准 MIX 公钥（DER 编码的 512 位模数）
    private const string PublicKeyString = "AihRvNoIbTn85FZRYNZRcT+i6KpU+maCsEqr3Q5q+LDB5tH7Tz2qQ38V";

    private static BigInteger _modulus;
    private static bool _initialized;

    public static byte[] Unwrap(ReadOnlySpan<byte> keyBlock)
    {
        if (!_initialized)
        {
            _modulus = ReadDerInteger(Convert.FromBase64String(PublicKeyString));
            _initialized = true;
        }

        // 公钥模数决定了每次能处理的分块大小
        var byteLength = (int)((_modulus.GetBitLength() - 2) / 8);
        var preLength = (55 / byteLength + 1) * (byteLength + 1);

        var result = new List<byte>(128);
        var srcOffset = 0;
        while (byteLength + 1 <= preLength)
        {
            var chunk = new byte[byteLength + 1];
            keyBlock.Slice(srcOffset, byteLength + 1).CopyTo(chunk);

            var value = FromLittleEndian(chunk);
            var decrypted = BigInteger.ModPow(value, 65537, _modulus);
            result.AddRange(ToLittleEndian(decrypted, byteLength + 1).AsSpan(0, byteLength).ToArray());

            preLength -= byteLength + 1;
            srcOffset += byteLength + 1;
        }

        return result.Take(56).ToArray();
    }

    /// <summary>读取 DER 编码的 INTEGER，返回其大端数值。</summary>
    private static BigInteger ReadDerInteger(byte[] data)
    {
        if (data.Length < 3 || data[0] != 0x02)
            throw new InvalidOperationException("MIX 公钥格式不正确");

        var index = 1;
        var length = 0;
        if ((data[index] & 0x80) != 0)
        {
            var count = data[index] & 0x7F;
            index++;
            for (var i = 0; i < count; i++)
                length = (length << 8) | data[index + i];
            index += count;
        }
        else
        {
            length = data[index];
            index++;
        }

        var span = new ReadOnlySpan<byte>(data, index, length);
        return new BigInteger(span, isUnsigned: true, isBigEndian: true);
    }

    private static BigInteger FromLittleEndian(byte[] data)
    {
        return new BigInteger(new ReadOnlySpan<byte>(data), isUnsigned: true, isBigEndian: false);
    }

    private static byte[] ToLittleEndian(BigInteger value, int size)
    {
        var buffer = new byte[size];
        var bytes = value.ToByteArray();
        var count = Math.Min(bytes.Length, size);
        Array.Copy(bytes, buffer, count);
        return buffer;
    }
}

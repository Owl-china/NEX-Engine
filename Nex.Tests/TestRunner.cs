using System;
using System.Collections.Generic;

namespace Nex.Tests;

/// <summary>
/// 零依赖的最小断言器：只记录通过数量与失败描述，跑完统一汇总。
/// 不引入任何第三方测试框架，符合项目「只用 BCL」的约束。
/// </summary>
internal sealed class TestRunner
{
    private readonly List<string> _failures = new();
    private int _passed;

    /// <summary>断言布尔条件成立。</summary>
    public void Check(bool condition, string name)
    {
        if (condition)
        {
            _passed++;
            return;
        }

        _failures.Add(name);
    }

    /// <summary>断言两个值相等，失败时打印期望与实际。</summary>
    public void Equal<T>(T expected, T actual, string name)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            return;
        }

        _failures.Add($"{name}（期望 {expected}，实际 {actual}）");
    }

    /// <summary>断言两个浮点数相等；几何坐标允许极小的误差。</summary>
    public void EqualFloat(float expected, float actual, string name)
    {
        if (MathF.Abs(expected - actual) < 1e-4f)
        {
            _passed++;
            return;
        }

        _failures.Add($"{name}（期望 {expected}，实际 {actual}）");
    }

    /// <summary>整组用例抛异常时记为一次失败，不影响其余用例继续执行。</summary>
    public void Fail(string description) => _failures.Add(description);

    /// <summary>打印汇总并返回进程退出码：全部通过为 0，有失败为 1。</summary>
    public int Report()
    {
        Console.WriteLine($"通过 {_passed} 项，失败 {_failures.Count} 项");

        foreach (var failure in _failures)
            Console.WriteLine($"  [失败] {failure}");

        if (_failures.Count > 0)
            return 1;

        Console.WriteLine("全部测试通过。");
        return 0;
    }
}

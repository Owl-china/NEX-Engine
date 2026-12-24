namespace Nex.App;

/// <summary>
/// 构建渠道标识。由编译符号决定，用来区分稳定版 α 与开发测试版 β，
/// 避免两个版本共享同一套实验性开关。
///
///   Alpha 配置 → NEX_ALPHA → "NEX Engine α"
///   Beta  配置 → NEX_BETA  → "NEX Engine β"
///   Debug / Release 未定义渠道符号，按 α 处理。
/// </summary>
public static class BuildChannel
{
#if NEX_BETA
    /// <summary>渠道短名。</summary>
    public const string Name = "β";

    /// <summary>窗口标题使用的完整名称。</summary>
    public const string DisplayName = "NEX Engine β";

    /// <summary>是否为开发测试版。</summary>
    public const bool IsBeta = true;

    /// <summary>是否允许实验性调参（环境变量覆盖等）。</summary>
    public const bool AllowExperimentalTweaks = true;
#else
    /// <summary>渠道短名。</summary>
    public const string Name = "α";

    /// <summary>窗口标题使用的完整名称。</summary>
    public const string DisplayName = "NEX Engine α";

    /// <summary>是否为开发测试版。</summary>
    public const bool IsBeta = false;

    /// <summary>是否允许实验性调参（环境变量覆盖等）。</summary>
    public const bool AllowExperimentalTweaks = false;
#endif

    /// <summary>引擎版本号。</summary>
    public const string Version = "0.1.0";
}

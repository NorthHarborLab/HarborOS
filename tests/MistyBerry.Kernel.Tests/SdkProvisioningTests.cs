using MistyBerry.Kernel.Packages;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证托管 PostgreSQL 分配前的 PG_VERSION 安全守卫解析逻辑
/// </summary>
public sealed class SdkProvisioningTests
{
    /// <summary>
    /// 验证常见合法的 PG_VERSION 与 server_version 文本可正确提取主版本号
    /// </summary>
    /// <param name="raw">原始版本文本</param>
    /// <param name="expectedMajor">预期主版本号</param>
    [Theory]
    [InlineData("14", 14)]
    [InlineData("16\n", 16)]
    [InlineData("15.4", 15)]
    [InlineData("17.2 (Debian 17.2-1.pgdg120+1)", 17)]
    [InlineData("  14.11-ubuntu1  ", 14)]
    public void TryParsePgVersion_ParsesValidMajorVersions(string raw, int expectedMajor)
    {
        var ok = KernelSdkSocketHost.TryParsePgVersion(raw, out var major);

        Assert.True(ok);
        Assert.Equal(expectedMajor, major);
    }

    /// <summary>
    /// 验证空白, 非数字或非法数值版本文本会被安全拒绝
    /// </summary>
    /// <param name="raw">非法版本文本</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("PostgreSQL 16")]
    [InlineData("0")]
    [InlineData("-14")]
    [InlineData("abc.def")]
    public void TryParsePgVersion_RejectsInvalidInputs(string? raw)
    {
        var ok = KernelSdkSocketHost.TryParsePgVersion(raw, out var major);

        Assert.False(ok);
        Assert.Equal(0, major);
    }

    /// <summary>
    /// 验证最低受支持主版本守卫拒绝过旧 PostgreSQL 实例并放行受支持版本
    /// </summary>
    /// <param name="raw">版本文本</param>
    /// <param name="expectedSupported">是否允许分配</param>
    [Theory]
    [InlineData("11.22", false)]
    [InlineData("12", false)]
    [InlineData("13.15", false)]
    [InlineData("14", true)]
    [InlineData("15.6", true)]
    [InlineData("16.3", true)]
    [InlineData("invalid", false)]
    public void IsPgVersionSupported_EnforcesMinimumMajorVersion(string raw, bool expectedSupported)
    {
        var supported = KernelSdkSocketHost.IsPgVersionSupported(raw, out _);

        Assert.Equal(expectedSupported, supported);
    }
}

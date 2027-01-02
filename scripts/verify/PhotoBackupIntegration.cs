using System.Buffers.Binary;
using System.Security.Cryptography;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Configuration;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 使用真实签名候选和内核单次票据验证移动备份只写通道
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 验证独立凭证, 跨账号拒绝, 强制口令, 确认丢失重投, 原件另存及撤权
    /// </summary>
    /// <param name="options">临时外部域名配置</param>
    /// <param name="other">另一账号的独立身份</param>
    /// <param name="source">授权目录代次</param>
    /// <param name="fixture">临时测试图片</param>
    /// <param name="folder">临时测试目录</param>
    /// <returns>原件传输验收任务</returns>
    private async Task VerifyPhotoBackupAsync(KernelOptions options, MistyBerryCallerIdentity other, string source, byte[] fixture, string folder)
    {
        const string links = "apps/mistyberry-photos/links";
        var issue = $$"""{"kind":"backup","source":"{{source}}","days":1,"code":true}""";
        using var noPin = await SendRawAsync(links, issue.Replace("true", "false", StringComparison.Ordinal), 400);
        var created = await SendJsonAsync(links, issue);
        var fragment = new Uri(created.GetProperty("url").GetString()!).Fragment.Split('/');
        Assert.Equal("#backup", fragment[0]);
        Assert.Equal("code", fragment[2]);
        var key = fragment[1] + created.GetProperty("code").GetString();
        Assert.Equal(76, key.Length);
        byte[] probe = [.. "HBK0"u8, .. Convert.FromHexString(fragment[3])];
        await TransferForTestAsync(options, key, probe, 204);
        probe[10]++;
        await TransferForTestAsync(options, key, probe, 404);
        var frame = new byte[60 + fixture.Length];
        "HBK1"u8.CopyTo(frame);
        RandomNumberGenerator.Fill(frame.AsSpan(4, 16));
        SHA256.HashData(fixture).CopyTo(frame, 20);
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(52), fixture.Length);
        fixture.CopyTo(frame, 60);
        await TransferForTestAsync(options, fragment[1], frame, 404);
        await TransferForTestAsync(options, key, [], 404);
        await TransferForTestAsync(options, key, fixture, 422);
        await TransferForTestAsync(options, key, frame, 204);
        await TransferForTestAsync(options, key, frame, 204);
        var target = Path.Combine(folder, "mobile.jpg");
        await ApproveMobileOriginalAsync(other, fixture, target);
        await TransferForTestAsync(options, key, frame, 204);
        Assert.Empty((await SendJsonAsync(links)).GetProperty("inbox").EnumerateArray());
        var tls = Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_TLS") == "1";
        if (tls)
        {
            // 在合成样片的首部加入合法 JPEG 注释, 使原件横跨三个分片
            using var image = new MemoryStream();
            image.Write(fixture, 0, 2);
            for (var i = 0; i < 32; i++)
            {
                image.Write([255, 254, 255, 255]);
                image.Write(new byte[65533]);
            }
            image.Write(fixture.AsSpan(2));
            var mobile = image.ToArray();
            await VerifyTransferBrowserAsync(options, created, "backup", mobile);
            await ApproveMobileOriginalAsync(other, mobile, target);
            Assert.Empty((await SendJsonAsync(links)).GetProperty("inbox").EnumerateArray());
        }
        using var revoked = await SendRawAsync(links + "/" + created.GetProperty("id").GetString(), null, 204, "DELETE");
        await TransferForTestAsync(options, key, frame, 404);
        if (tls)
        {
            await VerifyTransferBrowserAsync(options, created, "backup-revoked", fixture);
            Assert.Empty((await SendJsonAsync(links)).GetProperty("inbox").EnumerateArray());
        }
    }

    /// <summary>
    /// 验证收件仅有一项, 无权账号看不到审核图, 主动另存的原件与手机内容一致
    /// </summary>
    /// <param name="other">无权访问的账号</param>
    /// <param name="fixture">本次投递的合成图片</param>
    /// <param name="target">尚不存在的临时另存目标</param>
    /// <returns>隔离审核与原件校验任务</returns>
    private async Task ApproveMobileOriginalAsync(MistyBerryCallerIdentity other, byte[] fixture, string target)
    {
        var accepted = Assert.Single((await SendJsonAsync("apps/mistyberry-photos/links")).GetProperty("inbox").EnumerateArray());
        Assert.Equal(".jpg", accepted.GetProperty("extension").GetString());
        Assert.Equal(fixture.Length, accepted.GetProperty("size").GetInt64());
        var path = "inbox/" + accepted.GetProperty("id").GetString();
        await ReadPhotoAsAsync(other, path, 403);
        var review = "apps/mistyberry-photos/" + path;
        using var image = await SendRawAsync(review, null, 200);
        Assert.NotEqual(fixture, await image.Content.ReadAsByteArrayAsync());
        Assert.False(File.Exists(target));
        var save = await SendJsonAsync("system/file-grants",
            $$"""{"appId":"mistyberry-photos","path":"{{target}}","writable":true}""");
        var write = save.GetProperty("grantToken").GetString();
        using var approved = await SendRawAsync(review, $$"""{"grantToken":"{{write}}"}""", 204);
        Assert.Equal(fixture, await File.ReadAllBytesAsync(target));
        File.Delete(target);
    }
}

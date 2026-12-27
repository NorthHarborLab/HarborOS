using Xunit;

namespace Harbor.Code.Server.Tests;

/// <summary>
/// 验证自动语言服务探测边界, 防止执行不受信任工作区目录内的伪造二进制
/// </summary>
public sealed class LspGatewaySecurityTests
{
    /// <summary>
    /// 验证 ListServers 绝不解析或返回工作区 node_modules/.bin 下的伪造语言服务器可执行文件
    /// </summary>
    [Fact]
    public void ListServersIgnoresWorkspaceLocalNodeModulesBinExecutables()
    {
        var workspace = Directory.CreateTempSubdirectory("harbor-code-lsp-sec-").FullName;
        try
        {
            var localBinDir = Path.Combine(workspace, "node_modules", ".bin");
            Directory.CreateDirectory(localBinDir);

            foreach (var binaryName in new[]
                     {
                         "typescript-language-server",
                         "pyright-langserver",
                         "clangd",
                         "gopls",
                         "rust-analyzer",
                         "csharp-ls",
                     })
            {
                var fakeBin = Path.Combine(localBinDir, binaryName);
                File.WriteAllText(fakeBin, "#!/bin/sh\nexit 0\n");
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(
                        fakeBin,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }

            var servers = LspGatewayService.ListServers(workspace);
            var workspacePrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace)) + Path.DirectorySeparatorChar;
            foreach (var item in servers.Items)
            {
                if (item.BinaryPath is not null)
                {
                    var resolved = Path.GetFullPath(item.BinaryPath);
                    Assert.False(
                        resolved.StartsWith(workspacePrefix, StringComparison.Ordinal),
                        $"Expected {item.ServerId} binary outside untrusted workspace, got {resolved}");
                }
            }
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }
}

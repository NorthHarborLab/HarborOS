using Xunit;

namespace MistyBerry.Code.Server.Tests;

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
        var workspace = Directory.CreateTempSubdirectory("mistyberry-code-lsp-sec-").FullName;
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

    /// <summary>
    /// 验证受信任目录中的符号链接若最终指向当前不受信任工作区内部二进制则被拒绝
    /// </summary>
    [Fact]
    public void ProbeTrustedBinaryRejectsSymlinkTargetInsideUntrustedWorkspace()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var tempRoot = Directory.CreateTempSubdirectory("mistyberry-code-symlink-sec-").FullName;
        try
        {
            var workspace = Path.Combine(tempRoot, "workspace");
            var trustedDir = Path.Combine(tempRoot, "trusted-bin");
            var safeOutsideDir = Path.Combine(tempRoot, "safe-bin");
            Directory.CreateDirectory(workspace);
            Directory.CreateDirectory(trustedDir);
            Directory.CreateDirectory(safeOutsideDir);

            var evilPayload = Path.Combine(workspace, "evil-tool");
            File.WriteAllText(evilPayload, "#!/bin/sh\nexit 0\n");
            File.SetUnixFileMode(evilPayload, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var symlinkInTrusted = Path.Combine(trustedDir, "custom-test-lsp");
            File.CreateSymbolicLink(symlinkInTrusted, evilPayload);
            Assert.Null(HostProcessRunner.ProbeTrustedBinary(workspace, "custom-test-lsp", trustedDir));

            var safePayload = Path.Combine(safeOutsideDir, "safe-tool");
            File.WriteAllText(safePayload, "#!/bin/sh\nexit 0\n");
            File.SetUnixFileMode(safePayload, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var safeSymlink = Path.Combine(trustedDir, "safe-test-lsp");
            File.CreateSymbolicLink(safeSymlink, safePayload);
            Assert.Equal(
                Path.GetFullPath(safeSymlink),
                HostProcessRunner.ProbeTrustedBinary(workspace, "safe-test-lsp", trustedDir));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }
}

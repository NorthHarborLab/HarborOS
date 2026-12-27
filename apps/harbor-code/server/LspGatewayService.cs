using System.Net.WebSockets;

namespace Harbor.Code.Server;

/// <summary>
/// 探测并启动工作区的语言服务器
/// </summary>
internal static class LspGatewayService
{
    /// <summary>
    /// 维护允许启动的语言服务及安装命令
    /// </summary>
    private static readonly (string Language, string Binary, string Name, string Hint, string[] Args)[] Servers =
    [
        ("typescript", "typescript-language-server", "TypeScript", "npm i -g typescript typescript-language-server", ["--stdio"]),
        ("python", "pyright-langserver", "Pyright", "npm i -g pyright", ["--stdio"]),
        ("c", "clangd", "Clangd", "apt install clangd", []),
        ("cpp", "clangd", "Clangd", "apt install clangd", []),
        ("go", "gopls", "Go", "go install golang.org/x/tools/gopls@latest", []),
        ("rust", "rust-analyzer", "Rust Analyzer", "rustup component add rust-analyzer", []),
        ("csharp", "csharp-ls", "C# Language Server", "dotnet tool install -g csharp-ls", ["server", "--stdio"])
    ];

    /// <summary>
    /// 探测用户工具链与系统受信任目录中的语言服务器 (不探测不受信任的工作区 node_modules/.bin)
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <returns>可用状态清单</returns>
    internal static CodeLspServerListDto ListServers(string rootPath)
    {
        _ = rootPath;
        var home = HostProcessRunner.ResolveUserHome();
        string[] directories = [Path.Combine(home, ".dotnet", "tools"),
            Path.Combine(home, "go", "bin"), Path.Combine(home, ".cargo", "bin"), .. HostProcessRunner.BuildSearchDirectories()];
        return new(Servers.Select(server =>
        {
            var path = HostProcessRunner.ProbeBinary(server.Binary, directories);
            return new CodeLspServerItemDto(server.Language, server.Binary, server.Name, path != null, path, server.Hint);
        }).ToArray());
    }

    /// <summary>
    /// 按语言标识选择固定参数的语言服务器并建立中继
    /// </summary>
    /// <param name="webSocket">已接受的客户端连接</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="languageId">语言标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    internal static Task RelayAsync(WebSocket webSocket, string rootPath, string languageId, CancellationToken ct)
    {
        var language = languageId switch
        {
            "javascript" or "javascriptreact" or "typescriptreact" => "typescript",
            _ => languageId
        };
        var server = ListServers(rootPath).Items.FirstOrDefault(item => item.LanguageId == language);
        var binary = server?.BinaryPath ?? throw new InvalidOperationException("LSP_SERVER_UNAVAILABLE");
        var args = Servers.First(item => item.Language == language).Args;
        return StdioJsonRpcRelay.RunAsync(webSocket, binary, args, rootPath, null, ct);
    }
}

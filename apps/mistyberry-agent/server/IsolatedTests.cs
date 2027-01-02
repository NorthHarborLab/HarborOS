using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 在调用者身份下用固定入口验证经过用户批准的只读文件副本
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 固定的宿主复制器通过目录描述符拒绝符号链接, 仅在隔离环境内启动测试
    /// </summary>
    private const string TestLauncher = """
        import hashlib, json, os, stat, subprocess, sys, tempfile
        from pathlib import Path
        runner, *pairs = sys.argv[1:]
        with tempfile.TemporaryDirectory(prefix='mistyberry-test-') as temp, tempfile.TemporaryFile() as output:
            root = Path(temp, 'work')
            total = 0
            for name, expected in zip(pairs[::2], pairs[1::2], strict=True):
                pieces = name.split('/')
                if any(p in ('', '.', '..', '.git') for p in pieces):
                    sys.exit(2)
                directory = os.open('.', os.O_DIRECTORY)
                try:
                    for part in pieces[:-1]:
                        child = os.open(part, os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=directory)
                        os.close(directory)
                        directory = child
                    fd = os.open(pieces[-1], os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=directory)
                    with os.fdopen(fd, 'rb') as file:
                        if not stat.S_ISREG(os.fstat(fd).st_mode):
                            sys.exit(2)
                        data = file.read(1048577 - total)
                finally:
                    os.close(directory)
                total += len(data)
                if total > 1048576 or hashlib.sha256(data).hexdigest() != expected:
                    sys.exit(2)
                target = root / name
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(data)
            program = ['/usr/bin/python3', '-E', '-s', '-B'] if runner == 'python' else ['/usr/bin/node', '--test']
            limits = ['/usr/bin/prlimit', '--cpu=15:15', '--fsize=1048576:1048576', '--nofile=128:128',
                '--as=2147483648:2147483648', '--nproc=256:256', '--core=0:0', '--']
            command = ['/usr/bin/bwrap', '--unshare-all', '--unshare-user', '--disable-userns', '--die-with-parent', '--new-session',
                '--clearenv', '--ro-bind', '/usr', '/usr', '--symlink', 'usr/bin', '/bin',
                '--symlink', 'usr/lib', '/lib', '--symlink', 'usr/lib64', '/lib64',
                '--dev', '/dev', '--proc', '/proc', '--size', '33554432', '--tmpfs', '/tmp',
                '--ro-bind', str(root), '/work', '--chdir', '/work', '--setenv', 'HOME', '/tmp',
                '--setenv', 'PATH', '/usr/bin', *limits, *program, '/work/' + pairs[0]]
            result = subprocess.run(command, stdin=subprocess.DEVNULL, stdout=output, stderr=subprocess.STDOUT, timeout=25)
            output.seek(0)
            raw = output.read(8193)
            if raw.startswith((b'bwrap:', b'prlimit:')):
                sys.exit(3)
            print(json.dumps(dict(exitCode=result.returncode,
                output=raw[:8192].decode('utf-8','replace') + ('\n[truncated]' if len(raw)>8192 else ''))))
        """;

    /// <summary>
    /// 校验测试入口和文件摘要, 独立审批执行及回传范围
    /// </summary>
    /// <param name="session">会话</param>
    /// <param name="workspace">工作区</param>
    /// <param name="args">固定运行器及文件清单</param>
    /// <param name="token">当前轮次取消信号</param>
    /// <returns>仅返回用户允许发送的内容</returns>
    private async Task<string> RunTests(JsonObject session, MistyBerrySdkSharedWorkspace workspace, JsonObject args, CancellationToken token)
    {
        var runner = args.Need("runner");
        if (runner is not ("python" or "node") || args.Count != 2 || args["files"] is not JsonArray { Count: >= 1 and <= 16 } list)
        {
            throw new ArgumentException();
        }
        var files = list.Select(f => ToolPath(f?.GetValue<string>() ?? throw new ArgumentException())).ToArray();
        var python = runner == "python";
        if (files.Distinct().Count() != files.Length || files.Any(f => python ? Path.GetExtension(f) != ".py" :
            Path.GetExtension(f) is not (".js" or ".mjs" or ".cjs" or ".json")) || Path.GetExtension(files[0]) == ".json")
        {
            throw new ArgumentException();
        }
        var command = new List<string> { "-I", "-S", "-c", TestLauncher, runner };
        var size = 0;
        foreach (var path in files)
        {
            var file = await sdk.ReadSharedWorkspaceFileAsync(workspace.Id, path, token);
            var bytes = Encoding.UTF8.GetBytes(file.Content);
            size += bytes.Length;
            Check(!file.IsBinary && size <= 1048576 && bytes.Length == file.SizeBytes);
            command.Add(path);
            command.Add(Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
        var preview = new JsonObject
        {
            ["files"] = Strings(files), ["bytes"] = size, ["exitCode"] = null, ["output"] = null,
            ["command"] = (python ? "python3 -E -s -B " : "node --test ") + "/work/" + files[0]
        };
        if (await AskTool(session, "workspace-run", preview, token) == "deny")
        {
            return "Test declined";
        }
        token.ThrowIfCancellationRequested();
        Check(await Resolve(workspace.Id) == workspace);
        var result = await sdk.ExecHostCommandAsync(new("/usr/bin/python3", command, workspace.RootPath, 40, true), token);
        if (result.TimedOut || result.ExitCode != 0)
        {
            throw new InvalidOperationException("isolated_test_failed");
        }
        var response = Decode(result.Stdout);
        var code = response["exitCode"]!.GetValue<int>();
        preview["exitCode"] = code;
        preview["output"] = response.Str("output");
        var action = await AskTool(session, "workspace-output", preview, token);
        await Report(t => sdk.WriteAuditAsync(new("agent", "run_tests", workspace.Id, "success", action), t));
        return action switch
        {
            "share" => Encode(response),
            "allow" => $"Exit code: {code}",
            _ => "Test result withheld"
        };
    }
}

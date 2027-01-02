using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 仅在用户显式运行本机命令时启用的配置入口, 不通过管理套接字暴露文件操作
/// </summary>
internal static class Management
{
    /// <summary>
    /// 输出不含正文及原始异常的结构化结果
    /// </summary>
    /// <param name="args">命令及用户审核的摘要</param>
    /// <returns>成功为零, 拒绝写入或配置冲突为非零</returns>
    internal static int Run(string[] args)
    {
        try
        {
            if (Environment.GetEnvironmentVariable(MistyBerry.AppSdk.MistyBerryAppHost.EnvInstanceToken) is not null)
            {
                throw new InvalidOperationException();
            }
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var result = Execute(home, args);
            Console.WriteLine(result.ToJsonString());
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IOException or InvalidOperationException
            or UnauthorizedAccessException or JsonException or FormatException)
        {
            var code = ex.Message;
            if (code.Length is 0 or > 64 || code.Any(c => !char.IsAsciiLetterLower(c) && c != '_'))
            {
                code = ex switch
                {
                    FileNotFoundException => "missing_file",
                    IOException or UnauthorizedAccessException => "file_inaccessible",
                    _ => "invalid_configuration"
                };
            }
            Console.Error.WriteLine(new JsonObject { ["error"] = code }.ToJsonString());
            return 2;
        }
    }

    /// <summary>
    /// 在登录用户主目录中预览或应用配置, 默认不执行安装和移除
    /// </summary>
    /// <param name="home">当前用户主目录</param>
    /// <param name="args">受限命令行</param>
    /// <returns>引擎能力, 已管理清单或变更摘要</returns>
    internal static JsonObject Execute(string home, string[] args)
    {
        if (!Path.IsPathFullyQualified(home) || !Directory.Exists(home))
        {
            throw new IOException("missing_home");
        }
        switch (args)
        {
            case ["engines"]:
                return new JsonObject { ["engines"] = RuntimeSession.Capabilities() };
            case ["list"]:
                return SyncPlan.Inventory(home);
            case ["plan", var file]:
                return new SyncPlan(home, Profile.Load(file)).Preview();
            case ["apply", var source, var revision]:
                var plan = new SyncPlan(home, Profile.Load(source));
                plan.Commit(revision);
                var result = plan.Preview();
                result["applied"] = true;
                return result;
            case ["--help"] or ["help"]:
                return new JsonObject { ["commands"] = new JsonArray("engines", "list", "plan PROFILE.json", "apply PROFILE.json REVISION") };
            default:
                throw new ArgumentException("invalid_command");
        }
    }
}

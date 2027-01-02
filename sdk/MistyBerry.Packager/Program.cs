using MistyBerry.Crypto;

namespace MistyBerry.Packager;

/// <summary>
/// MistyBerry 全栈软件脚手架, 清单 Schema 导出, 合规检查与打包签名 CLI 入口
/// </summary>
public static class Program
{
    /// <summary>
    /// 执行开发与打包子命令 (new, dev, schema, check, keygen, sign-index, verify-index, pack, verify)
    /// </summary>
    /// <param name="args">命令行参数数组</param>
    /// <returns>零表示成功, 非零表示参数或合规校验失败</returns>
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 2;
        }

        try
        {
            var command = args[0];
            if (args.Length >= 2 && !args[1].StartsWith("--", StringComparison.Ordinal))
            {
                if (command == "new")
                {
                    var options = ParseOptions(
                        args,
                        "--dir",
                        "--name",
                        "--daemon",
                        "--headless",
                        "--frontend-only",
                        "--with-sqlite");
                    AppScaffolder.Create(
                        args[1],
                        options.GetValueOrDefault("--dir", args[1]),
                        options.GetValueOrDefault("--name", args[1]),
                        options.ContainsKey("--daemon"),
                        options.ContainsKey("--headless"),
                        options.ContainsKey("--frontend-only"),
                        options.ContainsKey("--with-sqlite"));
                    return 0;
                }

                if (command == "dev")
                {
                    var options = ParseOptions(args, "--kernel", "--frontend-port", "--backend-socket", "--cookie");
                    DevSessionRunner.RunAsync(args[1], options).GetAwaiter().GetResult();
                    return 0;
                }
            }

            if (command == "schema" && args.Length == 2 && !args[1].StartsWith("--", StringComparison.Ordinal))
            {
                ManifestSchemaGenerator.WriteSchemaToFile(args[1]);
                Console.WriteLine($"Generated manifest JSON Schema -> {Path.GetFullPath(args[1])}");
                return 0;
            }

            if (command == "check" && args.Length >= 2 && !args[1].StartsWith("--", StringComparison.Ordinal))
            {
                var options = ParseOptions(args, "--system-id");
                var report = PackageProjectChecker.Check(args[1], options.GetValueOrDefault("--system-id"));
                foreach (var warning in report.Warnings)
                {
                    Console.WriteLine($"[warn] {warning}");
                }

                if (!report.Passed)
                {
                    foreach (var error in report.Errors)
                    {
                        Console.Error.WriteLine($"[error] {error}");
                    }

                    Console.Error.WriteLine($"mistyberry-packager check failed with {report.Errors.Count} error(s)");
                    return 1;
                }

                Console.WriteLine($"Check passed for {Path.GetFullPath(args[1])}");
                return 0;
            }

            if (command == "keygen" && args.Length == 3)
            {
                var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
                File.WriteAllText(args[1], privPem);
                File.WriteAllText(args[2], pubPem);
                Console.WriteLine($"Generated publisher keyId={PackageSigner.ComputeKeyId(pubPem)}");
                return 0;
            }

            if (command is "sign-index" or "verify-index" && args.Length == 3)
            {
                using (var file = File.OpenRead(args[1]))
                {
                    if (file.Length is <= 0 or > 4 * 1024 * 1024)
                    {
                        throw new InvalidDataException("Index must be between 1 byte and 4 MiB.");
                    }

                    var bytes = new byte[file.Length];
                    file.ReadExactly(bytes);
                    var output = args[1] + ".sig";
                    var payload = PackageSigner.RepositoryPayload(bytes);
                    var key = File.ReadAllText(args[2]);
                    if (command == "verify-index")
                    {
                        if (new FileInfo(output).Length is <= 0 or > 1024 ||
                            !PackageSigner.VerifyDetached(payload, File.ReadAllText(output).Trim(), key))
                        {
                            throw new InvalidDataException("Invalid repository signature.");
                        }

                        Console.WriteLine("Verified repository signature");
                        return 0;
                    }

                    var signature = PackageSigner.SignDetached(payload, key);
                    var temporary = output + "." + Guid.NewGuid().ToString("N");
                    try
                    {
                        File.WriteAllText(temporary, signature);
                        File.Move(temporary, output, true);
                    }
                    finally
                    {
                        File.Delete(temporary);
                    }

                    return 0;
                }
            }

            if (command == "pack" && args.Length == 5)
            {
                var sourceDir = args[1];
                var outFile = args[2];
                if (!outFile.EndsWith(".mbpkg", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Only .mbpkg archives are supported");
                }

                var privPem = File.ReadAllText(args[3]);
                var pubPem = File.ReadAllText(args[4]);
                var outParent = Path.GetDirectoryName(Path.GetFullPath(outFile));
                if (!string.IsNullOrEmpty(outParent))
                {
                    Directory.CreateDirectory(outParent);
                }

                using (var fs = File.Create(outFile))
                {
                    var manifest = MbpkgArchiveBuilder.PackDirectory(sourceDir, fs, privPem, pubPem);
                    Console.WriteLine($"Packed {manifest.Id}@{manifest.Version} -> {outFile}");
                    return 0;
                }
            }

            if (command == "verify" && args.Length == 3)
            {
                var mbpkgFile = args[1];
                if (!mbpkgFile.EndsWith(".mbpkg", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Only .mbpkg archives are supported");
                }

                var pubPem = File.ReadAllText(args[2]);
                var tempRoot = Path.Combine(Path.GetTempPath(), "mistyberry-mbpkg-verify-" + Guid.NewGuid().ToString("N"));
                try
                {
                    using (var fs = File.OpenRead(mbpkgFile))
                    {
                        var manifest = MbpkgArchiveBuilder.VerifyAndExtractSplit(
                            fs,
                            pubPem,
                            Path.Combine(tempRoot, "public-web"),
                            Path.Combine(tempRoot, "private-server"));
                        Console.WriteLine($"Verified {manifest.Id}@{manifest.Version}");
                        return 0;
                    }
                }
                finally
                {
                    if (Directory.Exists(tempRoot))
                    {
                        Directory.Delete(tempRoot, recursive: true);
                    }
                }
            }

            PrintUsage();
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"mistyberry-packager error: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// 解析开发与脚手架子命令位置参数之后的开关和键值选项
    /// </summary>
    /// <param name="args">原始命令行参数</param>
    /// <param name="allowed">允许的选项名称集合</param>
    /// <returns>已校验的选项键值字典</returns>
    private static Dictionary<string, string> ParseOptions(string[] args, params string[] allowed)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 2; i < args.Length; i++)
        {
            var key = args[i];
            if (!allowed.Contains(key) || options.ContainsKey(key))
            {
                throw new ArgumentException($"Unknown or duplicate option: {key}");
            }

            if (key is "--daemon" or "--headless" or "--frontend-only" or "--with-sqlite")
            {
                options.Add(key, "true");
                continue;
            }

            if (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(args[i]))
            {
                throw new ArgumentException($"Missing value for {key}");
            }

            options.Add(key, args[i]);
        }

        return options;
    }

    /// <summary>
    /// 向标准错误流打印 CLI 用法说明
    /// </summary>
    private static void PrintUsage()
    {
        Console.Error.WriteLine("Usage:");
        Console.Error.WriteLine("  mistyberry-cli new <app-id> [--dir <output-dir>] [--name <display-name>] [--daemon] [--headless] [--frontend-only] [--with-sqlite]");
        Console.Error.WriteLine("  mistyberry-cli dev <project-dir> [--kernel http://127.0.0.1:81] [--frontend-port 5173] [--backend-socket /tmp/mistyberry-dev.sock] [--cookie <cookie>]");
        Console.Error.WriteLine("  mistyberry-packager schema <output-file>");
        Console.Error.WriteLine("  mistyberry-packager check <project-dir> [--system-id <expected-id>]");
        Console.Error.WriteLine("  mistyberry-packager verify-index <index.json> <public.pem>");
        Console.Error.WriteLine("  mistyberry-packager sign-index <index.json> <private.pem>");
        Console.Error.WriteLine("  mistyberry-packager keygen <private.pem> <public.pem>");
        Console.Error.WriteLine("  mistyberry-packager pack <source-dir> <output.mbpkg> <private.pem> <public.pem>");
        Console.Error.WriteLine("  mistyberry-packager verify <package.mbpkg> <public.pem>");
    }
}

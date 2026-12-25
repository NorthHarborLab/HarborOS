using Harbor.Crypto;

namespace Harbor.Packager;

/// <summary>
/// HarborOS 全栈安装包 (.hpkg) 密钥生成, 打包签名与离线校验 CLI 入口
/// </summary>
public static class Program
{
    /// <summary>
    /// 执行打包器子命令 (keygen, pack, verify)
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>零表示成功, 非零表示参数或校验失败</returns>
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
            if (command == "keygen" && args.Length == 3)
            {
                var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
                File.WriteAllText(args[1], privPem);
                File.WriteAllText(args[2], pubPem);
                Console.WriteLine($"Generated publisher keyId={PackageSigner.ComputeKeyId(pubPem)}");
                return 0;
            }

            if (command == "pack" && args.Length == 5)
            {
                var sourceDir = args[1];
                var outFile = args[2];
                var privPem = File.ReadAllText(args[3]);
                var pubPem = File.ReadAllText(args[4]);
                var outParent = Path.GetDirectoryName(Path.GetFullPath(outFile));
                if (!string.IsNullOrEmpty(outParent))
                {
                    Directory.CreateDirectory(outParent);
                }

                using var fs = File.Create(outFile);
                var manifest = HpkgArchiveBuilder.PackDirectory(sourceDir, fs, privPem, pubPem);
                Console.WriteLine($"Packed {manifest.Id}@{manifest.Version} -> {outFile}");
                return 0;
            }

            if (command == "verify" && args.Length == 3)
            {
                var hpkgFile = args[1];
                var pubPem = File.ReadAllText(args[2]);
                var tempRoot = Path.Combine(Path.GetTempPath(), "harbor-hpkg-verify-" + Guid.NewGuid().ToString("N"));
                try
                {
                    using var fs = File.OpenRead(hpkgFile);
                    var manifest = HpkgArchiveBuilder.VerifyAndExtractSplit(
                        fs,
                        pubPem,
                        Path.Combine(tempRoot, "public-web"),
                        Path.Combine(tempRoot, "private-server"));
                    Console.WriteLine($"Verified {manifest.Id}@{manifest.Version}");
                    return 0;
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
            Console.Error.WriteLine($"harbor-packager error: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// 打印 CLI 标准用法说明
    /// </summary>
    private static void PrintUsage()
    {
        Console.Error.WriteLine("Usage:");
        Console.Error.WriteLine("  harbor-packager keygen <private.pem> <public.pem>");
        Console.Error.WriteLine("  harbor-packager pack <source-dir> <output.hpkg> <private.pem> <public.pem>");
        Console.Error.WriteLine("  harbor-packager verify <package.hpkg> <public.pem>");
    }
}

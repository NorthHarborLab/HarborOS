using System.Globalization;
using System.Text;
using MistyBerry.HostBridge;
using System.Text.RegularExpressions;

namespace MistyBerry.HostAgent;

/// <summary>
/// 管理桌面声音输出和无线接入点
/// </summary>
internal static class HostDesktopDevices
{
    /// <summary>
    /// 重新核对目标, 禁止把非无线接口或过期连接交给断开命令
    /// </summary>
    /// <param name="request">已授权的操作和目标</param>
    /// <param name="ct">代理停止令牌</param>
    /// <returns>执行后的真实网络列表</returns>
    internal static async Task<HostWifiState> WifiAsync(HostWifiRequest request, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        var token = timeout.Token;
        try
        {
            if (request.Operation == "radio")
            {
                request = request with { Operation = request.Enabled switch { true => "enable", false => "disable", null => "status" } };
            }
            if (!Directory.Exists("/sys/class/net") || !Directory.EnumerateDirectories("/sys/class/net")
                .Any(p => Directory.Exists(Path.Combine(p, "wireless")) || Directory.Exists(Path.Combine(p, "phy80211"))))
            {
                throw new HostBridgeException(404, "wifi_missing", "未检测到无线网卡");
            }
            if (!File.Exists("/usr/bin/nmcli"))
            {
                throw new HostBridgeException(503, "wifi_unavailable", "无线网络管理工具不可用");
            }
            var devices = await RunAsync(["-f", "TYPE", "device", "status"], token);
            if (!devices.Contains("wifi"))
            {
                throw new HostBridgeException(404, "wifi_missing", "未检测到无线网卡");
            }

            if (request.Operation is "enable" or "disable")
            {
                if (request.Device != null || request.Bssid != null || request.Password != null)
                {
                    throw new HostBridgeException(400, "wifi_invalid", "切换 Wi-Fi 开关无需指定网络");
                }

                await RunAsync(["radio", "wifi", request.Operation == "enable" ? "on" : "off"], token);
            }

            var radio = await RunAsync(["-f", "WIFI", "general"], token);
            if (request.Operation == "disable")
            {
                return radio is ["disabled"]
                    ? new HostWifiState(false, [])
                    : throw new HostBridgeException(409, "wifi_still_enabled", "未能确认 Wi-Fi 已关闭, 请刷新后重试");
            }

            if (radio is not ["enabled"])
            {
                if (radio is ["disabled"] && request.Operation is "status" or "scan")
                {
                    return new HostWifiState(false, []);
                }

                throw new HostBridgeException(409, "wifi_disabled", "无法使用 Wi-Fi, 请检查无线开关");
            }

            var networks = await ListAsync(request.Operation is "scan" or "enable", token);
            if (request.Operation is "status" or "scan" or "enable")
            {
                return new HostWifiState(true, networks);
            }

            var args = ChangeArguments(request, networks);
            await RunAsync(args, token, request.Password);
            var updated = await ListAsync(false, token);
            var connected = updated.Any(item =>
                item.Device == request.Device && item.Bssid == request.Bssid && item.Connected);
            if (connected != (request.Operation == "connect"))
            {
                throw new HostBridgeException(409, "wifi_changed", "无线连接状态已变化, 请刷新后确认");
            }

            return new HostWifiState(true, updated);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HostBridgeException(504, "wifi_timeout", "无线网络操作超时, 请刷新后确认连接状态");
        }
    }

    /// <summary>
    /// 仅以扫描结果中的接口和物理地址生成参数, 密码经标准输入单独传递
    /// </summary>
    /// <param name="request">连接或断开操作</param>
    /// <param name="networks">当前扫描结果</param>
    /// <returns>无需 Shell 解释的独立参数</returns>
    internal static string[] ChangeArguments(HostWifiRequest request, HostWifiNetwork[] networks)
    {
        var target = networks.FirstOrDefault(item => item.Device == request.Device && item.Bssid == request.Bssid);
        if (target == null || target.Connected != (request.Operation == "disconnect"))
        {
            throw new HostBridgeException(409, "wifi_changed", "网络已变化, 请刷新后重试");
        }

        if (request.Operation == "disconnect" && request.Password == null)
        {
            return ["device", "disconnect", target.Device];
        }

        if (request.Operation != "connect" || request.Password is { Length: > 64 } ||
            request.Password?.Any(char.IsControl) == true)
        {
            throw new HostBridgeException(400, "wifi_invalid", "无线连接参数无效");
        }

        string[] connect = ["device", "wifi", "connect", target.Bssid, "ifname", target.Device];
        return string.IsNullOrEmpty(request.Password) ? connect : ["--ask", .. connect];
    }

    /// <summary>
    /// 读取接入点列表, 仅在显式刷新时主动扫描
    /// </summary>
    /// <param name="scan">是否请求新扫描</param>
    /// <param name="ct">操作超时令牌</param>
    /// <returns>可定位的接入点</returns>
    private static async Task<HostWifiNetwork[]> ListAsync(bool scan, CancellationToken ct)
    {
        var lines = await RunAsync([
            "-f", "IN-USE,DEVICE,BSSID,SIGNAL,SECURITY,SSID", "device", "wifi", "list",
            "--rescan", scan ? "yes" : "no"
        ], ct);
        return lines.Select(Parse).OfType<HostWifiNetwork>().DistinctBy(item => (item.Device, item.Bssid)).ToArray();
    }

    /// <summary>
    /// 拆分 nmcli terse 输出, 保留名称内的冒号, 反斜线和空格
    /// </summary>
    /// <param name="line">转义后的单行记录</param>
    /// <returns>合法接入点或空值</returns>
    internal static HostWifiNetwork? Parse(string line)
    {
        var fields = new List<string>();
        var value = new StringBuilder();
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == ':')
            {
                fields.Add(value.ToString());
                value.Clear();
            }
            else if (line[i] == '\\' && i + 1 < line.Length)
            {
                value.Append(line[++i]);
            }
            else
            {
                value.Append(line[i]);
            }
        }

        fields.Add(value.ToString());
        if (fields.Count != 6 || fields[0] is not ("" or " " or "*") ||
            !Regex.IsMatch(fields[1], @"\A[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,14}\z") ||
            !Regex.IsMatch(fields[2], @"\A(?:[0-9a-fA-F]{2}:){5}[0-9a-fA-F]{2}\z") ||
            !int.TryParse(fields[3], out var signal) || signal is < 0 or > 100)
        {
            return null;
        }

        return new HostWifiNetwork(fields[1], fields[2], fields[5], signal, fields[4] == "--" ? "" : fields[4],
            fields[0] == "*");
    }

    /// <summary>
    /// 固定工具路径及语言, 限制执行时间和输出, 不返回交互提示与错误原文
    /// </summary>
    /// <param name="arguments">受控参数</param>
    /// <param name="ct">操作超时令牌</param>
    /// <param name="password">仅向子进程输入管道写入的可选口令</param>
    /// <returns>只读命令的标准输出</returns>
    private static async Task<string[]> RunAsync(string[] arguments, CancellationToken ct, string? password = null)
    {
        var result = await HostCommandRunner.ExecuteProgramAsync(new HostSdkExecPayload("/usr/bin/nmcli",
            ["-t", "-c", "no", "-w", "22", .. arguments], "/", 25), ct, password);
        if (result.ExitCode != 0)
        {
            throw new HostBridgeException(503, "wifi_failed", "无线网络操作失败");
        }
        return result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// 在桌面用户会话中按可用性选择声音后端并回读状态
    /// </summary>
    /// <param name="request">目标用户与可选的修改项</param>
    /// <param name="ct">取消信号</param>
    /// <returns>实际输出状态, 无音频设备时标记不可用</returns>
    internal static async Task<HostAudioState> AudioAsync(HostAudioPayload request, CancellationToken ct)
    {
        if (request.Volume is < 0 or > 100 || request.Uid is < 0)
        {
            throw new HostBridgeException(400, "invalid_audio_change", "音量或用户无效");
        }
        var uid = request.Uid ?? (int)LinuxPeerCredentials.GetCurrentEffectiveUid();
        foreach (var tool in new[] { "wpctl", "pactl", "amixer" })
        {
            var executable = "/usr/bin/" + tool;
            if (!File.Exists(executable))
            {
                continue;
            }
            var current = await ReadAudioAsync(executable, uid, ct);
            if (current == null)
            {
                continue;
            }
            if (request.Volume is int volume)
            {
                string[] args = tool switch
                {
                    "wpctl" => ["set-volume", "@DEFAULT_AUDIO_SINK@", $"{volume}%"],
                    "pactl" => ["set-sink-volume", "@DEFAULT_SINK@", $"{volume}%"],
                    _ => ["sset", "Master", $"{volume}%"]
                };
                await ChangeAudioAsync(executable, args, uid, ct);
            }
            if (request.Muted is bool mute)
            {
                string[] args = tool switch
                {
                    "wpctl" => ["set-mute", "@DEFAULT_AUDIO_SINK@", mute ? "1" : "0"],
                    "pactl" => ["set-sink-mute", "@DEFAULT_SINK@", mute ? "1" : "0"],
                    _ => ["sset", "Master", mute ? "mute" : "unmute"]
                };
                await ChangeAudioAsync(executable, args, uid, ct);
            }
            if (request.Muted == null && request.Volume == null)
            {
                return current;
            }
            return await ReadAudioAsync(executable, uid, ct) ?? new(0, false, false, null);
        }
        return new(0, false, false, null);
    }

    /// <summary>
    /// 执行固定的音频控制命令
    /// </summary>
    /// <param name="file">后端路径</param>
    /// <param name="args">独立参数</param>
    /// <param name="uid">桌面账户</param>
    /// <param name="ct">取消信号</param>
    /// <returns>修改任务</returns>
    private static async Task ChangeAudioAsync(string file, string[] args, int uid, CancellationToken ct)
    {
        var result = await HostCommandRunner.ExecuteProgramAsync(new(file, args, "/", 4, uid), ct);
        if (result.ExitCode != 0)
        {
            throw new HostBridgeException(503, "audio_failed", "无法调整音频输出");
        }
    }

    /// <summary>
    /// 解析 PipeWire, PulseAudio 或 ALSA 的默认输出
    /// </summary>
    /// <param name="file">后端路径</param>
    /// <param name="uid">桌面账户</param>
    /// <param name="ct">取消信号</param>
    /// <returns>可用状态或空值</returns>
    private static async Task<HostAudioState?> ReadAudioAsync(string file, int uid, CancellationToken ct)
    {
        var tool = Path.GetFileName(file);
        string[] args = tool switch
        {
            "wpctl" => ["get-volume", "@DEFAULT_AUDIO_SINK@"],
            "pactl" => ["get-sink-volume", "@DEFAULT_SINK@"],
            _ => ["sget", "Master"]
        };
        var result = await HostCommandRunner.ExecuteProgramAsync(new(file, args, "/", 4, uid), ct);
        if (result.ExitCode != 0)
        {
            return null;
        }
        var text = result.Stdout;
        if (tool == "wpctl")
        {
            var number = Regex.Match(text, @"Volume:\s*([0-9.]+)").Groups[1].Value;
            return double.TryParse(number, CultureInfo.InvariantCulture, out var value)
                ? new((int)Math.Round(value * 100), text.Contains("[MUTED]", StringComparison.Ordinal), true, tool)
                : null;
        }
        if (!int.TryParse(Regex.Match(text, @"(\d+)%").Groups[1].Value, out var volume))
        {
            return null;
        }
        var muted = text.Contains("[off]", StringComparison.Ordinal);
        if (tool == "pactl")
        {
            var state = await HostCommandRunner.ExecuteProgramAsync(new(file,
                ["get-sink-mute", "@DEFAULT_SINK@"], "/", 4, uid), ct);
            if (state.ExitCode != 0)
            {
                return null;
            }
            muted = state.Stdout.Contains("yes", StringComparison.Ordinal);
        }
        return new(volume, muted, true, tool);
    }
}

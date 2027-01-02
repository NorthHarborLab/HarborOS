using System.Globalization;

namespace MistyBerry.HostBridge;

/// <summary>
/// 解析宿主机 /etc/passwd, /etc/group 与可选 /etc/shadow 账户数据并提供 POSIX 名称校验
/// </summary>
public sealed class LinuxPasswdReader
{
    /// <summary>
    /// 宿主机 passwd 文件路径
    /// </summary>
    private readonly string _passwdPath;

    /// <summary>
    /// 宿主机 group 文件路径
    /// </summary>
    private readonly string _groupPath;

    /// <summary>
    /// 可选宿主机 shadow 文件路径
    /// </summary>
    private readonly string? _shadowPath;

    /// <summary>
    /// 初始化使用系统默认或测试指定路径的 Linux 账户数据库读取器
    /// </summary>
    /// <param name="passwdPath">passwd 文件路径, 默认 /etc/passwd</param>
    /// <param name="groupPath">group 文件路径, 默认 /etc/group</param>
    /// <param name="shadowPath">可选 shadow 文件路径, 默认 /etc/shadow</param>
    public LinuxPasswdReader(
        string passwdPath = "/etc/passwd",
        string groupPath = "/etc/group",
        string? shadowPath = "/etc/shadow")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwdPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupPath);
        _passwdPath = passwdPath;
        _groupPath = groupPath;
        _shadowPath = shadowPath;
    }

    /// <summary>
    /// 判断给定用户名是否符合 POSIX Linux 登录用户名安全规范
    /// </summary>
    /// <param name="username">待检查用户名</param>
    /// <returns>合法返回 true, 否则返回 false</returns>
    public static bool IsValidLinuxUsername(string? username)
    {
        if (string.IsNullOrEmpty(username) || username.Length > 32)
        {
            return false;
        }

        var first = username[0];
        if (first is not (>= 'a' and <= 'z') and not '_')
        {
            return false;
        }

        for (var i = 1; i < username.Length; i++)
        {
            var ch = username[i];
            if (ch is not (>= 'a' and <= 'z') and not (>= '0' and <= '9') and not '_' and not '-')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 判断指定 UID 与登录 Shell 是否属于可交互登录账号
    /// </summary>
    /// <param name="uid">Linux 数字用户标识</param>
    /// <param name="shell">登录 Shell 路径</param>
    /// <returns>可交互登录返回 true, 否则返回 false</returns>
    public static bool IsLoginCapableAccount(int uid, string? shell)
    {
        if (uid == 0)
        {
            return true;
        }

        if (uid < 1000 || uid >= 65534 || string.IsNullOrWhiteSpace(shell))
        {
            return false;
        }

        var normalized = shell.Trim();
        return !normalized.EndsWith("nologin", StringComparison.OrdinalIgnoreCase)
            && !normalized.EndsWith("false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 读取并解析宿主机账户列表
    /// </summary>
    /// <param name="includeSystemAccounts">是否包含不可交互登录的系统服务账户</param>
    /// <returns>按 UID 升序排列的宿主机 Linux 用户数组</returns>
    public IReadOnlyList<HostLinuxUserRecord> ReadUsers(bool includeSystemAccounts = false)
    {
        if (!File.Exists(_passwdPath))
        {
            return [];
        }

        var (gidToName, userSupplementaryGroups) = ReadGroups();
        var shadowLocks = ReadShadowLockStates();
        var results = new List<HostLinuxUserRecord>();

        string[] passwdLines;
        try
        {
            passwdLines = File.ReadAllLines(_passwdPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        foreach (var rawLine in passwdLines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split(':');
            if (parts.Length < 7)
            {
                continue;
            }

            var username = parts[0].Trim();
            if (string.IsNullOrEmpty(username))
            {
                continue;
            }

            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var uid) || uid < 0)
            {
                continue;
            }

            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var gid) || gid < 0)
            {
                continue;
            }

            var passwdField = parts[1];
            var gecos = parts[4];
            var home = string.IsNullOrWhiteSpace(parts[5]) ? "/" : parts[5].Trim();
            var shell = parts[6].Trim();
            var loginCapable = IsLoginCapableAccount(uid, shell);
            if (!includeSystemAccounts && !loginCapable)
            {
                continue;
            }

            var primaryGroup = gidToName.TryGetValue(gid, out var resolvedGroup)
                ? resolvedGroup
                : gid.ToString(CultureInfo.InvariantCulture);

            var supplementaryGids = new List<int>();
            var supplementaryNames = new List<string>();
            if (userSupplementaryGroups.TryGetValue(username, out var memberGroups))
            {
                foreach (var (extraGid, extraName) in memberGroups.OrderBy(static g => g.Gid))
                {
                    if (extraGid == gid || supplementaryGids.Contains(extraGid))
                    {
                        continue;
                    }

                    supplementaryGids.Add(extraGid);
                    supplementaryNames.Add(extraName);
                }
            }

            var isLocked = shadowLocks.TryGetValue(username, out var shadowLocked)
                ? shadowLocked
                : passwdField.StartsWith('!') || passwdField.StartsWith('*');

            results.Add(new HostLinuxUserRecord(
                username,
                uid,
                gid,
                primaryGroup,
                supplementaryGids.ToArray(),
                supplementaryNames.ToArray(),
                gecos,
                home,
                shell,
                isLocked,
                loginCapable));
        }

        return results
            .OrderBy(static u => u.Uid)
            .ThenBy(static u => u.Username, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 按用户名精确查找宿主机 Linux 用户记录
    /// </summary>
    /// <param name="username">目标 Linux 用户名</param>
    /// <param name="includeSystemAccounts">是否允许匹配系统账号</param>
    /// <returns>匹配的用户记录或 null</returns>
    public HostLinuxUserRecord? FindByUsername(string username, bool includeSystemAccounts = true)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var trimmed = username.Trim();
        return ReadUsers(includeSystemAccounts)
            .FirstOrDefault(u => string.Equals(u.Username, trimmed, StringComparison.Ordinal));
    }

    /// <summary>
    /// 按数字 UID 查找宿主机 Linux 用户记录
    /// </summary>
    /// <param name="uid">目标 Linux UID</param>
    /// <param name="includeSystemAccounts">是否允许匹配系统账号</param>
    /// <returns>匹配的用户记录或 null</returns>
    public HostLinuxUserRecord? FindByUid(int uid, bool includeSystemAccounts = true)
    {
        if (uid < 0)
        {
            return null;
        }

        return ReadUsers(includeSystemAccounts).FirstOrDefault(u => u.Uid == uid);
    }

    /// <summary>
    /// 构建数字 UID 与 GID 到名称的轻量映射快照用于文件列表元数据填充
    /// </summary>
    /// <returns>包含 UID 到用户名和 GID 到组名的只读字典元组</returns>
    internal (IReadOnlyDictionary<int, string> UsersByUid, IReadOnlyDictionary<int, string> GroupsByGid) ReadIdentityMaps()
    {
        var users = new Dictionary<int, string>();
        if (File.Exists(_passwdPath))
        {
            try
            {
                foreach (var rawLine in File.ReadAllLines(_passwdPath))
                {
                    var line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == '#')
                    {
                        continue;
                    }

                    var parts = line.Split(':');
                    if (parts.Length >= 4
                        && !string.IsNullOrWhiteSpace(parts[0])
                        && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var uid))
                    {
                        users.TryAdd(uid, parts[0].Trim());
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        var (groups, _) = ReadGroups();
        return (users, groups);
    }

    /// <summary>
    /// 解析 group 文件建立 GID 到组名及用户附加组映射
    /// </summary>
    /// <returns>主组字典与用户附加组字典</returns>
    private (Dictionary<int, string> GidToName, Dictionary<string, List<(int Gid, string Name)>> UserGroups) ReadGroups()
    {
        var gidToName = new Dictionary<int, string>();
        var userGroups = new Dictionary<string, List<(int Gid, string Name)>>(StringComparer.Ordinal);
        if (!File.Exists(_groupPath))
        {
            return (gidToName, userGroups);
        }

        string[] lines;
        try
        {
            lines = File.ReadAllLines(_groupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (gidToName, userGroups);
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split(':');
            if (parts.Length < 4)
            {
                continue;
            }

            var groupName = parts[0].Trim();
            if (string.IsNullOrEmpty(groupName))
            {
                continue;
            }

            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var gid) || gid < 0)
            {
                continue;
            }

            gidToName[gid] = groupName;
            if (string.IsNullOrWhiteSpace(parts[3]))
            {
                continue;
            }

            foreach (var rawMember in parts[3].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!userGroups.TryGetValue(rawMember, out var list))
                {
                    list = [];
                    userGroups[rawMember] = list;
                }

                list.Add((gid, groupName));
            }
        }

        return (gidToName, userGroups);
    }

    /// <summary>
    /// 解析 shadow 文件读取账户密码锁定状态
    /// </summary>
    /// <returns>用户名到是否锁定的映射</returns>
    private Dictionary<string, bool> ReadShadowLockStates()
    {
        var states = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(_shadowPath) || !File.Exists(_shadowPath))
        {
            return states;
        }

        string[] lines;
        try
        {
            lines = File.ReadAllLines(_shadowPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return states;
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split(':');
            if (parts.Length < 2)
            {
                continue;
            }

            var username = parts[0].Trim();
            var hash = parts[1];
            if (!string.IsNullOrEmpty(username))
            {
                states[username] = hash.StartsWith('!') || hash.StartsWith('*');
            }
        }

        return states;
    }
}

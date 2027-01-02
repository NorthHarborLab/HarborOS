namespace MistyBerry.HostBridge;

/// <summary>
/// 描述为受控瞬态隔离服务单元预备专属 IPC 桥接目录的宿主机请求载荷
/// </summary>
/// <param name="AppId">拥有该隔离单元的已验证应用标识</param>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="OwnerUid">宿主机侧应用后端进程有效 Linux UID, 用于授予桥接目录访问权限</param>
public sealed record HostIsolatedUnitPrepareBridgePayload(
    string AppId,
    string UnitId,
    uint OwnerUid);

/// <summary>
/// 描述宿主机瞬态隔离服务单元专属 IPC 桥接目录的准备结果
/// </summary>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="BridgeHostPath">宿主机上分配的专属桥接目录绝对路径</param>
/// <param name="SandboxMountPath">隔离单元挂载命名空间内的读写桥接挂载点</param>
/// <param name="ReadOnlyMountPath">隔离单元挂载命名空间内的可选只读资源挂载点</param>
public sealed record HostIsolatedUnitBridgeResult(
    string UnitId,
    string BridgeHostPath,
    string SandboxMountPath,
    string ReadOnlyMountPath);

/// <summary>
/// 描述通过 systemd-run 启动瞬态隔离服务单元的完整安全边界与资源配额规格
/// </summary>
/// <param name="AppId">拥有该隔离单元的已验证应用标识</param>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="OwnerUid">宿主机侧应用后端进程有效 Linux UID</param>
/// <param name="Executable">隔离命名空间内待启动的可执行文件绝对路径</param>
/// <param name="Arguments">传递给目标可执行文件的命令行参数数组</param>
/// <param name="BridgeSubdir">可选绑定到 /sandbox 的桥接子目录相对路径, 为空时绑定整个桥接目录</param>
/// <param name="ReadOnlyBindSource">可选经内核核验后只读绑定到 /sandbox-ro 的宿主机目录绝对路径</param>
/// <param name="Environment">可选注入隔离单元的白名单安全环境变量键值表</param>
/// <param name="PrivateNetwork">是否启用 PrivateNetwork=yes 建立仅含私有回环接口的断网命名空间</param>
/// <param name="AllowInnerUserNamespaceSandbox">是否省略 NoNewPrivileges=yes 以允许内层进程建立原生用户命名空间沙箱</param>
/// <param name="PrivateShmSizeMb">私有无执行权限 /dev/shm 内存文件系统配额兆字节数</param>
/// <param name="MemoryHighMb">cgroup v2 MemoryHigh 内存节流水位兆字节数</param>
/// <param name="MemoryMaxMb">cgroup v2 MemoryMax 内存硬上限兆字节数</param>
/// <param name="CpuQuotaPercent">cgroup v2 CPUQuota 处理器时间百分比上限</param>
/// <param name="TasksMax">cgroup v2 TasksMax 进程与线程总数硬上限</param>
public sealed record HostIsolatedUnitStartPayload(
    string AppId,
    string UnitId,
    uint OwnerUid,
    string Executable,
    string[] Arguments,
    string? BridgeSubdir = null,
    string? ReadOnlyBindSource = null,
    Dictionary<string, string>? Environment = null,
    bool PrivateNetwork = true,
    bool AllowInnerUserNamespaceSandbox = true,
    int PrivateShmSizeMb = 256,
    int MemoryHighMb = 640,
    int MemoryMaxMb = 896,
    int CpuQuotaPercent = 150,
    int TasksMax = 256);

/// <summary>
/// 描述宿主机瞬态隔离服务单元启动完成后的运行元数据响应
/// </summary>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="SystemdUnitName">已创建的 systemd 瞬态服务单元完整名称</param>
/// <param name="BridgeHostPath">宿主机侧专属 IPC 桥接目录绝对路径</param>
/// <param name="SandboxMountPath">隔离单元内的读写桥接挂载点路径</param>
/// <param name="ReadOnlyMountPath">隔离单元内的只读资源挂载点路径</param>
/// <param name="Status">隔离单元当前规范化状态标识</param>
public sealed record HostIsolatedUnitStartResult(
    string UnitId,
    string SystemdUnitName,
    string BridgeHostPath,
    string SandboxMountPath,
    string ReadOnlyMountPath,
    string Status);

/// <summary>
/// 描述原子停止指定瞬态隔离服务单元并可选销毁桥接目录的请求载荷
/// </summary>
/// <param name="AppId">拥有该隔离单元的已验证应用标识</param>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="CleanupBridge">停止单元控制组后是否一并递归删除宿主机桥接目录</param>
/// <param name="OwnerUid">宿主机侧应用后端进程有效 Linux UID, 保留桥接目录时用于归还产物读取权限</param>
public sealed record HostIsolatedUnitStopPayload(
    string AppId,
    string UnitId,
    bool CleanupBridge,
    uint OwnerUid = 0);

/// <summary>
/// 描述查询指定瞬态隔离服务单元运行状态的请求载荷
/// </summary>
/// <param name="AppId">拥有该隔离单元的已验证应用标识</param>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
public sealed record HostIsolatedUnitStatusQuery(
    string AppId,
    string UnitId);

/// <summary>
/// 描述瞬态隔离服务单元当前存活与生命周期状态快照
/// </summary>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="Active">单元在 systemd 中是否仍处于运行或激活态</param>
/// <param name="Status">规范化状态值 (running, stopped 或 failed)</param>
public sealed record HostIsolatedUnitStatusResult(
    string UnitId,
    bool Active,
    string Status);

/// <summary>
/// 描述应用后端退出时按应用标识批量停止并清理全部残留瞬态隔离单元的请求载荷
/// </summary>
/// <param name="AppId">已停止的应用标识</param>
public sealed record HostIsolatedUnitCleanupAppPayload(
    string AppId);

/// <summary>
/// 描述按应用标识批量回收残留瞬态隔离单元与桥接目录的执行结果
/// </summary>
/// <param name="AppId">目标应用标识</param>
/// <param name="CleanedCount">已停止或清理的隔离单元与桥接目录数量</param>
public sealed record HostIsolatedUnitCleanupAppResult(
    string AppId,
    int CleanedCount);

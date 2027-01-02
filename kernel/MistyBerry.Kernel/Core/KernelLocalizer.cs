using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 按稳定错误码匹配中英文消息
/// </summary>
internal static class KernelLocalizer
{
    /// <summary>
    /// 按查询参数, 请求头权重与账号偏好解析界面语言
    /// </summary>
    /// <param name="context">请求上下文</param>
    /// <returns>支持的语言标识</returns>
    internal static string Locale(HttpContext context)
    {
        var language = context.Request.Query["locale"].ToString();
        if (language is "zh-CN" or "en-US")
        {
            return language;
        }

        var accept = context.Request.GetTypedHeaders().AcceptLanguage;
        if (accept is { Count: > 0 })
        {
            var best = accept
                .Where(item => item.Quality is null or > 0)
                .OrderByDescending(item => item.Quality ?? 1)
                .FirstOrDefault()?.Value.ToString();
            if (!string.IsNullOrWhiteSpace(best))
            {
                return best.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "zh-CN";
            }
        }

        if (context.Items["preferred_locale"] is string preferred && !string.IsNullOrWhiteSpace(preferred))
        {
            return preferred;
        }

        return "zh-CN";
    }

    /// <summary>
    /// 生成本地化错误结果
    /// </summary>
    /// <param name="context">请求上下文</param>
    /// <param name="status">状态码</param>
    /// <param name="code">错误码</param>
    /// <returns>错误响应</returns>
    internal static IResult Error(HttpContext context, int status, string code)
    {
        var (zh, en) = code switch
        {
            "auth_already_bootstrapped" => ("系统已初始化", "The system is already initialized."),
            "auth_invalid_credentials" => ("用户名或密码错误", "Invalid username or password."),
            "auth_account_disabled" => ("账号已停用", "This account is disabled."),
            "auth_session_required" => ("请先登录", "Please sign in first."),
            "auth_admin_required" => ("需要管理员权限", "Administrator privileges are required."),
            "mfa_totp_required" => ("请输入动态验证码", "Enter your authenticator code."),
            "mfa_totp_invalid" => ("动态验证码无效", "Invalid authenticator code."),
            "mfa_totp_enabled" => ("请先停用现有动态口令", "Disable the existing authenticator first."),
            "sudo_not_permitted" => ("此账号不允许提权", "This account cannot use sudo."),
            "sudo_elevation_required" => ("此特权操作需要先完成 Sudo 提权验证", "Sudo privilege elevation is required for this host action."),
            "host_bridge_unavailable" => ("宿主机特权守护进程未连接或不可用", "Host privilege daemon is offline or unreachable."),
            "host_command_failed" => ("宿主机命令执行失败", "Host command execution failed."),
            "path_forbidden" => ("路径越界或包含不允许的符号链接", "Path escapes workspace boundary or targets a symlink."),
            "file_too_large" => ("文件体积超出在线编辑或上传上限", "File size exceeds the online limit."),
            "protected_pid" => ("核心系统进程受保护，禁止发送终止信号", "Protected OS process cannot be signaled."),
            "preview_upstream_unreachable" => ("本地开发预览目标端口未监听或连接失败", "Local preview target port is not listening or unreachable."),
            "terminal_ticket_invalid" => ("终端会话票据无效或已过期", "Terminal stream ticket is invalid or expired."),
            "firewall_no_pending_change" => ("当前没有待确认或可回滚的防火墙变更事务", "There is no pending firewall transaction to confirm or roll back."),
            "backup_verification_failed" => ("备份归档校验或口令解密失败", "Backup archive integrity check or passphrase decryption failed."),
            "disk_operation_rejected" => ("磁盘存储变更校验未通过或目标设备繁忙", "Disk storage operation rejected by safety preflight or device lock."),
            "mbpkg_untrusted_publisher" => ("软件包发布者公钥未受信任，请先在软件中心核验并信任该发布者", "Package publisher key is untrusted. Trust the publisher public key first."),
            "package_source_failed" => ("软件源不可用或索引无效", "Package source unavailable or index invalid."),
            "mbpkg_invalid_package" => ("软件包签名、文件摘要或清单结构校验失败", "Package signature, file digest, or manifest verification failed."),
            "mbpkg_system_id_reserved" => ("软件包 ID 与系统内置工具标识冲突", "Package ID conflicts with a reserved T0 system utility."),
            "system_package_uninstall_forbidden" => ("系统基础软件包受操作系统保护，不可卸载", "Base system packages are protected by the OS and cannot be uninstalled."),
            "system_package_downgrade_forbidden" => ("系统基础软件包版本不得低于系统出厂基线版本", "Base system package version cannot be lower than the OS factory baseline version."),
            "system_package_core_required" => ("核心桌面基础组件不可停用", "Core desktop base components cannot be disabled."),
            "mbpkg_apt_dependency_unsatisfied" => ("软件包依赖的宿主机系统 APT 包缺失或版本不满足要求，且自动 APT 安装未启用或执行失败", "Required host APT dependencies or minimum versions are unsatisfied and automatic APT installation did not complete."),
            "app_disabled" => ("该软件当前已被管理员停用", "This application is currently disabled."),
            "app_backend_unavailable" => ("软件后端服务未能按需唤醒或无响应", "Application backend failed to wake up or did not respond."),
            "service_not_found" => ("目标软件服务不存在或未启用", "Target application service was not found or is disabled."),
            "publisher_builtin_protected" => ("系统内置开发者签名公钥受保护，不可删除", "Built-in local publisher key is protected and cannot be deleted."),
            "user_duplicate_username" => ("用户名已存在", "This username is already taken."),
            "user_last_admin_protected" => ("必须保留至少一名活跃管理员", "At least one active administrator is required."),
            "app_access_denied" => ("无权访问此软件", "Access to this application is denied."),
            "duplicate_key" => ("名称已存在", "This name already exists."),
            "ai_upstream_failed" => ("模型服务调用失败", "The model service request failed."),
            "not_found" => ("未找到请求的资源", "The requested resource was not found."),
            "policy_revision_conflict" => ("清理策略已被其他会话更新，请刷新后重试", "Cleanup policy was updated by another session. Reload and try again."),
            "preview_ticket_invalid" => ("开发预览票据无效或已过期", "The preview ticket is invalid or expired."),
            "decryption_failed" => ("无法解密数据", "Unable to decrypt data."),
            _ => ("请求参数无效", "Invalid request parameters.")
        };
        return Results.Json(new KernelErrorResponse(code, Locale(context) == "en-US" ? en : zh),
            KernelJsonContext.Default.KernelErrorResponse, statusCode: status);
    }
}

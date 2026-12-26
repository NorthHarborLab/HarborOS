export interface SecretErrorView {
  clearSensitive: boolean;
  message: string;
}

export function secretErrorView(caught: unknown): SecretErrorView {
  const item = caught as { status?: number; code?: string; message?: string };
  if (item.code === "usb_key_required")
    return {
      clearSensitive: false,
      message: "请插入并解锁已绑定的随身 U 盘加密设备（不会降级到密码）。",
    };
  if (item.code === "usb_key_mismatch")
    return {
      clearSensitive: true,
      message: "当前随身 U 盘与账号绑定设备不匹配或指纹校验失败。",
    };
  if (item.code === "usb_key_not_bound")
    return {
      clearSensitive: false,
      message: "请先绑定随身 U 盘加密设备后再执行此操作。",
    };
  if (item.code === "vault_tpm_unavailable")
    return {
      clearSensitive: true,
      message: "TPM 无法解封密钥，请检查设备和运行账号的读写权限后刷新。",
    };
  if (item.code === "vault_owner_required")
    return { clearSensitive: true, message: "请先为当前账号绑定 Linux 用户。" };
  if (item.code === "folder_not_empty")
    return { clearSensitive: false, message: "请先移除子文件夹和密钥。" };
  if (item.code === "vault_protection_changed")
    return { clearSensitive: true, message: "保护状态已变化，请刷新后重试。" };
  if (item.code === "vault_locked" || item.code === "vault_password_invalid")
    return { clearSensitive: false, message: item.message || "请检查主密码或恢复包密码。" };
  if (item.code === "folder_exists")
    return { clearSensitive: false, message: "同名文件夹已存在。" };
  if (item.code === "ssh_ca_disabled" || item.code === "ssh_ca_not_activated")
    return { clearSensitive: true, message: "当前环境的 SSH CA 尚未启用或激活。" };
  if (item.code === "step_up_approval_disabled")
    return { clearSensitive: true, message: "当前系统尚未启用终端审批。" };
  if (item.status === 503 && item.code === "audit_persistence_failed")
    return {
      clearSensitive: false,
      message: "审计提交失败，远端结果不确定；请刷新并重新查看后核对，系统不会自动重试。",
    };
  if (item.status === 409 && item.code === "mfa_unavailable")
    return {
      clearSensitive: true,
      message: "当前账号没有可用的 MFA，请先在个人中心完成绑定或恢复 MFA。",
    };
  if (item.status === 409)
    return { clearSensitive: false, message: "密钥版本已变化，请保留当前草稿并刷新核对后重试。" };
  if (item.status === 428) return { clearSensitive: false, message: "需要本次 MFA 验证。" };
  if (item.status === 401 && item.code === "invalid-credentials")
    return { clearSensitive: false, message: "动态验证码无效或已使用，请输入新的验证码。" };
  if (item.status === 401) return { clearSensitive: true, message: "会话已失效，请重新登录。" };
  if (item.status === 403) return { clearSensitive: true, message: "权限不足或权限已撤销。" };
  return { clearSensitive: false, message: item.message || "操作失败" };
}

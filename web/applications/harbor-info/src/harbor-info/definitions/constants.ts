import type { SecurityBooleanField, SecurityNumericField } from "./types";

interface NumericField {
  description?: string;
  key: SecurityNumericField;
  label: string;
  max: number;
  min: number;
  suffix: string;
}

const numericFields: NumericField[] = [
  { key: "passwordMinLength", label: "密码最小长度", min: 1, max: 128, suffix: "个字符" },
  { key: "passwordMaxLength", label: "密码最大长度", min: 1, max: 128, suffix: "个字符" },
  {
    key: "loginFailureWindowMinutes",
    label: "登录失败统计窗口",
    min: 1,
    max: 1440,
    suffix: "分钟",
  },
  { key: "loginFailureLimit", label: "账号失败次数上限", min: 1, max: 10000, suffix: "次" },
  { key: "loginLockMinutes", label: "登录锁定时长", min: 1, max: 10080, suffix: "分钟" },
  { key: "sourceFailureLimit", label: "来源失败次数上限", min: 1, max: 100000, suffix: "次" },
  { key: "sessionDurationHours", label: "新会话有效期", min: 1, max: 8760, suffix: "小时" },
  { key: "trustedDeviceDays", label: "新设备信任期", min: 1, max: 3650, suffix: "天" },
  {
    key: "sudoElevationTtlMinutes",
    label: "Sudo 提权有效期",
    min: 1,
    max: 120,
    suffix: "分钟",
    description: "通过 Linux 密码二次验证后，当前会话保持 Sudo 管理员提权的有效时长（1-120 分钟）",
  },
  {
    key: "cibaChallengeTtlSeconds",
    label: "CIBA 确认挑战有效期",
    min: 30,
    max: 600,
    suffix: "秒",
  },
];

export const securityFields = numericFields.map((field) => ({
  ...field,
  rules: { required: true, min: field.min, max: field.max, step: 1 },
}));

export const securityBooleanFields: Array<{
  description: string;
  key: SecurityBooleanField;
  label: string;
}> = [
  {
    key: "allowRootLogin",
    label: "允许 root 账号直接登录",
    description:
      "默认禁止 UID 0 (root) 直接登录工作台；建议保持关闭，通过普通管理员账号配合 Sudo 提权运维",
  },
  {
    key: "requireMfaForSudo",
    label: "Sudo 提权强制二次验证",
    description: "开启后，已绑定 TOTP 的账号在执行 Sudo 提权时必须同时校验 6 位动态验证码",
  },
  {
    key: "webPasswordlessEnabled",
    label: "Web 无密码登录开关",
    description: "开启后登录页提供跨端数字确认与 Passkey 入口",
  },
  {
    key: "cibaLoginEnabled",
    label: "CIBA 跨端确认登录",
    description: "允许由移动端或终端硬件密钥确认 4 位数字码登录",
  },
  {
    key: "passkeyLoginEnabled",
    label: "Passkey 通行密钥登录",
    description: "允许浏览器 WebAuthn FIDO2 无密码认证",
  },
  {
    key: "passwordLoginEnabled",
    label: "保留传统口令加 TOTP 登录",
    description: "关闭后全局禁止通过口令与 TOTP 登入桌面",
  },
  {
    key: "requirePasswordlessForAdmins",
    label: "管理员强制无密码认证",
    description: "高权限管理员账号仅可通过硬件无密码通道认证",
  },
  {
    key: "stepUpApprovalEnabled",
    label: "高危操作 Step-Up 审批",
    description: "敏感运维动作必须经参数绑定硬件签名及 L3 双签",
  },
];

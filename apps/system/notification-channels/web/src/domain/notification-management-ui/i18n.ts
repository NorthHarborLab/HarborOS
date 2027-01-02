import { createTranslator, desktopLocale } from "@mistyberry/desktop-sdk";

export { desktopLocale };

export const t = createTranslator({
  appName: {
    "zh-CN": "通知配置",
    "en-US": "Notification Channels",
  },
  navAriaLabel: {
    "zh-CN": "通知配置分区",
    "en-US": "Notification channels navigation",
  },
  tabChannels: {
    "zh-CN": "发送渠道",
    "en-US": "Channels",
  },
  tabPolicies: {
    "zh-CN": "级别投递策略",
    "en-US": "Routing Policies",
  },
  connectingDesktop: {
    "zh-CN": "正在连接桌面…",
    "en-US": "Connecting to desktop…",
  },
  noReadPermissionTitle: {
    "zh-CN": "无法访问通知配置",
    "en-US": "Access Restricted",
  },
  noReadPermissionDesc: {
    "zh-CN": "没有查看通知配置的权限",
    "en-US": "You do not have permission to view notification channels.",
  },
  channelsToolbarSubtitle: {
    "zh-CN": "桌面站内信（inbox）为系统内置默认开启，无需配置外部凭据",
    "en-US":
      "Desktop inbox notifications are built-in and enabled by default without external credentials.",
  },
  policiesToolbarSubtitle: {
    "zh-CN": "未指定接收人时，系统按通知级别分配目标用户，再根据个人通知策略投递",
    "en-US":
      "When recipients are omitted, notifications route to target users by level and personal preferences.",
  },
  loadingChannelConfig: {
    "zh-CN": "正在加载渠道配置…",
    "en-US": "Loading channel configuration…",
  },
  operationFailed: {
    "zh-CN": "操作失败，请重试",
    "en-US": "Operation failed. Please try again.",
  },
  conflictSuffix: {
    "zh-CN": "{message}。请关闭弹窗，刷新后重试",
    "en-US": "{message}. Please close the dialog, refresh, and try again.",
  },
  save: {
    "zh-CN": "保存",
    "en-US": "Save",
  },
  saving: {
    "zh-CN": "处理中…",
    "en-US": "Saving…",
  },
  rowActions: {
    "zh-CN": "行操作",
    "en-US": "Row actions",
  },
  unavailable: {
    "zh-CN": "不可查看",
    "en-US": "Unavailable",
  },
  stateEnabled: {
    "zh-CN": "启用",
    "en-US": "Enabled",
  },
  stateDisabled: {
    "zh-CN": "停用",
    "en-US": "Disabled",
  },
  colActions: {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  colStatus: {
    "zh-CN": "启用状态",
    "en-US": "Status",
  },
  colUpdatedAt: {
    "zh-CN": "更新时间",
    "en-US": "Updated At",
  },
  colChannelName: {
    "zh-CN": "渠道名称",
    "en-US": "Channel Name",
  },
  colAdapter: {
    "zh-CN": "适配器",
    "en-US": "Adapter",
  },
  colSecretBinding: {
    "zh-CN": "密钥绑定",
    "en-US": "Secret Binding",
  },
  colSeverityLevel: {
    "zh-CN": "通知级别",
    "en-US": "Severity Level",
  },
  colLevelKey: {
    "zh-CN": "级别标识",
    "en-US": "Level Key",
  },
  colTargetUsers: {
    "zh-CN": "目标用户",
    "en-US": "Target Users",
  },
  secretBound: {
    "zh-CN": "已绑定",
    "en-US": "Bound",
  },
  secretUnbound: {
    "zh-CN": "未绑定",
    "en-US": "Unbound",
  },
  actionConfigure: {
    "zh-CN": "配置",
    "en-US": "Configure",
  },
  actionTest: {
    "zh-CN": "测试",
    "en-US": "Test",
  },
  channelSaved: {
    "zh-CN": "渠道配置已保存",
    "en-US": "Channel configuration saved",
  },
  editorTitleEmail: {
    "zh-CN": "配置邮件 (SMTP)",
    "en-US": "Configure Email (SMTP)",
  },
  editorTitleWebhook: {
    "zh-CN": "配置 Webhook 回调",
    "en-US": "Configure Webhook",
  },
  editorTitleTelegram: {
    "zh-CN": "配置 Telegram 机器人",
    "en-US": "Configure Telegram Bot",
  },
  fieldChannelName: {
    "zh-CN": "渠道名称",
    "en-US": "Channel Name",
  },
  fieldChannelStatus: {
    "zh-CN": "渠道状态",
    "en-US": "Channel Status",
  },
  enableChannelToggle: {
    "zh-CN": "启用该发送渠道",
    "en-US": "Enable this delivery channel",
  },
  fieldSmtpHost: {
    "zh-CN": "SMTP 主机",
    "en-US": "SMTP Host",
  },
  fieldPort: {
    "zh-CN": "端口",
    "en-US": "Port",
  },
  fieldFromAddress: {
    "zh-CN": "发件地址",
    "en-US": "From Address",
  },
  fieldFromName: {
    "zh-CN": "发件名称",
    "en-US": "From Name",
  },
  fieldSmtpUsername: {
    "zh-CN": "SMTP 用户名",
    "en-US": "SMTP Username",
  },
  fieldTransportEncryption: {
    "zh-CN": "传输加密",
    "en-US": "Transport Encryption",
  },
  enableTlsToggle: {
    "zh-CN": "启用 TLS 加密",
    "en-US": "Enable TLS encryption",
  },
  fieldWebhookUrl: {
    "zh-CN": "Webhook 地址",
    "en-US": "Webhook URL",
  },
  fieldTimeoutSeconds: {
    "zh-CN": "请求超时（秒）",
    "en-US": "Request Timeout (s)",
  },
  fieldSecretReference: {
    "zh-CN": "密钥库引用",
    "en-US": "Vault Secret Reference",
  },
  secretNone: {
    "zh-CN": "不绑定",
    "en-US": "None",
  },
  secretHintEmail: {
    "zh-CN": "使用 SMTP 用户名时，请选择包含密码的密钥记录。",
    "en-US": "Select a vault secret containing the SMTP password when a username is specified.",
  },
  secretHintWebhook: {
    "zh-CN": "可选：选择用于签名或鉴权请求头的密钥记录。",
    "en-US": "Optional: select a vault secret used for signing or authentication headers.",
  },
  secretHintTelegram: {
    "zh-CN": "启用前请选择包含 Bot Token 的密钥记录。",
    "en-US": "Select a vault secret containing the Bot Token before enabling.",
  },
  secretHintEmpty: {
    "zh-CN": "暂无可用引用，请检查密钥库记录和目录查看权限。",
    "en-US": "No secret references available. Check vault records and read permissions.",
  },
  testDialogTitle: {
    "zh-CN": "测试渠道 · {name}",
    "en-US": "Test Channel · {name}",
  },
  validateConfig: {
    "zh-CN": "校验配置",
    "en-US": "Validate Config",
  },
  sendTestMessage: {
    "zh-CN": "发送测试消息",
    "en-US": "Send Test Message",
  },
  fieldRecipientEmail: {
    "zh-CN": "收件邮箱",
    "en-US": "Recipient Email",
  },
  fieldWebhookTarget: {
    "zh-CN": "Webhook 测试目标",
    "en-US": "Webhook Test URL",
  },
  fieldTelegramChatId: {
    "zh-CN": "Telegram Chat ID",
    "en-US": "Telegram Chat ID",
  },
  fieldTestMode: {
    "zh-CN": "测试模式",
    "en-US": "Test Mode",
  },
  dryRunToggle: {
    "zh-CN": "仅校验配置（干跑）",
    "en-US": "Validate configuration only (dry run)",
  },
  liveTestHint: {
    "zh-CN": "将向上述目标实际发送一条测试消息。",
    "en-US": "A live test message will be sent to the target above.",
  },
  channelTestFailed: {
    "zh-CN": "渠道测试失败",
    "en-US": "Channel test failed",
  },
  channelDryRunPassed: {
    "zh-CN": "渠道校验通过，未发送消息",
    "en-US": "Configuration validated (dry run)",
  },
  channelTestSent: {
    "zh-CN": "测试消息已发送",
    "en-US": "Test message sent",
  },
  errNoFullChannelAccess: {
    "zh-CN": "没有查看或编辑完整渠道配置的权限",
    "en-US": "Insufficient permission to view or edit full channel settings",
  },
  errInvalidChannelSettings: {
    "zh-CN": "渠道设置格式无效",
    "en-US": "Invalid channel settings format",
  },
  errChannelNameLength: {
    "zh-CN": "请填写不超过 100 字的渠道名称",
    "en-US": "Channel name is required and must be at most 100 characters",
  },
  errInvalidSecretSelection: {
    "zh-CN": "请选择有效的密钥库引用",
    "en-US": "Please select a valid vault secret reference",
  },
  errEmailHostAndFromRequired: {
    "zh-CN": "启用邮件前请填写 SMTP 主机和发件地址",
    "en-US": "SMTP host and sender address are required before enabling email",
  },
  errInvalidFromAddress: {
    "zh-CN": "发件地址格式无效",
    "en-US": "Invalid sender email address",
  },
  errInvalidSmtpPort: {
    "zh-CN": "SMTP 端口应为 1 至 65535 的整数",
    "en-US": "SMTP port must be an integer between 1 and 65535",
  },
  errEmailFieldMaxLength: {
    "zh-CN": "邮件设置每项最多 500 字",
    "en-US": "Each email setting field must be at most 500 characters",
  },
  errInvalidTimeout: {
    "zh-CN": "超时应为 2 至 60 秒的整数",
    "en-US": "Timeout must be an integer between 2 and 60 seconds",
  },
  errWebhookUrlRequired: {
    "zh-CN": "启用 Webhook 前请填写回调地址",
    "en-US": "Webhook URL is required before enabling webhook",
  },
  errInvalidWebhookUrl: {
    "zh-CN": "Webhook 地址必须以 http:// 或 https:// 开头",
    "en-US": "Webhook URL must start with http:// or https://",
  },
  errUnsupportedChannel: {
    "zh-CN": "不支持的渠道",
    "en-US": "Unsupported channel",
  },
  errSecretRequiredForChannel: {
    "zh-CN": "请为此渠道选择密钥库引用",
    "en-US": "Please select a vault secret reference for this channel",
  },
  errInvalidTestEmail: {
    "zh-CN": "请填写有效的收件邮箱",
    "en-US": "Please enter a valid recipient email address",
  },
  errInvalidTestTelegram: {
    "zh-CN": "请填写不超过 64 字的 Telegram 会话标识",
    "en-US": "Please enter a Telegram chat ID of at most 64 characters",
  },
  errInvalidTestWebhook: {
    "zh-CN": "请填写有效的 http:// 或 https:// 目标地址",
    "en-US": "Please enter a valid http:// or https:// target URL",
  },
  errSecretRefLength: {
    "zh-CN": "密钥引用长度无效",
    "en-US": "Invalid secret reference length",
  },
  errSecretRecordPath: {
    "zh-CN": "密钥记录路径无效",
    "en-US": "Invalid secret record path",
  },
  errSecretRecordOrKey: {
    "zh-CN": "密钥记录或 key 无效",
    "en-US": "Invalid secret record or key",
  },
  invalidSecretRecordRef: {
    "zh-CN": "无效密钥记录引用",
    "en-US": "Invalid secret record reference",
  },
  invalidSecretRef: {
    "zh-CN": "无效密钥引用",
    "en-US": "Invalid secret reference",
  },
  unconfigured: {
    "zh-CN": "未配置",
    "en-US": "Not configured",
  },
  actionAssignTargets: {
    "zh-CN": "分配目标",
    "en-US": "Assign Targets",
  },
  policySaved: {
    "zh-CN": "目标用户分配已保存",
    "en-US": "Target user assignment saved",
  },
  assignDialogTitle: {
    "zh-CN": "分配目标 · {name}",
    "en-US": "Assign Targets · {name}",
  },
  fieldPolicyStatus: {
    "zh-CN": "策略状态",
    "en-US": "Policy Status",
  },
  enablePolicyToggle: {
    "zh-CN": "启用此级别默认分配",
    "en-US": "Enable default routing for this level",
  },
  fieldSearchUsers: {
    "zh-CN": "搜索活跃用户",
    "en-US": "Search Active Users",
  },
  searchUsersPlaceholder: {
    "zh-CN": "显示名称、用户名或账号 ID",
    "en-US": "Display name, username, or account ID",
  },
  selectedUsersCount: {
    "zh-CN": "已选择 {count} 人",
    "en-US": "{count} selected",
  },
  policyDisableHint: {
    "zh-CN": "关闭策略或清空分配后，此级别不再自动分配接收人。",
    "en-US": "Disabling this policy or clearing targets stops automatic recipient assignment.",
  },
  inactiveAccount: {
    "zh-CN": "已失效 · {id}",
    "en-US": "Inactive · {id}",
  },
  emailReady: {
    "zh-CN": "邮箱就绪",
    "en-US": "Email ready",
  },
  emailMissing: {
    "zh-CN": "邮箱未填写",
    "en-US": "No email",
  },
  telegramWithLabel: {
    "zh-CN": "Telegram · {label}",
    "en-US": "Telegram · {label}",
  },
  telegramBound: {
    "zh-CN": "Telegram 已绑定",
    "en-US": "Telegram bound",
  },
  telegramUnbound: {
    "zh-CN": "Telegram 未绑定",
    "en-US": "Telegram unbound",
  },
  noMatchingUsers: {
    "zh-CN": "没有匹配的活跃用户",
    "en-US": "No matching active users",
  },
  errUncheckInactive: {
    "zh-CN": "请取消勾选已失效的账号后保存",
    "en-US": "Uncheck inactive accounts before saving",
  },
  errMaxTargets: {
    "zh-CN": "每级最多分配 1000 个目标用户",
    "en-US": "At most 1,000 target users can be assigned per level",
  },
  unassigned: {
    "zh-CN": "未分配",
    "en-US": "Unassigned",
  },
  assignedSummary: {
    "zh-CN": "{count} 人 · {names}",
    "en-US": "{count} assigned · {names}",
  },
});

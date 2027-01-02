import { createTranslator } from "@mistyberry/desktop-sdk";

export const userManagementMessages = {
  // API & errors
  conflictPrefix: {
    "zh-CN": "数据已发生变化：{msg}",
    "en-US": "Data has changed: {msg}",
  },
  operationFailedFallback: {
    "zh-CN": "操作未完成，请稍后重试",
    "en-US": "Operation could not be completed. Please try again.",
  },
  recordUserMismatch: {
    "zh-CN": "记录与所选用户不匹配",
    "en-US": "Record does not match the selected user",
  },
  revokeResultMismatch: {
    "zh-CN": "撤销结果与所选记录不一致",
    "en-US": "Revocation response does not match the selected record",
  },
  paginationEndedEarly: {
    "zh-CN": "选择项分页提前结束，无法读取完整数据",
    "en-US": "Lookup pagination ended unexpectedly before reading all items",
  },
  permissionsChangedRefresh: {
    "zh-CN": "用户权限已变更，请刷新用户目录",
    "en-US": "User permissions changed; please refresh the user directory",
  },
  readPermissionRevoked: {
    "zh-CN": "用户读取权限已收回",
    "en-US": "User view permission has been revoked",
  },
  noReadPermission: {
    "zh-CN": "没有用户读取权限",
    "en-US": "No permission to view users",
  },
  userCreated: {
    "zh-CN": "用户已创建",
    "en-US": "User created",
  },
  userUpdated: {
    "zh-CN": "用户资料已更新",
    "en-US": "User profile updated",
  },
  userEnabled: {
    "zh-CN": "用户已启用",
    "en-US": "User enabled",
  },
  userDisabled: {
    "zh-CN": "用户已停用",
    "en-US": "User disabled",
  },
  sensitiveCompleted: {
    "zh-CN": "安全操作已完成",
    "en-US": "Security operation completed",
  },
  linuxUsersSynced: {
    "zh-CN": "已同步宿主机用户：共 {synced} 个，新增 {created} 个，更新 {updated} 个",
    "en-US": "Synced host Linux users: {synced} total, {created} created, {updated} updated",
  },
  loadingDirectory: {
    "zh-CN": "正在加载用户目录…",
    "en-US": "Loading user directory…",
  },
  // Formatters
  noViewPermission: {
    "zh-CN": "无查看权限",
    "en-US": "No view permission",
  },
  neverLoggedIn: {
    "zh-CN": "尚未登录",
    "en-US": "Never signed in",
  },
  userFallback: {
    "zh-CN": "用户",
    "en-US": "User",
  },
  singleSessionPolicy: {
    "zh-CN": "单会话限制（仅保留 1 个活动会话）",
    "en-US": "Single session only (1 active session)",
  },
  multiSessionLimitHidden: {
    "zh-CN": "允许多个会话 · 并发上限无查看权限",
    "en-US": "Multiple sessions · concurrency limit hidden",
  },
  multiSessionMax: {
    "zh-CN": "允许多个会话 · 最大并发 {max} 个",
    "en-US": "Multiple sessions · up to {max} concurrent",
  },
  unassigned: {
    "zh-CN": "未分配",
    "en-US": "Unassigned",
  },
  assignedHiddenNames: {
    "zh-CN": "已分配 {count} 个（名称无查看权限）",
    "en-US": "{count} assigned (names hidden)",
  },
  nameUnavailable: {
    "zh-CN": "名称不可用",
    "en-US": "Name unavailable",
  },
  // Toolbar & App
  filterKeywordLabel: {
    "zh-CN": "关键词",
    "en-US": "Keyword",
  },
  filterArchiveScopeLabel: {
    "zh-CN": "归档范围",
    "en-US": "Archive scope",
  },
  filterIncludeArchivedValue: {
    "zh-CN": "包含已归档",
    "en-US": "Include archived",
  },
  searchUsersAria: {
    "zh-CN": "搜索用户",
    "en-US": "Search users",
  },
  searchUsersPlaceholder: {
    "zh-CN": "用户名、显示名称或手机号",
    "en-US": "Username, display name or phone",
  },
  queryUsersAria: {
    "zh-CN": "查询用户",
    "en-US": "Query users",
  },
  showArchived: {
    "zh-CN": "显示已归档",
    "en-US": "Show archived",
  },
  advancedFilter: {
    "zh-CN": "高级筛选",
    "en-US": "Filters",
  },
  dataChangedRefreshHint: {
    "zh-CN": "数据已变化，请刷新",
    "en-US": "Data changed, please refresh",
  },
  refreshUsersAria: {
    "zh-CN": "刷新用户",
    "en-US": "Refresh users",
  },
  refresh: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  syncingLinux: {
    "zh-CN": "同步中…",
    "en-US": "Syncing…",
  },
  syncLinuxUsers: {
    "zh-CN": "同步宿主机用户",
    "en-US": "Sync Linux users",
  },
  createUser: {
    "zh-CN": "新建用户",
    "en-US": "New user",
  },
  noMatchingUsers: {
    "zh-CN": "未找到匹配的用户",
    "en-US": "No matching users found",
  },
  noUsers: {
    "zh-CN": "暂无用户",
    "en-US": "No users yet",
  },
  selectUserPrompt: {
    "zh-CN": "从左侧目录选择用户查看档案详情",
    "en-US": "Select a user from the directory to view profile details",
  },
  clearFilters: {
    "zh-CN": "清空筛选条件",
    "en-US": "Clear filters",
  },
  filterDialogTitle: {
    "zh-CN": "筛选用户",
    "en-US": "Filter Users",
  },
  backToDirectory: {
    "zh-CN": "返回用户目录",
    "en-US": "Back to directory",
  },
  // Directory pane
  userDirectoryTitle: {
    "zh-CN": "用户目录",
    "en-US": "Directory",
  },
  sortFieldAria: {
    "zh-CN": "排序字段",
    "en-US": "Sort field",
  },
  clearSort: {
    "zh-CN": "清空排序",
    "en-US": "Default sort",
  },
  switchToDesc: {
    "zh-CN": "切换为降序",
    "en-US": "Sort descending",
  },
  switchToAsc: {
    "zh-CN": "切换为升序",
    "en-US": "Sort ascending",
  },
  userListAria: {
    "zh-CN": "用户列表",
    "en-US": "User list",
  },
  superAdminShort: {
    "zh-CN": "超管",
    "en-US": "Admin",
  },
  totalPeople: {
    "zh-CN": "共 {total} 人",
    "en-US": "{total} users",
  },
  prevPage: {
    "zh-CN": "上一页",
    "en-US": "Previous page",
  },
  nextPage: {
    "zh-CN": "下一页",
    "en-US": "Next page",
  },
  // Detail pane
  userProfileAria: {
    "zh-CN": "用户档案",
    "en-US": "User profile",
  },
  superAdminFull: {
    "zh-CN": "超级管理员",
    "en-US": "Super Admin",
  },
  usernameHidden: {
    "zh-CN": "用户名无查看权限",
    "en-US": "Username hidden",
  },
  lastLoginPrefix: {
    "zh-CN": "上次登录 ",
    "en-US": "Last login ",
  },
  userActionsAria: {
    "zh-CN": "用户操作",
    "en-US": "User actions",
  },
  edit: {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  disable: {
    "zh-CN": "停用",
    "en-US": "Disable",
  },
  enable: {
    "zh-CN": "启用",
    "en-US": "Enable",
  },
  more: {
    "zh-CN": "更多",
    "en-US": "More",
  },
  moreActionsAria: {
    "zh-CN": "更多操作",
    "en-US": "More actions",
  },
  basicAndContactSection: {
    "zh-CN": "基本资料与联系方式",
    "en-US": "Profile & Contact",
  },
  fieldUsername: {
    "zh-CN": "用户名",
    "en-US": "Username",
  },
  fieldDisplayName: {
    "zh-CN": "显示名称",
    "en-US": "Display name",
  },
  fieldEmail: {
    "zh-CN": "邮箱",
    "en-US": "Email",
  },
  fieldPhone: {
    "zh-CN": "手机号",
    "en-US": "Phone",
  },
  fieldBirthday: {
    "zh-CN": "生日",
    "en-US": "Birthday",
  },
  hostLinuxSection: {
    "zh-CN": "宿主机 Linux 账号",
    "en-US": "Host Linux Account",
  },
  homeDirectoryLabel: {
    "zh-CN": "主目录",
    "en-US": "Home dir",
  },
  loginShellLabel: {
    "zh-CN": "登录 Shell",
    "en-US": "Login shell",
  },
  linuxGroupsLabel: {
    "zh-CN": "宿主机用户组",
    "en-US": "Linux groups",
  },
  appsAndAccessSection: {
    "zh-CN": "可用软件与访问控制",
    "en-US": "Allowed Apps & Access Control",
  },
  authorizedAppsLabel: {
    "zh-CN": "已授权软件",
    "en-US": "Allowed apps",
  },
  workbenchPrivilegesLabel: {
    "zh-CN": "工作台特权",
    "en-US": "Privileges",
  },
  enabledStatus: {
    "zh-CN": "已开启",
    "en-US": "Enabled",
  },
  disabledStatus: {
    "zh-CN": "未开启",
    "en-US": "Disabled",
  },
  sudoPrivilegeLabel: {
    "zh-CN": "Sudo 提权",
    "en-US": "Sudo",
  },
  allowedStatus: {
    "zh-CN": "允许",
    "en-US": "Allowed",
  },
  unauthorizedStatus: {
    "zh-CN": "未授权",
    "en-US": "Not granted",
  },
  concurrentSessionPolicyLabel: {
    "zh-CN": "并发会话策略",
    "en-US": "Session policy",
  },
  loginActivitySection: {
    "zh-CN": "登录活动与安全治理",
    "en-US": "Sign-in Activity & Governance",
  },
  lastLoginTimeLabel: {
    "zh-CN": "上次登录时间",
    "en-US": "Last sign-in",
  },
  lastLoginIpLabel: {
    "zh-CN": "上次登录 IP",
    "en-US": "Last IP",
  },
  viewUserSessions: {
    "zh-CN": "查看用户会话",
    "en-US": "User sessions",
  },
  viewTrustedDevices: {
    "zh-CN": "查看信任设备",
    "en-US": "Trusted devices",
  },
  // Row actions
  actionSessions: {
    "zh-CN": "用户会话",
    "en-US": "User sessions",
  },
  actionDevices: {
    "zh-CN": "信任设备",
    "en-US": "Trusted devices",
  },
  actionUnlock: {
    "zh-CN": "解锁",
    "en-US": "Unlock",
  },
  actionResetPassword: {
    "zh-CN": "重置密码",
    "en-US": "Reset password",
  },
  actionResetMfa: {
    "zh-CN": "重置 MFA",
    "en-US": "Reset MFA",
  },
  actionArchive: {
    "zh-CN": "归档",
    "en-US": "Archive",
  },
  // Editor modal
  editUserTitle: {
    "zh-CN": "编辑用户",
    "en-US": "Edit User",
  },
  save: {
    "zh-CN": "保存",
    "en-US": "Save",
  },
  close: {
    "zh-CN": "关闭",
    "en-US": "Close",
  },
  creatingAccountDesc: {
    "zh-CN": "MistyBerry 系统账号：通过 OS 级软件开关控制该账号允许访问的应用与 Sudo 提权权限。",
    "en-US":
      "MistyBerry system account: OS-level app switches control allowed apps and Sudo elevation.",
  },
  basicSectionTitle: {
    "zh-CN": "基本资料",
    "en-US": "Basic Information",
  },
  usernamePlaceholder: {
    "zh-CN": "例如 devops_01",
    "en-US": "e.g. devops_01",
  },
  usernamePosixError: {
    "zh-CN": "须符合 POSIX 规范：小写字母或下划线开头，仅含 a-z、0-9、_、-，最长 32 位",
    "en-US":
      "Must follow POSIX format: start with a-z or _, contain only a-z, 0-9, _, -, max 32 chars",
  },
  usernamePosixHint: {
    "zh-CN": "POSIX 宿主机账号名（^[a-z_][a-z0-9_-]{0,31}$），创建后不可更改",
    "en-US": "POSIX host account name (^[a-z_][a-z0-9_-]{0,31}$), immutable after creation",
  },
  displayNameCreatingPlaceholder: {
    "zh-CN": "未填写时使用用户名",
    "en-US": "Defaults to username if blank",
  },
  optionalTag: {
    "zh-CN": "选填",
    "en-US": "Optional",
  },
  phonePlaceholder: {
    "zh-CN": "请输入手机号，可含国际区号",
    "en-US": "Phone number (with optional + country code)",
  },
  phoneFormatError: {
    "zh-CN": "请输入 7 至 15 位数字，可使用 + 国际区号",
    "en-US": "Enter 7 to 15 digits with optional + country code",
  },
  emailPlaceholder: {
    "zh-CN": "请输入邮箱",
    "en-US": "Enter email address",
  },
  birthdayFutureError: {
    "zh-CN": "生日不能晚于今天",
    "en-US": "Birthday cannot be in the future",
  },
  hostAndPrivilegesSection: {
    "zh-CN": "宿主机账号与工作台特权",
    "en-US": "Host Account & Privileges",
  },
  loginShellHint: {
    "zh-CN": "对应宿主机 /etc/passwd 登录 Shell",
    "en-US": "Host /etc/passwd login shell",
  },
  homePlaceholderNamed: {
    "zh-CN": "留空默认 /home/{name}",
    "en-US": "Blank defaults to /home/{name}",
  },
  homePlaceholderDefault: {
    "zh-CN": "留空默认 /home/<用户名>",
    "en-US": "Blank defaults to /home/<username>",
  },
  homeDirFormatError: {
    "zh-CN": "主目录必须是以 / 开头的绝对路径（最长 512 字符）",
    "en-US": "Home directory must be an absolute path starting with / (max 512 chars)",
  },
  homeDirHint: {
    "zh-CN": "工作台本机文件默认起始路径（$HOME）",
    "en-US": "Default starting directory ($HOME) in Local Files",
  },
  setSuperAdminLabel: {
    "zh-CN": "设为超级管理员 (isSuperAdmin)",
    "en-US": "Grant Super Admin (isSuperAdmin)",
  },
  onlySuperAdminCanChange: {
    "zh-CN": "仅超级管理员可变更此权限",
    "en-US": "Only Super Admins can modify this privilege",
  },
  superAdminDesc: {
    "zh-CN": "拥有平台全部资源授权与最高安全策略管理权限",
    "en-US": "Full access to all apps, capabilities and security governance",
  },
  allowSudoCheckboxLabel: {
    "zh-CN": "允许 Sudo 提权 (allowSudo)",
    "en-US": "Allow Sudo Elevation (allowSudo)",
  },
  allowSudoDesc: {
    "zh-CN": "允许通过本人 Linux 密码二次验证开启短时 Sudo 提权运维",
    "en-US": "Allows temporary Sudo elevation after re-verifying Linux password",
  },
  appGrantsSectionTitle: {
    "zh-CN": "可用软件授权",
    "en-US": "App Access Grants",
  },
  allowedAppsLookupLabel: {
    "zh-CN": "允许使用的软件",
    "en-US": "Allowed apps",
  },
  accessControlSectionTitle: {
    "zh-CN": "访问控制",
    "en-US": "Session & Account Control",
  },
  maxConcurrentSessionsLabel: {
    "zh-CN": "最大并发会话数",
    "en-US": "Max concurrent sessions",
  },
  maxSessionsMultiHint: {
    "zh-CN": "降低上限会撤销超出数量的最旧会话",
    "en-US": "Lowering the limit revokes oldest excess sessions",
  },
  maxSessionsSingleHint: {
    "zh-CN": "关闭多会话时，仅保留一个活动会话",
    "en-US": "Only one active session is kept when multi-session is off",
  },
  allowMultipleSessionsLabel: {
    "zh-CN": "允许多个会话",
    "en-US": "Allow multiple sessions",
  },
  accountActiveLabel: {
    "zh-CN": "账号启用（同步 Linux 锁定状态）",
    "en-US": "Account active (syncs Linux lock state)",
  },
  loginRecordsSectionTitle: {
    "zh-CN": "登录记录",
    "en-US": "Sign-in History",
  },
  loginRecordsHint: {
    "zh-CN": "登录成功后由系统自动记录；密码重置将同步修改宿主机 Linux 登录密码",
    "en-US":
      "Recorded automatically on sign-in; password reset also updates the host Linux password",
  },
  // Lookup select
  selectPlaceholder: {
    "zh-CN": "请选择{label}",
    "en-US": "Select {label}",
  },
  searchLookupPlaceholder: {
    "zh-CN": "搜索{label}",
    "en-US": "Search {label}",
  },
  noMatchingOptions: {
    "zh-CN": "没有匹配项",
    "en-US": "No matches",
  },
  noAvailableOptions: {
    "zh-CN": "暂无可选项",
    "en-US": "No options available",
  },
  // Sensitive modal
  sensitiveArchiveTitle: {
    "zh-CN": "归档用户",
    "en-US": "Archive User",
  },
  sensitiveResetPwdTitle: {
    "zh-CN": "重置密码",
    "en-US": "Reset Password",
  },
  sensitiveResetMfaTitle: {
    "zh-CN": "重置 MFA",
    "en-US": "Reset MFA",
  },
  sensitiveUnlockTitle: {
    "zh-CN": "解锁用户",
    "en-US": "Unlock User",
  },
  sensitiveResetPwdDesc: {
    "zh-CN":
      "重置密码将同步更新该账号在宿主机 Linux 系统的真实登录密码，并使现有登录会话失效。该操作会写入安全审计，请记录真实原因和已经完成的身份核验。",
    "en-US":
      "Resetting the password updates the host Linux account password and invalidates active sessions. Record the reason and completed identity verification for audit.",
  },
  sensitiveGenericDesc: {
    "zh-CN": "该操作会写入安全审计，请记录真实原因和已经完成的身份核验。",
    "en-US":
      "This action is recorded in security audit logs. Provide the reason and verification notes.",
  },
  operationReasonLabel: {
    "zh-CN": "操作原因",
    "en-US": "Reason",
  },
  verificationNoteLabel: {
    "zh-CN": "核验说明",
    "en-US": "Verification note",
  },
  // Governance modals & columns
  govSessionsTitle: {
    "zh-CN": "用户会话",
    "en-US": "User Sessions",
  },
  govSessionNoun: {
    "zh-CN": "会话",
    "en-US": "session",
  },
  govDevicesTitle: {
    "zh-CN": "信任设备",
    "en-US": "Trusted Devices",
  },
  govDeviceNoun: {
    "zh-CN": "设备",
    "en-US": "device",
  },
  govFieldId: {
    "zh-CN": "记录 ID",
    "en-US": "Record ID",
  },
  govFieldAccountId: {
    "zh-CN": "用户 ID",
    "en-US": "Account ID",
  },
  govFieldDeviceName: {
    "zh-CN": "设备名称",
    "en-US": "Device name",
  },
  govFieldSourceIp: {
    "zh-CN": "来源 IP",
    "en-US": "Source IP",
  },
  govFieldStep: {
    "zh-CN": "认证阶段",
    "en-US": "Auth step",
  },
  govFieldUserAgent: {
    "zh-CN": "客户端",
    "en-US": "User agent",
  },
  govFieldCreatedAt: {
    "zh-CN": "建立时间",
    "en-US": "Created at",
  },
  govFieldExpiresAt: {
    "zh-CN": "到期时间",
    "en-US": "Expires at",
  },
  govFieldRevokedAt: {
    "zh-CN": "撤销时间",
    "en-US": "Revoked at",
  },
  govColActions: {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  viewDetails: {
    "zh-CN": "查看详情",
    "en-US": "Details",
  },
  revoke: {
    "zh-CN": "撤销",
    "en-US": "Revoke",
  },
  recordRevoked: {
    "zh-CN": "记录已撤销",
    "en-US": "Record revoked",
  },
  govDetailTitle: {
    "zh-CN": "{title}详情",
    "en-US": "{title} Details",
  },
  noVisibleFields: {
    "zh-CN": "暂无可查看的字段",
    "en-US": "No visible fields",
  },
  revokeModalTitle: {
    "zh-CN": "撤销{title}",
    "en-US": "Revoke {title}",
  },
  confirmRevokeBtn: {
    "zh-CN": "确认撤销",
    "en-US": "Confirm revoke",
  },
  confirmRevokePrompt: {
    "zh-CN": "确认撤销 {user} 的这条{noun}记录吗？",
    "en-US": "Revoke this {noun} record for {user}?",
  },
  revokeSessionHint: {
    "zh-CN": "该会话将失效，用户需要重新登录。",
    "en-US": "This session will be invalidated and the user will need to sign in again.",
  },
  revokeDeviceHint: {
    "zh-CN": "下次登录时，该设备需要重新验证身份。",
    "en-US": "The device will require re-verification on next sign-in.",
  },
} as const;

export const t = createTranslator(userManagementMessages);

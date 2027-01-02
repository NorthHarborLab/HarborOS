import { createTranslator, desktopLocale } from "@mistyberry/desktop-sdk";

export { desktopLocale };

export const t = createTranslator({
  "nav.ariaLabel": {
    "zh-CN": "密钥管理导航",
    "en-US": "Secret Vault navigation",
  },
  "nav.personal": {
    "zh-CN": "个人密钥",
    "en-US": "Personal Secrets",
  },
  "nav.service": {
    "zh-CN": "服务密钥",
    "en-US": "Service Secrets",
  },
  "nav.ssh": {
    "zh-CN": "SSH 证书访问",
    "en-US": "SSH Access",
  },
  "nav.protection": {
    "zh-CN": "安全与设备保护",
    "en-US": "Protection",
  },
  "loading.connecting": {
    "zh-CN": "正在加载密钥库状态…",
    "en-US": "Loading vault status…",
  },
  "empty.noPermissionTitle": {
    "zh-CN": "没有密钥管理查看权限",
    "en-US": "No permission to view Secret Vault",
  },
  "empty.noPermissionDesc": {
    "zh-CN": "请联系系统管理员为当前账号授予密钥管理访问与读取能力。",
    "en-US": "Contact an administrator to grant Secret Vault read permissions for this account.",
  },
  "protection.serviceTpm": {
    "zh-CN": "服务分区 · TPM 2.0",
    "en-US": "Service Scope · TPM 2.0",
  },
  "protection.serviceHost": {
    "zh-CN": "服务分区 · 宿主主密钥",
    "en-US": "Service Scope · Host Master Key",
  },
  "protection.tpm2": {
    "zh-CN": "TPM 2.0 硬件保护",
    "en-US": "TPM 2.0 Hardware Protection",
  },
  "protection.usbUnlocked": {
    "zh-CN": "随身 U 盘已解锁",
    "en-US": "Portable USB Key Unlocked",
  },
  "protection.usbUnlockedNamed": {
    "zh-CN": "随身 U 盘已解锁 · {label}",
    "en-US": "Portable USB Key Unlocked · {label}",
  },
  "protection.usbLocked": {
    "zh-CN": "随身 U 盘保护（待解锁）",
    "en-US": "Portable USB Key (Locked)",
  },
  "protection.usbLockedNamed": {
    "zh-CN": "随身 U 盘保护（待解锁） · {label}",
    "en-US": "Portable USB Key (Locked) · {label}",
  },
  "protection.password": {
    "zh-CN": "兜底主密码保护",
    "en-US": "Fallback Master Password",
  },
  "protection.pending": {
    "zh-CN": "待配置保护（推荐绑定随身 U 盘）",
    "en-US": "Protection Unconfigured (USB Key Recommended)",
  },
  "protection.unavailable": {
    "zh-CN": "保护设备不可用",
    "en-US": "Protection Device Unavailable",
  },
  "rail.serviceTpm": {
    "zh-CN": "服务 · TPM 2.0",
    "en-US": "Service · TPM 2.0",
  },
  "rail.serviceHost": {
    "zh-CN": "服务 · 宿主密钥",
    "en-US": "Service · Host Key",
  },
  "rail.tpmReady": {
    "zh-CN": "TPM 2.0 就绪",
    "en-US": "TPM 2.0 Ready",
  },
  "rail.usbUnlocked": {
    "zh-CN": "U 盘已解锁",
    "en-US": "USB Key Unlocked",
  },
  "rail.usbLocked": {
    "zh-CN": "U 盘待解锁",
    "en-US": "USB Key Locked",
  },
  "rail.password": {
    "zh-CN": "主密码保护",
    "en-US": "Master Password",
  },
  "rail.pending": {
    "zh-CN": "待配置保护",
    "en-US": "Setup Required",
  },
  "rail.unavailable": {
    "zh-CN": "保护不可用",
    "en-US": "Unavailable",
  },
  "badge.usbKey": {
    "zh-CN": "随身U盘",
    "en-US": "USB Key",
  },
  "badge.password": {
    "zh-CN": "主密码",
    "en-US": "Password",
  },
  "badge.hostKey": {
    "zh-CN": "宿主密钥",
    "en-US": "Host Key",
  },
  "toolbar.showFolders": {
    "zh-CN": "显示文件夹",
    "en-US": "Show folders",
  },
  "toolbar.hideFolders": {
    "zh-CN": "收起文件夹",
    "en-US": "Hide folders",
  },
  "toolbar.currentFolder": {
    "zh-CN": "当前文件夹",
    "en-US": "Current folder",
  },
  "toolbar.allServiceSecrets": {
    "zh-CN": "全部服务密钥",
    "en-US": "All Service Secrets",
  },
  "toolbar.allPersonalSecrets": {
    "zh-CN": "全部个人密钥",
    "en-US": "All Personal Secrets",
  },
  "toolbar.allSecrets": {
    "zh-CN": "全部密钥",
    "en-US": "All Secrets",
  },
  "toolbar.unlockUsb": {
    "zh-CN": "解锁 U 盘",
    "en-US": "Unlock USB",
  },
  "toolbar.lockUsb": {
    "zh-CN": "锁定 U 盘",
    "en-US": "Lock USB",
  },
  "toolbar.searchSecrets": {
    "zh-CN": "搜索密钥",
    "en-US": "Search secrets",
  },
  "toolbar.clearSearch": {
    "zh-CN": "清空搜索",
    "en-US": "Clear search",
  },
  "toolbar.refresh": {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  "toolbar.refreshStatus": {
    "zh-CN": "刷新状态",
    "en-US": "Refresh Status",
  },
  "toolbar.createSecret": {
    "zh-CN": "新建密钥",
    "en-US": "New Secret",
  },
  "toolbar.sshContext": {
    "zh-CN": "OpenSSH 短期证书签发与吊销 · 最近 100 条",
    "en-US": "OpenSSH short-lived certificate issuance & revocation · Latest 100",
  },
  "toolbar.caPolicySettings": {
    "zh-CN": "CA 策略设置",
    "en-US": "CA Policy",
  },
  "toolbar.applySshCert": {
    "zh-CN": "申请 SSH 证书",
    "en-US": "Request SSH Certificate",
  },
  "toolbar.protectionContext": {
    "zh-CN": "三层密钥保护优先级：TPM 2.0 ＞ 随身 U 盘 ＞ 兜底主密码",
    "en-US": "Protection hierarchy: TPM 2.0 > Portable USB Key > Fallback Master Password",
  },
  "common.cancel": {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  "common.confirm": {
    "zh-CN": "确认",
    "en-US": "Confirm",
  },
  "common.save": {
    "zh-CN": "保存",
    "en-US": "Save",
  },
  "common.create": {
    "zh-CN": "创建",
    "en-US": "Create",
  },
  "common.edit": {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  "common.delete": {
    "zh-CN": "删除",
    "en-US": "Delete",
  },
  "common.copy": {
    "zh-CN": "复制",
    "en-US": "Copy",
  },
  "common.copied": {
    "zh-CN": "已复制",
    "en-US": "Copied",
  },
  "row.actions": {
    "zh-CN": "行操作",
    "en-US": "Row actions",
  },
  "row.reveal": {
    "zh-CN": "查看",
    "en-US": "Reveal",
  },
  "row.edit": {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  "row.deleteVersion": {
    "zh-CN": "删除版本",
    "en-US": "Delete Version",
  },
  "col.name": {
    "zh-CN": "名称",
    "en-US": "Name",
  },
  "col.kind": {
    "zh-CN": "类型",
    "en-US": "Type",
  },
  "col.version": {
    "zh-CN": "版本",
    "en-US": "Version",
  },
  "col.expiresAt": {
    "zh-CN": "到期时间",
    "en-US": "Expires",
  },
  "col.status": {
    "zh-CN": "状态",
    "en-US": "Status",
  },
  "col.operations": {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  "kind.custom": {
    "zh-CN": "自定义",
    "en-US": "Custom",
  },
  "kind.apiKey": {
    "zh-CN": "API Key",
    "en-US": "API Key",
  },
  "kind.ssh": {
    "zh-CN": "SSH 连接密钥",
    "en-US": "SSH Key",
  },
  "kind.sshPassword": {
    "zh-CN": "SSH 登录密码",
    "en-US": "SSH Password",
  },
  "kind.tls": {
    "zh-CN": "TLS / SSL 证书",
    "en-US": "TLS / SSL Certificate",
  },
  "kind.token": {
    "zh-CN": "访问令牌",
    "en-US": "Access Token",
  },
  "kind.signing": {
    "zh-CN": "签名密钥",
    "en-US": "Signing Key",
  },
  "status.deleted": {
    "zh-CN": "已删除",
    "en-US": "Deleted",
  },
  "status.valid": {
    "zh-CN": "有效",
    "en-US": "Active",
  },
  "status.expired": {
    "zh-CN": "已过期",
    "en-US": "Expired",
  },
  "status.expiring": {
    "zh-CN": "即将到期",
    "en-US": "Expiring Soon",
  },
  "folder.title": {
    "zh-CN": "文件夹",
    "en-US": "Folders",
  },
  "folder.editFolder": {
    "zh-CN": "编辑文件夹",
    "en-US": "Rename folder",
  },
  "folder.deleteFolder": {
    "zh-CN": "删除文件夹",
    "en-US": "Delete folder",
  },
  "folder.newFolder": {
    "zh-CN": "新建文件夹",
    "en-US": "New folder",
  },
  "folder.collapseFolders": {
    "zh-CN": "收起文件夹",
    "en-US": "Collapse folders",
  },
  "folder.searchPlaceholder": {
    "zh-CN": "搜索文件夹",
    "en-US": "Search folders",
  },
  "folder.treeAria": {
    "zh-CN": "密钥文件夹",
    "en-US": "Secret folders",
  },
  "folder.foldItem": {
    "zh-CN": "折叠 {name}",
    "en-US": "Collapse {name}",
  },
  "folder.expandItem": {
    "zh-CN": "展开 {name}",
    "en-US": "Expand {name}",
  },
  "folder.noMatch": {
    "zh-CN": "没有匹配的文件夹",
    "en-US": "No matching folders",
  },
  "folder.nameLabel": {
    "zh-CN": "文件夹名称",
    "en-US": "Folder Name",
  },
  "folder.newNameLabel": {
    "zh-CN": "新文件夹名称",
    "en-US": "New Folder Name",
  },
  "folder.namePlaceholder": {
    "zh-CN": "例如 生产环境",
    "en-US": "e.g. production",
  },
  "folder.location": {
    "zh-CN": "所在位置 {path}",
    "en-US": "Location: {path}",
  },
  "folder.rootDir": {
    "zh-CN": "根目录",
    "en-US": "Root",
  },
  "folder.invalidName": {
    "zh-CN": "请输入单个文件夹名称",
    "en-US": "Please enter a single folder name.",
  },
  "folder.created": {
    "zh-CN": "文件夹已创建",
    "en-US": "Folder created",
  },
  "secret.created": {
    "zh-CN": "密钥已创建",
    "en-US": "Secret created",
  },
  "secret.updated": {
    "zh-CN": "密钥已更新",
    "en-US": "Secret updated",
  },
  "deleteModal.title": {
    "zh-CN": "删除密钥版本",
    "en-US": "Delete Secret Version",
  },
  "deleteModal.body": {
    "zh-CN": "将软删除 {path} 的版本 v{version}。并发产生的新版本不会受影响。",
    "en-US":
      "Soft-delete version v{version} of {path}. Newer concurrent versions will not be affected.",
  },
  "deleteModal.confirm": {
    "zh-CN": "删除版本",
    "en-US": "Delete Version",
  },
  "deleteModal.deleted": {
    "zh-CN": "指定版本已软删除",
    "en-US": "Secret version soft-deleted",
  },
  "usbModal.defaultLabel": {
    "zh-CN": "我的随身加密U盘",
    "en-US": "My Portable USB Key",
  },
  "usbModal.bindTitle": {
    "zh-CN": "初始化并绑定随身 U 盘加密设备",
    "en-US": "Initialize & Bind Portable USB Key",
  },
  "usbModal.unlockTitle": {
    "zh-CN": "解锁随身 U 盘加密设备",
    "en-US": "Unlock Portable USB Key",
  },
  "usbModal.unbindTitle": {
    "zh-CN": "解绑随身 U 盘加密设备",
    "en-US": "Unbind Portable USB Key",
  },
  "usbModal.upgradeTitle": {
    "zh-CN": "升级密钥保护层级",
    "en-US": "Upgrade Secret Protection Tier",
  },
  "usbModal.bindHelp": {
    "zh-CN":
      "随身 U 盘插入您当前使用的电脑（非宿主机），通过浏览器扩展钩子、File System Access API 或密钥文件读取。服务端绝不持久化 U 盘根密钥明文。",
    "en-US":
      "Insert the USB drive into your local computer (not the host server). Read via browser extension, File System Access API, or key file. Plaintext root keys are never persisted on the server.",
  },
  "usbModal.unlockHelp": {
    "zh-CN": "请选择已绑定的随身 U 盘目录或密钥文件以在当前会话内存中解锁（关闭/锁定后立即清零）。",
    "en-US":
      "Select the bound USB folder or key file to unlock in current session memory (zeroed immediately upon lock or close).",
  },
  "usbModal.deviceLabel": {
    "zh-CN": "设备标签",
    "en-US": "Device Label",
  },
  "usbModal.devicePlaceholder": {
    "zh-CN": "例如 办公随身加密U盘",
    "en-US": "e.g. Office USB Key",
  },
  "usbModal.pinLabel": {
    "zh-CN": "设备 PIN（可选）",
    "en-US": "Device PIN (Optional)",
  },
  "usbModal.currentMasterLabel": {
    "zh-CN": "当前主密码（用于迁移已有密码保护密钥）",
    "en-US": "Current Master Password (to migrate existing secrets)",
  },
  "usbModal.newMasterLabel": {
    "zh-CN": "新兜底主密码（12-256 位）",
    "en-US": "New Fallback Master Password (12–256 chars)",
  },
  "usbModal.mfaLabel": {
    "zh-CN": "动态验证码",
    "en-US": "One-Time Verification Code",
  },
  "usbModal.boundSuccess": {
    "zh-CN": "随身 U 盘加密设备已初始化并绑定",
    "en-US": "Portable USB Key initialized and bound",
  },
  "usbModal.unlockedSuccess": {
    "zh-CN": "随身 U 盘加密设备已解锁",
    "en-US": "Portable USB Key unlocked",
  },
  "usbModal.unboundSuccess": {
    "zh-CN": "已解绑随身 U 盘加密设备",
    "en-US": "Portable USB Key unbound",
  },
  "usbModal.upgradedTpm": {
    "zh-CN": "已将 {count} 条密钥升级至 TPM 2.0 保护",
    "en-US": "Upgraded {count} secrets to TPM 2.0 protection",
  },
  "usbModal.upgradedUsb": {
    "zh-CN": "已将 {count} 条密钥升级至 随身 U 盘 保护",
    "en-US": "Upgraded {count} secrets to Portable USB Key protection",
  },
  "usbModal.lockedSuccess": {
    "zh-CN": "已锁定并清零内存中的随身 U 盘密钥",
    "en-US": "Locked and cleared USB key from memory",
  },
  "sshPolicy.title": {
    "zh-CN": "OpenSSH CA 全局签发策略",
    "en-US": "OpenSSH CA Global Issuance Policy",
  },
  "sshPolicy.enableCa": {
    "zh-CN": "启用分环境 OpenSSH CA",
    "en-US": "Enable per-environment OpenSSH CA",
  },
  "sshPolicy.devTtl": {
    "zh-CN": "研发默认有效期（分钟）",
    "en-US": "Dev Default TTL (minutes)",
  },
  "sshPolicy.prodTtl": {
    "zh-CN": "生产最大有效期（分钟）",
    "en-US": "Production Max TTL (minutes)",
  },
  "sshPolicy.requireApproval": {
    "zh-CN": "全环境强制硬件 Step-Up 审批",
    "en-US": "Require hardware Step-Up approval for all environments",
  },
  "sshPolicy.enforceCidr": {
    "zh-CN": "强制写入来源 CIDR 约束",
    "en-US": "Enforce source CIDR constraint",
  },
  "sshPolicy.allowRoot": {
    "zh-CN": "允许经 L3 审批申请高危系统主体",
    "en-US": "Allow privileged principals with L3 approval",
  },
  "sshPolicy.savedSuccess": {
    "zh-CN": "SSH CA 策略已保存",
    "en-US": "SSH CA policy saved",
  },
  "protectionPane.aria": {
    "zh-CN": "密钥保护与恢复设置",
    "en-US": "Secret protection and recovery settings",
  },
  "protectionPane.tiersHeading": {
    "zh-CN": "密钥加密保护层级",
    "en-US": "Secret Encryption Protection Tiers",
  },
  "protectionPane.tier1Title": {
    "zh-CN": "优先级 1 · TPM 2.0 硬件保护",
    "en-US": "Priority 1 · TPM 2.0 Hardware Protection",
  },
  "protectionPane.tpmReady": {
    "zh-CN": "已就绪",
    "en-US": "Ready",
  },
  "protectionPane.tpmUnavailable": {
    "zh-CN": "不可用",
    "en-US": "Unavailable",
  },
  "protectionPane.tier1Desc": {
    "zh-CN": "优先使用宿主机 TPM 2.0 硬件根密钥密封，无需手动解锁，防离线拖库。",
    "en-US":
      "Seals secrets with the host TPM 2.0 hardware root key automatically, preventing offline extraction.",
  },
  "protectionPane.upgradeToTpm": {
    "zh-CN": "升级至 TPM 2.0",
    "en-US": "Upgrade to TPM 2.0",
  },
  "protectionPane.tier2Title": {
    "zh-CN": "优先级 2 · 随身 U 盘加密设备",
    "en-US": "Priority 2 · Portable USB Key",
  },
  "protectionPane.usbUnbound": {
    "zh-CN": "未绑定",
    "en-US": "Not Bound",
  },
  "protectionPane.usbUnlocked": {
    "zh-CN": "已解锁",
    "en-US": "Unlocked",
  },
  "protectionPane.usbBoundLocked": {
    "zh-CN": "已绑定 · 待解锁",
    "en-US": "Bound · Locked",
  },
  "protectionPane.usbDescBase": {
    "zh-CN": "随身 U 盘插入当前使用设备，通过浏览器扩展或文件系统 API 解锁，内存密钥锁定即清零。",
    "en-US":
      "Plug into your client device and unlock via browser extension or File System API; memory keys are zeroed when locked.",
  },
  "protectionPane.usbDescDevice": {
    "zh-CN": "当前设备：{label}。",
    "en-US": "Current device: {label}.",
  },
  "protectionPane.usbDescProvider": {
    "zh-CN": "驱动通道：{provider}。",
    "en-US": "Driver channel: {provider}.",
  },
  "protectionPane.unlockUsb": {
    "zh-CN": "解锁随身 U 盘",
    "en-US": "Unlock USB Key",
  },
  "protectionPane.bindUsb": {
    "zh-CN": "绑定随身 U 盘",
    "en-US": "Bind USB Key",
  },
  "protectionPane.upgradeToUsb": {
    "zh-CN": "升级至随身 U 盘",
    "en-US": "Upgrade to USB Key",
  },
  "protectionPane.unbindUsb": {
    "zh-CN": "解绑 U 盘",
    "en-US": "Unbind USB",
  },
  "protectionPane.tier3Title": {
    "zh-CN": "优先级 3 · 兜底主密码",
    "en-US": "Priority 3 · Fallback Master Password",
  },
  "protectionPane.configured": {
    "zh-CN": "已配置",
    "en-US": "Configured",
  },
  "protectionPane.unconfigured": {
    "zh-CN": "未配置",
    "en-US": "Not Configured",
  },
  "protectionPane.tier3Desc": {
    "zh-CN": "仅在无 TPM 2.0 且未绑定随身 U 盘时作为兜底加密方式；主密码遗忘无法重置或找回。",
    "en-US":
      "Used only when neither TPM 2.0 nor a Portable USB Key is available. Forgotten master passwords cannot be recovered.",
  },
  "protectionPane.setOnFirstCreate": {
    "zh-CN": "首次创建密钥时设置",
    "en-US": "Configured on first secret creation",
  },
  "protectionPane.recoveryHeading": {
    "zh-CN": "加密恢复包备份与迁移",
    "en-US": "Encrypted Recovery Backup & Migration",
  },
  "protectionPane.exportTitle": {
    "zh-CN": "导出加密恢复包",
    "en-US": "Export Encrypted Recovery Archive",
  },
  "protectionPane.exportDesc": {
    "zh-CN": "使用独立恢复密码导出个人文件夹与密钥快照（.mistyberryvault），跨设备恢复不依赖原硬件。",
    "en-US":
      "Export personal folders and secret snapshots (.mistyberryvault) with a separate recovery password for hardware-independent migration.",
  },
  "protectionPane.exportAction": {
    "zh-CN": "导出恢复包",
    "en-US": "Export Archive",
  },
  "protectionPane.needExportPerm": {
    "zh-CN": "需导出与查看权限",
    "en-US": "Requires export and reveal permissions",
  },
  "protectionPane.restoreTitle": {
    "zh-CN": "导入加密恢复包",
    "en-US": "Import Encrypted Recovery Archive",
  },
  "protectionPane.restoreDesc": {
    "zh-CN": "在根目录下新建恢复文件夹并用当前保护方式重新加密写入，不会覆盖已有密钥。",
    "en-US":
      "Creates a new recovery folder at root and re-encrypts secrets with the active protection mode without overwriting existing items.",
  },
  "protectionPane.restoreAction": {
    "zh-CN": "导入恢复包",
    "en-US": "Import Archive",
  },
  "protectionPane.needCreatePerm": {
    "zh-CN": "需新建权限",
    "en-US": "Requires create permission",
  },
  "protectionPane.sshHeading": {
    "zh-CN": "OpenSSH CA 全局策略",
    "en-US": "OpenSSH CA Global Policy",
  },
  "protectionPane.sshRowTitle": {
    "zh-CN": "签发有效期、来源网段与审批策略",
    "en-US": "Certificate TTL, Source CIDR & Approval Policy",
  },
  "protectionPane.sshRowDesc": {
    "zh-CN": "管理分环境 OpenSSH 短期证书默认 TTL、最大 TTL、硬件 Step-Up 审批与来源 CIDR 约束。",
    "en-US":
      "Manage per-environment OpenSSH short-lived certificate default TTL, max TTL, hardware Step-Up approval, and source CIDR rules.",
  },
  "detail.aria": {
    "zh-CN": "密钥详情",
    "en-US": "Secret details",
  },
  "detail.version": {
    "zh-CN": "版本 {version}",
    "en-US": "Version {version}",
  },
  "detail.close": {
    "zh-CN": "关闭详情",
    "en-US": "Close details",
  },
  "detail.jsonAria": {
    "zh-CN": "格式化 JSON",
    "en-US": "Formatted JSON",
  },
  "mfa.title": {
    "zh-CN": "验证 MFA",
    "en-US": "Verify MFA",
  },
  "mfa.confirm": {
    "zh-CN": "验证",
    "en-US": "Verify",
  },
  "mfa.prompt": {
    "zh-CN": "查看或编辑密钥值需要本次 MFA 验证。",
    "en-US": "Revealing or editing secret values requires one-time MFA verification.",
  },
  "mfa.codeLabel": {
    "zh-CN": "验证码",
    "en-US": "Verification Code",
  },
  "mfa.invalidCode": {
    "zh-CN": "请输入有效的当次验证码",
    "en-US": "Please enter a valid 6-digit verification code.",
  },
  "vaultModal.setupMasterTitle": {
    "zh-CN": "设置个人主密码",
    "en-US": "Set Personal Master Password",
  },
  "vaultModal.masterTitle": {
    "zh-CN": "验证主密码",
    "en-US": "Verify Master Password",
  },
  "vaultModal.exportTitle": {
    "zh-CN": "导出加密恢复包",
    "en-US": "Export Encrypted Recovery Archive",
  },
  "vaultModal.restoreTitle": {
    "zh-CN": "导入恢复包",
    "en-US": "Import Recovery Archive",
  },
  "vaultModal.renameTitle": {
    "zh-CN": "编辑文件夹",
    "en-US": "Rename Folder",
  },
  "vaultModal.deleteTitle": {
    "zh-CN": "删除文件夹",
    "en-US": "Delete Folder",
  },
  "vaultModal.continue": {
    "zh-CN": "继续",
    "en-US": "Continue",
  },
  "vaultModal.encryptDownload": {
    "zh-CN": "加密并下载",
    "en-US": "Encrypt & Download",
  },
  "vaultModal.import": {
    "zh-CN": "导入",
    "en-US": "Import",
  },
  "vaultModal.restoredFolderDefault": {
    "zh-CN": "恢复的密钥",
    "en-US": "Restored-Secrets",
  },
  "vaultModal.masterInvalid": {
    "zh-CN": "主密码需为 12 至 256 位，首次设置时请确认两次输入一致",
    "en-US":
      "Master password must be 12–256 characters, and both entries must match during initial setup.",
  },
  "vaultModal.recoveryPasswordInvalid": {
    "zh-CN": "恢复包密码需为 12 至 256 位",
    "en-US": "Recovery archive password must be 12–256 characters.",
  },
  "vaultModal.recoveryPasswordMismatch": {
    "zh-CN": "请确认两次恢复包密码一致，并与主密码不同",
    "en-US": "Recovery passwords must match and differ from your personal master password.",
  },
  "vaultModal.mfaInvalid": {
    "zh-CN": "请输入本次六位动态码",
    "en-US": "Please enter a 6-digit verification code.",
  },
  "vaultModal.exportSuccess": {
    "zh-CN": "已请求下载加密恢复包，请妥善保管文件和密码",
    "en-US": "Recovery archive download started. Store the file and password safely.",
  },
  "vaultModal.fileTooLarge": {
    "zh-CN": "请选择不超过 1.5 MiB 的恢复包",
    "en-US": "Please select a recovery archive no larger than 1.5 MiB.",
  },
  "vaultModal.unrecognizedArchive": {
    "zh-CN": "无法识别此恢复包",
    "en-US": "Unrecognized recovery archive format.",
  },
  "vaultModal.restoreSuccess": {
    "zh-CN": "已恢复 {count} 条密钥",
    "en-US": "Restored {count} secrets",
  },
  "vaultModal.renameSuccess": {
    "zh-CN": "文件夹已重命名",
    "en-US": "Folder renamed",
  },
  "vaultModal.deleteSuccess": {
    "zh-CN": "文件夹已删除",
    "en-US": "Folder deleted",
  },
  "vaultModal.exportHelp": {
    "zh-CN":
      "包含当前账号的文件夹和未删除密钥的当前版本。恢复无需原 TPM，请将密码和恢复包分开保管。",
    "en-US":
      "Includes current folders and active secret versions for this account. Original TPM is not required to restore; store the archive and password separately.",
  },
  "vaultModal.restoreHelp": {
    "zh-CN": "在根目录下创建新文件夹，使用本机保护方式重新加密，不覆盖原有密钥。",
    "en-US":
      "Creates a new root folder and re-encrypts secrets using this device's protection mode without overwriting existing items.",
  },
  "vaultModal.renameHelp": {
    "zh-CN": "将同步更新 {path} 下所有子目录和有效密钥的路径，外部路径引用需单独更新。",
    "en-US":
      "Updates paths for all subfolders and active secrets under {path}. Update external path references separately.",
  },
  "vaultModal.deletePrompt": {
    "zh-CN": "确认删除文件夹「{path}」？仅可删除空文件夹。",
    "en-US": 'Delete folder "{path}"? Only empty folders can be removed.',
  },
  "vaultModal.archiveFileLabel": {
    "zh-CN": "加密恢复包",
    "en-US": "Encrypted Archive",
  },
  "vaultModal.archivePasswordLabel": {
    "zh-CN": "恢复包密码",
    "en-US": "Recovery Password",
  },
  "vaultModal.archiveRepeatLabel": {
    "zh-CN": "确认恢复包密码",
    "en-US": "Confirm Recovery Password",
  },
  "vaultModal.min12Placeholder": {
    "zh-CN": "至少 12 位",
    "en-US": "At least 12 characters",
  },
  "vaultModal.setupHelp": {
    "zh-CN": "本机没有 TPM。为当前账号设置独立主密码，遗忘后无法重置解密，请及时导出恢复包。",
    "en-US":
      "No TPM available on this host. Set an independent master password; forgotten passwords cannot decrypt data—export a recovery archive promptly.",
  },
  "vaultModal.setupMasterLabel": {
    "zh-CN": "设置主密码",
    "en-US": "Set Master Password",
  },
  "vaultModal.personalMasterLabel": {
    "zh-CN": "个人主密码",
    "en-US": "Personal Master Password",
  },
  "vaultModal.confirmMasterLabel": {
    "zh-CN": "确认主密码",
    "en-US": "Confirm Master Password",
  },
  "editor.editTitle": {
    "zh-CN": "编辑密钥",
    "en-US": "Edit Secret",
  },
  "editor.createTitle": {
    "zh-CN": "新建密钥",
    "en-US": "New Secret",
  },
  "editor.pathLabel": {
    "zh-CN": "完整密钥路径（相对项目根）",
    "en-US": "Full Secret Path (relative to root)",
  },
  "editor.pathPlaceholder": {
    "zh-CN": "根目录示例 smtp；子目录示例 notification/smtp",
    "en-US": "e.g. smtp or notification/smtp",
  },
  "editor.pathInvalid": {
    "zh-CN": "完整密钥路径不能为空，且不能以 / 开头或结尾",
    "en-US": "Secret path is required and cannot start or end with '/'.",
  },
  "editor.kindLabel": {
    "zh-CN": "密钥类型",
    "en-US": "Secret Type",
  },
  "editor.createModeLabel": {
    "zh-CN": "创建方式",
    "en-US": "Creation Mode",
  },
  "editor.importMaterial": {
    "zh-CN": "导入已有材料",
    "en-US": "Import existing material",
  },
  "editor.genSsh": {
    "zh-CN": "生成 SSH 密钥对",
    "en-US": "Generate SSH key pair",
  },
  "editor.genPassword": {
    "zh-CN": "生成随机密码",
    "en-US": "Generate random password",
  },
  "editor.genTls": {
    "zh-CN": "生成自签证书",
    "en-US": "Generate self-signed certificate",
  },
  "editor.genSecret": {
    "zh-CN": "生成随机密钥",
    "en-US": "Generate random secret",
  },
  "editor.hostsLabel": {
    "zh-CN": "域名或 IP",
    "en-US": "Domain or IP",
  },
  "editor.hostsPlaceholder": {
    "zh-CN": "多个地址用英文逗号分隔",
    "en-US": "Comma-separated domains or IPs",
  },
  "editor.daysLabel": {
    "zh-CN": "有效天数",
    "en-US": "Valid Days",
  },
  "editor.tlsInvalid": {
    "zh-CN": "请输入域名或 IP，有效期须为 1 到 3650 天",
    "en-US": "Enter domain or IP; valid days must be between 1 and 3650.",
  },
  "editor.expiryLabel": {
    "zh-CN": "到期时间（可选，按桌面时区）",
    "en-US": "Expiration Time (Optional, desktop time zone)",
  },
  "editor.expiryAria": {
    "zh-CN": "到期时间",
    "en-US": "Expiration time",
  },
  "editor.expiryInvalid": {
    "zh-CN": "到期时间格式无效",
    "en-US": "Invalid expiration date/time format.",
  },
  "editor.sshHelp": {
    "zh-CN":
      "供终端（MistyBerry Terminal）远程 SSH 连接使用：导入模式支持 OpenSSH / PEM 私钥、可选口令 passphrase 与公钥（无口令时可移除 passphrase 字段）；生成模式创建 ECDSA P-256 密钥对，连接时仅通过匿名 memfd 内存注入，不落盘。",
    "en-US":
      "For MistyBerry Terminal SSH connections: import OpenSSH/PEM private key, optional passphrase, and public key; or generate an ECDSA P-256 key pair injected solely via anonymous memfd.",
  },
  "editor.sshPasswordHelp": {
    "zh-CN":
      "供终端（MistyBerry Terminal）远程 SSH 密码认证使用：在 password 字段中填写登录密码，连接握手时仅在无回显提示态单次注入内存。",
    "en-US":
      "For MistyBerry Terminal SSH password authentication: enter the login password in the 'password' field; injected once in memory during no-echo handshake.",
  },
  "editor.tlsGenHelp": {
    "zh-CN": "生成含 SAN 的 ECDSA P-256 自签服务器证书，客户端需单独信任。",
    "en-US":
      "Generates an ECDSA P-256 self-signed server certificate with SAN; clients must trust it explicitly.",
  },
  "editor.tlsImportHelp": {
    "zh-CN": "请粘贴 PEM 证书与配对私钥。仅保存证书时请移除 privateKey 字段。",
    "en-US":
      "Paste PEM certificate and matching private key. Remove 'privateKey' if storing certificate only.",
  },
  "editor.fieldsAria": {
    "zh-CN": "密钥字段",
    "en-US": "Secret fields",
  },
  "editor.fieldsHint": {
    "zh-CN": "逐项选择值类型；对象和数组可继续添加嵌套内容。",
    "en-US": "Choose a value type for each field; objects and arrays support nesting.",
  },
  "editor.genNotice": {
    "zh-CN": "生成后按当前账号的保护方式加密保存。创建响应不返回明文。",
    "en-US":
      "Generated material is encrypted under your active protection tier. Creation response does not return plaintext.",
  },
  "editor.footerHelp": {
    "zh-CN":
      "路径不能为空，根目录下也必须填写密钥名称，例如 smtp。支持子目录路径，例如 notification/smtp。字段内容不会写入浏览器存储。",
    "en-US":
      "Path is required (e.g. smtp or notification/smtp). Field values are never written to browser storage.",
  },
  "editor.formatInvalid": {
    "zh-CN": "密钥字段格式无效",
    "en-US": "Invalid secret field format.",
  },
  "node.string": {
    "zh-CN": "字符串",
    "en-US": "String",
  },
  "node.number": {
    "zh-CN": "数字",
    "en-US": "Number",
  },
  "node.boolean": {
    "zh-CN": "布尔值",
    "en-US": "Boolean",
  },
  "node.null": {
    "zh-CN": "空值",
    "en-US": "Null",
  },
  "node.object": {
    "zh-CN": "对象",
    "en-US": "Object",
  },
  "node.array": {
    "zh-CN": "数组",
    "en-US": "Array",
  },
  "node.fieldName": {
    "zh-CN": "字段名",
    "en-US": "Field Name",
  },
  "node.valueType": {
    "zh-CN": "值类型",
    "en-US": "Value Type",
  },
  "node.removeField": {
    "zh-CN": "删除字段 {name}",
    "en-US": "Remove field {name}",
  },
  "node.addField": {
    "zh-CN": "添加字段",
    "en-US": "Add Field",
  },
  "node.removeItem": {
    "zh-CN": "删除数组项 {index}",
    "en-US": "Remove item {index}",
  },
  "node.addItem": {
    "zh-CN": "添加数组项",
    "en-US": "Add Item",
  },
  "node.stringAria": {
    "zh-CN": "字符串值",
    "en-US": "String value",
  },
  "node.numberAria": {
    "zh-CN": "数字值",
    "en-US": "Number value",
  },
  "node.booleanAria": {
    "zh-CN": "布尔值",
    "en-US": "Boolean value",
  },
  "node.nullDisplay": {
    "zh-CN": "值为 null",
    "en-US": "Value is null",
  },
  "ssh.colKeyId": {
    "zh-CN": "证书标识",
    "en-US": "Certificate ID",
  },
  "ssh.colEnv": {
    "zh-CN": "环境",
    "en-US": "Environment",
  },
  "ssh.colValidBefore": {
    "zh-CN": "到期时间",
    "en-US": "Valid Until",
  },
  "ssh.colState": {
    "zh-CN": "状态",
    "en-US": "Status",
  },
  "ssh.stateRevoked": {
    "zh-CN": "已吊销",
    "en-US": "Revoked",
  },
  "ssh.stateExpired": {
    "zh-CN": "已过期",
    "en-US": "Expired",
  },
  "ssh.stateValid": {
    "zh-CN": "有效",
    "en-US": "Active",
  },
  "ssh.revokeAction": {
    "zh-CN": "吊销",
    "en-US": "Revoke",
  },
  "ssh.revokeTitle": {
    "zh-CN": "吊销 SSH 证书",
    "en-US": "Revoke SSH Certificate",
  },
  "ssh.revokeBody": {
    "zh-CN": "确认吊销 {keyId}？目标主机同步吊销列表后生效。",
    "en-US": "Revoke certificate {keyId}? Takes effect once target hosts sync the revocation list.",
  },
  "ssh.revokedSuccess": {
    "zh-CN": "SSH 证书已吊销",
    "en-US": "SSH certificate revoked",
  },
  "ssh.issuedSuccess": {
    "zh-CN": "SSH 证书已签发",
    "en-US": "SSH certificate issued",
  },
  "ssh.noValidKey": {
    "zh-CN": "请先在密钥管理中新建有效的 SSH 密钥对",
    "en-US": "Please create an active SSH key pair in Secret Vault first.",
  },
  "ssh.done": {
    "zh-CN": "完成",
    "en-US": "Done",
  },
  "ssh.submitRequest": {
    "zh-CN": "提交申请",
    "en-US": "Submit Request",
  },
  "ssh.issueCert": {
    "zh-CN": "签发证书",
    "en-US": "Issue Certificate",
  },
  "ssh.checkApproval": {
    "zh-CN": "检查审批",
    "en-US": "Check Approval",
  },
  "ssh.invalidForm": {
    "zh-CN": "请检查密钥对、登录账号、来源网段和有效期",
    "en-US": "Please check the SSH key pair, login principal, source CIDR, and TTL.",
  },
  "ssh.invalidMfa": {
    "zh-CN": "请输入六位动态码",
    "en-US": "Please enter a 6-digit verification code.",
  },
  "ssh.applyTitle": {
    "zh-CN": "申请 SSH 证书",
    "en-US": "Request SSH Certificate",
  },
  "ssh.issuedLabel": {
    "zh-CN": "已签发的 OpenSSH 用户证书",
    "en-US": "Issued OpenSSH User Certificate",
  },
  "ssh.issuedHelp": {
    "zh-CN": "将此公有证书保存为对应私钥旁的 -cert.pub 文件。关闭后不再显示正文。",
    "en-US":
      "Save this public certificate as the -cert.pub file next to your private key. Content will not be shown again after closing.",
  },
  "ssh.approvalApproved": {
    "zh-CN": "审批已通过",
    "en-US": "Approval Granted",
  },
  "ssh.approvalPending": {
    "zh-CN": "等待终端审批",
    "en-US": "Awaiting Terminal Approval",
  },
  "ssh.approvalEnded": {
    "zh-CN": "审批已结束",
    "en-US": "Approval Ended",
  },
  "ssh.minutesUnit": {
    "zh-CN": "{minutes} 分钟",
    "en-US": "{minutes} min",
  },
  "ssh.bindingPrompt": {
    "zh-CN": "请在已绑定的终端核对并批准请求。确认码",
    "en-US": "Verify and approve the request on your bound terminal. Confirmation code:",
  },
  "ssh.expiresHelp": {
    "zh-CN": "截止 {time}。关闭窗口将丢弃本次签发上下文。",
    "en-US": "Expires at {time}. Closing this dialog discards the issuance context.",
  },
  "ssh.keyPairLabel": {
    "zh-CN": "SSH 密钥对",
    "en-US": "SSH Key Pair",
  },
  "ssh.selectKeyPair": {
    "zh-CN": "请选择密钥对",
    "en-US": "Select an SSH key pair",
  },
  "ssh.envLabel": {
    "zh-CN": "目标环境",
    "en-US": "Target Environment",
  },
  "ssh.envDev": {
    "zh-CN": "开发环境",
    "en-US": "Development",
  },
  "ssh.envTest": {
    "zh-CN": "测试环境",
    "en-US": "Staging / Test",
  },
  "ssh.envProd": {
    "zh-CN": "生产环境",
    "en-US": "Production",
  },
  "ssh.principalLabel": {
    "zh-CN": "登录账号",
    "en-US": "Login Principal",
  },
  "ssh.principalPlaceholder": {
    "zh-CN": "已授权的系统账号",
    "en-US": "Authorized system username",
  },
  "ssh.ttlLabel": {
    "zh-CN": "有效期（分钟）",
    "en-US": "TTL (minutes)",
  },
  "ssh.cidrLabel": {
    "zh-CN": "来源网段",
    "en-US": "Source CIDR",
  },
  "ssh.cidrPlaceholder": {
    "zh-CN": "例如 192.0.2.1/32",
    "en-US": "e.g. 192.0.2.1/32",
  },
  "ssh.mfaShortLabel": {
    "zh-CN": "动态码",
    "en-US": "MFA Code",
  },
  "ssh.dualApproval": {
    "zh-CN": "双人审批",
    "en-US": "Dual Approval Required",
  },
  "ssh.terminalApproval": {
    "zh-CN": "终端审批",
    "en-US": "Terminal Approval",
  },
  "ssh.formHelp": {
    "zh-CN": "证书适用于信任该环境 CA 且允许此账号的主机。签发时会验证密钥持有证明与审批参数。",
    "en-US":
      "Valid for hosts trusting this environment CA and allowing the principal. Key possession and approval parameters are verified upon issuance.",
  },
  "api.directoryChanged": {
    "zh-CN": "目录已变化，请刷新后重试",
    "en-US": "Directory changed during scan. Please refresh and try again.",
  },
  "err.usbRequired": {
    "zh-CN": "请插入并解锁已绑定的随身 U 盘加密设备（不会降级到密码）。",
    "en-US": "Insert and unlock the bound Portable USB Key (no password downgrade).",
  },
  "err.usbMismatch": {
    "zh-CN": "当前随身 U 盘与账号绑定设备不匹配或指纹校验失败。",
    "en-US":
      "The inserted USB Key does not match the bound device or failed fingerprint verification.",
  },
  "err.usbNotBound": {
    "zh-CN": "请先绑定随身 U 盘加密设备后再执行此操作。",
    "en-US": "Bind a Portable USB Key before performing this action.",
  },
  "err.tpmUnavailable": {
    "zh-CN": "TPM 无法解封密钥，请检查设备和运行账号的读写权限后刷新。",
    "en-US":
      "TPM failed to unseal key. Check device and service account permissions, then refresh.",
  },
  "err.ownerRequired": {
    "zh-CN": "请先为当前账号绑定 Linux 用户。",
    "en-US": "Bind a Linux user to the current account first.",
  },
  "err.folderNotEmpty": {
    "zh-CN": "请先移除子文件夹和密钥。",
    "en-US": "Remove subfolders and secrets before deleting this folder.",
  },
  "err.protectionChanged": {
    "zh-CN": "保护状态已变化，请刷新后重试。",
    "en-US": "Protection mode has changed. Please refresh and try again.",
  },
  "err.passwordInvalid": {
    "zh-CN": "请检查主密码或恢复包密码。",
    "en-US": "Check your master password or recovery archive password.",
  },
  "err.folderExists": {
    "zh-CN": "同名文件夹已存在。",
    "en-US": "A folder with this name already exists.",
  },
  "err.sshCaDisabled": {
    "zh-CN": "当前环境的 SSH CA 尚未启用或激活。",
    "en-US": "SSH CA is not enabled or activated for this environment.",
  },
  "err.stepUpDisabled": {
    "zh-CN": "当前系统尚未启用终端审批。",
    "en-US": "Terminal Step-Up approval is not enabled on this system.",
  },
  "err.auditPersistenceFailed": {
    "zh-CN": "审计提交失败，远端结果不确定；请刷新并重新查看后核对，系统不会自动重试。",
    "en-US":
      "Audit persistence failed and remote outcome is uncertain; refresh and verify manually without automatic retry.",
  },
  "err.mfaUnavailable": {
    "zh-CN": "当前账号没有可用的 MFA，请先在个人中心完成绑定或恢复 MFA。",
    "en-US": "MFA is unavailable for this account. Configure or recover MFA in your profile first.",
  },
  "err.versionConflict": {
    "zh-CN": "密钥版本已变化，请保留当前草稿并刷新核对后重试。",
    "en-US": "Secret version changed. Keep your draft, refresh to verify, and try again.",
  },
  "err.mfaRequired": {
    "zh-CN": "需要本次 MFA 验证。",
    "en-US": "One-time MFA verification is required.",
  },
  "err.invalidMfaCode": {
    "zh-CN": "动态验证码无效或已使用，请输入新的验证码。",
    "en-US": "Verification code is invalid or already used. Enter a new code.",
  },
  "err.sessionExpired": {
    "zh-CN": "会话已失效，请重新登录。",
    "en-US": "Session expired. Please sign in again.",
  },
  "err.forbidden": {
    "zh-CN": "权限不足或权限已撤销。",
    "en-US": "Insufficient permissions or access was revoked.",
  },
  "err.operationFailed": {
    "zh-CN": "操作失败",
    "en-US": "Operation failed",
  },
  "data.unsafeNumber": {
    "zh-CN": "JSON 包含无法精确保留的数字，请改用字符串表示",
    "en-US":
      "JSON contains numbers that cannot be preserved accurately; represent them as strings.",
  },
  "data.objectRootRequired": {
    "zh-CN": "密钥数据必须是 JSON 对象",
    "en-US": "Secret data must be a JSON object.",
  },
  "form.rootLocation": {
    "zh-CN": "密钥数据",
    "en-US": "Secret data",
  },
  "form.invalidNumber": {
    "zh-CN": "{location} 不是有效的 JSON 数字",
    "en-US": "{location} is not a valid JSON number",
  },
  "form.numberOutOfRange": {
    "zh-CN": "{location} 超出可保存的数字范围",
    "en-US": "{location} exceeds the representable number range",
  },
  "form.numberUnderflow": {
    "zh-CN": "{location} 太接近零，无法精确保留",
    "en-US": "{location} is too close to zero to preserve accurately",
  },
  "form.emptyKey": {
    "zh-CN": "{location} 的第 {index} 个字段名不能为空",
    "en-US": "Field #{index} in {location} cannot have an empty name",
  },
  "form.forbiddenKey": {
    "zh-CN": "{location} 不支持字段名“{key}”",
    "en-US": '{location} does not allow field name "{key}"',
  },
  "form.duplicateKey": {
    "zh-CN": "{location} 存在重复字段“{key}”",
    "en-US": '{location} contains duplicate field "{key}"',
  },
  "form.rootMustBeObject": {
    "zh-CN": "密钥数据根节点必须是对象",
    "en-US": "Secret data root must be an object",
  },
  "form.atLeastOneField": {
    "zh-CN": "密钥至少需要一个字段",
    "en-US": "Secret must contain at least one field",
  },
});

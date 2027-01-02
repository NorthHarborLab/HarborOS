import { createTranslator } from "@mistyberry/desktop-sdk";

export const t = createTranslator({
  navAriaLabel: {
    "zh-CN": "MistyBerry Gateway 功能导航",
    "en-US": "MistyBerry Gateway navigation",
  },
  tabSites: {
    "zh-CN": "反向代理站点",
    "en-US": "Reverse Proxy Sites",
  },
  tabCertificates: {
    "zh-CN": "SSL 证书库",
    "en-US": "SSL Certificates",
  },
  tabPreview: {
    "zh-CN": "网关配置预览",
    "en-US": "Config Preview",
  },
  readOnlyMode: {
    "zh-CN": "只读模式",
    "en-US": "Read-only mode",
  },
  hostAgentConnected: {
    "zh-CN": "宿主代理已连接",
    "en-US": "Host agent connected",
  },
  hostAgentDisconnected: {
    "zh-CN": "宿主代理未连接",
    "en-US": "Host agent disconnected",
  },
  windowSettingsSchedule: {
    "zh-CN": "证书自动续期与调度设置",
    "en-US": "Certificate auto-renewal schedule",
  },
  loadingGateway: {
    "zh-CN": "正在加载 MistyBerry Gateway…",
    "en-US": "Loading MistyBerry Gateway…",
  },
  loadFailedTitle: {
    "zh-CN": "无法加载网关状态",
    "en-US": "Unable to load gateway overview",
  },
  retry: {
    "zh-CN": "重试",
    "en-US": "Retry",
  },
  cancel: {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  delete: {
    "zh-CN": "删除",
    "en-US": "Delete",
  },
  enable: {
    "zh-CN": "启用",
    "en-US": "Enable",
  },
  disable: {
    "zh-CN": "停用",
    "en-US": "Disable",
  },
  edit: {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  readOnly: {
    "zh-CN": "只读",
    "en-US": "Read-only",
  },
  enableAutoRenew: {
    "zh-CN": "开启续期",
    "en-US": "Enable renewal",
  },
  disableAutoRenew: {
    "zh-CN": "关闭续期",
    "en-US": "Disable renewal",
  },
  renewNow: {
    "zh-CN": "立即续期",
    "en-US": "Renew now",
  },
  previewSiteConfig: {
    "zh-CN": "预览配置",
    "en-US": "Preview",
  },
  noCreateSitePermission: {
    "zh-CN": "当前账号没有新建站点的权限",
    "en-US": "Current account does not have permission to create sites",
  },
  noReadPermission: {
    "zh-CN": "当前账号没有 MistyBerry Gateway 查看权限",
    "en-US": "Current account does not have permission to view MistyBerry Gateway",
  },
  siteSavedWithAcme: {
    "zh-CN": "ACME 证书已申请并绑定，站点已保存，请应用 {engine} 生效",
    "en-US": "ACME certificate issued and bound. Site saved; apply {engine} to activate.",
  },
  siteSaved: {
    "zh-CN": "站点已保存，请应用 {engine} 使更改生效",
    "en-US": "Site saved. Apply {engine} to activate changes.",
  },
  acmeIssued: {
    "zh-CN": "ACME 证书已自动签发并登记到证书库",
    "en-US": "ACME certificate issued and registered",
  },
  certRenewed: {
    "zh-CN": "证书「{name}」已完成续期",
    "en-US": 'Certificate "{name}" renewed',
  },
  selfSignedGenerated: {
    "zh-CN": "自签名证书已生成",
    "en-US": "Self-signed certificate generated",
  },
  certImported: {
    "zh-CN": "证书已导入",
    "en-US": "Certificate imported",
  },
  certDeleted: {
    "zh-CN": "证书已删除",
    "en-US": "Certificate deleted",
  },
  autoRenewEnabledMsg: {
    "zh-CN": "已开启证书自动续期",
    "en-US": "Certificate auto-renewal enabled",
  },
  autoRenewDisabledMsg: {
    "zh-CN": "已关闭证书自动续期",
    "en-US": "Certificate auto-renewal disabled",
  },
  siteDeletedMsg: {
    "zh-CN": "站点已删除，请应用配置使更改生效",
    "en-US": "Site deleted. Apply configuration to take effect.",
  },
  siteEnabledMsg: {
    "zh-CN": "站点已启用，请应用配置使更改生效",
    "en-US": "Site enabled. Apply configuration to take effect.",
  },
  siteDisabledMsg: {
    "zh-CN": "站点已停用，请应用配置使更改生效",
    "en-US": "Site disabled. Apply configuration to take effect.",
  },
  confirmDeleteSiteTitle: {
    "zh-CN": "删除站点",
    "en-US": "Delete Site",
  },
  confirmDeleteCertTitle: {
    "zh-CN": "删除证书",
    "en-US": "Delete Certificate",
  },
  confirmDeleteContent: {
    "zh-CN": "确定要删除「{name}」吗？删除后无法恢复。",
    "en-US": 'Delete "{name}"? This action cannot be undone.',
  },
  confirmEnableSiteTitle: {
    "zh-CN": "启用站点",
    "en-US": "Enable Site",
  },
  confirmDisableSiteTitle: {
    "zh-CN": "停用站点",
    "en-US": "Disable Site",
  },
  confirmEnableSiteContent: {
    "zh-CN": "确定要启用「{name}」吗？应用配置后生效。",
    "en-US": 'Enable "{name}"? Apply configuration for changes to take effect.',
  },
  confirmDisableSiteContent: {
    "zh-CN": "确定要停用「{name}」吗？应用配置后生效。",
    "en-US": 'Disable "{name}"? Apply configuration for changes to take effect.',
  },
  confirmEnableAutoRenewTitle: {
    "zh-CN": "开启续期证书自动续期",
    "en-US": "Enable Certificate Auto-Renewal",
  },
  confirmDisableAutoRenewTitle: {
    "zh-CN": "关闭续期证书自动续期",
    "en-US": "Disable Certificate Auto-Renewal",
  },
  confirmEnableAutoRenewContent: {
    "zh-CN": "确定要开启续期「{name}」吗？将立即更新系统任务管理的自动续期策略。",
    "en-US":
      'Enable auto-renewal for "{name}"? The scheduled renewal policy will update immediately.',
  },
  confirmDisableAutoRenewContent: {
    "zh-CN": "确定要关闭续期「{name}」吗？将立即更新系统任务管理的自动续期策略。",
    "en-US":
      'Disable auto-renewal for "{name}"? The scheduled renewal policy will update immediately.',
  },
  errCertificateInUse: {
    "zh-CN": "证书仍被站点引用，请先解除关联再删除",
    "en-US": "Certificate is still referenced by a site. Unbind it before deleting.",
  },
  errSiteExists: {
    "zh-CN": "域名或别名与监听端口已被其他站点占用",
    "en-US": "Domain or alias and listen port are already used by another site",
  },
  errReservedPort: {
    "zh-CN": "不能使用 MistyBerry 宿主自身保留端口（8080/8081/8082）",
    "en-US": "Cannot use MistyBerry reserved host ports (8080/8081/8082)",
  },
  errPortProtocolConflict: {
    "zh-CN": "同一监听端口不能混用 HTTP 与 TLS 站点",
    "en-US": "Cannot mix HTTP and TLS sites on the same listen port",
  },
  errConflict: {
    "zh-CN": "数据已更改或存在冲突，请关闭弹窗并刷新后重试",
    "en-US": "Data changed or conflicted. Refresh and try again.",
  },
  errImportFailed: {
    "zh-CN": "导入失败，请核对 PEM 证书与私钥是否匹配，并检查管理权限",
    "en-US": "Import failed. Verify that PEM certificate and private key match.",
  },
  errGatewayRequestFailed: {
    "zh-CN": "网关请求失败，请稍后重试",
    "en-US": "Gateway request failed. Please try again.",
  },
  errBuiltinApplyFailed: {
    "zh-CN": "内置网关应用失败，请检查端口占用与权限",
    "en-US": "Built-in gateway apply failed. Check port availability and permissions.",
  },
  builtinApplied: {
    "zh-CN": "内置网关已热更新生效",
    "en-US": "Built-in gateway hot-reloaded",
  },
  sudoReasonApply: {
    "zh-CN": "应用并重载 {engine} 网关配置",
    "en-US": "Apply and reload {engine} gateway configuration",
  },
  errSudoDenied: {
    "zh-CN": "未获得应用配置所需权限",
    "en-US": "Required elevation was not granted",
  },
  errApplyFailed: {
    "zh-CN": "未完成配置应用与重载，请检查引擎及宿主机权限",
    "en-US": "Configuration apply and reload did not complete. Check engine and host permissions.",
  },
  configApplied: {
    "zh-CN": "配置已应用并重载",
    "en-US": "Configuration applied and reloaded",
  },
  engineBuiltin: {
    "zh-CN": "MistyBerry 内置 (.NET)",
    "en-US": "MistyBerry Built-in (.NET)",
  },
  engineBuiltinShort: {
    "zh-CN": "内置 (.NET)",
    "en-US": "Built-in (.NET)",
  },
  engineBuiltinTarget: {
    "zh-CN": "内置引擎",
    "en-US": "Built-in",
  },
  engineNotInstalled: {
    "zh-CN": "未安装",
    "en-US": "Not installed",
  },
  engineRunning: {
    "zh-CN": "运行中",
    "en-US": "Running",
  },
  engineReady: {
    "zh-CN": "就绪",
    "en-US": "Ready",
  },
  switchTargetEngine: {
    "zh-CN": "切换目标引擎",
    "en-US": "Switch target engine",
  },
  packageManager: {
    "zh-CN": "软件包管理",
    "en-US": "Packages",
  },
  createProxySite: {
    "zh-CN": "新建反代站点",
    "en-US": "New Proxy Site",
  },
  requestAcmeCert: {
    "zh-CN": "申请 ACME 证书",
    "en-US": "Request ACME Certificate",
  },
  acmeCertShort: {
    "zh-CN": "ACME 证书",
    "en-US": "ACME Cert",
  },
  generateSelfSignedCert: {
    "zh-CN": "生成自签名证书",
    "en-US": "Generate Self-Signed Certificate",
  },
  selfSignedShort: {
    "zh-CN": "自签名",
    "en-US": "Self-Signed",
  },
  importPemCert: {
    "zh-CN": "导入 PEM 证书",
    "en-US": "Import PEM Certificate",
  },
  importPemShort: {
    "zh-CN": "导入 PEM",
    "en-US": "Import PEM",
  },
  applyEngineBtn: {
    "zh-CN": "应用 {engine}",
    "en-US": "Apply {engine}",
  },
  refresh: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  colSiteName: {
    "zh-CN": "站点名称",
    "en-US": "Site Name",
  },
  colDomainPort: {
    "zh-CN": "域名与端口",
    "en-US": "Domain & Port",
  },
  colUpstreamRoutes: {
    "zh-CN": "上游与路由",
    "en-US": "Upstream & Routes",
  },
  colProtocols: {
    "zh-CN": "协议与策略",
    "en-US": "Protocols & Policies",
  },
  colStatus: {
    "zh-CN": "状态",
    "en-US": "Status",
  },
  colActions: {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  colCertName: {
    "zh-CN": "证书名称",
    "en-US": "Certificate Name",
  },
  colSanDomains: {
    "zh-CN": "SAN 域名与 IP 地址",
    "en-US": "SAN Domains & IPs",
  },
  colSource: {
    "zh-CN": "来源",
    "en-US": "Source",
  },
  colAutoRenew: {
    "zh-CN": "自动续期",
    "en-US": "Auto-Renewal",
  },
  colFingerprint: {
    "zh-CN": "SHA-256 指纹",
    "en-US": "SHA-256 Fingerprint",
  },
  colValidity: {
    "zh-CN": "剩余有效期",
    "en-US": "Remaining Validity",
  },
  aliasCount: {
    "zh-CN": "+{count} 个域名别名",
    "en-US": "+{count} domain aliases",
  },
  upstreamNodes: {
    "zh-CN": "{count} 节点 · {policy}",
    "en-US": "{count} nodes · {policy}",
  },
  subRouteCount: {
    "zh-CN": "{count} 条子路由",
    "en-US": "{count} sub-routes",
  },
  badgeForceHttps: {
    "zh-CN": "强制 HTTPS",
    "en-US": "Force HTTPS",
  },
  badgeStreaming: {
    "zh-CN": "流式",
    "en-US": "Streaming",
  },
  badgeIpPolicy: {
    "zh-CN": "IP 策略",
    "en-US": "IP Policy",
  },
  statusEnabled: {
    "zh-CN": "已启用",
    "en-US": "Enabled",
  },
  statusDisabled: {
    "zh-CN": "已停用",
    "en-US": "Disabled",
  },
  sourceAcme: {
    "zh-CN": "ACME 自动",
    "en-US": "ACME Auto",
  },
  sourceSelfSigned: {
    "zh-CN": "自签名",
    "en-US": "Self-Signed",
  },
  sourceImported: {
    "zh-CN": "导入",
    "en-US": "Imported",
  },
  renewalErrorBadge: {
    "zh-CN": "续期异常",
    "en-US": "Renewal error",
  },
  renewBeforeDaysBadge: {
    "zh-CN": "提前 {days} 天",
    "en-US": "{days}d before",
  },
  statusOff: {
    "zh-CN": "已关闭",
    "en-US": "Off",
  },
  statusExpired: {
    "zh-CN": "已过期",
    "en-US": "Expired",
  },
  daysRemainingBadge: {
    "zh-CN": "{days} 天",
    "en-US": "{days}d",
  },
  configEngineAria: {
    "zh-CN": "配置引擎",
    "en-US": "Configuration engine",
  },
  activeSiteCount: {
    "zh-CN": "已启用 {count} 个站点",
    "en-US": "{count} active sites",
  },
  copyConfig: {
    "zh-CN": "复制配置",
    "en-US": "Copy Config",
  },
  copyPath: {
    "zh-CN": "复制路径",
    "en-US": "Copy Path",
  },
  configCopied: {
    "zh-CN": "配置已复制",
    "en-US": "Configuration copied",
  },
  pathCopied: {
    "zh-CN": "路径已复制",
    "en-US": "Path copied",
  },
  siteHintEnabled: {
    "zh-CN": "以下为全部已启用站点的配置",
    "en-US": "Showing configuration for all enabled sites",
  },
  siteHintDisabled: {
    "zh-CN": "此站点已停用，不包含在以下配置中",
    "en-US": "This site is disabled and excluded from the configuration below",
  },
  targetPath: {
    "zh-CN": "目标路径",
    "en-US": "Target path",
  },
  generatingConfig: {
    "zh-CN": "正在生成配置…",
    "en-US": "Generating configuration…",
  },
  previewFailedTitle: {
    "zh-CN": "无法生成配置预览",
    "en-US": "Unable to generate configuration preview",
  },
  lbRoundRobin: {
    "zh-CN": "轮询 (round_robin)",
    "en-US": "Round Robin (round_robin)",
  },
  lbLeastConn: {
    "zh-CN": "最少连接 (least_conn)",
    "en-US": "Least Connections (least_conn)",
  },
  lbIpHash: {
    "zh-CN": "IP 哈希 (ip_hash)",
    "en-US": "IP Hash (ip_hash)",
  },
  acmeLetsEncryptProd: {
    "zh-CN": "Let's Encrypt 正式环境",
    "en-US": "Let's Encrypt Production",
  },
  acmeLetsEncryptStaging: {
    "zh-CN": "Let's Encrypt 测试环境 (Staging)",
    "en-US": "Let's Encrypt Staging",
  },
  challengeHttp01: {
    "zh-CN": "HTTP-01 自动路径验证",
    "en-US": "HTTP-01 Path Validation",
  },
  challengeDns01: {
    "zh-CN": "DNS-01 域名解析验证（支持泛域名）",
    "en-US": "DNS-01 DNS Validation (Wildcard supported)",
  },
  dnsCloudflare: {
    "zh-CN": "Cloudflare DNS",
    "en-US": "Cloudflare DNS",
  },
  dnsAliyun: {
    "zh-CN": "阿里云云解析",
    "en-US": "Alibaba Cloud DNS",
  },
  dnsDnspod: {
    "zh-CN": "腾讯云 DNSPod",
    "en-US": "Tencent Cloud DNSPod",
  },
  certTitleAcme: {
    "zh-CN": "自动申请 ACME 域名证书",
    "en-US": "Request ACME Domain Certificate",
  },
  certTitleImport: {
    "zh-CN": "导入 PEM 证书",
    "en-US": "Import PEM Certificate",
  },
  certTitleSelfSigned: {
    "zh-CN": "生成 SAN 自签名证书",
    "en-US": "Generate SAN Self-Signed Certificate",
  },
  certConfirmAcme: {
    "zh-CN": "立即申请",
    "en-US": "Request Now",
  },
  certConfirmImport: {
    "zh-CN": "导入",
    "en-US": "Import",
  },
  certConfirmGenerate: {
    "zh-CN": "生成证书",
    "en-US": "Generate",
  },
  checkInput: {
    "zh-CN": "请检查输入",
    "en-US": "Please check your input",
  },
  checkInputConfig: {
    "zh-CN": "请检查输入配置",
    "en-US": "Please check configuration input",
  },
  fieldCertName: {
    "zh-CN": "证书名称",
    "en-US": "Certificate Name",
  },
  placeholderCertName: {
    "zh-CN": "主站泛域名证书",
    "en-US": "Primary wildcard certificate",
  },
  fieldContactEmail: {
    "zh-CN": "联系邮箱",
    "en-US": "Contact Email",
  },
  fieldDomainsList: {
    "zh-CN": "域名列表（多个域名用逗号、空格或换行分隔）",
    "en-US": "Domains (separated by commas, spaces, or newlines)",
  },
  fieldCaEnv: {
    "zh-CN": "CA 环境",
    "en-US": "CA Environment",
  },
  fieldChallengeType: {
    "zh-CN": "验证方式",
    "en-US": "Challenge Type",
  },
  fieldDnsProvider: {
    "zh-CN": "DNS 服务商",
    "en-US": "DNS Provider",
  },
  fieldSecretRef: {
    "zh-CN": "密钥库引用",
    "en-US": "Secret Vault Reference",
  },
  fieldAutoRenewByTasks: {
    "zh-CN": "由系统任务管理自动续期",
    "en-US": "Auto-renew via system task scheduler",
  },
  fieldRenewBeforeDays: {
    "zh-CN": "提前续期天数",
    "en-US": "Renew Before (Days)",
  },
  hintDns01: {
    "zh-CN": "DNS-01 凭据仅在验证期间从密钥库按需内存读取，严禁明文保存。",
    "en-US":
      "DNS-01 credentials are read on-demand in memory from the secret vault and never stored in plaintext.",
  },
  hintHttp01: {
    "zh-CN":
      "HTTP-01 需要公网 80 端口可达 MistyBerry Gateway 并正确响应 /.well-known/acme-challenge/。",
    "en-US":
      "HTTP-01 requires public port 80 access to MistyBerry Gateway for /.well-known/acme-challenge/.",
  },
  fieldCertPem: {
    "zh-CN": "证书 PEM",
    "en-US": "Certificate PEM",
  },
  fieldPrivateKeyPem: {
    "zh-CN": "私钥 PEM",
    "en-US": "Private Key PEM",
  },
  hintImportPem: {
    "zh-CN": "请粘贴匹配的未加密私钥。导入后无法从证书库查看私钥。",
    "en-US":
      "Paste the matching unencrypted private key. Private keys cannot be viewed after import.",
  },
  fieldSanDomainsOrIp: {
    "zh-CN": "SAN 域名或 IP 地址",
    "en-US": "SAN Domains or IP Addresses",
  },
  hintSelfSigned: {
    "zh-CN": "多个地址用逗号、空格或换行分隔。自签名证书适用于开发或内网环境。",
    "en-US":
      "Separate multiple entries with commas, spaces, or newlines. Suitable for dev or intranet use.",
  },
  fieldValidityDays: {
    "zh-CN": "有效期（天）",
    "en-US": "Validity (Days)",
  },
  scheduleModalTitle: {
    "zh-CN": "ACME 证书自动续期配置",
    "en-US": "ACME Auto-Renewal Schedule",
  },
  scheduleSaveBtn: {
    "zh-CN": "保存配置",
    "en-US": "Save Settings",
  },
  scheduleLoadFailed: {
    "zh-CN": "读取自动续期配置失败",
    "en-US": "Failed to load auto-renewal schedule",
  },
  scheduleSaveFailed: {
    "zh-CN": "保存自动续期配置失败",
    "en-US": "Failed to save auto-renewal schedule",
  },
  scheduleUpdated: {
    "zh-CN": "证书自动续期巡检计划已更新",
    "en-US": "Certificate auto-renewal schedule updated",
  },
  scheduleEnableCheck: {
    "zh-CN": "启用自动续期巡检",
    "en-US": "Enable automatic renewal check",
  },
  scheduleTriggerKind: {
    "zh-CN": "触发方式",
    "en-US": "Trigger Mode",
  },
  scheduleKindInterval: {
    "zh-CN": "固定间隔",
    "en-US": "Fixed Interval",
  },
  scheduleKindCron: {
    "zh-CN": "Cron 表达式",
    "en-US": "Cron Expression",
  },
  scheduleDefaultRenewDays: {
    "zh-CN": "默认提前续期天数",
    "en-US": "Default Renew Before (Days)",
  },
  scheduleIntervalSeconds: {
    "zh-CN": "巡检间隔（秒）",
    "en-US": "Check Interval (Seconds)",
  },
  scheduleTimeZone: {
    "zh-CN": "时区标识",
    "en-US": "Time Zone",
  },
  scheduleRuntimeSummary: {
    "zh-CN": "下次巡检：{nextRun} · 上次状态：{lastStatus} · 上次成功：{lastSuccess}",
    "en-US": "Next check: {nextRun} · Last status: {lastStatus} · Last succeeded: {lastSuccess}",
  },
  scheduleNeverRun: {
    "zh-CN": "尚未执行",
    "en-US": "Never run",
  },
  siteTitleEdit: {
    "zh-CN": "编辑反代站点",
    "en-US": "Edit Reverse Proxy Site",
  },
  siteTitleCreate: {
    "zh-CN": "新建反代站点",
    "en-US": "New Reverse Proxy Site",
  },
  siteAutoCertSuffix: {
    "zh-CN": "{name} 自动证书",
    "en-US": "{name} Auto Certificate",
  },
  siteSectionsAria: {
    "zh-CN": "站点配置分组",
    "en-US": "Site configuration sections",
  },
  siteSectionBasic: {
    "zh-CN": "基础与多域名",
    "en-US": "Basic & Domains",
  },
  siteSectionUpstream: {
    "zh-CN": "上游与子路由",
    "en-US": "Upstreams & Sub-routes",
  },
  siteSectionTls: {
    "zh-CN": "TLS 与自动证书",
    "en-US": "TLS & Auto Certificate",
  },
  siteSectionSecurity: {
    "zh-CN": "协议与安全策略",
    "en-US": "Protocols & Security",
  },
  placeholderSiteName: {
    "zh-CN": "内部工作台",
    "en-US": "Internal Workbench",
  },
  fieldPrimaryDomain: {
    "zh-CN": "主域名",
    "en-US": "Primary Domain",
  },
  fieldDomainAliases: {
    "zh-CN": "附加域名别名（多个域名用逗号、空格或换行分隔，支持 *.example.com）",
    "en-US": "Domain Aliases (separated by commas, spaces, or newlines; *.example.com supported)",
  },
  fieldListenPort: {
    "zh-CN": "监听端口",
    "en-US": "Listen Port",
  },
  fieldEnableSite: {
    "zh-CN": "启用站点",
    "en-US": "Enable site",
  },
  fieldDescription: {
    "zh-CN": "说明（可选）",
    "en-US": "Description (Optional)",
  },
  fieldPrimaryUpstream: {
    "zh-CN": "主上游地址",
    "en-US": "Primary Upstream URL",
  },
  fieldLbPolicy: {
    "zh-CN": "负载均衡策略",
    "en-US": "Load Balancing Policy",
  },
  fieldExtraUpstreams: {
    "zh-CN": "扩展负载均衡上游节点（每行一个无凭据 HTTP/HTTPS 源站）",
    "en-US": "Additional Upstream Nodes (one HTTP/HTTPS origin per line, without credentials)",
  },
  fieldConnectTimeout: {
    "zh-CN": "连接超时（秒）",
    "en-US": "Connect Timeout (s)",
  },
  fieldReadWriteTimeout: {
    "zh-CN": "读写超时（秒）",
    "en-US": "Read/Write Timeout (s)",
  },
  fieldPreserveHost: {
    "zh-CN": "保留原始 Host 请求头",
    "en-US": "Preserve original Host header",
  },
  fieldTlsSkipVerify: {
    "zh-CN": "跳过上游自签 TLS 校验",
    "en-US": "Skip upstream TLS verification",
  },
  subRoutesTitle: {
    "zh-CN": "路径分流子路由（最长前缀匹配）",
    "en-US": "Path Sub-routes (Longest prefix match)",
  },
  addSubRoute: {
    "zh-CN": "添加子路由",
    "en-US": "Add Sub-route",
  },
  noSubRoutesHint: {
    "zh-CN": "未配置子路由时所有请求转发至主上游。",
    "en-US": "All requests forward to the primary upstream when no sub-routes are configured.",
  },
  fieldStripPrefix: {
    "zh-CN": "剥离前缀",
    "en-US": "Strip prefix",
  },
  fieldZeroBuffer: {
    "zh-CN": "零缓冲",
    "en-US": "No buffer",
  },
  removeSubRoute: {
    "zh-CN": "移除子路由",
    "en-US": "Remove sub-route",
  },
  fieldEnableTls: {
    "zh-CN": "启用 TLS",
    "en-US": "Enable TLS",
  },
  fieldForceHttps: {
    "zh-CN": "强制跳转 HTTPS",
    "en-US": "Force HTTPS redirect",
  },
  fieldEnableHttp3: {
    "zh-CN": "启用 HTTP/3 (QUIC)",
    "en-US": "Enable HTTP/3 (QUIC)",
  },
  fieldEnableHsts: {
    "zh-CN": "下发 HSTS 安全头",
    "en-US": "Send HSTS security header",
  },
  fieldAutoAcmeOnSave: {
    "zh-CN": "保存时自动申请 ACME 域名证书并交由系统「任务管理」到期自动续期",
    "en-US": "Automatically request ACME certificate on save and schedule renewal via Tasks",
  },
  fieldBindExistingCert: {
    "zh-CN": "绑定已有 SSL 证书",
    "en-US": "Bind Existing SSL Certificate",
  },
  certUnbound: {
    "zh-CN": "未绑定证书",
    "en-US": "No certificate bound",
  },
  certSuffixAcme: {
    "zh-CN": "（ACME 自动）",
    "en-US": " (ACME Auto)",
  },
  certSuffixExpired: {
    "zh-CN": "（已过期）",
    "en-US": " (Expired)",
  },
  fieldMaxBodyMb: {
    "zh-CN": "请求体上限（MB）",
    "en-US": "Max Request Body (MB)",
  },
  fieldEnableWs: {
    "zh-CN": "支持 WebSocket",
    "en-US": "Enable WebSocket",
  },
  fieldSseZeroBuffer: {
    "zh-CN": "SSE/AI 流式零缓冲",
    "en-US": "SSE/AI streaming unbuffered",
  },
  fieldCompression: {
    "zh-CN": "响应压缩 (Zstd/Gzip)",
    "en-US": "Response compression (Zstd/Gzip)",
  },
  fieldAllowCidrs: {
    "zh-CN": "IP 允许白名单（CIDR，每行一个，留空不限制）",
    "en-US": "IP Allowlist (CIDR, one per line; leave empty for unrestricted)",
  },
  fieldDenyCidrs: {
    "zh-CN": "IP 封禁黑名单（CIDR，每行一个）",
    "en-US": "IP Denylist (CIDR, one per line)",
  },
  fieldEnableCors: {
    "zh-CN": "启用 CORS 跨域策略",
    "en-US": "Enable CORS policy",
  },
  fieldCorsOrigins: {
    "zh-CN": "允许源 (Allow-Origin)",
    "en-US": "Allow-Origin",
  },
  placeholderCorsOrigins: {
    "zh-CN": "* 或 https://app.example.com",
    "en-US": "* or https://app.example.com",
  },
  fieldCorsMethods: {
    "zh-CN": "允许方法 (Allow-Methods)",
    "en-US": "Allow-Methods",
  },
  fieldCorsHeaders: {
    "zh-CN": "允许请求头 (Allow-Headers)",
    "en-US": "Allow-Headers",
  },
  fieldCorsCredentials: {
    "zh-CN": "允许携带凭据 (Credentials)",
    "en-US": "Allow Credentials",
  },
  customReqHeaders: {
    "zh-CN": "自定义请求头",
    "en-US": "Custom Request Headers",
  },
  customResHeaders: {
    "zh-CN": "自定义响应头",
    "en-US": "Custom Response Headers",
  },
  addBtn: {
    "zh-CN": "添加",
    "en-US": "Add",
  },
  removeReqHeader: {
    "zh-CN": "移除请求头",
    "en-US": "Remove request header",
  },
  removeResHeader: {
    "zh-CN": "移除响应头",
    "en-US": "Remove response header",
  },
  valInvalidDomain: {
    "zh-CN": "请输入有效域名或 IPv4 地址，不含协议、端口或路径",
    "en-US": "Enter a valid domain or IPv4 address without scheme, port, or path",
  },
  valWildcardNeedsDns01: {
    "zh-CN": "当前验证方式不支持泛域名，请切换为 DNS-01 验证",
    "en-US": "Wildcard domains require DNS-01 validation",
  },
  valWildcardFormat: {
    "zh-CN": "泛域名必须为 *.example.com 形式",
    "en-US": "Wildcard domain must match *.example.com",
  },
  valInvalidUpstream: {
    "zh-CN": "上游地址应为 HTTP 或 HTTPS 源站，不含凭据、路径或参数",
    "en-US": "Upstream URL must be an HTTP/HTTPS origin without credentials, path, or query",
  },
  valEnterSiteName: {
    "zh-CN": "请输入站点名称",
    "en-US": "Enter a site name",
  },
  valListenPortRange: {
    "zh-CN": "监听端口必须为 1 至 65535 的整数",
    "en-US": "Listen port must be an integer between 1 and 65535",
  },
  valForceHttpsPort: {
    "zh-CN": "强制 HTTPS 需要使用非 80 端口",
    "en-US": "Force HTTPS requires a listen port other than 80",
  },
  valMaxBodyRange: {
    "zh-CN": "请求体上限必须为 1 至 65536 MB 的整数",
    "en-US": "Max body size must be an integer between 1 and 65536 MB",
  },
  valConnectTimeoutRange: {
    "zh-CN": "连接超时必须为 1 至 300 秒的整数",
    "en-US": "Connect timeout must be an integer between 1 and 300 seconds",
  },
  valReadWriteTimeoutRange: {
    "zh-CN": "读写超时必须为 1 至 3600 秒的整数",
    "en-US": "Read/write timeout must be an integer between 1 and 3600 seconds",
  },
  valHeaderLabelReq: {
    "zh-CN": "请求头",
    "en-US": "Request header",
  },
  valHeaderLabelRes: {
    "zh-CN": "响应头",
    "en-US": "Response header",
  },
  valInvalidHeaderName: {
    "zh-CN": "{label}名称不合法或属于受保护头部：{key}",
    "en-US": "{label} name is invalid or protected: {key}",
  },
  valInvalidHeaderValue: {
    "zh-CN": "{label} {key} 的值包含非法控制字符或注入符号",
    "en-US": "{label} {key} value contains illegal control or injection characters",
  },
  valInvalidRoutePrefix: {
    "zh-CN": "子路由前缀不合法：{prefix}",
    "en-US": "Invalid sub-route prefix: {prefix}",
  },
  valRouteNeedsUpstream: {
    "zh-CN": "子路由 {prefix} 至少需要一个上游地址",
    "en-US": "Sub-route {prefix} requires at least one upstream URL",
  },
  valCorsWildcardCredentials: {
    "zh-CN": "启用 CORS 凭据时不允许使用通配源 *",
    "en-US": "Wildcard origin * is not allowed when CORS credentials are enabled",
  },
  valSelfSignedRequired: {
    "zh-CN": "请填写证书名称及至少一个域名或 IP 地址",
    "en-US": "Enter a certificate name and at least one domain or IP address",
  },
  valSanLimit: {
    "zh-CN": "SAN 最多允许 100 个域名或 IP 地址",
    "en-US": "SAN allows at most 100 domains or IP addresses",
  },
  valValidityDaysRange: {
    "zh-CN": "有效期必须为 1 至 3650 天的整数",
    "en-US": "Validity must be an integer between 1 and 3650 days",
  },
  valEnterCertName: {
    "zh-CN": "请输入证书名称",
    "en-US": "Enter a certificate name",
  },
  valInvalidAcmeEmail: {
    "zh-CN": "请输入有效的 ACME 联系邮箱",
    "en-US": "Enter a valid ACME contact email",
  },
  valAcmeDomainRequired: {
    "zh-CN": "请填写至少一个需要签发证书的域名",
    "en-US": "Enter at least one domain for certificate issuance",
  },
  valAcmeDomainLimit: {
    "zh-CN": "单张 ACME 证书最多允许 100 个域名",
    "en-US": "An ACME certificate allows at most 100 domains",
  },
  valRenewBeforeRange: {
    "zh-CN": "提前续期天数必须为 1 至 89 的整数",
    "en-US": "Renew-before days must be an integer between 1 and 89",
  },
  valDns01SecretRef: {
    "zh-CN": "DNS-01 验证必须选择或填写有效的密钥库引用路径",
    "en-US": "DNS-01 validation requires a valid secret vault reference path",
  },
  valPemRequired: {
    "zh-CN": "请粘贴完整的 PEM 证书与对应的未加密私钥",
    "en-US": "Paste a complete PEM certificate and matching unencrypted private key",
  },
});

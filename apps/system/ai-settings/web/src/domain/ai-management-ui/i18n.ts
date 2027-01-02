import { createTranslator } from "@mistyberry/desktop-sdk";

export const t = createTranslator({
  navRouting: { "zh-CN": "能力路由", "en-US": "Capability routing" },
  routingUnavailable: {
    "zh-CN": "当前桌面无法打开路由功能。",
    "en-US": "Routing is unavailable on this desktop.",
  },
  navLimits: { "zh-CN": "设置限额", "en-US": "Set limits" },
  limitsUnavailable: {
    "zh-CN": "无法打开限额设置，请检查管理员权限。",
    "en-US": "Cannot open limits. Check administrator access.",
  },
  appName: { "zh-CN": "AI 配置", "en-US": "AI Settings" },
  sidebarNavAria: { "zh-CN": "AI 配置分类导航", "en-US": "AI settings navigation" },
  navProviders: { "zh-CN": "AI 供应商与模型", "en-US": "AI Providers & Models" },
  navCli: { "zh-CN": "本机 CLI 引擎", "en-US": "Local CLI Engines" },
  backToProviders: { "zh-CN": "返回供应商列表", "en-US": "Back to providers" },
  backToCliEngines: { "zh-CN": "返回引擎列表", "en-US": "Back to CLI engines" },

  connectingSettings: { "zh-CN": "正在连接 AI 配置…", "en-US": "Connecting to AI settings…" },
  refreshingSettings: { "zh-CN": "正在刷新 AI 配置…", "en-US": "Refreshing AI settings…" },
  savingSettings: { "zh-CN": "正在保存配置…", "en-US": "Saving settings…" },
  deletingProvider: { "zh-CN": "正在删除供应商…", "en-US": "Deleting provider…" },
  deletingModel: { "zh-CN": "正在删除模型…", "en-US": "Deleting model…" },
  processingBusy: { "zh-CN": "处理中…", "en-US": "Processing…" },
  loadFailedTitle: { "zh-CN": "AI 配置加载失败", "en-US": "Failed to load AI settings" },
  loadFailedDesc: {
    "zh-CN": "无法读取当前 AI 配置快照，请检查权限或稍后重试",
    "en-US": "Unable to load the AI settings snapshot. Check permissions or try again.",
  },
  retry: { "zh-CN": "重试", "en-US": "Retry" },
  noReadAccessTitle: {
    "zh-CN": "没有 AI 配置查看权限",
    "en-US": "No permission to view AI settings",
  },
  noReadAccessDesc: {
    "zh-CN": "请联系管理员为当前账号授权供应商或模型配置字段的读取权限",
    "en-US":
      "Ask an administrator to grant read access to providers, models, or local CLI engine settings.",
  },
  noProvidersTitle: { "zh-CN": "尚未接入供应商", "en-US": "No providers configured" },
  noProvidersDesc: {
    "zh-CN": "配置 API 协议、服务地址与受管密钥记录",
    "en-US": "Configure API protocols, base URLs, and managed secret records.",
  },
  noMatchingProvidersTitle: { "zh-CN": "未找到匹配供应商", "en-US": "No matching providers" },
  noMatchingProvidersDesc: {
    "zh-CN": "尝试更换关键词或清空搜索条件",
    "en-US": "Try another keyword or clear the search box.",
  },
  emptyWorkspaceNoProviderTitle: {
    "zh-CN": "先接入一个 AI 供应商",
    "en-US": "Add an AI provider first",
  },
  emptyWorkspaceSelectProviderTitle: {
    "zh-CN": "选择左侧供应商",
    "en-US": "Select a provider on the left",
  },
  emptyWorkspaceNoProviderDesc: {
    "zh-CN": "接入供应商后，即可在此处集中管理该供应商下的逻辑模型、能力标签与计费规则",
    "en-US":
      "Once a provider is added, manage its logical models, capability tags, and pricing rules here.",
  },
  emptyWorkspaceSelectProviderDesc: {
    "zh-CN": "在左侧列表中点选供应商，查看并维护该供应商关联的模型",
    "en-US": "Choose a provider from the list to view and maintain its models.",
  },
  noModelReadAccessTitle: {
    "zh-CN": "没有模型目录查看权限",
    "en-US": "No permission to view models",
  },
  noModelReadAccessDesc: {
    "zh-CN": "当前账号仅具备供应商查看权限，如需管理模型请联系管理员授权 models 字段",
    "en-US":
      "Your account can only view providers. Contact an administrator to request read access to models.",
  },
  noProviderModelsTitle: {
    "zh-CN": "当前供应商下尚未登记模型",
    "en-US": "No models registered for this provider",
  },
  noProviderModelsDesc: {
    "zh-CN": "为“{provider}”登记逻辑模型、能力声明与单价配置，保存后即可在测试台与业务中直接调用",
    "en-US":
      'Register logical models, capabilities, and pricing rules for "{provider}" to enable invocation.',
  },

  providersHeader: { "zh-CN": "供应商", "en-US": "Providers" },
  refresh: { "zh-CN": "刷新", "en-US": "Refresh" },
  loadingShort: { "zh-CN": "加载中", "en-US": "Loading" },
  createProvider: { "zh-CN": "接入供应商", "en-US": "Add Provider" },
  searchProviderPlaceholder: {
    "zh-CN": "搜索供应商名称或代码…",
    "en-US": "Search provider name or code…",
  },
  searchProviderAria: { "zh-CN": "搜索供应商", "en-US": "Search providers" },
  connectedProvidersAria: { "zh-CN": "已接入供应商", "en-US": "Connected providers" },
  providerDetailAria: { "zh-CN": "配置详情与模型", "en-US": "Configuration details and models" },
  modelCountBadge: { "zh-CN": "{count} 模型", "en-US": "{count} models" },
  itemCount: { "zh-CN": "{count} 项", "en-US": "{count} items" },
  credentialConfigured: { "zh-CN": "凭据：{ref}", "en-US": "Secret: {ref}" },
  credentialMissing: { "zh-CN": "未配置凭据", "en-US": "No secret configured" },
  timeoutSecondsMeta: { "zh-CN": "超时 {seconds}s", "en-US": "Timeout {seconds}s" },
  providerFieldRestricted: {
    "zh-CN": "当前账号未授权查看供应商详情字段，仅展示归属模型",
    "en-US": "Provider details are restricted for your account; showing associated models only.",
  },
  editProvider: { "zh-CN": "编辑供应商", "en-US": "Edit Provider" },
  viewProvider: { "zh-CN": "查看供应商", "en-US": "View Provider" },
  deleteProvider: { "zh-CN": "删除供应商", "en-US": "Delete Provider" },
  createProviderTitle: { "zh-CN": "新建供应商", "en-US": "New Provider" },
  createModelTitle: { "zh-CN": "新建模型", "en-US": "New Model" },
  editModelTitle: { "zh-CN": "编辑模型", "en-US": "Edit Model" },
  viewModelTitle: { "zh-CN": "查看模型", "en-US": "View Model" },
  deleteModelTitle: { "zh-CN": "删除模型", "en-US": "Delete Model" },
  deleteProviderTitle: { "zh-CN": "删除供应商", "en-US": "Delete Provider" },
  saveAction: { "zh-CN": "保存", "en-US": "Save" },
  closeAction: { "zh-CN": "关闭", "en-US": "Close" },
  deleteAction: { "zh-CN": "删除", "en-US": "Delete" },
  editAction: { "zh-CN": "编辑", "en-US": "Edit" },
  viewAction: { "zh-CN": "查看", "en-US": "View" },
  readOnlyLabel: { "zh-CN": "只读", "en-US": "Read-only" },

  confirmDeleteHeading: { "zh-CN": "确认删除“{id}”吗？", "en-US": 'Delete "{id}"?' },
  deleteBlockedByModelPermission: {
    "zh-CN":
      "该供应商下仍登记有 {count} 个模型，且当前账号没有模型编辑权限，请先移除关联模型或申请权限。",
    "en-US":
      "This provider still has {count} registered model(s), and your account lacks model edit permission. Remove dependent models or request permission first.",
  },
  deleteCascadeWarning: {
    "zh-CN": "该供应商下已登记 {count} 个模型，确认删除将一并移除这些模型并立即更新运行时配置。",
    "en-US":
      "This provider has {count} registered model(s). Deleting it will also remove those models and update runtime configuration immediately.",
  },
  deleteImmediateNotice: {
    "zh-CN": "保存后立即影响运行时配置，请先确认没有仍在使用的调用方引用。",
    "en-US":
      "This change takes effect immediately at runtime. Ensure no active callers depend on it.",
  },

  operationFailed: {
    "zh-CN": "操作未完成，请稍后重试",
    "en-US": "Operation could not be completed. Please try again.",
  },
  draftRetainedSuffix: {
    "zh-CN": "{message}（当前草稿已保留）",
    "en-US": "{message} (current draft retained)",
  },
  safeTotalOverflow: {
    "zh-CN": "记录总数超出浏览器安全分页范围",
    "en-US": "Total record count exceeds safe pagination bounds.",
  },
  loadSettingsFailed: { "zh-CN": "加载 AI 配置失败", "en-US": "Failed to load AI settings" },
  refreshSettingsFailed: { "zh-CN": "刷新 AI 配置失败", "en-US": "Failed to refresh AI settings" },
  settingsRefreshed: { "zh-CN": "已刷新最新 AI 配置", "en-US": "AI settings refreshed" },
  providerSaved: { "zh-CN": "供应商配置已保存", "en-US": "Provider settings saved" },
  modelSaved: { "zh-CN": "模型配置已保存", "en-US": "Model settings saved" },
  providerDeleted: { "zh-CN": "供应商已删除", "en-US": "Provider deleted" },
  modelDeleted: { "zh-CN": "模型已删除", "en-US": "Model deleted" },
  cliEngineSaved: {
    "zh-CN": "本机 CLI 引擎配置已保存",
    "en-US": "Local CLI engine settings saved",
  },
  saveSettingsFailed: { "zh-CN": "保存配置失败", "en-US": "Failed to save settings" },
  deleteFailed: { "zh-CN": "删除配置失败", "en-US": "Failed to delete item" },
  configChangedRetry: {
    "zh-CN": "配置已变化，请刷新后重试",
    "en-US": "Configuration changed. Please refresh and try again.",
  },
  noEditPermission: {
    "zh-CN": "当前账号没有编辑该配置的权限",
    "en-US": "Your account does not have permission to edit this section.",
  },
  noEditProviderPermission: {
    "zh-CN": "当前账号没有编辑供应商的权限",
    "en-US": "Your account does not have permission to edit providers.",
  },
  noEditProviderModelsPermission: {
    "zh-CN": "该供应商下仍有已登记模型，且当前账号没有编辑模型的权限",
    "en-US": "This provider still has registered models, and your account cannot edit models.",
  },
  noEditCliPermission: {
    "zh-CN": "当前账号没有编辑本机 CLI 引擎的权限",
    "en-US": "Your account does not have permission to edit local CLI engines.",
  },
  conflictTitle: { "zh-CN": "配置版本冲突", "en-US": "Configuration Version Conflict" },
  conflictContent: {
    "zh-CN": "配置已被其他管理员更新，当前草稿已保留。是否立即刷新最新配置版本？",
    "en-US":
      "Settings were updated by another administrator. Your current draft is preserved. Refresh to the latest version now?",
  },
  refreshLatestVersion: { "zh-CN": "刷新最新版本", "en-US": "Refresh Latest Version" },
  keepDraft: { "zh-CN": "保留当前状态", "en-US": "Keep Current Draft" },
  conflictVersionRefreshed: {
    "zh-CN": "已刷新到最新配置版本，请检查当前草稿后再次保存",
    "en-US": "Refreshed to the latest version. Review your draft and save again.",
  },
  loadSecretRecordsFailed: {
    "zh-CN": "加载密钥记录失败",
    "en-US": "Failed to load secret records",
  },
  secretRecordsRefreshed: {
    "zh-CN": "密钥记录目录已刷新",
    "en-US": "Secret record directory refreshed",
  },
  cliProbeFailed: {
    "zh-CN": "探测本机 CLI 引擎失败",
    "en-US": "Failed to probe local CLI engines",
  },
  cliCatalogFailed: {
    "zh-CN": "读取本机 CLI 模型目录失败",
    "en-US": "Failed to discover local CLI catalog",
  },
  cliProbeRefreshed: {
    "zh-CN": "本机 CLI 引擎状态已刷新",
    "en-US": "Local CLI engine status refreshed",
  },
  loadCliExtensionsFailed: {
    "zh-CN": "读取 CLI 扩展目录失败",
    "en-US": "Failed to load CLI extensions",
  },
  cliExtensionActionFailed: {
    "zh-CN": "执行 CLI 扩展操作失败",
    "en-US": "CLI extension operation failed",
  },
  cliExtensionActionSucceeded: {
    "zh-CN": "CLI 扩展操作已生效",
    "en-US": "CLI extension updated",
  },
  missingExtensionReviewId: {
    "zh-CN": "未收到一次性预览确认码，请刷新后重试",
    "en-US": "Missing one-time preview review token. Please refresh and try again.",
  },
  missingLifecycleReviewId: {
    "zh-CN": "未收到生命周期预览确认码，请刷新后重试",
    "en-US": "Missing lifecycle preview review token. Please refresh and try again.",
  },

  providerModelsAria: { "zh-CN": "供应商模型列表", "en-US": "Provider model list" },
  modelListTitle: { "zh-CN": "模型列表", "en-US": "Models" },
  registerModel: { "zh-CN": "登记模型", "en-US": "Register Model" },
  rowActionsAria: { "zh-CN": "行操作", "en-US": "Row actions" },
  colModel: { "zh-CN": "模型", "en-US": "Model" },
  colCapabilities: { "zh-CN": "能力", "en-US": "Capabilities" },
  colPricing: { "zh-CN": "计费配置", "en-US": "Pricing" },
  colMaxConcurrent: { "zh-CN": "每身份并发", "en-US": "Concurrency / ID" },
  colRpm: { "zh-CN": "每身份 RPM", "en-US": "RPM / ID" },
  colStatus: { "zh-CN": "状态", "en-US": "Status" },
  colActions: { "zh-CN": "操作", "en-US": "Actions" },
  pricingModeTiered: { "zh-CN": "阶梯", "en-US": "Tiered" },
  pricingModeScheduled: { "zh-CN": "分时", "en-US": "Scheduled" },
  pricingModeToken: { "zh-CN": "Token", "en-US": "Token" },
  pricingVector: { "zh-CN": "向量 · {currency}", "en-US": "Embedding · {currency}" },
  pricingSpeech: { "zh-CN": "语音 · {currency}", "en-US": "Speech · {currency}" },
  pricingMedia: { "zh-CN": "媒体 · {currency}", "en-US": "Media · {currency}" },
  pricingMediaPlain: { "zh-CN": "媒体", "en-US": "Media" },
  pricingUnconfigured: { "zh-CN": "未配置", "en-US": "Not configured" },

  cliEngineListAria: { "zh-CN": "本机 CLI 引擎列表", "en-US": "Local CLI engine list" },
  cliDisabled: { "zh-CN": "已停用", "en-US": "Disabled" },
  cliReady: { "zh-CN": "已就绪", "en-US": "Ready" },
  cliProbing: { "zh-CN": "探测中…", "en-US": "Probing…" },
  cliNotReady: { "zh-CN": "未就绪", "en-US": "Not ready" },
  cliBinaryMissing: { "zh-CN": "未探测到二进制", "en-US": "Binary not found" },
  cliLoginRequiredBadge: { "zh-CN": "需宿主机登录", "en-US": "Host login required" },
  cliNotSampled: { "zh-CN": "尚未采样", "en-US": "Not sampled" },
  cliDailyCache: { "zh-CN": "当日缓存", "en-US": "Daily cache" },
  cliLiveSample: { "zh-CN": "实时采样", "en-US": "Live sample" },
  cliAutoDetectPath: {
    "zh-CN": "自动探测系统与用户路径",
    "en-US": "Auto-detect system and user paths",
  },
  cliVersionLabel: { "zh-CN": "版本 {version}", "en-US": "Version {version}" },
  cliReprobe: { "zh-CN": "重新探测", "en-US": "Re-probe" },
  cliConfigureEngine: { "zh-CN": "配置引擎", "en-US": "Configure Engine" },
  cliViewConfig: { "zh-CN": "查看配置", "en-US": "View Config" },
  cliCatalogHeading: {
    "zh-CN": "账号状态、订阅余量与模型目录",
    "en-US": "Account Status, Quotas & Model Catalog",
  },
  cliProtocolBadge: { "zh-CN": "协议 {protocol}", "en-US": "Protocol {protocol}" },
  cliSubscriptionBadge: { "zh-CN": "订阅 {accountType}", "en-US": "Plan {accountType}" },
  loadingCliCatalog: {
    "zh-CN": "正在读取本机 CLI 模型目录与配额快照…",
    "en-US": "Loading local CLI model catalog and quota snapshot…",
  },
  cliQuotaHeading: { "zh-CN": "订阅额度窗口", "en-US": "Quota Windows" },
  cliLoginRequiredHint: {
    "zh-CN": "当前宿主机账号尚未登录该 CLI，完成后点击“重新探测”即可同步额度",
    "en-US":
      "Host account is not signed into this CLI yet. Sign in and click Re-probe to sync quotas.",
  },
  cliNoQuotaReported: {
    "zh-CN": "当前引擎或订阅层级未上报额度窗口",
    "en-US": "No quota windows reported for this engine or subscription tier.",
  },
  cliQuotaResetAt: { "zh-CN": "重置：{time}", "en-US": "Resets: {time}" },
  cliDiscoveredModelsHeading: {
    "zh-CN": "已发现模型与执行模式",
    "en-US": "Discovered Models & Modes",
  },
  cliModelCountLabel: { "zh-CN": "{count} 个模型", "en-US": "{count} models" },
  cliExecutionModesLabel: { "zh-CN": "执行模式：", "en-US": "Modes:" },
  cliNoModelsDiscovered: {
    "zh-CN": "暂未发现可选模型，请确认本机已安装且已完成账号登录",
    "en-US": "No models discovered yet. Ensure the CLI is installed and signed in.",
  },
  cliDefaultBadge: { "zh-CN": "默认", "en-US": "Default" },
  cliExtensionsHeading: {
    "zh-CN": "账号级 CLI 扩展管理",
    "en-US": "Account-Level CLI Extensions",
  },
  cliExtensionTabsAria: { "zh-CN": "CLI 扩展类别", "en-US": "CLI extension categories" },
  cliExtTabMcp: { "zh-CN": "MCP 服务", "en-US": "MCP Servers" },
  cliExtTabPlugin: { "zh-CN": "CLI 插件", "en-US": "CLI Plugins" },
  cliExtTabHook: { "zh-CN": "生命周期钩子", "en-US": "Lifecycle Hooks" },
  cliExtensionsDesc: {
    "zh-CN":
      "管理当前宿主机账号下的全局 CLI MCP 服务、插件与钩子；MistyBerry Agent 与 MistyBerry Code 通过内部协议共享此配置与当日缓存。",
    "en-US":
      "Manage global CLI MCP servers, plugins, and hooks for the current host account; shared by MistyBerry Agent and MistyBerry Code.",
  },
  loadingCliExtensions: { "zh-CN": "正在读取扩展目录…", "en-US": "Loading extension catalog…" },
  noCliExtensionsTitle: {
    "zh-CN": "当前类别下暂无已登记的 CLI 扩展条目",
    "en-US": "No CLI extensions registered in this category",
  },
  cliExtColName: { "zh-CN": "扩展标识", "en-US": "Extension" },
  cliExtColType: { "zh-CN": "类型 / 来源", "en-US": "Transport / Source" },
  cliExtColStatus: { "zh-CN": "状态", "en-US": "Status" },
  cliExtColActions: { "zh-CN": "操作", "en-US": "Actions" },
  cliEnableAction: { "zh-CN": "启用", "en-US": "Enable" },
  cliDisableAction: { "zh-CN": "停用", "en-US": "Disable" },
  cliInstallAction: { "zh-CN": "安装", "en-US": "Install" },
  cliRemoveAction: { "zh-CN": "移除", "en-US": "Remove" },
  cliConfigModalEditTitle: { "zh-CN": "配置 {title}", "en-US": "Configure {title}" },
  cliConfigModalViewTitle: { "zh-CN": "查看 {title}", "en-US": "View {title}" },
  cliSaveConfig: { "zh-CN": "保存配置", "en-US": "Save Config" },
  cliFieldCode: { "zh-CN": "引擎代码", "en-US": "Engine Code" },
  cliFieldDisplayName: { "zh-CN": "显示名称", "en-US": "Display Name" },
  cliDisplayNamePlaceholder: { "zh-CN": "例如 Antigravity CLI", "en-US": "e.g. Antigravity CLI" },
  cliFieldExecutablePath: {
    "zh-CN": "可执行文件绝对路径覆盖（留空则自动探测）",
    "en-US": "Executable Absolute Path Override (leave blank for auto-detect)",
  },
  cliExecutablePathPlaceholder: {
    "zh-CN": "例如 /usr/local/bin/agy",
    "en-US": "e.g. /usr/local/bin/agy",
  },
  cliExecutablePathHint: {
    "zh-CN": "留空时按宿主用户 PATH 与常见安装目录自动定位，并校验二进制归属权限",
    "en-US":
      "When blank, locates binary via user PATH and standard directories while verifying ownership.",
  },
  cliEnableSwitchLabel: {
    "zh-CN": "启用该本机 CLI 引擎（停用后 MistyBerry Agent 与 MistyBerry Code 将禁止调用）",
    "en-US":
      "Enable this local CLI engine (disabling blocks invocation from MistyBerry Agent and MistyBerry Code)",
  },
  cliConfirmInstallTitle: {
    "zh-CN": "确认安装 CLI 扩展",
    "en-US": "Confirm CLI Extension Install",
  },
  cliConfirmRemoveTitle: {
    "zh-CN": "确认移除 CLI 扩展",
    "en-US": "Confirm CLI Extension Removal",
  },
  cliConfirmEnableTitle: {
    "zh-CN": "确认启用 CLI 扩展",
    "en-US": "Confirm CLI Extension Enable",
  },
  cliConfirmDisableTitle: {
    "zh-CN": "确认停用 CLI 扩展",
    "en-US": "Confirm CLI Extension Disable",
  },
  cliConfirmExecute: { "zh-CN": "确认执行", "en-US": "Confirm" },
  cliPendingInstallSummary: {
    "zh-CN": "即将对 {engine} 的 {kind} 扩展“{name}”执行受控安装",
    "en-US": 'About to perform controlled install for {kind} extension "{name}" on {engine}',
  },
  cliPendingRemoveSummary: {
    "zh-CN": "即将对 {engine} 的 {kind} 扩展“{name}”执行移除",
    "en-US": 'About to remove {kind} extension "{name}" on {engine}',
  },
  cliPendingEnableSummary: {
    "zh-CN": "即将对 {engine} 的 {kind} 扩展“{name}”执行启用",
    "en-US": 'About to enable {kind} extension "{name}" on {engine}',
  },
  cliPendingDisableSummary: {
    "zh-CN": "即将对 {engine} 的 {kind} 扩展“{name}”执行停用",
    "en-US": 'About to disable {kind} extension "{name}" on {engine}',
  },
  cliReviewTicketPrefix: { "zh-CN": "一次性复核凭据：", "en-US": "One-time review ticket: " },
  cliReviewTicketSuffix: {
    "zh-CN": "（5 分钟内有效，执行后自动写入审计并刷新当日 CLI 缓存）",
    "en-US": " (valid for 5 minutes; writes audit record and refreshes daily CLI cache)",
  },

  fieldProviderCode: { "zh-CN": "供应商代码", "en-US": "Provider Code" },
  providerCodeHint: {
    "zh-CN": "创建后不可更改，用于模型归属与引用",
    "en-US": "Immutable after creation; used for model association and references.",
  },
  fieldDisplayName: { "zh-CN": "显示名称", "en-US": "Display Name" },
  providerDisplayNamePlaceholder: {
    "zh-CN": "例如：OpenAI 主账号",
    "en-US": "e.g. OpenAI Primary",
  },
  fieldBaseUrl: { "zh-CN": "基础地址", "en-US": "Base URL" },
  baseUrlHintArk: {
    "zh-CN": "火山方舟使用 https://ark.cn-beijing.volces.com/",
    "en-US": "Use https://ark.cn-beijing.volces.com/ for Volcengine Ark.",
  },
  baseUrlHintDashscope: {
    "zh-CN": "阿里云百炼使用 https://dashscope.aliyuncs.com/ 或国际站地址",
    "en-US": "Use https://dashscope.aliyuncs.com/ or international endpoint for Alibaba Bailian.",
  },
  baseUrlHintSpeech: {
    "zh-CN": "火山语音使用 https://openspeech.bytedance.com/，密钥需已开通对应语音资源",
    "en-US":
      "Use https://openspeech.bytedance.com/ for Volcengine Speech with enabled speech resources.",
  },
  baseUrlHintDefault: {
    "zh-CN": "填写包含 API 基础路径的地址，例如 https://api.openai.com/v1；系统会追加调用路径",
    "en-US": "Enter the base URL including API version path, e.g. https://api.openai.com/v1.",
  },
  fieldProtocol: { "zh-CN": "协议", "en-US": "Protocol" },
  protocolOpenAi: { "zh-CN": "OpenAI 兼容", "en-US": "OpenAI Compatible" },
  protocolArk: { "zh-CN": "火山方舟", "en-US": "Volcengine Ark" },
  protocolDashscope: { "zh-CN": "阿里云百炼", "en-US": "Alibaba Bailian" },
  protocolSpeech: { "zh-CN": "火山语音", "en-US": "Volcengine Speech" },
  fieldSecretRecord: { "zh-CN": "API Key 密钥记录", "en-US": "API Key Secret Record" },
  selectSecretRecordPlaceholder: { "zh-CN": "请选择密钥记录", "en-US": "Select a secret record" },
  refreshSecretRecordAria: {
    "zh-CN": "刷新 API Key 密钥记录",
    "en-US": "Refresh API Key secret records",
  },
  secretRecordHint: {
    "zh-CN": "在“密钥管理 → 服务密钥”中创建记录并填写固定字段 apiKey，再返回此处刷新",
    "en-US":
      "Create a service secret with an apiKey field in Secret Management, then click Refresh here.",
  },
  secretRecordMissingNotice: {
    "zh-CN": "当前引用不在最新目录中，本次不修改即可继续保留",
    "en-US": "Current reference is not in the latest directory; leave unchanged to retain it.",
  },
  fieldTimeoutSeconds: { "zh-CN": "请求超时（秒）", "en-US": "Request Timeout (seconds)" },
  speechFixedTimeoutHint: {
    "zh-CN": "语音合成当前使用固定 120 秒超时",
    "en-US": "Speech synthesis uses a fixed 120-second timeout.",
  },
  fieldMaxDataImageBytes: {
    "zh-CN": "Data Image 上限（字节）",
    "en-US": "Max Data Image Size (bytes)",
  },
  fieldRuntimeStatus: { "zh-CN": "运行状态", "en-US": "Runtime Status" },
  enableProviderLabel: { "zh-CN": "启用供应商", "en-US": "Enable provider" },
  fieldTestEndpoint: { "zh-CN": "测试端点", "en-US": "Test Endpoint" },
  allowInsecureHttpLabel: { "zh-CN": "允许受控 HTTP", "en-US": "Allow controlled HTTP" },
  allowInsecureHttpHint: {
    "zh-CN": "仍受服务端全局安全开关限制",
    "en-US": "Subject to server-side global security switch.",
  },
  fieldModelId: { "zh-CN": "逻辑模型 ID", "en-US": "Logical Model ID" },
  modelIdHint: {
    "zh-CN": "调用方与测试台引用的稳定标识，创建后不可更改",
    "en-US": "Stable identifier referenced by callers and Playground; immutable after creation.",
  },
  fieldModelProvider: { "zh-CN": "所属供应商", "en-US": "Provider" },
  selectProviderOption: { "zh-CN": "选择已接入供应商", "en-US": "Select a connected provider" },
  fieldUpstreamModel: { "zh-CN": "上游模型 ID", "en-US": "Upstream Model ID" },
  upstreamSpeechHint: {
    "zh-CN": "语音资源标识，当前支持 seed-tts-2.0",
    "en-US": "Speech resource ID; currently supports seed-tts-2.0.",
  },
  upstreamDefaultHint: {
    "zh-CN": "发送给供应商接口的真实模型标识",
    "en-US": "Actual model identifier sent to the upstream provider API.",
  },
  fieldMaxOutputTokenParam: {
    "zh-CN": "输出上限参数",
    "en-US": "Max Output Token Parameter",
  },
  maxTokensStandardOption: {
    "zh-CN": "标准兼容（max_tokens）",
    "en-US": "Standard compatible (max_tokens)",
  },
  maxCompletionTokensOption: {
    "zh-CN": "新版 OpenAI（max_completion_tokens）",
    "en-US": "Modern OpenAI (max_completion_tokens)",
  },
  maxOutputTokenParamHint: {
    "zh-CN": "用于兼容供应商 API 限制输出 Token；默认使用新版 OpenAI 参数",
    "en-US":
      "Controls output token limit parameter sent to provider APIs; defaults to max_completion_tokens.",
  },
  fieldModelCapabilities: { "zh-CN": "模型能力", "en-US": "Model Capabilities" },
  supportedCapabilitiesAria: { "zh-CN": "支持能力", "en-US": "Supported capabilities" },
  fieldEmbeddingProtocol: { "zh-CN": "向量接口协议", "en-US": "Embedding Protocol" },
  embeddingProtocolCompat: {
    "zh-CN": "兼容多模态（旧配置）",
    "en-US": "Multimodal compatible (legacy)",
  },
  embeddingProtocolArkText: {
    "zh-CN": "方舟文本向量（/api/v3/embeddings）",
    "en-US": "Ark text embeddings (/api/v3/embeddings)",
  },
  embeddingProtocolArkMultimodal: {
    "zh-CN": "方舟多模态向量",
    "en-US": "Ark multimodal embeddings",
  },
  embeddingProtocolArkHint: {
    "zh-CN": "文本协议仅接受纯文本，不发送维度、指令、稀疏或多向量参数",
    "en-US":
      "Text protocol accepts plain text only without dimension, instruction, or sparse parameters.",
  },
  embeddingProtocolOpenAiValue: {
    "zh-CN": "OpenAI 标准文本向量（/embeddings）",
    "en-US": "Standard OpenAI text embeddings (/embeddings)",
  },
  embeddingProtocolOpenAiHint: {
    "zh-CN": "固定调用标准 OpenAI /embeddings 文本向量接口并按模型原生维度返回",
    "en-US": "Calls standard OpenAI /embeddings endpoint and returns native model dimensions.",
  },
  fieldMaxConcurrent: { "zh-CN": "每身份最大并发", "en-US": "Max Concurrency per Identity" },
  maxConcurrentHint: {
    "zh-CN": "每个调用身份单独计算并发分区",
    "en-US": "Concurrency quota partitioned per caller identity.",
  },
  fieldRpm: { "zh-CN": "每身份每分钟请求", "en-US": "Requests per Minute per Identity" },
  rpmHint: {
    "zh-CN": "每个调用身份单独计算 RPM 分区",
    "en-US": "RPM quota partitioned per caller identity.",
  },
  enableModelLabel: { "zh-CN": "启用模型", "en-US": "Enable model" },

  capText: { "zh-CN": "文本生成", "en-US": "Text Generation" },
  capVision: { "zh-CN": "图片理解", "en-US": "Vision" },
  capStreaming: { "zh-CN": "流式响应", "en-US": "Streaming" },
  capThinking: { "zh-CN": "思考推理", "en-US": "Reasoning" },
  capStructuredOutput: { "zh-CN": "结构化输出", "en-US": "Structured Output" },
  capToolCalls: { "zh-CN": "工具调用", "en-US": "Tool Calls" },
  capEmbedding: { "zh-CN": "向量", "en-US": "Embedding" },
  capTranslation: { "zh-CN": "文本翻译", "en-US": "Translation" },
  capImageGeneration: { "zh-CN": "图片生成", "en-US": "Image Generation" },
  capThreeDGeneration: { "zh-CN": "3D 生成", "en-US": "3D Generation" },
  capVideo: { "zh-CN": "视频生成", "en-US": "Video Generation" },
  capSpeechSynthesis: { "zh-CN": "语音合成", "en-US": "Speech Synthesis" },

  tokenPricingTitle: { "zh-CN": "Token 成本估算", "en-US": "Token Cost Estimation" },
  tokenPricingDesc: {
    "zh-CN": "按每百万 Tokens 配置上游成本，仅用于后端估算，不代表客户售价",
    "en-US": "Configure upstream cost per 1M tokens for backend estimation only.",
  },
  enableTokenPricing: { "zh-CN": "启用 Token 成本估算", "en-US": "Enable Token cost estimation" },
  fieldTokenPricingMode: { "zh-CN": "Token 计价方式", "en-US": "Token Pricing Mode" },
  pricingModeFixedOption: { "zh-CN": "固定价格", "en-US": "Fixed Price" },
  pricingModeScheduledOption: { "zh-CN": "按时段计价", "en-US": "Time-of-Use Pricing" },
  pricingModeTieredOption: {
    "zh-CN": "按输入 Token 阶梯计价",
    "en-US": "Input Token Tiered Pricing",
  },
  defaultPriceHeading: { "zh-CN": "默认价格", "en-US": "Default Price" },
  pricingCurrencyHeading: { "zh-CN": "计价币种", "en-US": "Pricing Currency" },
  fixedPriceHeading: { "zh-CN": "固定价格", "en-US": "Fixed Price" },
  scheduledFallbackHint: {
    "zh-CN": "未命中时段或遇到排除日期时使用",
    "en-US": "Used when outside defined periods or on excluded dates.",
  },
  tieredFallbackHint: {
    "zh-CN": "实际价格只按下方阶梯匹配，超最后上界时标记未知",
    "en-US": "Matched strictly by tiers below; marked unknown if exceeding highest tier.",
  },
  fieldCurrency: { "zh-CN": "币种", "en-US": "Currency" },
  customCurrencyOption: { "zh-CN": "其他三位币种", "en-US": "Other 3-letter currency" },
  fieldCustomCurrency: { "zh-CN": "自定义币种代码", "en-US": "Custom Currency Code" },
  customCurrencyPlaceholder: { "zh-CN": "例如 AUD", "en-US": "e.g. AUD" },
  fieldCacheHitPrice: {
    "zh-CN": "缓存命中输入价（每百万 Tokens）",
    "en-US": "Cache Hit Input Price (per 1M Tokens)",
  },
  fieldCacheMissPrice: {
    "zh-CN": "缓存未命中输入价（每百万 Tokens）",
    "en-US": "Cache Miss Input Price (per 1M Tokens)",
  },
  fieldOutputPrice: {
    "zh-CN": "输出价（每百万 Tokens）",
    "en-US": "Output Price (per 1M Tokens)",
  },
  pricePlaceholderHit: { "zh-CN": "例如 0.125", "en-US": "e.g. 0.125" },
  pricePlaceholderMiss: { "zh-CN": "例如 1.25", "en-US": "e.g. 1.25" },
  pricePlaceholderOut: { "zh-CN": "例如 10.50", "en-US": "e.g. 10.50" },
  pricePlaceholderHalf: { "zh-CN": "例如 0.5", "en-US": "e.g. 0.5" },
  tokenPricingEmpty: {
    "zh-CN": "未配置时，调用记录的 Token 成本会标记为未知",
    "en-US": "When unconfigured, invocation token cost is recorded as unknown.",
  },

  scheduleRulesTitle: { "zh-CN": "时段规则", "en-US": "Time-of-Use Rules" },
  scheduleRulesDesc: {
    "zh-CN": "按请求发起时刻匹配时段；未命中规则时使用默认价格",
    "en-US": "Matched by request timestamp; falls back to default price when unmatched.",
  },
  addPeriod: { "zh-CN": "添加时段", "en-US": "Add Period" },
  fieldBillingTimeZone: { "zh-CN": "计价时区", "en-US": "Billing Time Zone" },
  timeZonePlaceholder: { "zh-CN": "例如 Asia/Shanghai", "en-US": "e.g. Asia/Shanghai" },
  billingTimeZoneHint: {
    "zh-CN": "填写 UTC 或 IANA 时区；星期与排除日期都按此时区解释",
    "en-US": "Enter UTC or an IANA time zone; weekdays and excluded dates use this zone.",
  },
  fieldExcludedDates: { "zh-CN": "排除日期", "en-US": "Excluded Dates" },
  excludedDatesHint: {
    "zh-CN": "每行或逗号分隔 YYYY-MM-DD。排除日全天使用默认价格，跨夜时段尾段也不例外",
    "en-US":
      "One YYYY-MM-DD per line or comma-separated. Excluded dates use default price all day.",
  },
  periodHeading: { "zh-CN": "时段 {index}", "en-US": "Period {index}" },
  unnamedPeriod: { "zh-CN": "未命名", "en-US": "Unnamed" },
  removePeriodAria: {
    "zh-CN": "删除时段 {index} {name}",
    "en-US": "Remove period {index} {name}",
  },
  fieldRuleName: { "zh-CN": "规则名称", "en-US": "Rule Name" },
  ruleNamePlaceholder: { "zh-CN": "例如 工作日晚高峰", "en-US": "e.g. Weekday Evening Peak" },
  fieldDaysOfWeek: { "zh-CN": "适用星期", "en-US": "Applicable Days" },
  weekday1: { "zh-CN": "周一", "en-US": "Mon" },
  weekday2: { "zh-CN": "周二", "en-US": "Tue" },
  weekday3: { "zh-CN": "周三", "en-US": "Wed" },
  weekday4: { "zh-CN": "周四", "en-US": "Thu" },
  weekday5: { "zh-CN": "周五", "en-US": "Fri" },
  weekday6: { "zh-CN": "周六", "en-US": "Sat" },
  weekday7: { "zh-CN": "周日", "en-US": "Sun" },
  fieldStartTime: { "zh-CN": "开始时间", "en-US": "Start Time" },
  fieldEndTime: { "zh-CN": "结束时间", "en-US": "End Time" },
  periodBoundaryHelp: {
    "zh-CN": "开始时间包含、结束时间不包含；结束早于开始表示跨至次日，星期归属开始日",
    "en-US":
      "Start is inclusive, end is exclusive; end before start spans midnight under start day.",
  },
  noSchedulePeriodsTitle: { "zh-CN": "尚未配置时段", "en-US": "No periods configured" },
  noSchedulePeriodsDesc: {
    "zh-CN": "至少添加一条规则后才能保存；未命中的时间使用上方默认价格",
    "en-US": "Add at least one period to save; unmatched times use the default price above.",
  },

  inputTierTitle: { "zh-CN": "输入长度阶梯", "en-US": "Input Token Tiers" },
  inputTierDesc: {
    "zh-CN": "按实际输入 Tokens 命中包含上界的首个阶梯；超过最后上界时费用标记为未知",
    "en-US": "Matches the first tier whose inclusive upper bound covers actual input tokens.",
  },
  addTier: { "zh-CN": "添加阶梯", "en-US": "Add Tier" },
  tierHeading: { "zh-CN": "阶梯 {index}", "en-US": "Tier {index}" },
  removeTierAria: {
    "zh-CN": "删除输入长度阶梯 {index}",
    "en-US": "Remove input token tier {index}",
  },
  fieldTierMaxInputTokens: {
    "zh-CN": "输入 Token 上界（包含）",
    "en-US": "Max Input Tokens (inclusive)",
  },
  tierMaxPlaceholder: { "zh-CN": "例如 32000", "en-US": "e.g. 32000" },
  noInputTiersTitle: {
    "zh-CN": "尚未配置输入长度阶梯",
    "en-US": "No input token tiers configured",
  },
  noInputTiersDesc: {
    "zh-CN": "至少添加一条阶梯后才能保存",
    "en-US": "Add at least one tier before saving.",
  },

  embeddingPricingTitle: { "zh-CN": "向量成本估算", "en-US": "Embedding Cost Estimation" },
  embeddingPricingDesc: {
    "zh-CN": "按每百万输入 Tokens 配置上游成本，不在浏览器计算费用",
    "en-US": "Configure upstream cost per 1M input tokens; calculated on the backend.",
  },
  enableEmbeddingPricing: {
    "zh-CN": "启用向量成本估算",
    "en-US": "Enable embedding cost estimation",
  },
  fieldTextInputPrice: {
    "zh-CN": "文本输入价（每百万 Tokens）",
    "en-US": "Text Input Price (per 1M Tokens)",
  },
  fieldImageInputPrice: {
    "zh-CN": "图片输入价（每百万 Tokens）",
    "en-US": "Image Input Price (per 1M Tokens)",
  },
  arkTextImagePriceHint: {
    "zh-CN": "文本协议不使用图片价格，仍保留以便切换协议",
    "en-US": "Ignored by text-only protocol; retained for protocol switching.",
  },
  embeddingPricingEmpty: {
    "zh-CN": "未配置时，向量调用成本会标记为未知",
    "en-US": "When unconfigured, embedding invocation cost is marked unknown.",
  },

  mediaPricingImageVideoTitle: {
    "zh-CN": "图片与视频成本费率",
    "en-US": "Image & Video Cost Rates",
  },
  mediaPricingImageTitle: {
    "zh-CN": "图片生成成本费率",
    "en-US": "Image Generation Cost Rates",
  },
  mediaPricingVideoTitle: {
    "zh-CN": "视频生成成本费率",
    "en-US": "Video Generation Cost Rates",
  },
  mediaPricingDesc: {
    "zh-CN": "用于后端媒体生成成本核算，不代表向客户收取的价格",
    "en-US": "Used for backend media generation cost accounting.",
  },
  addRate: { "zh-CN": "添加费率", "en-US": "Add Rate" },
  mediaPricingEmpty: {
    "zh-CN": "当前媒体模型未配置成本费率",
    "en-US": "No media cost rates configured for this model.",
  },
  rateHeading: { "zh-CN": "费率 {index}", "en-US": "Rate {index}" },
  removeRateAria: { "zh-CN": "移除费率", "en-US": "Remove rate" },
  fieldRateUpstreamModel: { "zh-CN": "上游模型", "en-US": "Upstream Model" },
  fieldRateUnit: { "zh-CN": "计量单位", "en-US": "Billing Unit" },
  legacyUnitOption: { "zh-CN": "当前旧值（{unit}）", "en-US": "Legacy value ({unit})" },
  unitImageRequests: { "zh-CN": "图片张数（requests）", "en-US": "Image Count (requests)" },
  unitOutputTokens: {
    "zh-CN": "输出 Token（output_tokens）",
    "en-US": "Output Tokens (output_tokens)",
  },
  fieldUnitQuantity: { "zh-CN": "每份数量", "en-US": "Unit Quantity" },
  fieldUnitPrice: { "zh-CN": "成本单价", "en-US": "Unit Cost" },
  fieldMatchParameters: {
    "zh-CN": "匹配参数（JSON 字符串键值）",
    "en-US": "Match Parameters (JSON string map)",
  },
  matchParamsImageHint: {
    "zh-CN": '图片费率仅支持 size，例如 {"size":"2K"}',
    "en-US": 'Image rates only support size, e.g. {"size":"2K"}.',
  },
  matchParamsVideoHint: {
    "zh-CN": '视频费率支持 resolution、ratio、duration，例如 {"resolution":"720p"}',
    "en-US": 'Video rates support resolution, ratio, and duration, e.g. {"resolution":"720p"}.',
  },

  speechSectionAria: { "zh-CN": "语音音色与报价", "en-US": "Speech voices and pricing" },
  speechVoicesTitle: { "zh-CN": "可用音色", "en-US": "Available Voices" },
  speechVoicesDesc: {
    "zh-CN": "填写该语音资源已授权的音色，运营人员按显示名称选择",
    "en-US": "Enter authorized voices for this speech resource.",
  },
  addVoice: { "zh-CN": "添加音色", "en-US": "Add Voice" },
  fieldVoiceName: { "zh-CN": "音色名称 {index}", "en-US": "Voice Name {index}" },
  fieldVoiceId: { "zh-CN": "音色标识 {index}", "en-US": "Voice ID {index}" },
  removeVoice: { "zh-CN": "移除音色", "en-US": "Remove Voice" },
  removeVoiceAria: { "zh-CN": "移除音色 {index}", "en-US": "Remove voice {index}" },
  speechEmptyVoicesHint: {
    "zh-CN": "至少添加一个已授权音色",
    "en-US": "Add at least one authorized voice.",
  },
  enableSpeechPricing: { "zh-CN": "启用配音成本估算", "en-US": "Enable speech cost estimation" },
  fieldSpeechCurrency: { "zh-CN": "配音报价币种", "en-US": "Speech Pricing Currency" },
  fieldSpeechPerThousandChars: {
    "zh-CN": "每千计费字符价格",
    "en-US": "Price per 1,000 Billed Characters",
  },
  speechPricingHint: {
    "zh-CN": "未配置报价时费用为未知；报价用于预算估算，不等同于供应商结算账单",
    "en-US": "Unconfigured cost is marked unknown; used for budget estimation only.",
  },

  statusCancelled: { "zh-CN": "已取消", "en-US": "Cancelled" },
  statusFailed: { "zh-CN": "失败", "en-US": "Failed" },
  statusPending: { "zh-CN": "排队中", "en-US": "Pending" },
  statusProcessing: { "zh-CN": "执行中", "en-US": "Processing" },
  statusSucceeded: { "zh-CN": "已完成", "en-US": "Succeeded" },

  errDuplicateIdentity: { "zh-CN": "该标识已存在", "en-US": "Identifier already exists" },
  errConfigDeletedRetry: {
    "zh-CN": "配置已被删除，请刷新后重试",
    "en-US": "Item was deleted. Please refresh and try again.",
  },
  errCliCodeInvalid: {
    "zh-CN": "请选择已注册的 CLI 引擎",
    "en-US": "Choose a registered CLI engine",
  },
  errCliDisplayNameTooLong: {
    "zh-CN": "显示名称长度不能超过 80 个字符",
    "en-US": "Display name must not exceed 80 characters",
  },
  errCliPathInvalidChars: {
    "zh-CN": "可执行文件路径包含无效字符或超过长度限制",
    "en-US": "Executable path contains invalid characters or exceeds maximum length",
  },
  errCliPathMustBeAbsolute: {
    "zh-CN": "可执行文件路径覆盖值必须是以 / 开头的绝对路径",
    "en-US": "Executable path override must be an absolute path starting with /",
  },
  errMediaMatchJson: {
    "zh-CN": "第 {index} 条匹配参数须为字符串键值对象",
    "en-US": "Match parameters for rate #{index} must be a JSON string key-value object",
  },
  errMediaDecimalInvalid: {
    "zh-CN": "单价和计价数量必须使用非负十进制字符串，且计价数量大于 0",
    "en-US": "Unit price and unit quantity must be non-negative decimals with quantity > 0",
  },
  errMediaUnitMismatch: {
    "zh-CN": "第 {index} 条费率的计量单位与模型能力不匹配",
    "en-US": "Rate #{index} billing unit does not match model capabilities",
  },
  errMediaUnsupportedMatchKey: {
    "zh-CN": "第 {index} 条费率包含不支持的匹配参数",
    "en-US": "Rate #{index} contains unsupported match parameters",
  },
  errMediaInvalidSize: {
    "zh-CN": "第 {index} 条费率的 size 无效",
    "en-US": "Rate #{index} has an invalid size",
  },
  errMediaInvalidResolution: {
    "zh-CN": "第 {index} 条费率的 resolution 无效",
    "en-US": "Rate #{index} has an invalid resolution",
  },
  errMediaInvalidRatio: {
    "zh-CN": "第 {index} 条费率的 ratio 无效",
    "en-US": "Rate #{index} has an invalid ratio",
  },
  errMediaInvalidDuration: {
    "zh-CN": "第 {index} 条费率的 duration 须为 4 到 30 的整数",
    "en-US": "Rate #{index} duration must be an integer between 4 and 30",
  },
  errProviderCodeInvalid: {
    "zh-CN": "供应商代码格式无效",
    "en-US": "Invalid provider code format",
  },
  errProviderBaseUrlInvalid: {
    "zh-CN": "请输入完整的 HTTP 或 HTTPS 地址",
    "en-US": "Enter a complete HTTP or HTTPS URL",
  },
  errProviderTimeoutRange: {
    "zh-CN": "超时秒数须在 1 到 240 之间",
    "en-US": "Timeout seconds must be between 1 and 240",
  },
  errProviderMaxImageRange: {
    "zh-CN": "Data Image 上限须在 1 到 1500000 字节之间",
    "en-US": "Max Data Image bytes must be between 1 and 1500000",
  },
  errProviderSecretRequired: {
    "zh-CN": "请选择包含供应商 API Key 的密钥记录",
    "en-US": "Select a secret record containing the provider API key",
  },
  errSpeechOfficialUrl: {
    "zh-CN": "火山语音须使用官方地址 https://openspeech.bytedance.com/",
    "en-US": "Volcengine Speech must use official URL https://openspeech.bytedance.com/",
  },
  errSpeechProviderCapOnly: {
    "zh-CN": "火山语音供应商仅支持语音合成能力",
    "en-US": "Volcengine Speech providers support SpeechSynthesis only",
  },
  errSpeechNoInsecureHttp: {
    "zh-CN": "火山语音不支持 HTTP 测试端点",
    "en-US": "Volcengine Speech does not allow HTTP test endpoints",
  },
  errSpeechRequiresDedicatedProtocol: {
    "zh-CN": "语音合成须使用独立火山语音协议",
    "en-US": "SpeechSynthesis requires the dedicated Volcengine Speech protocol",
  },
  errModelIdInvalid: {
    "zh-CN": "逻辑模型 ID 格式无效",
    "en-US": "Invalid logical model ID format",
  },
  errModelProviderRequired: {
    "zh-CN": "请选择已接入的供应商",
    "en-US": "Select a connected provider",
  },
  errModelUpstreamLength: {
    "zh-CN": "上游模型 ID 须为 1 到 200 个字符",
    "en-US": "Upstream model ID must be 1 to 200 characters",
  },
  errModelConcurrencyRange: {
    "zh-CN": "最大并发须在 1 到 1000 之间",
    "en-US": "Max concurrency must be between 1 and 1000",
  },
  errModelRpmRange: {
    "zh-CN": "每分钟请求须在 1 到 100000 之间",
    "en-US": "Requests per minute must be between 1 and 100000",
  },
  errModelCapabilityRequired: {
    "zh-CN": "至少选择一项能力",
    "en-US": "Select at least one capability",
  },
  errModelSpeechExclusive: {
    "zh-CN": "语音合成须使用独立火山语音供应商且不能混用其他能力",
    "en-US": "SpeechSynthesis must use a dedicated Volcengine Speech provider exclusively",
  },
  errModelSpeechUpstream: {
    "zh-CN": "当前语音资源须为 seed-tts-2.0",
    "en-US": "Speech upstream model must be seed-tts-2.0",
  },
  errModelSpeechVoices: {
    "zh-CN": "请配置一至六十四个有效且不重复的音色，并检查字符报价",
    "en-US": "Configure 1 to 64 unique valid voices and check character pricing",
  },
  errModelEmbeddingProtocolInvalid: {
    "zh-CN": "向量接口协议无效",
    "en-US": "Invalid embedding protocol",
  },
  errOpenAiEmbeddingExclusive: {
    "zh-CN": "OpenAI 向量模型不能与其他能力混用",
    "en-US": "OpenAI embedding models cannot combine other capabilities",
  },
  errOpenAiImageExclusive: {
    "zh-CN": "OpenAI 图片生成模型不能与其他能力混用",
    "en-US": "OpenAI image generation models cannot combine other capabilities",
  },
  errOpenAiNoArkEmbeddingProtocol: {
    "zh-CN": "OpenAI 向量模型固定使用标准 /embeddings 接口，不能设置方舟向量协议",
    "en-US": "OpenAI embedding models always use /embeddings and cannot set Ark protocol",
  },
  errTranslationNeedsText: {
    "zh-CN": "翻译模型须同时勾选文字生成能力",
    "en-US": "Translation models must also enable Text Generation",
  },
  errTokenCurrencyInvalid: {
    "zh-CN": "Token 价格币种须为三位大写代码",
    "en-US": "Token pricing currency must be a 3-letter uppercase code",
  },
  errTokenModeConflict: {
    "zh-CN": "Token 价格不能同时配置时段与输入长度阶梯",
    "en-US": "Token pricing cannot enable both time-of-use and input tiers",
  },
  errTokenTierCompatPriceRange: {
    "zh-CN": "Token 阶梯兼容价格须为 0 至 1000000000000，且最多保留 12 位小数",
    "en-US": "Token tier compatibility prices must be 0 to 1000000000000 with up to 12 decimals",
  },
  errTokenDefaultPriceRange: {
    "zh-CN": "Token 默认价格须为 0 至 1000000000000，且最多保留 12 位小数",
    "en-US": "Token default prices must be 0 to 1000000000000 with up to 12 decimals",
  },
  errEmbeddingCurrencyInvalid: {
    "zh-CN": "向量价格币种须为三位大写代码",
    "en-US": "Embedding pricing currency must be a 3-letter uppercase code",
  },
  errEmbeddingPriceRange: {
    "zh-CN": "向量价格须为 0 至 1000000000000，且最多保留 12 位小数",
    "en-US": "Embedding prices must be 0 to 1000000000000 with up to 12 decimals",
  },
  errInputTierCountRange: {
    "zh-CN": "输入长度阶梯须配置 1 到 32 条",
    "en-US": "Configure 1 to 32 input token tiers",
  },
  errInputTierUpperBound: {
    "zh-CN": "第 {index} 个输入长度阶梯上界须为 1 至 9223372036854775807 的规范正整数",
    "en-US": "Tier #{index} upper bound must be a canonical integer from 1 to 9223372036854775807",
  },
  errInputTierIncreasing: {
    "zh-CN": "输入长度阶梯上界须严格递增",
    "en-US": "Input token tier upper bounds must strictly increase",
  },
  errInputTierPriceRange: {
    "zh-CN": "第 {index} 个输入长度阶梯价格须为 0 至 1000000000000，且最多保留 12 位小数",
    "en-US": "Tier #{index} prices must be 0 to 1000000000000 with up to 12 decimals",
  },
  errScheduleTimeZoneInvalid: {
    "zh-CN": "计价时区须为 UTC 或有效的 IANA 时区",
    "en-US": "Billing time zone must be UTC or a valid IANA time zone",
  },
  errScheduleExcludedDatesCount: {
    "zh-CN": "排除日期最多可配置 3660 个",
    "en-US": "At most 3660 excluded dates can be configured",
  },
  errScheduleExcludedDateInvalid: {
    "zh-CN": "排除日期须为有效的 YYYY-MM-DD 日期",
    "en-US": "Excluded dates must be valid YYYY-MM-DD dates",
  },
  errScheduleExcludedDateDuplicate: {
    "zh-CN": "排除日期不能重复",
    "en-US": "Excluded dates must not contain duplicates",
  },
  errSchedulePeriodCountRange: {
    "zh-CN": "时段规则须配置 1 到 32 条",
    "en-US": "Configure 1 to 32 time-of-use periods",
  },
  errSchedulePeriodIdInvalid: {
    "zh-CN": "第 {index} 个时段的内部 ID 无效或重复",
    "en-US": "Period #{index} has an invalid or duplicate internal ID",
  },
  errSchedulePeriodNameLength: {
    "zh-CN": "第 {index} 个时段名称须为 1 到 80 个字符",
    "en-US": "Period #{index} name must be 1 to 80 characters",
  },
  errSchedulePeriodDaysInvalid: {
    "zh-CN": "第 {index} 个时段须选择有效且不重复的星期",
    "en-US": "Period #{index} must select valid unique days of the week",
  },
  errSchedulePeriodTimeFormat: {
    "zh-CN": "第 {index} 个时段的开始和结束时间须为 HH:mm",
    "en-US": "Period #{index} start and end times must use HH:mm format",
  },
  errSchedulePeriodTimeEqual: {
    "zh-CN": "第 {index} 个时段的开始和结束时间不能相同",
    "en-US": "Period #{index} start and end times cannot be identical",
  },
  errSchedulePeriodPriceRange: {
    "zh-CN": "第 {index} 个时段价格须为 0 至 1000000000000，且最多保留 12 位小数",
    "en-US": "Period #{index} prices must be 0 to 1000000000000 with up to 12 decimals",
  },
  errSchedulePeriodOverlap: {
    "zh-CN": "时段规则在一周内不能重叠，相邻时段可以首尾衔接",
    "en-US": "Time-of-use periods cannot overlap within a week; adjacent boundaries are allowed",
  },
});

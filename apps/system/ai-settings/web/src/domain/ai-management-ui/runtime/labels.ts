import { createTranslator } from "@mistyberry/desktop-sdk";

export const t = createTranslator({
  resourceState: { "zh-CN": "配置授权与本机文件", "en-US": "Configuration grants and local files" },
  grantsNote: {
    "zh-CN": "仅核对当前系统用户的配置文件。登录状态和工具执行审批由各平台单独管理。",
    "en-US":
      "Checks files for this OS user. Sign-in and tool approvals are handled separately by each platform.",
  },
  grant: { "zh-CN": "待授权写入", "en-US": "Pending grant" },
  revoke: { "zh-CN": "待撤销", "en-US": "Pending removal" },
  conflict: { "zh-CN": "文件冲突", "en-US": "File conflict" },
  unchanged: { "zh-CN": "已核对", "en-US": "Verified" },
  blockedSync: {
    "zh-CN":
      "本机文件已被其他程序修改或存在同名配置。请检查冲突文件并重新预览，本次未写入任何平台。",
    "en-US":
      "A local file changed or contains a conflicting entry. Check the file and preview again. No platform was modified.",
  },
  engines: {
    "zh-CN": "引擎管理",
    "en-US": "Engines",
  },
  skills: {
    "zh-CN": "Skill 中心",
    "en-US": "Skills",
  },
  mcp: {
    "zh-CN": "MCP 中心",
    "en-US": "MCP servers",
  },
  sync: {
    "zh-CN": "跨平台同步",
    "en-US": "Platform sync",
  },
  auth: {
    "zh-CN": "认证管理",
    "en-US": "Authentication",
  },
  enginesHint: {
    "zh-CN": "检查本机编程引擎、支持的能力及 API 通道。",
    "en-US": "Review local coding engines, capabilities and API providers.",
  },
  skillsHint: {
    "zh-CN": "维护一份通用说明，按需为不同平台提供专用版本。",
    "en-US": "Share instructions across platforms or write a platform-specific variant.",
  },
  mcpHint: {
    "zh-CN": "维护服务地址或启动参数，按平台分发到原生配置。",
    "en-US": "Manage server endpoints and arguments for each platform.",
  },
  syncHint: {
    "zh-CN": "核对完整清单与本机文件的差异，再确认写入。",
    "en-US": "Compare the complete profile with local files before applying.",
  },
  authHint: {
    "zh-CN": "平台账号由原生 CLI 管理，API 凭据由系统密钥库管理。",
    "en-US": "Native CLIs manage sign-in. API credentials stay in the system vault.",
  },
  refresh: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  refreshLive: {
    "zh-CN": "重新探测",
    "en-US": "Probe again",
  },
  configure: {
    "zh-CN": "配置引擎",
    "en-US": "Configure",
  },
  provider: {
    "zh-CN": "供应商与模型",
    "en-US": "Providers and models",
  },
  api: {
    "zh-CN": "原生 API",
    "en-US": "Native API",
  },
  apiNote: {
    "zh-CN": "仅使用调用方提供的消息与工具，不自动附加提示词、Skill 或 MCP。",
    "en-US": "Uses caller messages and tools only. No automatic prompts, skills or MCP.",
  },
  apiCounts: {
    "zh-CN": "{count} 个供应商",
    "en-US": "{count} providers",
  },
  enabled: {
    "zh-CN": "已启用",
    "en-US": "Enabled",
  },
  disabled: {
    "zh-CN": "已停用",
    "en-US": "Disabled",
  },
  available: {
    "zh-CN": "可用",
    "en-US": "Available",
  },
  missing: {
    "zh-CN": "未发现可执行文件",
    "en-US": "Executable not found",
  },
  unknown: {
    "zh-CN": "待核实",
    "en-US": "Unverified",
  },
  signIn: {
    "zh-CN": "需要登录",
    "en-US": "Sign-in required",
  },
  authenticated: {
    "zh-CN": "已识别账号",
    "en-US": "Account detected",
  },
  local: {
    "zh-CN": "本机 CLI",
    "en-US": "Local CLI",
  },
  platforms: {
    "zh-CN": "目标平台",
    "en-US": "Target platforms",
  },
  managed: {
    "zh-CN": "同步清单",
    "en-US": "Sync profile",
  },
  discovered: {
    "zh-CN": "平台发现",
    "en-US": "Discovered",
  },
  search: {
    "zh-CN": "按名称或内容搜索",
    "en-US": "Search names or content",
  },
  addSkill: {
    "zh-CN": "新建技能",
    "en-US": "New skill",
  },
  editSkill: {
    "zh-CN": "编辑技能",
    "en-US": "Edit skill",
  },
  addServer: {
    "zh-CN": "新增服务",
    "en-US": "Add server",
  },
  editServer: {
    "zh-CN": "编辑服务",
    "en-US": "Edit server",
  },
  edit: {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  delete: {
    "zh-CN": "移除",
    "en-US": "Remove",
  },
  removeTitle: {
    "zh-CN": "从同步清单移除",
    "en-US": "Remove from profile",
  },
  removeHint: {
    "zh-CN": "确认从清单中移除 {name}？完成下一次同步后，已托管的副本也会被撤回。",
    "en-US": "Remove {name} from this profile? The next sync will remove its managed copies.",
  },
  save: {
    "zh-CN": "保存清单",
    "en-US": "Save profile",
  },
  saved: {
    "zh-CN": "已保存清单，可在跨平台同步中预览并应用。",
    "en-US": "Profile saved. Review and apply in Platform sync.",
  },
  saveHint: {
    "zh-CN": "保存只更新清单。通过跨平台同步写入本机文件。",
    "en-US": "Saving only updates the profile. Use Platform sync to write local files.",
  },
  name: {
    "zh-CN": "名称",
    "en-US": "Name",
  },
  badName: {
    "zh-CN": "名称以字母或数字开头，仅用英文字母、数字、短横线和下划线，最多 80 位。",
    "en-US":
      "Start with a letter or number. Use up to 80 ASCII letters, digits, hyphens and underscores.",
  },
  duplicate: {
    "zh-CN": "该名称已存在。",
    "en-US": "This name already exists.",
  },
  pickTargets: {
    "zh-CN": "至少选择一个目标平台。",
    "en-US": "Choose at least one target.",
  },
  skillRequired: {
    "zh-CN": "请填写技能说明和通用正文。",
    "en-US": "Enter a description and shared instructions.",
  },
  emptyVariant: {
    "zh-CN": "请填写平台正文，或关闭该专用版本。",
    "en-US": "Fill in the platform instructions or disable the variant.",
  },
  description: {
    "zh-CN": "简短说明",
    "en-US": "Description",
  },
  body: {
    "zh-CN": "通用正文 · Markdown",
    "en-US": "Shared instructions · Markdown",
  },
  variant: {
    "zh-CN": "使用 {name} 专用正文",
    "en-US": "Override instructions for {name}",
  },
  files: {
    "zh-CN": "附属文本文件",
    "en-US": "Supporting files",
  },
  filesHint: {
    "zh-CN": "相对路径从 references、assets 或 scripts 开始。脚本仅作为文本同步。",
    "en-US": "Use a relative path under references, assets or scripts. Scripts sync as text only.",
  },
  addFile: {
    "zh-CN": "添加文件",
    "en-US": "Add file",
  },
  filePath: {
    "zh-CN": "相对路径",
    "en-US": "Relative path",
  },
  fileText: {
    "zh-CN": "文件内容",
    "en-US": "File content",
  },
  badFile: {
    "zh-CN": "请检查文件路径、重复文件名和文件数量。",
    "en-US": "Check paths, duplicate filenames and file count.",
  },
  transport: {
    "zh-CN": "连接方式",
    "en-US": "Transport",
  },
  http: {
    "zh-CN": "远程 HTTP",
    "en-US": "Remote HTTP",
  },
  stdio: {
    "zh-CN": "本地 stdio",
    "en-US": "Local stdio",
  },
  url: {
    "zh-CN": "服务地址",
    "en-US": "Server URL",
  },
  badUrl: {
    "zh-CN": "请使用 HTTPS 或回环 HTTP 地址，不含账号、查询参数或片段。",
    "en-US": "Use HTTPS or loopback HTTP without credentials, query parameters or fragments.",
  },
  env: {
    "zh-CN": "令牌环境变量名（仅 Codex）",
    "en-US": "Token environment variable (Codex only)",
  },
  envHint: {
    "zh-CN": "仅 Codex 支持令牌变量引用。请勿填写密钥值。",
    "en-US": "Only Codex supports token references. Never enter a secret value.",
  },
  deepSeekServer: {
    "zh-CN": "DeepSeek Harness 的服务名最多 32 个字符，本地命令须填写绝对路径。",
    "en-US":
      "DeepSeek Harness requires a server name of at most 32 characters and absolute local command paths.",
  },
  openCodeName: {
    "zh-CN": "OpenCode 技能名最多 64 个字符，使用小写字母、数字和单个连字符分隔的词。",
    "en-US":
      "Use lowercase words or digits separated by single hyphens, up to 64 characters for OpenCode.",
  },
  providerSetup: {
    "zh-CN": "供应商设置",
    "en-US": "Provider settings",
  },
  dshAuth: {
    "zh-CN":
      "在 DeepSeek Harness 的供应商设置中管理密钥。请检查 ACP 配置使用的供应商和模型。能列出模型不代表凭据有效。",
    "en-US":
      "Manage keys in DeepSeek Harness provider settings. Check the provider and model used by ACP. Listing models does not verify credentials.",
  },
  acpNative: {
    "zh-CN": "仅限前台工作区。原生模式可能直接写入文件。订阅和实际费用请在供应商处核对。",
    "en-US":
      "Foreground workspace only. Native mode may write files directly. Check subscription and charges with the provider.",
  },
  badBearer: {
    "zh-CN": "请仅为 Codex 填写有效的环境变量名。",
    "en-US": "Enter a valid variable name for Codex only.",
  },
  command: {
    "zh-CN": "可执行程序",
    "en-US": "Executable",
  },
  badCommand: {
    "zh-CN": "请填写程序名或绝对路径，参数需另填。",
    "en-US": "Enter an executable name or absolute path. Supply arguments separately.",
  },
  args: {
    "zh-CN": "启动参数，每行一个",
    "en-US": "Arguments, one per line",
  },
  stdioNote: {
    "zh-CN": "后续会话可启动该程序。请先核实来源及每一项参数。",
    "en-US": "Future sessions may launch this program. Verify its source and arguments.",
  },
  noSecrets: {
    "zh-CN": "请勿在正文或参数里填入密码、密钥或令牌。",
    "en-US": "Keep passwords, keys and tokens out of text and arguments.",
  },
  sudoReason: {
    "zh-CN": "保存 AI 清单和写入本机配置需要短时提权。",
    "en-US": "Elevate to save the AI profile or apply local changes.",
  },
  unavailable: {
    "zh-CN": "管理服务不可用，请检查应用版本和授权。",
    "en-US": "Management unavailable. Check the installed app and grants.",
  },
  noWrite: {
    "zh-CN": "当前只读。请检查编辑及审计写入授权。",
    "en-US": "Read-only. Check edit and audit grants.",
  },
  emptySkill: {
    "zh-CN": "清单中还没有技能",
    "en-US": "No skills in the profile",
  },
  emptyMcp: {
    "zh-CN": "清单中还没有服务",
    "en-US": "No servers in the profile",
  },
  noMatches: {
    "zh-CN": "没有匹配的项目",
    "en-US": "No matching items",
  },
  noDiscovery: {
    "zh-CN": "未发现项目",
    "en-US": "No items discovered",
  },
  managedMcpOnly: {
    "zh-CN": "当前引擎没有提供原生 MCP 服务清单。可在同步预览中查看 MistyBerry 托管的服务。",
    "en-US":
      "Native MCP discovery is unavailable for this engine. Review MistyBerry-managed services in the sync preview.",
  },
  discoveryNote: {
    "zh-CN": "原生目录包含手动安装的资源。同步只处理已托管的项目。",
    "en-US": "Native lists include manual installations. Sync only changes managed resources.",
  },
  nativeCommands: {
    "zh-CN": "已发现的命令与技能",
    "en-US": "Discovered commands and skills",
  },
  nativeServices: {
    "zh-CN": "已发现的 MCP 服务",
    "en-US": "Discovered MCP servers",
  },
  busy: {
    "zh-CN": "正在处理…",
    "en-US": "Working…",
  },
  preview: {
    "zh-CN": "重新预览",
    "en-US": "Preview again",
  },
  apply: {
    "zh-CN": "应用同步",
    "en-US": "Apply sync",
  },
  confirmSync: {
    "zh-CN": "确认写入本机配置",
    "en-US": "Confirm local changes",
  },
  changeCount: {
    "zh-CN": "涉及 {count} 个文件",
    "en-US": "{count} files affected",
  },
  synced: {
    "zh-CN": "清单和本机文件一致",
    "en-US": "Local files match the profile",
  },
  applied: {
    "zh-CN": "同步已完成。请在新的 CLI 会话中检查结果。",
    "en-US": "Changes applied. Check a new CLI session.",
  },
  writeNote: {
    "zh-CN":
      "将按完整清单更新当前用户的文件。未列出的托管项会被移除，手动安装的同名项目会阻止写入。",
    "en-US":
      "Sync replaces the current user's managed set. Omitted entries are removed. Conflicting manual entries block the write.",
  },
  expiry: {
    "zh-CN": "预览五分钟内有效。文件变化后请重新预览。",
    "en-US": "This preview is valid for five minutes. Preview again if files change.",
  },
  removeWarning: {
    "zh-CN": "将撤回以下托管项",
    "en-US": "Managed entries to remove",
  },
  create: {
    "zh-CN": "新增",
    "en-US": "Create",
  },
  update: {
    "zh-CN": "更新",
    "en-US": "Update",
  },
  remove: {
    "zh-CN": "删除",
    "en-US": "Delete",
  },
  counts: {
    "zh-CN": "{skills} 个技能 · {mcp} 个服务",
    "en-US": "{skills} skills · {mcp} servers",
  },
  login: {
    "zh-CN": "登录",
    "en-US": "Sign in",
  },
  logout: {
    "zh-CN": "退出登录",
    "en-US": "Sign out",
  },
  check: {
    "zh-CN": "检查登录",
    "en-US": "Check sign-in",
  },
  terminal: {
    "zh-CN": "打开终端",
    "en-US": "Open terminal",
  },
  copy: {
    "zh-CN": "复制命令",
    "en-US": "Copy command",
  },
  copied: {
    "zh-CN": "已复制命令，请在本机终端核对后执行。",
    "en-US": "Command copied. Review and run it in a local terminal.",
  },
  copyFail: {
    "zh-CN": "请选中命令并手动复制。",
    "en-US": "Select and copy the command manually.",
  },
  authSteps: {
    "zh-CN": "请在对应账号的终端执行命令，在官方页面完成认证，然后重新探测。",
    "en-US":
      "Run the command in the matching account’s terminal, finish authentication on the provider page, then probe again.",
  },
  oauth: {
    "zh-CN": "Codex MCP 授权",
    "en-US": "Codex MCP authorization",
  },
  oauthHint: {
    "zh-CN": "仅适用于支持 OAuth 且已同步的远程服务。",
    "en-US": "For synced remote services that support OAuth.",
  },
  vault: {
    "zh-CN": "密钥管理",
    "en-US": "Secret vault",
  },
  secretSet: {
    "zh-CN": "已引用密钥",
    "en-US": "Secret referenced",
  },
  secretUnset: {
    "zh-CN": "未绑定密钥",
    "en-US": "No secret linked",
  },
  noProviders: {
    "zh-CN": "尚未接入供应商",
    "en-US": "No providers configured",
  },
  workspace: {
    "zh-CN": "工作区",
    "en-US": "Workspace",
  },
  cleanroom: {
    "zh-CN": "洁净室",
    "en-US": "Cleanroom",
  },
  resume: {
    "zh-CN": "会话续接",
    "en-US": "Resume",
  },
  history: {
    "zh-CN": "历史",
    "en-US": "History",
  },
  archive: {
    "zh-CN": "归档",
    "en-US": "Archive",
  },
  fork: {
    "zh-CN": "分叉",
    "en-US": "Fork",
  },
  steer: {
    "zh-CN": "追加输入",
    "en-US": "Steer",
  },
  interrupt: {
    "zh-CN": "中断",
    "en-US": "Interrupt",
  },
  approval: {
    "zh-CN": "审批",
    "en-US": "Approval",
  },
  userInput: {
    "zh-CN": "用户交互",
    "en-US": "User input",
  },
  tools: {
    "zh-CN": "工具",
    "en-US": "Tools",
  },
  plugins: {
    "zh-CN": "插件",
    "en-US": "Plugins",
  },
  hooks: {
    "zh-CN": "钩子",
    "en-US": "Hooks",
  },
  readHooks: {
    "zh-CN": "只读钩子",
    "en-US": "Read-only hooks",
  },
  availableCommands: {
    "zh-CN": "命令",
    "en-US": "Commands",
  },
  modes: {
    "zh-CN": "模式",
    "en-US": "Modes",
  },
  lastCheck: {
    "zh-CN": "上次探测",
    "en-US": "Last check",
  },
  cached: {
    "zh-CN": "缓存结果",
    "en-US": "Cached result",
  },
  live: {
    "zh-CN": "本次探测",
    "en-US": "Live result",
  },
  reviewName: {
    "zh-CN": "请核对脚本和参数来源，确认后才会改动本机配置。",
    "en-US": "Review program sources and arguments before applying local changes.",
  },
});

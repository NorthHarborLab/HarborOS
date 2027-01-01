import {
  createTranslator,
  desktopLocale,
  type DesktopEnumDictionaries,
  type DesktopEnumDictionary,
} from "@harbor/desktop-sdk";
import { computed, type ComputedRef } from "vue";

export const BROWSER_MESSAGES = {
  navScout: { "zh-CN": "探索舱", "en-US": "Scout Pod" },
  scoutSaved: {
    "zh-CN": "已保存到探索舱的主动分享收件箱。",
    "en-US": "Saved in your Scout inbox.",
  },
  scoutFailed: {
    "zh-CN": "未保存，请检查收件箱容量、内容和连接后重试。",
    "en-US": "Not saved. Check your inbox limits, content and connection before trying again.",
  },
  scoutIntro: {
    "zh-CN": "只读取你授权的来源，资料保存在当前账号。",
    "en-US": "Only approved sources are read. Items stay in your account.",
  },
  scoutSources: { "zh-CN": "来源与复核", "en-US": "Sources & review" },
  scoutInbox: { "zh-CN": "主动分享", "en-US": "Share inbox" },
  scoutReturn: { "zh-CN": "返回探索舱", "en-US": "Back to Scout" },
  scoutAddress: { "zh-CN": "公开 HTTPS 地址", "en-US": "Public HTTPS URL" },
  scoutType: { "zh-CN": "类型", "en-US": "Type" },
  scoutFeed: { "zh-CN": "RSS / Atom", "en-US": "RSS / Atom" },
  scoutApi: { "zh-CN": "JSON 接口", "en-US": "JSON API" },
  scoutPage: { "zh-CN": "隔离浏览", "en-US": "Isolated browser" },
  scoutInterval: { "zh-CN": "最短间隔（分钟）", "en-US": "Min. interval (minutes)" },
  scoutBudget: { "zh-CN": "最多尝试次数", "en-US": "Attempt limit" },
  scoutAllow: { "zh-CN": "授权 24 小时", "en-US": "Allow for 24 hours" },
  scoutDns: {
    "zh-CN":
      "授权后仅在你点击读取或打开时联网。若本机仅返回虚拟地址，浏览器会向 1.1.1.1 补查该域名。",
    "en-US":
      "Access starts only when you fetch or open. If local DNS returns only virtual addresses, Browser asks 1.1.1.1 to resolve this host.",
  },
  scoutReadNote: {
    "zh-CN": "限公开、无参数、无凭据的地址。手动读取，每次最多 256 KiB，不跟随跳转。失败也计次。",
    "en-US":
      "Use a public URL without credentials or query parameters. Manual reads only, up to 256 KiB. No redirects. Failed attempts count.",
  },
  scoutPageNote: {
    "zh-CN":
      "你将接管一个仅允许访问该主机的临时窗口。一次打开计一次，最长 10 分钟。登录或验证由你处理，关闭即清除。",
    "en-US":
      "You control an isolated session limited to this host. Each launch counts once and lasts up to 10 minutes. Handle any prompts yourself. Closing clears the session.",
  },
  scoutEvidenceNote: {
    "zh-CN":
      "外部资料仅供核对。SHA-256 比对接口或订阅的完整响应、网页的可见文字，摘要相同也不能证明内容真实。",
    "en-US":
      "External data is untrusted. SHA-256 compares complete API or feed responses, or visible page text. Matching digests do not establish accuracy.",
  },
  scoutUsage: {
    "zh-CN": "剩余 {count} 次 · 间隔 {minutes} 分钟 · {expires} 到期",
    "en-US": "{count} left · Every {minutes} min · Expires {expires}",
  },
  scoutNext: { "zh-CN": "最早可再次访问时间为 {time}", "en-US": "Next access from {time}" },
  scoutRead: { "zh-CN": "读取一次", "en-US": "Read once" },
  scoutReading: { "zh-CN": "正在读取…", "en-US": "Reading…" },
  scoutVerify: { "zh-CN": "重新读取并复核", "en-US": "Fetch and compare" },
  scoutBaseline: { "zh-CN": "已保存首次记录", "en-US": "Baseline saved" },
  scoutLatest: { "zh-CN": "最近复核", "en-US": "Latest review" },
  scoutFirst: { "zh-CN": "首次读取", "en-US": "First read" },
  scoutMatching: { "zh-CN": "摘要一致", "en-US": "Digests match" },
  scoutConflict: {
    "zh-CN": "摘要有变化，请核对原文",
    "en-US": "Digest changed. Check the original.",
  },
  scoutOpen: { "zh-CN": "开启人工浏览", "en-US": "Open manual session" },
  scoutRevoke: { "zh-CN": "撤权并清除", "en-US": "Revoke and clear" },
  scoutRevokeNote: {
    "zh-CN": "这会停止当前来源的读取和临时浏览，并删除其本地记录。",
    "en-US":
      "This stops reads and temporary browsing for this source and deletes its local records.",
  },
  scoutHandoff: { "zh-CN": "你正在接管此来源", "en-US": "You control this session" },
  scoutCollectNote: {
    "zh-CN":
      "请先回到授权地址。交还时将断网，核对地址，摘录可见静态文字并关闭窗口。地址不符也会关闭窗口。",
    "en-US":
      "Return to the approved URL first. Handing back disconnects the session, checks the URL, saves visible static text and closes the window. The session also closes if the URL differs.",
  },
  scoutResume: { "zh-CN": "继续接管", "en-US": "Resume session" },
  scoutCollect: { "zh-CN": "交还并提取文字", "en-US": "Hand back and extract text" },
  scoutText: { "zh-CN": "文字", "en-US": "Text" },
  scoutLink: { "zh-CN": "链接", "en-US": "Link" },
  scoutImage: { "zh-CN": "截图", "en-US": "Screenshot" },
  scoutCurrent: { "zh-CN": "填入当前网页链接", "en-US": "Insert current page URL" },
  scoutChoose: {
    "zh-CN": "选择截图（PNG、JPEG 或 WebP，最多 8 MiB）",
    "en-US": "Choose a PNG, JPEG or WebP screenshot up to 8 MiB",
  },
  scoutImageFailed: {
    "zh-CN": "无法处理这张截图，请缩小图片或更换格式。",
    "en-US": "Cannot process this screenshot. Try a smaller image or another format.",
  },
  scoutCaption: { "zh-CN": "添加说明（可选）", "en-US": "Optional caption" },
  scoutPaste: { "zh-CN": "粘贴你选中的文字或链接", "en-US": "Paste the text or link you selected" },
  scoutShareNote: {
    "zh-CN":
      "保存前请检查隐私信息。截图会在设备上压缩，链接不会自动打开。收件箱最多保存 24 条，其中截图最多 4 张。",
    "en-US":
      "Check for sensitive details before saving. Screenshots are compressed on this device. Links stay unopened. The inbox holds 24 items, including up to 4 screenshots.",
  },
  scoutSave: { "zh-CN": "保存到本机", "en-US": "Save locally" },
  scoutForget: { "zh-CN": "删除资料", "en-US": "Delete item" },
  scoutForgetNote: {
    "zh-CN": "从本机删除这条分享资料？",
    "en-US": "Delete this shared item from this device?",
  },
  sidebarAriaLabel: {
    "zh-CN": "浏览器功能导航",
    "en-US": "Browser sections",
  },
  navLive: {
    "zh-CN": "浏览视口",
    "en-US": "Live Browser",
  },
  navProfiles: {
    "zh-CN": "会话仓与代理",
    "en-US": "Profiles & Proxy",
  },
  navDownloads: {
    "zh-CN": "下载检疫区",
    "en-US": "Quarantined Downloads",
  },
  navIntranet: {
    "zh-CN": "内网访问授权",
    "en-US": "Intranet Grants",
  },
  navBookmarks: {
    "zh-CN": "书签收藏",
    "en-US": "Bookmarks",
  },
  loadingState: {
    "zh-CN": "正在同步沙箱浏览器状态…",
    "en-US": "Syncing sandboxed browser state…",
  },
  loadingViewport: {
    "zh-CN": "正在建立隔离画面流连接…",
    "en-US": "Connecting isolated viewport stream…",
  },
  workingBusy: {
    "zh-CN": "处理中…",
    "en-US": "Working…",
  },
  cancelBtn: {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  refresh: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  refreshedTip: {
    "zh-CN": "浏览器状态已同步",
    "en-US": "Browser state synchronized",
  },
  loadStateFailed: {
    "zh-CN": "读取浏览器状态失败",
    "en-US": "Failed to load browser state",
  },
  // Widget mode
  widgetTitle: {
    "zh-CN": "隔离沙箱浏览器",
    "en-US": "Sandboxed Browser",
  },
  widgetActiveSessions: {
    "zh-CN": "活跃会话 {count}",
    "en-US": "{count} active sessions",
  },
  widgetRuntimeReady: {
    "zh-CN": "内核断网沙箱就绪",
    "en-US": "Airgapped sandbox ready",
  },
  widgetRuntimeMissing: {
    "zh-CN": "未检测到宿主机浏览器运行时",
    "en-US": "Browser runtime unavailable",
  },
  // Security badges & enum tags
  enumUnavailable: {
    "zh-CN": "未知状态",
    "en-US": "Unknown",
  },
  secHttps: {
    "zh-CN": "HTTPS 加密",
    "en-US": "HTTPS",
  },
  secHttp: {
    "zh-CN": "HTTP 明文",
    "en-US": "HTTP",
  },
  secLanAuthorized: {
    "zh-CN": "内网已授权",
    "en-US": "LAN Authorized",
  },
  secAnonymousVault: {
    "zh-CN": "匿名公开仓",
    "en-US": "Anonymous Vault",
  },
  secAuthenticatedVault: {
    "zh-CN": "加密个人仓",
    "en-US": "Authenticated Vault",
  },
  coBrowseIdle: {
    "zh-CN": "空闲",
    "en-US": "Idle",
  },
  coBrowseMindActive: {
    "zh-CN": "主脑浏览中",
    "en-US": "Mind Active",
  },
  coBrowseTakeover: {
    "zh-CN": "人工接管 · 隐私幕布已开启",
    "en-US": "Takeover · Privacy Curtain ON — Mind Blocked",
  },
  profileKindAnonymous: {
    "zh-CN": "匿名无状态仓",
    "en-US": "Anonymous Ephemeral",
  },
  profileKindAuthenticated: {
    "zh-CN": "加密持久个人仓",
    "en-US": "Authenticated Vault",
  },
  dlStatusDownloading: {
    "zh-CN": "下载接收中",
    "en-US": "Downloading",
  },
  dlStatusQuarantined: {
    "zh-CN": "检疫隔离中",
    "en-US": "Quarantined",
  },
  dlStatusExported: {
    "zh-CN": "已安全导出",
    "en-US": "Exported",
  },
  dlStatusFailed: {
    "zh-CN": "已阻断/失败",
    "en-US": "Blocked / Failed",
  },
  grantStatusActive: {
    "zh-CN": "生效中",
    "en-US": "Active",
  },
  grantStatusExpired: {
    "zh-CN": "已过期",
    "en-US": "Expired",
  },
  // Live Browser toolbar & tabs
  toolbarSessionLabel: {
    "zh-CN": "当前会话",
    "en-US": "Active session",
  },
  noActiveSessionOption: {
    "zh-CN": "暂无运行中会话",
    "en-US": "No active session",
  },
  closeSession: {
    "zh-CN": "销毁当前会话",
    "en-US": "Close session",
  },
  closeSessionConfirmTitle: {
    "zh-CN": "关闭隔离浏览会话",
    "en-US": "Close Browser Session",
  },
  closeSessionConfirmBody: {
    "zh-CN": "确认关闭会话“{name}”？匿名仓数据将立即擦除，个人仓将自动 AES-GCM 加密封存。",
    "en-US":
      'Close session "{name}"? Anonymous vault data will be wiped immediately, and authenticated vault data will be sealed with AES-GCM.',
  },
  sessionClosedTip: {
    "zh-CN": "浏览会话已安全回收",
    "en-US": "Browser session closed and cleaned up",
  },
  tabListAria: {
    "zh-CN": "浏览器标签页列表",
    "en-US": "Browser tabs",
  },
  untitledTab: {
    "zh-CN": "新标签页",
    "en-US": "New Tab",
  },
  newTab: {
    "zh-CN": "新建标签页",
    "en-US": "New tab",
  },
  closeTab: {
    "zh-CN": "关闭标签页 {title}",
    "en-US": "Close tab {title}",
  },
  navBack: {
    "zh-CN": "后退",
    "en-US": "Back",
  },
  navForward: {
    "zh-CN": "前进",
    "en-US": "Forward",
  },
  navReload: {
    "zh-CN": "重新加载",
    "en-US": "Reload",
  },
  urlPlaceholder: {
    "zh-CN": "输入 https:// 网址（默认仅放行公网 HTTP/HTTPS，内网须单独授权）",
    "en-US": "Enter https:// URL (public HTTP/HTTPS only by default; LAN requires grant)",
  },
  urlInputAria: {
    "zh-CN": "网址地址栏",
    "en-US": "Address omnibox",
  },
  navigateGo: {
    "zh-CN": "前往",
    "en-US": "Go",
  },
  invalidUrlTip: {
    "zh-CN": "仅允许访问有效的 HTTP 或 HTTPS 网址，危险协议已被拦截",
    "en-US": "Only valid HTTP or HTTPS URLs are permitted; unsafe schemes are blocked",
  },
  copyUrl: {
    "zh-CN": "复制当前网址",
    "en-US": "Copy current URL",
  },
  urlCopiedTip: {
    "zh-CN": "网址已复制到剪贴板",
    "en-US": "URL copied to clipboard",
  },
  clipboardUnavailableTip: {
    "zh-CN": "当前环境无法写入系统剪贴板，请手动复制",
    "en-US": "System clipboard unavailable in this context; please copy manually",
  },
  toggleBookmarkAdd: {
    "zh-CN": "收藏当前页面",
    "en-US": "Bookmark this page",
  },
  toggleBookmarkRemove: {
    "zh-CN": "取消收藏当前页面",
    "en-US": "Remove bookmark for this page",
  },
  explicitPasteBtn: {
    "zh-CN": "单向粘贴",
    "en-US": "Explicit Paste",
  },
  explicitPasteTitle: {
    "zh-CN": "单向显式粘贴至沙箱焦点控件",
    "en-US": "One-Way Explicit Paste into Sandbox",
  },
  explicitPasteDesc: {
    "zh-CN": "沙箱已彻底禁用网页静默读取宿主机剪贴板。在此输入的文本仅单向注入当前焦点输入框。",
    "en-US":
      "Webpages inside the sandbox cannot read your host clipboard. Text entered here is injected one-way into the focused input.",
  },
  explicitPasteLabel: {
    "zh-CN": "待粘贴文本",
    "en-US": "Text to paste",
  },
  explicitPastePlaceholder: {
    "zh-CN": "粘贴或输入需要注入网页焦点框的内容…",
    "en-US": "Enter text to inject into the focused webpage field…",
  },
  explicitPasteConfirm: {
    "zh-CN": "单向注入",
    "en-US": "Inject Text",
  },
  explicitPasteDoneTip: {
    "zh-CN": "文本已单向注入当前页面焦点区域",
    "en-US": "Text injected one-way into the active page",
  },
  uploadFileBtn: {
    "zh-CN": "授权上传",
    "en-US": "Upload File",
  },
  uploadDialogTitle: {
    "zh-CN": "选择单个授权上传至沙箱的文件",
    "en-US": "Select a Single File to Grant for Upload",
  },
  uploadSuccessTip: {
    "zh-CN": "单文件“{name}”已拷入沙箱临时只读上传槽",
    "en-US": 'Granted file "{name}" staged into sandbox read-only upload slot',
  },
  uploadFailedTip: {
    "zh-CN": "授权文件上传失败",
    "en-US": "Failed to upload granted file",
  },
  moreTools: {
    "zh-CN": "更多工具",
    "en-US": "More tools",
  },
  takeOverShort: {
    "zh-CN": "人工接管",
    "en-US": "Take over",
  },
  handBackShort: {
    "zh-CN": "交还主脑",
    "en-US": "Hand back",
  },
  takeoverEnableBtn: {
    "zh-CN": "人工接管（开启隐私幕布）",
    "en-US": "Take Over (Privacy Curtain)",
  },
  takeoverReleaseBtn: {
    "zh-CN": "交还主脑（关闭隐私幕布）",
    "en-US": "Hand Back to Mind",
  },
  takeoverEnabledTip: {
    "zh-CN": "已进入人工接管并锁定隐私幕布，主脑截图与语义树访问已硬阻断",
    "en-US":
      "Human takeover active with Privacy Curtain ON; Mind screenshots and DOM reads are blocked",
  },
  takeoverReleasedTip: {
    "zh-CN": "已关闭隐私幕布并将协同控制权交还主脑",
    "en-US": "Privacy Curtain lifted; co-browsing control handed back to Mind",
  },
  takeoverAutoYieldTip: {
    "zh-CN": "检测到人工点击，已自动开启隐私幕布并挂起主脑操作",
    "en-US": "Human click detected; Privacy Curtain enabled automatically to pause Mind",
  },
  takeoverFailedTip: {
    "zh-CN": "切换人工接管状态失败",
    "en-US": "Failed to toggle human takeover state",
  },
  // Viewport canvas & empty states
  noSessionEmptyTitle: {
    "zh-CN": "当前没有运行中的隔离浏览器会话",
    "en-US": "No Isolated Browser Session Running",
  },
  noSessionEmptyDesc: {
    "zh-CN": "需要保留登录状态时，请在个人仓中登录，下次打开同一个仓。匿名会话关闭后会清除数据。",
    "en-US":
      "Sign in using a personal vault and reopen the same vault next time. Anonymous sessions clear data on close.",
  },
  createPersonal: {
    "zh-CN": "新建加密个人仓",
    "en-US": "Create personal vault",
  },
  resumePersonal: {
    "zh-CN": "打开个人仓「{name}」",
    "en-US": "Open personal vault “{name}”",
  },
  quickLaunchAnonymous: {
    "zh-CN": "一键启动匿名无状态会话",
    "en-US": "Quick Launch Anonymous Session",
  },
  manageProfilesBtn: {
    "zh-CN": "管理会话仓与代理",
    "en-US": "Manage Profiles & Proxy",
  },
  viewportCanvasAria: {
    "zh-CN": "远程沙箱浏览器交互画面（点击后支持键盘与中文输入法直通）",
    "en-US": "Interactive remote browser viewport (click to focus keyboard and IME input)",
  },
  viewportImeAria: {
    "zh-CN": "远程浏览器输入法透传焦点区",
    "en-US": "Remote browser IME composition input",
  },
  viewportWaitingFrames: {
    "zh-CN": "隔离单元已就绪，正在等待画面帧推送…",
    "en-US": "Isolated unit connected; awaiting live screencast frames…",
  },
  viewportDisconnected: {
    "zh-CN": "画面流连接已断开",
    "en-US": "Viewport stream disconnected",
  },
  viewportReconnectBtn: {
    "zh-CN": "重新连接画面流",
    "en-US": "Reconnect Stream",
  },
  privacyCurtainOverlayBadge: {
    "zh-CN": "隐私幕布保护中 · 主脑零可见",
    "en-US": "Privacy Curtain Active · Hidden from Mind",
  },
  mindCursorFallbackLabel: {
    "zh-CN": "主脑操作焦点",
    "en-US": "Mind Focus",
  },
  // Profiles & Proxy view
  createProfileBtn: {
    "zh-CN": "新建会话仓",
    "en-US": "New Profile Vault",
  },
  launchQuickAnonBtn: {
    "zh-CN": "新建并启动匿名仓",
    "en-US": "Launch Ephemeral Vault",
  },
  securityTierAnonTitle: {
    "zh-CN": "匿名无状态公开仓（Anonymous Ephemeral）",
    "en-US": "Anonymous Ephemeral Vault",
  },
  securityTierAnonState: {
    "zh-CN": "退出即焚",
    "en-US": "Wiped on Exit",
  },
  securityTierAnonDesc: {
    "zh-CN": "零持久化 Cookie 与存储，每次会话独立内存目录，关闭后整组 cgroup 与临时目录原子清空。",
    "en-US":
      "Zero persistent cookies or storage. Runs in a fresh ephemeral directory and wipes all state when closed.",
  },
  securityTierAuthTitle: {
    "zh-CN": "加密持久个人仓（Authenticated Vault）",
    "en-US": "Authenticated Personal Vault",
  },
  securityTierAuthState: {
    "zh-CN": "AES-GCM 封存",
    "en-US": "AES-GCM Sealed",
  },
  securityTierAuthDesc: {
    "zh-CN":
      "物理绑定当前 Harbor 账号，后台无人值守委托硬阻断；会话休眠后使用内核密钥库 AES-256-GCM 加密封存。",
    "en-US":
      "Strictly bound to your Harbor account, blocked from background delegation, and sealed with AES-256-GCM at rest.",
  },
  nativeEngine: { "zh-CN": "系统沙箱（默认）", "en-US": "System sandbox (default)" },
  selkiesEngine: { "zh-CN": "Docker + Selkies", "en-US": "Docker + Selkies" },
  engineLabel: { "zh-CN": "新会话的浏览器引擎", "en-US": "Browser engine for new sessions" },
  engineElevation: {
    "zh-CN":
      "允许本账号的桌面和主脑使用当前 Docker 镜像与固定规格新建 Chrome 会话，切回系统沙箱可撤销。",
    "en-US":
      "Allow this account and Mind to start Chrome sessions with the current Docker image and fixed settings. Switch to the system sandbox to revoke.",
  },
  engineReauthorize: {
    "zh-CN": "重新授权 Docker + Selkies",
    "en-US": "Reauthorize Docker + Selkies",
  },
  engineHint: {
    "zh-CN":
      "桌面和主脑新建会话时使用此引擎。Docker + Selkies 在配置时授权一次，镜像或隔离规格变更后需重新授权。切回系统沙箱可撤销授权。已有会话不受影响，探索舱始终使用系统沙箱。",
    "en-US":
      "New desktop and Mind sessions use this engine. Authorize Docker + Selkies once, then reauthorize if the image or isolation settings change. Switch back to revoke access. Existing sessions stay open. Scout always uses the system sandbox.",
  },
  engineSaved: { "zh-CN": "已保存新会话的引擎设置", "en-US": "Engine saved for new sessions" },
  engineFailed: { "zh-CN": "无法保存浏览器引擎设置", "en-US": "Could not save browser engine" },
  runtimeStatusTitle: {
    "zh-CN": "系统沙箱状态",
    "en-US": "System sandbox status",
  },
  runtimeReadyBadge: {
    "zh-CN": "原生沙箱可用",
    "en-US": "Native Sandbox Ready",
  },
  runtimeDegradedBadge: {
    "zh-CN": "组件缺失",
    "en-US": "Runtime Missing",
  },
  runtimeStatusDesc: {
    "zh-CN":
      "内核路径：{binary} · 虚拟显示 Xvfb：{xvfb} · 外层隔离：systemd PrivateNetwork + 内层 UserNS/Seccomp",
    "en-US":
      "Binary: {binary} · Virtual display Xvfb: {xvfb} · Isolation: systemd PrivateNetwork + inner UserNS/Seccomp",
  },
  availableWord: {
    "zh-CN": "已就绪",
    "en-US": "Available",
  },
  unavailableWord: {
    "zh-CN": "未就绪",
    "en-US": "Unavailable",
  },
  notDetectedWord: {
    "zh-CN": "未检测到",
    "en-US": "Not detected",
  },
  profilesEmptyTitle: {
    "zh-CN": "尚未创建浏览器会话仓",
    "en-US": "No Browser Profile Vaults Yet",
  },
  profilesEmptyDesc: {
    "zh-CN":
      "创建匿名无状态公开仓或加密个人仓，并可选绑定 Harbor Ladder SOCKS5/HTTP 洁净出口代理。",
    "en-US":
      "Create an anonymous ephemeral vault or an encrypted authenticated vault, optionally chained to a Harbor Ladder proxy.",
  },
  colProfileName: {
    "zh-CN": "会话仓名称",
    "en-US": "Vault Name",
  },
  colProfileKind: {
    "zh-CN": "隔离类型",
    "en-US": "Isolation Tier",
  },
  colUpstreamProxy: {
    "zh-CN": "出站代理链路",
    "en-US": "Upstream Proxy",
  },
  colVaultSeal: {
    "zh-CN": "封存状态",
    "en-US": "Vault State",
  },
  colCreatedAt: {
    "zh-CN": "创建时间",
    "en-US": "Created",
  },
  colActions: {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  directEgressLabel: {
    "zh-CN": "沙箱受控直连（SSRF 守卫）",
    "en-US": "Guarded Direct Egress",
  },
  vaultSealedLabel: {
    "zh-CN": "已加密封存",
    "en-US": "AES-GCM Sealed",
  },
  vaultEphemeralLabel: {
    "zh-CN": "内存瞬态",
    "en-US": "In-Memory Ephemeral",
  },
  vaultUnsealedActiveLabel: {
    "zh-CN": "运行挂载中",
    "en-US": "Active in Sandbox",
  },
  actionLaunchSession: {
    "zh-CN": "启动会话",
    "en-US": "Launch Session",
  },
  actionOpenActiveSession: {
    "zh-CN": "切至会话",
    "en-US": "Focus Session",
  },
  actionDelete: {
    "zh-CN": "删除",
    "en-US": "Delete",
  },
  createProfileModalTitle: {
    "zh-CN": "新建隔离浏览器会话仓",
    "en-US": "Create Isolated Browser Profile Vault",
  },
  createProfileConfirm: {
    "zh-CN": "创建会话仓",
    "en-US": "Create Vault",
  },
  fieldProfileName: {
    "zh-CN": "会话仓名称",
    "en-US": "Profile Name",
  },
  fieldProfileNamePlaceholder: {
    "zh-CN": "例如：公开技术检索 / GitHub 个人工作仓",
    "en-US": "e.g., Public Docs Lookup / GitHub Personal Vault",
  },
  fieldProfileKind: {
    "zh-CN": "会话仓隔离级别",
    "en-US": "Vault Isolation Tier",
  },
  fieldBindProxySwitch: {
    "zh-CN": "绑定上游代理（如 Harbor Ladder 本地洁净出口）",
    "en-US": "Chain through upstream proxy (e.g., Harbor Ladder local clean exit)",
  },
  fieldProxyUrl: {
    "zh-CN": "上游代理地址（HTTP / SOCKS5）",
    "en-US": "Upstream Proxy URL (HTTP / SOCKS5)",
  },
  fieldProxyUrlPlaceholder: {
    "zh-CN": "例如：socks5://127.0.0.1:10808 或 http://127.0.0.1:7890",
    "en-US": "e.g., socks5://127.0.0.1:10808 or http://127.0.0.1:7890",
  },
  fieldAutoLaunchSwitch: {
    "zh-CN": "创建后立即启动沙箱浏览会话",
    "en-US": "Launch isolated session immediately after creation",
  },
  profileNameRequiredTip: {
    "zh-CN": "请输入会话仓名称",
    "en-US": "Please enter a profile vault name",
  },
  invalidProxyUrlTip: {
    "zh-CN": "上游代理格式无效，请使用 http://、https:// 或 socks5:// 加主机与端口",
    "en-US": "Invalid proxy URL; must use http://, https://, or socks5:// with host and port",
  },
  profileCreatedTip: {
    "zh-CN": "会话仓“{name}”已创建",
    "en-US": 'Profile vault "{name}" created',
  },
  sessionLaunchedTip: {
    "zh-CN": "隔离会话已启动",
    "en-US": "Isolated browser session launched",
  },
  deleteProfileConfirmTitle: {
    "zh-CN": "删除会话仓",
    "en-US": "Delete Profile Vault",
  },
  deleteProfileConfirmBody: {
    "zh-CN": "确认永久删除会话仓“{name}”及其加密归档数据？此操作不可撤销。",
    "en-US":
      'Permanently delete profile vault "{name}" and its encrypted archive? This cannot be undone.',
  },
  profileDeletedTip: {
    "zh-CN": "会话仓已删除",
    "en-US": "Profile vault deleted",
  },
  // Quarantined Downloads view
  downloadsQuotaSummary: {
    "zh-CN": "检疫区已用 {used} / 上限 {limit}",
    "en-US": "Quarantine {used} / {limit} cap",
  },
  downloadsPolicyNote: {
    "zh-CN":
      "所有网页下载均被限制在 256 MiB 独立 tmpfs 检疫区内，须由人工确认目标位置后经 FileGrant 安全导出。",
    "en-US":
      "Web downloads are confined to a 256 MiB tmpfs quarantine and can only reach host storage via explicit human FileGrant save confirmation.",
  },
  downloadsNoSessionTitle: {
    "zh-CN": "请先选择或启动浏览会话以查看下载检疫区",
    "en-US": "Select or Launch a Session to View Quarantined Downloads",
  },
  downloadsEmptyTitle: {
    "zh-CN": "当前会话检疫区暂无下载文件",
    "en-US": "No Quarantined Downloads in This Session",
  },
  downloadsEmptyDesc: {
    "zh-CN": "网页触发的单文件下载将暂存于此隔离区，不会静默落入宿主机目录。",
    "en-US":
      "Files downloaded inside the session are held here in isolation and never silently written to host folders.",
  },
  colFileName: {
    "zh-CN": "文件名",
    "en-US": "File Name",
  },
  colFileSize: {
    "zh-CN": "大小",
    "en-US": "Size",
  },
  colDigest: {
    "zh-CN": "SHA-256 摘要",
    "en-US": "SHA-256 Digest",
  },
  colStatus: {
    "zh-CN": "状态",
    "en-US": "Status",
  },
  actionExportDownload: {
    "zh-CN": "授权导出",
    "en-US": "Export Safely",
  },
  saveDownloadDialogTitle: {
    "zh-CN": "将检疫区文件安全导出至宿主机",
    "en-US": "Export Quarantined Download to Host",
  },
  downloadExportedTip: {
    "zh-CN": "文件“{name}”已通过受控授权安全导出",
    "en-US": 'File "{name}" safely exported via FileGrant',
  },
  downloadExportFailedTip: {
    "zh-CN": "导出检疫区文件失败",
    "en-US": "Failed to export quarantined file",
  },
  // Intranet Access Grants view
  newIntranetGrantBtn: {
    "zh-CN": "新增内网授权（需 Sudo）",
    "en-US": "New Intranet Grant (Sudo)",
  },
  intranetBaselineTitle: {
    "zh-CN": "零 TOCTOU 出站代理防 SSRF 基线",
    "en-US": "Zero-TOCTOU Egress SSRF Guard Baseline",
  },
  intranetBaselineState: {
    "zh-CN": "默认全阻断",
    "en-US": "Blocked by Default",
  },
  intranetBaselineDesc: {
    "zh-CN":
      "永久硬阻断本机回环（127.0.0.0/8、::1）、链路本地与云元数据（169.254.0.0/16、100.100.100.200、fe80::/10）；默认阻断私网 RFC 1918（10/8、172.16/12、192.168/16）、IPv6 ULA（fc00::/7）与 Tailscale/CGNAT（100.64.0.0/10），仅按短时 Sudo 授权单精确放行目标与端口。",
    "en-US":
      "Permanently blocks loopback (127.0.0.0/8, ::1) and cloud metadata/link-local (169.254.0.0/16, 100.100.100.200, fe80::/10). Blocks RFC 1918, IPv6 ULA (fc00::/7), and Tailscale/CGNAT (100.64.0.0/10) unless matched by an active Sudo-approved TTL grant.",
  },
  intranetEmptyTitle: {
    "zh-CN": "当前无生效或历史内网访问授权单",
    "en-US": "No Intranet Access Grants Configured",
  },
  intranetEmptyDesc: {
    "zh-CN":
      "所有私网与 Tailscale 组网地址当前均处于物理隔离拦截态。需要访问内网管理面板时可由管理员提权签发限时票据。",
    "en-US":
      "All RFC 1918 and Tailscale addresses are currently airgapped. Sudo-elevated admins can issue scoped TTL grants when needed.",
  },
  colHostOrCidr: {
    "zh-CN": "授权主机 / CIDR",
    "en-US": "Host / CIDR",
  },
  colAllowedPorts: {
    "zh-CN": "允许端口",
    "en-US": "Allowed Ports",
  },
  colReason: {
    "zh-CN": "审计事由",
    "en-US": "Audit Reason",
  },
  colExpiresAt: {
    "zh-CN": "到期时间",
    "en-US": "Expires At",
  },
  actionRevokeGrant: {
    "zh-CN": "撤销授权",
    "en-US": "Revoke",
  },
  intranetModalTitle: {
    "zh-CN": "签发限时内网访问授权单（Sudo 门控）",
    "en-US": "Issue Scoped Intranet Access Grant (Sudo Gated)",
  },
  intranetModalConfirm: {
    "zh-CN": "签发授权单",
    "en-US": "Authorize Grant",
  },
  fieldBoundProfile: {
    "zh-CN": "绑定目标会话仓",
    "en-US": "Target Profile Vault",
  },
  fieldHostOrCidr: {
    "zh-CN": "内网主机名、IP 或 CIDR 网段",
    "en-US": "Intranet Hostname, IP, or CIDR",
  },
  fieldHostOrCidrPlaceholder: {
    "zh-CN": "例如：192.168.1.10、10.0.0.0/24 或 nas.tailnet.ts.net",
    "en-US": "e.g., 192.168.1.10, 10.0.0.0/24, or nas.tailnet.ts.net",
  },
  fieldAllowedPorts: {
    "zh-CN": "允许访问端口（逗号分隔）",
    "en-US": "Allowed Ports (comma-separated)",
  },
  fieldAllowedPortsPlaceholder: {
    "zh-CN": "例如：80, 443, 8080, 8443",
    "en-US": "e.g., 80, 443, 8080, 8443",
  },
  fieldTtlMinutes: {
    "zh-CN": "授权有效时长（分钟，1–1440）",
    "en-US": "Grant TTL (minutes, 1–1440)",
  },
  fieldGrantReason: {
    "zh-CN": "授权事由（写入防篡改审计链）",
    "en-US": "Audit Reason (recorded in hash-chained audit log)",
  },
  fieldGrantReasonPlaceholder: {
    "zh-CN": "例如：临时登录路由器管理后台核查端口映射",
    "en-US": "e.g., Temporary router admin console inspection",
  },
  grantErrProfileRequired: {
    "zh-CN": "请先选择需要绑定授权的会话仓",
    "en-US": "Please select a target profile vault",
  },
  grantErrPermanentlyBlocked: {
    "zh-CN": "本机回环（127.0.0.0/8、::1）与云元数据/链路本地地址被永久硬阻断，禁止签发放行票据",
    "en-US":
      "Loopback (127.0.0.0/8, ::1) and cloud metadata/link-local addresses are permanently blocked and cannot be granted",
  },
  grantErrInvalidHostOrCidr: {
    "zh-CN": "请输入合法的内网主机名、IP 地址或 CIDR 掩码",
    "en-US": "Enter a valid hostname, IP address, or CIDR prefix",
  },
  grantErrInvalidPorts: {
    "zh-CN": "请输入 1–65535 之间的有效端口号（多个端口以逗号分隔）",
    "en-US": "Enter one or more valid ports between 1 and 65535 (comma-separated)",
  },
  grantErrInvalidTtl: {
    "zh-CN": "授权有效时长须为 1 至 1440 分钟之间的整数",
    "en-US": "TTL must be an integer between 1 and 1440 minutes",
  },
  grantErrReasonRequired: {
    "zh-CN": "请填写不少于 2 个字符的审计事由",
    "en-US": "Please provide an audit reason (at least 2 characters)",
  },
  grantCreatedTip: {
    "zh-CN": "内网访问授权单已签发并记入审计日志",
    "en-US": "Intranet access grant issued and recorded in audit log",
  },
  revokeGrantConfirmTitle: {
    "zh-CN": "撤销内网访问授权",
    "en-US": "Revoke Intranet Access Grant",
  },
  revokeGrantConfirmBody: {
    "zh-CN": "确认立即撤销对“{target}”的内网放行票据？代理层将即刻恢复阻断。",
    "en-US":
      'Immediately revoke intranet access to "{target}"? The egress proxy will block new connections right away.',
  },
  grantRevokedTip: {
    "zh-CN": "内网访问授权单已撤销",
    "en-US": "Intranet access grant revoked",
  },
  // Bookmarks view
  searchBookmarksPlaceholder: {
    "zh-CN": "按标题或网址搜索书签…",
    "en-US": "Search bookmarks by title or URL…",
  },
  addBookmarkBtn: {
    "zh-CN": "新增书签",
    "en-US": "Add Bookmark",
  },
  bookmarksEmptyTitle: {
    "zh-CN": "暂无匹配的收藏书签",
    "en-US": "No Matching Bookmarks",
  },
  bookmarksEmptyDesc: {
    "zh-CN": "可在浏览工具栏点击星标一键收藏，或在此手动添加常用可信站点。",
    "en-US": "Click the star in the live address bar or add trusted sites manually here.",
  },
  colBookmarkTitle: {
    "zh-CN": "书签名称",
    "en-US": "Bookmark Title",
  },
  colBookmarkUrl: {
    "zh-CN": "目标网址",
    "en-US": "Target URL",
  },
  actionOpenInBrowser: {
    "zh-CN": "在视口打开",
    "en-US": "Open in Browser",
  },
  actionCopyUrl: {
    "zh-CN": "复制链接",
    "en-US": "Copy URL",
  },
  addBookmarkModalTitle: {
    "zh-CN": "新增收藏书签",
    "en-US": "Add Bookmark",
  },
  addBookmarkConfirm: {
    "zh-CN": "保存书签",
    "en-US": "Save Bookmark",
  },
  fieldBookmarkTitle: {
    "zh-CN": "书签标题",
    "en-US": "Bookmark Title",
  },
  fieldBookmarkTitlePlaceholder: {
    "zh-CN": "例如：HarborOS 官方文档",
    "en-US": "e.g., HarborOS Documentation",
  },
  fieldBookmarkUrl: {
    "zh-CN": "网址（HTTP / HTTPS）",
    "en-US": "URL (HTTP / HTTPS)",
  },
  bookmarkAddedTip: {
    "zh-CN": "已添加书签“{title}”",
    "en-US": 'Bookmark "{title}" saved',
  },
  bookmarkRemovedTip: {
    "zh-CN": "书签已移除",
    "en-US": "Bookmark removed",
  },
  deleteBookmarkConfirmTitle: {
    "zh-CN": "删除书签",
    "en-US": "Delete Bookmark",
  },
  deleteBookmarkConfirmBody: {
    "zh-CN": "确认删除书签“{title}”？",
    "en-US": 'Delete bookmark "{title}"?',
  },
  // Intent & file handler notifications
  fileHandlerBlockedTip: {
    "zh-CN":
      "已接收文件“{name}”打开请求；隔离沙箱禁止直读宿主机 file:// 路径，请在工具栏通过受控文件授权或 HTTP 地址打开。",
    "en-US":
      'Received open request for "{name}"; direct host file:// access is blocked by the airgap sandbox. Use an HTTP(S) URL or explicit file grant.',
  },
} as const;

export type BrowserMessageKey = keyof typeof BROWSER_MESSAGES;

export const t = createTranslator(BROWSER_MESSAGES);

export function createBrowserEnumDictionaries(): ComputedRef<DesktopEnumDictionaries> {
  return computed<DesktopEnumDictionaries>(() => {
    const version = desktopLocale.value;
    const definitions: Record<string, DesktopEnumDictionary> = {
      "browser.security": {
        key: "browser.security",
        name: "Browser Security Indicator",
        version,
        items: [
          { value: "https", label: t("secHttps"), color: "success" },
          { value: "http", label: t("secHttp"), color: "warning" },
          { value: "lan-authorized", label: t("secLanAuthorized"), color: "info" },
          { value: "anonymous-vault", label: t("secAnonymousVault"), color: "neutral" },
          { value: "authenticated-vault", label: t("secAuthenticatedVault"), color: "primary" },
        ],
      },
      "browser.cobrowse": {
        key: "browser.cobrowse",
        name: "Browser Co-Browsing Mode",
        version,
        items: [
          { value: "idle", label: t("coBrowseIdle"), color: "neutral" },
          { value: "mind-active", label: t("coBrowseMindActive"), color: "primary" },
          { value: "takeover", label: t("coBrowseTakeover"), color: "warning" },
        ],
      },
      "browser.profileKind": {
        key: "browser.profileKind",
        name: "Browser Profile Isolation Tier",
        version,
        items: [
          { value: "anonymous", label: t("profileKindAnonymous"), color: "info" },
          { value: "authenticated", label: t("profileKindAuthenticated"), color: "primary" },
        ],
      },
      "browser.downloadStatus": {
        key: "browser.downloadStatus",
        name: "Browser Quarantine Download Status",
        version,
        items: [
          { value: "downloading", label: t("dlStatusDownloading"), color: "info" },
          { value: "quarantined", label: t("dlStatusQuarantined"), color: "warning" },
          { value: "exported", label: t("dlStatusExported"), color: "success" },
          { value: "failed", label: t("dlStatusFailed"), color: "danger" },
        ],
      },
      "browser.grantStatus": {
        key: "browser.grantStatus",
        name: "Browser Intranet Grant Status",
        version,
        items: [
          { value: "active", label: t("grantStatusActive"), color: "success" },
          { value: "expired", label: t("grantStatusExpired"), color: "neutral" },
        ],
      },
    };

    return {
      async get(key: string): Promise<DesktopEnumDictionary> {
        const match = definitions[key];
        if (!match) {
          throw new Error(`Unknown browser enum dictionary: ${key}`);
        }
        return match;
      },
    };
  });
}

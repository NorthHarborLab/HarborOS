import {
  createTranslator,
  desktopLocale,
  type DesktopEnumDictionaries,
  type DesktopEnumDictionary,
} from "@mistyberry/desktop-sdk";
import { computed, type ComputedRef } from "vue";

export const BROWSER_MESSAGES = {
  personalDefault: {
    "zh-CN": "默认个人仓 · 保留登录",
    "en-US": "Personal · Saved",
  },
  resumeDefault: { "zh-CN": "返回个人浏览", "en-US": "Resume personal browsing" },
  connectName: { "zh-CN": "连接扩展", "en-US": "Connect extension" },
  pairName: { "zh-CN": "设备名称", "en-US": "Device name" },
  pairToken: { "zh-CN": "粘贴扩展配对码", "en-US": "Paste pairing code" },
  pairHelp: {
    "zh-CN":
      "下载并解压，在本机 Chrome 扩展程序页开启开发者模式，选择「加载已解压的扩展程序」。点击 MistyBerry Connect 获取配对码。Docker 已内置，无需配对。",
    "en-US":
      "Unzip the download. In Chrome Extensions, enable Developer mode and load the unpacked folder. Get a code from MistyBerry Connect. Docker connects automatically.",
  },
  pairWarning: {
    "zh-CN":
      "仅在可信桌面配对。共享页面可能包含隐私信息。请在另一个 Chrome 窗口打开目标网页，保持此窗口在线。",
    "en-US":
      "Pair only on a trusted desktop. Shared pages may contain private data. Open the target in a separate Chrome window and keep this one open.",
  },
  pairDownload: { "zh-CN": "下载 Chrome 扩展", "en-US": "Download Chrome extension" },
  pairStart: { "zh-CN": "连接", "en-US": "Connect" },
  pairStop: { "zh-CN": "断开", "en-US": "Disconnect" },
  pairWaiting: { "zh-CN": "正在配对…", "en-US": "Pairing…" },
  pairReady: {
    "zh-CN": "已连接，请在目标页点击扩展并授权共享",
    "en-US": "Connected. Use the extension on the target page to share it.",
  },
  pairRead: { "zh-CN": "共享中 · 只读", "en-US": "Sharing · Read only" },
  pairScroll: { "zh-CN": "共享中 · 可滚动", "en-US": "Sharing · Scroll allowed" },
  pairFailed: {
    "zh-CN": "扩展连接已关闭或配对码失效，请在同一 Chrome 中重新配对。",
    "en-US": "Disconnected or code expired. Pair again in the same Chrome profile.",
  },
  webStoreTitle: {
    "zh-CN": "允许在新容器中安装其他 Chrome 扩展",
    "en-US": "Allow other Chrome extensions in new containers",
  },
  webStoreHint: {
    "zh-CN":
      "重新授权后，可在容器的 Chrome 应用商店安装多个扩展。扩展可能读取登录信息或修改网页，请只安装可信扩展。",
    "en-US":
      "Reauthorize and install extensions through the Chrome Web Store. Extensions may access signed-in pages or change content. Use trusted extensions only.",
  },
  desktopTitle: {
    "zh-CN": "新容器的地区与资源上限",
    "en-US": "Region and limits for new containers",
  },
  langZhCN: { "zh-CN": "简体中文（中国）", "en-US": "Chinese (Simplified, China)" },
  langZhTW: { "zh-CN": "繁體中文（台灣）", "en-US": "Chinese (Traditional, Taiwan)" },
  langEnUS: { "zh-CN": "英语（美国）", "en-US": "English (US)" },
  langEnGB: { "zh-CN": "英语（英国）", "en-US": "English (UK)" },
  cpuAndShm: { "zh-CN": "CPU 核数 · 共享内存", "en-US": "Cores · Shared memory" },
  desktopLocale: { "zh-CN": "语言与地区", "en-US": "Language and region" },
  desktopZone: { "zh-CN": "时区", "en-US": "Time zone" },
  desktopCpu: { "zh-CN": "CPU 核数", "en-US": "CPU cores" },
  desktopMemory: { "zh-CN": "内存", "en-US": "Memory" },
  desktopShm: { "zh-CN": "共享内存", "en-US": "Shared memory" },
  desktopHint: {
    "zh-CN":
      "每个新会话单独计算上限，共享内存计入总内存。保存需要重新授权，运行中的会话保持原设置。",
    "en-US":
      "Limits apply per new session. Shared memory counts toward the memory limit. Saving requires authorization and leaves running sessions unchanged.",
  },
  applyDesktop: { "zh-CN": "保存并授权", "en-US": "Save and authorize" },
  probeImage: { "zh-CN": "运行镜像自检", "en-US": "Test image" },
  probeBusy: { "zh-CN": "自检中…", "en-US": "Testing…" },
  probeElevation: {
    "zh-CN": "启动一次性无网容器，检查字体、音频、Chrome 和媒体能力。不会读取会话仓。",
    "en-US":
      "Test fonts, audio, Chrome and media support in a disposable offline container without access to profiles.",
  },
  probeFailed: { "zh-CN": "镜像自检失败", "en-US": "Image test failed" },
  probeReport: {
    "zh-CN":
      "Chrome {chrome} · 字体、地区、音频与截图通过 · WebGL {gl} · H.264 {h264} · 低功耗解码预估 {efficient}。结果来自无网空白页，不能确认硬件加速。",
    "en-US":
      "Chrome {chrome} · Fonts, locales, audio and screenshot passed · WebGL {gl} · H.264 {h264} · Power-efficient decode estimate {efficient}. This offline blank-tab test cannot confirm hardware acceleration.",
  },
  available: { "zh-CN": "可用", "en-US": "available" },
  unavailable: { "zh-CN": "不可用", "en-US": "unavailable" },
  yesHint: { "zh-CN": "是", "en-US": "yes" },
  noHint: { "zh-CN": "否", "en-US": "no" },
  diagnostics: { "zh-CN": "会话快照", "en-US": "Session snapshot" },
  refreshDiagnostics: { "zh-CN": "刷新会话快照", "en-US": "Refresh session snapshot" },
  cpuThrottled: { "zh-CN": "CPU 限流周期", "en-US": "Throttled periods" },
  memoryHigh: {
    "zh-CN": "内存用量含缓存，已达上限的 85% 以上。",
    "en-US": "Memory including cache is at least 85% of the limit.",
  },
  lastRoute: { "zh-CN": "上次建连", "en-US": "Last connection" },
  hostRoute: { "zh-CN": "宿主机分流", "en-US": "Host routing" },
  publicTarget: { "zh-CN": "公网", "en-US": "Public" },
  intranetTarget: { "zh-CN": "内网", "en-US": "LAN" },
  connectCount: { "zh-CN": "建连次数 · 最近耗时", "en-US": "Connections · Latest" },
  dnsCounts: { "zh-CN": "系统 DNS / 补查 / IP", "en-US": "DNS / Fallback / IP" },
  dnsAndPolicy: { "zh-CN": "解析失败 / 策略拒绝", "en-US": "DNS errors / Blocked" },
  failedConnect: { "zh-CN": "超时 / 其他建连失败", "en-US": "Timeouts / Other failures" },
  networkHint: {
    "zh-CN":
      "仅统计本会话的代理建连，含后台请求。虚拟地址会触发 DNS 补查。最终出口和规则请在分流应用中核对。",
    "en-US":
      "Session proxy totals include background traffic. Virtual addresses trigger DNS fallback. Check final routes and rules in your routing app.",
  },
  snapshotMissing: {
    "zh-CN": "快照暂不可用，请刷新重试。",
    "en-US": "Snapshot unavailable. Refresh to try again.",
  },
  networkScope: {
    "zh-CN":
      "允许「{name}」的所有网页访问内网？授权覆盖全部可用内网地址和端口，仅限当前会话，关闭浏览器后失效。回环地址、云元数据及高风险端口仍受限。",
    "en-US":
      "Allow all pages in “{name}” to access intranet addresses and ports until this session closes? Loopback, cloud metadata and high-risk ports remain blocked.",
  },
  networkRevoke: {
    "zh-CN": "立即断开「{name}」的内网连接并撤销授权？",
    "en-US": "Disconnect intranet connections and revoke access for “{name}”?",
  },
  networkElevation: {
    "zh-CN": "为当前浏览器会话开启内网访问",
    "en-US": "Enable intranet access for the current browser session",
  },
  allowNetwork: { "zh-CN": "允许访问", "en-US": "Allow access" },
  disableNetwork: { "zh-CN": "撤销内网访问", "en-US": "Revoke intranet access" },
  networkEnabled: {
    "zh-CN": "已允许当前会话访问内网",
    "en-US": "Intranet access enabled for this session",
  },
  networkDisabled: { "zh-CN": "已撤销内网访问", "en-US": "Intranet access revoked" },
  chooseUpload: { "zh-CN": "选择上传文件", "en-US": "Choose files to upload" },
  fromMistyBerry: { "zh-CN": "MistyBerry 文件", "en-US": "MistyBerry files" },
  fromDevice: { "zh-CN": "此设备", "en-US": "This device" },
  uploadOne: {
    "zh-CN": "从 MistyBerry 文件管理器或此设备选择一个文件交给当前网页。",
    "en-US": "Choose a file from MistyBerry or this device to share with the current page.",
  },
  uploadMany: {
    "zh-CN": "从 MistyBerry 文件管理器或此设备选择文件交给当前网页，每次最多 16 个。",
    "en-US": "Share up to 16 files from MistyBerry or this device with the current page.",
  },
  selectionLimit: {
    "zh-CN": "每次最多选择 16 个文件，单个文件不超过 128 MiB，每个会话累计不超过 256 MiB。",
    "en-US": "Select up to 16 files, 128 MiB per file and 256 MiB per session.",
  },
  managerName: { "zh-CN": "MistyBerry Browser", "en-US": "MistyBerry Browser" },
  manageShort: { "zh-CN": "管理", "en-US": "Manage" },
  openManager: { "zh-CN": "展开管理窗口", "en-US": "Open browser manager" },
  sessionHome: { "zh-CN": "浏览器", "en-US": "Browser" },
  startHeading: { "zh-CN": "新建会话", "en-US": "New session" },
  browsingMode: { "zh-CN": "浏览模式", "en-US": "Browsing mode" },
  personalMode: { "zh-CN": "个人浏览", "en-US": "Personal" },
  collaborationMode: { "zh-CN": "主脑协作", "en-US": "Mind collaboration" },
  personalModeHint: {
    "zh-CN": "仅你可操作，主脑无法查看或接管。",
    "en-US": "Only you can browse. Mind cannot view or control this session.",
  },
  collaborationHint: {
    "zh-CN": "主脑可查看和操作网页。登录前请先接管。登录状态与个人浏览分开保存。",
    "en-US":
      "Mind can view and control pages. Take over before signing in. Personal sign-ins stay separate.",
  },
  personalWindow: { "zh-CN": "个人浏览窗口", "en-US": "Personal browser window" },
  addressUnavailable: {
    "zh-CN": "未取得网页地址，请在 Chrome 地址栏复制完整网址。",
    "en-US": "Could not read the page URL. Copy the full address from Chrome.",
  },
  launchProfile: { "zh-CN": "会话仓", "en-US": "Profile" },
  startUrl: { "zh-CN": "起始网址", "en-US": "Start URL" },
  startUrlHint: { "zh-CN": "输入网址，留空打开空白页", "en-US": "Enter a URL or leave blank" },
  anonymousHint: {
    "zh-CN": "匿名会话关闭后，浏览记录和登录状态会被清除。",
    "en-US": "History and sign-ins are cleared when the anonymous session ends.",
  },
  personalHint: {
    "zh-CN": "关闭会话时，登录状态会加密保存到个人仓。",
    "en-US": "Sign-ins are encrypted and saved to your profile when the session ends.",
  },
  noWindows: { "zh-CN": "暂无运行中的会话", "en-US": "No active sessions" },
  noWindowsHint: {
    "zh-CN": "打开浏览器后，点击浮动条上的「管理」即可回到这里。",
    "en-US": "After opening the browser, choose Manage on the floating toolbar to return here.",
  },
  emptyTab: { "zh-CN": "空白页", "en-US": "Blank page" },
  currentBrowser: { "zh-CN": "当前", "en-US": "Current" },
  scoutAddSource: { "zh-CN": "添加来源", "en-US": "Add source" },
  scoutLimits: { "zh-CN": "读取限制", "en-US": "Read limits" },
  runningSessions: { "zh-CN": "运行中的会话", "en-US": "Running sessions" },
  newAnonymous: { "zh-CN": "新建匿名会话", "en-US": "New anonymous session" },
  openBrowser: { "zh-CN": "打开浏览器", "en-US": "Open browser" },
  resumeBrowser: { "zh-CN": "继续浏览", "en-US": "Resume" },

  minimizeWindow: { "zh-CN": "最小化窗口", "en-US": "Minimize window" },
  maximizeWindow: { "zh-CN": "最大化窗口", "en-US": "Maximize window" },
  restoreWindow: { "zh-CN": "还原窗口", "en-US": "Restore window" },
  closeBrowser: { "zh-CN": "关闭浏览器", "en-US": "Close browser" },
  closeSelected: { "zh-CN": "关闭此会话", "en-US": "Close this session" },
  closeWindow: { "zh-CN": "关闭窗口，保留会话", "en-US": "Close window and keep sessions" },
  moveWindow: { "zh-CN": "移动窗口", "en-US": "Move window" },
  moveBarAndWindow: {
    "zh-CN": "左右拖动菜单栏，双击复位。按住 Shift 拖动窗口",
    "en-US": "Drag the bar horizontally, double-click to reset. Shift-drag to move the window",
  },
  windowFailed: { "zh-CN": "无法调整浏览器窗口", "en-US": "Could not update the browser window" },
  enableAudio: { "zh-CN": "开启会话声音", "en-US": "Play session audio" },
  muteAudio: { "zh-CN": "关闭会话声音", "en-US": "Mute session audio" },
  audioUnavailable: {
    "zh-CN": "声音连接失败，请确认容器镜像已更新后重试。",
    "en-US": "Audio unavailable. Check the container image and try again.",
  },
  performance: { "zh-CN": "实时性能", "en-US": "Live performance" },
  streamRate: { "zh-CN": "接收码率", "en-US": "Receive rate" },
  streamDecode: { "zh-CN": "解码耗时", "en-US": "Decode time" },
  streamDelay: { "zh-CN": "往返延迟", "en-US": "Round trip" },
  streamDrops: { "zh-CN": "丢帧 / 秒", "en-US": "Drops / s" },
  stripeDrops: { "zh-CN": "合并分条 / 秒", "en-US": "Merged strips / s" },
  streamView: { "zh-CN": "画面尺寸", "en-US": "Frame size" },
  streamWaiting: { "zh-CN": "正在采样…", "en-US": "Sampling…" },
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
  moveBar: {
    "zh-CN": "左右拖动菜单栏，双击复位",
    "en-US": "Drag horizontally, double-click to reset",
  },
  pinBar: { "zh-CN": "固定菜单栏", "en-US": "Pin toolbar" },
  unpinBar: { "zh-CN": "取消固定，自动隐藏", "en-US": "Unpin and auto-hide" },
  hideBar: { "zh-CN": "收起菜单栏并自动隐藏", "en-US": "Collapse and auto-hide toolbar" },
  showBar: { "zh-CN": "显示菜单栏", "en-US": "Show toolbar" },
  backToBrowser: { "zh-CN": "返回浏览器", "en-US": "Back to browser" },
  sectionsLabel: {
    "zh-CN": "浏览器功能导航",
    "en-US": "Browser sections",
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
    "en-US": "Intranet access",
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
  clipboardPlainText: {
    "zh-CN": "未传递剪贴板内容，请选择不超过 8 KiB 的纯文本",
    "en-US": "Clipboard not transferred. Select up to 8 KiB of plain text.",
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
  uploadFailedTip: {
    "zh-CN": "文件上传失败",
    "en-US": "Failed to upload file",
  },
  takeOverShort: {
    "zh-CN": "接管",
    "en-US": "Take over",
  },
  handBackShort: {
    "zh-CN": "交还",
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
      "物理绑定当前 MistyBerry 账号，后台无人值守委托硬阻断；会话休眠后使用内核密钥库 AES-256-GCM 加密封存。",
    "en-US":
      "Strictly bound to your MistyBerry account, blocked from background delegation, and sealed with AES-256-GCM at rest.",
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
  inspectImage: { "zh-CN": "检查容器镜像", "en-US": "Check container image" },
  buildImageTitle: { "zh-CN": "准备 Docker + Selkies", "en-US": "Set up Docker + Selkies" },
  buildImage: { "zh-CN": "构建并授权", "en-US": "Build and authorize" },
  buildImageHint: {
    "zh-CN":
      "本机缺少 {image}。Docker 将联网下载 Debian、Chrome 和 Selkies，使用本机磁盘构建镜像。自检通过后，桌面和主脑将按当前账号使用该引擎。请保持窗口打开，预计需要几分钟。",
    "en-US":
      "The host needs {image}. Docker will download Debian, Chrome and Selkies and build the image on local disk. After verification, this account and Mind will use it. Keep this window open for a few minutes.",
  },
  buildElevation: {
    "zh-CN": "允许构建并验证本机 Docker 镜像，同时授权本账号的桌面和主脑使用它创建浏览器会话。",
    "en-US":
      "Build and verify the local Docker image and allow this account and Mind to use it for browser sessions.",
  },
  imageReady: { "zh-CN": "镜像已就绪", "en-US": "Image ready" },
  imageMissing: { "zh-CN": "本机缺少镜像", "en-US": "Image missing" },
  imageBuilding: {
    "zh-CN": "正在构建并自检，请保持窗口打开",
    "en-US": "Building and verifying. Keep the window open.",
  },
  engineRetry: { "zh-CN": "一键授权并重试", "en-US": "Authorize and retry" },
  engineRetryHint: {
    "zh-CN":
      "当前镜像和容器配置需要授权。确认后，本账号的桌面和主脑可以使用该配置，浏览器会自动重试刚才的新建会话操作。",
    "en-US":
      "The current image and container settings need approval. Allow this account and Mind to use them and retry opening this session.",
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
      "创建匿名无状态公开仓或加密个人仓，并可选绑定 MistyBerry Ladder SOCKS5/HTTP 洁净出口代理。",
    "en-US":
      "Create an anonymous ephemeral vault or an encrypted authenticated vault, optionally chained to a MistyBerry Ladder proxy.",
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
    "zh-CN": "绑定上游代理（如 MistyBerry Ladder 本地洁净出口）",
    "en-US": "Chain through upstream proxy (e.g., MistyBerry Ladder local clean exit)",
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
    "zh-CN": "例如：MistyBerry 官方文档",
    "en-US": "e.g., MistyBerry Documentation",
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

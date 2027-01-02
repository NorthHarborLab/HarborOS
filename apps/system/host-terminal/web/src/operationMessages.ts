import { createTranslator } from "@mistyberry/desktop-sdk";

const messages = {
  dropped: {
    "zh-CN": "已退出提权并关闭本窗口的 root 会话",
    "en-US": "Sudo access ended and root sessions in this window were closed",
  },
  sudoMissing: {
    "zh-CN": "未获得有效的本机提权授权",
    "en-US": "No valid local elevation was granted",
  },
  managedMissing: {
    "zh-CN": "未找到指定的受控远程主机 ({0})",
    "en-US": "Managed remote host not found ({0})",
  },
  connectDenied: {
    "zh-CN": "当前账号缺少终端连接权限 (host.terminal/connect)",
    "en-US": "Connecting requires host.terminal/connect",
  },
  located: {
    "zh-CN": "已定位本机目录 {0}，点击任意远程 SSH 主机即可在底部 SFTP 面板传输",
    "en-US": "Opened {0} locally. Choose an SSH host to transfer files in the SFTP panel.",
  },
  selectFirst: {
    "zh-CN": "请先在终端内拖拽选中需要复制的文本",
    "en-US": "Select text in the terminal before copying",
  },
  copied: {
    "zh-CN": "已复制终端选中文本到剪贴板",
    "en-US": "Copied the selected terminal text",
  },
  emptyClipboard: {
    "zh-CN": "剪贴板中没有可粘贴的文本",
    "en-US": "The clipboard contains no text to paste",
  },
  notReady: {
    "zh-CN": "当前终端会话尚未就绪，无法粘贴输入",
    "en-US": "Wait for the terminal session to be ready before pasting",
  },
  updated: {
    "zh-CN": "远程主机「{0}」已更新",
    "en-US": "Updated remote host {0}",
  },
  created: {
    "zh-CN": "远程主机「{0}」已创建",
    "en-US": "Created remote host {0}",
  },
  deleted: {
    "zh-CN": "远程主机「{0}」已删除",
    "en-US": "Deleted remote host {0}",
  },
  verified: {
    "zh-CN": "主机「{0}」SSH 连通与指纹校验正常",
    "en-US": "SSH connectivity and fingerprint verified for {0}",
  },
  reconnecting: {
    "zh-CN": "已信任主机「{0}」公钥指纹并发起 SSH 重连",
    "en-US": "Trusted the public key fingerprint for {0} and started reconnecting",
  },
  trusted: {
    "zh-CN": "已信任并绑定主机「{0}」的 SHA-256 公钥指纹",
    "en-US": "Saved the trusted SHA-256 public key fingerprint for {0}",
  },
  missing: {
    "zh-CN": "未找到远程主机 ({0})",
    "en-US": "Remote host not found ({0})",
  },
  transferDenied: {
    "zh-CN": "当前账号缺少 SFTP 文件传输权限 (host.sftp/transfer)",
    "en-US": "File transfers require host.sftp/transfer",
  },
  unsupported: {
    "zh-CN": "当前远程 SSH 服务器不支持 SFTP 子系统，无法发起传输",
    "en-US": "This SSH server does not support SFTP",
  },
  queued: {
    "zh-CN": "已加入 {0} 个上传任务（支持断点续传）",
    "en-US": "Queued {0} resumable uploads",
  },
  badPath: {
    "zh-CN": "无法解析传输目标路径",
    "en-US": "Could not resolve the transfer destination",
  },
  receiving: {
    "zh-CN": "已开始传回本机：{0}",
    "en-US": "Downloading to this computer: {0}",
  },
  dragDownload: {
    "zh-CN": "已通过拖拽发起下载：{0}",
    "en-US": "Drag-and-drop download started: {0}",
  },
  cancelled: {
    "zh-CN": "已取消该传输任务，可点击“续传”恢复",
    "en-US": "Transfer cancelled. Choose Resume to continue.",
  },
  resuming: {
    "zh-CN": "已发起断点续传重试任务",
    "en-US": "Resuming the interrupted transfer",
  },
  overwrite: {
    "zh-CN": "已发起覆盖重传任务",
    "en-US": "Restarted the transfer in overwrite mode",
  },
  streaming: {
    "zh-CN": "已触发浏览器流式下载：{0}",
    "en-US": "Streaming download started: {0}",
  },
  remoteFolder: {
    "zh-CN": "已创建远程目录：{0}",
    "en-US": "Created remote directory: {0}",
  },
  renamed: {
    "zh-CN": "已重命名为：{0}",
    "en-US": "Renamed to {0}",
  },
  permissions: {
    "zh-CN": "已更新权限为 {0}：{1}",
    "en-US": "Set permissions to {0} for {1}",
  },
  removed: {
    "zh-CN": "已删除远程条目：{0}",
    "en-US": "Deleted remote item: {0}",
  },
  saved: {
    "zh-CN": "已保存远程文件：{0}",
    "en-US": "Saved remote file: {0}",
  },
  conflict: {
    "zh-CN": "保存被拦截：远程文件已被其他会话修改（409 ETag 冲突）",
    "en-US": "Save blocked. Another session changed the remote file (409 ETag conflict).",
  },
  loadingWorkspace: {
    "zh-CN": "正在连接 MistyBerry 桌面工作台…",
    "en-US": "Connecting to MistyBerry Desktop…",
  },
  loadingHosts: {
    "zh-CN": "正在刷新主机资产目录…",
    "en-US": "Refreshing remote host catalog…",
  },
  readDeniedTitle: {
    "zh-CN": "暂无终端访问权限",
    "en-US": "Terminal Access Restricted",
  },
  readDeniedDesc: {
    "zh-CN": "当前账号没有宿主机终端与远程主机查看权限 (host.terminal/read)",
    "en-US":
      "Your account lacks permission to view terminals and remote hosts (host.terminal/read)",
  },
  desktopConnectFailed: {
    "zh-CN": "连接 MistyBerry 桌面宿主失败",
    "en-US": "Failed to connect to MistyBerry Desktop",
  },
  loadOverviewFailed: {
    "zh-CN": "加载远程 Linux 主机总览表失败",
    "en-US": "Failed to load remote Linux host catalog",
  },
  refreshHostsFailed: {
    "zh-CN": "刷新主机资产目录失败",
    "en-US": "Failed to refresh remote host catalog",
  },
  revokeSudoFailed: {
    "zh-CN": "退出 Sudo 提权失败",
    "en-US": "Failed to end Sudo elevation",
  },
  elevateFailed: {
    "zh-CN": "本机提权失败",
    "en-US": "Failed to elevate local terminal",
  },
  clipboardWriteFailed: {
    "zh-CN": "无法写入系统剪贴板",
    "en-US": "Failed to copy to clipboard",
  },
  clipboardReadFailed: {
    "zh-CN": "无法读取系统剪贴板，请使用 Ctrl+Shift+V",
    "en-US": "Failed to read clipboard. Use Ctrl+Shift+V instead.",
  },
  saveHostFailed: {
    "zh-CN": "保存远程 Linux 主机档案失败",
    "en-US": "Failed to save remote Linux host profile",
  },
  deleteHostFailed: {
    "zh-CN": "删除远程主机档案失败",
    "en-US": "Failed to delete remote host profile",
  },
  probeHostFailed: {
    "zh-CN": "探测主机「{0}」失败",
    "en-US": "Failed to probe host {0}",
  },
  bindFingerprintFailed: {
    "zh-CN": "绑定并核验主机公钥指纹失败",
    "en-US": "Failed to trust and verify host public key fingerprint",
  },
  deleteHostTitle: {
    "zh-CN": "删除受控远程 Linux 主机",
    "en-US": "Delete Managed Remote Linux Host",
  },
  deleteHostPrompt: {
    "zh-CN":
      "确定要删除远程主机档案「{0}」({1}) 吗？密钥库中的底层凭据记录不会被删除，已关联的公钥指纹记录将一并移除。",
    "en-US":
      "Delete remote host profile {0} ({1})? Vault credentials remain intact, while pinned host key fingerprints will be removed.",
  },
  deleteHostAction: {
    "zh-CN": "确认删除",
    "en-US": "Delete",
  },
  cancelAction: {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  sidebarNavLabel: {
    "zh-CN": "主机导航",
    "en-US": "Host Navigation",
  },
  sidebarOverview: {
    "zh-CN": "主机总览",
    "en-US": "Host Overview",
  },
  sidebarLocalTerminal: {
    "zh-CN": "本机终端",
    "en-US": "Local Terminal",
  },
  sidebarSshHosts: {
    "zh-CN": "SSH 主机",
    "en-US": "SSH Hosts",
  },
  sidebarCreateHost: {
    "zh-CN": "新增主机",
    "en-US": "New Host",
  },
  sidebarCollapse: {
    "zh-CN": "收起侧栏",
    "en-US": "Collapse Sidebar",
  },
  sidebarExpand: {
    "zh-CN": "展开侧栏",
    "en-US": "Expand Sidebar",
  },
  sidebarSearchHost: {
    "zh-CN": "搜索主机",
    "en-US": "Search hosts",
  },
  sidebarGroupNav: {
    "zh-CN": "SSH 主机分组",
    "en-US": "SSH Host Groups",
  },
  sidebarAllHosts: {
    "zh-CN": "全部主机",
    "en-US": "All Hosts",
  },
  sidebarExpandGroup: {
    "zh-CN": "展开 {0}",
    "en-US": "Expand {0}",
  },
  sidebarCollapseGroup: {
    "zh-CN": "收起 {0}",
    "en-US": "Collapse {0}",
  },
  sidebarOpenSftp: {
    "zh-CN": "文件传输 · {0}",
    "en-US": "File Transfer · {0}",
  },
  sidebarNoMatch: {
    "zh-CN": "没有匹配的主机",
    "en-US": "No matching hosts",
  },
  sidebarEmptyHosts: {
    "zh-CN": "暂无 SSH 主机",
    "en-US": "No SSH hosts configured",
  },
  sudoCancelledError: {
    "zh-CN": "已取消短时 Sudo 提权确认，特权终端未开启",
    "en-US": "Sudo elevation cancelled; privileged terminal was not opened",
  },
  ticketIssueFailed: {
    "zh-CN": "签发一次性终端 WebSocket 票据失败",
    "en-US": "Failed to issue one-time terminal WebSocket ticket",
  },
  wsInitFailed: {
    "zh-CN": "初始化终端 WebSocket 连接失败",
    "en-US": "Failed to initialize terminal WebSocket connection",
  },
  wsClosedError: {
    "zh-CN": "终端 WebSocket 连接已中断",
    "en-US": "Terminal WebSocket connection closed unexpectedly",
  },
  tofuPendingError: {
    "zh-CN": "远程主机公钥指纹待核验",
    "en-US": "Remote host public key fingerprint requires verification",
  },
  tofuMismatchTitle: {
    "zh-CN": "远程主机 SSH 公钥指纹与已绑定记录不匹配，连接已安全阻断",
    "en-US": "SSH host key fingerprint mismatch; connection blocked",
  },
  tofuFirstTimeTitle: {
    "zh-CN": "首次连接该远程主机，需核验并信任 SSH 主机公钥指纹 (TOFU)",
    "en-US": "First-time SSH connection requires host key verification (TOFU)",
  },
  verifyAndTrustAction: {
    "zh-CN": "核验并信任指纹",
    "en-US": "Verify & Trust Key",
  },
  closeTabAction: {
    "zh-CN": "关闭标签",
    "en-US": "Close Tab",
  },
  sessionErrorTitle: {
    "zh-CN": "终端连接中断或未能建立",
    "en-US": "Terminal connection interrupted or failed",
  },
  sessionErrorFallback: {
    "zh-CN": "请检查网络、SSH 凭据或守护进程状态",
    "en-US": "Check network connectivity, SSH credentials, or daemon status",
  },
  reconnectAction: {
    "zh-CN": "重新连接",
    "en-US": "Reconnect",
  },
  sessionExitedTitle: {
    "zh-CN": "终端会话已结束（退出码 {0}）",
    "en-US": "Terminal session ended (exit code {0})",
  },
  sessionExitedHint: {
    "zh-CN": "可重新拉起新的交互式伪终端会话",
    "en-US": "Reopen to start a new interactive pseudo-terminal session",
  },
  reopenSessionAction: {
    "zh-CN": "重新打开会话",
    "en-US": "Reopen Session",
  },
  probePassedSummary: {
    "zh-CN": "SSH 连通与指纹校验通过（耗时 {0} ms）",
    "en-US": "SSH connectivity and fingerprint verified ({0} ms)",
  },
  probeFailedSummary: {
    "zh-CN": "SSH 连通性或认证探测未通过",
    "en-US": "SSH connectivity or authentication probe failed",
  },
  probeErrorCode: {
    "zh-CN": "状态码: {0}",
    "en-US": "Code: {0}",
  },
  tofuMismatchLead: {
    "zh-CN": "检测到远端主机返回的公钥指纹与已绑定记录不一致，可能存在主机重装或中间人风险。",
    "en-US":
      "The remote host key differs from the pinned record, indicating a host reinstall or MITM risk.",
  },
  tofuFirstLead: {
    "zh-CN": "首次连接该远程 Linux 主机，尚未绑定受信任的 SSH 主机公钥指纹。",
    "en-US":
      "First connection to this Linux host; no trusted SSH host key fingerprint is pinned yet.",
  },
  tofuVerifyCmdPrefix: {
    "zh-CN": "请在目标主机核对 SHA-256 指纹：",
    "en-US": "Verify the SHA-256 fingerprint on the target host:",
  },
  tofuManageRequiredNote: {
    "zh-CN": "更新已绑定的公钥指纹需要远程主机管理权限 (host.remote/manage)。",
    "en-US": "Updating a pinned host key fingerprint requires host.remote/manage permission.",
  },
  tofuStrictCheckNote: {
    "zh-CN": "确认信任后将绑定该 SHA-256 指纹并启用严格密钥核验 (StrictHostKeyChecking=yes)。",
    "en-US": "Trusting pins this SHA-256 fingerprint and enforces StrictHostKeyChecking=yes.",
  },
  sftpLoading: {
    "zh-CN": "正在加载 SFTP 文件面板…",
    "en-US": "Loading SFTP file panel…",
  },
  sftpReadDeniedTitle: {
    "zh-CN": "缺少 SFTP 读取权限",
    "en-US": "SFTP Read Permission Required",
  },
  sftpReadDeniedDesc: {
    "zh-CN": "当前账号缺少远程文件 SFTP 读取权限 (host.sftp/read)，SSH 终端仍可正常使用。",
    "en-US": "Missing host.sftp/read permission. SSH terminal sessions remain available.",
  },
  sftpInitFailed: {
    "zh-CN": "初始化底部 SFTP 面板失败",
    "en-US": "Failed to initialize SFTP panel",
  },
  sftpRefreshFailed: {
    "zh-CN": "刷新 SFTP 面板失败",
    "en-US": "Failed to refresh SFTP panel",
  },
  sftpReconnectFailed: {
    "zh-CN": "重新连接远程 SFTP 失败",
    "en-US": "Failed to reconnect SFTP",
  },
  sftpRevealFailed: {
    "zh-CN": "唤起本机文件应用失败",
    "en-US": "Failed to reveal path in Local Files",
  },
  sftpTransfersLoadFailed: {
    "zh-CN": "读取 SFTP 传输队列失败",
    "en-US": "Failed to load SFTP transfer queue",
  },
  sftpTransferStartFailed: {
    "zh-CN": "发起 SFTP 传输任务失败",
    "en-US": "Failed to start SFTP transfer",
  },
  sftpTransferCancelFailed: {
    "zh-CN": "取消传输任务失败",
    "en-US": "Failed to cancel transfer",
  },
  sftpDownloadTicketFailed: {
    "zh-CN": "签发远程文件下载票据失败",
    "en-US": "Failed to create remote file download ticket",
  },
  sftpMkdirFailed: {
    "zh-CN": "新建远程目录失败",
    "en-US": "Failed to create remote folder",
  },
  sftpRenameFailed: {
    "zh-CN": "重命名远程条目失败",
    "en-US": "Failed to rename remote item",
  },
  sftpChmodFailed: {
    "zh-CN": "修改远程文件权限失败",
    "en-US": "Failed to update remote permissions",
  },
  sftpDeleteFailed: {
    "zh-CN": "删除远程条目失败",
    "en-US": "Failed to delete remote item",
  },
  sftpReadTextFailed: {
    "zh-CN": "读取远程文本文件失败",
    "en-US": "Failed to read remote text file",
  },
  sftpWriteTextFailed: {
    "zh-CN": "写入远程文本文件失败",
    "en-US": "Failed to write remote text file",
  },
  sftpUntrustedTip: {
    "zh-CN": "远程主机尚未信任公钥指纹，请先探测并信任指纹",
    "en-US": "Remote host key fingerprint is untrusted. Probe and trust the key first.",
  },
  sftpUnsupportedTitle: {
    "zh-CN": "该远程 SSH 主机不支持 SFTP 子系统",
    "en-US": "SFTP Subsystem Not Supported",
  },
  sftpUnsupportedHint: {
    "zh-CN": "SSH 终端会话仍可正常使用；若远端已启用 Subsystem sftp，请重新检测。",
    "en-US": "SSH terminal sessions remain available. Retry after enabling Subsystem sftp.",
  },
  sftpRetryDetectAction: {
    "zh-CN": "重新检测",
    "en-US": "Retry Detection",
  },
  sftpFingerprintMismatchTitle: {
    "zh-CN": "远程主机公钥指纹校验失败 (409)",
    "en-US": "Host Key Fingerprint Mismatch (409)",
  },
  sftpFingerprintUntrustedTitle: {
    "zh-CN": "远程主机尚未信任并绑定公钥指纹",
    "en-US": "Host Key Fingerprint Not Trusted",
  },
  sftpProbeAndTrustAction: {
    "zh-CN": "探测并信任指纹",
    "en-US": "Probe & Trust Key",
  },
  sftpLoadFailedTitle: {
    "zh-CN": "读取远程 SFTP 目录失败",
    "en-US": "Failed to Load Remote SFTP Directory",
  },
  sftpRetryAction: {
    "zh-CN": "重试",
    "en-US": "Retry",
  },
  localListLoadFailed: {
    "zh-CN": "读取本机目录列表失败",
    "en-US": "Failed to load local directory entries",
  },
  localRootUploadBlocked: {
    "zh-CN": "不支持直接将本机根目录 / 整体上传",
    "en-US": "Uploading the local root directory / is not allowed",
  },
  localPathRestricted: {
    "zh-CN": "当前本机路径受安全策略限制：{0}",
    "en-US": "Local path restricted by security policy: {0}",
  },
  chmodValidationInvalid: {
    "zh-CN": "请输入合法的 3 位或 4 位八进制权限码（例如 0644、0755、1777）",
    "en-US": "Enter a valid 3- or 4-digit octal mode (e.g., 0644, 0755, 1777)",
  },
  renameSameNameError: {
    "zh-CN": "新名称与当前名称相同，请修改后再提交",
    "en-US": "The new name matches the current name",
  },
  sftpDeleteIrreversibleNote: {
    "zh-CN": "远程 SFTP 删除操作不可逆且不会进入回收站，请核对目标路径无误后再确认执行。",
    "en-US":
      "Remote SFTP deletion is permanent and bypasses trash. Verify the path before confirming.",
  },
  editorConflictDesc: {
    "zh-CN": "检测到并发修改冲突（409 ETag 不匹配）：远程文件已被其他会话更新。",
    "en-US":
      "Concurrent edit conflict (409 ETag mismatch): remote file was modified by another session.",
  },
  editorReloadRemoteAction: {
    "zh-CN": "重新读取远端版本",
    "en-US": "Reload Remote Version",
  },
  editorForceOverwriteAction: {
    "zh-CN": "忽略 ETag 强制覆盖",
    "en-US": "Force Overwrite",
  },
  editorLoadErrorTitle: {
    "zh-CN": "无法读取远程文件内容",
    "en-US": "Unable to Read Remote File",
  },
  editorBinaryTitle: {
    "zh-CN": "二进制文件不支持在线编辑",
    "en-US": "Binary File Not Editable Inline",
  },
  editorBinaryDesc: {
    "zh-CN": "检测到二进制内容，为防止编码损坏已禁止在线编辑，请传回本机处理。",
    "en-US": "Binary data detected. Download the file locally to avoid encoding corruption.",
  },
  editorTooLargeTitle: {
    "zh-CN": "文件超过在线编辑上限",
    "en-US": "File Exceeds Inline Edit Limit",
  },
  editorTooLargeDesc: {
    "zh-CN": "远程文件大小 ({0}) 超过 2 MiB 在线编辑限制，请传回本机在本地编辑器打开。",
    "en-US": "File size ({0}) exceeds the 2 MiB inline editor limit. Download locally to edit.",
  },
  editorExceedsLimit: {
    "zh-CN": "当前编辑内容已超过 2 MiB 在线写入上限，请精简内容后再保存",
    "en-US": "Edited content exceeds the 2 MiB inline save limit",
  },
};

export type OperationMessageKey = keyof typeof messages;

const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: OperationMessageKey, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}

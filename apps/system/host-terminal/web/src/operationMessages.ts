import { createTranslator } from "@harbor/desktop-sdk";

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
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}

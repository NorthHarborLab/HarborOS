import { createTranslator } from "@mistyberry/desktop-sdk";

const messages = {
  previewDenied: {
    "zh-CN": "当前账号缺少本地端口跨源预览权限 (host.ports/preview)",
    "en-US": "Cross-origin port previews require host.ports/preview",
  },
  terminated: {
    "zh-CN": "已向进程 {0} 发送 {1} 终止信号",
    "en-US": "Sent termination signal {1} to process {0}",
  },
  elevated: {
    "zh-CN": "已开启短时 Sudo 管理员提权",
    "en-US": "Temporary Sudo access granted",
  },
  dropped: {
    "zh-CN": "已退出 Sudo 提权状态",
    "en-US": "Sudo access ended",
  },
  connecting: {
    "zh-CN": "正在连接工作台…",
    "en-US": "Connecting to desktop…",
  },
  connectFailed: {
    "zh-CN": "连接桌面工作台宿主失败",
    "en-US": "Failed to connect to desktop host",
  },
  readDenied: {
    "zh-CN": "当前账号没有 MistyBerry Net 查看权限 (host.ports/read)",
    "en-US": "This account does not have permission to view MistyBerry Net (host.ports/read)",
  },
  refreshFailed: {
    "zh-CN": "刷新监听端口列表失败",
    "en-US": "Failed to refresh listening ports",
  },
  issueTicketFailed: {
    "zh-CN": "签发端口 :{0} 的预览票据失败",
    "en-US": "Failed to issue preview ticket for port :{0}",
  },
  openTabFailed: {
    "zh-CN": "在新标签打开端口 :{0} 预览失败",
    "en-US": "Failed to open preview in new tab for port :{0}",
  },
  revealDirFailed: {
    "zh-CN": "唤起本地文件应用失败",
    "en-US": "Failed to open Local Files",
  },
  prefillFwFailed: {
    "zh-CN": "唤起宿主机防火墙规则预填失败",
    "en-US": "Failed to open MistyBerry FW rule prefill",
  },
  openGatewayFailed: {
    "zh-CN": "无法打开反向代理网关",
    "en-US": "Failed to open MistyBerry Gateway",
  },
  debugIntentFailed: {
    "zh-CN": "唤起「{0}」失败 (:{1})",
    "en-US": 'Failed to launch "{0}" (:{1})',
  },
  terminateForceReason: {
    "zh-CN": "强制终止 (SIGKILL) 端口 :{0} 归属进程 {1}",
    "en-US": "Force kill (SIGKILL) process {1} on port :{0}",
  },
  terminateGraceReason: {
    "zh-CN": "优雅终止 (SIGTERM) 端口 :{0} 归属进程 {1}",
    "en-US": "Gracefully terminate (SIGTERM) process {1} on port :{0}",
  },
  terminateFailed: {
    "zh-CN": "终止端口 :{0} 归属进程失败",
    "en-US": "Failed to terminate process on port :{0}",
  },
  elevateManualReason: {
    "zh-CN": "MistyBerry Net：管理跨用户监听端口归属进程",
    "en-US": "MistyBerry Net: Manage cross-user listening port processes",
  },
  elevateFailed: {
    "zh-CN": "Sudo 提权失败",
    "en-US": "Sudo elevation failed",
  },
  revokeFailed: {
    "zh-CN": "退出 Sudo 提权失败",
    "en-US": "Failed to revoke Sudo elevation",
  },
  navAllPorts: {
    "zh-CN": "全部端口",
    "en-US": "All Ports",
  },
  navPublicPorts: {
    "zh-CN": "全网卡暴露",
    "en-US": "Public / 0.0.0.0",
  },
  navLoopbackPorts: {
    "zh-CN": "本机回环",
    "en-US": "Loopback",
  },
  navTcpPorts: {
    "zh-CN": "TCP 监听",
    "en-US": "TCP Listeners",
  },
  navUdpPorts: {
    "zh-CN": "UDP 绑定",
    "en-US": "UDP Bindings",
  },
  agentConnected: {
    "zh-CN": "HostAgent 已连接",
    "en-US": "HostAgent connected",
  },
  agentOffline: {
    "zh-CN": "HostAgent 未连接",
    "en-US": "HostAgent offline",
  },
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}

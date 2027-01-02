import { createTranslator } from "@mistyberry/desktop-sdk";

const messages = {
  alreadyAdded: {
    "zh-CN": "桌面已添加资源监控",
    "en-US": "Resource Monitor is already on the desktop",
  },
  added: {
    "zh-CN": "资源监控已添加到桌面",
    "en-US": "Resource Monitor added to the desktop",
  },
  elevated: {
    "zh-CN": "已开启短时 Sudo 管理员提权",
    "en-US": "Temporary Sudo access granted",
  },
  dropped: {
    "zh-CN": "已退出 Sudo 提权状态",
    "en-US": "Sudo access ended",
  },
  missingDirectory: {
    "zh-CN": "进程 {0} (PID {1}) 无可读取的工作目录或可执行文件目录",
    "en-US": "No readable working or executable directory for {0} (PID {1})",
  },
  protectedProcess: {
    "zh-CN": "进程 {0} (PID {1}) 受系统保护，禁止终止",
    "en-US": "{0} (PID {1}) is protected and cannot be terminated",
  },
  signal: {
    "zh-CN": "已向进程 {0} (PID {1}) 发送 {2}",
    "en-US": "Sent {2} to {0} (PID {1})",
  },
  protectedKill: {
    "zh-CN": "进程 {0} (PID {1}) 受系统保护，禁止强制结束",
    "en-US": "{0} (PID {1}) is protected and cannot be force stopped",
  },
  protectedPriority: {
    "zh-CN": "进程 {0} (PID {1}) 受系统保护，禁止修改优先级",
    "en-US": "Cannot change priority for protected process {0} (PID {1})",
  },
  priority: {
    "zh-CN": "进程 {0} (PID {1}) 优先级已更新为 Nice {2}",
    "en-US": "Set the nice value of {0} (PID {1}) to {2}",
  },
  service: {
    "zh-CN": "服务 {0} 已{1}",
    "en-US": "Service {0}: {1}",
  },
  autostart: {
    "zh-CN": "启用自启",
    "en-US": "Autostart enabled",
  },
  disableAutostart: {
    "zh-CN": "禁用自启",
    "en-US": "Autostart disabled",
  },
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}

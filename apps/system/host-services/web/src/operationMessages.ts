import { createTranslator } from "@harbor/desktop-sdk";

const messages = {
  elevated: {
    "zh-CN": "已开启短时 Sudo 管理员提权",
    "en-US": "Temporary Sudo access granted",
  },
  dropped: {
    "zh-CN": "已退出 Sudo 提权状态",
    "en-US": "Sudo access ended",
  },
  service: {
    "zh-CN": "服务 {0} 已执行「{1}」",
    "en-US": "Action completed for service {0}: {1}",
  },
  reloaded: {
    "zh-CN": "systemd 守护进程配置已重载 (daemon-reload)",
    "en-US": "Reloaded the systemd configuration (daemon-reload)",
  },
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}

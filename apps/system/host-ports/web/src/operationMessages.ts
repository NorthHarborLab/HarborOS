import { createTranslator } from "@harbor/desktop-sdk";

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
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}

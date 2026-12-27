import { createTranslator } from "@harbor/desktop-sdk";

const messages = {
  dictionaryFailed: {
    "zh-CN": "Debian 中英文词典加载失败，已保留软件源原文。可刷新重试。",
    "en-US":
      "Could not load the Debian translation dictionary. Showing repository text. Refresh to retry.",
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

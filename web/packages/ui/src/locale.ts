import { readonly, ref } from "vue";

const locale = ref<"zh-CN" | "en-US">("zh-CN");
export const desktopLocale = readonly(locale);

export function setDesktopLocale(value?: string) {
  locale.value = value?.toLowerCase().startsWith("en") ? "en-US" : "zh-CN";
}

/** 仅接受成对提供的字典项，保留当前窗口的响应式语言偏好。 */
export function createTranslator<K extends string>(
  messages: Record<K, { "zh-CN": string; "en-US": string }>,
) {
  return (key: K) => messages[key][locale.value];
}

export const clipboardMessage = createTranslator({
  copyFailed: {
    "zh-CN": "无法访问剪贴板，请手动复制",
    "en-US": "Clipboard unavailable. Please copy manually.",
  },
});

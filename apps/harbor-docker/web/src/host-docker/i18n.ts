import { ref } from "vue";
import english from "./en-US.json";

export const locale = ref("zh-CN");
export const timeZone = ref<string>();

export function setLocale(value?: string) {
  locale.value = value?.toLowerCase().startsWith("en") ? "en-US" : "zh-CN";
  document.documentElement.lang = locale.value;
}

export function t(key: keyof typeof english, ...values: unknown[]): string {
  const message = locale.value === "en-US" ? english[key] : key;
  return message.replace(/\{(\d+)\}/g, (_, n) => String(values[Number(n)]));
}

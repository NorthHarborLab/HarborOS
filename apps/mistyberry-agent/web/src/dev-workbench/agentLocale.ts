import { setDesktopLocale } from "@mistyberry/desktop-sdk";
import { ref } from "vue";

export const agentLocale = ref<string>(
  typeof document !== "undefined" && document.documentElement.lang
    ? document.documentElement.lang
    : "zh-CN",
);

export const isAgentEnglish = ref<boolean>(/^en/i.test(agentLocale.value));
setDesktopLocale(agentLocale.value);

export function setAgentLocale(value?: string): void {
  const next = value && value.trim() ? value.trim() : "zh-CN";
  agentLocale.value = next;
  isAgentEnglish.value = /^en/i.test(next);
  setDesktopLocale(next);
  if (typeof document !== "undefined") {
    document.documentElement.lang = next;
  }
}

export function tAgent(zh: string, en: string): string {
  return isAgentEnglish.value ? en : zh;
}

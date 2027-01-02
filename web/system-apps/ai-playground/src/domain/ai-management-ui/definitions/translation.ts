import type { DesktopAiRequest } from "@mistyberry/desktop-sdk";
import type { AiTestConfiguration, AiTestDefinition } from "./testTypes";

export const TRANSLATION_LANGUAGES = [
  ["zh", "简体中文"],
  ["zh-Hant", "繁体中文"],
  ["en", "英语"],
  ["ja", "日语"],
  ["ko", "韩语"],
  ["de", "德语"],
  ["fr", "法语"],
  ["es", "西班牙语"],
  ["it", "意大利语"],
  ["pt", "葡萄牙语"],
  ["ru", "俄语"],
  ["th", "泰语"],
  ["vi", "越南语"],
  ["ar", "阿拉伯语"],
  ["cs", "捷克语"],
  ["da", "丹麦语"],
  ["fi", "芬兰语"],
  ["hr", "克罗地亚语"],
  ["hu", "匈牙利语"],
  ["id", "印度尼西亚语"],
  ["ms", "马来语"],
  ["nb", "挪威语"],
  ["nl", "荷兰语"],
  ["pl", "波兰语"],
  ["ro", "罗马尼亚语"],
  ["sv", "瑞典语"],
  ["tr", "土耳其语"],
  ["uk", "乌克兰语"],
] as const;

export type TranslationLanguage = (typeof TRANSLATION_LANGUAGES)[number][0];

export function translationConfigurationIssues(
  configuration: AiTestConfiguration,
  prompt: string,
): string[] {
  const issues: string[] = [];
  if (!prompt.trim()) issues.push("请输入要翻译的文本");
  else if (prompt.trim().length > 4000) issues.push("待翻译文本不能超过 4000 个字符");
  if (!isTranslationLanguage(configuration.translationTargetLanguage))
    issues.push("请选择目标语言");
  if (
    configuration.translationSourceLanguage &&
    !isTranslationLanguage(configuration.translationSourceLanguage)
  )
    issues.push("请选择有效的源语言或使用自动识别");
  if (
    !Number.isSafeInteger(configuration.maxOutputTokens) ||
    configuration.maxOutputTokens < 1 ||
    configuration.maxOutputTokens > 3000
  )
    issues.push("翻译最大输出 Tokens 须为 1 到 3000 的整数");
  return issues;
}

export function buildTranslationRequest(
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  prompt: string,
): DesktopAiRequest {
  return {
    maxOutputTokens: configuration.maxOutputTokens,
    messages: [{ parts: [{ text: prompt.trim(), type: "text" }], role: "User" }],
    mode: "complete",
    model: configuration.model,
    requiredCapabilities: "Text, Translation",
    scene: definition.scene,
    thinkingEnabled: false,
    translation: {
      sourceLanguage: configuration.translationSourceLanguage || null,
      targetLanguage: configuration.translationTargetLanguage,
    },
  };
}

export function isTranslationLanguage(value: string): value is TranslationLanguage {
  return TRANSLATION_LANGUAGES.some(([code]) => code === value);
}

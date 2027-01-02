import { expect, it } from "vitest";
import { buildTranslationRequest, translationConfigurationIssues } from "./translation";
import { defaultConfiguration, testDefinition } from "./testTypes";

it("builds a route-bound single-message translation request without chat-only options", () => {
  const configuration = {
    ...defaultConfiguration("translation"),
    contextEnabled: true,
    model: "translation.primary",
    system: "不得进入请求",
    thinkingEnabled: true,
    translationSourceLanguage: "en",
    translationTargetLanguage: "zh",
    transport: "stream" as const,
  };

  expect(
    buildTranslationRequest(configuration, testDefinition("translation"), "  MistyBerry  "),
  ).toEqual({
    maxOutputTokens: 3000,
    messages: [{ parts: [{ text: "MistyBerry", type: "text" }], role: "User" }],
    mode: "complete",
    model: "translation.primary",
    requiredCapabilities: "Text, Translation",
    scene: "ai.test.translation",
    thinkingEnabled: false,
    translation: { sourceLanguage: "en", targetLanguage: "zh" },
  });
});

it("validates translation language, text and output boundaries", () => {
  const configuration = defaultConfiguration("translation");
  expect(translationConfigurationIssues(configuration, "待翻译文本")).toEqual([]);
  expect(
    translationConfigurationIssues(
      {
        ...configuration,
        maxOutputTokens: 3001,
        translationSourceLanguage: "auto",
        translationTargetLanguage: "",
      },
      "x".repeat(4001),
    ),
  ).toEqual([
    "待翻译文本不能超过 4000 个字符",
    "请选择目标语言",
    "请选择有效的源语言或使用自动识别",
    "翻译最大输出 Tokens 须为 1 到 3000 的整数",
  ]);
});

it("uses null to request automatic source-language detection", () => {
  const request = buildTranslationRequest(
    defaultConfiguration("translation"),
    testDefinition("translation"),
    "自动识别",
  );
  expect(request.translation).toEqual({ sourceLanguage: null, targetLanguage: "zh" });
});

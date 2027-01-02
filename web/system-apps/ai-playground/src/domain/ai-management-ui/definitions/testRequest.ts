import type { DesktopAiRequest } from "@mistyberry/desktop-sdk";
import {
  MAX_MESSAGE_TEXT_LENGTH,
  MAX_REQUEST_MESSAGES,
  messageCount,
  requestMessages,
} from "./conversation";
import { embeddingConfigurationIssues } from "./embeddingRequest";
import { embeddingProtocol, requiredCapabilities, selectedCatalogModel } from "./modelCatalog";
import { mediaConfigurationIssues } from "./mediaRequest";
import { buildTranslationRequest, translationConfigurationIssues } from "./translation";
import {
  isEmbeddingKind,
  isMediaKind,
  isTranslationKind,
  type AiTestCatalog,
  type AiTestConfiguration,
  type AiTestDefinition,
  type AiTestTurn,
} from "./testTypes";

export const MAX_INLINE_IMAGE_BYTES = 1_500_000;
export const MAX_REQUEST_JSON_BYTES = 2 * 1024 * 1024;
export const SUPPORTED_IMAGE_TYPES = ["image/jpeg", "image/png", "image/webp"] as const;

export function configurationIssues(
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  catalog: AiTestCatalog,
  prompt: string,
  turns: readonly AiTestTurn[],
): string[] {
  const issues: string[] = [];
  if (!definition.enabled) issues.push(definition.unavailableReason ?? "当前测试类型尚未接入");
  if (catalog.candidates.length === 0) issues.push("当前没有满足所选能力与响应方式的启用模型");
  if (
    configuration.model !== "auto" &&
    !catalog.candidates.some((model) => model.id === configuration.model)
  )
    issues.push("所选模型不可用或不满足当前所需能力");
  if (isMediaKind(definition.id)) {
    issues.push(...mediaConfigurationIssues(configuration, definition, prompt, catalog.candidates));
    return [...new Set(issues)];
  }
  if (isEmbeddingKind(definition.id)) {
    issues.push(
      ...embeddingConfigurationIssues(
        configuration,
        prompt,
        embeddingProtocol(selectedCatalogModel(catalog, configuration.model)),
      ),
    );
    return [...new Set(issues)];
  }
  if (isTranslationKind(definition.id)) {
    issues.push(...translationConfigurationIssues(configuration, prompt));
    return [...new Set(issues)];
  }
  if (!prompt.trim()) issues.push("请输入测试内容");
  if (prompt.trim().length > MAX_MESSAGE_TEXT_LENGTH)
    issues.push("测试内容不能超过 1000000 个字符");
  if (configuration.system.trim().length > MAX_MESSAGE_TEXT_LENGTH)
    issues.push("系统提示不能超过 1000000 个字符");
  if (messageCount(configuration, turns) > MAX_REQUEST_MESSAGES)
    issues.push("当前上下文超过 200 条消息，请新建会话后继续");
  if (
    prompt.trim() &&
    requestByteLength(configuration, definition, turns, prompt) > MAX_REQUEST_JSON_BYTES
  )
    issues.push(
      hasImageContext(configuration, definition, turns)
        ? "图片上下文超过请求大小上限，请新建会话或减少图片"
        : "对话上下文超过请求大小上限，请新建会话或减少内容",
    );
  if (
    !Number.isSafeInteger(configuration.maxOutputTokens) ||
    configuration.maxOutputTokens < 1 ||
    configuration.maxOutputTokens > 1_000_000
  )
    issues.push("最大输出 Tokens 须为 1 到 1000000 的整数");
  if (definition.id === "vision") {
    const hasPreviousImage =
      configuration.contextEnabled &&
      turns.some(
        (turn) =>
          turn.contextAvailable !== false &&
          turn.result.status === "succeeded" &&
          turn.requestParts.some((part) => part.type === "image"),
      );
    if (configuration.imageSource === "url" && !hasPreviousImage) {
      const issue = imageUrlIssue(configuration.imageUrl);
      if (issue) issues.push(issue);
    } else if (
      configuration.imageSource === "upload" &&
      !configuration.uploadedImage &&
      !hasPreviousImage
    )
      issues.push("请选择 PNG、JPG 或 WebP 图片");
  }
  return [...new Set(issues)];
}

export function requestByteLength(
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  turns: readonly AiTestTurn[],
  prompt: string,
): number {
  return new TextEncoder().encode(
    JSON.stringify(buildTestRequest(configuration, definition, turns, prompt)),
  ).byteLength;
}

export function buildTestRequest(
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  turns: readonly AiTestTurn[],
  prompt: string,
): DesktopAiRequest {
  if (isTranslationKind(definition.id))
    return buildTranslationRequest(configuration, definition, prompt);
  return {
    maxOutputTokens: configuration.maxOutputTokens,
    messages: requestMessages(configuration, definition, turns, prompt),
    mode: configuration.transport,
    model: configuration.model,
    requiredCapabilities: requiredCapabilities(
      definition,
      configuration.transport,
      configuration.thinkingEnabled,
    ).join(", "),
    scene: definition.scene,
    thinkingEnabled: configuration.thinkingEnabled,
  };
}

export function imageFileIssue(file: Pick<File, "size" | "type">): string {
  if (!SUPPORTED_IMAGE_TYPES.includes(file.type as (typeof SUPPORTED_IMAGE_TYPES)[number]))
    return "仅支持 PNG、JPG 或 WebP 图片";
  if (file.size < 1) return "图片文件为空";
  if (file.size > MAX_INLINE_IMAGE_BYTES) return "图片不能超过 1.5 MB";
  return "";
}

export function imageUrlIssue(value: string): string {
  const input = value.trim();
  if (!input) return "请输入图片 HTTPS URL";
  if (input.length > 10_000) return "图片 HTTPS URL 不能超过 10000 个字符";
  try {
    const url = new URL(input);
    if (
      url.protocol !== "https:" ||
      url.username ||
      url.password ||
      url.hash ||
      url.hostname === "localhost" ||
      url.hostname.endsWith(".local") ||
      privateIpv4(url.hostname)
    )
      return "图片须使用不含凭据、片段或本地地址的公网 HTTPS URL";
  } catch {
    return "请输入有效的图片 HTTPS URL";
  }
  return "";
}

function privateIpv4(hostname: string): boolean {
  const match = /^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$/.exec(hostname);
  if (!match) return false;
  const bytes = match.slice(1).map(Number);
  if (bytes.some((value) => value > 255)) return true;
  return (
    bytes[0] === 10 ||
    bytes[0] === 127 ||
    (bytes[0] === 169 && bytes[1] === 254) ||
    (bytes[0] === 172 && (bytes[1] ?? 0) >= 16 && (bytes[1] ?? 0) <= 31) ||
    (bytes[0] === 192 && bytes[1] === 168)
  );
}

function hasImageContext(
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  turns: readonly AiTestTurn[],
): boolean {
  return (
    definition.id === "vision" ||
    (configuration.contextEnabled &&
      turns.some((turn) => turn.requestParts.some((part) => part.type === "image")))
  );
}
